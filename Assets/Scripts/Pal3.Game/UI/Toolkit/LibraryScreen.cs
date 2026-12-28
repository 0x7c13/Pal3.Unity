// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using System;
    using System.Collections.Generic;
    using Input;
    using Settings;
    using UnityEngine;
    using UnityEngine.UIElements;
    using UnityEngine.InputSystem;

    internal enum LibraryPreview
    {
        Auto, Movie, Music, Text, Panel
    }

    // Media, import and editor pages share selection, paging and the detail pane.
    internal sealed class LibraryPage
    {
        internal sealed class Entry
        {
            internal string Name;
            internal string Value;
            internal string Detail;
            internal string Verb;
            internal Action Open;
            internal Func<Sprite> Icon;
            internal Func<Texture> Picture;
            internal bool DeferPicture;
            internal Func<System.Threading.Tasks.Task<Texture>> DisplayPicture;
            internal Func<string> Read;
            internal bool Danger;
            internal bool ValueOnly;
            internal bool Crop;
            internal float PortraitHeight;
        }

        internal readonly string Title;
        internal readonly Action Back;
        internal readonly List<Entry> Rows = new();
        internal readonly List<Entry> Tools = new();
        internal string[] Tabs;
        internal int Tab;
        internal Action<int> Switch;
        internal int Index;
        internal string Status;
        internal string Description;
        internal Action<int> Selected;
        internal Action Release;
        internal Action ReleasePictures;
        internal Action<LibraryScreen> Tick;
        internal bool FocusTools;
        internal bool PreviewFirst;
        internal LibraryPreview Preview;
        internal bool Fullscreen;
        internal bool RichText;
        internal bool Keypad;
        internal bool Dialog;
        internal string Illustration;

        internal LibraryPage(string title, Action back)
        {
            Title = title;
            Back = back;
        }

        internal Entry Add(string name, string value, Action open, string detail = null, string verb = null)
        {
            var row = new Entry { Name = name, Value = value, Open = open, Detail = detail, Verb = verb };
            Rows.Add(row);
            return row;
        }

        internal void Tool(string label, Action action) => Tools.Add(new Entry { Name = label, Open = action });
    }

    internal sealed class LibraryScreen : MenuPage
    {
        private enum Command
        {
            Back, Previous, Next, Open, Close
        }

        private LibraryPage _data;
        private bool _traditional;

        private string T(string zh, string tw) => _traditional ? tw : zh;

        private Rect _safe;
        private Rect _preview;
        private Rect _footer;
        private VisualElement _detail;
        private VisualElement _hints;
        private ScrollView _reading;

        private LibraryPage.Entry _previewed;

        internal Texture VisiblePicture => _detail?.Q<Image>()?.image;

        private readonly List<VisualElement> _buttons = new();
        private MenuPrompts _prompts;
        private int _start;
        private int _capacity;
        private int _focus;
        private float _enterAt;
        private int _swipe;
        private bool _large;
        private bool _reader;

        private LibraryPage.Entry Current => _data.Index >= _data.Rows.Count ? null : _data.Rows[_data.Index];

        protected override bool UsesRightStick => !_reader && !_large && _data is { Dialog: false } &&
            _reading?.verticalScroller.highValue > 0;

        protected override bool HorizontalNavigation => true;
        protected override bool TabNavigation => !_large && !_reader && _data.Switch != null;
        protected override bool HasShortcut => !_large && !_reader && _data.Tools.Count > 0;

        internal static LibraryScreen Create(Transform owner, InputManager input, InputPromptStyle preference,
            Func<bool> canUse, bool rose, LibraryPage data, Color? background = null, bool traditional = false) =>
            Open<LibraryScreen>(owner, "Library", input, preference, canUse, s =>
            {
                s._traditional = traditional;
                s.InitPage(rose);
                if (background is Color color)
                {
                    s.Root.style.backgroundColor = color;
                    s.Root.Q("veil").RemoveFromHierarchy();
                    s.Root.Q("glints").RemoveFromHierarchy();
                }
                else
                {
                    var backdrop = s.Root.Q<Image>("landscape");
                    backdrop.image = Load<Texture2D>("UI/Options/" + (rose ? "Spring" : "Tower"));
                    backdrop.scaleMode = ScaleMode.ScaleAndCrop;
                }
                s.Root.RegisterCallback<WheelEvent>(s.Wheel);
                s.Show(data);
            });

        internal void Show(LibraryPage data)
        {
            ResetInput();
            ReleaseResources();
            _data = data;
            Root.Q<Image>("landscape").style.opacity = data.Preview is LibraryPreview.Text or LibraryPreview.Music ? 0 : .58f;
            _previewed = null;
            _focus = _data.Index = Mathf.Clamp(data.Index, 0, Mathf.Max(0, data.Rows.Count - 1));
            if (data.Keypad)
                _focus = data.Index = data.Rows.Count + data.Tools.Count - 1;
            _reader = _large = false;
            Layout();
        }

        internal LibraryPage CurrentPage => _data;

        internal bool Displays(LibraryPage data) => _data == data;

        internal void RefreshRow(int index)
        {
            var entry = _data.Rows[index];
            var button = _buttons.Find(b => b.userData == entry);
            if (button == null)
                return;
            button.Q<Label>("value").text = entry.Value;
            if (Current == entry)
                Detail();
        }

        internal void SetStatus(string value)
        {
            _data.Status = value;
            if (_page.Q<Label>("status") is { } label)
                label.text = value;
        }

        internal void Back()
        {
            if (_large || _reader)
            {
                _large = _reader = false;
                ResetNavigation();
                Layout();
            }
            else
                _data.Back?.Invoke();
        }

        protected override void ReleaseResources()
        {
            _data?.ReleasePictures?.Invoke();
            _data?.Release?.Invoke();
        }

        protected override bool AcceptsPointer(VisualElement target) =>
            target.enabledInHierarchy && target.userData is LibraryPage.Entry or Command or int;

        protected override bool CanDrag(VisualElement target) => _large || target.ClassListContains("row") || IsValueTarget(target);

        protected override void OnDrag(VisualElement target, Vector2 origin, Vector2 position)
        {
            float delta = _large ? origin.x - position.x : origin.y - position.y;
            int rows = _large ? 1 : Mathf.Max(1, Mathf.RoundToInt(Mathf.Abs(delta) / target.layout.height));
            _swipe = Mathf.Abs(delta) <= Mathf.Max(18, _unit) ? 0 : delta > 0 ? rows : -rows;
        }

        protected override void EndDrag(Vector2? drop)
        {
            int delta = _swipe;
            _swipe = 0;
            if (drop.HasValue && delta != 0)
                Focus(Mathf.Clamp(_data.Index + delta, 0, _data.Rows.Count - 1));
        }

        private void Wheel(WheelEvent e)
        {
            if (_reader || _data.Dialog || _data.Keypad || _reading != null && _reading.worldBound.Contains(e.mousePosition))
                return;
            if (TakeWheelStep(e, .09f))
                Step(e.delta.y > 0 ? 1 : -1);
        }

        protected override void OnResume()
        {
            if (VisiblePicture is RenderTexture preview && preview != null && !preview.IsCreated())
                Detail();
        }

        protected override void OnFrame()
        {
            if (_safe != SafeArea(GameViewport.Bounds, Screen.width, Screen.height))
            {
                ResetInput();
                Layout();
            }
            if (_detail != null && _enterAt >= 0)
            {
                float t = Mathf.Clamp01((Time.unscaledTime - _enterAt) / .18f);
                float offset = (1 - t) * (1 - t);
                _detail.style.opacity = 1 - .55f * offset;
                _detail.style.translate = new Translate(0, _unit * .5f * offset);
                if (t >= 1)
                    _enterAt = -1;
            }
            if (Ready && UsesRightStick)
            {
                if (Keyboard.current is { enabled: true } keys && (keys.pageUpKey.wasPressedThisFrame || keys.pageDownKey.wasPressedThisFrame))
                {
                    ChangeDevice(keys);
                    _reading.verticalScroller.value += (keys.pageDownKey.wasPressedThisFrame ? 1 : -1) * _reading.contentViewport.layout.height * .85f;
                }
                else if (Gamepad.current is { enabled: true } pad && pad.rightStick.ReadValue() is { y: not 0 } stick)
                {
                    ChangeDevice(pad);
                    _reading.verticalScroller.value -= stick.y * _unit * 20 * Time.unscaledDeltaTime;
                }
            }
            if (Ready)
                _data.Tick?.Invoke(this);
        }

        private void Step(int delta)
        {
            int count = _data.Rows.Count + (_large ? 0 : _data.Tools.Count);
            if (count == 0)
                return;
            Focus(Mathf.Clamp(_focus + delta, 0, count - 1));
        }

        private void SwitchTab(int step)
        {
            int count = _data.Tabs.Length;
            _data.Switch((_data.Tab + step + count) % count);
        }

        private bool CanTurn(int delta) => _large
            ? (uint)(_data.Index + delta) < _data.Rows.Count
            : (uint)(_start + delta * _capacity) < _data.Rows.Count;

        private void Turn(int delta, bool arrow = false)
        {
            if (_large || _data.Dialog || !arrow && _focus >= _data.Rows.Count)
                Step(delta);
            else if (CanTurn(delta))
                Focus(Mathf.Min(_data.Index + delta * _capacity, _data.Rows.Count - 1));
        }

        private void Focus(int index)
        {
            if (_focus == index)
                return;
            _focus = index;
            _previewed = null;
            if (_data.Keypad || _data.Dialog)
                _data.Index = index;
            else if (index < _data.Rows.Count && index != _data.Index)
            {
                _data.Index = index;
                _data.Selected?.Invoke(index);
                if (_large || index < _start || index >= _start + _capacity)
                {
                    Layout();
                    return;
                }
                Detail();
            }
            Highlight();
        }

        private void Highlight()
        {
            foreach (var button in _buttons)
            {
                var entry = (LibraryPage.Entry)button.userData;
                bool active = _focus < _data.Rows.Count ? entry == Current :
                    entry == _data.Tools[_focus - _data.Rows.Count];
                Feedback.Select(button, active, "selected");
            }
        }

        protected override void OnCommand(MenuCommand command, VisualElement target)
        {
            if (_data.FocusTools && _data.Rows.Count > 0)
            {
                bool inTools = _focus >= _data.Rows.Count;
                if (command == MenuCommand.Shortcut || !inTools && UsingJoystick && command == MenuCommand.Right)
                {
                    Focus(inTools ? _data.Index : _data.Rows.Count);
                    return;
                }
                if (inTools && (command is MenuCommand.Back or MenuCommand.Previous or MenuCommand.Next ||
                    command == MenuCommand.Left && _focus == _data.Rows.Count))
                {
                    Focus(_data.Index);
                    return;
                }
            }
            if (command == MenuCommand.Back)
            {
                Back();
                return;
            }
            object id = target?.userData;
            if (command == MenuCommand.Point)
            {
                // A touch can become a swipe. Activate selects the tapped row on release.
                if (!PointerPressed && !_large && !_reader && !_data.Dialog && !_data.PreviewFirst && id is LibraryPage.Entry row)
                {
                    int index = _data.Rows.IndexOf(row);
                    if (index >= 0)
                        Focus(index);
                }
                return;
            }
            if (_data.Keypad && command is MenuCommand.Previous or MenuCommand.Next or MenuCommand.Left or MenuCommand.Right)
            {
                Step(command switch
                {
                    MenuCommand.Left => -1,
                    MenuCommand.Right => 1,
                    MenuCommand.Next => 3,
                    _ => -3
                });
                return;
            }
            bool scrollDialog = _data.Dialog && command is MenuCommand.Previous or MenuCommand.Next &&
                _reading?.verticalScroller.highValue > 0;
            if (scrollDialog || _reader && command is MenuCommand.Previous or MenuCommand.Next or MenuCommand.Left or MenuCommand.Right)
            {
                _reading.scrollOffset += Vector2.up * (command is MenuCommand.Next or MenuCommand.Right ? 1 : -1) * _unit * 4;
                return;
            }
            switch (command)
            {
                case MenuCommand.Previous:
                case MenuCommand.Next:
                    int direction = command == MenuCommand.Next ? 1 : -1;
                    if (HasShortcut && !_data.Dialog && _data.Rows.Count > 0)
                    {
                        int count = _data.Rows.Count + _data.Tools.Count;
                        Focus((_focus + direction + count) % count);
                    }
                    else
                        Step(direction);
                    break;
                case MenuCommand.Left:
                case MenuCommand.Right:
                    int step = command == MenuCommand.Right ? 1 : -1;
                    if (UsingJoystick && TabNavigation && !CanTurn(step))
                        SwitchTab(step);
                    else
                        Turn(step);
                    break;
                case MenuCommand.PreviousTab:
                case MenuCommand.NextTab:
                    SwitchTab(command == MenuCommand.NextTab ? 1 : -1);
                    break;
                case MenuCommand.Shortcut:
                    _data.Tools[0].Open?.Invoke();
                    break;
                case MenuCommand.Confirm:
                    Activate(target);
                    break;
            }
        }

        private void Activate(VisualElement target)
        {
            object id = target?.userData;
            if (id is Command.Back or Command.Close || id == null && (_reader || _large))
                Back();
            else if (id is Command.Previous or Command.Next)
                Turn(id is Command.Next ? 1 : -1, true);
            else if (id is int tab)
            {
                if (tab != _data.Tab)
                    _data.Switch(tab);
            }
            else
            {
                var entry = id as LibraryPage.Entry ?? (_focus < _data.Rows.Count || id is Command.Open
                    ? Current : _focus - _data.Rows.Count < _data.Tools.Count ? _data.Tools[_focus - _data.Rows.Count] : null);
                if (entry == null)
                    return;
                if (id is LibraryPage.Entry row)
                {
                    int index = _data.Rows.IndexOf(row);
                    if (index >= 0)
                    {
                        Focus(index);
                        if (row.ValueOnly && !IsValueTarget(target))
                            return;
                        // Repeated taps on a save row must never open the delete dialog.
                        if (!row.ValueOnly && _data.PreviewFirst && (row.Danger || row != _previewed))
                        {
                            _previewed = row;
                            return;
                        }
                    }
                }
                if (entry.Open != null)
                    entry.Open();
                else if (entry.Read != null || _data.Fullscreen && (entry.Icon != null || entry.Picture != null))
                {
                    _reader = entry.Read != null;
                    _large = !_reader;
                    ResetNavigation();
                    Layout();
                }
            }
        }

        private void Layout()
        {
            _safe = SafeArea(GameViewport.Bounds, Screen.width, Screen.height);
            _buttons.Clear();
            _page.Clear();
            // Retain only the current gallery page across fullscreen and layout changes.
            if (_large && (_data.Index < _start || _data.Index >= _start + _capacity))
            {
                _data.ReleasePictures?.Invoke();
                _start = _data.Index / _capacity * _capacity;
            }
            _detail = _hints = null;
            _reading = null;
            bool tall = _safe.height > _safe.width;
            float w = Mathf.Min(_safe.width * (tall ? .92f : .89f), _safe.height * 1.7f);
            float h = _safe.height * .91f;
            float u = _unit = Mathf.Min(w / (tall ? 29 : 59), h / (tall ? 50 : 35));
            float x = _safe.center.x - w / 2;
            float y = _safe.center.y - h / 2;
            float line = Mathf.Max(44, 3 * u);
            DragThreshold = Mathf.Max(10, .65f * u);
            if (_data.Dialog || _data.Rows.Count == 0 && _data.Tools.Count == 0 && _data.Tabs is not { Length: > 0 })
            {
                Dialog(x, y, w, h, line, tall);
                return;
            }
            if (_large)
            {
                var black = HitBox(_page, new Rect(0, 0, Screen.width, Screen.height), Command.Close, style: null);
                black.style.backgroundColor = (Color)new Color32(5, 9, 17, 255);
                Picture(black, Current, _safe);
                BackButton(new Rect(x, y, w, line), line, y + line / 2, Command.Close);
                Arrow(x, _safe.center.y, -1);
                Arrow(x + w - line, _safe.center.y, 1);
                return;
            }
            BackButton(new Rect(x, y, w, line), line, y + line / 2, Command.Back);
            Text(_page, _data.Title, new Rect(x + line + u * .55f, y, w - line - u, line), 1.46f);
            if (_data.Tabs is { Length: > 0 } tabs && !_reader)
            {
                if (tall)
                    y += line;
                float area = tall ? w : .69f * w;
                float step = area / tabs.Length;
                for (int i = 0; i < tabs.Length; i++)
                {
                    bool active = i == _data.Tab;
                    var tab = TabButton(_page, new Rect(x + w - area + step * i, y, step, line), i, active);
                    Text(tab, tabs[i], new Rect(0, 0, step, line), tall ? .94f : 1.06f, active ? "gold" : "muted", TextAnchor.MiddleCenter);
                    if (active)
                    {
                        Box(tab, new Rect(step * .14f, line - 2, step * .72f, 3), "underline");
                        var diamond = Box(tab, new Rect(step * .5f - .21f * u, line - .21f * u, .42f * u, .42f * u), "underline");
                        diamond.style.rotate = new Rotate(new Angle(45));
                    }
                }
            }
            y += line;
            Box(_page, new Rect(x, y, w, 1), "line");
            y += u * 1.35f;
            float end = _safe.center.y + h / 2;
            _footer = new Rect(x, end - line, w, line);
            Box(_page, new Rect(x, _footer.y, w, 1), "line");
            bool footerTool = !_reader && _data.Preview == LibraryPreview.Movie && _data.Tools.Count == 1;
            float toolWidth = (tall ? 11 : 10) * u;
            if (footerTool)
                _footer.width -= toolWidth + .6f * u;
            _hints = Box(_page, _footer);
            Hints();
            float bottom = _footer.y - u;
            if (!_reader && _data.Tools.Count > 0)
            {
                float width = Mathf.Min(toolWidth, w / _data.Tools.Count);
                float left = x + w - width * _data.Tools.Count;
                float toolY = footerTool ? _footer.y + .45f * u : bottom - line;
                for (int i = 0; i < _data.Tools.Count; i++)
                {
                    var action = _data.Tools[i];
                    var hit = HitBox(_page, new Rect(left + i * width + .2f * u, toolY, width - .4f * u, line), action);
                    hit.AddToClassList("tool");
                    _buttons.Add(hit);
                    Text(hit, action.Name, new Rect(0, 0, width - .4f * u, line), .93f, null, TextAnchor.MiddleCenter);
                }
                if (!footerTool)
                    bottom = toolY - .8f * u;
            }
            float body = bottom - y;
            if (_data.Keypad)
            {
                Keypad(x, y, w, body, tall);
                return;
            }
            if (_reader)
            {
                _preview = new Rect(x, y, w, body);
                Detail();
                return;
            }
            float list = tall ? w : w * .41f;
            float space = tall ? body * .52f : body;
            _preview = tall ? new Rect(x, y, w, body - space - u) : new Rect(x + list + w * .05f, y, w * .54f, body);
            if (tall)
                y = bottom - space;
            int entries = _data.Rows.Count;
            int capacity = Mathf.Clamp((int)((space - line) / Mathf.Max(44, 3.45f * u)), 1, 8);
            int start = _data.Index / capacity * capacity;
            if (_start != start || _capacity != capacity)
                _data.ReleasePictures?.Invoke();
            _capacity = capacity;
            _start = start;
            float row = Mathf.Min(4.6f * u, (space - line) / Mathf.Min(_capacity, Mathf.Max(4, entries)));
            float statusWidth = entries > _capacity ? list - line * 3.7f : list;
            Text(_page, _data.Status, new Rect(x, y, statusWidth, line), .93f, "muted").name = "status";
            if (entries > _capacity)
            {
                Arrow(x + list - line * 3.6f, y + line / 2, -1);
                Arrow(x + list - line, y + line / 2, 1);
                Text(_page, $"{_start / _capacity + 1} / {(entries + _capacity - 1) / _capacity}",
                    new Rect(x + list - line * 2.6f, y, line * 1.6f, line), .89f, "muted", TextAnchor.MiddleCenter);
            }
            y += line;
            Box(_page, new Rect(x, y, list, 1), "line");
            for (int i = _start; i < Mathf.Min(entries, _start + _capacity); i++)
                Row(_data.Rows[i], i, new Rect(x, y + row * (i - _start), list, row));
            Highlight();
            Detail();
        }

        private void Dialog(float x, float y, float w, float h, float line, bool tall)
        {
            float u = _unit;
            if (_data.Back != null)
                BackButton(new Rect(x, y, w, line), line, y + line / 2, Command.Back);
            float width = Mathf.Min(w, u * 32);
            float height = Mathf.Min(h - line * 2, u * (tall ? 24 : 19));
            float left = x + (w - width) * .5f;
            float top = y + (h - height) * .5f;
            bool textOnly = _data.Preview is LibraryPreview.Text or LibraryPreview.Panel;
            if (!textOnly)
                Landscape(_page, new Rect(left, top - u * 2, width, height * .49f));
            float heading = top + height * (textOnly ? .32f : .41f);
            Text(_page, _data.Title, new Rect(left, heading, width, line), 1.44f, "gold", TextAnchor.MiddleCenter);
            float textY = heading + line + .42f * u;
            float bottom = top + height;
            bool actions = _data.Rows.Count > 0;
            ReadingArea(_page, new Rect(left, textY, width, bottom - textY - u * .8f), _data.Description, true);
            if (!actions)
                return;
            float step = Mathf.Min(width / _data.Rows.Count, u * 13);
            float start = _safe.center.x - step * _data.Rows.Count * .5f;
            for (int i = 0; i < _data.Rows.Count; i++)
            {
                var entry = _data.Rows[i];
                var button = HitBox(_page, new Rect(start + i * step + .4f * u, bottom, step - .8f * u, line), entry);
                button.AddToClassList("tool");
                if (entry.Danger)
                    button.AddToClassList("danger");
                _buttons.Add(button);
                Text(button, entry.Name, new Rect(0, 0, step - .8f * u, line), 1.05f, null, TextAnchor.MiddleCenter);
            }
            Highlight();
        }

        internal void UpdateKeypad()
        {
            _page.Q<Label>("number").text = _data.Status;
            _page.Q<Label>("range").text = _data.Description;
        }

        private void Keypad(float x, float y, float w, float h, bool tall)
        {
            var u = _unit;
            float width = tall ? w : w * .46f;
            float area = tall ? h * .29f : h;
            float start = tall ? y : y + h * .18f;
            Text(_page, _data.Status, new Rect(x, start, width, u * 3.4f), 1.65f, "gold").name = "number";
            var description = Text(_page, _data.Description, new Rect(x, start + u * 3.5f, width,
                area * (tall ? 1 : .72f) - u * 3.5f), .96f, "muted", TextAnchor.UpperLeft);
            description.name = "range";
            description.style.whiteSpace = WhiteSpace.Normal;
            float key = width / 3;
            float step = Mathf.Min(u * 4, (tall ? h - area : h) * 3 / _data.Rows.Count);
            float top = tall ? y + area : y;
            for (int i = 0; i < _data.Rows.Count; i++)
            {
                var entry = _data.Rows[i];
                var rect = new Rect(x + w - width + i % 3 * key, top + i / 3 * step, key - .4f * u, step - .36f * u);
                var hit = HitBox(_page, rect, entry);
                hit.AddToClassList("tool");
                _buttons.Add(hit);
                Text(hit, entry.Name, new Rect(Vector2.zero, rect.size), i < 12 ? 1.16f : .98f,
                    i < 12 ? null : "muted", TextAnchor.MiddleCenter);
            }
            Highlight();
        }

        private void Arrow(float x, float cy, int direction)
        {
            float side = Mathf.Max(44, 3 * _unit);
            var button = HitBox(_page, new Rect(x, cy - side / 2, side, side), direction < 0 ? Command.Previous : Command.Next);
            if (!CanTurn(direction))
            {
                button.SetEnabled(false);
                button.style.opacity = .38f;
            }
            Text(button, direction < 0 ? "〈" : "〉", new Rect(0, 0, side, side), 1.25f, "gold", TextAnchor.MiddleCenter);
        }

        private void Row(LibraryPage.Entry entry, int index, Rect rect)
        {
            float u = _unit;
            var hit = HitBox(_page, rect, entry);
            hit.AddToClassList("row");
            _buttons.Add(hit);
            float w = rect.width;
            float h = rect.height;
            Box(hit, new Rect(0, h, w, 1), "line");
            Box(hit, new Rect(0, 0, w, h), "wash").generateVisualContent += MenuArt.DrawFocus;
            float size = Mathf.Min(2.36f * u, h * .78f);
            Box(hit, new Rect(1.65f * u - size / 2, (h - size) / 2, size, size), "dial").generateVisualContent += MenuArt.DrawDial;
            Text(hit, (index + 1).ToString("00"), new Rect(0, 0, 3.3f * u, h), .84f, "muted", TextAnchor.MiddleCenter);
            float left = u * 3.45f;
            if (entry.Icon?.Invoke() is { } sprite)
            {
                Add(hit, new Image { sprite = sprite, scaleMode = ScaleMode.ScaleToFit }, new Rect(left, h * .1f, h * .95f, h * .8f));
                left += h * .95f + .55f * u;
            }
            float value = entry.Value is "读取中…" or "讀取中…" ? w * .4f : string.IsNullOrEmpty(entry.Value) ? 1.6f * u : Mathf.Min(w * .4f, (entry.Value.Length + 1.5f) * u);
            Text(hit, entry.Name, new Rect(left, 0, w - left - value - .4f * u, h), 1.08f, "word");
            Text(hit, entry.Value ?? (entry.Open != null ? "›" : ""), new Rect(w - value, 0, value - u * .6f, h),
                .91f, entry.Danger ? "warning" : "muted", TextAnchor.MiddleRight).name = "value";
            if (entry.ValueOnly)
                ValueTarget(hit, new Rect(w - value, 0, value, h));
        }

        private bool Picture(VisualElement parent, LibraryPage.Entry entry, Rect rect)
        {
            if (entry?.Picture?.Invoke() is { } texture)
            {
                var image = Add(parent, new Image { image = texture, scaleMode = entry.Crop ? ScaleMode.ScaleAndCrop : ScaleMode.ScaleToFit }, rect);
                if (entry.PortraitHeight > 0)
                    image.uv = new Rect(0, 0, 1, entry.PortraitHeight);
                if (entry.DisplayPicture != null)
                    image.schedule.Execute(async () =>
                    {
                        var full = await entry.DisplayPicture();
                        if (full != null && image.panel != null)
                            image.image = full;
                    }).StartingIn(PreviewDelayMs);
            }
            else if (entry?.Icon?.Invoke() is { } sprite)
                Add(parent, new Image { sprite = sprite, scaleMode = ScaleMode.ScaleToFit }, rect);
            else if (_data.Illustration != null)
                Add(parent, new Image { image = Load<Texture2D>("UI/Options/" + _data.Illustration), scaleMode = ScaleMode.ScaleAndCrop }, rect);
            else
                return false;
            return true;
        }

        private void DrawPicture(VisualElement frame, LibraryPage.Entry item, float pad, float width, float height)
        {
            if (!Picture(frame, item, new Rect(pad, pad, width - 2 * pad, height - 2 * pad)))
            {
                Landscape(frame, new Rect(0, 0, width, height));
                return;
            }
            frame.AddToClassList("frame");
            frame.generateVisualContent += DrawCorners;
        }

        private void Detail()
        {
            _detail?.RemoveFromHierarchy();
            _detail = Box(_page, _preview);
            _reading = null;
            _enterAt = Time.unscaledTime;
            var item = Current;
            float w = _preview.width;
            float h = _preview.height;
            float u = _unit;
            string body = item?.Read?.Invoke() ?? item?.Detail ?? _data.Description;
            bool open = item != null && (item.Open != null || item.Read != null || _data.Fullscreen);
            bool art = item?.Picture != null || item?.Icon != null || _data.Illustration != null;
            bool text = _data.Preview is LibraryPreview.Text or LibraryPreview.Panel;
            float height = _reader || text ? 0 : !art ? Mathf.Min(w * .33f, h * .39f) : Mathf.Min(w * .66f, h * (string.IsNullOrEmpty(body) ? .81f : .64f));
            if (_data.Illustration != null && !string.IsNullOrEmpty(body))
                height = Mathf.Min(height, h * .52f);
            if (_reader && art && !text)
                height = Mathf.Min(h * .43f, w * .55f);
            float line = Mathf.Max(44, 2.56f * u);
            float remaining = h - line - u * (string.IsNullOrEmpty(body) ? 1.17f : 3.9f);
            height = remaining > 12 ? Mathf.Min(height, remaining) : 0;
            float inset = _data.Preview is LibraryPreview.Movie or LibraryPreview.Music ? Mathf.Max(0, remaining - height) * .5f : 0;
            if (height > 0)
            {
                var bounds = new Rect(0, inset, w, height);
                var frame = !_reader && open && !item.Danger && !item.ValueOnly && _data.Illustration == null
                    ? HitBox(_detail, bounds, Command.Open) : Box(_detail, bounds);
                float pad = item?.PortraitHeight > 0 ? 1 : item?.Crop == true || _data.Illustration != null ? 6 : Mathf.Min(.72f * u, height * .08f);
                if (_data.Preview == LibraryPreview.Music)
                    frame.generateVisualContent += DrawMusic;
                else if (item?.DeferPicture == true)
                    // Changing selection detaches the frame and cancels its pending model render.
                    frame.schedule.Execute(() => DrawPicture(frame, item, pad, w, height)).StartingIn(PreviewDelayMs);
                else
                    DrawPicture(frame, item, pad, w, height);
            }
            float y = inset + (height > 0 ? height + .62f * u : 0);
            float action = open && !_reader ? Mathf.Min(w * .43f, Mathf.Max(6, (item.Verb?.Length ?? 2) + 2) * u) : 0;
            var title = Text(_detail, item?.Name ?? _data.Title, new Rect(0, y, w - action - u * .4f, line), 1.29f, "gold");
            if (item?.Danger == true)
                title.AddToClassList("warning");
            if (action > 0)
            {
                var hit = HitBox(_detail, new Rect(w - action, y, action, line), Command.Open);
                hit.AddToClassList("tool");
                hit.AddToClassList(item.Danger ? "danger" : "selected");
                Text(hit, item.Verb ?? (item.Read != null ? T("阅读", "閱讀") : _data.Fullscreen ? T("全屏鉴赏", "全屏鑒賞") : T("确认", "確認")),
                    new Rect(0, 0, action, line), 1, null, TextAnchor.MiddleCenter);
            }
            y += line + .55f * u;
            if (string.IsNullOrEmpty(body) || y >= h)
                return;
            Rect area = new(0, y, w, h - y);
            if (_data.Preview == LibraryPreview.Panel)
            {
                Box(_detail, area, "frame").generateVisualContent += DrawCorners;
                float insetText = Mathf.Min(1.45f * u, area.height * .09f);
                area = new Rect(insetText, y + insetText, w - 2 * insetText, area.height - 2 * insetText);
            }
            ReadingArea(_detail, area, body);
        }

        private static void DrawMusic(MeshGenerationContext context)
        {
            var p = context.painter2D;
            Rect area = context.visualElement.contentRect;
            Vector2 center = area.center;
            float r = Mathf.Min(area.height * .36f, area.width * .12f);
            var gold = new Color32(255, 224, 163, 255);
            var accent = MenuArt.Accent(Field.FieldHud.Palette);
            p.lineCap = LineCap.Round;
            p.lineWidth = Mathf.Max(1, area.width / 250);
            for (int i = 0; i < 36; i++)
            {
                float t = i / 36f;
                float x = Mathf.Lerp(r * 1.22f, area.width * .49f, t);
                float amplitude = Mathf.Abs(Mathf.Sin(i * .47f) * Mathf.Cos(i * .19f));
                float h = r * (.04f + amplitude * (1 - t) * .74f);
                p.strokeColor = Color.Lerp(gold, accent, t) * new Color(1, 1, 1, 1 - t);
                p.BeginPath();
                for (int side = -1; side <= 1; side += 2)
                {
                    p.MoveTo(center + new Vector2(side * x, -h));
                    p.LineTo(center + new Vector2(side * x, h));
                }
                p.Stroke();
            }
            p.lineWidth = Mathf.Max(1, r * .018f);
            p.strokeColor = gold;
            p.BeginPath();
            p.Arc(center, r, 0, 360);
            p.Stroke();
            p.lineWidth = r * .07f;
            p.BeginPath();
            p.MoveTo(center + new Vector2(-.22f, .37f) * r);
            p.LineTo(center + new Vector2(-.22f, -.35f) * r);
            p.LineTo(center + new Vector2(.42f, -.53f) * r);
            p.LineTo(center + new Vector2(.42f, .19f) * r);
            p.Stroke();
            p.fillColor = gold;
            for (int i = 0; i < 2; i++)
            {
                p.BeginPath();
                p.Arc(center + new Vector2(-.36f + .64f * i, .37f - .18f * i) * r, .174f * r, 0, 360);
                p.Fill();
            }
        }

        private void ReadingArea(VisualElement parent, Rect area, string body, bool centered = false)
        {
            _reading = Add(parent, SmoothScroll(new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden }), area);
            _reading.pickingMode = PickingMode.Position;
            _reading.verticalScroller.lowButton.style.display = DisplayStyle.None;
            _reading.verticalScroller.highButton.style.display = DisplayStyle.None;
            var label = new GameLabel(body) { enableRichText = _data.RichText };
            label.AddToClassList("muted");
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.fontSize = Mathf.Round(_unit * (_reader ? 1.13f : .98f));
            label.style.unityTextAlign = centered ? TextAnchor.UpperCenter : TextAnchor.UpperLeft;
            label.style.flexShrink = 0;
            _reading.Add(label);
            label.RegisterCallback<GeometryChangedEvent>(_ => Hints());
        }

        protected override void OnPrompts(MenuPrompts prompts)
        {
            _prompts = prompts;
            Hints();
        }

        private void Hints()
        {
            if (_hints == null)
                return;
            _hints.Clear();
            if (_prompts.Mode is MenuDevice.Pointer or MenuDevice.Touch)
                return;
            bool pad = _prompts.Mode == MenuDevice.Gamepad;
            float x = 0;
            void Hint(string key, string text)
            {
                if (string.IsNullOrEmpty(key))
                    return;
                float w = Mathf.Max(2, key.Length * .6f + 1) * _unit;
                float label = Mathf.Max(3, text.Length + 1) * _unit;
                if (x + w + label + _unit * .42f > _footer.width)
                    return;
                Text(_hints, key, new Rect(x, (_footer.height - 1.42f * _unit) / 2, w, 1.42f * _unit), .81f, "key", TextAnchor.MiddleCenter);
                x += w + _unit * .42f;
                Text(_hints, text, new Rect(x, 0, label, _footer.height), .88f, "muted");
                x += label;
            }
            Hint(pad ? "↕" : "↑ ↓", _reader ? T("滚动", "滾動") : T("选择", "選擇"));
            if (!_reader)
                Hint(_prompts.Confirm, T("确认", "確認"));
            Hint(_prompts.Back, "返回");
            if (UsesRightStick && !_prompts.JoystickHints)
                Hint(pad ? "RS" : "PgUp/Dn", T("滚动详情", "滾動詳情"));
            if (TabNavigation)
                Hint(_prompts.JoystickHints ? "← →" : pad ? _prompts.LeftShoulder + " " + _prompts.RightShoulder : "Q E", T("切页", "切頁"));
            if (HasShortcut && !_data.Keypad)
            {
                bool tools = _data.FocusTools && _data.Rows.Count > 0;
                Hint(tools && _prompts.JoystickHints ? "→" : _prompts.Shortcut, tools ? "工具" : _data.Tools[0].Name);
            }
        }
    }
}
