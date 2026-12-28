// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Field
{
    using System;
    using System.Collections.Generic;
    using GameSystems.Dialogue;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;
    using static Toolkit.MenuPage;
    using static Toolkit.MenuScreen;
    using static FieldHud;

    // One passive layer on the field document. Script ownership, timers, pointer capture and
    // selection navigation stay in DialogueManager, including concurrent lines and head bubbles.
    internal sealed partial class DialogueView : IDisposable
    {
        private readonly FieldHud _hud;
        private readonly VisualElement _root;
        private readonly VisualElement _page;
        private readonly VisualElement _shade;
        private readonly VisualElement _face;
        private Sprite _portrait;
        private readonly Label _name;
        private readonly Label _body;
        private readonly Label _next;
        private readonly VisualElement _rule;
        private readonly VisualElement _timer;
        private readonly VisualElement _remaining;
        private readonly Label _seconds;
        private readonly VisualElement _bubbles;
        private readonly VisualElement _choices;
        private readonly VisualElement _rows;
        private readonly VisualElement _scroll;
        private readonly DialogueSkin _skin;
        private string _text;
        private int _visible = -1;
        private int _bodyIndex;
        private bool _right;
        private bool _timed;
        private Rect _bounds;
        private Color _ink;
        private readonly GameSettings _settings;
        private readonly bool _traditional;
        private InputPromptStyle _preference;
        private InputDevice _device;
        private int _lastSecond = -1;

        internal DialogueView(FieldHud hud, DialogueSkin skin, GameSettings settings, System.Action<int> commit)
        {
            _settings = settings;
            _traditional = settings.Language == Constants.Language.TraditionalChinese;
            _hud = hud;
            _skin = skin;
            _root = Box(hud.Root, default);
            _root.SendToBack();
            _root.style.width = _root.style.height = Length.Percent(100);
            _bubbles = Box(_root, default);
            _page = Box(_root, default);
            _shade = Box(_page, default);
            _shade.generateVisualContent += DrawShade;
            _face = Box(_page, default);
            _face.generateVisualContent += DrawPortrait;
            _name = Caption(_page, "", default, 35, TextAnchor.MiddleLeft);
            _name.style.color = Gold;
            _name.enableRichText = true;
            _rule = Box(_page, default);
            _rule.generateVisualContent += c => MenuArt.Gradient(c, c.visualElement.contentRect, Gold, Color.clear);
            _body = Caption(_page, "", default, 32, TextAnchor.UpperLeft);
            _body.style.whiteSpace = WhiteSpace.Normal;
            _body.style.unityParagraphSpacing = 10;
            _body.enableRichText = true;
            _next = Caption(_page, _traditional ? "繼續  ◇" : "继续  ◇", default, 23, TextAnchor.MiddleRight);
            _next.style.color = Gold;
            _timer = Box(_page, default);
            Caption(_timer, _traditional ? "限時回應" : "限时回应", new Rect(0, 0, 106, 38), 22).style.color = Gold;
            _seconds = Caption(_timer, "", default, 23, TextAnchor.MiddleRight);
            var track = Box(_timer, new Rect(122, 17, 0, 4));
            track.style.right = 100;
            track.style.width = StyleKeyword.Auto;
            track.style.backgroundColor = new Color(1, 1, 1, .25f);
            _remaining = Box(track, default);
            _remaining.style.width = _remaining.style.height = Length.Percent(100);
            _remaining.style.transformOrigin = new TransformOrigin(0, 0);
            // Measure before the first row is attached, with the panel's resolved font.
            _metrics = Box(hud.Root, default);
            _metrics.style.visibility = Visibility.Hidden;
            _choiceMeasure = ChoiceLabel(_metrics, "");
            _bubbleMeasure = BubbleLabel(_metrics, "");
            _choices = Box(_root, default);
            _rows = Box(_choices, default);
            _rows.style.overflow = Overflow.Hidden;
            _rows.pickingMode = PickingMode.Position;
            BindChoiceInput(commit);
            _scroll = Box(_choices, default);
            _scroll.style.backgroundColor = Gold;
            _choices.style.display = DisplayStyle.None;
            ClearPage();
        }

        internal float Unit => _hud.Unit;

        internal float ChoiceClearance
        {
            get; private set;
        }

        internal void ClearPage()
        {
            _page.style.display = DisplayStyle.None;
            _timer.style.display = DisplayStyle.None;
            _portrait = null;
            _text = null;
            ChoiceClearance = 0;
            _timed = false;
            _body.text = _name.text = "";
            _bounds = default;
        }

        internal void SetPage(string text, Sprite portrait, bool right)
        {
            _page.style.display = DisplayStyle.Flex;
            _text = text;
            _visible = -1;
            _right = right;
            if (portrait != null && portrait.texture == null)
                portrait = null;
            _portrait = portrait;
            _face.MarkDirtyRepaint();
            _face.style.display = portrait != null ? DisplayStyle.Flex : DisplayStyle.None;
            _face.style.scale = new Scale(new Vector3(right ? 1 : -1, 1, 1));
            int end = DialogueTextProcessor.SpeakerEnd(text);
            _bodyIndex = end + 1;
            _name.text = end < 0 ? "" : "<size=16>◆</size>  " + text[..end].TrimEnd().TrimEnd('：', ':');
            _rule.style.display = end < 0 ? DisplayStyle.None : DisplayStyle.Flex;
            _body.text = "";
            _bounds = default;
        }

        private void DrawPortrait(MeshGenerationContext context)
        {
            Texture texture = _portrait != null ? _portrait.texture : null;
            if (texture == null)
                return;
            Rect r = _portrait.rect;
            MenuArt.DrawPortrait(context, texture, new Rect(r.x / texture.width, r.y / texture.height,
                r.width / texture.width, r.height / texture.height));
        }

        private void Layout(Rect safe, bool timed)
        {
            _bounds = safe;
            _timed = timed;
            _ink = Color.Lerp(Ink, _skin.ShadeColor, .36f);
            _shade.MarkDirtyRepaint();
            _name.style.color = Color.Lerp(Gold, _skin.NameColor, .36f);
            float width = Mathf.Min(1600, safe.width);
            float margin = Mathf.Lerp(36, 110, Mathf.InverseLerp(760, 1600, width));
            float left = safe.center.x - width / 2 + margin;
            float right = safe.center.x + width / 2 - margin;
            bool stacked = width < 980;
            float portraitWidth = 0;
            float portraitHeight = 0;
            if (_portrait != null)
            {
                Rect source = _portrait.rect;
                float size = Mathf.Min(width * (stacked ? .27f : .212f), 328);
                float scale = Mathf.Min(size / _portrait.texture.width, safe.height * .47f / source.height);
                portraitWidth = source.width * scale;
                portraitHeight = source.height * scale;
            }
            float reserve = portraitWidth > 0 && !stacked ? portraitWidth + 47 : 0;
            float x = left + (_right ? 0 : reserve);
            float w = right - left - reserve;
            float bottom = safe.yMax - 72;
            string body = _text[_bodyIndex..];
            float height = Mathf.Max(84,
                Mathf.Ceil(_body.MeasureTextSize(body, w, VisualElement.MeasureMode.AtMost, 0, VisualElement.MeasureMode.Undefined).y) + 8);
            float top = bottom - height;
            float nameTop = top - 72;
            float contentTop = _bodyIndex > 0 ? nameTop : top;
            ChoiceClearance = safe.yMax - contentTop + (stacked ? portraitHeight + 8 : 0);
            float band = contentTop - 120;
            Place(_shade, 0, band, Screen.width / Unit, Screen.height / Unit - band);
            Place(_body, x, top, w, height);
            Place(_name, x - 23, nameTop, w, 58);
            float length = _name.MeasureTextSize(_name.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
            Place(_rule, x + length, nameTop + 30, Mathf.Max(0, w - length), 1);
            float baseline = stacked ? (_bodyIndex > 0 ? nameTop : top) - 8 : safe.yMax;
            Place(_face, _right ? right - portraitWidth : left, baseline - portraitHeight, portraitWidth, portraitHeight);
            Place(_next, x + w - 280, safe.yMax - 57, 280, 42);
            _timer.style.display = timed ? DisplayStyle.Flex : DisplayStyle.None;
            Place(_timer, x, safe.yMax - 58, w, 38);
            Place(_seconds, w - 94, 0, 94, 38);
        }

        internal void Present(int count, float opacity, Vector2 shift,
            bool timed, float remaining, float duration, bool expired, bool ready, InputDevice device)
        {
            // A cropped sprite can outlive its source during scene changes.
            if (_portrait != null && _portrait.texture == null)
            {
                _portrait = null;
                _face.style.display = DisplayStyle.None;
                _bounds = default;
            }
            // Freeze the timer through the outgoing fade without extending the input window.
            timed |= _timed;
            Rect safe = SafeBounds;
            if (_bounds != safe || _timed != timed)
                Layout(safe, timed);
            if (_visible != count)
            {
                _visible = count;
                int end = count;
                if (count == 0 || end <= _bodyIndex)
                    _body.text = "";
                else if (end >= _text.Length)
                    _body.text = _text[_bodyIndex..];
                else
                    _body.text = _text[_bodyIndex..end];
            }
            _page.style.opacity = opacity;
            _page.style.translate = new Translate(shift.x / Unit, -shift.y / Unit + 20 * (1 - opacity));
            _face.style.translate = new Translate((_right ? 1 : -1) * 32 * (1 - opacity), 0);
            _next.style.display = ready && !timed ? DisplayStyle.Flex : DisplayStyle.None;
            if (_device != device || _preference != _settings.InputPrompts)
            {
                _device = device;
                _preference = _settings.InputPrompts;
                var prompts = new MenuPrompts(device, _preference);
                string key = prompts.Mode switch
                {
                    MenuDevice.Gamepad => prompts.Confirm + "   ",
                    MenuDevice.Keyboard => "空格   ",
                    _ => "",
                };
                _next.text = key + (_traditional ? "繼續  ◇" : "继续  ◇");
            }
            if (timed)
            {
                int second = expired ? 0 : Mathf.Max(1, Mathf.CeilToInt(remaining));
                if (_lastSecond != second)
                {
                    _lastSecond = second;
                    _seconds.text = expired ? (_traditional ? "已超時" : "已超时") : $"{second} 秒";
                }
                _seconds.style.color = _remaining.style.backgroundColor = second <= 1 ? (Color)new Color32(255, 144, 119, 255) : Gold;
                _remaining.style.scale = new Scale(new Vector3(Mathf.Clamp01(remaining / duration), 1, 1));
            }
            else if (ready)
                _next.style.opacity = .78f + .22f * Mathf.Cos(Time.unscaledTime * 4);
        }

        private Rect SafeBounds
        {
            get
            {
                Rect safe = GameViewport.Bounds;
                if (safe.width <= 0 || safe.height <= 0)
                    safe = new Rect(0, 0, Screen.width, Screen.height);
                return new Rect(safe.x / Unit, (Screen.height - safe.yMax) / Unit, safe.width / Unit, safe.height / Unit);
            }
        }

        private void DrawShade(MeshGenerationContext c)
        {
            Rect rect = c.visualElement.contentRect;
            float knee = Mathf.Min(154, rect.height);
            MenuArt.Gradient(c, new Rect(0, 0, rect.width, knee), Color.clear, _ink, true);
            MenuArt.Gradient(c, new Rect(0, knee, rect.width, rect.height - knee), _ink, new Color(.04f, .05f, .08f, .97f), true);
        }

        internal void Show(bool visible) => _root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        public void Dispose()
        {
            _metrics.RemoveFromHierarchy();
            _root.RemoveFromHierarchy();
        }
    }
}
