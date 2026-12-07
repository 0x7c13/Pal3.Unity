// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using State;

    public sealed class NativeGhostArchiveReplayTests
    {
        [Test]
        public void LaterPurchasedDuplicateRemovesTheFirstFixedAllocationWhileQueryStillReadsFirstRecord()
        {
            ScnObjectInfo initial = Info(140, 57, 0);
            var purchase = new NativeArchiveQueryRecord { Id = 140, Type = 60, Switch = 23 };
            var history = Archive(Record(Info(140, 57, 17)), purchase);
            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(history);
            Assert.That(ledger.Lookup("y01", "1", 140).Record.Switch, Is.EqualTo(17));
            Assert.That(NativeGhostArchiveReplay.ReadRetainedObjects(Scene(initial), history), Is.Empty);
            Assert.That(initial.Type, Is.EqualTo((SceneObjectType)57));
        }

        [Test]
        public void SequentialReplayAlwaysFindsTheFirstLiveIdAndPreservesOtherDuplicateAllocations()
        {
            ScnObjectInfo first = Info(140, 57, 1), second = Info(140, 58, 2);
            ScnObjectInfo last = Info(140, 57, 9);
            last.GameBoxPosition = new GameBoxVector3(19, 29, 39);
            ScnObjectInfo[] result = NativeGhostArchiveReplay.ReadRetainedObjects(Scene(first, second),
                Archive(Record(Info(140, 60, 8)), Record(last)));
            Assert.That(result.Select(info => info.SwitchState), Is.EqualTo(new byte[] { 9, 2 }));
            AssertInfo(last, result[0]);
            AssertInfo(second, result[1]);
        }

        [Test]
        public void OnlyTheFirstMatchingSceneIsReplayedEvenWhenItIsEmpty()
        {
            ScnObjectInfo initial = Info(140, 57, 1);
            var history = Archive();
            history.Scenes.Add(Archive(Record(Info(140, 58, 99))).Scenes[0]);
            AssertInfo(initial, NativeGhostArchiveReplay.ReadRetainedObjects(Scene(initial), history).Single());
            history.Scenes[0].City = "Y01";
            history.Scenes[0].Room = "1";
            AssertInfo(initial, NativeGhostArchiveReplay.ReadRetainedObjects(Scene(initial), history).Single());
        }

        [Test]
        public void RetainedInfoCopiesEveryArrayAndDoesNotMutateTheAuthoredOrArchivedBanks()
        {
            ScnObjectInfo initial = Info(140, 57, 1), saved = Info(140, 58, 255);
            saved.InitActive = 0;
            saved.Times = 0;
            saved.RawParameters[3] = 147.5f;
            saved.Parameters[3] = 148;
            saved.Reserved[43] = 0xfedcba98;
            saved.Path.GameBoxWaypoints[15] = new GameBoxVector3(17, 18, 19);
            var history = Archive(Record(saved));
            ScnObjectInfo output = NativeGhostArchiveReplay.ReadRetainedObjects(Scene(initial), history).Single();
            AssertInfo(saved, output);
            output.RawParameters[3] = -100;
            output.Parameters[3] = -200;
            output.Reserved[43] = 0;
            output.Path.GameBoxWaypoints[15] = default;
            AssertInfo(saved, history.Scenes[0].Records[0].ObjectInfo.Value);
            Assert.That(initial.RawParameters[3], Is.Zero);
        }

        [Test]
        public void RecordMetadataMustAgreeWithFullInfoAndEveryLedgerBoundaryClonesIt()
        {
            ScnObjectInfo info = Info(140, 57, 13);
            var record = Record(info);
            var ledger = new NativeArchiveQueryLedger();
            ledger.Publish("y01", "1", new[] { record });
            info.RawParameters[0] = 99;
            Assert.That(ledger.Lookup("y01", "1", 140).Record.ObjectInfo.Value.RawParameters[0], Is.Zero);
            NativeArchiveQuerySnapshot snapshot = ledger.Capture();
            snapshot.Scenes[0].Records[0].ObjectInfo.Value.Reserved[0] = 999;
            Assert.That(ledger.Lookup("y01", "1", 140).Record.ObjectInfo.Value.Reserved[0], Is.Zero);
            record.Switch = 14;
            Assert.That(record.IsValid(), Is.False);
            Assert.Throws<ArgumentException>(() => ledger.Publish("y01", "1", new[] { record }));
            Assert.That(ledger.Lookup("y01", "1", 140).Record.Switch, Is.EqualTo(13));
        }

        [Test]
        public void KnownEmptyHistoryUsesFreshInfoButMissingLegacyHistoryCannotInventTheInitialBank()
        {
            ScnObjectInfo initial = Info(140, 57, 3);
            var empty = new NativeArchiveQuerySnapshot { MissingScenesKnownAbsent = true };
            AssertInfo(initial, NativeGhostArchiveReplay.ReadRetainedObjects(Scene(initial), empty).Single());
            empty.MissingScenesKnownAbsent = false;
            Assert.Throws<NotSupportedException>(() => NativeGhostArchiveReplay.ReadRetainedObjects(Scene(initial), empty));
            Assert.Throws<NotSupportedException>(() => NativeGhostArchiveReplay.ReadRetainedObjects(Scene(initial), null));
        }

        [Test]
        public void MissingFullInfoIsOnlyRequiredForAMatchingNonExcludedRecordThatActuallyCopiesInfo()
        {
            var row = new NativeArchiveQueryRecord { Id = 140, Type = 57, Switch = 3 };
            var history = Archive(row);
            Assert.Throws<NotSupportedException>(() => NativeGhostArchiveReplay.ReadRetainedObjects(Scene(Info(140, 57, 0)), history));
            Assert.That(NativeGhostArchiveReplay.ReadRetainedObjects(Scene(Info(140, 57, 0)), history,
                new HashSet<int> { 140 }).Single().SwitchState, Is.Zero);
            Assert.That(NativeGhostArchiveReplay.ReadRetainedObjects(Scene(Info(141, 58, 7)), history).Single().SwitchState,
                Is.EqualTo(7));
            Assert.That(NativeGhostArchiveReplay.ReadRetainedObjects(Scene(Info(140, 25, 0)), history), Is.Empty);
        }

        [TestCase(23, 2f, false)]
        [TestCase(23, 3f, true)]
        [TestCase(11, 0f, false)]
        [TestCase(11, 1f, true)]
        [TestCase(25, 0f, false)]
        [TestCase(25, 1f, true)]
        public void OnLoadEarlyPredicatesUseTheLivePreCopyType(int liveType, float parameter, bool copies)
        {
            ScnObjectInfo current = Info(140, liveType, 0);
            int index = liveType == 23 ? 2 : 0;
            current.RawParameters[index] = parameter;
            ScnObjectInfo[] retained = NativeGhostArchiveReplay.ReadRetainedObjects(Scene(current), Archive(Record(Info(140, 57, 9))));
            Assert.That(retained.Length, Is.EqualTo(copies ? 1 : 0));
            if (copies)
                Assert.That(retained[0].SwitchState, Is.EqualTo(9));
        }

        [Test]
        public void ARepeatedIdCanEnterAnEarlyReturnTypeAndPreventALaterRecordFromCopying()
        {
            ScnObjectInfo firstSaved = Info(140, 25, 10);
            firstSaved.RawParameters[0] = 0;
            var history = Archive(Record(firstSaved), Record(Info(140, 57, 11)));
            Assert.That(NativeGhostArchiveReplay.ReadRetainedObjects(Scene(Info(140, 57, 0)), history), Is.Empty);
            firstSaved.RawParameters[0] = 1;
            history.Scenes[0].Records[0] = Record(firstSaved);
            Assert.That(NativeGhostArchiveReplay.ReadRetainedObjects(Scene(Info(140, 57, 0)), history).Single().SwitchState,
                Is.EqualTo(11));
        }

        [TestCase(-1)]
        [TestCase(256)]
        public void FullInfoTypeCannotWrapIntoTheByteQueryType(int type)
        {
            NativeArchiveQueryRecord row = Record(Info(140, type, 0));
            Assert.That(row.IsValid(), Is.False);
            var ledger = new NativeArchiveQueryLedger();
            Assert.Throws<ArgumentException>(() => ledger.Publish("y01", "1", new[] { row }));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void OnlyEnumeratedMissingInputsCanSelectTheExplicitOldInitialLayout(int expectedValue)
        {
            var expected = (NativeGhostArchiveReplayFailure)expectedValue;
            ScnFile authored = Scene(Info(140, 57, 7), Info(141, 58, 9), Info(142, 60, 1));
            NativeArchiveQuerySnapshot history;
            if (expected == NativeGhostArchiveReplayFailure.MissingHistory)
            {
                history = new NativeArchiveQuerySnapshot { MissingScenesKnownAbsent = false };
            }
            else if (expected == NativeGhostArchiveReplayFailure.MissingObjectInfo)
            {
                history = Archive(new NativeArchiveQueryRecord { Id = 140, Type = 57, Switch = 3 });
            }
            else
            {
                ScnObjectInfo platform = Info(140, 22, 0);
                if (expected == NativeGhostArchiveReplayFailure.MissingDependencyHistory)
                {
                    platform.DependentSceneName = "other";
                    platform.DependentObjectId = 7;
                }
                history = Archive(Record(platform));
                history.MissingScenesKnownAbsent = expected != NativeGhostArchiveReplayFailure.MissingDependencyHistory;
            }
            JToken before = JToken.FromObject(history);
            Assert.That(NativeGhostArchiveReplay.TryReadRetainedObjects(authored, history,
                out ScnObjectInfo[] retained, out NativeGhostArchiveReplayFailure actual), Is.False);
            Assert.That(actual, Is.EqualTo(expected));
            Assert.That(retained, Is.Empty, "An incomplete replay must not expose its partially changed allocation bank.");
            Assert.Throws<NotSupportedException>(() => NativeGhostArchiveReplay.ReadRetainedObjects(authored, history));
            ScnObjectInfo[] legacy = NativeGhostArchiveReplay.ReadLegacyInitialObjects(authored);
            Assert.That(legacy.Select(info => info.Id), Is.EqualTo(new byte[] { 140, 141 }));
            Assert.That(legacy.Select(info => info.SwitchState), Is.EqualTo(new byte[] { 7, 9 }));
            legacy[0].RawParameters[0] = 99;
            Assert.That(authored.ObjectInfos[0].RawParameters[0], Is.Zero);
            Assert.That(JToken.DeepEquals(before, JToken.FromObject(history)), Is.True, "Qualification cannot publish or rewrite unknown history.");
        }

        [Test]
        public void QualifiedReplayRemainsPreferredAndKnownAbsentIsNotMissingHistory()
        {
            ScnFile authored = Scene(Info(140, 57, 7));
            NativeArchiveQuerySnapshot history = Archive(Record(Info(140, 58, 23)));
            Assert.That(NativeGhostArchiveReplay.TryReadRetainedObjects(authored, history,
                out ScnObjectInfo[] retained, out NativeGhostArchiveReplayFailure failure), Is.True);
            Assert.That(failure, Is.EqualTo(NativeGhostArchiveReplayFailure.None));
            Assert.That(retained.Single().SwitchState, Is.EqualTo(23));
            Assert.That(retained.Single().Type, Is.EqualTo((SceneObjectType)58));
            history = new NativeArchiveQuerySnapshot { MissingScenesKnownAbsent = true };
            Assert.That(NativeGhostArchiveReplay.TryReadRetainedObjects(authored, history, out retained, out failure), Is.True);
            Assert.That(failure, Is.EqualTo(NativeGhostArchiveReplayFailure.None));
            AssertInfo(authored.ObjectInfos[0], retained.Single());
        }

        [Test]
        public void MalformedSceneMetadataAndArithmeticFailuresAreNotLegacyQualificationResults()
        {
            ScnFile authored = Scene(Info(140, 57, 7));
            var invalid = Archive(Record(Info(140, 58, 3)));
            invalid.Scenes[0].Records[0].Switch = 4;
            Assert.That(invalid.IsValid(), Is.False);
            Assert.Throws<ArgumentException>(() => NativeGhostArchiveReplay.TryReadRetainedObjects(authored, invalid, out _, out _));
            var wrongScene = new ScnFile(new ScnSceneInfo { CityName = "q01", SceneName = "1" },
                Array.Empty<ScnNpcInfo>(), authored.ObjectInfos);
            Assert.Throws<ArgumentException>(() => NativeGhostArchiveReplay.TryReadRetainedObjects(wrongScene, Archive(), out _, out _));
            ScnObjectInfo platform = Info(140, 22, 0);
            platform.RawParameters[2] = float.MaxValue;
            var row = Record(platform);
            row.SubState = 2;
            var overflow = Archive(row);
            Assert.That(overflow.IsValid(), Is.True);
            Assert.Throws<OverflowException>(() => NativeGhostArchiveReplay.TryReadRetainedObjects(authored, overflow, out _, out _),
                "The legacy selector must not turn a replay arithmetic defect into an authored reset.");
        }

        private static ScnFile Scene(params ScnObjectInfo[] objects) => new(
            new ScnSceneInfo { CityName = "y01", SceneName = "1" }, Array.Empty<ScnNpcInfo>(), objects);

        private static NativeArchiveQuerySnapshot Archive(params NativeArchiveQueryRecord[] records) => new()
        {
            MissingScenesKnownAbsent = true,
            Scenes = new List<NativeArchiveQueryScene>
            {
                new() { City = "y01", Room = "1", Records = new List<NativeArchiveQueryRecord>(records) },
            },
        };

        private static NativeArchiveQueryRecord Record(ScnObjectInfo info) => new()
        {
            Id = info.Id,
            Type = (byte)info.Type,
            Switch = info.SwitchState,
            SubState = (int)info.Type is 26 or 41 ? (byte)0 : null,
            ObjectInfo = NativeObjectInfo.Copy(info),
        };

        private static ScnObjectInfo Info(byte id, int type, byte switchState) => new()
        {
            Id = id,
            Type = (SceneObjectType)type,
            SwitchState = switchState,
            InitActive = 1,
            Times = 255,
            Name = "jg11.pol",
            Parameters = new int[6],
            RawParameters = new float[6],
            Reserved = new uint[44],
            Path = new ScnPath { GameBoxWaypoints = new GameBoxVector3[16] },
            FailedMessage = "",
            DependentSceneName = "",
            SfxName = "",
        };

        private static void AssertInfo(ScnObjectInfo expected, ScnObjectInfo actual) =>
            Assert.That(JToken.DeepEquals(JToken.FromObject(expected), JToken.FromObject(actual)), Is.True);
    }
}
#endif
