// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Options
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class SettingsScreen
    {
        private int? _pendingScale;
        private Rect _details;

        private static Texture2D Art(string name) => Load<Texture2D>("UI/Options/" + name);

        private void Layout()
        {
            _safe = SafeArea(GameViewport.Bounds, Screen.width, Screen.height);
            _portrait = _safe.width <= _safe.height;
            _compact = !_portrait && _safe.height <= 500;
            float h = _safe.height;
            float w = Mathf.Min(_safe.width * (_compact ? .94f : _safe.width < h * 1.5f ? .91f : .86f), h * (_compact ? 1.93f : 1.51f));
            float u = _unit = _portrait ? Mathf.Min(w / 25, h / 43) : Mathf.Min(w / (_compact ? 46 : 56), h / (_compact ? 29 : 41));
            float x = _safe.center.x - w / 2;
            float y = _safe.y + h * (_compact ? .016f : _portrait ? .024f : .051f);
            float top = Mathf.Max(44, h * (_compact ? .12f : _portrait ? .055f : .1f));
            float gap = h * (_compact ? .024f : _portrait ? .022f : .053f);
            float bottom = _safe.yMax - (_compact ? gap : .115f * h);
            float start = y + top * (_portrait ? 2 : 1) + gap;
            float height = bottom - start - (_compact ? 0 : gap);
            DragThreshold = Mathf.Max(10, u * .8f);
            Header(new Rect(x, y, w, top));
            Footer(new Rect(x, bottom, w, h * .076f));

            float width = _portrait ? w : w * .49f;
            if (_portrait)
            {
                _details = new Rect(x, start, w, Mathf.Min(.185f * h, w * .35f));
                start += _details.height + gap;
                height -= _details.height + gap;
            }
            else
                _details = new Rect(x + w * .554f, start, w * .446f, height);

            float row = Mathf.Max(44, height / 7);
            float visible = Mathf.Min(row * _items.Count, height);
            var bounds = new Rect(x, start, width, visible);
            Box(_page, new Rect(x, bounds.y - 1, width, 1), "line");
            if (Pinned(0))
            {
                bounds.yMin += row;
                bounds.yMax -= row;
            }
            _list = Scroll(_page, bounds, row);
            if (Pinned(0))
                PluginScroll(bounds, row);
            for (int i = 0; i < _items.Count; i++)
            {
                AddRow(i, width, row);
                if (Pinned(i))
                {
                    _rows[i].style.position = Position.Absolute;
                    Place(_rows[i], x, i == 0 ? start : start + visible - row, width, row);
                }
            }
        }

        // Keep the master switch and import action reachable while browsing long plugin lists.
        private bool Pinned(int index) => Tab == SettingsTab.Plugins && _items.Count > 2 &&
            (index == 0 || index == _items.Count - 1);

        private void PluginScroll(Rect bounds, float row)
        {
            float content = (_items.Count - 2) * row;
            if (content <= bounds.height)
                return;
            float width = Mathf.Max(2, _unit * .14f);
            float scale = bounds.height / content;
            var track = Box(_page, new Rect(bounds.xMax + width, bounds.y, width, bounds.height), "line");
            var thumb = Box(track, new Rect(0, 0, width, bounds.height * scale), "underline");
            var list = _list;
            list.verticalScroller.valueChanged += offset =>
            {
                thumb.style.top = offset * scale;
                _pluginOffset = offset / row;
            };
            if (_pluginOffset > 0)
                list.schedule.Execute(() => list.verticalScroller.value = _pluginOffset * row);
        }

        private static ScrollView Scroll(VisualElement parent, Rect area, float step)
        {
            var scroll = Add(parent, SmoothScroll(new ScrollView(ScrollViewMode.Vertical)
            {
                horizontalScrollerVisibility = ScrollerVisibility.Hidden,
                verticalScrollerVisibility = ScrollerVisibility.Hidden,
                mouseWheelScrollSize = step,
                focusable = false
            }), area);
            scroll.pickingMode = PickingMode.Position;
            return scroll;
        }

        private void Header(Rect r)
        {
            float u = _unit;
            float size = Mathf.Max(44, 2.4f * u);
            BackButton(r, size, r.center.y, Command.Back);
            Text(_page, T("游戏设置", "遊戲設定"), new Rect(r.x + size + .62f * u, r.y, 7.6f * u, r.height), 1.53f);
            var rule = new Rect(r.x, r.yMax + (_portrait ? r.height : 0), r.width, 1);
            if (_portrait)
                r.y += r.height;
            else
                r.xMin += Mathf.Max(r.width * .27f, size + 8.1f * u);
            Box(_page, rule, "line");
            float key = _portrait ? 0 : 2.1f * u;
            _left = Text(_page, "", new Rect(r.x, r.center.y - .7f * u, key, 1.4f * u), .84f, "key", TextAnchor.MiddleCenter);
            _right = Text(_page, "", new Rect(r.xMax - key, r.center.y - .7f * u, key, 1.4f * u), .84f, "key", TextAnchor.MiddleCenter);
            float inset = key * 1.36f;
            float step = (r.width - 2 * inset) / (_tabCount + .6f);
            float x = r.x + inset;
            for (int i = 0; i < _tabCount; i++)
            {
                bool active = i == (int)Tab;
                string name = (_traditional ? TraditionalTabs : Tabs)[i];
                float width = name.Length > 2 ? step * 1.6f : step;
                var tab = TabButton(_page, new Rect(x, r.y, width, r.height), (SettingsTab)i, active);
                float font = _portrait ? 1 : 1.1f;
                float icon = !_portrait && step > 4.25f * u ? 1.45f * u : 0;
                if (icon > 0)
                {
                    float left = (width - icon - name.Length * font * u) / 2;
                    var glyph = Box(tab, new Rect(left, r.height / 2 - .55f * u, 1.1f * u, 1.1f * u), "icon");
                    glyph.style.backgroundImage = Art(Icons[i]);
                }
                Text(tab, name, new Rect(icon, 0, width - icon, r.height), font, active ? "gold" : "muted", TextAnchor.MiddleCenter);
                if (active)
                {
                    float thickness = Mathf.Max(2, u * .11f);
                    Box(tab, new Rect(.1f * width, r.height - thickness, .8f * width, thickness), "underline");
                    Box(tab, new Rect(width / 2 - .2f * u, r.height - .35f * u, .4f * u, .4f * u), "gem");
                }
                x += width;
            }
        }

        private void Footer(Rect r)
        {
            _hints = Root.Q("hints");
            Place(_hints, r.x, r.y + .4f * _unit, r.width, r.height);
            _hints.Q<Label>("move").text = T("选择", "選擇");
            _hints.Q<Label>("adjust").text = T("调整", "調整");
            _hints.Q<Label>("compare").text = T("对比", "對比");
            MenuPrompts.Layout(_hints, .89f * _unit);
            if (_compact)
                return;
            Box(_page, new Rect(r.x, r.y, r.width, 1), "line");
            float u = _unit;
            Text(_page, T("返回时自动保存", "返回時自動儲存"), new Rect(r.xMax - 8 * u, r.y + .4f * u, 8 * u, r.height),
                .92f, "muted", TextAnchor.MiddleRight);
            var check = Box(_page, new Rect(r.xMax - 7.9f * u, r.center.y - .12f * u, u, u), "icon");
            check.style.backgroundImage = Art("check");
        }

        private void AddRow(int index, float width, float height)
        {
            var item = _items[index];
            float u = _unit;
            float font = u * 1.15f;
            var row = new MenuRow<int>(index, item.Title, Art(item.Icon));
            _rows.Add(row);
            if (Pinned(index))
                _page.Add(row);
            else
                _list.Add(row);
            row.style.width = width;
            row.Layout(height, font, width);
            if (item.Preview == SettingPreview.Pack)
            {
                var word = row.Q<Label>(className: "word");
                word.style.maxWidth = width - 12 * u;
                word.style.overflow = Overflow.Hidden;
                word.style.textOverflow = TextOverflow.Ellipsis;
            }
            Box(row, new Rect(0, height - 1, width, 1), "line").AddToClassList("divider");
            float arrow = Mathf.Min(width * .115f, Mathf.Max(32, 2.1f * u));
            VisualElement activationTarget = row;
            var value = new Rect(width * .53f, 0, width * .47f - u, height);
            if (item.Slider)
            {
                value.xMin = width - u * 4.4f;
                AddSlider(row, new Rect(width * .5f, 0, value.x - width * .5f, height));
            }
            else if (item.Toggle)
            {
                AddToggleTrack(row, value.xMax, height / 2, 2.5f * u);
                value.width -= u * 3.25f;
                value.xMin = value.xMax - 2.5f * u;
                activationTarget = ValueTarget(row, Rect.MinMaxRect(value.xMin - .25f * u, 0, width - .5f * u, height));
            }
            else
            {
                value.xMax = width - arrow;
                if (item.Choices != null)
                {
                    value.xMin = width * .485f + arrow;
                    activationTarget = ValueTarget(row, Rect.MinMaxRect(value.x - arrow, 0, width, height));
                    Text(row, "〈", new Rect(value.x - arrow, 0, arrow, height), 1.05f, "muted", TextAnchor.MiddleCenter);
                }
                Text(row, "〉", new Rect(width - arrow, 0, arrow, height), 1.05f, "muted", TextAnchor.MiddleCenter);
            }
            var label = Text(row, "", value, 1.05f, "value", item.Choices != null ? TextAnchor.MiddleCenter : TextAnchor.MiddleRight);
            label.name = "value";
            row.RegisterCallback<PointerMoveEvent>(e =>
            {
                // Crossing the list on the way to the comparison handle must keep the selected plugin.
                if (Tab != SettingsTab.Plugins && MouseMoved(e) && Ready && index != FocusIndex && _overlay == null)
                    Focus(index, false);
            });
            row.RegisterCallback<ClickEvent>(e =>
            {
                if (_overlay != null || (e.target != row && e.target != activationTarget) || !TryAcceptClick(e))
                    return;
                if (index != FocusIndex)
                    Focus(index, false);
                if (e.target != activationTarget || !Current.Enabled)
                    return;
                Feedback.Play(row, e.localPosition);
                float x = e.localPosition.x;
                if (Current.Choices != null && x >= width - arrow)
                    Adjust(1);
                else if (Current.Choices != null && x >= value.x - arrow && x < value.x)
                    Adjust(-1);
                else
                    Activate();
            });
            UpdateRow(index);
        }

        private void UpdateRow(int index)
        {
            var item = _items[index];
            var row = _rows[index];
            row.EnableInClassList("disabled", !item.Enabled);
            if (item.Preview == SettingPreview.Pack)
                row.style.opacity = item.Enabled && _items[0].Value == 0 ? .68f : StyleKeyword.Null;
            string caption = item.Display;
            if (item.Toggle)
            {
                row.EnableInClassList("on", item.Value != 0);
                caption = item.ToggleCaption ?? (item.Value != 0 ? T("开启", "開啟") : T("关闭", "關閉"));
            }
            var value = row.Q<Label>("value");
            value.text = caption;
            float font = item.Choices != null && caption.Length > 5 ? .88f : 1.05f;
            value.style.fontSize = font * _unit;
            if (item.Slider)
            {
                row.Q<SliderInt>().SetValueWithoutNotify(item.Value);
                row.Q("meter").style.width = Length.Percent(100f * Mathf.InverseLerp(item.Min, item.Max, item.Value));
            }
        }

        private void AddSlider(MenuRow<int> row, Rect rect)
        {
            var initial = _items[row.Id];
            float u = _unit;
            float stroke = Mathf.Max(2, u * .14f);
            var track = Box(row, new Rect(rect.x + .55f * u, (rect.height - stroke) / 2, rect.width - 1.1f * u, stroke), "line");
            var meter = Box(track, new Rect(0, 0, 0, stroke), "meter");
            meter.name = "meter";
            var gem = Box(meter, new Rect(0, stroke / 2 - .41f * u, .82f * u, .82f * u), "thumb");
            gem.style.left = Length.Percent(100);
            gem.style.marginLeft = -.41f * u;
            var slider = Add(row, new SliderInt(initial.Min, initial.Max) { focusable = false }, rect, "slider");
            slider.pickingMode = PickingMode.Position;
            // Selecting the thumb need not change the value.
            slider.RegisterCallback<PointerDownEvent>(e =>
            {
                if (Ready && _overlay == null && e.button == 0 && e.isPrimary)
                {
                    Focus(row.Id, false);
                    if (Current.Enabled)
                        UiSound.Play();
                }
            }, TrickleDown.TrickleDown);
            slider.RegisterValueChangedCallback(e =>
            {
                var item = _items[row.Id];
                if (!Ready || _overlay != null || !item.Enabled)
                {
                    slider.SetValueWithoutNotify(item.Value);
                    return;
                }
                if (FocusIndex != row.Id)
                    Focus(row.Id, false);
                int value = item.Snap(e.newValue);
                if (item.ApplyOnRelease)
                {
                    _pendingScale = row.Id;
                    _updatePreview?.Invoke(value);
                    meter.style.width = Length.Percent(100 * Mathf.InverseLerp(item.Min, item.Max, value));
                    row.Q<Label>("value").text = $"{value}%";
                }
                else
                    Apply(value);
                if (slider.value != value)
                    slider.SetValueWithoutNotify(value);
            });
            if (!initial.ApplyOnRelease)
                return;

            // SliderInt captures the drag on a child and consumes PointerUp.
            slider.RegisterCallback<PointerCaptureOutEvent>(e =>
            {
                if (_pendingScale != row.Id)
                    return;
                if (!PointerReady || FocusIndex != row.Id || !IsPointerRelease(e))
                {
                    OnInputReset();
                    return;
                }
                _pendingScale = null;
                Apply(slider.value);
            });
        }

        protected override void OnInputReset()
        {
            if (_pendingScale is not int index)
                return;
            _pendingScale = null;
            UpdateRow(index);
            if (index == FocusIndex)
                _updatePreview?.Invoke(Current.Value);
        }
    }
}
