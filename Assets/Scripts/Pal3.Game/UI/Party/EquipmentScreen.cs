// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using GameSystems.Team;
    using Input;
    using NativeMenus;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    internal sealed partial class EquipmentScreen : ItemPage
    {
        private const int PageSize = 6;

        private enum Focus
        {
            Slots, List, Remove
        }

        private enum ActionId
        {
            Equip, Inspect, Remove, Fill, Sort, Earlier, Later
        }

        private EquipmentMenu _equipment;
        private EquipmentOptions _options;
        private EquipmentSlot _slot;
        private int _index;
        private Focus _focus;

        protected override NativeMenuPage Page => NativeMenuPage.Equipment;
        private PartyMember Actor => _menu.Members[_menu.Selected];
        private GearItem Worn => _options.Worn[(int)_slot];
        private GearItem Candidate => _options.Candidates.Count > 0 ? _options.Candidates[_index] : null;
        private GearItem Shown => _focus == Focus.List ? Candidate : Worn;
        private int Columns => _portrait ? 2 : 1;
        private int Start => _index / PageSize * PageSize;
        private bool CanFill => _focus != Focus.Remove && Array.IndexOf(_options.Worn, null) >= 0;

        internal static EquipmentScreen Create(Transform owner, InputManager input, InputPromptStyle prompts,
            Func<bool> canUse, PartyMenu menu, EquipmentMenu equipment, EquipmentSlot slot, int? selected) =>
            Open<EquipmentScreen>(owner, "Party", input, prompts, canUse, screen =>
            {
                screen.Initialize(menu);
                screen._equipment = equipment;
                screen._slot = slot;
                screen.Read(Focus.List, selected);
                screen.EnableListInput(screen.Scroll);
            });

        private void Read(Focus focus, int? keep = null)
        {
            _options = _equipment.Read(_slot);
            // A newly worn item leaves the list. Keep its position, including on later pages.
            int index = keep.HasValue ? _options.Candidates.FindIndex(item => item.Id == keep) : 0;
            _index = index >= 0 ? index : Math.Min(_index, Math.Max(0, _options.Candidates.Count - 1));
            SetFocus(focus == Focus.List && Candidate == null ? Focus.Slots : focus);
        }

        private void SetFocus(Focus focus)
        {
            DismissNotice();
            if (_focus != focus)
                ResetNavigation();
            _focus = focus;
        }

        protected override void Back()
        {
            if (_focus == Focus.Remove || (_focus == Focus.List && !UsingPointer))
                Select(Focus.Slots);
            else
                _menu.Back();
        }

        protected override void HandleCommand(MenuCommand command, object hit)
        {
            if (command == MenuCommand.Confirm)
            {
                switch (hit)
                {
                    case PartyMember member:
                        SwitchActor(Array.IndexOf(_menu.Members, member));
                        break;
                    case EquipmentSlot slot:
                        SwitchSlot(slot, _options.Worn[(int)slot] == null ? Focus.List : Focus.Slots);
                        break;
                    case GearItem item:
                        if (DoubleClick && _focus == Focus.List && item == Candidate)
                            Activate();
                        else
                            Select(Focus.List, _options.Candidates.IndexOf(item));
                        break;
                    case ActionId.Earlier:
                    case ActionId.Later:
                        Turn(hit is ActionId.Earlier ? -1 : 1);
                        break;
                    case ActionId.Sort:
                        var selected = Candidate;
                        _options.SortNext();
                        _index = selected == null ? 0 : _options.Candidates.IndexOf(selected);
                        Refresh();
                        break;
                    case ActionId.Inspect:
                        Inspect();
                        break;
                    case ActionId.Remove:
                        if (_options.RemoveDelta != null)
                            Select(Focus.Remove);
                        break;
                    case ActionId.Fill:
                        if (CanFill)
                            Fill();
                        break;
                    case null:
                    case ActionId.Equip:
                        Activate();
                        break;
                }
                return;
            }

            if (command == MenuCommand.Left)
            {
                if (UsingJoystick && _focus == Focus.Slots)
                    StepSection(1);
                else if (_focus == Focus.List && _index % Columns > 0)
                    Select(Focus.List, _index - 1);
                else
                    Select(Focus.Slots);
            }
            else if (command == MenuCommand.Right)
            {
                if (UsingJoystick && _focus == Focus.Slots && _options.RemoveDelta != null)
                    Select(Focus.Remove);
                else if (_focus != Focus.List)
                    Select(Focus.List);
                else if (_index % Columns + 1 < Columns && _index + 1 < _options.Candidates.Count)
                    Select(Focus.List, _index + 1);
            }
            else if (command is MenuCommand.Next or MenuCommand.Previous)
            {
                int step = command == MenuCommand.Next ? 1 : -1;
                if (_focus == Focus.Slots)
                {
                    int count = _options.Worn.Length;
                    SwitchSlot((EquipmentSlot)(((int)_slot + step + count) % count), Focus.Slots);
                }
                else if (_focus == Focus.List)
                {
                    int count = _options.Candidates.Count;
                    int rows = (count + Columns - 1) / Columns;
                    int row = (_index / Columns + step + rows) % rows;
                    Select(Focus.List, Math.Min(row * Columns + _index % Columns, count - 1));
                }
            }
        }

        private void Activate()
        {
            if (_focus == Focus.Slots)
            {
                Select(Focus.List);
                return;
            }

            bool remove = _focus == Focus.Remove;
            var item = Shown;
            if (item.Unavailable)
            {
                Notify(Actor.Name + T("无法穿戴", "無法穿戴") + item.Name);
                return;
            }
            bool success = _equipment.Equip(_slot, remove ? 0 : item.Id);
            Read(Focus.Slots, Candidate?.Id);
            Refresh();
            Notify(success ? Actor.Name + "  ·  " + (remove ? "已卸下" : T("已装备", "已裝備")) + item.Name
                : T("未能更换装备", "未能更換裝備"));
        }

        private void Fill()
        {
            int count = _equipment.Fill();
            Read(Focus.Slots, Candidate?.Id);
            Refresh();
            Notify(count == 0 ? T("暂无适用装备", "暫無適用裝備") :
                T($"已填补 {count} 个空位", $"已填補 {count} 個空位"));
        }

        private void SwitchActor(int index)
        {
            int count = _menu.Members.Length;
            index = (index + count) % count;
            if (_menu.Selected == index)
                return;
            _menu.Select(index);
            Read(_focus == Focus.List ? Focus.List : Focus.Slots);
            DrawActor(_profile, _outfit.width, _outfit.height * .25f);
            Enter(_profile, 0);
            Refresh();
        }

        private void SwitchSlot(EquipmentSlot slot, Focus focus)
        {
            if (_slot == slot)
            {
                Select(focus);
                return;
            }
            _slot = slot;
            Read(focus);
            Refresh();
        }

        private void Select(Focus focus, int index = -1)
        {
            if (focus == Focus.List && Candidate == null)
                return;
            if (_focus == focus && (index < 0 || index == _index))
                return;
            int previous = Start;
            SetFocus(focus);
            if (index >= 0)
                _index = index;
            if (Start != previous)
                Refresh();
            else
            {
                Highlight();
                DrawPreview();
                Footer();
            }
        }

        private void Turn(int direction)
        {
            int start = Start + PageSize * direction;
            if (start >= 0 && start < _options.Candidates.Count)
                Select(Focus.List, Math.Min(start + _index % PageSize, _options.Candidates.Count - 1));
        }

        private void Scroll(WheelEvent e)
        {
            if (ReadWheel(e, _list))
                Turn(e.delta.y > 0 ? 1 : -1);
        }

        protected override void Swipe(Vector2 start, Vector2 delta)
        {
            if (!_list.worldBound.Contains(start))
                return;
            Turn(ConsumePageSwipe(delta));
        }

        protected override void StepSection(int step) => SwitchActor(_menu.Selected + step);

        protected override bool ReadPartyShortcut()
        {
            if (Keyboard.current is { enabled: true } keys)
            {
                if (keys.pageUpKey.wasPressedThisFrame || keys.pageDownKey.wasPressedThisFrame)
                    return ShortcutAction(keys, keys.pageUpKey.wasPressedThisFrame ? ActionId.Earlier : ActionId.Later);
                if (keys.tabKey.wasPressedThisFrame)
                    return ShortcutAction(keys, ActionId.Sort);
                if (keys.fKey.wasPressedThisFrame)
                    return ShortcutAction(keys, ActionId.Inspect);
                if (keys.rKey.wasPressedThisFrame)
                    return ShortcutAction(keys, ActionId.Remove);
                if (keys.cKey.wasPressedThisFrame)
                    return ShortcutAction(keys, ActionId.Fill);
            }
            if (Gamepad.current is { enabled: true } pad)
            {
                if (pad.rightStickButton.wasPressedThisFrame)
                    return ShortcutAction(pad, ActionId.Sort);
                if (pad.buttonNorth.wasPressedThisFrame)
                    return ShortcutAction(pad, ActionId.Inspect);
                if (pad.buttonWest.wasPressedThisFrame)
                    return ShortcutAction(pad, ActionId.Remove);
                if (pad.leftStickButton.wasPressedThisFrame)
                    return ShortcutAction(pad, ActionId.Fill);
            }
            return false;
        }
    }
}
