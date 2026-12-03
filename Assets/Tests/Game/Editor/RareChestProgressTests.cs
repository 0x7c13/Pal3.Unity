// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Engine.Services;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene.SceneObjects;

    public sealed class RareChestProgressTests
    {
        [Test]
        public void AwardKeepsTheNativeDelayAndAppliesGrowthOnlyOnce()
        {
            using var progress = Create();
            int[] before = progress.GetMaximumAttributes(0);
            Damage(progress);
            var award = progress.AwardRareChestExperience(0);
            Assert.That(award.Level, Is.EqualTo(2));
            Assert.That(progress.GetLevel(0), Is.EqualTo(2));
            Assert.That(progress.GetMaximumAttributes(0), Is.EqualTo(before));
            Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(progress.GetSkills(0), Is.Empty);

            Assert.That(progress.ApplyRareChestLevel(award.PendingLevel), Is.EqualTo(new[] { 4101 }));
            Assert.That(progress.GetMaximumAttributes(0), Is.EqualTo(progress.GetBaseAttributes(0, 2)));
            Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(progress.GetMaximumAttributes(0).Take(3)));
            Damage(progress);
            Assert.That(progress.ApplyRareChestLevel(award.PendingLevel), Is.Empty);
            Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(new[] { 1, 2, 3 }), "A retired callback cannot heal damage again.");
        }

        [Test]
        public void SnapshotCompletesCommittedGrowthBeforeSerializingAndOldCallbackCannotReapplyIt()
        {
            using var progress = Create();
            Damage(progress);
            var award = progress.AwardRareChestExperience(0);
            var saved = JsonConvert.DeserializeObject<Dictionary<int, PlayerProgressManager.ActorProgress>>(
                JsonConvert.SerializeObject(progress.CaptureProgress()));
            Assert.That(saved[0].Level, Is.EqualTo(2));
            Assert.That(saved[0].SkillUses.Keys, Does.Contain(4101));
            Assert.That(saved[0].AttributeOverrides.Take(3), Is.All.Null);
            Assert.That(progress.IsValidProgress(0, saved[0]), Is.True);
            progress.Execute(new ResetGameStateCommand());
            progress.RestoreProgress(saved);
            Assert.That(progress.GetSkills(0).Select(skill => skill.Id), Does.Contain(4101));
            Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(progress.GetMaximumAttributes(0).Take(3)));
            Damage(progress);
            Assert.That(progress.ApplyRareChestLevel(award.PendingLevel), Is.Empty);
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RestoringOrResettingRetiresOldAwardsEvenWhenANewAwardHasTheSameActorAndLevel(bool reset)
        {
            using var progress = Create();
            progress.GetLevel(0);
            var initial = progress.CaptureProgress();
            var oldAward = progress.AwardRareChestExperience(0);
            if (reset)
                progress.Execute(new ResetGameStateCommand());
            else
                progress.RestoreProgress(initial);
            Damage(progress);
            var newAward = progress.AwardRareChestExperience(0);
            Assert.That(newAward.Level, Is.EqualTo(oldAward.Level));
            Assert.That(progress.ApplyRareChestLevel(oldAward.PendingLevel), Is.Empty);
            Assert.That(progress.GetSkills(0), Is.Empty);
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(1));
            Assert.That(progress.ApplyRareChestLevel(newAward.PendingLevel), Is.EqualTo(new[] { 4101 }));
        }

        [Test]
        public void AnOlderOverlappingAwardCannotDemoteOrConsumeTheLatestAward()
        {
            using var progress = Create();
            Damage(progress);
            var first = progress.AwardRareChestExperience(0);
            var second = progress.AwardRareChestExperience(0);
            Assert.That(first.Level, Is.EqualTo(2));
            Assert.That(second.Level, Is.EqualTo(4));
            Assert.That(progress.ApplyRareChestLevel(first.PendingLevel), Is.Empty);
            Assert.That(progress.GetLevel(0), Is.EqualTo(4));
            Assert.That(progress.GetSkills(0), Is.Empty);
            Assert.That(progress.ApplyRareChestLevel(second.PendingLevel), Is.EquivalentTo(new[] { 4101, 4102 }));
            Assert.That(progress.GetLevel(0), Is.EqualTo(4));
        }

        [TestCase(100, int.MaxValue)]
        [TestCase(100, 960400)]
        [TestCase(99, int.MaxValue)]
        [TestCase(50, 0)]
        public void ExperienceSaturatesAndNeverDemotesExistingLevels(int level, int experience)
        {
            using var progress = Create(Enumerable.Range(0, 100)
                .Select(value => Math.Max(0, value - 1) * Math.Max(0, value - 1) * 100).ToArray());
            var actor = progress.CreateInitialProgress(0);
            actor.Level = level;
            actor.Experience = experience;
            progress.RestoreProgress(new Dictionary<int, PlayerProgressManager.ActorProgress> { [0] = actor });
            var award = progress.AwardRareChestExperience(0);
            Assert.That(award.Level, Is.GreaterThanOrEqualTo(level));
            Assert.That(progress.GetExperience(0), Is.EqualTo((int)Math.Min(int.MaxValue, (long)experience + level * 50)));
            Assert.That(progress.IsValidProgress(0, progress.CaptureProgress()[0]), Is.True);
            Assert.That(award.PendingLevel, Is.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SceneCancellationCompletesOnlyItsOwnStillPendingAward(bool superseded)
        {
            using var progress = Create();
            using var registration = new ProgressRegistration(progress);
            Damage(progress);
            var first = progress.AwardRareChestExperience(0);
            var chest = new RareChestObject(new ScnObjectInfo
            {
                Id = 63,
                Name = "wz02_1.cvd",
                Type = (SceneObjectType)26,
                Parameters = new int[6],
                RawParameters = new float[6],
                Reserved = new uint[44],
                Path = new ScnPath { NumberOfWaypoints = 1, GameBoxWaypoints = new GameBoxVector3[16] },
            }, new ScnSceneInfo());
            typeof(SceneObject).GetField("_nativeChestPendingLevel", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(chest, first.PendingLevel);
            typeof(SceneObject).GetField("_nativeChestLevelQueued", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(chest, true);
            var latest = superseded ? progress.AwardRareChestExperience(0) : first;
            chest.CancelNativeChestActions();
            if (superseded)
            {
                Assert.That(progress.GetSkills(0), Is.Empty, "Disposing an old chest must not consume a different chest's newer award.");
                Assert.That(progress.ApplyRareChestLevel(latest.PendingLevel), Is.EquivalentTo(new[] { 4101, 4102 }));
            }
            else
            {
                Assert.That(progress.GetSkills(0).Select(skill => skill.Id), Does.Contain(4101));
                Assert.That(progress.GetCurrentAttributes(0).Take(3), Is.EqualTo(progress.GetMaximumAttributes(0).Take(3)));
            }
            Damage(progress);
            chest.CancelNativeChestActions();
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(1));
        }

        private static void Damage(PlayerProgressManager progress)
        {
            for (int index = 0; index < 3; index++)
                progress.Execute(new ActorSetAttributeValueCommand(0, index, index + 1));
        }

        private static PlayerProgressManager Create(int[] thresholds = null) => new(
            new Dictionary<int, CombatActorInfo>
            {
                [ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)0]] = new()
                {
                    Level = 1,
                    AttributeValues = new Dictionary<ActorAttributeType, int>
                    {
                        [ActorAttributeType.Hp] = 100,
                        [ActorAttributeType.Sp] = 100,
                        [ActorAttributeType.Mp] = 100,
                    },
                },
            }, new Dictionary<int, GameItemInfo>(), null, skills: new Dictionary<int, SkillInfo>
            {
                [4101] = new()
                {
                    Name = "Level two technique",
                    Type = SkillType.Technique,
                    LearningActorLevel = 2,
                    ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 },
                },
                [4102] = new()
                {
                    Name = "Level four technique",
                    Type = SkillType.Technique,
                    LearningActorLevel = 4,
                    ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 },
                },
            }, experienceThresholds: thresholds ?? Enumerable.Range(0, 100).Select(level => Math.Max(0, level - 1) * 50).ToArray());

        private sealed class ProgressRegistration : IDisposable
        {
            private readonly PlayerProgressManager _previous;

            internal ProgressRegistration(PlayerProgressManager progress)
            {
                _previous = ServiceLocator.Instance.GetAllRegisteredServices().OfType<PlayerProgressManager>().FirstOrDefault();
                if (_previous != null)
                    ServiceLocator.Instance.Unregister<PlayerProgressManager>();
                ServiceLocator.Instance.Register(progress);
            }

            public void Dispose()
            {
                ServiceLocator.Instance.Unregister<PlayerProgressManager>();
                if (_previous != null)
                    ServiceLocator.Instance.Register(_previous);
            }
        }
    }
}
#endif
