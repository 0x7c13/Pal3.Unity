// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Text;
    using Contract.Constants;
    using DataReader;
    using DataReader.Cpk;
    using DataReader.Scn;
    using FileSystem;
    using NUnit.Framework;

    public sealed class NativeObjectInfoLayoutTests
    {
#if PAL3
        private const int ObjectSize = 0x26C;
        private const int ScriptOffset = 0x80;
        private const int MoveOffset = 0x198;
        private const int ReservedOffset = 0x19C;
#elif PAL3A
        private const int ObjectSize = 0x25C;
        private const int ScriptOffset = 0x88;
        private const int MoveOffset = 0x1A4;
        private const int ReservedOffset = 0x1AC;
#endif

        [TestCase(false)]
        [TestCase(true)]
        public void AbsoluteNativeOffsetsSeparateRequirementWordsAndPreserveBothRecordBoundaries(bool unsafeReader)
        {
            byte[] data = TwoNativeRecords();
            using IBinaryReader reader = ProtocolTestData.Reader(data, unsafeReader);
            ScnFile file = new ScnFileReader().Read(reader, 936);
            for (int i = 0; i < 2; i++)
            {
                ScnObjectInfo item = file.ObjectInfos[i];
                Assert.That(item.Id, Is.EqualTo(7 + i));
                Assert.That(item.RequireSpecialAction, Is.EqualTo(0xA1));
                Assert.That(item.RequireItem, Is.EqualTo(0x1234));
                Assert.That(item.RequireMoney, Is.EqualTo(0x2345));
                Assert.That(item.RequireLevel, Is.EqualTo(0x3456));
                Assert.That(item.RequireAttackValue, Is.EqualTo(0x4567));
                Assert.That(item.RequireAllMechanismsSolved, Is.EqualTo(0xB2));
                Assert.That(item.FailedMessage, Is.EqualTo("native fail"));
                Assert.That(item.ScriptId, Is.EqualTo(0x10203040u + i));
                Assert.That(item.ScriptMoved, Is.EqualTo(0x87654321u));
                Assert.That(item.Reserved[0], Is.EqualTo(0xAABBCCDDu));
#if PAL3
                Assert.That(item.Reserved.Length, Is.EqualTo(52));
                Assert.That(item.GetParameterValue(0), Is.EqualTo(1));
#elif PAL3A
                Assert.That(item.NotUsed, Is.EqualTo(0x89ABCDEFu));
                Assert.That(item.Reserved.Length, Is.EqualTo(44));
                Assert.That(item.GetParameterValue(0), Is.EqualTo(1.25f));
#endif
            }
            Assert.That(reader.Position, Is.EqualTo(data.Length));
        }

#if PAL3A
        [TestCase(false)]
        [TestCase(true)]
        public void GroupAndOnceAreNativeBytesAndNeverConsumeAdjacentPadding(bool unsafeReader)
        {
            byte[] data = TwoNativeRecords();
            using IBinaryReader reader = ProtocolTestData.Reader(data, unsafeReader);
            ScnFile file = new ScnFileReader().Read(reader, 936);
            Assert.That(typeof(ScnObjectInfo).GetField(nameof(ScnObjectInfo.LinkedObjectGroupId)).FieldType,
                Is.EqualTo(typeof(byte)));
            Assert.That(typeof(ScnObjectInfo).GetField(nameof(ScnObjectInfo.CanOnlyBeTriggeredOnce)).FieldType,
                Is.EqualTo(typeof(byte)));
            foreach (ScnObjectInfo item in file.ObjectInfos)
            {
                Assert.That(item.LinkedObjectGroupId, Is.EqualTo(2), "Raw84=2; raw85=1 is native padding, not group258.");
                Assert.That(item.CanOnlyBeTriggeredOnce, Is.Zero, "Raw1A8=0; nonzero1A9..1AB cannot manufacture a flag.");
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        [Category("LocalGameData")]
        public void ActualReleasedAInfoContainsOpaque80AndKnownGroupAndOnceBytes(bool unsafeReader)
        {
            string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT");
            Assert.That(root, Is.Not.Null.And.Not.Empty, "Set the actual PAL3A_TEST_DATA_ROOT; this case cannot silently skip.");
            var crc = new Crc32Hash();
            crc.Init();
            var files = new CpkFileSystem(root, crc, 936);
            try
            {
                files.Mount("scene/SCN.CPK", 936);
                byte[] q01 = files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("q01", "1"));
                using (IBinaryReader reader = ProtocolTestData.Reader(q01, unsafeReader))
                {
                    ScnFile scene = new ScnFileReader().Read(reader, 936);
                    int index = Array.FindIndex(scene.ObjectInfos, item => item.Id == 2);
                    Assert.That(index, Is.GreaterThanOrEqualTo(0));
                    int rawOffset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(q01.AsSpan(14)) + index * ObjectSize);
                    Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(q01.AsSpan(rawOffset + 0x64)), Is.Zero);
                    Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(q01.AsSpan(rawOffset + 0x80)), Is.EqualTo(6404u));
                    Assert.That((int)scene.ObjectInfos[index].Type, Is.EqualTo(46));
                    Assert.That(scene.ObjectInfos[index].NotUsed, Is.EqualTo(6404u));
                }
                byte[] m04 = files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("m04", "1"));
                using (IBinaryReader reader = ProtocolTestData.Reader(m04, unsafeReader))
                {
                    ScnFile scene = new ScnFileReader().Read(reader, 936);
                    ScnObjectInfo door = Array.Find(scene.ObjectInfos, item => item.Id == 56);
                    ScnObjectInfo chest = Array.Find(scene.ObjectInfos, item => item.Id == 63);
                    Assert.That((int)door.Type, Is.EqualTo(14));
                    Assert.That(door.LinkedObjectGroupId, Is.EqualTo(1));
                    Assert.That((int)chest.Type, Is.EqualTo(26));
                    Assert.That(chest.CanOnlyBeTriggeredOnce, Is.EqualTo(1));
                }
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }
#endif

        // These offsets come from the original P struct/A421F42 reader and
        // A42A310 copier. No sequential writer mirrors the production parser.
        private static byte[] TwoNativeRecords()
        {
            const int offset = 256;
            byte[] data = new byte[offset + ObjectSize * 2];
            data[0] = (byte)'S';
            data[1] = (byte)'C';
            data[2] = (byte)'N';
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), offset);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), 2);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(14), offset);
            for (int i = 0; i < 2; i++)
            {
                Span<byte> record = data.AsSpan(offset + i * ObjectSize, ObjectSize);
                record[0] = (byte)(7 + i);
                record[1] = 1;
                record[2] = 255;
                Encoding.ASCII.GetBytes("native.pol").CopyTo(record[4..]);
                record[0x48] = 17;
                for (int p = 0; p < 6; p++)
                {
#if PAL3
                    BinaryPrimitives.WriteInt32LittleEndian(record[(0x4C + p * 4)..], p + 1);
#elif PAL3A
                    BinaryPrimitives.WriteInt32LittleEndian(record[(0x4C + p * 4)..], BitConverter.SingleToInt32Bits(p + 1.25f));
#endif
                }
                record[0x64] = 0xA1;
                record[0x65] = 0xD5;
                BinaryPrimitives.WriteUInt16LittleEndian(record[0x66..], 0x1234);
                BinaryPrimitives.WriteUInt16LittleEndian(record[0x68..], 0x2345);
                BinaryPrimitives.WriteUInt16LittleEndian(record[0x6A..], 0x3456);
                BinaryPrimitives.WriteUInt16LittleEndian(record[0x6C..], 0x4567);
                record[0x6E] = 0xB2;
                Encoding.ASCII.GetBytes("native fail").CopyTo(record[0x6F..]);
                record[0x7F] = 0xD7;
#if PAL3A
                BinaryPrimitives.WriteUInt32LittleEndian(record[0x80..], 0x89ABCDEF);
                record[0x84] = 2;
                record[0x85] = 1;
                record[0x86] = 0xFE;
                record[0x87] = 0xDC;
                record[0x1A8] = 0;
                record[0x1A9] = 0xFE;
                record[0x1AA] = 0xDC;
                record[0x1AB] = 0xBA;
#endif
                BinaryPrimitives.WriteUInt32LittleEndian(record[ScriptOffset..], (uint)(0x10203040 + i));
                BinaryPrimitives.WriteUInt32LittleEndian(record[MoveOffset..], 0x87654321);
                BinaryPrimitives.WriteUInt32LittleEndian(record[ReservedOffset..], 0xAABBCCDD);
            }
            return data;
        }
    }
}
