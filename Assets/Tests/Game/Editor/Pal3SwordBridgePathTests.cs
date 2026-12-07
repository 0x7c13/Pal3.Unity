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
    using System.Threading;
    using System.Threading.Tasks;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using NativeObb = GamePlay.Pal3SceneNavigationMap.NativeObb;
    using ObjectSnapshot = GamePlay.Pal3SceneNavigationMap.ObjectSnapshot;

    public sealed class Pal3SwordBridgePathTests
    {
        [TestCase(true, true, 34, true)]
        [TestCase(false, true, 34, false)]
        [TestCase(true, false, 34, false)]
        [TestCase(true, true, 22, false)]
        public void OnlyAnActiveNonBlockingSwordBridgeAddsScriptPathFloor(bool active, bool nonBlocking, int type, bool addsFloor)
        {
            var fixture = new BridgeFixture(type: type);
            fixture.SetOwner(0, active, nonBlocking);
            Assert.That(fixture.Map.GetOwner(0, BridgeFixture.Goal.x, BridgeFixture.Goal.y), Is.Zero,
                "This is the actual model-raster owner, not a fabricated walkability array.");
            Assert.That(fixture.RawTile(BridgeFixture.Goal).IsWalkable(), Is.False);
            bool[] snapshot = fixture.Map.CaptureSwordBridgeWalkability(0);
            if (addsFloor)
            {
                Assert.That(snapshot, Is.Not.Null);
                Assert.That(snapshot.Length, Is.EqualTo(BridgeFixture.Width * BridgeFixture.Height));
                Assert.That(snapshot[fixture.Index(BridgeFixture.Goal)], Is.True);
                Assert.That(snapshot[fixture.Index(Vector2Int.zero)], Is.False,
                    "A bridge cannot authorize unrelated blocked terrain.");
            }
            else
                Assert.That(snapshot, Is.Null, "No added sword-bridge floor keeps the old path entry unchanged.");
            Assert.That(fixture.Map.CaptureSwordBridgeWalkability(-1), Is.Null);
            Assert.That(fixture.Map.CaptureSwordBridgeWalkability(1), Is.Null,
                "The same object must not add floor on the other NAV layer.");
            Assert.That(fixture.Map.CaptureSwordBridgeWalkability(2), Is.Null);
            fixture.AssertRawNavUnchanged();
        }

        [TestCase(16)]
        [TestCase(34)]
        public void LaterRasterOwnersCanSeverTheBridgeWithoutLosingTheValidRawBlockedGoal(int laterType)
        {
            var fixture = new BridgeFixture(laterType: laterType);
            Assert.That(fixture.Map.GetOwner(0, BridgeFixture.Goal.x, BridgeFixture.Goal.y), Is.Zero);
            Assert.That(fixture.Map.GetOwner(0, 30, 30), Is.EqualTo(1));
            bool[] snapshot = fixture.Map.CaptureSwordBridgeWalkability(0);
            Assert.That(snapshot, Is.Not.Null, "There is still qualified bridge floor on each side of the later owner.");
            Assert.That(snapshot[fixture.Index(BridgeFixture.Goal)], Is.True,
                "The negative path must fail on its middle segment, not at endpoint admission.");
            Assert.That(Enumerable.Range(0, BridgeFixture.Height).All(y => !snapshot[fixture.Index(new Vector2Int(30, y))]), Is.True,
                "The actual later owner's raster forms a full separator across the only bridge floor.");
            Assert.That(fixture.Path(snapshot, requireReachable: true), Is.Empty,
                "Neither a generic active blocker nor a sword bridge with cango=false is new walkable floor.");
            Assert.That(fixture.Path(snapshot, requireReachable: false), Is.Empty,
                "An ordinary script path must reject a disconnected orphan goal even though the bridge admits its endpoint.");

            fixture.SetOwner(1, active: false, nonBlocking: false);
            Assert.That(fixture.Map.GetOwner(0, 30, 30), Is.EqualTo(1),
                "Deactivation changes current qualification, not the allocation-history owner raster.");
            bool[] inactive = fixture.Map.CaptureSwordBridgeWalkability(0);
            Assert.That(inactive, Is.Not.Null);
            Assert.That(inactive[fixture.Index(new Vector2Int(30, 30))], Is.False,
                "An inactive later allocation must not resurrect the overwritten bridge underneath.");
            Assert.That(fixture.Path(inactive, requireReachable: true), Is.Empty);
            Assert.That(fixture.Path(inactive, requireReachable: false), Is.Empty,
                "The permissive planner must not reconnect floor hidden beneath an inactive later owner.");
            fixture.AssertRawNavUnchanged();
        }

        [Test]
        public void ACapturedBridgeMaskAndWorkerPathSurviveLaterOwnerDeactivationWithoutReadingLiveObjects()
        {
            var fixture = new BridgeFixture();
            bool[] captured = fixture.Map.CaptureSwordBridgeWalkability(0);
            Assert.That(captured, Is.Not.Null);
            bool[] identicalValues = (bool[])captured.Clone();
            bool[] anotherCapture = fixture.Map.CaptureSwordBridgeWalkability(0);
            Assert.That(anotherCapture, Is.Not.SameAs(captured));
            CollectionAssert.AreEqual(identicalValues, anotherCapture);
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            Task<Vector2Int[]> worker = Task.Run(() =>
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10)))
                    throw new TimeoutException("The controlled path worker was never released.");
                // Only managed NAV/mask data are passed to the actual worker pathfinder.
                // No Unity object, scene provider or live owner callback is used here.
                return fixture.Path(captured, requireReachable: true);
            });
            try
            {
                Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);
                fixture.SetOwner(0, active: false, nonBlocking: true);
                Assert.That(fixture.Map.CaptureSwordBridgeWalkability(0), Is.Null);
                CollectionAssert.AreEqual(identicalValues, captured,
                    "The array captured before dispatch is independent of later map refreshes.");
                release.Set();
                Assert.That(worker.Wait(TimeSpan.FromSeconds(10)), Is.True);
                Assert.That(worker.Result, Is.Not.Empty);
                Assert.That(worker.Result[^1], Is.EqualTo(BridgeFixture.Goal));
                Assert.That(fixture.Path(null, requireReachable: true), Is.Empty,
                    "A later request without the retired owner's snapshot still uses blocked raw NAV.");
                fixture.AssertRawNavUnchanged();
            }
            finally
            {
                release.Set();
                if (!worker.IsCompleted)
                    Assert.That(worker.Wait(TimeSpan.FromSeconds(10)), Is.True, "No queued worker may escape this test.");
            }
        }

        [Test]
        public void RealBridgeFloorFeedsTheWholePathAndEndpointFallbackWhileDefaultAndStrictObstacleRulesRemain()
        {
            var fixture = new BridgeFixture();
            for (int x = BridgeFixture.Goal.x - 1; x <= BridgeFixture.Goal.x + 1; x++)
                for (int y = BridgeFixture.Goal.y - 1; y <= BridgeFixture.Goal.y + 1; y++)
                {
                    Vector2Int point = new(x, y);
                    Assert.That(fixture.RawTile(point).IsWalkable(), Is.False,
                        "The raw goal and all eight fallback neighbors are really blocked.");
                    Assert.That(fixture.Map.GetOwner(0, x, y), Is.Zero,
                        "The production OBB raster, not just the endpoint, supplies this linked corridor.");
                }
            Assert.That(fixture.Path(null, requireReachable: false), Is.Empty);
            Assert.That(fixture.Path(null, requireReachable: true), Is.Empty);
            bool[] snapshot = fixture.Map.CaptureSwordBridgeWalkability(0);
            Assert.That(snapshot, Is.Not.Null);
            foreach (bool strict in new[] { false, true })
            {
                Vector2Int[] path = fixture.Path(snapshot, strict);
                Assert.That(path, Is.Not.Empty);
                Assert.That(path[^1], Is.EqualTo(BridgeFixture.Goal),
                    "The actual pathfinder must cross blocked raw intermediate tiles and reach the original bridge goal.");
            }

            Vector2Int besideBridge = new(40, 30);
            Assert.That(snapshot[fixture.Index(besideBridge)], Is.False);
            Assert.That(snapshot[fixture.Index(new Vector2Int(39, 30))], Is.True);
            Assert.That(fixture.Path(snapshot, requireReachable: true, goal: besideBridge), Is.Empty,
                "requireReachable retains exact-goal admission and never silently picks a neighbor.");
            Vector2Int[] fallback = fixture.Path(snapshot, requireReachable: false, goal: besideBridge);
            Assert.That(fallback, Is.Not.Empty);
            Vector2Int endpoint = fallback[^1];
            Assert.That(endpoint, Is.Not.EqualTo(besideBridge));
            Assert.That(Math.Max(Math.Abs(endpoint.x - besideBridge.x), Math.Abs(endpoint.y - besideBridge.y)), Is.EqualTo(1));
            Assert.That(snapshot[fixture.Index(endpoint)], Is.True,
                "Fallback must consult the same captured floor, not the still-blocked raw NAV neighbors.");

            var actors = new HashSet<Vector2Int>(Enumerable.Range(0, BridgeFixture.Height)
                .Select(y => new Vector2Int(30, y)));
            Assert.That(fixture.Path(snapshot, requireReachable: true, obstacles: actors), Is.Empty,
                "The floor snapshot does not bypass strict live-actor obstacle input.");
            fixture.AssertRawNavUnchanged();

            var ordinary = new BridgeFixture(allTerrainWalkable: true);
            Vector2Int[] before = ordinary.Path(null, requireReachable: true);
            Assert.That(before, Is.Not.Empty);
            Assert.That(ordinary.Map.CaptureSwordBridgeWalkability(0), Is.Null,
                "When modern terrain already admits every cell, keep the old/default entry rather than returning a needless mask.");
            CollectionAssert.AreEqual(before, ordinary.Path(null, requireReachable: true));
            ordinary.AssertRawNavUnchanged();
        }

        private sealed class BridgeFixture
        {
            internal const int Width = 64;
            internal const int Height = 64;
            internal static readonly Vector2Int Start = new(20, 30);
            internal static readonly Vector2Int Goal = new(38, 30);
            private readonly NavLayer _layer;
            private readonly NavTile[] _originalTiles;
            private readonly ScnObjectInfo[] _infos;
            private readonly ObjectSnapshot[] _states;
            internal readonly Pal3SceneNavigationMap Map;
            private readonly Tilemap _tilemap;

            internal BridgeFixture(int type = 34, int? laterType = null, bool allTerrainWalkable = false)
            {
                _layer = MakeLayer(allTerrainWalkable);
                _layer.Tiles[Start.x + Start.y * Width].DistanceToNearestObstacle = 3;
                _originalTiles = (NavTile[])_layer.Tiles.Clone();
                var layers = new[] { _layer, MakeLayer(false) };
                _tilemap = new Tilemap(new NavFile(layers, Array.Empty<NavMeshData>()));
                _infos = laterType.HasValue ? new[] { Info(type, 1), Info(laterType.Value, 2) } : new[] { Info(type, 1) };
                _states = _infos.Select((info, index) => Snapshot(info, active: true, nonBlocking: index == 0)).ToArray();
                Map = new Pal3SceneNavigationMap(new ScnSceneInfo { CityName = "m22", SceneName = "2" }, layers, _infos,
                    index => _states[index], (info, _) => new NativeObb(
                        info.Id == 1 ? new Vector3(240, 60, 60) : new Vector3(24, 60, 144), Matrix4x4.identity));
            }

            internal int Index(Vector2Int point) => point.x + point.y * Width;

            internal NavTile RawTile(Vector2Int point) => _layer.Tiles[Index(point)];

            internal void SetOwner(int index, bool active, bool nonBlocking)
            {
                _states[index] = Snapshot(_infos[index], active, nonBlocking);
                Map.Refresh();
            }

            internal Vector2Int[] Path(bool[] snapshot, bool requireReachable, Vector2Int? goal = null,
                HashSet<Vector2Int> obstacles = null) => _tilemap.FindPathToTilePositionThreadSafe(
                    Start, goal ?? Goal, 0, obstacles ?? new HashSet<Vector2Int>(), requireReachable, walkability: snapshot);

            internal void AssertRawNavUnchanged() => CollectionAssert.AreEqual(_originalTiles, _layer.Tiles,
                "Capturing/querying script floor must not rewrite raw NAV height, floor, obstacle or distance data.");

            private static NavLayer MakeLayer(bool walkable)
            {
                var result = new NavLayer { Width = Width, Height = Height, Tiles = new NavTile[Width * Height] };
                for (int index = 0; index < result.Tiles.Length; index++)
                    result.Tiles[index] = new NavTile { GameBoxYPosition = 42, DistanceToNearestObstacle = walkable ? (byte)3 : (byte)0 };
                return result;
            }

            private static ScnObjectInfo Info(int type, byte id) => new()
            {
                Id = id,
                Type = (SceneObjectType)type,
                Name = "controlled-bridge.pol",
                LayerIndex = 0,
                InitActive = 1,
                Times = 255,
                Parameters = new int[6],
                GameBoxPosition = new GameBoxVector3(360, 0, 360),
            };

            private static ObjectSnapshot Snapshot(ScnObjectInfo info, bool active, bool nonBlocking) => new(info, active,
                new Vector3(360, 0, 360), Matrix4x4.identity, nonBlocking: nonBlocking);
        }
    }
}
#endif
