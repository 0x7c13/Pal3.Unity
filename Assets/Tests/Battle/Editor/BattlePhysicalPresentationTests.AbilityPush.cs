// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Battle;
    using NUnit.Framework;

    public sealed partial class BattlePhysicalPresentationTests
    {
        [TestCase("PAL3", BattleAbilityStageKind.Magic)]
        [TestCase("PAL3A", BattleAbilityStageKind.Magic)]
        [TestCase("PAL3A", BattleAbilityStageKind.ElementWheel)]
        [TestCase("PAL3", BattleAbilityStageKind.Skill)]
        [TestCase("PAL3A", BattleAbilityStageKind.Skill)]
        [TestCase("PAL3", BattleAbilityStageKind.Item)]
        [TestCase("PAL3A", BattleAbilityStageKind.Item)]
        public void StartedMagicBodyIsDiscardedOnHurtWhileSkillBodyRestarts(string variant, BattleAbilityStageKind kind)
        {
            var effects = new Effects();
            BattleSession session = Session(variant, out Catalog catalog, skill: true, effects: effects);
            catalog.AbilityKind = kind;
            catalog.AbilityWorkSeconds = .6f;
            bool magic = kind is BattleAbilityStageKind.Magic or BattleAbilityStageKind.ElementWheel;
            catalog.AbilityEffectGroup = 7;
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4201)), Is.True);
            Steps(session, 10);
            Assert.That(Snapshot(session, "A").NativeAnimationClip, Is.EqualTo("skill-long"));
            Invoke(session, "PushBodyBlock", Actor(session, "A"), false);
            bool hurt = false;
            bool restarted = false;
            for (int step = 0; step < 500 && Snapshot(session, "A").ActionId != 0; step++)
            {
                Steps(session, 1);
                string clip = Snapshot(session, "A").NativeAnimationClip;
                if (clip == "Hurt")
                    hurt = true;
                else if (hurt && clip == "skill-long")
                    restarted = true;
            }
            Assert.That(hurt, Is.True);
            Assert.That(restarted, Is.EqualTo(!magic));
            Assert.That(Snapshot(session, "A").ActionId, Is.Zero);
            Assert.That(effects.Started.Count(request => request.GroupId == 7), Is.EqualTo(1));
            Assert.That(Snapshot(session, "E").Hp, Is.EqualTo(499));
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void MagicPushedBeforeItsFirstBodyPassStillPlaysOnceAndLaterPushDiscardsIt(string variant)
        {
            var effects = new Effects();
            BattleSession session = Session(variant, out Catalog catalog, skill: true, effects: effects);
            catalog.AbilityKind = BattleAbilityStageKind.Magic;
            catalog.AbilityEffectGroup = 7;
            catalog.AbilityWorkSeconds = .6f;
            effects.OnStart = () => Invoke(session, "PushBodyBlock", Actor(session, "A"), false);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4201)), Is.True);
            bool hurt = false;
            bool played = false;
            for (int step = 0; step < 100 && !played; step++)
            {
                Steps(session, 1);
                string clip = Snapshot(session, "A").NativeAnimationClip;
                hurt |= clip == "Hurt";
                played = hurt && clip == "skill-long";
            }
            Assert.That(hurt && played, Is.True, "A not-yet-started magic task must survive its first pushed hurt.");
            Invoke(session, "PushBodyBlock", Actor(session, "A"), false);
            bool sawSecondHurt = false;
            for (int step = 0; step < 500 && Snapshot(session, "A").ActionId != 0; step++)
            {
                Steps(session, 1);
                string clip = Snapshot(session, "A").NativeAnimationClip;
                if (clip == "Hurt")
                    sawSecondHurt = true;
                else if (sawSecondHurt)
                    Assert.That(clip, Is.Not.EqualTo("skill-long"));
            }
            Assert.That(sawSecondHurt, Is.True);
            Assert.That(Snapshot(session, "A").ActionId, Is.Zero);
            Assert.That(Snapshot(session, "E").Hp, Is.EqualTo(499));
            Assert.That(effects.Started.Count, Is.EqualTo(1));
        }

        private class TimingsOnlyAbilityCatalog : IBattleCatalog, IBattleAbilityTimings
        {
            protected readonly Catalog Inner;

            internal TimingsOnlyAbilityCatalog(Catalog inner) => Inner = inner;

            public AttackTiming Attack(string source, string target) => Inner.Attack(source, target);

            public AttackTiming Ability(string actor, BattleAbilityDefinition ability) => Inner.Ability(actor, ability);

            public int GuardEntry(string actor) => Inner.GuardEntry(actor);

            public int Hurt(string actor) => Inner.Hurt(actor);

            public int SpImpact(string actor) => Inner.SpImpact(actor);

            public int Priority(string actor) => Inner.Priority(actor);

            public int DamageDivisor(string actor) => Inner.DamageDivisor(actor);
        }

        private sealed class BindingOnlyAbilityCatalog : TimingsOnlyAbilityCatalog, IBattleAbilityEffects, IBattleAbilityBodyAnimations
        {
            internal BindingOnlyAbilityCatalog(Catalog inner) : base(inner)
            {
            }

            public BattleAbilityStageProfile AbilityStage(string actor, BattleAbilityDefinition ability) => Inner.AbilityStage(actor, ability);

            public IReadOnlyList<BattleMovementPlan> AbilityMovement(BattleActorSnapshot actor, BattleActorSnapshot target,
                BattleAbilityDefinition ability, BattleDefinitions definitions, bool returning) =>
                Inner.AbilityMovement(actor, target, ability, definitions, returning);

            public BattlePhysicalAnimation AbilityBody(string actor, BattleAbilityDefinition ability) => Inner.AbilityBody(actor, ability);

            public int? AbilityNativeAction(string actor, BattleAbilityDefinition ability) => Inner.AbilityNativeAction(actor, ability);

            public BattlePhysicalAnimation AbilityMovementBody(string actor, BattleAbilityDefinition ability, BattleMovementKind kind, bool returning) =>
                Inner.AbilityMovementBody(actor, ability, kind, returning);
        }

        [TestCase("PAL3", false)]
        [TestCase("PAL3A", false)]
        [TestCase("PAL3", true)]
        [TestCase("PAL3A", true)]
        public void StartedMagicIsDiscardedByTimingsOnlyAndBindingOnlyCatalogs(string variant, bool binding)
        {
            BattleSession template = Session(variant, out Catalog inner, skill: true);
            inner.AbilityKind = BattleAbilityStageKind.Magic;
            var ability = new BattleAbilityDefinition(new BattleAbilityData
            {
                Id = 4201,
                IsMagic = true,
                SuccessRate = 100,
                Range = BattleTargetRange.OpponentSingle,
                Attributes = new[] { new BattleAttributeEffect(0, BattleValueMode.Absolute, -1) }
            });
            var definitions = new BattleDefinitions(variant, inner.Scenario.DataFingerprint, new[] { ability },
                Array.Empty<BattleAbilityDefinition>(), template.Definitions.Actors.Values);
            IBattleCatalog catalog = binding ? new BindingOnlyAbilityCatalog(inner) : new TimingsOnlyAbilityCatalog(inner);
            var session = new BattleSession(new BattleSetup(inner.Scenario), catalog, new Rules(), definitions);
            session.SetAutomatic(BattleSide.Enemy, false);
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 4201)), Is.True);
            object actor = Actor(session, "A");
            object run = null;
            for (int step = 0; step < 1000; step++)
            {
                if (session.WaitingActor is { } waiting)
                    session.Submit(waiting, BattleAction.Defend);
                Steps(session, 1);
                run = actor.GetType().GetField("Run").GetValue(actor);
                if (run != null && (bool)run.GetType().GetField("StageStarted").GetValue(run) &&
                    !(bool)run.GetType().GetField("BodyRestartPending").GetValue(run))
                    break;
            }
            Assert.That(run, Is.Not.Null);
            Invoke(session, "PushBodyBlock", actor, false);
            Assert.That((int)run.GetType().GetField("BodyElapsed").GetValue(run), Is.GreaterThanOrEqualTo(inner.AbilityBodyTicks));
            Assert.That((bool)Invoke(session, "HasActiveOrdinaryAbilityBody", actor), Is.False);
        }
    }
}
