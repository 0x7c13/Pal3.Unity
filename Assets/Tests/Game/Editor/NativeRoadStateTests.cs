// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using System.Runtime.Serialization;
    using Command.Extensions;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using State;

    public sealed class NativeRoadStateTests
    {
#if PAL3
        [Test]
        public void Pal3DoesNotExposeThePal3aNativeRoadPayload()
        {
            var json = JObject.FromObject(new SceneObjectStateOverride());
            Assert.That(json.Property("RoadInteractionState"), Is.Null);
            Assert.That(json.Property("RoadNonBlocking"), Is.Null);
            Assert.That(typeof(SceneStateManager).GetMethod("SetNativeRoadState",
                BindingFlags.NonPublic | BindingFlags.Instance), Is.Null);
        }
#elif PAL3A
        private delegate SceneObjectStateOverride ReadOriginalObject(ReadOnlySpan<byte> data,
            ScnObjectInfo info, ScnSceneInfo scene, GameResourceProvider resources, int activeCycle);

        private static ScnObjectInfo Road(string name = "_a.cvd") => new()
        {
            Id = 4,
            Type = SceneObjectType.RoadElevatorOrBlocker,
            Name = name,
            InitActive = 1,
            Times = 255,
            IsNonBlocking = 1,
            Parameters = new[] { 20, 0, 50, 0, 1, 1 },
            GameBoxPosition = new GameBoxVector3(1, 2, 3),
        };

        private static byte[] Record(ScnObjectInfo info)
        {
            var bytes = new byte[0x28C];
            bytes[0] = info.Id;
            bytes[1] = info.InitActive;
            bytes[2] = info.Times;
            bytes[3] = info.SwitchState;
            bytes[0x25] = info.IsNonBlocking;
            bytes[0x48] = (byte)info.Type;
            bytes[0x4A] = byte.MaxValue;
            WriteFloat(bytes, 0x28, info.GameBoxPosition.X);
            WriteFloat(bytes, 0x2C, info.GameBoxPosition.Y);
            WriteFloat(bytes, 0x30, info.GameBoxPosition.Z);
            WriteFloat(bytes, 0x34, info.GameBoxYRotation);
            return bytes;
        }

        private static void WriteFloat(byte[] bytes, int offset, float value) =>
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), BitConverter.SingleToInt32Bits(value));

        private static SceneObjectStateOverride Read(byte[] bytes, ScnObjectInfo info)
        {
            var read = (ReadOriginalObject)typeof(OriginalSaveImporter)
                .GetMethod("ReadObject", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(ReadOriginalObject));
            return read(bytes, info, new ScnSceneInfo { CityName = "m18", SceneName = "1" }, null, -1);
        }

        private static SceneObjectStateOverride NativeState(int count = 0) => new()
        {
            RoadMechanismInteractionCount = count,
            RoadInteractionState = 0,
            ScriptMovementSpecialState = 0,
            InteractionAnimationCompleted = false,
            RoadNonBlocking = false,
            ScriptMovementRecordEligible = true,
        };

        private static bool Accepts(ScnObjectInfo info, SceneObjectStateOverride saved)
        {
            var manager = (SaveManager)FormatterServices.GetUninitializedObject(typeof(SaveManager));
            MethodInfo validate = typeof(SaveManager).GetMethod("ValidateObjectState", BindingFlags.NonPublic | BindingFlags.Instance);
            var scene = new ScnFile(new ScnSceneInfo { CityName = "m18", SceneName = "1" },
                Array.Empty<ScnNpcInfo>(), Array.Empty<ScnObjectInfo>());
            return (bool)validate.Invoke(manager, new object[] { scene, info, saved });
        }

        [TestCase(0, 0, 0, 0, 0u)]
        [TestCase(17, 1, 1, 2, 1u)]
        [TestCase(int.MinValue, -7, 0x80, 0xFF, 0u)]
        [TestCase(-1, int.MaxValue, 0, 0xFE, uint.MaxValue)]
        public void OriginalRoadReadsIndependentDwordsAndSingleCompletionByte(
            int count, int busy, int completed, int subState, uint movementFlag)
        {
            ScnObjectInfo info = Road();
            byte[] bytes = Record(info);
            bytes[3] = 7;
            bytes[0x25] = 0;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x25C), count);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x260), busy);
            bytes[0x264] = (byte)completed;
            bytes[0x265] = bytes[0x266] = bytes[0x267] = 0xDD;
            bytes[0x284] = (byte)subState;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x1A4), movementFlag);
            WriteFloat(bytes, 0x2C, 123.25f);
            SceneObjectStateOverride saved = Read(bytes, info);
            Assert.That(saved.HasNativeRoadState, Is.True);
            Assert.That(saved.HasCompleteNativeRoadState, Is.True);
            Assert.That(saved.RoadMechanismInteractionCount, Is.EqualTo(count));
            Assert.That(saved.RoadInteractionState, Is.EqualTo(busy));
            Assert.That(saved.InteractionAnimationCompleted, Is.EqualTo(completed != 0));
            Assert.That(saved.ScriptMovementSpecialState, Is.EqualTo(subState));
            Assert.That(saved.RoadNonBlocking, Is.False);
            Assert.That(saved.ScriptMoved, Is.EqualTo(movementFlag));
            Assert.That(saved.ScriptMovementRecordEligible, Is.True);
            Assert.That(saved.SwitchState, Is.EqualTo(7));
            Assert.That(saved.GameBoxPosition, Is.EqualTo(new GameBoxVector3(1, 123.25f, 3)));
            Assert.That(Accepts(info, saved), Is.True);
        }

        [Test]
        public void AZeroPolRecordIsKnownNativeRatherThanMissingOrSwitchOnly()
        {
            ScnObjectInfo info = Road("_a.pol");
            byte[] bytes = Record(info);
            SceneObjectStateOverride saved = Read(bytes, info);
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved.HasCompleteNativeRoadState, Is.True);
            Assert.That(saved.RoadInteractionState, Is.Zero);
            Assert.That(saved.InteractionAnimationCompleted, Is.False);
            Assert.That(saved.RoadNonBlocking, Is.True);
            Assert.That(saved.SwitchState, Is.Null);
            Assert.That(Accepts(info, saved), Is.True);
            info.Type = SceneObjectType.General;
            bytes[0x48] = (byte)info.Type;
            SceneObjectStateOverride ordinary = Read(bytes, info);
            Assert.That(ordinary.HasNativeRoadState, Is.False);
            Assert.That(ordinary.RoadMechanismInteractionCount, Is.Null);
            Assert.That(ordinary.RoadInteractionState, Is.Null);
            Assert.That(ordinary.RoadNonBlocking, Is.Null);
            Assert.That(ordinary.InteractionAnimationCompleted, Is.Null);
        }

        [Test]
        public void UnsupportedCompletedPolIsRejectedRatherThanSilentlyDroppingItsRecord()
        {
            ScnObjectInfo info = Road("_a.pol");
            byte[] bytes = Record(info);
            bytes[0x264] = 0x80;
            Assert.Throws<InvalidDataException>(() => Read(bytes, info));
            SceneObjectStateOverride saved = NativeState();
            saved.InteractionAnimationCompleted = true;
            Assert.That(Accepts(info, saved), Is.False);
            Assert.That(Accepts(Road("_a.cvd"), saved), Is.True);
        }

        [TestCase(int.MinValue)]
        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(int.MaxValue)]
        public void NativeCountsKeepTheirBitsWhileLegacyCountsRetainTheirValidation(int count)
        {
            SceneObjectStateOverride native = NativeState(count);
            native.ScriptMovementSpecialState = byte.MaxValue;
            Assert.That(Accepts(Road(), native), Is.True);
            var legacy = new SceneObjectStateOverride { RoadMechanismInteractionCount = count };
            Assert.That(legacy.HasNativeRoadState, Is.False);
            Assert.That(Accepts(Road(), legacy), Is.EqualTo(count >= 0));
        }

        [TestCase("RoadMechanismInteractionCount")]
        [TestCase("RoadInteractionState")]
        [TestCase("RoadNonBlocking")]
        [TestCase("InteractionAnimationCompleted")]
        [TestCase("ScriptMovementSpecialState")]
        public void IncompleteNativeBundlesCannotChooseDifferentRuntimeAndMapRestorePaths(string missing)
        {
            JObject json = JObject.FromObject(NativeState());
            json.Remove(missing);
            var saved = json.ToObject<SceneObjectStateOverride>();
            Assert.That(saved.HasNativeRoadState, Is.True);
            Assert.That(saved.HasCompleteNativeRoadState, Is.False);
            Assert.That(Accepts(Road(), saved), Is.False);
        }

        [Test]
        public void NativeRoadValidationDoesNotWidenOtherTypesOrIgnoreIneligibleBundles()
        {
            SceneObjectStateOverride saved = NativeState();
            ScnObjectInfo other = Road();
            other.Type = SceneObjectType.Door;
            Assert.That(Accepts(other, saved), Is.False);
            other.Type = SceneObjectType.ToggleSwitch;
            Assert.That(Accepts(other, saved), Is.False);
            other.Type = SceneObjectType.LiftingPlatform;
            Assert.That(Accepts(other, saved), Is.False);
            Assert.That(Accepts(other, new SceneObjectStateOverride { ScriptMovementSpecialState = 3 }), Is.True);
            Assert.That(Accepts(other, new SceneObjectStateOverride { ScriptMovementSpecialState = 4 }), Is.False);
            saved.ScriptMovementRecordEligible = false;
            Assert.That(Accepts(Road(), saved), Is.False);
            Assert.That(Accepts(Road(), new SceneObjectStateOverride { InteractionAnimationCompleted = false }), Is.False);
        }

        [TestCase(0u)]
        [TestCase(1u)]
        public void OldCountOnlyAndGenericMovementRecordsDoNotOptIntoTypedRoadRestore(uint flag)
        {
            var legacy = new SceneObjectStateOverride
            {
                RoadMechanismInteractionCount = 3,
                SwitchState = 1,
                ScriptMoved = flag,
                GameBoxPosition = new GameBoxVector3(10, 20, 30),
            };
            Assert.That(legacy.HasNativeRoadState, Is.False);
            Assert.That(Accepts(Road(), legacy), Is.True);
            Assert.That(NativeScriptObjectRestore.Create(Road(), legacy), Is.Null);
        }

        [Test]
        public void SamplingRoadStatePreservesItsOwnSwitchAndMovementFlagAtTheCurrentInfoPosition()
        {
            using var states = new SceneStateManager();
            var scene = new ScnSceneInfo { CityName = "M18", SceneName = "1" };
            states.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m18", "1", 4, 7));
            states.SetScriptObjectMovement(scene, 4, 17u, recordEligible: false);
            states.SetNativeRoadState(scene, 4, int.MinValue, 1, 0xFE, false, true, new GameBoxVector3(4, 5.25f, 6));
            Assert.That(states.TryGetSceneObjectStateOverride("m18", "1", 4, out var saved), Is.True);
            Assert.That(saved.HasCompleteNativeRoadState, Is.True);
            Assert.That(saved.SwitchState, Is.EqualTo(7));
            Assert.That(saved.ScriptMoved, Is.EqualTo(17u));
            Assert.That(saved.RoadMechanismInteractionCount, Is.EqualTo(int.MinValue));
            Assert.That(saved.ScriptMovementSpecialState, Is.EqualTo(0xFE));
            Assert.That(saved.ScriptMovementRecordEligible, Is.True);
            SceneObjectStateOverride captured = saved.Copy();
            states.SetNativeRoadState(scene, 4, -1, 0, 2, true, false, new GameBoxVector3(7, 8, 9));
            Assert.That(captured.GameBoxPosition, Is.EqualTo(new GameBoxVector3(4, 5.25f, 6)));
            Assert.That(captured.InteractionAnimationCompleted, Is.False);
            Assert.That(saved.GameBoxPosition, Is.EqualTo(new GameBoxVector3(7, 8, 9)));
        }

        [Test]
        public void RejectingANonfiniteSampleDoesNotPartiallyPublishTheNextRoadState()
        {
            using var states = new SceneStateManager();
            var scene = new ScnSceneInfo { CityName = "m18", SceneName = "1" };
            states.SetNativeRoadState(scene, 4, 1, 0, 0, false, false, new GameBoxVector3(1, 2, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() => states.SetNativeRoadState(scene, 4, 2, 1, 0,
                true, true, new GameBoxVector3(1, float.NaN, 3)));
            Assert.That(states.TryGetSceneObjectStateOverride("m18", "1", 4, out var saved), Is.True);
            Assert.That(saved.RoadMechanismInteractionCount, Is.EqualTo(1));
            Assert.That(saved.RoadInteractionState, Is.Zero);
            Assert.That(saved.InteractionAnimationCompleted, Is.False);
            Assert.That(saved.GameBoxPosition, Is.EqualTo(new GameBoxVector3(1, 2, 3)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ActualVersionedSlotsKeepNativeZeroesLegacyNullsAndFailedWriteAtomicity(bool keepEntry)
        {
            string root = Path.Combine(Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS") ?? Path.GetTempPath(),
                "native-road-state-" + Guid.NewGuid().ToString("N"));
            try
            {
                var snapshot = new GameSaveSnapshot
                {
                    City = "m18",
                    Scene = "1",
                    KeepSceneEntryObjectChanges = keepEntry,
                    World = new List<SavedSceneObject>
                    {
                        new() { City = "m18", Scene = "1", Id = 4, State = NativeState(int.MinValue) },
                    },
                };
                bool Valid(GameSaveSnapshot save) => save.Version == GameSaveSnapshot.CurrentVersion &&
                    save.Game == GameSaveSnapshot.CurrentGame && Accepts(Road(), save.World[0].State);
                var store = new SaveSlotStore(root);
                Assert.That(store.Write(1, snapshot, Valid), Is.True);
                GameSaveSnapshot loaded = store.Read(1, Valid).Snapshot;
                SceneObjectStateOverride saved = loaded.World[0].State;
                Assert.That(loaded.KeepSceneEntryObjectChanges, Is.EqualTo(keepEntry));
                Assert.That(saved.HasCompleteNativeRoadState, Is.True);
                Assert.That(saved.RoadMechanismInteractionCount, Is.EqualTo(int.MinValue));
                Assert.That(saved.RoadInteractionState, Is.Zero);
                Assert.That(saved.RoadNonBlocking, Is.False);
                Assert.That(saved.InteractionAnimationCompleted, Is.False);
                Assert.That(saved.ScriptMovementSpecialState, Is.Zero);
                snapshot.World[0].State.RoadInteractionState = null;
                Assert.Throws<InvalidDataException>(() => store.Write(1, snapshot, Valid));
                Assert.That(store.Read(1, Valid).Snapshot.World[0].State.HasCompleteNativeRoadState, Is.True);
                snapshot.World[0].State = JsonConvert.DeserializeObject<SceneObjectStateOverride>(
                    "{\"RoadMechanismInteractionCount\":3,\"SwitchState\":1,\"ScriptMoved\":0}");
                Assert.That(store.Write(2, snapshot, Valid), Is.True);
                SceneObjectStateOverride legacy = store.Read(2, Valid).Snapshot.World[0].State;
                Assert.That(legacy.HasNativeRoadState, Is.False);
                Assert.That(legacy.RoadInteractionState, Is.Null);
                Assert.That(legacy.RoadNonBlocking, Is.Null);
                Assert.That(legacy.ScriptMovementSpecialState, Is.Null);
                Assert.That(legacy.RoadMechanismInteractionCount, Is.EqualTo(3));
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }
#endif
    }
}
