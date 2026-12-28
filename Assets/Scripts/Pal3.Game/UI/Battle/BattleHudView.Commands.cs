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
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private const float AbilityRowHeight = 19f;

        private static readonly string[] ItemTabSprites =
        {
            "control/ItemList/recover",
            "control/ItemList/attack",
            "control/ItemList/treasure"
        };

        private static readonly string[] ItemTabLabels = { "恢复", "攻击", "状态" };

        private static readonly string[] MagicTabSprites =
        {
            "control/MagicList/water",
            "control/MagicList/fire",
            "control/MagicList/thunder",
            "control/MagicList/wind",
            "control/MagicList/earth",
            "control/MagicList/double"
        };

        private static readonly string[] MagicTabLabels = { "水", "火", "雷", "风", "土", "双系" };

        internal int LastDrawnAbilityRowCount
        {
            get; private set;
        }

        private void DrawCommands()
        {
            Sprite("control/back", new Rect(10, 225, 256, 256));
            // CCBControlWindow creates the sword before the ordinary controls;
            // the overlapping formation/item buttons retain their top layer.
            bool hasActor = _battle.TryGetHudActor(_presenter.Controller, out BattleHudActorInfo actor);
            if (!_layout.IsPal3A && hasActor &&
                actor.MagicSword is { SkillId: > 0 } sword && sword.Energy > 199.9f)
            {
                SpriteButton("control/mj", new Rect(0, 410, 84, 84), tooltip: "魔剑技", disabledImage: false);
                if (SwordTriggerLabel is { } label && IsRenderFocusEnabled("sword"))
                {
                    Rect hint = new(43, 470, 26, 16);
                    BattleGui.Fill(hint, new Color(.02f, .11f, .16f, .9f));
                    GUI.Label(hint, label, BattleHudCanvas.LabelStyle(12, Color.white, tight: true, alignment: TextAnchor.MiddleCenter));
                }
            }
            SpriteButton("control/attack", new Rect(63, 381, 46, 46), tooltip: "击 · 普通攻击");
            SpriteButton("control/skill", new Rect(67, 322, 46, 46), tooltip: "技 · 特技");
            SpriteButton("control/magic", new Rect(12, 378, 46, 46), tooltip: "术 · 仙术");
            SpriteButton("control/item", new Rect(66, 433, 46, 46), tooltip: "物 · 恢复／攻击／状态");
            SpriteButton("control/defence", new Rect(121, 378, 46, 46), tooltip: "防 · 防御");
            SpriteButton("control/flee", new Rect(100, 417, 46, 46), tooltip: "逃 · 等待逃跑");
            SpriteButton("control/lineup", new Rect(29, 417, 46, 46), tooltip: "阵 · 拖动角色换位");
            SpriteButton("control/ai", new Rect(29, 346, 46, 46), tooltip: "AI · 战斗策略");
            SpriteButton("control/protect", new Rect(100, 346, 46, 46), tooltip: "护 · 援护对象");

            if (_renderFocusedId != "attack" && AttackButtonLabel is { } button && IsRenderFocusEnabled("attack"))
                DrawAttackHint(button);
        }

        private static void DrawAttackHint(string button)
        {
            Rect hint = new(34, 290, 110, 26);
            GUI.DrawTexture(hint, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, new Color(.02f, .11f, .16f, .92f), 0, 8);
            GUI.Label(new Rect(hint.x + 3, hint.y, 32, hint.height), button,
                BattleHudCanvas.LabelStyle(button.Length == 1 ? 19 : 14, new Color(1f, .88f, .52f), tight: true, alignment: TextAnchor.MiddleCenter));
            GUI.Label(new Rect(hint.x + 35, hint.y, 75, hint.height), "回到「击」",
                BattleHudCanvas.LabelStyle(15, Color.white, tight: true, alignment: TextAnchor.MiddleCenter));
        }

        public static bool ElementWheelVisible(BattleSession combat, BattleHudPresenter presenter) => combat?.Definitions?.Variant == "PAL3A" && combat.NangongAbilitiesEnabled &&
            combat.Status == BattleSessionStatus.Running && presenter.Page == BattleHudPage.Commands && presenter.Controller != null &&
            combat.TryGetHudActor(presenter.Controller, out BattleHudActorInfo actor) && actor.NativeIndex == 0;

        private void DrawWheelControls()
        {
            if (!ElementWheelVisible(_battle, _presenter))
                return;
            for (int core = 0; core < 5; core++)
            {
                int skill = core switch
                {
                    2 => 267,
                    3 => 266,
                    _ => 264 + core
                };
                BattleSpiritRect native = BattlePreview.SpiritWheelTarget(core);
                Vector2 position = _viewport.ToCanvas(_viewport.NativeToViewport(new Vector2(native.Left, native.Top)));
                Rect rect = new(position.x, position.y, native.Right - native.Left, native.Bottom - native.Top);
                string id = "wheel:" + skill;
                int ui = core switch
                {
                    2 => 3,
                    3 => 2,
                    _ => core
                };
                int tier = _battle.Pal3AState.SpiritWheel.Charges[core] / 3;
                string image = (tier < 3 ? "unwt" : "wt") + (4 - ui) + (tier < 3 ? tier : 0);
                RegisterControl(id, rect, SpriteTexture("control/" + image));
                GUI.Label(rect, new GUIContent("", _battle.Definitions.Skills.TryGetValue(skill, out BattleAbilityDefinition ability) ? ability.Name + " · " + (rect.Contains(_pointer) ? _presenter.WheelReason(skill) ?? "五灵轮" : "五灵轮") : "五灵轮"));
            }
            Rect beast = BattlePreview.BeastButton;
            beast.position = _viewport.ToCanvas(_viewport.NativeToViewport(beast.position));
            if (_presenter.Reason(BattleAction.Transform) == null)
            {
                SpriteButton("control/bs", beast, tooltip: "炎兽变身", disabledImage: false);
            }
            else
            {
                Sprite("control/unbs", beast);
                RegisterControl("transform", beast, SpriteTexture("control/unbs"));
            }
        }

        private void DrawAbilities(IReadOnlyList<BattleHudAbility> abilities)
        {
            bool item = _presenter.Page == BattleHudPage.Items;
            bool magic = _presenter.Page == BattleHudPage.Magic;
            Rect panel = BattleHudText.AbilityPanelBounds(_presenter.Page, _layout.IsPal3A);
            Sprite(item ? "control/ItemList/ItemPanel" : magic ? "control/MagicList/MagicPanel" : "control/SkillList/SkillPanel", panel);
            string[] tabSprites = item ? ItemTabSprites : magic ? MagicTabSprites : Array.Empty<string>();
            string[] tabLabels = item ? ItemTabLabels : MagicTabLabels;
            for (int index = 0; index < tabSprites.Length; index++)
                SpriteButton(tabSprites[index], new Rect(panel.x + 40 + index * 32, panel.y + 27, 32, 32),
                    tooltip: tabLabels[index], category: index);
            Rect list = BattleHudText.ListBounds(_presenter.Page, _layout.IsPal3A);
            list.position += panel.position;
            const float rowHeight = AbilityRowHeight;
            // Keep complete rows inside the artwork, clear of its description strip.
            list.y += 1;
            list.height = Mathf.Floor((list.height - 2) / rowHeight) * rowHeight;
            float height = list.height;
            string focus = _renderFocusedId;
            int focusedIndex = FindAbilityIndex(abilities, focus);
            if (_scrollFocus != focus && focusedIndex >= 0)
            {
                float rowTop = focusedIndex * rowHeight;
                float minScroll = Math.Max(0, rowTop + rowHeight - list.height);
                _listScroll.y = Math.Clamp(_listScroll.y, Math.Min(minScroll, rowTop), rowTop);
                _scrollFocus = focus;
            }
            float contentHeight = Math.Max(height, abilities.Count * rowHeight);
            float maximumScroll = contentHeight - height;
            _listScroll.y = Math.Clamp(_listScroll.y, 0, maximumScroll);
            RegisterTouchList(list, contentHeight);
            _listScroll = GUI.BeginScrollView(list, _listScroll, new Rect(0, 0, list.width - 15, contentHeight),
                false, false, GUIStyle.none, GUIStyle.none);
            int highlightedIndex = focusedIndex;
            bool repaint = Event.current.type == EventType.Repaint;
            try
            {
                if (repaint)
                {
                    _paintedAbilityRevision = _presenter.MenuViewRevision;
                    _paintedRowHeight = rowHeight * _pageScale;
                    GUIStyle availableStyle = BattleHudCanvas.LabelStyle(13, new Color(5 / 255f, 5 / 255f, 0));
                    GUIStyle deniedStyle = BattleHudCanvas.LabelStyle(13, new Color(.26f, .29f, .27f));
                    int firstVisible = Math.Max(0, Mathf.FloorToInt(_listScroll.y / rowHeight));
                    int visibleEnd = Mathf.CeilToInt((_listScroll.y + list.height) / rowHeight);
                    int lastVisibleExclusive = Math.Min(abilities.Count, visibleEnd);
                    int drawnRows = 0;
                    float rowWidth = list.width - 16;
                    // Draw the rules in the same clipped content coordinates as the labels.
                    for (int index = firstVisible + 1; index < visibleEnd; index++)
                    {
                        BattleGui.Fill(new Rect(0, index * rowHeight - 1, rowWidth, 1), new Color32(31, 70, 55, 170));
                    }
                    int hoveredIndex = -1;
                    if (list.Contains(_pointer) && _pointer.x < list.x + rowWidth)
                    {
                        int index = Mathf.FloorToInt((_pointer.y - list.y + _listScroll.y) / rowHeight);
                        if (index >= firstVisible && index < lastVisibleExclusive)
                        {
                            hoveredIndex = index;
                        }
                    }
                    if (!_touchPointer || _navigationInput)
                        _abilityPreview = hoveredIndex >= 0 ? abilities[hoveredIndex].ControlId : null;
                    int preview = hoveredIndex >= 0 ? hoveredIndex : FindAbilityIndex(abilities, _abilityPreview);
                    if (preview >= 0)
                        highlightedIndex = preview;
                    else
                        _abilityPreview = null;
                    float nameWidth = magic ? 96 : Math.Min(150, rowWidth - 43);
                    for (int index = firstVisible; index < lastVisibleExclusive; index++)
                    {
                        BattleHudAbility row = abilities[index];
                        Rect rect = new(0, index * rowHeight, rowWidth, rowHeight);
                        Rect hit = new(list.x + rect.x, list.y + rect.y - _listScroll.y, rect.width, rect.height);
                        if (hit.yMax <= list.y || hit.y >= list.yMax)
                            continue;
                        drawnRows++;
                        float low = Math.Max(hit.y, list.y);
                        float high = Math.Min(hit.yMax, list.yMax);
                        RegisterControl(row.ControlId, new Rect(hit.x, low, hit.width, high - low));
                        if (index == highlightedIndex)
                            BattleGui.Fill(rect, new Color(1, .8f, .3f, .22f));
                        GUIStyle style = row.Denied == null ? availableStyle : deniedStyle;
                        GUI.Label(new Rect(rect.x, rect.y, nameWidth, rect.height), row.Definition.Name, style);
                        if (magic)
                        {
                            int cost = SumCost(row.Definition.Costs, 2);
                            GUI.Label(new Rect(rect.x + 96, rect.y, 37, rect.height), cost.ToString(), style);
                            GUI.Label(new Rect(rect.x + 133, rect.y, 50, rect.height), $"{row.Level}/{row.Uses:00}", style);
                        }
                        else if (item)
                        {
                            GUI.Label(new Rect(rect.x + nameWidth, rect.y, rect.width - nameWidth, rect.height), row.Count.ToString(), style);
                        }
                        else
                        {
                            int cost = SumCost(row.Definition.Costs, 1);
                            GUI.Label(new Rect(rect.x + nameWidth, rect.y, rect.width - nameWidth, rect.height), cost.ToString(), style);
                        }
                        if (index == hoveredIndex && row.Denied != null)
                            GUI.tooltip = BattleHudDenialText.ForAbility(_battle, _presenter, row, detailed: true, traditional: Traditional);
                    }
                    LastDrawnAbilityRowCount = drawnRows;
                }
            }
            finally
            {
                GUI.EndScrollView();
            }
            if (maximumScroll > 0)
            {
                PrepareNativeScrollbar();
                DrawNativeScrollbar(new Rect(list.xMax - 13, list.y, 13, list.height), maximumScroll);
            }
            if (repaint)
            {
                BattleHudAbility described = highlightedIndex >= 0 ? abilities[highlightedIndex] : null;
                string description = abilities.Count == 0 ? "此分类没有可用条目" : described != null ? Description(described) : "";
                string tooltip = described != null ? BattleHudDenialText.ForAbility(_battle, _presenter, described, detailed: true, traditional: Traditional) ?? description : description;
                DrawDescription(description, tooltip, panel, item || described?.Denied != null);
            }
        }

        private static int FindAbilityIndex(IReadOnlyList<BattleHudAbility> abilities, string focusId)
        {
            if (focusId == null)
                return -1;
            for (int i = 0; i < abilities.Count; i++)
                if (string.Equals(abilities[i].ControlId, focusId, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        private static int SumCost(IReadOnlyList<BattleCost> costs, int resource)
        {
            int total = 0;
            for (int i = 0; i < costs.Count; i++)
                if (costs[i].Resource == resource)
                    total += costs[i].Value;
            return total;
        }

        private string _descriptionText;
        private string _descriptionTooltip;
        private Rect _descriptionRect;

        private void DrawDescription(string text, string tooltip, Rect panel, bool opaque)
        {
            Rect area = BattleHudText.DescriptionBounds(_presenter.Page, _layout.IsPal3A);
            area.position += panel.position;
            const int size = BattleHudText.DescriptionFontSize;
            GUIStyle style = BattleHudCanvas.LabelStyle(size,
                opaque ? new Color(5 / 255f, 5 / 255f, 0) : new Color(0, 0, 0, 0x90 / 255f), tight: true);
            _descriptionText = text;
            _descriptionTooltip = tooltip;
            _descriptionRect = new Rect(_pageOffset + area.position * _pageScale, area.size * _pageScale);
            GUI.BeginGroup(area);
            try
            {
                foreach (BattleHudTextGlyph glyph in BattleHudText.Layout(text, area.width, area.height, size))
                    GUI.Label(new Rect(glyph.Column * size / 2f, glyph.Row * size, size, size), glyph.Text, style);
            }
            finally
            {
                GUI.EndGroup();
            }
            GUI.Label(area, new GUIContent("", tooltip), GUIStyle.none);
        }

        private string Description(BattleHudAbility row)
        {
            BattleAbilityDefinition ability = row.Definition;
            string denied = BattleHudDenialText.ForAbility(_battle, _presenter, row, traditional: Traditional);
            if (denied != null)
                return denied;
            if (ability.IsEquipmentThrow)
                return BattleHudText.EquipmentThrowDescription(ability.EquipmentThrowHpDelta, Traditional);
            string text = ability.IsItem ? _data.Database.GameItemInfos.TryGetValue(ability.Id, out var item) ? item.Description : "" :
                _data.Database.SkillInfos.TryGetValue(ability.Id, out var skill) ? skill.Description : "";
            return BattleHudText.Description(text);
        }

    }
}
