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
    using Core.Contract.Enums;
    using Dev;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class SceneStorageSlotScope : IDisposable
        {
            private readonly string _directory;
            private readonly string _manualFile;
            private readonly Dictionary<string, (byte[] Bytes, DateTime ModifiedUtc)> _files;

            private readonly MazeSavingScope _permission;

            internal SceneStorageSlotScope(bool allowMazeSaving = false, int manualSlot = 99)
            {
                Get<SaveManager>().FlushAutoSave();
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                _manualFile = $"slot_{manualSlot}.save";
                _directory = Path.Combine(Application.persistentDataPath, "Saves", GameSaveSnapshot.CurrentGame);
                Directory.CreateDirectory(_directory);
                _files = SlotFiles()
                    .ToDictionary(path => path, path => (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path)));
                foreach (string path in _files.Keys)
                    File.Delete(path);
                if (allowMazeSaving)
                    _permission = new MazeSavingScope(true);
            }

            private IEnumerable<string> SlotFiles() => Directory.GetFiles(_directory).Where(path =>
                Path.GetFileName(path).StartsWith(_manualFile, StringComparison.Ordinal) ||
                Path.GetFileName(path).StartsWith("auto_", StringComparison.Ordinal) ||
                Path.GetFileName(path).StartsWith("slot_0.save", StringComparison.Ordinal));

            public void Dispose()
            {
                _permission?.Dispose();
                Get<MainMenu>().HideMenu();
                Get<SaveManager>().FlushAutoSave();
                foreach (string path in SlotFiles())
                    File.Delete(path);
                foreach (var file in _files)
                {
                    File.WriteAllBytes(file.Key, file.Value.Bytes);
                    File.SetLastWriteTimeUtc(file.Key, file.Value.ModifiedUtc);
                }
            }
        }

        private sealed class MazeSavingScope : IDisposable
        {
            private readonly bool _original = Get<Settings.GameSettings>().AllowMazeSaving;

            internal MazeSavingScope(bool enabled)
            {
                SetPermission(enabled);
            }

            private static void SetPermission(bool enabled)
            {
                var settings = Get<Settings.GameSettings>();
                Assert.That(settings.TrySaveGlobalSettings(settings.IsTurnBasedCombatEnabled, settings.GameSpeed, enabled, out _), Is.True);
            }

            public void Dispose() => SetPermission(_original);
        }

        private static GameScene SceneStorageLoad(string city, string room)
        {
            Get<MainMenu>().HideMenu();
            GameScene scene = Get<SceneManager>().LoadScene(city, room);
            Call(Get<ScriptManager>(), "ClearScripts");
            var layer = scene.GetTilemap().GetLayer(0);
            int spawn = Array.FindIndex(layer.Tiles, tile => tile.DistanceToNearestObstacle > 1);
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, spawn % layer.Width, spawn / layer.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            return scene;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStorageMazeRequiresSavePointOrGlobalPermission()
        {
            yield return BootAndEnter();
            using var permission = new MazeSavingScope(false);
            using var files = new SceneStorageSlotScope();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.True, "The ordinary city fixture remains saveable.");
            SceneStorageLoad("m02", "1");
            var settings = Get<Settings.GameSettings>();
            Assert.That(settings.AllowMazeSaving, Is.False);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            menu.ShowMenu();
            Call(menu, "ShowNativeSystem");
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            Assert.That(saves.CanUseNativeSaveShortcut(), Is.False);
            menu.HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Assert.That(settings.TrySaveGlobalSettings(settings.IsTurnBasedCombatEnabled, settings.GameSpeed, true, out _), Is.True);
            Assert.That(saves.CanSave(), Is.True);
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            menu.ShowMenu();
            Call(menu, "ShowNativeSystem");
            Assert.That(View().Title, Is.EqualTo("存储进度"));
            Button save = View().Content.GetComponentsInChildren<NativeMenuControl>()
                .Single(control => control.Label is "存储进度" or "储存进度").GetComponent<Button>();
            Assert.That(save.interactable, Is.True);
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
#if PAL3
            Assert.That(saves.CanUseNativeSaveShortcut(), Is.True, "PAL3 PgUp shortcut remains available in free maze gameplay.");
            Keyboard keyboard = Keyboard.current;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.PageDown));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.PageUp));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.That(View().Title, Is.EqualTo("存储进度"));
            Assert.That(saves.CanSave(), Is.True);
#elif PAL3A
            Assert.That(saves.CanUseNativeSaveShortcut(), Is.False, "PAL3A does not use the PgUp shortcut.");
#endif
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            menu.HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Assert.That(saves.CanUseNativeSaveShortcut(), Is.False);

            Assert.That(settings.TrySaveGlobalSettings(settings.IsTurnBasedCombatEnabled, settings.GameSpeed, false, out _), Is.True);
            // Protected state must still deny manual saving and shortcut entry.
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.CanUseNativeSaveShortcut(), Is.False);
            Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);

            Assert.That(menu.TryOpenSavingPointMenu(), Is.True);
            Assert.That(View().Title, Is.EqualTo("存储进度"));
            Assert.That(saves.NativeSystemSaveEnabled, Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            menu.CloseServiceMenu();
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(saves.CanUseNativeSaveShortcut(), Is.False);
            Assert.That(saves.CanSave(), Is.False);
            menu.ShowMenu();
            Call(menu, "ShowNativeSystem");
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            menu.HideMenu();
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStoragePal3M02CabinSavesThroughTheOrdinaryButtonAndRetainsPgUp()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            var scene = SceneStorageLoad("m02", "3");
            Assert.That(scene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.InDoor));
            Assert.That(saves.CanSave(), Is.True);
            menu.ShowMenu();
            Call(menu, "ShowNativeSystem");
            Assert.That(View().Title, Is.EqualTo("存储进度"));
            Assert.That(View().Content.GetComponentsInChildren<NativeMenuControl>()
                .Single(control => control.Label == "存储进度").GetComponent<Button>().interactable, Is.True);
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            Assert.That(saves.GetSlotCardData(99).Readable, Is.True);
            Keyboard keyboard = Keyboard.current;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.PageDown));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.PageUp));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.That(View().Title, Is.EqualTo("存储进度"));
            Assert.That(saves.CanSave(), Is.True);
            menu.HideMenu();
        }

#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStorageAutoSaveMenuStaysResponsiveAndLoadsTheTriggerFrame()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            saves.IsAutoSaveEnabled = false;
            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            int savedMoney = inventory.GetTotalMoney();
            Assert.That((bool)Call(saves, "TryAutoSave"), Is.True);
            Pal3.Instance.Execute(new InventoryAddMoneyCommand(3));

            var menu = Get<MainMenu>();
            menu.ShowMenu();
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Auto);
            Assert.That(Field(saves, "_autoSave"), Is.Not.Null, "Opening the list must not drain the writer.");

            // The old page's requests must cancel without interrupting the write.
            var list = View().Content.GetComponentsInChildren<ScrollRect>().Single(scroll => scroll.name == "Save slots");
            var recent = saves.MostRecentSlotAsync(list.destroyCancellationToken);
            var preview = saves.ReadListCardAsync(0, list.destroyCancellationToken, false);
            Assert.That(Field(saves, "_autoSave"), Is.Not.Null);
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Auto);
            yield return WaitForSaveRows();
            Assert.That(recent.IsCanceled && preview.IsCanceled, Is.True);
            Assert.That(Field(saves, "_autoSave"), Is.Null);
            var first = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_Auto_1");
            Assert.That(first.interactable, Is.True);
            first.onClick.Invoke();
            ButtonFor("读取此存档").onClick.Invoke();
            yield return Wait(() => !saves.IsRestoring, "load newly published automatic save");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(savedMoney));
        }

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
        public IEnumerator SceneStorageAutoSaveHistoryRotatesAndLoadsWithoutManualWrites()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            int initial = inventory.GetTotalMoney();
            var enter = new GameStateChangedNotification(GameState.Cutscene, GameState.Gameplay);
            saves.IsAutoSaveEnabled = true;
            for (int i = 1; i <= 6; i++)
            {
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(1));
                saves.GetType().GetField("_lastAutoSaveTime", Members).SetValue(saves, -300d);
                saves.Execute(enter);
                saves.FlushAutoSave();
                int newest = SaveSlotStore.AutoSaveSlots[(i - 1) % SaveSlotStore.AutoSaveSlots.Length];
                File.SetLastWriteTimeUtc(slots.GetSlotPath(newest), DateTime.UtcNow.AddMinutes(i - 7));
                saves.Execute(enter);
                Assert.That(Field(saves, "_autoSave"), Is.Null, "A second gameplay transition respects the cooldown.");
            }
            saves.IsAutoSaveEnabled = false;
            int[] history = { 0, 103, 102, 101, 100 };
            for (int i = 0; i < history.Length; i++)
            {
                var card = saves.GetSlotCardData(history[i]);
                Assert.That(card.Money, Is.EqualTo(initial + 6 - i));
                Assert.That(saves.SaveGameStateToSlot(history[i]), Is.False);
                Assert.That(saves.TryDeleteSlot(history[i], card.Revision, out _), Is.False);
            }

            var menu = Get<MainMenu>();
            menu.ShowMenu();
            Call(menu, "ShowNativeSaveSlots", true);
            yield return WaitForSaveRows();
            yield return Activate(ButtonFor("自动存档"), "mouse");
            yield return WaitForSaveRows();
            var rows = View().Selectables.OfType<UnityEngine.UI.Button>()
                .Where(b => b.name.StartsWith("SaveSlot_", StringComparison.Ordinal)).ToArray();
            Assert.That(rows, Has.Length.EqualTo(5));
            Assert.That(rows.All(b => b.interactable), Is.True);
            CaptureLayoutScreenshot(View(), "AutoSaveHistory");
            rows[4].onClick.Invoke();
            ButtonFor("读取此存档").onClick.Invoke();
            yield return Wait(() => !saves.IsRestoring, "load oldest automatic save");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(initial + 2));

            // The sixth save replaced the first. If it breaks, the first save's
            // backup belongs at the bottom, even though its primary is newest.
            File.WriteAllText(slots.GetSlotPath(0), "truncated");
            var listing = saves.ListEditorSlotsAsync();
            yield return EditorTask(listing);
            Assert.That(listing.Result.Where(SaveSlotStore.IsAutoSaveSlot), Is.EqualTo(new[] { 103, 102, 101, 100, 0 }));
            menu.ShowMenu();
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Auto);
            yield return WaitForSaveRows();
            var first = View().Selectables.OfType<UnityEngine.UI.Button>().Single(b => b.name == "SaveSlot_Auto_1");
            first.onClick.Invoke();
            ButtonFor("读取此存档").onClick.Invoke();
            yield return Wait(() => !saves.IsRestoring, "load newest readable automatic save");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(initial + 5));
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
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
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
            }), null, null, false);
            yield return Wait(() => !saves.IsRestoring, "failed restore rollback to maze");
            Assert.That(validated, Is.True);
            Assert.That(blockedDuringRestore, Is.True);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m02", "1"), Is.True);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStoragePal3AScript180ForcesSaveButWorldMapFrame13DoesNot()
        {
            yield return BootAndEnter();
            using var permission = new MazeSavingScope(false);
            SceneStorageLoad("m02", "1");
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.CanUseNativeSaveShortcut(), Is.False);
            menu.ShowMenu();
            Call(menu, "ShowNativeSystem");
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(Key.PageUp));
            yield return null;
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            yield return null;
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            Assert.That(saves.CanUseNativeSaveShortcut(), Is.False);
            menu.HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            Assert.That(saves.CanSave(), Is.False);
            Pal3.Instance.Execute(new UIShowSystemMenuCommand());
            yield return null;
            Assert.That(menu.IsServiceMenuOpen, Is.True);
            Assert.That(saves.NativeSystemSaveEnabled, Is.True);
            Assert.That(saves.CanSave(), Is.True);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(saves.CanUseNativeSaveShortcut(), Is.False);
            Assert.That(menu.IsServiceMenuOpen, Is.False);
            SceneStorageLoad("m02", "1");
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            Pal3.Instance.Execute(new GameSwitchRenderingStateCommand(13));
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(saves.CanSave(), Is.False);
        }
#endif
    }
}
