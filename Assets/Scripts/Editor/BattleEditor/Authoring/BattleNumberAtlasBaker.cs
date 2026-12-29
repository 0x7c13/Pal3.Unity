// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.IO;
    using Battle;
    using UnityEditor;
    using UnityEngine;
    using static BattleNumberAtlas;

    // Editor-only bake. The player draws immutable quads and never reads a font
    // texture back from the GPU or builds a texture for each hit.
    internal static class BattleNumberAtlasBaker
    {
        public static void Bake()
        {
            var atlas = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            try
            {
                var pixels = new Color32[Width * Height];
                BakeCaptions(pixels);
                BakeMiss(pixels);
                BakeDamage(pixels);
                BakeSparks(pixels);
                BakeSlash(pixels);
                BakeHealingCross(pixels);
                atlas.SetPixels32(pixels);
                string path = "Assets/Resources/" + BattleNumberAtlas.Path + ".png";
                File.WriteAllBytes(path, atlas.EncodeToPNG());
                AssetDatabase.ImportAsset(path);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Default;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Trilinear;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(atlas);
            }
        }

        private static void BakeCaptions(Color32[] pixels)
        {
            const string chars = Digits + Captions;
            const FontStyle style = FontStyle.Normal;
            Font font = BattleGui.GameFont;
            font.RequestCharactersInTexture(chars, Em, style);
            Texture source = font.material.mainTexture;
            RenderTexture previous = RenderTexture.active;
            RenderTexture rt = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32);
            var mask = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                mask.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                foreach (char c in chars)
                {
                    if (!font.GetCharacterInfo(c, out CharacterInfo glyph, Em, style))
                        throw new InvalidOperationException("Missing menu glyph " + c);
                    Paint(pixels, Glyph(c, 0), glyph, mask);
                }
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(mask);
            }
        }

        private static void BakeMiss(Color32[] pixels)
        {
            const string source = "Assets/Scripts/Editor/BattleEditor/Authoring/BattleMiss.png";
            var strip = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                RectInt cell = MissStrip;
                if (!strip.LoadImage(File.ReadAllBytes(source)) || strip.width != cell.width || strip.height != cell.height)
                    throw new InvalidDataException("Unexpected Miss artwork dimensions.");

                Color32[] ink = strip.GetPixels32();
                for (int y = 0; y < cell.height; y++)
                    Array.Copy(ink, y * cell.width, pixels, (cell.y + y) * Width + cell.x, cell.width);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(strip);
            }
        }

        private static Color Ink(uint rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        // The brush strip stores opacity in alpha and ink coverage in red.
        // Reuse the same silhouette, dry strokes and outline for all palettes.
        private static void BakeDamage(Color32[] pixels)
        {
            const string source = "Assets/Scripts/Editor/BattleEditor/Authoring/BattleDamageBrush.png";
            var brush = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                if (!brush.LoadImage(File.ReadAllBytes(source)) || brush.width != BrushWidth * Digits.Length ||
                    brush.height != RowHeight || brush.width > Spark(0).x)
                    throw new InvalidDataException("Unexpected damage glyph strip layout.");

                Color32[] mask = brush.GetPixels32();
                foreach (int row in new[] { BlueRow, SilverRow, CriticalRow })
                {
                    bool critical = row == CriticalRow;
                    BattleSide side = row == BlueRow ? BattleSide.Ally : BattleSide.Enemy;
                    Color edge = Ink(row == BlueRow ? 0x0e1836u : 0x220f0du);
                    Color top = Ink(critical ? 0xffef99u : BattleDamageNumberColors.Resolve(0x3232ffu, BattleDamageNumberColorMode.ByTarget, side));
                    Color middle = Ink(critical ? 0xff8147u : row == BlueRow ? 0xa0bcffu : 0xdbd8c7u);
                    Color bottom = Ink(critical ? 0xff3424u : BattleDamageNumberColors.DamageBase(side));
                    for (int y = 0; y < RowHeight; y++)
                    {
                        float t = (y - RowHeight * .5f) / BrushEm * 2f;
                        Color ink = Color.Lerp(middle, t > 0 ? top : bottom, Mathf.Abs(t));
                        for (int x = 0; x < brush.width; x++)
                        {
                            Color32 sample = mask[y * brush.width + x];
                            Color32 color = Color.Lerp(edge, ink, sample.r / 255f);
                            color.a = sample.a;
                            pixels[(row * RowHeight + y) * Width + x] = color;
                        }
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(brush);
            }
        }

        private static void Paint(Color32[] pixels, RectInt cell, CharacterInfo glyph, Texture2D mask)
        {
            var coverage = new float[cell.width * cell.height];
            int left = (cell.width - glyph.advance) / 2 + glyph.minX;
            int baseline = cell.height / 2 - 28;
            Vector2 origin = glyph.uvBottomLeft;
            Vector2 right = glyph.uvBottomRight - origin;
            Vector2 up = glyph.uvTopLeft - origin;
            bool any = false;
            for (int y = 0; y < glyph.glyphHeight; y++)
                for (int x = 0; x < glyph.glyphWidth; x++)
                {
                    Vector2 uv = origin + right * ((x + .5f) / glyph.glyphWidth) + up * ((y + .5f) / glyph.glyphHeight);
                    float alpha = mask.GetPixel((int)(uv.x * mask.width), (int)(uv.y * mask.height)).a;
                    coverage[(baseline + glyph.minY + y) * cell.width + left + x] = alpha;
                    any |= alpha > .5f;
                }
            if (!any)
                throw new InvalidOperationException("Empty menu glyph in cell " + cell);
            for (int y = 1; y < cell.height - 1; y++)
                for (int x = 1; x < cell.width - 1; x++)
                {
                    int offset = y * cell.width + x;
                    float fill = coverage[offset];
                    float alpha = fill;
                    for (int dy = -4; dy <= 4; dy++)
                        for (int dx = -4; dx <= 4; dx++)
                            if (dx * dx + dy * dy <= 17 && x + dx >= 0 && x + dx < cell.width && y + dy >= 0 && y + dy < cell.height)
                                alpha = Mathf.Max(alpha, coverage[offset + dy * cell.width + dx]);
                    if (alpha <= 0)
                        continue;
                    Color color = Color.Lerp(Color.black, Color.white, fill / alpha);
                    color.a = alpha;
                    pixels[(cell.y + y) * Width + cell.x + x] = color;
                }
        }

        private static void BakeHealingCross(Color32[] pixels)
        {
            RectInt tile = HealingCross;
            for (int y = 0; y < tile.height; y++)
            {
                for (int x = 0; x < tile.width; x++)
                {
                    float dx = Mathf.Abs(x + .5f - tile.width * .5f);
                    float dy = Mathf.Abs(y + .5f - tile.height * .5f);
                    float distance = Mathf.Max(Mathf.Min(dx, dy) - 4, Mathf.Max(dx, dy) - 17);
                    float core = Mathf.Clamp01(.5f - distance);
                    float halo = Mathf.Clamp01(1 - distance / 7);
                    Color color = Color.Lerp(Ink(0x26dc88), Ink(0xcaffdf), core);
                    color.a = Mathf.Max(core, .65f * halo * halo);
                    pixels[(tile.y + y) * Width + tile.x + x] = color;
                }
            }
        }

        private static void BakeSlash(Color32[] pixels)
        {
            // A dedicated, thin highlight stays sharp when stretched across the impact.
            RectInt tile = Slash;
            for (int y = 0; y < tile.height; y++)
            {
                for (int x = 0; x < tile.width; x++)
                {
                    float dx = x + .5f - tile.width / 2f;
                    float dy = y + .5f - tile.height / 2f;
                    float taper = Mathf.Clamp01(1 - Mathf.Abs(dx) / 91);
                    float distance = Mathf.Abs(dy - dx * .61f);
                    float core = Mathf.Clamp01(1.9f * taper + .4f - distance) * Mathf.Min(1, 8 * taper);
                    float glow = Mathf.Max(0, taper - distance / 14);
                    float glint = Mathf.Max(0, 1 - Mathf.Abs(dy) / 29 - Mathf.Abs(dx + dy * .45f) / 2);
                    float alpha = Mathf.Clamp01(core + glow * glow * .55f + glint);
                    pixels[(tile.y + y) * Width + tile.x + x] = new Color32(255, 255, 255, (byte)(255 * alpha));
                }
            }
        }

        private static void BakeSparks(Color32[] pixels)
        {
            const int cell = SparkCell;
            for (int index = 0; index < SparkAngles; index++)
            {
                float angle = index * Mathf.PI / SparkAngles;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                RectInt tile = Spark(index);
                int origin = tile.y * Width + tile.x;
                for (int y = 0; y < cell; y++)
                    for (int x = 0; x < cell; x++)
                    {
                        float dx = (x + .5f) * 2 / cell - 1;
                        float dy = 1 - (y + .5f) * 2 / cell;
                        float along = Mathf.Abs(dx * cos + dy * sin);
                        float across = Mathf.Abs(dy * cos - dx * sin);
                        float taper = Mathf.Max(0, 1 - along / .94f);
                        float core = Mathf.Clamp01((taper * .105f - across) * cell * .5f + .3f);
                        float glow = Mathf.Max(0, taper - across * 4);
                        float alpha = Mathf.Clamp01(core * Mathf.Min(1, taper * 4) + .4f * glow * glow);
                        pixels[origin + y * Width + x] = new Color32(255, 255, 255, (byte)(255 * alpha));
                    }
            }
        }
    }
}
