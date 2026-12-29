// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Ui;
    using Core.FileSystem;
    using UI;
    using GameSystems.Team;
    using NUnit.Framework;
    using State;

    public sealed class NativeSaveSlotTests
    {
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), $"pal3-native-save-test-{Guid.NewGuid():N}");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Test]
        public void TitlePrefersReadableSavesUsingTheActualBackupTime()
        {
            var store = new SaveSlotStore(_root);
            int Recent() => store.MostRecentLoadableSlot(new HashSet<int>(), default).Slot;
            Assert.That(Recent(), Is.EqualTo(1));
            var save = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(12, save, IsCurrentVariant);
            var time = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(store.GetSlotPath(12), time.AddMinutes(-2));
            var bad = store.GetSlotPath(99);
            File.WriteAllText(bad, "invalid");
            Assert.That(Recent(), Is.EqualTo(12));
            File.Copy(store.GetSlotPath(12), bad + ".bak");
            File.SetLastWriteTimeUtc(bad + ".bak", time.AddMinutes(-3));
            Assert.That(Recent(), Is.EqualTo(12));
            File.SetLastWriteTimeUtc(bad + ".bak", time.AddMinutes(-1));
            Assert.That(Recent(), Is.EqualTo(99));
            Assert.That(store.MostRecentLoadableSlot(new HashSet<int>(), default).Preview?.Backup, Is.True);
            File.Copy(store.GetSlotPath(12), store.GetSlotPath(0));
            File.SetLastWriteTimeUtc(store.GetSlotPath(0), time);
            Assert.That(Recent(), Is.Zero, "Continue selects the newest readable save across manual and automatic slots.");
            File.Delete(bad + ".bak");
            File.Delete(store.GetSlotPath(12));
            Assert.That(Recent(), Is.Zero, "A legacy automatic save is still loadable.");
            store.Write(100, save, IsCurrentVariant);
            File.SetLastWriteTimeUtc(store.GetSlotPath(100), time.AddMinutes(1));
            Assert.That(Recent(), Is.EqualTo(100));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ContinueCanReadTheValidFileWhenItsPartnerIsUnavailable(bool backup)
        {
            var store = new SaveSlotStore(_root);
            var save = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            Assert.That(store.Write(12, save, IsCurrentVariant), Is.True);
            string path = store.GetSlotPath(12);
            if (backup)
                File.Move(path, path + ".bak");
            string unavailable = backup ? path : path + ".bak";
            Directory.CreateDirectory(unavailable);

            var (slot, recent) = store.MostRecentLoadableSlot(null, default);
            Assert.That(slot, Is.EqualTo(12));
            var preview = recent.Value;
            Assert.That(preview.Backup, Is.EqualTo(backup));
            var selected = preview.Revision.ForSelection(preview.Backup);
            var loaded = store.ReadForLoad(slot, IsCurrentVariant, selected);
            Assert.That(loaded.Snapshot.Money, Is.EqualTo(17));
            var card = SaveManager.BuildSlotCardData(slot, selected, loaded.Snapshot, preview.Modified, backup, _ => 1);
            Assert.That(card.CanSaveManual, Is.False);

            Directory.Delete(unavailable);
            Assert.That(store.ReadForLoad(slot, IsCurrentVariant, selected).SlotChanged, Is.True);
        }

        [Test]
        public void TitleSkipsUnknownLeaderInANewerPrimary()
        {
            var store = new SaveSlotStore(_root);
            var save = new GameSaveSnapshot { City = "m01", Scene = "2" };
            Assert.That(store.Write(12, save, IsCurrentVariant), Is.True);
            File.SetLastWriteTimeUtc(store.GetSlotPath(12), DateTime.UtcNow.AddMinutes(-1));
            save.Player = 999;
            Assert.That(store.Write(99, save, IsCurrentVariant), Is.True);
            Assert.That(store.MostRecentLoadableSlot(new HashSet<int>(), default).Slot, Is.EqualTo(12));
        }

        [TestCase(0, 0)]
        [TestCase(0, 101)]
        [TestCase(0, null)]
        [TestCase(999, 25)]
        public void TitleRecoversBackupWhenProgressIsInvalid(int actor, int? level)
        {
            var store = new SaveSlotStore(_root);
            var save = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            save.Progress[0] = new PlayerProgressManager.ActorProgress { Level = 25 };
            Assert.That(store.Write(99, save, IsCurrentVariant), Is.True);
            save.Progress[actor] = level.HasValue ? new PlayerProgressManager.ActorProgress { Level = level.Value } : null;
            Assert.That(store.Write(99, save, IsCurrentVariant), Is.True);

            var recent = store.MostRecentLoadableSlot(null, default);
            Assert.That(recent.Slot, Is.EqualTo(99));
            Assert.That(recent.Preview.Value.Backup, Is.True);
            Assert.That(recent.Preview.Value.Entry.Progress[0].Level, Is.EqualTo(25));
        }

        [TestCase(99)]
#if PAL3A
        [TestCase(SaveManager.CompletionSaveSlotIndex)]
#endif
        public void TitleRanksOlderBackupByItsOwnTimeWhenPrimaryHasNegativeExperience(int slot)
        {
            var store = new SaveSlotStore(_root);
            var save = new GameSaveSnapshot { City = "m01", Scene = "2" };
            save.Progress[0] = new PlayerProgressManager.ActorProgress { Level = 25, Experience = 0 };
            Assert.That(store.Write(12, save, IsCurrentVariant), Is.True);
            Assert.That(store.Write(slot, save, IsCurrentVariant), Is.True);
            var now = DateTime.UtcNow;
            var path = store.GetSlotPath(slot);
            File.SetLastWriteTimeUtc(path, now.AddMinutes(-2));
            File.SetLastWriteTimeUtc(store.GetSlotPath(12), now.AddMinutes(-1));

            save.Progress[0].Experience = -1;
            Assert.That(store.Write(slot, save, IsCurrentVariant), Is.True);
            Assert.That(store.MostRecentLoadableSlot(null, default).Slot, Is.EqualTo(12));

            File.SetLastWriteTimeUtc(path + ".bak", now.AddSeconds(-30));
            var recent = store.MostRecentLoadableSlot(null, default);
            Assert.That(recent.Slot, Is.EqualTo(slot));
            Assert.That(recent.Preview.Value.Backup, Is.True);
            Assert.That(recent.Preview.Value.Entry.Progress[0].Experience, Is.Zero);
        }

        [TestCase(1, 1)]
        [TestCase(1, 6)]
        [TestCase(999, 2)]
        public void TitleRecoversBackupWhenNewerFormationIsInvalid(int actor, int position)
        {
            var store = new SaveSlotStore(_root);
            var save = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            save.Formation[0] = 1;
            Assert.That(store.Write(99, save, IsCurrentVariant), Is.True);
            save.Formation[actor] = position;
            Assert.That(store.Write(99, save, IsCurrentVariant), Is.True);

            var recent = store.MostRecentLoadableSlot(null, default);
            Assert.That(recent.Slot, Is.EqualTo(99));
            Assert.That(recent.Preview.Value.Backup, Is.True);
            Assert.That(recent.Preview.Value.Entry.Formation.Count, Is.EqualTo(1));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void TitleRespectsValidatedCardsOnlyWhileBothFilesMatch(bool hasBackup, bool unavailableBackup)
        {
            var store = new SaveSlotStore(_root);
            var save = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            var now = DateTime.UtcNow;
            Assert.That(store.Write(12, save, IsCurrentVariant), Is.True);
            File.SetLastWriteTimeUtc(store.GetSlotPath(12), now.AddMinutes(-2));
            if (hasBackup)
            {
                File.Copy(store.GetSlotPath(12), store.GetSlotPath(99) + ".bak");
                File.SetLastWriteTimeUtc(store.GetSlotPath(99) + ".bak", now.AddMinutes(-3));
            }
            save.Money = 18;
            Assert.That(store.Write(99, save, IsCurrentVariant), Is.True);
            if (unavailableBackup)
                Directory.CreateDirectory(store.GetSlotPath(99) + ".bak");
            var validated = store.ReadPreview(99, snapshot => snapshot.Money != 18);
            Assert.That(validated.RecoveredBackup, Is.EqualTo(hasBackup));
            var cards = new SaveManager.SaveSlotCardData[SaveSlotStore.ManualSlotCount + SaveSlotStore.AutoSaveSlots.Length];
            cards[99] = SaveManager.BuildSlotCardData(99, validated.Revision, validated.Snapshot,
                validated.Modified, validated.RecoveredBackup, _ => 1);
            Assert.That(cards[99].CanSaveManual, Is.False);
            Assert.That(store.MostRecentLoadableSlot(null, default, cards).Slot, Is.EqualTo(12));

            // Even an equally sized replacement with the same timestamp invalidates the verdict.
            var path = store.GetSlotPath(99);
            var time = File.GetLastWriteTimeUtc(path);
            File.Copy(store.GetSlotPath(12), path, overwrite: true);
            File.SetLastWriteTimeUtc(path, time);
            Assert.That(store.MostRecentLoadableSlot(null, default, cards).Slot, Is.EqualTo(99));
        }

        [Test]
        public void TitleSkipsFailedRestoreUntilSlotChanges()
        {
            var store = new SaveSlotStore(_root);
            var save = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(99, save, IsCurrentVariant);
            save.Money = 18;
            store.Write(99, save, IsCurrentVariant);
            store.Write(12, save, IsCurrentVariant);
            var time = DateTime.UtcNow;
            var path = store.GetSlotPath(99);
            File.SetLastWriteTimeUtc(path + ".bak", time.AddMinutes(-2));
            File.SetLastWriteTimeUtc(store.GetSlotPath(12), time.AddMinutes(-1));
            File.SetLastWriteTimeUtc(path, time);

            var primary = store.ReadPreview(99, IsCurrentVariant);
            var cards = new SaveManager.SaveSlotCardData[SaveSlotStore.ManualSlotCount + SaveSlotStore.AutoSaveSlots.Length];
            cards[99] = SaveManager.BuildSlotCardData(99, primary.Revision, primary.Snapshot, primary.Modified, false, _ => 1);
            store.RecordRestoreFailure(99, primary.Revision, backupFailed: false);
            Assert.That(store.MostRecentLoadableSlot(null, default, cards).Slot, Is.EqualTo(12));

            File.Delete(store.GetSlotPath(12));
            var backup = store.MostRecentLoadableSlot(null, default, cards).Preview.Value;
            Assert.That(backup.Backup, Is.True);
            Assert.That(store.ReadForLoad(99, IsCurrentVariant, backup.Revision.ForSelection(true)).Snapshot.Money, Is.EqualTo(17));
            var manual = store.ReadListPreview(99, null);
            Assert.That(store.ReadForLoad(99, IsCurrentVariant, manual.Revision.ForSelection(false)).Snapshot.Money, Is.EqualTo(18));

            store.RecordRestoreFailure(99, backup.Revision, backupFailed: true);
            Assert.That(store.MostRecentLoadableSlot(null, default, cards).Preview, Is.Null);
            store.ClearRestoreFailure(99);
            Assert.That(store.MostRecentLoadableSlot(null, default).Preview.Value.Backup, Is.False);

            store.RecordRestoreFailure(99, primary.Revision, backupFailed: true);
            File.Copy(path + ".bak", path, overwrite: true);
            File.SetLastWriteTimeUtc(path, time);
            Assert.That(store.MostRecentLoadableSlot(null, default, cards).Preview.Value.Entry.Money, Is.EqualTo(17));
        }

        [Test]
        public void ProjectedPrimaryCannotAuthorizeOperationsOnValidatedBackup()
        {
            var store = new SaveSlotStore(_root);
            var save = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, save, IsCurrentVariant);
            save.Money = 18;
            store.Write(1, save, IsCurrentVariant);
            var preview = store.ReadListPreview(1, null);
            Assert.That(preview.Entry.Money, Is.EqualTo(18));
            var selected = preview.Revision.ForSelection(preview.Backup);
            bool Validate(GameSaveSnapshot value) => value.Money != 18;
            Assert.That(store.ReadForLoad(1, Validate, selected).SlotChanged, Is.True);
            Assert.That(store.Delete(1, Validate, selected), Is.EqualTo(SaveSlotStore.DeleteOutcome.SlotChanged));
            save.Money = 19;
            Assert.That(store.Write(1, save, Validate, expectedRevision: selected), Is.False);

            var verified = store.ReadPreview(1, Validate);
            Assert.That(verified.Revision.Matches(selected), Is.True);
            Assert.That(verified.RecoveredBackup, Is.True);
            var approved = verified.Revision.ForSelection(verified.RecoveredBackup);
            Assert.That(store.ReadForLoad(1, Validate, approved).Snapshot.Money, Is.EqualTo(17));
            Assert.That(store.Delete(1, Validate, approved), Is.EqualTo(SaveSlotStore.DeleteOutcome.Deleted));
        }

        [Test]
        public void ListPreviewTracksBothFilesEvenWhenSizeAndTimestampAreUnchanged()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            snapshot.Progress[0] = new PlayerProgressManager.ActorProgress { Level = 25 };
            store.Write(1, snapshot, IsCurrentVariant);
            var first = store.ReadListPreview(1, null);
            Assert.That(first.Entry.Progress[0].Level, Is.EqualTo(25));
            Assert.That(first.Revision.Matches(store.ReadPreview(1, IsCurrentVariant).Revision), Is.True);
            Assert.That(store.ReadListPreview(1, first.Revision).Entry, Is.Null, "Reuse the existing card.");

            string path = store.GetSlotPath(1);
            DateTime timestamp = File.GetLastWriteTimeUtc(path);
            snapshot.Money = 42;
            store.Write(2, snapshot, IsCurrentVariant);
            File.Copy(store.GetSlotPath(2), path, true);
            File.SetLastWriteTimeUtc(path, timestamp);
            var replaced = store.ReadListPreview(1, first.Revision);
            Assert.That(replaced.Entry.Money, Is.EqualTo(42));
            File.Copy(path, path + ".bak");
            var backed = store.ReadListPreview(1, replaced.Revision);
            Assert.That(backed.Revision.Matches(replaced.Revision), Is.False);
            File.WriteAllText(path, "invalid");
            var recovered = store.ReadListPreview(1, backed.Revision);
            Assert.That(recovered.Backup, Is.True);
            Assert.That(recovered.Entry.Money, Is.EqualTo(42));
            File.Delete(path + ".bak");
            var damaged = store.ReadListPreview(1, recovered.Revision);
            Assert.That(damaged.Entry, Is.Null);
            Assert.That(damaged.Revision.Occupied, Is.True);
        }

        [Test]
        public void NinetyNineManualSlotsKeepLegacyPathsAndRoundTripTheLastSlot()
        {
            var store = new SaveSlotStore(_root);
            Assert.That(SaveSlotStore.ManualSlotCount, Is.EqualTo(99));

            for (int slot = 0; slot <= 5; slot++)
            {
                Assert.That(Path.GetFileName(store.GetSlotPath(slot)), Is.EqualTo($"slot_{slot}.save"));
            }

            int lastSlot = SaveSlotStore.ManualSlotCount;
            Assert.That(Path.GetFileName(store.GetSlotPath(lastSlot)), Is.EqualTo($"slot_{lastSlot}.save"));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.GetSlotPath(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.GetSlotPath(lastSlot + SaveSlotStore.AutoSaveSlots.Length));

            var snapshot = new GameSaveSnapshot { City = "q01", Scene = "yn09a", Money = 321 };
            Assert.That(store.Write(lastSlot, snapshot, IsCurrentVariant), Is.True);
            var (restored, recoveredBackup) = store.Read(lastSlot, IsCurrentVariant);
            Assert.That(recoveredBackup, Is.False);
            Assert.That(restored.Money, Is.EqualTo(321));
        }

        [Test]
        public void DeleteRemovesPrimaryBackupAndRestoreMarkerWithMatchingRevision()
        {
            var store = new SaveSlotStore(_root);
            int slot = SaveSlotStore.ManualSlotCount;
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(slot, snapshot, IsCurrentVariant);
            snapshot.Money = 42;
            store.Write(slot, snapshot, IsCurrentVariant);

            Assert.That(store.Read(slot, IsCurrentVariant, out string checksum).Snapshot.Money, Is.EqualTo(42));
            store.MarkPrimaryRestoreFailed(slot, checksum);

            string primaryPath = store.GetSlotPath(slot);
            Assert.That(File.Exists(primaryPath), Is.True);
            Assert.That(File.Exists(primaryPath + ".bak"), Is.True);
            Assert.That(File.Exists(primaryPath + ".restore-failed"), Is.True);

            var preview = store.ReadPreview(slot, IsCurrentVariant);
            Assert.That(preview.Revision.Occupied, Is.True);
            Assert.That(preview.Revision.CanVerify, Is.True);

            SaveSlotStore.DeleteOutcome outcome = store.Delete(slot, IsCurrentVariant, preview.Revision);
            Assert.That(outcome, Is.EqualTo(SaveSlotStore.DeleteOutcome.Deleted));
            Assert.That(File.Exists(primaryPath), Is.False);
            Assert.That(File.Exists(primaryPath + ".bak"), Is.False);
            Assert.That(File.Exists(primaryPath + ".restore-failed"), Is.False);
            Assert.That(store.GetVisibleSlotPath(slot), Is.Null);
            Assert.That(store.Read(slot, IsCurrentVariant).Snapshot, Is.Null);
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(primaryPath), "*.del.tmp"), Is.Empty);

            // Reusing the stale revision reports SlotChanged; an empty revision reports NotOccupied.
            Assert.That(store.Delete(slot, IsCurrentVariant, preview.Revision),
                Is.EqualTo(SaveSlotStore.DeleteOutcome.SlotChanged));
            var emptyPreview = store.ReadPreview(slot, IsCurrentVariant);
            Assert.That(store.Delete(slot, IsCurrentVariant, emptyPreview.Revision),
                Is.EqualTo(SaveSlotStore.DeleteOutcome.NotOccupied));
        }

        [Test]
        public void DeleteRejectsRevisionMismatchesOnPrimaryOrBackupWithoutTouchingFiles()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(2, snapshot, IsCurrentVariant);
            snapshot.Money = 42;
            store.Write(2, snapshot, IsCurrentVariant);

            string primaryPath = store.GetSlotPath(2);
            string backupPath = primaryPath + ".bak";

            var displayed = store.ReadPreview(2, IsCurrentVariant);
            File.SetLastWriteTimeUtc(primaryPath, File.GetLastWriteTimeUtc(primaryPath).AddMinutes(2));
            Assert.That(store.Delete(2, IsCurrentVariant, displayed.Revision),
                Is.EqualTo(SaveSlotStore.DeleteOutcome.SlotChanged));
            Assert.That(File.Exists(primaryPath), Is.True);
            Assert.That(File.Exists(backupPath), Is.True);

            displayed = store.ReadPreview(2, IsCurrentVariant);
            File.SetLastWriteTimeUtc(backupPath, File.GetLastWriteTimeUtc(backupPath).AddMinutes(2));
            Assert.That(store.Delete(2, IsCurrentVariant, displayed.Revision),
                Is.EqualTo(SaveSlotStore.DeleteOutcome.SlotChanged));
            Assert.That(File.Exists(primaryPath), Is.True);
            Assert.That(File.Exists(backupPath), Is.True);

            displayed = store.ReadPreview(2, IsCurrentVariant);
            snapshot.Money = 99;
            new SaveSlotStore(_root).Write(2, snapshot, IsCurrentVariant);
            Assert.That(store.Delete(2, IsCurrentVariant, displayed.Revision),
                Is.EqualTo(SaveSlotStore.DeleteOutcome.SlotChanged));
            Assert.That(store.Read(2, IsCurrentVariant).Snapshot.Money, Is.EqualTo(99));
            Assert.That(store.ReadBackup(2, IsCurrentVariant).Money, Is.EqualTo(42));
        }

        [Test]
        public void DeleteRemovesRecoveredBackupAndDamagedPrimaryTogether()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(3, snapshot, IsCurrentVariant);
            snapshot.Money = 42;
            store.Write(3, snapshot, IsCurrentVariant);

            string primaryPath = store.GetSlotPath(3);
            File.WriteAllBytes(primaryPath, new byte[] { 0xff, 0xfe });

            var recovered = store.ReadPreview(3, IsCurrentVariant);
            Assert.That(recovered.RecoveredBackup, Is.True);
            Assert.That(recovered.Snapshot.Money, Is.EqualTo(17));

            Assert.That(store.Delete(3, IsCurrentVariant, recovered.Revision),
                Is.EqualTo(SaveSlotStore.DeleteOutcome.Deleted));
            Assert.That(File.Exists(primaryPath), Is.False);
            Assert.That(File.Exists(primaryPath + ".bak"), Is.False);
        }

        [Test]
        public void CorruptUnverifiableAndNewerVersionSlotsAreNeverDeletedOrProtectedOverwritten()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(4, snapshot, IsCurrentVariant);
            string primaryPath = store.GetSlotPath(4);
            string backupPath = primaryPath + ".bak";

            // Corrupt primary + corrupt backup: protected from both delete and allowOverwriteCorrupt=false write.
            byte[] corruptBytes = { 0xde, 0xad, 0xbe, 0xef };
            File.WriteAllBytes(primaryPath, corruptBytes);
            File.WriteAllBytes(backupPath, corruptBytes);

            var corruptPreview = store.ReadPreview(4, IsCurrentVariant);
            Assert.That(corruptPreview.Revision.Occupied, Is.True);
            Assert.That(corruptPreview.Revision.CanVerify, Is.True);
            Assert.That(corruptPreview.Snapshot, Is.Null);

            Assert.That(store.Delete(4, IsCurrentVariant, corruptPreview.Revision),
                Is.EqualTo(SaveSlotStore.DeleteOutcome.ProtectedCorrupt));
            Assert.Throws<InvalidDataException>(() => store.Write(4, snapshot, IsCurrentVariant,
                expectedRevision: corruptPreview.Revision, allowOverwriteCorrupt: false));
            Assert.That(File.ReadAllBytes(primaryPath), Is.EqualTo(corruptBytes));
            Assert.That(File.ReadAllBytes(backupPath), Is.EqualTo(corruptBytes));

            // Valid primary + newer-version backup: protected from delete.
            File.Delete(backupPath);
            store.Write(4, snapshot, IsCurrentVariant, allowOverwriteCorrupt: true);
            string newerPayload = $"{{\"Version\":{GameSaveSnapshot.LatestSupportedVersion + 1}}}";
            using var sha256 = SHA256.Create();
            string digest = BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(newerPayload)))
                .Replace("-", string.Empty);
            string futureFile = $"PAL3SAVE {digest}\n{newerPayload}";
            File.WriteAllText(backupPath, futureFile);

            var newerPreview = store.ReadPreview(4, IsCurrentVariant);
            Assert.That(newerPreview.Revision.CanVerify, Is.True);
            Assert.That(store.Delete(4, IsCurrentVariant, newerPreview.Revision),
                Is.EqualTo(SaveSlotStore.DeleteOutcome.ProtectedNewerVersion));
            Assert.That(File.Exists(primaryPath), Is.True);
            Assert.That(File.ReadAllText(backupPath), Is.EqualTo(futureFile));

            // Oversized backup -> unverifiable: protected from both delete and write.
            using (var oversized = File.Open(backupPath, FileMode.Create))
            {
                oversized.SetLength(17 * 1024 * 1024);
            }

            var unverifiable = store.ReadPreview(4, IsCurrentVariant);
            Assert.That(unverifiable.Revision.Occupied, Is.True);
            Assert.That(unverifiable.Revision.CanVerify, Is.False);
            Assert.That(store.Delete(4, IsCurrentVariant, unverifiable.Revision),
                Is.EqualTo(SaveSlotStore.DeleteOutcome.Unverifiable));
            Assert.That(store.Write(4, snapshot, IsCurrentVariant, expectedRevision: unverifiable.Revision,
                allowOverwriteCorrupt: false), Is.False);
            Assert.That(File.Exists(primaryPath), Is.True);
            Assert.That(File.Exists(backupPath), Is.True);
        }

        [Test]
        public void CompetingWriterLockPreventsDeleteWithoutModifyingFiles()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 55 };
            store.Write(5, snapshot, IsCurrentVariant);
            var preview = store.ReadPreview(5, IsCurrentVariant);

            string primaryPath = store.GetSlotPath(5);
            using var writerLock = new FileStream(primaryPath + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var otherStore = new SaveSlotStore(_root);
            Assert.Catch<IOException>(() => otherStore.Delete(5, IsCurrentVariant, preview.Revision));
            Assert.That(otherStore.Read(5, IsCurrentVariant).Snapshot.Money, Is.EqualTo(55));
        }

#if PAL3A
        [TestCase(false)]
        [TestCase(true)]
        public void TitleRejectsDamagedOrdinarySaveInCompletionSlot(bool hasBackup)
        {
            var store = new SaveSlotStore(_root);
            const int slot = SaveManager.CompletionSaveSlotIndex;
            var save = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            Assert.That(store.Write(12, save, IsCurrentVariant), Is.True);
            File.SetLastWriteTimeUtc(store.GetSlotPath(12), DateTime.UtcNow.AddMinutes(-2));
            if (hasBackup)
                Assert.That(store.Write(slot, save, IsCurrentVariant), Is.True);

            save.Money = -1;
            Assert.That(store.Write(slot, save, IsCurrentVariant), Is.True);
            var recent = store.MostRecentLoadableSlot(new HashSet<int>(), default);
            Assert.That(recent.Slot, Is.EqualTo(hasBackup ? slot : 12));
            Assert.That(recent.Preview.Value.Backup, Is.EqualTo(hasBackup));
            Assert.That(recent.Preview.Value.Entry.Money, Is.EqualTo(17));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void CompletionOnlyRecordsCannotBeDeletedOrLoadedThroughAnOrdinaryBackup(int layout)
        {
            bool Ordinary(GameSaveSnapshot save) => IsCurrentVariant(save) && save.City == "m01";
            bool Completion(GameSaveSnapshot save) => IsCurrentVariant(save) && save.CompletionSave;
            var store = new SaveSlotStore(_root) { CompletionSnapshotValidator = Completion };
            var ordinary = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            Assert.That(store.Write(98, ordinary, Ordinary), Is.True);
            var stale = store.ReadPreview(98, Ordinary).Revision;
            Assert.That(store.ReadForLoad(98, Ordinary, stale).Snapshot.Money, Is.EqualTo(17));
            var completion = new GameSaveSnapshot { City = "completion_only", Scene = "record", CompletionSave = true, Money = 42 };
            Assert.That(store.Write(98, completion, save => Ordinary(save) || Completion(save)), Is.True);
            string path = store.GetSlotPath(98);
            if (layout == 1)
            {
                File.Copy(path, path + ".bak", overwrite: true);
                File.WriteAllText(path, "damaged primary");
            }
            else if (layout == 2)
                File.Delete(path + ".bak");
            byte[] primary = File.ReadAllBytes(path);
            byte[] backup = File.Exists(path + ".bak") ? File.ReadAllBytes(path + ".bak") : null;
            var reopened = new SaveSlotStore(_root) { CompletionSnapshotValidator = Completion };
            Assert.That(reopened.MostRecentLoadableSlot(new HashSet<int>(), default).Slot, Is.EqualTo(1));
            var card = reopened.ReadCompletionPreview(save => Ordinary(save) || Completion(save));
            Assert.That(card.Snapshot.CompletionSave, Is.True);
            Assert.That(card.RecoveredBackup, Is.EqualTo(layout == 1));
            if (layout == 0)
                Assert.That(reopened.ReadPreview(98, Ordinary).Snapshot.Money, Is.EqualTo(17),
                    "The ordinary validator alone would otherwise select the older backup.");
            Assert.That(reopened.ReadForLoad(98, Ordinary, card.Revision).Snapshot, Is.Null);
            Assert.That(reopened.ReadForLoad(98, Ordinary, card.Revision).SlotChanged, Is.False);
            Assert.That(reopened.Delete(98, Ordinary, stale), Is.EqualTo(SaveSlotStore.DeleteOutcome.SlotChanged));
            Assert.That(reopened.Delete(98, Ordinary, card.Revision), Is.EqualTo(SaveSlotStore.DeleteOutcome.ProtectedCompletion));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(primary));
            Assert.That(File.Exists(path + ".bak"), Is.EqualTo(backup != null));
            if (backup != null)
                Assert.That(File.ReadAllBytes(path + ".bak"), Is.EqualTo(backup));
        }
#endif

#if PAL3
        [TestCase("m16", "5", "神树伍层")]
        [TestCase("M17", "1", "锁妖塔拾层")]
        [TestCase("m17", "3", "锁妖塔捌层")]
        [TestCase("M17", "10", "锁妖塔壹层")]
        [TestCase("m10", "1", "古藤林西北部")]
        [TestCase("M10", "5", "古藤林西南部")]
        [TestCase("M08", "1b", "九顶山上层")]
        [TestCase("m15", "c1", "神魔之井己")]
        [TestCase("M19", "4", "灵山仙人洞水幕厅")]
        [TestCase("m16", "unknown", "神树")]
        [TestCase("q01", "b", "渝州北部")]
        [TestCase("Q01", "BA", "渝州北部")]
        [TestCase("Q01", "S", "渝州上层")]
        [TestCase("q01", "xa", "渝州西南")]
        [TestCase("Q01", "YN11", "永安当大仓库壹层")]
        [TestCase("q01", "yn12", "永安当大仓库贰层")]
        [TestCase("Q01", "YN13", "永安当大仓库叁层")]
        [TestCase("Q01", "YN15", "永安当小仓库贰层")]
        [TestCase("Q02", "N08", "宾化仓库贰楼")]
        [TestCase("Q03", "N05", "虎踞镖局贰楼客厅")]
        [TestCase("Q08", "Q08F", "蜀山派")]
        [TestCase("Q09", "FA", "雷州刺史府")]
        [TestCase("Q09", "CN11", "临风楼贰楼包厢")]
        [TestCase("Q14", "N03", "鬼界赵无延家贰楼")]
        [TestCase("Q16", "N07", "听潮居贰楼走廊")]
        [TestCase("q01", "yn09a", "渝州")]
        [TestCase("custom", "Room", "custom/Room")]
#elif PAL3A
        [TestCase("m04", "1", "少阳三焦一")]
        [TestCase("M04", "2", "少阳三焦二")]
        [TestCase("m04", "4", "少阳三焦")]
        [TestCase("M08", "1", "双溪")]
        [TestCase("m11", "10", "锁妖塔十层")]
        [TestCase("m16", "2", "少阳参天树洞一")]
        [TestCase("m17", "3", "厥阴蔽日西南部")]
        [TestCase("M19", "5a", "妖居甲")]
        [TestCase("m19", "5H", "妖居辛")]
        [TestCase("m19", "6a", "妖居子")]
        [TestCase("M19", "6n", "妖居癸")]
        [TestCase("q02", "xH", "蜀山西侧")]
        [TestCase("q02", "yty", "御风台")]
        [TestCase("q02", "z", "醮坛")]
        [TestCase("q04", "ny", "里蜀山内城")]
        [TestCase("q04", "WN", "里蜀山外城南部")]
        [TestCase("custom", "Room", "custom/Room")]
#endif
        public void SlotLocationUsesSavedAreaInListAndConfirmation(string city, string scene, string expected)
        {
            var snapshot = new GameSaveSnapshot { City = city, Scene = scene };
            var card = SaveManager.BuildSlotCardData(7, new SaveSlotStore.SlotRevision("primary", null),
                snapshot, DateTime.Today, recoveredBackup: true, defaultLevelResolver: _ => 1);
            Assert.That(card.Location, Is.EqualTo(expected));
            Assert.That(MainMenu.FormatSlotConfirmSummary(card), Does.Contain(expected));
        }

        [Test]
        public void SlotCardDataUsesOnlyPersistedSnapshotPartyMoneyAndTimestamp()
        {
            var snapshot = new GameSaveSnapshot
            {
                City = "q01",
                Scene = "yn09a",
                Player = 0,
                Money = 12345,
                Formation = new Dictionary<int, int>
                {
                    [3] = 2,
                    [0] = 0,
                    [2] = 4,
                },
                Progress = new Dictionary<int, PlayerProgressManager.ActorProgress>
                {
                    [0] = new PlayerProgressManager.ActorProgress { Level = 24 },
                    [3] = new PlayerProgressManager.ActorProgress { Level = 19 },
                },
            };

            var modified = new DateTime(2026, 5, 1, 14, 35, 0, DateTimeKind.Local);
            var revision = new SaveSlotStore.SlotRevision("primary-hash:1", null);
            SaveManager.SaveSlotCardData card = SaveManager.BuildSlotCardData(
                slot: 7,
                revision,
                snapshot,
                modified,
                recoveredBackup: true,
                defaultLevelResolver: _ => throw new AssertionException("The saved leader level is already available."));

            Assert.That(card.Readable, Is.True);
            Assert.That(card.RecoveredBackup, Is.True);
            Assert.That(card.Money, Is.EqualTo(12345));
            Assert.That(card.Modified, Is.EqualTo(modified));
            Assert.That(card.LeaderActorId, Is.EqualTo(0));
            Assert.That(card.LeaderLevel, Is.EqualTo(24));
            string summary = MainMenu.FormatSlotConfirmSummary(card);
            Assert.That(summary, Does.Contain("存档位 07"));
            Assert.That(summary, Does.Contain("12,345"));
            Assert.That(summary, Does.Contain("2026/05/01 14:35"));
            Assert.That(summary, Does.Contain("备份恢复"));
        }

        [Test]
        public void ManualSaveSlotsExcludeAutomaticHistory()
        {
            int[] manual = SaveSlotStore.ManualSlots.ToArray();
            Assert.That(manual, Is.EqualTo(Enumerable.Range(1, 99)));
            Assert.That(manual.Intersect(SaveSlotStore.AutoSaveSlots), Is.Empty);
        }

        [Test, Category("LocalGameData")]
        public void ReleasedAtlasContainsSaveEditorPortraits()
        {
#if PAL3
            string variant = "PAL3";
#elif PAL3A
            string variant = "PAL3A";
#endif
            string root = Environment.GetEnvironmentVariable(variant + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root))
            {
                Assert.Ignore("Set the game data root to validate native save UI atlas resources.");
            }

            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount(@"basedata/basedata.cpk", 936);

#if PAL3
            var atlas = UiAtlas.ReadTli(Encoding.GetEncoding(936).GetString(
                files.ReadAllBytes(@"basedata.cpk\ui\UILib\UI_opt.tli")));
#elif PAL3A
            var atlas = UiAtlas.ReadUiArtist(Encoding.GetEncoding(936).GetString(
                files.ReadAllBytes(@"basedata.cpk\ui\UIArtist.plug")));
#endif
            for (int actorId = 0; actorId < 5; actorId++)
            {
                string portrait = UiAtlasEntry.Normalize(MainMenu.GetSavePortraitArtPath(actorId));
                Assert.That(atlas.ContainsKey(portrait), Is.True, portrait);
            }
        }

        private static bool IsCurrentVariant(GameSaveSnapshot snapshot)
        {
            return snapshot.Game == GameSaveSnapshot.CurrentGame &&
                snapshot.Version == GameSaveSnapshot.CurrentVersion;
        }
    }
}
