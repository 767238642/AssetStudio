using System;

namespace AssetStudio
{
    public sealed class AssetBundleLoadOptions
    {
        public AssetBundleLoadOptions(string path, uint crc = 0, long offset = 0)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path is required.", nameof(path));
            if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset), "Offset must be zero or greater.");

            Path = path;
            Crc = crc;
            Offset = offset;
        }

        public string Path { get; }
        public uint Crc { get; }
        public long Offset { get; }
    }
}
