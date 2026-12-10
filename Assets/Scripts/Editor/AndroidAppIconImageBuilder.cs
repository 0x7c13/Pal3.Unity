// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Editor
{
    using System;
    using UnityEngine;

    public enum AndroidLauncherMaskKind
    {
        Circle = 0,
        Squircle = 1,
        RoundedSquare = 2,
        Teardrop = 3,
    }

    [Serializable]
    public struct AndroidAdaptiveLayerAnalysis
    {
        public int BackgroundWidth;
        public int BackgroundHeight;
        public int MinBackgroundAlpha;
        public int ForegroundWidth;
        public int ForegroundHeight;
        public int OpaqueForegroundPixels;
        public int VisibleForegroundPixels;
        public int TransparentForegroundPixels;
        public int BoundsMinX;
        public int BoundsMinY;
        public int BoundsMaxX;
        public int BoundsMaxY;
        public float MaxForegroundRadiusPx;
        public float SafeCircleRadiusPx;
        public int OutsideSafeCirclePixels;
        public int ClippedCirclePixels;
        public int ClippedSquirclePixels;
        public int ClippedRoundedSquarePixels;
        public int ClippedTeardropPixels;
        public float SourceFidelityMaxChannelDiff;
        public float SourceFidelityMeanAbsDiff;
        public bool IsValid;
    }

    [Serializable]
    public struct AndroidRoundIconAnalysis
    {
        public int Width;
        public int Height;
        public int MaxCornerAlpha;
        public int MinArtworkAlpha;
        public int OutsideDiscPixels;
        public float SourceFidelityMaxChannelDiff;
        public float SourceFidelityMeanAbsDiff;
        public bool IsValid;
    }

    public static class AndroidAppIconImageBuilder
    {
        public const int AdaptiveCanvasSize = 432;
        public const int AdaptiveViewportSize = 288;
        public const int AdaptiveSafeCircleDiameter = 264;
        public const float AdaptiveSafeCircleRadius = AdaptiveSafeCircleDiameter * 0.5f;
        public const int AdaptiveArtworkSize = 312;
        public const int AdaptiveArtworkOffset = (AdaptiveCanvasSize - AdaptiveArtworkSize) / 2;

        public const int RoundCanvasSize = 192;
        public const int RoundDiscDiameter = RoundCanvasSize;
        public const float RoundDiscRadius = RoundDiscDiameter * 0.5f;
        public const int RoundArtworkSize = RoundCanvasSize;
        public const int RoundArtworkOffset = (RoundCanvasSize - RoundArtworkSize) / 2;

        public const float MaxAllowedSourceFidelityMeanDiff = 1.5f;
        public const float MaxAllowedSourceFidelityChannelDiff = 6f;

        private const int PreviewTileSize = 216;
        private const int PreviewTileGap = 24;
        private const int PreviewOuterMargin = 24;
        private const int PreviewHeaderHeight = 40;
        private const int PreviewLabelHeight = 28;
        private const int PreviewRowGap = 20;

        public static Color32 GetBackdropColor(string variant)
        {
            if (string.Equals(variant, "PAL3", StringComparison.Ordinal))
            {
                return new Color32(9, 36, 66, 255);
            }

            if (string.Equals(variant, "PAL3A", StringComparison.Ordinal))
            {
                return new Color32(92, 26, 104, 255);
            }

            throw new ArgumentException($"Unsupported game variant: '{variant}'. Expected 'PAL3' or 'PAL3A'.", nameof(variant));
        }

        public static Color32[] BuildAdaptiveBackgroundPixels(Color32 backdropColor)
        {
            Color32 opaqueBackdrop = new Color32(backdropColor.r, backdropColor.g, backdropColor.b, 255);
            Color32[] pixels = new Color32[AdaptiveCanvasSize * AdaptiveCanvasSize];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = opaqueBackdrop;
            }

            return pixels;
        }

        public static Color32[] BuildAdaptiveForegroundPixels(
            Color32[] sourcePixels,
            int sourceWidth,
            int sourceHeight,
            Color32 backdropColor)
        {
            ValidateSourceBuffer(sourcePixels, sourceWidth, sourceHeight);

            Color32[] artwork = ResampleArea(sourcePixels, sourceWidth, sourceHeight, AdaptiveArtworkSize, AdaptiveArtworkSize);
            for (int i = 0; i < artwork.Length; i++)
            {
                artwork[i] = AlphaBlend(artwork[i], backdropColor);
            }

            // Keep the artwork close to the 72dp viewport size. Transparent overscan
            // exposes the independent background during launcher motion.
            Color32[] canvas = new Color32[AdaptiveCanvasSize * AdaptiveCanvasSize];
            for (int y = 0; y < AdaptiveArtworkSize; y++)
            {
                Array.Copy(artwork, y * AdaptiveArtworkSize, canvas,
                    (y + AdaptiveArtworkOffset) * AdaptiveCanvasSize + AdaptiveArtworkOffset,
                    AdaptiveArtworkSize);
            }

            return canvas;
        }

        public static Color32[] BuildRoundIconPixels(
            Color32[] sourcePixels,
            int sourceWidth,
            int sourceHeight,
            Color32 backdropColor)
        {
            ValidateSourceBuffer(sourcePixels, sourceWidth, sourceHeight);

            Color32[] artwork = ResampleArea(sourcePixels, sourceWidth, sourceHeight, RoundArtworkSize, RoundArtworkSize);
            Color32[] canvas = new Color32[RoundCanvasSize * RoundCanvasSize];
            float center = RoundCanvasSize * 0.5f;

            for (int y = 0; y < RoundCanvasSize; y++)
            {
                float dy = (y + 0.5f) - center;
                int row = y * RoundCanvasSize;
                for (int x = 0; x < RoundCanvasSize; x++)
                {
                    float dx = (x + 0.5f) - center;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float discCoverage = Mathf.Clamp01(RoundDiscRadius - dist + 0.5f);
                    byte discAlpha = (byte)Mathf.RoundToInt(discCoverage * 255f);

                    if (discAlpha == 0)
                    {
                        canvas[row + x] = new Color32(backdropColor.r, backdropColor.g, backdropColor.b, 0);
                    }
                    else
                    {
                        canvas[row + x] = new Color32(backdropColor.r, backdropColor.g, backdropColor.b, discAlpha);
                    }
                }
            }

            for (int y = 0; y < RoundArtworkSize; y++)
            {
                int dstY = RoundArtworkOffset + y;
                int dstRow = dstY * RoundCanvasSize;
                int srcRow = y * RoundArtworkSize;
                for (int x = 0; x < RoundArtworkSize; x++)
                {
                    int dstX = RoundArtworkOffset + x;
                    Color32 fg = artwork[srcRow + x];
                    Color32 bg = canvas[dstRow + dstX];
                    canvas[dstRow + dstX] = CompositeOverWithMaskAlpha(fg, bg, bg.a);
                }
            }

            return canvas;
        }

        public static Color32[] ResampleArea(
            Color32[] sourcePixels,
            int sourceWidth,
            int sourceHeight,
            int destWidth,
            int destHeight)
        {
            ValidateSourceBuffer(sourcePixels, sourceWidth, sourceHeight);
            if (destWidth <= 0 || destHeight <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(destWidth), "Destination dimensions must be positive.");
            }

            Color32[] dest = new Color32[destWidth * destHeight];
            double scaleX = (double)sourceWidth / destWidth;
            double scaleY = (double)sourceHeight / destHeight;

            for (int dy = 0; dy < destHeight; dy++)
            {
                double srcY0 = dy * scaleY;
                double srcY1 = (dy + 1) * scaleY;
                int yStart = Math.Max(0, (int)Math.Floor(srcY0));
                int yEnd = Math.Min(sourceHeight - 1, (int)Math.Ceiling(srcY1) - 1);
                if (yEnd < yStart)
                {
                    yEnd = yStart;
                }

                int dstRow = dy * destWidth;

                for (int dx = 0; dx < destWidth; dx++)
                {
                    double srcX0 = dx * scaleX;
                    double srcX1 = (dx + 1) * scaleX;
                    int xStart = Math.Max(0, (int)Math.Floor(srcX0));
                    int xEnd = Math.Min(sourceWidth - 1, (int)Math.Ceiling(srcX1) - 1);
                    if (xEnd < xStart)
                    {
                        xEnd = xStart;
                    }

                    double sumR = 0d;
                    double sumG = 0d;
                    double sumB = 0d;
                    double sumA = 0d;
                    double totalArea = 0d;

                    for (int sy = yStart; sy <= yEnd; sy++)
                    {
                        double wy = Math.Min(srcY1, sy + 1d) - Math.Max(srcY0, sy);
                        if (wy <= 0d)
                        {
                            continue;
                        }

                        int srcRow = sy * sourceWidth;
                        for (int sx = xStart; sx <= xEnd; sx++)
                        {
                            double wx = Math.Min(srcX1, sx + 1d) - Math.Max(srcX0, sx);
                            if (wx <= 0d)
                            {
                                continue;
                            }

                            double weight = wx * wy;
                            Color32 p = sourcePixels[srcRow + sx];
                            double alpha = p.a / 255d;
                            double premulWeight = weight * alpha;
                            sumR += p.r * premulWeight;
                            sumG += p.g * premulWeight;
                            sumB += p.b * premulWeight;
                            sumA += p.a * weight;
                            totalArea += weight;
                        }
                    }

                    if (totalArea <= 0d)
                    {
                        dest[dstRow + dx] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    double outAlpha = sumA / totalArea;
                    if (outAlpha <= 1e-6d)
                    {
                        dest[dstRow + dx] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    double alphaNorm = outAlpha / 255d;
                    byte r = ClampToByte(sumR / (totalArea * alphaNorm));
                    byte g = ClampToByte(sumG / (totalArea * alphaNorm));
                    byte b = ClampToByte(sumB / (totalArea * alphaNorm));
                    byte a = ClampToByte(outAlpha);
                    dest[dstRow + dx] = new Color32(r, g, b, a);
                }
            }

            return dest;
        }

        public static float EvaluateLauncherMaskSignedDistancePx(
            AndroidLauncherMaskKind mask,
            float pixelX,
            float pixelY,
            float viewportSize)
        {
            float half = viewportSize * 0.5f;
            float u = ((pixelX + 0.5f) / viewportSize) * 2f - 1f;
            float v = ((pixelY + 0.5f) / viewportSize) * 2f - 1f;
            float sdNorm;

            switch (mask)
            {
                case AndroidLauncherMaskKind.Circle:
                    sdNorm = Mathf.Sqrt(u * u + v * v) - 1f;
                    break;

                case AndroidLauncherMaskKind.Squircle:
                {
                    float au = Mathf.Abs(u);
                    float av = Mathf.Abs(v);
                    float u2 = au * au;
                    float v2 = av * av;
                    float f = (u2 * u2) + (v2 * v2) - 1f;
                    float u6 = u2 * u2 * u2;
                    float v6 = v2 * v2 * v2;
                    float grad = 4f * Mathf.Sqrt(u6 + v6);
                    sdNorm = grad > 1e-4f ? f / grad : -1f;
                    break;
                }

                case AndroidLauncherMaskKind.RoundedSquare:
                {
                    const float cornerRadius = 0.44f;
                    float qx = Mathf.Abs(u) - (1f - cornerRadius);
                    float qy = Mathf.Abs(v) - (1f - cornerRadius);
                    float outX = Mathf.Max(qx, 0f);
                    float outY = Mathf.Max(qy, 0f);
                    sdNorm = Mathf.Sqrt(outX * outX + outY * outY) + Mathf.Min(Mathf.Max(qx, qy), 0f) - cornerRadius;
                    break;
                }

                case AndroidLauncherMaskKind.Teardrop:
                {
                    // Unity pixel Y=0 is bottom; bottom-right corner is (u > 0, v < 0).
                    if (u > 0f && v < 0f)
                    {
                        const float cornerRadius = 0.25f;
                        float qx = u - (1f - cornerRadius);
                        float qy = (-v) - (1f - cornerRadius);
                        float outX = Mathf.Max(qx, 0f);
                        float outY = Mathf.Max(qy, 0f);
                        sdNorm = Mathf.Sqrt(outX * outX + outY * outY) + Mathf.Min(Mathf.Max(qx, qy), 0f) - cornerRadius;
                    }
                    else
                    {
                        sdNorm = Mathf.Sqrt(u * u + v * v) - 1f;
                    }

                    break;
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(mask), mask, "Unknown launcher mask kind.");
            }

            return sdNorm * half;
        }

        public static float EvaluateLauncherMaskCoverage(
            AndroidLauncherMaskKind mask,
            float pixelX,
            float pixelY,
            float viewportSize)
        {
            float sdPx = EvaluateLauncherMaskSignedDistancePx(mask, pixelX, pixelY, viewportSize);
            return Mathf.Clamp01(0.5f - sdPx);
        }

        public static bool IsInsideLauncherMask(
            AndroidLauncherMaskKind mask,
            float pixelX,
            float pixelY,
            float viewportSize)
        {
            return EvaluateLauncherMaskSignedDistancePx(mask, pixelX, pixelY, viewportSize) <= 0f;
        }

        public static AndroidAdaptiveLayerAnalysis AnalyzeAdaptiveLayers(
            Color32[] backgroundPixels,
            int backgroundWidth,
            int backgroundHeight,
            Color32[] foregroundPixels,
            int foregroundWidth,
            int foregroundHeight,
            Color32[] sourcePixels = null,
            int sourceWidth = 0,
            int sourceHeight = 0)
        {
            AndroidAdaptiveLayerAnalysis analysis = new AndroidAdaptiveLayerAnalysis
            {
                BackgroundWidth = backgroundWidth,
                BackgroundHeight = backgroundHeight,
                MinBackgroundAlpha = 255,
                ForegroundWidth = foregroundWidth,
                ForegroundHeight = foregroundHeight,
                BoundsMinX = int.MaxValue,
                BoundsMinY = int.MaxValue,
                BoundsMaxX = int.MinValue,
                BoundsMaxY = int.MinValue,
                SafeCircleRadiusPx = AdaptiveSafeCircleRadius,
            };

            if (backgroundPixels == null || backgroundPixels.Length != backgroundWidth * backgroundHeight)
            {
                analysis.MinBackgroundAlpha = 0;
                analysis.IsValid = false;
                return analysis;
            }

            if (foregroundPixels == null || foregroundPixels.Length != foregroundWidth * foregroundHeight)
            {
                analysis.IsValid = false;
                return analysis;
            }

            for (int i = 0; i < backgroundPixels.Length; i++)
            {
                if (backgroundPixels[i].a < analysis.MinBackgroundAlpha)
                {
                    analysis.MinBackgroundAlpha = backgroundPixels[i].a;
                }
            }

            float centerX = foregroundWidth * 0.5f;
            float centerY = foregroundHeight * 0.5f;
            float viewportOffsetX = (foregroundWidth - AdaptiveViewportSize) * 0.5f;
            float viewportOffsetY = (foregroundHeight - AdaptiveViewportSize) * 0.5f;

            for (int y = 0; y < foregroundHeight; y++)
            {
                int row = y * foregroundWidth;
                for (int x = 0; x < foregroundWidth; x++)
                {
                    byte alpha = foregroundPixels[row + x].a;
                    if (alpha == 0)
                    {
                        analysis.TransparentForegroundPixels++;
                        continue;
                    }

                    analysis.VisibleForegroundPixels++;
                    if (alpha == 255)
                    {
                        analysis.OpaqueForegroundPixels++;
                    }

                    if (x < analysis.BoundsMinX)
                    {
                        analysis.BoundsMinX = x;
                    }

                    if (y < analysis.BoundsMinY)
                    {
                        analysis.BoundsMinY = y;
                    }

                    if (x > analysis.BoundsMaxX)
                    {
                        analysis.BoundsMaxX = x;
                    }

                    if (y > analysis.BoundsMaxY)
                    {
                        analysis.BoundsMaxY = y;
                    }

                    // Measure conservative outer-corner distance of the pixel from canvas center.
                    float cornerDx = Mathf.Max(Mathf.Abs(x - centerX), Mathf.Abs((x + 1f) - centerX));
                    float cornerDy = Mathf.Max(Mathf.Abs(y - centerY), Mathf.Abs((y + 1f) - centerY));
                    float radiusPx = Mathf.Sqrt(cornerDx * cornerDx + cornerDy * cornerDy);

                    if (radiusPx > analysis.MaxForegroundRadiusPx)
                    {
                        analysis.MaxForegroundRadiusPx = radiusPx;
                    }

                    if (radiusPx > AdaptiveSafeCircleRadius)
                    {
                        analysis.OutsideSafeCirclePixels++;
                    }

                    float vpX = x - viewportOffsetX;
                    float vpY = y - viewportOffsetY;
                    bool insideViewport = vpX >= 0f && vpX < AdaptiveViewportSize && vpY >= 0f && vpY < AdaptiveViewportSize;

                    if (!insideViewport || !IsInsideLauncherMask(AndroidLauncherMaskKind.Circle, vpX, vpY, AdaptiveViewportSize))
                    {
                        analysis.ClippedCirclePixels++;
                    }

                    if (!insideViewport || !IsInsideLauncherMask(AndroidLauncherMaskKind.Squircle, vpX, vpY, AdaptiveViewportSize))
                    {
                        analysis.ClippedSquirclePixels++;
                    }

                    if (!insideViewport || !IsInsideLauncherMask(AndroidLauncherMaskKind.RoundedSquare, vpX, vpY, AdaptiveViewportSize))
                    {
                        analysis.ClippedRoundedSquarePixels++;
                    }

                    if (!insideViewport || !IsInsideLauncherMask(AndroidLauncherMaskKind.Teardrop, vpX, vpY, AdaptiveViewportSize))
                    {
                        analysis.ClippedTeardropPixels++;
                    }
                }
            }

            if (analysis.VisibleForegroundPixels == 0)
            {
                analysis.BoundsMinX = 0;
                analysis.BoundsMinY = 0;
                analysis.BoundsMaxX = 0;
                analysis.BoundsMaxY = 0;
            }

            bool fidelityValid = true;
            if (sourcePixels != null && sourceWidth > 0 && sourceHeight > 0
                && foregroundWidth == AdaptiveCanvasSize && foregroundHeight == AdaptiveCanvasSize
                && backgroundWidth == AdaptiveCanvasSize && backgroundHeight == AdaptiveCanvasSize)
            {
                Color32[] expectedArtwork = ResampleArea(
                    sourcePixels,
                    sourceWidth,
                    sourceHeight,
                    AdaptiveArtworkSize,
                    AdaptiveArtworkSize);

                for (int y = 0; y < AdaptiveArtworkSize; y++)
                {
                    for (int x = 0; x < AdaptiveArtworkSize; x++)
                    {
                        int index = y * AdaptiveArtworkSize + x;
                        Color32 background = backgroundPixels[(y + AdaptiveArtworkOffset) * backgroundWidth + x + AdaptiveArtworkOffset];
                        expectedArtwork[index] = AlphaBlend(expectedArtwork[index], background);
                    }
                }

                ComputeRegionChannelDiff(
                    foregroundPixels,
                    foregroundWidth,
                    AdaptiveArtworkOffset,
                    AdaptiveArtworkOffset,
                    expectedArtwork,
                    AdaptiveArtworkSize,
                    AdaptiveArtworkSize,
                    out analysis.SourceFidelityMaxChannelDiff,
                    out analysis.SourceFidelityMeanAbsDiff);

                fidelityValid = analysis.SourceFidelityMeanAbsDiff <= MaxAllowedSourceFidelityMeanDiff
                    && analysis.SourceFidelityMaxChannelDiff <= MaxAllowedSourceFidelityChannelDiff;
            }

            analysis.IsValid = backgroundWidth == AdaptiveCanvasSize
                && backgroundHeight == AdaptiveCanvasSize
                && analysis.MinBackgroundAlpha == 255
                && foregroundWidth == AdaptiveCanvasSize
                && foregroundHeight == AdaptiveCanvasSize
                && analysis.OpaqueForegroundPixels == AdaptiveArtworkSize * AdaptiveArtworkSize
                && analysis.TransparentForegroundPixels == AdaptiveCanvasSize * AdaptiveCanvasSize - AdaptiveArtworkSize * AdaptiveArtworkSize
                && analysis.BoundsMinX == AdaptiveArtworkOffset
                && analysis.BoundsMinY == AdaptiveArtworkOffset
                && analysis.BoundsMaxX == AdaptiveArtworkOffset + AdaptiveArtworkSize - 1
                && analysis.BoundsMaxY == AdaptiveArtworkOffset + AdaptiveArtworkSize - 1
                && fidelityValid;

            return analysis;
        }

        public static AndroidRoundIconAnalysis AnalyzeRoundIcon(
            Color32[] pixels,
            int width,
            int height,
            Color32 backdropColor,
            Color32[] sourcePixels = null,
            int sourceWidth = 0,
            int sourceHeight = 0)
        {
            AndroidRoundIconAnalysis analysis = new AndroidRoundIconAnalysis
            {
                Width = width,
                Height = height,
                MaxCornerAlpha = 0,
                MinArtworkAlpha = 255,
            };

            if (pixels == null || pixels.Length != width * height || width <= 0 || height <= 0)
            {
                analysis.MinArtworkAlpha = 0;
                analysis.IsValid = false;
                return analysis;
            }

            int[] cornerIndices =
            {
                0,
                width - 1,
                (height - 1) * width,
                (height * width) - 1,
            };

            foreach (int index in cornerIndices)
            {
                if (pixels[index].a > analysis.MaxCornerAlpha)
                {
                    analysis.MaxCornerAlpha = pixels[index].a;
                }
            }

            float centerX = width * 0.5f;
            float centerY = height * 0.5f;
            float maxAllowedDiscRadius = RoundDiscRadius + 1f;

            for (int y = 0; y < height; y++)
            {
                float dy = (y + 0.5f) - centerY;
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    byte alpha = pixels[row + x].a;
                    float dx = (x + 0.5f) - centerX;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (alpha > 0 && dist > maxAllowedDiscRadius)
                    {
                        analysis.OutsideDiscPixels++;
                    }
                }
            }

            if (width == RoundCanvasSize && height == RoundCanvasSize)
            {
                for (int y = 0; y < RoundArtworkSize; y++)
                {
                    int row = (RoundArtworkOffset + y) * width + RoundArtworkOffset;
                    for (int x = 0; x < RoundArtworkSize; x++)
                    {
                        byte alpha = pixels[row + x].a;
                        float dx = (x + 0.5f) - centerX;
                        float dy = (y + 0.5f) - centerY;
                        if (Mathf.Sqrt(dx * dx + dy * dy) <= RoundDiscRadius - 0.5f
                            && alpha < analysis.MinArtworkAlpha)
                        {
                            analysis.MinArtworkAlpha = alpha;
                        }
                    }
                }
            }
            else
            {
                analysis.MinArtworkAlpha = 0;
            }

            bool fidelityValid = true;
            if (sourcePixels != null && sourceWidth > 0 && sourceHeight > 0
                && width == RoundCanvasSize && height == RoundCanvasSize)
            {
                Color32[] expectedArtwork = BuildRoundIconPixels(
                    sourcePixels,
                    sourceWidth,
                    sourceHeight,
                    backdropColor);

                ComputeRegionChannelDiff(
                    pixels,
                    width,
                    RoundArtworkOffset,
                    RoundArtworkOffset,
                    expectedArtwork,
                    RoundArtworkSize,
                    RoundArtworkSize,
                    out analysis.SourceFidelityMaxChannelDiff,
                    out analysis.SourceFidelityMeanAbsDiff);

                fidelityValid = analysis.SourceFidelityMeanAbsDiff <= MaxAllowedSourceFidelityMeanDiff
                    && analysis.SourceFidelityMaxChannelDiff <= MaxAllowedSourceFidelityChannelDiff;
            }

            analysis.IsValid = width == RoundCanvasSize
                && height == RoundCanvasSize
                && analysis.MaxCornerAlpha == 0
                && analysis.MinArtworkAlpha == 255
                && analysis.OutsideDiscPixels == 0
                && fidelityValid;

            return analysis;
        }

        public static Color32[] CompositeAdaptiveLayers(
            Color32[] backgroundPixels,
            Color32[] foregroundPixels,
            int width,
            int height)
        {
            if (backgroundPixels == null || foregroundPixels == null
                || backgroundPixels.Length != width * height
                || foregroundPixels.Length != width * height)
            {
                throw new ArgumentException("Adaptive background and foreground pixel arrays must match dimensions.");
            }

            Color32[] result = new Color32[width * height];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = AlphaBlend(foregroundPixels[i], backgroundPixels[i]);
            }

            return result;
        }

        public static Color32[] RenderMotionPreviewSheet(
            string variant,
            Color32[] backgroundPixels,
            Color32[] foregroundPixels,
            out int outWidth,
            out int outHeight)
        {
            ValidateSourceBuffer(backgroundPixels, AdaptiveCanvasSize, AdaptiveCanvasSize);
            ValidateSourceBuffer(foregroundPixels, AdaptiveCanvasSize, AdaptiveCanvasSize);
            const int columns = 4;
            const int rows = 4;
            outWidth = 2 * PreviewOuterMargin + columns * PreviewTileSize + (columns - 1) * PreviewTileGap;
            outHeight = 2 * PreviewOuterMargin + PreviewHeaderHeight + rows * (PreviewTileSize + PreviewLabelHeight + PreviewRowGap);
            Color32 sheetBg = new Color32(239, 241, 245, 255);
            Color32 textColor = new Color32(28, 34, 44, 255);
            Color32[] sheet = new Color32[outWidth * outHeight];
            Array.Fill(sheet, sheetBg);
            DrawText(sheet, outWidth, outHeight, PreviewOuterMargin, outHeight - PreviewOuterMargin, $"{variant} MOTION SIMULATION", textColor, scale: 3);
            Vector3[] transforms =
            {
                new Vector3(0f, 0f, 1f),
                new Vector3(-16f, 0f, 1f),
                new Vector3(16f, 0f, 1f),
                new Vector3(0f, 16f, 1f),
                new Vector3(0f, -16f, 1f),
                new Vector3(0f, 0f, 0.95f),
                new Vector3(48f, 48f, 1f),
                new Vector3(-48f, -48f, 1f),
            };
            string[] labels = { "CENTER", "LEFT 4DP", "RIGHT 4DP", "UP 4DP", "DOWN 4DP", "SCALE 95", "STRESS 12DP A", "STRESS 12DP B" };
            for (int maskIndex = 0; maskIndex < 2; maskIndex++)
            {
                AndroidLauncherMaskKind mask = maskIndex == 0 ? AndroidLauncherMaskKind.Circle : AndroidLauncherMaskKind.Squircle;
                for (int scenario = 0; scenario < transforms.Length; scenario++)
                {
                    Vector3 transform = transforms[scenario];
                    Color32[] tile = new Color32[PreviewTileSize * PreviewTileSize];
                    for (int y = 0; y < PreviewTileSize; y++)
                    {
                        float localY = (y + 0.5f) * AdaptiveViewportSize / PreviewTileSize - AdaptiveViewportSize * 0.5f;
                        int sourceY = Mathf.FloorToInt((localY - transform.y) / transform.z + AdaptiveCanvasSize * 0.5f);
                        for (int x = 0; x < PreviewTileSize; x++)
                        {
                            float localX = (x + 0.5f) * AdaptiveViewportSize / PreviewTileSize - AdaptiveViewportSize * 0.5f;
                            int sourceX = Mathf.FloorToInt((localX - transform.x) / transform.z + AdaptiveCanvasSize * 0.5f);
                            int bgX = Mathf.FloorToInt(localX + AdaptiveCanvasSize * 0.5f);
                            int bgY = Mathf.FloorToInt(localY + AdaptiveCanvasSize * 0.5f);
                            Color32 background = backgroundPixels[bgY * AdaptiveCanvasSize + bgX];
                            tile[y * PreviewTileSize + x] = sourceX >= 0 && sourceX < AdaptiveCanvasSize && sourceY >= 0 && sourceY < AdaptiveCanvasSize
                                ? AlphaBlend(foregroundPixels[sourceY * AdaptiveCanvasSize + sourceX], background)
                                : background;
                        }
                    }

                    int row = maskIndex * 2 + scenario / columns;
                    int tileX = PreviewOuterMargin + scenario % columns * (PreviewTileSize + PreviewTileGap);
                    int tileY = outHeight - PreviewOuterMargin - PreviewHeaderHeight - row * (PreviewTileSize + PreviewLabelHeight + PreviewRowGap) - PreviewTileSize;
                    Color32[] masked = ApplyLauncherMaskOverBackground(tile, PreviewTileSize, mask, sheetBg);
                    BlitOpaque(sheet, outWidth, outHeight, tileX, tileY, masked, PreviewTileSize, PreviewTileSize);
                    DrawText(sheet, outWidth, outHeight, tileX, tileY - 6, labels[scenario], textColor, scale: 2);
                }
            }

            return sheet;
        }

        public static Color32[] RenderAfterPreviewSheet(
            string variant,
            Color32[] legacyPixels,
            int legacyWidth,
            int legacyHeight,
            Color32[] roundPixels,
            int roundWidth,
            int roundHeight,
            Color32[] adaptiveBackgroundPixels,
            int backgroundWidth,
            int backgroundHeight,
            Color32[] adaptiveForegroundPixels,
            int foregroundWidth,
            int foregroundHeight,
            out int outWidth,
            out int outHeight)
        {
            const int columns = 6;
            outWidth = (PreviewOuterMargin * 2) + (columns * PreviewTileSize) + ((columns - 1) * PreviewTileGap);
            outHeight = (PreviewOuterMargin * 2) + PreviewHeaderHeight + (2 * (PreviewTileSize + PreviewLabelHeight)) + PreviewRowGap;

            Color32 sheetBg = new Color32(239, 241, 245, 255);
            Color32 textColor = new Color32(28, 34, 44, 255);
            Color32 subTextColor = new Color32(72, 82, 98, 255);

            Color32[] sheet = new Color32[outWidth * outHeight];
            for (int i = 0; i < sheet.Length; i++)
            {
                sheet[i] = sheetBg;
            }

            Color32[] fullComposite = CompositeAdaptiveLayers(
                adaptiveBackgroundPixels,
                adaptiveForegroundPixels,
                AdaptiveCanvasSize,
                AdaptiveCanvasSize);

            int vpOffset = (AdaptiveCanvasSize - AdaptiveViewportSize) / 2;
            Color32[] viewportComposite = CropRegion(
                fullComposite,
                AdaptiveCanvasSize,
                vpOffset,
                vpOffset,
                AdaptiveViewportSize,
                AdaptiveViewportSize);
            Color32[] viewportScaled = ResampleArea(
                viewportComposite,
                AdaptiveViewportSize,
                AdaptiveViewportSize,
                PreviewTileSize,
                PreviewTileSize);

            // Header text at top of image (high Y in Unity coordinates).
            int headerTopY = outHeight - PreviewOuterMargin - 4;
            DrawText(sheet, outWidth, outHeight, PreviewOuterMargin, headerTopY, $"{variant} ANDROID ICONS - AFTER", textColor, scale: 3);

            int row1TopY = outHeight - PreviewOuterMargin - PreviewHeaderHeight;
            int row1BottomY = row1TopY - PreviewTileSize;

            AndroidLauncherMaskKind[] masks =
            {
                AndroidLauncherMaskKind.Circle,
                AndroidLauncherMaskKind.Squircle,
                AndroidLauncherMaskKind.RoundedSquare,
                AndroidLauncherMaskKind.Teardrop,
            };

            string[] row1Labels =
            {
                "ADAPTIVE CIRCLE",
                "ADAPTIVE SQUIRCLE",
                "ADAPTIVE ROUNDED",
                "ADAPTIVE TEARDROP",
                "ROUND API 25",
                "LEGACY ICON",
            };

            for (int col = 0; col < 4; col++)
            {
                int tileX = PreviewOuterMargin + col * (PreviewTileSize + PreviewTileGap);
                Color32[] maskedTile = ApplyLauncherMaskOverBackground(viewportScaled, PreviewTileSize, masks[col], sheetBg);
                BlitOpaque(sheet, outWidth, outHeight, tileX, row1BottomY, maskedTile, PreviewTileSize, PreviewTileSize);
                DrawText(sheet, outWidth, outHeight, tileX, row1BottomY - 6, row1Labels[col], subTextColor, scale: 2);
            }

            // Column 4: Round API 25
            {
                int tileX = PreviewOuterMargin + 4 * (PreviewTileSize + PreviewTileGap);
                Color32[] roundScaled = ResampleArea(roundPixels, roundWidth, roundHeight, PreviewTileSize, PreviewTileSize);
                BlitAlpha(sheet, outWidth, outHeight, tileX, row1BottomY, roundScaled, PreviewTileSize, PreviewTileSize);
                DrawText(sheet, outWidth, outHeight, tileX, row1BottomY - 6, row1Labels[4], subTextColor, scale: 2);
            }

            // Column 5: Legacy
            {
                int tileX = PreviewOuterMargin + 5 * (PreviewTileSize + PreviewTileGap);
                Color32[] legacyScaled = ResampleArea(legacyPixels, legacyWidth, legacyHeight, PreviewTileSize, PreviewTileSize);
                BlitAlpha(sheet, outWidth, outHeight, tileX, row1BottomY, legacyScaled, PreviewTileSize, PreviewTileSize);
                DrawText(sheet, outWidth, outHeight, tileX, row1BottomY - 6, row1Labels[5], subTextColor, scale: 2);
            }

            // Row 2: Layer & safe-zone diagnostic tiles (full 108dp canvas downscaled to 216x216).
            int row2TopY = row1BottomY - PreviewLabelHeight - PreviewRowGap;
            int row2BottomY = row2TopY - PreviewTileSize;

            // Col 0: Adaptive Background (108dp)
            {
                int tileX = PreviewOuterMargin;
                Color32[] bgScaled = ResampleArea(adaptiveBackgroundPixels, backgroundWidth, backgroundHeight, PreviewTileSize, PreviewTileSize);
                BlitOpaque(sheet, outWidth, outHeight, tileX, row2BottomY, bgScaled, PreviewTileSize, PreviewTileSize);
                DrawText(sheet, outWidth, outHeight, tileX, row2BottomY - 6, "LAYER 0 BG 108DP", subTextColor, scale: 2);
            }

            // Col 1: Adaptive Foreground (108dp) on checkerboard
            {
                int tileX = PreviewOuterMargin + (PreviewTileSize + PreviewTileGap);
                Color32[] checker = BuildCheckerboard(PreviewTileSize, PreviewTileSize, 12);
                Color32[] fgScaled = ResampleArea(adaptiveForegroundPixels, foregroundWidth, foregroundHeight, PreviewTileSize, PreviewTileSize);
                BlitOpaque(sheet, outWidth, outHeight, tileX, row2BottomY, checker, PreviewTileSize, PreviewTileSize);
                BlitAlpha(sheet, outWidth, outHeight, tileX, row2BottomY, fgScaled, PreviewTileSize, PreviewTileSize);
                DrawText(sheet, outWidth, outHeight, tileX, row2BottomY - 6, "LAYER 1 FG 108DP", subTextColor, scale: 2);
            }

            // Col 2: Composite 108dp + 72dp viewport box + 66dp safe circle overlay
            {
                int tileX = PreviewOuterMargin + 2 * (PreviewTileSize + PreviewTileGap);
                Color32[] compScaled = ResampleArea(fullComposite, AdaptiveCanvasSize, AdaptiveCanvasSize, PreviewTileSize, PreviewTileSize);
                DrawSafeAreaGuides(compScaled, PreviewTileSize);
                BlitOpaque(sheet, outWidth, outHeight, tileX, row2BottomY, compScaled, PreviewTileSize, PreviewTileSize);
                DrawText(sheet, outWidth, outHeight, tileX, row2BottomY - 6, "SAFE 66DP / 72DP", subTextColor, scale: 2);
            }

            return sheet;
        }

        private static void ValidateSourceBuffer(Color32[] sourcePixels, int sourceWidth, int sourceHeight)
        {
            if (sourcePixels == null)
            {
                throw new ArgumentNullException(nameof(sourcePixels));
            }

            if (sourceWidth <= 0 || sourceHeight <= 0 || sourcePixels.Length != sourceWidth * sourceHeight)
            {
                throw new ArgumentException(
                    $"Invalid source image buffer: {sourceWidth}x{sourceHeight} with length {sourcePixels.Length}.");
            }
        }

        private static void ComputeRegionChannelDiff(
            Color32[] actualCanvas,
            int canvasWidth,
            int offsetX,
            int offsetY,
            Color32[] expectedRegion,
            int regionWidth,
            int regionHeight,
            out float maxChannelDiff,
            out float meanAbsDiff)
        {
            maxChannelDiff = 0f;
            double totalDiff = 0d;
            long channelCount = (long)regionWidth * regionHeight * 4L;

            for (int y = 0; y < regionHeight; y++)
            {
                int actualRow = (offsetY + y) * canvasWidth + offsetX;
                int expectedRow = y * regionWidth;
                for (int x = 0; x < regionWidth; x++)
                {
                    Color32 a = actualCanvas[actualRow + x];
                    Color32 e = expectedRegion[expectedRow + x];
                    // RGB under zero alpha is not visible and may be normalized by PNG tools.
                    int dr = Math.Abs(a.r * a.a - e.r * e.a) / 255;
                    int dg = Math.Abs(a.g * a.a - e.g * e.a) / 255;
                    int db = Math.Abs(a.b * a.a - e.b * e.a) / 255;
                    int da = Math.Abs(a.a - e.a);
                    int localMax = Math.Max(da, Math.Max(dr, Math.Max(dg, db)));
                    if (localMax > maxChannelDiff)
                    {
                        maxChannelDiff = localMax;
                    }

                    totalDiff += dr + dg + db + da;
                }
            }

            meanAbsDiff = channelCount > 0 ? (float)(totalDiff / channelCount) : 0f;
        }

        private static Color32 AlphaBlend(Color32 src, Color32 dst)
        {
            if (src.a == 255)
            {
                return src;
            }

            if (src.a == 0)
            {
                return dst;
            }

            float sa = src.a / 255f;
            float inv = 1f - sa;
            float da = dst.a / 255f;
            float outA = sa + da * inv;
            if (outA <= 1e-6f)
            {
                return new Color32(0, 0, 0, 0);
            }

            byte r = ClampToByte(((src.r * sa) + (dst.r * da * inv)) / outA);
            byte g = ClampToByte(((src.g * sa) + (dst.g * da * inv)) / outA);
            byte b = ClampToByte(((src.b * sa) + (dst.b * da * inv)) / outA);
            byte a = ClampToByte(outA * 255f);
            return new Color32(r, g, b, a);
        }

        private static Color32 CompositeOverWithMaskAlpha(Color32 fg, Color32 bg, byte maskAlpha)
        {
            Color32 blended = AlphaBlend(fg, new Color32(bg.r, bg.g, bg.b, 255));
            return new Color32(blended.r, blended.g, blended.b, maskAlpha);
        }

        private static Color32[] CropRegion(Color32[] pixels, int width, int offsetX, int offsetY, int cropWidth, int cropHeight)
        {
            Color32[] cropped = new Color32[cropWidth * cropHeight];
            for (int y = 0; y < cropHeight; y++)
            {
                int srcRow = (offsetY + y) * width + offsetX;
                int dstRow = y * cropWidth;
                for (int x = 0; x < cropWidth; x++)
                {
                    cropped[dstRow + x] = pixels[srcRow + x];
                }
            }

            return cropped;
        }

        private static Color32[] ApplyLauncherMaskOverBackground(
            Color32[] iconPixels,
            int size,
            AndroidLauncherMaskKind mask,
            Color32 background)
        {
            Color32[] output = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float cov = EvaluateLauncherMaskCoverage(mask, x, y, size);
                    Color32 fg = iconPixels[row + x];
                    fg.a = ClampToByte(cov * 255f);
                    output[row + x] = AlphaBlend(fg, background);
                }
            }

            return output;
        }

        private static Color32[] BuildCheckerboard(int width, int height, int cellSize)
        {
            Color32 light = new Color32(224, 228, 234, 255);
            Color32 dark = new Color32(194, 200, 208, 255);
            Color32[] pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                int cy = y / cellSize;
                for (int x = 0; x < width; x++)
                {
                    pixels[row + x] = ((x / cellSize + cy) & 1) == 0 ? light : dark;
                }
            }

            return pixels;
        }

        private static void DrawSafeAreaGuides(Color32[] tile, int tileSize)
        {
            float scale = (float)tileSize / AdaptiveCanvasSize;
            float center = tileSize * 0.5f;
            float safeRadius = AdaptiveSafeCircleRadius * scale;
            int vpMin = Mathf.RoundToInt(((AdaptiveCanvasSize - AdaptiveViewportSize) * 0.5f) * scale);
            int vpMax = tileSize - 1 - vpMin;

            Color32 viewportColor = new Color32(255, 255, 255, 220);
            Color32 safeColor = new Color32(80, 255, 120, 235);

            for (int y = 0; y < tileSize; y++)
            {
                int row = y * tileSize;
                for (int x = 0; x < tileSize; x++)
                {
                    bool onViewportRect = ((x == vpMin || x == vpMax) && y >= vpMin && y <= vpMax)
                        || ((y == vpMin || y == vpMax) && x >= vpMin && x <= vpMax);
                    if (onViewportRect)
                    {
                        tile[row + x] = AlphaBlend(viewportColor, tile[row + x]);
                    }

                    float dx = (x + 0.5f) - center;
                    float dy = (y + 0.5f) - center;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (Mathf.Abs(dist - safeRadius) <= 0.85f)
                    {
                        tile[row + x] = AlphaBlend(safeColor, tile[row + x]);
                    }
                }
            }
        }

        private static void BlitOpaque(
            Color32[] dst,
            int dstWidth,
            int dstHeight,
            int dstX,
            int dstY,
            Color32[] src,
            int srcWidth,
            int srcHeight)
        {
            for (int y = 0; y < srcHeight; y++)
            {
                int ty = dstY + y;
                if (ty < 0 || ty >= dstHeight)
                {
                    continue;
                }

                int dstRow = ty * dstWidth;
                int srcRow = y * srcWidth;
                for (int x = 0; x < srcWidth; x++)
                {
                    int tx = dstX + x;
                    if (tx < 0 || tx >= dstWidth)
                    {
                        continue;
                    }

                    dst[dstRow + tx] = src[srcRow + x];
                }
            }
        }

        private static void BlitAlpha(
            Color32[] dst,
            int dstWidth,
            int dstHeight,
            int dstX,
            int dstY,
            Color32[] src,
            int srcWidth,
            int srcHeight)
        {
            for (int y = 0; y < srcHeight; y++)
            {
                int ty = dstY + y;
                if (ty < 0 || ty >= dstHeight)
                {
                    continue;
                }

                int dstRow = ty * dstWidth;
                int srcRow = y * srcWidth;
                for (int x = 0; x < srcWidth; x++)
                {
                    int tx = dstX + x;
                    if (tx < 0 || tx >= dstWidth)
                    {
                        continue;
                    }

                    dst[dstRow + tx] = AlphaBlend(src[srcRow + x], dst[dstRow + tx]);
                }
            }
        }

        private static void DrawText(
            Color32[] canvas,
            int width,
            int height,
            int startX,
            int topY,
            string text,
            Color32 color,
            int scale)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            int cursorX = startX;
            foreach (char ch in text.ToUpperInvariant())
            {
                byte[] glyph = GetGlyphRows(ch);
                for (int row = 0; row < 7; row++)
                {
                    byte bits = glyph[row];
                    for (int col = 0; col < 5; col++)
                    {
                        if ((bits & (1 << (4 - col))) == 0)
                        {
                            continue;
                        }

                        for (int sy = 0; sy < scale; sy++)
                        {
                            int py = topY - (row * scale) - sy;
                            if (py < 0 || py >= height)
                            {
                                continue;
                            }

                            int canvasRow = py * width;
                            for (int sx = 0; sx < scale; sx++)
                            {
                                int px = cursorX + (col * scale) + sx;
                                if (px >= 0 && px < width)
                                {
                                    canvas[canvasRow + px] = color;
                                }
                            }
                        }
                    }
                }

                cursorX += 6 * scale;
            }
        }

        private static byte[] GetGlyphRows(char ch)
        {
            return ch switch
            {
                'A' => new byte[] { 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 },
                'B' => new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E },
                'C' => new byte[] { 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E },
                'D' => new byte[] { 0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C },
                'E' => new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F },
                'F' => new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 },
                'G' => new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0E },
                'H' => new byte[] { 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 },
                'I' => new byte[] { 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E },
                'K' => new byte[] { 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11 },
                'L' => new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F },
                'M' => new byte[] { 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11 },
                'N' => new byte[] { 0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11 },
                'O' => new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E },
                'P' => new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 },
                'Q' => new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D },
                'R' => new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 },
                'S' => new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E },
                'T' => new byte[] { 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 },
                'U' => new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E },
                'V' => new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04 },
                'W' => new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11 },
                'X' => new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11 },
                'Y' => new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04 },
                'Z' => new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F },
                '0' => new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E },
                '1' => new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E },
                '2' => new byte[] { 0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F },
                '3' => new byte[] { 0x1E, 0x01, 0x01, 0x0E, 0x01, 0x01, 0x1E },
                '4' => new byte[] { 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02 },
                '5' => new byte[] { 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E },
                '6' => new byte[] { 0x0E, 0x10, 0x10, 0x1E, 0x11, 0x11, 0x0E },
                '7' => new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08 },
                '8' => new byte[] { 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E },
                '9' => new byte[] { 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x01, 0x0E },
                '-' => new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 },
                '/' => new byte[] { 0x01, 0x02, 0x02, 0x04, 0x08, 0x08, 0x10 },
                _ => new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 },
            };
        }

        private static byte ClampToByte(double value)
        {
            if (value <= 0d)
            {
                return 0;
            }

            if (value >= 255d)
            {
                return 255;
            }

            return (byte)Math.Round(value);
        }
    }
}
