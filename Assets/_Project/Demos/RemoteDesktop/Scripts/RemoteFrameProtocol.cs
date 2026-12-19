using System;
using System.IO;

namespace CardboardXR.Demos.RemoteDesktop
{
    // A JPEG preceded by its four-byte, unsigned, big-endian length.
    public static class RemoteFrameProtocol
    {
        public const int k_MaxFrameLength = 16 * 1024 * 1024;
        const int k_LengthPrefixSize = 4;

        public static byte[] ReadFrame(Stream stream)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));

            var prefix = new byte[k_LengthPrefixSize];
            ReadExactly(stream, prefix, prefix.Length);
            var length = ((uint)prefix[0] << 24) | ((uint)prefix[1] << 16) | ((uint)prefix[2] << 8) | prefix[3];
            if (length == 0 || length > k_MaxFrameLength)
                throw new InvalidDataException($"Invalid JPEG frame length {length}");

            var frame = new byte[(int)length];
            ReadExactly(stream, frame, frame.Length);
            return frame;
        }

        public static void WriteFrame(Stream stream, byte[] frame)
        {
            if (stream == null)
                throw new ArgumentNullException(nameof(stream));
            if (frame == null)
                throw new ArgumentNullException(nameof(frame));
            if (frame.Length == 0 || frame.Length > k_MaxFrameLength)
                throw new InvalidDataException($"Invalid JPEG frame length {frame.Length}");

            var length = (uint)frame.Length;
            stream.WriteByte((byte)(length >> 24));
            stream.WriteByte((byte)(length >> 16));
            stream.WriteByte((byte)(length >> 8));
            stream.WriteByte((byte)length);
            stream.Write(frame, 0, frame.Length);
        }

        static void ReadExactly(Stream stream, byte[] buffer, int length)
        {
            var offset = 0;
            while (offset < length)
            {
                var read = stream.Read(buffer, offset, length - offset);
                if (read == 0)
                    throw new EndOfStreamException("The JPEG frame ended before its declared length");
                offset += read;
            }
        }
    }
}
