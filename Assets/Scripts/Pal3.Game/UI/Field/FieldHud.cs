// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Field
{
    using System;
    using Input;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;
    using static Toolkit.MenuPage;
    using Object = UnityEngine.Object;
    using FieldEffects = GameSystems.Team.PlayerProgressManager.FieldEffects;

    // This document only paints. The existing pointer owners arbitrate drags, taps and holds.
    internal sealed partial class FieldHud : IDisposable
    {
#if PAL3
        internal static readonly Color Ink = new Color32(10, 27, 44, 230);
        internal const MenuPalette Palette = MenuPalette.Blue;
#elif PAL3A
        internal static readonly Color Ink = new Color32(36, 17, 34, 230);
        internal const MenuPalette Palette = MenuPalette.Rose;
#endif
        internal static readonly Color Gold = new Color32(255, 221, 153, 255);
        private readonly (int Frame, int Next)[] _releases = new (int, int)[PointerId.touchPointerCount];
        private readonly PanelSettings _panel;
        private readonly GameObject _owner;
        private readonly VisualElement _root;
        private readonly VisualElement _role;
        private readonly Image _face;
        private readonly VisualElement _seal;
        private readonly VisualElement _readout;
        private readonly Label _health;
        private readonly Label _spirit;
        private readonly Label _magic;
        private (int Hp, int MaxHp, int Sp, int MaxSp, int Magic, int MaxMagic) _vitals;
        private Vector3 _fill;
        private bool _reading;
        private readonly Label[] _effects;
        private readonly VisualElement _stick;
        private readonly VisualElement _thumb;
        private Rect _safe;
        private int _height;
        private int _seconds;
        private FieldEffects _active;
        private Vector2 _displacement;
        private bool _showRole;
        private bool _showMap;

        internal Notices Messages
        {
            get;
        }

        internal FieldHudButton Portrait
        {
            get;
        }

        internal FieldHudButton Compass
        {
            get; private set;
        }

        // Toolkit can dispatch a new Down before an older Up on the same slot.
        // Match each Up once, even when other fingers moved between the two presses.
        internal PointerFrame ReleaseContact(int id, out bool keepPress)
        {
            keepPress = false;
            var current = FieldTouchInteractionArea.Contact(id);
            int slot = id - PointerId.touchPointerIdBase;
            if ((uint)slot >= _releases.Length || current.Down <= 0)
                return current;

            ref var cursor = ref _releases[slot];
            var changes = current.Changes;
            for (int i = cursor.Frame == current.Frame ? cursor.Next : 0; i < current.Down; i++)
            {
                var change = changes[i];
                if (change.TouchSlot != slot || change.Key.Device != current.Key.Device)
                    continue;
                cursor = (current.Frame, i + 1);
                var earlier = FieldTouchInteractionArea.Gesture(change.Key);
                // A press held from the previous frame still owns its original capture.
                keepPress = earlier.Down >= 0 && current.Up < 0;
                return earlier;
            }
            return current;
        }

        internal bool HasHandoff(int id)
        {
            int slot = id - PointerId.touchPointerIdBase;
            return (uint)slot < _releases.Length && _releases[slot].Frame == Time.frameCount;
        }

        internal VisualElement Root => _root;

        internal float Unit => _panel.scale;

        internal Vector2 ScreenPoint(Vector2 point) => new(point.x * Unit, Screen.height - point.y * Unit);

        internal FieldHud(Transform parent)
        {
            _owner = new GameObject("Field HUD");
            _owner.transform.SetParent(parent, false);
            _panel = ScriptableObject.CreateInstance<PanelSettings>();
            _panel.themeStyleSheet = MenuScreen.Load<ThemeStyleSheet>("UI/Toolkit/MenuTheme");
            _panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            // Save imports can publish feedback while an opaque menu is still open.
            _panel.sortingOrder = 2;
            var document = _owner.AddComponent<UIDocument>();
            document.panelSettings = _panel;
            _root = document.rootVisualElement;
            _root.pickingMode = PickingMode.Ignore;
            _root.style.flexGrow = 1;
            _root.style.unityFontDefinition = FontDefinition.FromFont(MenuScreen.Load<Font>("Fonts/LXGWWenKai-Regular"));
            BuildMap();
            Messages = new Notices(_root);
            _role = Box(_root, new Rect(0, 0, 110, 110));
            _readout = Box(_role, new Rect(-211, 9, 245, 92));
            _readout.generateVisualContent += Wash;
            _readout.style.display = DisplayStyle.None;
            _health = Caption(_readout, "", new Rect(10, 4, 188, 28), 20, TextAnchor.MiddleRight);
            _spirit = Caption(_readout, "", new Rect(10, 32, 188, 28), 20, TextAnchor.MiddleRight);
            _magic = Caption(_readout, "", new Rect(10, 60, 188, 28), 20, TextAnchor.MiddleRight);
            _health.style.color = (Color)new Color32(255, 167, 142, 255);
            _spirit.style.color = (Color)new Color32(143, 211, 255, 255);
            _magic.style.color = (Color)new Color32(219, 183, 255, 255);

            _seal = Box(_role, new Rect(0, 0, 110, 110));
            Portrait = new FieldHudButton(this, _seal);
            _seal.generateVisualContent += DrawSeal;
            var mask = Box(_seal, new Rect(15, 15, 80, 80));
            mask.style.overflow = Overflow.Hidden;
            mask.style.borderTopLeftRadius = mask.style.borderTopRightRadius =
                mask.style.borderBottomLeftRadius = mask.style.borderBottomRightRadius = 40;
            _face = Add(mask, new Image { scaleMode = ScaleMode.StretchToFill }, new Rect(0, 0, 80, 80));
            _effects = new Label[FieldControlView.FieldEffectDescriptors.Length];
            for (int i = 0; i < _effects.Length; i++)
            {
                var line = Caption(_role, "", new Rect(-76, 0, 173, 32), 19, TextAnchor.MiddleRight);
                line.style.paddingRight = 12;
                line.style.backgroundColor = Ink;
                line.style.borderRightWidth = 3;
                line.style.borderRightColor = FieldControlView.FieldEffectDescriptors[i].AccentColor;
                line.style.display = DisplayStyle.None;
                _effects[i] = line;
            }
            _role.style.display = DisplayStyle.None;
            _stick = Box(_root, new Rect(0, 0, 160, 160));
            _stick.generateVisualContent += DrawStick;
            _thumb = Box(_stick, new Rect(58, 58, 44, 44));
            _thumb.generateVisualContent += DrawThumb;
            HideStick();
            Layout(GameViewport.Bounds);
        }

        internal static Label Caption(VisualElement parent, string text, Rect rect, float size, TextAnchor align = TextAnchor.MiddleCenter)
        {
            var label = Add(parent, new GameLabel(text) { enableRichText = false }, rect);
            label.style.fontSize = size;
            label.style.color = (Color)new Color32(255, 248, 229, 255);
            label.style.unityTextAlign = align;
            label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
            label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
            return label;
        }

        private void DrawSeal(MeshGenerationContext c)
        {
            var p = c.painter2D;
            Vector2 center = c.visualElement.contentRect.center;
            Color accent = MenuArt.Accent(Palette);
            Circle(p, center, 51, Ink, Ink, 5);
            Circle(p, center, 51, Gold, Color.clear, 1.4f);
            Circle(p, center, 41, accent, new Color(1, 1, 1, .12f), 1.5f);

            // Clockwise from the lower jewel. Health occupies the longer arc.
            Gauge(60, 150, _fill.x, new Color32(255, 115, 106, 255) * HealthTint(_fill.x));
            Gauge(210, 105, _fill.z, new Color32(198, 118, 234, 255));
            Gauge(-45, 105, _fill.y, new Color32(104, 191, 248, 255));

            Jewel(60);
            Jewel(210);
            Jewel(-45);

            void Jewel(float degrees)
            {
                float angle = degrees * Mathf.Deg2Rad;
                Vector2 jewel = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 46;
                Circle(p, jewel, 5, Gold, Ink, 1.2f);
                Circle(p, jewel, 3, accent, accent);
                Circle(p, jewel + new Vector2(-1, -1), 1, Color.white, Color.white, .5f);
            }

            void Gauge(float start, float sweep, float ratio, Color color)
            {
                Arc(46, sweep, 7, new Color(1, 1, 1, .16f));
                if (ratio <= 0)
                    return;
                float span = sweep * ratio;
                Arc(46, span, 7, color);
                Arc(48, span, 1.6f, new Color(1, 1, 1, .5f));

                void Arc(float radius, float angle, float width, Color tint)
                {
                    p.BeginPath();
                    p.Arc(center, radius, start, start + angle);
                    p.lineWidth = width;
                    p.strokeColor = tint;
                    p.Stroke();
                }
            }
        }

        private static float Fraction(int value, int max) => max > 0 ? Mathf.Clamp01((float)value / max) : 0;

        internal static Color HealthTint(float fraction) =>
            Color.Lerp(Color.white, new Color(1, .16f, .26f), Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.45f, .1f, fraction)));

        internal void SetVitals((int Hp, int MaxHp, int Sp, int MaxSp, int Magic, int MaxMagic) vitals)
        {
            if (_vitals != vitals)
            {
                _vitals = vitals;
                if (_reading)
                    UpdateReadout();
            }
            var target = new Vector3(Fraction(vitals.Hp, vitals.MaxHp), Fraction(vitals.Sp, vitals.MaxSp), Fraction(vitals.Magic, vitals.MaxMagic));
            if (_fill == target)
                return;
            // Losses are immediate. Restored points sweep along the corresponding arc.
            _fill = _showRole ? Vector3.MoveTowards(Vector3.Min(_fill, target), target, 5 * Time.unscaledDeltaTime) : target;
            _seal.MarkDirtyRepaint();
        }

        private void UpdateReadout()
        {
            _health.text = $"精   {_vitals.Hp} / {_vitals.MaxHp}";
            bool traditional = Engine.Services.ServiceLocator.GetExisting<Settings.GameSettings>()?.Language == Constants.Language.TraditionalChinese;
            _spirit.text = $"{(traditional ? "氣" : "气")}   {_vitals.Sp} / {_vitals.MaxSp}";
            _magic.text = $"神   {_vitals.Magic} / {_vitals.MaxMagic}";
        }

        internal void SetEffects(FieldEffects active, float remaining, float duration)
        {
            int seconds = Mathf.CeilToInt(remaining);
            if (seconds <= 0)
                active = FieldEffects.None;
            if (active == _active && seconds == _seconds)
                return;
            _active = active;
            _seconds = seconds;
            int row = 0;
            for (int i = 0; i < _effects.Length; i++)
            {
                var descriptor = FieldControlView.FieldEffectDescriptors[i];
                var badge = _effects[i];
                bool show = (active & descriptor.Flag) != 0;
                badge.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (!show)
                    continue;
                badge.text = $"{descriptor.Label}   {seconds}s";
                badge.style.top = 116 + 36 * row++;
                badge.style.opacity = Mathf.Lerp(.76f, 1f, FieldControlView.ComputeFieldEffectAlpha(remaining, duration));
            }
        }

        internal void SetPortraitState(Texture portrait, Color tint, bool pressed, bool hovered)
        {
            if (_face.image != portrait)
            {
                // The original 64px tiles have transparent padding above and to the right.
                _face.image = portrait;
                _face.uv = new Rect(0, 0, 51f / 64, 51f / 64);
            }
            bool reading = pressed || hovered;
            if (_reading != reading)
            {
                _reading = reading;
                if (reading)
                    UpdateReadout();
                _readout.style.display = reading ? DisplayStyle.Flex : DisplayStyle.None;
            }
            float scale = pressed ? .95f : hovered ? 1.06f : 1;
            if (_face.style.scale.value.value.x != scale)
                _face.style.scale = new Scale(new Vector3(scale, scale, 1));
            if (_face.tintColor != tint)
                _face.tintColor = tint;
        }

        internal void ShowRole(bool visible)
        {
            if (_showRole == visible)
                return;
            _showRole = visible;
            Portrait.Enable(visible);
            _role.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            Messages.Layout(_safe, Unit, _showMap, _showRole);
        }

        internal void Layout(Rect safe)
        {
            if (_safe == safe && _height == Screen.height)
                return;
            _safe = safe;
            _height = Screen.height;
            _panel.scale = Mathf.Max(.01f, Mathf.Min(safe.height / 900f, safe.width / 744f));
            float top = (_height - safe.yMax) / Unit;
            _role.style.left = safe.xMax / Unit - 130;
            _role.style.top = top + 22;
            _map.style.left = safe.x / Unit + 20;
            _map.style.top = top + 22;
            Messages.Layout(safe, Unit, _showMap, _showRole);
        }

        internal void MoveStick(Vector2 origin, Vector2 input)
        {
            _stick.style.display = DisplayStyle.Flex;
            _stick.style.left = origin.x / Unit - 80;
            _stick.style.top = (Screen.height - origin.y) / Unit - 80;
            _displacement = new Vector2(input.x, -input.y) * 54;
            _thumb.style.translate = new Translate(_displacement.x, _displacement.y);
            _stick.MarkDirtyRepaint();
        }

#if PAL3A
        internal Label ChestSpeech(string text)
        {
            var label = Caption(_root, text, new Rect(0, 0, 300, 0), 23);
            label.style.height = StyleKeyword.Auto;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.paddingTop = label.style.paddingBottom = 6;
            label.style.backgroundColor = Ink;
            label.style.color = Gold;
            label.style.display = DisplayStyle.None;
            label.SendToBack();
            return label;
        }

        internal void PlaceSpeech(Label label, Vector3 point, float alpha)
        {
            label.style.display = point.z > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            label.style.opacity = alpha;
            float x = Mathf.Clamp(point.x / Unit - 150, _safe.x / Unit, _safe.xMax / Unit - 300);
            float height = label.resolvedStyle.height;
            if (!(height > 0))
                height = 48;
            float y = Mathf.Clamp((Screen.height - point.y) / Unit,
                (Screen.height - _safe.yMax) / Unit, (Screen.height - _safe.yMin) / Unit - height);
            label.style.translate = new Translate(x, y);
        }
#endif

        internal void HideStick() => _stick.style.display = DisplayStyle.None;

        public void Dispose()
        {
            _owner.SetActive(false);
            Object.Destroy(_owner);
            Object.Destroy(_panel);
        }
    }
}
