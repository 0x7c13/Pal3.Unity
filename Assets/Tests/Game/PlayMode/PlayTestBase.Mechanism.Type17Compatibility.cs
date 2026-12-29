// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Linq;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using State;
#if PAL3A
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
#endif

    public abstract partial class PlayTestBase
    {
        private protected static void StripType17MetadataForLegacyFixture(GameSaveSnapshot snapshot)
        {
            snapshot.NativeType17Semantics = null;
            foreach (var entry in snapshot.World)
            {
                var saved = entry.State;
                if (saved.NativeType17Record == null)
                    continue; // Keep unrelated complete native bundles intact.
#if PAL3
                if (saved.NativeType17Record is { SubState: 1 })
                {
                    var scn = Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(
                        FileConstants.GetScnFileVirtualPath(entry.City, entry.Scene));
                    var info = scn.ObjectInfos.Single(value => value.Id == entry.Id);
                    if (info.Type == SceneObjectType.StaticOrAnimated && info.Parameters[1] != 0 &&
                        info.Name.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase))
                        saved.StoryAnimationStarted = true;
                }
                saved.GameBoxXRotation = null;
#endif
                saved.NativeType17Record = null;
                saved.ScriptActivated = null;
            }
        }

#if PAL3A
        // A pre-query/pre-water v2 fixture has no published-record projection.
        // This is a test-only format conversion, never a runtime migration.
        private protected static void ProjectPreArchiveAndWaterLegacyFixture(GameSaveSnapshot snapshot)
        {
            Assert.That(snapshot.NativeType17Semantics, Is.Null,
                "Convert the type17 marker explicitly before constructing an old-v2 fixture.");
            Assert.That(snapshot.World.All(row => row.State.NativeWaterRecord == null), Is.True,
                "These four legacy scenarios have no water; do not silently erase an interacted water record.");
            foreach (var row in snapshot.World.ToArray())
            {
                if (row.State.NativeChestRecord is not { } child)
                    continue; // Existing sparse legacy ChestState, including completed1/2, is untouched.
                var scn = Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(
                    FileConstants.GetScnFileVirtualPath(row.City, row.Scene));
                var authored = scn.ObjectInfos.Single(info => info.Id == row.Id);
                Assert.That(authored.Type is SceneObjectType.RareChest or SceneObjectType.Chest, Is.True);
                var freshInfo = NativeChestObjectRecord.CopyInfo(authored);
                // Native fresh OnCreateMap sets cango0; the +3 early return does not.
                if (freshInfo.Name != "+3")
                    freshInfo.IsNonBlocking = 0;
                var freshChild = new NativeChestObjectRecord { Info = freshInfo };
                var freshState = new SceneObjectStateOverride
                {
                    NativeChestRecord = freshChild,
                    ChestState = 0,
                    ScriptMovementRecordEligible = true,
                    IsActivated = freshInfo.InitActive != 0,
                    GameBoxPosition = freshInfo.GameBoxPosition,
                    GameBoxXRotation = freshInfo.GameBoxXRotation,
                    GameBoxYRotation = freshInfo.GameBoxYRotation,
                    GameBoxZRotation = freshInfo.GameBoxZRotation,
                    ScriptActivated = freshInfo.ScriptActivated,
                    ScriptMoved = freshInfo.ScriptMoved,
                    LayerIndex = freshInfo.LayerIndex,
                    SwitchState = freshInfo.SwitchState,
                    TimesCount = freshInfo.Times,
                };
                string identity = row.City + "/" + row.Scene + "/" + row.Id;
                Assert.That(JToken.DeepEquals(JToken.FromObject(child), JToken.FromObject(freshChild)), Is.True,
                    identity + ": only a complete SCN-derived fresh Info with zero Sub/extra may be omitted.");
                Assert.That(JToken.DeepEquals(JToken.FromObject(row.State), JToken.FromObject(freshState)), Is.True,
                    identity + ": do not erase an unrelated override or an interacted/non-pristine chest.");
                // Old sparse saves had no override for these untouched chests.
                // Retaining a fabricated legacy ChestState0 row would instead
                // force an unknown old Sub and could block a later publication.
                Assert.That(snapshot.World.Remove(row), Is.True);
            }
            snapshot.NativeArchiveQueries = null;
            snapshot.NativeWater53Count = null;
            // Historical missing header permits compatibility inference.
            snapshot.Compatibility = null;
            Assert.That(snapshot.World.All(row => row.State.NativeChestRecord == null &&
                row.State.NativeWaterRecord == null), Is.True);
            Assert.That(snapshot.NativeArchiveQueries, Is.Null);
            Assert.That(snapshot.NativeWater53Count, Is.Null);
            Assert.That(snapshot.Compatibility, Is.Null);
        }
#endif
    }
}
