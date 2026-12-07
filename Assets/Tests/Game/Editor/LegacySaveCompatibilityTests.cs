// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using Command.Extensions;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using State;
#if PAL3A
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
#endif

    public sealed class LegacySaveCompatibilityTests
    {
        private static GameSaveSnapshot Snapshot(bool historyKnown) => new()
        {
            City = "q01",
#if PAL3
            Scene = "b",
#elif PAL3A
            Scene = "n04",
            NativeWater53Count = 0,
#endif
            Battle = new SavedBattleProgress(),
            NativeArchiveQueries = historyKnown ? new NativeArchiveQuerySnapshot { MissingScenesKnownAbsent = true } : null,
        };

        [TestCase(false)]
        [TestCase(true)]
        public void MissingPolicySelectsMissingCapabilitiesWithoutReclassifyingKnownHistory(bool historyKnown)
        {
            GameSaveSnapshot saved = Snapshot(historyKnown);
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out LegacySaveCompatibility policy), Is.True);
            LegacySaveCompatibility expected = historyKnown ? LegacySaveCompatibility.None : LegacySaveCompatibility.SceneQueryCheckpoint;
#if PAL3A
            if (!historyKnown)
                expected |= LegacySaveCompatibility.GhostAuthoredInitial;
#endif
            Assert.That(policy, Is.EqualTo(expected));
            Assert.That(saved.Compatibility, Is.Null, "Inspecting a snapshot cannot install or publish the selected policy.");
        }

        [Test]
        public void ExplicitContinuationPolicySurvivesResaveWithAPartiallyQualifiedLedger()
        {
            GameSaveSnapshot saved = Snapshot(historyKnown: false);
#if PAL3A
            saved.NativeWater53Count = null;
#endif
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out LegacySaveCompatibility selected), Is.True);
            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(null);
            ledger.Publish("q01", "known", Array.Empty<NativeArchiveQueryRecord>());
            saved.NativeArchiveQueries = ledger.Capture();
            saved.Compatibility = selected;
            GameSaveSnapshot restored = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(saved));
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(restored, out LegacySaveCompatibility after), Is.True);
            Assert.That(after, Is.EqualTo(selected), "A non-null resaved ledger does not recover missing earlier history.");
            ledger.Restore(restored.NativeArchiveQueries);
            Assert.That(ledger.Lookup("q01", "known", 7).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
            Assert.That(ledger.Lookup("q01", "unknown", 7).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
#if PAL3A
            Assert.That(restored.NativeWater53Count, Is.Null);
#endif
        }

        [TestCase(-1)]
        [TestCase(8)]
        [TestCase(16)]
#if PAL3
        [TestCase(2)]
        [TestCase(4)]
#endif
        public void UnknownOrForeignCapabilityBitsCannotAuthorizeAContinuation(int bits)
        {
            GameSaveSnapshot saved = Snapshot(historyKnown: true);
            saved.Compatibility = (LegacySaveCompatibility)bits;
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out _), Is.False);
            using var state = new SceneStateManager();
            Assert.Throws<ArgumentOutOfRangeException>(() => state.RestoreCompatibility((LegacySaveCompatibility)bits));
            Assert.That(state.Compatibility, Is.EqualTo(LegacySaveCompatibility.None));
        }

        [Test]
        public void ExplicitNoneDoesNotAuthorizeAnUnknownQueryFallback()
        {
            GameSaveSnapshot saved = Snapshot(historyKnown: false);
            saved.Compatibility = LegacySaveCompatibility.None;
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out LegacySaveCompatibility selected), Is.True);
            Assert.That(selected, Is.EqualTo(LegacySaveCompatibility.None));
            var ledger = new NativeArchiveQueryLedger();
            ledger.Restore(saved.NativeArchiveQueries);
            Assert.Throws<NotSupportedException>(() => NativeArchiveQueryValues.ReadSwitch(ledger, "q01", "unknown", 7));
        }

#if PAL3A
        [Test]
        public void KnownCounterAndQueryOnlyWaterSelectCheckpointSourceWithoutLegacyMotion()
        {
            GameSaveSnapshot saved = Snapshot(historyKnown: true);
            saved.NativeWater53Count = 37;
            saved.NativeArchiveQueries.Scenes.Add(new NativeArchiveQueryScene
            {
                City = "m17",
                Room = "2",
                Records = new List<NativeArchiveQueryRecord>
                {
                    new() { Id = 3, Type = 53, Switch = 7 },
                },
            });
            saved.World.Add(new SavedSceneObject
            {
                City = "m17",
                Scene = "2",
                Id = 3,
                State = new SceneObjectStateOverride { IsActivated = false },
            });
            Assert.That(saved.NativeArchiveQueries.IsValid(), Is.True);
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out LegacySaveCompatibility selected), Is.True);
            Assert.That(selected, Is.EqualTo(LegacySaveCompatibility.SceneQueryCheckpoint));
            Assert.That((selected & LegacySaveCompatibility.WaterCheckpoint), Is.EqualTo(LegacySaveCompatibility.None));
            Assert.That(saved.NativeWater53Count, Is.EqualTo(37));
            saved.Compatibility = LegacySaveCompatibility.None;
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out selected), Is.True);
            Assert.That(selected, Is.EqualTo(LegacySaveCompatibility.None), "An explicit new native policy cannot be silently downgraded.");
            var native = new NativeArchiveQueryLedger();
            native.Restore(saved.NativeArchiveQueries);
            Assert.Throws<NotSupportedException>(() => NativeWaterArchiveValues.Read(native,
                new ScnSceneInfo { CityName = "m17", SceneName = "2" }, 3));
        }

        [Test]
        public void MissingWaterCounterNeedsExplicitOldModeAndStaysUnknown()
        {
            GameSaveSnapshot saved = Snapshot(historyKnown: true);
            saved.NativeWater53Count = null;
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out LegacySaveCompatibility selected), Is.True);
            Assert.That(selected, Is.EqualTo(LegacySaveCompatibility.WaterCheckpoint));
            saved.Compatibility = LegacySaveCompatibility.None;
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out _), Is.False);
            var process = new NativeSceneCounterState();
            process.Restore(saved.NativeWater53Count);
            Assert.That(process.Value, Is.Null);
            Assert.Throws<NotSupportedException>(() => process.RequireValue());
        }

        [TestCase(int.MinValue)]
        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(int.MaxValue)]
        public void KnownSignedCounterCannotBeIgnoredByAnOldWaterPolicy(int count)
        {
            GameSaveSnapshot saved = Snapshot(historyKnown: true);
            saved.NativeWater53Count = count;
            saved.Compatibility = LegacySaveCompatibility.WaterCheckpoint;
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out _), Is.False);
            saved.Compatibility = LegacySaveCompatibility.None;
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out _), Is.True);
            Assert.That(saved.NativeWater53Count, Is.EqualTo(count));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RawWaterChildrenCannotBorrowLegacyPermissionWhenTheirCounterIsMissing(bool archiveChild)
        {
            var raw = new NativeSceneObjectRecord
            {
                Info = new ScnObjectInfo
                {
                    Id = 3,
                    Type = (SceneObjectType)53,
                    InitActive = 1,
                    Times = 255,
                    Name = "_c.pol",
                    FailedMessage = string.Empty,
                    DependentSceneName = string.Empty,
                    SfxName = "wg021",
                    Parameters = new[] { -4, 20, 0, 0, 0, 0 },
                    RawParameters = new[] { -4f, 20f, 0f, 0f, 0f, 0f },
                    Reserved = new uint[44],
                    Path = new ScnPath { GameBoxWaypoints = new GameBoxVector3[16] },
                },
                SubObject = new byte[36],
            };
            Assert.That(raw.IsValid(), Is.True);
            GameSaveSnapshot saved = Snapshot(historyKnown: true);
            if (archiveChild)
            {
                saved.NativeArchiveQueries.Scenes.Add(new NativeArchiveQueryScene
                {
                    City = "m17",
                    Room = "2",
                    Records = new List<NativeArchiveQueryRecord>
                    {
                        new() { Id = 3, Type = 53, RuntimeRecord = raw },
                    },
                });
                Assert.That(saved.NativeArchiveQueries.IsValid(), Is.True);
            }
            else
            {
                saved.World.Add(new SavedSceneObject
                {
                    City = "m17",
                    Scene = "2",
                    Id = 3,
                    State = new SceneObjectStateOverride { NativeWaterRecord = raw },
                });
            }
            saved.Compatibility = LegacySaveCompatibility.None;
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out _), Is.True, "Known counter is the native positive control.");
            saved.NativeWater53Count = null;
            saved.Compatibility = LegacySaveCompatibility.WaterCheckpoint;
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out _), Is.False);
            saved.Compatibility = null;
            Assert.That(LegacySaveCompatibilityPolicy.TrySelect(saved, out _), Is.False, "Missing policy cannot legitimize a broken new raw bundle.");
        }

        [Test]
        public void ResetClearsStoryFallbackButPreservesAnUnknownProcessAndItsWaterMode()
        {
            using var states = new SceneStateManager();
            states.RestoreCompatibility(LegacySaveCompatibility.SceneQueryCheckpoint |
                LegacySaveCompatibility.WaterCheckpoint | LegacySaveCompatibility.GhostAuthoredInitial);
            states.NativeWater53.Restore(null);
            states.NativeArchiveQueries.Restore(null);
            states.Execute(new ResetGameStateCommand());
            Assert.That(states.NativeWater53.Value, Is.Null);
            Assert.That(states.Compatibility, Is.EqualTo(LegacySaveCompatibility.WaterCheckpoint));
            Assert.That(states.NativeArchiveQueries.Capture().MissingScenesKnownAbsent, Is.True,
                "A fresh story ledger is distinct from the retained original process counter.");
            states.RestoreCompatibility(LegacySaveCompatibility.None);
            states.NativeWater53.Restore(37);
            states.Execute(new ResetGameStateCommand());
            Assert.That(states.Compatibility, Is.EqualTo(LegacySaveCompatibility.None));
            Assert.That(states.NativeWater53.Value, Is.EqualTo(37));
        }

        [Test]
        public void CompletionWhitelistDoesNotCarryCompatibilityOrPublishProcessHistory()
        {
            using var states = new SceneStateManager();
            states.NativeWater53.Restore(7);
            states.RestoreCompatibility(LegacySaveCompatibility.None);
            GameSaveSnapshot saved = Snapshot(historyKnown: false);
            saved.NativeWater53Count = null;
            saved.Compatibility = LegacySaveCompatibility.SceneQueryCheckpoint |
                LegacySaveCompatibility.WaterCheckpoint | LegacySaveCompatibility.GhostAuthoredInitial;
            saved.Money = 123;
            NewGameInheritance inherited = NewGameInheritance.FromSnapshot(saved);
            Assert.That(inherited.IsValid(), Is.True);
            Assert.That(inherited.Money, Is.EqualTo(123));
            Assert.That(JObject.FromObject(inherited).Property(nameof(GameSaveSnapshot.Compatibility)), Is.Null);
            Assert.That(states.Compatibility, Is.EqualTo(LegacySaveCompatibility.None));
            Assert.That(states.NativeWater53.Value, Is.EqualTo(7));
        }
#endif
    }
}
