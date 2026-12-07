// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Core.Contract.Enums;
    using GameSystems.Special;
    using NUnit.Framework;
    using State;

    public sealed class NewGameInheritanceTests
    {
        private static byte[] OriginalArchive(int headerMoney = 12345, int bagMoney = 9)
        {
            const int players = 0xE0 + 0x1E4;
            const int bag = players + 0x1F91;
            const int misc = bag + 4 + 3 * 12 + 4 + 4 + 8;
            // Native partial loading does not need the trailing fixed96/maps/NPCs.
            var bytes = Enumerable.Repeat((byte)0xCC, misc + 0x368).ToArray();
            bytes[0] = (byte)'P';
            bytes[1] = (byte)'A';
            bytes[2] = (byte)'L';
            bytes[3] = 0;
            bytes[4] = 1;
            void I32(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
            I32(0xA0, 0xE0);
            I32(0xA4, players);
            I32(0xB4, misc);
            I32(0x98, headerMoney);
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(0x48), BitConverter.DoubleToInt64Bits(123456.75));
            I32(bag, 3);
            I32(bag + 4, 82101);
            I32(bag + 8, 2);
            I32(bag + 16, 82101);
            I32(bag + 20, 3);
            I32(bag + 28, 6601);
            I32(bag + 32, 1);
            I32(bag + 40, bagMoney);
            I32(bag + 44, 2);
            I32(bag + 48, 7412);
            I32(bag + 52, 7401);
            bytes[misc + 0x284] = 0x10;
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(misc + 0x2E8), 0xA123456789ABCDEFUL);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(misc + 0x2F0), 0xFF0003FFU);
            for (int i = 0; i < 28; i++)
                I32(misc + 0x2F4 + i * 4, i * 13 - 2);
            I32(misc + 0x364, 37);
            return bytes;
        }

        [TestCase(12345, 9)]
        [TestCase(500, -1)]
        [TestCase(0, int.MaxValue)]
        public void NativePartialReadsOnlyInheritedFieldsAndHeaderMoneyWins(int header, int bag)
        {
            NewGameInheritance data = OriginalSaveImporter.ReadCompletionInheritance(OriginalArchive(header, bag));
            Assert.That(data.Money, Is.EqualTo(header));
            Assert.That(data.Items, Is.EquivalentTo(new Dictionary<int, int> { [82101] = 5, [6601] = 1 }));
            Assert.That(data.DefeatedMonsters, Is.EquivalentTo(new[] { 7412, 7401 }));
            Assert.That(data.PlayTimeSeconds, Is.EqualTo(123456.75));
            Assert.That(data.Titles.MainFlags, Is.EqualTo(0xA123456789ABCDEFUL));
            Assert.That(data.Titles.CombinedAttackFlags, Is.EqualTo(0xFF0003FFU));
            Assert.That(data.Titles.Counters, Is.EqualTo(Enumerable.Range(0, 28).Select(i => i * 13 - 2)));
            Assert.That(data.Titles.LatestTitleIndex, Is.EqualTo(37));
            Assert.That(data.Titles.GoldenStatue, Is.EqualTo(0x10));
        }

        [Test]
        public void PartialRejectsTruncationForeignHeadersInvalidTimeAndUnusableMoneyWithoutPublishing()
        {
            byte[] bytes = OriginalArchive();
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadCompletionInheritance(bytes[..^1]));
            bytes[0xA0] = 0xDC;
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadCompletionInheritance(bytes));
            bytes = OriginalArchive(-1);
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadCompletionInheritance(bytes));
            bytes = OriginalArchive();
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(0x48), BitConverter.DoubleToInt64Bits(double.NaN));
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadCompletionInheritance(bytes));
        }

        [Test]
        public void NativeFilterKeepsOnlyTitlePlotItemsAndAllowedEquipmentWithOriginalQuantities()
        {
            int[] excluded = { 6119, 8152, 6120, 8153, 6121, 8154, 6122, 8155, 6123, 8156,
                6427, 6124, 8157, 6646, 8158, 6409, 6410, 6411, 6412, 6413, 8159 };
            var items = excluded.ToDictionary(id => id, _ => 7);
            foreach (int id in Enumerable.Range(6601, 38).Concat(new[] { 82101, 80001, 83002, 6201, 6205, 6639, 6301 }))
                items[id] = 4;
            var data = new NewGameInheritance { Items = items };
            ItemType Type(int id) => id is >= 6601 and <= 6639 ? ItemType.Plot : id == 6301
                ? ItemType.Blueprint : id is 6201 or 6205 ? ItemType.Healing : ItemType.Weapon;
            Dictionary<int, int> filtered = data.FilterItems(Type);
            Assert.That(filtered.Keys, Is.EquivalentTo(Enumerable.Range(6601, 38).Concat(new[] { 82101, 80001, 83002 })));
            Assert.That(filtered.Values, Is.All.EqualTo(4));
        }

        [Test]
        public void SnapshotProjectionCopiesOnlyBagCatalogueTimeMoneyAndTitles()
        {
            var snapshot = new GameSaveSnapshot
            {
                Items = new Dictionary<int, int> { [82101] = 2 },
                Money = 11,
                PlayTimeSeconds = 123.5,
                Titles = new TitleAchievementProgress { GoldenStatue = 0x10 },
                Battle = new SavedBattleProgress { DefeatedMonsters = new HashSet<int> { 7412 }, SpiritWheelUseCount = 50 },
            };
            NewGameInheritance data = NewGameInheritance.FromSnapshot(snapshot);
            snapshot.Items[82101] = 999;
            snapshot.Battle.DefeatedMonsters.Clear();
            snapshot.Titles.Counters[1] = 888;
            Assert.That(data.Items[82101], Is.EqualTo(2));
            Assert.That(data.DefeatedMonsters, Does.Contain(7412));
            Assert.That(data.Titles.Counters[1], Is.Zero);
            Assert.That(data.Money, Is.EqualTo(11));
            Assert.That(data.PlayTimeSeconds, Is.EqualTo(123.5));
        }

        [Test]
        public void OriginalAndRemakeCompletionRecordsShareRevisionBackupAndProtection()
        {
            string root = Path.Combine(Path.GetTempPath(), "Pal3Inherit-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new SaveSlotStore(root);
                var native = new OriginalCompletionRecord { Inheritance = OriginalSaveImporter.ReadCompletionInheritance(OriginalArchive()) };
                var approved = store.ReadPreview(98, _ => true).Revision;
                Assert.That(store.WriteOriginalCompletion(native, _ => true, approved), Is.True);
                var first = store.ReadCompletionPreview(_ => true);
                Assert.That(first.Original.Inheritance.Money, Is.EqualTo(12345));
                Assert.That(first.Snapshot, Is.Null);
                Assert.That(store.Read(98, _ => true).Snapshot, Is.Null, "An inheritance-only record cannot become a scene checkpoint.");
                Assert.That(store.Delete(98, _ => true, first.Revision), Is.EqualTo(SaveSlotStore.DeleteOutcome.ProtectedCompletion));
                var remake = new GameSaveSnapshot { City = "q01", Scene = "q01", CompletionSave = true, Money = 88 };
                Assert.That(store.Write(98, remake, _ => true, expectedRevision: first.Revision, allowOverwriteCorrupt: false), Is.True);
                Assert.That(store.WriteOriginalCompletion(native, _ => true, first.Revision), Is.False, "Stale approval must not replace the remake completion.");
                var second = store.ReadCompletionPreview(_ => true);
                Assert.That(second.Snapshot.Money, Is.EqualTo(88));
                File.WriteAllText(store.GetSlotPath(98), "corrupt");
                var recovered = store.ReadCompletionPreview(_ => true);
                Assert.That(recovered.RecoveredBackup, Is.True);
                Assert.That(recovered.Original.Inheritance.Money, Is.EqualTo(12345));
                Assert.That(store.WriteOriginalCompletion(native, _ => true, recovered.Revision), Is.True);
                var future = new OriginalCompletionRecord { Version = GameSaveSnapshot.CurrentVersion + 1, Inheritance = native.Inheritance };
                var valid = store.ReadCompletionPreview(_ => true);
                Assert.That(valid.Original, Is.Not.Null);
                Assert.Throws<InvalidDataException>(() => store.WriteOriginalCompletion(future, _ => true, valid.Revision));
                var futureSnapshot = new GameSaveSnapshot
                {
                    City = "q01",
                    Scene = "q01",
                    CompletionSave = true,
                    Version = GameSaveSnapshot.CurrentVersion + 1,
                };
                Assert.That(store.Write(98, futureSnapshot, _ => true, expectedRevision: valid.Revision), Is.True);
                var futureRevision = store.ReadCompletionPreview(_ => true).Revision;
                byte[] protectedFile = File.ReadAllBytes(store.GetSlotPath(98));
                Assert.Throws<InvalidDataException>(() => store.WriteOriginalCompletion(native, _ => true, futureRevision));
                Assert.That(File.ReadAllBytes(store.GetSlotPath(98)), Is.EqualTo(protectedFile));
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
