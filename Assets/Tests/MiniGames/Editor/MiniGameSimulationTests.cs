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

        [Test]
        public void SailingSixtyNativeStepsTravelAndSteeringIsDeterministic()
        {
            var a = new SailingState { Health = 1000, Speed = 2.26f, TargetSpeed = 2.26f };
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
            Assert.That(map.Corners.Count, Is.EqualTo(blocked + 1));
            for (int corner = 0; corner <= blocked; corner++)
            {
                Assert.That(map.Corners[corner].X, Is.EqualTo(expected[corner].X).Within(.0001f));
                Assert.That(map.Corners[corner].Z, Is.EqualTo(expected[corner].Z).Within(.0001f));
            }
            Assert.That(state.X, Is.EqualTo(side * .079f).Within(.0001f));
            Assert.That(state.Z, Is.Zero);
            Assert.That(state.Health, Is.InRange(884, 917));
        }

        private sealed class Map : ISailingMap
        {
            internal bool Clear = true;
            internal int BlockedCorner = -1;
            internal readonly List<(float X, float Z)> Corners = new();
            internal SailingStepResult Result;

            public bool IsClear(float x, float z)
            {
                Corners.Add((x, z));
                return Clear && Corners.Count - 1 != BlockedCorner;
            }

            public float Height(float x, float z) => 0;

            public SailingStepResult Destination(float x, float z) => Result;
        }
    }
}
