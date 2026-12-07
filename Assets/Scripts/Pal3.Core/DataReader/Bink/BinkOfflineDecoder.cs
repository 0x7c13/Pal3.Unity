// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Bink
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Threading;

    /// <summary>
    /// Decodes a Bink 1 (.bik) byte payload directly to raw top-to-bottom RGBA32 video frames
    /// and a 16-bit stereo PCM WAV file without spawning an external ffmpeg process.
    /// </summary>
    public static class BinkOfflineDecoder
    {
        private const int WavHeaderBytes = 44;

        public static bool CanDecode(ReadOnlySpan<byte> binkBytes)
        {
            if (binkBytes.Length < 44 ||
                binkBytes[0] != (byte)'B' ||
                binkBytes[1] != (byte)'I' ||
                binkBytes[2] != (byte)'K')
            {
                return false;
            }

            char version = (char)binkBytes[3];
            return version is 'f' or 'g' or 'h' or 'i' or 'k';
        }

        public static void DecodeToRgbaAndWav(
            byte[] binkBytes,
            string rgbaPath,
            string wavPath,
            bool decodeAudio,
            int outputSampleRate = 48000,
            CancellationToken cancellationToken = default)
        {
            if (binkBytes == null)
            {
                throw new ArgumentNullException(nameof(binkBytes));
            }
            if (string.IsNullOrEmpty(rgbaPath))
            {
                throw new ArgumentException("Output RGBA path must not be empty.", nameof(rgbaPath));
            }
            if (decodeAudio && string.IsNullOrEmpty(wavPath))
            {
                throw new ArgumentException("Output WAV path must not be empty when decoding audio.", nameof(wavPath));
            }

            cancellationToken.ThrowIfCancellationRequested();

            using var inputStream = new MemoryStream(binkBytes, writable: false);
            using var player = new BinkMediaPlayer(inputStream, outputSampleRate, leaveOpen: false);

            BinkVideoInfo info = player.Info;
            BinkVideoDecoder video = player.Video;
            bool fullRange = info.Version == 'k';
            byte[] rgbaFrame = new byte[checked(info.Width * info.Height * 4)];

            using var rgbaStream = new FileStream(rgbaPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536);

            bool writeAudio = decodeAudio && player.HasAudio;
            FileStream wavStream = null;
            float[] pcmFloatScratch = null;
            byte[] pcmByteScratch = null;
            long totalAudioBytes = 0;

            try
            {
                if (writeAudio)
                {
                    wavStream = new FileStream(wavPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536);
                    Span<byte> placeholderHeader = stackalloc byte[WavHeaderBytes];
                    placeholderHeader.Clear();
                    wavStream.Write(placeholderHeader);
                    pcmFloatScratch = new float[8192];
                    pcmByteScratch = new byte[pcmFloatScratch.Length * 2];
                }

                int decodedFrames = 0;
                while (player.DecodeNextFrame())
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    ConvertYuv420pToRgba32(
                        video.YPlane,
                        video.UPlane,
                        video.VPlane,
                        video.YStride,
                        video.UvStride,
                        info.Width,
                        info.Height,
                        fullRange,
                        rgbaFrame);
                    rgbaStream.Write(rgbaFrame, 0, rgbaFrame.Length);
                    decodedFrames++;

                    if (wavStream != null)
                    {
                        totalAudioBytes += DrainAudioToWav(player, wavStream, pcmFloatScratch, pcmByteScratch);
                    }
                }

                if (decodedFrames != info.FrameCount)
                {
                    throw new InvalidDataException(
                        $"Decoded Bink frame count ({decodedFrames}) differs from header ({info.FrameCount}).");
                }

                if (wavStream != null)
                {
                    totalAudioBytes += DrainAudioToWav(player, wavStream, pcmFloatScratch, pcmByteScratch);
                    if (totalAudioBytes == 0)
                    {
                        Span<byte> silentFrame = stackalloc byte[4];
                        silentFrame.Clear();
                        wavStream.Write(silentFrame);
                        totalAudioBytes = 4;
                    }

                    if (totalAudioBytes > uint.MaxValue - 36)
                    {
                        throw new OverflowException("Decoded WAV audio exceeds RIFF size limit.");
                    }

                    Span<byte> header = stackalloc byte[WavHeaderBytes];
                    WriteStereoPcm16WavHeader(header, outputSampleRate, (uint)totalAudioBytes);
                    wavStream.Seek(0, SeekOrigin.Begin);
                    wavStream.Write(header);
                }
            }
            finally
            {
                wavStream?.Dispose();
            }
        }

        private static long DrainAudioToWav(
            BinkMediaPlayer player,
            FileStream wavStream,
            float[] floatScratch,
            byte[] byteScratch)
        {
            long writtenBytes = 0;
            while (true)
            {
                int count = player.ReadAudioSamples(floatScratch);
                if (count <= 0)
                {
                    break;
                }

                for (int i = 0; i < count; i++)
                {
                    float scaled = floatScratch[i] * 32768f;
                    int sample;
                    if (scaled >= 32767f)
                    {
                        sample = 32767;
                    }
                    else if (scaled <= -32768f)
                    {
                        sample = -32768;
                    }
                    else
                    {
                        sample = (int)MathF.Round(scaled);
                    }

                    BinaryPrimitives.WriteInt16LittleEndian(byteScratch.AsSpan(i * 2, 2), (short)sample);
                }

                int bytes = count * 2;
                wavStream.Write(byteScratch, 0, bytes);
                writtenBytes += bytes;
            }

            return writtenBytes;
        }

        private static void WriteStereoPcm16WavHeader(Span<byte> header, int sampleRate, uint dataBytes)
        {
            const ushort channels = 2;
            const ushort bitsPerSample = 16;
            const ushort blockAlign = channels * (bitsPerSample / 8);
            uint byteRate = (uint)(sampleRate * blockAlign);

            header[0] = (byte)'R';
            header[1] = (byte)'I';
            header[2] = (byte)'F';
            header[3] = (byte)'F';
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(4, 4), 36u + dataBytes);
            header[8] = (byte)'W';
            header[9] = (byte)'A';
            header[10] = (byte)'V';
            header[11] = (byte)'E';

            header[12] = (byte)'f';
            header[13] = (byte)'m';
            header[14] = (byte)'t';
            header[15] = (byte)' ';
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(16, 4), 16u);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(20, 2), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(22, 2), channels);
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(24, 4), sampleRate);
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(28, 4), byteRate);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(32, 2), blockAlign);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(34, 2), bitsPerSample);

            header[36] = (byte)'d';
            header[37] = (byte)'a';
            header[38] = (byte)'t';
            header[39] = (byte)'a';
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(40, 4), dataBytes);
        }

        private static void ConvertYuv420pToRgba32(
            byte[] yPlane,
            byte[] uPlane,
            byte[] vPlane,
            int yStride,
            int uvStride,
            int width,
            int height,
            bool fullRange,
            byte[] rgbaDestination)
        {
            int dst = 0;
            for (int y = 0; y < height; y++)
            {
                int yRow = y * yStride;
                int uvRow = (y >> 1) * uvStride;

                if (fullRange)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int yVal = yPlane[yRow + x];
                        int uvIdx = uvRow + (x >> 1);
                        int d = uPlane[uvIdx] - 128;
                        int e = vPlane[uvIdx] - 128;

                        int r = (256 * yVal + 359 * e + 128) >> 8;
                        int g = (256 * yVal - 88 * d - 183 * e + 128) >> 8;
                        int b = (256 * yVal + 454 * d + 128) >> 8;

                        rgbaDestination[dst++] = ClampToByte(r);
                        rgbaDestination[dst++] = ClampToByte(g);
                        rgbaDestination[dst++] = ClampToByte(b);
                        rgbaDestination[dst++] = 255;
                    }
                }
                else
                {
                    for (int x = 0; x < width; x++)
                    {
                        int c = yPlane[yRow + x] - 16;
                        int uvIdx = uvRow + (x >> 1);
                        int d = uPlane[uvIdx] - 128;
                        int e = vPlane[uvIdx] - 128;

                        int r = (298 * c + 409 * e + 128) >> 8;
                        int g = (298 * c - 100 * d - 208 * e + 128) >> 8;
                        int b = (298 * c + 516 * d + 128) >> 8;

                        rgbaDestination[dst++] = ClampToByte(r);
                        rgbaDestination[dst++] = ClampToByte(g);
                        rgbaDestination[dst++] = ClampToByte(b);
                        rgbaDestination[dst++] = 255;
                    }
                }
            }
        }

        private static byte ClampToByte(int value)
        {
            if (value <= 0)
            {
                return 0;
            }
            if (value >= 255)
            {
                return 255;
            }
            return (byte)value;
        }
    }
}
