// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Tga
{
    using System;
    using System.IO;

    public static class TgaDecoder
    {
        private const int TGA_FILE_HEADER_SIZE = 18;

        // The archive may supply a pooled array longer than the actual entry.
        public static (int Width, int Height, int Stride, int Offset) ReadHeader(byte[] data, int length)
        {
            if (length < TGA_FILE_HEADER_SIZE || length > data.Length)
                throw new InvalidDataException("Truncated TGA header.");
            if (data[1] != 0 || data[2] != 2 || data[16] is not (24 or 32))
                throw new InvalidDataException("Only uncompressed true-color 24/32-bit TGA images are supported.");
            int width = data[12] | data[13] << 8;
            int height = data[14] | data[15] << 8;
            int stride = data[16] / 8;
            int offset = TGA_FILE_HEADER_SIZE + data[0];
            if (width == 0 || height == 0 || width > 16384 || height > 16384 ||
                width * height > 32 * 1024 * 1024 || length < offset + width * height * stride)
                throw new InvalidDataException("Invalid or incomplete TGA image.");
            return (width, height, stride, offset);
        }

        public static byte[] Decode24BitDataToRgba32(byte[] data,
            int width,
            int height)
        {
            byte[] buffer = new byte[checked(width * height * 4)];
            Decode24BitDataToRgba32(data, width, height, buffer);
            return buffer;
        }

        public static void Decode24BitDataToRgba32(byte[] data, int width, int height, byte[] buffer) =>
            Decode(data, width, height, 3, buffer, out _);

        public static byte[] Decode32BitDataToRgba32(byte[] data,
            int width,
            int height,
            out bool hasAlphaChannel)
        {
            byte[] buffer = new byte[checked(width * height * 4)];
            Decode32BitDataToRgba32(data, width, height, buffer, out hasAlphaChannel);
            return buffer;
        }

        public static void Decode32BitDataToRgba32(byte[] data, int width, int height, byte[] buffer, out bool hasAlphaChannel) =>
            Decode(data, width, height, 4, buffer, out hasAlphaChannel);

        private static unsafe void Decode(byte[] data, int width, int height, int stride, byte[] buffer, out bool hasAlphaChannel)
        {
            long pixels = (long)width * height;
            if (width <= 0 || height <= 0 || buffer == null || pixels > buffer.Length / 4)
                throw new ArgumentException("Invalid TGA output buffer or dimensions.");
            if (data.Length < TGA_FILE_HEADER_SIZE || TGA_FILE_HEADER_SIZE + data[0] + pixels * stride > data.Length)
                throw new InvalidDataException("Truncated TGA image.");

            // Decode directly into Unity row order. Do not allocate a second full
            // image just to reverse scanlines or skip the variable-length image ID.
            bool top = (data[17] & 32) != 0;
            bool right = (data[17] & 16) != 0;
            int step = right ? -stride : stride;
            int firstX = right ? width - 1 : 0;
            hasAlphaChannel = false;
            fixed (byte* srcStart = &data[TGA_FILE_HEADER_SIZE + data[0]], dstStart = buffer)
            {
                byte firstAlpha = stride == 4 ? srcStart[3] : (byte)255;
                byte* dst = dstStart;
                for (int y = 0; y < height; y++)
                {
                    int row = top ? height - 1 - y : y;
                    byte* src = srcStart + (row * width + firstX) * stride;
                    for (int x = 0; x < width; x++, src += step, dst += 4)
                    {
                        dst[0] = src[2];
                        dst[1] = src[1];
                        dst[2] = src[0];
                        dst[3] = stride == 4 ? src[3] : (byte)255;
                        hasAlphaChannel |= dst[3] != firstAlpha;
                    }
                }
            }
        }
    }
}
