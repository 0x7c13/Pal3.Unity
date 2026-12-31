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
        private SaveEntry _highlightedEntry;
        private ListView _list;
        private ScrollView _scroll;
        private VisualElement _preview;
        private Rect _previewRect;
        private Label _actionLabel;

        private Rect LoadTabs(Rect area)
        {
            area.height = Mathf.Max(40, 3 * _unit);
            var filters = area;
            if (_model.Selected != null)
                filters.xMax = SortButton(area);
            Tabs(filters, _model.Filter, 1.1f, "全部", T("手动", "手動"), T("自动", "自動"));
            return area;
        }

        private float SortButton(Rect strip)
        {
            float width = Mathf.Min(strip.width * .35f, _unit * 8);
            var button = ActionBox(_page, new Rect(strip.xMax - width, strip.y, width, strip.height), SaveAction.Sort);
            Box(button, new Rect(0, strip.height * .18f, 1, strip.height * .64f), "line");
            _sort = Text(button, "", new Rect(0, 0, width, strip.height), .94f, "gold", TextAnchor.MiddleCenter);
            return strip.xMax - width;
        }

        private Rect LibraryButton()
        {
            var rect = _footer;
            if (!_portrait)
                rect.xMin = rect.xMax - 15 * _unit;
            else if (_model.Page is SavePage.Pick or SavePage.Compare)
                rect.xMin = rect.center.x;
            return rect;
        }

        private void Library(bool pick)
        {
            if (!_model.Ready)
            {
                LoadingLibrary();
                return;
            }
            if (_model.Selected == null)
            {
                if (_model.Title)
                    Backdrop(null);
                EmptyLibrary();
                return;
            }

            var (preview, area) = Columns();
            _previewRect = new Rect(Vector2.zero, preview.size);
            _preview = Box(_page, preview);
            float u = _unit;
            Rect strip;
            if (pick)
            {
                strip = new Rect(area.x, area.y, area.width, Mathf.Max(40, 3 * u));
                float right = SortButton(strip);
                Text(_page, T("手动存档", "手動存檔"), new Rect(strip.x, strip.y, right - strip.x, strip.height), 1.05f, "caption");
                Hero(_preview, _previewRect, _model.Current);
            }
            else
                strip = LoadTabs(area);
            Hints();

            area.yMin = strip.yMax;
            Box(_page, new Rect(area.x, area.y, area.width, 1), "line");
            _actionLabel = Button(LibraryButton(), SaveAction.Check, "", "primary", false);
            float height = Mathf.Max(46, Mathf.Floor(area.height / 5));
            _list = new ListView
            {
                selectionType = SelectionType.None,
                fixedItemHeight = height,
                makeItem = () => MakeRow(area.width, height),
                bindItem = BindRow,
                unbindItem = UnbindRow,
                itemsSource = _model.Rows
            };
            _scroll = SmoothScroll(_list.Q<ScrollView>());
            Add(_page, _list, area);
            _list.pickingMode = PickingMode.Position;
            _list.focusable = false;
            _scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _scroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            _scroll.mouseWheelScrollSize = height;
            Select(_model.Index, initial: true);
        }

        private sealed class SaveRow : VisualElement
        {
            internal int Index;
            internal SaveEntry Entry;
            internal Label Number;
            internal Label Location;
            internal Label Date;
            internal Image Thumb;
            internal VisualElement Placeholder;
        }

        private SaveRow MakeRow(float w, float h)
        {
            var row = new SaveRow();
            row.AddToClassList("action");
            AddWash(row, w, h);
            // Only a click opens the comparison. Scrolling and load previews never submit a slot.
            row.RegisterCallback<ClickEvent>(e =>
            {
                if (row.Entry == null || !TryAcceptClick(e))
                    return;
                var entry = row.Entry;
                Select(row.Index);
                UiSound.Play();
                if (row.Entry != entry || _model.Selected != entry)
                    return;
                if (_model.Page == SavePage.Pick)
                    Go(SavePage.Compare);
                else
                    Feedback.Play(row, e.localPosition);
            });
            float u = _unit;
            float size = Mathf.Min(w * .117f, h * .81f);
            var dial = new Rect(0, (h - size) / 2, size, size);
            Box(row, dial, "marker").generateVisualContent += MenuArt.DrawDial;
            row.Number = Text(row, "", dial, 1.05f, "caption", TextAnchor.MiddleCenter);
            float thumb = Mathf.Min(w * .225f, h * 1.12f);
            row.Thumb = Add(row, new Image { name = "thumb", scaleMode = ScaleMode.ScaleAndCrop },
                new Rect(size + .55f * u, .155f * h, thumb, h * .69f));
            row.Thumb.style.backgroundColor = new Color(0, 0, 0, .24f);
            row.Placeholder = Landscape(row.Thumb, new Rect(0, 0, thumb, h * .69f), 180);
            float x = size + thumb + 1.3f * u;
            float width = w - x - .75f * u;
            row.Location = Text(row, "", new Rect(x, h * .08f, width, h * .46f), 1.14f, "caption");
            row.Date = Text(row, "", new Rect(x, .51f * h, width, .38f * h), .88f, "muted");
            Box(row, new Rect(0, h - 1, w, 1), "line");
            return row;
        }

        private void BindRow(VisualElement element, int index)
        {
            var row = (SaveRow)element;
            var entry = _model.Rows[index];
            row.Entry = entry;
            row.Index = index;
            row.name = $"slot-{entry.Slot:00}";
            HighlightRow(row);
            row.Number.text = entry.Automatic > 0 ? "↶" : $"{entry.Slot:00}";
            row.Location.text = entry.Location;
            string tag = entry.Backup ? T("备份 · ", "備份 · ") : entry.Automatic > 0 ? T("自动 · ", "自動 · ") : "";
            row.Date.text = $"{tag}{entry.Date:MM / dd  HH:mm}";
            row.Thumb.image = Picture(entry, row);
            row.Placeholder.style.display = row.Thumb.image == null ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void HighlightRow(SaveRow row)
        {
            bool selected = row.Index == _model.Index;
            Feedback.Select(row, selected, animate: row.Entry != _highlightedEntry);
            if (selected)
                _highlightedEntry = row.Entry;
        }

        private void UnbindRow(VisualElement element, int index)
        {
            var row = (SaveRow)element;
            if (Feedback.parent == row)
                Feedback.Stop();
            row.RemoveFromClassList("chosen");
            row.Thumb.image = null;
            // ListView can bind the replacement row before unbinding the old one.
            if (row.Entry is { } entry && entry != _model.Selected && _pictures.TryGetValue(entry, out var picture) && picture.Owner == row)
                ReleasePicture(entry);
            row.Entry = null;
        }

        private void ReleasePicture(SaveEntry entry)
        {
            if (_pictures.Remove(entry, out var picture) && picture.Texture != null)
                Destroy(picture.Texture);
        }

        private bool SelectionVisible()
        {
            // A wheel or touch drag can move the highlighted slot completely out of sight.
            float center = (_model.Index + .5f) * _list.fixedItemHeight - _scroll.scrollOffset.y;
            if (center >= 0 && center <= _scroll.contentViewport.layout.height)
                return true;
            _list.ScrollToItem(_model.Index);
            Notify(T("请核对选中的存档", "請核對選中的存檔"));
            return false;
        }

        private void Select(int index, bool initial = false)
        {
            var previous = _model.Selected;
            if (previous == null)
                return;
            int old = _model.Index;
            _model.Select(index);
            var entry = _model.Selected;
            if (!initial)
            {
                _list.ScrollToItem(_model.Index);
                if (old == _model.Index)
                    return;
                var former = _list.GetRootElementForIndex(old);
                if (former == null)
                    ReleasePicture(previous);
                else
                    Feedback.Select(former, false);
                if (_list.GetRootElementForIndex(_model.Index) is SaveRow current)
                    HighlightRow(current);
            }
            else if (index > 0)
                _list.schedule.Execute(() => _list.ScrollToItem(_model.Index));

            if (_model.Page == SavePage.Pick)
            {
                _actionLabel.text = T($"核对 {entry.Slot:00} 号存档", $"核對 {entry.Slot:00} 號存檔");
                return;
            }
            _actionLabel.text = T("读取", "讀取") + Kind(entry, compact: entry.Backup);
            if (_model.Title)
                Backdrop(entry);
            _preview.Clear();
            Hero(_preview, _previewRect, entry, defer: !initial);
        }

        private string Kind(SaveEntry entry, bool compact = false)
        {
            if (entry == _model.Current)
                return T("当前进度", "目前進度");
            string label = entry.Automatic > 0 ? T("自动", "自動") : T("手动", "手動");
            if (!compact)
                label += T("存档", "存檔");
            int number = entry.Automatic > 0 ? entry.Automatic : entry.Slot;
            return $"{label} {number:00}" + (entry.Backup ? T(" · 备份", " · 備份") : "");
        }

        private void Hero(VisualElement parent, Rect r, SaveEntry entry, string heading = null, bool defer = false)
        {
            float u = _unit;
            bool compare = heading != null;
            bool stats = !_portrait || !compare && _height > 660;
            float bottom = stats ? (_compact ? 4.3f : 6.1f) * u : 2.75f * u;
            float top = compare ? (_compact ? 2 : 2.65f) * u : 0;
            float h = Mathf.Min(r.height - top - bottom, r.width * .68f);
            // On square displays two stacked panoramas crop most of the scene.
            // Move the labels beside the image when they would leave too little height.
            if (compare && _portrait && r.width > h * 2.15f)
            {
                float width = r.width * .49f;
                float height = Mathf.Min(r.height, width * .78f);
                Frame(parent, new Rect(r.x, r.center.y - height / 2, width, height), entry, defer);
                float lineHeight = Mathf.Min(r.height / 4, 2.45f * u);
                var line = new Rect(r.x + width + u, r.center.y - lineHeight * 2, r.width - width - u, lineHeight);
                Text(parent, heading, line, 1.08f, entry == _model.Current ? "gold" : "warning");
                line.y += lineHeight;
                Text(parent, entry.Location, line, Mathf.Clamp(line.width / (u * (entry.Location.Length + .5f)), 1, 1.46f));
                line.y += lineHeight;
                Text(parent, T("游玩 ", "遊玩 ") + entry.Time, line, .93f, "muted");
                line.y += lineHeight;
                Text(parent, entry.Date.ToString("yyyy.MM.dd  HH:mm"), line, .86f, "muted");
                return;
            }
            r.y += (r.height - top - bottom - h) / 2;
            if (compare)
            {
                var line = new Rect(r.x, r.y, r.width, top * .8f);
                Text(parent, heading, line, 1.16f, entry == _model.Current ? "gold" : "warning");
                Text(parent, T("游玩 ", "遊玩 ") + entry.Time, line, .93f, "muted", TextAnchor.MiddleRight);
            }
            var picture = new Rect(r.x, r.y + top, r.width, h);
            Frame(parent, picture, entry, defer);
            float y = picture.yMax + (bottom - (stats ? 3.9f : 2.3f) * u) * .52f;
            float dateWidth = Mathf.Min(r.width * .395f, u * 9.1f);
            float size = Mathf.Min(compare || _compact || _portrait ? 1.58f : 1.9f,
                (r.width - dateWidth) / (u * Mathf.Max(1, entry.Location.Length)) - .04f);
            size = Mathf.Max(1, size);
            float placeWidth = Mathf.Min(r.width - dateWidth, (entry.Location.Length + .48f) * size * u);
            Text(parent, entry.Location, new Rect(r.x, y, placeWidth, 2.2f * u), size);
            float space = r.width - placeWidth - dateWidth;
            if (!compare && space > 5.7f * u)
                Text(parent, Kind(entry), new Rect(r.x + placeWidth, y, space, 2.2f * u), .91f, "gold");
            Text(parent, entry.Date.ToString("yyyy.MM.dd  HH:mm"), new Rect(r.xMax - dateWidth, y, dateWidth, 2.2f * u),
                .86f, "muted", TextAnchor.MiddleRight);
            if (!stats)
                return;
            string level = entry.Level.HasValue ? T("  等级 ", "  等級 ") + entry.Level : "";
            float step = Mathf.Min(r.width / (compare ? 2 : 3), 10.5f * u);
            float font = Mathf.Min(1.02f, step / (9.65f * u));
            Stat(0, entry.Leader + level, DrawActor);
            if (!compare)
                Stat(1, T("游玩 ", "遊玩 ") + entry.Time, DrawClock);
            Stat(compare ? 1 : 2, $"{entry.Money:N0} 文", DrawCoin);

            void Stat(int index, string value, Action<MeshGenerationContext> icon)
            {
                float x = r.x + index * step;
                float side = 1.23f * font * u;
                var glyph = Box(parent, new Rect(x, y + 3.14f * u - side / 2, side, side));
                glyph.style.color = (Color)MenuArt.Accent(_model.Expansion ? MenuPalette.Rose : MenuPalette.Blue);
                glyph.generateVisualContent += icon;
                float inset = side * 1.34f;
                Text(parent, value, new Rect(x + inset, y + 2.36f * u, step - inset, 1.55f * u), font);
            }
        }

        private static Painter2D Pen(MeshGenerationContext context, out float scale)
        {
            scale = context.visualElement.contentRect.width / 24;
            var pen = context.painter2D;
            pen.strokeColor = context.visualElement.resolvedStyle.color;
            pen.lineWidth = Mathf.Max(1, 1.45f * scale);
            pen.BeginPath();
            return pen;
        }

        private static void DrawActor(MeshGenerationContext c)
        {
            var pen = Pen(c, out float s);
            pen.Arc(new Vector2(12, 8) * s, 4 * s, Angle.Degrees(0), Angle.Degrees(360));
            pen.Stroke();
            pen.BeginPath();
            pen.Arc(new Vector2(12, 22) * s, 8 * s, Angle.Degrees(184), Angle.Degrees(356));
            pen.Stroke();
        }

        private static void DrawClock(MeshGenerationContext c)
        {
            var pen = Pen(c, out float s);
            pen.Arc(new Vector2(12, 12) * s, 9 * s, Angle.Degrees(0), Angle.Degrees(360));
            pen.Stroke();
            pen.BeginPath();
            pen.MoveTo(new Vector2(12, 6) * s);
            pen.LineTo(new Vector2(12, 12) * s);
            pen.LineTo(new Vector2(16, 14) * s);
            pen.Stroke();
        }

        private static void DrawCoin(MeshGenerationContext c)
        {
            var pen = Pen(c, out float s);
            pen.Arc(new Vector2(12, 12) * s, 9 * s, Angle.Degrees(0), Angle.Degrees(360));
            pen.Stroke();
            pen.BeginPath();
            pen.MoveTo(new Vector2(9, 9) * s);
            pen.LineTo(new Vector2(15, 9) * s);
            pen.LineTo(new Vector2(15, 15) * s);
            pen.LineTo(new Vector2(9, 15) * s);
            pen.ClosePath();
            pen.Stroke();
        }
    }
}
