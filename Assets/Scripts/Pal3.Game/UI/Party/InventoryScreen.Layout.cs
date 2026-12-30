// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class InventoryScreen
    {
        private VisualElement _leftPane;
        private VisualElement _categories;
        private VisualElement _grid;
        private VisualElement _pager;
        private VisualElement _rightPane;
        private VisualElement _targets;
        private Rect _bagBounds;
        private Rect _infoBounds;
        private readonly Image[] _icons = new Image[PageSize];
        private VisualElement _trim;
        private int? _highlightedItem;

        protected override Rect NoticeBounds => FooterNoticeBounds;

        protected override void BuildContent(bool entering)
        {
            float u = U;
            float top = _bounds.y + 102 * u;
            float h = _bounds.height - 212 * u;
            float w = _bounds.width;
            if (_portrait)
            {
                float height = Mathf.Min(605 * u, h * .49f);
                _bagBounds = new Rect(_bounds.x, top, w, height);
                _infoBounds = new Rect(_bounds.x, top + height + 18 * u, w, h - height - 18 * u);
            }
            else
            {
                float width = w * (w < 1280 * u ? .53f : .54f);
                _bagBounds = new Rect(_bounds.x, top, width, h);
                _infoBounds = new Rect(_bounds.xMax - (w - width) * .92f, top, (w - width) * .92f, h);
            }
            _leftPane = Box(_page, _bagBounds, "bag");
            _rightPane = Box(_page, _infoBounds, "bag-info");
            float bw = _bagBounds.width;
            float bh = _bagBounds.height;
            _categories = Box(_leftPane, new Rect(0, 0, bw, 70 * u));
            _grid = Box(_leftPane, new Rect(0, 88 * u, bw, bh - 162 * u));
            _pager = Box(_leftPane, new Rect(0, bh - 58 * u, bw, 58 * u));
            DrawGrid();
            DrawDetail();
            if (entering)
            {
                Enter(_leftPane, 0);
                Enter(_rightPane, 0);
            }
            if (BlockTabs && !Inspecting)
                DrawConfirmation();
        }

        protected override void Navigation()
        {
            base.Navigation();
            DrawCategories();
            DrawPager();
        }

        protected override void DrawActions()
        {
            BackHint(Targeting);
            if (Item != null)
            {
                if (NeedsRecipient)
                {
                    Hint("", T("请选择其他队员", "請選擇其他隊員"), null, false);
                    return;
                }
                if (Targeting)
                {
                    Hint(_prompts.Confirm, T("给", "給") + _menu.Members[_target].Name + "使用", ActionId.Use, true);
                    return;
                }
                bool active = _detail.Usable || _detail.Action == ItemAction.Inspect;
                Hint(active ? _prompts.Confirm : "", _detail.ActionLabel, active ? ActionId.Use : null, active);
                if (_detail.Action != ItemAction.Inspect)
                    Hint(Pad ? _prompts.Shortcut : "F", "查看", ActionId.Inspect);
            }
            if (_prompts.JoystickChords && _bag.Craft != null && !Targeting)
                Hint("↑ + 返回", T("合成制作", "合成製作"), ActionId.Craft);
            if (!Direct && _items.Count > 1)
                Hint(Pad ? _prompts.Compare : "R", "排序", ActionId.Sort);
        }

        private void DrawCategories()
        {
            _categories.Clear();
            float w = _bagBounds.width;
            float u = Mathf.Min(U, w / 610);
            float h = 64 * U;
            float margin = SectionKeys(_categories, w, h / 2, u);
            float step = (w - margin * 2) / _bag.Categories.Length;
            for (int i = 0; i < _bag.Categories.Length; i++)
            {
                var tab = HitBox(_categories, new Rect(margin + i * step, 0, step, h), i);
                if (_category == i)
                {
                    tab.generateVisualContent += MenuArt.DrawFocus;
                    Diamond(tab, step / 2 - 33 * u, h / 2, 7 * u, Gold);
                    Diamond(tab, step / 2 + 33 * u, h / 2, 7 * u, Gold);
                }
                Text(tab, _bag.Categories[i], new Rect(0, 0, step, h), 1.16f * u / U,
                    _category == i ? "gold" : "muted", TextAnchor.MiddleCenter);
            }
            Box(_categories, new Rect(0, 69 * U, w, 1), "line");
        }

        private void DrawPager()
        {
            _pager.Clear();
            float w = _bagBounds.width;
            float h = 58 * U;
            float u = Mathf.Min(U, w / 640);
            float s = u / U;
            if (Item != null)
            {
                Box(_pager, new Rect(0, 0, w, 1), "line");
                var sort = HitBox(_pager, new Rect(0, 0, 142 * u, h), ActionId.Sort);
                sort.SetEnabled(_items.Count > 1);
                Icon(sort, "Sort", 2 * u, h / 2, 22 * u, Accent);
                Text(sort, _bag.Sort, new Rect(34 * u, 0, 108 * u, h), 1.04f * s, "muted");
                Box(_pager, new Rect(143 * u, h * .32f, 1, h * .36f), "line");
                Text(_pager, T($"共 {_items.Count} 种", $"共 {_items.Count} 種"), new Rect(160 * u, 0, 100 * u, h), s, "muted");
            }
            if (_bag.Craft != null)
            {
                float x = Item == null ? (_bounds.width - 156 * u) / 2 : w - 156 * u;
                var craft = HitBox(_pager, new Rect(x, 0, 156 * u, h), ActionId.Craft);
                if (Direct || Pad && _prompts.LeftStickButton.Length == 0)
                    Icon(craft, "Craft", 21 * u, h / 2, 24 * u, Accent);
                else
                    Key(craft, Pad ? _prompts.LeftStickButton : "C", 30 * u, h / 2, u);
                Text(craft, T("合成制作", "合成製作"), new Rect(56 * u, 0, 100 * u, h), 1.04f * s, Item == null ? "gold" : "muted", TextAnchor.MiddleRight);
            }
            if (_items.Count <= PageSize)
                return;

            float cx = w * .55f;
            void Arrow(float x, string icon, ActionId action, bool enabled)
            {
                var arrow = HitBox(_pager, new Rect(x - 27 * u, 0, 54 * u, h), action);
                arrow.SetEnabled(enabled);
                Text(arrow, icon, new Rect(0, 0, 54 * u, h), 1.46f * s, "muted", TextAnchor.MiddleCenter);
            }
            Arrow(cx - 63 * u, "〈", ActionId.Earlier, Start > 0);
            Arrow(cx + 63 * u, "〉", ActionId.Later, Start + PageSize < _items.Count);
            int pages = (_items.Count + PageSize - 1) / PageSize;
            if (pages <= 3)
            {
                for (int i = 0; i < pages; i++)
                    Diamond(_pager, cx + (i - (pages - 1) * .5f) * 24 * u, h / 2, 9 * u,
                        i == Start / PageSize ? Gold : new Color(1, 1, 1, .35f));
            }
            else
                Text(_pager, $"{Start / PageSize + 1}/{pages}", new Rect(cx - 35 * u, 0, 70 * u, h), s, "muted", TextAnchor.MiddleCenter);
        }

        private void DrawGrid()
        {
            _grid.Clear();
            System.Array.Clear(_icons, 0, _icons.Length);
            _trim = null;
            ClearThumbnails();
            float w = _bagBounds.width;
            _pager.style.top = _bagBounds.height - 58 * U;
            if (Item == null)
            {
                _highlightedItem = null;
                float width = _bounds.width;
                float gridTop = _grid.style.top.value.value;
                float h = _infoBounds.yMax - _bagBounds.y - gridTop;
                float size = Mathf.Min(.6f * h, 390 * U);
                float top = (h - size - (_bag.Craft == null ? 72 : 150) * U) / 2;
                _pager.style.top = gridTop + top + size + 92 * U;
                Emblem(_grid, new Rect(0, top, width, size), Load<Texture2D>("UI/Party/Inventory"));
                Text(_grid, T("暂无此类物品", "暫無此類物品"), new Rect(0, top + size + 8 * U, width, 64 * U),
                    1.18f, "muted", TextAnchor.MiddleCenter);
                return;
            }

            float gap = 14 * U;
            float cw = (w - gap * (Columns - 1)) / Columns;
            float ch = Mathf.Min(165 * U, (_grid.style.height.value.value - gap * 2) / 3);
            float u = Mathf.Min(U, cw / 140);
            int count = Mathf.Min(PageSize, _items.Count - Start);
            for (int i = 0; i < count; i++)
            {
                var item = _items[Start + i];
                var cell = HitBox(_grid, new Rect(i % Columns * (cw + gap), i / Columns * (ch + gap), cw, ch), item);
                cell.AddToClassList("bag-cell");
                float size = Mathf.Min(cw * .85f, ch * .72f);
                _icons[i] = ItemIcon(cell, item.Id,
                    new Rect((cw - size) / 2, ch * .36f - size / 2, size, size), "item-icon");
                string quantity = "×" + item.Quantity;
                Text(cell, quantity, new Rect(6 * u, 5 * u, cw - 17 * u, 28 * u),
                    Mathf.Min(.96f, (cw / u - 17) / (13 * quantity.Length)) * u / U, "number", TextAnchor.MiddleRight);
                Text(cell, item.Name, new Rect(3 * u, ch * .68f, cw - 8 * u, ch * .29f),
                    Mathf.Min(1.11f * u, (cw - 12 * u) / Mathf.Max(1, item.Name.Length) / 20) / U, null, TextAnchor.MiddleCenter);
            }
            _trim = Box(_grid, new Rect(-1, -1, cw, ch), "border");
            Corners(_trim, cw, ch, 25 * u);
            Highlight();
        }

        private void Highlight()
        {
            _grid[_index - Start].Add(_trim);
            var item = Item;
            foreach (var cell in _grid.Children())
                Feedback.Select(cell, cell.userData == item, animate: _highlightedItem != item.Id);
            _highlightedItem = item.Id;
        }

    }
}
