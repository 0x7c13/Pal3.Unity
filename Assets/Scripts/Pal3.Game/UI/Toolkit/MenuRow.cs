// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed class MenuRow<T> : VisualElement
    {
        private readonly VisualElement _wash;
        private readonly VisualElement _glyph;
        private readonly VisualElement _dial;
        private readonly VisualElement _accent;
        private readonly Label _word;
        private readonly Label _detail;

        internal T Id
        {
            get;
        }

        internal MenuRow(T id, string caption, System.Action<MeshGenerationContext> drawGlyph, MenuPalette palette)
        {
            Id = id;
            name = id?.ToString();
            AddToClassList("row");
            _wash = Ornament("wash", MenuArt.DrawWash);
            _wash.userData = palette;
            _accent = Ornament("accent", MenuArt.DrawAccent);
            _glyph = Ornament("glyph", drawGlyph);
            _glyph.userData = palette;
            _dial = Ornament("dial", context =>
            {
                var r = context.visualElement.contentRect;
                var halo = new MenuArt.Lights(context, 1);
                halo.Add(r.center, r.width * .5f, r.height * .5f, .32f, true);
                MenuArt.DrawDial(context);
            });
            _word = new GameLabel(caption) { pickingMode = PickingMode.Ignore };
            _word.AddToClassList("word");
            Add(_word);
            _detail = new GameLabel { pickingMode = PickingMode.Ignore };
            _detail.AddToClassList("detail");
            Add(_detail);
            SetDetail(null);
        }

        internal MenuRow(T id, string caption, Texture2D texture)
            : this(id, caption, null, default)
        {
            _wash.generateVisualContent -= MenuArt.DrawWash;
            _wash.generateVisualContent += MenuArt.DrawFocus;
            _glyph.style.backgroundImage = texture;
            _glyph.AddToClassList("icon");
        }

        internal void SetDetail(string text)
        {
            _detail.text = text ?? "";
            _detail.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private VisualElement Ornament(string className, System.Action<MeshGenerationContext> draw)
        {
            var element = new VisualElement { pickingMode = PickingMode.Ignore };
            element.AddToClassList(className);
            element.generateVisualContent += draw;
            Add(element);
            return element;
        }

        internal void Highlight(bool selected, MenuLight light)
        {
            if (selected == ClassListContains("selected"))
                return;
            light.Select(this, selected, "selected");
            _glyph.MarkDirtyRepaint();
        }

        internal void Layout(float height, float font, float width = 0)
        {
            style.height = height;
            style.fontSize = font;
            float inset = width > 0 ? .9f * font : 0;
            style.paddingLeft = inset;
            _wash.style.left = width > 0 ? 0 : -1.48f * font;
            _wash.style.width = width > 0 ? width : 15.3f * font;
            float start = inset + 1.7f * font;
            _accent.style.left = start;
            _accent.style.width = width > 0 ? Mathf.Clamp(width - start - inset, 0, 8.5f * font) : 8.5f * font;
            _accent.style.height = Mathf.Max(1, Mathf.Round(font / 25));
            _glyph.style.width = _glyph.style.height = font * 1.16f;
            _glyph.style.marginRight = font * .86f;
            _dial.style.width = _dial.style.height = font * 1.95f;
            _dial.style.left = inset - font * .395f;
            _word.style.letterSpacing = 14;
            _detail.style.fontSize = font * .56f;
            _detail.style.marginLeft = font;
            _detail.style.letterSpacing = 4;
        }
    }
}
