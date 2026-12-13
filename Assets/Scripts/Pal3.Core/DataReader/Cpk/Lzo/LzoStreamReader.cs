// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Cpk.Lzo
{
    using System;
    using System.Buffers;
    using System.IO;
    using System.Threading;

    // Strict LZO1X for large, disk-backed CPK entries. The output itself is the lookbehind
    // dictionary. Never read ahead into the next entry, even if a token spans two reads.
    internal sealed class LzoStreamReader
    {
        private readonly Stream _stream;
        private readonly CancellationToken _cancellation;
        private readonly byte[] _buffer;
        private int _remaining;
        private int _cursor;
        private int _end;

        private LzoStreamReader(Stream stream, int length, byte[] buffer, CancellationToken cancellation)
        {
            _cancellation = cancellation;
            _stream = stream;
            _remaining = length;
            _buffer = buffer;
        }

        internal static byte[] Read(Stream stream, int length, int outputSize, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
            try
            {
                return new LzoStreamReader(stream, length, buffer, cancellation).Decode(outputSize);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private void Refill()
        {
            _cancellation.ThrowIfCancellationRequested();
            if (_remaining <= 0)
                throw new OverflowException("Input Overrun");
            _end = _stream.Read(_buffer, 0, Math.Min(_remaining, _buffer.Length));
            _cancellation.ThrowIfCancellationRequested();
            if (_end == 0)
                throw new EndOfStreamException("Truncated archive entry.");
            _remaining -= _end;
            _cursor = 0;
        }

        private int Next()
        {
            if (_cursor == _end)
                Refill();
            return _buffer[_cursor++];
        }

        private int ExtendedLength(int length, int mask)
        {
            if (length != 0)
                return length;
            int value;
            while ((value = Next()) == 0)
                mask = checked(mask + 255);
            return checked(mask + value);
        }

        private void Literals(byte[] output, ref int position, int count)
        {
            if (count > output.Length - position)
                throw new OverflowException("Output Overrun");
            while (count > 0)
            {
                if (_cursor == _end)
                    Refill();
                int take = Math.Min(count, _end - _cursor);
                Buffer.BlockCopy(_buffer, _cursor, output, position, take);
                _cursor += take;
                position += take;
                count -= take;
            }
        }

        private byte[] Decode(int outputSize)
        {
            byte[] output = new byte[outputSize];
            int position = 0;
            int nextCheck = 64 * 1024;
            int token = Next();
            // For short tokens the preceding literal count selects the instruction:
            // zero starts a literal run, 1..3 a short match, 4+ a distant match.
            int preceding = 0;
            if (token > 17)
            {
                preceding = token - 17;
                Literals(output, ref position, preceding);
                token = Next();
            }

            while (true)
            {
                if (token < 16 && preceding == 0)
                {
                    preceding = checked(ExtendedLength(token, 15) + 3);
                    Literals(output, ref position, preceding);
                    token = Next();
                }

                int distance;
                int count;
                int trailing;
                if (token >= 64)
                {
                    count = (token >> 5) + 1;
                    distance = 1 + ((token >> 2) & 7) + (Next() << 3);
                    trailing = token & 3;
                }
                else if (token >= 16)
                {
                    int mask = token >= 32 ? 31 : 7;
                    count = checked(ExtendedLength(token & mask, mask) + 2);
                    int offset = Next() | (Next() << 8);
                    trailing = offset & 3;
                    distance = offset >> 2;
                    if (token >= 32)
                        distance++;
                    else
                    {
                        distance += (token & 8) << 11;
                        if (distance == 0)
                        {
                            if (count != 3 || trailing != 0 || position != outputSize || _cursor != _end || _remaining != 0)
                                throw new OverflowException("LZO input or output length mismatch.");
                            return output;
                        }
                        distance += 0x4000;
                    }
                }
                else
                {
                    count = preceding >= 4 ? 3 : 2;
                    distance = (preceding >= 4 ? 2049 : 1) + (token >> 2) + (Next() << 2);
                    trailing = token & 3;
                }

                if (distance > position || count > outputSize - position)
                    throw new OverflowException("Invalid LZO match.");
                // Overlapping matches repeat newly produced bytes, unlike a block copy.
                int end = position + count;
                while (position < end)
                {
                    // A single overlapping match can expand far beyond one input block.
                    if (position >= nextCheck)
                    {
                        _cancellation.ThrowIfCancellationRequested();
                        nextCheck = position + Math.Min(outputSize - position, 64 * 1024);
                    }
                    int limit = Math.Min(end, nextCheck);
                    while (position < limit)
                    {
                        output[position] = output[position - distance];
                        position++;
                    }
                }
                preceding = trailing;
                for (int i = 0; i < trailing; i++)
                {
                    if (position == outputSize)
                        throw new OverflowException("Output Overrun");
                    output[position++] = (byte)Next();
                }
                token = Next();
            }
        }
    }
}
