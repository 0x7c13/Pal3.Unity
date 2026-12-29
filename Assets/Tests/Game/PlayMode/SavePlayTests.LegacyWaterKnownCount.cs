// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class SavePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator LegacyCheckpointActualHistoricalPhoneV2LoadsAndResavesWithoutChangingItsSource()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var compatibility = new LegacyCompatibilityScope();
            using var policy = new LegacyWaterPolicyScope();
            using var progress = new NativeWaterProcessProgressScope();
            using var world = new NativeChestAllocationWorldScope();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            saves.IsAutoSaveEnabled = false;
            var slots = (SaveSlotStore)Field(saves, "_slots");
            bool Validate(GameSaveSnapshot value) => (bool)Call(saves, "ValidateSnapshot", value);
            string source = System.Environment.GetEnvironmentVariable("PAL3A_LEGACY_V2_SAMPLE");
            Assert.That(source, Is.Not.Null.And.Not.Empty, "Use the recorded real historical device save; no generated substitute.");
            byte[] originalBytes = System.IO.File.ReadAllBytes(source);
            using var hash = System.Security.Cryptography.SHA256.Create();
            string digest = System.BitConverter.ToString(hash.ComputeHash(originalBytes)).Replace("-", string.Empty).ToLowerInvariant();
            Assert.That(digest, Is.EqualTo("51da7d416260bb8b1efe63d0320237c6ce42f54a9dc1ca9367e6b31030883fad"));
            System.IO.File.WriteAllBytes(slots.GetSlotPath(99), originalBytes);
            GameSaveSnapshot historical = slots.Read(99, Validate).Snapshot;
            Assert.That(historical, Is.Not.Null, "The actual old phone bytes must pass the production decoder and validator.");
            Assert.That(historical.Version, Is.EqualTo(2));
            Assert.That(historical.City, Is.EqualTo("q02"));
            Assert.That(historical.Scene, Is.EqualTo("hn01"));
            Assert.That(historical.Compatibility, Is.Null);
            Assert.That(historical.NativeWater53Count, Is.Null);
            Assert.That(historical.NativeArchiveQueries, Is.Null);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                () => Get<UI.MainMenu>().HideMenu(), out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring && Get<SceneManager>().GetCurrentScene() != null,
                "actual historical phone checkpoint completes its public restore");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q02", "hn01"), Is.True);
            var state = Get<SceneStateManager>();
            LegacySaveCompatibility expected = LegacySaveCompatibility.SceneQueryCheckpoint |
                LegacySaveCompatibility.WaterCheckpoint | LegacySaveCompatibility.GhostAuthoredInitial;
            Assert.That(state.Compatibility, Is.EqualTo(expected));
            Assert.That(state.NativeWater53.Value, Is.Null);
            Assert.That(Get<GameSystems.Inventory.InventoryManager>().GetTotalMoney(), Is.EqualTo(historical.Money));
            var loaded = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(loaded.Items, Is.EquivalentTo(historical.Items));
            Assert.That(loaded.Formation, Is.EquivalentTo(historical.Formation));
            Assert.That(loaded.Progress.Keys, Is.EquivalentTo(historical.Progress.Keys));

            // The historical destination was restored above. A separately
            // declared controlled town transition tests ordinary save admission;
            // it does not claim a natural route from that old chapter to q09.
            SceneStorageLoad("q09", "b");
            Assert.That(saves.CanSave(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            GameSaveSnapshot saved = slots.Read(99, Validate).Snapshot;
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved.Compatibility, Is.EqualTo(expected));
            Assert.That(saved.NativeWater53Count, Is.Null);
            Assert.That(saved.NativeArchiveQueries.MissingScenesKnownAbsent, Is.False);
            Assert.That(saved.Items, Is.EquivalentTo(loaded.Items));
            Assert.That(saved.Money, Is.EqualTo(loaded.Money));
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => Get<UI.MainMenu>().IsOpen, "real title before reading the upgraded old checkpoint");
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                () => Get<UI.MainMenu>().HideMenu(), out changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring && Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().Is("q09", "b") == true,
                "actual resaved legacy policy survives title and public reload");
            Assert.That(state.Compatibility, Is.EqualTo(expected));
            Assert.That(state.NativeWater53.Value, Is.Null);
            Assert.That(state.NativeArchiveQueries.Capture().MissingScenesKnownAbsent, Is.False);
            var after = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(after.Money, Is.EqualTo(saved.Money));
            Assert.That(after.Items, Is.EquivalentTo(saved.Items));
            Assert.That(after.Formation, Is.EquivalentTo(saved.Formation));
            Assert.That(System.IO.File.ReadAllBytes(source), Is.EqualTo(originalBytes), "The real historical input is read-only.");
            Debug.Log("Actual historical PAL3A phone v2 checksum preserved: q02/hn01 public load, controlled legal q09 save, title/public reload; original missing native count remains unknown.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator LegacyWaterCheckpointKnownCounterAndInfoOnlyHistoryKeepTheActualNativeMotion()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new NativeChestAllocationWorldScope();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            bool Validate(GameSaveSnapshot value) => (bool)Call(saves, "ValidateSnapshot", value);
            ScnFile actual = Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(
                FileConstants.GetScnFileVirtualPath("m17", "2"));
            ScnObjectInfo authored = actual.ObjectInfos.Single(info => info.Id == 3);
            Assert.That((int)authored.Type, Is.EqualTo(53));
            Assert.That(authored.GetParameterValue(0), Is.EqualTo(-4f));
            Assert.That(authored.GetParameterValue(1), Is.EqualTo(20f));
            var candidate = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            candidate.Compatibility = null; // Controlled older capability projection, not a claimed user save.
            candidate.NativeWater53Count = 2;
            candidate.NativeArchiveQueries = new NativeArchiveQuerySnapshot { MissingScenesKnownAbsent = true };
            candidate.NativeArchiveQueries.Scenes.Add(new NativeArchiveQueryScene
            {
                City = "m17",
                Room = "2",
                Records = new()
                {
                    new NativeArchiveQueryRecord
                    {
                        Id = 3, Type = 53, Switch = authored.SwitchState,
                        ObjectInfo = NativeObjectInfo.Copy(authored),
                    },
                },
            });
            candidate.World.RemoveAll(item => item.City == "m17" && item.Scene == "2" && item.Id == 3);
            candidate.World.Add(new SavedSceneObject
            {
                City = "m17",
                Scene = "2",
                Id = 3,
                State = new SceneObjectStateOverride { IsActivated = true, SwitchState = authored.SwitchState },
            });
            Assert.That(Validate(candidate), Is.True);
            Assert.That(slots.Write(99, candidate, Validate), Is.True, "Only the controlled input setup writes a payload directly.");
            bool admitted = false;
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                () => admitted = true, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "actual public load installs the selected older capabilities");
            Assert.That(admitted, Is.True);
            var states = Get<SceneStateManager>();
            Assert.That(states.Compatibility, Is.EqualTo(LegacySaveCompatibility.SceneQueryCheckpoint));
            Assert.That(states.NativeWater53.Value, Is.EqualTo(2));
            Assert.That(states.NativeArchiveQueries.Lookup("m17", "2", 3).Record.RuntimeRecord, Is.Null);

            // Controlled resource-room transition isolates the ordinary OnLoad
            // branch. SceneStorageLoad admits the actual scene then excludes
            // unrelated entry scripts; this is not a natural maze route claim.
            GameScene scene = SceneStorageLoad("m17", "2");
            LegacyWaterSuppressUnrelatedCombat(scene);
            var water = (WaterSurfaceObject)scene.GetSceneObject(3);
            Assert.That(water.UsesNativeWater, Is.True);
            Assert.That(water.UsesLegacyWaterCheckpoint, Is.False);
            Assert.That(water.IsActivated, Is.True);
            Assert.That(water.ObjectInfo.GameBoxPosition.Y,
                Is.EqualTo(authored.GameBoxPosition.Y - 40f), "The real known process count projects its native height.");
            float initial = water.ObjectInfo.GameBoxPosition.Y;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
            Assert.That(water.HasNativeWaterMotion, Is.True, "Use real124 and the native callback owner, not the old coroutine.");
            Assert.That(states.NativeWater53.Value, Is.EqualTo(2));
            yield return Wait(() => water.ObjectInfo.GameBoxPosition.Y < initial,
                "actual object callback writes native Info.Y instead of only moving the old transform");
            yield return Wait(() => !water.HasNativeWaterMotion, "the actual native callbacks complete the twenty-GB-unit motion");
            Assert.That(states.NativeWater53.Value, Is.EqualTo(3));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(initial - 20f));
            Assert.That(water.GetGameEntity().IsNullOrDisposed(), Is.False);
            Assert.That(water.GetGameEntity().Transform.Position.y,
                Is.EqualTo(water.ObjectInfo.GameBoxPosition.Y / 20f).Within(.00001f));
            Assert.That(scene.CaptureNativeArchiveQueryScene().Records.Single(item => item.Id == 3).RuntimeRecord, Is.Not.Null);
            Debug.Log("Legacy known-counter/query-only checkpoint: public load -> ordinary M17 create -> real124/callbacks; " +
                "native counter2->3 and Info.Y minus20GB, no old four-Unity-unit animation.");
            AssertQaAudioMuted();
        }
    }
}
#endif
