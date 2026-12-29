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
    using Command.Extensions;
    using Core.Command.SceCommands;
    using UI;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class SavePlayTests : PlayTestBase
    {
        private static void AssertAutoSavePreview(GameSaveSnapshot snapshot)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.That(snapshot.Screenshot, Is.Null);
                return;
            }

            Assert.That(snapshot.Screenshot, Is.Not.Null.And.Not.Empty);
            Assert.That(SaveScreenshot.IsValid(snapshot.Screenshot), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStorageAutoSaveFreezesTheTriggerFrameAndDrainsBeforeAnImmediateRead()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            saves.IsAutoSaveEnabled = false;
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            int before = inventory.GetTotalMoney();
            Assert.That((bool)Call(saves, "TryAutoSave"), Is.True);
            Assert.That(Field(saves, "_autoSave"), Is.Not.Null);
            Assert.That((bool)Call(saves, "TryAutoSave"), Is.False, "Cannot enqueue a stale second writer");
            Pal3.Instance.Execute(new InventoryAddMoneyCommand(3));
            Assert.That(saves.GetSlotCardData(0).Money, Is.EqualTo(before));
            Assert.That(Field(saves, "_autoSave"), Is.Null);
            Assert.That((bool)Call(saves, "TryAutoSave"), Is.True);
            Call(Pal3.Instance, "OnApplicationPause", true);
            Call(Pal3.Instance, "OnApplicationPause", false);
            Assert.That(Field(saves, "_autoSave"), Is.Null);
            bool Validate(GameSaveSnapshot value) => (bool)Call(saves, "ValidateSnapshot", value);
            Assert.That(slots.Read(SaveSlotStore.AutoSaveSlots[1], Validate).Snapshot.Money, Is.EqualTo(before + 3));
            var initial = slots.Read(0, Validate).Snapshot;
            Assert.That(initial.Money, Is.EqualTo(before));
            AssertAutoSavePreview(initial);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStorageMazeAutomaticSaveStillWritesOnlyItsInternalSlot()
        {
            yield return BootAndEnter();
            using var permission = new MazeSavingScope(false);
            using var files = new SceneStorageSlotScope();
            SceneStorageLoad("m02", "1");
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.False);
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SaveGameStateToSlot(SaveManager.AutoSaveSlotIndex), Is.False,
                "The public manual entry cannot acquire automatic-save permission by passing zero while protected.");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            saves.GetType().GetField("_lastAutoSaveTime", Members).SetValue(saves, -300d);
            saves.IsAutoSaveEnabled = true;
            saves.Execute(new GameStateChangedNotification(GameState.Cutscene, GameState.Gameplay));
            var slots = (SaveSlotStore)Field(saves, "_slots");
            yield return Wait(() => Field(saves, "_autoSave") == null, "automatic save publication");
            var snapshot = slots.Read(SaveManager.AutoSaveSlotIndex,
                save => (bool)Call(saves, "ValidateSnapshot", save)).Snapshot;
            Assert.That(snapshot, Is.Not.Null);
            AssertAutoSavePreview(snapshot);
            Assert.That(snapshot.City, Is.EqualTo("m02").IgnoreCase);
            Assert.That(snapshot.Scene, Is.EqualTo("1"));
            Assert.That(saves.SaveSlotExists(99), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStorageShipLoadGateUsesTheSourceCityAndDoesNotBlockDeletion()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            var revision = saves.GetSlotCardData(99).Revision;
            GameScene ship = SceneStorageLoad("m04", "1");
            using var permission = new MazeSavingScope(true);
            Assert.That(saves.CanSave(), Is.True, "User-load restrictions must remain independent of ordinary manual saving.");
            bool validated = false;
#if PAL3
            Assert.That(saves.CanLoadFromCurrentLocation, Is.False);
            Assert.That(saves.TryLoadSlot(99, revision, () => validated = true, out _), Is.False);
            Assert.That(validated, Is.False);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(ship));
#elif PAL3A
            Assert.That(saves.CanLoadFromCurrentLocation, Is.True);
            Assert.That(saves.TryLoadSlot(99, revision, () => validated = true, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "ship source archive restore");
            Assert.That(validated, Is.True);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().CityName, Is.EqualTo("q01").IgnoreCase);
#endif
            Assert.That(saves.TryDeleteSlot(99, saves.GetSlotCardData(99).Revision, out var deleted), Is.True);
            Assert.That(deleted, Is.EqualTo(SaveSlotStore.DeleteOutcome.Deleted));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStorageLoadServiceHandoffPreservesAutoSaveButOrdinaryCloseStillSaves()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            saves.IsAutoSaveEnabled = false;
            Assert.That((bool)Call(saves, "TryAutoSave"), Is.True);
            saves.FlushAutoSave();
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            int expectedMoney = Get<GameSystems.Inventory.InventoryManager>().GetTotalMoney();
            byte[] automatic = File.ReadAllBytes(slots.GetSlotPath(0));
            Assert.That(File.Exists(slots.GetSlotPath(0) + ".bak"), Is.False);
            Pal3.Instance.Execute(new InventoryAddMoneyCommand(17));
            Assert.That(menu.TryOpenSavingPointMenu(), Is.True);
            saves.GetType().GetField("_lastAutoSaveTime", Members).SetValue(saves, -300d);
            saves.IsAutoSaveEnabled = true;
            void AssertHistoryUnchanged()
            {
                Assert.That(Field(saves, "_autoSave"), Is.Null);
                Assert.That(File.ReadAllBytes(slots.GetSlotPath(0)), Is.EqualTo(automatic));
                Assert.That(File.Exists(slots.GetSlotPath(0) + ".bak"), Is.False);
                Assert.That(SaveSlotStore.AutoSaveSlots.Skip(1).Any(saves.SaveSlotExists), Is.False);
            }

            bool validated = false;
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () =>
            {
                validated = true;
                Assert.That(saves.IsRestoring, Is.True);
                menu.HideMenu();
                AssertHistoryUnchanged();
            }, out bool changed), Is.True);
            Assert.That(validated, Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "service-menu load handoff");
            Assert.That(Get<GameSystems.Inventory.InventoryManager>().GetTotalMoney(), Is.EqualTo(expectedMoney));
            AssertHistoryUnchanged();

            Pal3.Instance.Execute(new InventoryAddMoneyCommand(1));
            Assert.That(menu.TryOpenSavingPointMenu(), Is.True);
            saves.GetType().GetField("_lastAutoSaveTime", Members).SetValue(saves, -300d);
            saves.IsAutoSaveEnabled = true;
            menu.CloseServiceMenu();
            saves.FlushAutoSave();
            Assert.That(slots.Read(SaveSlotStore.AutoSaveSlots[1], save => (bool)Call(saves, "ValidateSnapshot", save)).Snapshot.Money,
                Is.EqualTo(expectedMoney + 1), "Ordinary service-menu close still permits its normal autosave.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStorageLoadHandoffExceptionAndExplicitResetReleaseOnlyTheirOwnRestore()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            saves.IsAutoSaveEnabled = false;
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            var revision = saves.GetSlotCardData(99).Revision;
            GameScene previous = Get<SceneManager>().GetCurrentScene();
            Assert.That(menu.TryOpenSavingPointMenu(), Is.True);
            Assert.Throws<InvalidOperationException>(() => saves.TryLoadSlot(99, revision, () =>
            {
                menu.HideMenu();
                throw new InvalidOperationException("Controlled load handoff failure");
            }, out _));
            Assert.That(saves.IsRestoring, Is.False);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(previous));
            Assert.That(saves.CanSave(), Is.True);
            int generation = (int)Field(saves, "_loadGeneration");
            Assert.That(saves.TryLoadSlot(99, revision, () => Pal3.Instance.Execute(new ResetGameStateCommand()), out _), Is.True);
            Assert.That((int)Field(saves, "_loadGeneration"), Is.EqualTo(generation + 1));
            Assert.That(saves.IsRestoring, Is.False);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null,
                "The canceled outer load must not recreate a scene after its callback explicitly reset the game.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStorageFailedLoadRetainsTheMazeCheckpointAndProtectsRestore()
        {
            yield return BootAndEnter();
            using var permission = new MazeSavingScope(false);
            SceneStorageLoad("m02", "1");
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SystemMenuAllowsSave, Is.False);
            Assert.That((bool)Call(saves, "CanCaptureSnapshot"), Is.True);
            var checkpoint = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That((bool)Call(saves, "ValidateSnapshot", checkpoint), Is.True);
            checkpoint.City = "missing_qa_scene";
            bool validated = false;
            bool blockedDuringRestore = false;
            Call(saves, "RestoreWithRecovery", checkpoint, (Action)(() =>
            {
                validated = true;
                blockedDuringRestore = saves.IsRestoring && !saves.CanSave() && !(bool)Call(saves, "CanCaptureSnapshot");
            }), null, null, false, null);
            yield return Wait(() => !saves.IsRestoring, "failed restore rollback to maze");
            Assert.That(validated, Is.True);
            Assert.That(blockedDuringRestore, Is.True);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m02", "1"), Is.True);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SystemMenuAllowsSave, Is.False);
        }
    }
}
