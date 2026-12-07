// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Data;
    using Dev;
    using Effect.PostProcessing;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Rendering.ScreenEffects;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SnowStateKnownFalseAndTrueOverrideOppositeRoomFallbackThroughPublicSlots()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var progress = new WeatherCheckpointIsolation();
            using var world = new LegacyCheckpointWorldScope();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var effects = Get<PostProcessManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            foreach (bool enabled in new[] { false, true })
            {
                string city = enabled ? "q01" : "q02", room = enabled ? "n04" : "hs";
                SceneStorageLoad(city, room); // real scene/NAV; controlled main-story and placement inherited from Boot
                AssertSnowState(!enabled, "The selected room really has the opposite existing automatic policy.");
                Pal3.Instance.Execute(new EffectShowSnowCommand(enabled ? 1 : 0));
                Assert.That(saves.CanSave(), Is.True, "Use normal town permission, never force a save-point flag.");
                Assert.That(saves.SaveGameStateToSlot(99), Is.True);
                GameSaveSnapshot written = store.Read(99, LegacyCheckpointValidate).Snapshot;
                Assert.That(written, Is.Not.Null);
                Assert.That(written.SnowActive, Is.EqualTo(enabled));
                Assert.That(written.City, Is.EqualTo(city));
                Assert.That(written.Scene, Is.EqualTo(room));
                SceneStorageLoad("q01", "n04");
                Pal3.Instance.Execute(new EffectShowSnowCommand(enabled ? 0 : 1));
                yield return SnowStateLoad99();
                Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo((city, room)));
                AssertSnowState(enabled, "Known payload wins over the room's fallback after the real scene load.");
                yield return null;
                AssertSnowState(enabled, "A later normal world callback must not reapply the automatic room list.");
                if (enabled)
                {
                    Pal3.Instance.Execute(new SceneEnableRainCommand(0));
                    Pal3.Instance.Execute(new EffectSetScreenEffectCommand(-1));
                    var camera = UnityEngine.Camera.main;
                    Color32[] on = ScreenEffectsPlayTests.CaptureCamera(camera, "a-known-snow-restored");
                    Pal3.Instance.Execute(new EffectShowSnowCommand(0));
                    Color32[] off = ScreenEffectsPlayTests.CaptureCamera(camera, "a-known-snow-off-control");
                    Assert.That(on.Where((pixel, i) => pixel.r > off[i].r + 10).Count(), Is.GreaterThan(100),
                        "Actual existing A presentation, not a claim of the unavailable native snow texture/engine.");
                    Pal3.Instance.Execute(new EffectShowSnowCommand(1));
                }
            }
            Assert.That(effects.IsSnowActive, Is.True);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            AssertSnowState(false, "Reset is still a real explicit clear, not a nullable snapshot writer.");
            yield return null;
            AssertSnowState(false, "No retired load may restore the previous snow after Reset.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SnowStateMissingAndExplicitNullVersionTwoSlotsKeepRealRoomFallback()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var progress = new WeatherCheckpointIsolation();
            using var world = new LegacyCheckpointWorldScope();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            foreach (bool snowRoom in new[] { true, false })
            {
                string city = snowRoom ? "q02" : "q01", room = snowRoom ? "hs" : "n04";
                foreach (bool explicitNull in new[] { false, true })
                {
                    SceneStorageLoad(city, room);
                    AssertSnowState(snowRoom, "Actual modern automatic scene policy before making a controlled old-field shape.");
                    Assert.That(saves.CanSave(), Is.True);
                    Assert.That(saves.SaveGameStateToSlot(99), Is.True);
                    JObject payload = SnowStateReadEnvelope(store.GetSlotPath(99));
                    Assert.That(payload["Version"].Value<int>(), Is.EqualTo(2));
                    Assert.That(payload.Remove("SnowActive"), Is.True);
                    if (explicitNull)
                        payload["SnowActive"] = JValue.CreateNull();
                    SnowStateWriteEnvelope(store.GetSlotPath(99), payload);
                    var approved = saves.GetSlotCardData(99);
                    Assert.That(approved.Readable, Is.True, "A valid raw checksum plus missing/null optional snow must remain a loadable v2 slot.");
                    Assert.That(store.Read(99, LegacyCheckpointValidate).Snapshot.SnowActive, Is.Null);
                    Pal3.Instance.Execute(new EffectShowSnowCommand(snowRoom ? 0 : 1));
                    AssertSnowState(!snowRoom, "The pre-load state cannot accidentally satisfy the expected fallback.");
                    yield return SnowStateLoad99();
                    Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo((city, room)));
                    AssertSnowState(snowRoom, "Unknown does not issue Snow0: leave the real scene's fallback intact.");
                    Assert.That(saves.SaveGameStateToSlot(99), Is.True);
                    Assert.That(store.Read(99, LegacyCheckpointValidate).Snapshot.SnowActive, Is.EqualTo(snowRoom),
                        "A subsequent new capture records the current bool, without inventing the missing archive's history.");
                }
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SnowStateRealAArchiveZeroAndControlledLocaleOneImportThenFailedLoadRestoresPreviousKnownState()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new LegacyCheckpointWorldScope();
            // Existing full-file/progress/global preferences scope protects all import-assigned slots,
            // not only99. Its picker backend is not used here; this is the actual byte-import owner.
            using var importFiles = new OriginalDocumentsFixture();
            using var logs = new LegacyCheckpointLogs(allowPreloadFault: true);
            var resources = Get<GameResourceProvider>();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            string originalPath = Path.GetFullPath(Path.Combine(resources.DataRoot, "..", "..", "others", "游戏存档", "PAL3A", "save", "pal3a04.arc"));
            Assert.That(File.Exists(originalPath), Is.True);
            byte[] original = File.ReadAllBytes(originalPath);
            Assert.That(SnowStateHash(original), Is.EqualTo("B34D17505B00D20D5C9C1826F6A74297C9BAAE1438D7CE78719E128DE547E73E"));
            Assert.That(BitConverter.ToInt32(original, 0xa0), Is.EqualTo(0xe0));
            const int snowOffset = 0xe0 + 0x18d;
            Assert.That(original[snowOffset], Is.Zero, "The real sample is known false; no natural flag1 sample is claimed.");
            foreach (bool enabled in new[] { false, true })
            {
                byte[] candidate = (byte[])original.Clone();
                candidate[snowOffset] = enabled ? (byte)1 : (byte)0;
                Assert.That(candidate.Where((value, index) => value != original[index]).Count(), Is.EqualTo(enabled ? 1 : 0),
                    "Controlled true differs only in the proven locale byte, not scene/players/history or a fabricated DTO.");
                GameSaveSnapshot decoded = OriginalSaveImporter.Read(candidate, resources, Get<PlayerProgressManager>());
                Assert.That(decoded.SnowActive, Is.EqualTo(enabled));
                Assert.That(LegacyCheckpointValidate(decoded), Is.True);
                int slot = Enumerable.Range(1, 97).First(index => !saves.SaveSlotExists(index));
                Get<MainMenu>().HideMenu();
                Assert.That(saves.TryImportOriginalDocumentBytes(candidate, null, saves.OriginalImportGeneration, () => { }), Is.True);
                yield return Wait(() => !saves.IsRestoring, "real full ARC byte import and publication");
                Assert.That(saves.SaveSlotExists(slot), Is.True);
                GameSaveSnapshot published = store.Read(slot, LegacyCheckpointValidate).Snapshot;
                Assert.That(published, Is.Not.Null);
                Assert.That(published.SnowActive, Is.EqualTo(enabled));
                Assert.That(published.Money, Is.EqualTo(decoded.Money));
                Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(decoded.Money));
                Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo((decoded.City, decoded.Scene)));
                AssertSnowState(enabled, "The full original locale field reaches the actual presentation owner.");
            }
            Assert.That(File.ReadAllBytes(originalPath), Is.EqualTo(original));

            SceneStorageLoad("q01", "n04");
            Pal3.Instance.Execute(new EffectShowSnowCommand(0));
            Assert.That(saves.CanSave(), Is.True);
            LegacyCheckpointClear99(store); // no disk backup can mask an incorrect previous-snapshot recovery
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            Assert.That(store.Read(99, LegacyCheckpointValidate).Snapshot.SnowActive, Is.False);
            Pal3.Instance.Execute(new EffectShowSnowCommand(1));
            using var fault = new LegacyCheckpointPreloadFault();
            int failures = 0;
            fault.Fault = () => failures++;
            fault.Armed = true;
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out bool changed), Is.True,
                "The real resource validates and load is admitted BEFORE the one-shot ScenePreLoading IOException.");
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "failed scene load recovers the real in-memory previous snapshot");
            Assert.That(failures, Is.EqualTo(1));
            Assert.That(fault.Armed, Is.False);
            Assert.That(logs.ExpectedFaults, Is.EqualTo(1));
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(("q01", "n04")));
            AssertSnowState(true, "Failure must recover previous known true, not the rejected candidate's false or q01 fallback.");
            yield return null;
            AssertSnowState(true, "No late rejected restore may overwrite the recovered owner.");
            AssertQaAudioMuted();
        }

        private static void AssertSnowState(bool expected, string message)
        {
            Assert.That(Get<PostProcessManager>().IsSnowActive, Is.EqualTo(expected), message);
            var camera = UnityEngine.Camera.main;
            Assert.That(camera, Is.Not.Null);
            var owner = camera.GetComponent<Pal3ScreenEffects>();
            Assert.That(owner, Is.Not.Null);
            Assert.That(owner.Snow, Is.EqualTo(expected), message);
        }

        private static IEnumerator SnowStateLoad99()
        {
            var saves = Get<SaveManager>();
            var card = saves.GetSlotCardData(99);
            Assert.That(card.Readable, Is.True);
            Assert.That(saves.TryLoadSlot(99, card.Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "actual snow checkpoint public TryLoadSlot");
        }

        private static string SnowStateHash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty);
        }

        private static JObject SnowStateReadEnvelope(string path)
        {
            byte[] file = File.ReadAllBytes(path);
            const int headerLength = 74;
            Assert.That(file.Length, Is.GreaterThan(headerLength));
            byte[] raw = file.Skip(headerLength).ToArray();
            Assert.That(Encoding.UTF8.GetString(file, 0, headerLength), Is.EqualTo("PAL3SAVE " + SnowStateHash(raw) + "\n"));
            return JObject.Parse(Encoding.UTF8.GetString(raw));
        }

        private static void SnowStateWriteEnvelope(string path, JObject payload)
        {
            byte[] raw = Encoding.UTF8.GetBytes(payload.ToString(Formatting.Indented));
            File.WriteAllText(path, "PAL3SAVE " + SnowStateHash(raw) + "\n" + Encoding.UTF8.GetString(raw), new UTF8Encoding(false));
            SnowStateReadEnvelope(path);
        }
    }
}
#endif
