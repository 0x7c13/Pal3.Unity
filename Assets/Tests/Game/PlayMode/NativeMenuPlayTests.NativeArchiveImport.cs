// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Security.Cryptography;
    using System.Text;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Data;
    using NUnit.Framework;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator CollisionEffectsImportSubStateSeparatelyFromTheAnimationCallback()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var info = new byte[0x25c];
            info[0] = 3;
            info[1] = 1;
            info[2] = 9;
            foreach (byte sub in new byte[] { 0, 1 })
            {
                foreach (byte pose in new byte[] { 0, 1 })
                {
                    var record = ArchiveImportRecord(info, (byte)SceneObjectType.Shakeable, 0, sub);
                    record[0x25c] = 1;
                    record[0x264] = pose;
                    var snapshot = new GameSaveSnapshot
                    {
                        OriginalArchiveSha256 = ArchiveImportSha256(record),
                        OriginalImportRevision = 8,
                    };
                    ArchiveImportReader()(ArchiveImportHistory(("q03", "n01", new[] { record })),
                        resources, snapshot, Array.Empty<byte>());
                    var state = snapshot.World.Single().State;
                    Assert.That(state.InteractionAnimationCompleted, Is.EqualTo(pose == 1));
                    Assert.That(state.ScriptMovementSpecialState ?? pose, Is.EqualTo(sub));
                    Assert.That(snapshot.OriginalImportRevision,
                        Is.EqualTo(sub == pose ? 8 : OriginalSaveImporter.ShakeImportRevision));
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeArchiveImportRealM04DefaultChestRetainsTypedZeroAndPublishedPresence()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();
            GameResourceProvider resources = Get<GameResourceProvider>();
            byte[] originalInfo = ArchiveImportReadRealM04ChestInfo(resources);
            byte[] record = ArchiveImportRecord(originalInfo, 26, originalInfo[3], 0);
            CollectionAssert.AreEqual(originalInfo, record.Take(0x25c).ToArray(),
                "All604 Info bytes come from the real SCN, not a fabricated default chest.");
            Assert.That(record.Skip(0x25c).All(value => value == 0), Is.True,
                "Only the absent12-byte model extra and36-byte Sub are controlled zero data.");

            var candidate = new GameSaveSnapshot(); // local ReadScenes output, never written to a slot
            ArchiveImportReader()(ArchiveImportHistory(("m04", "1", new[] { record })),
                resources, candidate, Array.Empty<byte>());
            SavedSceneObject typed = candidate.World.Single();
            Assert.That(typed.Id, Is.EqualTo(63));
            Assert.That(typed.State.NativeChestRecord, Is.Not.Null,
                "A complete raw chest child, including state0, is restoration data rather than a sparse default.");
            Assert.That(typed.State.NativeChestRecord.SubState, Is.Zero);
            Assert.That(typed.State.NativeChestRecord.Info.Type, Is.EqualTo(SceneObjectType.RareChest));
            Assert.That(typed.State.NativeChestRecord.Info.CanOnlyBeTriggeredOnce, Is.EqualTo(1));
            Assert.That(candidate.Monsters, Is.Empty);
            Assert.That(candidate.NativeArchiveQueries, Is.Not.Null);
            Assert.That(candidate.NativeArchiveQueries.MissingScenesKnownAbsent, Is.True);
            Assert.That(candidate.NativeArchiveQueries.Scenes.Count, Is.EqualTo(1));
            NativeArchiveQueryRecord projected = candidate.NativeArchiveQueries.Scenes[0].Records.Single();
            Assert.That(projected.Id, Is.EqualTo(63));
            Assert.That(projected.Type, Is.EqualTo(26));
            Assert.That(projected.Switch, Is.Zero);
            Assert.That(projected.SubState, Is.EqualTo((byte)0));

            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(candidate.NativeArchiveQueries);
            NativeArchiveQueryResult found = ledger.Lookup("M04", "1", 63);
            Assert.That(found.Status, Is.EqualTo(NativeArchiveQueryStatus.Found));
            Assert.That(found.Record.SubState, Is.EqualTo((byte)0),
                "Stored zero is present and must not be confused with an absent/default-only override.");
            Assert.That(ledger.Lookup("m04", "1", 319).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent),
                "Archive lookup compares the entire int32 ID, without truncating319 to63.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeArchiveImportPreservesRawHistoryBeforeScnFilteringAndKeepsFirstDuplicateQueries()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();
            GameResourceProvider resources = Get<GameResourceProvider>();
            byte[] originalInfo = ArchiveImportReadRealM04ChestInfo(resources);
            Assert.That(resources.FileExists(FileConstants.GetScnFileVirtualPath("native_missing", "history")), Is.False);
            Assert.That(resources.FileExists(FileConstants.GetScnFileVirtualPath("native_missing", "empty")), Is.False);
            byte[] wrongFirst = ArchiveImportRecord(originalInfo, 0, 17, 13);
            byte[] laterChest = ArchiveImportRecord(originalInfo, 26, 18, 255);
            byte[] wrongAuthoredChest = ArchiveImportRecord(originalInfo, 41, 19, 0);
            byte[] laterScene = ArchiveImportRecord(originalInfo, 26, 99, 0);
            byte[] missingZero = ArchiveImportRecord(originalInfo, 26, 31, 0);
            missingZero[0] = 9;
            byte[] missing255 = ArchiveImportRecord(originalInfo, 41, 32, 255);
            missing255[0] = 9;
            byte[] bytes = ArchiveImportHistory(
                ("m04", "1", new[] { wrongFirst, laterChest, wrongAuthoredChest }),
                ("m04", "1", new[] { laterScene }),
                ("native_missing", "history", new[] { missingZero, missing255 }),
                ("native_missing", "empty", Array.Empty<byte[]>()),
                ("native_missing", "empty", new[] { missing255 }));
            var candidate = new GameSaveSnapshot();
            ArchiveImportReader()(bytes, resources, candidate, Array.Empty<byte>());

            NativeArchiveQuerySnapshot projection = candidate.NativeArchiveQueries;
            Assert.That(projection, Is.Not.Null);
            Assert.That(projection.MissingScenesKnownAbsent, Is.True);
            CollectionAssert.AreEqual(new[] { "m04/1", "m04/1", "native_missing/history", "native_missing/empty", "native_missing/empty" },
                projection.Scenes.Select(scene => scene.City + "/" + scene.Room).ToArray());
            CollectionAssert.AreEqual(new[] { 3, 1, 2, 0, 1 }, projection.Scenes.Select(scene => scene.Records.Count).ToArray());
            CollectionAssert.AreEqual(new byte[] { 0, 26, 41 }, projection.Scenes[0].Records.Select(row => row.Type).ToArray());
            CollectionAssert.AreEqual(new byte[] { 17, 18, 19 }, projection.Scenes[0].Records.Select(row => row.Switch).ToArray());
            Assert.That(projection.Scenes[0].Records[0].SubState, Is.Null,
                "Type0 has no163 Sub projection even when its raw storage byte is nonzero.");
            Assert.That(projection.Scenes[0].Records[1].SubState, Is.EqualTo((byte)255));
            Assert.That(projection.Scenes[0].Records[2].SubState, Is.EqualTo((byte)0),
                "Raw archive type41 survives even though the installed same-ID object is type26.");
            Assert.That(projection.Scenes[1].Records.Single().Switch, Is.EqualTo(99));
            CollectionAssert.AreEqual(new byte[] { 26, 41 }, projection.Scenes[2].Records.Select(row => row.Type).ToArray());
            CollectionAssert.AreEqual(new byte[] { 31, 32 }, projection.Scenes[2].Records.Select(row => row.Switch).ToArray());
            CollectionAssert.AreEqual(new byte?[] { 0, 255 }, projection.Scenes[2].Records.Select(row => row.SubState).ToArray());

            SavedSceneObject modern = candidate.World.Single();
            Assert.That(modern.City, Is.EqualTo("m04"));
            Assert.That(modern.Scene, Is.EqualTo("1"));
            Assert.That(modern.Id, Is.EqualTo(63));
            Assert.That(modern.State.SwitchState, Is.EqualTo(99),
                "Modern typed restoration retains its last accepted matching record; query history has a different consumer.");
            Assert.That(candidate.Monsters, Is.Empty);
            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(projection);
            NativeArchiveQueryResult first = ledger.Lookup("m04", "1", 63);
            Assert.That(first.Status, Is.EqualTo(NativeArchiveQueryStatus.Found));
            Assert.That(first.Record.Type, Is.Zero,
                "Do not skip the first wrong-type query result to find a later chest or a later duplicate scene.");
            Assert.That(first.Record.Switch, Is.EqualTo(17));
            Assert.That(first.Record.SubState, Is.Null);
            NativeArchiveQueryResult absentScn = ledger.Lookup("native_missing", "history", 9);
            Assert.That(absentScn.Status, Is.EqualTo(NativeArchiveQueryStatus.Found));
            Assert.That(absentScn.Record.Type, Is.EqualTo(26));
            Assert.That(absentScn.Record.SubState, Is.EqualTo((byte)0));
            Assert.That(ledger.Lookup("native_missing", "empty", 9).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent),
                "The first existing empty scene must not fall through to a later same-name scene.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeArchiveImportRejectsMalformedHistoryWithoutPublishingAPartialCandidate()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();
            GameResourceProvider resources = Get<GameResourceProvider>();
            byte[] info = ArchiveImportReadRealM04ChestInfo(resources);
            byte[] valid = ArchiveImportHistory(("m04", "1", new[] { ArchiveImportRecord(info, 26, 0, 0) }));
            var read = ArchiveImportReader();
            var validCandidate = new GameSaveSnapshot();
            read(valid, resources, validCandidate, Array.Empty<byte>());
            Assert.That(validCandidate.NativeArchiveQueries.Scenes.Single().Records.Single().SubState, Is.EqualTo((byte)0),
                "The same production delegate and real-resource framing must first accept the uncorrupted control.");

            var malformed = new (string Label, byte[] Data)[]
            {
                ("negative scene count", ArchiveImportWithInt32(valid, 0, -1)),
                ("scene count exceeds byte budget", ArchiveImportWithInt32(valid, 0, int.MaxValue)),
                ("negative object count", ArchiveImportWithInt32(valid, 4 + 0x84, -1)),
                ("object count exceeds byte budget", ArchiveImportWithInt32(valid, 4 + 0x84, 2)),
                ("negative monster count", ArchiveImportWithInt32(valid, valid.Length - 4, -1)),
                ("truncated object record", valid.Take(valid.Length - 32).ToArray()),
                ("unconsumed trailing byte", valid.Concat(new byte[] { 0x5a }).ToArray()),
            };
            foreach (var malformedCase in malformed)
            {
                var candidate = new GameSaveSnapshot();
                Assert.Throws<InvalidDataException>(() => read(malformedCase.Data, resources, candidate, Array.Empty<byte>()),
                    malformedCase.Label);
                Assert.That(candidate.NativeArchiveQueries, Is.Null, malformedCase.Label);
                Assert.That(candidate.World, Is.Empty, malformedCase.Label);
                Assert.That(candidate.Monsters, Is.Empty, malformedCase.Label);
                var ledger = new NativeArchiveQueryLedger();
                ledger.Restore(candidate.NativeArchiveQueries);
                Assert.That(ledger.Lookup("m04", "1", 63).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown),
                    malformedCase.Label + ": a rejected local parse must not yield a usable known archive projection.");
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeArchiveImportRealOrdinaryDefaultStaysSparseWhileItsRecordRemainsQueryable()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();
            GameResourceProvider resources = Get<GameResourceProvider>();
            string path = FileConstants.GetScnFileVirtualPath("m04", "1");
            var files = (ICpkFileSystem)Field(resources, "_fileSystem");
            byte[] scn = files.ReadAllBytes(path);
            Assert.That(ArchiveImportSha256(scn), Is.EqualTo("6bc907fe8df09c7731e6e4b740c88a03eab98f7b1eaab531e0918b6963d8e461"));
            ScnFile authored = resources.GetGameResourceFile<ScnFile>(path);
            int index = Array.FindIndex(authored.ObjectInfos, info => info.Id == 64);
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            ScnObjectInfo ordinary = authored.ObjectInfos[index];
            Assert.That((int)ordinary.Type, Is.EqualTo(2));
            Assert.That(ordinary.Name, Is.EqualTo("_a.cvd"));
            int offset = BitConverter.ToInt32(scn, 14);
            byte[] infoBytes = scn.Skip(offset + index * 0x25c).Take(0x25c).ToArray();
            Assert.That(ArchiveImportSha256(infoBytes), Is.EqualTo("d10a710914e924ab75f53a084d7d3187058c5bf52c7a63e59fda650068386fb4"));
            byte[] record = ArchiveImportRecord(infoBytes, 2, infoBytes[3], 0);
            var candidate = new GameSaveSnapshot();
            ArchiveImportReader()(ArchiveImportHistory(("m04", "1", new[] { record })),
                resources, candidate, Array.Empty<byte>());
            Assert.That(candidate.World, Is.Empty,
                "An unchanged ordinary non-child record still has no modern sparse override.");
            Assert.That(candidate.Monsters, Is.Empty);
            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(candidate.NativeArchiveQueries);
            NativeArchiveQueryResult found = ledger.Lookup("m04", "1", 64);
            Assert.That(found.Status, Is.EqualTo(NativeArchiveQueryStatus.Found));
            Assert.That(found.Record.Type, Is.EqualTo(2));
            Assert.That(found.Record.Switch, Is.EqualTo(ordinary.SwitchState));
            Assert.That(found.Record.SubState, Is.Null);
            AssertQaAudioMuted();
        }

        private delegate void ArchiveImportScenesReader(ReadOnlySpan<byte> data, GameResourceProvider resources,
            GameSaveSnapshot save, ReadOnlySpan<byte> misc);

        private static ArchiveImportScenesReader ArchiveImportReader()
        {
            MethodInfo method = typeof(OriginalSaveImporter).GetMethod("ReadScenes", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(method, Is.Not.Null);
            CollectionAssert.AreEqual(new[] { typeof(ReadOnlySpan<byte>), typeof(GameResourceProvider), typeof(GameSaveSnapshot), typeof(ReadOnlySpan<byte>) },
                method.GetParameters().Select(parameter => parameter.ParameterType).ToArray());
            Assert.That(method.ReturnType, Is.EqualTo(typeof(void)));
            return (ArchiveImportScenesReader)method.CreateDelegate(typeof(ArchiveImportScenesReader));
        }

        private static byte[] ArchiveImportReadRealM04ChestInfo(GameResourceProvider resources)
        {
            string path = FileConstants.GetScnFileVirtualPath("m04", "1");
            Assert.That(resources.FileExists(path), Is.True);
            var files = (ICpkFileSystem)Field(resources, "_fileSystem");
            Assert.That(files, Is.Not.Null);
            byte[] scn = files.ReadAllBytes(path);
            Assert.That(ArchiveImportSha256(scn), Is.EqualTo("6bc907fe8df09c7731e6e4b740c88a03eab98f7b1eaab531e0918b6963d8e461"));
            Assert.That(scn[0], Is.EqualTo((byte)'S'));
            Assert.That(scn[1], Is.EqualTo((byte)'C'));
            Assert.That(scn[2], Is.EqualTo((byte)'N'));
            ScnFile authored = resources.GetGameResourceFile<ScnFile>(path);
            ScnObjectInfo chest = authored.ObjectInfos.Single(info => info.Id == 63);
            Assert.That(chest.Type, Is.EqualTo(SceneObjectType.RareChest));
            Assert.That(chest.SwitchState, Is.Zero);
            Assert.That(chest.InitActive, Is.EqualTo(1));
            Assert.That(chest.Name.ToLowerInvariant(), Is.EqualTo("wz02_1.cvd"));
            int count = BitConverter.ToInt16(scn, 12);
            int offset = BitConverter.ToInt32(scn, 14);
            Assert.That(count, Is.EqualTo(authored.ObjectInfos.Length));
            Assert.That(offset, Is.GreaterThanOrEqualTo(0));
            Assert.That((long)offset + (long)count * 0x25c, Is.LessThanOrEqualTo(scn.Length));
            int index = Array.FindIndex(authored.ObjectInfos, info => info.Id == 63);
            byte[] record = scn.Skip(offset + index * 0x25c).Take(0x25c).ToArray();
            Assert.That(record.Length, Is.EqualTo(0x25c));
            Assert.That(record[0], Is.EqualTo(63));
            Assert.That(record[0x48], Is.EqualTo(26));
            Assert.That(ArchiveImportSha256(record), Is.EqualTo("dca72bb270fedf0837a69adec954e61e1cf243cd5eace5669a866cb136011c2d"));
            return record;
        }

        private static byte[] ArchiveImportRecord(byte[] info, byte type, byte switchState, byte subState)
        {
            Assert.That(info.Length, Is.EqualTo(0x25c));
            byte[] record = new byte[0x28c];
            Buffer.BlockCopy(info, 0, record, 0, info.Length);
            record[0x48] = type;
            record[3] = switchState;
            record[0x284] = subState;
            return record;
        }

        private static byte[] ArchiveImportHistory(params (string City, string Room, byte[][] Records)[] scenes)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
            writer.Write(scenes.Length);
            foreach (var scene in scenes)
            {
                byte[] info = new byte[0x84];
                byte[] city = Encoding.ASCII.GetBytes(scene.City);
                byte[] room = Encoding.ASCII.GetBytes(scene.Room);
                Assert.That(city.Length, Is.LessThan(32));
                Assert.That(room.Length, Is.LessThan(32));
                Buffer.BlockCopy(city, 0, info, 0, city.Length);
                Buffer.BlockCopy(room, 0, info, 32, room.Length);
                writer.Write(info);
                writer.Write(scene.Records.Length);
                foreach (byte[] record in scene.Records)
                {
                    Assert.That(record.Length, Is.EqualTo(0x28c));
                    writer.Write(record);
                }
                writer.Write(0); // no controlled monster records
            }
            writer.Flush();
            return stream.ToArray();
        }

        private static byte[] ArchiveImportWithInt32(byte[] bytes, int offset, int value)
        {
            byte[] changed = (byte[])bytes.Clone();
            Buffer.BlockCopy(BitConverter.GetBytes(value), 0, changed, offset, sizeof(int));
            return changed;
        }

        private static string ArchiveImportSha256(byte[] bytes)
        {
            using SHA256 algorithm = SHA256.Create();
            return BitConverter.ToString(algorithm.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
        }
    }
}
#endif
