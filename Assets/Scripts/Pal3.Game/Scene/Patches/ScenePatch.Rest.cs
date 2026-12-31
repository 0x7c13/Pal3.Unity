// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using Core.Contract.Constants;
    using Script;

    internal readonly partial struct ScenePatch
    {
        private static bool IsHotel(string file, string name) =>
            string.Equals(file, "DealScript\\rest\\" + name, StringComparison.OrdinalIgnoreCase);

        internal static bool TryOverrideStay(string file, IUserVariableStore<ushort, int> variables, ref int after)
        {
#if PAL3A
            if (variables.Get(ScriptConstants.MainStoryVariableId) == 140300 && IsHotel(file, "q10rest.txt"))
            {
                // The callback owns the fade, room load and staging for this night.
                after = 2007;
                return true;
            }
#endif
            return false;
        }

#if PAL3
        // Resolve after the payment and party recovery. The confirmation
        // callback may have changed the story since the dialog opened.
        internal static (int Stage, string City, string Room, int? Camera)? StayDestination(string file, int story) =>
            story switch
            {
                11101 when IsHotel(file, "q01rest.txt") => (11200, "q01", "xn01", null),
                120301 when IsHotel(file, "q13rest.txt") => (120302, "q13", "n06", 2),
                _ => null
            };
#endif
    }
}
