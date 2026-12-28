// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.UI.Party
{
    using System;
    using State;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class TaskScreen
    {
        private VisualElement _list;
        private VisualElement _filters;
        private VisualElement _detail;
        private VisualElement _window;
        private VisualElement _shutter;
        private Image _scene;
        private Image _halo;
        private float _opened;
        private bool _previewChecked;
        private float _u;

        protected override void BuildContent(bool entering)
        {
            float w = _bounds.width;
            _u = Mathf.Min(U, w / (_portrait ? 655 : 1180), (_bounds.height - 176 * U) / (_portrait ? 1300 : 642));
            float h = 642 * _u;
            float listWidth = _portrait ? w : .44f * w;
            float detailWidth = _portrait ? w : .51f * w;
            float top = _bounds.center.y - (_portrait ? h + 10 * _u : h / 2);
            _list = Box(_page, new Rect(_bounds.x, top, listWidth, h));
            _filters = Box(_list, new Rect(0, 0, listWidth, 68 * _u));
            _detail = Box(_page, new Rect(_bounds.xMax - detailWidth, _portrait ? _bounds.center.y + 10 * _u : top, detailWidth, h));
            DrawList();
            DrawEntry(entering);
        }

        protected override void Navigation()
        {
            if (_menu.Tabs != null)
                base.Navigation();
            else
                PageHeading(T("任务", "任務"));
            DrawFilters();
        }

        protected override void DrawActions()
        {
            BackHint(false);
            if (_journal.Collection != null)
                Hint(Pad ? _prompts.Compare : "F", "收藏", ActionId.Collection);
            if (_journal.Flight != null)
                Hint(_prompts.JoystickChords ? "↓ + 返回" : Pad ? _prompts.RightStickButton : "N", T("御剑飞行", "御劍飛行"), ActionId.Flight);
            if (_journal.Craft != null)
                Hint(_prompts.JoystickChords ? "↑ + 返回" : Pad ? _prompts.Shortcut : "C", T("合成制作", "合成製作"), ActionId.Craft);
        }

        private void DrawFilters()
        {
            _filters.Clear();
            float w = _filters.style.width.value.value;
            float u = _u;
            float margin = SectionKeys(_filters, w, 34 * u, u);
            float step = (w - 2 * margin) / 3;
            for (int i = 0; i < 3; i++)
            {
                var filter = (TaskFilter)i;
                bool current = filter == _filter;
                var tab = TabButton(_filters, new Rect(margin + i * step, 0, step, 68 * u), filter, current);
                string name = i == 0 ? "全部" : i == 1 ? T("进行中", "進行中") : "已完成";
                Text(tab, name, new Rect(0, 0, step, 68 * u), 1.22f * u / U, current ? "gold" : "muted", TextAnchor.MiddleCenter);
                if (current)
                {
                    Box(tab, new Rect(.13f * step, 66 * u, .74f * step, 3 * u), "underline");
                    Diamond(tab, step / 2, 67 * u, 12 * u, Gold);
                }
            }
        }

        private void DrawList()
        {
            float w = _list.style.width.value.value;
            float u = _u;
            float s = u / U;
            while (_list.childCount > 1)
                _list.RemoveAt(_list.childCount - 1);
            for (int i = Start; i < Math.Min(Start + PageSize, _rows.Count); i++)
            {
                float y = (84 + (i - Start) * 82) * u;
                var row = HitBox(_list, new Rect(0, y, w, 82 * u), i);
                DrawRow(row, i);
            }
            if (_rows.Count == 0)
            {
                string message = _filter == TaskFilter.Completed ? T("尚无已完成的任务", "尚無已完成的任務") :
                    _filter == TaskFilter.Active ? T("暂无进行中的任务", "暫無進行中的任務") : T("尚无任务记录", "尚無任務記錄");
                Text(_list, message, new Rect(0, 220 * u, w, 120 * u), 1.4f * s, "muted", TextAnchor.MiddleCenter);
                return;
            }
            Box(_list, new Rect(0, (84 + 82 * Math.Min(PageSize, _rows.Count - Start)) * u, w, 1), "line");
            int pages = (_rows.Count + PageSize - 1) / PageSize;
            if (pages < 2)
                return;
            for (int i = 0; i < pages; i++)
                Diamond(_list, w / 2 + (i - (pages - 1) * .5f) * 32 * u, 609 * u, 11 * u,
                    i == Start / PageSize ? Gold : new Color(1, 1, 1, .32f));
            for (int i = 0; i < 2; i++)
            {
                var arrow = HitBox(_list, new Rect(i == 0 ? 0 : w - 92 * u, 576 * u, 92 * u, 66 * u),
                    i == 0 ? ActionId.Earlier : ActionId.Later);
                arrow.SetEnabled(i == 0 ? Start > 0 : Start + PageSize < _rows.Count);
                Text(arrow, i == 0 ? "〈" : "〉", new Rect(0, 0, 92 * u, 66 * u), 1.5f * s, "gold", TextAnchor.MiddleCenter);
            }
        }

        private void DrawRow(VisualElement row, int i)
        {
            float w = _list.style.width.value.value;
            float u = _u;
            float s = u / U;
            row.Clear();
            row.generateVisualContent -= MenuArt.DrawFocus;
            Feedback.Select(row, i == _index, "active");
            var task = _journal.Entries[_rows[i]];
            bool finished = _journal.Completed(task.Id);
            bool selected = i == _index;
            Box(row, new Rect(0, 0, w, 1), "line");
            Color ink = selected ? Gold : finished ? Mint : Accent;
            if (selected)
            {
                row.generateVisualContent += MenuArt.DrawFocus;
                Box(row, new Rect(12 * u, 9 * u, 64 * u, 64 * u)).generateVisualContent += MenuArt.DrawDial;
            }
            else
                Box(row, new Rect(25 * u, 22 * u, 38 * u, 38 * u), "member");
            Text(row, task.IsMainTask ? "主" : "支", new Rect(0, 0, 88 * u, 82 * u), s, null, TextAnchor.MiddleCenter).style.color = ink;
            Text(row, task.Title, new Rect(88 * u, 0, w - 218 * u, 82 * u), 1.34f * s,
                selected ? "gold" : finished ? "muted" : null);
            if (finished)
            {
                Add(row, new Image { image = Load<Texture2D>("UI/Options/check"), tintColor = Mint },
                    new Rect(w - 114 * u, 31 * u, 20 * u, 20 * u));
                Text(row, "已完成", new Rect(w - 89 * u, 0, 88 * u, 82 * u), s).style.color = Mint;
            }
        }

        private void DrawEntry(bool animate)
        {
            _detail.Clear();
            _window = _shutter = null;
            _scene = _halo = null;
            float u = _u;
            float s = u / U;
            float w = _detail.style.width.value.value;
            float cx = w / 2;
            var task = _rows.Count == 0 ? default : _journal.Entries[_rows[_index]];
            var picture = _rows.Count == 0 ? null : _journal.Picture(task.Id);
            if (picture != _picture)
            {
                Destroy(_preview);
                _preview = null;
                _picture = picture;
                if (picture != null && !_thumbnailsByPicture.ContainsKey(picture))
                    _thumbnailsByPicture.Add(picture, SaveScreenshot.Decode(picture));
                _previewChecked = false;
            }
            if (_rows.Count == 0)
            {
                Emblem(_detail, new Rect(0, 140 * u, w, 340 * u), Load<Texture2D>("UI/Party/Tasks"));
                return;
            }
            _halo = Add(_detail, new Image { image = Load<Texture2D>("UI/Party/CatalogueHalo"), tintColor = Gold },
                new Rect(cx - 248 * u, -56 * u, 496 * u, 496 * u));
            _halo.style.opacity = .39f;
            float width = 512 * u;
            var frame = Box(_detail, new Rect(cx - width / 2, 0, width, 384 * u), "border");
            frame.generateVisualContent += DrawCorners;
            _window = Box(frame, new Rect(6 * u, 6 * u, 500 * u, 372 * u));
            _window.style.overflow = Overflow.Hidden;
            _shutter = Box(_window, new Rect(0, 0, 500 * u, 372 * u));
            _shutter.style.overflow = Overflow.Hidden;
            _shutter.style.backgroundColor = new Color(.094f, .059f, .098f);
            _scene = Add(_shutter, new Image { image = Photo != null ? Photo : _menu.Backdrop, scaleMode = ScaleMode.ScaleAndCrop },
                new Rect(0, 0, 500 * u, 372 * u));
            if (Photo != null && !_previewChecked)
                _scene.schedule.Execute(() => _ = ShowPreviewAsync(_scene)).StartingIn(PreviewDelayMs);
            if (_scene.image == null)
                Landscape(_scene, new Rect(0, 0, 500 * u, 372 * u));
            var caption = Box(_scene, new Rect(0, 283 * u, 500 * u, 89 * u));
            caption.generateVisualContent += c => MenuArt.Gradient(c, c.visualElement.contentRect, Color.clear, new Color(0, 0, .05f, .85f), true);
            Diamond(caption, 24 * u, 61 * u, 9 * u, Gold);
            string source = Photo != null ? T("任务留影", "任務留影") : _scene.image != null ? T("当前场景", "當前場景") : T("暂无留影", "暫無留影");
            Text(caption, source, new Rect(45 * u, 34 * u, 400 * u, 54 * u), .96f * s);
            var words = Box(_detail, new Rect(0, 404 * u, w, 238 * u), "stats");
            string kind = task.IsMainTask ? T("主线", "主線") : T("支线", "支線");
            string state = _journal.Completed(task.Id) ? "已完成" : T("进行中", "進行中");
            Text(words, kind + "  ·  " + state, new Rect(0, 0, w, 48 * u), 1.08f * s, "gold", TextAnchor.MiddleCenter);
            for (int i = 0; i < 2; i++)
            {
                var rule = Box(words, new Rect(cx + (i == 0 ? -205 : 105) * u, 24 * u, 100 * u, 1));
                rule.generateVisualContent += MenuArt.DrawAccent;
                if (i == 0)
                    rule.style.scale = new Scale(new Vector2(-1, 1));
            }
            Text(words, task.Title, new Rect(0, 48 * u, w, 61 * u), 2.13f * s, null, TextAnchor.MiddleCenter);
            var body = Text(words, task.Description, new Rect(10 * u, 122 * u, w - 20 * u, 116 * u),
                1.19f * s, "muted", TextAnchor.UpperLeft);
            body.style.whiteSpace = WhiteSpace.Normal;
            _opened = animate ? Time.unscaledTime : -1;
            if (animate)
                Enter(words, 25);
        }

        protected override void RefreshBackdrop()
        {
            base.RefreshBackdrop();
            if (_scene != null && Photo == null)
                DrawEntry(false);
        }

        private async System.Threading.Tasks.Task ShowPreviewAsync(Image image)
        {
            byte[] bytes = await SaveSlotStore.ReadTaskPreview(_picture);
            if (image != _scene || image.panel == null || !this)
                return;
            _previewChecked = true;
            var preview = SaveScreenshot.Decode(bytes, display: true);
            if (preview == null)
                return;
            _preview = preview;
            image.image = preview;
        }

        protected override void OnFrame()
        {
            base.OnFrame();
            if (_window == null || !Interactive)
                return;
            _halo.style.rotate = new Rotate(new Angle(Time.unscaledTime * 4));
            if (_opened < 0)
                return;
            // Open the photograph from the fold without stretching its contents.
            float t = Mathf.Clamp01((Time.unscaledTime - _opened) / .38f);
            float inset = Mathf.Pow(1 - t, 3) * 248 * _u;
            // Two opposing clip edges reveal the scene while its net translation stays zero.
            _window.style.translate = new Translate(inset, 0);
            _shutter.style.translate = new Translate(-2 * inset, 0);
            _scene.style.translate = new Translate(inset, 0);
            if (t >= 1)
                _opened = -1;
        }
    }
}
#endif
