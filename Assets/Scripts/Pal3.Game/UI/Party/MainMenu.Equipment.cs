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

    public sealed partial class MainMenu
    {
        internal void ShowEquipment(PlayerActorId actor, EquipmentSlot slot = EquipmentSlot.Weapon, int? selected = null)
        {
            if (!CheckPartyMember(actor))
                return;
            _selectedActor = (int)actor;
            var team = _teamManager.GetActorsInMenuOrder();
            var menu = BeginPartyPage(team, actor);
            var equipment = new EquipmentMenu
            {
                Read = active => EquipmentFor(_selectedActor, active),
                Equip = (active, id) =>
                {
                    bool equipped = _teamManager.IsActorInTeam((PlayerActorId)_selectedActor) &&
                        _progress.TryEquipFromMenu(_selectedActor, active, id);
                    PlayUiFeedbackSfx(equipped ? SfxEquip : SfxError);
                    return equipped;
                },
                Fill = () =>
                {
                    int count = _teamManager.IsActorInTeam((PlayerActorId)_selectedActor)
                        ? _progress.FillEmptyEquipmentSlots(_selectedActor) : 0;
                    PlayUiFeedbackSfx(count > 0 ? SfxEquip : SfxError);
                    return count;
                }
            };
            _party = EquipmentScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, menu, equipment, slot, selected);
        }

        private EquipmentOptions EquipmentFor(int actor, EquipmentSlot slot)
        {
            var options = new EquipmentOptions
            {
                Baseline = GetEquipmentComparisonBaseline(actor)
            };
            int[] emptySlot = null;
            for (int i = 0; i < options.Worn.Length; i++)
            {
                var part = (EquipmentSlot)i;
                int id = _progress.GetEquipment(actor, part);
                if (id != 0)
                    options.Worn[i] = Describe(id, part);
            }
            if (options.Worn[(int)slot] != null && PlayerProgressManager.CanManuallyUnequip(slot))
                options.RemoveDelta = ComputeEquipmentDeltas(actor, slot, 0, options.Baseline);

            var stacks = CollectEquipmentCandidates(slot);
            var items = stacks.Where(pair => pair.Key != options.Worn[(int)slot]?.Id)
                .ToDictionary(pair => pair.Key, pair => Describe(pair.Key, slot, pair.Value));
            options.SortNext = () =>
            {
                _equipSort = _equipSort switch
                {
                    InventorySortMode.Default => InventorySortMode.Priority,
                    InventorySortMode.Priority => InventorySortMode.Price,
                    InventorySortMode.Price => InventorySortMode.ById,
                    _ => InventorySortMode.Default
                };
                SortCandidates();
            };
            SortCandidates();
            return options;

            void SortCandidates()
            {
                options.Sort = _equipSort switch
                {
                    InventorySortMode.Priority => T("属性排序", "屬性排序"),
                    InventorySortMode.Price => T("价格排序", "價格排序"),
                    InventorySortMode.ById => "功能排序",
                    _ => T("默认排序", "預設排序")
                };
                options.ShowPrice = _equipSort == InventorySortMode.Price;
                options.Candidates.Clear();
                // Preserve bag order for the default mode. Only the ID sort mutates its input.
                var ordered = SortBagItems(new List<KeyValuePair<int, int>>(stacks), _equipSort);
                var candidates = ordered.Where(pair => items.ContainsKey(pair.Key)).Select(pair => items[pair.Key]);
                if (_equipSort == InventorySortMode.Priority)
                {
                    candidates = candidates.OrderBy(item => item.Unavailable)
                        .ThenByDescending(item => item.Unavailable ? UnavailableEquipmentScore(item.Id) : EquipmentAttributeScore(item.Delta))
                        .ThenBy(item => item.Id);
                }
                options.Candidates.AddRange(candidates);
            }

            GearItem Describe(int id, EquipmentSlot part, int quantity = 0)
            {
                _inventory.TryGetItemInfo(id, out var item);
                bool candidate = quantity > 0;
                bool available = !candidate || _progress.CanEquip(actor, part, id);
                string description = ItemDetails.EquipmentDescription(item, UseTraditionalChinese);
                bool showStats = available && !item.Description.Contains('$');
                int[] preview = available && (candidate || showStats)
                    ? _progress.PreviewEquipmentMaximumAttributes(actor, part, id) : null;
                if (showStats)
                {
                    // Include purification effects on the magic sword, relative to an empty slot.
                    int[] empty = part == slot ? emptySlot ??= _progress.PreviewEquipmentMaximumAttributes(actor, part, 0)
                        : _progress.PreviewEquipmentMaximumAttributes(actor, part, 0);
                    string stats = FormatEquipmentAttributes(preview, empty);
                    if (stats.Length > 0)
                        description += "\n" + stats;
                }
                var lines = description.Split('\n');
                string summary = string.Join(" ", lines.Skip(1)).Trim();
                // The two games use the state byte as an enable flag. The value alone
                // does not grant an on-hit effect (e.g. PAL3A 82104).
                if (item.Type == ItemType.Weapon)
                {
                    foreach (var state in item.CombatStates)
                    {
                        if (state.Key < ActorCombatStateType.Dying && state.Value.Flags != 0)
                            summary += $" {state.Value.Value}%";
                    }
                }
                return new GearItem
                {
                    Id = id,
                    Quantity = quantity,
                    Unavailable = !available,
                    Delta = candidate && available ? EquipmentDelta(preview, options.Baseline) : null,
                    Name = item.Name,
                    Description = lines[0].Trim(),
                    Summary = summary,
                    Price = item.Price,
                    Special = string.Join(" ", summary.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(IsEffect)),
                    Tilt = part == EquipmentSlot.Weapon ? WeaponTilt(item.WeaponType) : 0
                };
            }
        }

        // Numeric bonuses already have their own comparison rows. Keep states and passives separately.
        private static bool IsEffect(string token)
        {
            if (token.Length == 1 && "水火风風雷土".Contains(token))
                return false;
            return token.Length < 2 || !"精气氣神武防速运運水火风風雷土".Contains(token[0]) ||
                token[1] is not ('+' or '-') && !token.Substring(1).StartsWith("上限", StringComparison.Ordinal);
        }

        private static float WeaponTilt(WeaponType type)
        {
#if PAL3
            return type switch
            {
                WeaponType.Bow => 52,
                WeaponType.Sword => -132,
                WeaponType.Spine => 15,
                _ => 40
            };
#elif PAL3A
            // PAL3A uses different weapon categories for the same numeric IDs.
            return (int)type switch
            {
                1 or 4 or 5 or 7 or 9 => 28,
                8 => 38,
                _ => 0
            };
#endif
        }
    }
}
