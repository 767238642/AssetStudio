using System.IO;
using Xunit;

namespace AssetStudio.Tests
{
    public class OffsetStreamTests
    {
        [Fact]
        public void LengthAndPositionAreRelativeToOffset()
        {
            using var inner = new MemoryStream(new byte[] { 1, 2, 3, 4, 5 });
            using var stream = new OffsetStream(inner, 2);

            Assert.Equal(3, stream.Length);
            Assert.Equal(0, stream.Position);
            Assert.Equal(3, stream.ReadByte());
            Assert.Equal(1, stream.Position);
        }

        [Fact]
        public void SeekCannotMoveBeforeExposedStart()
        {
            using var inner = new MemoryStream(new byte[] { 1, 2, 3, 4, 5 });
            using var stream = new OffsetStream(inner, 2);

            Assert.Throws<IOException>(() =>
            {
                stream.Seek(-1, SeekOrigin.Begin);
            });
        }
    }
}
