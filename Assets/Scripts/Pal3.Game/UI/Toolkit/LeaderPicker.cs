// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using System;
    using Input;
    using Settings;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed class LeaderPicker : MenuPage
    {
        internal readonly struct Choice
        {
            internal readonly string Name;
            internal readonly Sprite Portrait;
            internal readonly Action Select;

            internal Choice(string name, Sprite portrait, Action select)
            {
                Name = name;
                Portrait = portrait;
                Select = select;
            }
        }

        private Choice[] _choices;
        private Action _cancel;
        private VisualElement[] _cards;
        private int _focus;
        private Rect _safe;
        private bool _rose;
        private PointerFrame _openingHold;

        internal static LeaderPicker Create(Transform parent, InputManager input, InputPromptStyle prompts,
            Func<bool> enabled, bool rose, Choice[] choices, Action cancel, PointerFrame hold) =>
            Open<LeaderPicker>(parent, "Library", input, prompts, enabled, s =>
            {
                s._choices = choices;
                if (hold.Serial != 0 && !hold.Released && !hold.Canceled)
                    s._openingHold = hold;
                s.IgnoreHeldNavigation();
                s._cancel = cancel;
                s._rose = rose;
                s._focus = Array.FindIndex(choices, c => c.Select != null);
                s.InitPage(rose);
                s.Root.style.backgroundColor = Color.clear;
                s.Root.Q("veil").style.display = DisplayStyle.None;
                s.Root.Q("glints").style.display = DisplayStyle.None;
                s.Layout();
            });

        private void Layout()
        {
            _safe = SafeArea(GameViewport.Bounds, Screen.width, Screen.height);
            _page.Clear();
            float columns = _choices.Length;
            float u = _unit = Mathf.Min(_safe.width / (columns * 8 + 9), _safe.height / 26);
            float w = (columns * 8 + 3) * u;
            var scrim = HitBox(_page, new Rect(0, 0, Screen.width, Screen.height), -1, style: null);
            scrim.style.backgroundColor = new Color(.01f, .02f, .06f, .55f);
            var panel = HitBox(_page, new Rect(_safe.center.x - w / 2, _safe.center.y - 9 * u, w, 18 * u), "panel", style: null);
            panel.name = "Leader picker";
            panel.style.backgroundColor = _rose ? new Color(.17f, .07f, .13f, .96f) : new Color(.04f, .105f, .17f, .96f);
            panel.generateVisualContent += DrawCorners;
            Text(panel, "切换领队", new Rect(0, .55f * u, w, 3 * u), 1.35f, "gold", TextAnchor.MiddleCenter);
            _cards = new VisualElement[_choices.Length + 1];
            for (int i = 0; i < _choices.Length; i++)
            {
                var choice = _choices[i];
                bool active = choice.Select == null;
                var card = HitBox(panel, new Rect((1.9f + i * 8) * u, 4 * u, 7.2f * u, 9 * u), i);
                card.name = choice.Name;
                card.AddToClassList("tool");
                _cards[i] = card;
                Add(card, new Image { sprite = choice.Portrait, scaleMode = ScaleMode.ScaleToFit }, new Rect(1.6f * u, .5f * u, 4 * u, 5.25f * u));
                Text(card, choice.Name, new Rect(0, 5.85f * u, 7.2f * u, 1.55f * u), 1.1f, null, TextAnchor.MiddleCenter);
                Text(card, active ? "当前领队" : "切换", new Rect(0, 7.36f * u, 7.2f * u, 1.25f * u), .78f, active ? "gold" : "muted", TextAnchor.MiddleCenter);
            }
            var back = HitBox(panel, new Rect(w / 2 - 4 * u, 14.25f * u, 8 * u, 2.5f * u), _choices.Length);
            _cards[^1] = back;
            back.AddToClassList("tool");
            Text(back, "取消", new Rect(0, 0, 8 * u, 2.5f * u), 1, null, TextAnchor.MiddleCenter);
            Highlight();
        }

        private void Highlight()
        {
            for (int i = 0; i < _cards.Length; i++)
                Feedback.Select(_cards[i], i == _focus, "selected");
        }

        protected override bool HorizontalNavigation => true;

        protected override bool AcceptsPointer(VisualElement target) => target.userData is int i &&
            (i < 0 || i == _choices.Length || _choices[i].Select != null);

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            int i = target?.userData as int? ?? _focus;
            if (command == MenuCommand.Back || command == MenuCommand.Confirm && (i < 0 || i == _choices.Length))
            {
                UiSound.Play(UiCue.Back);
                _cancel();
            }
            else if (command == MenuCommand.Confirm)
                _choices[i].Select?.Invoke();
            else if (i >= 0)
            {
                if (command == MenuCommand.Point)
                    _focus = i;
                else
                {
                    // A fresh direction takes ownership even if the opening
                    // pointer is released in this same input update.
                    _openingHold = default;
                    int step = command is MenuCommand.Previous or MenuCommand.Left ? -1 : 1;
                    do
                    {
                        _focus = (_focus + step + _cards.Length) % _cards.Length;
                    }
                    while (_focus < _choices.Length && _choices[_focus].Select == null);
                }
                Highlight();
            }
        }

        private void EndOpeningHold()
        {
            if (_openingHold.Serial == 0)
                return;

            _openingHold = default;
            ResetNavigation();
        }

        protected override void OnPress(VisualElement target) => EndOpeningHold();

        protected override void OnInputReset() => _openingHold = default;

        protected override void OnFrame()
        {
            if (_safe != SafeArea(GameViewport.Bounds, Screen.width, Screen.height))
            {
                EndOpeningHold();
                Layout();
            }

            // The field portrait released capture when the HUD was hidden. Follow only
            // that physical press across panels, never a new click or a reused finger.
            if (_openingHold.Serial == 0)
                return;

            var frame = FieldTouchInteractionArea.Gesture(_openingHold.Key);
            if (frame.Canceled || frame.Serial != _openingHold.Serial || !Interactive || PointerPressed)
            {
                EndOpeningHold();
                return;
            }

            if (frame.Released)
                EndOpeningHold();
            if (!PointerReady)
                return;

            var changes = frame.Changes;
            for (int i = frame.Released ? frame.Up : changes.Count - 1; i >= 0; i--)
            {
                var change = changes[i];
                if (change.Key != frame.Key || change.Serial != frame.Serial)
                    continue;

                UpdateHeldSelection(PanelPoint(change.Position), frame.Released);
                return;
            }
        }

        private void UpdateHeldSelection(Vector2 point, bool released)
        {
            for (int i = 0; i < _cards.Length; i++)
            {
                var card = _cards[i];
                if (!card.worldBound.Contains(point) || !AcceptsPointer(card))
                    continue;

                if (released)
                    OnCommand(MenuCommand.Confirm, card);
                else if (_focus != i)
                {
                    _focus = i;
                    Highlight();
                }
                return;
            }
        }

        protected override void OnPrompts(MenuPrompts prompts)
        {
        }
    }
}
