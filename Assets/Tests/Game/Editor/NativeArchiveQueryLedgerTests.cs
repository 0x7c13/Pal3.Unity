// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using State;

    public sealed class NativeArchiveQueryLedgerTests
    {
        [Test]
        public void FreshArchiveDistinguishesDefaultZeroRecordFromMissingRecordAndEmptyScene()
        {
            var ledger = new NativeArchiveQueryLedger();
            Assert.That(ledger.Lookup("q09", "b", 0).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
            ledger.Publish("q09", "b", new[] { Record(0, 26, 0, 0) });
            NativeArchiveQueryResult found = ledger.Lookup("Q09", "B", 0);
            Assert.That(found.Status, Is.EqualTo(NativeArchiveQueryStatus.Found));
            Assert.That(found.Record.Switch, Is.Zero);
            Assert.That(found.Record.SubState, Is.EqualTo((byte)0));
            Assert.That(ledger.Lookup("q09", "b", 1).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
            ledger.Publish("q09", "b", Array.Empty<NativeArchiveQueryRecord>());
            NativeArchiveQuerySnapshot snapshot = ledger.Capture();
            Assert.That(snapshot.Scenes.Count, Is.EqualTo(1));
            Assert.That(snapshot.Scenes[0].Records, Is.Empty);
            Assert.That(ledger.Lookup("q09", "b", 0).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
        }

        [Test]
        public void LegacyHistoryStaysUnknownAcrossCaptureAndJsonResaveExceptForPublishedScenes()
        {
            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(null);
            Assert.That(ledger.Lookup("q09", "b", 0).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            ledger.Publish("q09", "b", Array.Empty<NativeArchiveQueryRecord>());
            var restored = new NativeArchiveQueryLedger();
            restored.Restore(RoundTrip(ledger.Capture()));
            Assert.That(restored.Capture().MissingScenesKnownAbsent, Is.False);
            Assert.That(restored.Lookup("q09", "b", 0).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
            Assert.That(restored.Lookup("y01", "1", 0).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            restored.Reset();
            Assert.That(restored.Lookup("y01", "1", 0).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
        }

        [Test]
        public void QueryUsesFirstRecordIncludingWrongTypeAndDoesNotMergeLaterDuplicateScenes()
        {
            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(new NativeArchiveQuerySnapshot
            {
                MissingScenesKnownAbsent = true,
                Scenes = new List<NativeArchiveQueryScene>
                {
                    Scene("q09", "b", Record(4, 17, 9), Record(4, 26, 2, 255)),
                    Scene("Q09", "B", Record(5, 41, 3, 2)),
                },
            });
            NativeArchiveQueryResult found = ledger.Lookup("q09", "b", 4);
            Assert.That(found.Record.Type, Is.EqualTo((byte)17));
            Assert.That(found.Record.Switch, Is.EqualTo((byte)9));
            Assert.That(found.Record.SubState, Is.Null);
            Assert.That(ledger.Lookup("q09", "b", 5).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
            ledger.Publish("Q09", "B", new[] { Record(4, 41, 8, 0) });
            NativeArchiveQuerySnapshot snapshot = ledger.Capture();
            Assert.That(snapshot.Scenes.Count, Is.EqualTo(2));
            Assert.That(snapshot.Scenes[0].Records.Count, Is.EqualTo(1));
            Assert.That(snapshot.Scenes[0].Records[0].Switch, Is.EqualTo((byte)8));
            Assert.That(snapshot.Scenes[1].Records[0].Id, Is.EqualTo((byte)5));
        }

        [TestCase(-65536, false)]
        [TestCase(-1, false)]
        [TestCase(0, true)]
        [TestCase(255, true)]
        [TestCase(256, false)]
        [TestCase(65536, false)]
        [TestCase(65676, false)]
        public void ArchiveIdsCompareCompleteIntRatherThanLowWordOrByte(int id, bool found)
        {
            var ledger = new NativeArchiveQueryLedger();
            ledger.Publish("y01", "1", new[] { Record(0, 57, 7), Record(255, 41, 8, 255) });
            Assert.That(ledger.Lookup("y01", "1", id).Status,
                Is.EqualTo(found ? NativeArchiveQueryStatus.Found : NativeArchiveQueryStatus.Absent));
        }

        [TestCase(-65536)]
        [TestCase(-1)]
        [TestCase(256)]
        [TestCase(65536)]
        [TestCase(65676)]
        public void ByteIdRangeProvesAbsenceEvenWhenLegacySceneHistoryIsUnknown(int id)
        {
            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(null);
            Assert.That(ledger.Lookup("q09", "b", id).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
            Assert.That(ledger.Lookup("q09", "b", 0).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
        }

        [TestCase(26, 0)]
        [TestCase(26, 1)]
        [TestCase(26, 3)]
        [TestCase(26, 4)]
        [TestCase(26, 255)]
        [TestCase(41, 0)]
        [TestCase(41, 2)]
        [TestCase(41, 255)]
        public void JsonRoundTripKeepsRawChestSubByteIndependentOfSwitch(int type, int sub)
        {
            var ledger = new NativeArchiveQueryLedger();
            ledger.Publish("q09", "b", new[] { Record(4, (byte)type, 73, (byte)sub) });
            var restored = new NativeArchiveQueryLedger();
            restored.Restore(RoundTrip(ledger.Capture()));
            NativeArchiveQueryResult found = restored.Lookup("q09", "b", 4);
            Assert.That(found.Record.Switch, Is.EqualTo((byte)73));
            Assert.That(found.Record.SubState, Is.EqualTo((byte)sub));
        }

        [Test]
        public void PublishedAndRestoredDataCannotBeMutatedThroughInputCaptureOrLookupAliases()
        {
            var ledger = new NativeArchiveQueryLedger();
            NativeArchiveQueryRecord record = Record(4, 26, 7, 0);
            var records = new List<NativeArchiveQueryRecord> { record };
            ledger.Publish("q09", "b", records);
            record.Switch = 99;
            records.Clear();
            NativeArchiveQuerySnapshot capture = ledger.Capture();
            capture.Scenes[0].Records[0].Switch = 88;
            ledger.Lookup("q09", "b", 4).Record.Switch = 77;
            Assert.That(ledger.Lookup("q09", "b", 4).Record.Switch, Is.EqualTo((byte)7));
            ledger.Restore(capture);
            capture.Scenes[0].Records.Clear();
            Assert.That(ledger.Lookup("q09", "b", 4).Record.Switch, Is.EqualTo((byte)88));
        }

        [Test]
        public void MementoCaptureDoesNotPublishLiveDataAndCanRestorePreviousHistory()
        {
            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(null);
            NativeArchiveQuerySnapshot before = ledger.Capture();
            ledger.Publish("q09", "b", new[] { Record(4, 26, 2, 4) });
            ledger.Restore(before);
            Assert.That(ledger.Lookup("q09", "b", 4).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            Assert.That(before.Scenes, Is.Empty);
            Assert.That(before.MissingScenesKnownAbsent, Is.False);
        }

        [Test]
        public void FailedProducerCannotPublishPartialSceneOrClearOldRecords()
        {
            var ledger = new NativeArchiveQueryLedger();
            ledger.Publish("q09", "b", new[] { Record(4, 41, 7, 2) });
            Assert.Throws<InvalidOperationException>(() => ledger.Publish("q09", "b", ThrowAfterOne()));
            Assert.That(ledger.Lookup("q09", "b", 4).Record.Switch, Is.EqualTo((byte)7));
            Assert.That(ledger.Lookup("q09", "b", 5).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
        }

        [TestCase(26)]
        [TestCase(41)]
        public void MissingChestByteIsInvalidAndDoesNotReplacePublishedHistory(int type)
        {
            var ledger = new NativeArchiveQueryLedger();
            ledger.Publish("q09", "b", new[] { Record(4, 41, 7, 0) });
            Assert.Throws<ArgumentException>(() => ledger.Publish("q09", "b", new[] { Record(4, (byte)type, 9) }));
            NativeArchiveQuerySnapshot bad = ledger.Capture();
            bad.Scenes[0].Records[0].SubState = null;
            Assert.That(bad.IsValid(), Is.False);
            Assert.Throws<ArgumentException>(() => ledger.Restore(bad));
            Assert.That(ledger.Lookup("q09", "b", 4).Record.Switch, Is.EqualTo((byte)7));
        }

        [Test]
        public void JsonCannotInventMissingRequiredZeroValuedFields()
        {
            const string missingId = "{\"Type\":26,\"Switch\":0,\"SubState\":0}";
            const string missingSub = "{\"Id\":0,\"Type\":26,\"Switch\":0}";
            Assert.Throws<JsonSerializationException>(() => JsonConvert.DeserializeObject<NativeArchiveQueryRecord>(missingId));
            Assert.Throws<JsonSerializationException>(() => JsonConvert.DeserializeObject<NativeArchiveQueryRecord>(missingSub));
        }

        [Test]
        public void ResourceNamesUseAsciiByteFoldAndCStringBoundaryWithoutUnicodeCaseAliases()
        {
            var ledger = new NativeArchiveQueryLedger();
            ledger.Publish("q09", "s", new[] { Record(4, 41, 7, 0) });
            Assert.That(ledger.Lookup("Q09\0ignored", "S\0ignored", 4).Status, Is.EqualTo(NativeArchiveQueryStatus.Found));
            Assert.That(ledger.Lookup("q09", "\u017f", 4).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
            Assert.That(NativeArchiveQueryNames.IsResourceName("q09\0ignored"), Is.False);
        }

        [Test]
        public void PreparedSavePayloadDoesNotPublishBeforeOpenAndCannotMutateTheLaterCommit()
        {
            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(null);
            NativeArchiveQueryLedger.PreparedPublication prepared = ledger.PreparePublication("q09", "b", new[] { Record(4, 26, 9, 0) });
            NativeArchiveQuerySnapshot payload = RoundTrip(prepared.Capture());
            payload.Scenes[0].Records[0].Switch = 55;
            Assert.That(ledger.Lookup("q09", "b", 4).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            Assert.That(prepared.Capture().Scenes[0].Records[0].Switch, Is.EqualTo((byte)9));
            prepared.Commit();
            Assert.That(ledger.Lookup("q09", "b", 4).Record.Switch, Is.EqualTo((byte)9));
            Assert.That(ledger.Lookup("y01", "1", 4).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            Assert.Throws<InvalidOperationException>(() => prepared.Commit());
        }

        [TestCase("reset")]
        [TestCase("restore")]
        [TestCase("publish")]
        public void PreparedSaveCannotOverwriteAChangedSessionOrNewerPublication(string change)
        {
            var ledger = new NativeArchiveQueryLedger();
            NativeArchiveQueryLedger.PreparedPublication prepared = ledger.PreparePublication("q09", "b", new[] { Record(4, 26, 9, 0) });
            if (change == "reset")
                ledger.Reset();
            else if (change == "restore")
                ledger.Restore(null);
            else
                ledger.Publish("y01", "1", new[] { Record(140, 57, 77) });
            Assert.Throws<InvalidOperationException>(() => prepared.Commit());
            Assert.That(ledger.Lookup("q09", "b", 4).Status, Is.EqualTo(change == "restore"
                ? NativeArchiveQueryStatus.Unknown : NativeArchiveQueryStatus.Absent));
            if (change == "publish")
                Assert.That(ledger.Lookup("y01", "1", 140).Record.Switch, Is.EqualTo((byte)77));
        }

        private static NativeArchiveQuerySnapshot RoundTrip(NativeArchiveQuerySnapshot snapshot) =>
            JsonConvert.DeserializeObject<NativeArchiveQuerySnapshot>(JsonConvert.SerializeObject(snapshot));

        private static NativeArchiveQueryRecord Record(byte id, byte type, byte value, byte? sub = null) => new()
        {
            Id = id,
            Type = type,
            Switch = value,
            SubState = sub,
        };

        private static NativeArchiveQueryScene Scene(string city, string room, params NativeArchiveQueryRecord[] records) => new()
        {
            City = city,
            Room = room,
            Records = new List<NativeArchiveQueryRecord>(records),
        };

        private static IEnumerable<NativeArchiveQueryRecord> ThrowAfterOne()
        {
            yield return Record(5, 41, 9, 0);
            throw new InvalidOperationException("Controlled producer failure before scene publication.");
        }
    }
}
#endif
