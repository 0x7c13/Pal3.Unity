// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    public readonly struct BattleHudCanvas : IDisposable
    {
        private static readonly Dictionary<(bool Playing, bool ProSkin, int Size, Color Color,
            (bool Tight, bool Wrap, bool Vital) Format, TextAnchor? Alignment), GUIStyle> Labels = new();

        internal static GUIStyle VitalStyle(int size) => LabelStyle(size, Color.white, tight: true, vital: true);

        private static readonly Color VitalOutlineColor = new(0.02f, 0.025f, 0.04f, 0.97f);
        private static readonly Vector2[] VitalOutlineDirections =
        {
            new(-1f, -1f),
            new(0f, -1f),
            new(1f, -1f),
            new(-1f, 0f),
            new(1f, 0f),
            new(-1f, 1f),
            new(0f, 1f),
            new(1f, 1f),
        };

        private readonly Matrix4x4 _matrix;
        private readonly Color _color;

        public BattleHudCanvas(BattleHudViewport viewport) : this(viewport.SafeRect, viewport.Scale)
        {
        }

        public BattleHudCanvas(Rect area, float scale)
        {
            _matrix = GUI.matrix;
            _color = GUI.color;
            // Clip bounds must be established in the scaled coordinate system.
            // Scaling after BeginGroup leaves a physical-sized clip over a
            // reference-sized canvas and cuts the lower/right-hand controls.
            GUI.matrix = _matrix * Matrix4x4.Scale(new Vector3(scale, scale, 1));
            GUI.BeginGroup(new Rect(area.position / scale, area.size / scale));
        }

        public void Dispose()
        {
            GUI.EndGroup();
            GUI.color = _color;
            GUI.matrix = _matrix;
        }

        internal static Rect ScaleRect(Rect rect, float scale) => new(rect.position * scale, rect.size * scale);

        // One entry per visible gauge. A changing value replaces its previous
        // content instead of growing a cache for every number seen in combat.
        internal sealed class VitalLabel
        {
            private int _value;
            private GUIStyle _measuredStyle;
            private Font _font;
            private float _width;
            private GUIStyle _baselineStyle;
            private Font _baselineFont;
            private float _baseline;

            internal GUIContent Content { get; } = new();

            internal float Measure(int value, GUIStyle style)
            {
                if (_measuredStyle == null || _value != value)
                {
                    Content.text = value.ToString();
                    _value = value;
                    _baselineStyle = null;
                    _measuredStyle = null;
                }
                if (_measuredStyle != style || _font != style.font)
                {
                    _width = style.CalcSize(Content).x;
                    _measuredStyle = style;
                    _font = style.font;
                }
                return _width;
            }

            internal float Baseline(GUIStyle style)
            {
                if (_baselineStyle != style || _baselineFont != style.font)
                {
                    _baseline = VitalBaseline(Content.text, style);
                    _baselineStyle = style;
                    _baselineFont = style.font;
                }
                return _baseline;
            }
        }

        public static void DrawVitalNumber(Rect track, int value, string kind, float scale = 1f) =>
            DrawVitalNumber(track, value, kind, scale, null);

        internal static void DrawVitalNumber(Rect track, int value, string kind, float scale, VitalLabel label)
        {
            // These digits are passive, fixed-position graphics. They do not
            // participate in IMGUI hit testing, layout or tooltip handling.
            if (Event.current?.type != EventType.Repaint)
                return;

            label ??= new VitalLabel();
            // CCBDisplayChain::ShowRoleState uses the progress control display value. Both
            // state/result callers publish these offsets. Keep the native baseline
            // with larger bold, pale-colored digits and a dark outline for mobile readability.
            // Pixel2FloatY and gbNumFont::Flush make +5 the lower baseline;
            // the native number glyph extends upward by 12 * 1.3 pixels.
            int x = kind == "GP" ? 31 : kind == "MP" ? 23 : 22;
            Color color = kind == "GP" ? new Color32(172, 228, 255, 255) : kind == "MP" ? new Color32(215, 171, 255, 255) : new Color32(255, 189, 163, 255);
            Rect number = new(track.x + x, track.y + 5 - 26f, track.width - x, 26f);
            Rect rect = ScaleRect(number, scale);
            int fontSize = Math.Max(1, Mathf.RoundToInt(20 * scale));
            // Keep the bundled label font. Measuring Unity's built-in font can synchronously
            // enumerate every system font on the first iOS battle frame.
            GUIStyle style = VitalStyle(fontSize);
            float textWidth = label.Measure(value, style);
            GUIContent content = label.Content;
            if (rect.width > 0 && textWidth > rect.width)
                style = VitalStyle(Math.Max(1, Mathf.FloorToInt(fontSize * rect.width / textWidth)));
            float baseline = label.Baseline(style);
            if (float.IsFinite(baseline))
                rect.y = track.y * scale + baseline;

            Color previousColor = GUI.color;
            try
            {
                Vector2 offset = VitalOutlineOffset();
                GUI.color = previousColor * VitalOutlineColor;
                for (int i = 0; i < VitalOutlineDirections.Length; i++)
                {
                    Vector2 direction = VitalOutlineDirections[i];
                    style.Draw(
                        new Rect(
                            rect.x + direction.x * offset.x,
                            rect.y + direction.y * offset.y,
                            rect.width,
                            rect.height),
                        content, false, false, false, false);
                }

                GUI.color = previousColor * color;
                style.Draw(rect, content, false, false, false, false);
            }
            finally
            {
                GUI.color = previousColor;
            }
        }

        private static float VitalBaseline(string text, GUIStyle style)
        {
            // Anchor the visible digit ink, not the top of the font's line box.
            // Recalculate after width fitting so shorter glyphs keep the same baseline.
            Font font = style.font;
            font.RequestCharactersInTexture(text, style.fontSize, style.fontStyle);
            int minimumY = int.MaxValue;
            foreach (char character in text)
                if (font.GetCharacterInfo(character, out CharacterInfo glyph, style.fontSize, style.fontStyle))
                    minimumY = Math.Min(minimumY, glyph.minY);
            float fontScale = font.fontSize > 0 ? style.fontSize / (float)font.fontSize :
                style.lineHeight / Math.Max(1, font.lineHeight);
            float ascent = font.ascent * fontScale;
            return minimumY != int.MaxValue && ascent > 0 ? minimumY - ascent : float.NaN;
        }

        private static Vector2 VitalOutlineOffset()
        {
            Matrix4x4 matrix = GUI.matrix;
            float scaleX = new Vector2(matrix.m00, matrix.m10).magnitude;
            float scaleY = new Vector2(matrix.m01, matrix.m11).magnitude;
            float offsetX = scaleX > 0.001f ? Mathf.Clamp(1.5f / scaleX, 0.75f, 1.5f) : 1f;
            float offsetY = scaleY > 0.001f ? Mathf.Clamp(1.5f / scaleY, 0.75f, 1.5f) : 1f;
            return new Vector2(offsetX, offsetY);
        }

        internal static GUIStyle LabelStyle(int size, Color color, bool tight = false, bool wrap = false,
            TextAnchor? alignment = null, bool vital = false)
        {
            bool proSkin = true;
#if UNITY_EDITOR
            if (!Application.isPlaying)
                proSkin = UnityEditor.EditorGUIUtility.isProSkin;
#endif
            var key = (Application.isPlaying, proSkin, size, color, (tight, wrap, vital), alignment);
            if (Labels.TryGetValue(key, out GUIStyle cached))
                return cached;
            var style = new GUIStyle(BattleGui.Label)
            {
                fontSize = size,
                clipping = TextClipping.Clip,
                richText = false,
                wordWrap = wrap
            };
            if (vital)
            {
                style.clipping = TextClipping.Overflow;
                style.fontStyle = FontStyle.Bold;
            }
            if (tight)
            {
                style.padding = new RectOffset();
                style.alignment = TextAnchor.UpperLeft;
            }
            if (alignment.HasValue)
                style.alignment = alignment.Value;
            // Keep the native text color when Unity uses a hover or keyboard state.
            foreach (GUIStyleState state in new[] { style.normal, style.hover, style.active, style.focused,
                style.onNormal, style.onHover, style.onActive, style.onFocused })
            {
                state.textColor = color;
                state.background = null;
            }
            return Labels[key] = style;
        }

        public static Rect ProgressFill(Rect track, float fraction, bool result)
        {
            // UIProgressBar::Render plus released state/result radius settings.
            float inset = result ? 1 : 0;
            float width = result ? 81 : 76;
            return new Rect(track.x + inset, track.y + 2, width * Mathf.Clamp01(fraction), 7);
        }

        internal static Rect ProtectionLoveFill(Rect track, int love)
        {
            // UIProgressBar uses a two-pixel border in addition to the
            // protection window's 48/23/11/5 insets and raises the top by one.
            return new Rect(track.x + 50, track.y + 24, (track.width - 63) * Mathf.Clamp01(love / 100f), track.height - 31);
        }

        internal static Rect SwordChargeFill(Rect track, float fraction)
        {
            // The blade artwork starts inside the native vertical progress control.
            const float left = 4, right = 2, bottom = 5, top = 6;
            float height = (track.height - top - bottom) * Mathf.Clamp01(fraction);
            return new Rect(track.x + left, track.yMax - bottom - height, track.width - left - right, height);
        }

        // Original UI images have power-of-two padding. TGA row zero enters
        // Unity at v=0, so the native top-left crop uses the lower UV range.
        public static Rect SpriteUv(Texture2D texture, Vector2 nativeSize) => new(0, 0,
            Math.Min(nativeSize.x, texture.width) / texture.width,
            Math.Min(nativeSize.y, texture.height) / texture.height);
    }
}
