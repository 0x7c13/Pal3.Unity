// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Saves
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using UI.Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;

    internal sealed partial class SaveEditor
    {
        private sealed class EditorPage
        {
            internal string Title;
            internal Action Build;
            internal string Query = "";
            internal int Focus;
            internal bool Actor;
            internal bool Search;
            internal bool Choice;
            internal Action Batch;

            internal bool Matches(string label) => string.IsNullOrEmpty(Query) || label.Contains(Query, StringComparison.OrdinalIgnoreCase);
        }

        private readonly List<(string Label, string Value, Action Action, int Item, bool Toggle)> _editRows = new();
        private string _editHint;

        private void EditorPush(string title, Action build, bool actor = false, bool search = false, bool choice = false)
        {
            _editorPages.Push(new EditorPage { Title = title, Build = build, Actor = actor, Search = search, Choice = choice });
            DrawEditor();
        }

        private void EditorLink(string label, string value, Action action, int item = 0, bool toggle = false) =>
            _editRows.Add((label, value, action, item, toggle));

        private void EditorSection(string title, string value, Action build, bool actor = false, bool search = false) =>
            EditorLink(title, value, () => EditorPush(title, build, actor, search));

        private void EditorChange(string description, Action action, bool back = false)
        {
            try
            {
                _editDraft.Change(description, action);
            }
            catch (Exception error)
            {
                _menu.LibraryMessage("未修改", error.GetBaseException().Message, DrawEditor);
                return;
            }
            if (back)
                EditorBack();
            else
                DrawEditor();
        }

        private string EditorTarget(string label)
        {
            return _editorPages.Peek().Actor ? $"{_progress.GetName(_editActor)} · {label}" : label;
        }

        private void EditorToggle(string label, bool on, Action<bool> set)
        {
            string target = EditorTarget(label);
            EditorLink(label, on ? "已开启" : "关闭", () =>
                EditorChange(target + (on ? "   开 → 关" : "   关 → 开"), () => set(!on)), toggle: true);
        }

        private void EditorNumber(string label, int value, int max, Action<int> set, int min = 0,
            string hint = null, string display = null, int item = 0, string target = null, Func<int, string> warning = null)
        {
            EditorInteger(label, value, max, n => set((int)n), min, hint, display, item, target,
                warning == null ? null : n => warning((int)n));
        }

        private void EditorInteger(string label, long value, long max, Action<long> set, long min = 0,
            string hint = null, string display = null, int item = 0, string target = null, Func<long, string> warning = null)
        {
            target ??= EditorTarget(label);
            EditorLink(label, display ?? value.ToString(), () =>
                EditorIntegerPad(label, value, min, max, hint, result =>
                {
                    if (result == value)
                    {
                        DrawEditor();
                        return;
                    }

                    string change = $"{target}   {value} → {result}";
                    void Apply() => EditorChange(change, () => set(result));
                    string risk = warning?.Invoke(result);
                    if (risk != null)
                        _menu.ConfirmAction(change + "\n" + risk, "仍然修改", DrawEditor, Apply);
                    else
                        Apply();
                }), item);
        }

        private void EditorChoice(string title, int current, string[] options, Action<int> set)
        {
            string target = EditorTarget(title);
            string before = options.ElementAtOrDefault(current) ?? current.ToString();
            EditorLink(title, before, () => EditorPush(title, () =>
            {
                for (int i = 0; i < options.Length; i++)
                {
                    int index = i;
                    EditorLink(options[i], index == current ? "当前" : "选择",
                        index == current ? EditorBack : () => EditorChange($"{target}   {before} → {options[index]}", () => set(index), true));
                }
            }, choice: true));
        }

        private void DrawEditor()
        {
            EditorPage current = _editorPages.Peek();
            _editRows.Clear();
            _editHint = "选择项目以查看或修改，左右翻页。";
            current.Batch = null;
            current.Build();
            var matches = string.IsNullOrEmpty(current.Query) ? _editRows
                : _editRows.Where(row => current.Matches(row.Label)).ToList();
            var page = new LibraryPage(current.Title, EditorBack)
            {
                Status = $"{_editSource}   ·   改动 {_editDraft.Changes.Count} 次",
                Description = "未找到符合条件的项目。",
                Index = current.Focus,
                Selected = i => current.Focus = i
            };
            if (current.Actor)
            {
                page.Tabs = Enumerable.Range(0, 5).Select(id => _progress.GetName(id)).ToArray();
                page.Tab = _editActor;
                page.Switch = id =>
                {
                    _editActor = id;
                    current.Focus = 0;
                    DrawEditor();
                };
            }
            string location = SceneDisplayName.Get(Editing.City, Editing.Scene);
            foreach (var row in matches)
            {
                var entry = page.Add(row.Label, row.Value, row.Action, $"{row.Value}\n{_editHint}\n{location}   ·   原档保留", row.Toggle ? "切换" : "查看");
                entry.ValueOnly = row.Toggle;
                if (current.Build == EditorHome && _draftImage != null)
                {
                    entry.Picture = () => _draftImage;
                    entry.Crop = true;
                }
                else if (row.Item > 0)
                {
                    entry.DeferPicture = true;
                    entry.Picture = () => _menu.TryItemModel(row.Item, out string model, out string skin)
                        ? _menu.MenuAssets.GetItemThumbnail(model, skin) : null;
                }
                else if (current.Actor)
                {
                    entry.Icon = () => _menu.MenuAssets.Get(MainMenu.GetSavePortraitArtPath(_editActor));
                    entry.Picture = () => _menu.PartyPortrait((PlayerActorId)_editActor);
                    entry.PortraitHeight = 1 - (MenuArt.Hairline(MainMenu.Expansion, _editActor) - 24) / 512f;
                }
            }
            if (current.Search)
            {
                page.Tool(current.Query.Length > 0 ? "清除筛选" : "查找", () =>
                {
                    void Search(string query)
                    {
                        current.Query = query;
                        current.Focus = 0;
                        DrawEditor();
                    }
                    if (current.Query.Length > 0)
                        Search("");
                    else
                        EditorPad("查找名称 / 编号", 0, 0, 0, "输入名称或部分编号。", null, Search);
                });
            }
            if (current.Batch != null && matches.Count > 0)
                page.Tool("批量修改", current.Batch);
            if (_editDraft.CanUndo)
            {
                page.Tool("撤销", () =>
                {
                    _editDraft.Undo();
                    if (current.Choice)
                        _editorPages.Pop();
                    DrawEditor();
                });
            }
            if (_editDraft.Changes.Count > 0)
            {
                if (current.Build != EditorLog && !current.Choice)
                    page.Tool("改动记录", () => EditorPush("改动记录", EditorLog));
                page.Tool("另存副本", ConfirmEditorCopy);
            }
            page.Tool("退出编辑", ExitEditor);
            _menu.ShowLibrary(page);
        }

        private void ExitEditor()
        {
            if (_editDraft.Changes.Count == 0)
                _menu.ReturnFromEditor();
            else
                _menu.ConfirmAction("退出修改器并放弃草稿？原存档不会改变。", "放弃修改", DrawEditor, _menu.ReturnFromEditor);
        }

        private void EditorLog()
        {
            _editHint = "最近的修改排在前面，可逐步撤销最近 20 次操作。";
            int index = _editDraft.Changes.Count;
            foreach (string line in _editDraft.Changes.Reverse())
                EditorLink($"第 {index--} 次", line, () => _menu.LibraryMessage("改动详情", line, DrawEditor));
        }

        private sealed class EditorKeys
        {
            internal Action<char> Type;
            private Keyboard _keyboard;
            private TouchScreenKeyboard _touch;

            internal void Listen(bool search)
            {
                _keyboard = Keyboard.current;
                if (_keyboard != null)
                {
                    _keyboard.SetIMEEnabled(search);
                    _keyboard.onTextInput += InputChar;
                }
            }

            internal void TypeName(string text) => _touch = TouchScreenKeyboard.Open(text, TouchScreenKeyboardType.Default);

            internal void Update(LibraryScreen screen)
            {
                if (_touch?.status == TouchScreenKeyboard.Status.Done)
                {
                    Type('\u007f');
                    foreach (char c in _touch.text)
                        InputChar(c);
                    _touch = null;
                }
            }

            private void InputChar(char c)
            {
                if (c == '\b' || !char.IsControl(c) && !char.IsSurrogate(c))
                    Type(c);
            }

            internal void Release()
            {
                if (_keyboard != null)
                {
                    _keyboard.onTextInput -= InputChar;
                    _keyboard.SetIMEEnabled(false);
                }
                if (_touch != null)
                    _touch.active = false;
            }
        }

        private void EditorPad(string title, int value, int min, int max, string hint, Action<int> commit, Action<string> search = null)
        {
            EditorIntegerPad(title, value, min, max, hint, n => commit((int)n), search);
        }

        private void EditorIntegerPad(string title, long value, long min, long max, string hint,
            Action<long> commit, Action<string> search = null)
        {
            bool finding = search != null;
            string buffer = finding ? "" : value.ToString();
            bool replace = true;
            var page = new LibraryPage(title, DrawEditor) { Keypad = true };
            string range = finding ? "可输入部分名称或编号" : $"原值 {value}    ·    范围 {min} 至 {max}";
            void Display(string info)
            {
                page.Status = buffer.Length == 0 ? "请输入" : buffer;
                page.Description = range + "\n" + info;
                _menu.RefreshKeypad(page);
            }
            void Apply()
            {
                if (finding)
                    search(buffer.Trim());
                else if (long.TryParse(buffer, out long number) && (number == value || number >= min && number <= max))
                    commit(number);
                else
                    Display($"请输入 {min} 至 {max} 之间的整数。");
            }
            void Type(char c)
            {
                if (c == '\u007f')
                    buffer = "";
                else if (c == '\b')
                    buffer = buffer.Length > 0 ? buffer[..^1] : "";
                else if (c == '-' && min < 0)
                    buffer = replace ? "-" : buffer.StartsWith("-") ? buffer[1..] : "-" + buffer;
                else if ((finding || c is >= '0' and <= '9') && (replace || buffer.Length < (finding ? 14 : 11)))
                    buffer = (replace ? "" : buffer) + c;
                else
                    return;
                replace = false;
                Display(hint);
            }
            var keys = new EditorKeys { Type = Type };
            page.Release = keys.Release;
            page.Tick = keys.Update;
            foreach (char c in "123456789\b0\u007f")
                page.Add(c == '\b' ? "退格" : c == '\u007f' ? "清空" : c.ToString(), null, () => Type(c));
            if (finding)
            {
                if (TouchScreenKeyboard.isSupported)
                    page.Tool("输入名称", () => keys.TypeName(buffer));
            }
            else
            {
                void Set(long n)
                {
                    buffer = n.ToString();
                    Display(hint);
                    replace = true;
                }
                long Shift(int delta) => Math.Clamp((long.TryParse(buffer, out long n) ? n : 0) + delta, min, max);
                page.Add("最小", null, () => Set(min));
                page.Add("最大", null, () => Set(max));
                page.Add("原值", null, () => Set(value));
                page.Add("−1", null, () => Set(Shift(-1)));
                page.Add("+1", null, () => Set(Shift(1)));
                page.Add(min < 0 ? "正负" : "+10", null, () =>
                {
                    if (min < 0)
                    {
                        replace = false;
                        Type('-');
                    }
                    else
                        Set(Shift(10));
                });
            }
            page.Tool(finding ? "查找" : "应用", Apply);
            page.Index = page.Rows.Count + page.Tools.Count - 1;
            Display(hint);
            _menu.ShowLibrary(page);
            keys.Listen(finding);
        }
    }
}
