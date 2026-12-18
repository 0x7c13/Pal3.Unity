// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.DataLoader
{
    using System.Buffers;
    using Core.Abstraction;
    using Core.Implementation;
    using Pal3.Core.DataReader.Tga;

    public sealed class TgaTextureLoader : ITextureLoader
    {
        public ITextureDataSource Load(byte[] data, out bool hasAlphaChannel) => Load(data, data.Length, out hasAlphaChannel);

        public ITextureDataSource Load(byte[] data, int length, out bool hasAlphaChannel)
        {
            var (width, height, stride, _) = TgaDecoder.ReadHeader(data, length);
            byte[] rgba = ArrayPool<byte>.Shared.Rent(checked(width * height * 4));
            try
            {
                if (stride == 3)
                {
                    hasAlphaChannel = false;
                    TgaDecoder.Decode24BitDataToRgba32(data, width, height, rgba);
                }
                else
                    TgaDecoder.Decode32BitDataToRgba32(data, width, height, rgba, out hasAlphaChannel);
                return Rgba32TextureDataSource.TakePooledBuffer(width, height, rgba, hasTransparency: true);
            }
            catch
            {
                ArrayPool<byte>.Shared.Return(rgba);
                throw;
            }
        }
    }
}
