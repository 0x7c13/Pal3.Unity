// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using State;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private static bool EditorSourcesVisible() => View().Content.GetComponentsInChildren<NativeMenuControl>()
            .Any(control => control.Label == "打开 .arc / .save 文件");

        private static IEnumerator EditorSourcesReady() =>
            Wait(() => EditorSourcesVisible() && View().IsParentInteractive(), "save editor sources");

        private static IEnumerator EditorTask(Task task, bool invalid = false)
        {
            yield return Wait(() => task.IsCompleted, "save editor operation");
            if (invalid)
                Assert.That(task.Exception?.GetBaseException(), Is.TypeOf<InvalidDataException>());
            else
                task.GetAwaiter().GetResult();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveEditorDrainsAutoSaveBeforeListingAndOpeningSlots()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            string path = store.GetSlotPath(99);
            File.Move(path, path + ".bak");
            File.SetLastWriteTimeUtc(path + ".bak", DateTime.UtcNow.AddDays(-1));

            Assert.That((bool)Call(saves, "TryAutoSave"), Is.True);
            var listing = saves.ListEditorSlotsAsync();
            Assert.That(Field(saves, "_autoSave"), Is.Null, "Finish validation before dispatching the scan.");
            yield return EditorTask(listing);
            Assert.That(listing.Result.Where(slot => slot is 0 or 99), Is.EqualTo(new[] { 0, 99 }));

            // Fill the other slots so the next publication replaces the selected save.
            foreach (int slot in SaveSlotStore.AutoSaveSlots.Skip(1))
                File.Copy(store.GetSlotPath(0), store.GetSlotPath(slot));
            var previous = saves.GetSlotCardData(0).Revision;
            Pal3.Instance.Execute(new InventoryAddMoneyCommand(3));
            Assert.That((bool)Call(saves, "TryAutoSave"), Is.True);
            var stale = saves.OpenEditorSlotAsync(0, previous, () => true);
            Assert.That(Field(saves, "_autoSave"), Is.Null);
            yield return EditorTask(stale, invalid: true);
        }

#if PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SaveEditorRejectsTheOriginalCompletionFileBeforeCreatingADraft()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            var paths = fixture.Stage("others/游戏存档/PAL3A/save/pal3a98.arc");
            byte[] original = File.ReadAllBytes(paths.Single());
            Assert.That(saves.ParseOriginalCompletion(original), Is.Not.Null);
            yield return EditorTask(saves.OpenEditorDocumentAsync(original, null, "PAL3A98.ARC", () => true), invalid: true);
            var request = fixture.Queue(OriginalDocumentKind.Save);
            menu.ShowMenu();
            Call(menu, "OpenSaveEditor");
            yield return EditorSourcesReady();
            yield return Activate(ButtonFor("打开 .arc / .save 文件"), "touch");
            yield return OriginalDocumentsPressFiles(fixture);
            request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, paths);
            yield return OriginalDocumentsReleased(request);
            yield return Wait(() => View().Title == "无法编辑存档", "reject completion archive");
            Assert.That(Field(menu, "_editDraft"), Is.Null);
            Assert.That(fixture.ManualSlots(), Is.Empty);
            Assert.That(File.ReadAllBytes(paths.Single()), Is.EqualTo(original));
            AssertQaAudioMuted();
        }
#endif

#if PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator SaveEditorUsesJournalFlagsWhenScriptHistoryDiffers()
        {
            yield return BootAndEnter();
            using var fixture = new OriginalDocumentsFixture();
            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            var tasks = Get<GameSystems.Task.TaskManager>();
            tasks.RestoreTasks(Array.Empty<string>(), Array.Empty<string>());
            tasks.Execute(new TaskOpenCommand("022"));
            tasks.Execute(new TaskOpenCommand("023"));
            tasks.Execute(new TaskCompleteCommand("023"));
            tasks.SelectTask("023");
            Assert.That(tasks.IsCompleted("023"), Is.False);
            var source = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(source.CompletedTasks, Does.Contain("023"));
            menu.ShowMenu();
            Call(menu, "OpenSaveEditor");
            yield return EditorSourcesReady();
            Func<Func<bool>, Task<GameSaveSnapshot>> read = _ => Task.FromResult(source);
            Call(menu, "StartEditorDraft", "任务簿", read, false);
            yield return Wait(() => Field(menu, "_editDraft") != null, "task editor");
            (string Label, string Value, Action Action, int Item) Row(string prefix) =>
                ((System.Collections.Generic.List<(string Label, string Value, Action Action, int Item)>)Field(menu, "_editRows"))
                .Single(row => row.Label.StartsWith(prefix, StringComparison.Ordinal));
            Row("五灵轮与称号").Action();
            Row("任务记录").Action();
            Assert.That(Row("023 ").Value, Is.EqualTo("进行中"));
            Assert.That(Row("022 ").Value, Is.EqualTo("曾开启"));
            Row("023 ").Action();
            Row("已完成").Action();
            Assert.That(Row("023 ").Value, Is.EqualTo("已完成"));
            var draft = (SaveEditorDraft)Field(menu, "_editDraft");
            Assert.That(draft.Save.CompletedTaskSlots, Is.EqualTo(new[] { "023" }));
            Assert.That(tasks.IsCompleted("023"), Is.False);
            var written = saves.WriteEditorCopyAsync(1, draft.Save, () => true);
            yield return EditorTask(written);
            Assert.That(written.Result, Is.True);
            Assert.That(saves.TryLoadSlot(1, saves.GetSlotCardData(1).Revision, menu.HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "edited journal");
            Assert.That(tasks.IsCompleted("023"), Is.True);
            Assert.That(tasks.GetOpenedTaskIds(), Does.Contain("022"));
            Assert.That(tasks.SelectedTaskId, Is.EqualTo("023"));
            AssertQaAudioMuted();
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SaveEditorExternalPickerOnlyPublishesOnConfirmationAndReloadsCopy()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var inventory = Get<InventoryManager>();
            int liveMoney = inventory.GetTotalMoney();
            string[] pair = fixture.Stage(OriginalDocumentsArc, OriginalDocumentsImage);
            var request = fixture.Queue(OriginalDocumentKind.Save);
            menu.ShowMenu();
            Call(menu, "OpenSaveEditor");
            yield return EditorSourcesReady();
            yield return Activate(ButtonFor("打开 .arc / .save 文件"), "touch");
            yield return OriginalDocumentsPressFiles(fixture);
            request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, pair);
            yield return OriginalDocumentsReleased(request);
            yield return Wait(() => Field(menu, "_editDraft") != null, "external archive draft");
            Assert.That(fixture.ManualSlots(), Is.Empty);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(liveMoney));
            yield return Activate(ButtonFor("金钱"), "pad");
            yield return Activate(ButtonFor("+10"), "touch");
            yield return Activate(ButtonFor("应用"), "mouse");
            yield return Activate(ButtonFor("另存副本"), "pad");
            yield return Wait(() => View().Title == "另存副本", "empty slot confirmed");
            Assert.That(fixture.ManualSlots(), Is.Empty);
            yield return Activate(ButtonFor("另存副本"), "pad");
            yield return Wait(() => View().Title == "已另存副本", "copy published");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(liveMoney));
            int slot = fixture.ManualSlots().Single();
            var card = saves.GetSlotCardData(slot);
            Assert.That(card.Money, Is.EqualTo(OriginalDocumentsMoney + 10));
            Assert.That(card.Screenshot, Is.EqualTo(File.ReadAllBytes(pair[1])));
            Assert.That(saves.TryLoadSlot(slot, card.Revision, menu.HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "reload edited archive");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(OriginalDocumentsMoney + 10));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SaveEditorRoundTripsEveryItemAndSkillForAllFiveActors()
        {
            yield return BootAndEnter();
            using var fixture = new OriginalDocumentsFixture();
            var saves = Get<SaveManager>();
            var resources = Get<GameResourceProvider>();
            var players = Get<PlayerProgressManager>();
            var draft = new SaveEditorDraft((GameSaveSnapshot)Call(saves, "CaptureSnapshot"), players);
            var items = resources.GetGameItemInfos().Where(pair => pair.Key > 0).ToArray();
            var skills = resources.GetSkillInfos().Where(pair => pair.Key > 0).ToArray();
            Assert.That(items, Is.Not.Empty);
            Assert.That(skills, Is.Not.Empty);
            Debug.Log($"Save editor database: {items.Length} items, {skills.Length} skills");
            foreach (var item in items)
                draft.SetQuantity(item.Key, 99);
            for (int actor = 0; actor < 5; actor++)
            {
                draft.SetLevel(actor, 100);
                foreach (var skill in skills)
                    draft.MasterSkill(actor, skill.Key, skill.Value);
                foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
                {
                    int id = items.Select(p => p.Key).FirstOrDefault(item => players.CanEquip(actor, slot, item));
                    draft.SetEquipment(actor, slot, id);
                }
            }
            draft.SetCurrentMapRevealed(true);
            var written = saves.WriteEditorCopyAsync(1, draft.Save, () => true);
            yield return EditorTask(written);
            Assert.That(written.Result, Is.True);
            var opened = saves.OpenEditorSlotAsync(1, saves.GetSlotCardData(1).Revision, () => true);
            yield return EditorTask(opened);
            var copy = opened.Result;
            Assert.That(copy.Minimap.VisitedScenes, Does.Contain(copy.Minimap.CurrentScene));
            Assert.That(copy.Items.Count, Is.EqualTo(items.Length));
            Assert.That(copy.Items.Values.All(count => count == 99), Is.True);
            for (int actor = 0; actor < 5; actor++)
            {
                var progress = copy.Progress[actor];
                Assert.That(progress.Level, Is.EqualTo(100));
                Assert.That(progress.Equipment, Is.EqualTo(draft.Preview(actor).Equipment));
                Assert.That(progress.SkillUses.Count, Is.EqualTo(skills.Length));
                Assert.That(progress.BattleSkills.Count, Is.EqualTo(skills.Length));
                Assert.That(progress.BattleSkills.Values.All(s => s.Level == 4 && s.Mastered &&
                    s.Uses == SaveEditorDraft.MaximumUses && progress.SkillUses[s.Id] == s.Uses), Is.True);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SaveEditorCopiesBothFormatsAndPreservesTheRunningGame()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            var players = Get<PlayerProgressManager>();
            int money = Get<InventoryManager>().GetTotalMoney();
#if PAL3
            const string fixture = "others/游戏存档/PAL3/save/pal26.arc";
#elif PAL3A
            const string fixture = "others/游戏存档/PAL3A/save/pal3a04.arc";
#endif
            string path = Path.GetFullPath(Path.Combine(resources.DataRoot, "..", "..", fixture));
            if (!File.Exists(path))
                Assert.Ignore("Requires the original archive fixture.");
            byte[] original = File.ReadAllBytes(path);
            var read = saves.OpenEditorDocumentAsync(original, null, Path.GetFileName(path), () => true);
            yield return EditorTask(read);
            var save = read.Result;
            Assert.That(save.OriginalArchiveSha256, Is.Null);
            var draft = new SaveEditorDraft(save, players);
            int oldMoney = draft.Save.Money;
            int worldCount = save.World.Count;
            int target = Enumerable.Range(1, 99).First(i => SaveManager.IsManualSaveSlot(i) && !saves.SaveSlotExists(i));
            int weapon = resources.GetGameItemInfos().Keys.First(id => players.CanEquip(0, EquipmentSlot.Weapon, id));
            var spells = resources.GetSkillInfos();
            int spell = spells.Keys.First(id => spells[id].Type == SkillType.DamageMagic &&
                spells[id].ApplicableActors.Contains((PlayerActorId)0));
            var before = players.GetLevel(0);
            draft.Change("Edit", () =>
            {
                draft.SetLevel(0, 73);
                draft.SetSkill(0, spell, spells[spell], 150, 4);
                draft.SetQuantity(weapon, 12);
                draft.SetEquipment(0, EquipmentSlot.Weapon, weapon);
                draft.Save.Money = 888888;
            });
            Assert.That(draft.Maximum(0).Length, Is.EqualTo(12));
            Assert.That(players.GetLevel(0), Is.EqualTo(before));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
            IEnumerator Write(int slot, bool expected)
            {
                var written = saves.WriteEditorCopyAsync(slot, draft.Save, () => true);
                yield return EditorTask(written);
                Assert.That(written.Result, Is.EqualTo(expected));
            }
            yield return Write(0, false);
#if PAL3A
            yield return Write(98, false);
#endif
            yield return Write(target, true);
            try
            {
                byte[] copy = File.ReadAllBytes(store.GetSlotPath(target));
                draft.Undo();
                Assert.That(draft.Save.Money, Is.EqualTo(oldMoney));
                yield return Write(target, false);
                Assert.That(File.ReadAllBytes(store.GetSlotPath(target)), Is.EqualTo(copy));
                var card = saves.GetSlotCardData(target);
                var edited = saves.OpenEditorSlotAsync(target, card.Revision, () => true);
                yield return EditorTask(edited);
                var imported = saves.OpenEditorDocumentAsync(copy, null, "copy.save", () => true);
                yield return EditorTask(imported);
                foreach (var reopened in new[] { edited.Result, imported.Result })
                {
                    Assert.That(reopened.Money, Is.EqualTo(888888));
                    Assert.That(reopened.Items[weapon], Is.EqualTo(12));
                    Assert.That(reopened.Progress[0].Equipment[0], Is.EqualTo(weapon));
                    Assert.That(reopened.Progress[0].Level, Is.EqualTo(73));
                    Assert.That(reopened.Progress[0].SkillUses[spell], Is.EqualTo(150));
                    Assert.That(reopened.Progress[0].BattleSkills[spell].Mastered, Is.True);
                    Assert.That(reopened.World.Count, Is.EqualTo(worldCount));
                }
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
                string backup = store.GetSlotPath(target) + ".bak";
                File.Copy(store.GetSlotPath(target), backup);
                try
                {
                    var pair = saves.GetSlotCardData(target).Revision;
                    yield return EditorTask(saves.OpenEditorSlotAsync(target, pair.ForSelection(true), () => true), invalid: true);
                    copy[^1] ^= 1;
                    File.WriteAllBytes(store.GetSlotPath(target), copy);
                    var recovered = saves.GetSlotCardData(target);
                    Assert.That(recovered.RecoveredBackup, Is.True);
                    var fallback = saves.OpenEditorSlotAsync(target, recovered.Revision.ForSelection(true), () => true);
                    yield return EditorTask(fallback);
                    Assert.That(fallback.Result.Money, Is.EqualTo(888888));
                    yield return Write(target, false);
                }
                finally
                {
                    File.Delete(backup);
                }
                yield return EditorTask(saves.OpenEditorDocumentAsync(copy, null, "copy.save", () => true), invalid: true);
                yield return EditorTask(saves.OpenEditorSlotAsync(target, card.Revision, () => true), invalid: true);
            }
            finally
            {
                File.Delete(store.GetSlotPath(target));
            }
        }

        private static RectTransform TitleLogo() =>
            (RectTransform)View().Content.GetComponentInChildren<NativeTitleSaveEditor>().transform;

        private static IEnumerator TapLogo(string input, int count)
        {
            var logo = TitleLogo();
            for (int i = 0; i < count; i++)
            {
                Assert.That(View().Title, Is.EqualTo("标题"));
                yield return ActivatePointer(logo, input);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SaveEditorLogoNeedsThirteenTapsAndDoesNotAddANavigationTarget()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            var clock = menu.EditorInputClock;
            double now = 0;
            menu.EditorInputClock = () => now;
            try
            {
                Assert.That(TitleLogo().GetComponent<Selectable>(), Is.Null);
                Assert.That(View().Selectables.Count, Is.EqualTo(6));
                yield return TapLogo("mouse", 2);
                yield return new WaitForSecondsRealtime(3.15f);
                yield return TapLogo("mouse", 10);
                var glint = TitleLogo().Find("Sword glint").GetComponent<Graphic>();
                Assert.That(glint.enabled, Is.False);
                yield return TapLogo("mouse", 1);
                Assert.That(glint.enabled, Is.True);
                yield return TapLogo("mouse", 1);
                Assert.That(View().Title, Is.EqualTo("标题"));
                Assert.That(glint.enabled, Is.True);
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES")))
                {
                    yield return new WaitForSecondsRealtime(.1f);
                    Capture(View(), "SaveEditor-Glint", overlayOnly: true);
                }
                yield return TapLogo("mouse", 1);
                Assert.That(View().Title, Is.EqualTo("逆天改命"));
                Assert.That(NativeLabel("Motto"), Is.EqualTo("天命可违，因果自负。"));
                Assert.That(View().IsParentInteractive(), Is.False);
                yield return null;
                now = 1;
                yield return EditorSourcesReady();
                AssertVisibleControlsFit(View(), "Save editor sources");
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES")))
                    Capture(View(), "SaveEditor-Sources", overlayOnly: true);
                yield return Activate(ButtonFor("关闭选项"), "touch");
                yield return TapLogo("touch", 12);
                yield return Activate(ButtonFor("离开游戏"), "touch");
                yield return Activate(ButtonFor("取消"), "touch");
                yield return TapLogo("touch", 12);
                Assert.That(View().Title, Is.EqualTo("标题"));
                yield return TapLogo("touch", 1);
                Assert.That(View().Title, Is.EqualTo("逆天改命"));
                yield return Wait(EditorSourcesVisible, "list drawn during input guard");
                var close = ButtonFor("关闭选项");
                Assert.That(close.IsInteractable(), Is.False);
                Canvas.ForceUpdateCanvases();
                var rect = (RectTransform)close.transform;
                Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
                void Touch(UnityEngine.InputSystem.TouchPhase phase) =>
                    InputSystem.QueueStateEvent(Touchscreen.current, new TouchState { touchId = 1, phase = phase, position = point });

                // An extra tap and a press held past the guard must both be discarded.
                Touch(UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                Touch(UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;
                Assert.That(close.IsInteractable(), Is.False);
                now = 1.999;
                Touch(UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                yield return null;
                Assert.That(close.IsInteractable(), Is.False, "still guarded after 999 ms");
                now = 2;
                yield return EditorSourcesReady();
                Touch(UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;
                yield return null;
                Assert.That(View().Title, Is.EqualTo("逆天改命"));
                Assert.That(close.IsInteractable(), Is.True);
                Assert.That(View().Content.GetComponent<CanvasGroup>(), Is.Null);
                yield return Activate(close, "mouse");
                Assert.That(View().Title, Is.EqualTo("标题"));
            }
            finally
            {
                menu.EditorInputClock = clock;
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SaveEditorRequiresBothShouldersOnOnePadForSevenContinuousSeconds()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            var first = CreateTestDevice<Gamepad>();
            var second = CreateTestDevice<Gamepad>();
            var left = new GamepadState().WithButton(GamepadButton.LeftShoulder);
            var right = new GamepadState().WithButton(GamepadButton.RightShoulder);
            var both = new GamepadState().WithButton(GamepadButton.LeftShoulder).WithButton(GamepadButton.RightShoulder);
            var clock = menu.EditorInputClock;
            double now = 0;
            menu.EditorInputClock = () => now;
            try
            {
                var gesture = TitleLogo().GetComponent<NativeTitleSaveEditor>();
                InputSystem.QueueStateEvent(first, left);
                InputSystem.QueueStateEvent(second, right);
                yield return null;
                yield return null;
                Assert.That(Field(gesture, "_holding"), Is.Null);
                InputSystem.QueueStateEvent(first, both);
                yield return null;
                yield return null;
                Assert.That(Field(gesture, "_holding"), Is.SameAs(first));
                InputSystem.QueueStateEvent(first, left);
                yield return null;
                yield return null;
                Assert.That(Field(gesture, "_holding"), Is.Null);
                InputSystem.QueueStateEvent(first, both);
                yield return Wait(() => Field(gesture, "_holding") != null, "shoulder hold restarted");
                double started = (double)Field(gesture, "_started");
                yield return Wait(() => View().Title == "逆天改命", "shoulder hold unlock");
                Assert.That(Time.unscaledTimeAsDouble - started, Is.GreaterThanOrEqualTo(7));
                yield return Wait(EditorSourcesVisible, "controller guard on the loaded list");
                Assert.That(View().IsParentInteractive(), Is.False);
                InputSystem.QueueStateEvent(first, both.WithButton(GamepadButton.East));
                yield return null;
                InputSystem.QueueStateEvent(first, both);
                yield return null;
                Assert.That(EditorSourcesVisible(), Is.True);
                InputSystem.QueueStateEvent(first, both.WithButton(GamepadButton.South));
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null);
                now = 1;
                yield return EditorSourcesReady();
                InputSystem.QueueStateEvent(first, both);
                yield return null;
                Assert.That(EditorSourcesVisible(), Is.True);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(EventSystem.current.firstSelectedGameObject));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.Not.Null);
                yield return Activate(ButtonFor("关闭选项"), "mouse");
                Assert.That(View().Title, Is.EqualTo("标题"));
                Assert.That(Field(TitleLogo().GetComponent<NativeTitleSaveEditor>(), "_holding"), Is.Null);
            }
            finally
            {
                menu.EditorInputClock = clock;
                InputSystem.RemoveDevice(first);
                InputSystem.RemoveDevice(second);
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SaveEditorAcceptsEarlySelectionAndCancelsPendingReads()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var readers = (SemaphoreSlim)Field(saves, "_listReaders");
            int slot = Enumerable.Range(1, 99).First(i => SaveManager.IsManualSaveSlot(i) && !saves.SaveSlotExists(i));
            menu.ShowMenu();
            Assert.That(saves.SaveGameStateToSlot(slot), Is.True);
            int held = 0;
            try
            {
                while (readers.Wait(0))
                    held++;
                Assert.That(held, Is.GreaterThan(0));
                Call(menu, "OpenSaveEditor");
                yield return EditorSourcesReady();
                yield return Activate(ButtonFor($"存档 {slot:00}"), "touch");
                Assert.That(View().Title, Is.EqualTo("打开存档"));
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Wait(EditorSourcesVisible, "return to sources without a second guard");
                Assert.That(View().IsParentInteractive(), Is.True);
                Assert.That(Field(menu, "_editDraft"), Is.Null);
                yield return Activate(ButtonFor($"存档 {slot:00}"), "pad");
                Assert.That(View().Title, Is.EqualTo("打开存档"));
                readers.Release(held);
                held = 0;
                yield return Wait(() => Field(menu, "_editDraft") != null, "queued selection");
                Assert.That(View().Title, Is.EqualTo("逆天改命"));
                AssertQaAudioMuted();
            }
            finally
            {
                if (held > 0)
                    readers.Release(held);
                File.Delete(((SaveSlotStore)Field(saves, "_slots")).GetSlotPath(slot));
            }
        }

        private static IEnumerator CheckEditorSlotInputGuard(MainMenu menu, int slot)
        {
            var clock = menu.EditorInputClock;
            double now = 0;
            menu.EditorInputClock = () => now;
            try
            {
                yield return TapLogo("touch", 13);
                yield return Wait(EditorSourcesVisible, "slot visible during the guard");
                var row = ButtonFor($"存档 {slot:00}");
                yield return null;
                now = 0.25;
                yield return null;
                yield return null;
                var viewport = View().Viewport.gameObject;
                void Notify(string message, bool value) =>
                    viewport.SendMessage(message, value, SendMessageOptions.DontRequireReceiver);
                Notify("OnApplicationFocus", false);
                Notify("OnApplicationPause", true);
                now += 5;
                Notify("OnApplicationPause", false);
                yield return null;
                yield return null;
                Assert.That(row.IsInteractable(), Is.False, "still unfocused after resume");
                now += 5;
                Notify("OnApplicationFocus", true);
                yield return null;
                yield return null;
                Assert.That(row.IsInteractable(), Is.False, "background time must not consume the guard");
                foreach (var key in new[] { Key.Enter, Key.Escape })
                {
                    InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(key));
                    yield return null;
                    InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
                    yield return null;
                    Assert.That(EditorSourcesVisible(), Is.True, $"ignored {key}");
                }

                Canvas.ForceUpdateCanvases();
                var rect = (RectTransform)row.transform;
                Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
                var mouse = Mouse.current;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point + Vector2.one });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
                Assert.That(row.IsInteractable(), Is.False);
                now = 11;
                yield return null;
                yield return null;
                Assert.That(row.IsInteractable(), Is.True);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                yield return null;
                Assert.That(EditorSourcesVisible(), Is.True, "releasing the guarded press must not open the slot");
                Assert.That(Field(menu, "_editDraft"), Is.Null);
            }
            finally
            {
                menu.EditorInputClock = clock;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SaveEditorNavigatesWithPointerTouchKeyboardAndGamepad()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            int slot = Enumerable.Range(1, 99).First(i => SaveManager.IsManualSaveSlot(i) && !saves.SaveSlotExists(i));
            menu.ShowMenu();
            Assert.That(saves.SaveGameStateToSlot(slot), Is.True);
            try
            {
                Call(menu, "ShowNativeSettings");
                yield return null;
                yield return Activate(ButtonFor("数据与存档"), "mouse");
                Assert.That(View().Selectables.Any(control => control.name.Contains("存档修改器") || control.name.Contains("逆天改命")), Is.False);
                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                yield return null;
                yield return CheckEditorSlotInputGuard(menu, slot);
                yield return Activate(ButtonFor($"存档 {slot:00}"), "pad");
                yield return Wait(() => Field(menu, "_editDraft") != null, "local slot draft");
                Assert.That(View().Title, Is.EqualTo("逆天改命"));
                var draft = (SaveEditorDraft)Field(menu, "_editDraft");
                Assert.That(draft, Is.Not.Null);
                int original = draft.Save.Money;
                void CheckPage(string name)
                {
                    Canvas.ForceUpdateCanvases();
                    AssertVisibleControlsFit(View(), name);
                    if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES")))
                        Capture(View(), "SaveEditor-" + name, overlayOnly: true);
                }
                CheckPage("Home");
                yield return Activate(ButtonFor("金钱"), "pad");
                CheckPage("Number");
                InputSystem.QueueTextEvent(Keyboard.current, '8');
                InputSystem.QueueTextEvent(Keyboard.current, '6');
                yield return null;
                yield return Activate(ButtonFor("5"), "touch");
                yield return Activate(ButtonFor("应用"), "pad");
                Assert.That(draft.Save.Money, Is.EqualTo(865));
                Assert.That(NativeLabel("Money"), Is.EqualTo("865"));
                yield return Activate(ButtonFor("撤销"), "mouse");
                Assert.That(draft.Save.Money, Is.EqualTo(original));
                yield return Activate(ButtonFor("快捷修改"), "pad");
                yield return Activate(ButtonFor("金钱补至百万"), "pad");
                yield return Activate(ButtonFor("确认修改"), "touch");
                yield return Activate(ButtonFor("金钱补至百万"), "pad");
                Assert.That(View().Title, Is.EqualTo("无需修改"));
                Assert.That(draft.Changes.Count, Is.EqualTo(1));
                yield return Activate(ButtonFor("确定"), "pad");
                yield return Activate(ButtonFor("撤销"), "pad");
                Assert.That(draft.Save.Money, Is.EqualTo(original));
                Assert.That(draft.Changes, Is.Empty);
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("物品"), "pad");
                yield return Activate(ButtonFor("全部物品"), "pad");
                yield return Wait(() => ((IList)Field(View(), "_pendingThumbnails")).Count == 0, "paged thumbnails");
                Assert.That(View().Content.GetComponentsInChildren<RawImage>()
                    .Any(image => image.name.StartsWith("Item ") && image.enabled && image.texture != null), Is.True);
                CheckPage("Items");
                yield return Activate(ButtonFor("查找名称 / 编号"), "pad");
                foreach (char digit in "6201")
                    InputSystem.QueueTextEvent(Keyboard.current, digit);
                yield return null;
                yield return Activate(ButtonFor("查找"), "pad");
                int initialItems = draft.Save.Items.Count;
                yield return Activate(ButtonFor("批量修改"), "pad");
                yield return Activate(ButtonFor("应用"), "touch");
                yield return Activate(ButtonFor("确认修改"), "pad");
                Assert.That(draft.Save.Items.Count, Is.EqualTo(initialItems + 1));
                Assert.That(draft.Save.Items[6201], Is.EqualTo(99));
                yield return Activate(ButtonFor("撤销"), "mouse");
                string item = Get<GameResourceProvider>().GetGameItemInfos()[6201].Name + "  6201";
                yield return Activate(ButtonFor(item), "pad");
                yield return Activate(ButtonFor("最大"), "mouse");
                yield return Activate(ButtonFor("应用"), "touch");
                Assert.That(draft.Save.Items.ContainsKey(6201), Is.False);
                yield return Activate(ButtonFor("仍然修改"), "pad");
                Assert.That(draft.Save.Items[6201], Is.EqualTo(9999));
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("常用消耗品"), "pad");
                int beforeBatch = draft.Save.Items.Count;
                yield return Activate(ButtonFor("批量修改"), "pad");
                yield return Activate(ButtonFor("应用"), "touch");
                yield return Activate(ButtonFor("确认修改"), "pad");
                Assert.That(draft.Save.Items.Count, Is.GreaterThan(beforeBatch));
                Assert.That(draft.Save.Items[6201], Is.EqualTo(9999));
                yield return Activate(ButtonFor("撤销"), "pad");
                Assert.That(draft.Save.Items.Count, Is.EqualTo(beforeBatch));
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("仙术与特技"), "touch");
                yield return Activate(ButtonFor("未习得"), "pad");
                int currentActor = (int)Field(menu, "_editActor");
                var unknown = Get<GameResourceProvider>().GetSkillInfos().OrderBy(p => p.Key).First(p =>
                    p.Key > 0 && p.Value.Type is >= SkillType.Technique and <= SkillType.RecoverMagic &&
                    p.Value.ApplicableActors?.Contains((PlayerActorId)currentActor) == true &&
                    !draft.Preview(currentActor).SkillUses.ContainsKey(p.Key));
                yield return Activate(ButtonFor($"{unknown.Value.Name}  {unknown.Key}"), "pad");
                int historyCount = draft.Changes.Count;
                yield return Activate(ButtonFor("熟练等级"), "pad");
                yield return Activate(ButtonFor("最大"), "touch");
                yield return Activate(ButtonFor("原值"), "pad");
                Assert.That(NativeLabel("Input"), Is.EqualTo("0"));
                yield return Activate(ButtonFor("应用"), "pad");
                Assert.That(draft.Changes.Count, Is.EqualTo(historyCount));
                Assert.That(draft.Preview(currentActor).SkillUses.ContainsKey(unknown.Key), Is.False);
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("全部技能"), "pad");
                CheckPage("Skills");
                yield return Activate(ButtonFor("批量修改"), "pad");
                yield return Activate(ButtonFor("确认修改"), "pad");
                Assert.That(draft.Changes.Last(), Does.Contain(Get<PlayerProgressManager>().GetName((int)Field(menu, "_editActor"))));
                yield return Activate(ButtonFor("撤销"), "pad");
                var pad = Gamepad.current;
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.RightShoulder));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(NativeLabel("Page"), Does.StartWith("2 / "));
                int actor = (int)Field(menu, "_editActor");
                InputSystem.QueueStateEvent(pad, new GamepadState { rightTrigger = 1 });
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That((int)Field(menu, "_editActor"), Is.EqualTo((actor + 1) % 5));
                Assert.That(NativeLabel("Page"), Does.StartWith("1 / "));
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("角色属性"), "mouse");
                CheckPage("Stats");
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("队伍与好感"), "pad");
                yield return Activate(ButtonFor("自动战斗策略"), "touch");
                int selected = (int)Field(menu, "_editActor");
                yield return Activate(ButtonFor("自动战斗"), "pad");
                Assert.That(draft.Save.Battle.AiProfiles[selected] & 33, Is.EqualTo(33));
                CheckPage("Strategy");
                yield return Activate(ButtonFor("使用仙术"), "touch");
                yield return Activate(ButtonFor("改动记录"), "pad");
                CheckPage("History");
                Assert.That(draft.Changes.Last(), Does.Contain(Get<PlayerProgressManager>().GetName(selected)));
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("撤销"), "pad");
                yield return Activate(ButtonFor("撤销"), "pad");
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor(Get<PlayerProgressManager>().GetName(1) + "好感"), "touch");
                yield return Activate(ButtonFor("最大"), "touch");
                yield return Activate(ButtonFor("正负"), "touch");
                Assert.That(NativeLabel("Input"), Is.EqualTo("-999"));
                yield return Activate(ButtonFor("应用"), "pad");
                yield return Activate(ButtonFor("取消"), "pad");
                yield return Activate(ButtonFor("返回"), "pad");
#if PAL3
                yield return Activate(ButtonFor("魔剑与经营"), "pad");
                yield return Activate(ButtonFor("魔剑属性"), "pad");
                uint originalCharge = draft.Save.Battle.MagicSword.ChargeCoefficient;
                yield return Activate(ButtonFor("充能系数"), "pad");
                yield return Activate(ButtonFor("最大"), "touch");
                yield return Activate(ButtonFor("应用"), "pad");
                Assert.That(draft.Save.Battle.MagicSword.ChargeCoefficient, Is.EqualTo(originalCharge));
                yield return Activate(ButtonFor("仍然修改"), "pad");
                Assert.That(draft.Save.Battle.MagicSword.ChargeCoefficient, Is.EqualTo(uint.MaxValue));
                yield return Activate(ButtonFor("充能系数"), "pad");
                Assert.That(NativeLabel("Input"), Is.EqualTo("4294967295"));
                yield return Activate(ButtonFor("应用"), "pad");
                yield return Activate(ButtonFor("撤销"), "touch");
                Assert.That(draft.Save.Battle.MagicSword.ChargeCoefficient, Is.EqualTo(originalCharge));
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("返回"), "pad");
#elif PAL3A
                yield return Activate(ButtonFor("五灵轮与称号"), "pad");
                yield return Activate(ButtonFor("称号进度"), "touch");
                CheckPage("TitleProgress");
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("称号"), "pad");
                CheckPage("Titles");
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("合击记录"), "touch");
                for (int i = 1; i <= 10; i++)
                    yield return Activate(ButtonFor("合击 " + i), "touch");
                Assert.That(draft.Save.Items[6630], Is.EqualTo(1));
                yield return Activate(ButtonFor("撤销"), "pad");
                Assert.That(draft.Save.Items.ContainsKey(6630), Is.False);
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("返回"), "pad");
#endif
                yield return Activate(ButtonFor("世界与剧情"), "pad");
                CheckPage("World");
                yield return Activate(ButtonFor("当前小地图"), "touch");
                var originalMap = draft.Save.Minimap;
                yield return Activate(ButtonFor("全部探索"), "pad");
                Assert.That(draft.Save.Minimap.VisitedScenes, Does.Contain(draft.Save.Minimap.CurrentScene));
                yield return Activate(ButtonFor("撤销"), "touch");
                Assert.That(draft.Save.Minimap, Is.SameAs(originalMap));
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("返回"), "pad");
                yield return Activate(ButtonFor("取消"), "pad");
                Assert.That(draft.Save.Items[6201], Is.EqualTo(9999));
                Assert.That(saves.GetSlotCardData(slot).Money, Is.EqualTo(original));
            }
            finally
            {
                menu.HideMenu();
                File.Delete(store.GetSlotPath(slot));
            }
        }
    }
}
