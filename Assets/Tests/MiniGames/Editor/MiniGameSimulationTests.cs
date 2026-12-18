// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.MiniGames.Tests
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;

    public sealed class MiniGameSimulationTests
    {
        [Test]
        public void SandboxSettlementIsAtomicOnUnknownItemOverflowOrInsufficientMoney()
        {
            var state = new MiniGameSandboxState(new[] { 1, 2 }, new[] { "Actor" }, 100);
            Assert.That(state.TryApplyInventoryChanges(new Dictionary<int, long> { [1] = 2 }, -20), Is.True);
            foreach (var changes in new[]
            {
                new Dictionary<int, long> { [1] = -2, [99] = 1 },
                new Dictionary<int, long> { [1] = -3, [2] = 1 },
                new Dictionary<int, long> { [1] = long.MaxValue },
            })
            {
                Assert.That(state.TryApplyInventoryChanges(changes, -10), Is.False);
                Assert.That(state.GetQuantity(1), Is.EqualTo(2));
                Assert.That(state.GetTotalMoney(), Is.EqualTo(80));
            }
            Assert.That(state.TryApplyInventoryChanges(new Dictionary<int, long>(), -81), Is.False);
            Assert.That(state.TryApplyInventoryChanges(new Dictionary<int, long>(), long.MaxValue), Is.False);
            Assert.That(state.GetTotalMoney(), Is.EqualTo(80));
        }

        [Test]
        public void SessionStateAndOptionsDoNotShareMutableValues()
        {
            string[] names = { "First" };
            var state = new MiniGameSandboxState(new[] { 1 }, names);
            names[0] = "Changed";
            int[] attributes = state.GetCurrentAttributes(0);
            attributes[0] = 0;
            Assert.That(state.GetName(0), Is.EqualTo("First"));
            Assert.That(state.GetCurrentAttributes(0)[0], Is.EqualTo(50));
            var options = new MiniGameOptions();
            MiniGameOptions copy = options.Copy();
            copy.SkiSeconds = 10;
            Assert.That(options.SkiSeconds, Is.EqualTo(59));
            copy.SkiSpeedScale = float.NaN;
            Assert.Throws<ArgumentOutOfRangeException>(copy.Validate);
        }

        [TestCase(.28f)]
        [TestCase(.68f)]
        [TestCase(1.26f)]
        [TestCase(1.6f)]
        [TestCase(2.26f)]
        public void SailingShortRudderPressLeavesRoomForAHeldTurnAtEverySpeed(float speed)
        {
            var map = new Map();
            var random = new MiniGameRandom(77);
            var state = new SailingState { Speed = speed, TargetSpeed = speed, Health = 1000 };
            void Hold(float turn, int ticks)
            {
                for (int i = 0; i < ticks; i++)
                    SailingSimulation.Step(ref state, turn, 1, 2, 1, map, random);
            }

            Hold(1, 3);
            float correction = -state.SideSpeed;
            Assert.That(correction, Is.GreaterThan(0).And.LessThanOrEqualTo(speed * .301f));
            Assert.That(correction, Is.LessThan(.24f));
            Hold(0, 4);
            Assert.That(state.SideSpeed, Is.EqualTo(-correction));
            Hold(-1, 6);
            Assert.That(state.SideSpeed, Is.EqualTo(correction).Within(.00001f));
            Hold(-1, 30);
            Assert.That(state.SideSpeed, Is.EqualTo(speed));
            Hold(1, 60);
            Assert.That(state.SideSpeed, Is.EqualTo(-speed));
            Assert.That(state.Speed, Is.EqualTo(speed));
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void SailingHeldRudderRecoversNativeRateAndResetsOnReleaseOrReversal(int direction)
        {
            var map = new Map();
            var random = new MiniGameRandom(77);
            var state = new SailingState { Speed = 2.26f, TargetSpeed = 2.26f, Health = 1000 };
            float Step(int turn)
            {
                float previous = state.SideSpeed;
                SailingSimulation.Step(ref state, turn, 1, 2, 1, map, random);
                return (previous - state.SideSpeed) * direction;
            }

            const float native = .058f * 1.96f;
            const float correction = native * .7f;
            for (int tick = 0; tick < 6; tick++)
                Assert.That(Step(direction), Is.EqualTo(correction).Within(.00001f));
            Assert.That(Step(direction), Is.EqualTo(native).Within(.00001f));
            Assert.That(Step(0), Is.Zero);
            Assert.That(Step(direction), Is.EqualTo(correction).Within(.00001f));
            for (int tick = 0; tick < 6; tick++)
                Step(direction);
            Assert.That(Step(-direction), Is.EqualTo(-correction).Within(.00001f));
        }

        [Test]
        public void SailingSixtyNativeStepsTravelAndSteeringIsDeterministic()
        {
            var a = new SailingState { Y = 58f / 20, Health = 1000, Speed = 2.26f, TargetSpeed = 2.26f };
            var b = a;
            var map = new Map();
            var randomA = new MiniGameRandom(77);
            var randomB = new MiniGameRandom(77);
            for (int frame = 0; frame < 60; frame++)
            {
                SailingSimulation.Step(ref a, .25f, 1, 2, 1, map, randomA);
                SailingSimulation.Step(ref b, .25f, 1, 2, 1, map, randomB);
            }
            Assert.That(a.Z, Is.EqualTo(6.78f).Within(.001f));
            Assert.That(a.X, Is.GreaterThan(0));
            Assert.That(a.X, Is.EqualTo(b.X));
            Assert.That(a.Health, Is.EqualTo(1000));
            Assert.That(a.Y, Is.EqualTo(2.9f).Within(.001f));
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void SailingWaterMotionUsesNativeDeadZoneAccelerationAndPitchLimits(int direction)
        {
            var state = new SailingState { Y = 2.9f, Health = 1000, Speed = 1, TargetSpeed = 1 };
            var map = new Map { WaterLevel = direction * .15f };
            var random = new MiniGameRandom(4);
            void Step() => SailingSimulation.Step(ref state, 0, 1, 2, 1, map, random);
            Step();
            Assert.That(state.Y, Is.EqualTo(2.9f));
            Assert.That(state.Motion.Pitch, Is.Zero);
            map.WaterLevel = direction * 4;
            Step();
            Assert.That(state.Y, Is.EqualTo(2.9f + direction * .026f / 20).Within(.00001f));
            Assert.That(state.Motion.Pitch, Is.EqualTo(direction * 1.48935f).Within(.001f));
            for (int i = 1; i < 40; i++)
                Step();
            Assert.That(state.Motion.Pitch, Is.EqualTo(direction * 36));
            float previous = state.Y;
            Step();
            Assert.That(state.Y, Is.EqualTo(previous + direction * .05f).Within(.00001f));
            map.Clear = false;
            previous = state.Y;
            Step();
            Assert.That(state.Y, Is.EqualTo(previous));
        }

        [Test]
        public void SailingContinuousBankContactAwardsOneImpactUntilTheBoatSeparates()
        {
            var state = new SailingState { Health = 1000, Speed = 1, TargetSpeed = 1 };
            var map = new Map { Clear = false };
            var random = new MiniGameRandom(4);
            SailingSimulation.Step(ref state, 0, 1, 2, 1, map, random);
            int afterImpact = state.Health;
            Assert.That(state.Motion.ImpactFrames, Is.EqualTo(60));
            Assert.That(afterImpact, Is.InRange(884, 917));
            for (int frame = 1; frame < 60; frame++)
                SailingSimulation.Step(ref state, 0, 1, 2, 1, map, random);
            Assert.That(state.Motion.ImpactFrames, Is.EqualTo(1));
            Assert.That(state.Health, Is.EqualTo(afterImpact), "A one-second scrape must not settle the same impact sixty times.");
            Assert.That(state.X, Is.Zero, "Neither rebound is clear. Repeated collisions must not push the boat off the map.");
            Assert.That(state.Z, Is.Zero);
            map.Clear = true;
            SailingSimulation.Step(ref state, 0, 1, 2, 1, map, random);
            Assert.That(state.Motion.ImpactFrames, Is.Zero);
            Assert.That(state.TouchingBank, Is.False);
            map.Clear = false;
            SailingSimulation.Step(ref state, 0, 1, 2, 1, map, random);
            Assert.That(state.Motion.ImpactFrames, Is.EqualTo(60));
            Assert.That(afterImpact - state.Health, Is.InRange(83, 116), "A separated boat can take a fresh impact.");
        }

        [TestCase(.28f)]
        [TestCase(.68f)]
        [TestCase(1.26f)]
        [TestCase(1.6f)]
        [TestCase(2.26f)]
        public void SailingGlancingScrapeDoesNotRearmDamageDuringReboundGaps(float speed)
        {
            var map = new ShorelineMap();
            var random = new MiniGameRandom(4);
            var state = new SailingState
            {
                X = -.5001f,
                Health = 1000,
                Speed = speed,
                TargetSpeed = speed,
                SideSpeed = -speed,
            };
            SailingSimulation.Step(ref state, 1, 1, 2, 1, map, random);
            int afterImpact = state.Health;
            Assert.That(afterImpact, Is.InRange(884, 917));
            for (int frame = 1; frame < 120; frame++)
                SailingSimulation.Step(ref state, 1, 1, 2, 1, map, random);
            Assert.That(state.Health, Is.EqualTo(afterImpact),
                "Small clear gaps caused by the rebound are still the same bank scrape.");
            Assert.That(state.TouchingBank, Is.True);
            Assert.That(state.Z, Is.GreaterThan(.5f), "A glancing scrape still advances through clear steps.");
            // Turn out of the bank far enough for the expanded hull footprint to clear it.
            for (int frame = 0; frame < 90; frame++)
                SailingSimulation.Step(ref state, -1, 1, 2, 1, map, random);
            Assert.That(state.TouchingBank, Is.False);
            Assert.That(state.Health, Is.EqualTo(afterImpact));
            for (int frame = 0; frame < 240 && state.Health == afterImpact; frame++)
                SailingSimulation.Step(ref state, 1, 1, 2, 1, map, random);
            Assert.That(afterImpact - state.Health, Is.InRange(83, 116),
                "After genuine geometric separation, returning to the bank is a new impact.");
        }

        [Test]
        public void SailingSternScrapingAShortBankDoesNotRearmDamageAtTheTileEdge()
        {
            var map = new ShorelineMap { StartZ = -1 };
            var random = new MiniGameRandom(4);
            var state = new SailingState
            {
                X = -.5001f,
                Health = 1000,
                Speed = .68f,
                TargetSpeed = .68f,
                SideSpeed = -.68f,
            };
            // Only the stern touches the projecting tile. A longer hull would
            // sample behind that tile and report a false gap after each rebound.
            for (int frame = 0; frame < 12; frame++)
            {
                SailingSimulation.Step(ref state, 1, 1, 2, 1, map, random);
                Assert.That(state.TouchingBank, Is.True);
            }
            Assert.That(state.Health, Is.InRange(884, 917));
            Assert.That(state.Z, Is.GreaterThan(0));
        }

        [Test]
        public void SailingCollisionSinksAndNavigationReportsSegmentAndFinish()
        {
            var state = new SailingState { Health = 1, Speed = 1, TargetSpeed = 1 };
            var map = new Map { Clear = false };
            Assert.That(SailingSimulation.Step(ref state, 0, 1, 2, 1, map, new MiniGameRandom(4)), Is.EqualTo(SailingStepResult.Sunk));
            Assert.That(state.Health, Is.Zero);
            map.Clear = true;
            map.Result = SailingStepResult.Transfer;
            state.Health = 100;
            Assert.That(SailingSimulation.Step(ref state, 0, 1, 2, 1, map, new MiniGameRandom(4)), Is.EqualTo(SailingStepResult.Transfer));
            map.Result = SailingStepResult.Finished;
            Assert.That(SailingSimulation.Step(ref state, 0, 1, 2, 1, map, new MiniGameRandom(4)), Is.EqualTo(SailingStepResult.Finished));
        }

        [TestCase(0, -1f)]
        [TestCase(1, 1f)]
        [TestCase(2, -1f)]
        [TestCase(3, 1f)]
        public void SailingKeepsNativeCornerPriorityAndPushesAwayFromTheFirstCollision(int blocked, float side)
        {
            var map = new Map { BlockedCorner = blocked };
            var state = new SailingState { Health = 1000, Speed = 1, TargetSpeed = 1 };
            SailingSimulation.Step(ref state, 0, 2, 4, 1, map, new MiniGameRandom(41));
            (float X, float Z)[] expected = { (1, 2.05f), (-1, 2.05f), (1, -1.95f), (-1, -1.95f) };
            Assert.That(map.Corners.Count, Is.GreaterThan(blocked + 1), "The rebound must also be checked.");
            for (int corner = 0; corner <= blocked; corner++)
            {
                Assert.That(map.Corners[corner].X, Is.EqualTo(expected[corner].X).Within(.0001f));
                Assert.That(map.Corners[corner].Z, Is.EqualTo(expected[corner].Z).Within(.0001f));
            }
            Assert.That(state.X, Is.EqualTo(side * .079f).Within(.0001f));
            Assert.That(state.Z, Is.Zero);
            Assert.That(state.Health, Is.InRange(884, 917));
        }

        [TestCase(4, -1)]
        [TestCase(5, 1)]
        [TestCase(6, -1)]
        public void SailingChecksMidshipWhenTheBowAndSternAreClear(int blocked, int side)
        {
            var map = new Map { BlockedCorner = blocked };
            var state = new SailingState { Speed = 1, TargetSpeed = 1, Health = 1000 };
            SailingSimulation.Step(ref state, 0, 2, 4, 1, map, new MiniGameRandom(41));
            Assert.That(map.Corners[blocked].Z, Is.EqualTo(.05f).Within(.0001f));
            Assert.That(state.X, Is.EqualTo(side * .079f).Within(.0001f));
            Assert.That(state.Z, Is.Zero);
        }

        [Test]
        public void SailingSlidesAroundABendWhenTheFirstReboundWouldCrossTheBank()
        {
            var map = new BendMap();
            var random = new MiniGameRandom(4);
            var state = new SailingState { Speed = 1, TargetSpeed = 1, Health = 1000 };
            for (int frame = 0; frame < 60; frame++)
            {
                SailingSimulation.Step(ref state, 0, 1, 2, 1, map, random);
                Assert.That(state.X, Is.GreaterThanOrEqualTo(0), $"Crossed the bank on frame {frame}");
            }
            Assert.That(state.Z, Is.GreaterThan(1), "The boat must clear the bend without oscillating.");
            Assert.That(state.Health, Is.InRange(884, 917));
        }

        [TestCase(1, 0, 1)]
        [TestCase(-1, 0, -1)]
        [TestCase(0, -1, 1)]
        [TestCase(0, 1, -1)]
        [TestCase(1, 1, 1)]
        [TestCase(-1, -1, -1)]
        public void SailingHeadOnImpactFollowsTheRudderOrCoastingDirection(int turn, int sideSpeed, int side)
        {
            var map = new IslandMap();
            var random = new MiniGameRandom(4);
            var state = new SailingState { Speed = 1, TargetSpeed = 1, SideSpeed = sideSpeed, Health = 1000 };
            SailingSimulation.Step(ref state, turn, 1, 2, 1, map, random);
            Assert.That(state.X, Is.EqualTo(side * .079f).Within(.0001f));
            Assert.That(state.Z, Is.Zero);
            SailingSimulation.Step(ref state, 0, 1, 2, 1, map, random);
            Assert.That(state.X, Is.EqualTo(side * .158f).Within(.0001f));
            Assert.That(state.Health, Is.InRange(884, 917));
        }

        private sealed class IslandMap : ISailingMap
        {
            public bool IsClear(float x, float z) => z <= 1 || Math.Abs(x) >= 1;

            public float Height(float x, float z) => 0;

            public SailingStepResult Destination(float x, float z) => SailingStepResult.Travel;
        }

        private sealed class BendMap : ISailingMap
        {
            // Both bow corners hit the ledge. Only sliding right leads to open water.
            public bool IsClear(float x, float z) => x >= -.5f && (z <= 1 || x >= 1);

            public float Height(float x, float z) => 0;

            public SailingStepResult Destination(float x, float z) => SailingStepResult.Travel;
        }

        private sealed class ShorelineMap : ISailingMap
        {
            internal float? StartZ;

            public bool IsClear(float x, float z) => x <= 0 || StartZ is float start && (z < start || z >= start + .6f);

            public float Height(float x, float z) => 0;

            public SailingStepResult Destination(float x, float z) => SailingStepResult.Travel;
        }

        private sealed class Map : ISailingMap
        {
            internal bool Clear = true;
            internal int BlockedCorner = -1;
            internal readonly List<(float X, float Z)> Corners = new();
            internal SailingStepResult Result;
            internal float WaterLevel;

            public bool IsClear(float x, float z)
            {
                Corners.Add((x, z));
                return Clear && Corners.Count - 1 != BlockedCorner;
            }

            public float Height(float x, float z) => WaterLevel;

            public SailingStepResult Destination(float x, float z) => Result;
        }
    }
}
