// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;

    public sealed class LegacyArchiveQueryProjectionTests
    {
        [Test]
        public void UnknownSwitchFallbackRequiresItsOwnFlagAndCannotOverridePublishedAnswers()
        {
            using var fixture = new QueryScene();
            fixture.Add(new GeneralSceneObject(Info(4, 0, 7), fixture.Info));
            fixture.States.GetSceneObjectStateOverrides().Add(("q09", "other", 4),
                new SceneObjectStateOverride { SwitchState = 9 });
            fixture.States.NativeArchiveQueries.Restore(null);
            Assert.Throws<NotSupportedException>(() => fixture.Scene.GetScriptSwitchState("other", 4));
#if PAL3A
            fixture.States.RestoreCompatibility(LegacySaveCompatibility.WaterCheckpoint);
            Assert.Throws<NotSupportedException>(() => fixture.Scene.GetScriptSwitchState("other", 4),
                "A water policy cannot authorize unknown query history.");
            fixture.States.RestoreCompatibility(LegacySaveCompatibility.SceneQueryCheckpoint | LegacySaveCompatibility.WaterCheckpoint);
#elif PAL3
            fixture.States.RestoreCompatibility(LegacySaveCompatibility.SceneQueryCheckpoint);
#endif
            Assert.That(fixture.Scene.GetScriptSwitchState("other", 4), Is.EqualTo((byte)9));
            fixture.States.NativeArchiveQueries.Publish("q09", "other", new[]
            {
                new NativeArchiveQueryRecord { Id = 4, Type = 0, Switch = 0, SubState = null },
            });
            Assert.That(fixture.Scene.GetScriptSwitchState("other", 4), Is.Zero,
                "A published zero wins over the legacy World value.");
            fixture.States.NativeArchiveQueries.Publish("q09", "other", Array.Empty<NativeArchiveQueryRecord>());
            Assert.That(fixture.Scene.GetScriptSwitchState("other", 4), Is.Zero,
                "A published absent record cannot fall back to World.");
            fixture.States.RestoreCompatibility(LegacySaveCompatibility.None);
            Assert.That(fixture.Scene.GetScriptSwitchState("b", 65540), Is.EqualTo((byte)7),
                "Same-room126 still uses the first live low-WORD ID.");
            Assert.That(fixture.States.NativeArchiveQueries.Capture().MissingScenesKnownAbsent, Is.False);
            Assert.That(fixture.States.NativeArchiveQueries.Lookup("q09", "unseen", 4).Status,
                Is.EqualTo(NativeArchiveQueryStatus.Unknown));
        }

#if PAL3A
        [TestCase(26, -1)]
        [TestCase(26, 0)]
        [TestCase(26, 3)]
        [TestCase(26, 255)]
        [TestCase(41, -1)]
        [TestCase(41, 0)]
        [TestCase(41, 3)]
        [TestCase(41, 255)]
        public void LegacyMarkerRoundTripsItsPublishedNullableValueWithoutCreatingNativeSub(int type, int checkpoint)
        {
            NativeArchiveQueryRecord marker = Marker((byte)type, checkpoint < 0 ? null : (byte)checkpoint);
            Assert.That(marker.IsValid(), Is.True);
            string json = JsonConvert.SerializeObject(marker);
            JObject token = JObject.Parse(json);
            Assert.That(token.Value<bool>("LegacyChestCheckpoint"), Is.True);
            Assert.That(token["SubState"].Type, Is.EqualTo(JTokenType.Null));
            Assert.That(token["LegacyChestState"] == null, Is.EqualTo(checkpoint < 0));
            NativeArchiveQueryRecord restored = JsonConvert.DeserializeObject<NativeArchiveQueryRecord>(json);
            Assert.That(restored.IsValid(), Is.True);
            Assert.That(restored.LegacyChestState, Is.EqualTo(checkpoint < 0 ? (byte?)null : (byte)checkpoint));

            using var fixture = new QueryScene();
            // Deliberately non-chest live type: a published marker reads only
            // its validated saved type/value, not this later live allocation.
            fixture.Add(new GeneralSceneObject(Info(4, 0, 1), fixture.Info));
            fixture.States.GetSceneObjectStateOverrides().Add(("q09", "b", 4),
                new SceneObjectStateOverride { ChestState = 99 });
            fixture.States.NativeArchiveQueries.Publish("q09", "b", new[] { restored });
            Assert.That(fixture.States.Compatibility, Is.EqualTo(LegacySaveCompatibility.None));
            Assert.That(fixture.Scene.TryGetScriptChestState("b", 4, out byte value), Is.True);
            Assert.That(value, Is.EqualTo(checkpoint < 0 ? (byte)0 : (byte)checkpoint));
            Assert.That(NativeArchiveQueryValues.ReadSwitch(fixture.States.NativeArchiveQueries, "q09", "b", 4),
                Is.EqualTo((byte)8));
            Assert.Throws<NotSupportedException>(() => NativeArchiveQueryValues.TryReadChest(
                fixture.States.NativeArchiveQueries, "q09", "b", 4, out _));
            Assert.That(fixture.Scene.TryGetScriptChestState("\0b", 4, out _), Is.False);
            Assert.That(fixture.Scene.TryGetScriptChestState("b", 5, out _), Is.False);
        }

        [TestCase("wrongType")]
        [TestCase("missingInfo")]
        [TestCase("malformedInfo")]
        [TestCase("mismatchedSwitch")]
        [TestCase("nativeSub")]
        [TestCase("runtimeRecord")]
        [TestCase("stateWithoutMarker")]
        [TestCase("missingNativeSub")]
        public void InvalidMarkerOrNativeChestCannotReplaceAnAlreadyPublishedScene(string fault)
        {
            NativeArchiveQueryRecord row = Marker(26, 3);
            switch (fault)
            {
                case "wrongType":
                    row.Type = 17;
                    row.ObjectInfo = Info(4, 17, 8);
                    break;
                case "missingInfo":
                    row.ObjectInfo = null;
                    break;
                case "malformedInfo":
                    var malformed = row.ObjectInfo.Value;
                    malformed.RawParameters = new float[5];
                    row.ObjectInfo = malformed;
                    break;
                case "mismatchedSwitch":
                    row.Switch = 9;
                    break;
                case "nativeSub":
                    row.SubState = 0;
                    break;
                case "runtimeRecord":
                    row.RuntimeRecord = new NativeSceneObjectRecord { Info = row.ObjectInfo.Value, SubObject = new byte[36] };
                    row.ObjectInfo = null;
                    break;
                case "stateWithoutMarker":
                    row.LegacyChestCheckpoint = false;
                    row.SubState = 0;
                    break;
                case "missingNativeSub":
                    row.LegacyChestCheckpoint = false;
                    row.LegacyChestState = null;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(fault));
            }
            Assert.That(row.IsValid(), Is.False);
            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(null);
            ledger.Publish("q09", "b", new[] { Marker(41, 255) });
            string before = JsonConvert.SerializeObject(ledger.Capture());
            Assert.Throws<ArgumentException>(() => ledger.Publish("q09", "b", new[] { row }));
            Assert.That(JsonConvert.SerializeObject(ledger.Capture()), Is.EqualTo(before));
        }

        [TestCase(26)]
        [TestCase(41)]
        public void NativeZeroSubRemainsStrictAndOmitsBothLegacyJsonFields(int type)
        {
            var row = new NativeArchiveQueryRecord
            {
                Id = 4,
                Type = (byte)type,
                Switch = 8,
                SubState = 0,
                ObjectInfo = Info(4, type, 8),
            };
            Assert.That(row.IsValid(), Is.True);
            JObject json = JObject.Parse(JsonConvert.SerializeObject(row));
            Assert.That(json["LegacyChestCheckpoint"], Is.Null);
            Assert.That(json["LegacyChestState"], Is.Null);
            var ledger = new NativeArchiveQueryLedger();
            ledger.Publish("q09", "b", new[] { row });
            Assert.That(NativeArchiveQueryValues.TryReadChest(ledger, "q09", "b", 4, out byte state), Is.True);
            Assert.That(state, Is.Zero);
            row.SubState = null;
            Assert.That(row.IsValid(), Is.False, "Missing native state cannot silently become legacy.");
        }

        [Test]
        public void DuplicateLegacyAllocationsKeepIndependentValuesAndPublishedCopies()
        {
            using var fixture = new QueryScene();
            var firstState = new SceneObjectStateOverride { ChestState = 3 };
            var secondState = new SceneObjectStateOverride { ChestState = 255 };
            var first = new RareChestObject(Info(4, 26, 8), fixture.Info);
            var second = new RareChestObject(Info(4, 26, 9), fixture.Info);
            first.ConfigureNativeChest(firstState);
            second.ConfigureNativeChest(secondState);
            fixture.Add(first);
            fixture.Add(second);
            fixture.States.GetSceneObjectStateOverrides().Add(("q09", "b", 4), firstState);
            firstState.ChestState = 0;
            secondState.ChestState = 7;
            Assert.That(first.LegacyChestCheckpointState, Is.EqualTo((byte)3));
            Assert.That(second.LegacyChestCheckpointState, Is.EqualTo((byte)255));
            NativeArchiveQueryScene sample = fixture.Scene.CaptureNativeArchiveQueryScene();
            Assert.That(sample.Records.Count, Is.EqualTo(2));
            Assert.That(sample.Records[0].LegacyChestState, Is.EqualTo((byte)3));
            Assert.That(sample.Records[1].LegacyChestState, Is.EqualTo((byte)255));
            fixture.States.NativeArchiveQueries.Restore(null);
            fixture.States.NativeArchiveQueries.Publish(sample.City, sample.Room, sample.Records);
            sample.Records[0].ObjectInfo.Value.Parameters[0] = 123;
            sample.Records[1].ObjectInfo.Value.RawParameters[1] = 456f;
            sample.Records[1].LegacyChestState = 4;
            second.RememberLegacyChestCompletion(0);
            NativeArchiveQuerySnapshot published = fixture.States.NativeArchiveQueries.Capture();
            Assert.That(published.MissingScenesKnownAbsent, Is.False);
            Assert.That(published.Scenes[0].Records[0].ObjectInfo.Value.Parameters[0], Is.Zero);
            Assert.That(published.Scenes[0].Records[1].ObjectInfo.Value.RawParameters[1], Is.EqualTo(.25f));
            Assert.That(published.Scenes[0].Records[1].LegacyChestState, Is.EqualTo((byte)255));
            Assert.That(fixture.Scene.TryGetScriptChestState("b", 4, out byte state), Is.True);
            Assert.That(state, Is.EqualTo((byte)3), "First published duplicate wins, not the later allocation or World.");
            NativeArchiveQueryScene next = fixture.Scene.CaptureNativeArchiveQueryScene();
            Assert.That(next.Records[0].LegacyChestState, Is.EqualTo((byte)3));
            Assert.That(next.Records[1].LegacyChestState, Is.EqualTo((byte)0));
            Assert.That(next.Records[1].SubState, Is.Null, "A legacy intermediate zero is not a native Sub byte.");
        }

        [Test]
        public void LegacyChestQualificationExcludesUnconfiguredAndDisposedOwnersButPreservesKnownCompletion()
        {
            using var fixture = new QueryScene();
            var unconfigured = new NativeGenericSceneObject(Info(4, 26, 8), fixture.Info);
            Assert.That(unconfigured.UsesLegacyChestCheckpoint, Is.False);
            var legacy = new RareChestObject(Info(4, 26, 8), fixture.Info);
            Assert.That(legacy.UsesNativeChest, Is.True);
            legacy.ConfigureNativeChest(new SceneObjectStateOverride { SwitchState = 8 });
            Assert.That(legacy.UsesLegacyChestCheckpoint, Is.True);
            Assert.That(legacy.LegacyChestCheckpointState, Is.Null);
            Assert.That(legacy.TryCaptureNativeChestSubState(out _), Is.False);
            legacy.RememberLegacyChestCompletion(1);
            Assert.That(legacy.LegacyChestCheckpointState, Is.EqualTo((byte)1));
            Assert.That(legacy.TryCaptureNativeChestSubState(out byte completed), Is.True);
            Assert.That(completed, Is.EqualTo((byte)1));
            legacy.CancelNativeChestActions();
            Assert.That(legacy.UsesLegacyChestCheckpoint, Is.False);
        }

        [Test]
        public void UnknownChestFallbackUsesCurrentLiveTypeAndStopsAfterPublication()
        {
            using var fixture = new QueryScene();
            var live = new RareChestObject(Info(4, 26, 8), fixture.Info);
            fixture.Add(live);
            // The authored row is deliberately general. The existing same-room
            // helper must use the current live first ID, not this SCN type.
            fixture.States.NativeArchiveQueries.Restore(null);
            Assert.Throws<NotSupportedException>(() => fixture.Scene.TryGetScriptChestState("b", 4, out _));
            fixture.States.RestoreCompatibility(LegacySaveCompatibility.SceneQueryCheckpoint);
            Assert.That(fixture.Scene.TryGetScriptChestState("b", 4, out byte state), Is.True);
            Assert.That(state, Is.Zero);
            fixture.States.GetSceneObjectStateOverrides().Add(("q09", "b", 4),
                new SceneObjectStateOverride { ChestState = 3 });
            Assert.That(fixture.Scene.TryGetScriptChestState("b", 4, out state), Is.True);
            Assert.That(state, Is.EqualTo((byte)3));
            var updatedInfo = live.ObjectInfo;
            updatedInfo.Type = SceneObjectType.General;
            live.ObjectInfo = updatedInfo;
            Assert.That(fixture.Scene.TryGetScriptChestState("b", 4, out _), Is.False);
            fixture.States.NativeArchiveQueries.Publish("q09", "b", new[] { Marker(41, 255) });
            Assert.That(fixture.Scene.TryGetScriptChestState("b", 4, out state), Is.True);
            Assert.That(state, Is.EqualTo((byte)255));
            fixture.States.NativeArchiveQueries.Publish("q09", "b", Array.Empty<NativeArchiveQueryRecord>());
            Assert.That(fixture.Scene.TryGetScriptChestState("b", 4, out _), Is.False);
            Assert.That(fixture.Scene.TryGetScriptChestState("\0b", 4, out _), Is.False);
        }

        [Test]
        public void OnlyExplicitlyBoundLegacyWaterPublishesInfoWithoutInventingRuntimeOrCounter()
        {
            using var fixture = new QueryScene();
            fixture.Add(new GeneralSceneObject(Info(1, 0, 7), fixture.Info));
            var water = new WaterSurfaceObject(Info(2, 53, 8), fixture.Info);
            var updatedInfo = water.ObjectInfo;
            updatedInfo.GameBoxPosition.Y = 123.25f;
            water.ObjectInfo = updatedInfo;
            water.BindLegacyWaterCheckpoint(fixture.Scene);
            fixture.Add(water);
            fixture.States.NativeArchiveQueries.Restore(null);
            fixture.States.NativeWater53.Restore(null);
            NativeArchiveQueryScene sample = fixture.Scene.CaptureNativeArchiveQueryScene();
            Assert.That(sample.Records.Count, Is.EqualTo(2));
            NativeArchiveQueryRecord row = sample.Records[1];
            Assert.That(row.Type, Is.EqualTo((byte)53));
            Assert.That(row.SubState, Is.Null);
            Assert.That(row.RuntimeRecord, Is.Null);
            Assert.That(row.LegacyChestCheckpoint, Is.False);
            Assert.That(row.ObjectInfo.Value.GameBoxPosition.Y, Is.EqualTo(123.25f));
            Assert.That(row.IsValid(), Is.True);
            var updatedInfo2 = water.ObjectInfo;
            updatedInfo2.GameBoxPosition.Y = 999f;
            water.ObjectInfo = updatedInfo2;
            fixture.States.NativeArchiveQueries.Publish(sample.City, sample.Room, sample.Records);
            NativeArchiveQuerySnapshot roundTrip = JsonConvert.DeserializeObject<NativeArchiveQuerySnapshot>(
                JsonConvert.SerializeObject(fixture.States.NativeArchiveQueries.Capture()));
            Assert.That(roundTrip.IsValid(), Is.True);
            Assert.That(roundTrip.MissingScenesKnownAbsent, Is.False);
            Assert.That(roundTrip.Scenes[0].Records[1].ObjectInfo.Value.GameBoxPosition.Y, Is.EqualTo(123.25f));
            Assert.That(fixture.States.NativeWater53.Value, Is.Null);
            Assert.Throws<NotSupportedException>(() => NativeWaterArchiveValues.Read(
                fixture.States.NativeArchiveQueries, fixture.Info, 2),
                "Info-only legacy water is not a qualified native runtime record.");
            fixture.Add(new WaterSurfaceObject(Info(3, 53, 9), fixture.Info));
            Assert.Throws<NotSupportedException>(() => fixture.Scene.CaptureNativeArchiveQueryScene(),
                "An unbound fresh water cannot silently qualify as a legacy checkpoint.");
            Assert.That(fixture.States.NativeArchiveQueries.Capture().Scenes[0].Records.Count, Is.EqualTo(2));
        }

        private static NativeArchiveQueryRecord Marker(byte type, byte? state) => new()
        {
            Id = 4,
            Type = type,
            Switch = 8,
            ObjectInfo = Info(4, type, 8),
            LegacyChestCheckpoint = true,
            LegacyChestState = state,
        };
#endif

        private static ScnObjectInfo Info(byte id, int type, byte switchState) => new()
        {
            Id = id,
            Type = (SceneObjectType)type,
            Name = "object.pol",
            SwitchState = switchState,
            Parameters = new int[6],
#if PAL3A
            RawParameters = new float[] { 0f, .25f, 0f, 0f, 0f, 0f },
            Reserved = new uint[44],
#elif PAL3
            Reserved = new uint[52],
#endif
            FailedMessage = string.Empty,
            DependentSceneName = string.Empty,
            SfxName = string.Empty,
            Path = new ScnPath { GameBoxWaypoints = new GameBoxVector3[16] },
        };

        // A controlled, inactive scene with real GameScene/SceneStateManager
        // allocations. No model activation, fake resource provider or gameplay
        // callbacks: these Editor cases verify query/publication boundaries.
        private sealed class QueryScene : IDisposable
        {
            private readonly GameObject _root;
            private readonly bool _fog = RenderSettings.fog;
            private readonly float _fogReduction = Shader.GetGlobalFloat("_Pal3FogReduction");

            internal readonly GameScene Scene;
            internal readonly SceneStateManager States = new();
            internal readonly ScnSceneInfo Info = new() { CityName = "q09", SceneName = "b", Model = "q09_b" };

            internal QueryScene()
            {
                _root = new GameObject("Legacy archive query boundary fixture");
                _root.SetActive(false);
                Scene = _root.AddComponent<GameScene>();
                var file = new ScnFile(Info, Array.Empty<ScnNpcInfo>(), new[] { LegacyArchiveQueryProjectionTests.Info(4, 0, 1) });
                typeof(SceneBase).GetField("ScnFile", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, file);
                typeof(SceneBase).GetField("_sceneStateManager", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, States);
                typeof(GameScene).GetField("_sceneStateManager", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, States);
            }

            internal void Add(SceneObject owner) => typeof(SceneBase)
                .GetMethod("RegisterSceneObjectAllocation", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(Scene, new object[] { owner });

            public void Dispose()
            {
                try
                {
                    foreach (SceneObject owner in Scene.GetSceneObjects())
                        owner.DisposeScriptMovement();
                    UnityEngine.Object.DestroyImmediate(_root);
                }
                finally
                {
                    States.Dispose();
                    RenderSettings.fog = _fog;
                    Shader.SetGlobalFloat("_Pal3FogReduction", _fogReduction);
                }
            }
        }
    }
}
