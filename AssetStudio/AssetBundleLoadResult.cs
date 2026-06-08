using System.Collections.Generic;

namespace AssetStudio
{
    public sealed class AssetBundleLoadResult
    {
        public string SourcePath { get; internal set; }
        public uint Crc { get; internal set; }
        public long Offset { get; internal set; }
        public BundleHeaderInfo Header { get; internal set; }
        public IReadOnlyList<BundleStreamInfo> Streams { get; internal set; }
        public IReadOnlyList<SerializedFileInfo> SerializedFiles { get; internal set; }
        public IReadOnlyList<AssetObjectSummary> Objects { get; internal set; }
        public IReadOnlyList<AssetBundleContainerEntry> Containers { get; internal set; }
    }

    public sealed class BundleHeaderInfo
    {
        public string Signature { get; internal set; }
        public uint Version { get; internal set; }
        public string UnityVersion { get; internal set; }
        public string UnityRevision { get; internal set; }
        public long Size { get; internal set; }
        public uint Flags { get; internal set; }
    }

    public sealed class BundleStreamInfo
    {
        public string Path { get; internal set; }
        public string FileName { get; internal set; }
        public long Size { get; internal set; }
        public FileType FileType { get; internal set; }
    }

    public sealed class SerializedFileInfo
    {
        public string FileName { get; internal set; }
        public string UnityVersion { get; internal set; }
        public int ObjectCount { get; internal set; }
    }

    public sealed class AssetObjectSummary
    {
        public string SourceFile { get; internal set; }
        public long PathId { get; internal set; }
        public ClassIDType Type { get; internal set; }
        public string Name { get; internal set; }
        public uint ByteSize { get; internal set; }
    }

    public sealed class AssetBundleContainerEntry
    {
        public string ContainerPath { get; internal set; }
        public int PreloadIndex { get; internal set; }
        public int PreloadSize { get; internal set; }
        public long TargetPathId { get; internal set; }
        public string TargetName { get; internal set; }
        public ClassIDType? TargetType { get; internal set; }
    }
}
