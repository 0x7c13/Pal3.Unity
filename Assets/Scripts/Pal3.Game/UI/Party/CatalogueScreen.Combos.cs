// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using Core.Contract.Enums;
    using UnityEngine;
    using UnityEngine.UIElements;
    using Position = Core.Contract.Enums.ElementPositionRequirementType;
    using BattleState = global::Pal3.Battle.BattleState;

    internal sealed partial class CatalogueScreen
    {
        private VisualElement _comboSheet;

        private static Image ComboEmblem(VisualElement card, float x, float y, float side)
        {
            var emblem = Add(card, new Image(), new Rect(x - side / 2, y - side / 2, side, side));
            emblem.generateVisualContent += context =>
            {
                var pen = context.painter2D;
                pen.strokeColor = Gold;
                pen.lineWidth = .032f * side;
                pen.lineCap = LineCap.Round;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector2 Point(float dx, float dy) => new((.5f + dx * sign) * side, dy * side);
                    pen.BeginPath();
                    pen.MoveTo(Point(-.22f, .76f));
                    pen.LineTo(Point(.28f, .16f));
                    pen.LineTo(Point(.4f, .1f));
                    pen.LineTo(Point(.36f, .24f));
                    pen.LineTo(Point(-.14f, .83f));
                    pen.MoveTo(Point(-.33f, .67f));
                    pen.LineTo(Point(-.02f, .92f));
                    pen.MoveTo(Point(-.18f, .8f));
                    pen.LineTo(Point(-.31f, .96f));
                    pen.Stroke();
                }
            };
            return emblem;
        }

        private void BuildCombos()
        {
            float w = _bounds.width;
            float h = _bounds.height;
            float u = _u = Mathf.Min(U, w / (_portrait ? 710 : 1240));
            int columns = _portrait ? 2 : 1;
            float listWidth = _portrait ? w : 280 * u;
            float row = (_portrait ? 72 : 62) * u;
            float width = listWidth / columns;
            float top = h / 2 - (_portrait ? 542 : 310) * u;
            _grid = Box(_body, new Rect(0, top + (_portrait ? 724 * u : 0), listWidth, Mathf.CeilToInt((float)_book.Combos.Length / columns) * row));
            for (int i = 0; i < _book.Combos.Length; i++)
            {
                var entry = _book.Combos[i];
                var tile = _tiles[i] = HitBox(_grid, new Rect(i % columns * width, i / columns * row, width - 6 * u, row - 4 * u), i);
                tile.AddToClassList("specimen");
                Diamond(tile, 32 * u, row / 2, 13 * u, entry.Performed ? Gold : new Color(1, 1, 1, .22f));
                Text(tile, entry.Skill.Name, new Rect(60 * u, 0, width - 68 * u, row - 4 * u), 1.53f * u / U);
            }
            _column = _portrait ? w : w - listWidth - 20 * u;
            _comboSheet = Box(_body, new Rect(w - _column, top, _column, (_portrait ? 700 : 620) * u), "card");
            ShowCombo();
        }

        private void MoveCombo(int step)
        {
            int count = _book.Combos.Length;
            SelectCombo((_index + count + step) % count);
        }

        private void SelectCombo(int index)
        {
            if (_index == index)
                return;
            _index = index;
            ShowCombo();
        }

        private void ShowCombo()
        {
            for (int i = 0; i < _book.Combos.Length; i++)
                Feedback.Select(_tiles[i], i == _index, "selected");
            var entry = _book.Combos[_index];
            var skill = entry.Skill;
            var panel = _comboSheet;
            panel.Clear();
            float u = _u;
            float w = _column;
            float h = (_portrait ? 700 : 620) * u;
            panel.style.backgroundColor = (Color)(_menu.Rose ? new Color32(38, 14, 36, 220) : new Color32(6, 22, 38, 220));
            Corners(panel, w, h, 54 * u);
            Text(panel, skill.Name, new Rect(40 * u, 15 * u, w * .5f, 80 * u), 2.1f * u / U, "collection-banner");
            string range = skill.TargetRangeType switch
            {
                ComboTargetRangeType.OwnAll => T("我方全体", "我方全體"),
                ComboTargetRangeType.OpponentAll => T("敌方全体", "敵方全體"),
                _ => T("敌方单体", "敵方單體")
            };
            Center(panel, range, w * .55f, 55 * u, 180 * u, 60 * u, 1.29f * u / U, "muted");
            Center(panel, entry.Performed ? "已施展" : T("未记录", "未記錄"), w - 110 * u, 55 * u, 148 * u, 49 * u,
                1.3f * u / U, entry.Performed ? "chop" : "muted");
            Box(panel, new Rect(34 * u, 102 * u, w - 68 * u, 1), "line");
            float split = w * (_portrait ? .43f : .49f);
            float y = h / 2;
            DrawComboFormation(entry, new Vector2(split / 2, y - 18 * u), Mathf.Min(split, 440 * u));
            DrawRequirements(entry, split, y, w - split - 22 * u);
            string trigger = entry.Trigger ?? T("普通攻击", "普通攻擊");
            string action = "由 " + entry.Members[0] + " 施展「" + trigger + "」";
            Box(panel, new Rect(34 * u, h - 96 * u, w - 68 * u, 1), "line");
            Center(panel, action, w / 2, h - 53 * u, w - 44 * u, 64 * u, 1.6f * u / U, "gold");
        }

        private void DrawComboFormation(CatalogueCombo entry, Vector2 center, float side)
        {
            var panel = _comboSheet;
            float k = side / 780;
            var size = new Vector2(780, 688) * k;
            Add(panel, new Image { image = Load<Texture2D>("UI/Party/FormationWheel") }, new Rect(center - size / 2, size));
            var art = Load<Texture2D>("UI/Party/FormationArt");
            var slots = entry.Skill.ElementPositionRequirements;
            // Flexible recipes have a center leader and three interchangeable allies.
            var example = slots[1] switch
            {
                Position.WindFireThunder => new[] { Position.Middle, Position.Wind, Position.Fire, Position.Thunder },
                Position.WaterFireEarth or Position.Any => new[] { Position.Middle, Position.Water, Position.Fire, Position.Earth },
                _ => null
            };
            for (int i = 0; i < 6; i++)
            {
                var point = center + FormationScreen.SlotOffset(i, 244 * k);
                Color tint = FormationScreen.ColorOf(i);
                int member = Array.IndexOf(example ?? slots, (Position)(i + 1));
                void Symbol(int glyph, float diameter, Color color)
                {
                    var extent = Vector2.one * (diameter * k);
                    Add(panel, new Image { image = art, uv = FormationScreen.Tile(glyph), tintColor = color },
                        new Rect(point - extent / 2, extent));
                }

                Symbol(9, 245, tint);
                if (member >= 0)
                {
                    var disc = Box(panel, new Rect(point - Vector2.one * (79 * k), Vector2.one * (158 * k)), "formation-disc");
                    disc.style.backgroundColor = Color.Lerp(new Color(.02f, .05f, .09f), tint, .16f);
                }
                Symbol(member < 0 ? 10 : 11, 195, member == 0 ? Gold : tint);
                if (member < 0)
                    Symbol(FormationScreen.Glyph(i), 72, tint);
                else
                {
                    Center(panel, T("水火风雷土中", "水火風雷土中")[i].ToString(), point.x, point.y - 30 * k,
                        100 * k, 64 * k, 2.5f * k / U).style.color = tint;
                    Center(panel, entry.Members[member], point.x, point.y + 27 * k, 208 * k, 60 * k, 2.28f * k / U, "gold");
                }
            }
            Center(panel, example != null ? T("阵位示例", "陣位示例") : T("五灵阵位", "五靈陣位"), center.x,
                center.y + 360 * k, side, 42 * _u, 1.14f * _u / U, "muted");
        }

        private void DrawRequirements(CatalogueCombo entry, float left, float center, float width)
        {
            float u = _u;
            var skill = entry.Skill;
            float row = 62 * u;
            float y = center - entry.Members.Length * row / 2 - 22 * u;
            void Row(string actor, string slot, string weapon, string state, bool header = false)
            {
                string style = header ? "muted" : null;
                float size = (header ? 1.13f : 1.33f) * u / U;
                Center(_comboSheet, actor, left + width * .14f, y, width * .28f, row, size, style);
                Center(_comboSheet, slot, left + width * .40f, y, width * .24f, row, size, style);
                Center(_comboSheet, weapon, left + width * .65f, y, width * .26f, row, size, style);
                Center(_comboSheet, state, left + width * .89f, y, width * .22f, row, size, header ? style : "gold");
                Box(_comboSheet, new Rect(left, y + row * .49f, width, 1), "line");
                y += row;
            }

            Row("角色", T("阵位", "陣位"), "武器", T("状态", "狀態"), true);
            for (int i = 0; i < entry.Members.Length; i++)
            {
                Position pos = skill.ElementPositionRequirements[i];
                string slot = pos switch
                {
                    Position.Any => "不限",
                    Position.WindFireThunder => T("风火雷", "風火雷"),
                    Position.WaterFireEarth => "水火土",
                    _ => T("水火风雷土中", "水火風雷土中")[(int)pos - 1].ToString()
                };
                Row(entry.Members[i], slot, ComboWeapon(skill.WeaponTypeRequirements[i]),
                    i == 0 ? "—" : ComboCondition((BattleState)skill.AuxiliaryStateConditions[i - 1]));
            }
            string note = skill.ElementPositionRequirements[1] is Position.WindFireThunder or Position.WaterFireEarth
                ? T("三人各占一位，次序不限", "三人各佔一位，次序不限")
                : Array.IndexOf(skill.AuxiliaryStateConditions, (int)BattleState.PoisonAny) >= 0 ? T("任中一种五毒即可", "任中一種五毒即可") : "";
#if PAL3A
            note = T("参与者均不能变身", "參與者均不能變身") + (note.Length > 0 ? " · " + note : "");
#endif
            Center(_comboSheet, note, left + width / 2, y + 6 * u, width, 50 * u, 1.05f * u / U, "muted");
        }

        private string ComboCondition(BattleState state) => state switch
        {
            BattleState.AttackIncrease => "武升",
            BattleState.DefenseIncrease => "防升",
            BattleState.LuckIncrease => T("运升", "運升"),
            BattleState.SpeedIncrease => "速升",
            BattleState.Paralysis => "定",
            BattleState.Seal => "封",
            BattleState.Evade => "壁",
            BattleState.Barrier => "界",
            BattleState.Dying => T("濒死", "瀕死"),
            BattleState.Death => "倒地",
            BattleState.PoisonAny => "中毒",
            _ => "—"
        };

        private string ComboWeapon(WeaponType type) => type switch
        {
#if PAL3
            WeaponType.Spear => T("枪", "槍"),
            WeaponType.Sword => T("剑", "劍"),
            WeaponType.Staff => "杖",
            WeaponType.Machete => "刀",
            WeaponType.Bow => "弓",
            WeaponType.Spine => T("双刺", "雙刺"),
            WeaponType.Sickle => T("镰", "鐮"),
#elif PAL3A
            (WeaponType)1 => T("剑", "劍"),
            (WeaponType)2 => "八卦",
            (WeaponType)3 => T("锤", "錘"),
            (WeaponType)4 => T("枪", "槍"),
            (WeaponType)5 => "笛",
            (WeaponType)6 => T("轮", "輪"),
            (WeaponType)7 => "爪",
            (WeaponType)9 => "斧",
            (WeaponType)10 => T("五行剑", "五行劍"),
#endif
            _ => "不限"
        };
    }
}
