// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Bink
{
    using System;
    using System.IO;

    public readonly struct BinkContentBounds
    {
        public readonly int X, Y, Width, Height;

        public BinkContentBounds(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }
    }

    public static class BinkVideoLayout
    {
        // Probe a bounded prefix, restoring the input for normal playback. Centered logos,
        // fades and dark shots alone cannot establish a full-width/full-height matte.
        public static BinkContentBounds DetectContentBounds(Stream stream)
        {
            long position = stream.Position;
            try
            {
                using var demuxer = new BinkDemuxer(stream, leaveOpen: true);
                var info = demuxer.Info;
                var full = new BinkContentBounds(0, 0, info.Width, info.Height);
                var video = new BinkVideoDecoder(info);
                int left = info.Width, top = info.Height, right = -1, bottom = -1;
                for (int frame = 0; frame < Math.Min(90, info.FrameCount); frame++)
                {
                    if (!demuxer.TryReadNextFrame(out ReadOnlySpan<byte> data, out var packet, out _, out _))
                        break;
                    if (packet.Length > 0)
                        video.DecodeFrame(data.Slice(packet.Offset, packet.Length));
                    if (frame % 3 != 0)
                        continue;
                    for (int y = 0; y < info.Height; y++)
                    {
                        // Only the outermost visible pixels can expand the accumulated bounds.
                        int end = y < top || y > bottom ? info.Width : left;
                        for (int x = 0; x < end; x++)
                        {
                            if (!IsVisible(video, x, y, info.Version == 'k'))
                                continue;
                            left = Math.Min(left, x);
                            right = Math.Max(right, x);
                            top = Math.Min(top, y);
                            bottom = Math.Max(bottom, y);
                            break;
                        }
                        if (y < top || y > bottom)
                            continue;
                        for (int x = info.Width - 1; x > right; x--)
                        {
                            if (!IsVisible(video, x, y, info.Version == 'k'))
                                continue;
                            right = x;
                            break;
                        }
                    }
                    if (left == 0 && top == 0 && right == info.Width - 1 && bottom == info.Height - 1)
                        return full;
                }
                if (left <= 1 && right >= info.Width - 2 && top >= 2 && bottom >= info.Height / 2 &&
                    top <= info.Height / 4 && Math.Abs(top - (info.Height - 1 - bottom)) <= 2)
                    return new BinkContentBounds(0, top, info.Width, bottom - top + 1);
                if (top <= 1 && bottom >= info.Height - 2 && left >= 2 && right >= info.Width / 2 &&
                    left <= info.Width / 4 && Math.Abs(left - (info.Width - 1 - right)) <= 2)
                    return new BinkContentBounds(left, 0, right - left + 1, info.Height);
                return full;
            }
            finally
            {
                stream.Position = position;
            }
        }

        // The prefix is only a candidate. Reveal the full frame immediately if later
        // subtitles or picture content enter a band, rather than cropping that content.
        public static bool HasVisiblePixelsOutside(BinkVideoDecoder video, BinkContentBounds bounds, bool fullRange)
        {
            if (bounds.Width == video.Width && bounds.Height == video.Height)
                return false;
            // Chroma filtering/ringing can tint the first two pixels of an encoded
            // matte. These edge pixels must not repeatedly restore the old black bars.
            int left = Math.Max(0, bounds.X - 2);
            int top = Math.Max(0, bounds.Y - 2);
            int right = Math.Min(video.Width, bounds.X + bounds.Width + 2);
            int bottom = Math.Min(video.Height, bounds.Y + bounds.Height + 2);
            int visiblePixels = 0, visibleRows = 0;
            for (int y = 0; y < video.Height; y++)
            {
                bool outsideRow = y < top || y >= bottom;
                int leftEnd = outsideRow ? video.Width : left;
                int rowPixels = 0;
                for (int x = 0; x < leftEnd; x++)
                    if (IsVisible(video, x, y, fullRange, 32))
                        rowPixels++;
                if (!outsideRow)
                    for (int x = right; x < video.Width; x++)
                        if (IsVisible(video, x, y, fullRange, 32))
                            rowPixels++;
                visiblePixels += rowPixels;
                if (rowPixels > 0)
                    visibleRows++;
                // Isolated ringing pixels are not a new picture or subtitle.
                if (visiblePixels >= 16 && visibleRows >= 2)
                    return true;
            }
            return false;
        }

        private static bool IsVisible(BinkVideoDecoder video, int x, int y, bool fullRange, int blackLimit = 12)
        {
            int uv = (y >> 1) * video.UvStride + (x >> 1);
            int luma = video.YPlane[y * video.YStride + x];
            int u = video.UPlane[uv] - 128;
            int v = video.VPlane[uv] - 128;
            // Match the display's BT.601 conversion: separate Y/UV thresholds can
            // mistake near-black codec ringing for colored picture content.
            int value = fullRange ? 256 * luma : 298 * (luma - 16);
            int limit = blackLimit * 256;
            return value + (fullRange ? 359 : 409) * v > limit ||
                value - (fullRange ? 88 : 100) * u - (fullRange ? 183 : 208) * v > limit ||
                value + (fullRange ? 454 : 516) * u > limit;
        }
    }
}
