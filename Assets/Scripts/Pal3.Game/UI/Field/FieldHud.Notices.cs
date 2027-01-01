// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Field
{
    using System.Collections.Generic;
    using Rendering.ScreenEffects;
    using Toolkit;
    using UnityEngine.Experimental.Rendering;
    using UnityEngine.Rendering;
    using UnityEngine;
    using UnityEngine.UIElements;
    using static Toolkit.MenuPage;

    internal sealed partial class FieldHud
    {
        internal sealed class Notices
        {
            private const float BandSpacing = 14;
            private readonly VisualElement _stack;
            private readonly List<(VisualElement Band, float Age, bool Note, bool Field)> _items = new();
            private bool _fieldPaused;
            private RTHandle _backdrop;
            private Pal3ScreenEffects _effects;
            private bool _showScene;
#if PAL3
            private readonly Label _challenge;
#endif

            internal Notices(VisualElement root)
            {
                _stack = Box(root, default);
                _stack.style.alignItems = Align.Center;
                _stack.style.height = StyleKeyword.Auto;
#if PAL3
                _challenge = Caption(_stack, "", default, 24);
                _challenge.style.position = Position.Relative;
                _challenge.style.width = Length.Percent(100);
                _challenge.style.whiteSpace = WhiteSpace.Normal;
                _challenge.style.height = StyleKeyword.Auto;
                _challenge.style.paddingTop = _challenge.style.paddingBottom = 6;
                _challenge.style.marginBottom = BandSpacing;
                _challenge.style.backgroundColor = Ink;
                _challenge.style.display = DisplayStyle.None;
#endif
            }

#if PAL3
            // The ship panel ends at y=76 on a 600-high canvas. Notices start at 54 on a 900-high one.
            internal void SetSailing(bool visible) => _stack.style.paddingTop = visible ? 76 : 0;

            internal void Challenge(bool visible, string text, bool warning)
            {
                _challenge.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                if (visible)
                {
                    _challenge.text = text;
                    _challenge.style.color = warning ? (Color)new Color32(255, 117, 97, 255) : Gold;
                }
            }
#endif

            public bool HasActiveMessages => _items.Count != 0;

            internal void SetFieldPaused(bool paused)
            {
                if (_fieldPaused == paused)
                    return;
                _fieldPaused = paused;
                // Keep pending pickups for the field while a menu or battle is active.
                for (int i = _items.Count - 1; i >= 0; i--)
                {
                    var entry = _items[i];
                    if (entry.Field)
                        entry.Band.style.display = paused ? DisplayStyle.None : DisplayStyle.Flex;
                    else if (!paused && entry.Note && entry.Age >= 1f)
                    {
                        // A result posted just before closing (e.g. saving) still needs time to be read.
                        entry.Band.RemoveFromHierarchy();
                        _items.RemoveAt(i);
                    }
                }
            }

            internal void Layout(Rect safe, float unit, bool map, bool role)
            {
                float width = safe.width / unit;
                float free = width - 2 * (role ? 350 : map ? 340 : 0);
                float top = 54;
                if (free < 285)
                {
                    top = map ? 355 : 146;
                    // The right-hand effect badges continue below the portrait.
                    free = width - (map ? 64 : 436);
                }
                float limit = Mathf.Min(free, 870);
                _stack.style.top = (Screen.height - safe.yMax) / unit + top;
                _stack.style.left = safe.center.x / unit - limit / 2;
                _stack.style.width = limit;
            }

            public void ClearNote()
            {
                for (int i = _items.Count - 1; i >= 0; i--)
                {
                    if (_items[i].Note)
                    {
                        _items[i].Band.RemoveFromHierarchy();
                        _items.RemoveAt(i);
                    }
                }
            }

            public void Clear()
            {
                foreach (var item in _items)
                    item.Band.RemoveFromHierarchy();
                _items.Clear();
            }

            public void Note(string message) => Push(message, true);

            public void Head(string message) => Push(message, false);

            private void Push(string message, bool note)
            {
                if (string.IsNullOrWhiteSpace(message))
                    return;
                // Only replace the contextual note. A note must not erase earned rewards.
                ClearNote();
                var item = Box(_stack, default);
                item.style.position = Position.Relative;
                item.style.width = item.style.height = StyleKeyword.Auto;
                item.style.maxWidth = Length.Percent(100);
                var label = Caption(item, message, default, 24);
                label.style.position = Position.Relative;
                label.style.width = label.style.height = StyleKeyword.Auto;
                label.style.whiteSpace = WhiteSpace.Normal;
                item.style.paddingLeft = item.style.paddingRight = 64;
                item.style.paddingTop = item.style.paddingBottom = 12;
                item.style.marginBottom = BandSpacing;
                item.style.opacity = 0;
                item.generateVisualContent += DrawBand;
                item.RegisterCallback<GeometryChangedEvent>(evt => ((VisualElement)evt.target).MarkDirtyRepaint());
                _items.Add((item, 0, note, !_fieldPaused));
            }

            internal void Release()
            {
                if (_effects != null)
                    _effects.NoticeBackdrop = null;
                _backdrop?.Release();
            }

            // A whole stack of floating notices shares one reduced world image.
            internal void UpdateBackdrop(bool worldVisible)
            {
                bool active = worldVisible && !_fieldPaused && _items.Count > 0;
                if (active && _backdrop == null && Pal3.WorldCamera != null && Pal3.WorldCamera.TryGetComponent(out _effects))
                {
                    _backdrop = RTHandles.Alloc(48, 27, GraphicsFormat.R8G8B8A8_UNorm,
                        filterMode: FilterMode.Bilinear, wrapMode: TextureWrapMode.Clamp, name: "Pal3 Notice backdrop");
                }
                bool showScene = active && _effects != null && _effects.Curtain.a < 1;
                if (showScene == _showScene)
                    return;
                _showScene = showScene;
                _effects.NoticeBackdrop = showScene ? _backdrop : null;
                foreach (var entry in _items)
                    entry.Band.MarkDirtyRepaint();
            }

            private void DrawBand(MeshGenerationContext c)
            {
                Rect r = new(Vector2.zero, c.visualElement.layout.size);
                // Ignore the brief entrance scale when mapping the final band to the scene.
                Rect bounds = _stack.LocalToWorld(c.visualElement.layout);
                Vector2 screen = c.visualElement.panel.visualTree.layout.size;
                Rect uv = new(bounds.position / screen, bounds.size / screen);
                SceneWash.Draw(c, r, _showScene ? _backdrop.rt : null, uv, sideFade: 48 / r.width);
                var p = c.painter2D;
                for (int i = 0; i < 2; i++)
                {
                    float y = i * r.height;
                    Line(p, new Vector2(38, y), new Vector2(r.width - 38, y), Gold);
                    Vector2 center = new(i == 0 ? 43 : r.width - 43, r.center.y);
                    Line(p, center - new Vector2(3, 3), center + new Vector2(3, 3), Gold, 8);
                }
            }

            public void Update(float deltaTime)
            {
                for (int i = _items.Count - 1; i >= 0; i--)
                {
                    var (item, age, note, field) = _items[i];
                    if (field && _fieldPaused)
                        continue;
                    age += Mathf.Max(0, deltaTime);
                    _items[i] = (item, age, note, field);
                    if (age >= 4)
                    {
                        item.RemoveFromHierarchy();
                        _items.RemoveAt(i);
                        continue;
                    }
                    float entry = MenuMotion.EaseOut(age / .18f);
                    item.style.opacity = entry * Mathf.Clamp01((4 - age) / (note ? .38f : 2.5f));
                    item.style.scale = new Scale(Vector3.one * (.94f + .06f * MenuMotion.Settle(age / .28f)));
                }
            }
        }
    }
}
