// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using NUnit.Framework;
    using State;

    public sealed class SaveSlotTests
    {
        private string _root;

        [SetUp]
        public void SetUp() => _root = Path.Combine(Path.GetTempPath(), $"pal3-save-test-{Guid.NewGuid():N}");

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        [Test]
        public void NewProcessCanReadStructuredStateAndRecoverLastGoodBackup()
        {
            var store = new SaveSlotStore(_root);
            var first = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            first.Items.Add(6201, 3);
            first.Actors.Add(0, new SavedSceneActor { Active = true, Layer = 1, X = 0.3f, Y = 2f, Z = -9.2f });
            first.World.Add(new SavedSceneObject
            {
                City = "m01",
                Scene = "1",
                Id = 5,
                State = new SceneObjectStateOverride { IsActivated = false, TimesCount = 0 }
            });
            first.Monsters.Add(new SavedSceneMonster { City = "m01", Scene = "1", Id = 29, Active = false });
            store.Write(1, first, IsCurrentVariant);

            var reopened = new SaveSlotStore(_root);
            var (restored, recoveredBackup) = reopened.Read(1, IsCurrentVariant);
            Assert.That(recoveredBackup, Is.False);
            Assert.That(restored.Items[6201], Is.EqualTo(3));
            Assert.That(restored.Actors[0].X, Is.EqualTo(0.3f));
            Assert.That(restored.World[0].State.IsActivated, Is.False);
            Assert.That(restored.Monsters.Count, Is.EqualTo(1));
            Assert.That(restored.Monsters[0].Scene, Is.EqualTo("1"));
            Assert.That(restored.Monsters[0].Id, Is.EqualTo(29));
            Assert.That(restored.Monsters[0].Active, Is.False);

            first.Money = 25;
            reopened.Write(1, first, IsCurrentVariant);
            File.WriteAllText(store.GetSlotPath(1), "interrupted");
            var recovered = reopened.Read(1, IsCurrentVariant);
            Assert.That(recovered.Snapshot.Money, Is.EqualTo(17));
            Assert.That(recovered.RecoveredBackup, Is.True);

            first.Money = 41;
            reopened.Write(1, first, IsCurrentVariant);
            Assert.That(reopened.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(41));
            File.WriteAllText(store.GetSlotPath(1), "damaged");
            Assert.That(reopened.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(17));
        }

        [Test]
        public void OutOfRangeIntegerInChecksummedPrimaryFallsBackToBackup()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Money = 25;
            store.Write(1, snapshot, IsCurrentVariant);

            string path = store.GetSlotPath(1);
            string primary = File.ReadAllText(path).Split('\n', 2)[1];
            string damaged = primary.Replace("\"Money\": 25", "\"Money\": 9999999999999999999999999");
            Assert.That(damaged, Is.Not.EqualTo(primary));
            using var sha256 = SHA256.Create();
            string digest = BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(damaged))).Replace("-", string.Empty);
            File.WriteAllText(path, $"PAL3SAVE {digest}\n{damaged}");

            var (restored, recoveredBackup) = store.Read(1, IsCurrentVariant);
            Assert.That(recoveredBackup, Is.True);
            Assert.That(restored.Money, Is.EqualTo(17));
        }

        [TestCase(0)]
        [TestCase(4097)]
        [TestCase(16 * 1024 * 1024)]
        public void StreamingReadAcceptsDataUpToTheLimit(int length)
        {
            int consumed = 0;
            byte[] data = SaveSlotStore.ReadBounded((block, count) =>
            {
                int available = Math.Min(length - consumed, Math.Min(8192, count));
                Array.Fill(block, (byte)0x3A, 0, available);
                consumed += available;
                return available;
            });

            Assert.That(data.Length, Is.EqualTo(length));
            Assert.That(consumed, Is.EqualTo(length));
            if (length > 0)
                Assert.That(data[^1], Is.EqualTo(0x3A));
        }

        [Test]
        public void StreamingReadStopsOnTheFirstByteBeyondTheLimit()
        {
            const int limit = 16 * 1024 * 1024;
            int requested = 0;
            Assert.Throws<InvalidDataException>(() => SaveSlotStore.ReadBounded((_, count) =>
            {
                requested += count;
                return count;
            }));

            Assert.That(requested, Is.EqualTo(limit + 1));
        }

        [Test]
        public void FailedSceneRestoreKeepsGoodBackupAfterReopeningStore()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Money = 25;
            store.Write(1, snapshot, IsCurrentVariant);

            Assert.That(store.Read(1, IsCurrentVariant, out string failedChecksum).Snapshot.Money, Is.EqualTo(25));
            store.MarkPrimaryRestoreFailed(1, failedChecksum);

            var reopened = new SaveSlotStore(_root);
            snapshot.Money = 41;
            reopened.Write(1, snapshot, IsCurrentVariant);
            Assert.That(reopened.ReadBackup(1, IsCurrentVariant).Money, Is.EqualTo(17));

            snapshot.Money = 72;
            reopened.Write(1, snapshot, IsCurrentVariant);
            Assert.That(reopened.ReadBackup(1, IsCurrentVariant).Money, Is.EqualTo(41));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void MissingDurableMarkerStillProtectsBackupForTheOpenStore(bool markerWriteBlocked)
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Money = 25;
            store.Write(1, snapshot, IsCurrentVariant);
            store.Read(1, IsCurrentVariant, out string failedChecksum);

            string primaryPath = store.GetSlotPath(1);
            if (markerWriteBlocked)
            {
                string markerPath = primaryPath + ".restore-failed";
                Directory.CreateDirectory(markerPath);
                store.MarkPrimaryRestoreFailed(1, failedChecksum);
                Directory.Delete(markerPath);
            }
            else
            {
                string movedPath = primaryPath + ".away";
                File.Move(primaryPath, movedPath);
                store.MarkPrimaryRestoreFailed(1, failedChecksum);
                File.Move(movedPath, primaryPath);
            }

            snapshot.Money = 41;
            store.Write(1, snapshot, IsCurrentVariant);
            Assert.That(store.ReadBackup(1, IsCurrentVariant).Money, Is.EqualTo(17));
        }

        [Test]
        public void SlotFileBelongsToTheGameAndTamperingIsDetectedBeforeValidation()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2" };
            store.Write(1, snapshot, IsCurrentVariant);
            string path = store.GetSlotPath(1);
            Assert.That(Path.GetDirectoryName(path), Is.EqualTo(Path.Combine(_root, GameSaveSnapshot.CurrentGame)));
            File.WriteAllText(path, File.ReadAllText(path).Replace("m01", "m99"));
            Assert.That(store.Read(1, _ => throw new AssertionException("Corrupt slot reached validation.")).Snapshot, Is.Null);
        }

        [Test]
        public void FailedPublishKeepsThePreviousSlotAndRemovesTheTemporaryFile()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Money = 25;
            Directory.CreateDirectory(store.GetSlotPath(1) + ".bak");
            Assert.Catch<IOException>(() => store.Write(1, snapshot, IsCurrentVariant));

            Assert.That(store.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(17));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(store.GetSlotPath(1)), "*.tmp"), Is.Empty);
        }

        [Test]
        public void InvalidNewSnapshotNeverReplacesTheExistingSave()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Version++;
            Assert.Throws<InvalidDataException>(() => store.Write(1, snapshot, IsCurrentVariant));

            Assert.That(store.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(17));
            Assert.That(File.Exists(store.GetSlotPath(1) + ".bak"), Is.False);
        }

        [Test]
        public void CompetingWritersCannotReplaceTheSameSlot()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            string path = store.GetSlotPath(1);
            using var writer = new FileStream(path + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            snapshot.Money = 42;
            var otherStore = new SaveSlotStore(_root);
            Assert.Catch<IOException>(() => otherStore.Write(1, snapshot, IsCurrentVariant));
            Assert.That(otherStore.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(17));
        }

        [Test]
        public void ADelayedOriginalSaveImportCannotOverwriteAnAlreadyPublishedSlot()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Money = 42;
            Assert.That(store.Write(1, snapshot, IsCurrentVariant, replaceExisting: false), Is.False);

            Assert.That(store.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(17));
            Assert.That(File.Exists(store.GetSlotPath(1) + ".bak"), Is.False);
        }

        [Test]
        public void DevelopmentTextFilesDoNotOccupySaveSlots()
        {
            var store = new SaveSlotStore(_root);
            Directory.CreateDirectory(_root);
            File.WriteAllText(Path.Combine(_root, "slot_1_v2.txt"), "ResetGameState");

            Assert.That(store.GetVisibleSlotPath(1), Is.Null);
            Assert.That(store.Read(1, IsCurrentVariant).Snapshot, Is.Null);
        }

        [TestCase(false, 0, false)]
        [TestCase(true, 0, false)]
        [TestCase(false, 32, false)]
        [TestCase(true, 32, false)]
        [TestCase(true, 32, true)]
        public void SavingCannotShadowOrOverwriteNewerFormat(bool futureBackup, int depth, bool missingPrimary)
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            string primary = store.GetSlotPath(1);
            string existing = File.ReadAllText(primary);
            string unknownData = new string('[', depth) + "true" + new string(']', depth);
            string payload = $"{{\"AddedInNewerVersion\":{unknownData},\"Version\":{GameSaveSnapshot.CurrentVersion + 1}}}";
            using var sha256 = SHA256.Create();
            string digest = BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", string.Empty);
            string future = $"PAL3SAVE {digest}\n{payload}";
            string futurePath = futureBackup ? primary + ".bak" : primary;
            File.WriteAllText(futurePath, future);
            if (missingPrimary)
                File.Delete(primary);

            snapshot.Money = 42;
            Assert.Throws<InvalidDataException>(() => store.Write(1, snapshot, IsCurrentVariant));
            Assert.That(File.ReadAllText(futurePath), Is.EqualTo(future));
            if (missingPrimary)
                Assert.That(File.Exists(primary), Is.False);
            else
                Assert.That(File.ReadAllText(primary), Is.EqualTo(futureBackup ? existing : future));
        }

        [Test]
        public void OriginalArchiveHeaderRejectsTruncationAndTheOtherGameBeforeResourceLookup()
        {
#if PAL3
            const int foreignPointerTable = 0xA0, foreignHeader = 0xE0, foreignLocale = 0x1E4;
#elif PAL3A
            const int foreignPointerTable = 0x98, foreignHeader = 0xDC, foreignLocale = 0x1D0;
#endif
            byte[] foreign = new byte[foreignHeader + foreignLocale];
            Encoding.ASCII.GetBytes("PAL\0").CopyTo(foreign, 0);
            foreign[4] = 1;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(foreign.AsSpan(foreignPointerTable), foreignHeader);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(foreign.AsSpan(foreignPointerTable + 4), foreign.Length);
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(foreign, null, null));
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(new byte[15], null, null));
        }

        private static bool IsCurrentVariant(GameSaveSnapshot snapshot) =>
            snapshot.Game == GameSaveSnapshot.CurrentGame && snapshot.Version == GameSaveSnapshot.CurrentVersion;
    }
}
