// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Bink
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Runtime.CompilerServices;

    public sealed class BinkVideoDecoder
    {
        private enum BlockType
        {
            Skip = 0,
            Scaled = 1,
            Motion = 2,
            Run = 3,
            Residue = 4,
            Intra = 5,
            Fill = 6,
            Inter = 7,
            Pattern = 8,
            Raw = 9,
        }

        private const int BINK_SRC_BLOCK_TYPES = 0;
        private const int BINK_SRC_SUB_BLOCK_TYPES = 1;
        private const int BINK_SRC_COLORS = 2;
        private const int BINK_SRC_PATTERN = 3;
        private const int BINK_SRC_X_OFF = 4;
        private const int BINK_SRC_Y_OFF = 5;
        private const int BINK_SRC_INTRA_DC = 6;
        private const int BINK_SRC_INTER_DC = 7;
        private const int BINK_SRC_RUN = 8;
        private const int BINK_NB_SRC = 9;

        private const int BINKB_SRC_BLOCK_TYPES = 0;
        private const int BINKB_SRC_COLORS = 1;
        private const int BINKB_SRC_PATTERN = 2;
        private const int BINKB_SRC_X_OFF = 3;
        private const int BINKB_SRC_Y_OFF = 4;
        private const int BINKB_SRC_INTRA_DC = 5;
        private const int BINKB_SRC_INTER_DC = 6;
        private const int BINKB_SRC_INTRA_Q = 7;
        private const int BINKB_SRC_INTER_Q = 8;
        private const int BINKB_SRC_INTER_COEFS = 9;
        private const int BINKB_NB_SRC = 10;
        private const int BINKB_LENGTH_BITS = 13;

        private static readonly byte[] BinkBBundleSizes = { 4, 8, 8, 5, 5, 11, 11, 4, 4, 7 };
        private static readonly bool[] BinkBBundleSigned = { false, false, false, true, true, false, true, false, false, false };
        private static readonly byte[] RleLens = { 4, 8, 12, 32 };

        private sealed class Tree
        {
            public int VlcNum;
            public readonly byte[] Syms = new byte[16];
        }

        private sealed class Bundle
        {
            public int Len;
            public readonly Tree Tree = new Tree();
            public byte[] Data;
            public int CurDec;
            public bool DecActive;
            public int CurPtr;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public int Consume(int bytes)
            {
                if (CurDec - CurPtr < bytes)
                    throw new InvalidDataException("Not enough decoded Bink bundle values.");
                int offset = CurPtr;
                CurPtr += bytes;
                return offset;
            }
        }

        private readonly BinkVideoInfo _info;
        private readonly Bundle[] _bundles;
        private readonly Tree[] _colHigh = new Tree[16];
        private int _colLastVal;

        private byte[][] _curPlanes;
        private byte[][] _prevPlanes;
        private readonly int[] _strides;
        private readonly int[] _planeHeights;
        private int _frameNum;

        // Reusable scratch buffers (zero per-frame allocations)
        private readonly byte[] _treeTmp1 = new byte[16];
        private readonly byte[] _treeTmp2 = new byte[16];
        private readonly int[] _dctBlock = new int[64];
        private readonly int[] _idctTemp = new int[64];
        private readonly short[] _residueBlock = new short[64];
        private readonly byte[] _ublock = new byte[64];
        private readonly int[] _coordMap = new int[64];
        private readonly int[] _coefList = new int[128];
        private readonly int[] _modeList = new int[128];
        private readonly int[] _coefIdx = new int[64];
        private readonly byte[] _overlapTmp = new byte[64];

        public int Width => _info.Width;
        public int Height => _info.Height;
        public int YStride => _strides[0];
        public int UvStride => _strides[1];
        public int YPaddedHeight => _planeHeights[0];
        public int UvPaddedHeight => _planeHeights[1];

        public byte[] YPlane => _curPlanes[0];
        public byte[] UPlane => _curPlanes[1];
        public byte[] VPlane => _curPlanes[2];
        public byte[] AlphaPlane => _info.HasAlpha ? _curPlanes[3] : null;

        public BinkVideoDecoder(BinkVideoInfo info)
        {
            _info = info ?? throw new ArgumentNullException(nameof(info));

            int bwY = (_info.Width + 7) >> 3;
            int bhY = (_info.Height + 7) >> 3;
            int bwC = (_info.Width + 15) >> 4;
            int bhC = (_info.Height + 15) >> 4;

            // Pad to even block counts so 16x16 scaled blocks never overrun plane buffers.
            int yStride = ((bwY + 1) & ~1) * 8;
            int yHeight = ((bhY + 1) & ~1) * 8;
            int uvStride = ((bwC + 1) & ~1) * 8;
            int uvHeight = ((bhC + 1) & ~1) * 8;

            int planeCount = _info.HasAlpha ? 4 : 3;
            _strides = new int[planeCount];
            _planeHeights = new int[planeCount];
            _curPlanes = new byte[planeCount][];
            _prevPlanes = new byte[planeCount][];

            for (int p = 0; p < planeCount; p++)
            {
                bool isChroma = p == 1 || p == 2;
                int stride = isChroma ? uvStride : yStride;
                int height = isChroma ? uvHeight : yHeight;
                _strides[p] = stride;
                _planeHeights[p] = height;
                _curPlanes[p] = new byte[stride * height];
                _prevPlanes[p] = new byte[stride * height];
            }

            _bundles = new Bundle[_info.Version > 'b' ? BINK_NB_SRC : BINKB_NB_SRC];
            for (int i = 0; i < _bundles.Length; i++)
                _bundles[i] = new Bundle();

            // One refill fits in the length field. Luma has the widest rows,
            // and DC coefficients occupy two bytes per value.
            InitLengths(Math.Max(_info.Width, 8), bwY);
            int planeBytes = Math.Max(64, bwY * bhY * 64);
            for (int i = 0; i < _bundles.Length; i++)
            {
                int valueBytes = i is BINK_SRC_INTRA_DC or BINK_SRC_INTER_DC ? 2 : 1;
                int capacity = valueBytes << _bundles[i].Len;
                if (_info.Version <= 'b')
                {
                    // Version B uses fixed 13-bit lengths and a different DC layout.
                    int bytes = BinkBBundleSizes[i] > 8 ? 2 : 1;
                    capacity = Math.Max(capacity, bytes << BINKB_LENGTH_BITS);
                }
                _bundles[i].Data = new byte[Math.Min(planeBytes, capacity)];
            }

            for (int i = 0; i < 16; i++)
            {
                _colHigh[i] = new Tree();
            }
        }

        public void CopyRgba32(Span<byte> destination)
        {
            if (destination.Length < checked(Width * Height * 4))
                throw new ArgumentException("Expected a full RGBA32 frame.", nameof(destination));

            bool fullRange = _info.Version == 'k';
            int scale = fullRange ? 256 : 298;
            int bias = fullRange ? 128 : 128 - 16 * 298;
            int redV = fullRange ? 359 : 409;
            int greenU = fullRange ? 88 : 100;
            int greenV = fullRange ? 183 : 208;
            int blueU = fullRange ? 454 : 516;
            byte[] luma = YPlane, u = UPlane, v = VPlane, alpha = AlphaPlane;
            int width = Width;
            int dst = 0;
            for (int y = 0; y < Height; y++)
            {
                int row = y * YStride;
                int uv = (y >> 1) * UvStride;
                // YUV420 shares chroma between adjacent pixels. Fold rounding and
                // the limited-range luma offset into each pair's channel deltas.
                for (int x = 0; x < width; x += 2, uv++)
                {
                    int d = u[uv] - 128;
                    int e = v[uv] - 128;
                    int r = bias + redV * e;
                    int g = bias - greenU * d - greenV * e;
                    int b = bias + blueU * d;
                    WritePixel(destination, dst, scale * luma[row + x], r, g, b);
                    dst += 4;
                    if (x + 1 < width)
                    {
                        WritePixel(destination, dst, scale * luma[row + x + 1], r, g, b);
                        dst += 4;
                    }
                }

                // Keep the opaque path free of per-pixel alpha checks.
                if (alpha != null)
                {
                    int firstAlpha = dst - width * 4 + 3;
                    for (int x = 0; x < width; x++)
                        destination[firstAlpha + x * 4] = alpha[row + x];
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WritePixel(Span<byte> pixels, int offset, int y, int r, int g, int b)
        {
            pixels[offset] = ClampToByte((y + r) >> 8);
            pixels[offset + 1] = ClampToByte((y + g) >> 8);
            pixels[offset + 2] = ClampToByte((y + b) >> 8);
            pixels[offset + 3] = 255;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte ClampToByte(int value) =>
            (uint)value <= 255 ? (byte)value : value < 0 ? (byte)0 : (byte)255;

        public void Reset()
        {
            _frameNum = 0;
            for (int p = 0; p < _curPlanes.Length; p++)
            {
                Array.Clear(_curPlanes[p], 0, _curPlanes[p].Length);
                Array.Clear(_prevPlanes[p], 0, _prevPlanes[p].Length);
            }
        }

        public void DecodeFrame(ReadOnlySpan<byte> videoPacket)
        {
            if (_frameNum > 0)
            {
                byte[][] tmp = _prevPlanes;
                _prevPlanes = _curPlanes;
                _curPlanes = tmp;
            }

            BinkBitReader gb = new BinkBitReader(videoPacket);

            if (_info.HasAlpha)
            {
                if (_info.Version >= 'i')
                {
                    gb.SkipBits(32);
                }
                DecodePlane(ref gb, 3, isChroma: false);
            }

            if (_info.Version >= 'i')
            {
                gb.SkipBits(32);
            }

            _frameNum++;

            for (int plane = 0; plane < 3; plane++)
            {
                int planeIdx = (plane == 0 || !_info.SwapPlanes) ? plane : (plane ^ 3);
                if (_info.Version > 'b')
                {
                    DecodePlane(ref gb, planeIdx, isChroma: plane != 0);
                }
                else
                {
                    DecodePlaneVersionB(ref gb, planeIdx, isKey: _frameNum == 1, isChroma: plane != 0);
                }

                if (gb.BitsLeft <= 0)
                {
                    break;
                }
            }
        }

        private void InitLengths(int width, int bw)
        {
            width = (width + 7) & ~7;

            _bundles[BINK_SRC_BLOCK_TYPES].Len = Log2((width >> 3) + 511) + 1;
            _bundles[BINK_SRC_SUB_BLOCK_TYPES].Len = Log2((width >> 4) + 511) + 1;
            _bundles[BINK_SRC_COLORS].Len = Log2(bw * 64 + 511) + 1;

            int dcAndMotionLen = Log2((width >> 3) + 511) + 1;
            _bundles[BINK_SRC_INTRA_DC].Len = dcAndMotionLen;
            _bundles[BINK_SRC_INTER_DC].Len = dcAndMotionLen;
            _bundles[BINK_SRC_X_OFF].Len = dcAndMotionLen;
            _bundles[BINK_SRC_Y_OFF].Len = dcAndMotionLen;

            _bundles[BINK_SRC_PATTERN].Len = Log2((bw << 3) + 511) + 1;
            _bundles[BINK_SRC_RUN].Len = Log2(bw * 48 + 511) + 1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Log2(int v)
        {
            int r = 0;
            while ((v >>= 1) != 0)
            {
                r++;
            }
            return r;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int GetHuff(ref BinkBitReader gb, Tree tree)
        {
            int vlcNum = tree.VlcNum;
            int idx = gb.PeekBits(BinkTables.VlcMaxBits[vlcNum]);
            byte sym = BinkTables.VlcTables[vlcNum][idx];
            gb.SkipBits(BinkTables.TreeLens[vlcNum][sym]);
            return tree.Syms[sym];
        }

        private static void Merge(ref BinkBitReader gb, byte[] dst, int dstOff, byte[] src, int srcOff, int size)
        {
            int src2Off = srcOff + size;
            int size1 = size;
            int size2 = size;

            do
            {
                if (gb.ReadBit() == 0)
                {
                    dst[dstOff++] = src[srcOff++];
                    size1--;
                }
                else
                {
                    dst[dstOff++] = src[src2Off++];
                    size2--;
                }
            } while (size1 > 0 && size2 > 0);

            while (size1-- > 0)
            {
                dst[dstOff++] = src[srcOff++];
            }
            while (size2-- > 0)
            {
                dst[dstOff++] = src[src2Off++];
            }
        }

        private void ReadTree(ref BinkBitReader gb, Tree tree)
        {
            if (gb.BitsLeft < 4)
            {
                throw new InvalidDataException("Unexpected end of Bink stream while reading Huffman tree.");
            }

            tree.VlcNum = gb.ReadBits(4);
            if (tree.VlcNum == 0)
            {
                for (int i = 0; i < 16; i++)
                {
                    tree.Syms[i] = (byte)i;
                }
                return;
            }

            if (gb.ReadBit() != 0)
            {
                Array.Clear(_treeTmp1, 0, 16);
                int len = gb.ReadBits(3);
                for (int i = 0; i <= len; i++)
                {
                    byte sym = (byte)gb.ReadBits(4);
                    tree.Syms[i] = sym;
                    _treeTmp1[sym] = 1;
                }
                for (int i = 0; i < 16 && len < 15; i++)
                {
                    if (_treeTmp1[i] == 0)
                    {
                        tree.Syms[++len] = (byte)i;
                    }
                }
            }
            else
            {
                byte[] inArr = _treeTmp1;
                byte[] outArr = _treeTmp2;
                int len = gb.ReadBits(2);
                for (int i = 0; i < 16; i++)
                {
                    inArr[i] = (byte)i;
                }
                for (int i = 0; i <= len; i++)
                {
                    int size = 1 << i;
                    for (int t = 0; t < 16; t += size << 1)
                    {
                        Merge(ref gb, outArr, t, inArr, t, size);
                    }
                    byte[] tmp = inArr;
                    inArr = outArr;
                    outArr = tmp;
                }
                Array.Copy(inArr, tree.Syms, 16);
            }
        }

        private void ReadBundle(ref BinkBitReader gb, int bundleNum)
        {
            if (bundleNum == BINK_SRC_COLORS)
            {
                for (int i = 0; i < 16; i++)
                {
                    ReadTree(ref gb, _colHigh[i]);
                }
                _colLastVal = 0;
            }

            if (bundleNum != BINK_SRC_INTRA_DC && bundleNum != BINK_SRC_INTER_DC)
            {
                ReadTree(ref gb, _bundles[bundleNum].Tree);
            }

            _bundles[bundleNum].CurDec = 0;
            _bundles[bundleNum].CurPtr = 0;
            _bundles[bundleNum].DecActive = true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CheckReadVal(ref BinkBitReader gb, Bundle b, out int t)
        {
            if (!b.DecActive || b.CurDec > b.CurPtr)
            {
                t = 0;
                return false;
            }

            // Refill only after all prior values have been consumed. Unread
            // values can span multiple block rows and must stay in place.
            b.CurDec = 0;
            b.CurPtr = 0;
            t = gb.ReadBits(b.Len);
            if (t == 0)
            {
                b.DecActive = false;
                return false;
            }

            return true;
        }

        private static void ReadRuns(ref BinkBitReader gb, Bundle b)
        {
            if (!CheckReadVal(ref gb, b, out int t))
            {
                return;
            }

            int decEnd = b.CurDec + t;
            if (decEnd > b.Data.Length)
            {
                throw new InvalidDataException("Bink run value went out of bounds.");
            }
            if (gb.BitsLeft < 1)
            {
                throw new InvalidDataException("Unexpected end of Bink stream in ReadRuns.");
            }

            if (gb.ReadBit() != 0)
            {
                byte v = (byte)gb.ReadBits(4);
                Array.Fill(b.Data, v, b.CurDec, t);
                b.CurDec = decEnd;
            }
            else
            {
                while (b.CurDec < decEnd)
                {
                    b.Data[b.CurDec++] = (byte)GetHuff(ref gb, b.Tree);
                }
            }
        }

        private static void ReadMotionValues(ref BinkBitReader gb, Bundle b)
        {
            if (!CheckReadVal(ref gb, b, out int t))
            {
                return;
            }

            int decEnd = b.CurDec + t;
            if (decEnd > b.Data.Length)
            {
                throw new InvalidDataException("Too many Bink motion values.");
            }
            if (gb.BitsLeft < 1)
            {
                throw new InvalidDataException("Unexpected end of Bink stream in ReadMotionValues.");
            }

            if (gb.ReadBit() != 0)
            {
                int v = gb.ReadBits(4);
                if (v != 0)
                {
                    int sign = -gb.ReadBit();
                    v = (v ^ sign) - sign;
                }
                Array.Fill(b.Data, unchecked((byte)v), b.CurDec, t);
                b.CurDec = decEnd;
            }
            else
            {
                while (b.CurDec < decEnd)
                {
                    int v = GetHuff(ref gb, b.Tree);
                    if (v != 0)
                    {
                        int sign = -gb.ReadBit();
                        v = (v ^ sign) - sign;
                    }
                    b.Data[b.CurDec++] = unchecked((byte)v);
                }
            }
        }

        private void ReadBlockTypes(ref BinkBitReader gb, Bundle b)
        {
            if (!CheckReadVal(ref gb, b, out int t))
            {
                return;
            }

            if (_info.Version == 'k')
            {
                t ^= 0xBB;
                if (t == 0)
                {
                    b.DecActive = false;
                    return;
                }
            }

            int decEnd = b.CurDec + t;
            if (decEnd > b.Data.Length)
            {
                throw new InvalidDataException("Too many Bink block type values.");
            }
            if (gb.BitsLeft < 1)
            {
                throw new InvalidDataException("Unexpected end of Bink stream in ReadBlockTypes.");
            }

            if (gb.ReadBit() != 0)
            {
                byte v = (byte)gb.ReadBits(4);
                Array.Fill(b.Data, v, b.CurDec, t);
                b.CurDec = decEnd;
            }
            else
            {
                byte last = 0;
                while (b.CurDec < decEnd)
                {
                    int v = GetHuff(ref gb, b.Tree);
                    if (v < 12)
                    {
                        last = (byte)v;
                        b.Data[b.CurDec++] = last;
                    }
                    else
                    {
                        int run = RleLens[v - 12];
                        if (decEnd - b.CurDec < run)
                        {
                            throw new InvalidDataException("Bink block type RLE run out of bounds.");
                        }
                        Array.Fill(b.Data, last, b.CurDec, run);
                        b.CurDec += run;
                    }
                }
            }
        }

        private static void ReadPatterns(ref BinkBitReader gb, Bundle b)
        {
            if (!CheckReadVal(ref gb, b, out int t))
            {
                return;
            }

            int decEnd = b.CurDec + t;
            if (decEnd > b.Data.Length)
            {
                throw new InvalidDataException("Too many Bink pattern values.");
            }

            while (b.CurDec < decEnd)
            {
                if (gb.BitsLeft < 2)
                {
                    throw new InvalidDataException("Unexpected end of Bink stream in ReadPatterns.");
                }
                int v = GetHuff(ref gb, b.Tree);
                v |= GetHuff(ref gb, b.Tree) << 4;
                b.Data[b.CurDec++] = (byte)v;
            }
        }

        private void ReadColors(ref BinkBitReader gb, Bundle b)
        {
            if (!CheckReadVal(ref gb, b, out int t))
            {
                return;
            }

            int decEnd = b.CurDec + t;
            if (decEnd > b.Data.Length)
            {
                throw new InvalidDataException("Too many Bink color values.");
            }
            if (gb.BitsLeft < 1)
            {
                throw new InvalidDataException("Unexpected end of Bink stream in ReadColors.");
            }

            bool isPreI = _info.Version < 'i';
            if (gb.ReadBit() != 0)
            {
                _colLastVal = GetHuff(ref gb, _colHigh[_colLastVal]);
                int v = GetHuff(ref gb, b.Tree);
                v = (_colLastVal << 4) | v;
                if (isPreI)
                {
                    int sign = ((sbyte)v) >> 7;
                    v = ((v & 0x7F) ^ sign) - sign;
                    v += 0x80;
                }
                Array.Fill(b.Data, (byte)v, b.CurDec, t);
                b.CurDec = decEnd;
            }
            else
            {
                while (b.CurDec < decEnd)
                {
                    if (gb.BitsLeft < 2)
                    {
                        throw new InvalidDataException("Unexpected end of Bink stream in ReadColors.");
                    }
                    _colLastVal = GetHuff(ref gb, _colHigh[_colLastVal]);
                    int v = GetHuff(ref gb, b.Tree);
                    v = (_colLastVal << 4) | v;
                    if (isPreI)
                    {
                        int sign = ((sbyte)v) >> 7;
                        v = ((v & 0x7F) ^ sign) - sign;
                        v += 0x80;
                    }
                    b.Data[b.CurDec++] = (byte)v;
                }
            }
        }

        private static void ReadDcs(ref BinkBitReader gb, Bundle b, int startBits, int hasSign)
        {
            if (!CheckReadVal(ref gb, b, out int len))
            {
                return;
            }

            if (gb.BitsLeft < startBits - hasSign)
            {
                throw new InvalidDataException("Unexpected end of Bink stream in ReadDcs.");
            }

            int dst = b.CurDec;
            int dstEnd = b.Data.Length;

            int v = gb.ReadBits(startBits - hasSign);
            if (v != 0 && hasSign != 0)
            {
                int sign = -gb.ReadBit();
                v = (v ^ sign) - sign;
            }

            if (dstEnd - dst < 2)
            {
                throw new InvalidDataException("Bink DC buffer overflow.");
            }

            BinaryPrimitives.WriteInt16LittleEndian(b.Data.AsSpan(dst, 2), (short)v);
            dst += 2;
            len--;

            for (int i = 0; i < len; i += 8)
            {
                int len2 = Math.Min(len - i, 8);
                if (dstEnd - dst < len2 * 2)
                {
                    throw new InvalidDataException("Bink DC buffer overflow.");
                }

                int bsize = gb.ReadBits(4);
                if (bsize != 0)
                {
                    for (int j = 0; j < len2; j++)
                    {
                        int v2 = gb.ReadBits(bsize);
                        if (v2 != 0)
                        {
                            int sign = -gb.ReadBit();
                            v2 = (v2 ^ sign) - sign;
                        }
                        v += v2;
                        if (v < -32768 || v > 32767)
                        {
                            throw new InvalidDataException($"Bink DC value went out of bounds: {v}");
                        }
                        BinaryPrimitives.WriteInt16LittleEndian(b.Data.AsSpan(dst, 2), (short)v);
                        dst += 2;
                    }
                }
                else
                {
                    short sv = (short)v;
                    for (int j = 0; j < len2; j++)
                    {
                        BinaryPrimitives.WriteInt16LittleEndian(b.Data.AsSpan(dst, 2), sv);
                        dst += 2;
                    }
                }
            }

            b.CurDec = dst;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int GetValue(int bundle)
        {
            Bundle b = _bundles[bundle];
            if (bundle < BINK_SRC_X_OFF || bundle == BINK_SRC_RUN)
            {
                return b.Data[b.Consume(1)];
            }
            if (bundle == BINK_SRC_X_OFF || bundle == BINK_SRC_Y_OFF)
            {
                return (sbyte)b.Data[b.Consume(1)];
            }

            return BinaryPrimitives.ReadInt16LittleEndian(b.Data.AsSpan(b.Consume(2), 2));
        }

        private int ReadDctCoeffs(ref BinkBitReader gb, int[] block, byte[] scan, out int coefCount, int q)
        {
            if (gb.BitsLeft < 4)
            {
                throw new InvalidDataException("Unexpected end of Bink stream in ReadDctCoeffs.");
            }

            int listStart = 64;
            int listEnd = 64;

            _coefList[listEnd] = 4;
            _modeList[listEnd++] = 0;
            _coefList[listEnd] = 24;
            _modeList[listEnd++] = 0;
            _coefList[listEnd] = 44;
            _modeList[listEnd++] = 0;
            _coefList[listEnd] = 1;
            _modeList[listEnd++] = 3;
            _coefList[listEnd] = 2;
            _modeList[listEnd++] = 3;
            _coefList[listEnd] = 3;
            _modeList[listEnd++] = 3;

            coefCount = 0;
            for (int bits = gb.ReadBits(4) - 1; bits >= 0; bits--)
            {
                int listPos = listStart;
                while (listPos < listEnd)
                {
                    if ((_modeList[listPos] | _coefList[listPos]) == 0 || gb.ReadBit() == 0)
                    {
                        listPos++;
                        continue;
                    }

                    int ccoef = _coefList[listPos];
                    int mode = _modeList[listPos];
                    switch (mode)
                    {
                        case 0:
                            _coefList[listPos] = ccoef + 4;
                            _modeList[listPos] = 1;
                            goto case 2;
                        case 2:
                            if (mode == 2)
                            {
                                _coefList[listPos] = 0;
                                _modeList[listPos++] = 0;
                            }
                            for (int i = 0; i < 4; i++, ccoef++)
                            {
                                if (gb.ReadBit() != 0)
                                {
                                    _coefList[--listStart] = ccoef;
                                    _modeList[listStart] = 3;
                                }
                                else
                                {
                                    int t;
                                    if (bits == 0)
                                    {
                                        t = 1 - (gb.ReadBit() << 1);
                                    }
                                    else
                                    {
                                        t = gb.ReadBits(bits) | (1 << bits);
                                        int sign = -gb.ReadBit();
                                        t = (t ^ sign) - sign;
                                    }
                                    block[scan[ccoef]] = t;
                                    _coefIdx[coefCount++] = ccoef;
                                }
                            }
                            break;
                        case 1:
                            _modeList[listPos] = 2;
                            for (int i = 0; i < 3; i++)
                            {
                                ccoef += 4;
                                _coefList[listEnd] = ccoef;
                                _modeList[listEnd++] = 2;
                            }
                            break;
                        case 3:
                        {
                            int t;
                            if (bits == 0)
                            {
                                t = 1 - (gb.ReadBit() << 1);
                            }
                            else
                            {
                                t = gb.ReadBits(bits) | (1 << bits);
                                int sign = -gb.ReadBit();
                                t = (t ^ sign) - sign;
                            }
                            block[scan[ccoef]] = t;
                            _coefIdx[coefCount++] = ccoef;
                            _coefList[listPos] = 0;
                            _modeList[listPos++] = 0;
                            break;
                        }
                    }
                }
            }

            int quantIdx = q == -1 ? gb.ReadBits(4) : q;
            if ((uint)quantIdx > 15U)
            {
                throw new InvalidDataException($"Bink quant index {quantIdx} out of range.");
            }

            return quantIdx;
        }

        private void UnquantizeDctCoeffs(int[] block, int[] quant, int coefCount, byte[] scan)
        {
            block[0] = (block[0] * quant[0]) >> 11;
            for (int i = 0; i < coefCount; i++)
            {
                int idx = _coefIdx[i];
                int scanIdx = scan[idx];
                block[scanIdx] = (block[scanIdx] * quant[idx]) >> 11;
            }
        }

        private void UnquantizeDctCoeffsFlat(int[] block, int[] quantFlat, int quantOffset, int coefCount, byte[] scan)
        {
            block[0] = (block[0] * quantFlat[quantOffset]) >> 11;
            for (int i = 0; i < coefCount; i++)
            {
                int idx = _coefIdx[i];
                int scanIdx = scan[idx];
                block[scanIdx] = (block[scanIdx] * quantFlat[quantOffset + idx]) >> 11;
            }
        }

        private void ReadResidue(ref BinkBitReader gb, short[] block, int masksCount)
        {
            int listStart = 64;
            int listEnd = 64;
            int nzCoeffCount = 0;
            byte[] scan = BinkTables.Scan;

            _coefList[listEnd] = 4;
            _modeList[listEnd++] = 0;
            _coefList[listEnd] = 24;
            _modeList[listEnd++] = 0;
            _coefList[listEnd] = 44;
            _modeList[listEnd++] = 0;
            _coefList[listEnd] = 0;
            _modeList[listEnd++] = 2;

            for (int mask = 1 << gb.ReadBits(3); mask != 0; mask >>= 1)
            {
                for (int i = 0; i < nzCoeffCount; i++)
                {
                    if (gb.ReadBit() == 0)
                    {
                        continue;
                    }
                    int idx = _coefIdx[i];
                    if (block[idx] < 0)
                    {
                        block[idx] = (short)(block[idx] - mask);
                    }
                    else
                    {
                        block[idx] = (short)(block[idx] + mask);
                    }
                    masksCount--;
                    if (masksCount < 0)
                    {
                        return;
                    }
                }

                int listPos = listStart;
                while (listPos < listEnd)
                {
                    if ((_coefList[listPos] | _modeList[listPos]) == 0 || gb.ReadBit() == 0)
                    {
                        listPos++;
                        continue;
                    }

                    int ccoef = _coefList[listPos];
                    int mode = _modeList[listPos];
                    switch (mode)
                    {
                        case 0:
                            _coefList[listPos] = ccoef + 4;
                            _modeList[listPos] = 1;
                            goto case 2;
                        case 2:
                            if (mode == 2)
                            {
                                _coefList[listPos] = 0;
                                _modeList[listPos++] = 0;
                            }
                            for (int i = 0; i < 4; i++, ccoef++)
                            {
                                if (gb.ReadBit() != 0)
                                {
                                    _coefList[--listStart] = ccoef;
                                    _modeList[listStart] = 3;
                                }
                                else
                                {
                                    int scanIdx = scan[ccoef];
                                    _coefIdx[nzCoeffCount++] = scanIdx;
                                    int sign = -gb.ReadBit();
                                    block[scanIdx] = (short)((mask ^ sign) - sign);
                                    masksCount--;
                                    if (masksCount < 0)
                                    {
                                        return;
                                    }
                                }
                            }
                            break;
                        case 1:
                            _modeList[listPos] = 2;
                            for (int i = 0; i < 3; i++)
                            {
                                ccoef += 4;
                                _coefList[listEnd] = ccoef;
                                _modeList[listEnd++] = 2;
                            }
                            break;
                        case 3:
                        {
                            int scanIdx = scan[ccoef];
                            _coefIdx[nzCoeffCount++] = scanIdx;
                            int sign = -gb.ReadBit();
                            block[scanIdx] = (short)((mask ^ sign) - sign);
                            _coefList[listPos] = 0;
                            _modeList[listPos++] = 0;
                            masksCount--;
                            if (masksCount < 0)
                            {
                                return;
                            }
                            break;
                        }
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void CopyBlock8x8(byte[] dst, int dstOffset, byte[] src, int srcOffset, int stride)
        {
            for (int y = 0; y < 8; y++)
            {
                Buffer.BlockCopy(src, srcOffset + y * stride, dst, dstOffset + y * stride, 8);
            }
        }

        private void CopyBlock8x8Overlapped(byte[] plane, int dstOffset, int srcOffset, int stride)
        {
            for (int y = 0; y < 8; y++)
            {
                Buffer.BlockCopy(plane, srcOffset + y * stride, _overlapTmp, y * 8, 8);
            }
            for (int y = 0; y < 8; y++)
            {
                Buffer.BlockCopy(_overlapTmp, y * 8, plane, dstOffset + y * stride, 8);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void FillBlock(byte[] dst, int dstOffset, int stride, byte value, int size)
        {
            for (int y = 0; y < size; y++)
            {
                Array.Fill(dst, value, dstOffset + y * stride, size);
            }
        }

        private void PutPixels(byte[] dst, int dstOffset, byte[] prev, int prevOffset, int stride, int refEndOffset)
        {
            int xoff = GetValue(BINK_SRC_X_OFF);
            int yoff = GetValue(BINK_SRC_Y_OFF);
            int refOffset = prevOffset + xoff + yoff * stride;
            if (refOffset < 0 || refOffset > refEndOffset)
            {
                throw new InvalidDataException($"Bink copy out of bounds @{xoff}, {yoff}");
            }

            CopyBlock8x8(dst, dstOffset, prev, refOffset, stride);
        }

        private void DecodePlane(ref BinkBitReader gb, int planeIdx, bool isChroma)
        {
            int stride = _strides[planeIdx];
            int bw = isChroma ? (_info.Width + 15) >> 4 : (_info.Width + 7) >> 3;
            int bh = isChroma ? (_info.Height + 15) >> 4 : (_info.Height + 7) >> 3;
            int width = isChroma ? (_info.Width >> 1) : _info.Width;

            byte[] dstPlane = _curPlanes[planeIdx];
            byte[] prevPlane = _frameNum == 1 ? dstPlane : _prevPlanes[planeIdx];

            if (_info.Version == 'k' && gb.ReadBit() != 0)
            {
                byte fill = (byte)gb.ReadBits(8);
                // The last odd column or row also needs its own chroma sample.
                int fillWidth = isChroma ? (_info.Width + 1) >> 1 : _info.Width;
                int fillHeight = isChroma ? (_info.Height + 1) >> 1 : _info.Height;
                for (int y = 0; y < fillHeight; y++)
                {
                    Array.Fill(dstPlane, fill, y * stride, fillWidth);
                }
                gb.Align32();
                return;
            }

            InitLengths(Math.Max(width, 8), bw);
            for (int i = 0; i < BINK_NB_SRC; i++)
            {
                ReadBundle(ref gb, i);
            }

            int refEndOffset = (bw - 1 + stride * (bh - 1)) * 8;
            for (int i = 0; i < 64; i++)
            {
                _coordMap[i] = (i & 7) + (i >> 3) * stride;
            }

            for (int by = 0; by < bh; by++)
            {
                ReadBlockTypes(ref gb, _bundles[BINK_SRC_BLOCK_TYPES]);
                ReadBlockTypes(ref gb, _bundles[BINK_SRC_SUB_BLOCK_TYPES]);
                ReadColors(ref gb, _bundles[BINK_SRC_COLORS]);
                ReadPatterns(ref gb, _bundles[BINK_SRC_PATTERN]);
                ReadMotionValues(ref gb, _bundles[BINK_SRC_X_OFF]);
                ReadMotionValues(ref gb, _bundles[BINK_SRC_Y_OFF]);
                ReadDcs(ref gb, _bundles[BINK_SRC_INTRA_DC], 11, 0);
                ReadDcs(ref gb, _bundles[BINK_SRC_INTER_DC], 11, 1);
                ReadRuns(ref gb, _bundles[BINK_SRC_RUN]);

                int dstRowOffset = 8 * by * stride;
                int prevRowOffset = 8 * by * stride;

                for (int bx = 0; bx < bw; bx++)
                {
                    int dstOffset = dstRowOffset + bx * 8;
                    int prevOffset = prevRowOffset + bx * 8;

                    BlockType blk = (BlockType)GetValue(BINK_SRC_BLOCK_TYPES);
                    if (((by & 1) != 0 || (bx & 1) != 0) && blk == BlockType.Scaled)
                    {
                        bx++;
                        continue;
                    }

                    switch (blk)
                    {
                        case BlockType.Skip:
                            CopyBlock8x8(dstPlane, dstOffset, prevPlane, prevOffset, stride);
                            break;

                        case BlockType.Scaled:
                        {
                            BlockType subBlk = (BlockType)GetValue(BINK_SRC_SUB_BLOCK_TYPES);
                            switch (subBlk)
                            {
                                case BlockType.Run:
                                {
                                    if (gb.BitsLeft < 4)
                                    {
                                        throw new InvalidDataException("Unexpected end of Bink stream in scaled Run block.");
                                    }
                                    byte[] scan = BinkTables.Patterns[gb.ReadBits(4)];
                                    int scanIdx = 0;
                                    int i = 0;
                                    do
                                    {
                                        int run = GetValue(BINK_SRC_RUN) + 1;
                                        i += run;
                                        if (i > 64)
                                        {
                                            throw new InvalidDataException("Bink scaled run went out of bounds.");
                                        }
                                        if (gb.ReadBit() != 0)
                                        {
                                            byte v = (byte)GetValue(BINK_SRC_COLORS);
                                            for (int j = 0; j < run; j++)
                                            {
                                                _ublock[scan[scanIdx++]] = v;
                                            }
                                        }
                                        else
                                        {
                                            for (int j = 0; j < run; j++)
                                            {
                                                _ublock[scan[scanIdx++]] = (byte)GetValue(BINK_SRC_COLORS);
                                            }
                                        }
                                    } while (i < 63);
                                    if (i == 63)
                                    {
                                        _ublock[scan[scanIdx]] = (byte)GetValue(BINK_SRC_COLORS);
                                    }
                                    break;
                                }
                                case BlockType.Intra:
                                {
                                    Array.Clear(_dctBlock, 0, 64);
                                    _dctBlock[0] = GetValue(BINK_SRC_INTRA_DC);
                                    int quantIdx = ReadDctCoeffs(ref gb, _dctBlock, BinkTables.Scan, out int coefCount, -1);
                                    UnquantizeDctCoeffs(_dctBlock, BinkTables.IntraQuant[quantIdx], coefCount, BinkTables.Scan);
                                    BinkTables.IdctPut(_ublock, 0, 8, _dctBlock, _idctTemp);
                                    break;
                                }
                                case BlockType.Fill:
                                {
                                    byte v = (byte)GetValue(BINK_SRC_COLORS);
                                    FillBlock(dstPlane, dstOffset, stride, v, 16);
                                    break;
                                }
                                case BlockType.Pattern:
                                {
                                    byte c0 = (byte)GetValue(BINK_SRC_COLORS);
                                    byte c1 = (byte)GetValue(BINK_SRC_COLORS);
                                    for (int j = 0; j < 8; j++)
                                    {
                                        int pat = GetValue(BINK_SRC_PATTERN);
                                        int row = j * 8;
                                        for (int i = 0; i < 8; i++, pat >>= 1)
                                        {
                                            _ublock[row + i] = (pat & 1) == 0 ? c0 : c1;
                                        }
                                    }
                                    break;
                                }
                                case BlockType.Raw:
                                {
                                    Bundle colorBundle = _bundles[BINK_SRC_COLORS];
                                    Buffer.BlockCopy(colorBundle.Data, colorBundle.Consume(64), _ublock, 0, 64);
                                    break;
                                }
                                default:
                                    throw new InvalidDataException($"Incorrect Bink 16x16 block type {(int)subBlk}");
                            }

                            if (subBlk != BlockType.Fill)
                            {
                                BinkTables.ScaleBlock(_ublock, dstPlane, dstOffset, stride);
                            }
                            bx++;
                            break;
                        }

                        case BlockType.Motion:
                            PutPixels(dstPlane, dstOffset, prevPlane, prevOffset, stride, refEndOffset);
                            break;

                        case BlockType.Run:
                        {
                            byte[] scan = BinkTables.Patterns[gb.ReadBits(4)];
                            int scanIdx = 0;
                            int i = 0;
                            do
                            {
                                int run = GetValue(BINK_SRC_RUN) + 1;
                                i += run;
                                if (i > 64)
                                {
                                    throw new InvalidDataException("Bink run went out of bounds.");
                                }
                                if (gb.ReadBit() != 0)
                                {
                                    byte v = (byte)GetValue(BINK_SRC_COLORS);
                                    for (int j = 0; j < run; j++)
                                    {
                                        dstPlane[dstOffset + _coordMap[scan[scanIdx++]]] = v;
                                    }
                                }
                                else
                                {
                                    for (int j = 0; j < run; j++)
                                    {
                                        dstPlane[dstOffset + _coordMap[scan[scanIdx++]]] = (byte)GetValue(BINK_SRC_COLORS);
                                    }
                                }
                            } while (i < 63);
                            if (i == 63)
                            {
                                dstPlane[dstOffset + _coordMap[scan[scanIdx]]] = (byte)GetValue(BINK_SRC_COLORS);
                            }
                            break;
                        }

                        case BlockType.Residue:
                        {
                            PutPixels(dstPlane, dstOffset, prevPlane, prevOffset, stride, refEndOffset);
                            Array.Clear(_residueBlock, 0, 64);
                            int masksCount = gb.ReadBits(7);
                            ReadResidue(ref gb, _residueBlock, masksCount);
                            BinkTables.AddPixels8(dstPlane, dstOffset, stride, _residueBlock);
                            break;
                        }

                        case BlockType.Intra:
                        {
                            Array.Clear(_dctBlock, 0, 64);
                            _dctBlock[0] = GetValue(BINK_SRC_INTRA_DC);
                            int quantIdx = ReadDctCoeffs(ref gb, _dctBlock, BinkTables.Scan, out int coefCount, -1);
                            UnquantizeDctCoeffs(_dctBlock, BinkTables.IntraQuant[quantIdx], coefCount, BinkTables.Scan);
                            BinkTables.IdctPut(dstPlane, dstOffset, stride, _dctBlock, _idctTemp);
                            break;
                        }

                        case BlockType.Fill:
                        {
                            byte v = (byte)GetValue(BINK_SRC_COLORS);
                            FillBlock(dstPlane, dstOffset, stride, v, 8);
                            break;
                        }

                        case BlockType.Inter:
                        {
                            PutPixels(dstPlane, dstOffset, prevPlane, prevOffset, stride, refEndOffset);
                            Array.Clear(_dctBlock, 0, 64);
                            _dctBlock[0] = GetValue(BINK_SRC_INTER_DC);
                            int quantIdx = ReadDctCoeffs(ref gb, _dctBlock, BinkTables.Scan, out int coefCount, -1);
                            UnquantizeDctCoeffs(_dctBlock, BinkTables.InterQuant[quantIdx], coefCount, BinkTables.Scan);
                            BinkTables.IdctAdd(dstPlane, dstOffset, stride, _dctBlock, _idctTemp);
                            break;
                        }

                        case BlockType.Pattern:
                        {
                            byte c0 = (byte)GetValue(BINK_SRC_COLORS);
                            byte c1 = (byte)GetValue(BINK_SRC_COLORS);
                            for (int i = 0; i < 8; i++)
                            {
                                int pat = GetValue(BINK_SRC_PATTERN);
                                int row = dstOffset + i * stride;
                                for (int j = 0; j < 8; j++, pat >>= 1)
                                {
                                    dstPlane[row + j] = (pat & 1) == 0 ? c0 : c1;
                                }
                            }
                            break;
                        }

                        case BlockType.Raw:
                        {
                            Bundle colorBundle = _bundles[BINK_SRC_COLORS];
                            int colors = colorBundle.Consume(64);
                            for (int i = 0; i < 8; i++)
                            {
                                Buffer.BlockCopy(colorBundle.Data, colors + i * 8, dstPlane, dstOffset + i * stride, 8);
                            }
                            break;
                        }

                        default:
                            throw new InvalidDataException($"Unknown Bink block type {(int)blk}");
                    }
                }
            }

            gb.Align32();
        }

        private void BinkBReadBundle(ref BinkBitReader gb, int bundleNum)
        {
            int bits = BinkBBundleSizes[bundleNum];
            int mask = 1 << (bits - 1);
            bool isSigned = BinkBBundleSigned[bundleNum];
            Bundle b = _bundles[bundleNum];

            if (!CheckReadVal(ref gb, b, out int len))
            {
                return;
            }

            int byteWidth = bits <= 8 ? 1 : 2;
            if (b.Data.Length - b.CurDec < len * byteWidth)
            {
                throw new InvalidDataException("BinkB bundle overflow.");
            }

            if (bits <= 8)
            {
                for (int i = 0; i < len; i++)
                {
                    int val = gb.ReadBits(bits);
                    if (isSigned)
                    {
                        val -= mask;
                    }
                    b.Data[b.CurDec++] = unchecked((byte)val);
                }
            }
            else
            {
                for (int i = 0; i < len; i++)
                {
                    int val = gb.ReadBits(bits);
                    if (isSigned)
                    {
                        val -= mask;
                    }
                    BinaryPrimitives.WriteInt16LittleEndian(b.Data.AsSpan(b.CurDec, 2), (short)val);
                    b.CurDec += 2;
                }
            }
        }

        private int BinkBGetValue(int bundleNum)
        {
            Bundle b = _bundles[bundleNum];
            int bits = BinkBBundleSizes[bundleNum];
            if (bits <= 8)
            {
                int val = b.Data[b.Consume(1)];
                return BinkBBundleSigned[bundleNum] ? (sbyte)val : val;
            }

            return BinaryPrimitives.ReadInt16LittleEndian(b.Data.AsSpan(b.Consume(2), 2));
        }

        private void DecodePlaneVersionB(ref BinkBitReader gb, int planeIdx, bool isKey, bool isChroma)
        {
            int stride = _strides[planeIdx];
            int bw = isChroma ? (_info.Width + 15) >> 4 : (_info.Width + 7) >> 3;
            int bh = isChroma ? (_info.Height + 15) >> 4 : (_info.Height + 7) >> 3;
            int ybias = isKey ? -15 : 0;

            byte[] plane = _curPlanes[planeIdx];
            int refEndOffset = ((bh - 1) * stride + bw - 1) * 8;

            for (int i = 0; i < BINKB_NB_SRC; i++)
            {
                _bundles[i].CurDec = 0;
                _bundles[i].CurPtr = 0;
                _bundles[i].DecActive = true;
                _bundles[i].Len = BINKB_LENGTH_BITS;
            }

            for (int i = 0; i < 64; i++)
            {
                _coordMap[i] = (i & 7) + (i >> 3) * stride;
            }

            for (int by = 0; by < bh; by++)
            {
                for (int i = 0; i < BINKB_NB_SRC; i++)
                {
                    BinkBReadBundle(ref gb, i);
                }

                int rowOffset = 8 * by * stride;
                for (int bx = 0; bx < bw; bx++)
                {
                    int dstOffset = rowOffset + bx * 8;
                    int blk = BinkBGetValue(BINKB_SRC_BLOCK_TYPES);
                    switch (blk)
                    {
                        case 0:
                            break;
                        case 1:
                        {
                            byte[] scan = BinkTables.Patterns[gb.ReadBits(4)];
                            int scanIdx = 0;
                            int i = 0;
                            do
                            {
                                int mode = gb.ReadBit();
                                int run = gb.ReadBits(BinkTables.BinkBRunBits[i]) + 1;
                                i += run;
                                if (i > 64)
                                {
                                    throw new InvalidDataException("BinkB run went out of bounds.");
                                }
                                if (mode != 0)
                                {
                                    byte v = (byte)BinkBGetValue(BINKB_SRC_COLORS);
                                    for (int j = 0; j < run; j++)
                                    {
                                        plane[dstOffset + _coordMap[scan[scanIdx++]]] = v;
                                    }
                                }
                                else
                                {
                                    for (int j = 0; j < run; j++)
                                    {
                                        plane[dstOffset + _coordMap[scan[scanIdx++]]] = (byte)BinkBGetValue(BINKB_SRC_COLORS);
                                    }
                                }
                            } while (i < 63);
                            if (i == 63)
                            {
                                plane[dstOffset + _coordMap[scan[scanIdx]]] = (byte)BinkBGetValue(BINKB_SRC_COLORS);
                            }
                            break;
                        }
                        case 2:
                        {
                            Array.Clear(_dctBlock, 0, 64);
                            _dctBlock[0] = BinkBGetValue(BINKB_SRC_INTRA_DC);
                            int qp = BinkBGetValue(BINKB_SRC_INTRA_Q);
                            int quantIdx = ReadDctCoeffs(ref gb, _dctBlock, BinkTables.Scan, out int coefCount, qp);
                            UnquantizeDctCoeffsFlat(_dctBlock, BinkTables.BinkBIntraQuant, quantIdx * 64, coefCount, BinkTables.Scan);
                            BinkTables.IdctPut(plane, dstOffset, stride, _dctBlock, _idctTemp);
                            break;
                        }
                        case 3:
                        {
                            CopyMotionBinkB(plane, dstOffset, stride, ybias, refEndOffset);
                            Array.Clear(_residueBlock, 0, 64);
                            int masksCount = BinkBGetValue(BINKB_SRC_INTER_COEFS);
                            ReadResidue(ref gb, _residueBlock, masksCount);
                            BinkTables.AddPixels8(plane, dstOffset, stride, _residueBlock);
                            break;
                        }
                        case 4:
                        {
                            CopyMotionBinkB(plane, dstOffset, stride, ybias, refEndOffset);
                            Array.Clear(_dctBlock, 0, 64);
                            _dctBlock[0] = BinkBGetValue(BINKB_SRC_INTER_DC);
                            int qp = BinkBGetValue(BINKB_SRC_INTER_Q);
                            int quantIdx = ReadDctCoeffs(ref gb, _dctBlock, BinkTables.Scan, out int coefCount, qp);
                            UnquantizeDctCoeffsFlat(_dctBlock, BinkTables.BinkBInterQuant, quantIdx * 64, coefCount, BinkTables.Scan);
                            BinkTables.IdctAdd(plane, dstOffset, stride, _dctBlock, _idctTemp);
                            break;
                        }
                        case 5:
                            FillBlock(plane, dstOffset, stride, (byte)BinkBGetValue(BINKB_SRC_COLORS), 8);
                            break;
                        case 6:
                        {
                            byte c0 = (byte)BinkBGetValue(BINKB_SRC_COLORS);
                            byte c1 = (byte)BinkBGetValue(BINKB_SRC_COLORS);
                            for (int i = 0; i < 8; i++)
                            {
                                int pat = BinkBGetValue(BINKB_SRC_PATTERN);
                                int row = dstOffset + i * stride;
                                for (int j = 0; j < 8; j++, pat >>= 1)
                                {
                                    plane[row + j] = (pat & 1) == 0 ? c0 : c1;
                                }
                            }
                            break;
                        }
                        case 7:
                            CopyMotionBinkB(plane, dstOffset, stride, ybias, refEndOffset);
                            break;
                        case 8:
                        {
                            Bundle colorBundle = _bundles[BINKB_SRC_COLORS];
                            int colors = colorBundle.Consume(64);
                            for (int i = 0; i < 8; i++)
                            {
                                Buffer.BlockCopy(colorBundle.Data, colors + i * 8, plane, dstOffset + i * stride, 8);
                            }
                            break;
                        }
                        default:
                            throw new InvalidDataException($"Unknown BinkB block type {blk}");
                    }
                }
            }

            gb.Align32();
        }

        private void CopyMotionBinkB(byte[] plane, int dstOffset, int stride, int ybias, int refEndOffset)
        {
            int xoff = BinkBGetValue(BINKB_SRC_X_OFF);
            int yoff = BinkBGetValue(BINKB_SRC_Y_OFF) + ybias;
            int refOffset = dstOffset + xoff + yoff * stride;
            if (refOffset < 0 || refOffset > refEndOffset)
            {
                return;
            }
            if (refOffset + 8 * stride <= dstOffset || refOffset >= dstOffset + 8 * stride)
            {
                CopyBlock8x8(plane, dstOffset, plane, refOffset, stride);
            }
            else
            {
                CopyBlock8x8Overlapped(plane, dstOffset, refOffset, stride);
            }
        }
    }
}
