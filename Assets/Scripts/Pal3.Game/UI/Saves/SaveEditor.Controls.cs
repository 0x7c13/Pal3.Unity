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
            internal EditorPage(string title, string icon, Action build, bool actor = false, bool search = false)
            {
                Title = title;
                Icon = icon;
                Build = build;
                Actor = actor;
                Search = search;
            }

            internal readonly string Icon;
            internal readonly string Title;
            internal readonly Action Build;
            internal string Query = "";
            internal int Focus;
            internal bool Actor;
            internal bool Search;
            internal bool Choice;
            internal Action Batch;

            internal bool Matches(string label) => string.IsNullOrEmpty(Query) || label.Contains(Query, StringComparison.OrdinalIgnoreCase);
        }

        private readonly List<(string Label, string Value, Action Action, int Item, bool? Toggle, string Hint)> _editRows = new();
        private string _editHint;

        private void EditorPush(string title, Action build, bool actor = false, bool search = false, bool choice = false, int focus = 0)
        {
            _editorPages.Push(new EditorPage(title, _sections[_section].Icon, build, actor, search) { Choice = choice, Focus = focus });
            DrawEditor();
        }

        private void EditorLink(string label, string value, Action action, int item = 0, bool? toggle = null, string hint = null) =>
            _editRows.Add((label, value, action, item, toggle, hint));

        private void EditorSection(string title, string value, Action build, bool actor = false, bool search = false, int item = 0) =>
            EditorLink(title, value, () => EditorPush(title, build, actor, search), item);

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
                EditorChange(target + (on ? "   开 → 关" : "   关 → 开"), () => set(!on)), toggle: on);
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
                }, item: item), item, hint: hint);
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
            }, choice: true, focus: current));
        }

        private DraftPanel Panel(EditorPage current)
        {
            var panel = new DraftPanel
            {
                Source = $"{SceneDisplayName.Get(Editing.City, Editing.Scene)}   ·   {_editSource}",
                Icons = _icons,
                Hint = _editHint,
                Actor = _editActor,
                Home = current.Build == EditorHome,
                Shot = _draftImage,
                Grid = current.Build == EditorItems || _sections[_section].Build == EditorEquipment && current.Search,
                Query = current.Query
            };
            if (current.Actor || panel.Home)
            {
                panel.Members = Enumerable.Range(0, 5).Select(id =>
                    (_progress.GetName(id), _editDraft.Preview(id).Level, _menu.PartyPortrait((PlayerActorId)id))).ToArray();
            }
            return panel;
        }

        private void DrawEditor()
        {
            EditorPage current = _editorPages.Peek();
            _editRows.Clear();
            _editHint = null;
            current.Batch = null;
            current.Build();
            var matches = string.IsNullOrEmpty(current.Query) ? _editRows
                : _editRows.Where(row => current.Matches(row.Label)).ToList();
            var panel = Panel(current);
            current.Focus = Mathf.Clamp(current.Focus, 0, Mathf.Max(0, matches.Count - 1));
            var page = new LibraryPage(current.Title, EditorBack)
            {
                Draft = panel,
                Tabs = _titles,
                Tab = _section,
                Switch = SelectSection,
                PreviewFirst = panel.Grid,
                FocusTools = panel.Grid,
                Index = current.Focus,
                Selected = i => current.Focus = i
            };
            if (current.Actor)
            {
                panel.ChooseActor = id =>
                {
                    _editActor = id;
                    current.Focus = 0;
                    DrawEditor();
                };
            }
            if (current.Build == EditorItems)
            {
                panel.Category = _filters[_filter].Name;
                page.Tool("物品分类", ChooseFilter);
            }
            if (panel.Grid || current.Build == EditorEquipment)
            {
                panel.Models = _menu.ItemMenu();
                page.ReleasePictures = panel.Models.ClearThumbnails;
            }
            foreach (var row in matches)
            {
                var entry = page.Add(row.Label, row.Value, row.Action, row.Hint ?? _editHint);
                entry.Item = row.Item;
                entry.Toggle = row.Toggle;
                entry.ValueOnly = row.Toggle.HasValue;
                if (panel.Grid)
                {
                    entry.Verb = panel.Category != null ? "修改数量" :
                        row.Value == "当前" ? "返回" : row.Item == 0 ? "卸下装备" : "换上装备";
                    if (row.Item > 0)
                    {
                        entry.Name = EditorItemName(row.Item);
                        entry.Detail = row.Hint ?? _resources.GetGameItemInfos()[row.Item].Description;
                    }
                }
            }
            if (current.Build == EditorStats)
            {
                var actor = _editDraft.Preview(_editActor);
                var maximum = _editDraft.Maximum(_editActor);
                for (int i = 0; i < 3; i++)
                    page.Rows[i + 2].Fraction = (actor.AttributeOverrides[i] ?? maximum[i]) / (float)Math.Max(1, maximum[i]);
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
                page.Tool(panel.Grid ? "批量补充" : "批量修改", current.Batch);
            if (panel.Home)
                page.Tool("退出编辑", ExitEditor);
            if (_editDraft.CanUndo)
            {
                page.Tool("撤销", () =>
                {
                    _editDraft.Undo();
                    if (current.Choice || current.Build == EditorLog && _editDraft.Changes.Count == 0)
                        _editorPages.Pop();
                    DrawEditor();
                });
            }
            if (_editDraft.Changes.Count > 0)
            {
                if (current.Build != EditorLog && !current.Choice)
                    page.Tool($"改动记录 {_editDraft.Changes.Count}", () => EditorPush("改动记录", EditorLog));
                page.Tool("另存副本", ConfirmEditorCopy);
            }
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
            _editHint = "可逐步撤销最近 20 次操作。";
            int index = _editDraft.Changes.Count;
            foreach (string line in _editDraft.Changes.Reverse())
                EditorLink($"第 {index--} 次", line, () => _menu.LibraryMessage("改动详情", line, DrawEditor), hint: line + "\n" + _editHint);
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
            Action<long> commit, Action<string> search = null, int item = 0)
        {
            bool finding = search != null;
            string buffer = finding ? "" : value.ToString();
            bool replace = true;
            var panel = Panel(_editorPages.Peek());
            panel.Item = item;
            panel.Hint = hint;
            var page = new LibraryPage(item > 0 ? EditorItemName(item) : title, DrawEditor)
            {
                Keypad = true,
                Draft = panel,
                Tab = _section,
                Tabs = _titles
            };
            if (item > 0)
            {
                panel.Models = _menu.ItemMenu();
                page.ReleasePictures = panel.Models.ClearThumbnails;
            }
            string range = finding ? "可输入部分名称或编号" : $"范围 {min} 至 {max}";
            void Display(string info)
            {
                page.Status = buffer.Length == 0 ? "请输入" : buffer;
                if (!finding)
                    page.Status = $"{value}   →   {page.Status}";
                page.Description = info == hint ? range : info;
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
            page.Tool("取消", DrawEditor);
            page.Tool(finding ? "查找" : "应用", Apply);
            page.Index = page.Rows.Count + page.Tools.Count - 1;
            Display(hint);
            _menu.ShowLibrary(page);
            keys.Listen(finding);
        }
    }
}
