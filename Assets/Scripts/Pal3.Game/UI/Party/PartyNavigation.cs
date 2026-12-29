// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal abstract class PartyNavigation : MenuPage
    {
        protected static Color Gold => new Color32(255, 224, 161, 255);

        protected PartyMenu _menu;
        protected MenuPrompts _prompts;
        protected VisualElement _header;

        // A single trigger can confirm, but shortcuts that need a second button use the keyboard.
        protected bool Pad => _prompts.Mode == MenuDevice.Gamepad && (!_prompts.JoystickHints || _prompts.JoystickChords);
        protected bool Direct => _prompts.Mode is MenuDevice.Touch or MenuDevice.Pointer;
        protected Color Accent => MenuArt.Accent(_menu.Rose ? MenuPalette.Rose : MenuPalette.Blue);

        protected float U => _unit / 20;

        protected abstract MenuSection Page
        {
            get;
        }

        protected abstract bool BlockTabs
        {
            get;
        }

        protected override bool TabNavigation => !BlockTabs;

        protected Rect PartyBounds(Rect safe)
        {
            bool portrait = safe.width < safe.height * 1.08f;
            float w = safe.width;
            float h = safe.height;
            _unit = 20 * Mathf.Min(w / (portrait ? 760 : 1266), h / (portrait ? 1400 : 900));
            float width = Mathf.Min(w * (w < 1.55f * h ? .94f : .896f), 1500 * U);
            return new Rect(safe.center.x - width / 2, safe.y + h * .036f, width, h * .936f);
        }

        protected void DrawPartyTabs(float w)
        {
            _header.Clear();
            float u = Mathf.Min(U, w / 1180);
            float h = 74 * U;
            Box(_header, new Rect(0, h, w, 1), "line");
            bool showBack = Direct || UsingPointer;
            float margin = showBack ? Mathf.Max(44, 76 * u) : 76 * u;
            if (showBack && !BlockTabs)
                BackButton(Rect.zero, Mathf.Max(44, 64 * u), h / 2, MenuCommand.Back, _header);
            if (!showBack && !BlockTabs)
            {
                string left = _prompts.JoystickChords ? "←+" + _prompts.Back : Pad ? _prompts.LeftShoulder : "Q";
                string right = _prompts.JoystickChords ? "→+" + _prompts.Back : Pad ? _prompts.RightShoulder : "E";
                Key(_header, left, 32 * u, h / 2, u);
                Key(_header, right, w - 32 * u, h / 2, u);
            }
            Color inactive = _menu.Rose ? new Color32(242, 213, 226, 255) : new Color32(206, 229, 244, 255);
            float step = (w - margin * (showBack ? 1 : 2)) / _menu.Tabs.Count;
            for (int i = 0; i < _menu.Tabs.Count; i++)
            {
                var tab = _menu.Tabs[i];
                var hit = TabButton(_header, new Rect(margin + i * step, 0, step, h), tab.Page, tab.Page == Page);
                hit.SetEnabled(tab.Enabled && !BlockTabs);
                var color = tab.Page == Page ? Gold : Accent;
                string label = tab.Label;
                float x = (step - (36 + 26 * label.Length) * u) / 2;
                Icon(hit, tab.Page.ToString(), x, h / 2, 26 * u, color);
                Text(hit, label, new Rect(x + 36 * u, 0, step - x - 36 * u, h), 1.28f * u / U).style.color = tab.Page == Page ? Gold : inactive;
                if (tab.Page == Page)
                {
                    Box(hit, new Rect(step * .1f, h - 2 * u, step * .8f, 3 * u), "underline");
                    Diamond(hit, step / 2, h, 11 * u, Gold);
                }
            }
        }

        protected bool HandleTab(MenuCommand command, object hit)
        {
            if (BlockTabs)
                return false;
            if (command == MenuCommand.Back && UsingJoystick && TabNavigation && Mathf.Abs(JoystickAxis.x) > .65f)
                _menu.StepTab(Page, JoystickAxis.x < 0 ? -1 : 1);
            else if (command == MenuCommand.Confirm && hit is MenuSection page)
            {
                if (page != Page)
                    _menu.Navigate(page);
            }
            else if (command is MenuCommand.NextTab or MenuCommand.PreviousTab)
                _menu.StepTab(Page, command == MenuCommand.NextTab ? 1 : -1);
            else
                return false;
            return true;
        }

        protected static float KeyWidth(string key)
        {
            float width = 22;
            foreach (char c in key)
                width += c > 127 ? 18 : key.Length > 2 ? 13 : 10;
            return width;
        }

        protected void Key(VisualElement parent, string key, float x, float y, float u)
        {
            float width = KeyWidth(key) * u;
            Text(parent, key, new Rect(x - width / 2, y - 15 * u, width, 30 * u), .92f * u / U, "key", TextAnchor.MiddleCenter);
        }

        protected static void Icon(VisualElement parent, string name, float x, float y, float size, Color tint) =>
            Add(parent, new Image { image = Load<Texture2D>("UI/Party/" + name), tintColor = tint },
                new Rect(x, y - size / 2, size, size));

        protected static VisualElement Diamond(VisualElement parent, float x, float y, float size, Color color)
        {
            var mark = Box(parent, new Rect(x - size / 2, y - size / 2, size, size));
            mark.style.backgroundColor = color;
            mark.style.rotate = new Rotate(new Angle(45));
            return mark;
        }
    }
}
