// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Bink.Tests
{
    using System;
    using System.IO;
    using System.Text;
    using Core.DataReader.Bink;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using NUnit.Framework;

    public sealed class BinkUnitTests
    {
        [Test]
        public void CpkSubStreamClampsBoundsAndSupportsAllSeekOrigins()
        {
            byte[] backing = Encoding.ASCII.GetBytes("0123456789ABCDEFGH");
            using var ms = new MemoryStream(backing);
            using var sub = new CpkSubStream(ms, baseOffset: 4, length: 8, leaveOpen: true);

            Assert.That(sub.CanRead, Is.True);
            Assert.That(sub.CanSeek, Is.True);
            Assert.That(sub.CanWrite, Is.False);
            Assert.That(sub.Length, Is.EqualTo(8));

            byte[] buf = new byte[4];
            Assert.That(sub.Read(buf, 0, 4), Is.EqualTo(4));
            Assert.That(Encoding.ASCII.GetString(buf), Is.EqualTo("4567"));
            Assert.That(sub.Position, Is.EqualTo(4));

            Assert.That(sub.Seek(-2, SeekOrigin.End), Is.EqualTo(6));
            byte[] tail = new byte[10];
            Assert.That(sub.Read(tail, 0, 10), Is.EqualTo(2));
            Assert.That(Encoding.ASCII.GetString(tail, 0, 2), Is.EqualTo("AB"));
            Assert.That(sub.Read(tail, 0, 10), Is.EqualTo(0));

            Assert.That(sub.Seek(1, SeekOrigin.Begin), Is.EqualTo(1));
            Assert.That(sub.Seek(2, SeekOrigin.Current), Is.EqualTo(3));
            Assert.That(sub.ReadByte(), Is.EqualTo((int)'7'));

            Assert.Throws<IOException>(() => sub.Seek(-1, SeekOrigin.Begin));
        }

        [Test]
        public void PcmRingBufferHandlesWrapAroundCorrectly()
        {
            var ring = new PcmRingBuffer(6);
            float[] input1 = { 1f, 2f, 3f, 4f };
            Assert.That(ring.Write(input1), Is.EqualTo(4));
            Assert.That(ring.AvailableRead, Is.EqualTo(4));

            float[] out1 = new float[2];
            Assert.That(ring.Read(out1), Is.EqualTo(2));
            Assert.That(out1, Is.EqualTo(new[] { 1f, 2f }));

            // Now 2 used, 4 free; write 5 -> clamps to 4 and wraps around
            float[] input2 = { 5f, 6f, 7f, 8f, 9f };
            Assert.That(ring.Write(input2), Is.EqualTo(4));
            Assert.That(ring.AvailableRead, Is.EqualTo(6));

            float[] out2 = new float[6];
            Assert.That(ring.Read(out2), Is.EqualTo(6));
            Assert.That(out2, Is.EqualTo(new[] { 3f, 4f, 5f, 6f, 7f, 8f }));
            Assert.That(ring.AvailableRead, Is.EqualTo(0));
        }
    }
}
