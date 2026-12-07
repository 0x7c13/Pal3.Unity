// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle
{
    using System;

    public static class BattlePlayerGrowth
    {
        // Other attributes keep their values from the supplied actor definition.
        public static void Apply(int[] values, int identity, int level, string variant)
        {
            if (variant == "PAL3")
            {
                values[0] = level * new[] { 8, 7, 9, 7, 9 }[identity] + new[] { 80, 75, 80, 60, 100 }[identity];
                values[1] = BattleBasicRules.Round((float)(Math.Sqrt(level) * 9 + new[] { 8, 6, 7, 5, 9 }[identity]));
                values[2] = level * new[] { 4, 5, 4, 6, 4 }[identity] + new[] { 25, 25, 22, 30, 20 }[identity];
                values[3] = BattleBasicRules.Round(level * new[] { 4.5f, 4f, 4.5f, 4f, 5f }[identity] + new[] { 26, 24, 20, 22, 35 }[identity]);
                values[4] = BattleBasicRules.Round(level * new[] { 3.3f, 3f, 3.5f, 3f, 3f }[identity] + new[] { 17, 13, 16, 16, 18 }[identity]);
            }
            else
            {
                values[0] = level * new[] { 8, 9, 7, 9, 9 }[identity] + new[] { 70, 80, 65, 85, 90 }[identity];
                values[1] = level + new[] { 8, 12, 6, 16, 10 }[identity];
                values[2] = level * new[] { 4, 3, 8, 6, 5 }[identity] + new[] { 20, 16, 40, 30, 24 }[identity];
                values[3] = BattleBasicRules.Round(level * new[] { 5f, 5.5f, 4.5f, 6f, 6f }[identity] + new[] { 20, 25, 18, 30, 28 }[identity]);
                values[4] = BattleBasicRules.Round(level * new[] { 4f, 4f, 4f, 5f, 5f }[identity] + new[] { 18, 14, 16, 17, 20 }[identity]);
            }
        }
    }
}
