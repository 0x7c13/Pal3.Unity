// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;

    // The original F6F9A8 is process state. New stories, ordinary scene
    // resets and partial98 inheritance do not reseed this value.
    internal sealed class NativeSceneCounterState
    {
        internal int? Value { get; private set; } = 0;

        internal int? Capture() => Value;

        internal void Restore(int? value) => Value = value;

        internal int RequireValue() => Value ?? throw new NotSupportedException(
            "The native PAL3A water-surface completion count is unknown in this legacy save.");

        internal void CompleteMotion()
        {
            // An unknown legacy value stays unknown; completing one motion
            // cannot reconstruct its earlier process history.
            if (Value is { } count)
                Value = unchecked(count + 1);
        }

        internal int? CaptureMemento() => Value;

        internal void RestoreMemento(int? value) => Value = value;
    }
}
#endif
