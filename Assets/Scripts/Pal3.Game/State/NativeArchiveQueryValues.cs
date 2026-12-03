// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3 || PAL3A
namespace Pal3.Game.State
{
    using System;

    internal static class NativeArchiveQueryValues
    {
        internal static byte ReadSwitch(NativeArchiveQueryLedger archive, string city, string room, int objectId)
        {
            NativeArchiveQueryResult result = archive.Lookup(city, room, objectId);
            RequireKnown(result, city, room);
            return result.Status == NativeArchiveQueryStatus.Found ? result.Record.Switch : (byte)0;
        }

#if PAL3A
        internal static bool TryReadChest(NativeArchiveQueryLedger archive, string city, string room,
            int objectId, out byte state)
        {
            state = 0;
            // A163 tests strlen first and never writes for an empty C string.
            if (NativeArchiveQueryNames.Matches(room, string.Empty))
                return false;

            NativeArchiveQueryResult result = archive.Lookup(city, room, objectId);
            RequireKnown(result, city, room);
            if (result.Status != NativeArchiveQueryStatus.Found || result.Record.Type is not (26 or 41))
                return false;

            if (result.Record.LegacyChestCheckpoint)
                throw new NotSupportedException($"The published chest checkpoint is not a native Sub byte for {city}/{room}/{objectId}.");

            // Validation requires a present byte for these saved types. Zero
            // is a real result, not an absent record or an authored fallback.
            state = result.Record.SubState.Value;
            return true;
        }

#endif

        private static void RequireKnown(NativeArchiveQueryResult result, string city, string room)
        {
            if (result.Status == NativeArchiveQueryStatus.Unknown)
                throw new NotSupportedException($"Native archive query history is unknown for {city}/{room}.");
        }
    }
}
#endif
