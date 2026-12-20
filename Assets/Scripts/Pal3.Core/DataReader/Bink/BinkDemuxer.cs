// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Bink
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using Utilities;

    public sealed class BinkAudioTrackInfo
    {
        public uint MaxPacketSize
        {
            get;
        }

        public int SampleRate
        {
            get;
        }

        public int Channels
        {
            get;
        }

        public bool UseDct
        {
            get;
        }

        public bool Is16Bit
        {
            get;
        }

        public uint TrackId
        {
            get;
        }

        public BinkAudioTrackInfo(uint maxPacketSize, int sampleRate, int channels, bool useDct, bool is16Bit, uint trackId)
        {
            MaxPacketSize = maxPacketSize;
            SampleRate = sampleRate;
            Channels = channels;
            UseDct = useDct;
            Is16Bit = is16Bit;
            TrackId = trackId;
        }
    }

    public sealed class BinkVideoInfo
    {
        public char Version
        {
            get;
        }

        public int Width
        {
            get;
        }

        public int Height
        {
            get;
        }

        public int FrameCount
        {
            get;
        }

        public uint FpsNumerator
        {
            get;
        }

        public uint FpsDenominator
        {
            get;
        }

        public uint VideoFlags
        {
            get;
        }

        public bool HasAlpha
        {
            get;
        }

        public bool SwapPlanes
        {
            get;
        }

        public BinkAudioTrackInfo[] AudioTracks
        {
            get;
        }

        public double FrameDurationSeconds => (double)FpsDenominator / FpsNumerator;

        public BinkVideoInfo(
            char version,
            int width,
            int height,
            int frameCount,
            uint fpsNumerator,
            uint fpsDenominator,
            uint videoFlags,
            bool hasAlpha,
            bool swapPlanes,
            BinkAudioTrackInfo[] audioTracks)
        {
            Version = version;
            Width = width;
            Height = height;
            FrameCount = frameCount;
            FpsNumerator = fpsNumerator;
            FpsDenominator = fpsDenominator;
            VideoFlags = videoFlags;
            HasAlpha = hasAlpha;
            SwapPlanes = swapPlanes;
            AudioTracks = audioTracks;
        }
    }

    public readonly struct BinkPacketSlice
    {
        public int Offset
        {
            get;
        }

        public int Length
        {
            get;
        }

        public BinkPacketSlice(int offset, int length)
        {
            Offset = offset;
            Length = length;
        }
    }

    public sealed class BinkDemuxer : IDisposable
    {
        private const uint BINK_FLAG_ALPHA = 0x00100000;
        private const ushort BINK_AUD_16BITS = 0x4000;
        private const ushort BINK_AUD_STEREO = 0x2000;
        private const ushort BINK_AUD_USEDCT = 0x1000;
        private const int BINK_MAX_AUDIO_TRACKS = 256;
        private const int BINK_MAX_WIDTH = 7680;
        private const int BINK_MAX_HEIGHT = 4800;

        private struct FrameIndexEntry
        {
            public uint Offset;
            public uint Size;
            public bool IsKeyframe;
        }

        private readonly Stream _stream;
        private readonly bool _leaveOpen;
        private readonly FrameIndexEntry[] _frames;
        private readonly int _initialPacketSize;
        private byte[] _packetBuffer;
        private readonly BinkPacketSlice[] _audioSlices;
        private int _currentFrameIndex;
        private bool _disposed;

        public BinkVideoInfo Info
        {
            get;
        }

        public int CurrentFrameIndex => _currentFrameIndex;

        public BinkDemuxer(Stream stream, bool leaveOpen = false)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
            if (!stream.CanRead || !stream.CanSeek)
            {
                throw new ArgumentException("Stream must be readable and seekable.", nameof(stream));
            }

            _leaveOpen = leaveOpen;
            _stream.Seek(0, SeekOrigin.Begin);

            Span<byte> hdr = stackalloc byte[44];
            CoreUtility.ReadExactly(_stream, hdr);

            if (hdr[0] != (byte)'B' || hdr[1] != (byte)'I' || hdr[2] != (byte)'K')
            {
                throw new InvalidDataException("Not a valid Bink 1 stream.");
            }

            char version = (char)hdr[3];
            uint fileSize = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(4, 4)) + 8;
            uint frameCount = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(8, 4));
            uint largestFrameSize = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(12, 4));
            // hdr[16..20] internal frame count (skipped)
            uint width = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(20, 4));
            uint height = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(24, 4));
            uint fpsNum = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(28, 4));
            uint fpsDen = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(32, 4));
            uint videoFlags = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(36, 4));
            uint audioTrackCount = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(40, 4));

            if (frameCount == 0 || frameCount > 1000000)
            {
                throw new InvalidDataException($"Invalid Bink frame count: {frameCount}");
            }
            if (largestFrameSize > fileSize)
            {
                throw new InvalidDataException($"Invalid largest frame size: {largestFrameSize} > {fileSize}");
            }
            if (width == 0 || width > BINK_MAX_WIDTH || height == 0 || height > BINK_MAX_HEIGHT)
            {
                throw new InvalidDataException($"Invalid Bink dimensions: {width}x{height}");
            }
            if (fpsNum == 0 || fpsDen == 0)
            {
                throw new InvalidDataException($"Invalid Bink framerate: {fpsNum}/{fpsDen}");
            }
            if (audioTrackCount > BINK_MAX_AUDIO_TRACKS)
            {
                throw new InvalidDataException($"Too many Bink audio tracks: {audioTrackCount}");
            }

            if (version == 'k')
            {
                Span<byte> skip = stackalloc byte[4];
                CoreUtility.ReadExactly(_stream, skip);
            }

            BinkAudioTrackInfo[] audioTracks = new BinkAudioTrackInfo[audioTrackCount];
            if (audioTrackCount > 0)
            {
                byte[] trackMeta = new byte[audioTrackCount * 12];
                CoreUtility.ReadExactly(_stream, trackMeta);

                int maxSizesOffset = 0;
                int formatOffset = (int)audioTrackCount * 4;
                int trackIdOffset = (int)audioTrackCount * 8;

                for (int i = 0; i < audioTrackCount; i++)
                {
                    uint maxPacketSize = BinaryPrimitives.ReadUInt32LittleEndian(
                        trackMeta.AsSpan(maxSizesOffset + i * 4, 4));
                    ushort sampleRate = BinaryPrimitives.ReadUInt16LittleEndian(
                        trackMeta.AsSpan(formatOffset + i * 4, 2));
                    ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(
                        trackMeta.AsSpan(formatOffset + i * 4 + 2, 2));
                    uint trackId = BinaryPrimitives.ReadUInt32LittleEndian(
                        trackMeta.AsSpan(trackIdOffset + i * 4, 4));

                    bool is16Bit = (flags & BINK_AUD_16BITS) != 0;
                    int channels = (flags & BINK_AUD_STEREO) != 0 ? 2 : 1;
                    bool useDct = (flags & BINK_AUD_USEDCT) != 0;

                    audioTracks[i] = new BinkAudioTrackInfo(
                        maxPacketSize,
                        sampleRate,
                        channels,
                        useDct,
                        is16Bit,
                        trackId);
                }
            }

            int indexEntryCount = (int)frameCount;
            _frames = new FrameIndexEntry[indexEntryCount];
            byte[] indexBytes = new byte[indexEntryCount * 4];
            CoreUtility.ReadExactly(_stream, indexBytes);

            uint nextPos = BinaryPrimitives.ReadUInt32LittleEndian(indexBytes.AsSpan(0, 4));
            bool nextKeyframe = true;
            for (int i = 0; i < indexEntryCount; i++)
            {
                uint pos = nextPos;
                bool keyframe = nextKeyframe;
                if (i == indexEntryCount - 1)
                {
                    nextPos = fileSize;
                    nextKeyframe = false;
                }
                else
                {
                    nextPos = BinaryPrimitives.ReadUInt32LittleEndian(indexBytes.AsSpan((i + 1) * 4, 4));
                    nextKeyframe = (nextPos & 1u) != 0;
                }

                pos &= ~1u;
                nextPos &= ~1u;

                if (nextPos <= pos)
                {
                    throw new InvalidDataException($"Invalid Bink frame index table at frame {i}.");
                }

                _frames[i] = new FrameIndexEntry
                {
                    Offset = pos,
                    Size = nextPos - pos,
                    IsKeyframe = keyframe
                };
            }

            bool hasAlpha = (videoFlags & BINK_FLAG_ALPHA) != 0;
            bool swapPlanes = version >= 'h';

            Info = new BinkVideoInfo(
                version,
                (int)width,
                (int)height,
                indexEntryCount,
                fpsNum,
                fpsDen,
                videoFlags,
                hasAlpha,
                swapPlanes,
                audioTracks);

            // Battle preloads inspect the index without reading any packets.
            _initialPacketSize = Math.Max(4096, (int)largestFrameSize);
            _audioSlices = new BinkPacketSlice[audioTrackCount];
            _currentFrameIndex = 0;
        }

        public void SeekToStart()
        {
            EnsureNotDisposed();
            _currentFrameIndex = 0;
        }

        public bool TryReadNextFrame(
            out ReadOnlySpan<byte> frameBuffer,
            out BinkPacketSlice videoSlice,
            out ReadOnlySpan<BinkPacketSlice> audioSlices,
            out bool isKeyframe)
        {
            EnsureNotDisposed();

            if (_currentFrameIndex >= _frames.Length)
            {
                frameBuffer = ReadOnlySpan<byte>.Empty;
                videoSlice = default;
                audioSlices = ReadOnlySpan<BinkPacketSlice>.Empty;
                isKeyframe = false;
                return false;
            }

            FrameIndexEntry entry = _frames[_currentFrameIndex];
            int frameSize = checked((int)entry.Size);
            if (_packetBuffer == null || _packetBuffer.Length < frameSize)
            {
                _packetBuffer = new byte[Math.Max(_initialPacketSize, frameSize)];
            }

            if (_stream.Position != entry.Offset)
            {
                _stream.Seek(entry.Offset, SeekOrigin.Begin);
            }

            CoreUtility.ReadExactly(_stream, _packetBuffer.AsSpan(0, frameSize));

            int cursor = 0;
            int remaining = frameSize;
            int trackCount = _audioSlices.Length;

            for (int t = 0; t < trackCount; t++)
            {
                if (remaining < 4)
                {
                    throw new InvalidDataException($"Frame {_currentFrameIndex}: truncated audio size header.");
                }

                uint audioSize = BinaryPrimitives.ReadUInt32LittleEndian(_packetBuffer.AsSpan(cursor, 4));
                cursor += 4;
                remaining -= 4;

                if (audioSize > remaining)
                {
                    throw new InvalidDataException(
                        $"Frame {_currentFrameIndex}: audio packet size {audioSize} exceeds remaining frame bytes {remaining}.");
                }

                _audioSlices[t] = audioSize >= 4
                    ? new BinkPacketSlice(cursor, (int)audioSize)
                    : default;

                cursor += (int)audioSize;
                remaining -= (int)audioSize;
            }

            frameBuffer = _packetBuffer.AsSpan(0, frameSize);
            videoSlice = new BinkPacketSlice(cursor, remaining);
            audioSlices = _audioSlices;
            isKeyframe = entry.IsKeyframe;
            _currentFrameIndex++;
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (!_leaveOpen)
            {
                _stream.Dispose();
            }
        }

        private void EnsureNotDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(BinkDemuxer));
            }
        }
    }
}
