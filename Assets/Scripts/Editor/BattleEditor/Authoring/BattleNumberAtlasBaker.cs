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
                BakeGlyphs(pixels, Digits + Captions, FontStyle.Normal, 0);
                BakeGlyphs(pixels, Digits, FontStyle.Normal, 1);
                BakeGlyphs(pixels, Digits, FontStyle.Bold, 2);
                BakeSparks(pixels);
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

        private static void BakeGlyphs(Color32[] pixels, string chars, FontStyle style, int row)
        {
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
                    Paint(pixels, Glyph(c, row), glyph, mask, row);
                }
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(mask);
            }
        }

        private static Color Ink(uint rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        private static void Paint(Color32[] pixels, RectInt cell, CharacterInfo glyph, Texture2D mask, int row)
        {
            BattleSide side = row == 2 ? BattleSide.Enemy : BattleSide.Ally;
            Color top = Ink(BattleDamageNumberColors.Resolve(0x3232ffu, BattleDamageNumberColorMode.ByTarget, side));
            Color bottom = Ink(BattleDamageNumberColors.DamageBase(side));
            Color edge = row == 0 ? Color.black : Ink(row == 2 ? 0x271911u : 0x13255cu);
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
                    Color color = row == 0 ? Color.white : Color.Lerp(bottom, top, (y - 24f) / 48);
                    color = Color.Lerp(edge, color, fill / alpha);
                    color.a = alpha;
                    pixels[(cell.y + y) * Width + cell.x + x] = color;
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
