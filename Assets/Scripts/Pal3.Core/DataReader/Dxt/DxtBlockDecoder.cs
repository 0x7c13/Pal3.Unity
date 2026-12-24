// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Dxt
{
    using System;
    using Utilities;

    internal static class DxtBlockDecoder
    {
        internal static unsafe void Decode(byte[] data, int width, int height, byte[] buffer, int sourceOffset, bool explicitAlpha)
        {
            if (width <= 0 || height <= 0 || buffer == null || (long)width * height > buffer.Length / 4)
                throw new ArgumentException("buffer is null or too small");

            int stride = explicitAlpha ? 16 : 8;
            if (sourceOffset < 0 || data == null ||
                sourceOffset + ((width + 3L) / 4) * ((height + 3L) / 4) * stride > data.Length)
                throw new ArgumentException("DXT source data is too small");

            // Each 4x4 block uses a single palette. Pack its four entries once,
            // then write whole RGBA pixels in the original scanline order.
            uint* palette = stackalloc uint[4];
            fixed (byte* start = &data[sourceOffset], destination = buffer)
            {
                byte* block = start;
                for (int y = 0; y < height; y += 4)
                {
                    int rows = Math.Min(4, height - y);
                    for (int x = 0; x < width; x += 4, block += stride)
                    {
                        byte* colors = block + stride - 8;
                        FillPalette(colors, palette, explicitAlpha);
                        int columns = Math.Min(4, width - x);
                        for (int row = 0; row < rows; row++)
                        {
                            uint* output = (uint*)destination + (y + row) * width + x;
                            int indices = colors[4 + row];
                            if (explicitAlpha)
                            {
                                int alpha = block[row * 2] | (block[row * 2 + 1] << 8);
                                for (int column = 0; column < columns; column++)
                                {
                                    output[column] = palette[indices & 3] | ((uint)(alpha & 15) * 0x11000000u);
                                    indices >>= 2;
                                    alpha >>= 4;
                                }
                            }
                            else
                            {
                                for (int column = 0; column < columns; column++)
                                {
                                    output[column] = palette[indices & 3];
                                    indices >>= 2;
                                }
                            }
                        }
                    }
                }
            }
        }

        private static unsafe void FillPalette(byte* colors, uint* palette, bool explicitAlpha)
        {
            ushort first = (ushort)(colors[0] | (colors[1] << 8));
            ushort second = (ushort)(colors[2] | (colors[3] << 8));
            CoreUtility.Rgb565ToRgb888(first, out byte r0, out byte g0, out byte b0);
            CoreUtility.Rgb565ToRgb888(second, out byte r1, out byte g1, out byte b1);
            uint alpha = explicitAlpha ? 0 : 0xff000000u;
            palette[0] = Pack(r0, g0, b0) | alpha;
            palette[1] = Pack(r1, g1, b1) | alpha;
            if (explicitAlpha || first > second)
            {
                palette[2] = Pack((2 * r0 + r1) / 3, (2 * g0 + g1) / 3, (2 * b0 + b1) / 3) | alpha;
                palette[3] = Pack((r0 + 2 * r1) / 3, (g0 + 2 * g1) / 3, (b0 + 2 * b1) / 3) | alpha;
            }
            else
            {
                palette[2] = Pack((r0 + r1) / 2, (g0 + g1) / 2, (b0 + b1) / 2) | alpha;
                palette[3] = 0;
            }
        }

        private static uint Pack(int red, int green, int blue) => (uint)(red | (green << 8) | (blue << 16));
    }
}
