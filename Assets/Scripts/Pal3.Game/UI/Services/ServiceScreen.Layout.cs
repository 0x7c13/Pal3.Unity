// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Services
{
    using System;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class ServiceScreen
    {
        private (int Index, int? Filter, int? Item)? _highlighted;
        private VisualElement _body;
        private VisualElement _list;
        private VisualElement _sheet;
        private Image _halo;
        private Image _scene;
        private float _u;
        private float _width;
        private float _rightWidth;

        private (int Index, int? Filter, int? Item) Selection => (_index, Recipes?.FilterIndex, Recipe?.ProductId ?? Choice?.Item);

        private string Balance => _menu.Money < _data.Price
            ? $"休息需 {_data.Price:N0} 文　{T("还差", "還差")} {_data.Price - _menu.Money:N0} 文"
            : $"{T("费用", "費用")} {_data.Price:N0} 文　{T("余钱", "餘錢")} {_menu.Money - _data.Price:N0} 文";

        protected override void RefreshBackdrop()
        {
            if (_data.Transparent)
                return;
            base.RefreshBackdrop();
            if (_scene != null)
                _scene.image = _menu.Backdrop;
        }

        protected override void Navigation() => ShopHeading(_data.Title, _data.Back != null);

        protected override void DrawActions()
        {
            if (BlockTabs)
                return;
            if (_data.Back != null)
                BackHint(false);
            if (ChatAvailable && (!Pad || _prompts.Shortcut.Length > 0))
                Hint(_prompts.Shortcut, T("交谈", "交談"), Act.Chat);
            if (Direct)
                return;
#if PAL3
            if (_data.Invest != null && _data.Maximum > 0)
            {
                if (_prompts.Shortcut.Length > 0)
                    Hint(_prompts.Shortcut, T("最大金额", "最大金額"), Act.Maximum);
                if (_prompts.Compare.Length > 0 && NextGrade <= _data.Maximum)
                    Hint(_prompts.Compare, T("升至下一级", "升至下一級"), Act.Grade);
                Hint(_prompts.Confirm, T("投资", "投資"), Act.Use);
                return;
            }
#endif
            if (CanInspect && (!Pad || _prompts.RightStickButton.Length > 0))
                Hint(Pad ? _prompts.RightStickButton : "I", T("鉴赏", "鑑賞"), Act.Inspect);
            if (Recipes != null)
                Hint(Pad ? _prompts.Triggers : "A D", T("分类", "分類"), null);
            if (Catalogue && Count > PageSize && (!Pad || _prompts.LeftShoulder.Length > 0))
                Hint(Pad ? _prompts.LeftShoulder + " " + _prompts.RightShoulder : "PgUp PgDn", T("翻页", "翻頁"), null);
            if (Count > 0)
                Hint(_prompts.Confirm, T("选择", "選擇"), null);
        }

        protected override void BuildContent(bool entering)
        {
            if (entering)
                _highlighted = null;
            _body?.RemoveFromHierarchy();
            _body = Box(_page, _bounds);
            _scene = _halo = null;
            float w = _bounds.width;
            float u = _u = Mathf.Min(U, w / (_portrait ? 668 : 1280), (_bounds.height - 184 * U) / (_portrait ? 1260 : 646));
            float top = _bounds.height / 2 - (_portrait ? 630 : 323) * u;
            _width = _portrait ? w : .42f * w;
            _rightWidth = _portrait ? w : .52f * w;
            float height = (_portrait ? 590 : 646) * u;
            if (_data.Transparent)
            {
                Root.style.backgroundColor = Color.clear;
                Root.Q("veil").style.display = DisplayStyle.None;
                Root.Q("landscape").style.display = DisplayStyle.None;
                _width = 412 * u;
                float h = Count * 90 * u;
                _list = Box(_body, new Rect(_portrait ? (w - _width) / 2 : w - _width, _portrait ? top + 1200 * u - h : top + (height - h) / 2, _width, h), "popup");
            }
            else
            {
                _list = Box(_body, new Rect(0, top, _width, height));
                _sheet = Box(_body, new Rect(w - _rightWidth, _portrait ? top + 614 * u : top, _rightWidth, 646 * u), "stats");
                Corners(_sheet, _rightWidth, 646 * u, 32 * u);
            }

            if (!CanInspect)
                ClearExhibit();
            ClearThumbnails();
#if PAL3
            _refreshGrade = _refreshAmount = null;
            _slider = null;
            if (_data.Invest != null)
                DrawInvestment();
            else
#endif
            DrawList();

            if (!_data.Transparent)
            {
                if (_data.ShowParty)
                    DrawHotel();
                else if (CanInspect)
                    DrawProduct();
#if PAL3
                else if (_data.Pawnshop != null || _data.Invest != null || _data.Page == MenuSection.Pawnshop && _data.Summary != null)
                    DrawGrade();
#endif
                else
                {
                    Emblem(_sheet, new Rect(0, 45 * u, _rightWidth, 380 * u),
                        Load<Texture2D>(_data.Page == MenuSection.Crafting ? "UI/Party/Craft" : "UI/Party/Coins"));
                    Paragraph(_sheet, Recipes == null ? _data.Message : T("此分类下暂无配方", "此分類下暫無配方"),
                        new Rect(42 * u, 410 * u, _rightWidth - 84 * u, 155 * u), 1.22f, TextAnchor.MiddleCenter);
                }
            }

            if (entering)
                Enter(_body, 0);
            if (_commit != null)
                DrawQuestion();
        }

        private void RefreshRecipe()
        {
            _highlighted = Selection;
            for (int i = 0; i < _list.childCount; i++)
            {
                var row = _list[i];
                if (row.userData is int index && index >= 0)
                    Feedback.Select(row, index == _index);
            }
            RemoveThumbnails(_sheet);
            _sheet.Clear();
            Corners(_sheet, _rightWidth, 646 * _u, 32 * _u);
            DrawProduct();
        }

        private void DrawList()
        {
            var selection = Selection;
            bool animate = _highlighted != selection;
            _highlighted = selection;
            _list.Clear();
            float u = _u;
            float w = _width;
            float h = (_portrait ? 590 : 646) * u;
            float top = 0;
            if (Recipes != null)
            {
                float stride = w / Recipes.Filters.Length;
                for (int i = 0; i < Recipes.Filters.Length; i++)
                {
                    bool active = i == Recipes.FilterIndex;
                    var tab = TabButton(_list, new Rect(i * stride, 0, stride, 60 * u), ~i, active);
                    Text(tab, Recipes.Filters[i], new Rect(0, 0, stride, 60 * u), 1.06f, active ? "gold" : "muted", TextAnchor.MiddleCenter);
                    if (active)
                    {
                        Box(tab, new Rect(8 * u, 58 * u, stride - 16 * u, 2 * u), "underline");
                        Diamond(tab, stride / 2, 59 * u, 9 * u, Gold);
                    }
                }
                top = 72 * u;
            }

            if (Count == 0)
            {
                Text(_list, Recipes == null ? _data.Message : T("暂无配方", "暫無配方"), new Rect(0, top, w, 122 * u), 1.19f, "muted", TextAnchor.MiddleCenter);
                return;
            }

            float rowHeight = Catalogue ? (h - top - 64 * u) / PageSize : Mathf.Min(h / Count, 106 * u);
            if (!Catalogue)
                top = (h - Count * rowHeight) / 2;
            if (_data.Transparent)
            {
                rowHeight = 90 * u;
                Corners(_list, w, Count * rowHeight, 25 * u);
                top = 0;
            }

            int end = Catalogue ? Math.Min(Count, Start + PageSize) : Count;
            for (int i = Start; i < end; i++)
            {
                bool selected = i == _index;
                var entry = Recipes?.Entries[i];
                var choice = entry == null ? _data.Choices[i] : null;
                var row = HitBox(_list, new Rect(0, top, w, rowHeight), i);
                if (choice is { Item: 0, Adjust: null, Run: null })
                    row.SetEnabled(false);
                top += rowHeight;
                Box(row, new Rect(0, 0, w, 1), "line");
                if (entry != null || selected)
                    StockHighlight(row, w, rowHeight, u, selected, animate);
                int item = entry?.ProductId ?? choice.Item;
                string name = entry?.ProductName ?? choice.Label;
#if PAL3A
                if (entry != null && Recipes.FilterIndex is 1 or 3)
                {
                    item = entry.BlueprintId;
                    name = entry.BlueprintName;
                }
#endif
                if (item > 0)
                    ItemIcon(row, item, new Rect(18 * u, rowHeight * .13f, rowHeight * .74f, rowHeight * .74f), "item-icon");
                else
                    Icon(row, choice.Icon, 26 * u, rowHeight / 2, 38 * u, selected ? Gold : Accent);
                string value = entry == null ? choice.Value : entry.ActorName;
                bool adjustable = choice?.Adjust != null;
                float space = adjustable ? w * .58f : string.IsNullOrEmpty(value) ? 80 * u : 192 * u;
                float labelWidth = w - 102 * u - space;
                Text(row, name, new Rect(100 * u, 0, labelWidth, rowHeight),
                    Mathf.Min(1.32f, labelWidth / ((name.Length + .35f) * _unit)));
                if (adjustable)
                {
                    Button(row, new Rect(w - space, rowHeight / 2 - 30 * u, 56 * u, 60 * u), "‹", (i, -1));
                    Button(row, new Rect(w - 60 * u, rowHeight / 2 - 30 * u, 56 * u, 60 * u), "›", (i, 1));
                    var bounds = new Rect(w - space + 56 * u, 0, space - 116 * u, rowHeight);
                    ValueTarget(row, bounds).userData = (i, 1);
                    Text(row, value, bounds, 1.1f, "gold", TextAnchor.MiddleCenter);
                }
                else
                    Text(row, value ?? "›", new Rect(w - space, 0, space - 25 * u, rowHeight), 1.05f,
                        "muted", TextAnchor.MiddleRight);
                if (entry != null && (entry.CanCraft || entry.CanLearn))
                    Diamond(row, w - 12 * u, rowHeight / 2, 8 * u, Gold);
            }
            Box(_list, new Rect(0, top, w, 1), "line");
            if (Catalogue && Count > PageSize)
                ShopPager(_list, new Vector2(w / 2, h - 29 * u), u, Start, Count, PageSize, Act.Previous, Act.Next);
        }

        private void DrawQuestion()
        {
            float u = U;
            float w = 646 * u;
            float h = 364 * u;
            var panel = OpenPopup(w, h, _question);
            Paragraph(panel, _detail, new Rect(32 * u, 84 * u, w - 64 * u, 158 * u), 1.14f, TextAnchor.MiddleCenter);
            if (_decline == null)
                DialogButton(panel, w / 2, h, _accept, Act.Yes, true);
            else
                DialogPair(panel, w, h, _accept, Act.Yes, _yes, Act.No, _decline);
        }
    }
}
