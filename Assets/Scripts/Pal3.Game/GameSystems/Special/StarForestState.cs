// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Linq;
    using UnityEngine.Scripting;

    [Preserve]
    internal sealed class StarForestState
    {
        public int[] Captures = new int[10];
        public bool[] Completed = new bool[10];

        internal static int Threshold(int index) => index < 2 ? 30 : index < 4 ? 20 : 10;

        internal (int Money, int Experience, int Item, bool Final) Reward(int index)
        {
            if (index < 0 || index >= 10 || Completed[index])
                throw new InvalidOperationException("Star forest reward is unavailable.");
            bool final = Captures[index] >= Threshold(index);
            int amount = final ? 9999 : Captures[index] + 1;
            if (final && index >= 4)
                return (0, 0, index == 9 ? 84018 : 6701 + index - 4, true);
            bool experience = final ? index < 2 : index >= 4;
            return (experience ? 0 : amount, experience ? amount : 0, 0, final);
        }

        internal void CommitCapture(int index)
        {
            var reward = Reward(index);
            if (reward.Final)
                Completed[index] = true;
            else
                Captures[index]++;
        }

        internal StarForestState Copy() => new()
        {
            Captures = (int[])Captures.Clone(),
            Completed = (bool[])Completed.Clone(),
        };

        internal bool IsValid() => Captures is { Length: 10 } && Completed is { Length: 10 } &&
            Captures.Select((count, index) => count >= 0 && count <= Threshold(index)).All(valid => valid);

        internal static StarForestState FromOriginal(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length < 20)
                throw new System.IO.InvalidDataException("Truncated original star forest state.");
            var state = new StarForestState();
            for (int i = 0; i < 10; i++)
            {
                if (bytes[i] > 1 || bytes[10 + i] > Threshold(i))
                    throw new System.IO.InvalidDataException("Invalid original star forest state.");
                state.Completed[i] = bytes[i] == 0;
                state.Captures[i] = bytes[10 + i];
            }
            return state;
        }
    }
}
#endif
