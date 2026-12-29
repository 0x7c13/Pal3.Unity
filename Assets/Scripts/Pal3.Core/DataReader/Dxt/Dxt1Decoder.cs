// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Dxt
{
    public static class Dxt1Decoder
    {
        private const int HeaderSize = 128;

        public static byte[] ToRgba32(byte[] data, int width, int height)
        {
            byte[] buffer = new byte[checked(width * height * 4)];
            ToRgba32(data, width, height, buffer);
            return buffer;
        }

        public static void ToRgba32(byte[] data, int width, int height, byte[] buffer, int sourceOffset = HeaderSize)
        {
            DxtBlockDecoder.Decode(data, width, height, buffer, sourceOffset, explicitAlpha: false);
        }
    }
}
