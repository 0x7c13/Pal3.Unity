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
    using Command.Extensions;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using NUnit.Framework;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using State;

    public sealed class NativeScriptMovementPersistenceTests
    {
        private delegate SceneObjectStateOverride ReadOriginalObject(ReadOnlySpan<byte> data,
            ScnObjectInfo info, ScnSceneInfo scene, GameResourceProvider resources, int activeCycle);

        [TestCase(true)]
        [TestCase(false)]
        public void ActualVersionedSlotRoundTripsFlagZeroAndEligibilityWithoutLosingCurrentPosition(bool keepEntryChanges)
        {
            string root = Path.Combine(Path.GetTempPath(), "pal3-object-movement-" + Guid.NewGuid().ToString("N"));
            try
            {
                var state = new SceneObjectStateOverride
                {
                    GameBoxPosition = new GameBoxVector3(10, 20, 30),
                    ScriptMoved = 0,
                    ScriptMovementRecordEligible = true,
#if PAL3A
                    ScriptMovementSpecialState = 2,
                    LiftingPlatformNonBlocking = true,
#endif
                };
                var snapshot = new GameSaveSnapshot
                {
                    City = "m08",
                    Scene = "3",
                    KeepSceneEntryObjectChanges = keepEntryChanges,
                    World = new List<SavedSceneObject>
                    {
                        new() { City = "m08", Scene = "3", Id = 14, State = state.Copy() },
                    },
                };
                var store = new SaveSlotStore(root);
                Assert.That(store.Write(1, snapshot, save => save.Game == GameSaveSnapshot.CurrentGame && save.Version == GameSaveSnapshot.CurrentVersion), Is.True);
                var read = store.Read(1, save => save.Game == GameSaveSnapshot.CurrentGame && save.Version == GameSaveSnapshot.CurrentVersion).Snapshot;
                SceneObjectStateOverride loaded = read.World[0].State;
                Assert.That(read.KeepSceneEntryObjectChanges, Is.EqualTo(keepEntryChanges));
                Assert.That(loaded.ScriptMoved, Is.EqualTo(0u));
                Assert.That(loaded.ScriptMovementRecordEligible, Is.True);
                Assert.That(loaded.GameBoxPosition, Is.EqualTo(new GameBoxVector3(10, 20, 30)));
#if PAL3A
                Assert.That(loaded.ScriptMovementSpecialState, Is.EqualTo(2));
                Assert.That(loaded.LiftingPlatformNonBlocking, Is.True);
#endif
                state.GameBoxPosition = new GameBoxVector3(100, 200, 300);
                Assert.That(loaded.GameBoxPosition, Is.EqualTo(new GameBoxVector3(10, 20, 30)), "The slot owns its sampled intermediate position.");
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        [Test]
        public void LegacyVersionTwoWithoutTheObjectOrderingFieldKeepsTheOldCheckpointPolicy()
        {
            var snapshot = new GameSaveSnapshot { City = "m08", Scene = "3", KeepSceneEntryObjectChanges = true };
            JObject json = JObject.FromObject(snapshot);
            json.Remove(nameof(GameSaveSnapshot.KeepSceneEntryObjectChanges));
            var legacy = JsonConvert.DeserializeObject<GameSaveSnapshot>(json.ToString());
            Assert.That(legacy.Version, Is.EqualTo(2));
            Assert.That(legacy.KeepSceneEntryObjectChanges, Is.Null);
        }

        [Test]
        public void LivePositionCanRemainIneligibleAndAnExistingArchiveRecordCannotBeDowngraded()
        {
            using var state = new SceneStateManager();
            var scene = new ScnSceneInfo { CityName = "m08", SceneName = "3" };
            state.SetScriptObjectMovement(scene, 14, 0, new GameBoxVector3(1, 2, 3), false);
            Assert.That(state.TryGetSceneObjectStateOverride("m08", "3", 14, out var live), Is.True);
            Assert.That(live.GameBoxPosition, Is.EqualTo(new GameBoxVector3(1, 2, 3)));
            Assert.That(live.ScriptMovementRecordEligible, Is.False);
            Assert.That(live.Copy().ScriptMoved, Is.EqualTo(0u));
            state.SetScriptObjectMovement(scene, 14, 0, recordEligible: true);
            state.SetScriptObjectMovement(scene, 14, 0, new GameBoxVector3(4, 5, 6), false);
            Assert.That(live.ScriptMovementRecordEligible, Is.True, "An observed original record or prior native eligibility is retained.");
            Assert.That(live.GameBoxPosition, Is.EqualTo(new GameBoxVector3(4, 5, 6)));
        }

        [Test]
        public void ActiveCommandGrantsPal3EligibilityEvenWhenTheValueDoesNotChange()
        {
            using var state = new SceneStateManager();
            var scene = new ScnSceneInfo { CityName = "m08", SceneName = "3" };
            state.SetScriptObjectMovement(scene, 14, 0, recordEligible: false);
            state.Execute(new SceneSaveGlobalObjectActivationStateCommand("m08", "3", 14, true));
            state.Execute(new SceneSaveGlobalObjectActivationStateCommand("m08", "3", 14, true));
            Assert.That(state.TryGetSceneObjectStateOverride("m08", "3", 14, out var saved), Is.True);
#if PAL3
            Assert.That(saved.ScriptMovementRecordEligible, Is.True);
#elif PAL3A
            Assert.That(saved.ScriptMovementRecordEligible, Is.False, "A IfNeedSave has no PAL3 ActiveChanged shortcut.");
#endif
        }

        [Test]
        public void OriginalRuntimeRecordUsesTheProvenNativeFlagOffsetAndRejectsTheOtherCandidate()
        {
#if PAL3
            const int size = 0x290;
            const int flagOffset = 0x198;
            const int wrongOffset = 0x180;
#elif PAL3A
            const int size = 0x28C;
            const int flagOffset = 0x1A4;
            const int wrongOffset = 0x198;
#endif
            var bytes = new byte[size];
            ScnObjectInfo info = ObjectInfo();
            bytes[0] = info.Id;
            bytes[1] = 1;
            bytes[2] = 255;
            bytes[0x48] = (byte)info.Type;
            bytes[0x4A] = byte.MaxValue;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(wrongOffset), 123u);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(flagOffset), uint.MaxValue);
            var read = (ReadOriginalObject)typeof(OriginalSaveImporter).GetMethod("ReadObject", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(ReadOriginalObject));
            SceneObjectStateOverride saved = read(bytes, info, new ScnSceneInfo { CityName = "m08", SceneName = "3" }, null, -1);
            Assert.That(saved.ScriptMoved, Is.EqualTo(uint.MaxValue));
            Assert.That(saved.ScriptMovementRecordEligible, Is.True, "The record's actual presence is evidence even if IfNeedSave cannot be inferred later.");
        }

#if PAL3A
        [Test]
        public void OriginalPlatformSubstateTwoDoesNotInventAnInfoSwitchOne()
        {
            ScnObjectInfo info = ObjectInfo();
            info.Type = SceneObjectType.LiftingPlatform;
            var bytes = new byte[0x28C];
            bytes[0] = info.Id;
            bytes[1] = 1;
            bytes[2] = 255;
            bytes[3] = 0;
            bytes[0x25] = 1;
            bytes[0x48] = 22;
            bytes[0x4A] = byte.MaxValue;
            bytes[0x284] = 2;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x1A4), 1);
            var read = (ReadOriginalObject)typeof(OriginalSaveImporter).GetMethod("ReadObject", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(ReadOriginalObject));
            var saved = read(bytes, info, default, null, -1);
            Assert.That(saved.ScriptMovementSpecialState, Is.EqualTo(2));
            Assert.That(saved.LiftingPlatformNonBlocking, Is.True);
            Assert.That(saved.ApplyOverrides(info).SwitchState, Is.EqualTo(0));
            Assert.That(saved.ScriptMoved, Is.EqualTo(1u));
        }

        [Test]
        public void NativeType25EarlyReturnRejectsItsWholeOriginalRecord()
        {
            ScnObjectInfo info = ObjectInfo();
            info.Parameters[0] = 0;
            var bytes = new byte[0x28C];
            bytes[0] = info.Id;
            bytes[1] = 0;
            bytes[2] = 1;
            bytes[3] = 1;
            bytes[0x48] = 25;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x1A4), 1);
            var read = (ReadOriginalObject)typeof(OriginalSaveImporter).GetMethod("ReadObject", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(ReadOriginalObject));
            Assert.That(read(bytes, info, default, null, -1), Is.Null);
        }
#endif

        [TestCase(0, 3, 42)]
        [TestCase(0, 0, 12)]
        [TestCase(1, 3, 12)]
        public void OriginalCarrierOnlyUsesTheFinalWaypointForACompletedOrdinaryTrip(int mode, byte stop, int expected)
        {
#if PAL3
            var bytes = new byte[0x290];
#elif PAL3A
            var bytes = new byte[0x28C];
#endif
            var info = ObjectInfo();
            info.Type = SceneObjectType.MovableCarrier;
            info.Parameters[0] = mode;
            info.Path = new ScnPath
            {
                NumberOfWaypoints = 2,
                GameBoxWaypoints = new[] { new GameBoxVector3(12, 0, 0), new GameBoxVector3(42, 0, 0), default },
            };
            bytes[0x48] = (byte)info.Type;
            bytes[^8] = stop;
            BitConverter.GetBytes(12f).CopyTo(bytes, 0x28);
            var read = (ReadOriginalObject)typeof(OriginalSaveImporter).GetMethod("ReadObject", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(ReadOriginalObject));
            var state = read(bytes, info, default, null, -1);
            Assert.That(state.GameBoxPosition, Is.EqualTo(new GameBoxVector3(expected, 0, 0)));

            if (mode == 0 && stop == 3)
            {
                BitConverter.GetBytes(float.NaN).CopyTo(bytes, 0x28);
                Assert.Throws<InvalidDataException>(() => read(bytes, info, default, null, -1));
            }
        }

#if PAL3
        [TestCase(null, null, true)]
        [TestCase(false, null, false)]
        [TestCase(null, true, false)]
        public void OnlyLegacyImportedRareChestsRecoverVisibility(bool? completed, bool? scriptRecord, bool recover)
        {
            using var states = new SceneStateManager();
            var input = new SceneObjectStateOverride
            {
                IsActivated = false,
                RareChestFailures = 0,
                RareChestCompleted = completed,
                ScriptMovementRecordEligible = scriptRecord,
            };
            states.RestoreOverrides(new[]
            {
                new SavedSceneObject { City = "m02", Scene = "1", Id = 35, State = input },
            });
            Assert.That(states.TryGetSceneObjectStateOverride("m02", "1", 35, out var restored), Is.True);
            Assert.That(restored.IsActivated.HasValue, Is.EqualTo(!recover));
            Assert.That(restored.RareChestCompleted == true, Is.EqualTo(recover));
            Assert.That(input.IsActivated, Is.False);
            Assert.That(input.RareChestCompleted, Is.EqualTo(completed));
        }
#endif

        [Test]
        public void SpentPedalAtItsAuthoredPositionRetainsAnExplicitPose()
        {
#if PAL3
            var bytes = new byte[0x290];
#elif PAL3A
            var bytes = new byte[0x28C];
#endif
            var info = ObjectInfo();
            info.Type = SceneObjectType.PedalSwitch;
            info.Times = 1;
            bytes[0x48] = (byte)info.Type;
            var read = (ReadOriginalObject)typeof(OriginalSaveImporter).GetMethod("ReadObject", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(ReadOriginalObject));
            var state = read(bytes, info, default, null, -1);
            Assert.That(state.TimesCount, Is.Zero);
            Assert.That(state.GameBoxPosition, Is.EqualTo(info.GameBoxPosition));
        }

        [TestCase(3, 13, true)]
        [TestCase(0, 41, false)]
        public void ScriptedCarrierKeepsTheNativeStopUntilItsNextTrip(byte stop, int x, bool atEnd)
        {
#if PAL3
            var bytes = new byte[0x290];
            const int movedOffset = 0x198;
#elif PAL3A
            var bytes = new byte[0x28C];
            const int movedOffset = 0x1A4;
#endif
            var info = ObjectInfo();
            info.Type = SceneObjectType.MovableCarrier;
            info.Parameters[0] = 0;
            info.Path = new ScnPath
            {
                NumberOfWaypoints = 2,
                GameBoxWaypoints = new[] { new GameBoxVector3(12, 0, 0), new GameBoxVector3(42, 0, 0) },
            };
            bytes[0x48] = (byte)info.Type;
            bytes[^8] = stop;
            BitConverter.GetBytes((float)x).CopyTo(bytes, 0x28);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(movedOffset), 0x100u);
            var read = (ReadOriginalObject)typeof(OriginalSaveImporter).GetMethod("ReadObject", BindingFlags.NonPublic | BindingFlags.Static)
                .CreateDelegate(typeof(ReadOriginalObject));
            var state = read(bytes, info, default, null, -1);
            var saved = JsonConvert.DeserializeObject<SceneObjectStateOverride>(JsonConvert.SerializeObject(state));
            Assert.That(saved.ScriptMoved, Is.EqualTo(0x100u));
            Assert.That(saved.NativeCarrierAtEnd, Is.EqualTo(atEnd));
            Assert.That(saved.GameBoxPosition, Is.EqualTo(new GameBoxVector3(x, 0, 0)));
            using var states = new SceneStateManager();
            states.GetSceneObjectStateOverrides().Add(("m07", "2", info.Id), saved);
            states.Execute(new SceneSaveGlobalObjectPositionCommand("m07", "2", info.Id, atEnd ? 12 : 42, 0, 0));
            Assert.That(saved.NativeCarrierAtEnd, Is.Null);
            Assert.That(saved.ScriptMoved, Is.EqualTo(0x100u));
        }

        private static ScnObjectInfo ObjectInfo() => new()
        {
            Id = 14,
            Type = SceneObjectType.General,
            Name = "g01.pol",
            InitActive = 1,
            Times = 255,
            Parameters = new[] { 1, 0, 0, 0, 0, 0 },
            DependentSceneName = string.Empty,
            DependentObjectId = byte.MaxValue,
        };
    }
}
