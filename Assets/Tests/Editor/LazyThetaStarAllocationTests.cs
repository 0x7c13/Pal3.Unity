// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using Algorithm.PathFinding;
    using NUnit.Framework;

    public sealed class LazyThetaStarAllocationTests
    {
#if !UNITY_EDITOR
        [Test]
        public void ShortRouteDoesNotAllocateOneMutableNodeForEveryGridCell()
        {
            long calibrationBefore = GC.GetAllocatedBytesForCurrentThread();
            var calibration = new byte[4_000_000];
            long calibrationBytes = GC.GetAllocatedBytesForCurrentThread() - calibrationBefore;
            GC.KeepAlive(calibration);
            Assert.That(calibrationBytes, Is.GreaterThanOrEqualTo(4_000_000),
                "Allocation assertions require a calibrated runtime counter.");
            LazyThetaStarPathFinder.FindPath((0, 0), (1, 0), (16, 16), _ => false, Cost, true);
            long before = GC.GetAllocatedBytesForCurrentThread();
            var route = LazyThetaStarPathFinder.FindPath((0, 0), (1, 0), (256, 256), _ => false, Cost, true);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(route, Is.EqualTo(new[] { (0, 0), (1, 0) }));
            Assert.That(allocated, Is.LessThan(2_000_000),
                "A short query should store compact full-grid snapshots, not allocate 65536 mutable SearchNode objects.");
        }

#endif

        [Test]
        public void SearchUsesTheSnapshotEvenWhenLaterCostCallbacksMutateTheBackingGrid()
        {
            var blocked = new bool[64];
            int obstacleCalls = 0;
            int costCalls = 0;
            bool Obstacle((int x, int y) p)
            {
                obstacleCalls++;
                return blocked[p.x + p.y * 8];
            }
            int Heuristic((int x, int y) p, (int x, int y) goal)
            {
                costCalls++;
                if (costCalls > 64)
                    Array.Fill(blocked, true);
                return Cost(p, goal);
            }
            var route = LazyThetaStarPathFinder.FindPath((0, 0), (7, 7), (8, 8), Obstacle, Heuristic, true);
            Assert.That(obstacleCalls, Is.EqualTo(64));
            Assert.That(costCalls, Is.GreaterThan(64));
            Assert.That(blocked.All(value => value), Is.True);
            Assert.That(route, Is.EqualTo(new[] { (0, 0), (7, 7) }),
                "Search must use its eager obstacle snapshot, even if callbacks subsequently mutate source data.");
        }

        [Test]
        public void SamePointStillCapturesCallbacksInOriginalColumnMajorOrder()
        {
            var calls = new List<string>();
            bool Obstacle((int x, int y) p)
            {
                calls.Add($"o:{p.x},{p.y}");
                return true;
            }
            int Heuristic((int x, int y) p, (int x, int y) goal)
            {
                calls.Add($"h:{p.x},{p.y}");
                return Cost(p, goal);
            }
            var route = LazyThetaStarPathFinder.FindPath((1, 1), (1, 1), (2, 2), Obstacle, Heuristic, true);
            Assert.That(calls, Is.EqualTo(new[] { "o:0,0", "h:0,0", "o:0,1", "h:0,1", "o:1,0", "h:1,0", "o:1,1", "h:1,1" }));
            Assert.That(route, Is.EqualTo(new[] { (1, 1) }), "Endpoint override still permits a blocked start/goal.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BlockedEndpointsAndStrictCornersKeepTheirExistingRoutes(bool strict)
        {
            var route = LazyThetaStarPathFinder.FindPath((0, 0), (2, 2), (3, 3),
                p => p == (0, 0) || p == (2, 2), Cost, strict);
            Assert.That(route, Is.EqualTo(new[] { (0, 0), (2, 2) }));
            var isolated = LazyThetaStarPathFinder.FindPath((0, 0), (1, 1), (2, 2),
                p => p == (1, 0) || p == (0, 1), Cost, strict);
            Assert.That(isolated, Is.EqualTo(strict ? Array.Empty<(int, int)>() : new[] { (1, 1) }),
                "The legacy permissive isolated-goal fallback and strict rejection are preserved.");
        }

        [Test]
        public void CallbackFailureOccursBeforeSearchAndRetainsTheEvaluationOrder()
        {
            var calls = new List<(int, int)>();
            Assert.Throws<InvalidOperationException>(() => LazyThetaStarPathFinder.FindPath((0, 0), (2, 2), (3, 3),
                p =>
                {
                    calls.Add(p);
                    if (p == (1, 0))
                        throw new InvalidOperationException("snapshot guard");
                    return false;
                }, Cost));
            Assert.That(calls, Is.EqualTo(new[] { (0, 0), (0, 1), (0, 2), (1, 0) }));
        }

        [Test]
        public void ConcurrentSearchesDoNotShareMutableNodesOrEndpointOverrides()
        {
            var results = new (int, int)[32][];
            Parallel.For(0, results.Length, i =>
            {
                results[i] = LazyThetaStarPathFinder.FindPath((0, 0), (7, 7), (8, 8),
                    p => (i & 1) != 0 && p.x == 3, Cost, true).ToArray();
            });
            for (int i = 0; i < results.Length; i++)
                Assert.That(results[i], Is.EqualTo((i & 1) != 0 ? Array.Empty<(int, int)>() : new[] { (0, 0), (7, 7) }));
        }

        private static int Cost((int x, int y) a, (int x, int y) b)
        {
            int x = Math.Abs(a.x - b.x);
            int y = Math.Abs(a.y - b.y);
            return 14 * Math.Min(x, y) + 10 * Math.Abs(x - y);
        }
    }
}
