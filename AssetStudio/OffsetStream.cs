using System;
using System.IO;

namespace AssetStudio
{
    internal sealed class OffsetStream : Stream
    {
        private readonly Stream baseStream;
        private readonly long start;

        public OffsetStream(Stream baseStream, long offset)
        {
            if (baseStream == null) throw new ArgumentNullException(nameof(baseStream));
            if (!baseStream.CanSeek) throw new ArgumentException("Base stream must support seeking.", nameof(baseStream));
            if (offset < 0 || offset > baseStream.Length) throw new ArgumentOutOfRangeException(nameof(offset));

            this.baseStream = baseStream;
            start = offset;
            baseStream.Position = start;
        }

        public override bool CanRead => baseStream.CanRead;
        public override bool CanSeek => baseStream.CanSeek;
        public override bool CanWrite => false;
        public override long Length => baseStream.Length - start;

        public override long Position
        {
            get => baseStream.Position - start;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return baseStream.Read(buffer, offset, count);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var target = origin switch
            {
                SeekOrigin.Begin => start + offset,
                SeekOrigin.Current => baseStream.Position + offset,
                SeekOrigin.End => baseStream.Length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };

            if (target < start)
            {
                throw new IOException("Cannot seek before the AssetBundle offset.");
            }

            return baseStream.Seek(target, SeekOrigin.Begin) - start;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                baseStream.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
