// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Linq;

    [Flags]
    internal enum LegacySaveCompatibility
    {
        None = 0,
        SceneQueryCheckpoint = 1,
#if PAL3A
        WaterCheckpoint = 2,
        GhostAuthoredInitial = 4,
#endif
    }

    // These are continuation policies for missing old-remake capabilities,
    // never reconstructed original history. A new save records its choice.
    internal static class LegacySaveCompatibilityPolicy
    {
        internal static bool IsAllowed(LegacySaveCompatibility compatibility)
        {
            const LegacySaveCompatibility allowed = LegacySaveCompatibility.SceneQueryCheckpoint
#if PAL3A
                | LegacySaveCompatibility.WaterCheckpoint | LegacySaveCompatibility.GhostAuthoredInitial
#endif
                ;
            return (compatibility & ~allowed) == 0;
        }

        internal static bool TrySelect(GameSaveSnapshot snapshot, out LegacySaveCompatibility compatibility)
        {
            compatibility = LegacySaveCompatibility.None;
            if (snapshot == null || snapshot.World == null ||
                snapshot.NativeArchiveQueries != null && !snapshot.NativeArchiveQueries.IsValid())
                return false;

            if (snapshot.Compatibility.HasValue)
            {
                compatibility = snapshot.Compatibility.Value;
            }
            else
            {
                // A partially qualified ledger keeps its unknown rooms after
                // re-saving; non-null alone does not establish old history.
                bool queryCheckpoint = snapshot.NativeArchiveQueries?.MissingScenesKnownAbsent != true;
#if PAL3A
                // An older projection can know this room's Switch bytes but
                // still lack full water OnLoad data. A known process count
                // must keep native motion while using its older checkpoint.
                queryCheckpoint |= snapshot.NativeArchiveQueries?.Scenes.Any(scene =>
                    scene.Records.Any(record => record.Type == 53 && record.RuntimeRecord == null)) == true;
#endif
                if (queryCheckpoint)
                    compatibility |= LegacySaveCompatibility.SceneQueryCheckpoint;
#if PAL3A
                if (!snapshot.NativeWater53Count.HasValue)
                    compatibility |= LegacySaveCompatibility.WaterCheckpoint;
                if (MayNeedLegacyGhostLayout(snapshot.NativeArchiveQueries))
                    compatibility |= LegacySaveCompatibility.GhostAuthoredInitial;
#endif
            }

            if (!IsAllowed(compatibility))
                return false;
#if PAL3A
            bool waterCheckpoint = (compatibility & LegacySaveCompatibility.WaterCheckpoint) != 0;
            if (waterCheckpoint && snapshot.NativeWater53Count.HasValue ||
                !waterCheckpoint && !snapshot.NativeWater53Count.HasValue)
                return false;
            // A missing original counter cannot authorize newly typed raw
            // records. This remains invalid even with an explicit old policy.
            if (!snapshot.NativeWater53Count.HasValue &&
                (snapshot.World.Any(item => item?.State?.NativeWaterRecord != null) ||
                 snapshot.NativeArchiveQueries?.Scenes.Any(scene => scene.Records.Any(record =>
                     record.Type == 53 && record.RuntimeRecord != null)) == true))
                return false;
#endif
            return true;
        }

#if PAL3A
        private static bool MayNeedLegacyGhostLayout(NativeArchiveQuerySnapshot history)
        {
            if (history?.MissingScenesKnownAbsent != true)
                return true;
            NativeArchiveQueryScene scene = history.Scenes.FirstOrDefault(item =>
                NativeArchiveQueryNames.Matches(item.City, "y01") && NativeArchiveQueryNames.Matches(item.Room, "1"));
            // This only permits a classified fallback. A complete replay is
            // always attempted first; a permission cannot reset valid history.
            return scene?.Records.Any(record => !record.CompleteInfo.HasValue && record.Type is not (>= 60 and <= 68) ||
                record.Type == 22 && !record.SubState.HasValue) == true;
        }
#endif
    }
}
