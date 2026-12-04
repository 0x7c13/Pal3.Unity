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
            private readonly Dictionary<string, byte[]> _files;

            internal SceneStorageSlotScope()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
#if PAL3
                const string variant = "PAL3";
#elif PAL3A
                const string variant = "PAL3A";
#endif
                _directory = Path.Combine(Application.persistentDataPath, "Saves", variant);
                Directory.CreateDirectory(_directory);
                _files = Directory.GetFiles(_directory).Where(path =>
                    Path.GetFileName(path).StartsWith("slot_99.save", StringComparison.Ordinal) ||
                    Path.GetFileName(path).StartsWith("slot_0.save", StringComparison.Ordinal))
                    .ToDictionary(path => path, File.ReadAllBytes);
                foreach (string path in _files.Keys)
                    File.Delete(path);
            }

            public void Dispose()
            {
                Get<MainMenu>().HideMenu();
                foreach (string path in Directory.GetFiles(_directory).Where(path =>
                    Path.GetFileName(path).StartsWith("slot_99.save", StringComparison.Ordinal) ||
                    Path.GetFileName(path).StartsWith("slot_0.save", StringComparison.Ordinal)))
                    File.Delete(path);
                foreach (var file in _files)
                    File.WriteAllBytes(file.Key, file.Value);
            }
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
        public IEnumerator SceneStorageMazeNormalMenuDeniesSaveAndPointPermissionEndsWithTheMenu()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.True, "The ordinary city fixture remains saveable.");
            SceneStorageLoad("m02", "1");
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            menu.ShowMenu();
            Call(menu, "ShowNativeSystem");
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            Button save = View().Content.GetComponentsInChildren<NativeMenuControl>()
                .Single(control => control.Label is "存储进度" or "储存进度").GetComponent<Button>();
            Assert.That(save.interactable, Is.False);
            Assert.That(saves.CanUseNativeSaveShortcut(), Is.False, "PgUp must not unlock a maze.");
            menu.HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Assert.That(menu.TryOpenSavingPointMenu(), Is.True);
            Assert.That(View().Title, Is.EqualTo("存储进度"));
            Assert.That(saves.NativeSystemSaveEnabled, Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            menu.CloseServiceMenu();
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(saves.NativeSaveShortcutEnabled, Is.False);
            Assert.That(saves.CanSave(), Is.False);
            menu.ShowMenu();
            Call(menu, "ShowNativeSystem");
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            menu.HideMenu();
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStoragePal3M02InteriorPgUpSavesWhileTheNativeButtonStaysDisabled()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            var scene = SceneStorageLoad("m02", "3");
            Assert.That(scene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.InDoor));
            Assert.That(saves.CanSave(), Is.False);
            menu.ShowMenu();
            Call(menu, "ShowNativeSystem");
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            Keyboard keyboard = Keyboard.current;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.PageUp));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.That(View().Title, Is.EqualTo("存储进度"));
            Assert.That(View().Content.GetComponentsInChildren<NativeMenuControl>()
                .Single(control => control.Label == "存储进度").GetComponent<Button>().interactable, Is.False);
            Assert.That(saves.NativeSystemSaveEnabled, Is.False, "PgUp is not the scripted force-save lease.");
            Assert.That(saves.NativeSaveShortcutEnabled, Is.True);
            Button group = View().Content.GetComponentsInChildren<NativeMenuControl>()
                .Single(control => control.Label.StartsWith("存档 ", StringComparison.Ordinal)).GetComponent<Button>();
            yield return Activate(group, "mouse");
            yield return Activate(ButtonFor("90–99"), "mouse");
            yield return Activate(View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99"), "pad");
            Assert.That(saves.GetSlotCardData(99).Readable, Is.True, "The native row callback must really save.");
            yield return Activate(View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99"), "pad");
            Assert.That(saves.NativeSaveShortcutEnabled, Is.True, "Overwrite confirmation retains this page's permission.");
            yield return Activate(ButtonFor("覆盖存档"), "mouse");
            Assert.That(saves.GetSlotCardData(99).Readable, Is.True);
            Assert.That(View().Title, Is.EqualTo("存储进度"));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.PageDown));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            Assert.That(saves.NativeSaveShortcutEnabled, Is.False);
            Assert.That(saves.SaveGameStateToSlot(99), Is.False);
            menu.HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            menu.ShowMenu();
            Call(menu, "ShowNativeSystem");
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            Assert.That(saves.NativeSaveShortcutEnabled, Is.False);
            menu.HideMenu();
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStorageMazeAutomaticSaveStillWritesOnlyItsInternalSlot()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            SceneStorageLoad("m02", "1");
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.SaveGameStateToSlot(SaveManager.AutoSaveSlotIndex), Is.False,
                "The public manual entry cannot acquire automatic-save permission by passing zero.");
            saves.GetType().GetField("_lastAutoSaveTime", Members).SetValue(saves, -120d);
            saves.IsAutoSaveEnabled = true;
            saves.Execute(new GameStateChangedNotification(GameState.Cutscene, GameState.Gameplay));
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var snapshot = slots.Read(SaveManager.AutoSaveSlotIndex,
                save => (bool)Call(saves, "ValidateSnapshot", save)).Snapshot;
            Assert.That(snapshot, Is.Not.Null);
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
            Assert.That(saves.SaveGameStateToSlot(0), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            int expectedMoney = Get<GameSystems.Inventory.InventoryManager>().GetTotalMoney();
            byte[] automatic = File.ReadAllBytes(slots.GetSlotPath(0));
            Assert.That(File.Exists(slots.GetSlotPath(0) + ".bak"), Is.False);
            Pal3.Instance.Execute(new InventoryAddMoneyCommand(17));
            Assert.That(menu.TryOpenSavingPointMenu(), Is.True);
            saves.GetType().GetField("_lastAutoSaveTime", Members).SetValue(saves, -120d);
            saves.IsAutoSaveEnabled = true;
            bool validated = false;
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () =>
            {
                validated = true;
                Assert.That(saves.IsRestoring, Is.True);
                menu.HideMenu();
                Assert.That(File.ReadAllBytes(slots.GetSlotPath(0)), Is.EqualTo(automatic));
                Assert.That(File.Exists(slots.GetSlotPath(0) + ".bak"), Is.False);
            }, out bool changed), Is.True);
            Assert.That(validated, Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "service-menu load handoff");
            Assert.That(Get<GameSystems.Inventory.InventoryManager>().GetTotalMoney(), Is.EqualTo(expectedMoney));
            Assert.That(File.ReadAllBytes(slots.GetSlotPath(0)), Is.EqualTo(automatic));
            Assert.That(File.Exists(slots.GetSlotPath(0) + ".bak"), Is.False);

            Pal3.Instance.Execute(new InventoryAddMoneyCommand(1));
            Assert.That(menu.TryOpenSavingPointMenu(), Is.True);
            saves.GetType().GetField("_lastAutoSaveTime", Members).SetValue(saves, -120d);
            saves.IsAutoSaveEnabled = true;
            menu.CloseServiceMenu();
            Assert.That(slots.Read(0, save => (bool)Call(saves, "ValidateSnapshot", save)).Snapshot.Money,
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
        public IEnumerator SceneStorageFailedLoadRetainsTheMazeCheckpointEvenWhenManualSaveIsDenied()
        {
            yield return BootAndEnter();
            SceneStorageLoad("m02", "1");
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.False);
            Assert.That((bool)Call(saves, "CanCaptureSnapshot"), Is.True);
            var checkpoint = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That((bool)Call(saves, "ValidateSnapshot", checkpoint), Is.True);
            checkpoint.City = "missing_qa_scene";
            bool validated = false;
            Call(saves, "RestoreWithRecovery", checkpoint, (Action)(() => validated = true), null, null, false);
            yield return Wait(() => !saves.IsRestoring, "failed restore rollback to maze");
            Assert.That(validated, Is.True);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m02", "1"), Is.True);
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneStoragePal3AScript180ForcesSaveButWorldMapFrame13DoesNot()
        {
            yield return BootAndEnter();
            SceneStorageLoad("m02", "1");
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            Assert.That(saves.CanUseNativeSaveShortcut(), Is.False);
            menu.ShowMenu();
            Call(menu, "ShowNativeSystem");
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(Key.PageUp));
            yield return null;
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            yield return null;
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            Assert.That(saves.NativeSaveShortcutEnabled, Is.False);
            menu.HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            Pal3.Instance.Execute(new UIShowSystemMenuCommand());
            yield return null;
            Assert.That(menu.IsServiceMenuOpen, Is.True);
            Assert.That(saves.NativeSystemSaveEnabled, Is.True);
            Assert.That(saves.CanSave(), Is.True);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(saves.NativeSaveShortcutEnabled, Is.False);
            Assert.That(menu.IsServiceMenuOpen, Is.False);
            SceneStorageLoad("m02", "1");
            Pal3.Instance.Execute(new GameSwitchRenderingStateCommand(13));
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(saves.CanSave(), Is.False);
        }
#endif
    }
}
