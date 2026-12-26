// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Options
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Input;
    using Settings;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class SettingsScreen : MenuPage
    {
        private enum Command
        {
            Back, Dismiss
        }

        private static readonly string[] Tabs = { "常用", "显示", "视觉效果", "操作", "高级" };
        private static readonly string[] TraditionalTabs = { "常用", "顯示", "視覺效果", "操作", "進階" };
        private static readonly string[] Icons = { "common", "display", "spark", "pad", "box" };

        private readonly int[] _selection = new int[Tabs.Length];
        private readonly List<MenuRow<int>> _rows = new();
        private Func<SettingsTab, List<SettingItem>> _build;
        private List<SettingItem> _items;
        private Action _exit;
        private bool _traditional;
        private bool _rose;
        private bool _refresh;
        private MenuPrompts _prompts;
        private ScrollView _list;
        private ScrollView _choices;
        private VisualElement _overlay;
        private int _choice;
        private Action<int> _onChoice;
        private Rect _safe;
        private bool _portrait;
        private bool _compact;
        private VisualElement _hints;

        internal SettingsTab Tab
        {
            get; private set;
        }

        internal int FocusIndex
        {
            get => _selection[(int)Tab];
            private set => _selection[(int)Tab] = value;
        }

        private SettingItem Current => _items[FocusIndex];

        protected override bool HorizontalNavigation => true;

        protected override float HorizontalRepeatInterval =>
            Current.Preview is SettingPreview.Music or SettingPreview.Sound ? .04f : base.HorizontalRepeatInterval;

        protected override bool TabNavigation => _overlay == null;

        protected override bool HasShortcut => _overlay == null && _compare != null;

        protected override bool UseWestShortcut => true;

        internal static SettingsScreen Create(Transform owner, InputManager input, InputPromptStyle prompts,
            Func<bool> canUse, bool rose, bool traditional, SettingsTab tab, int index,
            Func<SettingsTab, List<SettingItem>> build, Action exit) =>
            Open<SettingsScreen>(owner, "Options", input, prompts, canUse, screen =>
            {
                screen.Tab = tab;
                screen.FocusIndex = index;
                screen._traditional = traditional;
                screen._rose = rose;
                screen._build = build;
                screen._exit = exit;
                screen.InitPage(rose);
                screen.Rebuild();
            });

        private string T(string simplified, string traditional) => _traditional ? traditional : simplified;

        internal void RefreshDisplay() => _refresh = Tab is SettingsTab.Common or SettingsTab.Display;

        protected override void OnFrame()
        {
            if (_safe != SafeArea(Screen.safeArea, Screen.width, Screen.height))
                Rebuild();
            else if (_refresh && _pendingScale == null)
                Refresh();
            if (_overlay == null)
                _animatePreview?.Invoke();
        }

        private void Rebuild(List<SettingItem> items = null)
        {
            ResetInput();
            var picker = _overlay != null && _onChoice == null ? Current : null;
            _items = items ?? _build(Tab);
            _refresh = false;
            FocusIndex = Mathf.Clamp(FocusIndex, 0, _items.Count - 1);
            _rows.Clear();
            _overlay = _choices = null;
            _page.Clear();
            Layout();
            Focus(FocusIndex);

            // Reflow must not expose the setting behind a modal to the next submit.
            if (_onChoice != null)
                ShowReloadChoices(_onChoice);
            else if (picker != null && SameChoices(picker))
                OpenChoices(Current.Title, Current.Choices, _choice);
        }

        private bool SameChoices(SettingItem previous) => Current.Enabled && previous.Preview == Current.Preview &&
            previous.Value == Current.Value && previous.IsFallback == Current.IsFallback &&
            previous.Choices.SequenceEqual(Current.Choices);

        private void Refresh()
        {
            _refresh = false;
            var items = _build(Tab);
            if (_items.Count != items.Count || Current.Preview != items[FocusIndex].Preview)
            {
                Rebuild(items);
                return;
            }
            var previous = _items;
            var focused = Current;
            _items = items;
            if (_overlay != null && _onChoice == null && !SameChoices(focused))
                Dismiss();
            for (int i = 0; i < items.Count; i++)
            {
                if (previous[i].Value != items[i].Value || previous[i].Enabled != items[i].Enabled ||
                    previous[i].ChoiceLabel != items[i].ChoiceLabel)
                    UpdateRow(i);
            }
            UpdateDetails(focused.Value != Current.Value || focused.ChoiceLabel != Current.ChoiceLabel);
            if (focused.Enabled != Current.Enabled)
                UpdateHints();
        }

        private void SwitchTab(int index)
        {
            var tab = (SettingsTab)((index + Tabs.Length) % Tabs.Length);
            if (tab == Tab)
                return;
            Tab = tab;
            Rebuild();
        }

        private void Focus(int index, bool scroll = true)
        {
            index = Mathf.Clamp(index, 0, _items.Count - 1);
            if (FocusIndex == index && _rows[index].ClassListContains("selected"))
                return;
            _rows[FocusIndex].Highlight(false);
            FocusIndex = index;
            _rows[index].Highlight(true);
            if (scroll)
                Reveal(_list, _rows[index]);
            Preview();
            UpdateHints();
        }

        private static void Reveal(ScrollView list, VisualElement target)
        {
            if (float.IsNaN(target.layout.height))
                target.schedule.Execute(() => list.ScrollTo(target));
            else
                list.ScrollTo(target);
        }

        private void Apply(int value)
        {
            var item = Current;
            if (item.Write == null || (value == item.Value && !item.IsFallback))
                return;
            item.Write(value);
            if (item.Slider)
            {
                item.Value = value;
                UpdateRow(FocusIndex);
                _updatePreview?.Invoke(value);
            }
            else
                Refresh();
        }

        private void Adjust(int step)
        {
            var item = Current;
            if (item.Slider)
            {
                int next = item.Value + step * item.Step;
                if (item.Preview == SettingPreview.Scale && step < 0 && item.Value == 100)
                    next = 95;
                Apply(item.Snap(next));
            }
            else if (item.Toggle)
                Apply(step > 0 ? 1 : 0);
            else if (item.Choices is { Length: > 0 } choices)
                Apply((item.Value + step + choices.Length) % choices.Length);
        }

        private void Activate()
        {
            if (!Current.Enabled)
                return;
            if (Current.Open != null)
                Current.Open();
            else if (Current.Toggle)
                Apply(1 - Current.Value);
            else if (Current.Choices != null)
                OpenChoices(Current.Title, Current.Choices, Current.Value);
        }

        protected override bool AcceptsPointer(VisualElement target) =>
            target.userData is Command or SettingsTab;

        internal void Back()
        {
            if (_overlay != null)
                Dismiss();
            else
                _exit();
        }

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (command == MenuCommand.Point)
                return;
            if (command == MenuCommand.Back || target?.userData is Command.Back or Command.Dismiss)
            {
                Back();
                return;
            }
            if (_overlay != null)
            {
                if (command == MenuCommand.Confirm)
                    Choose(_choice);
                else if (command is MenuCommand.Previous or MenuCommand.Left)
                    HighlightChoice(_choice - 1);
                else if (command is MenuCommand.Next or MenuCommand.Right)
                    HighlightChoice(_choice + 1);
                return;
            }
            if (target?.userData is SettingsTab tab)
            {
                SwitchTab((int)tab);
                return;
            }
            switch (command)
            {
                case MenuCommand.PreviousTab:
                case MenuCommand.NextTab:
                    SwitchTab((int)Tab + (command == MenuCommand.NextTab ? 1 : -1));
                    break;
                case MenuCommand.Previous:
                case MenuCommand.Next:
                    Focus(FocusIndex + (command == MenuCommand.Next ? 1 : -1));
                    break;
                case MenuCommand.Left:
                case MenuCommand.Right:
                    Adjust(command == MenuCommand.Right ? 1 : -1);
                    break;
                case MenuCommand.Confirm:
                    Activate();
                    break;
                case MenuCommand.Shortcut when _compare != null:
                    _compare.value = _compare.value >= 1 ? 0 : _compare.value <= 0 ? .41f : 1;
                    break;
            }
        }

        protected override void OnPrompts(MenuPrompts prompts)
        {
            _prompts = prompts;
            if (Current.Preview == SettingPreview.Prompts)
                _updatePreview?.Invoke(Current.Value);
            UpdateHints();
        }

        private void UpdateHints()
        {
            bool pad = _prompts.Mode == MenuDevice.Gamepad;
            bool keys = pad || _prompts.Mode == MenuDevice.Keyboard;
            _left.text = pad ? _prompts.LeftShoulder : "Q";
            _right.text = pad ? _prompts.RightShoulder : "E";
            bool showTabs = keys && !_portrait && TabNavigation && !string.IsNullOrEmpty(_left.text);
            _left.style.display = _right.style.display = showTabs ? DisplayStyle.Flex : DisplayStyle.None;
            bool showHints = keys && !_portrait && !_compact;
            _hints.style.display = showHints ? DisplayStyle.Flex : DisplayStyle.None;
            if (!showHints)
                return;
            _hints.Q<Label>("confirm-key").text = _prompts.Confirm;
            _hints.Q<Label>("back-key").text = _prompts.Back;
            _hints.Q<Label>("compare-key").text = _prompts.Compare;
            _hints.Q<Label>("confirm").text = _overlay != null ? T("确认", "確認") : Current.Toggle ? T("切换", "切換") :
                Current.Open != null ? T("进入", "進入") : T("展开", "展開");
            Pair("compare", HasShortcut && !string.IsNullOrEmpty(_prompts.Compare));
            Pair("adjust", _overlay == null && Current.Open == null && Current.Enabled);
            Pair("confirm", _overlay != null || !Current.Slider && Current.Enabled);

            void Pair(string name, bool show)
            {
                _hints.Q(name).style.display = _hints.Q(name + "-key").style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        internal void ConfirmReload(Action later, Action apply) =>
            ShowReloadChoices(index => (index == 0 ? later : apply)());

        private void ShowReloadChoices(Action<int> onChoice)
        {
            OpenChoices(T("应用设置", "套用設定"), new[] { T("稍后生效", "稍後生效"), T("返回标题并应用", "返回標題並套用") },
                0, onChoice,
                T("返回标题会丢失未保存的进度。", "返回標題會遺失未儲存的進度。"));
        }

        private void OpenChoices(string title, string[] choices, int selected, Action<int> onChoice = null, string warning = null)
        {
            ResetInput();
            _onChoice = onChoice;
            float u = _unit;
            float w = Mathf.Min(_safe.width * .86f, u * 24);
            float row = Mathf.Max(44, u * 2.65f);
            float maxHeight = _safe.height * (_portrait || _compact ? .86f : .74f);
            float header = row + (warning == null ? 0 : 1.8f * u);
            float h = Mathf.Min(maxHeight, header + row * choices.Length + u * 1.6f);
            _overlay = HitBox(_page, new Rect(0, 0, Screen.width, Screen.height), Command.Dismiss);
            _overlay.RemoveFromClassList("action");
            _overlay.AddToClassList("scrim");
            var panel = Box(_overlay, new Rect(_safe.center.x - w / 2, _safe.center.y - h / 2, w, h), "popup");
            panel.pickingMode = PickingMode.Position;
            Text(panel, title, new Rect(u, .4f * u, w - 2 * u, row), 1.32f, "gold");
            if (warning != null)
                Text(panel, warning, new Rect(u, row + .2f * u, w - 2 * u, 1.6f * u));
            Text(HitBox(panel, new Rect(w - row - .5f * u, .4f * u, row, row), Command.Dismiss),
                "×", new Rect(0, 0, row, row), 1.4f, "muted", TextAnchor.MiddleCenter);
            _choices = Scroll(panel, new Rect(u, header + .8f * u, w - 2 * u, h - header - 1.6f * u), row);
            for (int i = 0; i < choices.Length; i++)
            {
                int index = i;
                bool current = onChoice == null && !Current.IsFallback && i == selected;
                var button = new Label((current ? "✓  " : "") + choices[i]);
                button.style.height = row;
                button.style.fontSize = u * 1.14f;
                button.AddToClassList("choice");
                button.RegisterCallback<PointerMoveEvent>(e =>
                {
                    if (MouseMoved(e) && Ready && _choice != index)
                        HighlightChoice(index, false);
                });
                button.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.button == 0 && Ready)
                        Choose(index);
                });
                _choices.Add(button);
            }
            HighlightChoice(selected);
            UpdateHints();
        }

        private static bool MouseMoved(PointerMoveEvent e) =>
            e.pointerType == UnityEngine.UIElements.PointerType.mouse && e.pressedButtons == 0 && e.deltaPosition.sqrMagnitude > 0;

        private void HighlightChoice(int index, bool scroll = true)
        {
            _choice = Mathf.Clamp(index, 0, _choices.childCount - 1);
            for (int i = 0; i < _choices.childCount; i++)
                _choices[i].EnableInClassList("selected", _choice == i);
            if (scroll)
                Reveal(_choices, _choices[_choice]);
        }

        private void Choose(int index)
        {
            var select = _onChoice;
            Dismiss();
            if (select != null)
                select(index);
            else
                Apply(index);
        }

        private void Dismiss()
        {
            _overlay.RemoveFromHierarchy();
            _overlay = _choices = null;
            _onChoice = null;
            ResetInput();
            UpdateHints();
        }
    }
}
