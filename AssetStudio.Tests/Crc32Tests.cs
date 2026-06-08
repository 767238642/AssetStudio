using System.IO;
using System.Text;
using Xunit;

namespace AssetStudio.Tests
{
    public class Crc32Tests
    {
        [Fact]
        public void ComputesKnownVector()
        {
            using var stream = new MemoryStream(Encoding.ASCII.GetBytes("123456789"));

            var crc = Crc32.Compute(stream);

            Assert.Equal(0xCBF43926u, crc);
        }

        [Fact]
        public void RestoresInputPosition()
        {
            using var stream = new MemoryStream(new byte[] { 0, 1, 2, 3, 4 });
            stream.Position = 2;

            Crc32.Compute(stream);

            Assert.Equal(2, stream.Position);
        }
    }
}
