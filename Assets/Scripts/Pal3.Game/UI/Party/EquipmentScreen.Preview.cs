// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using System.Linq;
    using GameSystems.Team;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class EquipmentScreen
    {
        private string Attribute(int index) => T("精气神武防速运水火风雷土", "精氣神武防速運水火風雷土")[index].ToString();

        private void DrawDelta(VisualElement row, int[] delta, float w, float h, float u)
        {
            int stat = _slot switch
            {
                EquipmentSlot.Weapon => 3,
                EquipmentSlot.Hat or EquipmentSlot.Clothing => 4,
                EquipmentSlot.Shoes => 5,
                _ => -1
            };
            if (stat < 0 || delta[stat] == 0)
            {
                stat = Array.FindIndex(delta, value => value > 0);
                if (stat < 0)
                    stat = Array.FindIndex(delta, value => value < 0);
            }
            if (stat < 0)
                return;
            int diff = delta[stat];
            string change = Attribute(stat) + (diff > 0 ? "↑" : "↓") + Math.Abs(diff);
            Text(row, change, new Rect(.74f * w, .11f * h, .23f * w, .43f * h), .96f * u / U,
                null, TextAnchor.MiddleRight).style.color = diff > 0 ? Mint : Vitals[0];
        }

        private void DrawPreview()
        {
            _preview.Clear();
            float w = _center.width;
            float h = _center.height;
            float u = Mathf.Min(U, Mathf.Min(w / 480, h / 610));
            float stage = h * .46f;
            var item = Shown;
            bool removing = _focus == Focus.Remove;
            if (item == null)
            {
                ClearExhibit();
                Emblem(_preview, new Rect(0, 0, w, stage), Load<Texture2D>("UI/Party/Equipment"));
            }
            else
            {
                var hit = HitBox(_preview, new Rect(0, 0, w, stage), ActionId.Inspect);
                hit.AddToClassList("exhibit");
                Seal(hit, w, stage);
                float size = Mathf.Min(w, stage * (item.Tilt == 0 ? 1 : 1.09f));
                Image icon = _focus == Focus.List ? _itemIcons[_index - Start] : _wornIcons[(int)_slot];
                ShowItem(hit, new Rect((w - size) / 2, (stage - size) / 2, size, size),
                    item.Id, item.Name, icon, true, item.Summary);
                Icon(hit, "Inspect", w - 35 * u, stage - 33 * u, 24 * u, Accent);
            }

            var detail = Box(_preview, new Rect(0, stage, w, h - stage), "outfit");
            string name = removing ? "卸下" + item.Name : item?.Name ?? SlotName(_slot);
            float titleSize = Mathf.Min(40 * u, (w - 150 * u) / name.Length);
            float half = (name.Length * titleSize * .55f + 18 * u);
            float y = h * .048f;
            for (int side = -1; side <= 1; side += 2)
            {
                float edge = w / 2 + side * half;
                Diamond(detail, edge, y, 6 * u, Gold);
                Box(detail, new Rect(edge + (side < 0 ? -55 * u : 0), y, 55 * u, 1), "line");
            }
            Text(detail, name, new Rect(0, 0, w, y * 2), titleSize / _unit, "gold", TextAnchor.MiddleCenter);
            string description = item?.Description ?? "未穿戴";
            float font = Mathf.Min(19 * u, w * 1.78f / Mathf.Max(1, description.Length));
            var lore = Text(detail, description, new Rect(.04f * w, .096f * h, .92f * w, .11f * h),
                Mathf.Max(16 * u, font) / _unit, "muted", TextAnchor.MiddleCenter);
            lore.style.whiteSpace = WhiteSpace.Normal;
            lore.style.overflow = Overflow.Hidden;
            var stats = Box(detail, new Rect(0, .208f * h, w, .332f * h));
            DrawComparison(stats, w, .332f * h, u, removing ? _options.RemoveDelta : item?.Delta);
        }

        private void DrawComparison(VisualElement panel, float w, float h, float u, int[] delta)
        {
            bool removing = _focus == Focus.Remove;
            string title = removing ? T("卸下预览", "卸下預覽") :
                delta == null ? T("当前属性", "當前屬性") : T("换装预览", "換裝預覽");
            float bar = h * .21f;
            Text(panel, title, new Rect(0, 0, 128 * u, bar), 1.13f * u / U);
            Box(panel, new Rect(118 * u, bar / 2, w - 245 * u, 1), "line");
            Text(panel, Shown?.Unavailable == true ? T("不可穿戴", "不可穿戴") :
                delta == null ? Worn == null ? "未穿戴" : "已穿戴" : T("仅显示变化项", "僅顯示變化項"),
                new Rect(w - 128 * u, 0, 128 * u, bar), .84f * u / U, "muted", TextAnchor.MiddleRight);

            string before = Worn?.Special ?? "";
            string after = removing ? "" : Shown?.Special ?? "";
            // The narrower comparison cell fits ten full-width glyphs at its minimum size.
            int effectRows = delta == null || before == after ? 0 : Math.Max(before.Length, after.Length) > 10 ? 2 : 1;
            int count = delta == null ? 4 : delta.Count(d => d != 0) + effectRows;
            if (count == 0)
            {
                Text(panel, T("属性与特效不变", "屬性與特效不變"), new Rect(0, bar, w, (h - bar) * .72f),
                    u / U, "muted", TextAnchor.MiddleCenter);
                return;
            }
            float rh = (h - bar) / Mathf.Max(count, 4);
            int line = 0;
            float size = Mathf.Min(u, rh / 26);
            for (int i = 0; i < _options.Baseline.Length; i++)
            {
                if (delta == null ? i < 3 || i > 6 : delta[i] == 0)
                    continue;
                float y = bar + line++ * rh;
                string label = Attribute(i) + (i < 3 ? "上限" : "");
                Color tint = i >= 7 ? Elements[Array.IndexOf(ElementOrder, i)] : Accent;
                if (i == 3)
                    Icon(panel, "Equipment", size, y + rh / 2, 21 * size, Accent);
                else
                    Diamond(panel, 12 * size, y + rh / 2, 7 * size, tint);
                Text(panel, label, new Rect(32 * size, y, .25f * w, rh), 1.1f * size / U, "muted").style.color = tint;
                int value = _options.Baseline[i];
                Cell(value.ToString(), delta == null ? .88f : .38f, y, delta == null ? .24f : .19f, "muted");
                if (delta == null)
                    continue;
                int diff = delta[i];
                Cell("→", .53f, y, .1f, "muted");
                Cell((value + diff).ToString(), .70f, y, .22f);
                Cell(diff.ToString("+0;-0"), .91f, y, .18f).style.color = diff > 0 ? Mint : Vitals[0];
            }
            if (effectRows == 0)
                return;

            float top = bar + line * rh;
            string none = T("无", "無");
            if (before.Length == 0)
                before = none;
            if (after.Length == 0)
                after = none;
            if (effectRows == 2)
            {
                Text(panel, "原特效", new Rect(0, top, .2f * w, rh), size / U, "muted");
                Cell(before, .605f, top, .79f, "muted").style.unityTextAlign = TextAnchor.MiddleLeft;
                Text(panel, "新特效", new Rect(0, top + rh, .2f * w, rh), size / U, "gold");
                Cell(after, .605f, top + rh, .79f, "gold").style.unityTextAlign = TextAnchor.MiddleLeft;
            }
            else
            {
                Text(panel, "特效", new Rect(0, top, .14f * w, rh), size / U, "muted");
                Cell(before, .32f, top, .34f, "muted");
                Cell("→", .53f, top, .08f, "muted");
                Cell(after, .78f, top, .4f, "gold");
            }

            Label Cell(string text, float center, float top, float width, string style = null)
            {
                float font = Mathf.Clamp(width * w / text.Length, 15 * size, 22 * size);
                var cell = Text(panel, text, new Rect((center - width / 2) * w, top, width * w, rh),
                    font / _unit, style, TextAnchor.MiddleCenter);
                cell.style.overflow = Overflow.Hidden;
                cell.style.textOverflow = TextOverflow.Ellipsis;
                return cell;
            }
        }
    }
}
