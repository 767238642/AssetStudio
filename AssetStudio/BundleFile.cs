using K4os.Compression.LZ4;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ZstdSharp;

namespace AssetStudio
{
    [Flags]
    public enum ArchiveFlags
    {
        CompressionTypeMask = 0x3f,
        BlocksAndDirectoryInfoCombined = 0x40,
        BlocksInfoAtTheEnd = 0x80,
        OldWebPluginCompatibility = 0x100,
        BlockInfoNeedPaddingAtStart = 0x200
    }

    [Flags]
    public enum StorageBlockFlags
    {
        CompressionTypeMask = 0x3f,
        Streamed = 0x40
    }

    public enum CompressionType
    {
        None,
        Lzma,
        Lz4,
        Lz4HC,
        Lzham
    }

    public class BundleFile
    {
        private const uint UnityZstdDictionaryId = 0x67D68118;
        private const string UnityZstdDictionaryResourceName = "AssetStudio.Resources.UnityZstdDictionary.67d68118.bin";
        private static readonly Lazy<byte[]> UnityZstdDictionary = new Lazy<byte[]>(LoadUnityZstdDictionary);

        public class Header
        {
            public string signature;
            public uint version;
            public string unityVersion;
            public string unityRevision;
            public long size;
            public uint compressedBlocksInfoSize;
            public uint uncompressedBlocksInfoSize;
            public ArchiveFlags flags;
        }

        public class StorageBlock
        {
            public uint compressedSize;
            public uint uncompressedSize;
            public StorageBlockFlags flags;
        }

        public class Node
        {
            public long offset;
            public long size;
            public uint flags;
            public string path;
        }

        public Header m_Header;
        private StorageBlock[] m_BlocksInfo;
        private Node[] m_DirectoryInfo;

        public StreamFile[] fileList;

        public BundleFile(FileReader reader)
        {
            m_Header = new Header();
            m_Header.signature = reader.ReadStringToNull();
            m_Header.version = reader.ReadUInt32();
            m_Header.unityVersion = reader.ReadStringToNull();
            m_Header.unityRevision = reader.ReadStringToNull();
            if (TryReadUnityZstdDictionaryBundle(reader))
            {
                return;
            }
            switch (m_Header.signature)
            {
                case "UnityArchive":
                    break; //TODO
                case "UnityWeb":
                case "UnityRaw":
                    if (m_Header.version == 6)
                    {
                        goto case "UnityFS";
                    }
                    ReadHeaderAndBlocksInfo(reader);
                    using (var blocksStream = CreateBlocksStream(reader.FullPath))
                    {
                        ReadBlocksAndDirectory(reader, blocksStream);
                        ReadFiles(blocksStream, reader.FullPath);
                    }
                    break;
                case "UnityFS":
                    ReadHeader(reader);
                    ReadBlocksInfoAndDirectory(reader);
                    using (var blocksStream = CreateBlocksStream(reader.FullPath))
                    {
                        ReadBlocks(reader, blocksStream);
                        ReadFiles(blocksStream, reader.FullPath);
                    }
                    break;
            }
        }

        private bool TryReadUnityZstdDictionaryBundle(FileReader reader)
        {
            if (m_Header.signature != "UnityFS" || m_Header.version != 6 || m_Header.unityVersion != "5.x.x")
            {
                return false;
            }

            var stream = reader.BaseStream;
            if (!stream.CanSeek || stream.Length > int.MaxValue)
            {
                return false;
            }

            var restorePosition = stream.Position;
            var data = new byte[stream.Length];
            try
            {
                stream.Position = 0;
                var read = 0;
                while (read < data.Length)
                {
                    var count = stream.Read(data, read, data.Length - read);
                    if (count == 0)
                    {
                        return false;
                    }
                    read += count;
                }
            }
            finally
            {
                stream.Position = restorePosition;
            }

            var files = new List<StreamFile>();
            var baseName = Path.GetFileNameWithoutExtension(reader.FileName);
            for (var offset = 0; offset <= data.Length - 4; offset++)
            {
                if (!IsZstdMagic(data, offset) || !TryReadZstdFrameInfo(data, offset, out var contentSize))
                {
                    continue;
                }

                var frameEnd = FindNextFrameBoundary(data, offset + 4);
                var frameLength = frameEnd > offset ? frameEnd - offset : data.Length - offset;
                if (!TryDecompressUnityZstdFrame(data, offset, frameLength, contentSize, out var decompressed))
                {
                    continue;
                }

                var extension = LooksLikeSerializedFile(decompressed) ? ".assets" : ".resS";
                var fileName = $"{baseName}_{files.Count:D4}{extension}";
                files.Add(new StreamFile
                {
                    path = fileName,
                    fileName = fileName,
                    stream = new MemoryStream(decompressed, false)
                });
                if (frameEnd > offset)
                {
                    offset = frameEnd - 1;
                }
            }

            if (files.Count == 0)
            {
                return false;
            }

            m_Header.size = stream.Length;
            m_Header.compressedBlocksInfoSize = 0;
            m_Header.uncompressedBlocksInfoSize = 0;
            m_Header.flags = (ArchiveFlags)0x01000000;
            m_Header.unityRevision = "2021.3.12f1";
            m_DirectoryInfo = files.Select(file => new Node
            {
                offset = 0,
                size = file.stream.Length,
                flags = 0,
                path = file.path
            }).ToArray();
            m_BlocksInfo = Array.Empty<StorageBlock>();
            fileList = files.ToArray();
            return true;
        }

        private static bool IsZstdMagic(byte[] data, int offset)
        {
            return offset <= data.Length - 4
                && data[offset] == 0x28
                && data[offset + 1] == 0xB5
                && data[offset + 2] == 0x2F
                && data[offset + 3] == 0xFD;
        }

        private static bool TryReadZstdFrameInfo(byte[] data, int offset, out int contentSize)
        {
            contentSize = 0;
            if (offset > data.Length - 5)
            {
                return false;
            }

            var descriptor = data[offset + 4];
            if ((descriptor & 0x08) != 0)
            {
                return false;
            }

            var dictionaryIdFlag = descriptor & 0x03;
            var singleSegment = (descriptor & 0x20) != 0;
            var contentSizeFlag = descriptor >> 6;
            var cursor = offset + 5;

            if (!singleSegment)
            {
                if (cursor >= data.Length)
                {
                    return false;
                }
                cursor++;
            }

            var dictionaryIdSize = dictionaryIdFlag switch
            {
                0 => 0,
                1 => 1,
                2 => 2,
                3 => 4,
                _ => 0
            };
            if (cursor + dictionaryIdSize > data.Length)
            {
                return false;
            }

            var dictionaryId = 0u;
            for (var i = 0; i < dictionaryIdSize; i++)
            {
                dictionaryId |= (uint)data[cursor + i] << (8 * i);
            }
            cursor += dictionaryIdSize;

            if (dictionaryId != UnityZstdDictionaryId)
            {
                return false;
            }

            var contentSizeFieldSize = contentSizeFlag switch
            {
                0 => singleSegment ? 1 : 0,
                1 => 2,
                2 => 4,
                3 => 8,
                _ => 0
            };
            if (contentSizeFieldSize == 0 || cursor + contentSizeFieldSize > data.Length)
            {
                return false;
            }

            ulong size = 0;
            for (var i = 0; i < contentSizeFieldSize; i++)
            {
                size |= (ulong)data[cursor + i] << (8 * i);
            }
            if (contentSizeFlag == 1)
            {
                size += 256;
            }
            if (size == 0 || size > int.MaxValue)
            {
                return false;
            }

            contentSize = (int)size;
            return true;
        }

        private static bool TryDecompressUnityZstdFrame(byte[] data, int offset, int length, int contentSize, out byte[] decompressed)
        {
            decompressed = null;
            if (length <= 0 || offset < 0 || offset + length > data.Length)
            {
                return false;
            }

            using var decompressor = new Decompressor();
            try
            {
                decompressor.LoadDictionary(UnityZstdDictionary.Value);
                decompressed = decompressor.Unwrap(data.AsSpan(offset, length), contentSize).ToArray();
                return decompressed.Length == contentSize;
            }
            catch
            {
                decompressed = null;
                return false;
            }
        }

        private static int FindNextUnityFsSignature(byte[] data, int offset)
        {
            for (var i = offset; i <= data.Length - 8; i++)
            {
                if (data[i] == (byte)'U'
                    && data[i + 1] == (byte)'n'
                    && data[i + 2] == (byte)'i'
                    && data[i + 3] == (byte)'t'
                    && data[i + 4] == (byte)'y'
                    && data[i + 5] == (byte)'F'
                    && data[i + 6] == (byte)'S'
                    && data[i + 7] == 0)
                {
                    return i;
                }
            }
            return -1;
        }

        private static int FindNextZstdMagic(byte[] data, int offset)
        {
            for (var i = offset; i <= data.Length - 4; i++)
            {
                if (IsZstdMagic(data, i))
                {
                    return i;
                }
            }
            return -1;
        }

        private static int FindNextFrameBoundary(byte[] data, int offset)
        {
            var nextUnityFs = FindNextUnityFsSignature(data, offset);
            var nextZstd = FindNextZstdMagic(data, offset);
            if (nextUnityFs < 0)
            {
                return nextZstd;
            }
            if (nextZstd < 0)
            {
                return nextUnityFs;
            }
            return Math.Min(nextUnityFs, nextZstd);
        }

        private static bool LooksLikeSerializedFile(byte[] data)
        {
            if (data.Length < 20)
            {
                return false;
            }

            long fileSize = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4, 4));
            long dataOffset = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(12, 4));
            var version = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8, 4));
            if (version >= (uint)SerializedFileFormatVersion.LargeFilesSupport)
            {
                if (data.Length < 48)
                {
                    return false;
                }
                fileSize = BinaryPrimitives.ReadInt64BigEndian(data.AsSpan(24, 8));
                dataOffset = BinaryPrimitives.ReadInt64BigEndian(data.AsSpan(32, 8));
            }

            return fileSize == data.Length && dataOffset <= data.Length;
        }

        private static byte[] LoadUnityZstdDictionary()
        {
            using var stream = typeof(BundleFile).Assembly.GetManifestResourceStream(UnityZstdDictionaryResourceName);
            if (stream == null)
            {
                throw new InvalidDataException($"Embedded Unity Zstd dictionary resource '{UnityZstdDictionaryResourceName}' was not found.");
            }

            using var memoryStream = new MemoryStream();
            stream.CopyTo(memoryStream);
            return memoryStream.ToArray();
        }

        private void ReadHeaderAndBlocksInfo(EndianBinaryReader reader)
        {
            if (m_Header.version >= 4)
            {
                var hash = reader.ReadBytes(16);
                var crc = reader.ReadUInt32();
            }
            var minimumStreamedBytes = reader.ReadUInt32();
            m_Header.size = reader.ReadUInt32();
            var numberOfLevelsToDownloadBeforeStreaming = reader.ReadUInt32();
            var levelCount = reader.ReadInt32();
            m_BlocksInfo = new StorageBlock[1];
            for (int i = 0; i < levelCount; i++)
            {
                var storageBlock = new StorageBlock()
                {
                    compressedSize = reader.ReadUInt32(),
                    uncompressedSize = reader.ReadUInt32(),
                };
                if (i == levelCount - 1)
                {
                    m_BlocksInfo[0] = storageBlock;
                }
            }
            if (m_Header.version >= 2)
            {
                var completeFileSize = reader.ReadUInt32();
            }
            if (m_Header.version >= 3)
            {
                var fileInfoHeaderSize = reader.ReadUInt32();
            }
            reader.Position = m_Header.size;
        }

        private Stream CreateBlocksStream(string path)
        {
            Stream blocksStream;
            var uncompressedSizeSum = m_BlocksInfo.Sum(x => x.uncompressedSize);
            if (uncompressedSizeSum >= int.MaxValue)
            {
                /*var memoryMappedFile = MemoryMappedFile.CreateNew(null, uncompressedSizeSum);
                assetsDataStream = memoryMappedFile.CreateViewStream();*/
                blocksStream = new FileStream(path + ".temp", FileMode.Create, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
            }
            else
            {
                blocksStream = new MemoryStream((int)uncompressedSizeSum);
            }
            return blocksStream;
        }

        private void ReadBlocksAndDirectory(EndianBinaryReader reader, Stream blocksStream)
        {
            var isCompressed = m_Header.signature == "UnityWeb";
            foreach (var blockInfo in m_BlocksInfo)
            {
                var uncompressedBytes = reader.ReadBytes((int)blockInfo.compressedSize);
                if (isCompressed)
                {
                    using (var memoryStream = new MemoryStream(uncompressedBytes))
                    {
                        using (var decompressStream = SevenZipHelper.StreamDecompress(memoryStream))
                        {
                            uncompressedBytes = decompressStream.ToArray();
                        }
                    }
                }
                blocksStream.Write(uncompressedBytes, 0, uncompressedBytes.Length);
            }
            blocksStream.Position = 0;
            var blocksReader = new EndianBinaryReader(blocksStream);
            var nodesCount = blocksReader.ReadInt32();
            m_DirectoryInfo = new Node[nodesCount];
            for (int i = 0; i < nodesCount; i++)
            {
                m_DirectoryInfo[i] = new Node
                {
                    path = blocksReader.ReadStringToNull(),
                    offset = blocksReader.ReadUInt32(),
                    size = blocksReader.ReadUInt32()
                };
            }
        }

        public void ReadFiles(Stream blocksStream, string path)
        {
            fileList = new StreamFile[m_DirectoryInfo.Length];
            for (int i = 0; i < m_DirectoryInfo.Length; i++)
            {
                var node = m_DirectoryInfo[i];
                var file = new StreamFile();
                fileList[i] = file;
                file.path = node.path;
                file.fileName = Path.GetFileName(node.path);
                if (node.size >= int.MaxValue)
                {
                    /*var memoryMappedFile = MemoryMappedFile.CreateNew(null, entryinfo_size);
                    file.stream = memoryMappedFile.CreateViewStream();*/
                    var extractPath = path + "_unpacked" + Path.DirectorySeparatorChar;
                    Directory.CreateDirectory(extractPath);
                    file.stream = new FileStream(extractPath + file.fileName, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite);
                }
                else
                {
                    file.stream = new MemoryStream((int)node.size);
                }
                blocksStream.Position = node.offset;
                blocksStream.CopyTo(file.stream, node.size);
                file.stream.Position = 0;
            }
        }

        private void ReadHeader(EndianBinaryReader reader)
        {
            m_Header.size = reader.ReadInt64();
            m_Header.compressedBlocksInfoSize = reader.ReadUInt32();
            m_Header.uncompressedBlocksInfoSize = reader.ReadUInt32();
            m_Header.flags = (ArchiveFlags)reader.ReadUInt32();
            if (m_Header.signature != "UnityFS")
            {
                reader.ReadByte();
            }
        }

        private void ReadBlocksInfoAndDirectory(EndianBinaryReader reader)
        {
            byte[] blocksInfoBytes;
            if (m_Header.version >= 7)
            {
                reader.AlignStream(16);
            }
            if ((m_Header.flags & ArchiveFlags.BlocksInfoAtTheEnd) != 0)
            {
                var position = reader.Position;
                reader.Position = reader.BaseStream.Length - m_Header.compressedBlocksInfoSize;
                blocksInfoBytes = reader.ReadBytes((int)m_Header.compressedBlocksInfoSize);
                reader.Position = position;
            }
            else //0x40 BlocksAndDirectoryInfoCombined
            {
                blocksInfoBytes = reader.ReadBytes((int)m_Header.compressedBlocksInfoSize);
            }
            MemoryStream blocksInfoUncompresseddStream;
            var uncompressedSize = m_Header.uncompressedBlocksInfoSize;
            var compressionType = (CompressionType)(m_Header.flags & ArchiveFlags.CompressionTypeMask);
            switch (compressionType)
            {
                case CompressionType.None:
                    {
                        blocksInfoUncompresseddStream = new MemoryStream(blocksInfoBytes);
                        break;
                    }
                case CompressionType.Lzma:
                    {
                        blocksInfoUncompresseddStream = new MemoryStream((int)(uncompressedSize));
                        using (var blocksInfoCompressedStream = new MemoryStream(blocksInfoBytes))
                        {
                            SevenZipHelper.StreamDecompress(blocksInfoCompressedStream, blocksInfoUncompresseddStream, m_Header.compressedBlocksInfoSize, m_Header.uncompressedBlocksInfoSize);
                        }
                        blocksInfoUncompresseddStream.Position = 0;
                        break;
                    }
                case CompressionType.Lz4:
                case CompressionType.Lz4HC:
                    {
                        var uncompressedBytes = new byte[uncompressedSize];
                        var numWrite = LZ4Codec.Decode(blocksInfoBytes, uncompressedBytes);
                        if (numWrite != uncompressedSize)
                        {
                            throw new IOException($"Lz4 decompression error, write {numWrite} bytes but expected {uncompressedSize} bytes");
                        }
                        blocksInfoUncompresseddStream = new MemoryStream(uncompressedBytes);
                        break;
                    }
                default:
                    throw new IOException($"Unsupported compression type {compressionType}");
            }
            using (var blocksInfoReader = new EndianBinaryReader(blocksInfoUncompresseddStream))
            {
                var uncompressedDataHash = blocksInfoReader.ReadBytes(16);
                var blocksInfoCount = blocksInfoReader.ReadInt32();
                m_BlocksInfo = new StorageBlock[blocksInfoCount];
                for (int i = 0; i < blocksInfoCount; i++)
                {
                    m_BlocksInfo[i] = new StorageBlock
                    {
                        uncompressedSize = blocksInfoReader.ReadUInt32(),
                        compressedSize = blocksInfoReader.ReadUInt32(),
                        flags = (StorageBlockFlags)blocksInfoReader.ReadUInt16()
                    };
                }

                var nodesCount = blocksInfoReader.ReadInt32();
                m_DirectoryInfo = new Node[nodesCount];
                for (int i = 0; i < nodesCount; i++)
                {
                    m_DirectoryInfo[i] = new Node
                    {
                        offset = blocksInfoReader.ReadInt64(),
                        size = blocksInfoReader.ReadInt64(),
                        flags = blocksInfoReader.ReadUInt32(),
                        path = blocksInfoReader.ReadStringToNull(),
                    };
                }
            }
            if ((m_Header.flags & ArchiveFlags.BlockInfoNeedPaddingAtStart) != 0)
            {
                reader.AlignStream(16);
            }
        }

        private void ReadBlocks(EndianBinaryReader reader, Stream blocksStream)
        {
            foreach (var blockInfo in m_BlocksInfo)
            {
                var compressionType = (CompressionType)(blockInfo.flags & StorageBlockFlags.CompressionTypeMask);
                switch (compressionType)
                {
                    case CompressionType.None:
                        {
                            reader.BaseStream.CopyTo(blocksStream, blockInfo.compressedSize);
                            break;
                        }
                    case CompressionType.Lzma:
                        {
                            SevenZipHelper.StreamDecompress(reader.BaseStream, blocksStream, blockInfo.compressedSize, blockInfo.uncompressedSize);
                            break;
                        }
                    case CompressionType.Lz4:
                    case CompressionType.Lz4HC:
                        {
                            var compressedSize = (int)blockInfo.compressedSize;
                            var compressedBytes = BigArrayPool<byte>.Shared.Rent(compressedSize);
                            reader.Read(compressedBytes, 0, compressedSize);
                            var uncompressedSize = (int)blockInfo.uncompressedSize;
                            var uncompressedBytes = BigArrayPool<byte>.Shared.Rent(uncompressedSize);
                            var numWrite = LZ4Codec.Decode(compressedBytes, 0, compressedSize, uncompressedBytes, 0, uncompressedSize);
                            if (numWrite != uncompressedSize)
                            {
                                throw new IOException($"Lz4 decompression error, write {numWrite} bytes but expected {uncompressedSize} bytes");
                            }
                            blocksStream.Write(uncompressedBytes, 0, uncompressedSize);
                            BigArrayPool<byte>.Shared.Return(compressedBytes);
                            BigArrayPool<byte>.Shared.Return(uncompressedBytes);
                            break;
                        }
                    default:
                        throw new IOException($"Unsupported compression type {compressionType}");
                }
            }
            blocksStream.Position = 0;
        }
    }
}
