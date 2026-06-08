using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AssetStudio
{
    public static class AssetBundleInfoReader
    {
        public static AssetBundleLoadResult ReadFromFileInternal(string path, uint crc = 0, long offset = 0)
        {
            return ReadFromFileInternal(new AssetBundleLoadOptions(path, crc, offset));
        }

        public static AssetBundleLoadResult ReadFromFileInternal(AssetBundleLoadOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));

            var fullPath = Path.GetFullPath(options.Path);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("AssetBundle file was not found.", fullPath);
            }

            using (var crcStream = OpenOffsetStream(fullPath, options.Offset))
            {
                if (options.Crc != 0 && Crc32.Compute(crcStream) != options.Crc)
                {
                    throw new InvalidDataException("AssetBundle CRC does not match the expected value.");
                }
            }

            var bundleInfo = ReadBundleInfo(fullPath, options.Offset);
            var manager = new AssetsManager();
            using (var loadStream = OpenOffsetStream(fullPath, options.Offset))
            {
                var reader = new FileReader(fullPath, loadStream);
                manager.LoadPreparedFile(reader);
            }

            return BuildResult(fullPath, options, bundleInfo.Header, bundleInfo.Streams, manager);
        }

        private static Stream OpenOffsetStream(string fullPath, long offset)
        {
            var fileStream = File.Open(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return offset == 0 ? fileStream : new OffsetStream(fileStream, offset);
        }

        private static (BundleHeaderInfo Header, IReadOnlyList<BundleStreamInfo> Streams) ReadBundleInfo(string fullPath, long offset)
        {
            using var stream = OpenOffsetStream(fullPath, offset);
            using var reader = new FileReader(fullPath, stream);
            var bundleFile = new BundleFile(reader);
            var header = new BundleHeaderInfo
            {
                Signature = bundleFile.m_Header.signature,
                Version = bundleFile.m_Header.version,
                UnityVersion = bundleFile.m_Header.unityVersion,
                UnityRevision = bundleFile.m_Header.unityRevision,
                Size = bundleFile.m_Header.size,
                Flags = (uint)bundleFile.m_Header.flags
            };

            var streams = bundleFile.fileList.Select(file =>
            {
                var dummyPath = Path.Combine(Path.GetDirectoryName(fullPath), file.fileName);
                using var subReader = new FileReader(dummyPath, file.stream);
                return new BundleStreamInfo
                {
                    Path = file.path,
                    FileName = file.fileName,
                    Size = file.stream.Length,
                    FileType = subReader.FileType
                };
            }).ToArray();

            return (header, streams);
        }

        private static AssetBundleLoadResult BuildResult(string fullPath, AssetBundleLoadOptions options, BundleHeaderInfo header, IReadOnlyList<BundleStreamInfo> streams, AssetsManager manager)
        {
            var objects = manager.assetsFileList
                .SelectMany(file => file.Objects.Select(obj => new AssetObjectSummary
                {
                    SourceFile = file.fileName,
                    PathId = obj.m_PathID,
                    Type = obj.type,
                    Name = obj is NamedObject named ? named.m_Name : string.Empty,
                    ByteSize = obj.byteSize
                }))
                .ToArray();

            var containers = new List<AssetBundleContainerEntry>();
            foreach (var bundle in manager.assetsFileList.SelectMany(file => file.Objects).OfType<AssetBundle>())
            {
                foreach (var item in bundle.m_Container)
                {
                    var info = item.Value;
                    info.asset.TryGet(out Object target);
                    containers.Add(new AssetBundleContainerEntry
                    {
                        ContainerPath = item.Key,
                        PreloadIndex = info.preloadIndex,
                        PreloadSize = info.preloadSize,
                        TargetPathId = info.asset.m_PathID,
                        TargetName = target is NamedObject named ? named.m_Name : string.Empty,
                        TargetType = target?.type
                    });
                }
            }

            return new AssetBundleLoadResult
            {
                SourcePath = fullPath,
                Crc = options.Crc,
                Offset = options.Offset,
                Header = header,
                Streams = streams,
                SerializedFiles = manager.assetsFileList.Select(file => new SerializedFileInfo
                {
                    FileName = file.fileName,
                    UnityVersion = file.unityVersion,
                    ObjectCount = file.Objects.Count
                }).ToArray(),
                Objects = objects,
                Containers = containers
            };
        }
    }
}
