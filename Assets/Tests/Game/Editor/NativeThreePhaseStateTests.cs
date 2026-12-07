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
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using State;

    public sealed class NativeThreePhaseStateTests
    {
#if PAL3
        [Test]
        public void NativeThreePhaseFieldsDoNotEnterPal3Snapshots()
        {
            Assert.That(typeof(GameSaveSnapshot).GetField("NativeThreePhaseCycle"), Is.Null);
            Assert.That(typeof(SceneObjectStateOverride).GetProperty("NativeThreePhaseRecord"), Is.Null);
        }
#elif PAL3A
        private delegate SceneObjectStateOverride ObjectReader(ReadOnlySpan<byte> data,
            ScnObjectInfo info, ScnSceneInfo scene, GameResourceProvider resources, int activeCycle);

        private delegate void MiscReader(ReadOnlySpan<byte> data, GameSaveSnapshot snapshot);

        private static ScnSceneInfo Scene(int type = 2) => new()
        {
            CityName = "m13",
            SceneName = "1",
            SceneType = (SceneType)type,
        };

        private static ScnObjectInfo Info(int type = 54) => new()
        {
            Id = 8,
            Name = "_e1.pol",
            Type = (SceneObjectType)type,
            InitActive = 1,
            Times = 255,
            LayerIndex = 0,
            Parameters = new[] { 0, 0, 0, 0, 0, 1 },
            RawParameters = new[] { 0f, 0f, 0f, 0f, 0f, 1f },
        };

        private static NativeThreePhaseObjectRecord Payload() => new()
        {
            InteractionCount = int.MinValue,
            InteractionState = -17,
            AnimationCompleted = 0xA1,
            NonBlocking = 0x81,
            SubPosition = new GameBoxVector3(1.25f, 2.5f, 3.75f),
            SubVelocity = new GameBoxVector3(-4.25f, -5.5f, -6.75f),
            SubBoxState = 0xFE,
            SubTime = -2.25f,
        };

        private static ObjectReader Reader() => (ObjectReader)typeof(OriginalSaveImporter)
            .GetMethod("ReadObject", BindingFlags.NonPublic | BindingFlags.Static)
            .CreateDelegate(typeof(ObjectReader));

        private static byte[] OriginalRecord(int type)
        {
            byte[] data = new byte[0x28C];
            data[0] = 8;
            data[1] = 1;
            data[2] = 255;
            data[3] = 1;
            data[0x25] = 0x81;
            data[0x48] = (byte)type;
            WriteFloat(data, 0x28, 10.25f);
            WriteFloat(data, 0x2C, -20.5f);
            WriteFloat(data, 0x30, 30.75f);
            WriteFloat(data, 0x34, 40.25f);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x38), -3);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x3C), -2);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x40), 6);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x44), 7);
            WriteFloat(data, 0x4C, 1.125f);
            WriteFloat(data, 0x50, -2.25f);
            WriteFloat(data, 0x54, 3.5f);
            WriteFloat(data, 0x18C, 4.5f);
            WriteFloat(data, 0x190, -12.25f);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x1A4), 0xA0F00003u);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x25C), int.MinValue);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x260), -17);
            data[0x264] = 0xA1;
            data[0x265] = 0xFF;
            data[0x266] = 0xCC;
            data[0x267] = 0x55;
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x268), 0x12345678u);
            WriteFloat(data, 0x26C, 1.25f);
            WriteFloat(data, 0x270, 2.5f);
            WriteFloat(data, 0x274, 3.75f);
            WriteFloat(data, 0x278, -4.25f);
            WriteFloat(data, 0x27C, -5.5f);
            WriteFloat(data, 0x280, -6.75f);
            data[0x284] = 0xD1;
            data[0x285] = 0xFE;
            data[0x286] = 0xFF;
            data[0x287] = 0xEE;
            WriteFloat(data, 0x288, -2.25f);
            return data;
        }

        private static void WriteFloat(byte[] data, int offset, float value) =>
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), BitConverter.SingleToInt32Bits(value));

        [Test]
        public void NativeSlotHistorySurvivesMinusOneLoadAndOrdinaryReset()
        {
            using var states = new SceneStateManager();
            var process = states.NativeThreePhase;
            Assert.That(process.Cycle, Is.EqualTo(-1));
            Assert.That(process.ReadPhase(Scene(), 22), Is.Zero);
            process.WritePhase(Scene(), 22, 3);
            process.PublishCycle(2);
            process.RestoreCycle(null);
            Assert.That(process.CaptureCycle(), Is.Null, "Old-v2 metadata absence is not an explicit native -1.");
            Assert.That(process.Cycle, Is.EqualTo(2));
            states.Execute(new Command.Extensions.ResetGameStateCommand());
            Assert.That(process.IsLegacySession, Is.False);
            Assert.That(process.CaptureCycle(), Is.EqualTo(2));
            process.RestoreCycle(-1);
            Assert.That(process.Cycle, Is.EqualTo(-1));
            Assert.That(process.ReadPhase(Scene(), 22), Is.EqualTo(3),
                "A native pre-mechanism save does not contain or reset SceneObj+100.");
        }

        [Test]
        public void TownAndMazeShareTheNativeBankWhileInteriorDoesNot()
        {
            var process = new NativeThreePhaseProcessState();
            process.WritePhase(Scene(2), 23, 1);
            Assert.That(process.ReadPhase(Scene(0), 23), Is.EqualTo(1));
            Assert.That(process.ReadPhase(Scene(1), 23), Is.Zero);
            process.WritePhase(Scene(1), 23, 2);
            Assert.That(process.ReadPhase(Scene(0), 23), Is.EqualTo(1));
            Assert.That(process.ReadPhase(Scene(1), 23), Is.EqualTo(2));
        }

        [Test]
        public void FailedAttemptMementoIsDeepAndIncludesSharedNativeScratch()
        {
            var process = new NativeThreePhaseProcessState();
            process.PublishCycle(1);
            process.WritePhase(Scene(), 22, 3);
            process.RotationPositiveDone = true;
            process.RotationZeroDone = true;
            process.RotationNegativeDone = true;
            process.BridgeMovementDone = true;
            process.BridgeDistance = 74.6f;
            process.PostArchiveDistance = 63.25f;
            process.RestoreCycle(null);
            var previous = process.CaptureMemento();
            process.RestoreCycle(0);
            process.WritePhase(Scene(), 22, 1);
            process.BridgeDistance = 2f;
            process.PostArchiveDistance = null;
            process.RotationPositiveDone = false;
            process.RestoreMemento(previous);
            Assert.That(process.Cycle, Is.EqualTo(1));
            Assert.That(process.IsLegacySession, Is.True);
            Assert.That(process.ReadPhase(Scene(), 22), Is.EqualTo(3));
            Assert.That(process.BridgeDistance, Is.EqualTo(74.6f));
            Assert.That(process.PostArchiveDistance, Is.EqualTo(63.25f));
            Assert.That(process.RotationPositiveDone && process.RotationZeroDone &&
                process.RotationNegativeDone && process.BridgeMovementDone, Is.True);
            process.WritePhase(Scene(), 22, 0);
            process.RestoreMemento(previous);
            Assert.That(process.ReadPhase(Scene(), 22), Is.EqualTo(3), "Restoration cannot mutate the captured array.");
            Assert.Throws<InvalidOperationException>(() => process.PublishCycle(0));
        }

        [TestCase(54)]
        [TestCase(55)]
        public void OriginalPolRecordsPreserveExtraBytesAndLogicalSubObjectWithoutInventingPhase(int type)
        {
            SceneObjectStateOverride state = Reader()(OriginalRecord(type), Info(type), Scene(), null, 3);
            Assert.That(state.NativeThreePhaseRecord, Is.EqualTo(Payload()));
            Assert.That(state.ScriptMovementSpecialState, Is.EqualTo(0xD1));
            Assert.That(state.ScriptMoved, Is.EqualTo(0xA0F00003u));
            Assert.That(state.ScriptMovementRecordEligible, Is.True);
            Assert.That(state.ThreePhaseSwitchPreviousState, Is.Null);
            Assert.That(state.ThreePhaseSwitchCurrentState, Is.Null);
            Assert.That(state.GameBoxZRotation, Is.EqualTo(-12.25f));
            Assert.That(state.GameBoxPosition, Is.EqualTo(new GameBoxVector3(10.25f, -20.5f, 30.75f)));
            if (type == 54)
            {
                Assert.That(state.ThreePhaseBridgeMotionOrigin, Is.EqualTo(new GameBoxVector3(1.125f, -2.25f, 3.5f)));
                Assert.That(state.NativeThreePhaseStoredRect.Value.Left, Is.EqualTo(-3));
                Assert.That(state.NativeThreePhaseStoredRect.Value.Bottom, Is.EqualTo(7));
            }
            else
            {
                Assert.That(state.NativeThreePhaseStoredRect, Is.Null);
                Assert.That(state.ThreePhaseBridgeMotionOrigin, Is.Null);
            }
        }

        [Test]
        public void ApplyingSavedBridgeOriginsDoesNotMutateCachedScnParameterArrays()
        {
            ScnObjectInfo authored = Info();
            int[] integers = authored.Parameters;
            float[] raw = authored.RawParameters;
            SceneObjectStateOverride state = Reader()(OriginalRecord(54), authored, Scene(), null, -1);
            ScnObjectInfo restored = state.ApplyOverrides(authored);
            Assert.That(restored.RawParameters, Is.Not.SameAs(raw));
            Assert.That(restored.Parameters, Is.Not.SameAs(integers));
            Assert.That(raw[0], Is.Zero);
            Assert.That(integers[0], Is.Zero);
            Assert.That(restored.GetParameterValue(0), Is.EqualTo(1.125f));
            Assert.That(restored.GetParameterValue(1), Is.EqualTo(-2.25f));
            Assert.That(restored.GetParameterValue(2), Is.EqualTo(3.5f));
            Assert.That(restored.IsNonBlocking, Is.EqualTo(0x81));
            Assert.That(restored.TileMapTriggerRect.Left, Is.EqualTo(-3));
        }

        [TestCase(0x288)]
        [TestCase(0x190)]
        [TestCase(0x4C)]
        public void InvalidNativeFloatPayloadIsRejectedBeforePublication(int offset)
        {
            byte[] data = OriginalRecord(54);
            WriteFloat(data, offset, float.NaN);
            Assert.Throws<InvalidDataException>(() => Reader()(data, Info(), Scene(), null, -1));
            using var states = new SceneStateManager();
            Assert.Throws<ArgumentException>(() => states.SetNativeThreePhaseState(Scene(), 8,
                Payload() with
                {
                    SubTime = float.NaN
                }, 0, Info()));
            Assert.That(states.GetSceneObjectStateOverrides(), Is.Empty);
        }

        [TestCase("InteractionState")]
        [TestCase("NonBlocking")]
        [TestCase("SubTime")]
        public void PartialNewMetadataIsNotAcceptedAsAZeroDefaultRecord(string missing)
        {
            var json = JObject.FromObject(Payload());
            json.Remove(missing);
            Assert.Throws<JsonSerializationException>(() =>
                JsonConvert.DeserializeObject<NativeThreePhaseObjectRecord>(json.ToString()));
        }

        [Test]
        public void CheckpointCopiesCannotMutateTheLiveNestedRecord()
        {
            var live = Reader()(OriginalRecord(54), Info(), Scene(), null, -1);
            SceneObjectStateOverride captured = live.Copy();
            captured.NativeThreePhaseRecord.SubTime = 99f;
            captured.NativeThreePhaseRecord.InteractionState = 0;
            Assert.That(live.NativeThreePhaseRecord.SubTime, Is.EqualTo(-2.25f));
            Assert.That(live.NativeThreePhaseRecord.InteractionState, Is.EqualTo(-17));
        }

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(3)]
        public void FullMiscImportsGlobalCycleEvenWhenTheSavedRoomIsNotM13(int cycle)
        {
            var read = (MiscReader)typeof(OriginalSaveImporter)
                .GetMethod("ReadMisc", BindingFlags.Static | BindingFlags.NonPublic)
                .CreateDelegate(typeof(MiscReader));
            byte[] misc = new byte[0x3FE];
            BinaryPrimitives.WriteInt32LittleEndian(misc.AsSpan(0x36C), cycle);
            var snapshot = new GameSaveSnapshot { City = "q04", Scene = "wn", Battle = new SavedBattleProgress() };
            read(misc, snapshot);
            Assert.That(snapshot.NativeThreePhaseCycle, Is.EqualTo(cycle));
        }
#endif
    }
}
