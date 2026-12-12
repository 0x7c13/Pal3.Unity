// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;

    public sealed partial class BattlePreview
    {
        private const int NumberOutlinePadding = 1;
        private static readonly Color32 NumberForegroundPixel = new(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue);
        private static readonly Color32 NumberOutlinePixel = new(0, 0, 0, 217);
        private static readonly Rect FullNumberRunUv = new(0, 0, 1, 1);

        private BattleSession _numberOwner;
        private BattleNumberProjection _numbers;
        private BattleNumberFont _numberFont;
        private readonly Dictionary<char, Texture2D> _numberGlyphs = new();
        private readonly Dictionary<char, byte[]> _numberGlyphAlpha = new();
        private readonly Dictionary<string, Texture2D> _numberRunTextures = new(StringComparer.Ordinal);
        private readonly HashSet<string> _activeNumberRuns = new(StringComparer.Ordinal);
        private readonly List<string> _retiredNumberRuns = new();

        public IReadOnlyList<BattleNumberFrame> NumberFrames => _numbers?.Sample() ?? Array.Empty<BattleNumberFrame>();

        public BattleDamageNumberColorMode DamageNumberColorMode
        {
            get;
            set;
        } = BattleDamageNumberColorMode.Original;

        public void ApplyNumbers(BattleSession combat)
        {
            if (_numberOwner != combat)
            {
                _numberOwner = combat;
                _numbers = _data.Resources.Codepage == 950
                    ? new BattleNumberProjection("蠱", "文錢")
                    : new BattleNumberProjection();
            }
            if (combat.Status != BattleSessionStatus.Running)
            {
                _numbers.Clear();
                ClearNumberRunTextures();
                return;
            }
            _numbers.Synchronize(combat.Events, combat.SimulationTick);
        }

        private byte[] NumberGlyphAlpha(char character)
        {
            if (_numberGlyphAlpha.TryGetValue(character, out byte[] cached))
                return cached;

            if (_numberFont == null)
            {
                const string path = "basedata.cpk\\gbdata\\unicode20.tft";
                var entry = _data.Resources.Find(path) ?? throw new FileNotFoundException("Missing original battle font: " + path);
                _numberFont = new BattleNumberFont(_data.Resources.Read(entry));
            }

            byte[] alpha = _numberFont.GlyphAlpha(character);
            EnsureNumberGlyphTexture(character, alpha);
            _numberGlyphAlpha.Add(character, alpha);
            return alpha;
        }

        private void EnsureNumberGlyphTexture(char character, byte[] alpha)
        {
            if (_numberGlyphs.ContainsKey(character))
                return;

            var pixels = new Color32[alpha.Length];
            for (int y = 0; y < BattleNumberFont.Size; y++)
                for (int x = 0; x < BattleNumberFont.Size; x++)
                    pixels[(BattleNumberFont.Size - 1 - y) * BattleNumberFont.Size + x] =
                        new Color32(255, 255, 255, alpha[y * BattleNumberFont.Size + x]);

            Texture2D texture = CreateNumberGlyphTexture("Battle number " + (int)character,
                BattleNumberFont.Size, BattleNumberFont.Size, pixels);
            try
            {
                _numberGlyphs.Add(character, texture);
            }
            catch
            {
                DestroyNumberTexture(texture);
                throw;
            }
        }

        private Texture2D NumberRunTexture(string text)
        {
            if (_numberRunTextures.TryGetValue(text, out Texture2D cached))
                return cached;

            int runWidth = 0;
            foreach (char character in text)
                runWidth += BattleNumberFont.Advance(character);
            if (runWidth <= 0)
            {
                _numberRunTextures.Add(text, null);
                return null;
            }

            int paddedWidth = runWidth + NumberOutlinePadding * 2;
            int paddedHeight = BattleNumberFont.Size + NumberOutlinePadding * 2;
            var glyphAlphas = new byte[text.Length][];
            for (int i = 0; i < text.Length; i++)
                glyphAlphas[i] = NumberGlyphAlpha(text[i]);

            Color32[] pixels = BuildNumberRunPixels(text, glyphAlphas, paddedWidth, paddedHeight);
            if (pixels == null)
            {
                _numberRunTextures.Add(text, null);
                return null;
            }

            Texture2D texture = CreateNumberGlyphTexture("Battle number run " + text, paddedWidth, paddedHeight, pixels);
            try
            {
                _numberRunTextures.Add(text, texture);
                return texture;
            }
            catch
            {
                DestroyNumberTexture(texture);
                throw;
            }
        }

        private static Color32[] BuildNumberRunPixels(string text, byte[][] glyphAlphas, int paddedWidth, int paddedHeight)
        {
            int count = paddedWidth * paddedHeight;
            var foregroundMask = new bool[count];
            bool hasPixels = false;

            int cursorX = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char character = text[i];
                int advance = BattleNumberFont.Advance(character);
                int cropX = (BattleNumberFont.Size - advance) / 2;
                byte[] alpha = glyphAlphas[i];

                for (int y = 0; y < BattleNumberFont.Size; y++)
                {
                    int maskRow = (y + NumberOutlinePadding) * paddedWidth + cursorX + NumberOutlinePadding;
                    int srcRow = y * BattleNumberFont.Size + cropX;
                    for (int x = 0; x < advance; x++)
                        if (alpha[srcRow + x] != 0)
                        {
                            foregroundMask[maskRow + x] = true;
                            hasPixels = true;
                        }
                }

                cursorX += advance;
            }

            if (!hasPixels)
                return null;

            var pixels = new Color32[count];
            for (int paddedY = 0; paddedY < paddedHeight; paddedY++)
            {
                int texRow = (paddedHeight - 1 - paddedY) * paddedWidth;
                int maskRow = paddedY * paddedWidth;
                int minY = paddedY > 0 ? paddedY - 1 : 0;
                int maxY = paddedY + 1 < paddedHeight ? paddedY + 1 : paddedHeight - 1;
                for (int paddedX = 0; paddedX < paddedWidth; paddedX++)
                {
                    if (foregroundMask[maskRow + paddedX])
                    {
                        pixels[texRow + paddedX] = NumberForegroundPixel;
                        continue;
                    }

                    int minX = paddedX > 0 ? paddedX - 1 : 0;
                    int maxX = paddedX + 1 < paddedWidth ? paddedX + 1 : paddedWidth - 1;
                    bool hasNeighbor = false;
                    for (int ny = minY; ny <= maxY && !hasNeighbor; ny++)
                    {
                        int neighborRow = ny * paddedWidth;
                        for (int nx = minX; nx <= maxX; nx++)
                            if (foregroundMask[neighborRow + nx])
                            {
                                hasNeighbor = true;
                                break;
                            }
                    }

                    if (hasNeighbor)
                        pixels[texRow + paddedX] = NumberOutlinePixel;
                }
            }

            return pixels;
        }

        private static Texture2D CreateNumberGlyphTexture(string name, int width, int height, Color32[] pixels)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                return texture;
            }
            catch
            {
                DestroyNumberTexture(texture);
                throw;
            }
        }

        private static void DestroyNumberTexture(Texture2D texture)
        {
            if (texture != null)
                UnityEngine.Object.DestroyImmediate(texture);
        }

        private void RetireUnusedNumberRuns()
        {
            if (_numberRunTextures.Count == 0)
                return;
            _retiredNumberRuns.Clear();
            foreach (string text in _numberRunTextures.Keys)
                if (!_activeNumberRuns.Contains(text))
                    _retiredNumberRuns.Add(text);
            foreach (string text in _retiredNumberRuns)
            {
                DestroyNumberTexture(_numberRunTextures[text]);
                _numberRunTextures.Remove(text);
            }
            _retiredNumberRuns.Clear();
        }

        private void ClearNumberRunTextures()
        {
            foreach (Texture2D texture in _numberRunTextures.Values)
                DestroyNumberTexture(texture);
            _numberRunTextures.Clear();
            _activeNumberRuns.Clear();
            _retiredNumberRuns.Clear();
        }

        public static Rect NumberBounds(BattleNumberFrame frame, Vector2 projected, BattleHudViewport viewport)
        {
            int width = 0;
            foreach (char character in frame.Text)
                width += BattleNumberFont.Advance(character);
            return new Rect(projected.x + frame.OffsetX * viewport.Scale,
                projected.y + (frame.OffsetY - BattleNumberFont.Size) * viewport.Scale,
                width * viewport.Scale, BattleNumberFont.Size * viewport.Scale);
        }

        public void DrawBattleNumbers(BattleSession combat, Rect viewport, Vector4 safeInsets = default)
        {
            if (combat == null || combat.IsModalPresentation || combat.Status != BattleSessionStatus.Running ||
                Event.current.type != EventType.Repaint || viewport.width < 1 || viewport.height < 1)
                return;
            ApplyNumbers(combat);
            View.SetViewportContext(viewport);
            var context = new BattleHudViewport(viewport, safeInsets);
            Color previous = GUI.color;
            GUI.BeginGroup(context.SafeRect);
            try
            {
                _activeNumberRuns.Clear();
                float pad = NumberOutlinePadding * context.Scale;
                foreach (BattleNumberFrame frame in NumberFrames)
                {
                    if (frame.Alpha == 0 || string.IsNullOrEmpty(frame.Text))
                        continue;
                    _activeNumberRuns.Add(frame.Text);
                    if (!View.Project(BattleAnimationCatalog.UnityPosition(frame.Position), viewport, out Vector2 point))
                        continue;
                    Rect bounds = NumberBounds(frame, point, context);
                    bounds.position -= context.SafeRect.position;
                    Texture2D texture = NumberRunTexture(frame.Text);
                    if (texture == null)
                        continue;
                    uint color = BattleDamageNumberColors.Resolve(frame.Color, DamageNumberColorMode);
                    GUI.color = new Color32((byte)(color >> 16), (byte)(color >> 8), (byte)color, frame.Alpha);
                    GUI.DrawTextureWithTexCoords(
                        new Rect(bounds.x - pad, bounds.y - pad, bounds.width + pad * 2, bounds.height + pad * 2),
                        texture, FullNumberRunUv, true);
                }

                RetireUnusedNumberRuns();
            }
            finally
            {
                GUI.EndGroup();
                GUI.color = previous;
            }
        }

        private void DisposeNumbers()
        {
            ClearNumberRunTextures();
            foreach (Texture2D texture in _numberGlyphs.Values)
                DestroyNumberTexture(texture);
            _numberGlyphs.Clear();
            _numberGlyphAlpha.Clear();
            _numberFont = null;
            _numbers?.Clear();
            _numberOwner = null;
        }
    }
}
