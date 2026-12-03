// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    // CUtil owns a different process stream from EXE CRT rand, despite the
    // same LCG coefficients. Each battle Init reseeds it and clears its count.
    // CG fixed traps consume this stream without reseeding on Begin/Retry.
    // Remaining battle/inline consumers must preserve this shared history.
    internal static class NativeBattleRandom
    {
        private static uint _state = 123;
        private static uint _callCount;

        internal static uint State => _state;

        internal static uint CallCount => _callCount;

        internal static void SeedForBattle(uint milliseconds)
        {
            _state = milliseconds;
            _callCount = 0;
        }

        internal static void Restore(uint state, uint callCount)
        {
            _state = state;
            _callCount = callCount;
        }

        internal static int Next()
        {
            _state = unchecked(_state * 214013u + 2531011u);
            _callCount = unchecked(_callCount + 1);
            return (int)((_state >> 16) & 32767u);
        }
    }
}
