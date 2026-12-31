// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using System.Collections.Generic;
    using Input;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    internal sealed partial class SpellScreen : PartyPage
    {
        private enum ActionId
        {
            Cast, Field, Filter, Craft, Earlier, Later
        }

        private const int PageSize = 5;
        private SpellMenu _spells;
        private List<Spell> _book;
        private readonly List<Spell> _rows = new();
        private SpellGroup _group;
        private bool _field;
        private int _index;
        private int _target = -1;
        private string _growth;

        private Spell Selected => _rows.Count == 0 ? null : _rows[_index];
        private int Start => _index / PageSize * PageSize;
        protected override MenuSection Page => MenuSection.Skills;
        protected override bool BlockTabs => _target >= 0 || _growth != null;

        internal static SpellScreen Create(Transform owner, InputManager input, InputPromptStyle prompts,
            Func<bool> canUse, PartyMenu menu, SpellMenu spells, int? selected, SpellGroup group, bool field) =>
            Open<SpellScreen>(owner, "Party", input, prompts, canUse, screen =>
            {
                screen.Initialize(menu);
                screen._spells = spells;
                screen._group = group;
                screen._field = field;
                screen.Read(selected);
                screen.EnableListInput(screen.Scroll);
            });

        private bool Available(SpellGroup group) => group == SpellGroup.All || _book.Exists(s => s.Group == group);

        private void Read(int? keep)
        {
            _book = _spells.Read();
            if (!Available(_group))
                _group = SpellGroup.All;
            if (_field && !_book.Exists(s => s.Field))
                _field = false;
            Filter(keep);
        }

        private void Filter(int? keep)
        {
            _rows.Clear();
            foreach (var spell in _book)
                if (_field ? spell.Field : _group == SpellGroup.All || spell.Group == _group)
                    _rows.Add(spell);
            _index = Math.Max(0, _rows.FindIndex(s => s.Id == keep));
        }

        private void SwitchGroup(SpellGroup group)
        {
            if (!_field && _group == group)
                return;
            _group = group;
            _field = false;
            RefreshFilter();
        }

        private void RefreshFilter()
        {
            Filter(Selected?.Id);
            DrawList();
            DrawDetails();
            DrawGroups();
            Footer();
        }

        protected override void Back()
        {
            if (_growth != null)
            {
                _growth = null;
                DismissNotice();
                ResetNavigation();
                Navigation();
            }
            else if (_target >= 0)
                Aim(-1);
            else if (_field)
                SwitchGroup(_group);
            else
                _menu.Back();
        }

        protected override bool AcceptsPointer(VisualElement element) =>
            element.enabledInHierarchy && element.userData != null &&
            (!BlockTabs || element.userData is MenuCommand.Back or ActionId.Cast || _target >= 0 && element.userData is int);

        protected override void HandleCommand(MenuCommand command, object hit)
        {
            if (_growth != null)
            {
                if (command == MenuCommand.Confirm)
                    Back();
                return;
            }
            if (command == MenuCommand.Confirm)
            {
                switch (hit)
                {
                    case PartyMember member:
                        SwitchActor(Array.IndexOf(_menu.Members, member));
                        break;
                    case SpellGroup group:
                        SwitchGroup(group);
                        break;
                    case Spell spell:
                        Select(_rows.IndexOf(spell));
                        break;
                    case int index:
                        if (_target == index)
                            Activate();
                        else
                            Aim(index);
                        break;
                    case ActionId.Earlier:
                    case ActionId.Later:
                        Turn(hit is ActionId.Later ? 1 : -1);
                        break;
                    case ActionId.Filter:
                        if (_field)
                            SwitchGroup(SpellGroup.All);
                        else
                            StepSection(1);
                        break;
                    case ActionId.Field:
                        if (!_book.Exists(s => s.Field))
                        {
                            Notify(T("尚无场外招式", "尚無場外招式"));
                            return;
                        }
                        _field = !_field;
                        RefreshFilter();
                        break;
                    case ActionId.Craft:
                        _spells.Craft?.Invoke(Selected?.Id, _group, _field);
                        break;
                    case ActionId.Cast:
                    case null:
                        Activate();
                        break;
                }
                return;
            }

            int step = command is MenuCommand.Next or MenuCommand.Right ? 1 : -1;
            if (BlockTabs)
            {
                int n = _target;
                do
                {
                    n = (n + step + _menu.Members.Length) % _menu.Members.Length;
                } while (!Selected.Targets[n].Eligible);
                if (n != _target)
                    Aim(n);
            }
            else if (command is MenuCommand.Left or MenuCommand.Right)
                SwitchActor(_menu.Selected + step);
            else if (_rows.Count > 0)
                Select((_index + step + _rows.Count) % _rows.Count);
        }

        protected override void StepSection(int step)
        {
            var group = _field ? SpellGroup.All : _group;
            int count = (int)SpellGroup.Technique + 1;
            do
            {
                group = (SpellGroup)(((int)group + step + count) % count);
            } while (!Available(group));
            if (UsingJoystick && group == SpellGroup.All && _book.Exists(s => s.Field))
            {
                _field = true;
                RefreshFilter();
            }
            else
                SwitchGroup(group);
        }

        private bool NeedsRecipient => _target >= 0 && !Selected.Targets[_target].Eligible;

        private void Activate()
        {
            var spell = Selected;
            if (spell == null)
                return;
            if (!spell.Usable)
            {
                Notify(spell.Status);
                return;
            }
            if (spell.Single && !BlockTabs)
            {
                float lowestHp = float.MaxValue;
                int mostMp = 0;
                int best = -1;
                for (int n = 0; n < _menu.Members.Length; n++)
                {
                    var member = _menu.Members[n];
                    float hp = (float)member.Current[0] / Math.Max(1, member.Maximum[0]);
                    var target = spell.Targets[n];
                    if (target.Eligible && (hp < lowestHp || hp == lowestHp && target.Mp > mostMp))
                    {
                        lowestHp = hp;
                        mostMp = target.Mp;
                        best = n;
                    }
                }
                Aim(best);
                return;
            }

            if (NeedsRecipient)
            {
                Notify(T("请选择其他队员", "請選擇其他隊員"));
                return;
            }

            var result = _spells.Cast(spell, spell.Single ? _target : null);
            ResetNavigation();
            _growth = result.Growth ? result.Notice : null;
            Read(spell.Id);
            // Never redirect a repeated confirm to a different recipient.
            if (!result.Success || result.Growth || Selected is not { Single: true, Usable: true } next || next.Id != spell.Id)
                _target = -1;
            Refresh();
            if (result.Success)
                _pulseAt = Time.unscaledTime;
            if (!result.Growth)
                Notify(result.Notice);
        }

        private void SwitchActor(int index)
        {
            int count = _menu.Members.Length;
            index = (index + count) % count;
            if (index == _menu.Selected)
                return;
            _menu.Select(index);
            Read(Selected?.Id);
            Refresh();
            Enter(_profile, 0);
        }

        private void Turn(int step)
        {
            int next = Start + step * PageSize;
            if (next >= 0 && next < _rows.Count)
                Select(Math.Min(next + _index % PageSize, _rows.Count - 1));
        }

        private void Scroll(WheelEvent e)
        {
            if (ReadWheel(e, _list, .13f))
                HandleCommand(e.delta.y > 0 ? MenuCommand.Next : MenuCommand.Previous, null);
        }

        protected override void Swipe(Vector2 start, Vector2 delta)
        {
            if (!_list.worldBound.Contains(start))
                return;
            ResetInput();
            if (Mathf.Abs(delta.y) > Mathf.Abs(delta.x))
                Turn(delta.y < 0 ? 1 : -1);
            else
                StepSection(delta.x < 0 ? 1 : -1);
        }

        protected override object StickAction(bool up) => !up ? ActionId.Filter : _spells.Craft != null ? ActionId.Craft : null;

        protected override bool ReadPartyShortcut()
        {
            if (Keyboard.current is { enabled: true } keys)
            {
                if (keys.pageUpKey.wasPressedThisFrame || keys.pageDownKey.wasPressedThisFrame)
                    return ShortcutAction(keys, keys.pageUpKey.wasPressedThisFrame ? ActionId.Earlier : ActionId.Later);
                if (keys.fKey.wasPressedThisFrame)
                    return ShortcutAction(keys, ActionId.Field);
                if (keys.cKey.wasPressedThisFrame && _spells.Craft != null)
                    return ShortcutAction(keys, ActionId.Craft);
            }
            if (Gamepad.current is { enabled: true } pad)
            {
                if (pad.buttonNorth.wasPressedThisFrame)
                    return ShortcutAction(pad, ActionId.Field);
                if (pad.buttonWest.wasPressedThisFrame && _spells.Craft != null)
                    return ShortcutAction(pad, ActionId.Craft);
            }
            return false;
        }
    }
}
