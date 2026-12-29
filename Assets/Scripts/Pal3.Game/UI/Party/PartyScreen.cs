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

    internal sealed partial class PartyScreen : PartyPage
    {
        private enum ActionId
        {
            Spirits, Flight, Heal, Use, Earlier, Later
        }

        private VisualElement[] _cards;
        private bool _spirits;

        protected override MenuSection Page => MenuSection.Status;
        protected override bool BlockTabs => Healing;
        protected override bool HasShortcut => !Healing;
        protected override ShortcutBinding Shortcut => ShortcutBinding.TabNorth;

        protected override void StepSection(int step) => FocusMember(_menu.Selected + step);

        internal static PartyScreen Create(Transform owner, InputManager input, InputPromptStyle prompts,
            Func<bool> canUse, PartyMenu menu) =>
            Open<PartyScreen>(owner, "Party", input, prompts, canUse, screen =>
            {
                screen.Initialize(menu);
                screen.EnableListInput(screen.ScrollMedicines);
            });

        protected override void BuildContent(bool entering)
        {
            float w = _safe.width;
            float h = _safe.height;
            float width = _bounds.width;
            float bar = 74 * U;
            _cards = new VisualElement[_menu.Members.Length];
            int columns = _portrait ? 2 : Mathf.Max(4, _cards.Length);
            int rows = Mathf.CeilToInt((float)_cards.Length / columns);
            float gap = (w < 1.55f * h ? 16 : 24) * U;
            float cw = (width - gap * (columns - 1)) / columns;
            float spacing = _prompts.Mode == MenuDevice.Touch ? 64 : 84;
            float ch = Mathf.Min(652 * U, (_bounds.height - bar * 2 - spacing * U - (rows - 1) * gap) / rows);
            if (_portrait)
            {
                // Keep the same card size when the remedy panel moves underneath it.
                ch = Mathf.Min(ch, _bounds.height - 2 * bar - (MedicineHeight + MedicineGap + 48) * U);
                cw = Mathf.Min(cw, 380 * U);
            }
            for (int i = 0; i < _cards.Length; i++)
            {
                int count = Mathf.Min(columns, _cards.Length - i / columns * columns);
                float x = _bounds.center.x + (i % columns - count * .5f) * (cw + gap) + gap / 2;
                float y = _bounds.center.y + (i / columns - rows * .5f) * (ch + gap) + gap / 2;
                var card = Box(_page, new Rect(x, y, cw, ch), "card");
                _cards[i] = card;
                card.userData = i;
                card.pickingMode = PickingMode.Position;
                DrawCard(card, _menu.Members[i], cw, ch);
                if (entering)
                    Enter(card, 35 * i);
            }
            if (_spirits)
                UpdateStats();
            FocusMember(_menu.Selected);
            if (Healing)
                ShowMedicines();
        }

        private void FocusMember(int index)
        {
            _menu.Select((index + _cards.Length) % _cards.Length);
            for (int i = 0; i < _cards.Length; i++)
                Feedback.Select(_cards[i], i == _menu.Selected, "selected");
        }

        protected override void DrawActions()
        {
            BackHint(Healing);
            if (Healing)
            {
                if (_items.Count > 0)
                    Hint(_prompts.Confirm, "使用", ActionId.Use, true);
                if (!Direct && _items.Count > 1)
                    Hint("↕", T("选择药品", "選擇藥品"), null);
            }
            else
            {
                Hint(_prompts.Confirm, T("快捷恢复", "快捷恢復"), ActionId.Heal, true);
                Hint(_prompts.JoystickHints ? (_spirits ? "↓" : "↑") : Pad ? _prompts.Shortcut : "Tab", _spirits ? T("基础属性", "基礎屬性") : T("五灵属性", "五靈屬性"), ActionId.Spirits);
                if (_menu.TryFly != null)
                    Hint(_prompts.JoystickChords ? "↓ + 返回" : Pad ? _prompts.Compare : "F", T("御剑飞行", "御劍飛行"), ActionId.Flight);
                if (!Direct && _cards is { Length: > 1 })
                    Hint(_prompts.Triggers, T("切换角色", "切換角色"), null);
            }
        }

        protected override object StickAction(bool up) => !up && _menu.TryFly != null ? ActionId.Flight : null;

        protected override bool ReadPartyShortcut()
        {
            if (_menu.TryFly == null)
                return false;
            if (Keyboard.current is { enabled: true } keys && keys.fKey.wasPressedThisFrame)
                return ShortcutAction(keys, ActionId.Flight);
            if (Gamepad.current is { enabled: true } pad && pad.buttonWest.wasPressedThisFrame)
                return ShortcutAction(pad, ActionId.Flight);
            return false;
        }

        protected override bool AcceptsPointer(VisualElement target) =>
            target.enabledInHierarchy && target.userData != null && (!Healing || target.userData is ActionId or Remedy or MenuCommand.Back);

        protected override void Back()
        {
            if (Healing)
                CloseMedicines();
            else
                _menu.Back();
        }

        protected override void HandleCommand(MenuCommand command, object hit)
        {
            if (Healing)
            {
                MedicineCommand(command, hit);
                return;
            }
            if (UsingJoystick && command is MenuCommand.Previous or MenuCommand.Next)
            {
                if (_spirits == (command == MenuCommand.Previous))
                    return;
                command = MenuCommand.Shortcut;
            }
            switch (command)
            {
                case MenuCommand.Confirm when hit is int:
                    if ((int)hit != _menu.Selected)
                        FocusMember((int)hit);
                    break;
                case MenuCommand.Left:
                case MenuCommand.Right:
                case MenuCommand.Previous:
                case MenuCommand.Next:
                    int direction = command is MenuCommand.Left or MenuCommand.Previous ? -1 : 1;
                    if (_portrait && _cards.Length > 2 && command is MenuCommand.Previous or MenuCommand.Next)
                    {
                        int rows = (_cards.Length + 1) / 2;
                        int row = (_menu.Selected / 2 + direction + rows) % rows;
                        FocusMember(Mathf.Min(2 * row + _menu.Selected % 2, _cards.Length - 1));
                    }
                    else
                        FocusMember(_menu.Selected + direction);
                    break;
                case MenuCommand.Shortcut:
                case MenuCommand.Confirm when hit is ActionId.Spirits:
                    _spirits = !_spirits;
                    UpdateStats();
                    Navigation();
                    break;
                case MenuCommand.Confirm when hit is ActionId.Flight:
                    if (!_menu.TryFly())
                        Notify(T("此处无法御剑飞行", "此處無法御劍飛行"));
                    break;
                case MenuCommand.Confirm when hit is null or ActionId.Heal:
                    OpenMedicines();
                    break;
            }
        }
    }
}
