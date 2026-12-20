// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Bink
{
    using System;
    using System.IO;
    using System.Threading;

    /// <summary>
    /// Engine-independent Bink 1 media player coordinating demuxing, video decoding,
    /// audio decoding, linear resampling to target sample rate (stereo), and buffered or synchronous audio output.
    /// </summary>
    public sealed class BinkMediaPlayer : IDisposable
    {
        /// <summary>
        /// Receives interleaved stereo blocks synchronously during DecodeNextFrame.
        /// Supplying a sink bypasses the audio ring buffer and ReadAudioSamples.
        /// </summary>
        public delegate void AudioSink(ReadOnlySpan<float> samples);

        private readonly AudioSink _audioSink;
        private readonly BinkDemuxer _demuxer;
        private readonly BinkVideoDecoder _videoDecoder;
        private readonly BinkAudioDecoder _audioDecoder;
        private PcmRingBuffer _audioRingBuffer;
        private int _outputSampleRate;

        private readonly float[] _audioDecodeBuffer;
        private readonly float[] _resampleScratch;

        // Resampler state (linear interpolation from source stereo/mono -> target stereo)
        private double _resampleStep;
        private double _resamplePhase;
        private float _prevLeft;
        private float _prevRight;
        private bool _hasPrevSample;
        private long _droppedAudioFrames;

        private bool _isEndOfStream;
        private volatile bool _disposed;

        public BinkVideoInfo Info => _demuxer.Info;
        public BinkVideoDecoder Video => _videoDecoder;
        public bool HasAudio => _audioDecoder != null;
        public int CurrentFrameIndex => _demuxer.CurrentFrameIndex;
        public bool IsEndOfStream => _isEndOfStream;
        public double FrameDurationSeconds => _demuxer.Info.FrameDurationSeconds;
        public int OutputSampleRate => _outputSampleRate;
        public int BufferedAudioSamples => _audioRingBuffer?.AvailableRead ?? 0;
        public long DroppedAudioFrames => Interlocked.Read(ref _droppedAudioFrames);

        public BinkMediaPlayer(Stream stream, int outputSampleRate = 48000, bool leaveOpen = false)
            : this(stream, null, outputSampleRate, leaveOpen)
        {
        }

        public BinkMediaPlayer(Stream stream, AudioSink audioSink, int outputSampleRate = 48000, bool leaveOpen = false)
        {
            if (outputSampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(outputSampleRate));
            }

            _audioSink = audioSink;
            _outputSampleRate = outputSampleRate;
            _demuxer = new BinkDemuxer(stream, leaveOpen);
            _videoDecoder = new BinkVideoDecoder(_demuxer.Info);

            if (_demuxer.Info.AudioTracks.Length > 0)
            {
                BinkAudioTrackInfo track = _demuxer.Info.AudioTracks[0];
                _audioDecoder = new BinkAudioDecoder(_demuxer.Info, track);

                if (_audioSink == null)
                {
                    // Four seconds of stereo audio for the asynchronous audio thread.
                    _audioRingBuffer = new PcmRingBuffer(outputSampleRate * 2 * 4);
                }

                int maxPacketSamples = (int)Math.Max(_audioDecoder.MaxBlockOutputSamples * 4, track.MaxPacketSize);
                _audioDecodeBuffer = new float[maxPacketSamples];

                // Both resampling paths flush complete stereo frames as the block
                // fills, even when the first packet contains most of a second of PCM.
                _resampleScratch = new float[4096 * 2];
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

        /// <summary>
        /// Discards up to <paramref name="maxFramesToDiscard"/> oldest stereo frames from the
        /// audio ring buffer (e.g. when resynchronizing after wall-clock fallback).
        /// Must be called on the main thread while no audio thread is reading from this player.
        /// Returns the duration in seconds of discarded audio.
        /// </summary>
        public double DiscardBufferedAudioFrames(int maxFramesToDiscard)
        {
            EnsureNotDisposed();
            if (_audioRingBuffer == null || _outputSampleRate <= 0 || maxFramesToDiscard <= 0)
            {
                return 0.0;
            }

            long maxSamplesLong = (long)maxFramesToDiscard * 2L;
            int maxSamples = maxSamplesLong >= int.MaxValue ? (int.MaxValue & ~1) : (int)maxSamplesLong;
            int skippedSamples = _audioRingBuffer.Skip(maxSamples);
            return (double)(skippedSamples >> 1) / _outputSampleRate;
        }

        public long ConsumeDroppedAudioFrames()
        {
            return Interlocked.Exchange(ref _droppedAudioFrames, 0);
        }

        /// <summary>
        /// Updates the target stereo output sample rate (e.g. after an OS audio device switch).
        /// Must be called on the main thread while no audio thread is reading from this player.
        /// Returns the duration in seconds of buffered audio discarded at the previous sample rate.
        /// </summary>
        public double SetOutputSampleRate(int newOutputSampleRate)
        {
            EnsureNotDisposed();
            if (newOutputSampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(newOutputSampleRate));
            }

            if (_audioDecoder == null)
            {
                _outputSampleRate = newOutputSampleRate;
                return 0.0;
            }

            if (newOutputSampleRate == _outputSampleRate)
            {
                return 0.0;
            }

            double discardedSeconds = _outputSampleRate > 0 && _audioRingBuffer != null
                ? (double)_audioRingBuffer.AvailableRead / (2.0 * _outputSampleRate)
                : 0.0;

            _outputSampleRate = newOutputSampleRate;
            if (_audioRingBuffer != null)
            {
                _audioRingBuffer = new PcmRingBuffer(newOutputSampleRate * 2 * 4);
            }

            BinkAudioTrackInfo track = _demuxer.Info.AudioTracks[0];
            _resampleStep = (double)track.SampleRate / newOutputSampleRate;
            _resamplePhase = 0.0;
            _hasPrevSample = false;
            Interlocked.Exchange(ref _droppedAudioFrames, 0);

            return discardedSeconds;
        }

        private void WriteStereoSamples(ReadOnlySpan<float> stereoSamples)
        {
            int alignedLength = stereoSamples.Length & ~1;
            if (alignedLength <= 0)
            {
                return;
            }

            stereoSamples = stereoSamples.Slice(0, alignedLength);
            if (_audioSink != null)
            {
                _audioSink(stereoSamples);
                return;
            }

            int written = _audioRingBuffer.Write(stereoSamples);
            int dropped = alignedLength - written;
            if (dropped > 0)
            {
                Interlocked.Add(ref _droppedAudioFrames, dropped >> 1);
            }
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
                WriteStereoSamples(srcFloats);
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
                        WriteStereoSamples(_resampleScratch.AsSpan(0, outPos));
                        outPos = 0;
                    }
                    _resampleScratch[outPos++] = s;
                    _resampleScratch[outPos++] = s;
                }
                if (outPos > 0)
                {
                    WriteStereoSamples(_resampleScratch.AsSpan(0, outPos));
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
                    WriteStereoSamples(_resampleScratch.AsSpan(0, outIdx));
                    outIdx = 0;
                }

                _resampleScratch[outIdx++] = l0 + (l1 - l0) * f;
                _resampleScratch[outIdx++] = r0 + (r1 - r0) * f;
                _resamplePhase += _resampleStep;
            }

            if (outIdx > 0)
            {
                WriteStereoSamples(_resampleScratch.AsSpan(0, outIdx));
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
