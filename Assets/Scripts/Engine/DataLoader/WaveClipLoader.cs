// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.DataLoader
{
    using System;
    using System.Buffers;
    using System.IO;
    using System.Runtime.CompilerServices;
    using System.Threading.Tasks;
    using UnityEngine;

    // A streamed Unity AudioClip has one playback cursor. Decode PCM incrementally
    // into a shared, seekable clip so simultaneous effects have independent clocks.
    public sealed class WaveClipLoader : IDisposable
    {
        private const int BlockSamples = 256 * 1024;
        private readonly Func<Stream> _open;
        private Task _read;
        private Stream _input;
        private AudioClip _clip;
        private int _channels, _rate, _bits, _samples, _offset, _count;
        private float[] _block;
        private bool _silent;

        // -noaudio creates clips without a native sample clock. Retain the WAV
        // duration for the playback queues only as long as the clip is alive.
        private sealed class SilentTiming
        {
            internal double Seconds;
        }

        private static readonly ConditionalWeakTable<AudioClip, SilentTiming> SilentDurations = new();

        public static double GetDurationSeconds(AudioClip clip) => GetDurationSeconds(clip, out _);

        public static double GetDurationSeconds(AudioClip clip, out bool usesSilentTiming)
        {
            usesSilentTiming = false;
            int samples = clip.samples;
            if (samples == 0 && SilentDurations.TryGetValue(clip, out var timing))
            {
                usesSilentTiming = true;
                return timing.Seconds;
            }

            return samples > 0 && clip.frequency > 0 ? (double)samples / clip.frequency : clip.length;
        }

        public WaveClipLoader(Func<Stream> open)
        {
            _open = open;
            _read = Task.Run(ReadBlock);
        }

        // Called on the Unity thread. Only one bounded block is in flight.
        public bool TryLoad(out AudioClip clip)
        {
            clip = null;
            if (!_read.IsCompleted)
                return false;
            _read.GetAwaiter().GetResult();
            if (_clip == null)
            {
                _clip = AudioClip.Create("PCM sound", _samples / _channels, _channels, _rate, false);
                if (_clip == null)
                {
                    throw new InvalidDataException("Unity could not create a PCM clip.");
                }

                // A disabled mixer provides no sample storage in both the editor and player.
                // Querying outputSampleRate directly logs an error when audio is disabled.
                _silent = _clip.samples == 0 && AudioSettings.GetConfiguration().sampleRate == 0;
            }

            if (!_silent && !_clip.SetData(_block.AsSpan(0, _count), _offset / _channels))
                throw new InvalidDataException("Unity could not load PCM samples.");
            _offset += _count;
            if (_offset < _samples)
            {
                _read = Task.Run(ReadBlock);
                return false;
            }
            if (_silent)
                SilentDurations.Add(_clip, new SilentTiming { Seconds = (double)(_samples / _channels) / _rate });
            clip = _clip;
            _clip = null;
            return true;
        }

        private void ReadBlock()
        {
            if (_input == null)
            {
                _input = _open();
                ReadHeader();
                _block = ArrayPool<float>.Shared.Rent(Math.Min(BlockSamples, _samples));
            }
            _count = Math.Min(BlockSamples, _samples - _offset);
            byte[] bytes = ArrayPool<byte>.Shared.Rent(16384);
            try
            {
                int written = 0;
                while (written < _count)
                {
                    int size = Math.Min(16384, (_count - written) * (_bits / 8));
                    for (int read = 0; read < size;)
                    {
                        int n = _input.Read(bytes, read, size - read);
                        if (n == 0)
                            throw new EndOfStreamException();
                        read += n;
                    }
                    if (_bits == 16)
                    {
                        for (int i = 0; i < size; i += 2)
                            _block[written++] = (short)(bytes[i] | bytes[i + 1] << 8) / 32768f;
                    }
                    else
                    {
                        for (int i = 0; i < size; i++)
                            _block[written++] = (bytes[i] - 128) / 128f;
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(bytes);
            }
        }

        private void ReadHeader()
        {
            using var reader = new BinaryReader(_input, System.Text.Encoding.ASCII, leaveOpen: true);
            if (reader.ReadUInt32() != 0x46464952) // RIFF
                throw new InvalidDataException("Invalid WAV header.");
            reader.ReadUInt32();
            if (reader.ReadUInt32() != 0x45564157) // WAVE
                throw new InvalidDataException("Invalid WAV format.");
            while (_input.Position + 8 <= _input.Length)
            {
                uint id = reader.ReadUInt32();
                uint size = reader.ReadUInt32();
                long end = _input.Position + size;
                if (end > _input.Length)
                    throw new InvalidDataException("Truncated WAV chunk.");
                if (id == 0x20746d66) // fmt
                {
                    if (size < 16 || reader.ReadUInt16() != 1)
                        throw new InvalidDataException("Expected PCM WAV audio.");
                    _channels = reader.ReadUInt16();
                    _rate = reader.ReadInt32();
                    reader.ReadUInt32();
                    reader.ReadUInt16();
                    _bits = reader.ReadUInt16();
                }
                else if (id == 0x61746164) // data
                {
                    if (_channels is not (1 or 2) || _rate <= 0 || _bits is not (8 or 16) ||
                        size == 0 || size > 64 * 1024 * 1024 || size % (_channels * (_bits / 8)) != 0)
                        throw new InvalidDataException("Invalid PCM sound format or length.");
                    _samples = (int)size / (_bits / 8);
                    return;
                }
                _input.Position = end + (size & 1);
            }
            throw new InvalidDataException("Missing WAV sample data.");
        }

        private void Close(Task read)
        {
            _ = read.Exception;
            _input?.Dispose();
            if (_block != null)
                ArrayPool<float>.Shared.Return(_block);
        }

        public void Dispose()
        {
            if (_read == null)
                return;
            if (_clip != null)
            {
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(_clip);
                else
                    UnityEngine.Object.DestroyImmediate(_clip);
            }
            if (_read.IsCompleted)
                Close(_read);
            else
                _ = _read.ContinueWith(Close, TaskScheduler.Default);
            _read = null;
        }
    }
}
