// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Saves
{
    using System;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class SaveScreen
    {
        private Label Button(Rect rect, SaveAction action, string caption, string style, bool choice = true)
        {
            var button = ActionBox(_page, rect, action, choice);
            button.AddToClassList("button");
            button.AddToClassList(style);
            float u = _unit;
            if (action == SaveAction.Replace)
            {
                _fill = Box(button, new Rect(0, 0, rect.width - 2, rect.height - 3), "progress");
                SetFill(_fill, 0);
            }
            float gap = Mathf.Max(3, u * .23f);
            Box(button, new Rect(gap, gap, rect.width - 2 * gap - 2, rect.height - 2 * gap - 2), "inset");
            if (choice)
            {
                float d = Mathf.Max(5, u * .39f);
                Box(button, new Rect((rect.width - d) / 2 - 1, -d / 2 - 1, d, d), "focus-mark");
            }
            var bounds = new Rect(0, 0, rect.width - 2, rect.height - 2);
            if (!_portrait && !_compact)
            {
                float keyWidth = 3.6f * u;
                var key = Text(button, "", new Rect(rect.width - 4.4f * u, rect.height / 2 - .85f * u, keyWidth, 1.55f * u),
                    .82f, "key", TextAnchor.MiddleCenter);
                if (choice)
                    key.name = "submit";
                else
                    _confirmKey = key;
            }
            return Text(button, caption, bounds, 1.1f, "caption", TextAnchor.MiddleCenter);
        }

        private void Compare()
        {
            var old = _model.Selected;
            var current = _model.Current;
            var first = _body;
            var second = _body;
            var warningArea = _footer;
            if (_portrait)
            {
                warningArea.y -= warningArea.height;
                float gap = 1.2f * _unit;
                first.height = second.height = (warningArea.y - _body.y - 2 * gap) / 2;
                second.y = first.yMax + gap;
            }
            else
            {
                warningArea.width *= .51f;
                first.width = second.width = _body.width * .46f;
                second.x = _body.xMax - second.width;
                Text(_page, "→", _body, 2.25f, "gold", TextAnchor.MiddleCenter);
            }
            Hero(_page, first, old, old.Backup ? Kind(old, compact: true) :
                T($"将被替换 · {old.Slot:00} 号", $"將被替換 · {old.Slot:00} 號"));
            Hero(_page, second, current, T("写入当前进度", "寫入目前進度"));
            long diff = (long)(old.Seconds / 60) - (long)(current.Seconds / 60);
            string delta = (diff >= 60 ? $"{diff / 60} " + T("小时 ", "小時 ") : "") +
                (diff % 60 != 0 ? $"{diff % 60} " + T("分钟", "分鐘") : "");
            string warning = diff > 0 ? T("旧档的游玩时长多出 ", "舊檔的遊玩時長多出 ") + delta :
                T($"原来的 {old.Slot:00} 号进度将被替换", $"原來的 {old.Slot:00} 號進度將被替換");
            Text(_page, "△  " + warning, warningArea, .98f, "warning");
            ConfirmButtons(SaveAction.Replace, T("长按覆盖 ", "長按覆蓋 ") + old.Slot.ToString("00"));
        }

        private void ConfirmRead()
        {
            var (preview, area) = Columns();
            var entry = _model.Selected;
            if (_portrait)
            {
                _footer.y -= _footer.height + _unit;
                area.height -= _footer.height + _unit;
            }
            float u = _unit;
            float step = Mathf.Min(area.height / 6, 3.05f * u);
            preview.height = Mathf.Min(preview.width * .65f, preview.height);
            if (!_portrait)
                preview.y = _body.center.y - preview.height / 2;
            Frame(_page, preview, entry);
            var r = new Rect(area.x, area.center.y - 2.85f * step, area.width, step);
            Text(_page, T("即将前往", "即將前往"), r, 1.13f, "muted");
            r.y += step;
            Text(_page, entry.Location, r, Mathf.Min(2, step / u * .7f, area.width / (u * Mathf.Max(1, entry.Location.Length))));
            r.y += step;
            Text(_page, Kind(entry) + T("  ·  游玩 ", "  ·  遊玩 ") + entry.Time, r, 1.03f, "muted");
            r.y += step;
            Box(_page, new Rect(r.x, r.y + .32f * step, area.width, 1), "line");
            r.y += .55f * step;
            Text(_page, T("你将离开", "你將離開") + _model.Current.Location, r, 1.02f);
            r.y += .83f * step;
            Text(_page, T("尚未保存的进度会丢失。", "尚未保存的進度會丟失。"), r, 1.05f, "gold");
            if (!_portrait)
                Text(_page, entry.Date.ToString("yyyy.MM.dd  HH:mm"), _footer, .92f, "muted");
            ConfirmButtons(SaveAction.Read, T("确认读取", "確認讀取"));
        }

        private void ConfirmLeave(Rect safe, string action)
        {
            float u = _unit;
            float height = _footer.height;
            float width = Mathf.Min(_body.width, 16 * u);
            float top = safe.center.y - (8.6f * u + 2 * height) / 2;
            var title = new Rect(_body.x, top, _body.width, 3 * u);
            var warning = new Rect(_body.x, title.yMax + .5f * u, _body.width, 2 * u);
            Text(_page, action + "？", title, 2, null, TextAnchor.MiddleCenter);
            string message = _model.Title ? T("游戏将关闭。", "遊戲將關閉。") : T("尚未保存的进度会丢失。", "尚未保存的進度會丟失。");
            Text(_page, message, warning, 1.06f, "warning", TextAnchor.MiddleCenter);

            var confirm = new Rect(safe.center.x - width / 2, warning.yMax + 2.2f * u, width, height);
            var cancel = new Rect(confirm.x, confirm.yMax + .9f * u, width, height);
            // The first registered choice is the safe default, even though it sits below Confirm.
            Button(cancel, SaveAction.Back, "取消", "cancel");
            Button(confirm, SaveAction.ConfirmLeave, action, "danger");
        }

        private void ConfirmImport(Rect header)
        {
            Header(header, T("导入存档？", "匯入存檔？"), "");
            if (_portrait)
            {
                _footer.y -= _footer.height + _unit;
                _body.height -= _footer.height + _unit;
            }
            var (preview, area) = Columns();
            Hero(_page, preview, _model.Current);
            float step = Mathf.Min(3.2f * _unit, area.height / 3);
            var r = new Rect(area.x, area.center.y - step, area.width, step);
            Text(_page, T("单个存档会立即读取", "單個存檔會立即讀取"), r, 1.58f);
            r.y += step;
            Text(_page, T("尚未保存的进度会丢失。", "尚未保存的進度會丟失。"), r, 1.06f, "warning");
            ConfirmButtons(SaveAction.ConfirmLeave, T("选择文件", "選擇檔案"));
        }

        private void ConfirmButtons(SaveAction action, string caption)
        {
            var cancel = LibraryButton();
            var commit = _footer;
            if (action == SaveAction.Replace)
            {
                float width = _portrait ? _footer.width : Mathf.Min(_footer.width * .48f, 30 * _unit);
                cancel.x = _footer.xMax - width;
                cancel.width = width * .34f;
                commit.xMin = cancel.xMax + _unit;
            }
            else if (_portrait)
            {
                if (action == SaveAction.ConfirmLeave)
                    commit.y += commit.height + _unit;
                else
                    cancel.y += cancel.height + _unit;
            }
            else if (action == SaveAction.ConfirmLeave)
            {
                var area = Columns().Options;
                commit.width = cancel.width = (area.width - _unit) / 2;
                commit.x = area.x;
                cancel.x = area.xMax - cancel.width;
            }
            else
            {
                // A second tap anywhere in the original load button must land on Cancel.
                commit.width = cancel.width - _unit;
                commit.x = cancel.x - _unit - commit.width;
            }
            Button(cancel, SaveAction.Back, "取消", "cancel");
            Button(commit, action, caption, action == SaveAction.Read ? "primary" : "danger");
        }

        private void Frame(VisualElement parent, Rect rect, SaveEntry entry, bool defer = false)
        {
            var frame = Box(parent, rect, "frame");
            var image = entry == _shown && _full != null ? _full : Picture(entry);
            float pad = Mathf.Max(2, _unit * .22f);
            var inner = new Rect(pad, pad, rect.width - 2 * pad - 2, rect.height - 2 * pad - 2);
            if (image == null)
            {
                var art = inner;
                art.width *= .72f;
                art.height = Mathf.Min(art.width / 2, inner.height * .6f);
                art.center = inner.center - Vector2.up * _unit;
                Landscape(frame, art);
                var label = new Rect(inner.x, art.yMax, inner.width, 2 * _unit);
                Text(frame, T("暂无截图", "暫無截圖"), label, 1.05f, "muted", TextAnchor.MiddleCenter);
            }
            // Keep the same target for a pending read across resizes and the confirmation page.
            if (entry != _model.Current && entry != _shown)
                ClearPreview();
            var scene = entry == _shown ? _previewImage : new Image { scaleMode = ScaleMode.ScaleAndCrop };
            scene.image = image;
            Add(frame, scene, inner);
            if (entry == _model.Current)
                _currentImage = scene;
            else if (entry.ReadPreview != null && entry != _shown)
            {
                _shown = entry;
                _previewImage = scene;
                if (defer)
                    scene.schedule.Execute(() => _ = ShowPreviewAsync(scene, entry)).StartingIn(PreviewDelayMs);
                else
                    _ = ShowPreviewAsync(scene, entry);
            }
            frame.generateVisualContent += DrawCorners;
        }
    }
}
