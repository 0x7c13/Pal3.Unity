// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class GhostPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteProducerContactUsesPostDamagePlayerHealthAfterRecoveryAdmission()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            var cases = new[]
            {
                (Name: "Boss survives contact", PlayerHp: 100, BossHp: 100, Protected: false, Normal: false, Admitted: true, Shows: 1),
                (Name: "Player killed by contact", PlayerHp: 12, BossHp: 100, Protected: false, Normal: false, Admitted: true, Shows: 0),
                (Name: "BossHP is not this predicate", PlayerHp: 100, BossHp: 0, Protected: false, Normal: false, Admitted: true, Shows: 1),
                (Name: "Protected rejects before Hurt", PlayerHp: 100, BossHp: 100, Protected: true, Normal: false, Admitted: false, Shows: 0),
                (Name: "Ordinary actor never gets this EM11", PlayerHp: 100, BossHp: 100, Protected: false, Normal: true, Admitted: true, Shows: 0),
            };
            foreach (var test in cases)
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                yield return GhostPropsStart(round);
                object ghost = test.Normal ? GhostRecoveryNormal(round) : GhostEmoteBoss(round);
                var recovery = (GhostHuntRecovery)Field(round, "_recovery");
                var actor = GhostRecoveryActor(ghost);
                Assert.That(actor.Busy, Is.False);
                Assert.That(recovery.GameOver, Is.False);
                GhostMechanicsSet(round, "_hp", test.PlayerHp);
                GhostMechanicsSet(round, "_bossHp", test.BossHp);
                recovery.Player.Protected = test.Protected;
                var player = GhostRecoveryPlayer(round);
                player.SetAction("c01", restart: true);
                if (!test.Normal)
                    GhostRecoveryModel(ghost).SetAction("c02", restart: true);
                int shows = 0;
                Action<string> previous = GhostScreen(round).Context.PlaySound;
                GhostScreen(round).Context.PlaySound = name =>
                {
                    if (name != "we05")
                    {
                        return;
                    }
                    shows++;
                    // This observes the real owner's sound dispatch, not a
                    // replacement _nativeBossEmote callback or fake UI slot.
                    Assert.That(test.Normal, Is.False, test.Name);
                    Assert.That((int)Field(round, "_hp"), Is.EqualTo(88), test.Name);
                    Assert.That(player.Action, Is.EqualTo("z05"), test.Name);
                    Assert.That(recovery.Player.HurtRemaining, Is.GreaterThan(0), test.Name);
                    Assert.That(recovery.Boss.State, Is.EqualTo(1), test.Name);
                    Assert.That(actor.Busy, Is.True, test.Name);
                    Assert.That(recovery.Player.Protected, Is.True, test.Name);
                    Assert.That(GhostRecoveryModel(ghost).Action, Is.EqualTo("c01"), test.Name);
                };
                try
                {
                    // Controlled call of the actual owning Round handler.
                    // No claim that legacy/natural AI reached a contact.
                    bool admitted = (bool)Call(round, "TryGhostPlayerContact", ghost);
                    Assert.That(admitted, Is.EqualTo(test.Admitted), test.Name);
                    Assert.That(shows, Is.EqualTo(test.Shows), test.Name);
                    Assert.That(GhostEmoteSlots(GhostEmoteOwner(round)).Cast<object>().Count(GhostEmoteVisible),
                        Is.EqualTo(test.Shows), test.Name);
                    Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(test.BossHp), test.Name);
                    if (!test.Admitted)
                    {
                        Assert.That((int)Field(round, "_hp"), Is.EqualTo(test.PlayerHp), test.Name);
                        Assert.That(player.Action, Is.EqualTo("c01"), test.Name);
                        Assert.That(actor.Busy, Is.False, test.Name);
                    }
                    else if (!test.Normal)
                    {
                        Assert.That((int)Field(round, "_hp"), Is.EqualTo(Math.Max(0, test.PlayerHp - 12)), test.Name);
                        Assert.That(actor.Busy, Is.True, test.Name);
                        Assert.That(recovery.Player.Protected, Is.True, test.Name);
                    }
                    else
                    {
                        Assert.That((int)Field(round, "_hp"), Is.LessThan(test.PlayerHp), test.Name);
                        Assert.That(actor.Busy, Is.True, test.Name);
                        Assert.That(actor.Phase, Is.EqualTo(1), test.Name);
                        Assert.That(recovery.Player.Protected, Is.False, test.Name);
                    }
                }
                finally
                {
                    GhostScreen(round).Context.PlaySound = previous;
                    // Restore controlled zero HP before any next outcome tick.
                    GhostMechanicsSet(round, "_hp", 5000);
                    GhostMechanicsSet(round, "_bossHp", 5000);
                    recovery.Player.Protected = false;
                    GhostScreen(round).Dispose();
                }
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteProducerDirectTrapUsesPostDamageBossHealthAndNeverTheAreaBranch()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            var cases = new[]
            {
                (Name: "Boss survives", PlayerHp: 100, BossHp: 100, GameOver: false, Normal: false, Direct: true, Shows: 1),
                (Name: "Boss killed", PlayerHp: 100, BossHp: 15, GameOver: false, Normal: false, Direct: true, Shows: 0),
                (Name: "No universal playerHP guard", PlayerHp: 0, BossHp: 100, GameOver: false, Normal: false, Direct: true, Shows: 1),
                (Name: "Already-zero BossHP", PlayerHp: 100, BossHp: 0, GameOver: false, Normal: false, Direct: true, Shows: 0),
                (Name: "GameOver rejects", PlayerHp: 100, BossHp: 100, GameOver: true, Normal: false, Direct: true, Shows: 0),
                (Name: "Ordinary direct actor", PlayerHp: 100, BossHp: 100, GameOver: false, Normal: true, Direct: true, Shows: 0),
                (Name: "Area has no new EM11", PlayerHp: 100, BossHp: 100, GameOver: false, Normal: false, Direct: false, Shows: 0),
            };
            foreach (var test in cases)
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                yield return GhostPropsStart(round);
                object ghost = test.Normal ? GhostRecoveryNormal(round) : GhostEmoteBoss(round);
                var recovery = (GhostHuntRecovery)Field(round, "_recovery");
                var actor = GhostRecoveryActor(ghost);
                Assert.That(actor.Busy, Is.False);
                Assert.That(actor.DirectTrapFlag, Is.False);
                recovery.GameOver = test.GameOver;
                GhostMechanicsSet(round, "_hp", test.PlayerHp);
                GhostMechanicsSet(round, "_bossHp", test.BossHp);
                GhostMechanicsSet(round, "_lastHit", -10f); // independent non-chain15 vector
                int expectedBoss = test.GameOver || test.Normal ? test.BossHp : Math.Max(0, test.BossHp - 15);
                if (!test.Normal)
                    GhostRecoveryModel(ghost).SetAction("c02", restart: true);
                int shows = 0;
                Action<string> previous = GhostScreen(round).Context.PlaySound;
                GhostScreen(round).Context.PlaySound = name =>
                {
                    if (name != "we05")
                    {
                        return;
                    }
                    shows++;
                    Assert.That(test.Direct && !test.Normal && !test.GameOver, Is.True, test.Name);
                    Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(expectedBoss), test.Name);
                    Assert.That(expectedBoss, Is.GreaterThan(0), test.Name);
                    Assert.That(actor.Busy, Is.True, test.Name);
                    Assert.That(actor.DirectTrapFlag, Is.True, test.Name);
                    Assert.That(recovery.Boss.State, Is.EqualTo(1), test.Name);
                    Assert.That(GhostRecoveryModel(ghost).Action, Is.EqualTo("c01"), test.Name);
                };
                try
                {
                    // Synchronous controlled owner-handler vector. HP0 is
                    // restored before E; do not label this a natural loss chain.
                    Call(round, "Hit", ghost, 15, test.Direct);
                    Assert.That(shows, Is.EqualTo(test.Shows), test.Name);
                    Assert.That(GhostEmoteSlots(GhostEmoteOwner(round)).Cast<object>().Count(GhostEmoteVisible),
                        Is.EqualTo(test.Shows), test.Name);
                    Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(expectedBoss), test.Name);
                    Assert.That((int)Field(round, "_hp"), Is.EqualTo(test.PlayerHp), test.Name);
                    Assert.That(actor.Busy, Is.EqualTo(!test.GameOver || !test.Direct), test.Name);
                    Assert.That(actor.DirectTrapFlag, Is.EqualTo(test.Direct && !test.GameOver), test.Name);
                }
                finally
                {
                    GhostScreen(round).Context.PlaySound = previous;
                    GhostMechanicsSet(round, "_hp", 5000);
                    GhostMechanicsSet(round, "_bossHp", 5000);
                    recovery.GameOver = false;
                    GhostScreen(round).Dispose();
                }
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteProducerPurchasedSpikeTriggersItsRealDirectHitBeforeRequestingTheBossEmote()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 point = GhostMechanicsFreePoint(round);
            yield return GhostMechanicsBuy(round, 4, point);
            object trap = GhostMechanicsList(round, "_traps")[0];
            yield return null;
            GhostFixtureStartAndPark(round, point);
            object boss = GhostEmoteBoss(round);
            GhostMechanicsPutBossOnTrap(round, trap); // actual owner predicate, no extra spike OBB
            yield return TitleGhostFrame(round);
            Assert.That((bool)Field(trap, "Busy"), Is.True);
            Assert.That((bool)Field(trap, "Started"), Is.False);
            Assert.That(Field(trap, "Context"), Is.SameAs(boss));
            int before = (int)Field(round, "_bossHp");
            GhostRecoveryModel(boss).SetAction("c02", restart: true);
            var actor = GhostRecoveryActor(boss);
            int shows = 0;
            Action<string> previous = GhostScreen(round).Context.PlaySound;
            GhostScreen(round).Context.PlaySound = name =>
            {
                if (name != "we05")
                {
                    return;
                }
                shows++;
                Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(before - 15));
                Assert.That(actor.Busy, Is.True);
                Assert.That(actor.DirectTrapFlag, Is.True);
                Assert.That(GhostRecoveryModel(boss).Action, Is.EqualTo("c01"));
            };
            try
            {
                yield return TitleGhostFrame(round); // actual next H action, not Call(Hit) or QueueTrap
                Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(before - 15));
                Assert.That(shows, Is.EqualTo(1));
                Assert.That(GhostEmoteSlots(GhostEmoteOwner(round)).Cast<object>().Any(GhostEmoteVisible), Is.True);
                Assert.That((bool)Field(trap, "Started"), Is.True);
                yield return TitleGhostFrame(round);
                Assert.That(shows, Is.EqualTo(1), "The same active spike must not deliver twice.");
            }
            finally
            {
                GhostScreen(round).Context.PlaySound = previous;
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteProducerCapturedCallbackCannotPublishFromThePreviousBossAfterBeginOrRebind()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Assert.That(Field(round, "_nativeBossEmote"), Is.Null, "Editing templates are not bound publishers.");
            yield return GhostPropsStart(round);
            object oldBoss = GhostEmoteBoss(round);
            var old = (Delegate)Field(round, "_nativeBossEmote");
            Assert.That(old, Is.Not.Null);
            int shows = 0;
            Action<string> previous = GhostScreen(round).Context.PlaySound;
            GhostScreen(round).Context.PlaySound = name =>
            {
                if (name == "we05")
                {
                    shows++;
                }
            };
            try
            {
                Call(round, "Begin", 1);
                Assert.That(Field(round, "_nativeBossEmote"), Is.Null);
                old.DynamicInvoke(oldBoss);
                Assert.That(shows, Is.Zero);
                yield return GhostPropsStart(round);
                object current = GhostEmoteBoss(round);
                Assert.That(current, Is.Not.SameAs(oldBoss));
                string before = CallerProducerSlotSnapshot(round);
                old.DynamicInvoke(oldBoss);
                Assert.That(shows, Is.Zero);
                Assert.That(CallerProducerSlotSnapshot(round), Is.EqualTo(before));
                // Controlled stale publisher with a current actor: the captured
                // old nativePropGeneration must reject even this identity.
                old.DynamicInvoke(current);
                Assert.That(shows, Is.Zero);
                Assert.That(CallerProducerSlotSnapshot(round), Is.EqualTo(before));
                GhostScreen(round).Dispose();
                old.DynamicInvoke(oldBoss); // must reject before disposed Owner.Show throws
                Assert.That(shows, Is.Zero);
            }
            finally
            {
                GhostScreen(round).Context.PlaySound = previous;
            }
            AssertQaAudioMuted();
        }

        private static string CallerProducerSlotSnapshot(GhostHuntRound round) => string.Join("|",
            GhostEmoteSlots(GhostEmoteOwner(round)).Cast<object>().Select(slot =>
                GhostEmoteVisible(slot) + ":" + GhostEmoteClock(slot).Frame + ":" + GhostEmoteClock(slot).LoopsPassed)) +
            "/head=" + Field(GhostEmoteOwner(round), "_headRequest");
    }
}
#endif
