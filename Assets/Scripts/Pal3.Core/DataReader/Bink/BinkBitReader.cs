// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Bink
{
    using System;
    using System.Runtime.CompilerServices;

    /// <summary>
    /// LSB-first bitstream reader matching FFmpeg's BITSTREAM_READER_LE semantics.
    /// </summary>
    internal ref struct BinkBitReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private readonly int _totalBits;
        private int _bytePos;
        private ulong _bitBuffer;
        private int _bitCount;
        private int _bitsRead;

        public BinkBitReader(ReadOnlySpan<byte> data)
        {
            _data = data;
            _totalBits = data.Length * 8;
            _bytePos = 0;
            _bitBuffer = 0;
            _bitCount = 0;
            _bitsRead = 0;
        }

        public readonly int BitsRead => _bitsRead;
        public readonly int BitsLeft => _totalBits - _bitsRead;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void EnsureBits(int n)
        {
            while (_bitCount < n)
            {
                if (_bytePos < _data.Length)
                {
                    _bitBuffer |= (ulong)_data[_bytePos++] << _bitCount;
                }
                _bitCount += 8;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ReadBit()
        {
            EnsureBits(1);
            int bit = (int)(_bitBuffer & 1UL);
            _bitBuffer >>= 1;
            _bitCount--;
            _bitsRead++;
            return bit;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ReadBits(int n)
        {
            if (n == 0)
            {
                return 0;
            }

            EnsureBits(n);
            ulong mask = n == 32 ? 0xFFFFFFFFUL : (1UL << n) - 1UL;
            uint value = (uint)(_bitBuffer & mask);
            _bitBuffer >>= n;
            _bitCount -= n;
            _bitsRead += n;
            return (int)value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint ReadUInt32Bits(int n)
        {
            if (n == 0)
            {
                return 0;
            }

            EnsureBits(n);
            ulong mask = n == 32 ? 0xFFFFFFFFUL : (1UL << n) - 1UL;
            uint value = (uint)(_bitBuffer & mask);
            _bitBuffer >>= n;
            _bitCount -= n;
            _bitsRead += n;
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int PeekBits(int n)
        {
            if (n == 0)
            {
                return 0;
            }

            EnsureBits(n);
            ulong mask = n == 32 ? 0xFFFFFFFFUL : (1UL << n) - 1UL;
            return (int)(_bitBuffer & mask);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SkipBits(int n)
        {
            if (n <= 0)
            {
                return;
            }

            _bitsRead += n;
            if (n <= _bitCount)
            {
                _bitBuffer >>= n;
                _bitCount -= n;
                return;
            }

            n -= _bitCount;
            _bitBuffer = 0;
            _bitCount = 0;

            int bytesToSkip = n >> 3;
            _bytePos += bytesToSkip;
            int remBits = n & 7;
            if (remBits > 0)
            {
                EnsureBits(remBits);
                _bitBuffer >>= remBits;
                _bitCount -= remBits;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Align32()
        {
            int rem = _bitsRead & 31;
            if (rem != 0)
            {
                SkipBits(32 - rem);
            }
        }
    }
}
