// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using Input;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    internal sealed partial class FormationScreen : PartyPage
    {
        private enum ActionId
        {
            Confirm, Lead, Strategy
        }

        private static readonly int[] StrategyBits = { 5, 4, 0, 1, 2, 3 };
        private FormationMenu _lineup;
        private int _target = -1;
        private int _option = -1;
        private int _drag = -1;
        private int _control = -1;

        private int FirstControl => _lineup.CanLead && _lineup.Leader != Selected ? 0 : 1;

        private int Selected => _menu.Selected;
        private int Slot => _lineup.Positions[Selected];
        private bool Moving => _target >= 0;
        private bool Strategy => _option >= 0;
        private int Flags => _lineup.Strategy(Selected);

        protected override MenuSection Page => MenuSection.Formation;
        protected override bool BlockTabs => Moving || Strategy;

        internal static FormationScreen Create(Transform owner, InputManager input, InputPromptStyle prompts,
            Func<bool> canUse, PartyMenu menu, FormationMenu lineup) =>
            Open<FormationScreen>(owner, "Party", input, prompts, canUse, screen =>
            {
                screen.Initialize(menu);
                screen._lineup = lineup;
            });

        protected override bool AcceptsPointer(VisualElement element) =>
            element.enabledInHierarchy && element.userData != null &&
            (_flight < 0 || element.parent != _wheel) &&
            (!BlockTabs || element.userData is MenuCommand.Back or ActionId.Confirm or int);

        protected override void Back()
        {
            if (_control >= 0)
            {
                _control = -1;
                Refresh();
                return;
            }
            if (!BlockTabs)
            {
                _menu.Back();
                return;
            }
            ResetNavigation();
            _option = _target = -1;
            Refresh();
        }

        protected override void StepSection(int step)
        {
            var candidates = _lineup.Candidates;
            if (candidates.Length == 0)
            {
                SelectMember((Selected + step + _menu.Members.Length) % _menu.Members.Length);
                return;
            }
            int current = Array.IndexOf(candidates, _lineup.Protected) + 1;
            int next = (current + step + candidates.Length + 1) % (candidates.Length + 1);
            Protect(next == 0 ? -1 : candidates[next - 1]);
        }

        protected override bool ReadPartyShortcut()
        {
            if (Keyboard.current is { enabled: true } keys)
            {
                if (keys.fKey.wasPressedThisFrame)
                    return ShortcutAction(keys, ActionId.Lead);
                if (keys.rKey.wasPressedThisFrame)
                    return ShortcutAction(keys, ActionId.Strategy);
            }
            if (Gamepad.current is { enabled: true } pad)
            {
                if (pad.buttonNorth.wasPressedThisFrame)
                    return ShortcutAction(pad, ActionId.Lead);
                if (pad.buttonWest.wasPressedThisFrame)
                    return ShortcutAction(pad, ActionId.Strategy);
            }
            return false;
        }

        private void SelectMember(int index)
        {
            if (index < 0 || index == Selected)
                return;
            _menu.Select(index);
            FocusSlot();
            ShowProfile();
            DrawControls();
        }

        private void Aim(int slot)
        {
            if (slot == _target)
                return;
            _target = slot;
            FocusSlot();
            DrawControls();
            Footer();
        }

        private void MoveTo(int slot)
        {
            if (_lineup.TryMove(Selected, slot))
                ShowProfile(false);
            Arrange();
            ResetNavigation();
            _target = -1;
            Refresh();
        }

        private void Protect(int member)
        {
            _lineup.Protect(member);
            _lineup.Protected = member;
            DrawControls();
        }

        private void Activate(object hit)
        {
            if (hit is int slot)
            {
                if (Strategy)
                {
                    Toggle(slot);
                    return;
                }
                int member = _lineup.At(slot);
                if (Moving || member < 0)
                    MoveTo(slot);
                else if (Selected == member)
                    BeginMove();
                else
                    SelectMember(member);
                return;
            }

            switch (hit)
            {
                case ActionId.Lead:
                    if (_lineup.Leader != Selected && _lineup.CanLead && _lineup.Lead(Selected))
                    {
                        _lineup.Leader = Selected;
                        Destroy(TakeBackdrop());
                        RequestBackdropRefresh(immediate: true);
                        UpdateFlags();
                        ShowProfile(false);
                        DrawControls();
                    }
                    break;
                case ActionId.Strategy:
                    ResetNavigation();
                    _option = 0;
                    Refresh();
                    break;
                case PartyMember candidate:
                    int member = Array.IndexOf(_menu.Members, candidate);
                    Protect(_lineup.Protected == member ? -1 : member);
                    break;
                case null:
                case ActionId.Confirm:
                    if (Strategy)
                        Toggle(_option);
                    else if (!Moving)
                        BeginMove();
                    else if (_target != Slot)
                        MoveTo(_target);
                    break;
            }
        }

        private void BeginMove()
        {
            ResetNavigation();
            _target = Slot;
            Refresh();
        }

        private void Toggle(int option)
        {
            if (option != 0 && (Flags & 32) == 0)
                return;
            _lineup.Toggle(Selected, StrategyBits[option]);
            UiSound.Play((Flags & (1 << StrategyBits[option])) != 0 ? UiCue.On : UiCue.Off);
            int previous = _option;
            _option = (Flags & 32) == 0 ? 0 : option;
            DrawControls(animate: previous != _option);
        }

        protected override void HandleCommand(MenuCommand command, object hit)
        {
            if (UsingJoystick && _control >= 0)
            {
                if (command == MenuCommand.Confirm)
                {
                    int action = _control;
                    _control = -1;
                    Activate(action switch
                    {
                        0 => ActionId.Lead,
                        1 => ActionId.Strategy,
                        _ => _menu.Members[_lineup.Candidates[action - 2]]
                    });
                    Footer();
                }
                else
                {
                    int nextControl = command == MenuCommand.Left ? -1 :
                        Mathf.Clamp(_control + (command == MenuCommand.Previous ? -1 : 1),
                            FirstControl, 1 + _lineup.Candidates.Length);
                    if (_control != nextControl)
                    {
                        _control = nextControl;
                        DrawControls();
                        Footer();
                    }
                }
                return;
            }
            if (command == MenuCommand.Confirm)
            {
                Activate(hit);
                return;
            }
            if (Strategy)
            {
                if (command is MenuCommand.Left or MenuCommand.Right)
                {
                    bool enabled = (Flags & (1 << StrategyBits[_option])) != 0;
                    if (enabled != (command == MenuCommand.Right))
                        Toggle(_option);
                }
                else if ((Flags & 32) != 0)
                {
                    _option = (_option + (command == MenuCommand.Next ? 1 : 5)) % 6;
                    DrawControls();
                }
                return;
            }

            if (UsingJoystick && !Moving)
            {
                if (command == MenuCommand.Right)
                {
                    _control = FirstControl;
                    ResetNavigation();
                    DrawControls();
                    Footer();
                }
                else if (command is MenuCommand.Previous or MenuCommand.Next)
                {
                    int count = _menu.Members.Length;
                    SelectMember((Selected + (command == MenuCommand.Next ? 1 : count - 1)) % count);
                }
                return;
            }

            var direction = command switch
            {
                MenuCommand.Previous => Vector2.down,
                MenuCommand.Next => Vector2.up,
                MenuCommand.Left => Vector2.left,
                _ => Vector2.right
            };
            int from = Moving ? _target : Slot;
            float best = float.PositiveInfinity;
            int next = from;
            for (int i = 0; i < _points.Length; i++)
            {
                if (!Moving && _lineup.At(i) < 0)
                    continue;
                Vector2 delta = _points[i] - _points[from];
                float along = Vector2.Dot(delta, direction);
                if (along < 1)
                    continue;
                float score = along + 1.7f * Mathf.Abs(Vector2.Dot(delta, Vector2.Perpendicular(direction)));
                if (score < best)
                {
                    best = score;
                    next = i;
                }
            }
            if (Moving)
                Aim(next);
            else
                SelectMember(_lineup.At(next));
        }

        protected override void OnPrompts(MenuPrompts prompts)
        {
            if (!UsingJoystick)
                _control = -1;
            base.OnPrompts(prompts);
        }

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (command == MenuCommand.Confirm && Strategy && target?.userData is int option && !IsValueTarget(target))
            {
                if (_option != option)
                {
                    _option = option;
                    DrawControls();
                }
            }
            else if (command == MenuCommand.Point && Moving && target.userData is int slot)
                Aim(slot);
            else
                base.OnCommand(command, target);
        }

        protected override bool CanDrag(VisualElement target) =>
            !BlockTabs && target?.userData is int slot && _lineup.At(slot) >= 0;

        private int SlotAt(Vector2 position)
        {
            for (int i = 0; i < _hits.Length; i++)
                if (_hits[i].worldBound.Contains(position))
                    return i;
            return -1;
        }

        protected override void OnDrag(VisualElement target, Vector2 origin, Vector2 position)
        {
            if (_drag < 0)
            {
                _drag = _lineup.At((int)target.userData);
                SelectMember(_drag);
                BeginMove();
                _tokens[_drag].BringToFront();
                _tokens[_drag].AddToClassList("dragging");
            }
            int slot = SlotAt(position);
            Aim(slot < 0 ? Slot : slot);
            Vector2 delta = _wheel.WorldToLocal(position) - _wheel.WorldToLocal(origin);
            _tokens[_drag].style.translate = Offset(_points[Slot] + delta);
        }

        protected override void EndDrag(Vector2? drop)
        {
            _tokens[_drag].RemoveFromClassList("dragging");
            _drag = -1;
            int slot = drop.HasValue ? SlotAt(drop.Value) : -1;
            MoveTo(slot < 0 ? Slot : slot);
        }

        private void Refresh()
        {
            FocusSlot();
            Navigation();
        }
    }
}
