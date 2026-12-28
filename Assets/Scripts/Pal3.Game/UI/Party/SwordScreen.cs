// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI.Party
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Input;
    using NativeMenus;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    internal sealed partial class SwordScreen : PartyPage
    {
        private enum ActionId
        {
            Craft, Flight, Sort, Clear, Earlier, Later, Review, Cancel, Accept
        }

        private enum Sort
        {
            Default, Price, Ancient
        }

        private static readonly ItemType[] Types =
        {
            ItemType.None, ItemType.Weapon, ItemType.Cloth, ItemType.Hat, ItemType.Shoes, ItemType.Wearable
        };

        private const int PageSize = 6;
        private Func<SwordMenu> _read;
        private SwordMenu _sword;
        private int _face;
        private SwordOffering[] _items;
        private SwordOffering[] _rows;
        private readonly Dictionary<int, int> _selected = new();
        private int _group;
        private int _index;
        private Sort _equipmentSort;
        private Sort _chosenSort;
        private bool _review;
        private bool _accept;

        private bool Offering => _items != null;
        private int Start => _index / PageSize * PageSize;
        private bool Chosen => _group == Types.Length;
        private Sort Order => Chosen ? _chosenSort : _equipmentSort;
        private int Total => _items.Sum(item => item.AncientValue * _selected.GetValueOrDefault(item.ItemId));

        private bool Purified(int face) => _sword.FacesKnown && (_sword.PurifiedFaces & (1 << face)) != 0;

        protected override NativeMenuPage Page => NativeMenuPage.Sword;
        protected override bool BlockTabs => _review || Celebrating;
        protected override bool TabNavigation => !BlockTabs && !Offering && _menu.Tabs != null;
        protected override bool CanBrowseList => Offering && !BlockTabs;

        protected override bool AcceptsPointer(VisualElement target) =>
            !Celebrating && target.enabledInHierarchy && target.userData != null &&
            (!_review || target.userData is ActionId.Accept or ActionId.Cancel);

        internal static SwordScreen Create(Transform owner, InputManager input, InputPromptStyle prompts,
            Func<bool> canUse, PartyMenu menu, Func<SwordMenu> read, NativeMenuItemThumbnails models) =>
            Open<SwordScreen>(owner, "Party", input, prompts, canUse, screen =>
            {
                screen.Initialize(menu);
                screen._read = read;
                screen._sword = read();
                screen._models = models;
                screen._bladeModel = screen.LoadModel("Sword", out screen._bladeBounds);
                screen._crystalModel = screen.LoadModel("ljs", out screen._crystalBounds);
                screen._start = Time.unscaledTime;
                while (screen._face < 9 && screen.Purified(screen._face))
                    screen._face++;
                screen.EnableListInput(screen.Scroll);
            });

        private void ChooseFace(int face)
        {
            _face = face;
            if (!_sword.FacesKnown || !_sword.HasSword || Purified(face))
            {
                DrawOverview();
                DrawFooter();
                return;
            }
            _items = _sword.Offerings(_selected);
            _equipmentSort = _chosenSort = Sort.Default;
            _group = 0;
            Filter();
            ShowPage();
        }

        private void Filter(SwordOffering keep = null)
        {
            IEnumerable<SwordOffering> items = _items;
            if (Chosen)
                items = items.Where(item => _selected.ContainsKey(item.ItemId));
            else if (_group != 0)
                items = items.Where(item => item.Type == Types[_group]);
            _rows = Order switch
            {
                Sort.Price => items.OrderBy(item => item.Price).ToArray(),
                Sort.Ancient => items.OrderBy(item => item.AncientValue).ToArray(),
                _ => items.ToArray()
            };
            _index = keep == null ? 0 : Mathf.Max(0, Array.IndexOf(_rows, keep));
        }

        private void ChangeGroup(int group)
        {
            if (group == _group)
                return;
            _group = group;
            Filter();
            DrawOfferings();
        }

        private void ChangeSort()
        {
            Sort next = (Sort)(((int)Order + 1) % 3);
            if (Chosen)
                _chosenSort = next;
            else
                _equipmentSort = next;
            Filter(_rows.ElementAtOrDefault(_index));
            DrawOfferings(animate: false);
        }

        private void Move(int index)
        {
            if ((uint)index >= _rows.Length || index == _index)
                return;
            int previous = _index;
            _index = index;
            if (previous / PageSize != index / PageSize)
                DrawList();
            else
            {
                HighlightOffering(previous, false);
                HighlightOffering(index, true);
            }
        }

        private void Turn(int step)
        {
            int start = Start + step * PageSize;
            if (start >= 0 && start < _rows.Length)
                Move(Math.Min(start + _index % PageSize, _rows.Length - 1));
        }

        private void Adjust(int index, int delta)
        {
            if ((uint)index >= _rows.Length)
                return;
            var item = _rows[index];
            int count = _selected.GetValueOrDefault(item.ItemId) + delta;
            if (count < 0 || count > item.Owned || delta > 0 && Total + item.AncientValue > 300)
            {
                if (delta > 0)
                    Notify(count > item.Owned ? T("已选入全部数量", "已選入全部數量") : T("祭品古值不能超过 300", "祭品古值不能超過 300"));
                Move(index);
                return;
            }

            var previous = _rows[_index];
            _index = index;
            if (count > 0)
                _selected[item.ItemId] = count;
            else
            {
                _selected.Remove(item.ItemId);
                if (Chosen)
                {
                    ResetNavigation();
                    Filter();
                    _index = Math.Min(index, Math.Max(0, _rows.Length - 1));
                }
            }
            DismissNotice();
            DrawList(animate: _rows.Length > 0 && _rows[_index] != previous);
            DrawPreview();
        }

        private void Review()
        {
            if (_selected.Count == 0 || _sword.LongjingshiCount < 1)
            {
                Notify(_selected.Count == 0 ? T("请先选择祭品", "請先選擇祭品") : T("缺少龙精石", "缺少龍精石"));
                return;
            }
            DismissNotice();
            ResetNavigation();
            _review = true;
            _accept = false;
            DrawConfirmation();
            Navigation();
        }

        private void Finish()
        {
            _before = (_sword.AttackBonus, _sword.ChargeCoefficient, _sword.SkillName);
            bool success = _sword.Purify(_face, _selected);
            _sword = _read();
            if (!success)
            {
                if (_sword.HasSword && _sword.FacesKnown && !Purified(_face))
                {
                    _items = _sword.Offerings(_selected);
                    Filter();
                    _review = false;
                    ShowPage();
                }
                else
                    LeaveOfferings();
                Notify(T("未能净化，请重新核对装备和祭品", "未能淨化，請重新核對裝備和祭品"));
                return;
            }
            _bladeModel?.Dispose();
            _bladeModel = LoadModel("Sword", out _bladeBounds);
            _purifiedAt = Time.unscaledTime;
            _strikePlayed = false;
            UiSound.Play(UiEffect.Gather);
            LeaveOfferings();
        }

        private void LeaveOfferings()
        {
            _review = false;
            _selected.Clear();
            _items = _rows = null;
            ShowPage();
        }

        protected override void Back()
        {
            if (Celebrating)
                EndCelebration();
            else if (_review)
            {
                ResetNavigation();
                _review = false;
                _modal.RemoveFromHierarchy();
                Navigation();
            }
            else if (Offering)
                LeaveOfferings();
            else
                _menu.Back();
        }

        protected override void StepSection(int step)
        {
            if (Offering)
                ChangeGroup((_group + step + 7) % 7);
        }

        protected override void HandleCommand(MenuCommand command, object hit)
        {
            if (Celebrating)
                return;
            if (_review)
            {
                if (command is MenuCommand.Left or MenuCommand.Right && _accept != (command == MenuCommand.Left))
                {
                    _accept = command == MenuCommand.Left;
                    DrawConfirmation();
                }
                else if (command == MenuCommand.Confirm)
                {
                    if (hit is ActionId.Accept || hit == null && _accept)
                        Finish();
                    else
                        Back();
                }
                return;
            }

            if (!Offering)
            {
                if (command == MenuCommand.Confirm)
                {
                    if (hit is ActionId.Flight)
                    {
                        if (_sword.CanOpenFlight)
                            _sword.OpenFlight?.Invoke();
                        else
                            Notify(T("此处无法御剑飞行", "此處無法御劍飛行"));
                    }
                    else if (hit is ActionId.Craft)
                        _sword.OpenCrafting?.Invoke();
                    else
                        ChooseFace(hit is int face ? face : _face);
                    return;
                }
                int next = command switch
                {
                    MenuCommand.Left => _face & ~1,
                    MenuCommand.Right => _face | 1,
                    MenuCommand.Previous => (_face + 8) % 10,
                    MenuCommand.Next => (_face + 2) % 10,
                    _ => _face
                };
                if (next != _face)
                {
                    _face = next;
                    DrawOverview();
                    DrawFooter();
                }
                return;
            }

            switch (command)
            {
                case MenuCommand.Previous:
                case MenuCommand.Next:
                    Move(_index + (command == MenuCommand.Next ? 1 : -1));
                    break;
                case MenuCommand.Left:
                case MenuCommand.Right:
                    Adjust(_index, command == MenuCommand.Right ? 1 : -1);
                    break;
                case MenuCommand.Confirm:
                    switch (hit)
                    {
                        case int group:
                            ChangeGroup(group);
                            break;
                        case (int index, int delta):
                            Adjust(index, delta);
                            break;
                        case ActionId.Sort:
                            ChangeSort();
                            break;
                        case ActionId.Clear:
                            _selected.Clear();
                            if (Chosen)
                                Filter();
                            DrawOfferings(animate: false);
                            break;
                        case ActionId.Earlier:
                        case ActionId.Later:
                            Turn(hit is ActionId.Earlier ? -1 : 1);
                            break;
                        case ActionId.Review:
                        case null when UsingJoystick:
                            Review();
                            break;
                        case null:
                            Adjust(_index, 1);
                            break;
                    }
                    break;
            }
        }

        protected override object StickAction(bool up) => Offering ? null :
            up && _sword.OpenCrafting != null ? ActionId.Craft : !up && _sword.OpenFlight != null ? ActionId.Flight : null;

        protected override bool ReadPartyShortcut()
        {
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            if (Offering && keys is { enabled: true } && (keys.pageUpKey.wasPressedThisFrame || keys.pageDownKey.wasPressedThisFrame))
                return ShortcutAction(keys, keys.pageUpKey.wasPressedThisFrame ? ActionId.Earlier : ActionId.Later);
            if (Offering && keys is { enabled: true } && (keys.deleteKey.wasPressedThisFrame || keys.backspaceKey.wasPressedThisFrame))
                return ShortcutAction(keys, ActionId.Clear);
            if (Offering && pad is { enabled: true } && pad.rightStickButton.wasPressedThisFrame)
                return ShortcutAction(pad, ActionId.Clear);
            if (Offering || _sword.OpenFlight != null)
            {
                if (keys is { enabled: true } && keys.fKey.wasPressedThisFrame)
                    return ShortcutAction(keys, Offering ? ActionId.Review : ActionId.Flight);
                if (pad is { enabled: true } && pad.buttonNorth.wasPressedThisFrame)
                    return ShortcutAction(pad, Offering ? ActionId.Review : ActionId.Flight);
            }
            if (Offering || _sword.OpenCrafting != null)
            {
                if (keys is { enabled: true } && keys.cKey.wasPressedThisFrame)
                    return ShortcutAction(keys, Offering ? ActionId.Sort : ActionId.Craft);
                if (pad is { enabled: true } && pad.buttonWest.wasPressedThisFrame)
                    return ShortcutAction(pad, Offering ? ActionId.Sort : ActionId.Craft);
            }
            return false;
        }

        private void Scroll(WheelEvent e)
        {
            if (Offering && ReadWheel(e, _list, .1f))
                Move(_index + (e.delta.y > 0 ? 1 : -1));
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
    }
}
#endif
