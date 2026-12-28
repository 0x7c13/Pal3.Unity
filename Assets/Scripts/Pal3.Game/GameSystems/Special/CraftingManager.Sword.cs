// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Battle;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Engine.Services;
    using Team;
    using Sword = global::Pal3.Battle.BattleMagicSword;
    using SwordElement = global::Pal3.Battle.BattleSwordPurificationElement;

    internal sealed partial class CraftingManager
    {
        internal int PurifiedSwordFaces => _state.SwordFacesKnown ? _state.PurifiedFaces : 0;

        private bool HasSword => _actors.GetEquipment(0, EquipmentSlot.Weapon) == 6603;

        internal static bool IsSwordOffering(GameItemInfo item) => item.Id != 6603 && item.AncientValue > 0 &&
            item.Type is ItemType.Weapon or ItemType.Hat or ItemType.Cloth or ItemType.Shoes or ItemType.Wearable;

        internal bool TryPurify(int face, IReadOnlyDictionary<int, int> offerings)
        {
            if (!_state.SwordFacesKnown || !_state.SwordPurifyingEnabled || !HasSword || face is < 0 or >= 10 ||
                (_state.PurifiedFaces & (1 << face)) != 0 || offerings == null || offerings.Count == 0 ||
                offerings.Any(pair => pair.Value <= 0 || !_items.TryGetValue(pair.Key, out var item) || !IsSwordOffering(item)))
                return false;
            long ancient = offerings.Sum(pair => (long)_items[pair.Key].AncientValue * pair.Value);
            if (ancient is <= 0 or > 300)
                return false;

            BattleProgress battle = ServiceLocator.Instance.Get<BattleManager>().Progress;
            var snapshot = battle.Capture();
            Sword sword = PreviewSword(snapshot.MagicSword, face, offerings);
            var changes = offerings.ToDictionary(pair => pair.Key, pair => -(long)pair.Value);
            changes[6408] = -1;
            if (!_inventory.TryApplyInventoryChanges(changes))
                return false;
            _state.SetSwordFace(face, true);
            snapshot.MagicSword = sword;
            battle.Restore(snapshot);
            return true;
        }

        private Sword PreviewSword(Sword current, int face, IReadOnlyDictionary<int, int> offerings)
        {
            int mask = _state.PurifiedFaces | (1 << face);
            int completed = 0;
            for (int element = 0; element < 5; element++)
                if (((mask >> (element * 2)) & 3) == 3)
                    completed |= 1 << (element == 2 ? 3 : element == 3 ? 2 : element);
            int skillId = 2224;
            foreach ((int id, SkillInfo skill) in _skills)
                if (id is >= 2201 and <= 2224 && skill.ElementAttributes != null &&
                    skill.ElementAttributes.Aggregate(0, (value, element) => value | (1 << (int)element)) == completed)
                {
                    skillId = id;
                    break;
                }

            return CalculateSword(current, (SwordElement)(face / 2), skillId,
                offerings.Select(pair => (_items[pair.Key], pair.Value)));
        }

        internal static Sword CalculateSword(Sword current, SwordElement element, int skillId,
            IEnumerable<(GameItemInfo Item, int Quantity)> offerings)
        {
            int weapons = 0, equipment = 0, adornments = 0, armor = 0;
            long weaponAttack = 0, adornmentAttack = 0, adornmentDefense = 0, armorDefense = 0;
            foreach ((GameItemInfo item, int quantity) in offerings)
            {
                int Attribute(int index) => item.AttributeImpacts?.GetValueOrDefault((ActorAttributeType)index).Value ?? 0;
                if (item.Type == ItemType.Weapon)
                {
                    weapons += quantity;
                    weaponAttack += (long)Attribute(3) * quantity;
                }
                else
                {
                    equipment += quantity;
                    if (item.Type == ItemType.Wearable)
                    {
                        adornments += quantity;
                        adornmentAttack += (long)Attribute(3) * quantity;
                        adornmentDefense += (long)Attribute(4) * quantity;
                    }
                    else
                    {
                        armor += quantity;
                        armorDefense += (long)Attribute(4) * quantity;
                    }
                }
            }
            int count = Math.Min(9, current.PurificationCount + 1);
            int[] minimum = { 40, 60, 70, 90, 90, 95, 110, 120, 140, 150 };
            int[] maximum = { 70, 90, 110, 120, 130, 145, 160, 185, 200, 220 };
            long attack = Math.Max(0, weapons == 0 ? 0 : weaponAttack / weapons) +
                Math.Max(0, adornments == 0 ? 0 : adornmentAttack / adornments) +
                Math.Max(0, adornments == 0 ? 0 : adornmentDefense / adornments) +
                (armor > 0 && armorDefense > 0 ? global::Pal3.Battle.BattleBasicRules.Round((armorDefense / armor) * (0.9f + armor / 100f) / 5f) : 0);
            Sword result = current.Copy();
            result.AttackBonus = Math.Clamp(global::Pal3.Battle.BattleBasicRules.Round(attack * (1f + count / 50f)), minimum[count], maximum[count]);
            result.ChargeCoefficient = (uint)Math.Clamp((long)current.ChargeCoefficient + equipment / 5 - weapons / 2, 1, 20);
            result.SelectedElement = element;
            result.PurificationCount = count;
            result.SkillId = skillId;
            return result;
        }
    }
}
#endif
