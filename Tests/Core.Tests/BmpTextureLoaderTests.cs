// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Tests
{
    using System;
    using System.Buffers.Binary;
    using Engine.Core.Abstraction;
    using Engine.DataLoader;
    using NUnit.Framework;

    public sealed class BmpTextureLoaderTests
    {
        [Test]
        public void BgrRowsKeepTheirColorsAndBottomUpOrder()
        {
            // 24-bit rows have three padding bytes at this width.
            byte[] file = Bmp24(3, 2,
            [
                0, 0, 255, 0, 255, 0, 255, 0, 0, 91, 92, 93,
                3, 2, 1, 6, 5, 4, 9, 8, 7, 94, 95, 96
            ]);
            byte[] expected =
            [
                255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255,
                1, 2, 3, 255, 4, 5, 6, 255, 7, 8, 9, 255
            ];

            using var data = new BmpTextureLoader().Load(file, out bool hasAlpha);
            Assert.That((data.Width, data.Height), Is.EqualTo((3, 2)));
            Assert.That(data.Format, Is.EqualTo(TextureDataFormat.Rgba32));
            Assert.That(data.GetMipData(0), Is.EqualTo(expected));
            Assert.That(hasAlpha, Is.False);
            Assert.That(data.IsFullyOpaque, Is.True);
        }

        [Test]
        public void PixelReaderRetainsAlignedRowAfterUploadBufferIsReleased()
        {
            byte[] file = Bmp24(4, 1, [33, 22, 11, 66, 55, 44, 99, 88, 77, 132, 121, 110]);
            ITexturePixelReader reader;
            using (var data = new BmpTextureLoader().Load(file, out _))
            {
                reader = data.CreatePixelReader();
            }

            Assert.That(reader.GetPixel(0, 0), Is.EqualTo(((byte)11, (byte)22, (byte)33, (byte)255)));
            Assert.That(reader.GetPixel(3, 0), Is.EqualTo(((byte)110, (byte)121, (byte)132, (byte)255)));
        }

        private static byte[] Bmp24(int width, int height, byte[] pixels)
        {
            const int offset = 14 + 40;
            byte[] file = new byte[offset + pixels.Length];
            file[0] = (byte)'B';
            file[1] = (byte)'M';
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), offset);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), 40);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(18), width);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(22), height);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(26), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(28), 24);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(34), pixels.Length);
            pixels.CopyTo(file, offset);
            return file;
        }
    }
}
