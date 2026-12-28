// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Options
{
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UIElements;

    internal enum GuidePage
    {
        Field, Menu, Battle
    }

    internal enum ButtonLayout
    {
        Keyboard, Xbox, PlayStation, Switch, Touch, Joystick
    }

    internal sealed partial class SettingsScreen
    {
        private ButtonLayout _activeLayout;
        private ButtonLayout _shownLayout;
        private GuidePage _guidePage;
        private int _deviceChangedFrame = -1;
        private VisualElement _map;
        private Label _deviceName;
        private Label _pageKeys;

        // Follow the actual input source even when '按键提示' is pinned.
        private void FollowDevice()
        {
            var layout = ActiveDevice switch
            {
                UnityEngine.InputSystem.DualShock.DualShockGamepad => ButtonLayout.PlayStation,
                UnityEngine.InputSystem.Switch.SwitchProController => ButtonLayout.Switch,
                Gamepad => ButtonLayout.Xbox,
                _ when UsingJoystick => ButtonLayout.Joystick,
                _ when MenuPrompts.ResolveMode(ActiveDevice, InputPromptStyle.Automatic) == MenuDevice.Touch => ButtonLayout.Touch,
                _ => ButtonLayout.Keyboard
            };
            if (_activeLayout == layout)
                return;
            _activeLayout = layout;
            if (Current.Preview == SettingPreview.Bindings)
                _updatePreview?.Invoke(0);
            if (_map != null)
            {
                _deviceChangedFrame = Time.frameCount;
                _shownLayout = layout;
                RefreshDiagram();
            }
        }

        internal void OpenButtonMap()
        {
            ResetInput();
            _guidePage = GuidePage.Field;
            _shownLayout = _activeLayout;
            LayoutButtonMap();
        }

        private void LayoutButtonMap()
        {
            _overlay?.RemoveFromHierarchy();
            _page.style.display = DisplayStyle.None;
            _hints.style.display = DisplayStyle.None;
            _overlay = Box(Root, _safe);
            _overlay.pickingMode = PickingMode.Position;
            float u = _unit;
            float w = _safe.width;
            float h = _safe.height;
            float width = Mathf.Min(w * .9f, h * 1.85f);
            float x = (w - width) / 2;
            float top = h * .04f;
            float row = Mathf.Max(44, u * 3.4f);
            float header = top + row * (_portrait ? 2 : 1);
            float bottom = h - top - row;
            BackButton(new Rect(x, top, row, row), row, top + row / 2, Command.Dismiss, _overlay);
            Text(_overlay, T("按键说明", "按鍵說明"), new Rect(x + row + .5f * u, top, 8 * u, row), 1.47f);
            float tab = Mathf.Min(width / 3, 8 * u);
            float left = w - x - tab * 3;
            Box(_overlay, new Rect(x, header, width, 1), "line");
            for (int i = 0; i < 3; i++)
            {
                bool active = i == (int)_guidePage;
                var r = new Rect(left + i * tab, header - row, tab, row);
                var button = TabButton(_overlay, r, (GuidePage)i, active);
                string title = i == 0 ? "探索" : i == 1 ? T("菜单", "選單") : T("战斗", "戰鬥");
                Text(button, title, new Rect(0, 0, tab, row), 1.13f, active ? "gold" : "muted", TextAnchor.MiddleCenter);
                if (active)
                {
                    Box(button, new Rect(tab * .18f, row - 2, tab * .64f, 2), "underline");
                    Box(button, new Rect(tab / 2 - .2f * u, row - .2f * u, .4f * u, .4f * u), "gem");
                }
            }
            _map = Box(_overlay, new Rect(x, header + u, width, bottom - header - 2 * u));
            Box(_overlay, new Rect(x, bottom, width, 1), "line");
            float half = Mathf.Min(8.4f * u, width * .5f - row);
            _deviceName = Text(_overlay, "", new Rect(w / 2 - half, bottom, 2 * half, row), 1, "gold", TextAnchor.MiddleCenter);
            _pageKeys = Text(_overlay, "", new Rect(x, bottom, width * .3f, row), .87f, "muted");
            foreach (bool next in new[] { false, true })
            {
                var r = new Rect(w / 2 + (next ? half : -half - row), bottom, row, row);
                var button = HitBox(_overlay, r, next ? Command.NextDevice : Command.PreviousDevice);
                Text(button, next ? "〉" : "〈", new Rect(0, 0, row, row), 1.15f, "gold", TextAnchor.MiddleCenter);
            }
            RefreshDiagram();
        }

        private void RefreshDiagram()
        {
            string name = _shownLayout switch
            {
                ButtonLayout.Keyboard => T("键盘与鼠标", "鍵盤與滑鼠"),
                ButtonLayout.Xbox => "Xbox",
                ButtonLayout.PlayStation => "PlayStation",
                ButtonLayout.Switch => "Switch Pro",
                ButtonLayout.Joystick => T("摇杆", "搖桿"),
                _ => T("触屏", "觸控")
            };
            _deviceName.text = (_shownLayout == _activeLayout ? T("当前", "目前") : T("预览", "預覽")) + "   ·   " + name;
            var pad = new MenuPrompts(ActiveDevice, InputPromptStyle.Gamepad);
            _pageKeys.text = _portrait || _compact ? "" : _activeLayout switch
            {
                ButtonLayout.Touch => "",
                ButtonLayout.Keyboard => "Q / E    " + T("切换分页", "切換分頁"),
                ButtonLayout.Joystick => "↑ ↓    " + T("切换分页", "切換分頁"),
                _ => pad.LeftShoulder + " / " +
                    pad.RightShoulder + "    " + T("切换分页", "切換分頁")
            };
            _map.Clear();
            ButtonDiagram.Build(_map, new Rect(0, 0, _map.style.width.value.value, _map.style.height.value.value),
                _shownLayout, _guidePage, _traditional, JoystickHasBack);
        }

        private void NavigateMap(MenuCommand command, object hit)
        {
            if (hit is Command.PreviousDevice or Command.NextDevice || command is MenuCommand.Left or MenuCommand.Right)
            {
                // The first stick movement reveals the new pad's own diagram.
                if (hit == null && _deviceChangedFrame == Time.frameCount)
                    return;
                int count = _activeLayout == ButtonLayout.Joystick ? 6 : 5;
                int delta = hit is Command.PreviousDevice || command == MenuCommand.Left ? -1 : 1;
                _shownLayout = (ButtonLayout)(((int)_shownLayout + count + delta) % count);
                RefreshDiagram();
                return;
            }
            if (hit is GuidePage page)
                _guidePage = page;
            else if (command is MenuCommand.NextTab or MenuCommand.Next or MenuCommand.PreviousTab or MenuCommand.Previous)
                _guidePage = (GuidePage)(((int)_guidePage + (command is MenuCommand.NextTab or MenuCommand.Next ? 1 : 2)) % 3);
            else
                return;
            LayoutButtonMap();
        }
    }
}
