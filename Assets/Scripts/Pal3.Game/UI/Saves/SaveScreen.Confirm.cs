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
                _fill = Box(button, new Rect(0, 0, 0, rect.height - 3), "progress");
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
            if (_portrait)
            {
                first.height = second.height = (_body.height - 3.6f * _unit) * .485f;
                second.y = _body.y + _body.height * .5f;
            }
            else
            {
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
            var r = _footer;
            if (_portrait)
                r.y -= r.height;
            else
                r.width *= .51f;
            Text(_page, "△  " + warning, r, .98f, "warning");
            ConfirmButtons(SaveAction.Replace, T("长按覆盖 ", "長按覆蓋 ") + old.Slot.ToString("00"));
        }

        private void ConfirmRead()
        {
            var (preview, area) = Columns(false);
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

        private void ConfirmLeave(Rect header, string action, string message, string submit = null)
        {
            Header(header, action + "？", "");
            if (_portrait)
            {
                _footer.y -= _footer.height + _unit;
                _body.height -= _footer.height + _unit;
            }
            var (preview, area) = Columns(true);
            Hero(_page, preview, _model.Current);
            float step = Mathf.Min(3.2f * _unit, area.height / 3);
            var r = new Rect(area.x, area.center.y - step, area.width, step);
            Text(_page, message, r, 1.58f);
            r.y += step;
            Text(_page, T("尚未保存的进度会丢失。", "尚未保存的進度會丟失。"), r, 1.06f, "warning");
            ConfirmButtons(SaveAction.ConfirmLeave, submit ?? action);
        }

        private void ConfirmButtons(SaveAction action, string caption)
        {
            var cancel = LibraryButton();
            var commit = _footer;
            if (action == SaveAction.Replace)
            {
                float width = Mathf.Min(_footer.width * (_portrait ? 1 : .48f), 30 * _unit);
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
            var image = Picture(entry);
            float pad = Mathf.Max(2, _unit * .22f);
            var inner = new Rect(pad, pad, rect.width - 2 * pad - 2, rect.height - 2 * pad - 2);
            if (image == null)
            {
                var art = inner;
                art.width *= .72f;
                art.height = Mathf.Min(art.width / 3, inner.height * .6f);
                art.center = inner.center - Vector2.up * _unit;
                Landscape(frame, art);
                var label = new Rect(inner.x, art.yMax, inner.width, 2 * _unit);
                Text(frame, T("暂无截图", "暫無截圖"), label, 1.05f, "muted", TextAnchor.MiddleCenter);
            }
            var scene = Add(frame, new Image { image = image, scaleMode = ScaleMode.ScaleAndCrop }, inner);
            if (entry != _model.Current && entry != _shown)
                ClearPreview();
            if (entry.ReadPreview != null)
            {
                // Outlast directional repeat. Detaching this image cancels its scheduled work.
                if (defer)
                    scene.schedule.Execute(() => _ = ShowPreviewAsync(scene, entry)).StartingIn(180);
                else
                    _ = ShowPreviewAsync(scene, entry);
            }
            frame.generateVisualContent += DrawCorners;
        }
    }
}
