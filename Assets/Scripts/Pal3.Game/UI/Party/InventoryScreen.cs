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

    internal sealed partial class InventoryScreen : ItemPage
    {
        private const int Columns = 4;
        private const int PageSize = 12;

        private enum ActionId
        {
            Sort, Craft, Inspect, Use, Earlier, Later, Apply
        }

        private InventoryMenu _bag;
        private List<BagItem> _items;
        private int _category;
        private int _index;
        private int _target = -1;
        private ItemDetail _detail;

        private BagItem Item => _items.Count == 0 ? null : _items[_index];
        private int Start => _index / PageSize * PageSize;
        private bool Targeting => _target >= 0;
        protected override MenuSection Page => MenuSection.Inventory;

        internal static InventoryScreen Create(Transform owner, InputManager input, InputPromptStyle prompts, Func<bool> canUse,
            PartyMenu menu, InventoryMenu bag, int category, int? selected) =>
            Open<InventoryScreen>(owner, "Party", input, prompts, canUse, screen =>
            {
                screen.Initialize(menu);
                screen._bag = bag;
                screen._category = category;
                screen.Reload(selected);
                screen.EnableListInput(screen.Scroll);
            });

        private void Reload(int? keep)
        {
            _items = _bag.List(_category);
            int index = _items.FindIndex(entry => entry.Id == keep);
            _index = index >= 0 ? index : Math.Clamp(_index, 0, Math.Max(0, _items.Count - 1));
            _target = -1;
            _detail = Item == null ? null : _bag.Describe(Item.Id);
        }

        protected override void Back()
        {
            if (BlockTabs)
                CloseOverlay();
            else if (Targeting)
                Aim(-1);
            else
                _menu.Back();
        }

        protected override void HandleCommand(MenuCommand command, object hit)
        {
            if (BlockTabs)
            {
                OverlayCommand(command, hit);
                return;
            }
            if (command == MenuCommand.Confirm)
            {
                switch (hit)
                {
                    case BagItem entry:
                        Select(_items.IndexOf(entry));
                        break;
                    case PartyMember actor:
                        Aim(Array.IndexOf(_menu.Members, actor));
                        break;
                    case int category:
                        ChangeCategory(category);
                        break;
                    case ActionId.Sort when _items.Count > 1:
                        _bag.Sort = _bag.SortNext();
                        Reload(Item?.Id);
                        RefreshGrid();
                        break;
                    case ActionId.Craft:
                        _bag.Craft?.Invoke(_category, Item?.Id ?? 0);
                        break;
                    case ActionId.Earlier:
                    case ActionId.Later:
                        Turn(hit is ActionId.Earlier ? -1 : 1);
                        break;
                    case ActionId.Inspect:
                        Inspect();
                        break;
                    case null:
                    case ActionId.Use:
                        Activate();
                        break;
                }
                return;
            }

            int step = command switch
            {
                MenuCommand.Left => -1,
                MenuCommand.Right => 1,
                MenuCommand.Previous => -Columns,
                MenuCommand.Next => Columns,
                _ => 0
            };
            if (UsingJoystick && !Targeting && command is MenuCommand.Left or MenuCommand.Right &&
                (uint)(_index + step) >= _items.Count)
            {
                ResetNavigation();
                StepSection(step);
                return;
            }
            if (step == 0 || Item == null)
                return;
            if (Targeting)
            {
                int next = _target;
                do
                {
                    next = (next + Math.Sign(step) + _menu.Members.Length) % _menu.Members.Length;
                }
                while (!_detail.Targets[next].Enabled);
                Aim(next);
                return;
            }
            int index = _index + step;
            if (index >= _items.Count && step == Columns && _index / Columns < (_items.Count - 1) / Columns)
                index = _items.Count - 1;
            Select(index);
        }

        private void ChangeCategory(int category)
        {
            category = (category + _bag.Categories.Length) % _bag.Categories.Length;
            if (_category == category)
                return;
            _category = category;
            _index = 0;
            Reload(null);
            RefreshGrid();
        }

        private void Turn(int direction)
        {
            if (Start + direction * PageSize >= 0 && Start + direction * PageSize < _items.Count)
                Select(Math.Min(_index + direction * PageSize, _items.Count - 1));
        }

        private void Select(int index)
        {
            if (index < 0 || index >= _items.Count)
                return;
            if (index == _index)
            {
                if (Targeting)
                    Aim(-1);
                return;
            }
            int previous = Start;
            _index = index;
            _target = -1;
            _detail = _bag.Describe(Item.Id);
            if (Start != previous)
            {
                DrawGrid();
                DrawPager();
            }
            else
                Highlight();
            DrawDetail();
            Footer();
        }

        private void RefreshGrid()
        {
            DrawCategories();
            DrawPager();
            DrawGrid();
            DrawDetail();
            Footer();
        }

        private void Aim(int index)
        {
            if (_target == index)
                return;
            DismissNotice();
            if (Targeting != (index >= 0))
                ResetNavigation();
            _target = index;
            DrawTargets();
            Footer();
        }

        private void Activate()
        {
            if (Item == null)
            {
                SuppressDefaultSound();
                return;
            }
            if (_detail.Action == ItemAction.Inspect)
                Inspect();
            else if (!_detail.Usable)
                Notify(_detail.ActionLabel);
            else if (_detail.Action == ItemAction.Special)
                _bag.Special(_category, Item.Id);
            else if (_detail.Action == ItemAction.Single && !Targeting)
                Aim(_detail.Targets[_menu.Selected].Enabled ? _menu.Selected :
                    Array.FindIndex(_detail.Targets, target => target.Enabled));
            else if (NeedsRecipient)
                Notify(T("请选择其他队员", "請選擇其他隊員"));
            else if (_detail.Permanent || _detail.Action == ItemAction.Party)
                ConfirmUse();
            else
                Consume();
        }

        private bool NeedsRecipient => Targeting && !_detail.Targets[_target].Enabled;

        private void Consume()
        {
            var item = Item;
            int recipient = _detail.Permanent ? -1 : _target;
            bool used = _menu.Use(item.Id, Targeting ? _target : null);
            string who = Targeting ? _menu.Members[_target].Name : T("全队", "全隊");
            ResetNavigation();
            Reload(item.Id);
            if (used && recipient >= 0 && Item?.Id == item.Id && _detail.Usable)
                _target = recipient;
            RefreshGrid();
            Notify(used ? who + "  ·  " + item.Name + " −1" : T("当前无法使用", "目前無法使用"));
        }

        protected override void StepSection(int step) => ChangeCategory(_category + step);

        protected override object StickAction(bool up) => up && !Targeting && _bag.Craft != null ? ActionId.Craft : null;

        protected override bool ReadPartyShortcut()
        {
            if (Keyboard.current is { enabled: true } keys)
            {
                if (keys.pageUpKey.wasPressedThisFrame || keys.pageDownKey.wasPressedThisFrame)
                    return ShortcutAction(keys, keys.pageUpKey.wasPressedThisFrame ? ActionId.Earlier : ActionId.Later);
                if (_items.Count > 1 && keys.rKey.wasPressedThisFrame)
                    return ShortcutAction(keys, ActionId.Sort);
                if (keys.fKey.wasPressedThisFrame)
                    return ShortcutAction(keys, ActionId.Inspect);
                if (keys.cKey.wasPressedThisFrame)
                    return ShortcutAction(keys, ActionId.Craft);
            }
            if (Gamepad.current is { enabled: true } pad)
            {
                if (_items.Count > 1 && pad.buttonWest.wasPressedThisFrame)
                    return ShortcutAction(pad, ActionId.Sort);
                if (pad.buttonNorth.wasPressedThisFrame)
                    return ShortcutAction(pad, ActionId.Inspect);
                if (pad.leftStickButton.wasPressedThisFrame)
                    return ShortcutAction(pad, ActionId.Craft);
            }
            return false;
        }

        private void Scroll(WheelEvent e)
        {
            if (ReadWheel(e, _leftPane))
                Turn(e.delta.y > 0 ? 1 : -1);
        }

        protected override void Swipe(Vector2 start, Vector2 delta)
        {
            if (_grid.worldBound.Contains(start))
                Turn(ConsumePageSwipe(delta));
        }
    }
}
