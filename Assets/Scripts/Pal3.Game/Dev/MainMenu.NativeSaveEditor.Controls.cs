// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private sealed class EditorPage
        {
            internal string Title;
            internal Action Build;
            internal string Query = "";
            internal int Page;
            internal int Focus;
            internal bool Actor;
            internal bool Search;
            internal bool Choice;
            internal Action Batch;

            internal bool Matches(string label) => string.IsNullOrEmpty(Query) || label.Contains(Query, StringComparison.OrdinalIgnoreCase);
        }

        private readonly List<(string Label, string Value, Action Action, int Item)> _editRows = new();
        private string _editHint;

        private void EditorPush(string title, Action build, bool actor = false, bool search = false, bool choice = false)
        {
            _editorPages.Push(new EditorPage { Title = title, Build = build, Actor = actor, Search = search, Choice = choice });
            DrawEditor();
        }

        private void EditorLink(string label, string value, Action action, int item = 0) => _editRows.Add((label, value, action, item));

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
                NativeMessage("未修改", error.GetBaseException().Message, DrawEditor);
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
                EditorChange(target + (on ? "   开 → 关" : "   关 → 开"), () => set(!on)));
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
                        NativeConfirm(change + "\n" + risk, "仍然修改", DrawEditor, Apply);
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

        private void EditorPager(int page, int pages, Action<int> turn)
        {
            if (pages < 2)
                return;
            SettingsButton("上一页", new Rect(52, 494, 100, 44), () => turn(-1));
            SettingsText("Page", $"{page + 1} / {pages}", new Rect(152, 494, 86, 44)).alignment = TextAlignmentOptions.Midline;
            SettingsButton("下一页", new Rect(238, 494, 100, 44), () => turn(1));
            _nativeView.TabRequested = turn;
            _nativeView.SystemPageRequested = turn;
        }

        private void DrawEditor()
        {
            EditorPage current = _editorPages.Peek();
            BeginSettingsFrame(EditorBack, false, current.Title, ExitEditor);
            _editRows.Clear();
            _editHint = "点选修改    ·    肩键或 Page Up / Down 翻页    ·    返回上一级";
            current.Batch = null;
            current.Build();
            var matches = string.IsNullOrEmpty(current.Query) ? _editRows
                : _editRows.Where(row => current.Matches(row.Label)).ToList();
            bool log = current.Build == EditorLog;
            int size = log ? 5 : 10;
            int pages = Math.Max(1, (matches.Count + size - 1) / size);
            current.Page = Math.Clamp(current.Page, 0, pages - 1);
            int offset = current.Page * size;
            int count = Math.Min(size, matches.Count - offset);
            current.Focus = Math.Clamp(current.Focus, 0, Math.Max(0, count - 1));

            string location = SaveManager.GetSaveLocation(Editing.City, Editing.Scene);
            var source = SettingsText("Editor source", $"{_editSource}   ·   {location}", new Rect(300, 65, 290, 30), 15);
            source.richText = false;
            source.textWrappingMode = TextWrappingModes.NoWrap;
            source.overflowMode = TextOverflowModes.Ellipsis;
            SettingsButton("返回", new Rect(603, 52, 92, 44), EditorBack);
            if (current.Build == EditorHome)
            {
                int left = 746 - Editing.Formation.Count * 49;
                foreach (int actor in Editing.Formation.Keys.OrderBy(id => id))
                {
                    _nativeView.Picture(GetSavePortraitArtPath(actor, true), new Rect(left, 126, 46, 46));
                    left += 49;
                }
            }
            if (current.Actor)
            {
                void Switch(int delta)
                {
                    _editActor = (_editActor + 5 + delta) % 5;
                    current.Page = current.Focus = 0;
                    DrawEditor();
                }
                SettingsButton("前一位", new Rect(52, 128, 65, 44), () => Switch(-1));
                _nativeView.Picture(GetSavePortraitArtPath(_editActor, true), new Rect(125, 126, 46, 46));
                SettingsText("Editor actor", _progress.GetName(_editActor), new Rect(178, 137, 105, 28), 19);
                SettingsButton("后一位", new Rect(278, 128, 65, 44), () => Switch(1));
                _nativeView.ActorRequested = Switch;
            }
            if (current.Search)
            {
                Button filter = SettingsButton(current.Query.Length > 0 ? "清除 · " + current.Query : "查找名称 / 编号",
                    new Rect(535, 128, 213, 44), () =>
                    {
                        void Search(string query)
                        {
                            current.Query = query;
                            current.Page = current.Focus = 0;
                            DrawEditor();
                        }
                        if (current.Query.Length > 0)
                            Search("");
                        else
                            EditorPad("查找名称 / 编号", 0, 0, 0, "输入名称或部分编号。手柄可用右侧数字键。", null, Search);
                    });
                var filterLabel = filter.GetComponentInChildren<TextMeshProUGUI>();
                filterLabel.richText = false;
                filterLabel.overflowMode = TextOverflowModes.Ellipsis;
            }
            if (current.Batch != null)
                SettingsButton("批量修改", new Rect(373, 128, 150, 44), current.Batch, enabled: matches.Count > 0);
            float hintX = current.Actor ? 356 : 52;
            float hintEnd = current.Search || current.Build == EditorHome ? 500 : 748;
            if (current.Batch != null)
                hintEnd = 360;
            if (hintEnd - hintX > 80)
                SettingsText("Editor help", _editHint, new Rect(hintX, 128, hintEnd - hintX, 45), 14, SettingsMuted).alignment = TextAlignmentOptions.MidlineLeft;
            Button preferred = null;
            for (int i = 0; i < count; i++)
            {
                int index = i;
                var row = matches[offset + i];
                int x = log ? 52 : 52 + i % 2 * 354;
                int y = 184 + (log ? i : i / 2) * 58;
                Button button = SettingsButton(row.Label, new Rect(x, y, log ? 696 : 342, 49), () =>
                {
                    current.Focus = index;
                    row.Action();
                });
                var label = button.GetComponentInChildren<TextMeshProUGUI>();
                label.richText = false;
                if (row.Item > 0)
                {
                    NativeItemIcon(row.Item, new Rect(9, 5, 39, 39), button.transform, defer: true);
                    label.rectTransform.anchoredPosition = new Vector2(46, 0);
                    label.rectTransform.sizeDelta = new Vector2(159, 49);
                }
                else
                    label.rectTransform.sizeDelta = new Vector2(189, 49);
                label.overflowMode = TextOverflowModes.Ellipsis;
                label.alignment = TextAlignmentOptions.MidlineLeft;
                var value = SettingsText("Editor value", row.Value, log ? new Rect(x + 112, y, 562, 49) : new Rect(x + 201, y, 122, 49), 15, NativeInk);
                value.alignment = log ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight;
                value.textWrappingMode = TextWrappingModes.NoWrap;
                value.overflowMode = TextOverflowModes.Ellipsis;
                value.richText = false;
                if (i == current.Focus)
                    preferred = button;
            }
            if (count == 0)
                SettingsText("Empty", "没有匹配的记录", new Rect(330, 295, 250, 30), 18);
            EditorPager(current.Page, pages, delta =>
            {
                current.Page = (current.Page + delta + pages) % pages;
                DrawEditor();
            });
            if (pages == 1)
                SettingsText("Editor count", $"已修改 {_editDraft.Changes.Count} 次   ·   原档保留", new Rect(52, 505, 285, 30), 15);
            SettingsButton("撤销", new Rect(383, 494, 96, 44), () =>
            {
                _editDraft.Undo();
                if (current.Choice)
                    _editorPages.Pop();
                DrawEditor();
            }, enabled: _editDraft.CanUndo);
            SettingsButton("改动记录", new Rect(488, 494, 113, 44), () =>
                EditorPush("改动记录", EditorLog), enabled: _editDraft.Changes.Count != 0 && current.Build != EditorLog && !current.Choice);
            SettingsButton("另存副本", new Rect(610, 494, 138, 44), ConfirmEditorCopy, enabled: _editDraft.Changes.Count != 0);
            NativeComplete(preferred);
        }

        private void ExitEditor()
        {
            if (_editDraft.Changes.Count == 0)
                ReturnFromEditor();
            else
                NativeConfirm("退出修改器并放弃草稿？原存档不会改变。", "放弃修改", DrawEditor, ReturnFromEditor);
        }

        private void EditorLog()
        {
            _editHint = "最近的修改排在前面，可逐步撤销最近 20 次操作。";
            int index = _editDraft.Changes.Count;
            foreach (string line in _editDraft.Changes.Reverse())
                EditorLink($"第 {index--} 次", line, () => NativeMessage("改动详情", line, DrawEditor));
        }

        private sealed class EditorKeys : MonoBehaviour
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

            private void Update()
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

            private void OnDisable()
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
            BeginSettingsFrame(DrawEditor, false, finding ? "查找" : "修改数值");
            var heading = SettingsText("Field", title, new Rect(52, 140, 325, 56), 21);
            heading.richText = false;
            string buffer = finding ? "" : value.ToString();
            bool replace = true;
            var output = SettingsText("Input", buffer, new Rect(52, 203, 325, 58), 28, NativeSaveCyan);
            output.richText = false;
            output.enableAutoSizing = true;
            output.fontSizeMax = 28;
            output.fontSizeMin = 16;
            output.textWrappingMode = TextWrappingModes.NoWrap;
            output.alignment = TextAlignmentOptions.MidlineLeft;
            SettingsFill("Input line", new Rect(52, 263, 310, 1), SettingsLine);
            SettingsText("Range", finding ? "可输入部分名称或编号" : $"原值 {value}    ·    范围 {min} 至 {max}", new Rect(52, 278, 330, 45), 15);
            var detail = SettingsText("Detail", hint, new Rect(52, 323, 320, finding ? 76 : 99), 15, SettingsMuted);
            detail.richText = false;
            Button apply = SettingsButton(finding ? "查找" : "应用", new Rect(52, 482, 175, 49), () =>
            {
                if (finding)
                    search(buffer.Trim());
                else if (long.TryParse(buffer, out long number) && (number == value || number >= min && number <= max))
                    commit(number);
                else
                    detail.text = $"请输入 {min} 至 {max} 之间的整数。";
            });
            SettingsButton("取消", new Rect(239, 482, 123, 49), DrawEditor);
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
                output.text = buffer;
                detail.text = hint;
            }
            var keys = output.gameObject.AddComponent<EditorKeys>();
            keys.Type = Type;
            keys.Listen(finding);
            if (finding && TouchScreenKeyboard.isSupported)
                SettingsButton("输入名称", new Rect(52, 413, 160, 48), () => keys.TypeName(buffer));
            for (int i = 0; i < 12; i++)
            {
                char key = "123456789\u007f0\b"[i];
                SettingsButton(key == '\b' ? "退格" : key == '\u007f' ? "清空" : key.ToString(),
                    new Rect(403 + i % 3 * 117, 144 + i / 3 * 67, 107, 57), () => Type(key));
            }
            if (!finding)
            {
                void Set(long n)
                {
                    output.text = buffer = n.ToString();
                    detail.text = hint;
                    replace = true;
                }
                long Shift(int delta) => Math.Clamp((long.TryParse(buffer, out long n) ? n : 0) + delta, min, max);
                SettingsButton("最小", new Rect(403, 425, 107, 46), () => Set(min));
                SettingsButton("最大", new Rect(520, 425, 107, 46), () => Set(max));
                SettingsButton("原值", new Rect(637, 425, 107, 46), () => Set(value));
                SettingsButton("−1", new Rect(403, 482, 107, 49), () => Set(Shift(-1)));
                SettingsButton("+1", new Rect(520, 482, 107, 49), () => Set(Shift(1)));
                SettingsButton(min < 0 ? "正负" : "+10", new Rect(637, 482, 107, 49), () =>
                {
                    if (min < 0)
                    {
                        replace = false;
                        Type('-');
                    }
                    else
                    {
                        Set(Shift(10));
                    }
                });
            }
            NativeComplete(apply);
        }
    }
}
