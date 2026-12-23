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
    using GameSystems.Minimap;
#if PAL3
    using Newtonsoft.Json.Linq;
#endif
    using NUnit.Framework;
    using Scene.SceneObjects;
    using State;
#if UNITY_EDITOR
    using System.Collections.Generic;
    using Scene;
    using UnityEngine;
#endif

    public sealed class NativeType17ImportTests
    {
#if PAL3
        private const int RecordSize = 0x290;
        private const int SubOffset = 0x26C;
        private const int ActiveOffset = 0x194;
        private const int MovedOffset = 0x198;
        private const int XOffset = 0x184;
#elif PAL3A
        private const int RecordSize = 0x28C;
        private const int SubOffset = 0x268;
        private const int ActiveOffset = 0x1A0;
        private const int MovedOffset = 0x1A4;
        private const int XOffset = 0x18C;
#endif

        private delegate SceneObjectStateOverride ObjectReader(ReadOnlySpan<byte> data,
            ScnObjectInfo info, ScnSceneInfo scene, GameResourceProvider resources, int activeCycle);

        private static ObjectReader Reader() => (ObjectReader)typeof(OriginalSaveImporter)
            .GetMethod("ReadObject", BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(typeof(ObjectReader));

        [Test]
        public void OriginalBytesPreserveCompleteInfoUnsignedFlagsAndLogicalSubWithoutPointerOrPadding()
        {
            ScnObjectInfo info = Info();
            byte[] bytes = Record(info);
            SceneObjectStateOverride state = Reader()(bytes, info, default, null, -1);
            Assert.That(state.IsActivated, Is.False);
            Assert.That(state.TimesCount, Is.EqualTo(0));
            Assert.That(state.SwitchState, Is.EqualTo(0));
            Assert.That(state.LayerIndex, Is.EqualTo(1));
            Assert.That(state.GameBoxPosition, Is.EqualTo(new GameBoxVector3(10.25f, -20.5f, 30.75f)));
            Assert.That(state.GameBoxXRotation, Is.EqualTo(4.5f));
            Assert.That(state.GameBoxYRotation, Is.EqualTo(720.5f));
            Assert.That(state.ScriptActivated, Is.EqualTo(0x80000001u));
            Assert.That(state.ScriptMoved, Is.EqualTo(0xF1234567u));
            Assert.That(state.ScriptMovementRecordEligible, Is.True);
            NativeType17ObjectRecord record = state.NativeType17Record;
            Assert.That(record, Is.Not.Null);
            Assert.That(record.NonBlocking, Is.EqualTo(0x81));
            Assert.That(record.SubPosition, Is.EqualTo(new GameBoxVector3(1.25f, 2.5f, 3.75f)));
            Assert.That(record.SubVelocity, Is.EqualTo(new GameBoxVector3(-4.25f, -5.5f, -6.75f)));
            Assert.That(record.SubState, Is.EqualTo(0xFE));
            Assert.That(record.SubBoxState, Is.EqualTo(0xFD));
            Assert.That(record.SubTime, Is.EqualTo(-2.25f));
            ScnObjectInfo restored = state.ApplyOverrides(info);
            Assert.That(restored.IsNonBlocking, Is.EqualTo(0x81));
            Assert.That(restored.ScriptActivated, Is.EqualTo(0x80000001u));
            Assert.That(restored.GameBoxXRotation, Is.EqualTo(4.5f));
#if PAL3
            Assert.That(state.StoryAnimationStarted, Is.Null, "Native Sub.state is not the old bool.");
            var json = JObject.FromObject(record);
            Assert.That(json.Property("InteractionCount"), Is.Null);
            Assert.That(json.Property("InteractionState"), Is.Null);
            Assert.That(json.Property("AnimationCompleted"), Is.Null);
#elif PAL3A
            Assert.That(state.GameBoxZRotation, Is.EqualTo(-12.25f));
            Assert.That(record.InteractionCount, Is.EqualTo(int.MinValue));
            Assert.That(record.InteractionState, Is.EqualTo(-17));
            Assert.That(record.AnimationCompleted, Is.EqualTo(0xA1));
            Assert.That(state.ScriptMovementSpecialState, Is.Null);
            Assert.That(state.InteractionAnimationCompleted, Is.Null, "Native model completion is a byte in the child.");
#endif
        }

        [Test]
        public void ZeroPayloadIsACompleteRecordRatherThanMissingMetadata()
        {
            ScnObjectInfo info = Info();
            byte[] bytes = Record(info);
            Array.Clear(bytes, SubOffset, RecordSize - SubOffset);
            bytes[0x25] = 0;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(ActiveOffset), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(MovedOffset), 0);
#if PAL3A
            Array.Clear(bytes, 0x25C, 12);
            bytes[0x265] = bytes[0x266] = bytes[0x267] = 0xFF;
#endif
            SceneObjectStateOverride state = Reader()(bytes, info, default, null, -1);
            Assert.That(state.NativeType17Record, Is.Not.Null);
            Assert.That(state.NativeType17Record.SubPosition, Is.EqualTo(GameBoxVector3.Zero));
            Assert.That(state.NativeType17Record.SubVelocity, Is.EqualTo(GameBoxVector3.Zero));
            Assert.That(state.NativeType17Record.SubState, Is.Zero);
            Assert.That(state.NativeType17Record.SubBoxState, Is.Zero);
            Assert.That(state.NativeType17Record.SubTime, Is.Zero);
            Assert.That(state.NativeType17Record.NonBlocking, Is.Zero);
            Assert.That(state.ScriptActivated, Is.EqualTo(0u));
            Assert.That(state.ScriptMoved, Is.EqualTo(0u));
            Assert.That(state.ScriptMovementRecordEligible, Is.True);
#if PAL3A
            Assert.That(state.NativeType17Record.AnimationCompleted, Is.Zero, "Nonzero model padding must not become completion.");
#endif
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TypedRestoreKeepsAuthoredPlacementAndAppliesOnlyTheGenericMovedRenderTail(bool moved)
        {
            ScnObjectInfo info = Info();
            byte[] bytes = Record(info);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(MovedOffset), moved ? 0x80000000u : 0u);
            var saved = Reader()(bytes, info, default, null, -1);
            var plan = NativeScriptObjectRestore.Create(info, saved, useNativeType17: true);
            Assert.That(plan, Is.Not.Null);
            Assert.That(plan.IgnoreSavedRecord, Is.False);
            Assert.That(plan.ClearBeforeRecordCopy, Is.False);
            Assert.That(plan.Placement, Is.EqualTo(NativeObjectRestorePlacement.RetainCreated));
            Assert.That(plan.PlacementPosition, Is.Null);
            Assert.That(plan.CreateInfo.GameBoxPosition, Is.EqualTo(info.GameBoxPosition));
            Assert.That(plan.RuntimeInfo.GameBoxPosition, Is.EqualTo(saved.GameBoxPosition.Value));
            Assert.That(plan.RuntimeInfo.IsNonBlocking, Is.EqualTo(0x81));
            Assert.That(plan.RenderPosition, Is.EqualTo(moved ? saved.GameBoxPosition.Value : info.GameBoxPosition));
        }

        [Test]
        public void NativeChildAndSessionAreRequiredWithoutUpgradingLegacyPositionOrStoryOverrides()
        {
            ScnObjectInfo info = Info();
            var old = new SceneObjectStateOverride { ScriptMoved = 0, GameBoxPosition = new GameBoxVector3(10f, 20f, 30f) };
#if PAL3
            old.StoryAnimationStarted = true;
            Assert.That(NativeScriptObjectRestore.Create(info, old), Is.Not.Null, "PAL3's already-supported legacy opcode90 path remains available.");
#elif PAL3A
            old.ScriptMovementSpecialState = 1;
            Assert.That(NativeScriptObjectRestore.Create(info, old), Is.Null, "PAL3A never opted old type17 into native body restore.");
#endif
            Assert.That(NativeScriptObjectRestore.Create(info, old, useNativeType17: true), Is.Null);
            Assert.That(old.NativeType17Record, Is.Null);
            var native = Reader()(Record(info), info, default, null, -1);
            Assert.That(NativeScriptObjectRestore.Create(info, native), Is.Null, "A native child cannot choose the session policy.");
            Assert.That(NativeScriptObjectRestore.Create(info, native, useNativeType17: true), Is.Not.Null);
        }

        [Test]
        public void StagedPayloadAndReturnedType17CopiesDoNotAliasTheImportedRecord()
        {
            ScnObjectInfo info = Info();
            var saved = Reader()(Record(info), info, default, null, -1);
            var plan = NativeScriptObjectRestore.Create(info, saved, useNativeType17: true);
            saved.NativeType17Record.SubState = 1;
            saved.NativeType17Record.SubVelocity = GameBoxVector3.Zero;
            NativeType17ObjectRecord first = plan.Type17Record;
            Assert.That(first.SubState, Is.EqualTo(0xFE));
            Assert.That(first.SubVelocity.Y, Is.EqualTo(-5.5f));
            first.SubState = 2;
            Assert.That(plan.Type17Record.SubState, Is.EqualTo(0xFE));
            Assert.That(plan.Type17Record, Is.Not.SameAs(first));
        }

        [TestCase(0f, false)]
        [TestCase(1f, true)]
        [TestCase(2f, false)]
#if PAL3A
        [TestCase(.25f, false)]
        [TestCase(1.5f, false)]
#endif
        public void ImportedRawParameterOneDoesNotBroadenTheNativeArchiveEligibility(float p1, bool expected)
        {
            ScnObjectInfo info = Info(p1);
            byte[] bytes = Record(info);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(ActiveOffset), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(MovedOffset), 0);
            var state = Reader()(bytes, info, default, null, -1);
            Assert.That(state.NativeType17Record, Is.Not.Null, "Interpret an existing archive record without inventing a missing SubObj.");
            Assert.That(state.ApplyOverrides(info).GetParameterValue(1), Is.EqualTo(p1));
            Assert.That(SceneStateManager.IsNativeType17ArchiveEligible(state.ApplyOverrides(info)), Is.EqualTo(expected));
        }

        [Test]
        public void ImportedActiveChangedFlagHasTheCorrectReleaseSpecificEligibility()
        {
            ScnObjectInfo info = Info(0f);
            byte[] bytes = Record(info);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(MovedOffset), 0);
            var state = Reader()(bytes, info, default, null, -1);
#if PAL3
            Assert.That(SceneStateManager.IsNativeType17ArchiveEligible(state.ApplyOverrides(info)), Is.True);
#elif PAL3A
            Assert.That(SceneStateManager.IsNativeType17ArchiveEligible(state.ApplyOverrides(info)), Is.False);
#endif
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void ChangedArchiveParametersAreRejectedInsteadOfSilentlyUsingDifferentSceneValues(int parameter)
        {
            ScnObjectInfo info = Info();
            byte[] bytes = Record(info);
#if PAL3
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x4C + parameter * 4), info.Parameters[parameter] + 1);
#elif PAL3A
            WriteFloat(bytes, 0x4C + parameter * 4, info.GetParameterValue(parameter) + .25f);
#endif
            Assert.Throws<InvalidDataException>(() => Reader()(bytes, info, default, null, -1));
        }

        [TestCase("sub-position")]
        [TestCase("sub-velocity")]
        [TestCase("sub-time")]
        [TestCase("position")]
        [TestCase("x")]
        [TestCase("y")]
#if PAL3A
        [TestCase("z")]
#endif
        public void NonfiniteOriginalStateIsRejectedBeforeItCanEnterTheWorld(string field)
        {
            ScnObjectInfo info = Info();
            byte[] bytes = Record(info);
            int offset = field switch
            {
                "sub-position" => SubOffset + 4,
                "sub-velocity" => SubOffset + 0x10,
                "sub-time" => SubOffset + 0x20,
                "position" => 0x28,
                "x" => XOffset,
                "y" => 0x34,
#if PAL3A
                "z" => 0x190,
#endif
                _ => throw new ArgumentOutOfRangeException(nameof(field)),
            };
            WriteFloat(bytes, offset, float.PositiveInfinity);
            Assert.Throws<InvalidDataException>(() => Reader()(bytes, info, default, null, -1));
        }

        [Test]
        public void TypeMismatchNeverProducesANativeType17Child()
        {
            ScnObjectInfo info = Info();
            byte[] bytes = Record(info);
            bytes[0x48] = 14;
            Assert.That(Reader()(bytes, info, default, null, -1), Is.Null);
        }

#if UNITY_EDITOR
        [Test]
        public void SceneDataPreparesHiddenAndSavedObjectsInScnOrderBeforeCopyingSavedSubState()
        {
            uint previousRandom = NativeType17Random.State;
            var host = new GameObject("Native type17 scene-data fixture");
            try
            {
                using var states = new SceneStateManager();
                states.RestoreNativeType17Semantics(true);
                ScnObjectInfo first = Info();
                first.Id = 9;
                first.InitActive = 0;
                ScnObjectInfo second = Info();
                second.Id = 2;
                var sceneInfo = new ScnSceneInfo { CityName = "m08", SceneName = "3", Model = "3" };
                SceneObjectStateOverride saved = Reader()(Record(second), second, sceneInfo, null, -1);
                states.RestoreOverrides(new[] { new SavedSceneObject { City = "m08", Scene = "3", Id = 2, State = saved } });
                var factory = new Type17Factory();
                var fixture = host.AddComponent<Type17SceneDataFixture>();
                NativeType17Random.Seed(1);
                // The real data-init method runs without loading meshes/NAV or
                // entering a scene. POL models need no CVD/resource provider.
                fixture.Initialize(new ScnFile(sceneInfo, Array.Empty<ScnNpcInfo>(), new[] { first, second }), factory, states);
                Assert.That(factory.Objects.ConvertAll(item => item.ObjectInfo.Id), Is.EqualTo(new[] { (byte)9, (byte)2 }));
                Assert.That(factory.Objects[0].UsesNativeType17, Is.True);
                Assert.That(factory.Objects[1].UsesNativeType17, Is.True);
                Assert.That(factory.Objects[0].NativeType17Record.SubVelocity.Y, Is.EqualTo(1f), "MS CRT seed1's first value41 is consumed even for a hidden object.");
                Assert.That(factory.Objects[1].NativeType17Record.SubVelocity.Y, Is.EqualTo(7f), "The second value18467 is consumed before saved Sub replaces it.");
                StaticOrAnimatedObject staged = factory.Objects[1];
                Assert.That(staged.ObjectInfo.GameBoxPosition, Is.EqualTo(second.GameBoxPosition));
                Assert.That(staged.ScriptMovementRestore.Type17Record.SubVelocity.Y, Is.EqualTo(-5.5f));
                uint afterCreate = NativeType17Random.State;
                staged.ApplyScriptMovementRestore();
                Assert.That(staged.NativeType17Record.SubVelocity.Y, Is.EqualTo(-5.5f));
                Assert.That(staged.ObjectInfo.GameBoxPosition, Is.EqualTo(saved.GameBoxPosition.Value));
                Assert.That(NativeType17Random.State, Is.EqualTo(afterCreate), "Loading saved Sub does not undo or redraw Create's random value.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                NativeType17Random.Restore(previousRandom);
            }
        }

        private sealed class Type17Factory : ISceneObjectFactory
        {
            internal readonly List<StaticOrAnimatedObject> Objects = new();

            public SceneObject Create(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            {
                var result = new StaticOrAnimatedObject(objectInfo, sceneInfo);
                Objects.Add(result);
                return result;
            }
        }

        public sealed class Type17SceneDataFixture : SceneBase
        {
            internal void Initialize(ScnFile file, ISceneObjectFactory factory, SceneStateManager states)
            {
                ScnFile = file;
                typeof(SceneBase).GetField("_sceneObjectFactory", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(this, factory);
                typeof(SceneBase).GetField("_sceneStateManager", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(this, states);
                typeof(SceneBase).GetField("_sceneObjectIdsToNotLoadFromSaveState", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(this, new HashSet<int>());
                typeof(SceneBase).GetMethod("InitSceneObjectData", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(this, null);
            }
        }
#endif

        private static ScnObjectInfo Info(float p1 = 1f) => new()
        {
            Id = 8,
            Type = SceneObjectType.StaticOrAnimated,
            Name = "g01.pol",
            InitActive = 1,
            Times = 255,
            GameBoxPosition = new GameBoxVector3(100f, 200f, 300f),
            Parameters = new[] { 0, (int)p1, 0, 0, 0, 0 },
#if PAL3A
            RawParameters = new[] { 0f, p1, 0f, 0f, 0f, 0f },
#endif
        };

        private static byte[] Record(ScnObjectInfo info)
        {
            var bytes = new byte[RecordSize];
            bytes[0] = info.Id;
            bytes[0x25] = 0x81;
            bytes[0x48] = 17;
            bytes[0x4A] = 1;
            WriteVector(bytes, 0x28, new GameBoxVector3(10.25f, -20.5f, 30.75f));
            WriteFloat(bytes, XOffset, 4.5f);
            WriteFloat(bytes, 0x34, 720.5f);
            for (int parameter = 0; parameter < 6; parameter++)
            {
#if PAL3
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x4C + parameter * 4), info.Parameters[parameter]);
#elif PAL3A
                WriteFloat(bytes, 0x4C + parameter * 4, info.GetParameterValue(parameter));
#endif
            }
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(ActiveOffset), 0x80000001u);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(MovedOffset), 0xF1234567u);
            // A model block is unrelated to P reserve bytes; all bits are retained
            // only on A. Model/Sub padding and the geom pointer are not state.
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x25C), int.MinValue);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x260), -17);
            bytes[0x264] = 0xA1;
            bytes[0x265] = bytes[0x266] = bytes[0x267] = 0xFF;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(SubOffset), 0xDEADBEEFu);
            WriteVector(bytes, SubOffset + 4, new GameBoxVector3(1.25f, 2.5f, 3.75f));
            WriteVector(bytes, SubOffset + 0x10, new GameBoxVector3(-4.25f, -5.5f, -6.75f));
            bytes[SubOffset + 0x1C] = 0xFE;
            bytes[SubOffset + 0x1D] = 0xFD;
            bytes[SubOffset + 0x1E] = 0xAA;
            bytes[SubOffset + 0x1F] = 0xBB;
            WriteFloat(bytes, SubOffset + 0x20, -2.25f);
#if PAL3A
            WriteFloat(bytes, 0x190, -12.25f);
#endif
            return bytes;
        }

        private static void WriteVector(byte[] bytes, int offset, GameBoxVector3 value)
        {
            WriteFloat(bytes, offset, value.X);
            WriteFloat(bytes, offset + 4, value.Y);
            WriteFloat(bytes, offset + 8, value.Z);
        }

        private static void WriteFloat(byte[] bytes, int offset, float value) =>
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), BitConverter.SingleToInt32Bits(value));
    }
}
