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
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using Engine.Utilities;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Settings;
    using SimpleFileBrowser;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
#if PAL3A
    using GameSystems.Battle;
    using GameSystems.Favor;
    using GameSystems.Special;
#endif

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsKeepZhenwuBootsOnJingtianAndRejectOtherWearers()
        {
            yield return BootAndEnter();
            using var fixture = new OriginalDocumentsFixture();
            byte[] archive = File.ReadAllBytes(fixture.Stage(OriginalDocumentsArc).Single());
            var resources = Get<GameResourceProvider>();
            var progress = Get<PlayerProgressManager>();
            GameSaveSnapshot ReadArchive() => OriginalSaveImporter.Read(archive, resources, progress);
            const int boots = 83006;
            int shoeOffset = BitConverter.ToInt32(archive, 0x9C) + 0x20 + 0x354 + 2 * 12;
            GameSaveSnapshot original = ReadArchive();
            Assert.That(original.Items[boots], Is.EqualTo(1));
            Assert.That(progress.CanEquip(0, EquipmentSlot.Shoes, boots), Is.True);
            BitConverter.GetBytes(boots).CopyTo(archive, shoeOffset);
            GameSaveSnapshot imported = ReadArchive();
            Assert.That(imported.Progress[0].Equipment[(int)EquipmentSlot.Shoes], Is.EqualTo(boots));
            Assert.That(imported.Items[boots], Is.EqualTo(original.Items[boots]));

            // The next player record belongs to Xuejian, whose user flag is zero.
            byte[] other = (byte[])archive.Clone();
            BitConverter.GetBytes(boots).CopyTo(other, shoeOffset + 0x580);
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(other, resources, progress));
            BitConverter.GetBytes(6603).CopyTo(archive, shoeOffset);
            Assert.Throws<InvalidDataException>(() => ReadArchive());
            BitConverter.GetBytes(int.MaxValue).CopyTo(archive, shoeOffset);
            Assert.Throws<InvalidDataException>(() => ReadArchive());
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsFilesAppRestoresActualArchiveAndMatchingImageThenPublicSlotReloads()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            string[] pair = fixture.Stage(OriginalDocumentsArc, OriginalDocumentsImage);
            var request = fixture.Queue(OriginalDocumentKind.Save);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            Assert.That(Get<SaveManager>().CanLoadFromCurrentLocation, Is.True);
            yield return OriginalDocumentsPressFiles(fixture);
            Assert.That(OriginalDocumentsCanvas().interactable, Is.False);
            request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { pair[1], pair[0] });
            yield return OriginalDocumentsImported(fixture, request, 1, File.ReadAllBytes(pair[1]));
            var inventory = Get<InventoryManager>();
            inventory.Execute(new InventoryAddMoneyCommand(1));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(OriginalDocumentsMoney + 1));
            int slot = fixture.ManualSlots().Single();
            var saves = Get<SaveManager>();
            Assert.That(saves.TryLoadSlot(slot, saves.GetSlotCardData(slot).Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "Files App imported public slot reload");
            OriginalDocumentsAssertRawCheckpoint();
            Assert.That(saves.GetSlotCardData(slot).Screenshot, Is.EqualTo(File.ReadAllBytes(pair[1])));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsSharedSaveRestoresChangedProgressAndRetainsEmbeddedScreenshot()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            string[] pair = fixture.Stage(OriginalDocumentsArc, OriginalDocumentsImage);
            var request = fixture.Queue(OriginalDocumentKind.Save);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            yield return OriginalDocumentsPressFiles(fixture);
            request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, pair);
            yield return OriginalDocumentsImported(fixture, request, 1, File.ReadAllBytes(pair[1]));
            var saves = Get<SaveManager>();
            var inventory = Get<InventoryManager>();
            inventory.Execute(new InventoryAddMoneyCommand(17));
#if PAL3A
            using var permission = new MazeSavingScope(true);
#endif
            Assert.That(saves.SaveGameStateToSlot(2), Is.True);
            var store = new SaveSlotStore(Path.Combine(Application.persistentDataPath, "Saves"));
            string shared = Path.Combine(Path.GetDirectoryName(pair[0]), "friend.save");
            File.Copy(store.GetSlotPath(2), shared);
            byte[] embeddedImage = store.Read(2, _ => true).Snapshot.Screenshot;
            Assert.That(saves.TryDeleteSlot(2, saves.GetSlotCardData(2).Revision, out _), Is.True);
            inventory.Execute(new InventoryAddMoneyCommand(23));
            Assert.That(saves.TryImportOriginalSave(shared, () => { }), Is.True);
            yield return Wait(() => !saves.IsRestoring, "shared remake save restore");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(OriginalDocumentsMoney + 17));
            Assert.That(fixture.ManualSlots().Length, Is.EqualTo(2));
            Assert.That(saves.GetSlotCardData(2).Screenshot, Is.EqualTo(embeddedImage));
            Assert.That(saves.TryImportOriginalSave(shared, () => { }), Is.True);
            Assert.That(fixture.ManualSlots().Length, Is.EqualTo(2));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsSourceChoicesRetainSandboxPickerAndCancelRestoresTheirActualPage()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            foreach (OriginalDocumentStatus result in new[] { OriginalDocumentStatus.Cancelled, OriginalDocumentStatus.Failed })
            {
                var request = fixture.Queue(OriginalDocumentKind.Save);
                yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
                string page = View().Title;
                yield return OriginalDocumentsPressFiles(fixture);
                request.Result = new OriginalDocumentSelection(result, error: result == OriginalDocumentStatus.Failed ? "Controlled provider failure" : null);
                yield return OriginalDocumentsReleased(request);
                Assert.That(View().Title, Is.EqualTo(page));
                Assert.That(OriginalDocumentsCanvas().interactable, Is.True);
                Assert.That(fixture.ManualSlots(), Is.Empty);
            }
            var backRequest = fixture.Queue(OriginalDocumentKind.Save);
            string[] latePaths = fixture.Stage(OriginalDocumentsArc);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            yield return OriginalDocumentsPressFiles(fixture);
            Assert.That(OriginalDocumentsCanvas().interactable, Is.False);
            Assert.That(ButtonFor("返回").IsInteractable(), Is.True, "Only the external pending owner's Back escapes the disabled parent.");
            yield return Activate(ButtonFor("返回"), "touch");
            yield return OriginalDocumentsReleased(backRequest);
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            string afterBack = fixture.Fingerprint();
            backRequest.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, latePaths);
            yield return null;
            yield return null;
            Assert.That(fixture.Fingerprint(), Is.EqualTo(afterBack));
            fixture.NextOpen = _ => null;
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            int calls = fixture.Opens;
            yield return Activate(ButtonFor("文件 App"), "mouse");
            yield return Wait(() => fixture.Opens == calls + 1 && Field(Get<MainMenu>(), "_releaseOriginalSaveReadMenu") == null,
                "unavailable native picker releases the real source page");
            Assert.That(ButtonFor("游戏目录").IsInteractable(), Is.True);
            yield return Activate(ButtonFor("游戏目录"), "mouse");
            Assert.That(FileBrowser.IsOpen, Is.True);
            Assert.That(ButtonFor("返回").IsInteractable(), Is.False, "The old sandbox modal must keep its background source Back disabled.");
            object browser = OriginalDocumentsBrowser();
            yield return Activate(((Button[])Field(browser, "allButtons"))[1], "mouse");
            Assert.That(FileBrowser.IsOpen, Is.False);
            Assert.That(ButtonFor("文件 App").IsInteractable(), Is.True);
            string[] pair = fixture.Stage(OriginalDocumentsArc, OriginalDocumentsImage);
            yield return Activate(ButtonFor("游戏目录"), "mouse");
            yield return OriginalDocumentsChooseSandbox(pair[0]);
            yield return Wait(() => !Get<SaveManager>().IsRestoring && fixture.ManualSlots().Length == 1,
                "real game-directory picker restores the actual archive");
            OriginalDocumentsAssertRawCheckpoint();
            Assert.That(Get<SaveManager>().GetSlotCardData(fixture.ManualSlots().Single()).Screenshot, Is.EqualTo(File.ReadAllBytes(pair[1])));
            fixture.SetFactory(null); // actual desktop/default path must not require the iOS source page
            var menu = Get<MainMenu>();
            menu.ShowInitView();
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
            int oldOpens = fixture.Opens;
            Call(menu, "ShowOriginalSavePicker");
            yield return null;
            Assert.That(FileBrowser.IsOpen, Is.True);
            Assert.That(fixture.Opens, Is.EqualTo(oldOpens));
            yield return Activate(((Button[])Field(OriginalDocumentsBrowser(), "allButtons"))[1], "mouse");
            Assert.That(FileBrowser.IsOpen, Is.False);
            Assert.That(OriginalDocumentsCanvas().interactable, Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsCancelledLateDuplicateAndLostGenerationCannotPublishOrCloseNewOwner()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            string[] paths = fixture.Stage(OriginalDocumentsArc);
            var old = fixture.Queue(OriginalDocumentKind.Save);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            yield return OriginalDocumentsPressFiles(fixture);
            Get<MainMenu>().HideMenu();
            yield return OriginalDocumentsReleased(old);
            var current = fixture.Queue(OriginalDocumentKind.Save);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            yield return OriginalDocumentsPressFiles(fixture);
            object lease = Field(Get<MainMenu>(), "_releaseOriginalSaveReadMenu");
            old.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, paths); // files remain readable after fake release
            yield return null;
            yield return null;
            Assert.That(fixture.ManualSlots(), Is.Empty);
            Assert.That(Field(Get<MainMenu>(), "_releaseOriginalSaveReadMenu"), Is.SameAs(lease));
            Assert.That(OriginalDocumentsCanvas().interactable, Is.False);
            current.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, paths);
            yield return OriginalDocumentsImported(fixture, current, 1, null);
            Get<InventoryManager>().Execute(new InventoryAddMoneyCommand(1));
            old.Result = current.Result;
            yield return null;
            yield return null;
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(OriginalDocumentsMoney + 1));
            Assert.That(fixture.ManualSlots().Length, Is.EqualTo(1));

            var interrupted = fixture.Queue(OriginalDocumentKind.Save);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            yield return OriginalDocumentsPressFiles(fixture);
            int generation = Get<SaveManager>().OriginalImportGeneration;
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<SaveManager>().OriginalImportGeneration, Is.GreaterThan(generation));
            yield return OriginalDocumentsReleased(interrupted);
            string afterReset = fixture.Fingerprint();
            interrupted.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, paths);
            yield return null;
            yield return null;
            Assert.That(fixture.Fingerprint(), Is.EqualTo(afterReset));

            var reentrant = new OriginalDocumentsRequest();
            fixture.NextOpen = _ =>
            {
                Call(Get<MainMenu>(), "ShowNativeSettings"); // real NativeBegin invalidates the old source owner synchronously
                return reentrant;
            };
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            yield return Activate(ButtonFor("文件 App"), "mouse");
            yield return OriginalDocumentsReleased(reentrant);
            Assert.That(View().Title, Is.EqualTo("游戏设置"));
            Assert.That(OriginalDocumentsCanvas().interactable, Is.True);
            Assert.That(fixture.ManualSlots().Length, Is.EqualTo(1));
            var pollReentrant = fixture.Queue(OriginalDocumentKind.Save);
            pollReentrant.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, paths);
            pollReentrant.BeforePoll = () => Call(Get<MainMenu>(), "ShowNativeSettings");
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            yield return OriginalDocumentsPressFiles(fixture);
            yield return OriginalDocumentsReleased(pollReentrant);
            Assert.That(View().Title, Is.EqualTo("游戏设置"));
            Assert.That(OriginalDocumentsCanvas().interactable, Is.True);
            Assert.That(fixture.ManualSlots().Length, Is.EqualTo(1));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsRejectsSelectionsBeforeImportAndKeepsOptionalImageOptional()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            string[] pair = fixture.Stage(OriginalDocumentsArc, OriginalDocumentsImage);
            string[] wrong = fixture.Stage(OriginalDocumentsWrongImage);
            string missingWrong = Path.Combine(Path.GetDirectoryName(pair[0]), Path.GetFileName(wrong[0]));
            string broken = fixture.Write("broken.arc", new byte[] { 1, 2, 3 });
            string oversized = fixture.Sized(Path.GetFileName(pair[0]), SaveSlotStore.MaximumFileBytes + 1);
#if PAL3
            string foreign = fixture.Stage("others/游戏存档/PAL3A/save/pal3a04.arc").Single();
#elif PAL3A
            string foreign = fixture.Stage("others/游戏存档/PAL3/save/pal26.arc").Single();
#endif
            foreach (string[] paths in new[]
            {
                Array.Empty<string>(), new[] { pair[0], pair[0] }, new[] { pair[1] },
                new[] { pair[0], wrong[0] }, new[] { pair[0], missingWrong }, new[] { broken }, new[] { oversized }, new[] { foreign },
            })
            {
                var request = fixture.Queue(OriginalDocumentKind.Save);
                yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
                string before = fixture.Fingerprint();
                int notesBefore = fixture.Notes.Count;
                yield return OriginalDocumentsPressFiles(fixture);
                request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, paths);
                yield return OriginalDocumentsReleased(request);
                Assert.That(fixture.Fingerprint(), Is.EqualTo(before));
                Assert.That(fixture.Notes.Skip(notesBefore).Any(note => note.Contains("失败")), Is.True);
                Assert.That(OriginalDocumentsCanvas().interactable, Is.True);
                Assert.That(ButtonFor("文件 App").IsInteractable(), Is.True);
            }
            // Each positive leg uses the actual archive, default session reader
            // and real restore. Bad optional image names are NOT erased above.
            string[] arcOnly = fixture.Stage(OriginalDocumentsArc);
            string matched = Path.Combine(Path.GetDirectoryName(arcOnly[0]), Path.GetFileName(pair[1]));
            string largeImage = fixture.Sized(Path.GetFileName(pair[1]), SaveScreenshot.MaximumBytes + 1);
            foreach (string[] paths in new[] { arcOnly, new[] { arcOnly[0], matched }, new[] { arcOnly[0], largeImage } })
            {
                var request = fixture.Queue(OriginalDocumentKind.Save);
                yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
                yield return OriginalDocumentsPressFiles(fixture);
                request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, paths);
                yield return OriginalDocumentsImported(fixture, request, 1, null);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsFolderImportsActualArchiveAndRenamedCopiesOnlyOnceWithoutChangingWorld()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            string[] pair = fixture.Stage(OriginalDocumentsArc, OriginalDocumentsImage);
            string folder = Path.GetDirectoryName(pair[0]);
            Directory.CreateDirectory(Path.Combine(folder, "nested"));
            File.Copy(pair[0], Path.Combine(folder, "nested", "renamed.ARC"));
            int moneyBefore = Get<InventoryManager>().GetTotalMoney();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var request = fixture.Queue(OriginalDocumentKind.Save);
                yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
                yield return OriginalDocumentsPressFiles(fixture);
                request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { folder });
                yield return OriginalDocumentsReleased(request);
                Assert.That(View().Title, Is.EqualTo("导入存档"));
                Assert.That(fixture.ManualSlots().Length, Is.EqualTo(1));
                Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(moneyBefore));
            }
            var saves = Get<SaveManager>();
            var stored = ((SaveSlotStore)Field(saves, "_slots")).Read(1,
                value => (bool)Call(saves, "ValidateSnapshot", value)).Snapshot;
            Assert.That(stored.Money, Is.EqualTo(OriginalDocumentsMoney));
            Assert.That(stored.Screenshot, Is.EqualTo(File.ReadAllBytes(pair[1])));
            Assert.That(stored.OriginalArchiveSha256, Is.EqualTo(OriginalSaveFolder.Hash(File.ReadAllBytes(pair[0]))));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsSandboxDuplicateAndFolderKeepTheMenuResponsive()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            string[] paths = fixture.Stage(OriginalDocumentsArc);
            var request = fixture.Queue(OriginalDocumentKind.Save);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            yield return OriginalDocumentsPressFiles(fixture);
            request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, paths);
            yield return OriginalDocumentsImported(fixture, request, 1, null);
#if PAL3A
            // The imported PAL3A slot is inside the M04 maze.
            using var permission = new MazeSavingScope(true);
#endif
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Save);
            Assert.That(View().Title, Is.EqualTo("存储进度"));
            Call(menu, "ShowOriginalSavePicker");
            yield return null;
            yield return Activate(ButtonFor("游戏目录"), "mouse");
            yield return OriginalDocumentsChooseSandbox(paths[0]);
            Assert.That(View().Title, Is.EqualTo("存储进度"), "Source dialog must retain the original save mode after a duplicate import.");
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            yield return Activate(ButtonFor("游戏目录"), "mouse");
            Assert.That(FileBrowser.IsOpen, Is.True);
            yield return OriginalDocumentsChooseSandbox(paths[0]);
            Assert.That(FileBrowser.IsOpen, Is.False);
            Assert.That(OriginalDocumentsCanvas().interactable, Is.True);
            Assert.That(fixture.ManualSlots().Length, Is.EqualTo(1));
            Call(menu, "ShowOriginalSaveSandboxPicker");
            yield return OriginalDocumentsChooseSandbox(Path.GetDirectoryName(paths[0]));
            yield return Wait(() => Field(menu, "_releaseOriginalSaveReadMenu") == null && View().Title == "导入存档",
                "sandbox folder result restores menu controls");
            Assert.That(OriginalDocumentsCanvas().interactable, Is.True);
            Assert.That(fixture.ManualSlots().Length, Is.EqualTo(1));
            Assert.That(ButtonFor("确定").IsInteractable(), Is.True);
            AssertQaAudioMuted();
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsRenamedRemakeSaveIsNotANativeCompletion()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(1), Is.True);
            var store = (SaveSlotStore)Field(saves, "_slots");
            byte[] bytes = File.ReadAllBytes(store.GetSlotPath(1));
            Assert.That(saves.TryDeleteSlot(1, saves.GetSlotCardData(1).Revision, out _), Is.True);
            var archive = new OriginalArchiveBytes { Name = "PAL3A98.ARC", Data = bytes };
            var import = saves.ImportOriginalFolderAsync(new[] { archive }, saves.OriginalImportGeneration, () => true);
            yield return Wait(() => import.IsCompleted, "ordinary remake save with a native filename");
            Assert.That(import.Result.Error, Is.Null);
            Assert.That(import.Result.Imported, Is.EqualTo(1));
            Assert.That(saves.SaveSlotExists(1), Is.True);
            Assert.That(saves.SaveSlotExists(SaveManager.CompletionSaveSlotIndex), Is.False);
            yield return EditorTask(saves.OpenEditorDocumentAsync(bytes, null, archive.Name, () => true));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsSingleNativeCompletionAndRetryKeepTheCurrentWorld()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            string original = fixture.Stage("others/游戏存档/PAL3A/save/pal3a98.arc").Single();
            var saves = Get<SaveManager>();
            var progress = Get<GameSettings>().Progress;
            int money = Get<InventoryManager>().GetTotalMoney();
            progress.SetGameFinished(false);

            var request = fixture.Queue(OriginalDocumentKind.Save);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
            yield return OriginalDocumentsPressFiles(fixture);
            request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { original });
            yield return OriginalDocumentsReleased(request);
            Assert.That(saves.InspectCompletion(out var inherited, out var revision, out bool backup),
                Is.EqualTo(SaveManager.CompletionAvailability.Available));
            Assert.That(backup, Is.False);
            Assert.That(inherited.Money, Is.EqualTo(saves.ParseOriginalCompletion(File.ReadAllBytes(original)).Inheritance.Money));
            Assert.That(progress.HasFinished, Is.True);

            // A failed preference commit leaves the slot on disk. Retry through
            // the desktop file path and check that the archive is untouched.
            progress.SetGameFinished(false);
            Assert.That(saves.TryImportOriginalSave(original, () => Assert.Fail("A completion must not load the old scene.")), Is.True);
            Assert.That(progress.HasFinished, Is.True);
            Assert.That(saves.InspectCompletion(out _, out var after, out _), Is.EqualTo(SaveManager.CompletionAvailability.Available));
            Assert.That(after.Matches(revision), Is.True);
            Assert.That(fixture.ManualSlots(), Is.Empty);
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsFolderIncludesNativeCompletionWithoutChangingWorldOrOverwriting98()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            string[] files = fixture.Stage(OriginalDocumentsArc, "others/游戏存档/PAL3A/save/pal3a98.arc");
            var saves = Get<SaveManager>();
            int money = Get<InventoryManager>().GetTotalMoney();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                // Reimporting the identical folder must repair a missing FINISH
                // preference even when every archive is already present.
                Get<GameSettings>().Progress.SetGameFinished(false);
                var request = fixture.Queue(OriginalDocumentKind.Save);
                yield return OriginalDocumentsOpen(OriginalDocumentKind.Save);
                yield return OriginalDocumentsPressFiles(fixture);
                request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { Path.GetDirectoryName(files[0]) });
                yield return OriginalDocumentsReleased(request);
                Assert.That(View().Title, Is.EqualTo("导入存档"));
                Assert.That(fixture.ManualSlots().Length, Is.EqualTo(1));
                Assert.That(saves.SaveSlotExists(98), Is.True);
                Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
                Assert.That(Get<GameSettings>().Progress.HasFinished, Is.True);
            }
            AssertQaAudioMuted();
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsUnlockFilesAppMergesActualRecordsWithoutRestoringWorldOrStartingMovies()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            using var preferences = new UnlockPreferences();
            Get<GameSettings>().Progress.MarkMovie("END");
#if PAL3
            string path = fixture.Stage("PAL3 Installation/save/registry.txt").Single();
#elif PAL3A
            string path = fixture.Write("registry.txt", Encoding.UTF8.GetBytes(
                "SOFTWARE\\SOFTSTAR\\PAL3A_MOVIE MOVIE_A 00000002\n" +
                "SOFTWARE\\SOFTSTAR\\PAL3A_SUBGAME LEVEL 00000002\n")); // controlled export, not a claimed real user A registry
#endif
            var request = fixture.Queue(OriginalDocumentKind.Unlocks);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Unlocks);
            var address = Get<SceneManager>().CurrentSceneAddress;
            int money = Get<InventoryManager>().GetTotalMoney();
            yield return OriginalDocumentsPressFiles(fixture);
            request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { path });
            yield return OriginalDocumentsReleased(request);
            var progress = Get<GameSettings>().Progress;
            Assert.That(progress.IsMovieUnlocked("END"), Is.True);
#if PAL3
            foreach (string name in new[] { "001", "1A", "1C", "1K" })
                Assert.That(progress.IsMovieUnlocked(name), Is.True);
            Assert.That(progress.IsMiniGameUnlocked(TitleMiniGame.Appraisal), Is.True);
            const string imported = "1A";
#elif PAL3A
            Assert.That(progress.IsMovieUnlocked("1C"), Is.True);
            Assert.That(progress.GhostStartingLevel, Is.EqualTo(3));
            const string imported = "1C";
#endif
            Assert.That(new GlobalProgress(new PlayerPrefsStore()).IsMovieUnlocked(imported), Is.True);
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(address));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
            Assert.That(fixture.ManualSlots(), Is.Empty);
            Assert.That((bool)Field(Get<MainMenu>(), "_nativeGalleryVideoActive"), Is.False);
            foreach (string bad in new[]
            {
                fixture.Write("broken.reg", Encoding.UTF8.GetBytes("REGEDIT4\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\SOFTSTAR\\" + GameSaveSnapshot.CurrentGame + "_MOVIE]\n\"MOVIE_A\"=dword:00000010\n\"MOVIE_A\"=dword:invalid")),
                fixture.Sized("too-large.txt", OriginalUnlockRecords.MaximumBytes + 1),
                fixture.Write("foreign.txt", Encoding.UTF8.GetBytes("SOFTWARE\\SOFTSTAR\\" +
                    (GameSaveSnapshot.CurrentGame == "PAL3" ? "PAL3A" : "PAL3") + "_MOVIE MOVIE_A FFFFFFFF")),
            })
            {
                string before = fixture.Fingerprint();
                int notesBefore = fixture.Notes.Count;
                var invalid = fixture.Queue(OriginalDocumentKind.Unlocks);
                yield return OriginalDocumentsOpen(OriginalDocumentKind.Unlocks);
                yield return OriginalDocumentsPressFiles(fixture);
                invalid.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { bad });
                yield return OriginalDocumentsReleased(invalid);
                Assert.That(fixture.Fingerprint(), Is.EqualTo(before));
                Assert.That(progress.IsMovieUnlocked(imported) && progress.IsMovieUnlocked("END"), Is.True);
                Assert.That(fixture.Notes.Skip(notesBefore).Any(note => note.Contains("导入失败")), Is.True);
            }
            AssertQaAudioMuted();
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsSandboxSharedCompletionRefreshesTheVisible98Row()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            string original = fixture.Stage("others/游戏存档/PAL3A/save/pal3a98.arc").Single();
            var saves = Get<SaveManager>();
            var source = new SaveSlotStore(Path.Combine(Path.GetDirectoryName(original), "shared"));
            var record = saves.ParseOriginalCompletion(File.ReadAllBytes(original));
            Assert.That(source.WriteOriginalCompletion(record, _ => true, source.ReadPreview(98, _ => true).Revision), Is.True);
            fixture.SetFactory(null);
            var menu = Get<MainMenu>();
            menu.ShowInitView();
            typeof(MainMenu).GetField("_nativeSaveGroup", Members).SetValue(menu, 9);
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
            Transform before = View().Content.GetComponentsInChildren<Transform>(true).Single(item => item.name == "SaveSlot_98");
            Call(menu, "ShowOriginalSavePicker");
            yield return OriginalDocumentsChooseSandbox(source.GetSlotPath(98));
            Assert.That(saves.GetSlotCardData(98).CompletionSave, Is.True);
            Assert.That(View().Title, Is.EqualTo("读取进度"));
            yield return WaitForSaveRows();
            Transform after = View().Content.GetComponentsInChildren<Transform>(true).Single(item => item.name == "SaveSlot_98");
            Assert.That(ReferenceEquals(before, after), Is.False, "Import must rebuild the displayed slot card.");
            Assert.That(after.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Any(text => text.text.Contains("通关继承")), Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsSharedCompletionRequiresApprovalBeforeReplacing98()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            string original = fixture.Stage("others/游戏存档/PAL3A/save/pal3a98.arc").Single();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var record = saves.ParseOriginalCompletion(File.ReadAllBytes(original));
            var source = new SaveSlotStore(Path.Combine(Path.GetDirectoryName(original), "shared"));
            Assert.That(source.WriteOriginalCompletion(record, _ => true, source.ReadPreview(98, _ => true).Revision), Is.True);
            var old = new OriginalCompletionRecord { Inheritance = new NewGameInheritance { Money = 1 } };
            Assert.That(slots.WriteOriginalCompletion(old, _ => true, slots.ReadPreview(98, _ => true).Revision), Is.True);
            byte[] before = File.ReadAllBytes(slots.GetSlotPath(98));
            var request = fixture.Queue(OriginalDocumentKind.Completion);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Completion);
            yield return OriginalDocumentsPressFiles(fixture);
            request.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { source.GetSlotPath(98) });
            yield return OriginalDocumentsReleased(request);
            Assert.That(File.ReadAllBytes(slots.GetSlotPath(98)), Is.EqualTo(before));
            Assert.That(ButtonFor("导入通关档").IsInteractable(), Is.True);
            yield return Activate(ButtonFor("导入通关档"), "mouse");
            Assert.That(saves.InspectCompletion(out var inherited, out _, out _), Is.EqualTo(SaveManager.CompletionAvailability.Available));
            Assert.That(inherited.Money, Is.EqualTo(record.Inheritance.Money));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsCompletionFilesAppWaitsForReal98ApprovalThenStartsOnlyInheritedFields()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            using var inheritance = new InheritanceMenuScope(this); // holds only the later new-story intro script, not picker/read/confirmation
            string path = fixture.Stage("others/游戏存档/PAL3A/save/pal3a98.arc").Single();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var menu = Get<MainMenu>();
            var address = Get<SceneManager>().CurrentSceneAddress;
            int money = Get<InventoryManager>().GetTotalMoney();
            var first = fixture.Queue(OriginalDocumentKind.Completion);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Completion);
            yield return OriginalDocumentsPressFiles(fixture);
            first.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { path });
            yield return OriginalDocumentsReleased(first);
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(address));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
            Assert.That(saves.SaveSlotExists(98), Is.False);
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
            Assert.That(ButtonFor("导入通关档").IsInteractable(), Is.True);
            // Real competing publication after the displayed approval captured
            // its revision. It is deliberately a controlled valid partial record.
            var replacement = new OriginalCompletionRecord { Inheritance = new NewGameInheritance { Money = 17 } };
            Assert.That(slots.WriteOriginalCompletion(replacement,
                value => (bool)Call(saves, "ValidateSnapshot", value), saves.GetSlotCardData(98).Revision), Is.True);
            byte[] replacementBytes = File.ReadAllBytes(slots.GetSlotPath(98));
            yield return Activate(ButtonFor("导入通关档"), "mouse");
            Assert.That(File.ReadAllBytes(slots.GetSlotPath(98)), Is.EqualTo(replacementBytes));
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
            var second = fixture.Queue(OriginalDocumentKind.Completion);
            yield return OriginalDocumentsOpen(OriginalDocumentKind.Completion);
            yield return OriginalDocumentsPressFiles(fixture);
            second.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { path });
            yield return OriginalDocumentsReleased(second);
            yield return Activate(ButtonFor("导入通关档"), "mouse");
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.True);
            Assert.That(saves.GetSlotCardData(98).CompletionSave, Is.True);
            Assert.That(saves.GetSlotCardData(98).Party, Is.Empty);
            Assert.That(saves.TryLoadSlot(98, saves.GetSlotCardData(98).Revision,
                () => Assert.Fail("A partial original98 must not load the old m19 world."), out _), Is.False);
            Call(menu, "ShowNativeTitle");
            yield return null;
            yield return Activate(ButtonFor("新的故事"), "mouse");
            yield return ReadyInheritanceChoice();
            yield return Activate(ButtonFor("继承通关进度"), "pad");
            yield return WaitForSaveRows();
            yield return Activate(ButtonFor("读取进度"), "pad");
            yield return ReadyInheritanceChoice();
            yield return Activate(ButtonFor("继承并开始"), "mouse");
            var inventory = Get<InventoryManager>();
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.Not.EqualTo(("m19", "4")));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(1298796));
            Assert.That(saves.PlayTimeSeconds, Is.EqualTo(139471.66152561334).Within(.5));
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(99));
            Assert.That(inventory.GetQuantity(6205), Is.EqualTo(65));
            Assert.That(inventory.GetQuantity(6301), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(6612), Is.EqualTo(1));
            foreach (int id in new[] { 82101, 84116, 6123, 6427, 8156 })
                Assert.That(inventory.GetQuantity(id), Is.Zero, "Excluded item " + id);
            var titles = Get<TitleAchievementManager>().Capture();
            Assert.That(titles.MainFlags, Is.EqualTo(0x820000140000UL));
            Assert.That(titles.LatestTitleIndex, Is.EqualTo(20));
            Assert.That(titles.GoldenStatue, Is.Zero);
            Assert.That(Get<BattleManager>().Progress.Capture().DefeatedMonsters.Count, Is.EqualTo(121));
            Assert.That(Get<PlayerProgressManager>().GetLevel(0), Is.EqualTo(Get<PlayerProgressManager>().CreateInitialProgress(0).Level));
            Assert.That(Get<PlayerProgressManager>().GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(82101));
            Assert.That(Get<BattleManager>().Progress.SpiritWheelUseCount, Is.Zero);
            Assert.That(Get<CraftingManager>().Capture().KnownBlueprints, Is.Empty);
            Assert.That(Get<FavorManager>().GetAllActorFavorInfo()[1], Is.Zero);
            AssertQaAudioMuted();
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsAndroidSourceDialogExposesFileAndFolderEntriesWithoutIosCopyAndImportsMultiArcAndFolder()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            fixture.SetAndroidUiStyle();

            var menu = Get<MainMenu>();
            menu.ShowInitView();
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
            Call(menu, "ShowOriginalSavePicker");
            yield return null;

            Assert.That(ButtonFor("选择文件").IsInteractable(), Is.True);
            Assert.That(ButtonFor("选择文件夹").IsInteractable(), Is.True);
            Assert.That(ButtonFor("返回").IsInteractable(), Is.True);
            Assert.That(View().Selectables.OfType<Button>().Any(button => button.name is "文件 App" or "游戏目录"), Is.False);
            string dialogText = OriginalDocumentsVisibleText();
            Assert.That(dialogText, Does.Not.Contain("iCloud"));
            Assert.That(dialogText, Does.Not.Contain("文件 App"));

            Capture(View(), "F01-Android-import-source");

            // Multi-ARC selection with matching JPGs + a colliding-filename duplicate staged in another directory.
            string[] firstPair = fixture.Stage(OriginalDocumentsArc, OriginalDocumentsImage);
            string[] secondPair = fixture.Stage(OriginalDocumentsSecondArc, OriginalDocumentsSecondImage);
            string[] collidingDuplicate = fixture.Stage(OriginalDocumentsArc);
            int moneyBefore = Get<InventoryManager>().GetTotalMoney();

            var multiRequest = fixture.Queue(OriginalDocumentKind.Save);
            yield return Activate(ButtonFor("选择文件"), "mouse");
            yield return Wait(() => fixture.Opens == 1, "Android file button requests Save kind");
            multiRequest.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected,
                new[] { secondPair[1], firstPair[0], collidingDuplicate[0], secondPair[0], firstPair[1] });
            yield return OriginalDocumentsReleased(multiRequest);
            Assert.That(View().Title, Is.EqualTo("导入存档"));
            Assert.That(OriginalDocumentsVisibleText(), Does.Contain("已导入 2 个存档").And.Contain("跳过 1 个重复存档"));
            Assert.That(fixture.ManualSlots().Length, Is.EqualTo(2));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(moneyBefore));

            Capture(View(), "F01-Android-multi-import-result");

            var saves = Get<SaveManager>();
            byte[][] screenshots = fixture.ManualSlots()
                .Select(slot => saves.GetSlotCardData(slot).Screenshot)
                .ToArray();
            Assert.That(screenshots, Has.Some.EqualTo(File.ReadAllBytes(firstPair[1])));
            Assert.That(screenshots, Has.Some.EqualTo(File.ReadAllBytes(secondPair[1])));

            // Folder selection via SaveFolder with nested subfolder skips already-imported archives cleanly.
            string folder = Path.GetDirectoryName(firstPair[0]);
            string nested = Path.Combine(folder, "nested", "sub");
            Directory.CreateDirectory(nested);
            File.Copy(secondPair[0], Path.Combine(nested, Path.GetFileName(secondPair[0])));
            File.Copy(secondPair[1], Path.Combine(nested, Path.GetFileName(secondPair[1])));

            yield return Activate(ButtonFor("确定"), "mouse");
            Call(menu, "ShowOriginalSavePicker");
            yield return null;
            var folderRequest = fixture.Queue(OriginalDocumentKind.SaveFolder);
            yield return Activate(ButtonFor("选择文件夹"), "mouse");
            yield return Wait(() => fixture.Opens == 2, "Android folder button requests SaveFolder kind");
            folderRequest.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { folder });
            yield return OriginalDocumentsReleased(folderRequest);
            Assert.That(View().Title, Is.EqualTo("导入存档"));
            Assert.That(OriginalDocumentsVisibleText(), Does.Contain("已导入 0 个存档").And.Contain("跳过 2 个重复存档"));
            Assert.That(fixture.ManualSlots().Length, Is.EqualTo(2));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(moneyBefore));

            // Android unlock and completion dialogs keep their entries without iOS-only copy.
            Call(menu, "ShowNativeGallery");
            Call(menu, "ShowOriginalUnlockRecordPicker");
            yield return null;
            Assert.That(ButtonFor("选择文件").IsInteractable(), Is.True);
            Assert.That(ButtonFor("返回").IsInteractable(), Is.True);
            Assert.That(OriginalDocumentsVisibleText(), Does.Not.Contain("iCloud").And.Not.Contain("文件 App"));
#if PAL3A
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
            Call(menu, "ShowOriginalCompletionPicker");
            yield return null;
            Assert.That(ButtonFor("选择文件").IsInteractable(), Is.True);
            Assert.That(ButtonFor("返回").IsInteractable(), Is.True);
            Assert.That(OriginalDocumentsVisibleText(), Does.Not.Contain("iCloud").And.Not.Contain("文件 App"));
#endif
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsMultiArcBatchChecksCapacityAndRejectsForeignArchiveAtomically()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            fixture.SetAndroidUiStyle();

            string[] first = fixture.Stage(OriginalDocumentsArc, OriginalDocumentsImage);
            string[] second = fixture.Stage(OriginalDocumentsSecondArc, OriginalDocumentsSecondImage);
            string[] duplicateFirst = fixture.Stage(OriginalDocumentsArc);
#if PAL3
            string foreign = fixture.Stage("others/游戏存档/PAL3A/save/pal3a04.arc").Single();
#elif PAL3A
            string foreign = fixture.Stage("others/游戏存档/PAL3/save/pal26.arc").Single();
#endif

            var menu = Get<MainMenu>();
            menu.ShowInitView();
            Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
            Call(menu, "ShowOriginalSavePicker");
            yield return null;

            var invalidBatch = fixture.Queue(OriginalDocumentKind.Save);
            yield return Activate(ButtonFor("选择文件"), "mouse");
            yield return Wait(() => fixture.Opens == 1, "multi-ARC foreign check request opened");
            invalidBatch.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, new[] { first[0], foreign });
            yield return OriginalDocumentsReleased(invalidBatch);
            Assert.That(View().Title, Is.EqualTo("导入存档"));
            Assert.That(OriginalDocumentsVisibleText(), Does.Contain("未导入任何存档"));
            Assert.That(fixture.ManualSlots(), Is.Empty);

            // Fill all manual slots except one, then try to import 2 unique archives (+ 1 duplicate).
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            var template = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            int[] manualSlots = Enumerable.Range(1, SaveSlotStore.ManualSlotCount)
                .Where(SaveManager.IsManualSaveSlot)
                .ToArray();
            foreach (int slot in manualSlots.Take(manualSlots.Length - 1))
            {
                GameSaveSnapshot copy = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(template));
                copy.OriginalArchiveSha256 = "occupied-" + slot;
                Assert.That(store.Write(slot, copy, value => (bool)Call(saves, "ValidateSnapshot", value)), Is.True);
            }

            yield return Activate(ButtonFor("确定"), "mouse");
            Call(menu, "ShowOriginalSavePicker");
            yield return null;
            var overCapacity = fixture.Queue(OriginalDocumentKind.Save);
            yield return Activate(ButtonFor("选择文件"), "mouse");
            yield return Wait(() => fixture.Opens == 2, "multi-ARC capacity check request opened");
            overCapacity.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected,
                new[] { first[0], duplicateFirst[0], second[0] });
            yield return OriginalDocumentsReleased(overCapacity);
            Assert.That(View().Title, Is.EqualTo("导入存档"));
            Assert.That(OriginalDocumentsVisibleText(), Does.Contain("存档槽不足").And.Contain("需要 2").And.Contain("只有 1"));
            Assert.That(fixture.ManualSlots().Length, Is.EqualTo(manualSlots.Length - 1));

            // Importing only 1 unique archive (+ duplicate) fits in the single remaining slot.
            yield return Activate(ButtonFor("确定"), "mouse");
            Call(menu, "ShowOriginalSavePicker");
            yield return null;
            var fitsAfterDedup = fixture.Queue(OriginalDocumentKind.Save);
            yield return Activate(ButtonFor("选择文件"), "mouse");
            yield return Wait(() => fixture.Opens == 3, "multi-ARC dedup-fit request opened");
            fitsAfterDedup.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected,
                new[] { first[0], duplicateFirst[0] });
            yield return OriginalDocumentsReleased(fitsAfterDedup);
            Assert.That(View().Title, Is.EqualTo("导入存档"));
            Assert.That(OriginalDocumentsVisibleText(), Does.Contain("已导入 1 个存档").And.Contain("跳过 1 个重复存档"));
            Assert.That(fixture.ManualSlots().Length, Is.EqualTo(manualSlots.Length));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsSourceModalIsEnlargedCenteredScrollableAndDoesNotEnlargeConfirmDialogs()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            var menu = Get<MainMenu>();

            foreach (bool android in new[] { true, false })
            {
                if (android)
                {
                    fixture.SetAndroidUiStyle();
                }
                else
                {
                    fixture.SetIosUiStyle();
                }

                string styleName = android ? "Android" : "iOS";

                yield return OriginalDocumentsOpenSource(OriginalDocumentKind.Save, android);
                OriginalDocumentsAssertEnlargedSourceModalLayout(styleName + " Save");
                Capture(View(), android ? "F10-ARC-Android-selection" : "F10-ARC-iOS-selection");
                if (!android)
                {
                    Capture(View(), "F01-iOS-import-source");
                }

                // Verify the dialog body ScrollRect scrolls cleanly when content overflows its viewport.
                ScrollRect scroll = View().Content.GetComponentsInChildren<ScrollRect>(true).Single();
                TextMeshProUGUI body = scroll.content.GetComponentInChildren<TextMeshProUGUI>(true);
                body.text = string.Join("\n", Enumerable.Range(1, 20).Select(i => $"第 {i} 行：用于验证导入来源说明区域的滚动能力。"));
                Call(menu, "ResizeNativeDescription", body, scroll);
                Canvas.ForceUpdateCanvases();
                Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height + 10f), styleName + " overflow expands scroll content");
                Assert.That(scroll.verticalScrollbar, Is.Not.Null, styleName + " scrollbar present");
                Assert.That(scroll.verticalScrollbar.interactable, Is.True, styleName + " scrollbar enabled on overflow");
                scroll.verticalNormalizedPosition = 0f;
                Canvas.ForceUpdateCanvases();
                Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(1f), styleName + " body scrolls down");

                yield return OriginalDocumentsOpenSource(OriginalDocumentKind.Unlocks, android);
                OriginalDocumentsAssertEnlargedSourceModalLayout(styleName + " Unlocks");

#if PAL3A
                yield return OriginalDocumentsOpenSource(OriginalDocumentKind.Completion, android);
                OriginalDocumentsAssertEnlargedSourceModalLayout(styleName + " Completion");
#endif
            }

            // Regular confirmation dialogs must keep their compact footprint rather than being globally enlarged.
            menu.ShowInitView();
            Call(menu, "NativeQuit");
            yield return null;
            RectTransform confirmPanel = OriginalDocumentsFindPanelRect();
            Assert.That(confirmPanel.rect.width, Is.LessThanOrEqualTo(480f), "NativeConfirm must remain compact.");
            Assert.That(confirmPanel.rect.height, Is.LessThanOrEqualTo(280f), "NativeConfirm height must remain compact.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalDocumentsImportDisablesEntriesShowsAnimatedLoadingInPendingAndReadAndCancelsOrRestoresForBothStyles()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var fixture = new OriginalDocumentsFixture();
            var menu = Get<MainMenu>();
            string[] staged = fixture.Stage(OriginalDocumentsArc, OriginalDocumentsImage);

            foreach (bool android in new[] { true, false })
            {
                if (android)
                {
                    fixture.SetAndroidUiStyle();
                }
                else
                {
                    fixture.SetIosUiStyle();
                }

                string styleName = android ? "Android" : "iOS";
                string primaryLabel = android ? "选择文件" : "文件 App";
                string[] entryLabels = android ? new[] { "选择文件", "选择文件夹" } : new[] { "文件 App", "游戏目录" };

                // 1. Pending state: entry buttons explicitly disabled visually, loading visible & animating at timeScale=0, Back cancels.
                yield return OriginalDocumentsOpenSource(OriginalDocumentKind.Save, android);
                NativeMenuLoadingIndicator indicator = OriginalDocumentsFindLoadingIndicator();
                Assert.That(indicator, Is.Not.Null, styleName + " source modal builds loading indicator");
                Assert.That(indicator.IsShowing, Is.False, styleName + " loading hidden while idle");
                Assert.That(indicator.gameObject.activeInHierarchy, Is.False, styleName + " loading inactive while idle");
                OriginalDocumentsAssertEntriesState(entryLabels, enabled: true, styleName + " idle");

                var pendingRequest = fixture.Queue(OriginalDocumentKind.Save);
                int opensBefore = fixture.Opens;
                yield return Activate(ButtonFor(primaryLabel), "mouse");
                yield return Wait(() => fixture.Opens == opensBefore + 1, styleName + " pending request opened");

                Assert.That(OriginalDocumentsCanvas().interactable, Is.False, styleName + " parent canvas disabled while pending");
                OriginalDocumentsAssertEntriesState(entryLabels, enabled: false, styleName + " pending");
                Assert.That(ButtonFor("返回").IsInteractable(), Is.True, styleName + " Back stays interactable while pending");
                Assert.That(indicator.IsShowing, Is.True, styleName + " loading shown in Pending");
                Assert.That(indicator.gameObject.activeInHierarchy, Is.True, styleName + " loading active in Pending");
                Assert.That(indicator.StatusLabel.text, Does.Contain("读取").Or.Contain("等待"), styleName + " pending status text");
                AssertLoadingIndicatorHasNoEnclosingFrame(indicator, styleName + " pending");
                yield return OriginalDocumentsAssertSpinnerMovesWhilePaused(indicator, styleName + " pending");
                Capture(View(), android ? "F01-Android-import-loading" : "F01-iOS-import-loading");
                Capture(View(), android ? "F10-ARC-Android-loading" : "F10-ARC-iOS-loading");

                yield return Activate(ButtonFor("返回"), android ? "touch" : "pad");
                yield return OriginalDocumentsReleased(pendingRequest);
                Assert.That(View().Title, Is.EqualTo("读取进度"), styleName + " Back returns to save slots");
                Assert.That(OriginalDocumentsCanvas().interactable, Is.True, styleName + " canvas restored after Back");
                Capture(View(), android ? "F10-ARC-Android-cancel" : "F10-ARC-iOS-cancel");

                // 2. Cancelled & Failed from picker hide loading and restore entry button visuals/interactability.
                foreach (OriginalDocumentStatus outcome in new[] { OriginalDocumentStatus.Cancelled, OriginalDocumentStatus.Failed })
                {
                    yield return OriginalDocumentsOpenSource(OriginalDocumentKind.Save, android);
                    indicator = OriginalDocumentsFindLoadingIndicator();
                    var outcomeRequest = fixture.Queue(OriginalDocumentKind.Save);
                    opensBefore = fixture.Opens;
                    yield return Activate(ButtonFor(primaryLabel), "mouse");
                    yield return Wait(() => fixture.Opens == opensBefore + 1, styleName + " " + outcome + " opened");
                    Assert.That(indicator.IsShowing, Is.True);
                    OriginalDocumentsAssertEntriesState(entryLabels, enabled: false, styleName + " " + outcome + " busy");

                    outcomeRequest.Result = new OriginalDocumentSelection(
                        outcome,
                        error: outcome == OriginalDocumentStatus.Failed ? "Controlled failure" : null);
                    yield return OriginalDocumentsReleased(outcomeRequest);
                    Assert.That(View().Title, Is.EqualTo("导入存档"), styleName + " stays on source page after " + outcome);
                    Assert.That(indicator.IsShowing, Is.False, styleName + " loading hidden after " + outcome);
                    Assert.That(indicator.gameObject.activeInHierarchy, Is.False, styleName + " loading inactive after " + outcome);
                    Assert.That(OriginalDocumentsCanvas().interactable, Is.True, styleName + " canvas restored after " + outcome);
                    OriginalDocumentsAssertEntriesState(entryLabels, enabled: true, styleName + " restored after " + outcome);
                }

                // 3. Background StartRead(): loading stays visible & animating, Back cancels UI without breaking reader lease.
                using (var readStarted = new ManualResetEventSlim(false))
                using (var allowReadFinish = new ManualResetEventSlim(false))
                {
                    fixture.SetReader((kind, paths) =>
                    {
                        readStarted.Set();
                        allowReadFinish.Wait(TimeSpan.FromSeconds(15));
                        return OriginalDocumentSession.ReadSelection(kind, paths);
                    });
                    try
                    {
                        yield return OriginalDocumentsOpenSource(OriginalDocumentKind.Save, android);
                        indicator = OriginalDocumentsFindLoadingIndicator();
                        var readRequest = fixture.Queue(OriginalDocumentKind.Save);
                        opensBefore = fixture.Opens;
                        yield return Activate(ButtonFor(primaryLabel), "mouse");
                        yield return Wait(() => fixture.Opens == opensBefore + 1, styleName + " read request opened");
                        readRequest.Result = new OriginalDocumentSelection(OriginalDocumentStatus.Selected, staged);
                        yield return Wait(() => readStarted.IsSet, styleName + " background reader started");

                        Assert.That(indicator.IsShowing, Is.True, styleName + " loading visible during StartRead");
                        Assert.That(indicator.StatusLabel.text, Does.Contain("读取"), styleName + " reading status text");
                        OriginalDocumentsAssertEntriesState(entryLabels, enabled: false, styleName + " reading");
                        Assert.That(ButtonFor("返回").IsInteractable(), Is.True, styleName + " Back stays interactable during StartRead");
                        yield return OriginalDocumentsAssertSpinnerMovesWhilePaused(indicator, styleName + " StartRead");

                        yield return Activate(ButtonFor("返回"), "touch");
                        Assert.That(View().Title, Is.EqualTo("读取进度"), styleName + " Back cancels during StartRead");
                        Assert.That(Field(menu, "_releaseOriginalSaveReadMenu"), Is.Null);
                        Assert.That(readRequest.Disposals, Is.Zero, styleName + " reader lease must stay held while background reader runs");

                        allowReadFinish.Set();
                        yield return OriginalDocumentsReleased(readRequest);
                        Assert.That(View().Title, Is.EqualTo("读取进度"), styleName + " late read completion must not mutate new page");
                        Assert.That(fixture.ManualSlots(), Is.Empty, styleName + " cancelled background read must not publish slots");
                    }
                    finally
                    {
                        allowReadFinish.Set();
                        fixture.SetReader(null);
                    }
                }

                // 4. HideMenu while loading + reopen leaves no stale loading indicator or disabled buttons.
                yield return OriginalDocumentsOpenSource(OriginalDocumentKind.Save, android);
                var hideRequest = fixture.Queue(OriginalDocumentKind.Save);
                opensBefore = fixture.Opens;
                yield return Activate(ButtonFor(primaryLabel), "mouse");
                yield return Wait(() => fixture.Opens == opensBefore + 1, styleName + " hide test opened");
                Assert.That(OriginalDocumentsFindLoadingIndicator().IsShowing, Is.True);
                menu.HideMenu();
                yield return OriginalDocumentsReleased(hideRequest);

                yield return OriginalDocumentsOpenSource(OriginalDocumentKind.Save, android);
                NativeMenuLoadingIndicator reopened = OriginalDocumentsFindLoadingIndicator();
                Assert.That(reopened, Is.Not.Null, styleName + " reopened modal has fresh indicator");
                Assert.That(reopened.IsShowing, Is.False, styleName + " no stale loading indicator after Hide/Reopen");
                Assert.That(reopened.gameObject.activeInHierarchy, Is.False, styleName + " reopened indicator inactive");
                OriginalDocumentsAssertEntriesState(entryLabels, enabled: true, styleName + " reopened entries enabled");
            }

            // 5. Sandbox folder read path shows enlarged loading dialog with animated spinner and cancellable Back.
            fixture.SetIosUiStyle();
            string sandboxFolder = Path.GetDirectoryName(staged[0]);
            using (var sandboxStarted = new ManualResetEventSlim(false))
            using (var allowSandboxFinish = new ManualResetEventSlim(false))
            using (var sandboxFinished = new ManualResetEventSlim(false))
            {
                fixture.SetReader((kind, paths) =>
                {
                    sandboxStarted.Set();
                    try
                    {
                        allowSandboxFinish.Wait(TimeSpan.FromSeconds(15));
                        return OriginalDocumentSession.ReadSelection(kind, paths);
                    }
                    finally
                    {
                        sandboxFinished.Set();
                    }
                });
                try
                {
                    yield return OriginalDocumentsOpenSource(OriginalDocumentKind.Save, android: false);
                    yield return Activate(ButtonFor("游戏目录"), "mouse");
                    Assert.That(FileBrowser.IsOpen, Is.True);
                    yield return OriginalDocumentsChooseSandbox(sandboxFolder);
                    yield return Wait(() => sandboxStarted.IsSet && View().Title == "导入存档", "sandbox folder read loading dialog");

                    RectTransform loadingPanel = OriginalDocumentsFindPanelRect();
                    Assert.That(loadingPanel.rect.width, Is.GreaterThanOrEqualTo(600f), "Sandbox loading modal uses enlarged width.");
                    Assert.That(loadingPanel.rect.height, Is.GreaterThanOrEqualTo(440f), "Sandbox loading modal uses enlarged height.");
                    NativeMenuLoadingIndicator sandboxIndicator = OriginalDocumentsFindLoadingIndicator();
                    Assert.That(sandboxIndicator, Is.Not.Null);
                    Assert.That(sandboxIndicator.IsShowing, Is.True);
                    Assert.That(sandboxIndicator.StatusLabel.text, Does.Contain("正在读取"));
                    AssertLoadingIndicatorHasNoEnclosingFrame(sandboxIndicator, "Sandbox folder read");
                    Assert.That(ButtonFor("返回").IsInteractable(), Is.True);
                    RectTransform content = (RectTransform)View().Content;
                    Button loadingBack = ButtonFor("返回");
                    AssertFooterBottomPadding(content, loadingPanel, (RectTransform)loadingBack.transform, "Sandbox loading modal Back");
                    Rect bodyRect = OriginalDocumentsTopDownRect(
                        content,
                        (RectTransform)View().Content.GetComponentsInChildren<ScrollRect>(true).Single().transform);
                    Rect indicatorRect = OriginalDocumentsTopDownRect(content, (RectTransform)sandboxIndicator.transform);
                    Rect backRect = OriginalDocumentsTopDownRect(content, (RectTransform)loadingBack.transform);
                    Assert.That(indicatorRect.yMin, Is.GreaterThanOrEqualTo(bodyRect.yMax),
                        "Sandbox loading indicator must not overlap body text.");
                    Assert.That(backRect.yMin, Is.GreaterThanOrEqualTo(indicatorRect.yMax),
                        "Sandbox loading Back button must not overlap loading indicator.");
                    yield return OriginalDocumentsAssertSpinnerMovesWhilePaused(sandboxIndicator, "Sandbox folder read");
                    Capture(View(), "F10-ARC-loading-dialog");

                    yield return Activate(ButtonFor("返回"), "touch");
                    Assert.That(View().Title, Is.EqualTo("读取进度"));
                    Assert.That(Field(menu, "_releaseOriginalSaveReadMenu"), Is.Null);
                    allowSandboxFinish.Set();
                    yield return Wait(() => sandboxFinished.IsSet, "cancelled sandbox background reader finished");
                    yield return null;
                    yield return null;
                    Assert.That(View().Title, Is.EqualTo("读取进度"));
                    Assert.That(fixture.ManualSlots(), Is.Empty);
                }
                finally
                {
                    allowSandboxFinish.Set();
                    fixture.SetReader(null);
                }
            }

            AssertQaAudioMuted();
        }

#if PAL3
        private const string OriginalDocumentsArc = "others/游戏存档/PAL3/save/pal26.arc";
        private const string OriginalDocumentsImage = "others/游戏存档/PAL3/save/PAL3_0026.JPG";
        private const string OriginalDocumentsSecondArc = "others/游戏存档/PAL3/save/pal25.arc";
        private const string OriginalDocumentsSecondImage = "others/游戏存档/PAL3/save/PAL3_0025.JPG";
        private const string OriginalDocumentsWrongImage = "others/游戏存档/PAL3/save/PAL3_0025.JPG";
        private const int OriginalDocumentsMoney = 235906;
#elif PAL3A
        private const string OriginalDocumentsArc = "others/游戏存档/PAL3A/save/pal3a04.arc";
        private const string OriginalDocumentsImage = "others/游戏存档/PAL3A/save/PAL3_0004.JPG";
        private const string OriginalDocumentsSecondArc = "others/游戏存档/PAL3A/save/pal3a05.arc";
        private const string OriginalDocumentsSecondImage = "others/游戏存档/PAL3A/save/PAL3_0005.JPG";
        private const string OriginalDocumentsWrongImage = "others/游戏存档/PAL3A/save/PAL3_0005.JPG";
        private const int OriginalDocumentsMoney = 7475;
#endif

        private static string OriginalDocumentsSourceHash(string relative)
        {
            string hex = relative switch
            {
                "others/游戏存档/PAL3/save/pal26.arc" => "cfaf6e7206e98c39b0e59b63606c01da257ae8f1798e3780213dd456fc1c665b",
                "others/游戏存档/PAL3/save/pal25.arc" => "18ae7f86149325f870fcf2293ce250253ac1f0e0c019a5f0e8a3790ddcf2a2b9",
                "others/游戏存档/PAL3/save/PAL3_0026.JPG" => "cc49646460c2cf162fed9509fe291dcd82246c1cfdb6e4a474c157512270b3bd",
                "others/游戏存档/PAL3/save/PAL3_0025.JPG" => "4e0f28153280f1ae340489104ccd31388feba1e12e170fca912e420e27f3eb6e",
                "others/游戏存档/PAL3A/save/pal3a04.arc" => "b34d17505b00d20d5c9c1826f6a74297c9baae1438d7ce78719e128de547e73e",
                "others/游戏存档/PAL3A/save/pal3a05.arc" => "2d6b3d4f10dfe76eb9b761c67c728192ef8db65348af929026e57283c182e5d0",
                "others/游戏存档/PAL3A/save/PAL3_0004.JPG" => "ab530cb13b2489b2e67e4a3cd6ed361fd89a52dcd73d9dd6e89a0a0d4a2eadd8",
                "others/游戏存档/PAL3A/save/PAL3_0005.JPG" => "d82f84c988a61bff3ad5189764dfbf3274b58be10f5a08ce84c8328083ddf201",
                "others/游戏存档/PAL3A/save/pal3a98.arc" => "aaa203750f5b743f0946442e69f19eedb8f6a27b0e22c47fdf1ac16b6f4abae2",
                "PAL3 Installation/save/registry.txt" => "6e74db31775613d53fed80a5ffbe484a9e741bcac1256222fa31054ba2ecfc4b",
                _ => throw new ArgumentException("No independently pinned source: " + relative),
            };
            return string.Join("-", Enumerable.Range(0, hex.Length / 2).Select(index => hex.Substring(index * 2, 2))).ToUpperInvariant();
        }

        private static string OriginalDocumentsVisibleText() => string.Join("\n",
            View().Content.GetComponentsInChildren<TextMeshProUGUI>().Select(label => label.text));

        private static CanvasGroup OriginalDocumentsCanvas() => (CanvasGroup)Field(Get<MainMenu>(), "_mainMenuCanvasGroup");

        private static NativeMenuLoadingIndicator OriginalDocumentsFindLoadingIndicator() =>
            View().Content != null ? View().Content.GetComponentInChildren<NativeMenuLoadingIndicator>(true) : null;

        private static RectTransform OriginalDocumentsFindPanelRect() =>
            View().Content.GetComponentsInChildren<RectTransform>(true).First(rect => rect.name == "Panel backdrop");

        private static Button OriginalDocumentsButtonByLabel(string label) =>
            View().Content.GetComponentsInChildren<NativeMenuControl>(true)
                .Where(control => control.Label == label)
                .Select(control => control.GetComponent<Button>())
                .Last(button => button != null);

        private static IEnumerator OriginalDocumentsOpenSource(OriginalDocumentKind kind, bool android)
        {
            var menu = Get<MainMenu>();
            menu.ShowInitView();
            if (kind == OriginalDocumentKind.Unlocks)
            {
                Call(menu, "ShowNativeGallery");
                Call(menu, "ShowOriginalUnlockRecordPicker");
            }
            else
            {
                Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
#if PAL3A
                if (kind == OriginalDocumentKind.Completion)
                {
                    Call(menu, "ShowOriginalCompletionPicker");
                }
                else
#endif
                {
                    Call(menu, "ShowOriginalSavePicker");
                }
            }

            yield return null;
            Assert.That(ButtonFor(android ? "选择文件" : "文件 App").IsInteractable(), Is.True);
            Assert.That(ButtonFor("返回").IsInteractable(), Is.True);
        }

        private static void OriginalDocumentsAssertEnlargedSourceModalLayout(string context)
        {
            Canvas.ForceUpdateCanvases();
            RectTransform content = (RectTransform)View().Content;
            RectTransform panel = OriginalDocumentsFindPanelRect();
            Rect panelRect = OriginalDocumentsTopDownRect(content, panel);
            Assert.That(panelRect.width, Is.GreaterThanOrEqualTo(600f), context + " panel width enlarged");
            Assert.That(panelRect.height, Is.GreaterThanOrEqualTo(440f), context + " panel height enlarged");
            Assert.That(panelRect.xMin, Is.GreaterThanOrEqualTo(0f), context + " panel left within 800x600");
            Assert.That(panelRect.xMax, Is.LessThanOrEqualTo(800f), context + " panel right within 800x600");
            Assert.That(panelRect.yMin, Is.GreaterThanOrEqualTo(0f), context + " panel top within 800x600");
            Assert.That(panelRect.yMax, Is.LessThanOrEqualTo(600f), context + " panel bottom within 800x600");
            Assert.That(panelRect.center.x, Is.EqualTo(400f).Within(1f), context + " panel centered horizontally");
            Assert.That(panelRect.center.y, Is.EqualTo(300f).Within(1f), context + " panel centered vertically");

            ScrollRect scroll = View().Content.GetComponentsInChildren<ScrollRect>(true).Single();
            Rect scrollRect = OriginalDocumentsTopDownRect(content, (RectTransform)scroll.transform);
            Assert.That(scroll.vertical, Is.True, context + " body ScrollRect vertical enabled");
            Assert.That(scrollRect.width, Is.GreaterThanOrEqualTo(500f), context + " body width enlarged");
            Assert.That(scrollRect.height, Is.GreaterThanOrEqualTo(160f), context + " body height enlarged");

            NativeMenuLoadingIndicator loadingIndicator = OriginalDocumentsFindLoadingIndicator();
            AssertLoadingIndicatorHasNoEnclosingFrame(loadingIndicator, context);
            Rect loadingRect = OriginalDocumentsTopDownRect(content, (RectTransform)loadingIndicator.transform);
            Assert.That(loadingRect.yMin, Is.GreaterThanOrEqualTo(scrollRect.yMax),
                $"{context}: loading indicator must not overlap dialog body");

            Button backButton = ButtonFor("返回");
            AssertFooterBottomPadding(content, panel, (RectTransform)backButton.transform, context + " Back");
            Rect backRect = OriginalDocumentsTopDownRect(content, (RectTransform)backButton.transform);

            foreach (Button button in View().Selectables.OfType<Button>())
            {
                Rect buttonRect = OriginalDocumentsTopDownRect(content, (RectTransform)button.transform);
                Assert.That(buttonRect.yMin, Is.GreaterThanOrEqualTo(scrollRect.yMax),
                    $"{context}: button '{button.name}' must not overlap dialog body");
                Assert.That(buttonRect.yMin, Is.GreaterThanOrEqualTo(loadingRect.yMax),
                    $"{context}: button '{button.name}' must not overlap loading indicator");
                Assert.That(buttonRect.xMin, Is.GreaterThanOrEqualTo(panelRect.xMin),
                    $"{context}: button '{button.name}' left inside panel");
                Assert.That(buttonRect.xMax, Is.LessThanOrEqualTo(panelRect.xMax),
                    $"{context}: button '{button.name}' right inside panel");
                Assert.That(buttonRect.yMax, Is.LessThanOrEqualTo(panelRect.yMax),
                    $"{context}: button '{button.name}' bottom inside panel");
                if (button != backButton)
                {
                    Assert.That(backRect.yMin, Is.GreaterThanOrEqualTo(buttonRect.yMax),
                        $"{context}: Back button must not overlap '{button.name}'");
                }
            }
        }

        private static void AssertLoadingIndicatorHasNoEnclosingFrame(NativeMenuLoadingIndicator indicator, string context)
        {
            Assert.That(indicator, Is.Not.Null, context + " loading indicator exists");
            Assert.That(indicator.SpinnerPivot, Is.Not.Null, context + " spinner pivot exists");
            Assert.That(indicator.StatusLabel, Is.Not.Null, context + " status label exists");
            Assert.That(indicator.GetComponent<Image>(), Is.Null,
                context + " loading indicator root must not draw a background frame Image.");

            Image[] images = indicator.GetComponentsInChildren<Image>(true);
            Assert.That(images.Length, Is.GreaterThanOrEqualTo(8), context + " spinner spokes remain present");
            foreach (Image image in images)
            {
                Assert.That(image.transform.IsChildOf(indicator.SpinnerPivot), Is.True,
                    $"{context}: unexpected non-spinner Image '{image.name}' inside loading indicator.");
            }
        }

        private static void AssertFooterBottomPadding(
            RectTransform content,
            RectTransform panel,
            RectTransform footer,
            string context)
        {
            Canvas.ForceUpdateCanvases();
            Rect panelRect = OriginalDocumentsTopDownRect(content, panel);
            Rect footerRect = OriginalDocumentsTopDownRect(content, footer);
            float bottomPadding = panelRect.yMax - footerRect.yMax;
            Assert.That(bottomPadding, Is.InRange(16f, 24f),
                $"{context}: expected ~16-24 design px bottom padding, actual {bottomPadding:F1}px.");
            Assert.That(footerRect.xMin, Is.GreaterThanOrEqualTo(panelRect.xMin),
                $"{context}: footer left must stay inside panel.");
            Assert.That(footerRect.xMax, Is.LessThanOrEqualTo(panelRect.xMax),
                $"{context}: footer right must stay inside panel.");
            Assert.That(footerRect.yMin, Is.GreaterThanOrEqualTo(panelRect.yMin),
                $"{context}: footer top must stay inside panel.");
        }

        private static Rect OriginalDocumentsTopDownRect(RectTransform ancestor, RectTransform target)
        {
            Vector3[] corners = new Vector3[4];
            target.GetWorldCorners(corners);
            float minX = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity;
            float maxY = float.NegativeInfinity;
            for (int i = 0; i < corners.Length; i++)
            {
                Vector3 local = ancestor.InverseTransformPoint(corners[i]);
                minX = Mathf.Min(minX, local.x);
                maxX = Mathf.Max(maxX, local.x);
                minY = Mathf.Min(minY, local.y);
                maxY = Mathf.Max(maxY, local.y);
            }

            return new Rect(minX, -maxY, maxX - minX, maxY - minY);
        }

        private static void OriginalDocumentsAssertEntriesState(string[] labels, bool enabled, string context)
        {
            foreach (string label in labels)
            {
                Button button = OriginalDocumentsButtonByLabel(label);
                CanvasGroup group = button.GetComponent<CanvasGroup>();
                Assert.That(group, Is.Not.Null, $"{context}: entry '{label}' has CanvasGroup for disabled visuals");
                Assert.That(button.IsInteractable(), Is.EqualTo(enabled), $"{context}: entry '{label}' interactability");
                Assert.That(group.interactable, Is.EqualTo(enabled), $"{context}: entry '{label}' group interactable");
                Assert.That(group.blocksRaycasts, Is.EqualTo(enabled), $"{context}: entry '{label}' group blocksRaycasts");
                if (enabled)
                {
                    Assert.That(group.alpha, Is.EqualTo(1f).Within(0.01f), $"{context}: entry '{label}' restored alpha");
                }
                else
                {
                    Assert.That(group.alpha, Is.LessThan(0.7f), $"{context}: entry '{label}' dimmed alpha");
                }
            }
        }

        private static IEnumerator OriginalDocumentsAssertSpinnerMovesWhilePaused(NativeMenuLoadingIndicator indicator, string context)
        {
            float previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            try
            {
                float initialAngle = indicator.Angle;
                float initialZ = indicator.SpinnerPivot.localEulerAngles.z;
                yield return Wait(
                    () => Mathf.Abs(Mathf.DeltaAngle(initialAngle, indicator.Angle)) > 1f &&
                        Mathf.Abs(Mathf.DeltaAngle(initialZ, indicator.SpinnerPivot.localEulerAngles.z)) > 1f,
                    context + " spinner rotates using unscaled time while paused");
            }
            finally
            {
                Time.timeScale = previousTimeScale;
            }
        }

        private static IEnumerator OriginalDocumentsOpen(OriginalDocumentKind kind)
        {
            var menu = Get<MainMenu>();
            menu.ShowInitView();
            if (kind == OriginalDocumentKind.Unlocks)
            {
                Call(menu, "ShowNativeGallery");
                Call(menu, "ShowOriginalUnlockRecordPicker");
            }
            else
            {
                Call(menu, "ShowNativeSaveSlots", MainMenu.NativeSaveMode.Load);
#if PAL3A
                if (kind == OriginalDocumentKind.Completion)
                    Call(menu, "ShowOriginalCompletionPicker");
                else
#endif
                    Call(menu, "ShowOriginalSavePicker");
            }
            yield return null;
            Assert.That(ButtonFor("文件 App").IsInteractable(), Is.True);
            Assert.That(ButtonFor("游戏目录").IsInteractable(), Is.True);
        }

        private static IEnumerator OriginalDocumentsPressFiles(OriginalDocumentsFixture fixture)
        {
            int opened = fixture.Opens;
            yield return Activate(ButtonFor("文件 App"), "mouse");
            yield return Wait(() => fixture.Opens == opened + 1, "actual file-source button calls its per-menu backend factory");
        }

        private static IEnumerator OriginalDocumentsReleased(OriginalDocumentsRequest request)
        {
            yield return Wait(() => request.Disposals == 1 && Field(Get<MainMenu>(), "_releaseOriginalSaveReadMenu") == null,
                "exact native document request lease released after its actual reader finishes");
            yield return null; // include any forbidden late second completion
            Assert.That(request.Disposals, Is.EqualTo(1));
        }

        private static IEnumerator OriginalDocumentsImported(OriginalDocumentsFixture fixture,
            OriginalDocumentsRequest request, int expectedSlots, byte[] picture)
        {
            yield return Wait(() => !Get<SaveManager>().IsRestoring && fixture.ManualSlots().Length == expectedSlots &&
                request.Disposals == 1, "actual document bytes restore and publish a new manual slot");
            Assert.That(Field(Get<MainMenu>(), "_releaseOriginalSaveReadMenu"), Is.Null);
            OriginalDocumentsAssertRawCheckpoint();
            var saves = Get<SaveManager>();
            int newest = fixture.ManualSlots().Max();
            GameSaveSnapshot saved = ((SaveSlotStore)Field(saves, "_slots")).Read(newest,
                value => (bool)Call(saves, "ValidateSnapshot", value)).Snapshot;
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved.Money, Is.EqualTo(OriginalDocumentsMoney));
            Assert.That(saved.Screenshot, Is.EqualTo(picture));
            Assert.That(saves.GetSlotCardData(newest).Screenshot, Is.EqualTo(picture));
        }

        private static void OriginalDocumentsAssertRawCheckpoint()
        {
            var inventory = Get<InventoryManager>();
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(OriginalDocumentsMoney));
#if PAL3
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(("q13", "n12")));
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(79));
            Assert.That(inventory.GetQuantity(6205), Is.EqualTo(2));
#elif PAL3A
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(("m04", "3")));
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(80));
            Assert.That(inventory.GetQuantity(6205), Is.EqualTo(63));
            Assert.That(inventory.GetQuantity(82101), Is.EqualTo(1));
#endif
        }

        private static object OriginalDocumentsBrowser() => typeof(FileBrowser)
            .GetProperty("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null);

        private static IEnumerator OriginalDocumentsChooseSandbox(string path)
        {
            object browser = OriginalDocumentsBrowser();
            browser.GetType().GetProperty("CurrentPath", Members).SetValue(browser, Path.GetDirectoryName(path));
            ((InputField)Field(browser, "filenameInputField")).text = Path.GetFileName(path);
            yield return null;
            yield return Activate(((Button[])Field(browser, "allButtons"))[0], "mouse");
        }

        private sealed class OriginalDocumentsRequest : IOriginalDocumentRequest
        {
            internal OriginalDocumentSelection Result = new(OriginalDocumentStatus.Pending);
            private int _disposals;

            internal int Disposals => Volatile.Read(ref _disposals);

            internal readonly ManualResetEventSlim Closed = new();
            internal Action BeforePoll;

            public OriginalDocumentSelection Poll()
            {
                var callback = BeforePoll;
                BeforePoll = null;
                callback?.Invoke();
                return Result;
            }

            public void Dispose()
            {
                Interlocked.Increment(ref _disposals);
                Closed.Set();
                // Keep actual files readable until the OUTER fixture ends, so
                // wrong late delivery cannot pass merely because they vanished.
            }
        }

        private sealed class OriginalDocumentsFixture : IDisposable, ICommandExecutor<UIDisplayNoteCommand>
        {
            private readonly MainMenu _menu = Get<MainMenu>();
            private readonly SaveManager _saves = Get<SaveManager>();
            private readonly SceneStateManager _states = Get<SceneStateManager>();
            private readonly object _factoryBefore;
            private readonly object _readerBefore;
            private readonly object _uiStyleBefore;
            private readonly GameSaveSnapshot _before;
            private readonly bool _entryPolicy;
            private readonly string _slots, _root, _backup;
            private readonly List<string> _originalSlotNames = new();
            private readonly Dictionary<string, string> _sources = new();
            private readonly List<OriginalDocumentsRequest> _opened = new();
            private readonly Queue<(OriginalDocumentKind Kind, OriginalDocumentsRequest Request)> _queue = new();
            private readonly List<string> _errors = new();
            private readonly Dictionary<string, (bool Had, int Value)> _globalBefore = new();
            private readonly UnlockPreferences _unlocks;
#if PAL3A
            private readonly NativeThreePhaseProcessState.Memento _threePhase;
#endif
            internal Func<OriginalDocumentKind, IOriginalDocumentRequest> NextOpen;
            internal int Opens;
            internal readonly List<string> Notes = new();

            public void Execute(UIDisplayNoteCommand command) => Notes.Add(command.Note);

            internal OriginalDocumentsFixture()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                _factoryBefore = Field(_menu, "_openOriginalDocuments");
                _readerBefore = Field(_menu, "_readOriginalDocuments");
                _uiStyleBefore = Field(_menu, "_originalDocumentUiStyle");
                _before = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(Call(_saves, "CaptureSnapshot")));
                _entryPolicy = (bool)Field(_saves, "_keepSceneEntryObjectChanges");
#if PAL3A
                _threePhase = _states.NativeThreePhase.CaptureMemento();
#endif
                _slots = Path.GetDirectoryName(((SaveSlotStore)Field(_saves, "_slots")).GetSlotPath(1));
                _root = PlayModeTestArtifacts.CreateTempDirectory("OriginalDocumentsHost");
                _backup = Path.Combine(_root, "slot-backup");
                Directory.CreateDirectory(_backup);
                Directory.CreateDirectory(_slots);
                bool backupComplete = false;
                try
                {
                    foreach (string file in Directory.GetFiles(_slots).Where(path => Path.GetFileName(path).StartsWith("slot_", StringComparison.Ordinal)))
                    {
                        File.Copy(file, Path.Combine(_backup, Path.GetFileName(file)));
                        _originalSlotNames.Add(Path.GetFileName(file));
                    }
                    backupComplete = true; // never remove an original QA slot until ALL copies succeeded
                    foreach (string name in _originalSlotNames)
                        File.Delete(Path.Combine(_slots, name));
                    foreach (string key in new[] { "Progress." + GameSaveSnapshot.CurrentGame + ".FINISH", "Progress.PAL3A.GhostHunt.LEVEL" })
                        _globalBefore[key] = (PlayerPrefs.HasKey(key), PlayerPrefs.GetInt(key));
                    _unlocks = new UnlockPreferences();
                    SetFactory(Open);
                    Application.logMessageReceived += Record;
                    CommandExecutorRegistry<ICommand>.Instance.Register(this);
                }
                catch
                {
                    if (backupComplete)
                        RestoreSlotFiles();
                    _unlocks?.Dispose();
                    typeof(MainMenu).GetField("_openOriginalDocuments", Members).SetValue(_menu, _factoryBefore);
                    typeof(MainMenu).GetField("_readOriginalDocuments", Members).SetValue(_menu, _readerBefore);
                    typeof(MainMenu).GetField("_originalDocumentUiStyle", Members).SetValue(_menu, _uiStyleBefore);
                    if (Directory.Exists(_root))
                    {
                        Directory.Delete(_root, recursive: true);
                    }

                    throw;
                }
            }

            private IOriginalDocumentRequest Open(OriginalDocumentKind kind)
            {
                Opens++;
                IOriginalDocumentRequest result;
                if (NextOpen != null)
                {
                    var action = NextOpen;
                    NextOpen = null;
                    result = action(kind);
                }
                else
                {
                    Assert.That(_queue.Count, Is.Positive, "Every admitted request must have an explicit test backend plan.");
                    var next = _queue.Dequeue();
                    Assert.That(kind, Is.EqualTo(next.Kind));
                    result = next.Request;
                }
                if (result is OriginalDocumentsRequest request)
                    _opened.Add(request);
                return result;
            }

            internal void SetFactory(Func<OriginalDocumentKind, IOriginalDocumentRequest> value) => typeof(MainMenu)
                .GetField("_openOriginalDocuments", Members).SetValue(_menu, value);

            internal void SetReader(Func<OriginalDocumentKind, string[], OriginalDocumentBytes> value) => typeof(MainMenu)
                .GetField("_readOriginalDocuments", Members).SetValue(_menu, value);

            internal void SetAndroidUiStyle()
            {
                var field = typeof(MainMenu).GetField("_originalDocumentUiStyle", Members);
                field.SetValue(_menu, Enum.Parse(field.FieldType, "Android"));
            }

            internal void SetIosUiStyle()
            {
                var field = typeof(MainMenu).GetField("_originalDocumentUiStyle", Members);
                field.SetValue(_menu, Enum.Parse(field.FieldType, "Ios"));
            }

            internal OriginalDocumentsRequest Queue(OriginalDocumentKind kind)
            {
                var request = new OriginalDocumentsRequest();
                _queue.Enqueue((kind, request));
                return request;
            }

            internal string[] Stage(params string[] relativeSources)
            {
                string folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                return relativeSources.Select(relative =>
                {
                    string expected = OriginalDocumentsSourceHash(relative);
                    string source = Path.GetFullPath(Path.Combine(Get<GameResourceProvider>().DataRoot, "..", "..", relative));
                    if (!File.Exists(source))
                    {
                        Assert.Ignore("Optional private original fixture is absent: " + source);
                    }

                    Assert.That(Hash(source), Is.EqualTo(expected), "Pin the independent original-resource oracle before staging.");
                    _sources.TryAdd(source, expected);
                    string target = Path.Combine(folder, Path.GetFileName(source));
                    File.Copy(source, target);
                    return target;
                }).ToArray();
            }

            internal string Write(string name, byte[] data)
            {
                string folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, name);
                File.WriteAllBytes(path, data);
                return path;
            }

            internal string Sized(string name, int length)
            {
                string path = Write(name, Array.Empty<byte>());
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Write);
                stream.SetLength(length);
                return path;
            }

            internal int[] ManualSlots() => Enumerable.Range(1, SaveSlotStore.ManualSlotCount)
                .Where(SaveManager.IsManualSaveSlot).Where(_saves.SaveSlotExists).ToArray();

            internal string Fingerprint() => JsonConvert.SerializeObject(new
            {
                Get<SceneManager>().CurrentSceneAddress,
                Money = Get<InventoryManager>().GetTotalMoney(),
                Slots = ManualSlots(),
#if PAL3A
                Finished = Get<GameSettings>().Progress.HasFinished,
#elif PAL3
                MiniGames = Get<GameSettings>().Progress.MiniGameUnlockMask,
#endif
                Policy = _states.Compatibility,
                Archive = _states.NativeArchiveQueries.Capture(),
                Movies = ((Array)typeof(MainMenu).GetField("NativeGalleryMovieSlots",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null))
                    .Cast<object>().Select(slot => (string)slot.GetType().GetField("Key").GetValue(slot))
                    .Distinct(StringComparer.Ordinal).ToDictionary(key => key, key => Get<GameSettings>().Progress.IsMovieUnlocked(key)),
#if PAL3A
                GhostLevel = PlayerPrefs.HasKey("Progress.PAL3A.GhostHunt.LEVEL")
                    ? (int?)PlayerPrefs.GetInt("Progress.PAL3A.GhostHunt.LEVEL") : null,
                Count = _states.NativeWater53.Value,
#endif
            });

            private void Record(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception)
                    _errors.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                try
                {
                    _menu.HideMenu();
                    Pal3.Instance.Execute(new ResetGameStateCommand()); // cancel real generation/scene owners before restoring data
                    foreach (var request in _opened)
                    {
                        Assert.That(request.Closed.Wait(TimeSpan.FromSeconds(15)), Is.True,
                            "A finite local reader must release its lease before staging cleanup.");
                        Assert.That(request.Disposals, Is.EqualTo(1));
                    }
                    Call(_saves, "RestoreProgressState", _before); // cleanup only: never used as an import oracle or a full scene restore
                    _states.RestoreOverrides(_before.World);
                    _states.RestoreMonsters(_before.Monsters);
                    _states.RestoreNativeType17Semantics(_before.NativeType17Semantics);
#if PAL3A
                    _states.NativeThreePhase.RestoreMemento(_threePhase);
#endif
                    Get<PlayerActorManager>().Execute(new PlayerEnableInputCommand(1));
                    typeof(SaveManager).GetField("_keepSceneEntryObjectChanges", Members).SetValue(_saves, _entryPolicy);
                    // Do not roll OriginalImportGeneration backwards: Reset
                    // intentionally invalidates every old asynchronous owner.
                }
                finally
                {
                    try
                    {
                        typeof(MainMenu).GetField("_openOriginalDocuments", Members).SetValue(_menu, _factoryBefore);
                        typeof(MainMenu).GetField("_readOriginalDocuments", Members).SetValue(_menu, _readerBefore);
                        typeof(MainMenu).GetField("_originalDocumentUiStyle", Members).SetValue(_menu, _uiStyleBefore);
                        RestoreSlotFiles();
                        foreach (var pair in _globalBefore)
                            if (pair.Value.Had)
                                PlayerPrefs.SetInt(pair.Key, pair.Value.Value);
                            else
                                PlayerPrefs.DeleteKey(pair.Key);
                        PlayerPrefs.Save();
                        _unlocks.Dispose();
                        foreach (var pair in _sources)
                            Assert.That(Hash(pair.Key), Is.EqualTo(pair.Value), "Original source bytes must never change.");
                        foreach (var request in _opened.Where(request => request.Disposals == 1))
                            request.Closed.Dispose();
                        if (_opened.All(request => request.Disposals == 1))
                            Directory.Delete(_root, true);
                    }
                    finally
                    {
                        Application.logMessageReceived -= Record;
                        CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                    }
                    Assert.That(_errors, Is.Empty, "No unexpected native-document UI/restore error may be hidden by a passed case.");
                }
            }

            private void RestoreSlotFiles()
            {
                foreach (string path in Directory.GetFiles(_slots).Where(file => Path.GetFileName(file).StartsWith("slot_", StringComparison.Ordinal)))
                    File.Delete(path);
                foreach (string name in _originalSlotNames)
                    File.Copy(Path.Combine(_backup, name), Path.Combine(_slots, name));
            }

            private static string Hash(string path)
            {
                using var hash = SHA256.Create();
                using var stream = File.OpenRead(path);
                return BitConverter.ToString(hash.ComputeHash(stream));
            }
        }
    }
}
