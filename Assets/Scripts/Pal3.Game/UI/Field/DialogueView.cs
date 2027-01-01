// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Field
{
    using System;
    using System.Collections.Generic;
    using GameSystems.Dialogue;
    using Rendering.ScreenEffects;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.Experimental.Rendering;
    using UnityEngine.InputSystem;
    using UnityEngine.Rendering;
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
        private readonly VisualElement _textBlock;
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
        private const float TextInset = .23f;
        private readonly DialogueSkin _skin;
        private string _text;
        private int _visible = -1;
        private int _bodyIndex;
        private bool _right;
        private bool _timed;
        private Rect _bounds;
        private Pal3ScreenEffects _effects;
        private RTHandle _backdrop;
        private Rect _region;
        private bool _wide;
        private float _textScale;
        private bool _showScene;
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
            _textBlock = Box(_page, default);
            _textBlock.style.transformOrigin = new TransformOrigin(0, 0);
            _name = Caption(_textBlock, "", default, 35, TextAnchor.MiddleLeft);
            _name.style.color = Gold;
            _name.enableRichText = true;
            _rule = Box(_page, default);
            _rule.generateVisualContent += c => MenuArt.Gradient(c, c.visualElement.contentRect, Gold, Color.clear);
            _body = Caption(_textBlock, "", default, 32, TextAnchor.UpperLeft);
            _body.style.whiteSpace = WhiteSpace.Normal;
            _body.style.unityParagraphSpacing = 10;
            _body.enableRichText = true;
            _next = Caption(_textBlock, _traditional ? "繼續  ◇" : "继续  ◇", default, 23, TextAnchor.MiddleRight);
            _next.style.color = Gold;
            _timer = Box(_textBlock, default);
            var shadow = new TextShadow { color = Color.black, offset = new Vector2(0, 1.4f), blurRadius = 3.5f };
            _name.style.textShadow = _body.style.textShadow = _next.style.textShadow = _timer.style.textShadow = shadow;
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

        // This includes the speaker line, if present. The 2:1 backdrop cap is independent.
        internal int LinesPerPage
        {
            get
            {
                Rect viewport = GameViewport.Bounds;
                return viewport.width * 9 >= viewport.height * 16 ? 4 : 3;
            }
        }

        internal int PageLineLimit(string text)
        {
            // Only merge an extra script line on wide screens if none of the lines wraps.
            int limit = LinesPerPage;
            if (limit == 3)
                return limit;
            int lines = 1;
            foreach (char c in text)
            {
                if (c != '\n' || ++lines < limit)
                    continue;
                Rect safe = SafeBounds;
                float width = Mathf.Min(safe.width, safe.height * 2) * (1 - 2 * TextInset);
                float longest = _body.MeasureTextSize(text, 0, VisualElement.MeasureMode.Undefined,
                    0, VisualElement.MeasureMode.Undefined).x;
                return longest > width ? 3 : limit;
            }
            return limit;
        }

        internal float ChoiceClearance
        {
            get; private set;
        }

        internal void ClearPage()
        {
            HideBackdrop();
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
            if (_wide)
            {
                DrawSoftPortrait(context, texture, r);
                return;
            }
            MenuArt.DrawPortrait(context, texture, new Rect(r.x / texture.width, r.y / texture.height,
                r.width / texture.width, r.height / texture.height));
        }

        private void Layout(Rect safe, bool timed)
        {
            _bounds = safe;
            _timed = timed;
            _shade.MarkDirtyRepaint();
            _name.style.color = Color.Lerp(Gold, _skin.NameColor, .36f);
            float width = Mathf.Min(safe.width, safe.height * 2f);
            float left = safe.center.x - width / 2;
            _wide = safe.width > width + 1;
            _face.MarkDirtyRepaint();
            if (_backdrop == null && Pal3.WorldCamera != null &&
                Pal3.WorldCamera.TryGetComponent(out _effects))
            {
                _backdrop = RTHandles.Alloc(32, 10, GraphicsFormat.R8G8B8A8_UNorm,
                    filterMode: FilterMode.Bilinear, wrapMode: TextureWrapMode.Clamp, name: "Pal3 Dialogue backdrop");
            }
            bool stacked = width < 980;
            // Keep the middle 54% for text regardless of the speaker or portrait crop.
            float inset = stacked ? 36 : width * TextInset;
            float size = stacked ? width * .27f : inset - 44;
            // Scale the text, spacing and prompts together, preserving the portrait and text column.
            _textScale = stacked ? 1 : Mathf.Lerp(.875f, 1, Mathf.InverseLerp(4f / 3f, 1.6f, safe.width / safe.height));
            float w = (width - 2 * inset) / _textScale;
            float portraitWidth = 0;
            float portraitHeight = 0;
            if (_portrait != null)
            {
                Rect source = _portrait.rect;
                float scale = Mathf.Min(size / _portrait.texture.width, safe.height * .47f / source.height);
                portraitWidth = source.width * scale;
                portraitHeight = source.height * scale;
            }
            string body = _text[_bodyIndex..];
            bool hasSpeaker = _bodyIndex > 0;
            const float lineHeight = 40;
            float measuredHeight = Mathf.Ceil(_body.MeasureTextSize(body, w, VisualElement.MeasureMode.AtMost,
                0, VisualElement.MeasureMode.Undefined).y) + 8;
            float height = Mathf.Max(lineHeight * (LinesPerPage - 1) + 8, measuredHeight);
            float bodyTop = hasSpeaker ? 72 : 0;
            float blockHeight = bodyTop + height + 72;
            float contentTop = safe.yMax - blockHeight * _textScale;
            ChoiceClearance = safe.yMax - contentTop + (stacked ? portraitHeight + 8 : 0);
            float band = contentTop - 120 * _textScale;
            float screenWidth = Screen.width / Unit;
            float screenHeight = Screen.height / Unit;
            float shadeLeft = _wide ? left : 0;
            float shadeWidth = _wide ? width : screenWidth;
            _region = new Rect(shadeLeft / screenWidth, 0, shadeWidth / screenWidth, (screenHeight - band) / screenHeight);
            Place(_shade, shadeLeft, band, shadeWidth, screenHeight - band);
            Place(_textBlock, left + inset, contentTop, w, blockHeight);
            _textBlock.style.scale = new Scale(new Vector2(_textScale, _textScale));
            // Lower only the narration within unused space, keeping the backdrop and prompt fixed.
            float offset = hasSpeaker ? 0 : Mathf.Min(lineHeight, height - measuredHeight);
            Place(_body, 0, bodyTop + offset, w, height - offset);
            Place(_name, -23, 0, w, 58);
            float length = _name.MeasureTextSize(_name.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
            // Keep the hairline out of the scaled text block so it covers at least one screen pixel.
            Place(_rule, left + inset + length * _textScale, contentTop + 30 * _textScale,
                Mathf.Max(0, w - length) * _textScale, Mathf.Max(1, 1 / Unit));
            float baseline = stacked ? contentTop - 8 : safe.yMax;
            Place(_face, _right ? left + width - portraitWidth : left, baseline - portraitHeight, portraitWidth, portraitHeight);
            Place(_next, w - 280, blockHeight - 57, 280, 42);
            _timer.style.display = timed ? DisplayStyle.Flex : DisplayStyle.None;
            Place(_timer, 0, blockHeight - 58, w, 38);
            Place(_seconds, w - 94, 0, 94, 38);
        }

        internal void Present(int count, float opacity, Vector2 offset,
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
            if (_effects != null)
            {
                bool showScene = _effects.Curtain.a < 1;
                if (_showScene != showScene)
                {
                    _showScene = showScene;
                    _shade.MarkDirtyRepaint();
                }
                var region = _region;
                region.position += offset;
                _effects.DialogueBackdrop = showScene ? (_backdrop, region) : default;
            }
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
            Vector2 shift = Vector2.Scale(offset, new Vector2(Screen.width, Screen.height));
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
            if (_backdrop == null)
            {
                Color ink = Color.Lerp(Ink, _skin.ShadeColor, .36f);
                float knee = Mathf.Min(154, rect.height);
                MenuArt.Gradient(c, new Rect(0, 0, rect.width, knee), Color.clear, ink, true);
                MenuArt.Gradient(c, new Rect(0, knee, rect.width, rect.height - knee), ink, new Color(.04f, .05f, .08f, .97f), true);
                return;
            }

            SceneWash.Draw(c, rect, _showScene ? _backdrop.rt : null, new Rect(0, 0, 1, 1),
                topFade: 185 * _textScale, sideFade: _wide ? .2f : 0);
        }

        private static float Fade(float start, float end, float x) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(start, end, x));

        // The left portrait is mirrored, so the exposed shoulder is always on the right in local space.
        private static void DrawSoftPortrait(MeshGenerationContext c, Texture texture, Rect source)
        {
            Rect rect = c.visualElement.contentRect;
            ReadOnlySpan<float> x = stackalloc float[] { 0, .8f, .85f, .9f, .95f, 1 };
            ReadOnlySpan<float> y = stackalloc float[] { 0, .59f, .7f, .8f, .84f, .88f, .92f, .96f, 1 };
            var mesh = c.Allocate(x.Length * y.Length, (x.Length - 1) * (y.Length - 1) * 6, texture);
            foreach (float v in y)
            {
                foreach (float u in x)
                {
                    float alpha = (1 - Fade(.84f, 1, v)) * (1 - Fade(.59f, .8f, v) * Fade(.8f, 1, u));
                    mesh.SetNextVertex(new Vertex
                    {
                        position = new Vector3(u * rect.width, v * rect.height, Vertex.nearZ),
                        uv = new Vector2((source.x + u * source.width) / texture.width, (source.yMax - v * source.height) / texture.height),
                        tint = new Color(1, 1, 1, alpha)
                    });
                }
            }
            SceneWash.ConnectGrid(mesh, x.Length - 1, y.Length - 1);
        }

        private void HideBackdrop()
        {
            if (_effects != null && _effects.DialogueBackdrop.Target == _backdrop)
                _effects.DialogueBackdrop = default;
        }

        internal void Show(bool visible)
        {
            _root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible)
                HideBackdrop();
        }

        public void Dispose()
        {
            HideBackdrop();
            _backdrop?.Release();
            _metrics.RemoveFromHierarchy();
            _root.RemoveFromHierarchy();
        }
    }
}
