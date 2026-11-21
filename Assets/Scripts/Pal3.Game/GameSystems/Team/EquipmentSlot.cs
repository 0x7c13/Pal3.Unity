// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Team
{
    using Core.Contract.Enums;

    public enum EquipmentSlot
    {
        Weapon,
        Hat,
        Clothing,
        Shoes,
        Accessory1,
        Accessory2
    }

    internal static class EquipmentSlotExtensions
    {
        public static ItemType ItemTypeForSlot(this EquipmentSlot slot) => slot switch
        {
            EquipmentSlot.Weapon => ItemType.Weapon,
            EquipmentSlot.Hat => ItemType.Hat,
            EquipmentSlot.Clothing => ItemType.Cloth,
            EquipmentSlot.Shoes => ItemType.Shoes,
            EquipmentSlot.Accessory1 or EquipmentSlot.Accessory2 => ItemType.Wearable,
            _ => ItemType.None
        };
    }
}
