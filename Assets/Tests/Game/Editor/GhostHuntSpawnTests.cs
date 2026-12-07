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
    using Core.Primitives;
    using MiniGames;
    using NUnit.Framework;

    public sealed class GhostHuntSpawnTests
    {
        // Controlled literal vectors for 5168EE/5169F6/516FEE. This fixture
        // does not substitute Math.Sqrt for the missing A engine's full body.
        [Test]
        public void CoordinateDrawsUseIndependentWidthAndHeightModuli()
        {
            var draws = new Queue<int>(new[] { 32767, 32766 });
            GameBoxVector3 position = Make(draws, (x, y) => 3).StartOrRespawnCandidate();
            Check(position == new GameBoxVector3(7, 0, 6) && draws.Count == 0, "two moduli");
        }

        [Test]
        public void DistanceBelowThreeRetriesTheWholeCoordinatePair()
        {
            var draws = new Queue<int>(new[] { 1, 2, 3, 4 });
            GameBoxVector3 position = Make(draws, (x, y) => x == 1 ? (byte)2 : (byte)3)
                .StartOrRespawnCandidate();
            Check(position == new GameBoxVector3(3, 0, 4) && draws.Count == 0, "retry pair");
        }

        [Test]
        public void CreateClearanceAcceptsItsThresholdAndRemainsIndependentOfThree()
        {
            var draws = new Queue<int>(new[] { 1, 2 });
            Check(Make(draws, (x, y) => 2).CreateCandidate(2) == new GameBoxVector3(1, 0, 2),
                "clearance two accepts equality");
            draws = new Queue<int>(new[] { 1, 2, 3, 4 });
            Check(Make(draws, (x, y) => x == 1 ? (byte)5 : (byte)6).CreateCandidate(6) ==
                new GameBoxVector3(3, 0, 4), "clearance six rejects five");
        }

        [Test]
        public void RejectedNavDistanceSkipsBothCoordinateAndExclusionQueries()
        {
            int centers = 0;
            int exclusions = 0;
            var draws = new Queue<int>(new[] { 1, 2, 3, 4 });
            var spawn = new GhostHuntSpawn(10, 20, () => draws.Dequeue(),
                (x, y) => x == 1 ? (byte)0 : (byte)3,
                (x, y) =>
                {
                    centers++;
                    return new GameBoxVector3(x, 0, y);
                },
                new[] { GameBoxVector3.Zero }, 100,
                (position, fixedPosition) =>
                {
                    exclusions++;
                    return 100;
                });
            spawn.StartOrRespawnCandidate();
            Check(centers == 2 && exclusions == 1, "rejected raw byte short circuits");
        }

        [Test]
        public void FixedExclusionRejectsNinetyNineButAcceptsExactlyOneHundred()
        {
            var draws = new Queue<int>(new[] { 0, 0, 1, 0 });
            GameBoxVector3 position = Make(draws, (x, y) => 3,
                (x, y) => new GameBoxVector3(x == 0 ? 99 : 100, 0, 0),
                new[] { GameBoxVector3.Zero }).StartOrRespawnCandidate();
            Check(position.X == 100 && draws.Count == 0, "strict exclusion threshold");
        }

        [Test]
        public void FixedExclusionUsesAllThreeCoordinates()
        {
            var draws = new Queue<int>(new[] { 0, 0 });
            GameBoxVector3 position = Make(draws, (x, y) => 3,
                (x, y) => new GameBoxVector3(0, 100, 0),
                new[] { GameBoxVector3.Zero }).StartOrRespawnCandidate();
            Check(position.Y == 100, "full vertical distance accepts equality");
        }

        [Test]
        public void ExclusionEnumerationStopsAtFirstFailureAndKeepsItsOrder()
        {
            var seen = new List<float>();
            var draws = new Queue<int>(new[] { 0, 0, 1, 0 });
            var spawn = new GhostHuntSpawn(10, 20, () => draws.Dequeue(), (x, y) => 3,
                (x, y) => new GameBoxVector3(x, 0, 0),
                new[] { new GameBoxVector3(1, 0, 0), new GameBoxVector3(2, 0, 0) }, 100,
                (position, fixedPosition) =>
                {
                    seen.Add(fixedPosition.X);
                    return position.X == 0 ? 0 : 100;
                });
            spawn.StartOrRespawnCandidate();
            Check(seen.SequenceEqual(new float[] { 1, 1, 2 }), "ordered exclusion and short circuit");
        }

        [Test]
        public void SuccessfulCandidateReturnsTheSecondCoordinateLookup()
        {
            int centers = 0;
            var draws = new Queue<int>(new[] { 1, 2 });
            GameBoxVector3 position = Make(draws, (x, y) => 3,
                (x, y) => new GameBoxVector3(++centers, 0, 0)).StartOrRespawnCandidate();
            Check(centers == 2 && position.X == 2, "second lookup is not cached");
        }

        [Test]
        public void CandidateAcceptanceDoesNotAddActorOrDynamicOwnerRequirements()
        {
            // The owner supplies only the live NAV distance and the native
            // fixed-position cache; this vector has no actor/owner API to pass.
            var draws = new Queue<int>(new[] { 4, 5 });
            Check(Make(draws, (x, y) => 3).StartOrRespawnCandidate() ==
                new GameBoxVector3(4, 0, 5), "raw NAV predicate suffices");
        }

        [Test]
        public void ExactStartInterleavesBossThenEachTypeAndPositionThenBothStarts()
        {
            var draws = new Queue<int>(new[] { 1, 2, 2, 3, 4, 0, 5, 6, 4, 4, 4, 1 });
            var events = new List<string>();
            (int Player, int Boss) result = Make(draws, (x, y) => 3).ExactStart(2, true,
                position => events.Add($"boss:{position.X},{position.Z}"),
                (index, type, position) => events.Add($"ghost{index}:{type}:{position.X},{position.Z}"),
                () => events.Add("control"),
                (index, tile) => events.Add($"player:{index}"),
                (index, tile) => events.Add($"bossStart:{index}"));
            Check(events.SequenceEqual(new[]
            {
                "boss:1,2", "ghost0:3:3,4", "ghost1:1:5,6", "control", "player:4", "bossStart:1",
            }), "complete callback order");
            Check(result == (4, 1) && draws.Count == 0, "only duplicate Boss draws repeat");
        }

        [Test]
        public void ExactStartAllowsCallbacksToConsumeTheSharedCrtImmediately()
        {
            var draws = new Queue<int>(new[] { 1, 2, 99, 2, 3, 4, 98, 4, 97, 1 });
            int observedType = 0;
            (int Player, int Boss) result = Make(draws, (x, y) => 3).ExactStart(1, true,
                position => Check(draws.Dequeue() == 99, "Boss callback consumes CRT"),
                (index, type, position) =>
                {
                    observedType = type;
                    Check(draws.Dequeue() == 98, "ordinary callback consumes CRT");
                },
                () => { },
                (index, tile) => Check(draws.Dequeue() == 97, "player callback consumes CRT"),
                (index, tile) => { });
            Check(observedType == 3 && result == (4, 1) && draws.Count == 0,
                "draws are not precomputed across callbacks");
        }

        [Test]
        public void MissingBossTemplateOmitsOnlyItsInitialCandidateDraws()
        {
            var draws = new Queue<int>(new[] { 0, 1 });
            bool created = false;
            (int Player, int Boss) result = Make(draws, (x, y) => 3).ExactStart(0, false,
                position => created = true, (index, type, position) => { }, () => { },
                (index, tile) => { }, (index, tile) => { });
            Check(!created && result == (0, 1) && draws.Count == 0, "conditional Boss branch");
        }

        [Test]
        public void StartTilesMatchAllSixOriginalIntegerPairs()
        {
            Check(GhostHuntSpawn.Starts.SequenceEqual(new[]
            {
                (72, 7), (89, 97), (203, 99), (6, 182), (181, 212), (107, 271),
            }), "5F4338 original table");
        }

        [Test]
        public void UnorderedNativeLengthRetriesInsteadOfAcceptingNan()
        {
            var draws = new Queue<int>(new[] { 0, 0, 1, 0 });
            int calls = 0;
            var spawn = new GhostHuntSpawn(10, 20, () => draws.Dequeue(), (x, y) => 3,
                (x, y) => new GameBoxVector3(x, 0, 0), new[] { GameBoxVector3.Zero }, 100,
                (position, fixedPosition) => ++calls == 1 ? double.NaN : 100);
            Check(spawn.StartOrRespawnCandidate().X == 1 && draws.Count == 0, "native JB unordered");
        }

        [Test]
        public void CrtSeedOneCoordinatesUseTwoDrawsRatherThanFreeListIndex()
        {
            uint state = 1;
            int draws = 0;
            int Next()
            {
                draws++;
                state = unchecked(state * 214013 + 2531011);
                return (int)((state >> 16) & 32767);
            }
            var spawn = new GhostHuntSpawn(10, 20, Next, (x, y) => 3,
                (x, y) => new GameBoxVector3(x, 0, y), Array.Empty<GameBoxVector3>(), 100,
                ControlledIntegerLength);
            Check(spawn.StartOrRespawnCandidate() == new GameBoxVector3(1, 0, 7) && draws == 2,
                "41/18467 reduced by distinct dimensions");
        }

        private static GhostHuntSpawn Make(Queue<int> draws, Func<int, int, byte> distance,
            Func<int, int, GameBoxVector3> center = null, GameBoxVector3[] fixedPositions = null,
            float freeRangeL = 100f)
        {
            return new GhostHuntSpawn(10, 20, () => draws.Dequeue(), distance,
                center ?? ((x, y) => new GameBoxVector3(x, 0, y)),
                fixedPositions ?? Array.Empty<GameBoxVector3>(), freeRangeL, ControlledIntegerLength);
        }

        private static double ControlledIntegerLength(GameBoxVector3 a, GameBoxVector3 b)
        {
            // Literal integer vectors are independent of the production helper;
            // A engine's sqrt last-bit behavior remains outside this fixture.
            float x = a.X - b.X;
            float y = a.Y - b.Y;
            float z = a.Z - b.Z;
            return Math.Sqrt((double)x * x + (double)y * y + (double)z * z);
        }

        private static void Check(bool condition, string reason)
        {
            Assert.That(condition, Is.True, reason);
        }
    }
}
#endif
