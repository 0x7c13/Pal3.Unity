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
    using Engine.Services;
    using UI.Party;
    using Sword = global::Pal3.Battle.BattleMagicSword;

    internal sealed partial class CraftingManager
    {
        private void ShowSword(Action back)
        {
            _menu().ShowSwordMenu(ReadSword, back);
        }

        private SwordMenu ReadSword()
        {
            Sword sword = ServiceLocator.Instance.Get<BattleManager>().Progress.CaptureMagicSword();
            string skill = _skills.TryGetValue(sword.SkillId, out var info) ? info.Name : "无";
            return new SwordMenu
            {
                AttackBonus = sword.AttackBonus,
                ChargeCoefficient = sword.ChargeCoefficient,
                ElementIndex = (int)sword.SelectedElement,
                SkillName = skill,
                LongjingshiCount = _inventory.GetQuantity(6408),
                HasSword = HasSword,
                FacesKnown = _state.SwordFacesKnown,
                PurifiedFaces = _state.PurifiedFaces,
                Offerings = Offerings,
                Preview = (face, items) =>
                {
                    Sword result = PreviewSword(sword, face, items);
                    return (result.AttackBonus, result.ChargeCoefficient,
                        _skills.TryGetValue(result.SkillId, out var next) ? next.Name : "无");
                },
                Purify = Purify,
            };
        }

        private SwordOffering[] Offerings(Dictionary<int, int> offerings)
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

            return _inventory.GetItemsInBagOrder()
                .Where(pair => IsSwordOffering(_items[pair.Key]))
                .Select(pair => new SwordOffering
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
        }

        private bool Purify(int face, IReadOnlyDictionary<int, int> offerings)
        {
            bool success = TryPurify(face, offerings);
            UI.MainMenu.PlayUiFeedbackSfx(success ? "wa027" : "wa004");
            return success;
        }
    }
}
#endif
