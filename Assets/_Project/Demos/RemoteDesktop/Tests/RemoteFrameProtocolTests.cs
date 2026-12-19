using System;
using System.IO;
using CardboardXR.Demos.RemoteDesktop;
using NUnit.Framework;

namespace CardboardXR.Demos.RemoteDesktop.Tests
{
    public class RemoteFrameProtocolTests
    {
        [Test]
        public void FrameRoundTripsWithBigEndianLength()
        {
            var frame = new byte[] { 0xff, 0xd8, 0x12, 0xff, 0xd9 };
            using var stream = new MemoryStream();
            RemoteFrameProtocol.WriteFrame(stream, frame);
            var bytes = stream.ToArray();
            CollectionAssert.AreEqual(new byte[] { 0, 0, 0, 5 }, new[] { bytes[0], bytes[1], bytes[2], bytes[3] });
            stream.Position = 0;
            CollectionAssert.AreEqual(frame, RemoteFrameProtocol.ReadFrame(stream));
        }

        [Test]
        public void ReadsPrefixAndPayloadAcrossPartialReads()
        {
            using var source = new MemoryStream();
            RemoteFrameProtocol.WriteFrame(source, new byte[] { 1, 2, 3, 4, 5 });
            source.Position = 0;
            using var stream = new ChunkedReadStream(source, 2);

            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4, 5 }, RemoteFrameProtocol.ReadFrame(stream));
        }

        [Test]
        public void ReadsBackToBackFramesSeparately()
        {
            using var stream = new MemoryStream();
            RemoteFrameProtocol.WriteFrame(stream, new byte[] { 1, 2 });
            RemoteFrameProtocol.WriteFrame(stream, new byte[] { 3, 4, 5 });
            stream.Position = 0;

            CollectionAssert.AreEqual(new byte[] { 1, 2 }, RemoteFrameProtocol.ReadFrame(stream));
            CollectionAssert.AreEqual(new byte[] { 3, 4, 5 }, RemoteFrameProtocol.ReadFrame(stream));
        }

        [TestCase(0, 0, 0, 0)]
        [TestCase(1, 0, 0, 1)]
        public void RejectsInvalidLengths(int a, int b, int c, int d)
        {
            using var stream = new MemoryStream(new[] { (byte)a, (byte)b, (byte)c, (byte)d });
            Assert.Throws<InvalidDataException>(() => RemoteFrameProtocol.ReadFrame(stream));
        }

        [Test]
        public void RejectsTruncatedFrame()
        {
            using var stream = new MemoryStream(new byte[] { 0, 0, 0, 2, 0xff });
            Assert.Throws<EndOfStreamException>(() => RemoteFrameProtocol.ReadFrame(stream));
        }

        sealed class ChunkedReadStream : Stream
        {
            readonly Stream m_Source;
            readonly int m_MaxRead;

            public ChunkedReadStream(Stream source, int maxRead)
            {
                m_Source = source;
                m_MaxRead = maxRead;
            }

            public override bool CanRead => m_Source.CanRead;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => m_Source.Length;
            public override long Position { get => m_Source.Position; set => throw new NotSupportedException(); }

            public override int Read(byte[] buffer, int offset, int count) => m_Source.Read(buffer, offset, Math.Min(count, m_MaxRead));
            public override void Flush() => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
