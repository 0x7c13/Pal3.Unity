// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader;
    using Core.DataReader.Scn;
    using Data;
    using Dev;
    using GamePlay;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
#if PAL3A
    using GameSystems.Dialogue;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using Scene.SceneObjects;
    using Settings;
    using TMPro;
    using UnityEngine.UI;
#endif

    public sealed partial class NativeMenuPlayTests
    {
        // Shared across partials. Construct AFTER Boot and before scene/reset
        // scopes, so its final restoration runs after those owners are closed.
        private sealed class LegacyCompatibilityScope : IDisposable
        {
            private readonly SceneStateManager _states = Get<SceneStateManager>();
            private readonly LegacySaveCompatibility _compatibility;
            private readonly NativeArchiveQuerySnapshot _archive;
#if PAL3A
            private readonly int? _counter;
#endif

            internal LegacyCompatibilityScope()
            {
                _compatibility = _states.Compatibility;
                _archive = _states.NativeArchiveQueries.Capture();
#if PAL3A
                _counter = _states.NativeWater53.CaptureMemento();
#endif
            }

            public void Dispose()
            {
                _states.NativeArchiveQueries.Restore(_archive);
                _states.RestoreCompatibility(_compatibility);
#if PAL3A
                _states.NativeWater53.RestoreMemento(_counter);
#endif
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LegacyArchiveMissingExtensionsLoadThroughSlotAndParsed126SurvivesTownSaveTitleReload()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var logs = new LegacyCheckpointLogs();
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new LegacyCheckpointWorldScope();
            using var files = new SceneStorageSlotScope();
            SceneStorageLoad("q01", LegacyCheckpointTownRoom);
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            var resources = Get<GameResourceProvider>();
            string path = FileConstants.GetScnFileVirtualPath("q01", LegacyCheckpointOtherRoom);
            Assert.That(resources.FileExists(path), Is.True);
            ScnFile authored = resources.GetGameResourceFile<ScnFile>(path);
            Assert.That(authored.ObjectInfos, Is.Not.Empty);
            ScnObjectInfo authoredTarget = authored.ObjectInfos.GroupBy(info => info.Id).Select(group => group.First())
                .First(info => (int)info.Type != 17); // a switch-only checkpoint must not strip a required native17 child
            byte id = authoredTarget.Id;
            int absentId = Enumerable.Range(0, 256).First(value => authored.ObjectInfos.All(info => info.Id != value));
            GameSaveSnapshot legacy = LegacyCheckpointMissingHeader((GameSaveSnapshot)Call(saves, "CaptureSnapshot"));
            legacy.World.RemoveAll(item => item.City.Equals("q01", StringComparison.OrdinalIgnoreCase) &&
                item.Scene.Equals(LegacyCheckpointOtherRoom, StringComparison.OrdinalIgnoreCase) && item.Id == id);
            legacy.World.Add(new SavedSceneObject
            {
                City = "q01",
                Scene = LegacyCheckpointOtherRoom,
                Id = id,
                State = new SceneObjectStateOverride { SwitchState = 91 },
            });
            Assert.That(LegacyCheckpointValidate(legacy), Is.True);
            Assert.That(store.Write(99, legacy, LegacyCheckpointValidate), Is.True);
            GameSaveSnapshot diskLegacy = store.Read(99, LegacyCheckpointValidate).Snapshot;
            Assert.That(diskLegacy.Compatibility, Is.Null);
            Assert.That(diskLegacy.NativeArchiveQueries, Is.Null);
            yield return LegacyCheckpointPublicLoad99();
            var states = Get<SceneStateManager>();
            Assert.That((states.Compatibility & LegacySaveCompatibility.SceneQueryCheckpoint) != 0, Is.True);
            Assert.That(states.NativeArchiveQueries.Lookup("q01", LegacyCheckpointOtherRoom, id).Status,
                Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            const ushort variable = 0x8fb1;
            var variables = Get<IUserVariableStore<ushort, int>>();
            ParseLegacyQuery(126, LegacyCheckpointOtherRoom, id, variable);
            Assert.That(variables.Get(variable), Is.EqualTo(91));
            var old = states.GetSceneObjectStateOverrides()[("q01", LegacyCheckpointOtherRoom.ToLowerInvariant(), id)];
            old.SwitchState = 0;
            ParseLegacyQuery(126, LegacyCheckpointOtherRoom, id, variable);
            Assert.That(variables.Get(variable), Is.Zero, "An explicitly saved zero is not a missing override.");
            old.SwitchState = null;
            ParseLegacyQuery(126, LegacyCheckpointOtherRoom, id, variable);
            Assert.That(variables.Get(variable), Is.EqualTo(authoredTarget.SwitchState),
                "Use the actual first SCN row after removing only the old switch value.");
            ParseLegacyQuery(126, LegacyCheckpointOtherRoom, absentId, variable);
            Assert.That(variables.Get(variable), Is.Zero);
            old.SwitchState = 91;
            states.NativeArchiveQueries.Publish("q01", LegacyCheckpointOtherRoom, new[]
            {
                new NativeArchiveQueryRecord { Id = id, Type = 0, Switch = 17 },
            });
            ParseLegacyQuery(126, LegacyCheckpointOtherRoom, id, variable);
            Assert.That(variables.Get(variable), Is.EqualTo(17), "Known native facts beat contradictory legacy World.");
            states.NativeArchiveQueries.Publish("q01", LegacyCheckpointOtherRoom, Array.Empty<NativeArchiveQueryRecord>());
            ParseLegacyQuery(126, LegacyCheckpointOtherRoom, id, variable);
            Assert.That(variables.Get(variable), Is.Zero, "Known absence does not consult the old World value91.");
            LegacySaveCompatibility selected = states.Compatibility;
            Assert.That(saves.CanSave(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            GameSaveSnapshot rewritten = store.Read(99, LegacyCheckpointValidate).Snapshot;
            Assert.That(rewritten.Compatibility, Is.EqualTo(selected));
            Assert.That(rewritten.NativeArchiveQueries.MissingScenesKnownAbsent, Is.False);
            Assert.That(states.NativeArchiveQueries.Lookup("q01", "unvisited_legacy_room", 0).Status,
                Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => Get<MainMenu>().IsOpen && Get<MainMenu>().IsInInitView, "actual legacy title before slot reload");
            yield return LegacyCheckpointPublicLoad99();
            Assert.That(states.Compatibility, Is.EqualTo(selected));
            Assert.That(states.NativeArchiveQueries.Capture().MissingScenesKnownAbsent, Is.False);
            Assert.That(states.NativeArchiveQueries.Lookup("q01", "unvisited_legacy_room", 0).Status,
                Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q01", LegacyCheckpointTownRoom), Is.True);
            ParseLegacyQuery(126, LegacyCheckpointOtherRoom, id, variable);
            Assert.That(variables.Get(variable), Is.Zero);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LegacyArchiveValidatedPreloadFailureRestoresPolicyAndHistoryBeforeApprovedBackupIsRead()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var logs = new LegacyCheckpointLogs(allowPreloadFault: true);
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new LegacyCheckpointWorldScope();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            var states = Get<SceneStateManager>();
            using var probe = new LegacyCheckpointPreloadFault();
            foreach (bool previousLegacy in new[] { false, true })
            {
                SceneStorageLoad("q01", LegacyCheckpointTownRoom);
                states.RestoreCompatibility(previousLegacy ? LegacyCheckpointPolicy : LegacySaveCompatibility.None);
                if (previousLegacy)
                    states.NativeArchiveQueries.Restore(null);
                else
                    states.NativeArchiveQueries.Reset();
#if PAL3A
                states.NativeWater53.Restore(previousLegacy ? null : -17);
#endif
                states.NativeArchiveQueries.Publish("q01", "checkpoint_history", new[]
                {
                    new NativeArchiveQueryRecord { Id = 7, Type = 0, Switch = previousLegacy ? (byte)73 : (byte)17 },
                });
                string beforeHistory = JsonConvert.SerializeObject(states.NativeArchiveQueries.Capture());
                LegacySaveCompatibility beforePolicy = states.Compatibility;
#if PAL3A
                int? beforeCounter = states.NativeWater53.Value;
#endif
                GameSaveSnapshot backup = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That(LegacyCheckpointValidate(backup), Is.True);
                GameSaveSnapshot candidate = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(backup));
                if (!previousLegacy)
                {
                    LegacyCheckpointMissingHeader(candidate);
                }
                else
                {
                    candidate.Compatibility = LegacySaveCompatibility.None;
                    candidate.NativeArchiveQueries = new NativeArchiveQuerySnapshot { MissingScenesKnownAbsent = true };
#if PAL3A
                    candidate.NativeWater53Count = 29;
#endif
                }
                Assert.That(LegacyCheckpointValidate(candidate), Is.True, "Both real q01 resources validate BEFORE the controlled fault.");
                LegacyCheckpointClear99(store);
                // Native-before leg has no file backup and must restore the
                // actual in-memory previous checkpoint. Legacy-before leg has
                // a real validated file backup. Both use the approved reader.
                if (previousLegacy)
                    Assert.That(store.Write(99, backup, LegacyCheckpointValidate), Is.True);
                Assert.That(store.Write(99, candidate, LegacyCheckpointValidate), Is.True);
                var approved = store.ReadForLoad(99, LegacyCheckpointValidate, saves.GetSlotCardData(99).Revision);
                Assert.That(approved.Snapshot, Is.Not.Null);
                Assert.That(approved.RecoveredBackup || approved.SlotChanged, Is.False);
                Assert.That(approved.ReadBackup, Is.Not.Null);
                int faultCalls = 0, backupCalls = 0, validatedCalls = 0, successCalls = 0;
                probe.Fault = () =>
                {
                    faultCalls++;
                    Assert.That(states.Compatibility, Is.Not.EqualTo(beforePolicy));
#if PAL3A
                    Assert.That(states.NativeWater53.Value, Is.EqualTo(previousLegacy ? (int?)29 : null));
#endif
                };
                probe.Armed = true;
                GameSaveSnapshot ReadTheActualApprovedBackup()
                {
                    backupCalls++;
                    Assert.That(states.Compatibility, Is.EqualTo(beforePolicy), "Observe memento BEFORE a backup header can mask it.");
                    Assert.That(JsonConvert.SerializeObject(states.NativeArchiveQueries.Capture()), Is.EqualTo(beforeHistory));
#if PAL3A
                    Assert.That(states.NativeWater53.Value, Is.EqualTo(beforeCounter));
#endif
                    GameSaveSnapshot actual = approved.ReadBackup();
                    Assert.That(actual != null, Is.EqualTo(previousLegacy));
                    if (actual != null)
                        Assert.That(actual.Compatibility, Is.EqualTo(backup.Compatibility));
                    return actual; // null is the real missing backup, never a synthesized header
                }
                // Controlled integration at the actual recovery owner, after
                // production Store/ReadForLoad validation. This is not claimed
                // as the public TryLoadSlot wrapper (covered by the other case).
                Call(saves, "RestoreWithRecovery", approved.Snapshot, (Action)(() => validatedCalls++),
                    (Action)(() => successCalls++), (Func<GameSaveSnapshot>)ReadTheActualApprovedBackup, false);
                yield return Wait(() => !saves.IsRestoring, "actual one-shot preloading fault and approved backup recovery");
                Assert.That(faultCalls, Is.EqualTo(1));
                Assert.That(probe.Armed, Is.False);
                Assert.That(validatedCalls, Is.EqualTo(1));
                Assert.That(successCalls, Is.Zero);
                Assert.That(backupCalls, Is.EqualTo(1));
                Assert.That(states.Compatibility, Is.EqualTo(beforePolicy));
                Assert.That(JsonConvert.SerializeObject(states.NativeArchiveQueries.Capture()), Is.EqualTo(beforeHistory));
#if PAL3A
                Assert.That(states.NativeWater53.Value, Is.EqualTo(beforeCounter));
#endif
                Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is(backup.City, backup.Scene), Is.True);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                yield return null;
                Assert.That(states.Compatibility, Is.EqualTo(beforePolicy));
            }
            Assert.That(logs.ExpectedFaults, Is.EqualTo(2));
            AssertQaAudioMuted();
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator LegacyArchiveParsed163UsesPublishedChestCheckpointAndNativeZeroAcrossRealDepartureAndTownSave()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var logs = new LegacyCheckpointLogs();
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new LegacyCheckpointWorldScope();
            using var files = new SceneStorageSlotScope();
            var states = Get<SceneStateManager>();
            states.RestoreCompatibility(LegacyCheckpointPolicy);
            states.NativeWater53.Restore(null);
            states.NativeArchiveQueries.Restore(null);
            GameScene maze = SceneStorageLoad("m04", "1");
            var original = maze.GetSceneObject(63) as RareChestObject;
            var native = maze.GetSceneObject(68) as ChestObject;
            Assert.That(original, Is.Not.Null);
            Assert.That(native, Is.Not.Null);
            Assert.That((int)original.ObjectInfo.Type, Is.EqualTo(26));
            Assert.That((int)native.ObjectInfo.Type, Is.EqualTo(41));
            states.GetSceneObjectStateOverrides()[("m04", "1", 63)] = new SceneObjectStateOverride { ChestState = 3 };
            maze.RestoreObjectState(63, restoreCheckpointObjects: true); // real existing owner rebuild, not reflected Sub assignment
            var legacy = maze.GetSceneObject(63);
            Assert.That(legacy.UsesLegacyChestCheckpoint, Is.True);
            Assert.That(legacy.LegacyChestCheckpointState, Is.EqualTo((byte)3));
            const ushort variable = 0x8fb2;
            var variables = Get<IUserVariableStore<ushort, int>>();
            ParseLegacyQuery(163, "1", 63, variable);
            Assert.That(variables.Get(variable), Is.EqualTo(3));
            Assert.That(native.UsesNativeChest, Is.True);
            Assert.That(native.NativeChestRecord.SubState, Is.Zero);
            // Real departure publishes the entire m04 room, including both
            // native and explicitly legacy allocations. No maze save bypass.
            SceneStorageLoad("q01", LegacyCheckpointTownRoom);
            NativeArchiveQueryRecord published = states.NativeArchiveQueries.Lookup("m04", "1", 63).Record;
            Assert.That(published.LegacyChestCheckpoint, Is.True);
            Assert.That(published.LegacyChestState, Is.EqualTo((byte)3));
            Assert.That(published.SubState, Is.Null);
            Assert.That(published.ObjectInfo.HasValue, Is.True);
            Assert.Throws<NotSupportedException>(() => NativeArchiveQueryValues.TryReadChest(states.NativeArchiveQueries,
                "m04", "1", 63, out _));
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            GameSaveSnapshot saved = ObjectMovementRead99();
            var read = new NativeArchiveQueryLedger();
            read.Restore(saved.NativeArchiveQueries);
            Assert.That(read.Lookup("m04", "1", 63).Record.LegacyChestState, Is.EqualTo((byte)3));
            Assert.That(read.Lookup("m04", "1", 68).Record.SubState, Is.EqualTo((byte)0));
            states.GetSceneObjectStateOverrides()[("m04", "1", 63)].ChestState = 0;
            maze = SceneStorageLoad("m04", "1");
            Assert.That(maze.GetSceneObject(63).LegacyChestCheckpointState, Is.EqualTo((byte)0));
            ParseLegacyQuery(163, "1", 63, variable);
            Assert.That(variables.Get(variable), Is.EqualTo(3), "The published checkpoint wins over the later live/World zero.");
            variables.Set(variable, 717);
            ParseLegacyQuery(163, "1", 68, variable);
            Assert.That(variables.Get(variable), Is.Zero, "A native Sub0 still writes the result.");
            int missing = Enumerable.Range(0, 256).First(id => maze.GetSceneObjects().All(owner => owner.ObjectInfo.Id != id));
            foreach (var query in new[] { ("1", missing), ("", 63) })
            {
                variables.Set(variable, 717);
                ParseLegacyQuery(163, query.Item1, query.Item2, variable);
                Assert.That(variables.Get(variable), Is.EqualTo(717));
            }
            SceneStorageLoad("q01", LegacyCheckpointTownRoom);
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => Get<MainMenu>().IsOpen && Get<MainMenu>().IsInInitView, "legacy chest returns to real title");
            yield return LegacyCheckpointPublicLoad99();
            Assert.That(states.NativeArchiveQueries.Lookup("m04", "1", 63).Record.LegacyChestState, Is.EqualTo((byte)3));
            Assert.That((states.Compatibility & LegacySaveCompatibility.SceneQueryCheckpoint) != 0, Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LegacyArchiveActual3012EntersUnknownGhostThenPublishedLayoutWinsAndTownReloadKeepsEconomy()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var logs = new LegacyCheckpointLogs();
            using var compatibility = new LegacyCompatibilityScope();
            using var title = new TitleGhostScope();
            using var world = new LegacyCheckpointWorldScope();
            using var files = new SceneStorageSlotScope();
            SceneStorageLoad("q09", "b");
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            GameSaveSnapshot legacy = LegacyCheckpointMissingHeader((GameSaveSnapshot)Call(saves, "CaptureSnapshot"));
            legacy.GhostHunt = new GhostHuntProgress { LastWonLevel = 1, PrizeClaimed = true }; // controlled old progress, not a claimed natural prize
            Get<GameSettings>().Progress.RecordGhostWin(1); // existing global LEVEL owner, independent of slot-local history
            Assert.That(LegacyCheckpointValidate(legacy), Is.True);
            Assert.That(store.Write(99, legacy, LegacyCheckpointValidate), Is.True);
            yield return LegacyCheckpointPublicLoad99();
            var states = Get<SceneStateManager>();
            Assert.That((states.Compatibility & LegacySaveCompatibility.GhostAuthoredInitial) != 0, Is.True);
            Assert.That(states.NativeArchiveQueries.Lookup("y01", "1", 140).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            var resources = Get<GameResourceProvider>();
            ScnFile authored = resources.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath("y01", "1"));
            ScnObjectInfo[] expected = authored.ObjectInfos.Where(info => (int)info.Type is 57 or 58).ToArray();
            Assert.That(expected.Length, Is.EqualTo(8));
            GhostHuntRound round = null;
            yield return LegacyCheckpointEnterActual3012(value => round = value);
            var actualFixed = GhostMechanicsList(round, "_fixed");
            Assert.That(actualFixed.Count, Is.EqualTo(expected.Length));
            for (int index = 0; index < expected.Length; index++)
            {
                var info = (ScnObjectInfo)Field(actualFixed[index], "Info");
                Assert.That(info.Id, Is.EqualTo(expected[index].Id));
                Assert.That(info.Type, Is.EqualTo(expected[index].Type));
                Assert.That(info.SwitchState, Is.EqualTo(expected[index].SwitchState));
                Assert.That(info.GameBoxYRotation, Is.EqualTo(expected[index].GameBoxYRotation));
            }
            var inventory = Get<InventoryManager>();
            int money = inventory.GetTotalMoney(), quantity = inventory.GetQuantity(6702);
            ((Button)Field(round, "_mode")).onClick.Invoke();
            GhostScreen(round).Root.GetComponentsInChildren<Button>(true).Single(button =>
                button.GetComponentInChildren<TextMeshProUGUI>()?.text.StartsWith("下种", StringComparison.Ordinal) == true).onClick.Invoke();
            Assert.That((int)Field(round, "_prop"), Is.EqualTo(1));
            ((Button)Field(round, "_buy")).onClick.Invoke();
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money - 200));
            Assert.That(inventory.GetQuantity(6702), Is.EqualTo(quantity + 1));
            yield return LegacyCheckpointCloseEditing(round);
            NativeArchiveQueryResult fixedRow = states.NativeArchiveQueries.Lookup("y01", "1", expected[0].Id);
            Assert.That(fixedRow.Status, Is.EqualTo(NativeArchiveQueryStatus.Found));
            Assert.That(fixedRow.Record.CompleteInfo.HasValue, Is.True);
            Assert.That(states.NativeArchiveQueries.Capture().MissingScenesKnownAbsent, Is.False);
            // One explicitly controlled published value distinguishes complete
            // native replay from incorrectly reusing the old authored fallback.
            NativeArchiveQuerySnapshot changed = states.NativeArchiveQueries.Capture();
            NativeArchiveQueryRecord row = changed.Scenes.First(item => NativeArchiveQueryNames.Matches(item.City, "y01") &&
                NativeArchiveQueryNames.Matches(item.Room, "1")).Records.First(item => item.Id == expected[0].Id);
            ScnObjectInfo altered = NativeObjectInfo.Copy(row.CompleteInfo.Value);
            altered.SwitchState = expected[0].SwitchState == 79 ? (byte)80 : (byte)79;
            altered.GameBoxYRotation += 45f;
            row.Switch = altered.SwitchState;
            row.ObjectInfo = altered;
            row.RuntimeRecord = null;
            Assert.That(changed.IsValid(), Is.True);
            states.NativeArchiveQueries.Restore(changed);
            yield return LegacyCheckpointEnterActual3012(value => round = value);
            var replayed = (ScnObjectInfo)Field(GhostMechanicsList(round, "_fixed").Cast<object>()
                .Single(item => ((ScnObjectInfo)Field(item, "Info")).Id == altered.Id), "Info");
            Assert.That(replayed.SwitchState, Is.EqualTo(altered.SwitchState));
            Assert.That(replayed.GameBoxYRotation, Is.EqualTo(altered.GameBoxYRotation));
            yield return LegacyCheckpointCloseEditing(round);
            Assert.That(Get<GhostHuntingMiniGame>().Capture().LastWonLevel, Is.EqualTo(1));
            Assert.That(Get<GhostHuntingMiniGame>().Capture().PrizeClaimed, Is.True);
            int level = Get<GameSettings>().Progress.GhostStartingLevel;
            Assert.That(level, Is.EqualTo(2));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money - 200));
            Assert.That(inventory.GetQuantity(6702), Is.EqualTo(quantity + 1));
            LegacySaveCompatibility policy = states.Compatibility;
            Assert.That(saves.CanSave(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            GameSaveSnapshot rewritten = store.Read(99, LegacyCheckpointValidate).Snapshot;
            Assert.That(rewritten.Compatibility, Is.EqualTo(policy));
            Assert.That(rewritten.GhostHunt.LastWonLevel, Is.EqualTo(1));
            Assert.That(rewritten.GhostHunt.PrizeClaimed, Is.True);
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => Get<MainMenu>().IsOpen && Get<MainMenu>().IsInInitView, "real CG continuation title");
            yield return LegacyCheckpointPublicLoad99();
            Assert.That(states.Compatibility, Is.EqualTo(policy));
            Assert.That(Get<GhostHuntingMiniGame>().Capture().LastWonLevel, Is.EqualTo(1));
            Assert.That(Get<GhostHuntingMiniGame>().Capture().PrizeClaimed, Is.True);
            Assert.That(Get<GameSettings>().Progress.GhostStartingLevel, Is.EqualTo(level));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money - 200));
            Assert.That(inventory.GetQuantity(6702), Is.EqualTo(quantity + 1));
            Assert.That(states.NativeArchiveQueries.Lookup("y01", "1", altered.Id).Record.Switch, Is.EqualTo(altered.SwitchState));
            AssertQaAudioMuted();
        }
#endif

#if PAL3
        private const string LegacyCheckpointTownRoom = "b";
        private const string LegacyCheckpointOtherRoom = "1n01a";
        private const LegacySaveCompatibility LegacyCheckpointPolicy = LegacySaveCompatibility.SceneQueryCheckpoint;
#elif PAL3A
        private const string LegacyCheckpointTownRoom = "n04";
        private const string LegacyCheckpointOtherRoom = "n01";
        private const LegacySaveCompatibility LegacyCheckpointPolicy = LegacySaveCompatibility.SceneQueryCheckpoint |
            LegacySaveCompatibility.WaterCheckpoint | LegacySaveCompatibility.GhostAuthoredInitial;
#endif

        private static bool LegacyCheckpointValidate(GameSaveSnapshot value) => (bool)Call(Get<SaveManager>(), "ValidateSnapshot", value);

        private static GameSaveSnapshot LegacyCheckpointMissingHeader(GameSaveSnapshot snapshot)
        {
            // Deliberately absent extension fields, not an invented native ARC.
            // Preserve every unrelated complete bundle, including chest/17.
            snapshot.NativeArchiveQueries = null;
            snapshot.Compatibility = null;
#if PAL3A
            Assert.That(snapshot.World.All(item => item.State.NativeWaterRecord == null), Is.True,
                "The controlled old header must not discard a real typed water record.");
            snapshot.NativeWater53Count = null;
#endif
            return snapshot;
        }

        private static IEnumerator LegacyCheckpointPublicLoad99()
        {
            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            Assert.That(saves.GetSlotCardData(99).Readable, Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, menu.HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "actual legacy checkpoint public slot99 load");
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Not.Null);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        private static void ParseLegacyQuery(ushort opcode, string room, int id, ushort variable)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
            {
                writer.Write(opcode);
                writer.Write((ushort)4);
                writer.Write(variable);
                writer.Write(id);
                byte[] text = Encoding.ASCII.GetBytes(room);
                writer.Write((ushort)text.Length);
                writer.Write(text);
            }
            using var reader = new SafeBinaryReader(stream.ToArray());
            var command = Get<ISceCommandParser>().ParseNextCommand(reader, 936, out ushort decoded);
            Assert.That(decoded, Is.EqualTo(opcode));
            Pal3.Instance.Execute(command);
        }

        private static void LegacyCheckpointClear99(SaveSlotStore store)
        {
            Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
            string primary = store.GetSlotPath(99);
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(primary)))
                if (Path.GetFileName(file).StartsWith(Path.GetFileName(primary), StringComparison.Ordinal))
                    File.Delete(file);
        }

        private sealed class LegacyCheckpointPreloadFault : IDisposable, ICommandExecutor<ScenePreLoadingNotification>
        {
            internal bool Armed;
            internal Action Fault;

            internal LegacyCheckpointPreloadFault() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(ScenePreLoadingNotification notice)
            {
                if (!Armed || !notice.NewSceneInfo.Is("q01", LegacyCheckpointTownRoom))
                    return;
                Armed = false;
                Fault?.Invoke();
                throw new IOException("Controlled legacy checkpoint preloading failure");
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class LegacyCheckpointLogs : IDisposable
        {
            private readonly bool _allowPreloadFault;
            private readonly List<string> _unexpected = new();
            internal int ExpectedFaults;

            internal LegacyCheckpointLogs(bool allowPreloadFault = false)
            {
                _allowPreloadFault = allowPreloadFault;
                Application.logMessageReceived += Observe;
            }

            private void Observe(string message, string stack, LogType type)
            {
                if (_allowPreloadFault && type == LogType.Warning &&
                    message.StartsWith("[SaveManager.Slots] Unable to restore saved scene:", StringComparison.Ordinal) &&
                    message.Contains("System.IO.IOException: Controlled legacy checkpoint preloading failure"))
                {
                    ExpectedFaults++;
                    return;
                }
                if (type is LogType.Error or LogType.Exception || message.Contains("Exception:"))
                    _unexpected.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Observe;
                Assert.That(_unexpected, Is.Empty, "Only the exact named, caught recovery IOException is expected.");
            }
        }

        private sealed class LegacyCheckpointWorldScope : IDisposable
        {
            private readonly SceneStateManager _states = Get<SceneStateManager>();
            private readonly SavedSceneObject[] _objects;
            private readonly SavedSceneMonster[] _monsters;
            private readonly bool? _type17;
            private readonly Dictionary<ushort, int> _variables;
            private readonly int _player;
            private readonly bool _input;
#if PAL3A
            private readonly NativeThreePhaseProcessState.Memento _threePhase;
#endif

            internal LegacyCheckpointWorldScope()
            {
                _objects = _states.GetSceneObjectStateOverrides().Select(pair => new SavedSceneObject
                {
                    City = pair.Key.cityName,
                    Scene = pair.Key.sceneName,
                    Id = pair.Key.objectId,
                    State = pair.Value.Copy(),
                }).ToArray();
                _monsters = _states.CaptureMonsters().ToArray();
                _type17 = _states.NativeType17Semantics;
                _variables = Get<IUserVariableStore<ushort, int>>().ToDictionary(pair => pair.Key, pair => pair.Value);
                _player = Get<PlayerActorManager>().GetPlayerActorId();
                _input = Get<PlayerActorManager>().IsPlayerInputEnabled();
#if PAL3A
                _threePhase = _states.NativeThreePhase.CaptureMemento();
#endif
            }

            public void Dispose()
            {
                try
                {
#if PAL3A
                    Get<MiniGameHost>().Current?.Dispose();
#endif
                    Get<MainMenu>().HideMenu();
                    Get<SaveManager>().Execute(new ResetGameStateCommand());
                    Get<ScriptManager>().Execute(new ResetGameStateCommand());
#if PAL3A
                    Get<DialogueManager>().Execute(new ResetGameStateCommand());
#endif
                    Get<SceneManager>().Execute(new ResetGameStateCommand());
                }
                finally
                {
                    _states.RestoreOverrides(_objects);
                    _states.RestoreMonsters(_monsters);
                    _states.RestoreNativeType17Semantics(_type17);
#if PAL3A
                    _states.NativeThreePhase.RestoreMemento(_threePhase);
                    Get<ScriptManager>().NativeInteractions.Update();
#endif
                    ((UserVariableManager)Get<IUserVariableStore<ushort, int>>()).RestoreGlobals(_variables);
#if PAL3A
                    Get<PlayerActorManager>().Execute(ActorEnablePlayerControlCommand.ForBindingOnly(_player));
#elif PAL3
                    Get<PlayerActorManager>().Execute(new ActorEnablePlayerControlCommand(_player));
#endif
                    Get<PlayerActorManager>().Execute(new PlayerEnableInputCommand(_input ? 1 : 0));
                }
            }
        }

#if PAL3A
        private static IEnumerator LegacyCheckpointEnterActual3012(Action<GhostHuntRound> ready)
        {
            var variables = Get<IUserVariableStore<ushort, int>>();
            variables.Set(32782, 0); // controlled story setup; original3012 bytes/choice/path are retained
            GameScene scene = SceneStorageLoad("q09", "b");
            var owner = scene.GetSceneObject(51);
            Assert.That((int)owner.ObjectInfo.Type, Is.Zero);
            Assert.That(owner.ObjectInfo.ScriptId, Is.EqualTo(3012u));
            Assert.That(owner.ObjectInfo.LinkedObjectId, Is.EqualTo(ushort.MaxValue));
            Assert.That(owner.ObjectInfo.Times, Is.EqualTo(byte.MaxValue));
            Assert.That(owner.ObjectInfo.Parameters.All(value => value == 0), Is.True);
            Assert.That(owner.IsActivated, Is.True);
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(2));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(2, 195, 96));
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "settle controlled q09 source before real3012");
            variables.Set(32782, 1);
            using var mouse = new GhostAiFrameContinueMouse();
            using var probe = new GhostAiFrameProbe(3012u);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(51));
            var dialogue = Get<DialogueManager>();
            var choices = (Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas");
            yield return Wait(() => choices.enabled && choices.GetComponentsInChildren<Button>()
                .Count(button => button.gameObject.activeInHierarchy) >= 2, "actual3012 entering-Yongan choices");
            var buttons = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).ToArray();
            Assert.That(buttons.Length, Is.EqualTo(2));
            Button enterButton = buttons[0].GetComponentInChildren<Button>();
            Assert.That(enterButton, Is.Not.Null, "The selection root wraps its actual child Button.");
            var enterLabel = enterButton.GetComponentInChildren<TextMeshProUGUI>();
            Assert.That(enterLabel, Is.Not.Null, "Read the same label used by DialogueManager's choice layout.");
            string label = enterLabel.text;
            Assert.That(label, Does.Contain("永安"));
            Assert.That(label, Does.Not.Contain("不"));
            enterButton.onClick.Invoke();
            Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.Zero);
            float deadline = Time.realtimeSinceStartup + 30f;
            while (Get<MiniGameHost>().Current == null && Time.realtimeSinceStartup < deadline)
                yield return mouse.ContinueDialogue();
            Assert.That(Get<MiniGameHost>().Current, Is.Not.Null);
            MiniGameScreen screen = Get<MiniGameHost>().Current;
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            GhostHuntRound round = GhostAiFrameRound(screen);
            yield return ReadyTitleGhost(round);
            Assert.That(probe.EntryRunner, Is.Not.Null);
            Assert.That(probe.NormalFinished, Is.EqualTo(1));
            Assert.That(Get<ScriptManager>().IsRunnerActive(probe.EntryRunner), Is.False);
            Assert.That((bool)Field(round, "_editing"), Is.True);
            ready(round);
        }

        private static IEnumerator LegacyCheckpointCloseEditing(GhostHuntRound round)
        {
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That((bool)Field(round, "_confirmEditingExit"), Is.True);
            yield return ArmTitleGhostChoice(round); // real >600ms modal window, no fake wall clock
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            yield return Wait(() => !GhostAiFrameRunners(Get<ScriptManager>()).Any(runner => runner.ScriptId == 6002u) &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "actual normal close reload and q09 entry6002");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q09", "b"), Is.True);
        }
#endif
    }
}
