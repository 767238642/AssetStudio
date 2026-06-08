using System;
using System.IO;
using Xunit;

namespace AssetStudio.Tests
{
    public class AssetBundleInfoReaderTests
    {
        [Fact]
        public void RejectsMissingPath()
        {
            Assert.Throws<ArgumentException>(() => AssetBundleInfoReader.ReadFromFileInternal("", 0, 0));
        }

        [Fact]
        public void RejectsNegativeOffset()
        {
            var path = Path.GetTempFileName();
            try
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => AssetBundleInfoReader.ReadFromFileInternal(path, 0, -1));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void RejectsMissingFile()
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ab");

            Assert.Throws<FileNotFoundException>(() => AssetBundleInfoReader.ReadFromFileInternal(path, 0, 0));
        }

        [Fact]
        public void RejectsCrcMismatchBeforeParsing()
        {
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });

                Assert.Throws<InvalidDataException>(() => AssetBundleInfoReader.ReadFromFileInternal(path, 1, 0));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void ReadsLocalAb01860SampleWhenPresent()
        {
            var samplePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "AssetBundle", "ab_0_1860.ab"));
            if (!File.Exists(samplePath))
            {
                return;
            }

            var result = AssetBundleInfoReader.ReadFromFileInternal(samplePath, 0, 0);

            Assert.Equal("UnityFS", result.Header.Signature);
            Assert.Equal(6u, result.Header.Version);
            Assert.NotEmpty(result.Streams);
            Assert.NotEmpty(result.SerializedFiles);
            Assert.NotEmpty(result.Objects);
        }
    }
}
