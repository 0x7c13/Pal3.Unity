// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using State;

    public sealed class OriginalSaveFolderTests
    {
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "pal3-folder-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, recursive: true);

        private static bool Valid(GameSaveSnapshot save) => save != null && save.Game == GameSaveSnapshot.CurrentGame && save.Money >= 0;

        private static GameSaveSnapshot Save(int money, string hash = null) => new()
        {
            City = "m01",
            Scene = "1",
            Money = money,
            OriginalArchiveSha256 = hash,
        };

        [Test]
        public void FolderFindsAllArcFilesRecursivelyCaseInsensitivelyWithoutReadingOtherFiles()
        {
            File.WriteAllBytes(Path.Combine(_root, "one.ARC"), new byte[] { 1 });
            Directory.CreateDirectory(Path.Combine(_root, "nested"));
            File.WriteAllBytes(Path.Combine(_root, "nested", "two.arc"), new byte[] { 2 });
            File.WriteAllText(Path.Combine(_root, "other.txt"), "ignored");
            File.WriteAllText(Path.Combine(_root, "._one.arc"), "AppleDouble metadata");
            Directory.CreateDirectory(Path.Combine(_root, "__MACOSX"));
            File.WriteAllText(Path.Combine(_root, "__MACOSX", "._two.arc"), "metadata");
            var result = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { _root });
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Archives.Select(archive => archive.Name), Is.EquivalentTo(new[] { "one.ARC", "two.arc" }));
            Assert.That(result.Archives.Select(archive => archive.Data.Single()), Is.EquivalentTo(new byte[] { 1, 2 }));
        }

        [Test]
        public void CancelledFolderReadDoesNotReturnAPartialBatch()
        {
            File.WriteAllBytes(Path.Combine(_root, "one.arc"), new byte[] { 1 });
            var result = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { _root },
                new CancellationToken(true));
            Assert.That(result.Error, Is.TypeOf<OperationCanceledException>());
            Assert.That(result.Archives, Is.Null);
        }

        [Test]
        public void FolderBudgetIncludesScreenshots()
        {
            long total = OriginalSaveFolder.MaximumTotalBytes - 1;
            Assert.Throws<InvalidDataException>(() => OriginalSaveFolder.AddToTotal(ref total, new byte[1], new byte[1]));
        }

        [Test]
        public void EmptyOrOversizedFolderReportsFailureWithoutReturningAPartialBatch()
        {
            var empty = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { _root });
            Assert.That(empty.Error.Message, Does.Contain("没有 .arc"));
            using (var file = File.Create(Path.Combine(_root, "large.arc")))
                file.SetLength(SaveSlotStore.MaximumFileBytes + 1);
            var large = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { _root });
            Assert.That(large.Error, Is.TypeOf<InvalidDataException>());
            Assert.That(large.Archives, Is.Null);
        }

#if PAL3
        [Test]
        public void SharedLegacyChestMatchesTheSameOpenedArcButNotAnUnopenedChest()
        {
            var store = new SaveSlotStore(_root);
            var shared = Save(20);
            var original = Save(20, "original");
            var hidden = new SceneObjectStateOverride { IsActivated = false, RareChestFailures = 0 };
            shared.World.Add(new SavedSceneObject { City = "m02", Scene = "1", Id = 35, State = hidden });
            original.World.Add(new SavedSceneObject
            {
                City = "m02",
                Scene = "1",
                Id = 35,
                State = new SceneObjectStateOverride { RareChestCompleted = true, RareChestFailures = 0 },
            });
            Assert.That(store.Write(1, original, Valid), Is.True);
            Assert.That(store.ContainsOriginal(shared, Valid), Is.True);
            Assert.That(hidden.IsActivated, Is.False);
            Assert.That(hidden.RareChestCompleted, Is.Null);
            hidden.RareChestCompleted = false;
            Assert.That(store.ContainsOriginal(shared, Valid), Is.False);
        }
#endif

        [Test]
        public void SharedSavesWithDifferentBagOrderRemainDistinct()
        {
            var store = new SaveSlotStore(_root);
            var first = Save(20);
            first.Items[6203] = 1;
            first.Items[6201] = 2;
            Assert.That(store.Write(1, first, Valid), Is.True);
            Assert.That(store.ContainsOriginal(first, Valid), Is.True);
            var other = Save(20);
            other.Items[6201] = 2;
            other.Items[6203] = 1;
            Assert.That(store.ContainsOriginal(other, Valid), Is.False);
        }

        [Test]
        public void ImportFilterSkipsUnrelatedSlotsAndOnlyAcceptsTheValidatedSource()
        {
            var store = new SaveSlotStore(_root);
            store.Write(1, Save(1, "old"), Valid);
            store.Write(1, Save(2, "new"), Valid);
            store = new SaveSlotStore(_root);
            Assert.That(store.ContainsOriginal(Save(3, "other"), _ => throw new Exception("Unrelated slot parsed")), Is.False);
            Assert.That(store.ContainsOriginal(Save(1, "old"), Valid), Is.False, "A healthy primary hides its backup.");
            Assert.That(store.ContainsOriginal(Save(1, "old"), save => save.Money == 1), Is.True);
            Assert.That(store.ContainsOriginal(Save(100, "new"), Valid), Is.True);
            Assert.That(store.ContainsOriginal(Save(2), Valid), Is.True);
            var different = Save(2);
            different.Items[6201] = 2;
            Assert.That(store.ContainsOriginal(different, Valid), Is.False, "Matching metadata alone cannot establish a duplicate.");
            store.Write(1, Save(3, "other"), Valid);
            Assert.That(store.ContainsOriginal(Save(3, "other"), Valid), Is.True);
        }

        [Test]
        public void DuplicateSourceHashesSurviveReopeningAndRenamedCopiesUseOnlyOneSlot()
        {
            var store = new SaveSlotStore(_root);
            var result = store.ImportOriginalBatch(new[] { Save(1, "hash-a"), Save(1, "hash-a"), Save(2, "hash-b") }, Valid);
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Imported, Is.EqualTo(2));
            Assert.That(result.Duplicates, Is.EqualTo(1));
            var reopened = new SaveSlotStore(_root);
            result = reopened.ImportOriginalBatch(new[] { Save(1, "hash-a"), Save(2, "hash-b") }, Valid);
            Assert.That(result.Imported, Is.Zero);
            Assert.That(result.Duplicates, Is.EqualTo(2));
            Assert.That(reopened.ReadPreview(2, Valid).Snapshot.Money, Is.EqualTo(2));
        }

        [TestCase(0)]
        [TestCase(1)]
#if PAL3
        [TestCase(2)]
#elif PAL3A
        [TestCase(OriginalSaveImporter.TaskIndexFixRevision)]
        [TestCase(OriginalSaveImporter.ShakeImportRevision)]
        [TestCase(OriginalSaveImporter.ProtectionImportRevision)]
#endif
        [TestCase(OriginalSaveImporter.ImportRevision)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(OriginalSaveImporter.MechanismImportRevision)]
        [TestCase(OriginalSaveImporter.CarrierImportRevision)]
        [TestCase(OriginalSaveImporter.PedalImportRevision)]
        public async Task UpgradedArcGetsOneNewSlotAndDoesNotOverwriteTheOlderImport(int revision)
        {
            var store = new SaveSlotStore(_root);
            var previous = Save(42, "same");
            previous.OriginalImportRevision = revision;
            store.Write(1, previous, Valid);
            var upgraded = Save(42, "same");
            upgraded.OriginalImportRevision = OriginalSaveImporter.IndependentStateImportRevision;
#if PAL3A
            upgraded.NativeProtectionTarget = 0;
#endif
            Assert.That(store.ContainsOriginal(upgraded, Valid), Is.False);
            var result = await store.ImportOriginalBatchAsync(new[] { upgraded, upgraded }, Valid, () => true);
            Assert.That(result.Imported, Is.EqualTo(1));
            Assert.That(store.Read(1, Valid).Snapshot.OriginalImportRevision, Is.EqualTo(previous.OriginalImportRevision));
            Assert.That(store.Read(2, Valid).Snapshot.OriginalImportRevision, Is.EqualTo(upgraded.OriginalImportRevision));
            Assert.That(store.ContainsOriginal(upgraded, Valid), Is.True);
            Assert.That(store.ImportOriginalBatch(new[] { upgraded }, Valid).Duplicates, Is.EqualTo(1));
            Assert.That(store.ContainsOriginal(Save(42), Valid), Is.True);
        }

#if PAL3A
        [Test]
        public async Task OldArcAndSharedSaveCompareResolvedTaskIdsWithoutChangingTheStoredRows()
        {
            var definitions = new Core.DataReader.Txt.TaskDefinitionFile(new[]
            {
                new Core.DataReader.Txt.Task { Id = "001", Type = "1" },
                new Core.DataReader.Txt.Task { Id = "071", Type = "0" },
            });
            using var manager = new GameSystems.Task.TaskManager(definitions);
            var store = new SaveSlotStore(_root) { ResolveOriginalTasks = manager.ResolveOriginalTasks };
            var old = Save(42, "arc");
            old.OpenedTasks = new[] { "001" };
            Assert.That(store.Write(1, old, Valid), Is.True);

            var same = Save(42);
            same.OpenedTasks = new[] { "071" };
            var different = Save(42);
            different.OpenedTasks = new[] { "001" };
            Assert.That(store.ContainsOriginal(same, Valid), Is.True);
            Assert.That(store.ContainsOriginal(different, Valid), Is.False);
            Assert.That(store.ImportOriginalBatch(new[] { same }, Valid).Duplicates, Is.EqualTo(1));
            var result = await store.ImportOriginalBatchAsync(new[] { same, different }, Valid, () => true);
            Assert.That(result.Duplicates, Is.EqualTo(1));
            Assert.That(result.Imported, Is.EqualTo(1));
            Assert.That(store.Read(2, Valid).Snapshot.OpenedTasks, Is.EqualTo(different.OpenedTasks));
            Assert.That(store.Read(1, Valid).Snapshot.OpenedTasks, Is.EqualTo(old.OpenedTasks));
        }
#endif

        [Test]
        public void PreviouslyImportedSlotsWithoutHashesStillDeduplicateByProgress()
        {
            var store = new SaveSlotStore(_root);
            store.Write(1, Save(42), Valid);
            var result = store.ImportOriginalBatch(new[] { Save(42, "new-hash") }, Valid);
            Assert.That(result.Duplicates, Is.EqualTo(1));
            Assert.That(result.Imported, Is.Zero);
        }

        [Test]
        public void CapacityIsCheckedAfterDeduplicationAndFailureWritesNothing()
        {
            var store = new SaveSlotStore(_root);
            int[] manual = Enumerable.Range(1, SaveSlotStore.ManualSlotCount).Where(SaveManager.IsManualSaveSlot).ToArray();
            foreach (int slot in manual.Take(manual.Length - 1))
                store.Write(slot, Save(slot, "existing-" + slot), Valid);
            string[] before = Directory.GetFiles(_root, "*", SearchOption.AllDirectories);
            var result = store.ImportOriginalBatch(new[] { Save(1, "existing-1"), Save(200, "new-a"), Save(201, "new-b") }, Valid);
            Assert.That(result.Imported, Is.Zero);
            Assert.That(result.Duplicates, Is.EqualTo(1));
            Assert.That(result.Error, Does.Contain("需要 2").And.Contain("只有 1"));
            Assert.That(Directory.GetFiles(_root, "*", SearchOption.AllDirectories), Is.EquivalentTo(before));
            result = store.ImportOriginalBatch(new[] { Save(1, "existing-1"), Save(200, "new-a"), Save(200, "new-a") }, Valid);
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Imported, Is.EqualTo(1));
            Assert.That(result.Duplicates, Is.EqualTo(2));
#if PAL3A
            Assert.That(store.GetVisibleSlotPath(SaveManager.CompletionSaveSlotIndex), Is.Null);
#endif
        }

#if PAL3A
        [Test]
        public void CompletionBagOrderMattersBothWithinABatchAndAgainstSlot98()
        {
            var store = new SaveSlotStore(_root);
            var first = new OriginalCompletionRecord { Inheritance = new NewGameInheritance() };
            first.Inheritance.Items.Add(82101, 1);
            first.Inheritance.Items.Add(84116, 1);
            var other = new OriginalCompletionRecord { Inheritance = new NewGameInheritance() };
            other.Inheritance.Items.Add(84116, 1);
            other.Inheritance.Items.Add(82101, 1);
            var empty = Array.Empty<GameSaveSnapshot>();

            var conflict = store.ImportOriginalBatch(empty, Valid, new[] { first, other });
            Assert.That(conflict.Error, Does.Contain("98"));
            Assert.That(conflict.Duplicates, Is.Zero);
            Assert.That(File.Exists(store.GetSlotPath(98)), Is.False);

            var same = store.ImportOriginalBatch(empty, Valid, new[] { first, first });
            Assert.That(same.Imported, Is.EqualTo(1));
            Assert.That(same.Duplicates, Is.EqualTo(1));
            byte[] before = File.ReadAllBytes(store.GetSlotPath(98));
            conflict = store.ImportOriginalBatch(empty, Valid, new[] { other });
            Assert.That(conflict.Error, Does.Contain("98"));
            Assert.That(conflict.Duplicates, Is.Zero);
            Assert.That(File.ReadAllBytes(store.GetSlotPath(98)), Is.EqualTo(before));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FolderImportRecognizesCompletionBackupBehindOrdinarySlot98(bool original)
        {
            var store = new SaveSlotStore(_root) { CompletionSnapshotValidator = save => save.CompletionSave && Valid(save) };
            int slot = SaveManager.CompletionSaveSlotIndex;
            var snapshot = Save(73);
            snapshot.CompletionSave = true;
            var completion = new OriginalCompletionRecord { Inheritance = NewGameInheritance.FromSnapshot(snapshot) };
            if (original)
            {
                var first = store.ImportOriginalBatch(Array.Empty<GameSaveSnapshot>(), Valid, new[] { completion });
                Assert.That(first.ImportedCompletion, Is.True);
            }
            else
            {
                Assert.That(store.Write(slot, snapshot, Valid), Is.True);
            }

            // An older build could use slot 98 for ordinary saves. Inheritance
            // still reads its completion backup, so a folder import must too.
            Assert.That(store.Write(slot, Save(10), Valid), Is.True);
            string path = store.GetSlotPath(slot);
            byte[] primary = File.ReadAllBytes(path);
            byte[] backup = File.ReadAllBytes(path + ".bak");

            var result = store.ImportOriginalBatch(new[] { Save(21) }, Valid, new[] { completion });
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Duplicates, Is.EqualTo(1));
            Assert.That(result.Imported, Is.EqualTo(1));
            Assert.That(store.Read(1, Valid).Snapshot.Money, Is.EqualTo(21));

            var different = new OriginalCompletionRecord { Inheritance = new NewGameInheritance { Money = 74 } };
            var conflict = store.ImportOriginalBatch(new[] { Save(22) }, Valid, new[] { different });
            Assert.That(conflict.Error, Does.Contain("98"));
            Assert.That(conflict.Imported, Is.Zero);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(primary));
            Assert.That(File.ReadAllBytes(path + ".bak"), Is.EqualTo(backup));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void InterruptedSlot98WritePreservesTheOnlyCompletionBackup(bool original)
        {
            var store = new SaveSlotStore(_root);
            const int slot = SaveManager.CompletionSaveSlotIndex;
            var completed = Save(73);
            completed.CompletionSave = true;
            if (original)
            {
                var record = new OriginalCompletionRecord { Inheritance = NewGameInheritance.FromSnapshot(completed) };
                Assert.That(store.WriteOriginalCompletion(record, Valid, store.ReadPreview(slot, Valid).Revision), Is.True);
            }
            else
            {
                Assert.That(store.Write(slot, completed, Valid), Is.True);
            }

            Assert.That(store.Write(slot, Save(10), Valid), Is.True);
            var before = store.ReadCompletionPreview(save => save.CompletionSave);
            Assert.That(before.RecoveredBackup, Is.True);
            completed.Money = 74;
            Assert.Throws<IOException>(() => store.Write(slot, completed, Valid, expectedRevision: before.Revision,
                onPrimaryOpened: () => throw new IOException("Simulated failure before writing slot 98.")));

            var after = store.ReadCompletionPreview(save => save.CompletionSave);
            Assert.That(after.Revision.Matches(before.Revision), Is.True, "Neither file should change on a failed write.");
            Assert.That(after.RecoveredBackup, Is.True);
            Assert.That(store.Write(slot, completed, Valid, expectedRevision: before.Revision), Is.True);
            Assert.That(store.Read(slot, Valid).Snapshot.Money, Is.EqualTo(74));
            Assert.That(store.ReadBackup(slot, Valid).Money, Is.EqualTo(10));
        }

        [Test]
        public void RetryingTheSameOriginalCompletionPreservesThePreviousOrdinarySave()
        {
            var store = new SaveSlotStore(_root);
            const int slot = SaveManager.CompletionSaveSlotIndex;
            Assert.That(store.Write(slot, Save(10), Valid), Is.True);
            var record = new OriginalCompletionRecord { Inheritance = new NewGameInheritance { Money = 73 } };
            var approved = store.ReadPreview(slot, Valid).Revision;
            Assert.That(store.WriteOriginalCompletion(record, Valid, approved), Is.True);

            // FINISH may fail after the archive commits. The dedicated picker
            // obtains a fresh approval when the player retries the same file.
            var saved = store.ReadCompletionPreview(Valid);
            Assert.That(store.WriteOriginalCompletion(record, Valid, approved), Is.False);
            Assert.That(store.WriteOriginalCompletion(record, Valid, saved.Revision), Is.True);
            Assert.That(store.ReadCompletionPreview(Valid).Revision.Matches(saved.Revision), Is.True);
            Assert.That(store.ReadBackup(slot, Valid).Money, Is.EqualTo(10));

            // A matching header alone must not suppress repair of a damaged payload.
            File.AppendAllText(store.GetSlotPath(slot), "corrupt");
            var damaged = store.ReadCompletionPreview(Valid);
            Assert.That(damaged.RecoveredBackup, Is.True);
            Assert.That(store.WriteOriginalCompletion(record, Valid, damaged.Revision), Is.True);
            Assert.That(store.ReadCompletionPreview(Valid).Original.Inheritance.Money, Is.EqualTo(73));
            Assert.That(store.ReadBackup(slot, Valid).Money, Is.EqualTo(10));
        }

        [Test]
        public void FailedBackupRotationKeepsTheCommittedCompletionAndThePreviousSave()
        {
            var store = new SaveSlotStore(_root);
            const int slot = SaveManager.CompletionSaveSlotIndex;
            var completed = Save(73);
            completed.CompletionSave = true;
            Assert.That(store.Write(slot, completed, Valid), Is.True);
            Assert.That(store.Write(slot, Save(10), Valid), Is.True);
            string path = store.GetSlotPath(slot);
            byte[] previous = File.ReadAllBytes(path);

            completed.Money = 74;
            Assert.That(store.Write(slot, completed, Valid, onPrimaryOpened: () =>
            {
                // Block only the final backup rename after validation has succeeded.
                File.Delete(path + ".bak");
                Directory.CreateDirectory(path + ".bak");
            }), Is.True);

            Assert.That(store.ReadCompletionPreview(save => save.CompletionSave).Snapshot.Money, Is.EqualTo(74));
            string retained = Directory.GetFiles(_root, "*.previous", SearchOption.AllDirectories).Single();
            Assert.That(File.ReadAllBytes(retained), Is.EqualTo(previous));
        }

        [Test]
        public void FolderCompletionUsesOnlySlot98AndNeverReplacesADifferentExistingRecord()
        {
            var store = new SaveSlotStore(_root);
            var completion = new OriginalCompletionRecord { Inheritance = new NewGameInheritance { Money = 73 } };
            var result = store.ImportOriginalBatch(new[] { Save(1, "one") }, Valid, new[] { completion, completion });
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Imported, Is.EqualTo(2));
            Assert.That(result.Duplicates, Is.EqualTo(1));
            Assert.That(result.ImportedCompletion, Is.True);
            Assert.That(store.ReadCompletionPreview(Valid).Original.Inheritance.Money, Is.EqualTo(73));
            result = new SaveSlotStore(_root).ImportOriginalBatch(Array.Empty<GameSaveSnapshot>(), Valid, new[] { completion });
            Assert.That(result.Duplicates, Is.EqualTo(1));
            Assert.That(result.Imported, Is.Zero);
            var other = new OriginalCompletionRecord { Inheritance = new NewGameInheritance { Money = 74 } };
            result = store.ImportOriginalBatch(new[] { Save(2, "two") }, Valid, new[] { other });
            Assert.That(result.Error, Does.Contain("98"));
            Assert.That(result.Imported, Is.Zero);
            Assert.That(store.GetVisibleSlotPath(2), Is.Null);
            Assert.That(store.ReadCompletionPreview(Valid).Original.Inheritance.Money, Is.EqualTo(73));
        }

        [Test]
        public void InsufficientManualCapacityDoesNotPublishEvenAnEmptyCompletionSlot()
        {
            var store = new SaveSlotStore(_root);
            foreach (int slot in Enumerable.Range(1, SaveSlotStore.ManualSlotCount).Where(SaveManager.IsManualSaveSlot))
                store.Write(slot, Save(slot, "existing-" + slot), Valid);
            var completion = new OriginalCompletionRecord { Inheritance = new NewGameInheritance { Money = 73 } };
            var result = store.ImportOriginalBatch(new[] { Save(200, "new") }, Valid, new[] { completion });
            Assert.That(result.Error, Does.Contain("槽不足"));
            Assert.That(result.Imported, Is.Zero);
            Assert.That(store.GetVisibleSlotPath(SaveManager.CompletionSaveSlotIndex), Is.Null);
        }
#endif

        [Test]
        public async Task AsyncImportKeepsPrimaryPrecedenceAndValidatesOnTheCallingThread()
        {
            int thread = Environment.CurrentManagedThreadId;
            var store = new SaveSlotStore(_root);
            store.Write(1, Save(1, "backup"), Valid);
            store.Write(1, Save(2, "primary"), Valid);
#if PAL3A
            store.Write(98, Save(98, "unrelated"), Valid);
#endif
            bool Validate(GameSaveSnapshot snapshot)
            {
                Assert.That(Environment.CurrentManagedThreadId, Is.EqualTo(thread));
                Assert.That(snapshot.Money, Is.Not.EqualTo(98));
                return Valid(snapshot);
            }

            var archives = new[] { Save(1, "backup"), Save(2, "primary"), Save(1, "backup") };
            var result = await store.ImportOriginalBatchAsync(archives, Validate, () => true);
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Imported, Is.EqualTo(1));
            Assert.That(result.Duplicates, Is.EqualTo(2));
            Assert.That(store.Read(2, Valid).Snapshot.OriginalArchiveSha256, Is.EqualTo("backup"));

            result = await store.ImportOriginalBatchAsync(archives, Validate, () => true);
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Imported, Is.Zero);
            Assert.That(result.Duplicates, Is.EqualTo(3));
        }

        [Test]
        public async Task CancellationDuringValidationDoesNotReportACorruptArchive()
        {
            var store = new SaveSlotStore(_root);
            bool active = true;
            var result = await store.ImportOriginalBatchAsync(new[] { Save(1, "new") }, Valid, () => active,
                validateAsync: async _ =>
                {
                    await Task.Yield();
                    active = false;
                    return false;
                });
            Assert.That(result.Error, Does.Contain("游戏状态已变化"));
            Assert.That(store.GetVisibleSlotPath(1), Is.Null);
        }

        [Test]
        public async Task AsyncImportAbortsBeforePublicationOnCancellationOrSlotChange()
        {
            var store = new SaveSlotStore(_root);
            bool active = true;
            var batch = new[] { Save(1, "new") };
            var result = await store.ImportOriginalBatchAsync(batch, _ =>
            {
                active = false;
                return true;
            }, () => active);
            Assert.That(result.Error, Is.Not.Null);
            Assert.That(store.GetVisibleSlotPath(1), Is.Null);

            result = await store.ImportOriginalBatchAsync(batch, _ =>
            {
                store.Write(1, Save(3, "concurrent"), Valid);
                return true;
            }, () => true);
            Assert.That(result.Error, Does.Contain("存档槽"));
            Assert.That(store.Read(1, Valid).Snapshot.Money, Is.EqualTo(3));
            Assert.That(store.GetVisibleSlotPath(2), Is.Null);
        }

        [Test]
        public async Task AsyncImportHonorsBackupAfterInvalidPrimaryAndDiscardsCancelledStaging()
        {
            var store = new SaveSlotStore(_root);
            string directory = Path.GetDirectoryName(store.GetSlotPath(1));
            store.Write(1, Save(1, "backup"), Valid);
            store.Write(1, Save(2, "primary"), Valid);
            bool Validate(GameSaveSnapshot snapshot) => snapshot.Money == 2 ? throw new InvalidDataException() : Valid(snapshot);
            var result = await store.ImportOriginalBatchAsync(new[] { Save(1, "backup") }, Validate, () => true);
            Assert.That(result.Duplicates, Is.EqualTo(1));
            Assert.That(store.GetVisibleSlotPath(2), Is.Null);

            bool NoStagedFiles() => !Directory.EnumerateFiles(directory, ".import-*.tmp").Any();
            result = await store.ImportOriginalBatchAsync(new[] { Save(3, "new") }, Valid, NoStagedFiles);
            Assert.That(result.Error, Is.Not.Null);
            Assert.That(NoStagedFiles(), Is.True);
            Assert.That(store.GetVisibleSlotPath(2), Is.Null);
        }

        [Test]
        public async Task AsyncImportRechecksDuplicateSourceBeforeReportingSkip()
        {
            var store = new SaveSlotStore(_root);
            store.Write(1, Save(1, "same"), Valid);
            var candidate = Save(1, "same");
            bool Validate(GameSaveSnapshot value)
            {
                if (ReferenceEquals(value, candidate))
                {
                    store.Write(1, Save(2, "replacement"), Valid);
                    store.Write(1, Save(3, "replacement2"), Valid);
                }
                return Valid(value);
            }

            var result = await store.ImportOriginalBatchAsync(new[] { candidate }, Validate, () => true);
            Assert.That(result.Error, Does.Contain("存档槽"));
            Assert.That(result.Duplicates, Is.Zero);
            Assert.That(store.Read(1, Valid).Snapshot.Money, Is.EqualTo(3));
        }

        [Test]
        public async Task AsyncImportRechecksPreviouslyUnrelatedHeadersBeforePublishing()
        {
            var store = new SaveSlotStore(_root);
            store.Write(1, Save(2, "other"), Valid);
            var candidate = Save(1, "new");
            var result = await store.ImportOriginalBatchAsync(new[] { candidate }, snapshot =>
            {
                Assert.That(snapshot, Is.SameAs(candidate));
                new SaveSlotStore(_root).Write(1, Save(1, "new"), Valid);
                return true;
            }, () => true);
            Assert.That(result.Error, Does.Contain("存档槽"));
            Assert.That(store.GetVisibleSlotPath(2), Is.Null);
        }

        [Test]
        public async Task OversizedEncodedRecordPreventsPublishingEarlierRecords()
        {
            var store = new SaveSlotStore(_root);
            var large = Save(2, "large");
            large.Screenshot = new byte[SaveSlotStore.MaximumFileBytes * 3 / 4];
            var result = await store.ImportOriginalBatchAsync(new[] { Save(1, "new"), large }, Valid, () => true);
            Assert.That(result.Error, Is.Not.Null);
            Assert.That(result.Imported, Is.Zero);
            Assert.That(store.GetVisibleSlotPath(1), Is.Null);
            Assert.That(Directory.EnumerateFiles(_root, "*.tmp", SearchOption.AllDirectories), Is.Empty);
        }

        [Test]
        public void InvalidArchivePreventsAnyBatchPublicationAndCorruptSlotsStayOccupied()
        {
            var store = new SaveSlotStore(_root);
            var invalid = store.ImportOriginalBatch(new[] { Save(1), Save(-1) }, Valid);
            Assert.That(invalid.Imported, Is.Zero);
            Assert.That(store.GetVisibleSlotPath(1), Is.Null);
            Directory.CreateDirectory(Path.GetDirectoryName(store.GetSlotPath(1)));
            File.WriteAllText(store.GetSlotPath(1), "corrupt");
            var result = store.ImportOriginalBatch(new[] { Save(5, "valid") }, Valid);
            Assert.That(result.Imported, Is.EqualTo(1));
            Assert.That(File.ReadAllText(store.GetSlotPath(1)), Is.EqualTo("corrupt"));
            Assert.That(store.ReadPreview(2, Valid).Snapshot.Money, Is.EqualTo(5));
        }
    }
}
