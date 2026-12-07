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
            var menu = Get<MainMenu>();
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
            yield return Activate(ButtonFor("读取进度"), "pad");
            yield return ReadyInheritanceChoice();
            yield return Activate(ButtonFor("继承并开始"), "mouse");
            var inventory = Get<InventoryManager>();
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.Not.EqualTo(("m19", "4")));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(1298796));
            Assert.That(saves.PlayTimeSeconds, Is.EqualTo(139471.66152561334).Within(.5));
            foreach (int id in new[] { 82101, 84116, 6612 })
                Assert.That(inventory.GetQuantity(id), Is.EqualTo(1));
            foreach (int id in new[] { 6201, 6205, 6123, 6427, 8156, 6301 })
                Assert.That(inventory.GetQuantity(id), Is.Zero);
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

#if PAL3
        private const string OriginalDocumentsArc = "others/游戏存档/PAL3/save/pal26.arc";
        private const string OriginalDocumentsImage = "others/游戏存档/PAL3/save/PAL3_0026.JPG";
        private const string OriginalDocumentsWrongImage = "others/游戏存档/PAL3/save/PAL3_0025.JPG";
        private const int OriginalDocumentsMoney = 235906;
#elif PAL3A
        private const string OriginalDocumentsArc = "others/游戏存档/PAL3A/save/pal3a04.arc";
        private const string OriginalDocumentsImage = "others/游戏存档/PAL3A/save/PAL3_0004.JPG";
        private const string OriginalDocumentsWrongImage = "others/游戏存档/PAL3A/save/PAL3_0005.JPG";
        private const int OriginalDocumentsMoney = 7475;
#endif

        private static string OriginalDocumentsSourceHash(string relative)
        {
            string hex = relative switch
            {
                "others/游戏存档/PAL3/save/pal26.arc" => "cfaf6e7206e98c39b0e59b63606c01da257ae8f1798e3780213dd456fc1c665b",
                "others/游戏存档/PAL3/save/PAL3_0026.JPG" => "cc49646460c2cf162fed9509fe291dcd82246c1cfdb6e4a474c157512270b3bd",
                "others/游戏存档/PAL3/save/PAL3_0025.JPG" => "4e0f28153280f1ae340489104ccd31388feba1e12e170fca912e420e27f3eb6e",
                "others/游戏存档/PAL3A/save/pal3a04.arc" => "b34d17505b00d20d5c9c1826f6a74297c9baae1438d7ce78719e128de547e73e",
                "others/游戏存档/PAL3A/save/PAL3_0004.JPG" => "ab530cb13b2489b2e67e4a3cd6ed361fd89a52dcd73d9dd6e89a0a0d4a2eadd8",
                "others/游戏存档/PAL3A/save/PAL3_0005.JPG" => "d82f84c988a61bff3ad5189764dfbf3274b58be10f5a08ce84c8328083ddf201",
                "others/游戏存档/PAL3A/save/pal3a98.arc" => "aaa203750f5b743f0946442e69f19eedb8f6a27b0e22c47fdf1ac16b6f4abae2",
                "PAL3 Installation/save/registry.txt" => "6e74db31775613d53fed80a5ffbe484a9e741bcac1256222fa31054ba2ecfc4b",
                _ => throw new ArgumentException("No independently pinned source: " + relative),
            };
            return string.Join("-", Enumerable.Range(0, hex.Length / 2).Select(index => hex.Substring(index * 2, 2))).ToUpperInvariant();
        }

        private static CanvasGroup OriginalDocumentsCanvas() => (CanvasGroup)Field(Get<MainMenu>(), "_mainMenuCanvasGroup");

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
