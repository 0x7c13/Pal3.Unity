// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;

    internal static class NativeRareChestRules
    {
        internal enum Outcome
        {
            Open, Destroy, Fail
        }

        internal readonly struct Decision
        {
            internal readonly Outcome Result;
            internal readonly int Variant;

            internal Decision(Outcome result, int variant)
            {
                Result = result;
                Variant = variant;
            }
        }

        private static readonly int[,] Opening =
        {
            { 0, 100, 70, 70, 70 }, { 100, 70, 70, 70, 0 },
            { 70, 70, 70, 0, 100 }, { 70, 70, 0, 100, 70 }, { 70, 0, 100, 70, 70 },
        };

        private static readonly int[,] Destruction =
        {
            { 50, 0, 10, 10, 10 }, { 0, 10, 10, 10, 50 },
            { 10, 10, 10, 50, 0 }, { 10, 10, 50, 0, 10 }, { 10, 50, 0, 10, 10 },
        };

        internal static Decision Decide(int element, int role, Func<int> customDraw)
        {
            if (element is < 0 or >= 5 || role is < 0 or >= 5 || customDraw == null)
                throw new ArgumentOutOfRangeException();
            int variant = customDraw() % 28 / 10;
            return new Decision(Chance(Opening[element, role], customDraw) ? Outcome.Open :
                Chance(Destruction[element, role], customDraw) ? Outcome.Destroy : Outcome.Fail, variant);
        }

        internal static bool Chance(int percent, Func<int> customDraw)
        {
            if (percent <= 0)
                return false;
            if (percent >= 100)
                return true;
            // Original FSTP Single then FISTP. This adapter uses nearest-even
            // compatibility; the absent A engine's process FCW is unproven.
            float scaled = percent * 10.24f;
            int threshold = (int)Math.Round(scaled, MidpointRounding.ToEven);
            return customDraw() % 1024 < threshold;
        }
    }
}
#endif
