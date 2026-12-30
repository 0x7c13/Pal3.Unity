// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Trade
{
    using System;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using KeyCodeInput = UnityEngine.InputSystem.Key;
    using UnityEngine.UIElements;

    internal sealed partial class TradeScreen
    {
        private Act Primary
        {
            get
            {
                if (Current.UsesCart || _browse.BasketCount > 0)
                    return InList && Current.CartQuantity == _quantity ? Act.Checkout : Act.Add;
                return Act.Single;
            }
        }

        private bool DirectionalCategories => UsingJoystick && _browse?.Categories is { Length: > 1 };

        private Act EditLine => InList ? Act.Remove : Act.Add;

        protected override bool ReadPartyShortcut()
        {
            if (!CanBrowseList)
                return false;
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            bool Pressed(Key key) => keys != null && keys.enabled && keys[key].wasPressedThisFrame;
            if (Pressed(KeyCodeInput.PageUp) || Pressed(KeyCodeInput.PageDown))
                return ShortcutAction(keys, keys.pageUpKey.wasPressedThisFrame ? Act.Previous : Act.Next);
            if (pad is { enabled: true } && (pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame))
                return ShortcutAction(pad, pad.leftShoulder.wasPressedThisFrame ? Act.Previous : Act.Next);
            bool north = pad is { enabled: true } && pad.buttonNorth.wasPressedThisFrame;
            bool west = pad is { enabled: true } && pad.buttonWest.wasPressedThisFrame;
            InputDevice device = north || west ? pad : keys;
            if (_order != null)
            {
                if (north || Pressed(KeyCodeInput.F2))
                    return ShortcutAction(device, Act.Clear);
                if (!_order.FixedPrice && (west || Pressed(KeyCodeInput.Space)))
                    return ShortcutAction(device, Act.Settle);
                return false;
            }
            if (_browse.CycleSaleSort != null && (Pressed(KeyCodeInput.Tab) || pad?.leftStickButton.wasPressedThisFrame == true))
                return ShortcutAction(keys?.tabKey.wasPressedThisFrame == true ? keys : pad, Act.Sort);
            if (_browse.UpdateBasket != null)
            {
                if (north || Pressed(KeyCodeInput.F2))
                    return ShortcutAction(device, Act.Checkout);
                if (CanEditLine && (west || Pressed(KeyCodeInput.Space)))
                    return ShortcutAction(device, EditLine);
            }
            if (Current == null)
                return false;
            if (Pressed(KeyCodeInput.I) || pad?.rightStickButton.wasPressedThisFrame == true)
                return ShortcutAction(keys?.iKey.wasPressedThisFrame == true ? keys : pad, Act.Inspect);
            if (_detail.Equipment && (Pressed(KeyCodeInput.F) || pad?.selectButton.wasPressedThisFrame == true))
                return ShortcutAction(keys?.fKey.wasPressedThisFrame == true ? keys : pad, Act.Fit);
            return false;
        }

        protected override void HandleCommand(MenuCommand command, object hit)
        {
            int step = command is MenuCommand.Previous or MenuCommand.Left ? -1 : 1;
            bool confirm = command == MenuCommand.Confirm;
            if (!confirm && command is not (MenuCommand.Left or MenuCommand.Right or MenuCommand.Next or MenuCommand.Previous))
                return;
            if (_commit != null)
            {
                if (confirm)
                    Resolve(hit is Act answer ? answer == Act.Yes : _yes);
                else if (_yes != (step < 0))
                {
                    _yes = step < 0;
                    DrawQuestion();
                }
                return;
            }
            if (_fitting)
            {
                if (!confirm)
                {
                    _compare = Math.Clamp(_compare + step, 0, _detail.Comparisons.Length - 1);
                    DrawFitting();
                }
                else if (CanFit)
                {
                    if (hit is int selected)
                        _compare = selected;
                    var toggle = _detail.Comparisons[_compare].Toggle;
                    if (toggle != null)
                    {
                        if (!toggle())
                        {
                            DrawFitting(T("请先增加清单中的数量", "請先增加清單中的數量"));
                            return;
                        }
                        _detail = _describe(_browse, Current);
                        DrawFitting();
                        DrawTeam();
                    }
                    else
                        DrawFitting(InList ? T("该队员无法试穿这件装备", "該隊員無法試穿這件裝備") : T("请先加入清单", "請先加入清單"));
                }
                else
                    Back();
                return;
            }
            if (_mode is Mode.Welcome or Mode.Receipt)
            {
                if (confirm)
                    _choices[hit is int index ? index : _index].Invoke();
                else
                {
                    _index = (_index + step + _choices.Count) % _choices.Count;
                    DrawChoices();
                }
                return;
            }
            // Generic joysticks only expose directions, submit and back. At the
            // lower limit, move left to the second action and right to return.
            if (UsingJoystick && command is MenuCommand.Left or MenuCommand.Right)
            {
                bool left = command == MenuCommand.Left;
                if (_alternate.HasValue || left && (_order != null
                    ? !_order.FixedPrice && _order.CanPayFullPrice && _fold == Math.Max(_order.MinimumFold, _order.FirstDiscount)
                    : (HasAlternateEdit || FinishSale) && (Current == null || _quantity <= 1)))
                {
                    Act? next = null;
                    if (_order != null)
                        next = left ? Act.Settle : null;
                    else if (left && FinishSale && (_alternate.HasValue || !HasAlternateEdit))
                        next = Act.Checkout;
                    else if (left || _alternate == Act.Checkout && HasAlternateEdit)
                        next = EditLine;
                    FocusAlternate(next);
                    return;
                }
            }
            if (confirm && hit == null && _alternate is Act alternate && UsingJoystick)
            {
                Perform(alternate);
                return;
            }
            if (_order is { Sale: true } && hit is not Act)
            {
                if (confirm && hit is ValueTuple<int, int> edit)
                    _order.AdjustSale(edit.Item1, edit.Item2);
                else if (confirm)
                    OrderAction(Act.Settle);
                else if (command is MenuCommand.Left or MenuCommand.Right)
                {
                    // A held minus belongs to this item, even when removing its last unit.
                    if (step < 0 && _order.Lines[_index].Quantity == 1)
                        ResetNavigation();
                    _order.AdjustSale(_index, step);
                }
                else
                {
                    _index = Math.Clamp(_index + step, 0, _order.Lines.Count - 1);
                    DrawOrderList();
                }
                return;
            }
            if (confirm && hit is Act action)
                Perform(action);
            else if (_order != null)
            {
                if (confirm)
                    OrderAction(_order.FixedPrice ? Act.Settle : Act.Quote);
                else if (command is MenuCommand.Previous or MenuCommand.Next)
                    PageBy(step);
                else
                    ChangeFold(step);
            }
            else if (confirm && hit is int id)
            {
                if (id >= 0)
                    Select(id);
                else if (~id != _browse.CategoryIndex)
                    _browse.SelectCategory(~id);
            }
            else if (DirectionalCategories && !confirm && (Current == null ||
                command == MenuCommand.Previous && _index == 0 ||
                command == MenuCommand.Next && _index == _browse.Offers.Count - 1))
                StepSection(step);
            else if (Current != null)
            {
                if (confirm)
                    Perform(Primary);
                else if (command is MenuCommand.Previous or MenuCommand.Next)
                    Select(_index + step);
                else
                    SetQuantity(_quantity + step);
            }
        }

        private Act? _alternate;

        private bool CanEditLine => Current != null && _browse.UpdateBasket != null &&
            (InList || Current.MaxQuantity > 0);

        private bool HasAlternateEdit => CanEditLine && (InList || Primary == Act.Single);

        private void FocusAlternate(Act? alternate)
        {
            if (_alternate == alternate)
                return;
            bool footer = _alternate == Act.Checkout || alternate == Act.Checkout;
            _alternate = alternate;
            if (footer && UsingJoystick)
                BeginFooter();
            if (_order == null && (Current == null || _price == null))
                return;
            var panel = _order == null ? _price : _details;
            Act main = _order == null ? Primary : Act.Quote;
            Act other = _order == null ? EditLine : Act.Settle;
            foreach (var button in panel.Children())
            {
                if (button.userData is Act action && (action == main || action == other))
                    Feedback.Select(button, button.enabledSelf && action == (alternate ?? main));
            }
        }

        private void OnWheel(WheelEvent e)
        {
            if (ReadWheel(e, _stock, .105f))
                PageBy(e.delta.y > 0 ? 1 : -1);
        }

        protected override void Swipe(Vector2 start, Vector2 delta)
        {
            if (_stock.worldBound.Contains(start))
            {
                ResetInput();
                if (Mathf.Abs(delta.y) >= Mathf.Abs(delta.x))
                    PageBy(delta.y < 0 ? 1 : -1);
                else
                    StepSection(delta.x < 0 ? 1 : -1);
            }
        }
    }
}
