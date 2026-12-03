// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using GameSystems.Special;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using State;

    public sealed class TitleAchievementProgressTests
    {
        private static byte[] NativeMisc()
        {
            var bytes = new byte[0x3FE + 20];
            bytes[0x284] = 0x71;
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(0x2E8), 0xFEDCBA9876543210UL);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x2F0), 0xC003FFFF);
            for (int i = 0; i < 28; i++)
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x2F4 + i * 4), i - 13);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x364), 47);
            // State after extra80 and the optional map bytes must not be titles.
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x36C), 3);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x3FE), 4);
            return bytes;
        }

        [Test]
        public void NativeExtraHasExactOffsetsAndRetainsPaddingBitsSignedCountersAndTheSeparateStatueByte()
        {
            TitleAchievementProgress progress = OriginalSaveImporter.ReadOriginalTitleProgress(NativeMisc());
            Assert.That(progress.MainFlags, Is.EqualTo(0xFEDCBA9876543210UL));
            Assert.That(progress.CombinedAttackFlags, Is.EqualTo(0xC003FFFFU));
            Assert.That(progress.Counters, Is.EqualTo(Enumerable.Range(0, 28).Select(i => i - 13)));
            Assert.That(progress.LatestTitleIndex, Is.EqualTo(47));
            Assert.That(progress.GoldenStatue, Is.EqualTo(0x71));
            Assert.That(progress.IsValid(), Is.True);
            progress.Counters[0] = int.MinValue;
            progress.Counters[27] = int.MaxValue;
            Assert.That(progress.IsValid(), Is.True, "Native loading does not impose a threshold-based counter limit.");
        }

        [TestCase(-1)]
        [TestCase(48)]
        [TestCase(int.MaxValue)]
        public void InvalidLatestTitleCannotIndexOutsideTheNative48EntryTable(int index)
        {
            byte[] bytes = NativeMisc();
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x364), index);
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadOriginalTitleProgress(bytes));
        }

        [Test]
        public void TheFullFixedPrefixIsRequiredBeforeAnyMinimapOrNpcBytes()
        {
            byte[] bytes = NativeMisc();
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadOriginalTitleProgress(bytes.AsSpan(0, 0x3FD)));
            Assert.That(OriginalSaveImporter.ReadOriginalTitleProgress(bytes.AsSpan(0, 0x3FE)).LatestTitleIndex, Is.EqualTo(47));
        }

        [Test]
        public void ManagerCopiesBothDirectionsAndResetMatchesNativeEmptyState()
        {
            using var manager = new TitleAchievementManager();
            TitleAchievementProgress imported = OriginalSaveImporter.ReadOriginalTitleProgress(NativeMisc());
            manager.Restore(imported);
            imported.Counters[1] = 999;
            TitleAchievementProgress captured = manager.Capture();
            Assert.That(captured.Counters[1], Is.EqualTo(-12));
            captured.Counters[1] = 888;
            Assert.That(manager.Capture().Counters[1], Is.EqualTo(-12));
            Assert.That(manager.IsGoldenStatueActive, Is.False);
            imported.GoldenStatue = 0x10;
            manager.Restore(imported);
            Assert.That(manager.IsGoldenStatueActive, Is.True);
            manager.Execute(new ResetGameStateCommand());
            Assert.That(manager.Capture().MainFlags, Is.Zero);
            Assert.That(manager.Capture().CombinedAttackFlags, Is.Zero);
            Assert.That(manager.Capture().Counters, Is.All.Zero);
            Assert.That(manager.Capture().LatestTitleIndex, Is.Zero);
            Assert.That(manager.Capture().GoldenStatue, Is.EqualTo(0x10), "The separate native statue byte survives a same-process new story.");
            manager.Restore(null);
            Assert.That(manager.Capture().GoldenStatue, Is.Zero, "An older snapshot has no statue byte to restore.");
            Assert.Throws<ArgumentException>(() => manager.Restore(new TitleAchievementProgress { Counters = new int[27] }));
        }

        [Test]
        public void StructuredSaveKeepsAllRawValuesAndOlderSnapshotsCanOmitTitles()
        {
            string root = Path.Combine(Path.GetTempPath(), "Pal3TitleState-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new SaveSlotStore(root);
                var snapshot = new GameSaveSnapshot
                {
                    City = "q01",
                    Scene = "q01",
                    CompletionSave = true,
                    Titles = OriginalSaveImporter.ReadOriginalTitleProgress(NativeMisc()),
                };
                Assert.That(store.Write(98, snapshot, save => save.Titles?.IsValid() == true), Is.True);
                var loaded = store.Read(98, save => save.Titles?.IsValid() == true).Snapshot;
                Assert.That(loaded, Is.Not.Null);
                Assert.That(loaded.Titles.MainFlags, Is.EqualTo(snapshot.Titles.MainFlags));
                Assert.That(loaded.Titles.CombinedAttackFlags, Is.EqualTo(snapshot.Titles.CombinedAttackFlags));
                Assert.That(loaded.Titles.Counters, Is.EqualTo(snapshot.Titles.Counters));
                Assert.That(loaded.Titles.LatestTitleIndex, Is.EqualTo(47));
                Assert.That(loaded.Titles.GoldenStatue, Is.EqualTo(0x71));
                var oldJson = JObject.Parse(JsonConvert.SerializeObject(snapshot));
                oldJson.Remove("Titles");
                var old = JsonConvert.DeserializeObject<GameSaveSnapshot>(oldJson.ToString(),
                    new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error });
                Assert.That(old.Titles, Is.Null);
                using var manager = new TitleAchievementManager();
                manager.Restore(old.Titles);
                Assert.That(manager.Capture().Counters, Is.All.Zero);
                Assert.That(manager.Capture().GoldenStatue, Is.Zero);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }
    }
}
#endif
