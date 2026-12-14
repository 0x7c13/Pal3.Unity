// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.DataLoader
{
    using System;
    using System.Buffers;
    using System.Buffers.Binary;
    using System.IO;
    using Core.Abstraction;
    using Core.Implementation;
    using Pal3.Core.DataReader.Tga;

    public sealed class TgaTextureLoader : ITextureLoader
    {
        public ITextureDataSource Load(byte[] data, out bool hasAlphaChannel) => Load(data, data.Length, out hasAlphaChannel);

        public ITextureDataSource Load(byte[] data, int length, out bool hasAlphaChannel)
        {
            ReadOnlySpan<byte> payload = data.AsSpan(0, length);
            if (payload.Length < 18)
                throw new InvalidDataException("Truncated TGA header.");
            int width = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(12));
            int height = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(14));
            byte bitDepth = payload[16];
            if (bitDepth is not (24 or 32) || width == 0 || height == 0 ||
                (long)width * height * (bitDepth / 8) > payload.Length - 18)
                throw new InvalidDataException("Invalid or incomplete TGA image.");

            byte[] rgba = ArrayPool<byte>.Shared.Rent(checked(width * height * 4));
            try
            {
                if (bitDepth == 24)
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
