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
    using UnityEngine;

    public sealed class GhostHuntPropStateTests
    {
        // Values/endpoint decisions are derived from 5186D4..519237 and the
        // recovered USER32 PtInRect binding, not from Round's previous timer.
        // 51881C..899 /518A48 /5186E9
        [Test]
        public void StaticBloodRenderYYawNoAge()
        {
            var c = Context();
            var p = GhostHuntPropState.Create(0, 5, c);
            Eq(p.Position.Y, 15.25f, "static keeps renderY");
            Eq(p.RotationY, 73f, "blood yaw");
            Eq(p.Previous.Y, 0f, "static previous ctor0");
            Check(!p.AgeEnabled && !p.InFlight && !p.HasThrow, "static flags");
            p.Step(100000, Callbacks());
            Eq(p.Age, 0, "blood does not age");
            Check(!p.ShouldRemove, "no spontaneous blood expiry");
        }

        // 51886C..87A /519051 USER32 binder
        [Test]
        public void StaticCaptureHalfOpenRect()
        {
            var p = GhostHuntPropState.Create(3, 5, Context());
            Eq(p.Position.Y, 15.25f, "capture renderY");
            Eq(p.RotationY, 0, "capture no player yaw");
            int inside = 0;
            for (int y = 18; y <= 22; y++)
            {
                for (int x = 8; x <= 12; x++)
                {
                    if (p.Rect.HalfOpenContains(x, y))
                        inside++;
                }
            }
            Check(inside == 4 && p.Rect.HalfOpenContains(9, 19) && p.Rect.HalfOpenContains(10, 20), "2x2 integer membership");
            Check(!p.Rect.HalfOpenContains(11, 20) && !p.Rect.HalfOpenContains(10, 21), "right/bottom excluded, no +1 fix");
            Check(!new PropRect(5, 5, 5, 9).HalfOpenContains(5, 6), "empty width");
        }

        // 5188ED..909 /51897D..9A4
        [Test]
        public void PaperAnchorAndThreeDimensionalDirection()
        {
            var c = Context();
            c.PlayerRenderGB = new(0, 0, 0);
            c.ClickedGB = new(100, 0, 0);
            c.GroundHeightLayer0GB = _ => 0;
            var p = GhostHuntPropState.Create(1, 5, c);
            var fire = GhostHuntPropState.Create(2, 5, c);
            Near(p.Position.X, 19.611614f, .00001f, "full3D normalized horizontal20");
            Eq(p.Position.Y, 20, "spawn ignores dirY displacement");
            Near(p.Target.X, 294.1742f, .0001f, "paper total300 from player, not clicked+280");
            Eq(fire.Target.X, 100, "fire clickedX");
            Eq(fire.Target.Y, 6, "dynamicground+6");
            Eq(p.RotationX, 0, "flight initial Xrot0");
            Check(p.Previous.X == p.Position.X && p.Previous.Y == p.Position.Y, "flight previous=spawn");
        }

        // 518992 adds spawned target seed
        [Test]
        public void PaperNotClickedPlusExtra280()
        {
            var c = Context();
            c.PlayerRenderGB = new(0, 0, 0);
            c.ClickedGB = new(1000, 20, 0);
            var p = GhostHuntPropState.Create(1, 5, c);
            Eq(p.Position.X, 20, "horizontal initial20");
            Eq(p.Target.X, 300, "fixed-direction total300 regardless click1000");
            Check(p.Target.X != 1280f && p.Target.X != 280f, "negative anchor alternatives");
        }

        // 518909 Normalize full vector then XZ only
        [Test]
        public void VerticalDirectionKeepsHorizontalSpawn()
        {
            var c = Context();
            c.ClickedGB = new(100, 1000, 200);
            var p = GhostHuntPropState.Create(1, 5, c);
            Eq(p.Position.X, 100, "vertical aim X");
            Eq(p.Position.Z, 200, "vertical aim Z");
            Eq(p.Position.Y, 35.25f, "no normalizedY offset");
        }

        // 5191E5..237
        [Test]
        public void MoneyCaptureOnlyState2Removal()
        {
            foreach (int type in new[] { 1, 3 })
            {
                var p = new GhostHuntPropState() { ItemType = type, Life = 5, Age = 100 };
                Check(!p.ShouldRemove, "age ignored " + type);
                p.MarkConsumed();
                Check(p.ShouldRemove, "state2 removes " + type);
            }
            var f = new GhostHuntPropState() { ItemType = 2, Life = 5, State = 2 };
            Check(!f.ShouldRemove, "fire ignores state2");
        }

        // 518B0E..B79 before518B9B
        [Test]
        public void StrictAgeAndPreUpdateRemoval()
        {
            var p = new GhostHuntPropState() { ItemType = 2, Life = 5, Age = 5, AgeEnabled = true };
            var props = new List<GhostHuntPropState> { p };
            GhostHuntPropStep.Advance(props, .25f, Callbacks());
            Check(props.Count == 1, "age==life survives remove_if");
            Eq(p.Age, 5.25f, "age increments after removal pass");
            GhostHuntPropStep.Advance(props, 0f, Callbacks());
            Check(props.Count == 0, "next G removes >life even at0dt");
        }

        // 519204..223
        [Test]
        public void BloodConsumptionAndControlledAgePredicate()
        {
            var p = GhostHuntPropState.Create(0, 5, Context());
            p.MarkConsumed();
            Check(p.ShouldRemove, "blood state2");
            p.State = 0;
            p.Age = 5;
            Check(!p.ShouldRemove, "blood equality");
            p.Age = 5.01f;
            Check(p.ShouldRemove, "blood raw predicate still checks age if externally advanced");
        }

        // 518B29..B72 then518B9B
        [Test]
        public void RemovedBeforeAnySurvivorUpdate()
        {
            var order = new List<string>();
            var expired = new GhostHuntPropState() { ItemType = 2, Life = 5, Age = 6 };
            var p = Air(new());
            var cb = Callbacks();
            cb.Removed = _ => order.Add("removed");
            cb.TryWall = (PropVectorGB a, PropVectorGB b, out PropVectorGB hit) =>
            {
                order.Add("wall");
                hit = new();
                return false;
            };
            var props = new List<GhostHuntPropState> { expired, p };
            GhostHuntPropStep.Advance(props, 0, cb);
            Check(order.SequenceEqual(new[] { "removed", "wall" }) && props.Count == 1, "remove callbacks precede motion");
        }

        // 518BA1 then518CAF..CB8
        [Test]
        public void FlightDoesNotAgeUntilLandingAndNoDeltaBackfill()
        {
            var t = new FakeTrajectory() { Descending = true, Displacement = new(0, -30, 0) };
            var p = Air(t);
            p.Target = new(100, 6, 0);
            p.Step(.5f, Callbacks());
            Check(!p.InFlight && p.AgeEnabled, "landing enables age");
            Eq(p.Age, 0, "same landing step does not backfill .5");
            p.Step(.5f, Callbacks());
            Eq(p.Age, .5f, "next step ages");
        }

        // 518BED /518C33..C5E
        [Test]
        public void WallNormalStepOnceThenNextVerticalOnly()
        {
            var t = new FakeTrajectory() { Displacement = new(10, 20, 30), Vertical = 1.25 };
            var p = Air(t);
            int walls = 0;
            var cb = Callbacks();
            cb.TryWall = (PropVectorGB a, PropVectorGB b, out PropVectorGB hit) =>
            {
                walls++;
                hit = new(7, 8, 9);
                return true;
            };
            p.Step(.25f, cb);
            Check(t.Calls.SequenceEqual(new[] { false }) && walls == 1, "no second vertical step on impact callback");
            Eq(p.Position.X, 7, "collision X");
            Eq(p.Position.Y, 8, "collision Y");
            Eq(p.Previous.Y, 20, "previous preserved before motion");
            Eq(p.RotationX, 200, "hit callback still rotated");
            p.Step(.25f, cb);
            Check(t.Calls.SequenceEqual(new[] { false, true }) && walls == 1, "blocked next callback uses only vertical");
            Eq(p.Position.X, 7, "no X carry");
            Eq(p.Position.Z, 9, "no Z carry");
            Eq(p.Position.Y, 9.25f, "vertical update");
            Eq(p.RotationX, 200, "vertical keeps rotation until landing");
        }

        // 518C61..CB8
        [Test]
        public void LandingOnlySnapsYNotXz()
        {
            var p = Air(new()
            {
                Descending = true
            });
            p.Position = new(1.5f, 50, 1);
            p.Target = new(0, 6, 0);
            p.RotationX = 100;
            p.Step(0, Callbacks());
            Check(!p.InFlight && p.AgeEnabled, "XZ<=2 landing");
            Eq(p.Position.Y, 6, "snap Y");
            Eq(p.Position.X, 1.5f, "retain X");
            Eq(p.Position.Z, 1, "retain Z");
            Eq(p.RotationX, 0, "reset rotation");
        }

        // 518C61 and518C9E JAbove
        [Test]
        public void DescendingGateAndInclusiveDistanceTwo()
        {
            var t = new FakeTrajectory();
            var p = Air(t);
            p.Position = new(2, 50, 0);
            p.Target = new(0, 6, 0);
            p.Step(0, Callbacks());
            Check(p.InFlight, "above while ascending despite near XZ");
            t.Descending = true;
            p.Position = new(2.001f, 50, 0);
            p.Step(0, Callbacks());
            Check(p.InFlight, "distance>2 no landing above target");
            p.Position = new(2, 50, 0);
            p.Step(0, Callbacks());
            Check(!p.InFlight, "distance exactly2 lands");
        }

        // 518CBF..CDD
        [Test]
        public void GlobalCurrentSlotControlsLandingNotItemType()
        {
            int calls = 0;
            var cb = Callbacks();
            cb.FireLanding = _ => calls++;
            cb.CurrentGlobalSlot = () => 1;
            var fire = Air(new()
            {
                Descending = true
            });
            fire.Position = new(0, 0, 0);
            fire.Step(0, cb);
            Check(calls == 0, "old fire with current money slot no ignite");
            cb.CurrentGlobalSlot = () => 2;
            var money = Air(new()
            {
                Descending = true
            });
            money.ItemType = 1;
            money.Position = new(0, 0, 0);
            money.Step(0, cb);
            Check(calls == 1, "money under current fire slot calls 518DC3 too");
            foreach (int slot in new[] { 0, 3, 4, 99 })
            {
                cb.CurrentGlobalSlot = () => slot;
                var p = Air(new()
                {
                    Descending = true
                });
                p.Position = new(0, 0, 0);
                p.Step(0, cb);
            }
            Check(calls == 1, "3/4 ret and other no-op");
        }

        // 518DC3 guards before518E99
        [Test]
        public void Slot2WithNoNearbyQualifiedTargetDoesNotConsume()
        {
            var cb = Callbacks();
            cb.CurrentGlobalSlot = () => 2;
            int scan = 0;
            cb.FireLanding = _ => scan++;
            var p = Air(new()
            {
                Descending = true
            });
            p.Position = new(0, 0, 0);
            p.Step(.5f, cb);
            Eq(p.Age, 0, "empty scan not Age=Life");
            Check(scan == 1 && p.AgeEnabled, "owner scan once, life starts normally");
        }

        // 518E99 writes age only;519213 strictJA
        [Test]
        public void IgniteAgeEqualsLifeNotImmediateRemoval()
        {
            var p = Air(new()
            {
                Descending = true
            });
            p.Position = new(0, 0, 0);
            var cb = Callbacks();
            cb.CurrentGlobalSlot = () => 2;
            cb.FireLanding = x => x.MarkIgnited();
            var props = new List<GhostHuntPropState> { p };
            GhostHuntPropStep.Advance(props, .5f, cb);
            Eq(p.Age, 5, "qualified ignite writes life");
            Check(props.Count == 1 && p.State == 0, "no immediate remove/state2");
            GhostHuntPropStep.Advance(props, .1f, cb);
            Check(props.Count == 1 && p.Age > 5, "survives one age update");
            GhostHuntPropStep.Advance(props, 0f, cb);
            Check(props.Count == 0, "following prepass removes");
        }

        // 518CBF global selector;5191F2 money state2
        [Test]
        public void MoneyIgnitedThroughCurrentSlotStillNotAgeRemoved()
        {
            var p = Air(new()
            {
                Descending = true
            });
            p.ItemType = 1;
            p.Position = new(0, 0, 0);
            var cb = Callbacks();
            cb.CurrentGlobalSlot = () => 2;
            cb.FireLanding = x => x.MarkIgnited();
            var props = new List<GhostHuntPropState> { p };
            GhostHuntPropStep.Advance(props, .5f, cb);
            GhostHuntPropStep.Advance(props, 100f, cb);
            GhostHuntPropStep.Advance(props, 0f, cb);
            Check(props.Count == 1 && p.Age > p.Life, "money lifetime remains state-only even with fire side effect");
        }

        // 518E99..E9C
        [Test]
        public void MarkIgniteDoesNotTouchOtherFields()
        {
            var p = new GhostHuntPropState() { ItemType = 2, Life = 14, Age = 1, State = 1, InFlight = true, AgeEnabled = false };
            p.MarkIgnited();
            Eq(p.Age, 14, "age equalslife");
            Check(p.State == 1 && p.InFlight && !p.AgeEnabled, "no invented state/age toggle");
        }

        // 514B6E return then518C5B position addition
        [Test]
        public void LinkedMainAdapterVerticalOnlySingleRounding()
        {
            var trajectory = new MainTrajectoryAdapter(new(0, 20, 0), new(120, 6, 0));
            var p = Air(new());
            p.Trajectory = trajectory;
            p.Blocked = true;
            p.Position = new(7, -999.7999877929688f, 9);
            p.Target = new(100, -10000, 0);
            p.Step(.1f, Callbacks());
            Eq(p.Position.Y, -975.6293334960938f, "native position add before float spill");
            Check(p.Position.Y != -975.62939453125f, "reject prematurely rounded dy");
            Eq(p.Position.X, 7, "X preserved");
        }

        // 514B17 float spills then518BF2 add
        [Test]
        public void LinkedMainAdapterOldVelocityNormalDisplacement()
        {
            var trajectory = new MainTrajectoryAdapter(new(0, 20, 0), new(120, 6, 0));
            var d = trajectory.StepGB(.1f, false);
            Eq(d.Y, (float)((double)241.70623779296875f * .1f), "old-v product native GB");
            Check(!trajectory.Descending, "updated vy still positive");
        }

        [Test]
        public void NativeGbConstructionPreservesTheHighBranchLostByUnityRoundtrip()
        {
            // Independent review vector: adjacent native Y floats collapse
            // together after /20*20, switching high -> equal, not just1ULP.
            const float startY = 100.0999984741211f;
            const float targetY = 100.10000610351562f;
            Assert.That(startY, Is.LessThan(targetY));
            Assert.That(startY / 20f * 20f, Is.EqualTo(targetY / 20f * 20f));
            var trajectory = GhostHuntTrajectory.FromGameBoxPositions(
                new Vector3(0f, startY, 0f), new Vector3(120f, targetY, 0f));
            Assert.That(trajectory.NativeTime, Is.EqualTo(.23225444555282593f));
            Assert.That(trajectory.VelocityGB.y, Is.EqualTo(182.0874786376953f));
            Assert.That(trajectory.NativeTime, Is.Not.EqualTo(.22587697207927704f),
                "Equal-height time would mean the raw GB branch was lost.");
            var adapter = new MainTrajectoryAdapter(new PropVectorGB(0f, startY, 0f),
                new PropVectorGB(120f, targetY, 0f));
            PropVectorGB displacement = adapter.StepGB(.125f, false);
            Assert.That(displacement.Y, Is.EqualTo(22.760934829711914f),
                "The prop adapter itself must call the GB factory, with no /20 roundtrip.");
        }

        private static PropCreateContext Context() => new()
        {
            PlayerRenderGB = new PropVectorGB(100f, 15.25f, 200f),
            ClickedGB = new PropVectorGB(500f, 0f, 200f),
            PlayerYaw = 73f,
            WorldToTileLayer0 = _ => (10, 20),
            GroundHeightLayer0GB = _ => 10f,
            MakeTrajectory = (start, target) => new FakeTrajectory(),
        };

        private static PropCallbacks Callbacks() => new()
        {
            CurrentGlobalSlot = () => 1,
        };

        private static GhostHuntPropState Air(FakeTrajectory trajectory) => new()
        {
            ItemType = 2,
            Life = 5f,
            HasThrow = true,
            InFlight = true,
            Position = new PropVectorGB(0f, 20f, 0f),
            Target = new PropVectorGB(100f, 6f, 0f),
            Trajectory = trajectory,
        };

        private static void Check(bool condition, string message)
        {
            Assert.That(condition, Is.True, message);
        }

        private static void Eq(float value, float expected, string message)
        {
            Assert.That(value, Is.EqualTo(expected), message);
        }

        private static void Near(float value, float expected, float tolerance, string message)
        {
            Assert.That(value, Is.EqualTo(expected).Within(tolerance), message);
        }

        private sealed class FakeTrajectory : IPropTrajectory
        {
            public bool Descending
            {
                get;
                set;
            }

            internal PropVectorGB Displacement;
            internal double Vertical;
            internal readonly List<bool> Calls = new();

            public PropVectorGB StepGB(float delta, bool verticalOnly)
            {
                Calls.Add(verticalOnly);
                return verticalOnly ? new PropVectorGB() : Displacement;
            }

            public float ApplyVerticalOnlyYGB(float currentY)
                => (float)((double)currentY + Vertical);
        }
    }
}
#endif
