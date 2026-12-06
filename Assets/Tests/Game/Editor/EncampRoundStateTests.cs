// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.IO;
    using global::Pal3.MiniGames;
    using MiniGames;
    using NUnit.Framework;

    public sealed class EncampRoundStateTests
    {
        [Test]
        public void BarClampsOnCallbackThirtyTwoButReportsReachedOnlyOnThirtyThree()
        {
            var bar = new EncampBarState(100, 50);
            for (int callback = 0; callback < 31; callback++)
                bar.Advance(1f / 32);
            Assert.That(bar.Pixels, Is.EqualTo(34.875f));
            Assert.That(bar.Reached, Is.False);
            bar.Advance(1f / 32);
            Assert.That(bar.Pixels, Is.EqualTo(35));
            Assert.That(bar.Value, Is.EqualTo(50).Within(.00001));
            Assert.That(bar.Reached, Is.False, "Clamping does not execute the equality branch.");
            bar.Advance(0);
            Assert.That(bar.Reached, Is.True, "A later child callback observes equality, even at delta0.");
        }

        [Test]
        public void StatisticsParentReadsOldChildValuesAndAnyJingUnlocksBeforeAllShen()
        {
            var rig = new RoundRig();
            rig.Values = new[]
            {
                new EncampMemberValues(4, 100, 100, 100, 100),
                new EncampMemberValues(0, 50, 100, 100, 100)
            };
            rig.EnterStatistics();
            Assert.That(rig.State.Statistics.Select(member => member.Values.ActorId), Is.EqualTo(new[] { 0, 4 }));
            EncampMemberProgress first = rig.State.Statistics[0];
            rig.State.BeginParent(1f / 32);
            rig.State.AdvanceChildren(1f / 32);
            Assert.That(first.DisplayedJing, Is.Zero, "The parent read before this child's first movement.");
            Assert.That(first.Jing.Pixels, Is.EqualTo(1.125f));
            rig.State.BeginParent(0);
            Assert.That(first.DisplayedJing, Is.EqualTo(2), "1.125px at100/70 is safely away from a half-integer.");
            for (int callback = 2; callback <= 31; callback++)
            {
                rig.State.BeginParent(1f / 32);
                rig.State.AdvanceChildren(1f / 32);
            }
            Assert.That(first.Jing.Pixels, Is.EqualTo(34.875f));
            rig.State.BeginParent(1f / 32);
            Assert.That(first.DisplayedJing, Is.EqualTo(50));
            Assert.That(rig.State.CanExitStatistics, Is.False);
            rig.State.AdvanceChildren(1f / 32); // Child32 clamps, but not reached.
            Assert.That(first.Jing.Pixels, Is.EqualTo(35));
            Assert.That(first.Jing.Reached, Is.False);
            rig.State.BeginParent(1f / 32); // Parent33 still sees false.
            Assert.That(rig.State.CanExitStatistics, Is.False);
            rig.State.AdvanceChildren(1f / 32); // Child33 marks reached.
            Assert.That(first.Jing.Reached, Is.True);
            Assert.That(first.Shen.Reached, Is.False);
            Assert.That(rig.State.Statistics[1].Jing.Reached, Is.False);
            rig.State.BeginParent(1f / 32); // Parent34 unlocks on the first Jing.
            Assert.That(rig.State.CanExitStatistics, Is.True);
            Assert.That(rig.State.Statistics.All(member => member.Shen.Reached), Is.False);
            rig.State.Continue();
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Statistics));
            rig.State.BeginParent(0);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Closed));
        }

        [Test]
        public void PromptFirstChildArmsStrictSixHundredAndParentConsumesOnlyANewAcknowledgment()
        {
            var rig = new RoundRig();
            rig.Now = 1000;
            rig.State.Instructions();
            rig.State.BeginParent(0);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Instructions));
            rig.State.AdvanceChildren(0);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Prompt));
            rig.Now = 5000;
            rig.State.AdvanceChildren(0); // Newly created prompt did not arm in its creating child pass.
            Assert.That(rig.State.DialogAdmitted, Is.False);
            rig.Now = 5600;
            rig.State.AdvanceChildren(0);
            Assert.That(rig.State.DialogAdmitted, Is.False);
            rig.State.AcknowledgeMessage(); // Too early, not latched for later.
            rig.Now = 5601;
            rig.State.AdvanceChildren(0);
            Assert.That(rig.State.DialogAdmitted, Is.True);
            rig.State.BeginParent(.1f);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Prompt));
            Assert.That(rig.Events, Is.Empty);
            rig.State.AcknowledgeMessage();
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Prompt));
            rig.State.BeginParent(.1f);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Wheel));
            Assert.That(rig.Events[0], Is.EqualTo("start"));
            Assert.That(rig.State.Speed, Is.EqualTo(.2928f).Within(.000001));
        }

        [Test]
        public void ZeroDeltaPromptToWheelDoesNotSettlePrematurelyAndAllowsOrdinaryRotationAndSettlement()
        {
            var rig = new RoundRig();
            rig.BeginWheel(0f);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Wheel));
            Assert.That(rig.State.Speed, Is.Zero);
            Assert.That(rig.State.PointerAngle, Is.Zero);
            Assert.That(rig.State.SettlementCount, Is.Zero);
            Assert.That(rig.State.IsStopping, Is.False);
            Assert.That(rig.Events, Does.Contain("start"));
            Assert.That(rig.Events, Does.Not.Contain("stop"));
            Assert.That(rig.Events.Any(entry => entry.StartsWith("settle:", StringComparison.Ordinal)), Is.False);

            rig.State.AdvanceChildren(0f);
            rig.State.BeginParent(0f);
            rig.State.AdvanceChildren(0f);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Wheel));
            Assert.That(rig.State.Speed, Is.Zero);
            Assert.That(rig.State.PointerAngle, Is.Zero);
            Assert.That(rig.State.SettlementCount, Is.Zero);

            rig.State.BeginParent(.1f);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Wheel));
            Assert.That(rig.State.Speed, Is.EqualTo(.2928f).Within(.000001));
            Assert.That(rig.State.SettlementCount, Is.Zero);
            rig.State.AdvanceChildren(.1f);
            Assert.That(rig.State.PointerAngle, Is.EqualTo(359f));

            rig.State.BeginParent(.1f);
            rig.State.AdvanceChildren(.1f);
            Assert.That(rig.State.Speed, Is.EqualTo(.5856f).Within(.000001));
            Assert.That(rig.State.PointerAngle, Is.EqualTo(358.4144f).Within(.0001));

            rig.State.Stop();
            rig.State.AdvanceChildren(0f);
            rig.State.BeginParent(.1f);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Wheel), "Deceleration with positive speed must keep spinning.");
            Assert.That(rig.State.Speed, Is.EqualTo(.2928f).Within(.000001));
            Assert.That(rig.State.SettlementCount, Is.Zero);

            rig.State.AdvanceChildren(0f);
            rig.State.BeginParent(1f);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Result));
            Assert.That(rig.State.Speed, Is.Zero);
            Assert.That(rig.State.SettlementCount, Is.EqualTo(1));
            Assert.That(rig.Events, Does.Contain("stop"));
            Assert.That(rig.Events.Count(entry => entry.StartsWith("settle:", StringComparison.Ordinal)), Is.EqualTo(1));
        }

        [Test]
        public void StopRequestedAfterZeroDeltaWheelEntryStillSettlesWithoutDeadlock()
        {
            var rig = new RoundRig();
            rig.BeginWheel(0f);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Wheel));
            Assert.That(rig.State.SettlementCount, Is.Zero);

            rig.State.Stop();
            rig.State.AdvanceChildren(0f);
            rig.State.BeginParent(0f);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Result));
            Assert.That(rig.State.SettlementCount, Is.EqualTo(1));
            Assert.That(rig.Events, Does.Contain("stop"));
            Assert.That(rig.Events, Does.Contain("settle:0"));
        }

        [Test]
        public void PointerUsesPerCallbackSpeedAndNegativeAngleBecomesExactlyThreeFiftyNine()
        {
            var rig = new RoundRig();
            rig.BeginWheel(.1f);
            Assert.That(rig.State.Speed, Is.EqualTo(.2928f).Within(.000001));
            Assert.That(rig.State.PointerAngle, Is.Zero);
            rig.State.AdvanceChildren(0);
            Assert.That(rig.State.PointerAngle, Is.EqualTo(359));
            rig.State.AdvanceChildren(0);
            Assert.That(rig.State.PointerAngle, Is.EqualTo(358.7072f).Within(.0001));
            rig.State.AdvanceChildren(10);
            Assert.That(rig.State.PointerAngle, Is.EqualTo(358.4144f).Within(.0001),
                "Child motion is one subtraction, not speed*delta*36.6 or an overshoot-preserving wrap.");
            Assert.That(rig.State.Speed, Is.EqualTo(.2928f).Within(.000001));
        }

        [Test]
        public void StopChildChangesTheNextParentsAccelerationAndSettlesOnlyOnce()
        {
            var rig = new RoundRig();
            rig.BeginWheel(.1f);
            rig.State.Stop();
            rig.State.BeginParent(.1f);
            Assert.That(rig.State.Speed, Is.EqualTo(.5856f).Within(.000001), "The pending stop was not yet consumed by its child.");
            Assert.That(rig.State.SettlementCount, Is.Zero);
            rig.State.AdvanceChildren(0);
            rig.State.BeginParent(.1f);
            Assert.That(rig.State.Speed, Is.EqualTo(.2928f).Within(.000001));
            rig.State.AdvanceChildren(0);
            rig.State.BeginParent(1);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Result));
            Assert.That(rig.State.SettlementCount, Is.EqualTo(1));
            int draws = rig.DrawCount;
            for (int callback = 0; callback < 4; callback++)
            {
                rig.State.Stop();
                rig.State.BeginParent(1);
                rig.State.AdvanceChildren(1);
            }
            Assert.That(rig.State.SettlementCount, Is.EqualTo(1));
            Assert.That(rig.DrawCount, Is.EqualTo(draws));
        }

        [Test]
        public void StoppingParentSeedsAndRejectsTwiceWithLoopStopBetweenTheTwoDraws()
        {
            var rig = new RoundRig();
            rig.BeginWheel(.1f);
            rig.State.Stop();
            rig.State.AdvanceChildren(0);
            rig.Events.Clear();
            rig.SeedTime = 111;
            rig.Draws = new Queue<int>(new[] { 1, 4, 2, 0, 3, 4, 1, 0, 2, 0, 1, 4, 3, 0, 2, 4 });
            rig.AfterStop = () => rig.SeedTime = 112;
            rig.State.BeginParent(1);
            Assert.That(rig.Events, Is.EqualTo(new[]
            {
                "seed:111", "rand:1", "rand:4", "rand:2", "rand:0", "rand:3", "rand:4", "rand:1", "rand:0",
                "stop", "seed:112", "rand:2", "rand:0", "rand:1", "rand:4", "rand:3", "rand:0", "rand:2", "rand:4", "settle:0"
            }));
            Assert.That(rig.Draws, Is.Empty);
            Assert.That(rig.State.Portraits, Is.EqualTo(new[] { 0, 4, 0, 4 }));
            Assert.That(rig.State.DispatchCount, Is.EqualTo(3), "One running draw plus two stop-frame dispatches.");
        }

        [TestCase("start")]
        [TestCase("stop")]
        [TestCase("settle")]
        public void RetiringInsideAnOwnerCallbackCannotRestartTheWheelOrSettleAgain(string phase)
        {
            var rig = new RoundRig();
            if (phase == "start")
                rig.AfterStart = rig.State.Retire;
            rig.BeginWheel(.1f);
            if (phase != "start")
            {
                rig.State.Stop();
                rig.State.AdvanceChildren(0);
                if (phase == "stop")
                    rig.AfterStop = rig.State.Retire;
                else
                    rig.AfterSettlement = rig.State.Retire;
                rig.State.BeginParent(1);
            }
            int dispatches = rig.State.DispatchCount;
            int settlements = rig.State.SettlementCount;
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Closed));
            Assert.That(settlements, Is.EqualTo(phase == "settle" ? 1 : 0));
            Assert.That(dispatches, Is.EqualTo(phase == "start" ? 0 : phase == "stop" ? 2 : 3));
            rig.State.Instructions();
            rig.State.Stop();
            rig.State.AcknowledgeMessage();
            rig.State.Continue();
            rig.State.BeginParent(10);
            rig.State.AdvanceChildren(10);
            Assert.That(rig.State.Phase, Is.EqualTo(EncampPhase.Closed));
            Assert.That(rig.State.DispatchCount, Is.EqualTo(dispatches));
            Assert.That(rig.State.SettlementCount, Is.EqualTo(settlements));
        }

        [TestCase(0)]
        [TestCase(4)]
        public void MatchingMaleFillsAllThreeValuesWhileSparseOtherMemberOnlyHealsJing(int male)
        {
            var party = new Party(new[] { male, 2 });
            var sounds = new List<string>();
            EncampSession.ApplyResult(party, Enumerable.Repeat(male, 4).ToArray(), 30, sounds.Add);
            Assert.That(party.GetCurrentAttributes(male), Is.EqualTo(new[] { 103, 80, 60 }));
            Assert.That(party.GetCurrentAttributes(2), Is.EqualTo(new[] { 37, 8, 9 }));
            int absent = male == 0 ? 4 : 0;
            Assert.That(party.GetCurrentAttributes(absent), Is.EqualTo(new[] { 7, 8, 9 }));
            Assert.That(party.Favor, Is.EqualTo(new int[5]));
            Assert.That(sounds, Is.EqualTo(new[] { "wd003", "wd001", "wd001", "wd001", "wd001", "wd001" }));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void MatchingFemaleGetsExtraIntegerJingHealAndFavorButNotQiOrShen(int female)
        {
            var party = new Party(new[] { female, 4 });
            var sounds = new List<string>();
            EncampSession.ApplyResult(party, Enumerable.Repeat(female, 4).ToArray(), 30, sounds.Add);
            Assert.That(party.GetCurrentAttributes(female), Is.EqualTo(new[] { 67, 8, 9 }), "floor(103*.3) twice gives60, whereas floor(103*.6) would give61.");
            Assert.That(party.GetCurrentAttributes(4), Is.EqualTo(new[] { 37, 8, 9 }));
            Assert.That(party.Favor[female], Is.EqualTo(10));
            Assert.That(party.Favor.Sum(), Is.EqualTo(10));
            Assert.That(sounds, Is.EqualTo(new[] { "wa009", "wd001", "wd001", "wd001", "wd001", "wd001" }));
        }

        [Test]
        public void OrdinaryHealingClampsWithoutTouchingAbsentActorsOrGrantingAnAbsentPortraitBonus()
        {
            var party = new Party(new[] { 4, 0 });
            party.SetAttribute(0, 0, 95);
            party.SetAttribute(4, 0, 0);
            var sounds = new List<string>();
            EncampSession.ApplyResult(party, new[] { 0, 4, 0, 4 }, 30, sounds.Add);
            Assert.That(party.GetCurrentAttributes(0), Is.EqualTo(new[] { 103, 8, 9 }));
            Assert.That(party.GetCurrentAttributes(4), Is.EqualTo(new[] { 30, 8, 9 }));
            Assert.That(party.GetCurrentAttributes(1), Is.EqualTo(new[] { 7, 8, 9 }));
            Assert.That(sounds, Is.EqualTo(Enumerable.Repeat("wd001", 5).ToArray()));
            sounds.Clear();
            EncampSession.ApplyResult(party, new[] { 1, 1, 1, 1 }, 0, sounds.Add);
            Assert.That(party.Favor.Sum(), Is.Zero, "Sameness requires actual party membership.");
            Assert.That(party.GetCurrentAttributes(1), Is.EqualTo(new[] { 7, 8, 9 }));
            Assert.That(sounds, Is.EqualTo(Enumerable.Repeat("wd001", 5).ToArray()), "Five dispatches are outside native m_inteam guards, even for0%.");
        }

        [Test]
        public void RemarksReadOnlyTheNamedValueInSectionOneAndDecodeEscapedNewlines()
        {
            const string source = "Begin,sec0\r\nEncampRemark $wrong zero&\r\nend\r\n" +
                "Begin,sec1\r\nUnrelated $not the instructions&\r\nEncampRemark $天地\\n山水&\r\nend\r\n" +
                "Begin,sec2\r\nEncampRemark $wrong two&\r\nend";
            Assert.That(EncampSession.ReadRemarks(source), Is.EqualTo("天地\n山水"));
            Assert.That(EncampSession.ReadRemarks("Begin,sec1\r\nEncampRemark $天地&\r\nend"), Is.EqualTo("天地"));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("Begin,sec2\r\nEncampRemark $other section&\r\nend")]
        [TestCase("Begin,sec1\r\nUnrelated $other key&\r\nend")]
        [TestCase("Begin,sec1\r\nEncampRemark $missing end&")]
        [TestCase("Begin,sec1\r\nEncampRemark $&\r\nend")]
        [TestCase("Begin,sec1\r\nEncampRemark $  \r\n &\r\nend")]
        public void RemarksRejectMissingSectionKeyEndOrNonemptyValue(string source)
        {
            Assert.Throws<InvalidDataException>(() => EncampSession.ReadRemarks(source));
        }

        private sealed class RoundRig
        {
            internal uint Now;
            internal uint SeedTime = 10;
            internal int DrawCount;
            internal Queue<int> Draws;
            internal readonly List<string> Events = new();
            internal EncampMemberValues[] Values = { new(0, 50, 100, 100, 100) };
            internal Action AfterStart, AfterStop, AfterSettlement;
            internal readonly EncampRoundState State;

            internal RoundRig()
            {
                State = new EncampRoundState(() => new[] { 0, 4 }, () => Now, () => SeedTime,
                    value => Events.Add("seed:" + value), Next,
                    () =>
                    {
                        Events.Add("start");
                        AfterStart?.Invoke();
                    },
                    () =>
                    {
                        Events.Add("stop");
                        AfterStop?.Invoke();
                    },
                    (percent, portraits) =>
                    {
                        Events.Add("settle:" + percent);
                        AfterSettlement?.Invoke();
                    },
                    () => Values);
            }

            private int Next()
            {
                int value = Draws == null ? 0 : Draws.Dequeue();
                DrawCount++;
                Events.Add("rand:" + value);
                return value;
            }

            internal void BeginWheel(float delta)
            {
                State.Instructions();
                State.AdvanceChildren(0);
                State.AdvanceChildren(0); // First actual prompt child only arms.
                Now += 601;
                State.AdvanceChildren(0);
                State.AcknowledgeMessage();
                State.BeginParent(delta);
            }

            internal void EnterStatistics()
            {
                BeginWheel(.1f);
                State.Stop();
                State.AdvanceChildren(0);
                State.BeginParent(1);
                Assert.That(State.Phase, Is.EqualTo(EncampPhase.Result));
                State.AdvanceChildren(0);
                Assert.That(State.DialogAdmitted, Is.False, "The result has a separate fresh600ms gate.");
                Now += 600;
                State.AdvanceChildren(0);
                Assert.That(State.DialogAdmitted, Is.False);
                Now++;
                State.AdvanceChildren(0);
                Assert.That(State.DialogAdmitted, Is.True);
                State.AcknowledgeMessage();
                State.BeginParent(0);
                Assert.That(State.Phase, Is.EqualTo(EncampPhase.Statistics));
            }
        }

        private sealed class Party : IMiniGameParty
        {
            private readonly int[] _members;
            private readonly int[][] _current = Enumerable.Range(0, 5).Select(_ => new[] { 7, 8, 9 }).ToArray();
            internal readonly int[] Favor = new int[5];

            internal Party(int[] members) => _members = (int[])members.Clone();

            public int[] Members => (int[])_members.Clone();

            public string GetName(int actor) => "Actor" + actor;

            public int[] GetCurrentAttributes(int actor) => (int[])_current[actor].Clone();

            public int[] GetMaximumAttributes(int actor) => new[] { 103, 80, 60 };

            public void SetAttribute(int actor, int attribute, int value) => _current[actor][attribute] = value;

            public void AddFavor(int actor, int amount) => Favor[actor] += amount;
        }
    }
}
#endif
