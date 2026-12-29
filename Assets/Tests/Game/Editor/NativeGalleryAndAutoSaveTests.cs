// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
#if PAL3A
    using Core.DataReader.Cpk;
    using Core.FileSystem;
#endif
    using NUnit.Framework;
    using State;

    public sealed class NativeGalleryAndAutoSaveTests
    {
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), $"pal3-gallery-autosave-test-{Guid.NewGuid():N}");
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
        public void AutoSaveRecoversCorruptAndPreV2SlotZeroWithoutExpectedRevision()
        {
            var store = new SaveSlotStore(_root);
            string autoPath = store.GetSlotPath(SaveManager.AutoSaveSlotIndex);
            Directory.CreateDirectory(Path.GetDirectoryName(autoPath));

            // Truncated/corrupt primary with no backup must be recoverable by automatic auto-save.
            File.WriteAllBytes(autoPath, new byte[] { 0xde, 0xad, 0xbe, 0xef });

            var recovered = new GameSaveSnapshot
            {
                City = "q01",
                Scene = "yn09a",
                Money = 777,
            };
            bool saved = SaveManager.WriteSlotSnapshot(
                store,
                SaveManager.AutoSaveSlotIndex,
                recovered,
                IsCurrentVariant,
                expectedRevision: null,
                out bool slotChanged);

            Assert.That(saved, Is.True);
            Assert.That(slotChanged, Is.False);
            Assert.That(store.Read(SaveManager.AutoSaveSlotIndex, IsCurrentVariant).Snapshot.Money, Is.EqualTo(777));

            // Checksummed pre-v2 slot_0.save with no backup must also be recoverable by automatic auto-save.
            string backupPath = autoPath + ".bak";
            if (File.Exists(backupPath))
            {
                File.Delete(backupPath);
            }

            File.WriteAllText(autoPath, BuildChecksummedSaveFile($"{{\"Version\":{GameSaveSnapshot.CurrentVersion - 1}}}"));

            var secondRecovered = new GameSaveSnapshot
            {
                City = "q01",
                Scene = "yn09a",
                Money = 888,
            };
            saved = SaveManager.WriteSlotSnapshot(
                store,
                SaveManager.AutoSaveSlotIndex,
                secondRecovered,
                IsCurrentVariant,
                expectedRevision: null,
                out slotChanged);

            Assert.That(saved, Is.True);
            Assert.That(slotChanged, Is.False);
            Assert.That(store.Read(SaveManager.AutoSaveSlotIndex, IsCurrentVariant).Snapshot.Money, Is.EqualTo(888));
        }

        [Test]
        public void CorruptProtectionRemainsEnforcedForManualSlotsAndRevisionCheckedAutoSave()
        {
            var store = new SaveSlotStore(_root);
            byte[] corruptBytes = { 0xba, 0xad, 0xf0, 0x0d };
            var snapshot = new GameSaveSnapshot
            {
                City = "m01",
                Scene = "2",
                Money = 123,
            };

            // Manual slot 1 stays protected from corrupt overwrite regardless of revision presence.
            string manualPath = store.GetSlotPath(1);
            Directory.CreateDirectory(Path.GetDirectoryName(manualPath));
            File.WriteAllBytes(manualPath, corruptBytes);
            SaveSlotStore.SlotRevision manualRevision = store.ReadPreview(1, IsCurrentVariant).Revision;

            Assert.Throws<InvalidDataException>(() => SaveManager.WriteSlotSnapshot(
                store,
                slotIndex: 1,
                snapshot,
                IsCurrentVariant,
                expectedRevision: null,
                out _));
            Assert.Throws<InvalidDataException>(() => SaveManager.WriteSlotSnapshot(
                store,
                slotIndex: 1,
                snapshot,
                IsCurrentVariant,
                expectedRevision: manualRevision,
                out _));
            Assert.That(File.ReadAllBytes(manualPath), Is.EqualTo(corruptBytes));

            // Auto-save slot 0 with an explicit captured revision stays protected against corrupt overwrite.
            string autoPath = store.GetSlotPath(SaveManager.AutoSaveSlotIndex);
            File.WriteAllBytes(autoPath, corruptBytes);
            SaveSlotStore.SlotRevision autoRevision = store.ReadPreview(
                SaveManager.AutoSaveSlotIndex,
                IsCurrentVariant).Revision;

            Assert.Throws<InvalidDataException>(() => SaveManager.WriteSlotSnapshot(
                store,
                SaveManager.AutoSaveSlotIndex,
                snapshot,
                IsCurrentVariant,
                expectedRevision: autoRevision,
                out _));
            Assert.That(File.ReadAllBytes(autoPath), Is.EqualTo(corruptBytes));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BackgroundSaveProtectsNewerFilesBeforeOpeningThePrimary(bool backup)
        {
            var store = new SaveSlotStore(_root);
            string path = store.GetSlotPath(0) + (backup ? ".bak" : "");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string future = BuildChecksummedSaveFile($"{{\"Version\":{GameSaveSnapshot.LatestSupportedVersion + 1}}}");
            File.WriteAllText(path, future);
            var snapshot = new GameSaveSnapshot { City = "q01", Scene = "yn09a" };
            var write = new SaveSlotStore.AutoSaveWrite(store, snapshot, new[] { 0 });
            Assert.Throws<InvalidDataException>(() => write.Finish(ValidateVariant, wait: true));
            Assert.That(write.PrimaryOpened, Is.False);

            foreach (int slot in SaveSlotStore.AutoSaveSlots)
            {
                if (slot != 0)
                    Assert.That(store.Write(slot, snapshot, IsCurrentVariant), Is.True);
            }
            // A newer backup must also protect a readable primary that would otherwise rotate first.
            if (backup)
                File.Copy(store.GetSlotPath(100), store.GetSlotPath(0));
            File.SetLastWriteTimeUtc(store.GetSlotPath(0), DateTime.UtcNow.AddDays(-2));
            File.SetLastWriteTimeUtc(store.GetSlotPath(100), DateTime.UtcNow.AddDays(-1));
            snapshot.Money = 42;
            var next = new SaveSlotStore.AutoSaveWrite(store, snapshot, SaveSlotStore.AutoSaveSlots);
            Assert.That(next.Finish(ValidateVariant, wait: true), Is.True);
            Assert.That(store.Read(100, IsCurrentVariant).Snapshot.Money, Is.EqualTo(42));
            Assert.That(File.ReadAllText(path), Is.EqualTo(future));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TitleSkipsAnOlderBackupAfterAutomaticRotation(bool missing)
        {
            var store = new SaveSlotStore(_root);
            var now = DateTime.UtcNow;
            for (int i = 1; i <= 6; i++)
            {
                var save = new GameSaveSnapshot { City = "m01", Scene = "2", Money = i };
                var write = new SaveSlotStore.AutoSaveWrite(store, save, SaveSlotStore.AutoSaveSlots);
                Assert.That(write.Finish(ValidateVariant, wait: true), Is.True);
                File.SetLastWriteTimeUtc(store.GetSlotPath(write.Slot), now.AddMinutes((i - 6) * 6));
            }

            string primary = store.GetSlotPath(0);
            if (missing)
                File.Delete(primary);
            else
                File.WriteAllText(primary, "truncated");

            var recent = store.MostRecentLoadableSlot(new HashSet<int>(), default);
            Assert.That(recent.Preview?.Entry.Money, Is.EqualTo(5));

            var next = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 7 };
            var rotation = new SaveSlotStore.AutoSaveWrite(store, next, SaveSlotStore.AutoSaveSlots);
            Assert.That(rotation.Finish(ValidateVariant, wait: true), Is.True);
            Assert.That(rotation.Slot, Is.Zero, "Replace progress 1, not progress 2.");
        }

        [Test]
        public void RotationKeepsSlotOrderForTiesAndSkipsUnavailableBackups()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2" };
            var time = DateTime.UtcNow.AddMinutes(-10);
            foreach (int slot in SaveSlotStore.AutoSaveSlots)
            {
                Assert.That(store.Write(slot, snapshot, IsCurrentVariant), Is.True);
                File.SetLastWriteTimeUtc(store.GetSlotPath(slot), slot == 0 ? time.AddMinutes(1) : time);
            }
            Directory.CreateDirectory(store.GetSlotPath(100) + ".bak");
            var write = new SaveSlotStore.AutoSaveWrite(store, snapshot, SaveSlotStore.AutoSaveSlots);
            Assert.That(write.Finish(ValidateVariant, wait: true), Is.True);
            Assert.That(write.Slot, Is.EqualTo(101));
        }

        [Test]
        public void BackgroundSaveRejectsABackupChangedWithTheSameTimestamp()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 10 };
            Assert.That(store.Write(0, snapshot, IsCurrentVariant), Is.True);
            snapshot.Money = 20;
            Assert.That(store.Write(0, snapshot, IsCurrentVariant), Is.True);
            string path = store.GetSlotPath(0);
            string backup = path + ".bak";
            DateTime originalTime = File.GetLastWriteTimeUtc(backup);
            snapshot.Money = 30;
            var write = new SaveSlotStore.AutoSaveWrite(store, snapshot, new[] { 0 });
            IEnumerable<bool> Validate(GameSaveSnapshot save)
            {
                if (ReferenceEquals(save, snapshot))
                {
                    File.Copy(path, backup, overwrite: true);
                    File.SetLastWriteTimeUtc(backup, originalTime);
                }
                yield return true;
            }

            Assert.Throws<IOException>(() => write.Finish(Validate, wait: true));
            Assert.That(write.PrimaryOpened, Is.False);
            Assert.That(store.Read(0, IsCurrentVariant).Snapshot.Money, Is.EqualTo(20));
            Assert.That(store.ReadBackup(0, IsCurrentVariant).Money, Is.EqualTo(20));
        }

        [Test]
        public void BackgroundSaveRejectsChangesDuringWorldValidation()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "q01", Scene = "yn09a", Money = 10 };
            Assert.That(store.Write(0, snapshot, IsCurrentVariant), Is.True);
            var write = new SaveSlotStore.AutoSaveWrite(store, snapshot, new[] { 0 });
            int caller = Environment.CurrentManagedThreadId;
            IEnumerable<bool> Validate(GameSaveSnapshot previous)
            {
                Assert.That(Environment.CurrentManagedThreadId, Is.EqualTo(caller));
                if (ReferenceEquals(previous, snapshot))
                    yield break;
                previous.Money = 20;
                Assert.That(store.Write(0, previous, IsCurrentVariant), Is.True);
            }

            Assert.Throws<IOException>(() => write.Finish(Validate, wait: true));
            Assert.That(write.PrimaryOpened, Is.False);
            Assert.That(store.Read(0, IsCurrentVariant).Snapshot.Money, Is.EqualTo(20));
            Assert.That(store.ReadBackup(0, IsCurrentVariant).Money, Is.EqualTo(10));
        }

        [Test]
        public void BackgroundSaveKeepsRecoveryCopyWhenPrimaryIsCorrupt()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "q01", Scene = "yn09a", Money = 10 };
            Assert.That(store.Write(0, snapshot, IsCurrentVariant), Is.True);
            string path = store.GetSlotPath(0);
            File.Move(path, path + ".bak");
            File.WriteAllText(path, "incomplete");
            snapshot.Money = 30;
            var write = new SaveSlotStore.AutoSaveWrite(store, snapshot, new[] { 0 });
            Assert.That(write.Finish(ValidateVariant, wait: true), Is.True);
            Assert.That(write.PrimaryOpened, Is.True);
            Assert.That(store.Read(0, IsCurrentVariant).Snapshot.Money, Is.EqualTo(30));
            Assert.That(store.ReadBackup(0, IsCurrentVariant).Money, Is.EqualTo(10));
        }

        [Test]
        public void NewerVersionProtectionRemainsEnforcedEvenForAutomaticAutoSave()
        {
            var store = new SaveSlotStore(_root);
            string autoPath = store.GetSlotPath(SaveManager.AutoSaveSlotIndex);
            Directory.CreateDirectory(Path.GetDirectoryName(autoPath));

            string futureFile = BuildChecksummedSaveFile($"{{\"Version\":{GameSaveSnapshot.LatestSupportedVersion + 1}}}");
            File.WriteAllText(autoPath, futureFile);

            var snapshot = new GameSaveSnapshot
            {
                City = "q01",
                Scene = "yn09a",
                Money = 999,
            };
            Assert.Throws<InvalidDataException>(() => SaveManager.WriteSlotSnapshot(
                store,
                SaveManager.AutoSaveSlotIndex,
                snapshot,
                IsCurrentVariant,
                expectedRevision: null,
                out _));
            Assert.That(File.ReadAllText(autoPath), Is.EqualTo(futureFile));
        }

        [Test]
        public void FormatXjtmRichTextPreservesChineseHeadingsAndValidTmpHexColors()
        {
            const string fixture =
                "\\s(16)\\c=(0,10,0)地脉灵气\r\n" +
                "\\s(16)\\c=(20,40,122)\\t游戏中不同的地形具有不同的五灵地脉属性。\r\n" +
                "\\s=(16)\\c=(0,10,0)女娲族\r\n" +
                "\\t\\c=(20,40,122)女娲来到人间后和人间男子通婚繁衍出的种族。";

            string parchment = UI.Library.GalleryController.FormatXjtmRichText(fixture, lightParchment: true);
            Assert.That(parchment, Does.Contain("<color=#001408>地脉灵气\n</color>"));
            Assert.That(parchment, Does.Contain("<color=#14287A>\u3000\u3000游戏中不同的地形具有不同的五灵地脉属性。\n</color>"));
            Assert.That(parchment, Does.Contain("<color=#001408>女娲族\n\u3000\u3000</color>"));
            Assert.That(parchment, Does.Contain("<color=#14287A>女娲来到人间后和人间男子通婚繁衍出的种族。</color>"));
            Assert.That(parchment, Does.Not.Contain("\\c"));
            Assert.That(parchment, Does.Not.Contain("\\s"));
            Assert.That(parchment, Does.Not.Contain("\\t"));
            Assert.That(parchment, Does.Not.Contain("\r"));
            Assert.That(parchment, Does.StartWith("<color=#001408>地"));
            Assert.That(parchment, Does.EndWith("。</color>"));

            string darkPanel = UI.Library.GalleryController.FormatXjtmRichText(fixture, lightParchment: false);
            Assert.That(darkPanel, Does.Contain("<color=#FFE498>地脉灵气\n</color>"));
            Assert.That(darkPanel, Does.Contain("<color=#FFEAB1>\u3000\u3000游戏中不同的地形具有不同的五灵地脉属性。\n</color>"));

            string noEquals = UI.Library.GalleryController.FormatXjtmRichText("\\c(0, 10, 0)徐长卿", lightParchment: true);
            Assert.That(noEquals, Is.EqualTo("<color=#001408>徐长卿</color>"));
        }

#if PAL3A
        [Test, Category("LocalGameData")]
        public void RealPal3AXjtmHeadingFilesFormatWithHeadingAndBodyHexColors()
        {
            string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root))
            {
                Assert.Ignore("Set PAL3A_TEST_DATA_ROOT to validate real xjtm heading markup.");
            }

            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount(@"basedata/basedata.cpk", 936);

            string[] headingFiles =
            {
                @"basedata.cpk\xjtm\qwys.txt",
                @"basedata.cpk\xjtm\xdts.txt",
                @"basedata.cpk\xjtm\xjds.txt",
                @"basedata.cpk\xjtm\xjjs.txt",
                @"basedata.cpk\xjtm\xjjz.txt",
                @"basedata.cpk\xjtm\xjqxz3.txt",
                @"basedata.cpk\xjtm\zdts.txt",
            };

            Encoding gbk = Encoding.GetEncoding(936);
            foreach (string virtualPath in headingFiles)
            {
                string raw = gbk.GetString(files.ReadAllBytes(virtualPath));
                string formatted = UI.Library.GalleryController.FormatXjtmRichText(raw, lightParchment: true);
                Assert.That(formatted, Does.Contain("<color=#001408>"), virtualPath);
                Assert.That(formatted, Does.Contain("<color=#14287A>"), virtualPath);
                Assert.That(formatted, Does.Not.Contain("\\c="), virtualPath);
                Assert.That(formatted, Does.Not.Contain("\\s("), virtualPath);
                Assert.That(formatted, Does.Not.Contain("\\s=("), virtualPath);
            }
        }
#endif

        private static string BuildChecksummedSaveFile(string payload)
        {
            using var sha256 = SHA256.Create();
            string digest = BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(payload)))
                .Replace("-", string.Empty);
            return $"PAL3SAVE {digest}\n{payload}";
        }

        private static IEnumerable<bool> ValidateVariant(GameSaveSnapshot snapshot)
        {
            yield return IsCurrentVariant(snapshot);
        }

        [Test]
        public void BackgroundSaveResumesBothValidationsAndFlushesWithoutAnotherFrame()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "q01", Scene = "yn09a", Money = 10 };
            Assert.That(store.Write(0, snapshot, IsCurrentVariant), Is.True);
            snapshot.Money = 20;
            var write = new SaveSlotStore.AutoSaveWrite(store, snapshot, new[] { 0 });
            var seen = new List<int>();
            IEnumerable<bool> Validate(GameSaveSnapshot save)
            {
                seen.Add(save.Money);
                yield return true;
                seen.Add(save.Money);
            }

            Assert.That(System.Threading.SpinWait.SpinUntil(() =>
            {
                Assert.That(write.Finish(Validate, wait: false), Is.False);
                return seen.Count != 0;
            }, 5000), Is.True);
            Assert.That(seen, Is.EqualTo(new[] { 20 }));
            Assert.That(write.Finish(Validate, wait: false), Is.False);
            Assert.That(seen, Is.EqualTo(new[] { 20, 20 }), "The previous world must start on a later frame.");
            Assert.That(write.Finish(Validate, wait: false), Is.False);
            Assert.That(seen, Is.EqualTo(new[] { 20, 20, 10 }));
            Assert.That(write.PrimaryOpened, Is.False);
            Assert.That(write.Finish(Validate, wait: true), Is.True);
            Assert.That(seen, Is.EqualTo(new[] { 20, 20, 10, 10 }));
            Assert.That(store.Read(0, IsCurrentVariant).Snapshot.Money, Is.EqualTo(20));
            Assert.That(store.ReadBackup(0, IsCurrentVariant).Money, Is.EqualTo(10));
        }

        [Test]
        public void BackgroundSaveKeepsTheBackupWhenThePreviousWorldFailsLateValidation()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "q01", Scene = "yn09a", Money = 10 };
            Assert.That(store.Write(0, snapshot, IsCurrentVariant), Is.True);
            snapshot.Money = 20;
            Assert.That(store.Write(0, snapshot, IsCurrentVariant), Is.True);
            snapshot.Money = 30;
            var write = new SaveSlotStore.AutoSaveWrite(store, snapshot, new[] { 0 });
            Assert.That(write.Finish(save => new[] { true, save.Money != 20 }, wait: true), Is.True);
            Assert.That(store.Read(0, IsCurrentVariant).Snapshot.Money, Is.EqualTo(30));
            Assert.That(store.ReadBackup(0, IsCurrentVariant).Money, Is.EqualTo(10));
        }

        [Test]
        public void BackgroundSaveNeverPublishesAnInvalidNewWorld()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "q01", Scene = "yn09a" };
            var write = new SaveSlotStore.AutoSaveWrite(store, snapshot, new[] { 0 });
            Assert.Throws<InvalidDataException>(() => write.Finish(_ => new[] { true, false }, wait: true));
            Assert.That(write.PrimaryOpened, Is.False);
            Assert.That(File.Exists(store.GetSlotPath(0)), Is.False);
        }

        private static bool IsCurrentVariant(GameSaveSnapshot snapshot)
        {
            return snapshot.Game == GameSaveSnapshot.CurrentGame &&
                snapshot.Version == GameSaveSnapshot.CurrentVersion;
        }
    }
}
