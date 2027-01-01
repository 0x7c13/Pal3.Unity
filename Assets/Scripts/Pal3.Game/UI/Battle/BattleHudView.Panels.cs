// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using Battle;
    using Battle.Presentation;
    using Engine.Services;
    using Game.UI.Party;
    using Game.UI.Toolkit;
    using UnityEngine;
    using static Game.UI.Field.FieldHud;

    public sealed partial class BattleHudView
    {
        private static readonly string[] Elements = { "水", "火", "风", "雷", "土", "中" };

        private string SlotName(BattleSlot slot) => slot == BattleSlot.Wind ? T("风", "風") : Elements[(int)slot];

        private static Color HealthSlotColor(BattleSlot slot) => slot switch
        {
            BattleSlot.Thunder => new Color32(173, 164, 255, 255),
            BattleSlot.Wind => new Color32(137, 232, 162, 255),
            BattleSlot.Earth => new Color32(232, 181, 128, 255),
            BattleSlot.Center => new Color32(194, 198, 204, 255),
            _ => FormationScreen.ColorOf((int)slot)
        };

        private const float AbilityPanelWidth = 368;

        private Rect PanelBounds(float width, float height) =>
            new(_viewport.BottomControls.x + 18, _viewport.CanvasSize.y - 132 - height, width, height);

        private Rect Panel(string title, float width, float height, float lift = 0)
        {
            var panel = PanelBounds(width, height);
            panel.y -= lift;
            _menuBounds = panel;
            float x = panel.x;
            float y = panel.y;
            Rect heading = new(x + 10, y, 26 + 20 * title.Length, 46);
            _sheet.Fill(panel, Ink, radius: 8);
            _sheet.Lotus(new Rect(x - 38, y - 23, 192, 94), 1848, 222, 192, 192, Accent * new Color(1, 1, 1, .21f));
            _sheet.MenuFrame(panel);
            _sheet.Text(heading, title, 20, Paper);
            _sheet.Lotus(new Rect(heading.center.x - 34, y + 33, 76, 13), 1040, 330, 570, 96);
            _sheet.HorizontalRule(x + 13, y + 48, width - 26, Line);
            return panel;
        }

        private double _litAt;

        private void ActionButton(string id, Rect rect, string label, bool selected = false)
        {
            _hitControls.Add((id, rect));
            bool enabled = IsRenderFocusEnabled(id);
            bool focused = _renderFocusedId == id && enabled;
            Color edge = focused ? Gold : enabled && rect.Contains(_pointer) ? Accent : Line;
            _sheet.Fill(rect, selected || focused ? Warm : Ink, edge, 3, focused ? 2 : 1);
            float age = (float)(BattleGui.TimeSeconds - Math.Max(_pageStart, _litAt));
            _sheet.Stars(new Rect(rect.x + 5, rect.yMax - 16, rect.width - 10, 12),
                focused ? Gold : Color.clear, age / .5f, burst: true);
            _sheet.Text(rect, label, 16, !enabled ? Dim : focused || selected ? Gold : Paper);
        }

        private void HandleListScroll(Event input)
        {
            if (!AbilityMenuOpen || _touchScrollLimit <= 0 || _paintedAbilityRevision != _presenter.MenuViewRevision)
                return;
            if (input.type == EventType.ScrollWheel && AcceptGuiPointer && _inputEnabled &&
                !ForeignGuiPointer && _touchPanel.Contains(input.mousePosition))
            {
                _listScroll.y = Mathf.Clamp(_listScroll.y + input.delta.y * _rowHeight / 3, 0, _touchScrollLimit);
                input.Use();
            }
            // The native slider retains drag capture across the panel edges.
            float width = 14 * _viewport.Scale;
            Rect bar = new(_touchPanel.xMax - width, _touchPanel.y, width, _touchPanel.height);
            _scrollbarTrack ??= new GUIStyle();
            _scrollbarThumb ??= new GUIStyle();
            _scrollbarThumb.fixedHeight = Mathf.Max(20 * _viewport.Scale,
                bar.height * bar.height / (bar.height + _touchScrollLimit * _viewport.Scale));
            DrawNativeScrollbar(bar, _touchScrollLimit);
        }

        private IReadOnlyList<BattleHudAbility> _detailRows;
        private readonly List<(int Energy, string Extra)?> _details = new();
        private int _descriptionIndex = -1;
        private string _description;

        private (int Energy, string Extra) TechniqueCost(BattleAbilityDefinition ability)
        {
            if (_layout.IsPal3A && ability.Id == BattlePal3ARules.PengxuTransformSkill)
                return (0, T("需满气", "需滿氣"));

            string extra = null;
            var command = new BattleCommand(_presenter.Controller, BattleAction.Skill, abilityId: ability.Id);
            foreach (var cost in _battle.GetCostEstimate(command))
            {
                if (cost.Required <= 0)
                    continue;
                extra = cost.Resource switch
                {
                    0 => $"精 {cost.Required}",
                    10 => $"至少 {cost.Required} 文",
                    16 => $"{T("蛊", "蠱")} ×{cost.Required}",
                    _ => extra
                };
            }
            return (SumCost(ability.Costs, 1), extra);
        }

        private readonly Dictionary<int, (Texture Image, double RetryAt)> _battleIcons = new();
        private int _iconFrame = -1;
        private Texture _itemFallback;
        private string _detailNote;
        private string _highlightedAbility;
        private double _highlightStart;

        private void AbilityIcon(Rect rect, BattleAbilityDefinition ability, Color tint, bool grayscale = false)
        {
            if (!ability.IsItem)
            {
                _sheet.Spell(rect, SpellArt.Glyph(ability.Id), tint, grayscale);
                return;
            }

            // A cache miss renders a model. Spread the first visit over frames, even on fast scroll.
            bool known = _battleIcons.TryGetValue(ability.Id, out var entry);
            var icon = entry.Image as RenderTexture;
            bool lost = icon is not null && (icon == null || !icon.IsCreated());
            bool retry = entry.RetryAt > 0 && Time.unscaledTimeAsDouble >= entry.RetryAt;
            if (_iconFrame != Time.frameCount && (!known || lost || retry))
            {
                _iconFrame = Time.frameCount;
                entry = ServiceLocator.GetExisting<Game.UI.MainMenu>()?.BattleThumbnail(ability.Id) ?? default;
                _battleIcons[ability.Id] = entry;
                icon = entry.Image as RenderTexture;
            }
            if (icon != null && icon.IsCreated())
                _sheet.Art(rect, icon, tint);
            else
            {
                _itemFallback ??= Game.UI.Toolkit.MenuScreen.Load<Texture2D>("UI/Party/Inventory");
                _sheet.Art(Circle(rect.center, rect.width * .28f), _itemFallback, tint * Accent);
            }
        }

        private string Scope(BattleTargetRange range) => range switch
        {
            BattleTargetRange.OwnSingle => T("我方单体", "我方單體"),
            BattleTargetRange.OwnAll => T("我方全体", "我方全體"),
            BattleTargetRange.OpponentSingle => T("敌方单体", "敵方單體"),
            BattleTargetRange.OpponentAll => T("敌方全体", "敵方全體"),
            BattleTargetRange.OpponentRow => T("敌方一排", "敵方一排"),
            BattleTargetRange.OpponentColumn => T("敌方一列", "敵方一列"),
            _ => "自身"
        };

        private string TabLabel(string label) => !Traditional ? label : label switch
        {
            "风" => "風",
            "双系" => "雙系",
            "恢复" => "恢復",
            "攻击" => "攻擊",
            "状态" => "狀態",
            _ => label
        };

        private void AbilityTabs(Rect panel, int rowCount, bool magic)
        {
            float x = panel.x;
            float y = panel.y;
            float w = panel.width;
            int tabs = _renderFocus.Count - rowCount;
            if (tabs == 0 && _battle.TryGetHudVitals(_presenter.Controller, out var vitals))
            {
                _sheet.Text(new Rect(panel.xMax - 161, y, 84, 49), T("剩余气值", "剩餘氣值"), 14, Accent);
                _sheet.Vital(new Rect(panel.xMax - 79, y + 13, 56, 22), vitals.Sp, Paper);
            }
            for (int i = 0; i < tabs; i++)
            {
                var tab = _renderFocus[rowCount + i];
                float width = (w - 94) / tabs;
                Rect hit = new(x + 80 + i * width, y + 3, width, 45);
                _hitControls.Add((tab.Id, hit));
                bool current = i == _presenter.Category;
                bool focused = _renderFocusedId == tab.Id || hit.Contains(_pointer);
                var tint = !tab.Enabled ? Dim : current ? Gold : focused ? Paper : Accent;
                _sheet.Gradient(hit, Color.clear, current ? Warm : focused ? Line : Color.clear, true);
                _sheet.HorizontalRule(hit.x + 4, hit.yMax, (width - 8) * Entrance, current ? Gold : Color.clear);
                _sheet.Text(new Rect(hit.center.x - 6, hit.yMax - 7, 12, 14), current ? "◆" : "", 8, Gold);
                if (magic && i < 5)
                {
                    var element = SpellScreen.Tint((SpellGroup)(i + 1));
                    _sheet.Spell(Circle(hit.center - new Vector2(9, 1), 8), 49 + i, tab.Enabled ? element : Dim);
                    hit.xMin += 18;
                }
                _sheet.Text(hit, TabLabel(tab.Label), 15, tint);
            }
        }

        private void AbilityRow(Rect hit, BattleHudAbility row, int index, bool lit, bool magic)
        {
            var ability = row.Definition;
            bool denied = row.Denied != null;
            int value = ability.IsItem ? row.Count : magic ? SumCost(ability.Costs, 2) : 0;
            bool lowMana = magic && denied && _battle.TryGetHudVitals(_presenter.Controller, out var vitals) && value > vitals.Mp;
            Color color = lit ? (denied ? Danger : Gold) : denied ? new Color(.75f, .76f, .82f, .72f) : Paper;
            if (lowMana)
                color = new Color(.68f, .68f, .68f);
            float y = hit.center.y;
            float right = hit.xMax - 6;
            float age = lit ? (float)(BattleGui.TimeSeconds - _highlightStart) : 0;
            float reveal = MenuMotion.Sweep(age / .16f);
            Color highlight = denied ? Danger : Gold;
            _sheet.Gradient(hit, lit ? highlight * new Color(1, 1, 1, .23f) : Color.clear, Color.clear);
            _sheet.Gradient(new Rect(hit.x, hit.y, hit.width, 1), lit ? highlight : Color.clear, Color.clear);
            _sheet.Gradient(new Rect(hit.x, hit.yMax - 1, hit.width, 1), lit ? highlight : Line, Color.clear);
            _sheet.Text(new Rect(hit.x - 4 + 4 * reveal, hit.y, 14, hit.height), lit ? "◆" : "", 10, highlight);
            Vector2 center = new(hit.x + 36, y);
            _sheet.Lotus(Circle(center, 23), 1848, 222, 192, 192, lit ? highlight * new Color(1, 1, 1, .48f) : Accent * new Color(1, 1, 1, .28f));
            float size = Mathf.Min(21, hit.height * .49f);
            if (magic)
            {
                float bloom = lit && age < .32f ? Mathf.Sin(age * Mathf.PI / .32f) : 0;
                _sheet.Spell(Circle(center, size * 1.1f), SpellArt.Orbit,
                    lit ? highlight * new Color(1, 1, 1, .74f + .26f * bloom) : Color.clear);
                size *= lit ? SpellArt.RevealScale(age / .25f) : .90f;
            }
            else
                size *= lit ? .92f + .08f * reveal : .92f;
            AbilityIcon(Circle(center, size), ability, denied ? new Color(1, 1, 1, lit ? .85f : .55f) : Color.white, lowMana);
            float left = hit.x + 62;
            _sheet.Text(new Rect(left, hit.y, right - left - (magic || ability.IsItem ? 74 : 150), hit.height),
                ability.Name, 17, color, TextAnchor.MiddleLeft);
            Color cost = ability.IsItem ? Accent : Color.Lerp(magic ? ManaColor : SpiritColor, Paper, .5f);
            if (lit || lowMana)
                cost = highlight;
            else if (denied)
                cost = Dim;

            if (!ability.IsItem && !magic)
            {
                while (_details.Count <= index)
                    _details.Add(null);
                var technique = _details[index] ??= TechniqueCost(ability);
                value = technique.Energy;
                if (technique.Extra != null)
                {
                    float space = value > 0 ? 30 + DigitWidth(value) : 0;
                    _sheet.Text(new Rect(right - 150, hit.y, 150 - space, hit.height), technique.Extra, 14, cost, TextAnchor.MiddleRight);
                    if (value == 0)
                        return;
                }
            }
            Amount(right, y, ability.IsItem ? "×" : magic ? "神" : T("气", "氣"), value, cost);
        }

        private static float DigitWidth(int value) => value < 10 ? 15 : value < 100 ? 28 : value < 1000 ? 41 : 54;

        private void Amount(float right, float y, string label, int value, Color color)
        {
            float width = DigitWidth(value);
            _sheet.Text(new Rect(right - width - 22, y - 12, 20, 24), label, 14, color);
            _sheet.Vital(new Rect(right - width, y - 10, width, 20), value, color);
        }

        // Compare base values only. Equipment bonuses and the target's missing HP can change the result.
        private string ItemRecovery(BattleAbilityDefinition ability)
        {
            if (!ability.IsItem || ability.ItemType != 1)
                return null;
            // Item records include zero entries for unaffected attributes.
            BattleAttributeEffect effect = default;
            foreach (var entry in ability.Attributes)
            {
                if (entry.Attribute > 2 || entry.Value <= 0)
                    continue;
                if (effect.Value > 0)
                    return null;
                effect = entry;
            }
            if (effect.Value == 0)
                return null;
            char resource = T("精气神", "精氣神")[effect.Attribute];
            return effect.Mode switch
            {
                BattleValueMode.Absolute => $"{T("基础回复", "基礎回復")}  {resource} +{effect.Value}",
                BattleValueMode.Percentage => $"{T("基础回复", "基礎回復")}  {resource} +{effect.Value}%",
                _ => null
            };
        }

        private void AbilityDetail(Rect list, BattleHudAbility row, int index, bool magic)
        {
            if (_descriptionIndex != index)
            {
                _description = Description(row).Trim();
                // Original descriptions prefix the range already shown by the scope label.
                if (_description.Length > 2 && (_description[0] is '单' or '單' or '全') && char.IsWhiteSpace(_description[1]))
                    _description = _description[2..].TrimStart();
                _detailNote = magic ? $"{row.Level} {T("级", "級")}  ·  已用 {row.Uses} 次" : ItemRecovery(row.Definition);
                _descriptionIndex = index;
            }
            float left = list.x + 9;
            float top = list.yMax + 5;
            float w = list.width - 18;
            _sheet.HorizontalRule(list.x + 3, top, (list.width - 6) * Entrance, Line);
            _sheet.Text(new Rect(left, top + 3, 104, 24), Scope(row.Definition.Range), 14, Gold, TextAnchor.MiddleLeft);
            if (_detailNote != null)
                _sheet.Text(new Rect(left + 106, top + 3, w - 106, 24), _detailNote, 13, Accent, TextAnchor.MiddleRight);
            _sheet.Text(new Rect(left, top + 28, w, 37), _description,
                _description.Length > 44 ? 12 : 14, row.Denied == null ? Paper : Danger, TextAnchor.UpperLeft, true);
        }

        private void ShowAbilities(IReadOnlyList<BattleHudAbility> rows)
        {
            bool items = _presenter.Page == BattleHudPage.Items;
            bool magic = _presenter.Page == BattleHudPage.Magic;
            if (_detailRows != rows)
            {
                _detailRows = rows;
                _descriptionIndex = -1;
                _details.Clear();
            }
            _rowHeight = _interaction.Touch ? 46 : 40;
            int visible = magic ? 5 : Mathf.Clamp(rows.Count, 1, 5);
            float height = 133 + _rowHeight * visible;
            string title = items ? "物品" : magic ? T("仙术", "仙術") : "特技";
            Rect panel = Panel(title, AbilityPanelWidth, height, lift: 10);
            AbilityTabs(panel, rows.Count, magic);
            Rect list = new(panel.x + 10, panel.y + 59, panel.width - 20, visible * _rowHeight);
            int focus = FindAbilityIndex(rows, _renderFocusedId);
            if (_scrollFocus != _renderFocusedId && focus >= 0)
            {
                float bottom = (focus + 1) * _rowHeight;
                _listScroll.y = Mathf.Clamp(_listScroll.y, bottom - list.height, focus * _rowHeight);
                _scrollFocus = _renderFocusedId;
            }
            RegisterTouchList(list, rows.Count * _rowHeight);
            AdvanceTouchScroll();
            _listScroll.y = Mathf.Clamp(_listScroll.y, 0, _touchScrollLimit);
            _paintedAbilityRevision = _presenter.MenuViewRevision;
            _paintedRowHeight = _rowHeight;
            int first = Mathf.FloorToInt(_listScroll.y / _rowHeight);
            int last = Mathf.Min(rows.Count, Mathf.CeilToInt((_listScroll.y + list.height) / _rowHeight));
            // Clip the artwork continuously, but only accept input when the whole label is visible.
            float minimum = _rowHeight * .5f + 11;
            int start = first < last && (first + 1) * _rowHeight - _listScroll.y < minimum ? first + 1 : first;
            int end = last > start && _listScroll.y + list.height - (last - 1) * _rowHeight < minimum ? last - 1 : last;
            LastDrawnAbilityRowCount = last - first;
            if (!_touchPointer || _navigationInput)
            {
                int hover = Mathf.FloorToInt((_pointer.y - list.y + _listScroll.y) / _rowHeight);
                _abilityPreview = list.Contains(_pointer) && _pointer.x < list.xMax - 14 && hover >= start && hover < end ?
                    rows[hover].ControlId : null;
            }
            int preview = FindAbilityIndex(rows, _abilityPreview);
            if (preview < 0)
                preview = focus;
            if (preview < start || preview >= end)
                preview = start < end ? start : -1;
            // Battle state can rebuild the rows without changing the highlighted ability.
            string highlighted = preview >= 0 ? rows[preview].ControlId : null;
            if (_highlightedAbility != highlighted)
            {
                _highlightedAbility = highlighted;
                _highlightStart = BattleGui.TimeSeconds;
            }
            _sheet.BeginClip(list);
            for (int i = first; i < last; i++)
            {
                var row = rows[i];
                float y = list.y + i * _rowHeight - _listScroll.y;
                Rect hit = new(list.x, y, list.width - 14, _rowHeight);
                if (i >= start && i < end)
                    _hitControls.Add((row.ControlId, Rect.MinMaxRect(hit.x, Mathf.Max(y, list.y), hit.xMax, Mathf.Min(hit.yMax, list.yMax))));
                AbilityRow(hit, row, i, i == preview, magic);
            }
            _sheet.EndLayer();
            if (_touchScrollLimit > 0)
            {
                float h = Mathf.Max(20, list.height * visible / rows.Count);
                _sheet.Fill(new Rect(list.xMax - 5, list.y, 2, list.height), Line);
                _sheet.Fill(new Rect(list.xMax - 5.5f, list.y + (list.height - h) * _listScroll.y / _touchScrollLimit, 3, h), Gold, radius: 1.5f);
            }
            if (rows.Count == 0)
                _sheet.Text(new Rect(list.x, list.y, list.width, panel.yMax - list.y - 10),
                    items ? T("暂无此类物品", "暫無此類物品") : magic ? T("尚未习得此系仙术", "尚未習得此系仙術") : T("尚未习得特技", "尚未習得特技"), 16, Accent);
            if (preview >= 0)
                AbilityDetail(list, rows[preview], preview, magic);
        }

        private void ShowSwordChoice()
        {
            int skill = _battle.MagicSwordAbilityId(_presenter.Controller);
            var panel = Panel(T("魔剑技", "魔劍技"), 292, 168);
            string name = _battle.Definitions.Skills.TryGetValue(skill, out var ability) ? ability.Name : "—";
            _sheet.Text(new Rect(panel.x, panel.y + 46, panel.width, 60), name, 23, Paper);
            ActionButton("cast-sword", new Rect(panel.x + 12, panel.yMax - 56, 128, 44), "施放");
            ActionButton("cancel-sword", new Rect(panel.x + 152, panel.yMax - 56, 128, 44), "取消");
        }

        private void ShowStrategy()
        {
            var panel = Panel(T("战斗策略", "戰鬥策略"), 300, 253);
            int flags = _presenter.AiFlags(_presenter.Controller);
            for (int i = 0; i < AiButtons.Length; i++)
            {
                bool active = (flags & 1 << i) != 0;
                string label = i == 4 ? active ? T("万全", "萬全") : "全力" : (active ? StrategyOn : StrategyOff)[i];
                if (Traditional && i == 1)
                    label = active ? "◆  仙術" : "◇  仙術";
                if (Traditional && i == 5)
                    label = active ? "◆  AI自動" : "◇  AI自動";
                ActionButton(ControlId(AiButtons[i].Sprite), new Rect(panel.x + 13 + (i % 2) * 141,
                    panel.y + 54 + (i / 2) * 48, 132, 41), label, active);
            }
            string confirm = _presenter.AiControlConsumesGauges ? T("确认策略 · 消耗本回合", "確認策略 · 消耗本回合") : T("确认策略", "確認策略");
            ActionButton("end", new Rect(panel.x + 13, panel.yMax - 52, 273, 40), confirm);
        }

        private void ShowProtection(IReadOnlyList<BattleActorSnapshot> actors)
        {
            int count = _layout.IsPal3A ? 2 : 3;
            var panel = Panel(T("援护对象", "援護對象"), 292, 118 + 58 * count);
            for (int index = 1; index <= count; index++)
            {
                var row = new Rect(panel.x + 12, panel.y + 52 + (index - 1) * 58, panel.width - 24, 52);
                BattleActorSnapshot ally = null;
                for (int j = 0; j < actors.Count; j++)
                    if (actors[j].Side == BattleSide.Ally && actors[j].NativeIndex == index)
                        ally = actors[j];
                if (ally == null)
                {
                    _sheet.Text(row, T("未出战", "未出戰"), 15, Dim);
                    continue;
                }
                string id = ActorControl("protect:", ally.Id);
                bool active = _presenter.ProtectionSelection == ally.Id;
                ActionButton(id, row, ActorName(ally), active);
                _sheet.Face(new Rect(row.x + 12, row.y, 45, 51), Portrait(ally), tint: BattleHudLayout.FaceTint(ally));
                // As in the battle panel, only show relative affinity, never its numeric value.
                Rect bond = new(row.x + 72, row.yMax - 9, row.width - 144, 2);
                _sheet.Fill(bond, Line);
                bond.width *= Mathf.Clamp01(ally.Love / 100f);
                _sheet.Fill(bond, active ? Gold : Accent);
                if (active)
                    _sheet.Text(new Rect(row.xMax - 56, row.y, 44, row.height), "◆", 15, Gold);
                if (_renderFocusedId == id)
                    _paintedProtectionFocus = (ally.Id, _battle.LastDeathTick(ally.Id));
            }
            string confirm = _presenter.ProtectionConfirmation;
            if (Traditional)
                confirm = confirm == "确认援护" ? "確認援護" : "取消援護 · 消耗本回合";
            ActionButton("end", new Rect(panel.x + 12, panel.yMax - 53, 268, 42), confirm);
        }

        private readonly (string Actor, Vector2 From, Vector2 To, float Start)[] _formationMotion =
            new (string, Vector2, Vector2, float)[5];

        private void ShowFormation(IReadOnlyList<BattleActorSnapshot> actors)
        {
            var panel = Panel(T("阵型", "陣型"), 362, 396);
            _sheet.Text(new Rect(panel.x + 72, panel.y, panel.width - 88, 44), _battle.HasFormationChanges ?
                (_navigationInput ? T("确认消耗本回合，返回可撤销", "確認消耗本回合，返回可撤銷") :
                    T("确认消耗本回合，点外部撤销", "確認消耗本回合，點外部撤銷")) : _presenter.FormationActor != null ? T("选择目标阵位", "選擇目標陣位") :
                _navigationInput ? T("选择队员，再选择阵位", "選擇隊員，再選擇陣位") : T("点选或拖动头像换位", "點選或拖動頭像換位"), 14, Accent, TextAnchor.MiddleRight);
            const float unit = .41f;
            Vector2 center = new(panel.center.x, panel.y + 197);
            Vector2 Point(BattleSlot slot) => center + FormationScreen.SlotOffset((int)slot, 244 * unit);
            for (int i = 0; i < FormationSlots.Length; i++)
                _hitControls.Add((FormationSlotIds[i], Circle(Point(FormationSlots[i]), 35)));
            bool dragging = FormationDragActive && _formationDragged;
            string drop = dragging ? FormationDropControl() : _renderFocusedId;
            int destination = Array.IndexOf(FormationSlotIds, drop);
            var source = FindActor(actors, _presenter.FormationActor);
            Vector2 start = source == null ? center : Point(source.Slot);
            Vector2 end = source == null || destination < 0 ? start : Point(FormationSlots[destination]);
            bool swap = false;
            for (int i = 0; i < actors.Count; i++)
                swap |= actors[i].Side == BattleSide.Ally && (int)actors[i].Slot == destination;
            Vector2 size = new Vector2(780, 688) * unit;
            _sheet.FormationWheel(new Rect(center - size / 2, size), unit, start, end, swap);
            for (int i = 0; i < FormationSlots.Length; i++)
            {
                Vector2 position = Point(FormationSlots[i]);
                var tint = FormationScreen.ColorOf(i);
                _sheet.FormationSymbol(Circle(position, 51), 9, tint);
                _sheet.Fill(Circle(position, 27), Color.Lerp(Ink, tint, .16f), radius: 27);
                _sheet.FormationSymbol(Circle(position, 13), FormationScreen.Glyph(i), tint);
                _sheet.FormationSymbol(Circle(position, 37), 10, tint);
                _sheet.FormationSymbol(Circle(position, 38), 11, destination == i ? Gold : Color.clear);
            }
            int member = 0;
            for (int i = 0; i < actors.Count; i++)
            {
                var actor = actors[i];
                if (actor.Side != BattleSide.Ally)
                    continue;
                Vector2 point = Point(actor.Slot);
                string id = ActorControl("actor:", actor.Id);
                bool selected = _presenter.FormationActor == actor.Id || _renderFocusedId == id;
                bool moving = dragging && _formationDragActor == actor.Id;
                ref var motion = ref _formationMotion[member++];
                float t = Mathf.Clamp01((Time.unscaledTime - motion.Start) / .32f);
                Vector2 visible = FormationScreen.Travel(motion.From, motion.To - motion.From, t);
                if (motion.Actor != actor.Id || motion.To != point)
                {
                    if (motion.Actor != actor.Id)
                        visible = point;
                    motion = (actor.Id, visible, point, Time.unscaledTime);
                }
                _hitControls.Add((id, Circle(visible, 35)));
                _sheet.FormationSymbol(Circle(visible, 38), 11, selected ? Gold : Color.clear);
                Rect face = Circle(visible, 26);
                _sheet.BeginClip(face, 26);
                _sheet.Fill(face, Color.Lerp(Ink, FormationScreen.ColorOf((int)actor.Slot), .26f));
                _sheet.Face(face, Portrait(actor), moving ? .28f : 1);
                _sheet.EndLayer();
            }
            for (int i = 0; i < FormationSlots.Length; i++)
            {
                Vector2 point = Point(FormationSlots[i]);
                BattleActorSnapshot occupant = null;
                for (int j = 0; j < actors.Count; j++)
                    if (actors[j].Side == BattleSide.Ally && actors[j].Slot == FormationSlots[i])
                        occupant = actors[j];
                var tag = new Rect(point.x - 41, point.y + 21, 82, 19);
                _sheet.FormationSymbol(tag, 14, destination == i ? new Color32(96, 54, 25, 245) : Ink);
                _sheet.Text(new Rect(tag.x + 8, tag.y, 16, 19), SlotName(FormationSlots[i]), 12, FormationScreen.ColorOf(i));
                _sheet.Text(new Rect(tag.x + 24, tag.y, 49, 19), occupant == null ? "空位" : ActorName(occupant),
                    12, destination == i ? Gold : occupant == null ? Dim : Paper);
            }
            ActionButton("end", new Rect(panel.x + 25, panel.yMax - 51, panel.width - 50, 40), T("确认阵型", "確認陣型"));
            if (dragging && source != null)
            {
                Vector2 point = _formationDragPosition + _formationDragSize / 2;
                _sheet.FormationSymbol(Circle(point, 44), 11, Gold);
                Rect face = Circle(point, 30);
                _sheet.BeginClip(face, 30);
                _sheet.Fill(face, Ink);
                _sheet.Face(face, Portrait(source));
                _sheet.EndLayer();
            }
        }
    }
}
