// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Bink
{
    using System;
    using System.Threading;

    /// <summary>
    /// Thread-safe audio output bridge between the main thread owning <see cref="BinkMediaPlayer"/>
    /// and a real-time audio callback thread (such as Unity's OnAudioFilterRead).
    /// Captures a stable player reference per callback, coordinates shutdown so <see cref="Unbind"/>
    /// waits for any in-flight callback to exit before disposal, and separately counts real PCM
    /// frames played versus silence-padded underrun frames.
    /// </summary>
    public sealed class BinkAudioOutputBridge
    {
        private BinkMediaPlayer _player;
        private volatile bool _active;
        private int _inCallback;
        private volatile float _volume = 1f;

        public float Volume
        {
            get => _volume;
            set => _volume = Math.Clamp(value, 0f, 1f);
        }

        private long _realFramesConsumed;
        private long _underrunFrames;
        private float[] _stereoScratch = new float[4096];

        public long RealFramesConsumed => Interlocked.Read(ref _realFramesConsumed);
        public long UnderrunFrames => Interlocked.Read(ref _underrunFrames);

        public void Bind(BinkMediaPlayer player)
        {
            Unbind();
            Interlocked.Exchange(ref _realFramesConsumed, 0);
            Interlocked.Exchange(ref _underrunFrames, 0);
            Volatile.Write(ref _player, player);
            Thread.MemoryBarrier();
            _active = player != null && player.HasAudio;
        }

        public void Unbind()
        {
            _active = false;
            Volatile.Write(ref _player, null);
            Thread.MemoryBarrier();

            SpinWait spin = default;
            while (Volatile.Read(ref _inCallback) > 0)
            {
                spin.SpinOnce();
            }
        }

        public void FillAudioBuffer(float[] data, int channels)
        {
            if (data == null || data.Length == 0)
            {
                return;
            }

            if (!_active || channels <= 0)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }

            Interlocked.Increment(ref _inCallback);
            try
            {
                BinkMediaPlayer player = Volatile.Read(ref _player);
                if (!_active || player == null)
                {
                    Array.Clear(data, 0, data.Length);
                    return;
                }

                int frames = data.Length / channels;
                if (frames <= 0)
                {
                    return;
                }

                int readFloats;
                if (channels == 2)
                {
                    int stereoSamples = frames * 2;
                    readFloats = player.ReadAudioSamples(data.AsSpan(0, stereoSamples));
                    if (readFloats < data.Length)
                    {
                        Array.Clear(data, readFloats, data.Length - readFloats);
                    }
                }
                else
                {
                    int needed = frames * 2;
                    if (_stereoScratch.Length < needed)
                    {
                        _stereoScratch = new float[needed];
                    }

                    Span<float> scratch = _stereoScratch.AsSpan(0, needed);
                    readFloats = player.ReadAudioSamples(scratch);
                    if (readFloats < needed)
                    {
                        scratch.Slice(readFloats).Clear();
                    }

                    if (channels == 1)
                    {
                        for (int i = 0; i < frames; i++)
                        {
                            data[i] = 0.5f * (scratch[i * 2] + scratch[i * 2 + 1]);
                        }
                    }
                    else
                    {
                        Array.Clear(data, 0, data.Length);
                        for (int i = 0; i < frames; i++)
                        {
                            int dst = i * channels;
                            data[dst] = scratch[i * 2];
                            data[dst + 1] = scratch[i * 2 + 1];
                        }
                    }
                }

                float volume = _volume;
                if (volume != 1f)
                {
                    for (int i = 0; i < data.Length; i++)
                        data[i] *= volume;
                }

                int realFrames = readFloats >> 1;
                int underrun = frames - realFrames;
                if (realFrames > 0)
                {
                    Interlocked.Add(ref _realFramesConsumed, realFrames);
                }

                if (underrun > 0)
                {
                    Interlocked.Add(ref _underrunFrames, underrun);
                }
            }
            finally
            {
                Interlocked.Decrement(ref _inCallback);
            }
        }
    }
}
