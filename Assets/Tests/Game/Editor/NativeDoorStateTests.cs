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
    using State;

    public sealed class NativeDoorStateTests
    {
        private delegate SceneObjectStateOverride ReadOriginalObject(ReadOnlySpan<byte> data,
            ScnObjectInfo info, ScnSceneInfo scene, GameResourceProvider resources, int activeCycle);

        private static ScnObjectInfo Door(string name = "_B.CVD", bool stateful = true) => new()
        {
            Id = 9,
            Type = SceneObjectType.Door,
            Name = name,
            InitActive = 1,
            Times = 255,
            Parameters = new[] { 0, stateful ? 1 : 0, stateful ? 1 : 0, 0, 0, 0 },
            GameBoxPosition = new GameBoxVector3(1f, 2f, 3f),
            DependentSceneName = "6m",
            DependentObjectId = 2,
        };

        private static byte[] Record(ScnObjectInfo info)
        {
#if PAL3
            var bytes = new byte[0x290];
#elif PAL3A
            var bytes = new byte[0x28C];
#endif
            bytes[0] = info.Id;
            bytes[1] = info.InitActive;
            bytes[2] = info.Times;
            bytes[3] = info.SwitchState;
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
            var reader = (ReadOriginalObject)typeof(OriginalSaveImporter)
                .GetMethod("ReadObject", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(ReadOriginalObject));
            return reader(bytes, info, new ScnSceneInfo { CityName = "m19", SceneName = "2" }, null, -1);
        }

#if PAL3
        [Test]
        public void Pal3DoesNotImportOrSerializeThePal3aDoorModelStateFields()
        {
            ScnObjectInfo info = Door();
            byte[] bytes = Record(info);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x25C), 17);
            bytes[0x264] = 1;
            Assert.That(Read(bytes, info), Is.Null);
            var json = JObject.FromObject(new SceneObjectStateOverride());
            Assert.That(json.Property("DoorInteractionState"), Is.Null);
            Assert.That(json.Property("DoorSubState"), Is.Null);
            Assert.That(json.Property("DoorNonBlocking"), Is.Null);
        }
#elif PAL3A
        [TestCase(false)]
        [TestCase(true)]
        public void OriginalDoorModelStateUsesItsOwnOffsetsAndNeverInfersCompletionFromSwitch(bool completed)
        {
            ScnObjectInfo info = Door();
            byte[] bytes = Record(info);
            bytes[3] = completed ? (byte)0 : (byte)1;
            bytes[0x25] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x25C), 17);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x260), 2);
            bytes[0x264] = completed ? (byte)1 : (byte)0;
            bytes[0x265] = 0xDD;
            bytes[0x266] = 0xDD;
            bytes[0x267] = 0xDD;
            bytes[0x284] = 2;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x1A4), 1);
            SceneObjectStateOverride saved = Read(bytes, info);
            Assert.That(saved.DoorInteractionCount, Is.EqualTo(17));
            Assert.That(saved.DoorInteractionState, Is.EqualTo(2));
            Assert.That(saved.DoorSubState, Is.EqualTo(2));
            Assert.That(saved.InteractionAnimationCompleted, Is.EqualTo(completed),
                "The completion byte is distinct from Info.switch and its three padding bytes.");
            Assert.That(saved.DoorNonBlocking, Is.True);
            Assert.That(saved.ApplyOverrides(info).SwitchState, Is.EqualTo(bytes[3]));
            Assert.That(saved.ScriptMoved, Is.EqualTo(1u));
            Assert.That(saved.ScriptMovementRecordEligible, Is.True);
        }

        [TestCase("_B.CVD")]
        [TestCase("_a.pol")]
        public void AnActualUnchangedNativeDoorRecordKeepsExplicitZeroRatherThanBecomingALegacyRecord(string name)
        {
            ScnObjectInfo info = Door(name);
            SceneObjectStateOverride saved = Read(Record(info), info);
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved.DoorInteractionCount, Is.EqualTo(0));
            Assert.That(saved.DoorInteractionState, Is.EqualTo(0));
            Assert.That(saved.DoorSubState, Is.EqualTo(0));
            Assert.That(saved.InteractionAnimationCompleted, Is.False);
            Assert.That(saved.DoorNonBlocking, Is.False);
            Assert.That(saved.SwitchState, Is.Null);
            Assert.That(saved.ScriptMoved, Is.EqualTo(0u));
        }

        [Test]
        public void OrdinaryTransitionDoorsDoNotConsumeTheStatefulDoorPayload()
        {
            ScnObjectInfo info = Door(stateful: false);
            byte[] bytes = Record(info);
            bytes[0x264] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x25C), 17);
            Assert.That(Read(bytes, info), Is.Null);
        }

        [Test]
        public void NativeStateChangesDoNotTurnTheDoorsOwnSwitchIntoItsCompletionFlag()
        {
            using var states = new SceneStateManager();
            var scene = new ScnSceneInfo { CityName = "M19", SceneName = "2" };
            states.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m19", "2", 9, 7));
            states.SetScriptObjectMovement(scene, 9, 0, recordEligible: false);
            states.SetNativeDoorState(scene, 9, 17, 2, 1, true, true);
            Assert.That(states.TryGetSceneObjectStateOverride("m19", "2", 9, out var first), Is.True);
            SceneObjectStateOverride captured = first.Copy();
            states.SetNativeDoorState(scene, 9, 18, 0, 2, false, false);
            Assert.That(first.SwitchState, Is.EqualTo(7));
            Assert.That(first.InteractionAnimationCompleted, Is.False);
            Assert.That(first.DoorNonBlocking, Is.False);
            Assert.That(first.DoorInteractionCount, Is.EqualTo(18));
            Assert.That(first.DoorInteractionState, Is.Zero);
            Assert.That(first.DoorSubState, Is.EqualTo(2));
            Assert.That(first.ScriptMovementRecordEligible, Is.True,
                "Stateful native doors are saved even when an older movement-only tag was ineligible.");
            Assert.That(captured.InteractionAnimationCompleted, Is.True);
            Assert.That(captured.DoorNonBlocking, Is.True);
            Assert.That(captured.DoorInteractionCount, Is.EqualTo(17));
        }

        [Test]
        public void TheVersionedSlotRoundTripsExplicitClosedStateAndLeavesOldSwitchOnlyStateNullable()
        {
            string root = Path.Combine(Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS") ?? Path.GetTempPath(),
                "native-door-state-" + Guid.NewGuid().ToString("N"));
            try
            {
                var state = new SceneObjectStateOverride
                {
                    SwitchState = 1,
                    DoorInteractionCount = 0,
                    DoorInteractionState = 0,
                    DoorSubState = 0,
                    DoorNonBlocking = false,
                    InteractionAnimationCompleted = false,
                };
                var snapshot = new GameSaveSnapshot
                {
                    City = "m19",
                    Scene = "2",
                    World = new List<SavedSceneObject>
                    {
                        new() { City = "m19", Scene = "2", Id = 9, State = state.Copy() },
                    },
                };
                var slots = new SaveSlotStore(root);
                Assert.That(slots.Write(1, snapshot, save => save.Version == 2 && save.Game == GameSaveSnapshot.CurrentGame), Is.True);
                SceneObjectStateOverride loaded = slots.Read(1,
                    save => save.Version == 2 && save.Game == GameSaveSnapshot.CurrentGame).Snapshot.World[0].State;
                Assert.That(loaded.SwitchState, Is.EqualTo(1));
                Assert.That(loaded.DoorInteractionCount, Is.EqualTo(0));
                Assert.That(loaded.DoorInteractionState, Is.EqualTo(0));
                Assert.That(loaded.DoorSubState, Is.EqualTo(0));
                Assert.That(loaded.DoorNonBlocking, Is.False);
                Assert.That(loaded.InteractionAnimationCompleted, Is.False);
                var legacy = JsonConvert.DeserializeObject<SceneObjectStateOverride>("{\"SwitchState\":1}");
                Assert.That(legacy.SwitchState, Is.EqualTo(1));
                Assert.That(legacy.DoorInteractionCount, Is.Null);
                Assert.That(legacy.DoorInteractionState, Is.Null);
                Assert.That(legacy.DoorSubState, Is.Null);
                Assert.That(legacy.DoorNonBlocking, Is.Null);
                Assert.That(legacy.InteractionAnimationCompleted, Is.Null);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        [TestCase("_B.CVD")]
        [TestCase("_a.pol")]
        public void ProductionValidationAcceptsNativeDoorFieldsOnlyForStatefulDoors(string name)
        {
            var saved = new SceneObjectStateOverride
            {
                DoorInteractionCount = 17,
                DoorInteractionState = 2,
                DoorSubState = 2,
                DoorNonBlocking = false,
                InteractionAnimationCompleted = false,
            };
            var manager = (SaveManager)FormatterServices.GetUninitializedObject(typeof(SaveManager));
            MethodInfo validate = typeof(SaveManager).GetMethod("ValidateObjectState", BindingFlags.NonPublic | BindingFlags.Instance);
            var scene = new ScnFile(new ScnSceneInfo { CityName = "m19", SceneName = "2" },
                Array.Empty<ScnNpcInfo>(), Array.Empty<ScnObjectInfo>());
            bool Accepts(ScnObjectInfo info, SceneObjectStateOverride state) =>
                (bool)validate.Invoke(manager, new object[] { scene, info, state });
            Assert.That(Accepts(Door(name), saved), Is.True);
            Assert.That(Accepts(Door(name, stateful: false), saved), Is.False);
            ScnObjectInfo other = Door(name);
            other.Type = SceneObjectType.General;
            Assert.That(Accepts(other, saved), Is.False);
            other.Type = SceneObjectType.ToggleSwitch;
            Assert.That(Accepts(other, saved), Is.False);
            var animationOnly = new SceneObjectStateOverride { InteractionAnimationCompleted = true };
            other.Name = "switch.cvd";
            Assert.That(Accepts(other, animationOnly), Is.True);
            other.Name = "switch.pol";
            Assert.That(Accepts(other, animationOnly), Is.False,
                "Allowing serialized door model state must not widen the prior switch animation contract.");
        }
#endif
    }
}
