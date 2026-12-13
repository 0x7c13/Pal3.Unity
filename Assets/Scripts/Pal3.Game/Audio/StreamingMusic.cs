// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Audio
{
    using System;
    using System.IO;
    using System.Threading;
    using Core.DataReader.Bink;
    using NLayer;
    using UnityEngine;

    // One decoder and one reader per playing source. Only the worker ever touches
    // the archive stream, MPEG frame index or decoder, including during seeks.
    internal sealed class StreamingMusic : IDisposable
    {
        private sealed class Window
        {
            internal readonly long Command;
            internal readonly PcmRingBuffer Samples;

            internal Window(long command, int capacity)
            {
                Command = command;
                Samples = new PcmRingBuffer(capacity);
            }
        }

        private volatile Window _window;
        private volatile Exception _error;
        private volatile bool _disposed;
        private int _channels, _rate, _frames;
        private long _command;
        private long _readerCommand;
        private int _generation;
        private int _nextFrame;
        private long _missedSamples;

        internal bool Ready => _error != null || _window?.Command == Volatile.Read(ref _command);

        internal Exception Error => _error;

        internal int FrameCount => _frames;

        internal AudioClip Clip
        {
            get; private set;
        }

        internal StreamingMusic(Func<Stream> open)
        {
            new Thread(() => Decode(open)) { IsBackground = true, Name = "PAL3 music" }.Start();
        }

        internal AudioClip GetClip(string name)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(StreamingMusic));
            if (_error != null)
                throw new InvalidDataException($"Cannot stream {name}: {_error.Message}", _error);
            if (_window == null)
                throw new InvalidOperationException("Music is still buffering.");
            if (Clip == null)
            {
                Clip = AudioClip.Create(name, _frames, _channels, _rate, true, Read, Seek);
                if (Clip == null)
                    throw new InvalidOperationException("Unity could not create the music clip.");
                Clip.hideFlags = HideFlags.HideAndDontSave;
            }
            return Clip;
        }

        private void Decode(Func<Stream> open)
        {
            try
            {
                if (_disposed)
                    return;
                using Stream input = open();
                using var decoder = new MpegFile(input);
                _channels = decoder.Channels;
                _rate = decoder.SampleRate;
                _frames = checked((int)(decoder.Length / sizeof(float) / _channels));
                if (_frames <= 0 || _rate <= 0)
                    throw new InvalidDataException("Empty or unseekable MPEG audio.");

                var block = new float[4096];
                // Unity can request 0.8 seconds synchronously when creating or
                // repositioning a streaming clip. Publish a full second first.
                int prebuffer = _rate * _channels;
                int capacity = prebuffer + prebuffer / 2;
                while (!_disposed)
                {
                    long command = Volatile.Read(ref _command);
                    if (command != 0)
                        SeekDecoder(decoder, unchecked((int)command), block);
                    if (_disposed || command != Volatile.Read(ref _command))
                        continue;
                    var window = new Window(command, capacity);
                    bool rewound = false;
                    while (!_disposed && command == Volatile.Read(ref _command))
                    {
                        if (window.Samples.AvailableWrite < block.Length)
                        {
                            Thread.Sleep(20);
                            continue;
                        }
                        int count = decoder.ReadSamples(block, 0, block.Length);
                        if (count == 0)
                        {
                            if (rewound)
                                throw new InvalidDataException("No decodable MPEG frames.");
                            decoder.Position = 0;
                            rewound = true;
                            continue;
                        }
                        rewound = false;
                        // MPEG synthesis can overshoot Unity's [-1, 1] PCM range.
                        for (int i = 0; i < count; i++)
                            block[i] = Math.Clamp(block[i], -1f, 1f);
                        window.Samples.Write(block.AsSpan(0, count));
                        if (_window != window && window.Samples.AvailableRead >= prebuffer)
                            _window = window;
                    }
                }
            }
            catch (Exception error)
            {
                _error = error;
            }
        }

        private void SeekDecoder(MpegFile decoder, int frame, float[] block)
        {
            // NLayer seeks to MPEG frame boundaries, in bytes of interleaved
            // float PCM. Decode a short lead-in to rebuild the bit reservoir.
            decoder.Position = (long)Math.Max(0, frame - _rate / 5) * _channels * sizeof(float);
            long remaining = (long)frame * _channels - decoder.Position / sizeof(float);
            while (remaining > 0 && !_disposed)
            {
                int read = decoder.ReadSamples(block, 0, (int)Math.Min(block.Length, remaining));
                if (read == 0)
                    break;
                remaining -= read;
            }
        }

        // Only request a position from the main thread while the source is
        // stopped or paused. Wait for Ready before letting Unity prefetch it.
        internal void PrepareSeek(int frame)
        {
            long generation = Interlocked.Increment(ref _generation);
            Interlocked.Exchange(ref _command, (generation << 32) | (uint)frame);
        }

        // Only the audio callbacks update the consumer clock. A prepared seek
        // already owns the requested block, even if Unity repeats SetPosition.
        private void SyncReader()
        {
            long command = Volatile.Read(ref _command);
            if (_readerCommand == command)
                return;
            _readerCommand = command;
            _nextFrame = unchecked((int)command);
            _missedSamples = 0;
        }

        internal void Seek(int frame)
        {
            if (_disposed)
                return;
            SyncReader();
            frame = frame >= _frames ? 0 : Math.Max(frame, 0);
            if (frame == _nextFrame)
                return;
            PrepareSeek(frame);
        }

        internal void Read(float[] data)
        {
            Window window = _window;
            if (_disposed || window == null)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }

            SyncReader();
            int read = 0;
            if (window.Command == _readerCommand)
            {
                // Unity advances its clock even when a seek or underrun needs
                // silence. Drop those frames before resuming the stream.
                if (_missedSamples > 0)
                    _missedSamples -= window.Samples.Skip((int)Math.Min(int.MaxValue, _missedSamples));
                if (_missedSamples == 0)
                    read = window.Samples.Read(data);
            }
            if (read < data.Length)
            {
                Array.Clear(data, read, data.Length - read);
                _missedSamples += data.Length - read;
            }
            _nextFrame = (int)(((long)_nextFrame + data.Length / _channels) % _frames);
        }

        public void Dispose()
        {
            _disposed = true;
            if (Clip != null)
            {
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(Clip);
                else
                    UnityEngine.Object.DestroyImmediate(Clip);
                Clip = null;
            }
        }
    }
}
