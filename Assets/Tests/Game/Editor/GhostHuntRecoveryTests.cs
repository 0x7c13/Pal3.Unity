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
    using MiniGames;
    using NUnit.Framework;

    public sealed class GhostHuntRecoveryTests
    {
        // Literal endpoint/phase vectors are taken from 518150/5182DC/518451
        // and the individual 517xxx setters, not from Round's old Pause timer.
        // 51828A reload float / JAE5182B4
        [Test]
        public void NormalExactZeroStaysFadeOut()
        {
            var r = new GhostHuntRecovery();
            var g = Normal();
            r.Neutral(g);
            r.Advance(.25f, false, new[] { g });
            Check(g.Alpha == .25f && g.Phase == 1, "quarter fade");
            // Exactly representable alpha .75 - .25*3 = 0.
            g.Alpha = .75f;
            r.Advance(.25f, false, new[] { g });
            Check(g.Alpha == 0 && g.Phase == 1 && g.ActorEnabled, "zero endpoint remains phase1");
            r.Advance(0f, false, new[] { g });
            Check(g.Phase == 1, "zero delta not <0");
            r.Advance(.01f, false, new[] { g });
            Check(g.Phase == 2 && !g.ActorEnabled && g.WaitElapsed == 0, "first below0 only starts wait");
        }

        // 5182AD->5182B4->5182C5; 51827B->5182C5
        [Test]
        public void NormalLargeDeltaOnePhasePerCallback()
        {
            var r = new GhostHuntRecovery();
            var g = Normal();
            r.Neutral(g);
            r.Advance(100f, false, new[] { g });
            Check(g.Phase == 2 && g.Alpha == 0 && g.WaitElapsed == 0, "no fade to wait propagation");
            var e = new List<RecoveryEvent>();
            r.Emit = e.Add;
            r.Advance(100f, false, new[] { g });
            Check(g.Phase == 3 && g.Alpha == 0 && g.WaitElapsed == 0 && g.ActorEnabled && g.InfoActive, "wait to fade no propagation");
            Check(e.Select(x => x.Kind).SequenceEqual(new[] { RecoveryEventKind.RespawnNormal, RecoveryEventKind.Patrol }), "respawn then patrol; no alpha write");
            r.Advance(100f, false, new[] { g });
            Check(g.Phase == 0 && !g.Busy && g.Alpha == 1, "third callback recovers");
        }

        // 5181C1 reload float / JBE5182B4
        [Test]
        public void NormalExactOneRemainsBusy()
        {
            var r = new GhostHuntRecovery();
            var g = Normal();
            g.Phase = 3;
            g.Alpha = .25f;
            g.Busy = true;
            g.DirectTrapFlag = true;
            r.Advance(.25f, false, new[] { g });
            Check(g.Alpha == 1 && g.Phase == 3 && g.Busy && g.DirectTrapFlag, "one boundary");
            r.Advance(0, false, new[] { g });
            Check(g.Phase == 3, "zero delta one boundary");
            r.Advance(.01f, false, new[] { g });
            Check(g.Phase == 0 && !g.Busy && !g.DirectTrapFlag, "strict greater completes");
        }

        // all five normal setters omit fade+04
        [Test]
        public void NormalRehitRetainsWaitProgressAndDisabledBody()
        {
            var r = new GhostHuntRecovery();
            var g = Normal();
            g.Phase = 2;
            g.Alpha = 0;
            g.WaitElapsed = 2.75f;
            g.ActorEnabled = false;
            r.DirectTrap(g);
            Check(g.Phase == 1 && g.Alpha == 1 && g.WaitElapsed == 2.75f && !g.ActorEnabled, "rehit only alpha/phase/duration");
            r.Advance(.5f, false, new[] { g });
            Check(g.Phase == 2 && g.WaitElapsed == 2.75f, "fade-out retains old elapsed");
            r.Advance(.25f, false, new[] { g });
            Check(g.Phase == 3 && g.WaitElapsed == 0, "exact3 wait expires, not full new3sec");
        }

        // CG C518150 before Scene.Update; no role2A5 guard
        [Test]
        public void NormalRecoveryIndependentOfFixedStopped()
        {
            var r = new GhostHuntRecovery();
            var g = Normal();
            r.Neutral(g);
            g.FixedStopped = true;
            r.Advance(.5f, false, new[] { g });
            Check(g.Phase == 2, "fixed stop cannot freeze fade clock");
            r.Advance(3f, false, new[] { g });
            Check(g.Phase == 3 && g.FixedStopped, "respawn despite fixed stop; flag not cleared");
        }

        // 517F7A..95 jump5180D8
        [Test]
        public void EditingSkipsEntireC()
        {
            var r = new GhostHuntRecovery();
            var g = Normal();
            r.Neutral(g);
            r.RangePlayer(2f);
            r.Advance(100f, true, new[] { g });
            Check(g.Phase == 1 && g.Alpha == 1 && r.Range.Elapsed == 0 && r.Range.Alpha == 1, "editing skip");
        }

        // 51734B..378 vs boss branch
        [Test]
        public void OrdinaryContactDoesNotGrantPlayer289()
        {
            var r = new GhostHuntRecovery();
            var g = Normal();
            Check(r.Contact(g, 2f), "accepted contact");
            Check(r.Player.HurtRemaining == 3f && !r.Player.Protected && g.Phase == 1, "duration*1.5 without flash protection");
            Check(r.Contact(g, 2f), "no added ordinary-hit rejection here");
        }

        // 5172DF..31F
        [Test]
        public void ContactBossInitializesFlashAndTimer()
        {
            var r = new GhostHuntRecovery();
            var g = Boss();
            Check(r.Contact(g, 2f), "boss contact");
            Check(r.Boss.Alpha == 1 && r.Boss.Down && r.Boss.FlashActive && r.Boss.Elapsed == 0 && r.Boss.Duration == 5 && r.Boss.State == 1, "full contact bank init");
            Check(r.Player.Protected && r.Player.HurtRemaining == 3f && g.Busy, "boss/player state");
            Check(!r.Contact(g, 1f) && !r.RangePlayer(1f), "protected admission rejects contact+range");
        }

        // 5174EC..526 only timer writes
        [Test]
        public void DirectBossRehitPreservesFlashPhase()
        {
            var r = new GhostHuntRecovery();
            var g = Boss();
            r.Contact(g, 2f);
            r.Advance(1f / 64f, false, new[] { g });
            Check(r.Boss.Alpha == .75f && r.Boss.Down, "old flash advances");
            r.DirectTrap(g);
            Check(r.Boss.Alpha == .75f && r.Boss.Down && r.Boss.FlashActive && r.Boss.Elapsed == 0 && g.DirectTrapFlag, "direct refresh preserves flash");
        }

        // 5176D9..70A and51782F..860
        [Test]
        public void AreaBossRefreshPreservesFlashNoDirectFlag()
        {
            var r = new GhostHuntRecovery();
            var g = Boss();
            r.Boss.Alpha = .375f;
            r.Boss.Down = false;
            r.Boss.FlashActive = true;
            r.Boss.Elapsed = 4;
            r.AreaActor(g);
            Check(r.Boss.Alpha == .375f && !r.Boss.Down && r.Boss.FlashActive && r.Boss.Elapsed == 0 && !g.DirectTrapFlag, "area timer only");
        }

        // 517426..45D
        [Test]
        public void NeutralBossClearsFlashButKeepsProtection()
        {
            var r = new GhostHuntRecovery();
            var g = Boss();
            r.Contact(g, 1f);
            r.Advance(1f / 64, false, new[] { g });
            r.Neutral(g);
            Check(r.Boss.Alpha == 1 && !r.Boss.Down && !r.Boss.FlashActive && r.Player.Protected, "neutral does not clear player289");
            Check(r.Player.LastOpacity == .75f, "neutral does not immediately force player opacity1");
            r.Advance(4f, false, new[] { g });
            Check(r.Player.Protected && r.Player.LastOpacity == .75f, "nonflash timer can retain previous opacity until expiry");
            r.Advance(1f, false, new[] { g });
            Check(!r.Player.Protected && r.Player.LastOpacity == 1 && !g.Busy, "expiry clears when no other source");
        }

        // 518325..37E;51847B..4D4
        [Test]
        public void Flash16PerSecondClampsAndFlipsOnce()
        {
            var r = new GhostHuntRecovery();
            var g = Boss();
            r.Contact(g, 1f);
            r.Advance(1f / 16, false, new[] { g });
            Check(r.Boss.Alpha == 0 && !r.Boss.Down, "down exact0 flips");
            r.Advance(1f / 16, false, new[] { g });
            Check(r.Boss.Alpha == 1 && r.Boss.Down, "up exact1 flips");
            r.Advance(1f, false, new[] { g });
            Check(r.Boss.Alpha == 0 && !r.Boss.Down, "large step not triangle/modulo 16 cycles");
        }

        // 5182E3..310 guards;518451 player only
        [Test]
        public void BossInvalidFirstAllocationFreezesBankNotRange()
        {
            var r = new GhostHuntRecovery();
            var g = Boss();
            r.DirectTrap(g);
            r.RangePlayer(2f);
            g.CgMarker = false;
            r.Advance(1f, false, new[] { g });
            Check(r.Boss.Elapsed == 0 && r.Range.Elapsed == 1, "CG marker invalid freezes boss only");
            g.CgMarker = true;
            g.Type = 1;
            r.Advance(1, false, new[] { g });
            Check(r.Boss.Elapsed == 0 && r.Range.Elapsed == 2, "type guard");
            r.Advance(1, false, Array.Empty<GhostRecoveryState>());
            Check(r.Boss.Elapsed == 0 && r.Range.Elapsed == 3, "empty scene still range");
        }

        // 51845E..460
        [Test]
        public void RangeMissingPlayerDoesNotAdvance()
        {
            var r = new GhostHuntRecovery();
            r.RangePlayer(2f);
            r.Player.Present = false;
            r.Advance(10, false, Array.Empty<GhostRecoveryState>());
            Check(r.Range.State == 1 && r.Range.Elapsed == 0 && r.Range.Alpha == 1, "null player range guard");
        }

        // 51840E..425 /518534..544
        [Test]
        public void TwoFlashFlagsCompletionClearGate()
        {
            // Controlled valid-state vector: simultaneous banks are not claimed as a
            // demonstrated natural path because normal setters themselves gate on289.
            var r = new GhostHuntRecovery();
            var g = Boss();
            r.Contact(g, 1);
            r.Range.State = 1;
            r.Range.Duration = 5;
            r.Range.Elapsed = 0;
            r.Range.FlashActive = true;
            r.Range.Down = true;
            r.Boss.Elapsed = 4;
            r.Advance(1, false, new[] { g });
            Check(r.Boss.State == 0 && r.Range.State == 1 && r.Player.Protected, "boss expiry cannot clear other source");
            r.Advance(4, false, new[] { g });
            Check(r.Range.State == 0 && !r.Player.Protected, "last actual flash flag completion clears");
        }

        // 51851A loads73910
        [Test]
        public void RangeExpiryReadsBossAlphaAndIsLastWriter()
        {
            var r = new GhostHuntRecovery();
            var g = Boss();
            r.RangePlayer(1f);
            r.Boss.Alpha = .375f;
            // controlled stored bank, no auto-reset to1
            r.Range.Elapsed = 4;
            r.Advance(1, false, new[] { g });
            Check(r.Range.Alpha == 1 && r.Player.LastOpacity == .375f && !r.Player.Protected, "range restores B bank alpha, not its own1");
        }

        // 518384..42B
        [Test]
        public void BossExpiryAtExact5AndGameoverBranch()
        {
            var r = new GhostHuntRecovery();
            var g = Boss();
            r.DirectTrap(g);
            r.GameOver = true;
            r.Advance(5, false, new[] { g });
            Check(r.Boss.State == 0 && r.Boss.Elapsed == 0 && r.Boss.Duration == 0 && g.Busy && !g.DirectTrapFlag, "gameover expiry stays stopped");
        }

        // 5174C8 vs51740C/51765E/517790
        [Test]
        public void DirectGuardDoesNotExtendToAreaNeutral()
        {
            var r = new GhostHuntRecovery() { GameOver = true };
            var g = Normal();
            Check(!r.DirectTrap(g) && g.Phase == 0, "direct guard");
            r.AreaActor(g);
            Check(g.Phase == 1 && g.Busy, "area still starts fade after gameover");
            r.Advance(100, false, new[] { g });
            Check(g.Phase == 2, "gameover does not skip C");
        }

        // 517AEB..B4A vs517C47..C79
        [Test]
        public void WinVsLoseTailKeepsDifferentBankFields()
        {
            var r = new GhostHuntRecovery();
            var b = Boss();
            var n = Normal();
            r.Contact(b, 1);
            r.AreaActor(n);
            r.ApplyOutcome(true, new[] { b, n });
            Check(r.GameOver && n.Phase == 0 && n.FixedStopped && !n.ActorEnabled && b.Busy, "win actor tail");
            Check(r.Boss.State == 0 && !r.Player.Protected && r.Boss.FlashActive && r.Player.LastOpacity == 1, "win clears states but not all flash fields");
            var lose = new GhostHuntRecovery();
            var lb = Boss();
            var ln = Normal();
            lose.Contact(lb, 1);
            lose.AreaActor(ln);
            lose.ApplyOutcome(false, new[] { lb, ln });
            Check(lose.Boss.State == 1 && lose.Player.Protected && ln.Phase == 0 && ln.ActorEnabled, "lose keeps timers and active body");
            lose.Advance(5, false, new[] { lb, ln });
            Check(lose.Boss.State == 0 && lb.Busy && !lose.Player.Protected, "lose C recovery still progresses");
        }

        // 5172B9->5172C3 +548;5173B2->5173BC
        [Test]
        public void ActualHurtDurationReadAfterActionOnlyIfAdmitted()
        {
            var r = new GhostHuntRecovery();
            var b = Boss();
            int calls = 0;
            bool played = false;
            r.Contact(b, () =>
            {
                calls++;
                played = true;
                return 2f;
            });
            Check(played && calls == 1 && r.Player.HurtRemaining == 3f, "execute action and then derive duration");
            Check(!r.Contact(b, () =>
            {
                calls++;
                return 99f;
            }) && calls == 1, "protected branch never runs action callback");
            Check(!r.RangePlayer(() =>
            {
                calls++;
                return 99f;
            }) && calls == 1, "protected range never runs callback");
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void EveryNativeOrdinaryHitRetainsPartialWaitAndExistingDirectFlag(int source)
        {
            var recovery = new GhostHuntRecovery();
            GhostRecoveryState actor = Normal();
            actor.Phase = 2;
            actor.Alpha = 0f;
            actor.WaitElapsed = 2.75f;
            actor.ActorEnabled = false;
            actor.DirectTrapFlag = true;
            switch (source)
            {
                case 0:
                    recovery.Contact(actor, 2f);
                    break;
                case 1:
                    recovery.Neutral(actor);
                    break;
                case 2:
                    recovery.DirectTrap(actor);
                    break;
                case 3:
                case 4:
                    // Fixed and impact area have identical per-actor recovery
                    // writes; their separate selection/count stays in owner.
                    recovery.AreaActor(actor);
                    break;
            }
            Assert.That(actor.Phase, Is.EqualTo(1));
            Assert.That(actor.Alpha, Is.EqualTo(1f));
            Assert.That(actor.WaitSeconds, Is.EqualTo(3));
            Assert.That(actor.WaitElapsed, Is.EqualTo(2.75f),
            "All five raw setter tails omit the existing fade+4 counter.");
            Assert.That(actor.ActorEnabled, Is.False,
            "Restarting metadata fade does not reactivate the body.");
            Assert.That(actor.DirectTrapFlag, Is.True,
            "Non-direct hits do not clear a previous +2A4 flag.");
            recovery.Advance(.5f, false, new[] { actor });
            recovery.Advance(.25f, false, new[] { actor });
            Assert.That(actor.Phase, Is.EqualTo(3));
            Assert.That(actor.WaitElapsed, Is.Zero);
        }

        private static GhostRecoveryState Normal() => new()
        {
            AllocationIndex = 1,
            Type = 1,
        };

        private static GhostRecoveryState Boss() => new()
        {
            AllocationIndex = 0,
            Type = 0,
        };

        private static void Check(bool condition, string message)
        {
            Assert.That(condition, Is.True, message);
        }
    }
}
#endif
