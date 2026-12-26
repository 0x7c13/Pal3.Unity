// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using UnityEngine;
    using UnityEngine.UIElements;

    // The title owns its landscape. Interior pages share the veil, navigation and drawing units.
    internal abstract class MenuPage : MenuScreen
    {
        protected float _unit;
        protected VisualElement _page;
        protected Label _left;
        protected Label _right;
        private MenuPalette _palette;

        protected void InitPage(bool rose)
        {
            _palette = rose ? MenuPalette.Rose : MenuPalette.Blue;
            _page = Root.Q("page");
            Root.EnableInClassList("rose", rose);
            Root.Q("veil").generateVisualContent += DrawVeil;
        }

        protected static TElement Add<TElement>(VisualElement parent, TElement element, Rect rect, string style = null)
            where TElement : VisualElement
        {
            element.style.position = Position.Absolute;
            element.pickingMode = PickingMode.Ignore;
            Place(element, rect.x, rect.y, rect.width, rect.height);
            if (style != null)
                element.AddToClassList(style);
            parent.Add(element);
            return element;
        }

        protected static VisualElement Box(VisualElement parent, Rect rect, string style = null) =>
            Add(parent, new VisualElement(), rect, style);

        protected VisualElement Landscape(VisualElement parent, Rect bounds)
        {
            var art = Box(parent, bounds);
            art.style.overflow = Overflow.Hidden;
            art.userData = _palette;
            art.generateVisualContent += ShushanSilhouette.Draw;
            return art;
        }

        protected Label Text(VisualElement parent, string text, Rect r, float size = 1, string style = null,
            TextAnchor align = TextAnchor.MiddleLeft)
        {
            var label = Add(parent, new Label(text) { enableRichText = false }, r, style);
            label.style.fontSize = Mathf.Round(_unit * size);
            label.style.unityTextAlign = align;
            return label;
        }

        protected VisualElement HitBox(VisualElement parent, Rect rect, object action)
        {
            var target = Box(parent, rect, "action");
            target.userData = action;
            target.pickingMode = PickingMode.Position;
            return target;
        }

        protected void BackButton(Rect r, float size, float cy, object action)
        {
            float u = _unit;
            var back = HitBox(_page, new Rect(r.x, cy - size / 2, size, size), action);
            float dial = Mathf.Min(size, 3 * u);
            Box(back, new Rect((size - dial) / 2, (size - dial) / 2, dial, dial)).generateVisualContent += MenuArt.DrawDial;
            back.generateVisualContent += c =>
            {
                var p = c.painter2D;
                p.strokeColor = new Color32(255, 224, 163, 255);
                p.lineWidth = Mathf.Max(1.5f, dial * .045f);
                var center = c.visualElement.contentRect.center;
                p.BeginPath();
                p.MoveTo(center + new Vector2(.08f, -.18f) * dial);
                p.LineTo(center + new Vector2(-.1f, 0) * dial);
                p.LineTo(center + new Vector2(.08f, .18f) * dial);
                p.Stroke();
            };
        }

        protected static void DrawCorners(MeshGenerationContext c)
        {
            var r = c.visualElement.contentRect;
            float size = Mathf.Min(r.width, r.height) * .07f;
            var p = c.painter2D;
            p.lineWidth = Mathf.Max(1, size * .06f);
            p.strokeColor = new Color32(255, 230, 171, 255);
            for (int i = 0; i < 4; i++)
            {
                bool left = i % 2 == 0;
                bool top = i < 2;
                var corner = new Vector2(left ? 0 : r.width, top ? 0 : r.height);
                p.BeginPath();
                p.MoveTo(corner + Vector2.right * (left ? size : -size));
                p.LineTo(corner);
                p.LineTo(corner + Vector2.up * (top ? size : -size));
                p.Stroke();
            }
        }

        private void DrawVeil(MeshGenerationContext c)
        {
            var r = c.visualElement.contentRect;
            bool rose = Root.ClassListContains("rose");
            MenuArt.Gradient(c, r, rose ? new Color32(96, 43, 72, 231) : new Color32(24, 61, 89, 235),
                rose ? new Color32(38, 18, 33, 179) : new Color32(14, 32, 46, 171));
            MenuArt.Gradient(c, r, Color.clear, rose ? new Color32(29, 13, 28, 250) : new Color32(9, 21, 38, 249), true);
        }
    }
}
