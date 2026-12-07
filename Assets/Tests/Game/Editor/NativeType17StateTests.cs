// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using Command.Extensions;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using State;

    public sealed class NativeType17StateTests
    {
        private static ScnSceneInfo Scene() => new() { CityName = "M08", SceneName = "Test" };

        private static ScnObjectInfo Info(float parameter = 1f) => new()
        {
            Id = 7,
            Type = SceneObjectType.StaticOrAnimated,
            Name = "body.cvd",
            Parameters = new[] { 0, (int)parameter, 0, 0, 0, 0 },
#if PAL3A
            RawParameters = new[] { 0f, parameter, 0f, 0f, 0f, 0f },
            GameBoxZRotation = -45.25f,
#endif
            IsNonBlocking = 255,
            InitActive = 1,
            Times = 253,
            SwitchState = 17,
            LayerIndex = 0,
            GameBoxPosition = new GameBoxVector3(11.5f, -12.25f, 13.75f),
            GameBoxXRotation = 22.5f,
            GameBoxYRotation = 1085.25f,
        };

        private static NativeType17ObjectRecord Record() => new()
        {
            NonBlocking = 0,
            SubPosition = new GameBoxVector3(1.25f, 2.5f, 3.75f),
            SubVelocity = new GameBoxVector3(-4.25f, 5.5f, -6.75f),
            SubState = 254,
            SubBoxState = 253,
            SubTime = -2.25f,
#if PAL3A
            InteractionCount = int.MinValue,
            InteractionState = -17,
            AnimationCompleted = 129,
#endif
        };

        [TestCase(0, false)]
        [TestCase(1, true)]
        [TestCase(2, false)]
        public void ArchiveEligibilityUsesExactParameterOneRatherThanTheAnimationPredicate(int value, bool expected)
        {
            Assert.That(SceneStateManager.IsNativeType17ArchiveEligible(Info(value)), Is.EqualTo(expected));
        }

#if PAL3A
        [TestCase(.25f)]
        [TestCase(1.5f)]
        public void FractionalRawParametersAreNotTruncatedForArchiveEligibility(float raw)
        {
            var info = Info(raw);
            Assert.That(SceneStateManager.IsNativeType17ArchiveEligible(info), Is.False);
        }
#endif

        [Test]
        public void ArchiveFlagsUseTheirNativeVariantRulesAndKeepAllBits()
        {
            var info = Info(0);
            info.ScriptActivated = 0x80000000u;
#if PAL3
            Assert.That(SceneStateManager.IsNativeType17ArchiveEligible(info), Is.True);
#elif PAL3A
            Assert.That(SceneStateManager.IsNativeType17ArchiveEligible(info), Is.False);
#endif
            info.ScriptMoved = 0xA0F00003u;
            Assert.That(SceneStateManager.IsNativeType17ArchiveEligible(info), Is.True);
            using var states = new SceneStateManager();
            states.SetNativeType17State(Scene(), info.Id, Record(), info, false, true);
            Assert.That(states.TryGetSceneObjectStateOverride("m08", "test", 7, out var saved), Is.True);
            Assert.That(saved.ScriptActivated, Is.EqualTo(0x80000000u));
            Assert.That(saved.ScriptMoved, Is.EqualTo(0xA0F00003u));
            Assert.That(saved.IsActivated, Is.False, "Visibility is independent of the native changed flag.");
            info.Type = SceneObjectType.Door;
            Assert.That(SceneStateManager.IsNativeType17ArchiveEligible(info), Is.False);
        }

        [Test]
        public void PublishingCopiesLogicalStateAndInfoWithoutNormalizingAnglesOrBytes()
        {
            using var states = new SceneStateManager();
            var info = Info();
            var record = Record();
            states.SetNativeType17State(Scene(), 7, record, info, false, true);
            record.SubTime = 100;
            record.SubVelocity = GameBoxVector3.Zero;
            Assert.That(states.TryGetSceneObjectStateOverride("m08", "TEST", 7, out var saved), Is.True);
            Assert.That(saved.NativeType17Record, Is.Not.SameAs(record));
            Assert.That(saved.NativeType17Record.SubTime, Is.EqualTo(-2.25f));
            Assert.That(saved.NativeType17Record.SubVelocity.Y, Is.EqualTo(5.5f));
            Assert.That(saved.NativeType17Record.NonBlocking, Is.EqualTo(255), "The live Info cango byte wins over an old Sub copy.");
            var restored = saved.ApplyOverrides(Info(0));
            Assert.That(restored.InitActive, Is.Zero);
            Assert.That(restored.IsNonBlocking, Is.EqualTo(255));
            Assert.That(restored.GameBoxPosition, Is.EqualTo(info.GameBoxPosition));
            Assert.That(restored.GameBoxXRotation, Is.EqualTo(22.5f));
            Assert.That(restored.GameBoxYRotation, Is.EqualTo(1085.25f));
            Assert.That(restored.Times, Is.EqualTo(253));
            Assert.That(restored.SwitchState, Is.EqualTo(17));
#if PAL3
            Assert.That(saved.StoryAnimationStarted, Is.Null);
#elif PAL3A
            Assert.That(saved.ScriptMovementSpecialState, Is.Null);
            Assert.That(restored.GameBoxZRotation, Is.EqualTo(-45.25f));
            Assert.That(saved.NativeType17Record.AnimationCompleted, Is.EqualTo(129));
#endif
            var copy = saved.Copy();
            copy.NativeType17Record.SubPosition = GameBoxVector3.Zero;
            Assert.That(saved.NativeType17Record.SubPosition.X, Is.EqualTo(1.25f));
        }

        [Test]
        public void UnqualifiedLiveCaptureRemovesTheOldRoomRecord()
        {
            using var states = new SceneStateManager();
            var info = Info(0);
            info.ScriptMoved = 1;
            states.SetNativeType17State(Scene(), 7, Record(), info, true, true);
            Assert.That(states.TryGetSceneObjectStateOverride("m08", "test", 7, out _), Is.True);
            info.ScriptMoved = 0;
            states.SetNativeType17State(Scene(), 7, Record(), info, true, false);
            Assert.That(states.TryGetSceneObjectStateOverride("m08", "test", 7, out _), Is.False,
                "Archive SaveScene rebuilds the eligible list; a former live override must not survive re-entry.");
        }

        [TestCase("position")]
        [TestCase("velocity")]
        [TestCase("time")]
        [TestCase("infoPosition")]
        [TestCase("infoX")]
        [TestCase("infoY")]
#if PAL3A
        [TestCase("infoZ")]
#endif
        [TestCase("identity")]
        [TestCase("type")]
        [TestCase("eligibility")]
        public void InvalidPublishLeavesThePreviousLogicalRecordUntouched(string invalid)
        {
            using var states = new SceneStateManager();
            states.SetNativeType17State(Scene(), 7, Record(), Info(), true, true);
            var info = Info();
            var record = Record();
            bool eligible = true;
            switch (invalid)
            {
                case "position":
                    record.SubPosition = new GameBoxVector3(float.NaN, 0, 0);
                    break;
                case "velocity":
                    record.SubVelocity = new GameBoxVector3(0, float.PositiveInfinity, 0);
                    break;
                case "time":
                    record.SubTime = float.NegativeInfinity;
                    break;
                case "infoPosition":
                    info.GameBoxPosition = new GameBoxVector3(0, 0, float.NaN);
                    break;
                case "infoX":
                    info.GameBoxXRotation = float.NaN;
                    break;
                case "infoY":
                    info.GameBoxYRotation = float.NaN;
                    break;
#if PAL3A
                case "infoZ":
                    info.GameBoxZRotation = float.NaN;
                    break;
#endif
                case "identity":
                    info.Id = 8;
                    break;
                case "type":
                    info.Type = SceneObjectType.Door;
                    break;
                case "eligibility":
                    eligible = false;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(invalid));
            }
            Assert.Catch<ArgumentException>(() => states.SetNativeType17State(Scene(), 7, record, info, false, eligible));
            Assert.That(states.TryGetSceneObjectStateOverride("m08", "test", 7, out var saved), Is.True);
            Assert.That(saved.IsActivated, Is.True);
            Assert.That(saved.NativeType17Record.SubTime, Is.EqualTo(-2.25f));
        }

        [Test]
        public void LegacyModeCannotPublishOrSilentlyUpgradeUntilAnExplicitNewGameReset()
        {
            using var states = new SceneStateManager();
            states.RestoreNativeType17Semantics(null);
            Assert.That(states.UseNativeType17, Is.False);
            Assert.Throws<InvalidOperationException>(() => states.SetNativeType17State(Scene(), 7, Record(), Info(), true, true));
            Assert.Throws<ArgumentOutOfRangeException>(() => states.RestoreNativeType17Semantics(false));
            Assert.That(states.NativeType17Semantics, Is.Null);
            states.Execute(new ResetGameStateCommand());
            Assert.That(states.NativeType17Semantics, Is.True);
            states.SetNativeType17State(Scene(), 7, Record(), Info(), true, true);
            Assert.That(states.TryGetSceneObjectStateOverride("m08", "test", 7, out _), Is.True);
        }

        [Test]
        public void NativeChildRequiresEveryLogicalFieldButContainsNoInventedPlaybackOrRandomState()
        {
            JObject json = JObject.FromObject(Record());
            foreach (var property in new System.Collections.Generic.List<JProperty>(json.Properties()))
            {
                var incomplete = (JObject)json.DeepClone();
                incomplete.Remove(property.Name);
                Assert.Throws<JsonSerializationException>(() => incomplete.ToObject<NativeType17ObjectRecord>(), property.Name);
            }
            Assert.That(json.Property("RootTime"), Is.Null);
            Assert.That(json.Property("RandomSeed"), Is.Null);
            Assert.That(json.Property("PendingActions"), Is.Null);
            Assert.That(json.ToObject<NativeType17ObjectRecord>(), Is.EqualTo(Record()));
        }
    }
}
