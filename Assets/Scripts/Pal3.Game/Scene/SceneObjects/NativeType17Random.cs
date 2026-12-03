// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    // Shared EXE CRT rand/srand, also used by CG props, AI and spawning.
    // It is process state, not serialized or reset with a world. Original
    // subsystem srand sites and other CRT consumers are not all connected.
    internal static class NativeType17Random
    {
        private static uint _state = 1;

        internal static uint State => _state;

        internal static void Seed(uint seed) => _state = seed;

        internal static void Restore(uint state) => _state = state;

        internal static int Next()
        {
            _state = unchecked(_state * 214013u + 2531011u);
            return (int)((_state >> 16) & 32767u);
        }
    }
}
