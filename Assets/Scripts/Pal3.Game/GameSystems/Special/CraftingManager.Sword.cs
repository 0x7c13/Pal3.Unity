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
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Dev;
    using Engine.Services;
    using Team;
    using Sword = global::Pal3.Battle.BattleMagicSword;
    using SwordElement = global::Pal3.Battle.BattleSwordPurificationElement;

    internal sealed partial class CraftingManager
    {
        private static readonly string[] SwordElements = { "水", "火", "雷", "风", "土" };

        private bool HasSword => _actors.GetEquipment(0, EquipmentSlot.Weapon) == 6603;

        private void ShowSword(Action back)
        {
            Sword sword = ServiceLocator.Instance.Get<BattleManager>().Progress.Capture().MagicSword;
            string skill = _skills.TryGetValue(sword.SkillId, out var info) ? info.Name : "无";
            MainMenu menu = _menu();
            var worldMap = ServiceLocator.Instance.Get<WorldMap.WorldMapManager>();
            menu.NativeRenderSwordOverview(new MainMenu.NativeSwordOverviewModel
            {
                AttackBonus = sword.AttackBonus,
                ChargeCoefficient = sword.ChargeCoefficient,
                ElementIndex = (int)sword.SelectedElement,
                SkillName = skill,
                LongjingshiCount = _inventory.GetQuantity(6408),
                HasSword = HasSword,
                FacesKnown = _state.SwordFacesKnown,
                PurifiedFaces = _state.PurifiedFaces,
                SwordSkillEnabled = _state.SwordSkillEnabled,
                CanOpenFlight = worldMap.CanTravelFromCurrentScene(out bool restrictedByScene, notify: false),
                FlightRestrictedByScene = restrictedByScene,
                SelectFace = face =>
                {
                    if (_state.SwordFacesKnown && HasSword && (_state.PurifiedFaces & (1 << face)) == 0)
                        Offer(face, new Dictionary<int, int>(), null, () => ShowSword(back));
                },
                ShowLegacyNotice = !_state.SwordFacesKnown
                    ? () => menu.RenderServiceText("旧档净化记录",
                        "此旧档未记录阴阳面，已保留魔剑属性；导入原版存档可恢复完整净化记录。", () => ShowSword(back))
                    : null,
                OpenFlight = _state.SwordSkillEnabled ? () => menu.OpenSwordTravel() : null,
                OpenCrafting = menu.HasNativeToolbarSession ? () => ShowCrafting(0, () => ShowSword(back)) : null,
                Back = back,
            });
        }

        private void Offer(int face, Dictionary<int, int> offerings, string feedback, Action back)
        {
            // Prune any stale selection counts against current live inventory.
            foreach (int id in offerings.Keys.ToArray())
            {
                int owned = _inventory.GetQuantity(id);
                if (owned <= 0 || !_items.TryGetValue(id, out var info) || !IsSwordOffering(info))
                    offerings.Remove(id);
                else if (offerings[id] > owned)
                    offerings[id] = owned;
            }

            int total = offerings.Sum(pair => _items[pair.Key].AncientValue * pair.Value);
            var candidates = _inventory.GetItemsInBagOrder()
                .Where(pair => IsSwordOffering(_items[pair.Key]))
                .Select(pair => new MainMenu.NativeSwordOfferingItem
                {
                    ItemId = pair.Key,
                    Name = _items[pair.Key].Name,
                    Type = _items[pair.Key].Type,
                    Price = _items[pair.Key].Price,
                    AncientValue = _items[pair.Key].AncientValue,
                    Owned = pair.Value,
                    Selected = offerings.GetValueOrDefault(pair.Key),
                })
                .ToArray();

            Sword current = ServiceLocator.Instance.Get<BattleManager>().Progress.Capture().MagicSword;
            Sword preview = offerings.Count > 0 ? PreviewSword(current, face, offerings) : current;
            string currentSkill = _skills.TryGetValue(current.SkillId, out var curSkillInfo) ? curSkillInfo.Name : "无";
            string previewSkill = _skills.TryGetValue(preview.SkillId, out var prevSkillInfo) ? prevSkillInfo.Name : "无";
            int ljsCount = _inventory.GetQuantity(6408);
            bool canConfirm = _state.SwordFacesKnown && _state.SwordPurifyingEnabled && HasSword &&
                ljsCount > 0 && offerings.Count > 0 && total is > 0 and <= 300;

            _menu().NativeRenderSwordPurify(new MainMenu.NativeSwordPurifyModel
            {
                Face = face,
                ElementName = SwordElements[face / 2],
                SideName = face % 2 == 0 ? "阴面" : "阳面",
                AncientTotal = total,
                LongjingshiCount = ljsCount,
                CurrentAttack = current.AttackBonus,
                CurrentCharge = current.ChargeCoefficient,
                CurrentSkill = currentSkill,
                PreviewAttack = preview.AttackBonus,
                PreviewCharge = preview.ChargeCoefficient,
                PreviewSkill = previewSkill,
                CanConfirm = canConfirm,
                Feedback = feedback,
                Candidates = candidates,
                AddOne = id =>
                {
                    int selected = offerings.GetValueOrDefault(id);
                    if (selected < _inventory.GetQuantity(id) && total + _items[id].AncientValue <= 300)
                        offerings[id] = selected + 1;
                    Offer(face, offerings, null, back);
                },
                RemoveOne = id =>
                {
                    int selected = offerings.GetValueOrDefault(id);
                    if (selected > 1)
                        offerings[id] = selected - 1;
                    else
                        offerings.Remove(id);
                    Offer(face, offerings, null, back);
                },
                ClearAll = () => Offer(face, new Dictionary<int, int>(), null, back),
                Confirm = () =>
                {
                    if (TryPurify(face, offerings))
                    {
                        Pal3.Instance.Execute(new PlaySfxCommand("wa027", 1));
                        back();
                    }
                    else
                    {
                        Pal3.Instance.Execute(new PlaySfxCommand("wa004", 1));
                        Offer(face, offerings, "未能净化：请核对龙精石、祭品和魔剑装备状态。", back);
                    }
                },
                Back = back,
            });
        }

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
