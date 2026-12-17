// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using Battle;

    public enum BattleDamageNumberColorMode
    {
        Original,
        Yellow,
        White,
        ByTarget
    }

    public static class BattleDamageNumberColors
    {
        public static uint DamageBase(BattleSide target) => target == BattleSide.Enemy ? 0xaa9271u : 0x5f6bdcu;

        public static uint Resolve(uint nativeColor, BattleDamageNumberColorMode mode, BattleSide target = BattleSide.Ally)
        {
            // The native projection uniquely assigns this color to HP damage
            // and its zero result. Keep all other number kinds unchanged.
            if (nativeColor != 0x3232ffu)
                return nativeColor;
            return mode switch
            {
                BattleDamageNumberColorMode.Yellow => 0xffff00u,
                BattleDamageNumberColorMode.White => 0xffffffu,
                BattleDamageNumberColorMode.ByTarget => target == BattleSide.Enemy ? 0xf4f6ffu : 0xf2f7ffu,
                _ => nativeColor
            };
        }
    }
}
