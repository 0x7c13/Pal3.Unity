// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;

    // All indices refer to the same member order as PartyMenu. Positions use battle slot order.
    internal sealed class FormationMenu
    {
        internal int[] Positions;
        internal int Leader;
        internal bool CanLead;
        internal bool Sailing;
        internal Func<int, int, bool> Move;
        internal Func<int, bool> Lead;
        internal Func<int, int> Strategy;
        internal Action<int, int> Toggle;
        internal int[] Candidates = Array.Empty<int>();
        internal int Guardian = -1;
        internal int Protected = -1;
        internal float[] Favor;
        internal Action<int> Protect;

        internal int At(int slot) => Array.IndexOf(Positions, slot);

        internal bool TryMove(int index, int slot)
        {
            int previous = Positions[index];
            if (previous == slot || !Move(index, slot))
                return false;
            int other = At(slot);
            if (other >= 0)
                Positions[other] = previous;
            Positions[index] = slot;
            return true;
        }
    }
}
