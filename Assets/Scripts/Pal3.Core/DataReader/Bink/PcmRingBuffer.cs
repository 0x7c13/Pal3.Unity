// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Bink
{
    using System;
    using System.Threading;

    /// <summary>
    /// Lock-free single-producer/single-consumer circular buffer for float PCM samples.
    /// </summary>
    public sealed class PcmRingBuffer
    {
        private readonly float[] _buffer;
        private readonly int _capacity;
        private long _writePos;
        private long _readPos;

        public PcmRingBuffer(int capacitySamples)
        {
            if (capacitySamples <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacitySamples));
            }
            _capacity = capacitySamples;
            _buffer = new float[capacitySamples];
        }

        public int Capacity => _capacity;

        public int AvailableRead
        {
            get
            {
                long write = Volatile.Read(ref _writePos);
                long read = Volatile.Read(ref _readPos);
                return (int)Math.Max(0, write - read);
            }
        }

        public int AvailableWrite => _capacity - AvailableRead;

        public void Clear()
        {
            Volatile.Write(ref _readPos, Volatile.Read(ref _writePos));
        }

        public int Skip(int maxSamples)
        {
            if (maxSamples <= 0)
            {
                return 0;
            }

            long write = Volatile.Read(ref _writePos);
            long read = Volatile.Read(ref _readPos);
            int available = (int)Math.Max(0, write - read);
            int toSkip = Math.Min(maxSamples, available);
            if (toSkip <= 0)
            {
                return 0;
            }

            Volatile.Write(ref _readPos, read + toSkip);
            return toSkip;
        }

        public int Write(ReadOnlySpan<float> samples)
        {
            long write = Volatile.Read(ref _writePos);
            long read = Volatile.Read(ref _readPos);
            int space = _capacity - (int)(write - read);
            int toWrite = Math.Min(samples.Length, space);
            if (toWrite <= 0)
            {
                return 0;
            }

            int startIdx = (int)(write % _capacity);
            int firstPart = Math.Min(toWrite, _capacity - startIdx);
            samples.Slice(0, firstPart).CopyTo(_buffer.AsSpan(startIdx, firstPart));
            int remaining = toWrite - firstPart;
            if (remaining > 0)
            {
                samples.Slice(firstPart, remaining).CopyTo(_buffer.AsSpan(0, remaining));
            }

            Volatile.Write(ref _writePos, write + toWrite);
            return toWrite;
        }

        public int Read(Span<float> destination)
        {
            long write = Volatile.Read(ref _writePos);
            long read = Volatile.Read(ref _readPos);
            int available = (int)(write - read);
            int toRead = Math.Min(destination.Length, available);
            if (toRead <= 0)
            {
                return 0;
            }

            int startIdx = (int)(read % _capacity);
            int firstPart = Math.Min(toRead, _capacity - startIdx);
            _buffer.AsSpan(startIdx, firstPart).CopyTo(destination.Slice(0, firstPart));
            int remaining = toRead - firstPart;
            if (remaining > 0)
            {
                _buffer.AsSpan(0, remaining).CopyTo(destination.Slice(firstPart, remaining));
            }

            Volatile.Write(ref _readPos, read + toRead);
            return toRead;
        }
    }
}
