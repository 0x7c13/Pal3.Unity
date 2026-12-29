// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Tests
{
    using System;
    using System.IO;
    using DataReader.Dxt;
    using NUnit.Framework;

    public sealed class DxtImageTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void PaletteOrderAndAlphaSurviveAnOddOffsetAndACroppedLastRow(bool explicitAlpha)
        {
            // Blue before red selects three colors and transparency only in DXT1.
            byte[] data = { 99, 0x10, 0x32, 0x54, 0x76, 0x98, 0xba, 0xdc, 0xfe, 31, 0, 0, 248, 0xe4, 0xe4, 0xe4, 0xe4 };
            byte[] pixels = new byte[52];
            pixels[48] = 123;
            if (explicitAlpha)
                Dxt3Decoder.ToRgba32(data, 4, 3, pixels, 1);
            else
                Dxt1Decoder.ToRgba32(data, 4, 3, pixels, 9);
            byte[] expected = explicitAlpha
                ? new byte[] { 0, 0, 255, 136, 255, 0, 0, 153, 85, 0, 170, 170, 170, 0, 85, 187 }
                : new byte[] { 0, 0, 255, 255, 255, 0, 0, 255, 127, 0, 127, 255, 0, 0, 0, 0 };
            Assert.That(new ArraySegment<byte>(pixels, 32, 16), Is.EqualTo(expected));
            Assert.That(pixels[48], Is.EqualTo(123));
        }

        [TestCase(0, 0)] // Magic
        [TestCase(4, 120)] // Header size
        [TestCase(76, 28)] // Pixel format size
        [TestCase(80, 0)] // Missing FourCC flag
        [TestCase(84, 0)] // Unsupported encoding
        [TestCase(16, 0)] // Width
        [TestCase(12, -1)] // Height
        [TestCase(28, 4)] // Too many mips for 4x4
        [TestCase(24, 2)] // Volume depth
        [TestCase(112, 512)] // Cubemap caps
        public void InvalidHeaderIsRejectedBeforeDecoding(int offset, int value)
        {
            byte[] data = CreateDds(1);
            WriteInt(data, offset, value);
            Assert.Throws<InvalidDataException>(() => new DxtImage(data));
        }

        [TestCase(0)]
        [TestCase(127)]
        [TestCase(128)]
        [TestCase(143)]
        public void TruncatedHeaderOrBaseLevelIsRejected(int length)
        {
            byte[] data = CreateDds(1);
            Array.Resize(ref data, length);
            Assert.Throws<InvalidDataException>(() => new DxtImage(data));
        }

        [Test]
        public void TruncatedLaterMipIsRejected()
        {
            byte[] data = CreateDds(2);
            Array.Resize(ref data, data.Length - 1);
            Assert.Throws<InvalidDataException>(() => new DxtImage(data));
        }

        [Test]
        public void ValidMipLayoutDecodesOnlyTheRequestedLevel()
        {
            byte[] data = CreateDds(2);
            for (int i = 128; i < 136; i++) data[i] = 255;
            var image = new DxtImage(data);
            Assert.That(image.MipCount, Is.EqualTo(2));
            Assert.That(image.GetOffset(1), Is.EqualTo(144));
            Assert.That(image.GetWidth(1), Is.EqualTo(2));
            Assert.That(image.GetHeight(1), Is.EqualTo(2));
            byte[] pixels = new byte[2 * 2 * 4];
            image.Decode(1, pixels);
            Assert.That(pixels[3], Is.Zero);
            Assert.That(image.GetPixel(0, 0).a, Is.EqualTo(255));
        }

        [Test]
        public void OpaqueDxt3GuaranteeChecksAllMipsWithoutChangingLegacyAlphaPolicy()
        {
            byte[] data = CreateDds(2);
            for (int mip = 0; mip < 2; mip++)
                for (int index = 0; index < 8; index++)
                    data[128 + mip * 16 + index] = 255;
            var opaque = new DxtImage(data);
            Assert.That(opaque.IsFullyOpaque, Is.True);
            Assert.That(opaque.HasTransparency, Is.True, "Keep the existing mip/upload policy for DXT3.");
            data[144] = 254;
            Assert.That(new DxtImage(data).IsFullyOpaque, Is.False, "A later mip's alpha must retain the blend draw.");
        }

        [Test]
        public void Dxt1LaterMipTransparencyCannotBeClassifiedAsFullyOpaque()
        {
            byte[] data = CreateDds(2);
            WriteInt(data, 84, 0x31545844);
            var opaque = new DxtImage(data);
            Assert.That(opaque.IsFullyOpaque, Is.True);
            data[140] = 3;
            var transparentMip = new DxtImage(data);
            Assert.That(transparentMip.HasTransparency, Is.False, "Legacy base-level coverage remains unchanged.");
            Assert.That(transparentMip.IsFullyOpaque, Is.False);
        }

        private static byte[] CreateDds(int mips)
        {
            byte[] data = new byte[128 + mips * 16];
            WriteInt(data, 0, 0x20534444);
            WriteInt(data, 4, 124);
            WriteInt(data, 12, 4);
            WriteInt(data, 16, 4);
            WriteInt(data, 28, mips);
            WriteInt(data, 76, 32);
            WriteInt(data, 80, 4);
            WriteInt(data, 84, 0x33545844); // DXT3
            return data;
        }

        private static void WriteInt(byte[] data, int offset, int value) =>
            Buffer.BlockCopy(BitConverter.GetBytes(value), 0, data, offset, 4);
    }
}
