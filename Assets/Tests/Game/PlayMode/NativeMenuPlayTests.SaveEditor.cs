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
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {

        private static IEnumerator EditorTask(Task task, bool invalid = false)
        {
            yield return Wait(() => task.IsCompleted, "save editor operation");
            if (invalid)
                Assert.That(task.Exception?.GetBaseException(), Is.TypeOf<InvalidDataException>());
            else
                task.GetAwaiter().GetResult();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveListKeepsFailedValidationUntilUnavailableBackupIsReplaced()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            snapshot.Money = 123;
            Assert.That(store.Write(0, snapshot, _ => true), Is.True);
            snapshot.Money = 456;
            snapshot.NativeType17Semantics = false; // Only rejected by full validation.
            Assert.That(store.Write(99, snapshot, _ => true), Is.True);
            string backup = store.GetSlotPath(99) + ".bak";
            using (var file = File.Create(backup))
                file.SetLength(SaveSlotStore.MaximumFileBytes + 1);

            var read = saves.ReadListCardAsync(99, default, false);
            yield return EditorTask(read);
            var card = saves.ResolveListCard(99, read.Result, false);
            Assert.That(card.Readable, Is.True);
            Assert.That(saves.TryLoadSlot(99, card.Revision.ForSelection(false), null, out bool changed), Is.False);
            Assert.That(changed, Is.True);

            read = saves.ReadListCardAsync(99, default, false);
            yield return EditorTask(read);
            Assert.That(saves.ResolveListCard(99, read.Result, false).Readable, Is.False);

            File.Copy(store.GetSlotPath(0), backup, overwrite: true);
            read = saves.ReadListCardAsync(99, default, false);
            yield return EditorTask(read);
            var recovered = saves.ResolveListCard(99, read.Result, false);
            Assert.That(recovered.Readable, Is.True);
            Assert.That(recovered.RecoveredBackup, Is.True);
            Assert.That(recovered.Money, Is.EqualTo(123));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveRetryRestoresBackupToContinueAfterSuccessfulLoad()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            string path = store.GetSlotPath(99);
            File.Move(path, path + ".bak");
            var card = saves.GetSlotCardData(99);
            var selection = card.Revision.ForSelection(true);
            store.RecordRestoreFailure(99, selection, backupFailed: true);
            Assert.That(store.ReadListPreview(99, null, forContinue: true).Entry, Is.Null);

            Pal3.Instance.Execute(new InventoryAddMoneyCommand(3));
            Assert.That(saves.TryLoadSlot(99, selection, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "manual backup retry");
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(card.Money));
            Assert.That(store.ReadListPreview(99, null, forContinue: true).Backup, Is.True);
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveMixedSlotRefreshesCompletionBackupAfterOrdinaryReadIsRejected()
        {
            yield return BootAndEnter();
            const int slot = SaveManager.CompletionSaveSlotIndex;
            using var files = new SceneStorageSlotScope(manualSlot: slot);
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            snapshot.CompletionSave = true;
            Assert.That(store.Write(slot, snapshot, _ => true), Is.True);
            snapshot.CompletionSave = false;
            snapshot.NativeType17Semantics = false;
            Assert.That(store.Write(slot, snapshot, _ => true), Is.True);

            var deletable = saves.ListDeletableSlotsAsync();
            yield return EditorTask(deletable);
            Assert.That(deletable.Result, Does.Not.Contain(slot));

            foreach (bool editor in new[] { false, true })
            {
                if (editor)
                    File.SetLastWriteTimeUtc(store.GetSlotPath(slot), DateTime.UtcNow.AddMinutes(-1));
                var read = saves.ReadListCardAsync(slot, default, false);
                yield return EditorTask(read);
                var card = saves.ResolveListCard(slot, read.Result, false);
                Assert.That(card.Readable && !card.CompletionSave && !card.RecoveredBackup, Is.True);
                var selection = card.Revision.ForSelection(false);
                if (editor)
                    yield return EditorTask(saves.OpenEditorSlotAsync(slot, selection, () => true), invalid: true);
                else
                    Assert.That(saves.TryLoadSlot(slot, selection, () => { }, out _), Is.False);

                read = saves.ReadListCardAsync(slot, default, false);
                yield return EditorTask(read);
                var completion = saves.ResolveListCard(slot, read.Result, false);
                Assert.That(completion.CompletionSave, Is.True);
                Assert.That(completion.RecoveredBackup, Is.True);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveEditorOpensOrdinaryBackupBehindInvalidInheritance()
        {
            yield return BootAndEnter();
            const int slot = SaveManager.CompletionSaveSlotIndex;
            using var files = new SceneStorageSlotScope(manualSlot: slot);
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(store.Write(slot, snapshot, _ => true), Is.True);
            snapshot.CompletionSave = true;
            snapshot.Items[123456] = 1;
            Assert.That(store.Write(slot, snapshot, _ => true), Is.True);

            var read = saves.ReadListCardAsync(slot, default, false);
            yield return EditorTask(read);
            var card = saves.ResolveListCard(slot, read.Result, false);
            Assert.That(card.RecoveredBackup, Is.True);
            var opened = saves.OpenEditorSlotAsync(slot, card.Revision.ForSelection(true), () => true);
            yield return EditorTask(opened);
            Assert.That(opened.Result.CompletionSave, Is.False);
            Assert.That(opened.Result.Items.ContainsKey(123456), Is.False);
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveEditorReadsEitherValidSourceWithoutOverwritingTheSlot()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            string path = store.GetSlotPath(99);
            foreach (bool backup in new[] { false, true })
            {
                if (backup)
                    File.Move(path, path + ".bak");
                string unavailable = backup ? path : path + ".bak";
                using (var file = File.Create(unavailable))
                    file.SetLength(SaveSlotStore.MaximumFileBytes + 1);

                var card = saves.GetSlotCardData(99);
                Assert.That(card.RecoveredBackup, Is.EqualTo(backup));
                var selected = card.Revision.ForSelection(card.RecoveredBackup);
                var opened = saves.OpenEditorSlotAsync(99, selected, () => true);
                yield return EditorTask(opened);
                Assert.That(opened.Result, Is.Not.Null);
                Assert.That(store.PublishEditorCopy(99, opened.Result), Is.False);

                File.Delete(unavailable);
                yield return EditorTask(saves.OpenEditorSlotAsync(99, selected, () => true), invalid: true);
            }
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
            Assert.That(copy.Battle.CollectedCorpses, Is.Empty, "Adding items must not unlock the corpse catalogue on load.");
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

        private static UnityEngine.Vector2 SignaturePoint(object screen)
        {
            var signature = ((UI.Title.TitleLogo)Field(screen, "_logo")).Signature;
            var point = signature.worldBound.center * (UnityEngine.Screen.height / signature.panel.visualTree.worldBound.height);
            return new UnityEngine.Vector2(point.x, UnityEngine.Screen.height - point.y);
        }

    }
}
