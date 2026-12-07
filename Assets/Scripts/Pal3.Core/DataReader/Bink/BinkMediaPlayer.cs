// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Bink
{
    using System;
    using System.IO;

    /// <summary>
    /// Engine-independent Bink 1 media player coordinating demuxing, video decoding,
    /// audio decoding, linear resampling to target sample rate (stereo), and audio ring buffering.
    /// </summary>
    public sealed class BinkMediaPlayer : IDisposable
    {
        private readonly BinkDemuxer _demuxer;
        private readonly BinkVideoDecoder _videoDecoder;
        private readonly BinkAudioDecoder _audioDecoder;
        private readonly PcmRingBuffer _audioRingBuffer;
        private readonly int _outputSampleRate;

        private readonly float[] _audioDecodeBuffer;
        private readonly float[] _resampleScratch;

        // Resampler state (linear interpolation from source stereo/mono -> target stereo)
        private readonly double _resampleStep;
        private double _resamplePhase;
        private float _prevLeft;
        private float _prevRight;
        private bool _hasPrevSample;

        private bool _isEndOfStream;
        private bool _disposed;

        public BinkVideoInfo Info => _demuxer.Info;
        public BinkVideoDecoder Video => _videoDecoder;
        public bool HasAudio => _audioDecoder != null;
        public int CurrentFrameIndex => _demuxer.CurrentFrameIndex;
        public bool IsEndOfStream => _isEndOfStream;
        public double FrameDurationSeconds => _demuxer.Info.FrameDurationSeconds;
        public int OutputSampleRate => _outputSampleRate;
        public int BufferedAudioSamples => _audioRingBuffer?.AvailableRead ?? 0;

        public BinkMediaPlayer(Stream stream, int outputSampleRate = 48000, bool leaveOpen = false)
        {
            if (outputSampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(outputSampleRate));
            }

            _outputSampleRate = outputSampleRate;
            _demuxer = new BinkDemuxer(stream, leaveOpen);
            _videoDecoder = new BinkVideoDecoder(_demuxer.Info);

            if (_demuxer.Info.AudioTracks.Length > 0)
            {
                BinkAudioTrackInfo track = _demuxer.Info.AudioTracks[0];
                _audioDecoder = new BinkAudioDecoder(_demuxer.Info, track);

                // Enough capacity for ~2 seconds of stereo audio at outputSampleRate
                _audioRingBuffer = new PcmRingBuffer(outputSampleRate * 2 * 2);

                int maxPacketSamples = (int)Math.Max(_audioDecoder.MaxBlockOutputSamples * 4, track.MaxPacketSize);
                _audioDecodeBuffer = new float[maxPacketSamples];

                double ratio = (double)outputSampleRate / track.SampleRate;
                int maxResampledFloats = (int)Math.Ceiling(maxPacketSamples * ratio) + 64;
                _resampleScratch = new float[maxResampledFloats * 2];
                _resampleStep = (double)track.SampleRate / outputSampleRate;
            }
        }

        public bool DecodeNextFrame()
        {
            EnsureNotDisposed();

            if (_isEndOfStream)
            {
                return false;
            }

            if (!_demuxer.TryReadNextFrame(
                    out ReadOnlySpan<byte> frameBuffer,
                    out BinkPacketSlice videoSlice,
                    out ReadOnlySpan<BinkPacketSlice> audioSlices,
                    out _))
            {
                _isEndOfStream = true;
                return false;
            }

            if (_audioDecoder != null && audioSlices.Length > 0 && audioSlices[0].Length > 0)
            {
                ReadOnlySpan<byte> audioPacket = frameBuffer.Slice(audioSlices[0].Offset, audioSlices[0].Length);
                int decodedFloats = _audioDecoder.DecodePacket(audioPacket, _audioDecodeBuffer);
                if (decodedFloats > 0)
                {
                    PushResampledStereoAudio(_audioDecodeBuffer.AsSpan(0, decodedFloats));
                }
            }

            if (videoSlice.Length > 0)
            {
                _videoDecoder.DecodeFrame(frameBuffer.Slice(videoSlice.Offset, videoSlice.Length));
            }

            return true;
        }

        public int ReadAudioSamples(Span<float> stereoInterleavedDestination)
        {
            if (_audioRingBuffer == null || _disposed)
            {
                return 0;
            }
            return _audioRingBuffer.Read(stereoInterleavedDestination);
        }

        private void PushResampledStereoAudio(ReadOnlySpan<float> srcFloats)
        {
            int srcChannels = _audioDecoder.Channels;
            int srcFrames = srcFloats.Length / srcChannels;
            if (srcFrames <= 0)
            {
                return;
            }

            if (_audioDecoder.SampleRate == _outputSampleRate && srcChannels == 2)
            {
                _audioRingBuffer.Write(srcFloats);
                return;
            }

            if (_audioDecoder.SampleRate == _outputSampleRate && srcChannels == 1)
            {
                int outPos = 0;
                for (int i = 0; i < srcFrames; i++)
                {
                    float s = srcFloats[i];
                    if (outPos + 2 > _resampleScratch.Length)
                    {
                        _audioRingBuffer.Write(_resampleScratch.AsSpan(0, outPos));
                        outPos = 0;
                    }
                    _resampleScratch[outPos++] = s;
                    _resampleScratch[outPos++] = s;
                }
                if (outPos > 0)
                {
                    _audioRingBuffer.Write(_resampleScratch.AsSpan(0, outPos));
                }
                return;
            }

            if (!_hasPrevSample)
            {
                _prevLeft = srcFloats[0];
                _prevRight = srcChannels == 2 ? srcFloats[1] : _prevLeft;
                _hasPrevSample = true;
                _resamplePhase = 0.0;
            }

            int outIdx = 0;
            // Phase in [-1, srcFrames - 1): [-1, 0) interpolates between _prevSample and src[0]
            while (_resamplePhase < srcFrames - 1)
            {
                float l0, r0, l1, r1;
                double frac;
                if (_resamplePhase < 0.0)
                {
                    l0 = _prevLeft;
                    r0 = _prevRight;
                    l1 = srcFloats[0];
                    r1 = srcChannels == 2 ? srcFloats[1] : l1;
                    frac = _resamplePhase + 1.0;
                }
                else
                {
                    int idx0 = (int)_resamplePhase;
                    int idx1 = idx0 + 1;
                    frac = _resamplePhase - idx0;

                    if (srcChannels == 2)
                    {
                        l0 = srcFloats[idx0 * 2];
                        r0 = srcFloats[idx0 * 2 + 1];
                        l1 = srcFloats[idx1 * 2];
                        r1 = srcFloats[idx1 * 2 + 1];
                    }
                    else
                    {
                        l0 = r0 = srcFloats[idx0];
                        l1 = r1 = srcFloats[idx1];
                    }
                }

                float f = (float)frac;
                if (outIdx + 2 > _resampleScratch.Length)
                {
                    _audioRingBuffer.Write(_resampleScratch.AsSpan(0, outIdx));
                    outIdx = 0;
                }

                _resampleScratch[outIdx++] = l0 + (l1 - l0) * f;
                _resampleScratch[outIdx++] = r0 + (r1 - r0) * f;
                _resamplePhase += _resampleStep;
            }

            if (outIdx > 0)
            {
                _audioRingBuffer.Write(_resampleScratch.AsSpan(0, outIdx));
            }

            // Shift phase so next chunk starts interpolating from last sample of current chunk
            _resamplePhase -= srcFrames;
            int lastOffset = (srcFrames - 1) * srcChannels;
            _prevLeft = srcFloats[lastOffset];
            _prevRight = srcChannels == 2 ? srcFloats[lastOffset + 1] : _prevLeft;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _demuxer.Dispose();
        }

        private void EnsureNotDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(BinkMediaPlayer));
            }
        }
    }
}
