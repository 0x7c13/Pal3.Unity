// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using System.Collections.Generic;
    using System.Text;
    using UnityEngine;
    using UnityEngine.TextCore.LowLevel;
    using UnityEngine.UIElements;

    // TextCore consults OS fonts before applying the missing-character placeholder.
    // Filter only the display string, never the original save, path or player data.
    [UxmlElement]
    public sealed partial class GameLabel : Label
    {
        private static readonly Dictionary<int, bool> Coverage = new();
        private IVisualElementScheduledItem _sweep;

        public GameLabel()
        {
        }

        internal GameLabel(string value)
        {
            text = value;
        }

        public override string text
        {
            get => base.text;
            set
            {
                if (value == base.text)
                    return;
                base.text = DisplayText(value);
                bool pending = IsProgress(value);
                if (pending == (_sweep != null))
                    return;
                if (pending)
                {
                    PostProcessTextVertices = HighlightProgress;
                    _sweep = schedule.Execute(MarkDirtyRepaint).Every(16);
                }
                else
                {
                    _sweep.Pause();
                    _sweep = null;
                    PostProcessTextVertices = null;
                }
            }
        }

        // Only transient status captions, never a sentence merely mentioning an operation.
        private static bool IsProgress(string value) => value is { Length: > 2 } &&
            (value.StartsWith("正在", System.StringComparison.Ordinal) ||
                value.EndsWith("中…", System.StringComparison.Ordinal) ||
                value is "请稍候…" or "請稍候…" or "等待图形初始化" or "等待圖形初始化" ||
                value.EndsWith("\n读取期间请稍候……", System.StringComparison.Ordinal));

        // Repaint glyph colors only. The panel suspends its scheduler when the label detaches.
        private static void HighlightProgress(GlyphsEnumerable glyphs)
        {
            float radius = Mathf.Clamp(glyphs.Count * .25f, 1.35f, 3.5f);
            float phase = Mathf.Repeat(Time.unscaledTime * .76f, 1);
            float center = phase * (glyphs.Count + radius * 2) - radius;
            int index = 0;
            foreach (var glyph in glyphs)
            {
                var vertices = glyph.vertices;
                float left = index++ - center;
                for (int i = 0; i < vertices.Length; i++)
                {
                    float distance = Mathf.Abs(left + (i < 2 ? .15f : .85f)) / radius;
                    float light = Mathf.SmoothStep(1, 0, distance);
                    var vertex = vertices[i];
                    Color32 tint = vertex.tint;
                    var baseColor = Color32.Lerp(tint, new Color32(65, 57, 49, tint.a), .19f);
                    vertex.tint = Color32.Lerp(baseColor, new Color32(255, 254, 222, tint.a), light);
                    vertices[i] = vertex;
                }
            }
        }

        private static bool Supports(int code)
        {
            if (code < 128)
                return true;
            if (Coverage.Count == 0)
            {
                foreach (char c in MenuScreen.Load<TextAsset>("Fonts/charset").text)
                    Coverage[c] = true;
            }
            if (Coverage.TryGetValue(code, out bool found))
                return found;
            // Imported text can use characters outside the pre-baked atlas.
            var font = MenuScreen.Load<Font>("Fonts/LXGWWenKai-Regular");
            found = FontEngine.LoadFontFace(font) == FontEngineError.Success &&
                FontEngine.TryGetGlyphIndex((uint)code, out _);
            Coverage[code] = found;
            return found;
        }

        private static string DisplayText(string value)
        {
            if (string.IsNullOrEmpty(value))
                return value;
            StringBuilder result = null;
            int start = 0;
            for (int i = 0; i < value.Length; i++)
            {
                bool pair = char.IsSurrogatePair(value, i);
                int code = pair ? char.ConvertToUtf32(value, i) : value[i];
                if (!Supports(code))
                {
                    result ??= new StringBuilder(value.Length);
                    result.Append(value, start, i - start).Append('□');
                    start = i + (pair ? 2 : 1);
                }
                if (pair)
                    i++;
            }
            return result == null ? value : result.Append(value, start, value.Length - start).ToString();
        }
    }
}
