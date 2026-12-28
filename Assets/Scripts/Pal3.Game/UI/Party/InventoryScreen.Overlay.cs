// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class InventoryScreen
    {
        private bool _apply;

        private void ConfirmUse()
        {
            _apply = false;
            DrawConfirmation();
        }

        private void DrawConfirmation()
        {
            float u = U;
            float w = 610 * u;
            float h = 306 * u;
            var panel = OpenPopup(w, h, Item.Name);
            string who = Targeting ? _menu.Members[_target].Name : T("全队", "全隊");
            string message = T($"给{who}使用，消耗一件。", $"給{who}使用，消耗一件。");
            Text(panel, message, new Rect(15 * u, 86 * u, w - 30 * u, 52 * u), 1.16f, "muted", TextAnchor.MiddleCenter);
            Text(panel, _detail.Effect, new Rect(15 * u, 135 * u, w - 30 * u, 58 * u), 1.08f, "gold", TextAnchor.MiddleCenter);
            DialogPair(panel, w, h, T("确认使用", "確認使用"), ActionId.Apply, _apply, MenuCommand.Back);
            Enter(panel, 0);
        }

        private void OverlayCommand(MenuCommand command, object hit)
        {
            if (command == MenuCommand.Confirm)
            {
                bool use = hit is ActionId.Apply || hit == null && _apply;
                CloseOverlay();
                if (use)
                    Consume();
                return;
            }
            if (command is not (MenuCommand.Left or MenuCommand.Right or MenuCommand.Next or MenuCommand.Previous))
                return;
            _apply = command is MenuCommand.Left or MenuCommand.Previous;
            foreach (var button in _overlay.Q(className: "popup").Children())
                if (button.userData != null)
                    Feedback.Select(button, (button.userData is ActionId.Apply) == _apply);
        }
    }
}
