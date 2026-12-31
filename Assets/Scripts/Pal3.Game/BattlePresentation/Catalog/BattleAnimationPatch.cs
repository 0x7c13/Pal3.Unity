// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;

    internal static class BattleAnimationPatch
    {
        // These PAL3A clips include the full sweep of the spell in their MV3 bounds.
        // Keep the original clip and markers, but use the resting body for melee reach.
        // Other clips and PAL3 keep their own bounds.
        internal static bool UseIdleBounds(int actorId, string clip)
        {
#if PAL3A
            return actorId switch
            {
                707 => string.Equals(clip, "x2", StringComparison.OrdinalIgnoreCase),
                708 or 712 or 713 or 714 or 715 or 716 or 717 or 718 or 719 or 723 =>
                    string.Equals(clip, "t1", StringComparison.OrdinalIgnoreCase),
                _ => false
            };
#elif PAL3
            return false;
#endif
        }
    }
}
