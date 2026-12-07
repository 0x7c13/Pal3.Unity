// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Bink
{
    using System;
    using System.IO;
    using System.Runtime.CompilerServices;

    /// <summary>
    /// Pure C# Bink Audio (RDFT and DCT) decoder matching FFmpeg's binkaudio.c.
    /// Outputs interleaved float PCM samples for up to 2 channels.
    /// </summary>
    public sealed class BinkAudioDecoder
    {
        private const int MAX_CHANNELS = 2;

        private readonly bool _useDct;
        private readonly bool _versionB;
        private readonly bool _version2;
        private readonly int _outputChannels;
        private readonly int _internalChannels;
        private readonly int _frameLen;
        private readonly int _overlapLen;
        private readonly int _blockSamplesPerChannel;
        private readonly int _numBands;
        private readonly float _root;
        private readonly int[] _bands = new int[26];
        private readonly float[] _quantTable = new float[96];
        private readonly float[] _quant = new float[25];
        private readonly float[][] _previous;
        private readonly float[][] _blockOut;
        private readonly float[] _coeffs;

        // Precomputed twiddle tables for RDFT / DCT-III / inverse complex FFT
        private readonly int _fftLen;
        private readonly int[] _bitRev;
        private readonly float[] _fftCos;
        private readonly float[] _fftSin;
        private readonly float[] _rdftCos;
        private readonly float[] _rdftSin;
        private readonly float[] _dctExp;
        private readonly float[] _fftRe;
        private readonly float[] _fftIm;

        private bool _first = true;

        public int SampleRate
        {
            get;
        }

        public int Channels => _outputChannels;
        public int MaxBlockOutputSamples => _blockSamplesPerChannel * _outputChannels;

        public BinkAudioDecoder(BinkVideoInfo videoInfo, BinkAudioTrackInfo trackInfo)
        {
            if (videoInfo == null)
                throw new ArgumentNullException(nameof(videoInfo));
            if (trackInfo == null)
                throw new ArgumentNullException(nameof(trackInfo));

            if (trackInfo.Channels < 1 || trackInfo.Channels > MAX_CHANNELS)
            {
                throw new NotSupportedException($"Unsupported Bink audio channel count: {trackInfo.Channels}");
            }

            SampleRate = trackInfo.SampleRate;
            _outputChannels = trackInfo.Channels;
            _useDct = trackInfo.UseDct;
            _versionB = videoInfo.Version == 'b';
            _version2 = false;

            int frameLenBits = SampleRate < 22050 ? 9 : SampleRate < 44100 ? 10 : 11;
            int effSampleRate = SampleRate;

            if (!_useDct)
            {
                effSampleRate *= _outputChannels;
                _internalChannels = 1;
                if (!_versionB && _outputChannels == 2)
                {
                    frameLenBits += 1;
                }
            }
            else
            {
                _internalChannels = _outputChannels;
            }

            _frameLen = 1 << frameLenBits;
            _overlapLen = _frameLen / 16;

            // In RDFT mode, stereo is interleaved within a single _frameLen transform;
            // in DCT mode, each channel runs its own _frameLen transform.
            int blockSize = (_frameLen - _overlapLen) * _internalChannels;
            _blockSamplesPerChannel = blockSize / _outputChannels;

            int sampleRateHalf = (effSampleRate + 1) / 2;
            _root = !_useDct
                ? 2.0f / (MathF.Sqrt(_frameLen) * 32768.0f)
                : _frameLen / (MathF.Sqrt(_frameLen) * 32768.0f);

            for (int i = 0; i < 96; i++)
            {
                _quantTable[i] = MathF.Exp(i * 0.15289164787221953823f) * _root;
            }

            for (_numBands = 1; _numBands < 25; _numBands++)
            {
                if (sampleRateHalf <= BinkTables.WmaCriticalFreqs[_numBands - 1])
                {
                    break;
                }
            }

            _bands[0] = 2;
            for (int i = 1; i < _numBands; i++)
            {
                _bands[i] = (BinkTables.WmaCriticalFreqs[i - 1] * _frameLen / sampleRateHalf) & ~1;
            }
            _bands[_numBands] = _frameLen;

            _previous = new float[_internalChannels][];
            _blockOut = new float[_internalChannels][];
            for (int ch = 0; ch < _internalChannels; ch++)
            {
                _previous[ch] = new float[_overlapLen];
                _blockOut[ch] = new float[_frameLen + 2];
            }
            _coeffs = new float[_frameLen + 2];

            // RDFT / DCT-III inverse transform setup matching FFmpeg av_tx
            int rdftLen = _frameLen;
            int len2 = rdftLen >> 1;
            int len4 = rdftLen >> 2;
            _fftLen = len2;
            _fftRe = new float[_fftLen];
            _fftIm = new float[_fftLen];
            _bitRev = BuildBitReverseTable(_fftLen);

            _fftCos = new float[_fftLen / 2];
            _fftSin = new float[_fftLen / 2];
            for (int i = 0; i < _fftLen / 2; i++)
            {
                double angle = 2.0 * Math.PI * i / _fftLen;
                _fftCos[i] = (float)Math.Cos(angle);
                _fftSin[i] = (float)Math.Sin(angle);
            }

            _rdftCos = new float[len4];
            _rdftSin = new float[len4];
            double f = 2.0 * Math.PI / rdftLen;
            for (int i = 0; i < len4; i++)
            {
                _rdftCos[i] = (float)Math.Cos(i * f);
                _rdftSin[i] = (float)Math.Cos(((rdftLen - i * 4) / 4.0) * f);
            }

            if (_useDct)
            {
                // DCT-III exp table for length = _frameLen (ff_tx_dct_init inv=1)
                int dctLen = _frameLen;
                double freq = Math.PI / (dctLen * 2.0);
                _dctExp = new float[dctLen + dctLen / 2];
                for (int i = 0; i < dctLen; i++)
                {
                    _dctExp[i] = (float)Math.Cos(i * freq);
                }
                for (int i = 0; i < dctLen / 2; i++)
                {
                    _dctExp[dctLen + i] = (float)(0.5 / Math.Sin((2 * i + 1) * freq));
                }
            }
        }

        public void Reset()
        {
            _first = true;
            for (int ch = 0; ch < _internalChannels; ch++)
            {
                Array.Clear(_previous[ch], 0, _previous[ch].Length);
            }
        }

        /// <summary>
        /// Decode one audio sub-packet (starting with 4-byte reported size) into interleaved float PCM.
        /// Returns total number of float elements written to <paramref name="interleavedOut"/>.
        /// </summary>
        public int DecodePacket(ReadOnlySpan<byte> packet, float[] interleavedOut)
        {
            if (packet.Length < 4)
            {
                return 0;
            }

            BinkBitReader gb = new BinkBitReader(packet);
            // Skip 4-byte reported decompressed byte count
            gb.SkipBits(32);

            int totalFloatsWritten = 0;
            while (gb.BitsLeft > 0)
            {
                if (!DecodeBlock(ref gb))
                {
                    break;
                }

                gb.Align32();

                int samplesToEmit = _frameLen - _overlapLen;
                if (_useDct)
                {
                    if (_outputChannels == 1)
                    {
                        Array.Copy(_blockOut[0], 0, interleavedOut, totalFloatsWritten, samplesToEmit);
                        totalFloatsWritten += samplesToEmit;
                    }
                    else
                    {
                        float[] left = _blockOut[0];
                        float[] right = _blockOut[1];
                        int dst = totalFloatsWritten;
                        for (int i = 0; i < samplesToEmit; i++)
                        {
                            interleavedOut[dst++] = left[i];
                            interleavedOut[dst++] = right[i];
                        }
                        totalFloatsWritten = dst;
                    }
                }
                else
                {
                    // RDFT output is already interleaved for stereo (or mono directly)
                    Array.Copy(_blockOut[0], 0, interleavedOut, totalFloatsWritten, samplesToEmit);
                    totalFloatsWritten += samplesToEmit;
                }
            }

            return totalFloatsWritten;
        }

        private bool DecodeBlock(ref BinkBitReader gb)
        {
            if (_useDct)
            {
                if (gb.BitsLeft < 2)
                {
                    return false;
                }
                gb.SkipBits(2);
            }

            int quantIdxSize = _version2 ? 7 : 8;
            for (int ch = 0; ch < _internalChannels; ch++)
            {
                if (_versionB)
                {
                    if (gb.BitsLeft < 64)
                    {
                        return false;
                    }
                    _coeffs[0] = Int32BitsToSingle(gb.ReadUInt32Bits(32)) * _root;
                    _coeffs[1] = Int32BitsToSingle(gb.ReadUInt32Bits(32)) * _root;
                }
                else
                {
                    if (gb.BitsLeft < 58)
                    {
                        return false;
                    }
                    _coeffs[0] = ReadBinkFloat(ref gb) * _root;
                    _coeffs[1] = ReadBinkFloat(ref gb) * _root;
                }

                if (gb.BitsLeft < _numBands * quantIdxSize)
                {
                    return false;
                }
                for (int i = 0; i < _numBands; i++)
                {
                    int value = gb.ReadBits(quantIdxSize);
                    _quant[i] = _quantTable[Math.Min(value, 95)];
                }

                int k = 0;
                float q = _quant[0];
                int idx = 2;
                while (idx < _frameLen)
                {
                    int j;
                    if (_versionB)
                    {
                        j = idx + 16;
                    }
                    else
                    {
                        if (gb.BitsLeft < 1)
                        {
                            return false;
                        }
                        int v = gb.ReadBit();
                        if (v != 0)
                        {
                            if (gb.BitsLeft < 4)
                            {
                                return false;
                            }
                            v = gb.ReadBits(4);
                            j = idx + BinkTables.AudioRleLengthTable[v] * 8;
                        }
                        else
                        {
                            j = idx + 8;
                        }
                    }

                    j = Math.Min(j, _frameLen);
                    if (gb.BitsLeft < 4)
                    {
                        return false;
                    }
                    int width = gb.ReadBits(4);
                    if (width == 0)
                    {
                        Array.Clear(_coeffs, idx, j - idx);
                        idx = j;
                        while (_bands[k] < idx)
                        {
                            q = _quant[k++];
                        }
                    }
                    else
                    {
                        while (idx < j)
                        {
                            if (_bands[k] == idx)
                            {
                                q = _quant[k++];
                            }
                            int coeff = gb.ReadBits(width);
                            if (coeff != 0)
                            {
                                _coeffs[idx] = gb.ReadBit() != 0 ? -q * coeff : q * coeff;
                            }
                            else
                            {
                                _coeffs[idx] = 0.0f;
                            }
                            idx++;
                        }
                    }
                }

                if (_useDct)
                {
                    _coeffs[0] /= 0.5f;
                    InverseDctIII(_coeffs, _blockOut[ch]);
                }
                else
                {
                    for (int i = 2; i < _frameLen; i += 2)
                    {
                        _coeffs[i + 1] = -_coeffs[i + 1];
                    }
                    _coeffs[_frameLen] = _coeffs[1];
                    _coeffs[_frameLen + 1] = 0.0f;
                    _coeffs[1] = 0.0f;
                    InverseRdftC2R(_coeffs, _blockOut[ch], _frameLen, scale: 0.5f);
                }
            }

            // Overlap-add across consecutive blocks
            int count = _overlapLen * _internalChannels;
            for (int ch = 0; ch < _internalChannels; ch++)
            {
                float[] outBuf = _blockOut[ch];
                float[] prevBuf = _previous[ch];
                if (!_first)
                {
                    int j = ch;
                    for (int i = 0; i < _overlapLen; i++, j += _internalChannels)
                    {
                        outBuf[i] = (prevBuf[i] * (count - j) + outBuf[i] * j) / count;
                    }
                }
                Array.Copy(outBuf, _frameLen - _overlapLen, prevBuf, 0, _overlapLen);
            }

            _first = false;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ReadBinkFloat(ref BinkBitReader gb)
        {
            int power = gb.ReadBits(5);
            uint mantissa = gb.ReadUInt32Bits(23);
            float f = ScaleB(mantissa, power - 23);
            if (gb.ReadBit() != 0)
            {
                f = -f;
            }
            return f;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ScaleB(float value, int exp)
        {
            return value * MathF.Pow(2.0f, exp);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe float Int32BitsToSingle(uint bits)
        {
            return *(float*)&bits;
        }

        private void InverseRdftC2R(float[] src, float[] dst, int rdftLen, float scale)
        {
            // Matches FFmpeg ff_tx_rdft_c2r with inv=1
            int len2 = rdftLen >> 1;
            int len4 = rdftLen >> 2;
            float m = 2.0f * scale;

            float fact0 = 0.5f * m;
            float fact1 = 0.5f * m;
            float fact2 = m;
            float fact3 = -m;
            float fact4 = 0.5f * m;
            float fact5 = -0.5f * m;
            float fact6 = -0.5f * m;
            float fact7 = 0.5f * m;

            float[] re = _fftRe;
            float[] im = _fftIm;

            for (int i = 0; i < len2; i++)
            {
                re[i] = src[i * 2];
                im[i] = src[i * 2 + 1];
            }

            im[0] = src[rdftLen];
            float dcRe = re[0];
            re[0] = (dcRe + im[0]) * fact0;
            im[0] = (dcRe - im[0]) * fact1;
            re[len4] *= fact2;
            im[len4] *= fact3;

            for (int i = 1; i < len4; i++)
            {
                int mirror = len2 - i;
                float t0Re = fact4 * (re[i] + re[mirror]);
                float t0Im = fact5 * (im[i] - im[mirror]);
                float t1Re = fact6 * (im[i] + im[mirror]);
                float t1Im = fact7 * (re[i] - re[mirror]);

                float cos = _rdftCos[i];
                float sin = _rdftSin[i];
                float t2Re = t1Re * cos - t1Im * sin;
                float t2Im = t1Re * sin + t1Im * cos;

                re[i] = t0Re + t2Re;
                im[i] = t2Im - t0Im;
                re[mirror] = t0Re - t2Re;
                im[mirror] = t2Im + t0Im;
            }

            InverseComplexFftInPlace(re, im, len2);

            for (int i = 0; i < len2; i++)
            {
                dst[i * 2] = re[i];
                dst[i * 2 + 1] = im[i];
            }
        }

        private void InverseDctIII(float[] src, float[] dst)
        {
            // Matches FFmpeg ff_tx_dctIII with inv=1, scale = 1.0f / _frameLen
            int len = _frameLen;
            int len2 = len >> 1;
            float[] exp = _dctExp;

            src[len] = 2.0f * src[len - 1];
            for (int i = len - 2; i >= 2; i -= 2)
            {
                float val1 = src[i];
                float val2 = src[i - 1] - src[i + 1];
                float c1 = exp[len - i];
                float c2 = exp[i];
                src[i] = val1 * c2 + val2 * c1;
                src[i + 1] = val1 * c1 - val2 * c2;
            }

            // ff_tx_dct_init(inv=1) calls rdft(len*2, inv=1, rsc = 0.5 * scale)
            float rsc = 0.5f / len;
            InverseRdftC2R(src, dst, len, rsc);

            for (int i = 0; i < len2; i++)
            {
                float in1 = dst[i];
                float in2 = dst[len - i - 1];
                float c = exp[len + i];
                float tmp1 = in1 + in2;
                float tmp2 = (in1 - in2) * c;
                dst[i] = tmp1 + tmp2;
                dst[len - i - 1] = tmp1 - tmp2;
            }
        }

        private void InverseComplexFftInPlace(float[] re, float[] im, int n)
        {
            for (int i = 0; i < n; i++)
            {
                int j = _bitRev[i];
                if (i < j)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }

            for (int size = 2; size <= n; size <<= 1)
            {
                int half = size >> 1;
                int step = _fftLen / size;
                for (int start = 0; start < n; start += size)
                {
                    int twIdx = 0;
                    for (int k = 0; k < half; k++)
                    {
                        int evenIdx = start + k;
                        int oddIdx = evenIdx + half;
                        float cos = _fftCos[twIdx];
                        float sin = _fftSin[twIdx];
                        twIdx += step;

                        float oddRe = re[oddIdx];
                        float oddIm = im[oddIdx];
                        float prodRe = oddRe * cos - oddIm * sin;
                        float prodIm = oddRe * sin + oddIm * cos;

                        re[oddIdx] = re[evenIdx] - prodRe;
                        im[oddIdx] = im[evenIdx] - prodIm;
                        re[evenIdx] += prodRe;
                        im[evenIdx] += prodIm;
                    }
                }
            }
        }

        private static int[] BuildBitReverseTable(int n)
        {
            int bits = 0;
            for (int tmp = n; tmp > 1; tmp >>= 1)
            {
                bits++;
            }

            int[] table = new int[n];
            for (int i = 0; i < n; i++)
            {
                int rev = 0;
                int x = i;
                for (int b = 0; b < bits; b++)
                {
                    rev = (rev << 1) | (x & 1);
                    x >>= 1;
                }
                table[i] = rev;
            }
            return table;
        }
    }
}
