// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Team;

    public sealed partial class MainMenu
    {
        private enum InventorySortMode
        {
            Default = 0,
            Price = 1,
            Priority = 2,
            ById = 3,
        }

#if PAL3
        private static readonly string[] InventoryTabs = { "恢复", "仙宝", "攻击", "尸块", "古董", "特殊" };
#elif PAL3A
        private static readonly string[] InventoryTabs = { "恢复", "攻击", "仙宝", "合成", "特殊" };
#endif

#if PAL3
        private InventorySortMode _inventorySort = InventorySortMode.Default;
#elif PAL3A
        // Start in function order, matching the shop. SortUse still restores stack order.
        private InventorySortMode _inventorySort = InventorySortMode.ById;
#endif

        private List<KeyValuePair<int, int>> SortBagItems(List<KeyValuePair<int, int>> items,
            InventorySortMode mode)
        {
            int Price(KeyValuePair<int, int> pair) =>
                _inventory.TryGetItemInfo(pair.Key, out GameItemInfo info) ? info.Price : 0;

            // Both pages build a fresh list with one stack per item ID.
            if (mode == InventorySortMode.ById)
            {
                items.Sort(static (a, b) => a.Key.CompareTo(b.Key));
                return items;
            }

            return mode switch
            {
#if PAL3
                InventorySortMode.Price => items.OrderBy(Price).ThenBy(pair => pair.Key).ToList(),
#elif PAL3A
                InventorySortMode.Price => items.OrderByDescending(Price).ThenBy(pair => pair.Key).ToList(),
#endif
                _ => items,
            };
        }

        private List<KeyValuePair<int, int>> CollectInventoryItems(int category, IReadOnlyList<PlayerActorId> team)
        {
            var list = new List<KeyValuePair<int, int>>();
            foreach (KeyValuePair<int, int> pair in _inventory.GetItemsInBagOrder())
            {
                if (pair.Value <= 0 || !_inventory.TryGetItemInfo(pair.Key, out GameItemInfo item))
                {
                    continue;
                }

                if (ItemDetails.MatchesInventoryCategory(item, category))
                {
                    list.Add(pair);
                }
            }

            return _inventorySort == InventorySortMode.Priority
                ? list
                    .OrderByDescending(pair => CanUseInventoryItem(pair.Key, team, out _) ? 1 : 0)
                    .ThenByDescending(pair => pair.Value)
                    .ThenBy(pair => pair.Key)
                    .ToList()
                : SortBagItems(list, _inventorySort);
        }

#if PAL3
        private bool HasFieldItemTarget(int itemId, GameItemInfo item, IReadOnlyList<PlayerActorId> team)
        {
            if (item.TargetRangeType == TargetRangeType.FirstPartyAll)
                return _progress.CanUseFieldItem(itemId, null);

            for (int i = 0; i < team.Count; i++)
                if (_progress.CanUseFieldItem(itemId, team[i]))
                    return true;
            return false;
        }
#endif

        private bool CanUseInventoryItem(int itemId, IReadOnlyList<PlayerActorId> team, out string label)
        {
            if (!_inventory.TryGetItemInfo(itemId, out GameItemInfo item) || _inventory.GetQuantity(itemId) <= 0)
            {
                label = "不可使用";
                return false;
            }
#if PAL3A
            if (ItemDetails.MatchesInventoryCategory(item, 4) && _paperweightMenuSelection != null)
            {
                label = "放置";
                return _paperweightMenuSelection.CanSelect(itemId);
            }
#endif

            if (itemId == NavigationBeeItemId)
            {
                bool inMaze = IsInMaze();
                label = inMaze ? "使用" : "仅限迷宫";
                return inMaze;
            }

            if (itemId == EarthOrbItemId)
            {
                bool usable = CanUseEarthOrb();
                label = usable ? "使用" : "此地禁飞";
                return usable;
            }

#if PAL3
            if (itemId == SeekingMouseItemId)
            {
                label = "使用";
                return true;
            }
#endif

            if (_progress.TryGetFieldItem(itemId, out _))
            {
                if (itemId == PlayerProgressManager.LuringPowderItemId && !IsInMaze())
                {
                    label = "仅限迷宫";
                    return false;
                }

                label = "使用";
#if PAL3
                return HasFieldItemTarget(itemId, item, team);
#elif PAL3A
                return true;
#endif
            }

            label = item.PlaceOfUseType == PlaceOfUseType.Combat ? "仅限战斗" : "不可使用";
            return false;
        }

        private void ExecuteInventoryItem(int itemId, int category, Action back)
        {
#if PAL3A
            if (category == 4 && _paperweightMenuSelection != null)
            {
                if (!TrySubmitPaperweightItem(itemId))
                    PlayUiFeedbackSfx(SfxError);
                return;
            }
#endif
            if (!_inventory.TryGetItemInfo(itemId, out GameItemInfo item) || _inventory.GetQuantity(itemId) <= 0)
            {
                PlayUiFeedbackSfx(SfxError);
                back();
                return;
            }

            if (itemId == NavigationBeeItemId)
            {
                if (!TryUseNavigationBee())
                {
                    PlayUiFeedbackSfx(SfxError);
                    string message = IsInMaze() ? "此处无法使用引路蜂。" : "引路蜂只能在迷宫中使用。";
                    LibraryMessage(item.Name, message, back);
                    return;
                }

                PlayUiFeedbackSfx(SfxOk);
                return;
            }

            if (itemId == EarthOrbItemId)
            {
                if (!CanUseEarthOrb())
                {
                    PlayUiFeedbackSfx(SfxError);
                    LibraryMessage(item.Name, "当前场景无法使用土灵珠。", back);
                    return;
                }

                PlayUiFeedbackSfx(SfxOk);
                UseEarthOrb();
                return;
            }

#if PAL3
            if (itemId == SeekingMouseItemId)
            {
                PlayUiFeedbackSfx(SfxOk);
                UseSeekingMouse();
                return;
            }
#endif

            PlayUiFeedbackSfx(SfxError);
            LibraryMessage(item.Name, "此物品无法在战斗外直接使用。", back);
        }

        private (string Description, string Effect, int VitalTextLength) DescribeItem(int itemId, GameItemInfo item)
        {
            string text = item.Description ?? string.Empty;
            int split = text.IndexOf('$');
            string description = split < 0 ? text : text[..split];
            string effect = split < 0 ? null : text[(split + 1)..].Trim();
            string summary = BuildItemEffectSummary(itemId, item, effect, out int vitalTextLength);
            return (description.Trim(), summary, vitalTextLength);
        }

        private string BuildItemEffectSummary(int itemId, GameItemInfo item, string shortEffect, out int vitalTextLength)
        {
            vitalTextLength = 0;
            var sb = new StringBuilder();
            if (itemId == NavigationBeeItemId)
            {
                return T("迷宫中指引出口路线", "迷宮中指引出口路線");
            }

            if (itemId == EarthOrbItemId)
            {
                return T("在迷宫中传送至迷宫入口", "在迷宮中傳送至迷宮入口");
            }

#if PAL3
            if (itemId == SeekingMouseItemId)
            {
                return T("探查此地隐藏的古董", "探查此地隱藏的古董");
            }
#endif

            if (item.ItemSpecialType == ItemSpecialType.LevelIncrease)
                return T("等级+1", "等級+1");

            int skillId = PlayerProgressManager.GetTaughtSkill(item.ItemSpecialType);
            if (skillId != 0 && _progress.TryGetSkillInfo(skillId, out var skill))
                return T("习得", "習得") + skill.Name;

            if (item.AttributeImpacts != null)
            {
                string attrNames = T("精气神武防速运水火风雷土", "精氣神武防速運水火風雷土");
                foreach (KeyValuePair<ActorAttributeType, AttributeImpact> pair in item.AttributeImpacts)
                {
                    int idx = (int)pair.Key;
                    if (idx < 0 || idx >= attrNames.Length)
                    {
                        continue;
                    }

                    if (ItemDetails.FormatImpact(attrNames[idx].ToString(), pair.Value, UseTraditionalChinese) is { } effect)
                    {
                        sb.Append(effect);
                        if (pair.Key is >= ActorAttributeType.Hp and <= ActorAttributeType.Mp)
                            vitalTextLength = sb.Length;
                        sb.Append(' ');
                    }
                }
            }

            // Resource text distinguishes antidotes and field effects. Keep the status alongside throwable damage.
            if (!string.IsNullOrEmpty(shortEffect))
            {
                if (sb.Length == 0)
                    return shortEffect;
                if (item.Type == ItemType.Throwable)
                {
                    string damage = sb.ToString().TrimEnd();
                    if (shortEffect.StartsWith("减少精", StringComparison.Ordinal) || shortEffect.StartsWith("減少精", StringComparison.Ordinal))
                        return damage + shortEffect[3..];
                    return damage + " · " + shortEffect;
                }
            }

            if (item.CombatStates != null)
            {
                if (item.CombatStates.TryGetValue(ActorCombatStateType.Death, out ItemCombatStateValue death) && death.Value == 2)
                {
                    sb.Append(T("复活 ", "復活 "));
                }

                if (item.CombatStates.Any(pair =>
                    pair.Key is >= ActorCombatStateType.PoisonWind and <= ActorCombatStateType.PoisonEarth &&
                    pair.Value.Value >= 2))
                {
                    sb.Append("解毒 ");
                }
            }

            if (item.TargetRangeType == TargetRangeType.FirstPartyAll)
            {
                sb.Append(T("(我方全体)", "(我方全體)"));
            }

            return sb.ToString().Trim();
        }
    }
}
