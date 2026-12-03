// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using NUnit.Framework;

    public sealed partial class BattleElementWheelTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void WheelDeathBeforeActDoesNotAwardProgress(bool presentation)
        {
            var signals = new List<BattleProgressSignal>();
            BattleSession session = presentation
                ? Fixture(progress: (_, signal) => signals.Add(signal)).Session
                : TimingsOnlyFixture(progress: (_, signal) => signals.Add(signal)).Session;
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            object actor = ((IEnumerable)typeof(BattleSession).GetField("_actors", members).GetValue(session))
                .Cast<object>().Single(value => ((BattleParticipant)value.GetType().GetField("Initial").GetValue(value)).InstanceId == "N");
            Assert.That(session.SubmitElementWheel("N", 264), Is.True);
            actor.GetType().GetField("HurtUntil").SetValue(actor, 100);
            session.Step();
            Assert.That(signals.Any(signal => signal.Index == 24), Is.False);
            typeof(BattleSession).GetMethod("ChangeHp", members).Invoke(session,
                new object[] { actor, -999999, null, 0L, "killed before the wheel could start", false, false, false });
            actor.GetType().GetField("HurtUntil").SetValue(actor, 0);
            for (int tick = 0; tick < 10; tick++)
            {
                session.Step();
            }
            Assert.That(session.Actors.Single(value => value.Id == "N").Alive, Is.False);
            Assert.That(session.Pal3AState.SpiritWheel.Charges[0], Is.EqualTo(9));
            Assert.That(session.FiveSpiritElement, Is.Zero);
            Assert.That(signals.Any(signal => signal.Index == 24), Is.False,
                "An interrupted wheel that never took effect cannot count toward its title.");
        }
    }
}
