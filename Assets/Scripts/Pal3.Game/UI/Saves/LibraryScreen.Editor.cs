// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Toolkit
{
    using System;
    using System.Collections.Generic;
    using global::Pal3.ResourceBrowser;
    using Party;
    using UnityEngine;
    using UnityEngine.UIElements;
    using UnityEngine.InputSystem;

    internal sealed class DraftPanel
    {
        internal string Source;
        internal string[] Icons;
        internal string Hint;
        internal string Category;
        internal string Query;
        internal bool Sources;
        internal bool Grid;
        internal bool Home;
        internal Texture Shot;
        internal (string Name, int Level, Texture Portrait)[] Members;
        internal int Actor;
        internal Action<int> ChooseActor;
        internal PartyMenu Models;
        internal int Item;
    }

    internal sealed partial class LibraryScreen
    {
        private const int GridColumns = 4;
        private const TextAnchor Center = TextAnchor.MiddleCenter;
        private static readonly Color GoldInk = new Color32(255, 224, 161, 255);
        private static readonly Color CoolInk = new Color32(189, 222, 243, 255);

        private bool DraftGrid => _data?.Draft?.Grid == true && !_data.Keypad;

        private bool MoveDraft(MenuCommand command)
        {
            if (command is not (MenuCommand.Previous or MenuCommand.Next or MenuCommand.Left or MenuCommand.Right))
                return false;
            int count = _data.Rows.Count;
            if (_focus >= count && !_data.Keypad)
            {
                if (command is MenuCommand.Previous or MenuCommand.Next && count > 0)
                    Focus(_data.Index);
                else
                    Focus(Mathf.Clamp(_focus + (command is MenuCommand.Previous or MenuCommand.Left ? -1 : 1),
                        count, count + _data.Tools.Count - 1));
                return true;
            }
            if (!DraftGrid)
                return false;
            int delta = command switch
            {
                MenuCommand.Previous => -GridColumns,
                MenuCommand.Next => GridColumns,
                MenuCommand.Left => -1,
                _ => 1
            };
            int next = _focus + delta;
            if (next < 0 || next >= count)
            {
                if (UsingJoystick && command is MenuCommand.Left or MenuCommand.Right && _data.Switch != null)
                    SwitchTab(delta);
                else if (command == MenuCommand.Next && _focus / GridColumns < (count - 1) / GridColumns)
                    Focus(count - 1);
                else if (_data.Tools.Count > 0)
                    Focus(count);
            }
            else
                Focus(next);
            return true;
        }

        private void LayoutDraft(bool tall, bool animate)
        {
            ReleaseDraftArt();
            var panel = _data.Draft;
            float w = Mathf.Min(_safe.width * .93f, _safe.height * 1.75f);
            float h = _safe.height * .94f;
            float u = _unit = Mathf.Min(w / (tall ? 34 : 60), h / (tall ? 58 : 34));
            float x = _safe.center.x - w / 2;
            float y = _safe.center.y - h / 2;
            float line = Mathf.Max(3.2f * u, Mathf.Min(44, 3.8f * u));
            float bottom = y + h - line;
            DraftHeader(x, y, w, line, tall);
            if (panel.Sources && _data.Rows.Count == 0)
            {
                float center = _safe.center.y;
                Landscape(_page, new Rect(x, center - 10 * u, w, 9 * u), 210);
                Text(_page, "暂无本地存档", new Rect(x, center, w, 2.4f * u), 1.5f, "gold", Center);
                Text(_page, _data.Description, new Rect(x, center + 2.45f * u, w, 2 * u), 1, "muted", Center);
                DraftFooter(_safe.center.x - 8 * u, center + 5.6f * u, 16 * u, line);
                Highlight();
                return;
            }
            DraftFooter(x, bottom, w, line);
            y += line * (tall && panel.Icons != null ? 3 : 1) + .85f * u;
            float body = bottom - y - .85f * u;
            float width = tall ? w : w * (DraftGrid ? .52f : .445f);
            float space = tall ? body * .57f : body;
            bool listFirst = DraftGrid || panel.Sources;
            _preview = tall ? new Rect(x, y, w, body - space - u) :
                new Rect(listFirst ? x + width + w * .045f : x, y, w * .955f - width, body);
            if (tall)
                y += body - space;
            else if (!listFirst)
                x += w - width;
            if (_data.Keypad)
            {
                DrawKeys(new Rect(x, y, width, space));
                Highlight();
                Detail();
                return;
            }

            int count = _data.Rows.Count;
            int capacity = DraftGrid ? GridColumns * 3 : Mathf.Clamp((int)((space - line) / (2.7f * u)), 1, 8);
            int start = _data.Index / capacity * capacity;
            if (start != _start || _capacity != capacity)
                _data.ReleasePictures?.Invoke();
            _start = start;
            _capacity = capacity;
            string title = _data.Status ?? panel.Category ?? _data.Title;
            if (!string.IsNullOrEmpty(panel.Query))
                title += "  ·  " + panel.Query;
            float side = Mathf.Max(44, 3 * u);
            float heading = count > capacity ? width - side * 3.6f : width;
            var bar = new Rect(x, y, heading, line);
            if (panel.Category != null)
            {
                var filter = DraftButton(bar, _data.Tools[0]);
                Text(filter, "◆  " + title + "  〉", new Rect(.5f * u, 0, heading - u, line), 1, "gold");
            }
            else
                Text(_page, "◆  " + title, bar, 1.04f, "gold");
            if (count > capacity)
            {
                Arrow(x + heading, y + line / 2, -1);
                Arrow(x + width - side, y + line / 2, 1);
                Text(_page, $"{start / capacity + 1} / {(count + capacity - 1) / capacity}",
                    new Rect(x + heading + side, y, side * 1.6f, line), .91f, "muted", Center);
            }
            y += line;
            space -= line;
            Box(_page, new Rect(x, y, width, 1), "line");
            float row = Mathf.Min(4.5f * u, space / Mathf.Min(capacity, Mathf.Max(4, count)));
            if (count == 0)
                Text(_page, "没有符合条件的项目", new Rect(x, y, width, space), 1, "muted", Center);
            for (int i = start; i < Mathf.Min(start + capacity, count); i++)
            {
                int n = i - start;
                var entry = _data.Rows[i];
                var rect = new Rect(x, y + n * row, width, row);
                if (DraftGrid)
                {
                    float step = width / GridColumns;
                    DraftTile(entry, new Rect(x + n % GridColumns * step, y + n / GridColumns * space / 3 + .24f * u,
                        step - .22f * u, space / 3 - .32f * u));
                }
                else if (panel.Sources)
                    Row(entry, i, rect);
                else
                    DraftRow(entry, i, rect);
            }

            Highlight(animate);
            Detail(animate);
        }

        private void DraftHeader(float x, float y, float w, float line, bool tall)
        {
            float u = _unit;
            BackButton(new Rect(x, y, w, line), line, y + line / 2, Command.Back);
            Text(_page, "逆天改命", new Rect(x + line + .4f * u, y, 6 * u, line), 1.2f, "gold");
            if (_data.Tabs != null)
            {
                float left = tall ? x : x + 9.7f * u;
                int columns = tall ? 5 : _data.Tabs.Length;
                float step = (x + w - left) / columns;
                if (tall)
                    y += line;
                for (int i = 0; i < _data.Tabs.Length; i++)
                {
                    bool active = _data.Tab == i;
                    var rect = new Rect(left + i % columns * step, y + i / columns * line, step, line);
                    var tab = TabButton(_page, rect, i, active);
                    if (_data.Keypad)
                    {
                        tab.pickingMode = PickingMode.Ignore;
                        if (!active)
                            tab.style.opacity = .55f;
                    }
                    float offset = (step - 3.6f * u) / 2;
                    Add(tab, new Image { image = DraftIcon(i), uv = IconUV(i), tintColor = active ? GoldInk : CoolInk },
                        new Rect(offset, (line - u) / 2, u, u));
                    Text(tab, _data.Tabs[i], new Rect(offset + 1.35f * u, 0, 2.4f * u, line), 1, active ? "gold" : "muted");
                    if (active)
                    {
                        Box(tab, new Rect(.1f * step, line - 2, .8f * step, 2), "underline");
                        var spark = Box(tab, new Rect(step / 2 - u * .22f, line - u * .22f, u * .44f, u * .44f), "underline");
                        spark.style.rotate = new Rotate(new Angle(45));
                    }
                }
                if (tall)
                    y += line;
            }
            else
                Text(_page, _data.Draft.Sources ? "选择存档" : "全局设置", new Rect(x + w / 2, y, w / 2, line), 1.12f, "gold", TextAnchor.MiddleRight);
            Box(_page, new Rect(x, y + line, w, 1), "line");
        }

        private Texture2D DraftIcon(int i)
        {
            string icon = _data.Draft.Icons?[i] ?? "System";
            return Load<Texture2D>(icon.Contains('/') ? "UI/" + icon : "UI/Party/" + icon);
        }

        private Rect IconUV(int i) => _data.Draft.Icons?[i] == "CatalogueIcons"
            ? new Rect(1f / 3, 0, 1f / 3, 1) : new Rect(0, 0, 1, 1);

        private VisualElement DraftButton(Rect rect, LibraryPage.Entry entry)
        {
            var button = HitBox(_page, rect, entry);
            button.AddToClassList("draft-cell");
            _buttons.Add(button);
            return button;
        }

        private void DraftFooter(float x, float y, float width, float line)
        {
            float u = _unit;
            var panel = _data.Draft;
            bool empty = panel.Sources && _data.Rows.Count == 0;
            if (!empty)
                Box(_page, new Rect(x, y, width, 1), "line");
            int first = !_data.Keypad && panel.Category != null ? 1 : 0;
            float right = x + width;
            float step = Mathf.Min(7.6f * u, width / Mathf.Max(1, _data.Tools.Count - first));
            for (int i = _data.Tools.Count - 1; i >= first; i--)
            {
                var action = _data.Tools[i];
                float w = empty ? width / 2 : Mathf.Min(step, Mathf.Max(5, action.Name.Length + 2) * u);
                right -= w;
                var rect = new Rect(right + .48f * u, y + .58f * u, w - .48f * u, line - .7f * u);
                var hit = DraftButton(rect, action);
                hit.AddToClassList("tool");
                bool primary = action.Name is "另存副本" or "应用" or "打开存档文件" || _data.Keypad && action.Name == "查找";
                if (primary)
                    hit.AddToClassList("draft-primary");
                Text(hit, action.Name, new Rect(Vector2.zero, rect.size), .94f, primary ? "gold" : null, Center);
            }
            if (empty || right - x < 3 * u)
                return;
            _footer = new Rect(x, y + .24f * u, right - x, line);
            _hints = Box(_page, _footer);
            Hints();
        }

        private void DrawKeys(Rect bounds)
        {
            float u = _unit;
            float w = bounds.width;
            float line = 2.8f * u;
            Text(_page, _data.Draft.Item > 0 ? "修改数量" : _data.Title, new Rect(bounds.x, bounds.y, w, line), 1.14f, "gold");
            Box(_page, new Rect(bounds.x, bounds.y + line, w, 1), "line");
            float step = w / 3;
            float height = (bounds.height - line - .6f * u) * 3 / _data.Rows.Count;
            for (int i = 0; i < _data.Rows.Count; i++)
            {
                var entry = _data.Rows[i];
                var rect = new Rect(bounds.x + i % 3 * step, bounds.y + line + .6f * u + i / 3 * height, step - .4f * u, height - .36f * u);
                var hit = DraftButton(rect, entry);
                hit.AddToClassList("tool");
                Text(hit, entry.Name, new Rect(Vector2.zero, rect.size), i < 12 ? 1.22f : 1, i < 12 ? null : "muted", Center);
            }
        }

        private void DraftRow(LibraryPage.Entry entry, int index, Rect rect)
        {
            float u = _unit;
            float w = rect.width;
            float h = rect.height;
            var hit = DraftButton(rect, entry);
            hit.AddToClassList("row");
            Box(hit, new Rect(0, h, w, 1), "line");
            Box(hit, new Rect(0, 0, w, h), "wash").generateVisualContent += MenuArt.DrawFocus;
            float left = .8f * u;
            if (_data.Draft.Home && index > 0)
            {
                Portrait(hit, index - 1, new Rect(left, 0, h, h));
                left += h + .52f * u;
            }
            else if (_data.Draft.Models != null)
            {
                if (entry.Item > 0)
                    QueueIcon(hit, entry.Item, new Rect(left, .08f * h, h, h * .84f));
                left += h + .52f * u;
            }
            float end = entry.Toggle.HasValue ? 4.3f * u : 2.2f * u;
            float value = Mathf.Min(w - left - end - 4 * u, Mathf.Max(3, entry.Value.Length + .5f) * u);
            float start = w - end - value;
            Text(hit, entry.Name, new Rect(left, 0, start - left, h), 1.03f, "word");
            Text(hit, entry.Value, new Rect(start, 0, value, h), .96f, "muted", TextAnchor.MiddleRight).name = "value";
            if (entry.Toggle is bool on)
            {
                hit.EnableInClassList("on", on);
                AddToggleTrack(hit, w - .7f * u, h / 2, 2.9f * u);
            }
            else
                Text(hit, "〉", new Rect(w - 2 * u, 0, 2 * u, h), 1, "gold", Center);
            if (entry.ValueOnly)
                ValueTarget(hit, new Rect(start, 0, w - start, h));
            if (entry.Fraction is float fraction)
            {
                Color fill = index == 2 ? new Color32(255, 148, 128, 255) : index == 3 ? GoldInk : new Color32(116, 218, 250, 255);
                float length = w - 16 * u;
                var track = Box(hit, new Rect(5.7f * u, h * .5f, length, .17f * u), "line");
                Box(track, new Rect(0, 0, length * Mathf.Clamp01(fraction), .17f * u)).style.backgroundColor = fill;
            }
        }

        private void DraftTile(LibraryPage.Entry entry, Rect rect)
        {
            float u = _unit;
            var hit = DraftButton(rect, entry);
            hit.AddToClassList("row");
            float w = rect.width;
            float h = rect.height;
            if (entry.Item > 0)
                QueueIcon(hit, entry.Item, new Rect(w * .15f, .55f * u, w * .7f, h - 2.55f * u));
            else
                Emblem(hit, new Rect(0, 0, w, h - 1.7f * u), DraftIcon(_data.Tab));
            string badge = _data.Draft.Category != null ? "×" + entry.Value : "";
            if (entry.Value == "当前")
                badge = entry.Item == 0 ? "当前" : "已装备";
            Text(hit, badge, new Rect(0, 0, w - .38f * u, 1.56f * u), .83f, "muted", TextAnchor.MiddleRight);
            Text(hit, entry.Name, new Rect(0, h - 2 * u, w, 1.8f * u), entry.Name.Length > 6 ? .78f : .95f, null, Center);
        }

        private void Portrait(VisualElement parent, int id, Rect bounds)
        {
            var texture = _data.Draft.Members[id].Portrait;
            float height = 1 - (MenuArt.Hairline(MainMenu.Expansion, id) - 24) / 512f;
            float width = Mathf.Min(bounds.width, bounds.height / (2 * height));
            var art = Box(parent, new Rect(bounds.center.x - width / 2, bounds.y, width, bounds.height));
            art.generateVisualContent += c => MenuArt.DrawPortrait(c, texture, new Rect(0, 0, 1, height));
        }

        private void DraftDetail(DraftPanel panel)
        {
            ReleaseExhibit();
            float u = _unit;
            float w = _preview.width;
            float h = _preview.height;
            float y = 0;
            bool actor = panel.Members != null && !panel.Home;
            if (panel.ChooseActor != null)
            {
                float step = w / panel.Members.Length;
                float height = Mathf.Min(4.6f * u, h * .2f);
                for (int i = 0; i < panel.Members.Length; i++)
                {
                    int id = i;
                    var chip = HitBox(_detail, new Rect(i * step, 0, step - .45f * u, height), (Action)(() => panel.ChooseActor(id)));
                    chip.AddToClassList("draft-cell");
                    chip.EnableInClassList("selected", i == panel.Actor);
                    Portrait(chip, i, new Rect(0, .1f * u, step - .45f * u, height - 1.35f * u));
                    Text(chip, panel.Members[i].Name, new Rect(0, height - 1.45f * u, step - .45f * u, 1.42f * u), .91f, null, Center);
                }
                y = height + .38f * u;
            }

            var row = Current;
            int item = _data.Keypad ? panel.Item : row?.Item ?? 0;
            string title = _data.Keypad ? _data.Title : row?.Name ?? _data.Title;
            string body = _data.Keypad ? panel.Hint : row?.Detail ?? panel.Hint;
            string caption = null;
            float art = (h - y) * (_data.Keypad ? .49f : DraftGrid ? .50f : .64f);
            if (DraftGrid || _data.Keypad)
                art = Mathf.Min(art, Mathf.Max(4 * u, h - 12 * u));
            if (item > 0 && (DraftGrid || _data.Keypad))
            {
                body = ItemDetails.CleanServiceText(body);
                var stage = HitBox(_detail, new Rect(0, y, w, art), Command.Rotate, null);
                ItemPage.Seal(stage, w, art);
                Exhibit(stage, item, new Rect(w * .19f, art * .16f, .62f * w, .68f * art));
                caption = $"编号 {item}" + (DraftGrid ? "   ·   " + (panel.Category != null ? $"持有 {row.Value} 件" : panel.Hint) : "");
            }
            else if (actor)
            {
                var member = panel.Members[panel.Actor];
                float side = Mathf.Min(art, w);
                Add(_detail, new Image { image = Load<Texture2D>("UI/Party/CatalogueGlow"), tintColor = CoolInk },
                    new Rect((w - side) / 2, y, side, side)).style.opacity = .45f;
                Add(_detail, new Image { image = Load<Texture2D>("UI/Party/CatalogueHalo"), tintColor = GoldInk },
                    new Rect((w - side) / 2, y, side, side)).style.opacity = .55f;
                Portrait(_detail, panel.Actor, new Rect(0, y, w, art));
                title = $"{member.Name}   Lv. {member.Level}";
            }
            else if (panel.Home && !_data.Keypad)
            {
                var frame = Box(_detail, new Rect(0, y, w, art), "frame");
                if (panel.Shot != null)
                    Add(frame, new Image { image = panel.Shot, scaleMode = ScaleMode.ScaleAndCrop }, new Rect(5, 5, w - 10, art - 10));
                else
                    Landscape(frame, new Rect(0, 0, w, art));
                frame.generateVisualContent += DrawCorners;
                title = panel.Source;
            }
            else
            {
                Emblem(_detail, new Rect(0, y, w, art), DraftIcon(_data.Tab), IconUV(_data.Tab));
                if (!_data.Keypad && !DraftGrid && row?.Value.Length <= 16)
                    caption = row.Value;
            }
            y += art;
            if (caption != null)
            {
                Text(_detail, caption, new Rect(0, y, w, 1.5f * u), .94f, "muted", Center);
                y += 1.5f * u;
            }
            Text(_detail, title, new Rect(0, y, w, 2.3f * u), title.Length > 13 ? 1.12f : 1.52f, "gold", Center);
            y += 2.4f * u;
            if (_data.Keypad)
            {
                Text(_detail, _data.Status, new Rect(0, h - 5 * u, w, 2.6f * u), 1.53f, "gold", Center).name = "number";
                Text(_detail, _data.Description, new Rect(0, h - 2.4f * u, w, 2.1f * u), .95f, "muted", Center).name = "range";
                h -= 5 * u;
            }
            else if (DraftGrid && row != null)
            {
                var hit = HitBox(_detail, new Rect((w - 10 * u) / 2, h - 3.3f * u, 10 * u, 2.9f * u), Command.Open);
                hit.AddToClassList("tool");
                hit.AddToClassList("draft-primary");
                Text(hit, row.Verb + "  〉", new Rect(0, 0, 10 * u, 2.9f * u), 1.02f, "gold", Center);
                h -= 3.65f * u;
            }
            if (h > y && !string.IsNullOrWhiteSpace(body))
                ReadingArea(_detail, new Rect(.65f * u, y, w - 1.3f * u, h - y), body, true);
            else if (_prompts.Mode == MenuDevice.Gamepad)
                Hints();
        }

        private readonly List<(Image Icon, int Item, double RetryAt)> _draftIcons = new();
        private ResourceModelPreview _exhibit;
        private Image _modelArt;
        private int _exhibitSize;
        private bool _turned;

        private void RotateDraft(Vector2 turn)
        {
            if (_exhibit == null)
                return;
            Vector2 orbit = _exhibit.Orbit + turn;
            _exhibit.SetOrbit(orbit.x, Mathf.Clamp(orbit.y, -66, 79));
            _turned = true;
        }

        private void QueueIcon(VisualElement parent, int id, Rect bounds)
        {
            var icon = Add(parent, new Image { scaleMode = ScaleMode.ScaleToFit }, bounds);
            _draftIcons.Add((icon, id, 0));
        }

        private void UpdateDraftArt()
        {
            if (_exhibit != null && !ScrollableDetail && Gamepad.current is { enabled: true } pad)
            {
                var stick = pad.rightStick.ReadValue();
                if (stick.sqrMagnitude > .04f)
                {
                    ChangeDevice(pad);
                    RotateDraft(new Vector2(stick.x, -stick.y) * (140 * Time.unscaledDeltaTime));
                }
            }
            if (_turned)
            {
                _turned = false;
                RenderDraftModel(_modelArt, _data.Keypad ? _data.Draft.Item : Current.Item);
            }
            // Load at most one icon per frame, including retries after a lost render surface.
            for (int i = 0; i < _draftIcons.Count; i++)
            {
                var (icon, item, retryAt) = _draftIcons[i];
                if (icon.image != null && (icon.image is not RenderTexture rt || rt.IsCreated()))
                    continue;
                if (Time.unscaledTimeAsDouble < retryAt)
                    continue;
                var result = _data.Draft.Models.Thumbnail(item);
                icon.image = result.Image;
                if (result.Image == null && result.RetryAt == 0)
                    icon.image = DraftIcon(_data.Tab);
                _draftIcons[i] = (icon, item, result.RetryAt);
                break;
            }
        }

        private void Exhibit(VisualElement stage, int item, Rect rect)
        {
            var art = _modelArt = Add(stage, new Image { scaleMode = ScaleMode.ScaleToFit }, rect);
            if (DraftGrid && _buttons.Find(button => button.userData == Current)?.Q<Image>() is { } tile)
                art.image = tile.image;
            _exhibitSize = Mathf.Clamp(Mathf.CeilToInt(rect.height * 1.25f), 256, 768);
            art.schedule.Execute(() => RenderDraftModel(art, item)).StartingIn(PreviewDelayMs);
        }

        private void RenderDraftModel(Image art, int item)
        {
            try
            {
                _exhibit ??= _data.Draft.Models.Inspect(item);
                if (_exhibit != null)
                {
                    art.image = _exhibit.RenderIsolated(_exhibitSize, _exhibitSize, Color.clear);
                    if (art.image != null)
                        return;
                }
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Unable to preview item {item}: {error.Message}");
            }
            ReleaseExhibit();
            art.image = _data.Draft.Models.Thumbnail(item).Image ?? DraftIcon(_data.Tab);
            if (_prompts.Mode == MenuDevice.Gamepad)
                Hints();
        }

        private void ReleaseDraftArt()
        {
            _draftIcons.Clear();
            ReleaseExhibit();
        }

        private void ReleaseExhibit()
        {
            _turned = false;
            _modelArt = null;
            _exhibit?.Dispose();
            _exhibit = null;
        }
    }
}
