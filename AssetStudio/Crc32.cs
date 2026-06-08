using System;
using System.IO;
using SevenZip;

namespace AssetStudio
{
    internal static class Crc32
    {
        public static uint Compute(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (!stream.CanRead) throw new ArgumentException("Stream must be readable.", nameof(stream));

            var restorePosition = stream.CanSeek ? stream.Position : -1;
            var crc = new CRC();
            var buffer = BigArrayPool<byte>.Shared.Rent(128 * 1024);

            try
            {
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    crc.Update(buffer, 0, (uint)read);
                }
                return crc.GetDigest();
            }
            finally
            {
                BigArrayPool<byte>.Shared.Return(buffer);
                if (restorePosition >= 0)
                {
                    stream.Position = restorePosition;
                }
            }
        }
    }
}
