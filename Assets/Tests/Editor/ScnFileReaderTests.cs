// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using DataReader;
    using DataReader.Scn;
    using NUnit.Framework;

    public sealed class ScnFileReaderTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void TwoNpcAndObjectRecordsPreserveVariantFieldsAndRecordAlignment(bool unsafeReader)
        {
            byte[] data = ProtocolTestData.Build(w =>
            {
                w.Write(new byte[] { 83, 67, 78, 0 });
                w.Write((short)1);
                w.Write((short)2);
                w.Write(256u);
                w.Write((short)2);
                w.Write(1408u);
                w.FixedString("city", 32);
                w.FixedString("scene", 32);
                w.FixedString("model", 32);
                w.Write(2);
                w.Write(-1);
                w.Write(3u);
                w.Write(new byte[24]);
                w.At(256);
                for (byte id = 1; id <= 2; id++)
                {
                    long start = w.BaseStream.Position;
                    w.Write(id);
                    w.Write((byte)0);
                    w.FixedString("景天", 32);
                    w.FixedString("texture", 34);
                    w.Write(90f);
                    w.Write(1);
                    w.Write(10f);
                    w.Write(20f);
                    w.Write(1);
                    w.Write(2);
                    w.Write((uint)(100 + id));
                    w.Write(30f);
                    w.FixedString("stand", 16);
                    w.Write(4u);
                    w.Write(5u);
                    w.Write(6u);
                    w.Write((byte)3);
                    w.Write((byte)1);
                    w.Write((ushort)0xABCD);
                    w.Write(1);
                    for (int i = 0; i < 48; i++)
                        w.Write((float)i);
                    w.Write(1u);
                    w.Write(2u);
                    w.Write(300u);
                    w.Write(new byte[116]);
                    Assert.That(w.BaseStream.Position - start, Is.EqualTo(456));
                }
                w.At(1408);
                for (byte id = 7; id <= 8; id++)
                    Object(w, id);
            });
            using IBinaryReader r = ProtocolTestData.Reader(data, unsafeReader);
            var file = new ScnFileReader().Read(r, 936);
            Assert.That(file.SceneInfo.CityName, Is.EqualTo("city"));
            Assert.That(file.SceneInfo.LightMap, Is.EqualTo(-1));
            Assert.That(file.NpcInfos[1].Id, Is.EqualTo(2));
            Assert.That(file.NpcInfos[1].ScriptId, Is.EqualTo(102));
            Assert.That(file.NpcInfos[1].Name, Is.EqualTo("景天"));
            Assert.That(file.NpcInfos[1].GameBoxMoveSpeed, Is.EqualTo(300));
            foreach (var obj in file.ObjectInfos)
            {
                Assert.That(obj.Parameters, Is.EqualTo(new[] { -10, 20, 30, 40, 50, 60 }));
                Assert.That(obj.GetParameterValue(0), Is.EqualTo(-10f));
                Assert.That(obj.RequireItem, Is.EqualTo(0x1234));
                Assert.That(obj.RequireMoney, Is.EqualTo(4321));
                Assert.That(obj.ScriptId, Is.EqualTo(1000 + obj.Id));
                Assert.That(obj.LinkedObjectId, Is.EqualTo(12));
                Assert.That(obj.FailedMessage, Is.EqualTo("不能通过"));
                Assert.That(obj.ScriptMoved, Is.EqualTo(0x11223344));
#if PAL3A
                Assert.That(obj.NotUsed, Is.EqualTo(0xABCDEF01u));
                Assert.That(obj.LinkedObjectGroupId, Is.EqualTo(0x56));
                Assert.That(obj.GameBoxZRotation, Is.EqualTo(45f));
                Assert.That(obj.CanOnlyBeTriggeredOnce, Is.EqualTo(1));
                Assert.That(obj.Reserved.Length, Is.EqualTo(44));
#elif PAL3
                Assert.That(obj.Reserved.Length, Is.EqualTo(52));
#endif
            }
            Assert.That(file.ObjectInfos[1].Id, Is.EqualTo(8));
            Assert.That(r.Position, Is.EqualTo(data.Length));
        }

        [Test]
        public void IntegerOnlyConstructedObjectsKeepTheirParameterValues()
        {
            var info = new ScnObjectInfo { Parameters = new[] { 147, 1, 14, 1, 0, 0 } };
            Assert.That(info.GetParameterValue(0), Is.EqualTo(147f));
            Assert.That(info.GetParameterValue(2), Is.EqualTo(14f));
        }

#if PAL3A
        [TestCase(false), TestCase(true)]
        public void FractionalPlatformEndpointsSurviveBothReadersAndTheNextRecord(bool unsafeReader)
        {
            byte[] data = ProtocolTestData.Build(w =>
            {
                w.Write(new byte[] { 83, 67, 78, 0 });
                w.Write((short)1);
                w.Write((short)0);
                w.Write(256u);
                w.Write((short)2);
                w.Write(256u);
                w.FixedString("m11", 32);
                w.FixedString("4", 32);
                w.FixedString("model", 32);
                w.Write(2);
                w.Write(-1);
                w.Write(0u);
                w.Write(new byte[24]);
                w.At(256);
                Object(w, 7);
                Object(w, 8);
            });
            const int objectSize = 0x25C;
            const int parameterOffset = 0x4C;
            float[] endpoints = { 147.5f, 99.5f };
            for (int i = 0; i < endpoints.Length; i++)
            {
                int start = 256 + i * objectSize;
                data[start + 0x48] = 22;
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(start + parameterOffset),
                    BitConverter.SingleToInt32Bits(endpoints[i]));
            }
            using IBinaryReader reader = ProtocolTestData.Reader(data, unsafeReader);
            ScnFile file = new ScnFileReader().Read(reader, 936);
            for (int i = 0; i < endpoints.Length; i++)
            {
                ScnObjectInfo info = file.ObjectInfos[i];
                Assert.That(info.Id, Is.EqualTo(7 + i));
                Assert.That((int)info.Type, Is.EqualTo(22));
                Assert.That(info.RawParameters[0], Is.EqualTo(endpoints[i]));
                Assert.That(info.GetParameterValue(0), Is.EqualTo(endpoints[i]));
                Assert.That(info.Parameters[0], Is.EqualTo(Convert.ToInt32(endpoints[i])),
                    "The existing integer view stays available to older consumers.");
                Assert.That(info.ScriptMoved, Is.EqualTo(0x11223344));
            }
            Assert.That(reader.Position, Is.EqualTo(data.Length));
        }
#endif

        private static void Object(BinaryWriter w, byte id)
        {
            long start = w.BaseStream.Position;
            w.Write(id);
            w.Write((byte)1);
            w.Write((byte)255);
            w.Write((byte)0);
            w.FixedString("door.cvd", 32);
            w.Write((byte)2);
            w.Write((byte)0);
            w.Write((ushort)0xABCD);
            w.Write(1f);
            w.Write(2f);
            w.Write(3f);
            w.Write(90f);
            for (int i = 0; i < 4; i++)
                w.Write(i);
            w.Write((byte)1);
            w.Write((byte)1);
            w.Write((byte)2);
            w.Write((byte)3);
            foreach (int parameter in new[] { -10, 20, 30, 40, 50, 60 })
            {
#if PAL3
                w.Write(parameter);
#elif PAL3A
                w.Write((float)parameter);
#endif
            }
            w.Write((byte)255);
            w.Write((byte)0xCD);
            w.Write((ushort)0x1234);
            w.Write((ushort)4321);
            w.Write((ushort)40);
            w.Write((ushort)50);
            w.Write((byte)1);
            w.FixedString("不能通过", 16);
            w.Write((byte)0xCD);
#if PAL3A
            w.Write(0xABCDEF01u); // Native DWORD80, after the common requirements.
            w.Write((byte)0x56);
            w.Write(new byte[] { 0x34, 0xCD, 0xAB }); // Native BYTE84 + hostile padding.
#endif
            w.Write((uint)(1000 + id));
            w.Write(2);
            for (int i = 0; i < 48; i++)
                w.Write((float)i);
            w.Write((ushort)12);
            w.FixedString("next", 32);
            w.Write((byte)13);
            w.Write((byte)0xCD);
            for (int i = 0; i < 6; i++)
                w.Write((float)i);
            w.Write(30f);
#if PAL3A
            w.Write(45f);
#endif
            w.FixedString("snd001", 8);
            w.Write(3u);
            w.Write(4u);
            w.Write(0x11223344u);
#if PAL3A
            w.Write((byte)1);
            w.Write(new byte[] { 0xFE, 0xDC, 0xBA });
            w.Write(new byte[176]);
            Assert.That(w.BaseStream.Position - start, Is.EqualTo(604));
#elif PAL3
            w.Write(new byte[208]);
            Assert.That(w.BaseStream.Position - start, Is.EqualTo(620));
#endif
        }
    }
}
