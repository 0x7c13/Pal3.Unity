// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using GameSystems.Team;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class EquipmentScreen
    {
        private VisualElement _profile;
        private VisualElement _slots;
        private VisualElement _preview;
        private VisualElement _tools;
        private VisualElement _list;
        private Rect _outfit;
        private Rect _center;

        protected override Rect NoticeBounds => _portrait
            ? new Rect(_center.x, _center.y, _center.width, 52 * U)
            : FooterNoticeBounds;

        private Rect _choices;
        private readonly Image[] _wornIcons = new Image[6];
        private readonly Image[] _itemIcons = new Image[PageSize];

        private string SlotName(EquipmentSlot slot) => slot switch
        {
            EquipmentSlot.Weapon => "武器",
            EquipmentSlot.Hat => T("头戴", "頭戴"),
            EquipmentSlot.Clothing => "防具",
            EquipmentSlot.Shoes => "足履",
            EquipmentSlot.Accessory1 => T("饰品一", "飾品一"),
            _ => T("饰品二", "飾品二")
        };

        protected override void BuildContent(bool entering)
        {
            float top = _bounds.y + 102 * U;
            float w = _bounds.width;
            float h = _bounds.height - 212 * U;
            float left = _bounds.x;
            if (_portrait)
            {
                float upper = Mathf.Min(660 * U, h * .51f);
                _outfit = new Rect(left, top, w * .47f, upper);
                _center = new Rect(left + w * .51f, top, w * .49f, upper);
                _choices = new Rect(left, top + upper + 20 * U, w, h - upper - 20 * U);
            }
            else
            {
                _outfit = new Rect(left, top, w * .28f, h);
                _center = new Rect(left + w * .31f, top, w * .36f, h);
                _choices = new Rect(left + w * .7f, top, w * .30f, h);
            }
            float profileHeight = _outfit.height * .25f;
            _profile = Box(_page, new Rect(left, top, _outfit.width, profileHeight), "outfit");
            _slots = Box(_page, new Rect(left, top + profileHeight, _outfit.width, _outfit.height - profileHeight), "outfit");
            _preview = Box(_page, _center, "outfit");
            float bar = 62 * U;
            _tools = Box(_page, new Rect(_choices.x, _choices.y, _choices.width, bar));
            _list = Box(_page, new Rect(_choices.x, _choices.y + bar, _choices.width, _choices.height - bar), "outfit");

            DrawRows();
            if (entering)
            {
                Enter(_profile, 0);
                Enter(_slots, 25);
                Enter(_preview, 40);
                Enter(_list, 60);
            }
        }

        protected override void Navigation()
        {
            base.Navigation();
            DrawActor(_profile, _outfit.width, _outfit.height * .25f);
            DrawTools();
        }

        protected override void DrawActions()
        {
            BackHint(_focus == Focus.Remove);
            if (_prompts.JoystickHints && _focus == Focus.Slots)
                Hint("←", "换人", null);
            string label = _focus switch
            {
                Focus.Remove => T("确认卸下", "確認卸下"),
                Focus.List => T("装备", "裝備") + Candidate.Name,
                _ => T("选择装备", "選擇裝備")
            };
            if (_focus == Focus.List ? !Candidate.Unavailable : _focus == Focus.Remove || Candidate != null)
                Hint(_prompts.Confirm, label, ActionId.Equip, true);
            if (Shown != null)
                Hint(Pad ? _prompts.Shortcut : "F", "查看", ActionId.Inspect);
            if (_options.RemoveDelta != null && _focus != Focus.Remove && (!_prompts.JoystickHints || _focus == Focus.Slots))
                Hint(_prompts.JoystickHints ? "→" : Pad ? _prompts.Compare : "R", "卸下", ActionId.Remove);
            if (CanFill)
                Hint(Pad ? _prompts.LeftStickButton : "C", T("填补空位", "填補空位"), ActionId.Fill);
        }

        private void Refresh()
        {
            DrawRows();
            DrawTools();
            Footer();
        }

        private void DrawTools()
        {
            _tools.Clear();
            float w = _choices.width;
            float h = _tools.style.height.value.value;
            float u = Mathf.Min(U, w / 420);
            string slot = _slot is EquipmentSlot.Accessory1 or EquipmentSlot.Accessory2
                ? T("饰品", "飾品") : SlotName(_slot);
            Text(_tools, T("可换", "可換") + slot, new Rect(8 * u, 0, 109 * u, h), 1.22f * u / U);
            int count = _options.Candidates.Count;
            if (count > PageSize)
            {
                float center = (w - 24 * u) / 2;
                int pages = (count + PageSize - 1) / PageSize;
                void Arrow(float offset, ActionId action, string glyph, bool enabled)
                {
                    var hit = HitBox(_tools, new Rect(center + offset * u, 0, 43 * u, h), action);
                    hit.SetEnabled(enabled);
                    Text(hit, glyph, new Rect(0, 0, 43 * u, h), 1.18f * u / U, "muted", TextAnchor.MiddleCenter);
                }
                Arrow(-76, ActionId.Earlier, "〈", Start > 0);
                Arrow(33, ActionId.Later, "〉", Start + PageSize < count);
                Text(_tools, $"{Start / PageSize + 1}/{pages}", new Rect(center - 33 * u, 0, 66 * u, h),
                    .93f * u / U, "muted", TextAnchor.MiddleCenter);
            }
            else
                Text(_tools, $"共 {count} 件", new Rect(132 * u, 0, 100 * u, h), .93f * u / U, "muted");
            var sort = HitBox(_tools, new Rect(w - 142 * u, 0, 142 * u, h), ActionId.Sort);
            if (Direct || Pad && _prompts.RightStickButton.Length == 0)
                Icon(sort, "Sort", 22 * u, h / 2, 21 * u, Accent);
            else
                Key(sort, Pad ? _prompts.RightStickButton : "Tab", 22 * u, h / 2, .84f * u);
            Text(sort, _options.Sort, new Rect(50 * u, 0, 92 * u, h), u / U, "muted", TextAnchor.MiddleCenter);
            Box(_tools, new Rect(0, h - 1, w, 1), "line");
        }

        private void DrawRows()
        {
            ClearThumbnails();
            _slots.Clear();
            _list.Clear();
            System.Array.Clear(_itemIcons, 0, _itemIcons.Length);
            float w = _outfit.width;
            float h = _outfit.height * .75f / _options.Worn.Length;
            float u = Mathf.Min(U, w / 398);
            for (int i = 0; i < _options.Worn.Length; i++)
            {
                var slot = (EquipmentSlot)i;
                var row = HitBox(_slots, new Rect(0, h * i, w, h), slot);
                row.AddToClassList("part");
                if (i == 0)
                    Box(row, new Rect(0, 0, w, 1), "line");
                if (slot == _slot)
                {
                    row.AddToClassList("current");
                    Box(row, new Rect(0, h * .15f, 3 * u, h * .7f)).style.backgroundColor = Accent;
                    Text(row, "〉", new Rect(w * .92f, 0, w * .08f, h), u / U, "muted");
                }
                GearItem item = _options.Worn[i];
                _wornIcons[i] = Thumbnail(row, item, w, h);
                Text(row, SlotName(slot), new Rect(.25f * w, 0, .24f * w, h), u / U, "muted");
                string name = item?.Name ?? "未穿戴";
                Text(row, name, new Rect(.49f * w, 0, .43f * w, h), Mathf.Min(1.2f * u, w * .41f / (20 * name.Length)) / U,
                    item == null ? "muted" : "gear-name");
            }

            if (Candidate == null)
            {
                Emblem(_list, new Rect(0, h, _choices.width, 2.6f * h), Load<Texture2D>("UI/Party/Inventory"));
                Text(_list, T("暂无可替换的装备", "暫無可替換的裝備"), new Rect(0, 3.7f * h, _choices.width, h),
                    1.12f, "muted", TextAnchor.MiddleCenter);
            }
            float gap = _portrait ? 26 * U : 0;
            w = (_choices.width - gap) / Columns;
            h = _list.style.height.value.value * Columns / PageSize;
            u = Mathf.Min(U, w / 415);
            for (int i = 0; i < PageSize && Start + i < _options.Candidates.Count; i++)
            {
                var item = _options.Candidates[Start + i];
                var row = HitBox(_list, new Rect(i % Columns * (w + gap), i / Columns * h, w, h), item);
                row.AddToClassList("gear");
                var wash = Box(row, new Rect(0, 0, w, h), "gear-focus");
                wash.generateVisualContent += MenuArt.DrawFocus;
                Corners(wash, w, h, 20 * u);
                _itemIcons[i] = Thumbnail(row, item, w, h);
                Text(row, item.Name, new Rect(.245f * w, h * .11f, .51f * w, h * .43f),
                    Mathf.Min(1.24f * u, w * .50f / (20 * item.Name.Length)) / U, "gear-name");
                string summary = _options.ShowPrice ? item.Price.ToString("N0") + " 文" : item.Summary;
                if (item.Quantity > 1)
                    summary = $"×{item.Quantity}  ·  " + summary;
                var caption = Text(row, summary, new Rect(.245f * w, .47f * h, .74f * w, .49f * h),
                    Mathf.Min(.88f * u, h * .0095f) / U, "muted");
                caption.style.whiteSpace = WhiteSpace.Normal;
                caption.style.textOverflow = TextOverflow.Ellipsis;
                caption.style.overflow = Overflow.Hidden;
                if (item.Unavailable)
                {
                    row.style.opacity = .65f;
                    Text(row, T("不可穿戴", "不可穿戴"), new Rect(.74f * w, h * .11f, .24f * w, h * .43f),
                        .88f * u / U, "muted", TextAnchor.MiddleRight);
                }
                else
                    DrawDelta(row, item.Delta, w, h, u);
            }
            Highlight();
            DrawPreview();
        }

        private Image Thumbnail(VisualElement row, GearItem item, float width, float height)
        {
            float size = Mathf.Min(width * .20f, height * .79f);
            var rect = new Rect(width * .12f - size / 2, (height - size) / 2, size, size);
            if (item == null)
            {
                Text(row, "＋", rect, 1.2f, "muted", TextAnchor.MiddleCenter);
                return null;
            }
            var image = ItemIcon(row, item.Id, rect, "item-icon");
            image.style.rotate = new Rotate(new Angle(item.Tilt));
            return image;
        }

        private (int Actor, EquipmentSlot Slot, Focus Focus, int? Item)? _highlightedGear;

        private void Highlight()
        {
            var selection = (_menu.Selected, _slot, _focus, Shown?.Id);
            bool changed = _highlightedGear != selection;
            _highlightedGear = selection;
            Feedback.Select(_slots[(int)_slot], _focus != Focus.List, animate: changed);
            foreach (var row in _list.Children())
                Feedback.Select(row, _focus == Focus.List && row.userData == Candidate, animate: changed);
        }
    }
}
