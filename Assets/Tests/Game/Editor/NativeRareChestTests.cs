// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using State;
#if PAL3A
    using UI;
#endif

    public sealed class NativeRareChestTests
    {
#if PAL3
        [Test]
        public void Pal3SaveDoesNotAcquirePal3aChestRawPayload()
        {
            Assert.That(typeof(SceneObjectStateOverride).GetProperty("NativeChestRecord"), Is.Null);
        }
#elif PAL3A
        [TestCase(0, 2)]
        [TestCase(0, 3)]
        [TestCase(0, 4)]
        [TestCase(1, 1)]
        [TestCase(1, 2)]
        [TestCase(1, 3)]
        [TestCase(2, 0)]
        [TestCase(2, 1)]
        [TestCase(2, 2)]
        [TestCase(3, 0)]
        [TestCase(3, 1)]
        [TestCase(3, 4)]
        [TestCase(4, 0)]
        [TestCase(4, 3)]
        [TestCase(4, 4)]
        public void OriginalMiddleOpeningCellsAcceptRemainder551AndDoNotDrawDestruction(int element, int actor)
        {
            int calls = 0;
            int[] draws = { 38, 7719 };
            var result = NativeRareChestRules.Decide(element, actor, () => draws[calls++]);
            Assert.That(result.Result, Is.EqualTo(NativeRareChestRules.Outcome.Open));
            Assert.That(result.Variant, Is.EqualTo(1));
            Assert.That(calls, Is.EqualTo(2));
        }

        [TestCase(0, 1)]
        [TestCase(1, 0)]
        [TestCase(2, 4)]
        [TestCase(3, 3)]
        [TestCase(4, 2)]
        public void OriginalPerfectOpeningConsumesOnlyTheMandatoryVoiceDraw(int element, int actor)
        {
            int calls = 0;
            var result = NativeRareChestRules.Decide(element, actor, () =>
            {
                calls++;
                return 27;
            });
            Assert.That(result.Result, Is.EqualTo(NativeRareChestRules.Outcome.Open));
            Assert.That(result.Variant, Is.EqualTo(2));
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void OriginalIncompatibleCellSkipsOpeningDrawButStillDrawsDestruction()
        {
            int calls = 0;
            int[] draws = { 28, 511 };
            var broken = NativeRareChestRules.Decide(0, 0, () => draws[calls++]);
            Assert.That(broken.Result, Is.EqualTo(NativeRareChestRules.Outcome.Destroy));
            Assert.That(calls, Is.EqualTo(2));
            calls = 0;
            draws[1] = 512;
            var fail = NativeRareChestRules.Decide(0, 0, () => draws[calls++]);
            Assert.That(fail.Result, Is.EqualTo(NativeRareChestRules.Outcome.Fail));
            Assert.That(calls, Is.EqualTo(2));
        }

        [Test]
        public void RealCustomStreamZeroVectorStopsAtSecondStateInsteadOfWrongFiftyThirdDraw()
        {
            uint state = NativeBattleRandom.State, calls = NativeBattleRandom.CallCount;
            uint crt = NativeType17Random.State;
            try
            {
                NativeBattleRandom.Restore(0, 17);
                var result = NativeRareChestRules.Decide(1, 1, NativeBattleRandom.Next);
                Assert.That(result.Result, Is.EqualTo(NativeRareChestRules.Outcome.Open));
                Assert.That(NativeBattleRandom.State, Is.EqualTo(505908858u));
                Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(19u));
                Assert.That(NativeType17Random.State, Is.EqualTo(crt));
            }
            finally { NativeBattleRandom.Restore(state, calls); }
        }

        private static ScnObjectInfo Info() => new()
        {
            Id = 63,
            Name = "wz02_1.cvd",
            Type = (SceneObjectType)26,
            InitActive = 1,
            Times = 255,
            Parameters = new int[6],
            RawParameters = new float[6],
            Reserved = new uint[44],
            Path = new ScnPath { NumberOfWaypoints = 1, GameBoxWaypoints = new GameBoxVector3[16] },
        };

        [Test]
        public void RawByteDwordAndFullInfoChildRoundtripHasNoQueueOrClockAndDoesNotAlias()
        {
            ScnObjectInfo info = Info();
            info.ScriptMoved = uint.MaxValue;
            info.Parameters[0] = 17;
            info.RawParameters[0] = 17.25f;
            info.Reserved[43] = 0xfedcba98;
            info.Path.GameBoxWaypoints[0] = new GameBoxVector3(1, 2, 3);
            var child = new NativeChestObjectRecord
            {
                Info = info,
                InteractionCount = int.MinValue,
                InteractionState = int.MaxValue,
                AnimationCompleted = 0x80,
                SubState = 255,
                SubBoxState = 254,
                SubTime = 111.25f,
            };
            var copy = child.Copy();
            child.Info.Parameters[0] = 0;
            child.Info.RawParameters[0] = 0;
            child.Info.Reserved[43] = 0;
            child.Info.Path.GameBoxWaypoints[0] = default;
            Assert.That(copy.Info.Parameters[0], Is.EqualTo(17));
            Assert.That(copy.Info.RawParameters[0], Is.EqualTo(17.25f));
            Assert.That(copy.Info.Reserved[43], Is.EqualTo(0xfedcba98));
            Assert.That(copy.Info.Path.GameBoxWaypoints[0], Is.EqualTo(new GameBoxVector3(1, 2, 3)));
            var restored = JsonConvert.DeserializeObject<NativeChestObjectRecord>(JsonConvert.SerializeObject(copy));
            Assert.That(restored.IsValid(), Is.True);
            Assert.That(restored.SubState, Is.EqualTo(255));
            Assert.That(restored.SubBoxState, Is.EqualTo(254));
            Assert.That(restored.AnimationCompleted, Is.EqualTo(128));
            Assert.That(restored.InteractionCount, Is.EqualTo(int.MinValue));
            Assert.That(restored.InteractionState, Is.EqualTo(int.MaxValue));
            Assert.That(restored.Info.ScriptMoved, Is.EqualTo(uint.MaxValue));
            Assert.That(typeof(NativeChestObjectRecord).GetProperty("Clock"), Is.Null);
            Assert.That(typeof(NativeChestObjectRecord).GetProperty("Queue"), Is.Null);
        }

        [Test]
        public void CoreInfoDecoderRetainsOtherSavedTypesAndRawFractionsWithoutChestQualification()
        {
            byte[] raw = new byte[0x28c];
            raw[0] = 7;
            raw[1] = 1;
            raw[2] = 255;
            raw[3] = 9;
            raw[4] = (byte)'x';
            raw[0x48] = 57;
            raw[0x4a] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(0x4c), BitConverter.SingleToInt32Bits(99.5f));
            raw[0x64] = 0x12;
            raw[0x65] = 0xDD;
            BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(0x66), 0x3456);
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(0x80), 0xabcdef01);
            raw[0x84] = 0x78;
            raw[0x85] = 0xEE;
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(0x1a4), 0x87654321);
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(0x258), 0xfedcba98);
            ScnObjectInfo read = NativeObjectInfo.Read(raw, 936);
            Assert.That((int)read.Type, Is.EqualTo(57));
            Assert.That(read.SwitchState, Is.EqualTo(9));
            Assert.That(read.RawParameters[0], Is.EqualTo(99.5f));
            Assert.That(read.RequireSpecialAction, Is.EqualTo(0x12));
            Assert.That(read.RequireItem, Is.EqualTo(0x3456));
            Assert.That(read.NotUsed, Is.EqualTo(0xabcdef01));
            Assert.That(read.LinkedObjectGroupId, Is.EqualTo(0x78));
            Assert.That(read.ScriptMoved, Is.EqualTo(0x87654321));
            Assert.That(read.Reserved[43], Is.EqualTo(0xfedcba98));
            Assert.Throws<System.IO.InvalidDataException>(() => NativeObjectInfo.Read(new byte[603], 936));
        }

        [Test]
        public void FreshNativeAndExplicitLegacyOverrideRemainDifferentModes()
        {
            var info = Info();
            info.InitActive = 255;
            var fresh = new RareChestObject(info, new ScnSceneInfo());
            Assert.That(fresh.UsesNativeChest, Is.True);
            Assert.That(fresh.NativeChestRecord.SubState, Is.Zero);
            Assert.That(fresh.NativeChestRecord.Info.InitActive, Is.EqualTo(255), "Raw Info.active is independent of current display allocation.");
            fresh.ConfigureNativeChest(new SceneObjectStateOverride { IsActivated = false });
            Assert.That(fresh.UsesNativeChest, Is.False);
            Assert.That(fresh.TryCaptureNativeChestSubState(out _), Is.False, "Display state cannot manufacture a raw Sub byte.");
            fresh.ConfigureNativeChest(new SceneObjectStateOverride { ChestState = 1 });
            Assert.That(fresh.UsesNativeChest, Is.False);
            Assert.That(fresh.TryCaptureNativeChestSubState(out byte completed), Is.True);
            Assert.That(completed, Is.EqualTo(1));
            fresh.ConfigureNativeChest(new SceneObjectStateOverride { ChestState = 3 });
            Assert.That(fresh.TryCaptureNativeChestSubState(out _), Is.False, "A legacy intermediate alias is not a complete native phase proof.");
            fresh.RememberLegacyChestCompletion(1);
            Assert.That(fresh.TryCaptureNativeChestSubState(out completed), Is.True);
            Assert.That(completed, Is.EqualTo(1));
            info.Type = (SceneObjectType)41;
            var ordinary = new ChestObject(info, new ScnSceneInfo());
            ordinary.ConfigureNativeChest(new SceneObjectStateOverride { ChestState = 2 });
            Assert.That(ordinary.UsesNativeChest, Is.False);
            Assert.That(ordinary.TryCaptureNativeChestSubState(out completed), Is.True);
            Assert.That(completed, Is.EqualTo(2));
        }

        [Test]
        public void ModeTwoSpeechRenderConsumesAccumulatedAgeAndDoesNotUseNoteTimer()
        {
            var status = new NativeChestSpeechState();
            status.Update(1);
            status.Render();
            status.Render();
            Assert.That(status.Hold, Is.EqualTo(6.6f).Within(.00001f));
            status.Update(6);
            status.Render();
            Assert.That(status.Fading, Is.True);
            Assert.That(status.Alpha, Is.EqualTo(255));
            status.Render();
            Assert.That(status.Active, Is.False);
            Assert.That(status.Alpha, Is.Zero);
        }
#endif
    }
}
