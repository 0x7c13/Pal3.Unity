// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using GameSystems.Team;
    using UI.Party;
#if PAL3A
    using GameSystems.Special;
#endif

    public sealed partial class MainMenu
    {
        internal void ShowInventory(int category = 0, int? selected = null)
        {
            category = Math.Clamp(category, 0, InventoryTabs.Length - 1);
            IReadOnlyList<PlayerActorId> team = _teamManager.GetActorsInMenuOrder();
            PlayerActorId focused = ResolvePartyActor(_selectedActor, team);
            _selectedActor = (int)focused;

            if (team.Count == 0)
            {
                ShowSystem();
                return;
            }

            var menu = BeginPartyPage(team, focused);
            var bag = new InventoryMenu
            {
                Categories = InventoryTabs.Select(tab => tab switch
                {
                    "恢复" => T("恢复", "恢復"),
                    "攻击" => T("攻击", "攻擊"),
                    "仙宝" => T("仙宝", "仙寶"),
                    "尸块" => T("尸块", "屍塊"),
                    _ => tab
                }).ToArray(),
                Sort = InventorySortLabel(),
                SortNext = NextInventorySort,
                List = categoryId => InventoryItems(categoryId, team),
                Describe = id => InventoryDetail(id, team),
                Special = (group, id) => ExecuteInventoryItem(id, group, () => ShowInventory(group, selected: id))
            };
#if PAL3A
            if (CraftingManager.IsCraftingUnlocked(_userVariableStore))
#endif
                bag.Craft = (group, id) => OpenSpecialPage(MenuSection.Crafting, () => ShowInventory(group, selected: id));

            _party = InventoryScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, menu, bag, category, selected);
        }

        private string InventorySortLabel() => _inventorySort switch
        {
            InventorySortMode.Price => T("价格排序", "價格排序"),
            InventorySortMode.ById => "功能排序",
            InventorySortMode.Priority => T("可用优先", "可用優先"),
            _ => Expansion ? T("使用顺序", "使用順序") : T("默认排序", "預設排序")
        };

        private string NextInventorySort()
        {
            _inventorySort = _inventorySort switch
            {
                InventorySortMode.Default => InventorySortMode.Price,
                InventorySortMode.Price => InventorySortMode.ById,
#if PAL3
                InventorySortMode.ById => InventorySortMode.Priority,
#endif
                _ => InventorySortMode.Default
            };
            return InventorySortLabel();
        }

        private List<BagItem> InventoryItems(int category, IReadOnlyList<PlayerActorId> team)
        {
            var items = CollectInventoryItems(category, team);
            var entries = new List<BagItem>(items.Count);
            foreach (var pair in items)
            {
                if (_inventory.TryGetItemInfo(pair.Key, out var item))
                    entries.Add(new BagItem { Id = pair.Key, Name = item.Name, Quantity = pair.Value });
            }
            return entries;
        }

        private ItemDetail InventoryDetail(int id, IReadOnlyList<PlayerActorId> team)
        {
            _inventory.TryGetItemInfo(id, out var item);
            var (description, effect, vitalTextLength) = DescribeItem(id, item);
            var detail = new ItemDetail
            {
                Price = item.Price,
                Description = description,
                Effect = effect,
                VitalTextLength = vitalTextLength,
                Scope = item.TargetRangeType switch
                {
                    TargetRangeType.EnemyPartySingle => T("敌方单人", "敵方單人"),
                    TargetRangeType.EnemyPartyAll => T("敌方全体", "敵方全體"),
                    _ => null
                },
                ActionLabel = "放大查看",
                Action = ItemAction.Inspect
            };
#if PAL3A
            if (_paperweightMenuSelection != null && ItemDetails.MatchesInventoryCategory(item, 4))
            {
                detail.Action = ItemAction.Special;
                detail.Usable = _paperweightMenuSelection.CanSelect(id);
                detail.ActionLabel = detail.Usable ? "放置" : "不可放置";
                return detail;
            }
#endif
            if (!_progress.TryGetFieldItem(id, out _) || id == NavigationBeeItemId || id == EarthOrbItemId ||
                id == PlayerProgressManager.LuringPowderItemId && !IsInMaze())
            {
                detail.Usable = CanUseInventoryItem(id, team, out string label);
                if (detail.Usable || item.PlaceOfUseType == PlaceOfUseType.Combat ||
                    id is NavigationBeeItemId or EarthOrbItemId or PlayerProgressManager.LuringPowderItemId)
                {
                    detail.Action = ItemAction.Special;
                    detail.ActionLabel = label switch
                    {
                        "仅限战斗" => T("仅限战斗", "僅限戰鬥"),
                        "仅限迷宫" => T("仅限迷宫", "僅限迷宮"),
                        "此地禁飞" => T("此地禁飞", "此地禁飛"),
                        _ => label
                    };
                }
                return detail;
            }

            if (item.TargetRangeType == TargetRangeType.FirstPartyAll)
            {
                detail.Action = ItemAction.Party;
                detail.Usable = _progress.CanUseFieldItem(id, null);
                detail.ActionLabel = detail.Usable ? "使用" : T("当前不可用", "目前不可用");
                return detail;
            }

            detail.Action = ItemAction.Single;
            detail.Permanent = item.Type == ItemType.Treasure;
            detail.Vitals = detail.Permanent || item.AttributeImpacts == null ? System.Array.Empty<int>() : item.AttributeImpacts
                .Where(pair => PlayerProgressManager.IsVitalRecovery(pair.Key, pair.Value))
                .Select(pair => (int)pair.Key).ToArray();
            detail.Targets = new (bool, int[])[team.Count];
            for (int i = 0; i < team.Count; i++)
            {
                bool enabled = _progress.TryPreviewFieldItem(id, team[i], out var after);
                detail.Targets[i] = (enabled, after);
                detail.Usable |= enabled;
            }
            detail.ActionLabel = detail.Usable ? T("选择对象", "選擇對象") :
                detail.Vitals.Length > 0 ? T("全队已满", "全隊已滿") : T("无适用对象", "無適用對象");
            return detail;
        }
    }
}
