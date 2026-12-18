// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Core.Contract.Constants;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using GamePlay;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools.Constraints;
    using Is = UnityEngine.TestTools.Constraints.Is;
    using NativeObb = GamePlay.Pal3SceneNavigationMap.NativeObb;
    using ObjectSnapshot = GamePlay.Pal3SceneNavigationMap.ObjectSnapshot;

    public sealed class Pal3SceneNavigationMapTests
    {
        [TestCase(0f)]
        [TestCase(-2f)]
        [TestCase(2f)]
        public void JumpFlightClearsTheHigherBankByFiftyNativeUnits(float rise)
        {
            var start = new Vector3(0, 5, 0);
            var end = new Vector3(8, 5 + rise, 0);
            var flight = new PlayerGamePlayManager.JumpFlight(start, end);
            float apex = Mathf.Sqrt(2 * (2.5f + Mathf.Max(0, rise)) / 24.5f);
            float descent = Mathf.Sqrt(2 * (2.5f + Mathf.Max(0, -rise)) / 24.5f);
            Assert.That(flight.Duration, Is.EqualTo(apex + descent).Within(.00001f));
            Assert.That(flight.Position(apex / flight.Duration).y, Is.EqualTo(Mathf.Max(start.y, end.y) + 2.5f).Within(.0001f));
            Assert.That(flight.Position(.5f).x, Is.EqualTo(4f));
            Assert.That(flight.Position(0), Is.EqualTo(start));
            Assert.That(flight.Position(1), Is.EqualTo(end));
        }

        [TestCase(107, 102, false, 107)]
        [TestCase(107, 102, true, 102)]
        [TestCase(0, 106, false, 0)]
        [TestCase(0, 108, true, 108)]
        [TestCase(101, 0, true, 0)]
        public void DivineTreePortalChoosesOnlyTheRequestedDirection(int upper, int lower, bool jumped, int expected)
        {
            Assert.That(Scene.SceneObjects.DivineTreePortalObject.SelectScript(upper, lower, jumped), Is.EqualTo(expected));
        }

        [TestCase(false, 4)]
        [TestCase(true, 7)]
        public void DivineTreePortalJumpRayUsesLastFloorBeforeBlockedCell(bool jumpable, int expectedX)
        {
            var map = Map(Array.Empty<ScnObjectInfo>(), Array.Empty<ObjectSnapshot>(), tile: (_, x, _) =>
                new NavTile
                {
                    DistanceToNearestObstacle = (byte)(x == 5 ? 1 : 3),
                    FloorType = jumpable && x == 5 ? FloorType.Jumpable : FloorType.Default,
                });
            Assert.That(map.FindReachableJumpTile(0, new Vector2Int(3, 4), new Vector2Int(7, 4)),
                Is.EqualTo(new Vector2Int(expectedX, 4)));
        }

        [Test]
        public void DivineTreePortalGroundDoesNotOverrideNativeJumpObstacles()
        {
            ScnObjectInfo lotus = Info(38);
            var map = Map(new[] { lotus }, new[] { Snapshot(lotus, nonBlocking: true) }, distance: 0);
            var start = new Vector2Int(30, 30);
            Assert.That(map.CanGoTile(0, 30, 30), Is.True);
            Assert.That(map.CanGoTile(0, 31, 30), Is.True);
            Assert.That(map.FindReachableJumpTile(0, start, start + Vector2Int.right), Is.EqualTo(start));
        }

        [TestCase(5)]
        [TestCase(7)]
        [TestCase(19)]
        [TestCase(22)]
        [TestCase(34)]
        [TestCase(37)]
        [TestCase(38)]
        [TestCase(40)]
        public void MovementUsesTheFullPal3OrDispatch(int type)
        {
            ScnObjectInfo info = Info(type);
            var states = new[] { Snapshot(info, nonBlocking: true) };
            var map = Map(new[] { info }, states, distance: 0);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            Assert.That(map.CanGoTile(0, 30, 30), Is.True,
                "Ordinary movement ORs passable mechanisms with blocked native NAV.");
            states[0] = Snapshot(info, nonBlocking: false);
            map.Refresh();
            Assert.That(map.CanGoTile(0, 30, 30), Is.False);
            states[0] = Snapshot(info, nonBlocking: true, active: false);
            map.Refresh();
            Assert.That(map.CanGoTile(0, 30, 30), Is.False,
                "An inactive owner must not bridge blocked NAV.");
        }

        [Test]
        public void RepeatedInvestigationReusesAuthoredModelPaths()
        {
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(Directory.GetCurrentDirectory(), hash, 936);
            var objects = new[] { Info(11, 1), Info(11, 2), Info(11, 3) };
            objects[0].Name = "_local.pol";
            objects[1].Name = "shared.cvd";
            objects[2].Name = "item";
            var scene = new ScnSceneInfo { CityName = "m01", Model = "1" };
            var file = new ScnFile(scene, Array.Empty<ScnNpcInfo>(), objects);
            var nav = new NavFile(new[] { Layer(3) }, Array.Empty<NavMeshData>());
            var map = Pal3SceneNavigationMap.FromAuthoredScene(file, nav, files, 936);
            var ray = new Ray(Vector3.zero, Vector3.forward);
            for (int i = 0; i < objects.Length; i++)
                Assert.That(map.TryGetInvestigationRayHitAt(i, ray, out _), Is.False);
            Assert.That(map.UnsupportedObjectIds, Is.EquivalentTo(new[] { 1, 2, 3 }));
            Assert.That(() => GC.KeepAlive(new byte[256]), Is.AllocatingGCMemory());
            Assert.That(() =>
            {
                for (int i = 0; i < objects.Length; i++)
                    map.TryGetInvestigationRayHitAt(i, ray, out _);
            }, Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void WalkableBoxesOrButOrdinaryBoxesAndWithStaticNav()
        {
            ScnObjectInfo info = Info(11);
            info.Parameters[0] = 1;
            var states = new[] { Snapshot(info) };
            Assert.That(Map(new[] { info }, states, distance: 0).CanGoTile(0, 30, 30), Is.True);
            info.Parameters = new int[6];
            states[0] = Snapshot(info, nonBlocking: true);
            Assert.That(Map(new[] { info }, states, distance: 0).CanGoTile(0, 30, 30), Is.False);
            states[0] = Snapshot(info, nonBlocking: false);
            Assert.That(Map(new[] { info }, states, distance: 3).CanGoTile(0, 30, 30), Is.False);
        }

        [Test]
        public void SavePointUsesPal3CircleAndOverridesTheRawNonBlockingFlag()
        {
            ScnObjectInfo info = Info(42);
            info.Name = "+2";
            info.IsNonBlocking = 1;
            var states = new[] { Snapshot(info) };
            var map = Map(new[] { info }, states);
            Assert.That(Pal3SceneNavigationMap.TryGetFixedBounds(info, out NativeObb box), Is.True);
            Assert.That(box.Size, Is.EqualTo(new Vector3(48f, 60f, 48f)));
            Assert.That(map.CanGoTile(0, 30, 30), Is.False);
            Assert.That(map.GetOwner(0, 33, 30), Is.Zero);
            Assert.That(map.GetOwner(0, 32, 32), Is.Zero);
            Assert.That(map.GetOwner(0, 33, 31), Is.EqualTo(-1));
            Assert.That(map.GetOwner(0, 34, 30), Is.EqualTo(-1),
                "PAL3 uses a radius-three disk, unlike PAL3A's reduced AABB.");
        }

        [Test]
        public void InvestigationIgnoresOnlyTheTargetSavePointOwnerAndKeepsStaticWalls()
        {
            ScnObjectInfo point = Info(42, id: 90);
            point.Name = "+2";
            var states = new[] { Snapshot(point) };
            var map = Map(new[] { point }, states);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            Assert.That(map.CanGoTile(0, 30, 30), Is.False, "Ordinary movement still cannot enter the save point.");
            Assert.That(map.CanGoInteractionTile(0, 30, 30, point.Id), Is.True,
                "The allowed target is its SCN ID, not allocation zero.");
            Assert.That(map.CanGoInteractionTile(0, 30, 30, 0), Is.False);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero, "Investigation must not clear or repaint the object map.");
            Assert.That(Map(new[] { point }, states, distance: 1).CanGoInteractionTile(0, 30, 30, point.Id), Is.False,
                "Ignoring the target allocation cannot erase an authored NAV wall.");
            Assert.That(map.CanGoInteractionTile(1, 30, 30, point.Id), Is.False);
            Assert.That(map.CanGoInteractionTile(0, -1, 30, point.Id), Is.False);
        }

        [Test]
        public void InvestigationCannotIgnoreAnotherAllocationCoveringTheSavePoint()
        {
            ScnObjectInfo point = Info(42, id: 90);
            ScnObjectInfo wall = Info(16, id: 7);
            var states = new[] { Snapshot(point), Snapshot(wall, nonBlocking: false) };
            var map = Map(new[] { point, wall }, states);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(1));
            Assert.That(map.CanGoInteractionTile(0, 30, 30, point.Id), Is.False,
                "A different allocation's obstruction remains authoritative at the target tile.");
        }

        [TestCase(5, true)]
        [TestCase(22, true)]
        [TestCase(7, false)]
        public void InvestigationUsesTheNativeTwoTypeOrDispatch(int type, bool expected)
        {
            ScnObjectInfo info = Info(type, id: 7);
            var map = Map(new[] { info }, new[] { Snapshot(info, nonBlocking: true) }, distance: 1);
            Assert.That(map.CanGoInteractionTile(0, 30, 30, 90), Is.EqualTo(expected));
        }

        [Test]
        public void InactiveLaterAllocationMasksEarlierBlockersAndActivationIsLive()
        {
            ScnObjectInfo first = Info(42, id: 90);
            ScnObjectInfo later = Info(0, id: 7);
            later.IsNonBlocking = 0;
            later.TriggerType = 0;
            var states = new[] { Snapshot(first), Snapshot(later, active: false) };
            var map = Map(new[] { first, later }, states);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(1),
                "Ownership follows authored allocation order, not SCN object ID or serialized ctype.");
            Assert.That(map.CanGoTile(0, 30, 30), Is.True);
            states[1] = Snapshot(later);
            map.Refresh();
            Assert.That(map.CanGoTile(0, 30, 30), Is.False);
            states[1] = Snapshot(later, active: false);
            map.Refresh();
            Assert.That(map.CanGoTile(0, 30, 30), Is.True);
        }

        [Test]
        public void MovingAnOwnerClearsOldCellsWithoutRepaintingAnOverwrittenOwner()
        {
            ScnObjectInfo first = Info(42);
            ScnObjectInfo later = Info(22, id: 3);
            var states = new[] { Snapshot(first), Snapshot(later, nonBlocking: false) };
            var map = Map(new[] { first, later }, states);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(1));
            states[1] = Snapshot(later, nonBlocking: true, position: new Vector3(600f, 0f, 600f));
            map.Refresh();
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(1));
            Assert.That(map.CanGoTile(0, 30, 30), Is.True);
        }

        [Test]
        public void QueriesReadReplacementNavArraysAndUseNativeDistanceOnly()
        {
            NavTile current = new()
            {
                DistanceToNearestObstacle = 1
            };
            var map = Map(Array.Empty<ScnObjectInfo>(), Array.Empty<ObjectSnapshot>(),
                tile: (_, _, _) => current);
            Assert.That(map.CanGoTile(0, 30, 30), Is.False);
            current.DistanceToNearestObstacle = 2;
            current.IsObstacle = true;
            current.FloorType = FloorType.Jumpable;
            Assert.That(map.CanGoTile(0, 30, 30), Is.True,
                "Native NavTileLayer.CanGoTile only checks dist>1; modern floor/physical checks are separate.");
            Assert.That(map.CanGoTile(-1, 30, 30), Is.False);
            Assert.That(map.CanGoTile(0, -1, 30), Is.False);
            Assert.That(map.CanGoTile(1, 30, 30), Is.False);
            Assert.That(map.CanGoTile(0, 64, 30), Is.False);
        }

        [Test]
        public void NarrowObbProjectionPreservesNativeFiveRowAndHalfOpenEdges()
        {
            NavLayer layer = Layer(3);
            var cells = new HashSet<int>();
            Pal3SceneNavigationMap.AddOrientedRect(cells, new[]
            {
                new Vector2Int(10, 10), new Vector2Int(20, 10),
                new Vector2Int(20, 11), new Vector2Int(10, 11)
            }, layer);
            Assert.That(cells, Has.Member(15 + 8 * layer.Width));
            Assert.That(cells, Has.Member(15 + 12 * layer.Width));
            Assert.That(cells, Has.No.Member(15 + 13 * layer.Width));
            Assert.That(cells, Has.No.Member(20 + 10 * layer.Width));
        }

        [Test]
        public void RotatedFootprintsExcludeAabbCornersAndPal3UsesXThenY()
        {
            var info = Info(16);
            info.GameBoxXRotation = 90f;
            info.GameBoxYRotation = 90f;
            Vector3 point = Pal3SceneNavigationMap.NativeRotation(info).MultiplyVector(Vector3.up);
            Assert.That(Vector3.Distance(point, Vector3.right), Is.LessThan(0.00001f));
            info.GameBoxXRotation = 0f;
            info.GameBoxYRotation = 45f;
            var cells = new HashSet<int>();
            Pal3SceneNavigationMap.AddObb(cells, new NativeObb(new Vector3(240f, 12f, 60f),
                Matrix4x4.Translate(new Vector3(360f, 0f, 360f)) * Pal3SceneNavigationMap.NativeRotation(info)), Layer(3));
            Assert.That(cells, Has.Member(30 + 30 * 64));
            Assert.That(cells, Has.No.Member(22 + 22 * 64));
        }

        [Test]
        public void Pal3SizeRulesKeepBridgeAndBoxDifferences()
        {
            Vector3 size = new(120f, 60f, 60f);
            Assert.That(Pal3SceneNavigationMap.AdjustSize(size, Info(7)), Is.EqualTo(new Vector3(174f, 60f, 30f)));
            Assert.That(Pal3SceneNavigationMap.AdjustSize(size, Info(22)), Is.EqualTo(new Vector3(138f, 60f, 42f)));
            Assert.That(Pal3SceneNavigationMap.AdjustSize(size, Info(34)), Is.EqualTo(new Vector3(138f, 60f, 42f)));
            Assert.That(Pal3SceneNavigationMap.AdjustSize(size, Info(19)), Is.EqualTo(new Vector3(78f, 60f, 78f)));
            Assert.That(Pal3SceneNavigationMap.AdjustSize(size, Info(26)), Is.EqualTo(size));
            ScnObjectInfo box = Info(11);
            box.Parameters[0] = 1;
            Assert.That(Pal3SceneNavigationMap.AdjustSize(size, box), Is.EqualTo(new Vector3(150f, 60f, 90f)));
        }

        [Test]
        public void FallingObstacleReplacesItsTriggerRectangleWithBlockingModelCells()
        {
            ScnObjectInfo info = Info(36);
            info.TileMapTriggerRect = new GameBoxRect(4, 4, 6, 6);
            var states = new[] { Snapshot(info) };
            var map = Map(new[] { info }, states);
            Assert.That(map.GetOwner(0, 5, 5), Is.Zero);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            states[0] = new ObjectSnapshot(info, true, new Vector3(360f, 0f, 360f), Matrix4x4.identity,
                nonBlocking: false, fallen: true);
            map.Refresh();
            Assert.That(map.GetOwner(0, 5, 5), Is.EqualTo(-1));
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            Assert.That(map.CanGoTile(0, 30, 30), Is.False);
        }

        [TestCase(5)]
        [TestCase(7)]
        [TestCase(19)]
        [TestCase(33)]
        [TestCase(38)]
        [TestCase(40)]
        public void GroundHeightUsesActiveOwnerRenderHeightWithoutAddingTheActorOffset(int type)
        {
            ScnObjectInfo info = Info(type);
            var states = new[] { Snapshot(info, position: new Vector3(360f, 100f, 360f)) };
            var map = Map(new[] { info }, states, tile: (_, _, _) => new NavTile
            {
                GameBoxYPosition = 200f,
                DistanceToNearestObstacle = 3
            });
            Assert.That(map.TryGetHeight(0, 30, 30, out float height), Is.True);
            Assert.That(height, Is.EqualTo(100f));
            Assert.That(map.GetGroundHeight(0, new Vector3(-18f, 0f, 18f)), Is.EqualTo(5f));
            states[0] = Snapshot(info, active: false, position: new Vector3(360f, 100f, 360f));
            map.Refresh();
            map.TryGetHeight(0, 30, 30, out height);
            Assert.That(height, Is.EqualTo(200f));
        }

        [TestCase(22)]
        [TestCase(34)]
        [TestCase(37)]
        public void PlatformHeightUsesTheHigherNativeFloorOnlyWhenDistanceIsAtLeastTwo(int type)
        {
            ScnObjectInfo info = Info(type);
            var states = new[] { Snapshot(info, position: new Vector3(360f, 100f, 360f)) };
            byte distance = 2;
            var map = Map(new[] { info }, states, tile: (_, _, _) => new NavTile
            {
                GameBoxYPosition = 200f,
                DistanceToNearestObstacle = distance
            });
            map.TryGetHeight(0, 30, 30, out float height);
            Assert.That(height, Is.EqualTo(200f));
            distance = 1;
            map.TryGetHeight(0, 30, 30, out height);
            Assert.That(height, Is.EqualTo(100f));
        }

        [Test]
        public void WalkableBoxHeightPreservesTheShippedWrongRowAndRejectsInvalidMemoryReads()
        {
            ScnObjectInfo box = Info(11);
            box.Parameters[0] = 1;
            var states = new[] { Snapshot(box, position: new Vector3(360f, -50f, 360f)) };
            byte wrongRowDistance = 2;
            var map = Map(new[] { box }, states, tile: (_, _, y) => new NavTile
            {
                GameBoxYPosition = y == 10 ? 50f : 120f,
                DistanceToNearestObstacle = y == 10 ? wrongRowDistance : (byte)2
            });
            map.TryGetHeight(0, 30, 30, out float height);
            Assert.That(height, Is.EqualTo(50f), "Box top10 selects NAV row10, not query row30.");
            wrongRowDistance = 1;
            map.TryGetHeight(0, 30, 30, out height);
            Assert.That(height, Is.EqualTo(10f));
            states[0] = Snapshot(box, position: new Vector3(360f, 100f, 360f));
            map.Refresh();
            Assert.That(map.TryGetHeight(0, 30, 30, out height), Is.False);
            Assert.That(float.IsNaN(height), Is.True);
            Assert.That(float.IsNaN(map.GetGroundHeight(0, new Vector3(-18f, 0f, 18f))), Is.True);
        }

        [Test]
        public void GravityAddsTwentyFourGameBoxUnitsAndOutsideMapHeightIsZero()
        {
            ScnObjectInfo gravity = Info(29);
            var states = new[] { Snapshot(gravity, position: new Vector3(360f, 100f, 360f)) };
            var map = Map(new[] { gravity }, states);
            map.TryGetHeight(0, 30, 30, out float height);
            Assert.That(height, Is.EqualTo(124f));
            Assert.That(map.TryGetHeight(0, -1, 30, out height), Is.False);
            Assert.That(height, Is.Zero);
        }

        [Test]
        public void InvestigationRayUsesRawSavingPointObbInsteadOfItsNavigationDisk()
        {
            ScnObjectInfo info = Info(42);
            info.Name = "+2";
            var states = new[] { Snapshot(info) };
            var map = Map(new[] { info }, states);
            Assert.That(map.GetOwner(0, 32, 30), Is.Zero);
            Ray outsideRawBox = NativeRay(new Vector3(390f, 100f, 460f), new Vector3(0f, -1f, -1f));
            Assert.That(map.TryGetInvestigationRayHit(info.Id, outsideRawBox, out _), Is.False,
                "The navigation radius36GB must not enlarge the raw OBB half-width24GB.");
            Ray hit = NativeRay(new Vector3(460f, 100f, 460f), -Vector3.one);
            Assert.That(map.TryGetInvestigationRayHit(info.Id, hit, out Vector3 center), Is.True);
            Assert.That(center, Is.EqualTo(new Vector3(-18f, 0f, 18f)));
            info.Times = 0;
            states[0] = Snapshot(info);
            map.Refresh();
            Assert.That(map.TryGetInvestigationRayHit(info.Id, hit, out _), Is.False);
        }

        [Test]
        public void InvestigationRayIncludesRawWorldVirtualBoundsWithoutANavigationOwner()
        {
            ScnObjectInfo info = Info(20);
            info.GameBoxBoundsMin = new GameBoxVector3(0f, 0f, 0f);
            info.GameBoxBoundsMax = new GameBoxVector3(10f, 10f, 10f);
            info.GameBoxYRotation = 90f;
            var states = new[] { Snapshot(info) };
            var map = Map(new[] { info }, states);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            Ray ray = NativeRay(Vector3.one * -10f, Vector3.one);
            Assert.That(map.TryGetInvestigationRayHit(info.Id, ray, out Vector3 center), Is.True,
                "PAL3 type20/27 test SCN world AABB directly without the object pose.");
            Assert.That(center, Is.EqualTo(new Vector3(-18f, 0f, 18f)),
                "Native ranking uses render center, not the raw AABB center or ray hit distance.");
            states[0] = Snapshot(info, active: false);
            map.Refresh();
            Assert.That(map.TryGetInvestigationRayHit(info.Id, ray, out _), Is.False);
        }

        [Test]
        public void InvestigationRayFollowsLivePoseButReturnsTheRenderCenterForRanking()
        {
            ScnObjectInfo info = Info(16);
            var states = new[] { Snapshot(info) };
            var map = Map(new[] { info }, states);
            Ray old = NativeRay(new Vector3(460f, 100f, 460f), -Vector3.one);
            Assert.That(map.TryGetInvestigationRayHit(info.Id, old, out _), Is.True);
            states[0] = Snapshot(info, position: new Vector3(360f, 0f, 600f));
            map.Refresh();
            Assert.That(map.TryGetInvestigationRayHit(info.Id, old, out _), Is.False);
            Ray current = NativeRay(new Vector3(460f, 100f, 700f), -Vector3.one);
            Assert.That(map.TryGetInvestigationRayHit(info.Id, current, out Vector3 center), Is.True);
            Assert.That(center, Is.EqualTo(new Vector3(-18f, 0f, 30f)));
            Assert.That(map.TryGetInvestigationRayHit(255, current, out _), Is.False);
        }

        private static Ray NativeRay(Vector3 origin, Vector3 direction) => new(
            new Vector3(-origin.x, origin.y, origin.z) / 20f,
            new Vector3(-direction.x, direction.y, direction.z));

        [Test]
        public void EveryInstalledMazeBuildsAllNativeModelOwners()
        {
            string root = Environment.GetEnvironmentVariable("PAL3_TEST_DATA_ROOT") ??
                Path.GetFullPath("../Game Data/PAL3");
            if (!Directory.Exists(root))
                Assert.Ignore("Original PAL3 data is required.");
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount("basedata/basedata.cpk", 936);
            foreach (string archive in Directory.EnumerateFiles(Path.Combine(root, "scene"))
                .Where(path => path.EndsWith(".cpk", StringComparison.OrdinalIgnoreCase)))
                files.Mount(Path.GetRelativePath(root, archive), 936);
            try
            {
                int sceneCount = 0;
                int savingPoints = 0;
                var unsupported = new List<string>();
                foreach (string path in files.Search(".scn").Where(path =>
                    path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase)))
                {
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    ScnFile scn = new ScnFileReader().Read(reader, 936);
                    int count = scn.ObjectInfos.Count(info => (int)info.Type == 42);
                    if (scn.SceneInfo.SceneType != SceneType.Maze)
                        continue;
                    sceneCount++;
                    savingPoints += count;
                    string navPath = FileConstants.GetNavFileVirtualPath(scn.SceneInfo.CityName, scn.SceneInfo.Model);
                    using var navReader = new SafeBinaryReader(files.ReadAllBytes(navPath));
                    NavFile nav = new NavFileReader().Read(navReader, 936);
                    Pal3SceneNavigationMap map = Pal3SceneNavigationMap.FromAuthoredScene(scn, nav, files, 936);
                    foreach (int id in map.UnsupportedObjectIds)
                    {
                        ScnObjectInfo info = scn.ObjectInfos.First(value => value.Id == id);
                        unsupported.Add($"{path} id{id} type{(int)info.Type} '{info.Name}' active{info.InitActive}");
                    }
                    TestContext.Progress.WriteLine($"PAL3 savepoint owners {scn.SceneInfo.CityName}/{scn.SceneInfo.SceneName}: {scn.ObjectInfos.Length} records");
                }
                Assert.That(sceneCount, Is.EqualTo(107));
                Assert.That(savingPoints, Is.EqualTo(94));
                Assert.That(unsupported, Is.Empty, string.Join("\n", unsupported));
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        private static Pal3SceneNavigationMap Map(ScnObjectInfo[] authored, ObjectSnapshot[] states,
            byte distance = 3, Func<int, int, int, NavTile?> tile = null) => new(
                new ScnSceneInfo { CityName = "m01", SceneName = "1" }, new[] { Layer(distance) },
                authored, index => states[index],
                (info, _) => Pal3SceneNavigationMap.TryGetFixedBounds(info, out NativeObb box)
                    ? box : new NativeObb(new Vector3(120f, 60f, 60f), Matrix4x4.identity), tile);

        private static NavLayer Layer(byte distance)
        {
            var layer = new NavLayer { Width = 64, Height = 64, Tiles = new NavTile[64 * 64] };
            for (int i = 0; i < layer.Tiles.Length; i++)
                layer.Tiles[i].DistanceToNearestObstacle = distance;
            return layer;
        }

        private static ScnObjectInfo Info(int type, int id = 1) => new()
        {
            Id = (byte)id,
            Type = (SceneObjectType)type,
            Name = "test.pol",
            LayerIndex = 0,
            InitActive = 1,
            Times = 255,
            Parameters = new int[6],
            GameBoxPosition = new GameBoxVector3(360f, 0f, 360f),
            TileMapTriggerRect = new GameBoxRect(28, 28, 32, 32),
        };

        private static ObjectSnapshot Snapshot(ScnObjectInfo info, bool active = true,
            bool? nonBlocking = null, Vector3? position = null) => new(info, active,
                position ?? new Vector3(info.GameBoxPosition.X, info.GameBoxPosition.Y, info.GameBoxPosition.Z),
                Pal3SceneNavigationMap.NativeRotation(info), nonBlocking: nonBlocking);
    }
}
#endif
