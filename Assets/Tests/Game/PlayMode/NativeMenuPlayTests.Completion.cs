// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Dev;
    using Engine.Utilities;
    using GameSystems.Inventory;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Script.Waiter;
    using Settings;
    using State;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class CompletionSaveScope : IDisposable
        {
            private const string FinishKey = "Progress.PAL3A.FINISH";
            private readonly string _directory = Path.Combine(Application.persistentDataPath, "Saves", "PAL3A");
            private readonly Dictionary<string, byte[]> _files;
            private readonly bool _hadFinish = PlayerPrefs.HasKey(FinishKey);
            private readonly int _finish = PlayerPrefs.GetInt(FinishKey);

            internal string Path98 => Path.Combine(_directory, "slot_98.save");

            internal CompletionSaveScope()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                Directory.CreateDirectory(_directory);
                _files = Directory.GetFiles(_directory, "slot_98.save*").ToDictionary(path => path, File.ReadAllBytes);
                foreach (string path in _files.Keys)
                    File.Delete(path);
                PlayerPrefs.DeleteKey(FinishKey);
            }

            public void Dispose()
            {
                Get<MainMenu>().CloseServiceMenu();
                foreach (string path in Directory.GetFiles(_directory, "slot_98.save*"))
                    File.Delete(path);
                foreach (var file in _files)
                    File.WriteAllBytes(file.Key, file.Value);
                if (_hadFinish)
                    PlayerPrefs.SetInt(FinishKey, _finish);
                else
                    PlayerPrefs.DeleteKey(FinishKey);
                PlayerPrefs.Save();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CompletionSaveCancelAndCloseKeepTheScriptWaitingUntilTheServiceEnds()
        {
            yield return BootAndEnter();
            using var scope = new CompletionSaveScope();
            var menu = Get<MainMenu>();
            var scene = Get<SceneManager>().GetCurrentScene();
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            Pal3.Instance.Execute(new GameCompleteCommand());
            yield return null;
            var firstWaiter = (WaitUntilCanceled)Field(menu, "_serviceWaiter");
            Assert.That(firstWaiter.ShouldWait(), Is.True);
            yield return Activate(ButtonFor("取消"), "mouse");
            Assert.That(firstWaiter.ShouldWait(), Is.False);
            Assert.That(File.Exists(scope.Path98), Is.False);
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));

            Pal3.Instance.Execute(new GameCompleteCommand());
            yield return null;
            var waiter = (WaitUntilCanceled)Field(menu, "_serviceWaiter");
            yield return Activate(ButtonFor("保存通关进度"), "pad");
            Assert.That(View().Title, Is.EqualTo("通关存档"));
            Button slot = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
            yield return Activate(slot, "pad");
            yield return Activate(ButtonFor("取消"), "touch");
            Assert.That(View().Title, Is.EqualTo("通关存档"));
            Assert.That(waiter.ShouldWait(), Is.True);
            Assert.That(File.Exists(scope.Path98), Is.False);
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
            yield return Activate(ButtonFor("返回"), "mouse");
            Assert.That((bool)Field(menu, "_completionSaveActive"), Is.False);
            Assert.That(menu.IsServiceMenuOpen, Is.True);
            Assert.That(waiter.ShouldWait(), Is.True);
            menu.CloseServiceMenu();
            Assert.That(waiter.ShouldWait(), Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CompletionSaveWritesOnlyTheReservedSlotPublishesFinishAndResumesWithoutReturningToTitle()
        {
            yield return BootAndEnter();
            using var scope = new CompletionSaveScope();
            var menu = Get<MainMenu>();
            var scene = Get<SceneManager>().GetCurrentScene();
            var saves = Get<SaveManager>();
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            Pal3.Instance.Execute(new GameCompleteCommand());
            yield return null;
            var waiter = (WaitUntilCanceled)Field(menu, "_serviceWaiter");
            yield return Activate(ButtonFor("保存通关进度"), "pad");
            yield return WaitForSaveRows();
            Button[] enabled = View().Selectables.OfType<Button>().Where(button => button.interactable && button.name.StartsWith("SaveSlot_")).ToArray();
            Assert.That(enabled.Select(button => button.name), Is.EqualTo(new[] { "SaveSlot_98" }));
            foreach (Button row in View().Selectables.OfType<Button>().Where(button => !button.interactable && button.name.StartsWith("SaveSlot_")))
            {
                Transform badge = row.transform.Find("SlotBadge");
                if (badge != null && badge.GetComponent<TMPro.TextMeshProUGUI>().text != "已保护")
                    Assert.That(badge.GetComponent<TMPro.TextMeshProUGUI>().text, Is.EqualTo("不可储存"));
            }
            Assert.That(saves.SaveGameStateToSlot(98), Is.False, "Normal saving cannot write the completion slot.");
            yield return Activate(enabled[0], "touch");
            Capture(View(), "Completion-confirm-98");
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
            Assert.That(waiter.ShouldWait(), Is.True);
            yield return Activate(ButtonFor("保存通关档"), "mouse");
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(waiter.ShouldWait(), Is.False);
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.True);
            Assert.That(new GlobalProgress(new PlayerPrefsStore()).HasFinished, Is.True);
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var saved = slots.Read(98, snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)).Snapshot;
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved.CompletionSave, Is.True);
            Assert.That(saved.Screenshot, Is.Not.Empty);
            Assert.That(saved.Scene, Is.EqualTo(scene.GetSceneInfo().SceneName).IgnoreCase);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
            Assert.That((bool)Field(menu, "_completionSaveActive"), Is.False);
            SaveManager.SaveSlotCardData card = saves.GetSlotCardData(98);
            Assert.That(card.CompletionSave, Is.True);
            Assert.That(saves.TryLoadSlot(98, card.Revision, () => Assert.Fail("Completion archives are not normal load slots."), out _), Is.False);
            Assert.That(saves.TryDeleteSlot(98, card.Revision, out var delete), Is.False);
            Assert.That(delete, Is.EqualTo(SaveSlotStore.DeleteOutcome.ProtectedCompletion));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            menu.ShowMenu();
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
            yield return WaitForSaveRows();
            Assert.That(View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98").interactable, Is.False);
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Delete);
            yield return WaitForSaveRows();
            Assert.That(View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98").interactable, Is.False);
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CompletionSaveIoFailureKeepsThePageAndWaiterAndCanBeRetried()
        {
            yield return BootAndEnter();
            using var scope = new CompletionSaveScope();
            var menu = Get<MainMenu>();
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            Pal3.Instance.Execute(new GameCompleteCommand());
            yield return null;
            var waiter = (WaitUntilCanceled)Field(menu, "_serviceWaiter");
            yield return Activate(ButtonFor("保存通关进度"), "mouse");
            yield return Activate(View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98"), "pad");
            using (var locked = new FileStream(scope.Path98 + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                yield return Activate(ButtonFor("保存通关档"), "mouse");
            Assert.That(menu.IsServiceMenuOpen, Is.True);
            Assert.That(waiter.ShouldWait(), Is.True);
            Assert.That(View().Title, Is.EqualTo("通关存档"));
            Assert.That(File.Exists(scope.Path98), Is.False);
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
            yield return Activate(ButtonFor("离开游戏"), "pad");
            yield return Activate(ButtonFor("取消"), "pad");
            Assert.That(waiter.ShouldWait(), Is.True);
            yield return Activate(View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98"), "pad");
            yield return Activate(ButtonFor("保存通关档"), "mouse");
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.True);
            Assert.That(waiter.ShouldWait(), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CompletionSaveAcceptsTheActualEndingMapAndBothAuthoredFinalPlayerTiles()
        {
            yield return BootAndEnter();
            using var scope = new CompletionSaveScope();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            GameScene scene = Get<SceneManager>().LoadScene("m19", "4");
            Call(Get<ScriptManager>(), "ClearScripts");
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new TeamAddOrRemoveActorCommand(1, 0));
            Pal3.Instance.Execute(new TeamAddOrRemoveActorCommand(3, 0));
            foreach (Vector2Int tile in new[] { new Vector2Int(91, 51), new Vector2Int(94, 48) })
            {
                // Exact final map/tiles from actual m19 blocks 2003/2004/2005.
                // This prepares their save preconditions, not a full ending playthrough.
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
                Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(false, out _);
                Pal3.Instance.Execute(new GameCompleteCommand());
                yield return null;
                yield return Activate(ButtonFor("保存通关进度"), "mouse");
                yield return Activate(View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98"), "pad");
                yield return Activate(ButtonFor("保存通关档"), "mouse");
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(Get<GameSettings>().Progress.HasFinished, Is.True);
                GameSaveSnapshot saved = slots.Read(98, snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)).Snapshot;
                Assert.That(saved, Is.Not.Null);
                Assert.That(saved.City, Is.EqualTo("m19"));
                Assert.That(saved.Scene, Is.EqualTo("4"));
                Assert.That(saved.Actors[0].Active, Is.True);
                Assert.That(saved.CompletionSave, Is.True);
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CompletionSaveLegacyOrdinary98RemainsLoadable()
        {
            yield return BootAndEnter();
            using var scope = new CompletionSaveScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            GameSaveSnapshot legacy = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(legacy.CompletionSave, Is.False);
            Assert.That(slots.Write(98, legacy, snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)), Is.True);
            Pal3.Instance.Execute(new InventoryAddMoneyCommand(17));
            SaveManager.SaveSlotCardData card = saves.GetSlotCardData(98);
            Assert.That(card.CompletionSave, Is.False);
            Assert.That(saves.TryLoadSlot(98, card.Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "legacy ordinary slot98 restore");
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(legacy.Money));
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CompletionOnlyPrimaryProtectsItsOrdinaryBackupFromLoadDeleteAndStaleUi()
        {
            yield return BootAndEnter();
            using var scope = new CompletionSaveScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var menu = Get<MainMenu>();
            GameSaveSnapshot legacy = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            bool Ordinary(GameSaveSnapshot snapshot) => (bool)Call(saves, "ValidateSnapshot", snapshot);
            bool Completion(GameSaveSnapshot snapshot) => (bool)Call(saves, "ValidateCompletionSource", snapshot);
            Assert.That(slots.Write(98, legacy, Ordinary), Is.True);
            var stale = saves.GetSlotCardData(98).Revision;
            var completion = new GameSaveSnapshot
            {
                City = legacy.City,
                Scene = legacy.Scene,
                CompletionSave = true,
                Money = legacy.Money,
                Items = new Dictionary<int, int>(legacy.Items),
            };
            Assert.That(Ordinary(completion), Is.False, "No scene actor/party checkpoint is claimed by a completion-only record.");
            Assert.That(Completion(completion), Is.True);
            Assert.That(slots.Write(98, completion, snapshot => Ordinary(snapshot) || Completion(snapshot)), Is.True);
            byte[] primary = File.ReadAllBytes(scope.Path98);
            byte[] backup = File.ReadAllBytes(scope.Path98 + ".bak");
            Assert.That(slots.ReadPreview(98, Ordinary).Snapshot.CompletionSave, Is.False,
                "The older full checkpoint remains a valid ordinary backup.");
            SaveManager.SaveSlotCardData card = saves.GetSlotCardData(98);
            Assert.That(card.Readable && card.CompletionSave, Is.True);
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(saves.TryLoadSlot(98, card.Revision, () => Assert.Fail("Protected completion cannot start normal restore."), out bool changed), Is.False);
            Assert.That(changed, Is.False);
            Assert.That(saves.TryLoadSlot(98, stale, () => Assert.Fail("A stale ordinary card cannot load its backup."), out changed), Is.False);
            Assert.That(changed, Is.True);
            Assert.That(saves.TryDeleteSlot(98, card.Revision, out var deleted), Is.False);
            Assert.That(deleted, Is.EqualTo(SaveSlotStore.DeleteOutcome.ProtectedCompletion));
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
            menu.ShowMenu();
            menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, 9);
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Delete);
            Call(menu, "DeleteSlot", 98, stale);
            yield return WaitForSaveRows();
            Assert.That(View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98").interactable, Is.False,
                "A stale delete action must return to the protected row rather than offer a new confirmation.");
            Assert.That(File.ReadAllBytes(scope.Path98), Is.EqualTo(primary));
            Assert.That(File.ReadAllBytes(scope.Path98 + ".bak"), Is.EqualTo(backup));
            menu.HideMenu();
        }
    }
}
#endif
