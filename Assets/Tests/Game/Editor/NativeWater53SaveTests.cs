// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Reflection;
    using Command.Extensions;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using State;

    public sealed class NativeWater53SaveTests
    {
#if PAL3
        [Test]
        public void Pal3SnapshotsAndStateOwnersDoNotAcquireThePal3AWaterCounter()
        {
            Assert.That(typeof(GameSaveSnapshot).GetField("NativeWater53Count"), Is.Null);
            Assert.That(typeof(SceneStateManager).GetProperty("NativeWater53", BindingFlags.Instance | BindingFlags.NonPublic), Is.Null);
        }
#elif PAL3A
        private delegate void MiscReader(ReadOnlySpan<byte> data, GameSaveSnapshot snapshot);

        private static MiscReader FullMiscReader() => (MiscReader)typeof(OriginalSaveImporter)
            .GetMethod("ReadMisc", BindingFlags.Static | BindingFlags.NonPublic)
            .CreateDelegate(typeof(MiscReader));

        private static GameSaveSnapshot Snapshot(int? count) => new()
        {
            City = "m17",
            Scene = "1",
            NativeWater53Count = count,
            Battle = new SavedBattleProgress(),
        };

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        [TestCase(37)]
        public void JsonRoundtripKeepsAllCounterBitsWithoutPublishingToTheProcess(int count)
        {
            var process = new NativeSceneCounterState();
            process.Restore(9);
            string json = JsonConvert.SerializeObject(Snapshot(count));
            GameSaveSnapshot candidate = JsonConvert.DeserializeObject<GameSaveSnapshot>(json);
            Assert.That(candidate.NativeWater53Count, Is.EqualTo(count));
            Assert.That(process.Value, Is.EqualTo(9));
        }

        [Test]
        public void OldV2FieldAbsenceRestoresUnknownRatherThanFreshProcessZero()
        {
            var json = JObject.FromObject(Snapshot(0));
            Assert.That(json.Remove("NativeWater53Count"), Is.True);
            GameSaveSnapshot legacy = JsonConvert.DeserializeObject<GameSaveSnapshot>(json.ToString());
            Assert.That(legacy.NativeWater53Count, Is.Null);
            var process = new NativeSceneCounterState();
            process.Restore(legacy.NativeWater53Count);
            Assert.That(process.Capture(), Is.Null);
            Assert.Throws<NotSupportedException>(() => process.RequireValue());
        }

        [TestCase(null)]
        [TestCase(37)]
        public void OrdinaryResetKeepsTheSameProcessOwnerAndItsHistory(int? count)
        {
            using var states = new SceneStateManager();
            NativeSceneCounterState owner = states.NativeWater53;
            owner.Restore(count);
            states.Execute(new ResetGameStateCommand());
            Assert.That(states.NativeWater53, Is.SameAs(owner));
            Assert.That(owner.Capture(), Is.EqualTo(count));
        }

        [TestCase(0)]
        [TestCase(-17)]
        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        public void FullArchiveMiscPreviewReads368WithoutChangingTheLiveOwner(int count)
        {
            using var states = new SceneStateManager();
            states.NativeWater53.Restore(9);
            byte[] misc = new byte[0x3FE];
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x368), count);
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x36C), 3);
            var candidate = Snapshot(21);
            FullMiscReader()(misc, candidate);
            Assert.That(candidate.NativeWater53Count, Is.EqualTo(count));
            Assert.That(candidate.NativeThreePhaseCycle, Is.EqualTo(3), "Adjacent cycle is a distinct owner.");
            Assert.That(states.NativeWater53.Value, Is.EqualTo(9), "Decoding/preview never installs the candidate process state.");
        }

        [TestCase(0x3F0)]
        [TestCase(0x3FE)]
        public void BothOriginalSceneDataLengthsRoundtripWithoutUsingTheFollowingMask(int size)
        {
            const int start = 0x200;
            const int scene = 0x370;
            var file = new byte[start + size + 20];
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0xB8), start + size);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(start + 0x368), 17);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(start + 0x36C), 2);
            for (int i = scene; i < size; i++)
                file[start + i] = (byte)(i - scene + 1);
            file[start + size] = 0xFF;

            var candidate = Snapshot(null);
            FullMiscReader()(OriginalSaveImporter.ReadFixedMisc(file, start, file.Length, 1), candidate);
            var restored = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(candidate));
            Assert.That(restored.NativeWater53Count, Is.EqualTo(17));
            Assert.That(restored.NativeThreePhaseCycle, Is.EqualTo(2));
            Assert.That(restored.NativeSceneData, Is.EqualTo(file.AsSpan(start + scene, size - scene).ToArray()));
        }

        [TestCase(0x3EF)]
        [TestCase(0x3F1)]
        [TestCase(0x3FD)]
        public void DamagedFixedBlocksCannotBorrowExplorationBytes(int size)
        {
            const int start = 0x200;
            var file = new byte[start + size + 32];
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0xB8), start + size);
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadFixedMisc(file, start, file.Length, 1).Length.ToString());
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadFixedMisc(file, start, start + size, 0).Length.ToString());
        }

        [TestCase(-2)]
        [TestCase(4)]
        public void RejectedFullMiscDoesNotPartiallyPublishTheCandidateCounter(int invalidCycle)
        {
            using var states = new SceneStateManager();
            states.NativeWater53.Restore(-73);
            byte[] misc = new byte[0x3FE];
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x368), 37);
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x36C), invalidCycle);
            Assert.Throws<InvalidDataException>(() => FullMiscReader()(misc, Snapshot(null)));
            Assert.That(states.NativeWater53.Value, Is.EqualTo(-73));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ActualPartial98ReaderOmitsTheCounterEvenWhenItsSuffixIsPresent(bool includeSuffix)
        {
            using var states = new SceneStateManager();
            states.NativeWater53.Restore(5);
            byte[] original = PartialArchive(includeSuffix);
            NewGameInheritance inherited = OriginalSaveImporter.ReadCompletionInheritance(original);
            Assert.That(inherited.IsValid(), Is.True);
            Assert.That(inherited.Money, Is.EqualTo(123));
            Assert.That(states.NativeWater53.Value, Is.EqualTo(5));
            Assert.That(JObject.FromObject(inherited).Property("NativeWater53Count"), Is.Null);
        }

        [Test]
        public void RemakeCompletionWhitelistAlsoExcludesTheCounter()
        {
            using var states = new SceneStateManager();
            states.NativeWater53.Restore(5);
            var saved = Snapshot(37);
            saved.Money = 123;
            NewGameInheritance inherited = NewGameInheritance.FromSnapshot(saved);
            Assert.That(inherited.IsValid(), Is.True);
            Assert.That(inherited.Money, Is.EqualTo(123));
            Assert.That(JObject.FromObject(inherited).Property("NativeWater53Count"), Is.Null);
            Assert.That(states.NativeWater53.Value, Is.EqualTo(5));
        }

        private static byte[] PartialArchive(bool includeSuffix)
        {
            const int players = 0xE0 + 0x1E4;
            const int bag = players + 0x1F91;
            const int misc = bag + 12; // count0, bag money0, monster catalogue count0
            var bytes = new byte[misc + (includeSuffix ? 0x3FE : 0x368)];
            bytes[0] = (byte)'P';
            bytes[1] = (byte)'A';
            bytes[2] = (byte)'L';
            bytes[4] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0xA0), 0xE0);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0xA4), players);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0xB4), misc);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x98), 123);
            if (includeSuffix)
            {
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(misc + 0x368), 37);
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(misc + 0x36C), int.MaxValue);
            }
            return bytes;
        }
#endif
    }
}
