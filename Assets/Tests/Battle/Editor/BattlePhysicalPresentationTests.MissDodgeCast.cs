// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System.Linq;
    using Battle;
    using NUnit.Framework;

    public sealed partial class BattlePhysicalPresentationTests
    {
        private static BattleSession MissCastSession(string variant, Effects effects, int level, out Catalog catalog)
        {
            BattleSession template = Session(variant, out catalog, skill: true, configure: scenario =>
            {
                BattleParticipant caster = scenario.Participants.Single(actor => actor.InstanceId == "A");
                caster.Skills[0].Level = level;
                caster.Vitals[2] = 50;
                // The real physical resolver uses (target.Speed-source.Speed)*5.
                // A 20-point difference guarantees an enemy MISS without stubbing it.
                caster.Attributes[5] = 23;
            });
            catalog.AbilityKind = BattleAbilityStageKind.Magic;
            catalog.AbilityEffectGroup = 7;
            catalog.AbilityWorkSeconds = .6f;
            var ability = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 4201,
                IsMagic = true,
                SuccessRate = 100,
                Range = BattleTargetRange.OpponentSingle,
                Costs = new[] { new BattleCost(2, BattleValueMode.Absolute, 10) },
                Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, -1) },
            });
            var definitions = new BattleDefinitions(variant, catalog.Scenario.DataFingerprint, new[] { ability },
                System.Array.Empty<BattleAbilityDefinition>(), template.Definitions.Actors.Values);
            var session = new BattleSession(new BattleSetup(catalog.Scenario), catalog,
                new Rules { GaugeIncrement = 40 }, definitions, effects);
            session.SetAutomatic(BattleSide.Enemy, false);
            return session;
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void EnemyPhysicalMissDiscardsStartedMagicWithoutRepeatingEffectOrCost(string variant)
        {
            var effects = new Effects();
            BattleSession session = MissCastSession(variant, effects, 4, out _);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4201)), Is.True);
            Steps(session, 40);
            Assert.That(Snapshot(session, "A").NativeAnimationClip, Is.EqualTo("skill-long"));
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            bool dodged = false;
            for (int step = 0; step < 1000 && Snapshot(session, "A").ActionId != 0; step++)
            {
                Steps(session, 1);
                string clip = Snapshot(session, "A").NativeAnimationClip;
                if (clip == "Dodging")
                    dodged = true;
                else if (dodged)
                    Assert.That(clip, Is.Not.EqualTo("skill-long"), "Started magic must not replay after an actual enemy MISS.");
            }
            Assert.That(dodged, Is.True);
            Assert.That(session.Events.Any(e => e.Kind == BattleEventKind.Miss && e.Source == "E" && e.Target == "A" && e.Dodged), Is.True);
            Assert.That(Snapshot(session, "A").ActionId, Is.Zero);
            AssertMissCastSettledOnce(session, effects);
            Steps(session, 20);
            Assert.That(Snapshot(session, "A").Gauge, Is.Positive, "The action must release its ATB ownership.");
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void EnemyPhysicalMissKeepsCastGaugeAndResumesChantBeforeOneRelease(string variant)
        {
            var effects = new Effects();
            BattleSession session = MissCastSession(variant, effects, 1, out _);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4201)), Is.True);
            Steps(session, 3);
            Assert.That(Snapshot(session, "A").Pose, Is.EqualTo(BattlePose.Casting));
            int before = Snapshot(session, "A").CastGauge;
            Assert.That(session.Submit(new BattleCommand("E", BattleAction.Attack, "A")), Is.True);
            bool dodged = false;
            bool resumedChant = false;
            for (int step = 0; step < 1000 && Snapshot(session, "A").ActionId != 0; step++)
            {
                Steps(session, 1);
                BattleActorSnapshot actor = Snapshot(session, "A");
                dodged |= actor.Pose == BattlePose.Dodging;
                resumedChant |= dodged && actor.Pose == BattlePose.Casting;
                if (effects.Started.Count == 0)
                    Assert.That(actor.CastGauge, Is.GreaterThanOrEqualTo(before), "MISS must not reset the second gauge.");
            }
            Assert.That(dodged && resumedChant, Is.True);
            Assert.That(session.Events.Any(e => e.Kind == BattleEventKind.Miss && e.Source == "E" && e.Dodged), Is.True);
            Assert.That(Snapshot(session, "A").ActionId, Is.Zero);
            AssertMissCastSettledOnce(session, effects);
        }

        [Test]
        public void Pal3MagicDodgedBeforeItsFirstBodyPassPlaysOnceThenLaterDodgeDiscardsIt()
        {
            var effects = new Effects();
            BattleSession session = MissCastSession("PAL3", effects, 4, out _);
            effects.OnStart = () => Invoke(session, "PushBodyBlock", Actor(session, "A"), true);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4201)), Is.True);
            bool dodged = false;
            bool played = false;
            for (int step = 0; step < 100 && !played; step++)
            {
                Steps(session, 1);
                string clip = Snapshot(session, "A").NativeAnimationClip;
                dodged |= clip == "Dodging";
                played = dodged && clip == "skill-long";
            }
            Assert.That(dodged && played, Is.True, "PAL3's unstarted magic body survives a first-pass dodge.");
            Invoke(session, "PushBodyBlock", Actor(session, "A"), true);
            bool secondDodge = false;
            for (int step = 0; step < 1000 && Snapshot(session, "A").ActionId != 0; step++)
            {
                Steps(session, 1);
                string clip = Snapshot(session, "A").NativeAnimationClip;
                if (clip == "Dodging")
                    secondDodge = true;
                else if (secondDodge)
                    Assert.That(clip, Is.Not.EqualTo("skill-long"));
            }
            Assert.That(secondDodge, Is.True);
            Assert.That(Snapshot(session, "A").ActionId, Is.Zero);
            AssertMissCastSettledOnce(session, effects);
        }

        private static void AssertMissCastSettledOnce(BattleSession session, Effects effects)
        {
            Assert.That(effects.Started.Count(request => request.GroupId == 7), Is.EqualTo(1));
            Assert.That(Snapshot(session, "E").Hp, Is.EqualTo(499));
            Assert.That(Snapshot(session, "A").Hp, Is.EqualTo(500));
            Assert.That(Snapshot(session, "A").Mp, Is.EqualTo(40));
        }
    }
}
