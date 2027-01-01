// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    // The title owns its landscape. Interior pages share the veil, navigation and drawing units.
    internal abstract class MenuPage : MenuScreen
    {
        protected float _unit;
        protected VisualElement _page;
        protected Label _left;
        protected Label _right;
        private MenuPalette _palette;

        protected static ScrollView SmoothScroll(ScrollView view)
        {
            // Let the panel update inertia every rendered frame, including on high-refresh displays.
            view.elasticAnimationIntervalMs = 1;
            view.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;
            view.contentContainer.usageHints |= UsageHints.DynamicTransform;
            return view;
        }

        protected void ScrollDetail(ScrollView detail)
        {
            if (Keyboard.current is { enabled: true } keys && (keys.pageUpKey.wasPressedThisFrame || keys.pageDownKey.wasPressedThisFrame))
            {
                ChangeDevice(keys);
                detail.verticalScroller.value += (keys.pageDownKey.wasPressedThisFrame ? 1 : -1) * detail.contentViewport.layout.height * .85f;
            }
            else if (Gamepad.current is { enabled: true } pad && pad.rightStick.ReadValue() is { y: not 0 } stick)
            {
                ChangeDevice(pad);
                detail.verticalScroller.value -= stick.y * _unit * 20 * Time.unscaledDeltaTime;
            }
        }

        protected void InitPage(bool rose)
        {
            _palette = rose ? MenuPalette.Rose : MenuPalette.Blue;
            _page = Root.Q("page");
            Root.EnableInClassList("rose", rose);
            Root.Q("veil").generateVisualContent += DrawVeil;
        }

        protected internal static TElement Add<TElement>(VisualElement parent, TElement element, Rect rect, string style = null)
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

        protected internal static VisualElement Box(VisualElement parent, Rect rect, string style = null) =>
            Add(parent, new VisualElement(), rect, style);

        protected Image Landscape(VisualElement parent, Rect bounds, byte alpha = 130)
        {
            var art = Add(parent, new Image(), bounds);
            MenuArt.SetShushan(art, _palette, alpha);
            return art;
        }

        protected void Emblem(VisualElement parent, Rect area, Texture2D icon, Rect? uv = null)
        {
            float size = Mathf.Min(area.width, area.height) * .84f;
            var center = area.center;
            var ring = Box(parent, new Rect(center.x - size / 2, center.y - size / 2, size, size));
            var accent = MenuArt.Accent(_palette);
            Add(ring, new Image { image = Load<Texture2D>("UI/Party/CatalogueGlow"), tintColor = accent },
                new Rect(0, 0, size, size)).style.opacity = .34f;
            Add(ring, new Image { image = Load<Texture2D>("UI/Party/CatalogueHalo"), tintColor = accent },
                new Rect(0, 0, size, size)).style.opacity = .58f;
            Add(ring, new Image { image = icon, uv = uv ?? new Rect(0, 0, 1, 1), tintColor = new Color32(255, 224, 163, 245) },
                new Rect(.32f * size, .32f * size, .36f * size, .36f * size));
        }

        protected Label Text(VisualElement parent, string text, Rect r, float size = 1, string style = null,
            TextAnchor align = TextAnchor.MiddleLeft)
        {
            var label = Add(parent, new GameLabel(text) { enableRichText = false }, r, style);
            label.style.fontSize = Mathf.Round(_unit * size);
            label.style.unityTextAlign = align;
            return label;
        }

        protected static void AddToggleTrack(VisualElement row, float right, float centerY, float width)
        {
            float unit = width / 2.5f;
            float radius = 1.17f * unit / 2;
            var track = Box(row, new Rect(right - width, centerY - radius, width, 2 * radius), "toggle");
            track.style.borderTopLeftRadius = track.style.borderBottomLeftRadius =
                track.style.borderTopRightRadius = track.style.borderBottomRightRadius = radius;
            Box(track, new Rect(.16f * unit - 1, .19f * unit - 1, .79f * unit, .79f * unit), "knob");
        }

        // The row selects the preview. Only a press and release on the value can change it.
        protected static VisualElement ValueTarget(VisualElement row, Rect bounds)
        {
            var hit = Box(row, bounds, "value-target");
            hit.userData = row.userData;
            hit.pickingMode = PickingMode.Position;
            return hit;
        }

        protected static bool IsValueTarget(VisualElement target) => target.ClassListContains("value-target");

        protected VisualElement HitBox(VisualElement parent, Rect rect, object action, string style = "action")
        {
            var target = Box(parent, rect, style);
            target.userData = action;
            target.pickingMode = PickingMode.Position;
            return target;
        }

        protected VisualElement TabButton(VisualElement parent, Rect rect, object action, bool selected)
        {
            var tab = HitBox(parent, rect, action);
            tab.AddToClassList("menu-tab");
            if (selected)
            {
                tab.AddToClassList("selected");
                tab.generateVisualContent += c =>
                {
                    var r = c.visualElement.contentRect;
                    MenuArt.Gradient(c, r, Color.clear, new Color32(255, 215, 139, 49), true);
                    var light = new MenuArt.Lights(c, 1);
                    light.Add(new Vector2(r.center.x, r.height * .91f), r.width * .42f, r.height * .09f, .49f, true);
                };
            }
            else
            {
                var hover = new Rect(.06f * rect.width, .17f * rect.height, .88f * rect.width, .66f * rect.height);
                Box(tab, hover, "tab-hover");
            }
            return tab;
        }

        protected void BackButton(Rect r, float size, float cy, object action, VisualElement parent = null)
        {
            float u = _unit;
            // Keep the dial and its rollover at their original size inside the larger target.
            float pad = size * .25f;
            float side = size + 2 * pad;
            var hit = HitBox(parent ?? _page, new Rect(r.x - pad, cy - side / 2, side, side), action);
            hit.AddToClassList("menu-back");
            var back = Box(hit, new Rect(pad, pad, size, size), "back-face");
            float dial = Mathf.Min(size * .76f, 2.36f * u);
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
