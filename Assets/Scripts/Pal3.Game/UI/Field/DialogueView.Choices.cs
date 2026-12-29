// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Field
{
    using System.Collections.Generic;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;
    using static Toolkit.MenuPage;
    using static Toolkit.MenuScreen;
    using static FieldHud;

    internal sealed partial class DialogueView
    {
        private sealed class Choice
        {
            internal Rect Bounds;
            internal VisualElement Band;
            internal Label Body;
            internal Label Number;
            internal Label Arrow;
            internal bool Focused;
            internal float Light;
        }

        private readonly List<Choice> _buttons = new();
        private int _focus = -1;
        private int _press = -1;
        private const float DragDistance = 8f;
        private int _pressedChoice;
        private (int Device, int Touch) _contact;
        private int _serial;
        private Vector2 _pressStart;
        private float _startScroll;
        private float _offset;
        private float _height;
        private float _content;
        private Rect _choiceBounds;
        private int _revealedFrame = -1;

        internal int ChoiceCount => _buttons.Count;

        internal void CancelPress()
        {
            int id = _press;
            _press = -1;
            if (id >= 0 && _rows.HasPointerCapture(id))
                _rows.ReleasePointer(id);
        }

        private int ChoiceAt(Vector2 point)
        {
            if (_rows.worldBound.Contains(point))
            {
                // The row transforms are not updated until PresentChoices, after wheel input.
                Vector2 content = _rows.WorldToLocal(point) + Vector2.up * _offset;
                for (int i = 0; i < _buttons.Count; i++)
                {
                    if (_buttons[i].Bounds.Contains(content))
                        return i;
                }
            }
            return -1;
        }

        private void BindChoiceInput(System.Action<int> commit)
        {
            _rows.RegisterCallback<WheelEvent>(e =>
            {
                float before = _offset;
                ScrollTo(_offset + e.delta.y * 32);
                if (_offset != before)
                    CancelPress();
                _focus = ChoiceAt(e.mousePosition);
            });
            _rows.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || _press >= 0)
                    return;
                _pressedChoice = _focus = ChoiceAt(e.position);
                var contact = FieldTouchInteractionArea.Contact(e.pointerId);
                _contact = contact.Key;
                _serial = contact.Serial;
                _press = e.pointerId;
                _pressStart = e.position;
                _startScroll = _offset;
                _rows.CapturePointer(_press);
            });
            _rows.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (_press < 0 && e.pointerType == UnityEngine.UIElements.PointerType.mouse)
                    _focus = ChoiceAt(e.position);
                if (e.pointerId == _press)
                {
                    Vector2 delta = _pressStart - (Vector2)e.position;
                    if (delta.sqrMagnitude > DragDistance * DragDistance || _focus < 0)
                    {
                        _focus = -1;
                        ScrollTo(_startScroll + delta.y);
                    }
                }
            });
            _rows.RegisterCallback<PointerUpEvent>(e =>
            {
                if (_press != e.pointerId)
                    return;
                CancelPress();
                if (_focus >= 0 && _focus == _pressedChoice && !Interrupted(true) && ChoiceAt(e.position) == _focus &&
                    (_pressStart - (Vector2)e.position).sqrMagnitude <= DragDistance * DragDistance)
                    commit(_focus);
            });
            _rows.RegisterCallback<PointerCancelEvent>(e => { if (e.pointerId == _press) CancelPress(); });
            _rows.RegisterCallback<PointerCaptureOutEvent>(e => { if (e.pointerId == _press) _press = -1; });
        }

        // The EventSystem can coalesce movement or forward a cancelled touch as PointerUp.
        private bool Interrupted(bool releasing)
        {
            var contact = FieldTouchInteractionArea.Gesture(_contact);
            float threshold = DragDistance * Unit;
            return contact.Canceled || contact.Serial != _serial || contact.MaxDistanceSquared > threshold * threshold ||
                releasing && _serial != 0 && !contact.Released;
        }

        internal int Navigate(int step)
        {
            CancelPress();
            if (_focus < 0)
            {
                _focus = 0;
                _revealedFrame = Time.frameCount;
            }
            _focus = (_focus + step + ChoiceCount) % ChoiceCount;
            Rect row = _buttons[_focus].Bounds;
            if (row.height == 0)
                return -1;
            if (row.y >= _offset + _height || row.yMax <= _offset)
                _revealedFrame = Time.frameCount;
            _offset = Mathf.Clamp(_offset, Mathf.Min(row.y, row.yMax - _height), row.y);
            return _revealedFrame == Time.frameCount ? -1 : _focus;
        }

        private float _opened;
        private readonly VisualElement _metrics;
        private readonly Label _choiceMeasure;
        private readonly Label _bubbleMeasure;

        private static Label ChoiceLabel(VisualElement parent, string text)
        {
            var label = Caption(parent, text, default, 27, TextAnchor.MiddleLeft);
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.color = DialogueSkin.TextColor;
            label.enableRichText = true;
            return label;
        }

        internal void ClearChoices()
        {
            CancelPress();
            _focus = -1;
            _choiceBounds = default;
            _offset = 0;
            _rows.Clear();
            _buttons.Clear();
            _choices.style.display = DisplayStyle.None;
        }

        internal void BindChoice(string text)
        {
            if (_buttons.Count == 0)
                _opened = Time.unscaledTime;
            var band = Box(_rows, default);
            var row = new Choice
            {

                Band = band,
                Number = Caption(band, (_buttons.Count + 1).ToString("00"), default, 20),
                Body = ChoiceLabel(band, text),
                Arrow = Caption(band, "›", default, 34)
            };
            row.Number.style.color = (Color)MenuArt.Accent(Palette);
            row.Arrow.style.color = Gold;
            _buttons.Add(row);
            band.generateVisualContent += c =>
            {
                Rect r = c.visualElement.contentRect;
                Color wash = Color.Lerp(Ink, new Color(.47f, .32f, .22f, .96f), row.Light * .75f);
                MenuArt.Gradient(c, r, wash, Ink);
                Color edge = Color.Lerp(new Color(1, .85f, .55f, .42f), Gold, row.Light);
                var p = c.painter2D;
                p.strokeColor = edge;
                p.lineWidth = 1 + row.Light;
                p.BeginPath();
                p.MoveTo(new Vector2(1, 1));
                p.LineTo(new Vector2(r.width - 1, 1));
                p.LineTo(new Vector2(r.width - 1, r.height - 1));
                p.LineTo(new Vector2(1, r.height - 1));
                p.ClosePath();
                p.Stroke();
                if (row.Light > 0)
                {
                    float radius = 6 * row.Light;
                    float y = r.center.y;
                    p.fillColor = Gold;
                    p.BeginPath();
                    p.MoveTo(new Vector2(1, y - radius));
                    p.LineTo(new Vector2(1 + radius, y));
                    p.LineTo(new Vector2(1, y + radius));
                    p.ClosePath();
                    p.Fill();
                }
            };
        }

        internal float MeasureRow(int index, float width)
        {
            var size = _choiceMeasure.MeasureTextSize(_buttons[index].Body.text, width - 116, VisualElement.MeasureMode.AtMost, 0, VisualElement.MeasureMode.Undefined);
            return Mathf.Max(78, Mathf.Ceil(size.y) + 30);
        }

        private void ScrollTo(float y) => _offset = Mathf.Clamp(y, 0, Mathf.Max(0, _content - _height));

        internal void PresentChoices()
        {
            if (_press >= 0 && _focus >= 0 && Interrupted(false))
                _focus = -1;
            _choices.style.display = DisplayStyle.Flex;
            Rect safe = SafeBounds;
            safe.height -= Mathf.Min(safe.height * .78f, ChoiceClearance);
            if (_choiceBounds != safe)
            {
                _choiceBounds = safe;
                float width = Mathf.Min(ChoiceCount > 5 ? 640 : 482, safe.width - 64);
                _content = 0;
                for (int i = 0; i < ChoiceCount; i++)
                {
                    float h = MeasureRow(i, width);
                    if (i > 0)
                        _content += 10;
                    _buttons[i].Bounds = new Rect(0, _content, width, h);
                    _content += h;
                }
                _height = Mathf.Min(_content, Mathf.Max(1, safe.height - 54));
                Place(_choices, safe.center.x - width / 2, safe.center.y - _height / 2, width, _height);
                Place(_rows, 0, 0, width, _height);
                _scroll.style.display = _content > _height ? DisplayStyle.Flex : DisplayStyle.None;
                ScrollTo(_offset);
                if (_focus >= 0)
                    Navigate(0);
            }
            if (_content > _height)
            {
                float bar = Mathf.Max(24, _height * _height / _content);
                PlaceMoving(_scroll, _buttons[0].Bounds.width + 7, _offset / (_content - _height) * (_height - bar), 3, bar);
            }
            float age = Time.unscaledTime - _opened;
            for (int i = 0; i < _buttons.Count; i++)
            {
                Choice row = _buttons[i];
                Rect r = row.Bounds;
                row.Focused = _focus == i;
                PlaceMoving(row.Band, 0, r.y - _offset, r.width, r.height);
                float light = Mathf.MoveTowards(row.Light, row.Focused ? 1 : 0, Time.unscaledDeltaTime * 9);
                if (row.Light != light)
                {
                    row.Light = light;
                    row.Band.MarkDirtyRepaint();
                    row.Body.style.color = Color.Lerp(DialogueSkin.TextColor, Gold, light);
                }
                Place(row.Number, 13, 0, 46, r.height);
                PlaceMoving(row.Body, 66 + 6 * light, 0, r.width - 116, r.height);
                Place(row.Arrow, r.width - 45, 0, 36, r.height);
                row.Arrow.style.opacity = light;
                row.Band.style.opacity = .5f + .5f * MenuMotion.EaseOut((age - .028f * Mathf.Min(i, 5)) / .16f);
            }
        }

        internal Label Bubble(string text) => BubbleLabel(_bubbles, text);

        private static Label BubbleLabel(VisualElement parent, string text)
        {
            var label = Caption(parent, text, default, 23);
            label.enableRichText = true;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.backgroundColor = Ink;
            label.style.borderBottomColor = Gold;
            label.style.borderBottomWidth = 1;
            label.style.paddingLeft = label.style.paddingRight = 12;
            return label;
        }

        internal Vector2 BubbleSize(Label label)
        {
            const float width = 316;
            Vector2 size = _bubbleMeasure.MeasureTextSize(label.text, width - 24, VisualElement.MeasureMode.AtMost, 0, VisualElement.MeasureMode.Undefined);
            return new Vector2(width, Mathf.Max(78, size.y + 22));
        }

    }
}
