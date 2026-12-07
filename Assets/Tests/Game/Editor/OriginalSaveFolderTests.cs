// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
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
