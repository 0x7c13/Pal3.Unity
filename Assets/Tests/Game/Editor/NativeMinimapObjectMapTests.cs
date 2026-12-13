// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using UnityEngine;
    using ObjectSnapshot = GameSystems.Minimap.NativeMinimapObjectMap.ObjectSnapshot;
    using NativeObb = GameSystems.Minimap.NativeMinimapObjectMap.NativeObb;

    public sealed class NativeMinimapObjectMapTests
    {
        [Test]
        public void AnInactiveLaterOwnerStillMasksAnEarlierMechanism()
        {
            ScnObjectInfo[] objects = { Object(1, 32), Object(2, 0) };
            objects[0].TileMapTriggerRect = new GameBoxRect(5, 5, 10, 10);
            objects[1].TileMapTriggerRect = new GameBoxRect(6, 6, 8, 8);
            ObjectSnapshot[] snapshots = { Snapshot(objects[0]), Snapshot(objects[1], active: false) };
            var map = Map(objects, snapshots);
            Assert.That(map.IsCyan(0, 5, 5, 1), Is.True,
                "The native collision type is recomputed even when serialized TriggerType is zero.");
            Assert.That(map.GetOwner(0, 6, 6), Is.EqualTo(1));
            Assert.That(map.IsCyan(0, 6, 6, 1), Is.False);
            snapshots[1] = Snapshot(objects[1]);
            Assert.That(map.Refresh(), Is.True);
            Assert.That(map.IsCyan(0, 6, 6, 1), Is.False, "An ordinary trigger does not become cyan.");
        }

        [Test]
        public void CyanIsRestrictedToTheOrdinaryMazeLowerMap()
        {
            ScnObjectInfo[] objects = { Object(1, 32), Object(2, 32, layer: 1) };
            ObjectSnapshot[] states = objects.Select(info => Snapshot(info)).ToArray();
            var map = Map(objects, states);
            Assert.That(map.IsCyan(0, 12, 12, 1), Is.True);
            Assert.That(map.IsCyan(1, 12, 12, 1), Is.False);
            var town = Map(objects, states, sceneType: SceneType.OutDoor);
            Assert.That(town.IsCyan(0, 12, 12, 1), Is.False);
        }

        [Test]
        public void TheM05PlatformUsesRuntimePassabilityAndNavDistance()
        {
            ScnObjectInfo[] objects = { Object(1, 22) };
            ObjectSnapshot[] states = { Snapshot(objects[0], nonBlocking: false) };
            var map = Map(objects, states, "m05", "4");
            Assert.That(map.IsCyan(0, 12, 12, 0), Is.False);
            Assert.That(map.IsCyan(0, 12, 12, 1), Is.True);
            states[0] = Snapshot(objects[0], nonBlocking: true);
            Assert.That(map.Refresh(), Is.True);
            Assert.That(map.IsCyan(0, 12, 12, 2), Is.False);
        }

        [Test]
        public void TheM06RoadAppearsAfterAnAcceptedInteractionAndM18NeverAppears()
        {
            ScnObjectInfo[] objects = { Object(1, 49) };
            ObjectSnapshot[] states = { Snapshot(objects[0], count: 0) };
            var map = Map(objects, states, "m06", "2");
            Assert.That(map.IsCyan(0, 12, 12, 1), Is.False);
            states[0] = Snapshot(objects[0], count: 1);
            Assert.That(map.Refresh(), Is.True);
            Assert.That(map.IsCyan(0, 12, 12, 1), Is.True);
            Assert.That(Map(objects, states, "m18", "2").IsCyan(0, 12, 12, 1), Is.False);
        }

        [Test]
        public void ClimbableMarkersUseTheCurrentPositionAndRequireExploration()
        {
            ScnObjectInfo[] objects = { Object(1, 15), Object(2, 15) };
            objects[0].ScriptId = 1;
            var position = new Vector3(480f, 0f, 480f);
            ObjectSnapshot[] states = { Snapshot(objects[0], position: position), Snapshot(objects[1], position: position) };
            var map = Map(objects, states);
            var exploration = new MinimapLayerExploration(0, 64, 64);
            exploration.Reveal(1, 1);
            Assert.That(map.GetClimbableMarkerCenters(0, exploration), Is.Empty);
            exploration.Reveal(40, 40);
            Assert.That(map.GetClimbableMarkerCenters(0, exploration),
                Is.EqualTo(new[] { new Vector2Int(160, 160) }));
            states[0] = Snapshot(objects[0], active: false, position: position);
            map.Refresh();
            Assert.That(map.GetClimbableMarkerCenters(0, exploration), Is.Empty);
        }

        [Test]
        public void RotatedFootprintsLeaveTheBoundingRectangleCornersEmpty()
        {
            NavLayer layer = Layer();
            var info = Object(1, 52);
            info.GameBoxYRotation = 45f;
            var box = new NativeObb(new Vector3(240f, 12f, 60f),
                Matrix4x4.Translate(new Vector3(360f, 0f, 360f)) * NativeMinimapObjectMap.NativeRotation(info));
            var cells = new HashSet<int>();
            NativeMinimapObjectMap.AddObb(cells, box, layer);
            Assert.That(cells, Has.Member(30 + 30 * layer.Width));
            Assert.That(cells, Has.No.Member(22 + 22 * layer.Width),
                "An axis-aligned bounding box would incorrectly paint this corner.");
        }

        [Test]
        public void NativeThinFootprintsExpandAcrossFiveRowsAndKeepHalfOpenEdges()
        {
            NavLayer layer = Layer();
            var cells = new HashSet<int>();
            NativeMinimapObjectMap.AddOrientedRect(cells, new[]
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
        public void MovingAnOwnerClearsItsOldCellsWithoutResurrectingAnEarlierOwner()
        {
            ScnObjectInfo[] objects = { Object(1, 32), Object(2, 49) };
            objects[0].TileMapTriggerRect = new GameBoxRect(5, 5, 50, 50);
            ObjectSnapshot[] states = objects.Select(info => Snapshot(info)).ToArray();
            var map = Map(objects, states);
            Assert.That(map.GetOwner(0, 12, 12), Is.EqualTo(1));
            states[1] = Snapshot(objects[1], position: new Vector3(360f, 0f, 360f));
            map.Refresh();
            Assert.That(map.GetOwner(0, 12, 12), Is.EqualTo(-1));
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(1));
        }

        [Test]
        public void ThreePhaseFootprintsOverrideLowerNavDistance()
        {
            ScnObjectInfo[] objects = { Object(1, 54) };
            ObjectSnapshot[] states = { Snapshot(objects[0]) };
            var map = Map(objects, states);
            Assert.That(map.GetDistance(0, 12, 12, 0), Is.EqualTo(3));
            Assert.That(map.GetDistance(1, 12, 12, 1), Is.EqualTo(1));
            states[0] = Snapshot(objects[0], position: new Vector3(360f, 0f, 360f));
            map.Refresh();
            Assert.That(map.GetDistance(0, 12, 12, 3), Is.EqualTo(0));
            Assert.That(map.GetDistance(0, 30, 30, 0), Is.EqualTo(3));
        }

        [Test]
        public void Pal3AToggleSwitchesUseTheirModelInsteadOfThePal3WishingPoolBox()
        {
            ScnObjectInfo toggle = Object(1, 27);
            toggle.GameBoxBoundsMin = new GameBoxVector3(-999f, -999f, -999f);
            toggle.GameBoxBoundsMax = new GameBoxVector3(999f, 999f, 999f);
            Assert.That(NativeMinimapObjectMap.TryGetFixedBounds(toggle, out _), Is.False,
                "The 109 installed PAL3A type-27 records are model-backed toggle switches.");
            toggle.Type = SceneObjectType.VirtualInvestigationTrigger;
            Assert.That(NativeMinimapObjectMap.TryGetFixedBounds(toggle, out NativeObb box), Is.True);
            Assert.That(box.Size, Is.EqualTo(new Vector3(1998f, 1998f, 1998f)));
        }

        [Test]
        public void NativeSavePointBoundsMaskMechanismsEvenWhenTheSavePointIsInactive()
        {
            ScnObjectInfo[] objects = { Object(1, 32), Object(2, 42) };
            objects[0].TileMapTriggerRect = new GameBoxRect(5, 5, 20, 20);
            objects[1].Name = "+";
            objects[1].EffectModelType = 2;
            ObjectSnapshot[] states = { Snapshot(objects[0]), Snapshot(objects[1], active: false) };
            var map = Map(objects, states);
            Assert.That(map.UnsupportedObjectIds, Is.Empty);
            Assert.That(NativeMinimapObjectMap.TryGetFixedBounds(objects[1], out NativeObb box), Is.True);
            Assert.That(box.Size, Is.EqualTo(new Vector3(48f, 60f, 48f)));
            // Native type42 applies 0.6 to the original 48 GB OBB, then fills
            // the inclusive AABB trunc((144 +/- 14.4) / 12) = [10,13].
            Assert.That(map.GetOwner(0, 10, 10), Is.EqualTo(1));
            Assert.That(map.GetOwner(0, 13, 13), Is.EqualTo(1));
            Assert.That(map.GetOwner(0, 9, 10), Is.EqualTo(0));
            Assert.That(map.GetOwner(0, 14, 13), Is.EqualTo(0));
            Assert.That(map.IsCyan(0, 12, 12, 1), Is.False);
        }

        [Test]
        public void InstalledSavePointsUseTheNativeEffectClassAndToggleSwitchesHaveGeometry()
        {
            CpkFileSystem files = OpenData();
            try
            {
                files.Mount("scene/SCN.CPK", 936);
                int savePoints = 0;
                int toggles = 0;
                int flowers = 0;
                foreach (string path in files.Search(".scn").Where(path =>
                             path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase)))
                {
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    ScnFile file = new ScnFileReader().Read(reader, 936);
                    flowers += file.ObjectInfos.Count(info => (int)info.Type == 37);
                    if (file.SceneInfo.SceneType != SceneType.Maze)
                        continue;
                    foreach (ScnObjectInfo info in file.ObjectInfos)
                    {
                        if ((int)info.Type == 42)
                        {
                            savePoints++;
                            Assert.That(info.Name, Is.EqualTo("+"), path);
                            Assert.That(info.EffectModelType, Is.EqualTo(2), path);
                            Assert.That(NativeMinimapObjectMap.TryGetFixedBounds(info, out NativeObb box), Is.True, path);
                            Assert.That(box.Size, Is.EqualTo(new Vector3(48f, 60f, 48f)), path);
                        }
                        else if ((int)info.Type == 27)
                        {
                            toggles++;
                            Assert.That(info.Name, Is.Not.Empty, path);
                            Assert.That(NativeMinimapObjectMap.TryGetFixedBounds(info, out _), Is.False, path);
                        }
                    }
                }
                Assert.That(savePoints, Is.GreaterThan(0));
                Assert.That(toggles, Is.GreaterThan(0));
                Assert.That(flowers, Is.Zero, "The PAL3A type-37 entry is unused legacy code.");
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [Test]
        public void PolBoundsUseTheNativeAuthoredBoundsInsteadOfRenderedVertices()
        {
            var mesh = new PolMesh
            {
                GameBoxBoundsMin = new GameBoxVector3(-120, -3, -24),
                GameBoxBoundsMax = new GameBoxVector3(120, 9, 24),
                VertexInfo = new PolVertexInfo { GameBoxPositions = new[] { GameBoxVector3.Zero } }
            };
            var file = new PolFile(100, new PolGeometryNode[1], new[] { mesh }, Array.Empty<TagNode>());
            NativeObb box = NativeMinimapObjectMap.FromPol(file).Value;
            Assert.That(box.Size, Is.EqualTo(new Vector3(240, 12, 48)));
            Assert.That(box.Transform.MultiplyPoint3x4(Vector3.zero), Is.EqualTo(new Vector3(0, 3, 0)));
        }

        [Test]
        public void TotalPolBoundsIncludeAllMeshesForMainAndSecondaryModels()
        {
            var file = new PolFile(100, new PolGeometryNode[2], new[]
            {
                new PolMesh
                {
                    GameBoxBoundsMin = new GameBoxVector3(-50, -10, -20),
                    GameBoxBoundsMax = new GameBoxVector3(-30, 10, 20),
                },
                new PolMesh
                {
                    GameBoxBoundsMin = new GameBoxVector3(30, 0, -5),
                    GameBoxBoundsMax = new GameBoxVector3(70, 30, 5),
                },
            }, Array.Empty<TagNode>());
            NativeObb box = NativeMinimapObjectMap.FromPol(file).Value;
            Assert.That(box.Size, Is.EqualTo(new Vector3(120, 40, 40)));
            Assert.That(box.Transform.MultiplyPoint3x4(Vector3.zero), Is.EqualTo(new Vector3(10, 10, 0)));
        }

        [Test]
        public void CvdNativeBoundsIncludeUnreferencedVerticesFromLaterMorphFrames()
        {
            byte[] bytes = BuildCvd();
            using var reader = new SafeBinaryReader(bytes);
            CvdFile file = new CvdFileReader().Read(reader, 936);
            Assert.That(file.RootNodes[0].Mesh.MeshSections[0].FrameVertices[1].Length, Is.EqualTo(3));
            NativeObb box = NativeMinimapObjectMap.FromCvd(file, bytes).Value;
            Assert.That(box.Size, Is.EqualTo(new Vector3(200, 50, 10)));
            Assert.That(Vector3.Distance(box.Transform.MultiplyPoint3x4(Vector3.zero),
                new Vector3(100, 5, -25)), Is.LessThan(0.0001f));
        }

        [Test]
        public void InstalledCvdResourcesKeepAllNativeMorphBounds()
        {
            string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT") ??
                          Path.GetFullPath("../Game Data/PAL3A");
            if (!Directory.Exists(root))
                Assert.Ignore("Original PAL3A data is required.");
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount("basedata/basedata.cpk", 936);
            try
            {
                string[] paths = files.Search("object").Where(path =>
                    path.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase)).ToArray();
                Assert.That(paths.Length, Is.GreaterThan(0));
                foreach (string path in paths)
                {
                    byte[] bytes = files.ReadAllBytes(path);
                    using var reader = new SafeBinaryReader(bytes);
                    CvdFile file = new CvdFileReader().Read(reader, 936);
                    NativeObb? box = NativeMinimapObjectMap.FromCvd(file, bytes);
                    Assert.That(box.HasValue, Is.True, path);
                    Assert.That(box.Value.Size.x, Is.GreaterThanOrEqualTo(0), path);
                    Assert.That(box.Value.Size.y, Is.GreaterThanOrEqualTo(0), path);
                    Assert.That(box.Value.Size.z, Is.GreaterThanOrEqualTo(0), path);
                }
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [Test]
        public void SavingPointQueryAllowsItsAllocationOwnerButNotOtherBlockingObjects()
        {
            ScnObjectInfo[] objects = { Object(90, 42), Object(4, 40) };
            objects[1].GameBoxPosition = new GameBoxVector3(480, 0, 480);
            ObjectSnapshot[] states = objects.Select(info => Snapshot(info)).ToArray();
            NavLayer layer = Layer();
            for (int tile = 0; tile < layer.Tiles.Length; tile++)
                layer.Tiles[tile].DistanceToNearestObstacle = 2;
            var map = new NativeMinimapObjectMap(new ScnSceneInfo { CityName = "m01", SceneName = "1", SceneType = SceneType.Maze },
                new[] { layer }, objects, index => states[index], info => new NativeObb(new Vector3(48, 60, 48), Matrix4x4.identity));
            Assert.That(map.GetOwner(0, 12, 12), Is.Zero, "Allocation index zero is not SCN object ID 90.");
            Assert.That(map.CanGoTile(0, 12, 12, 90), Is.True);
            Assert.That(map.CanGoTile(0, 12, 12, 0), Is.False);
            layer.Tiles[12 + 12 * layer.Width].DistanceToNearestObstacle = 1;
            Assert.That(map.CanGoTile(0, 12, 12, 90), Is.False, "Own occupancy does not bypass the strict static distance > 1.");
            Assert.That(map.GetOwner(0, 13, 12), Is.Zero);
            Assert.That(map.GetOwner(0, 14, 12), Is.EqualTo(-1), "Type42 has native 48 * 0.6 = 28.8 GB navigation bounds.");
            Assert.That(map.GetOwner(0, 41, 40), Is.EqualTo(1),
                "Type40 expands its 48 GB OBB by 18: projected [37,42], with the native ORect right edge excluded.");
            Assert.That(map.GetOwner(0, 42, 40), Is.EqualTo(-1), "The ordinary oriented footprint keeps its half-open right edge.");
        }

        [TestCase(5)]
        [TestCase(7)]
        [TestCase(19)]
        [TestCase(22)]
        [TestCase(34)]
        [TestCase(37)]
        [TestCase(38)]
        [TestCase(40)]
        [TestCase(54)]
        [TestCase(11)]
        public void CommonMovementUsesItsBroaderNativeOrTable(int type)
        {
            ScnObjectInfo[] objects = { Object(61, type) };
            objects[0].Parameters[0] = 1;
            ObjectSnapshot[] states = { Snapshot(objects[0], nonBlocking: true) };
            Assert.That(NativeMinimapObjectMap.EvaluateMovementPassability(false, states[0]), Is.True);
            Assert.That(NativeMinimapObjectMap.EvaluateMovementPassability(true, states[0]), Is.True);
            states[0] = Snapshot(objects[0], nonBlocking: false);
            Assert.That(NativeMinimapObjectMap.EvaluateMovementPassability(true, states[0]), Is.True);
            Assert.That(NativeMinimapObjectMap.EvaluateMovementPassability(false, states[0]), Is.False);
        }

        [Test]
        public void OrdinaryMovementDoesNotExemptTheSavePointAndIgnoresOnlyInactiveOwners()
        {
            ScnObjectInfo[] objects = { Object(90, 42) };
            ObjectSnapshot[] states = { Snapshot(objects[0]) };
            var map = Map(objects, states);
            Assert.That(map.CanGoTile(0, 12, 12, 90, 2), Is.True, "Preline alone ignores its own allocation owner.");
            Assert.That(map.CanGoMovementTile(0, 12, 12, 2), Is.False, "Active type42 still blocks common movement.");
            states[0] = Snapshot(objects[0], active: false);
            map.Refresh();
            Assert.That(map.CanGoMovementTile(0, 12, 12, 2), Is.True);
            Assert.That(map.CanGoTile(0, 12, 12, -1, 2), Is.False, "Preline does not ignore inactive owners.");
        }

        [Test]
        public void OrdinaryMovementTypeFourteenParameterOneZeroPreservesStaticPassability()
        {
            ScnObjectInfo[] objects = { Object(61, 14) };
            ObjectSnapshot[] states = { Snapshot(objects[0], nonBlocking: false) };
            var map = Map(objects, states);
            Assert.That(map.CanGoMovementTile(0, 12, 12, 2), Is.True);
            objects[0].Parameters[1] = 1;
            Assert.That(map.CanGoMovementTile(0, 12, 12, 2), Is.False);
        }

        [TestCase(5)]
        [TestCase(22)]
        [TestCase(0)]
        public void NativePassabilityUsesTheTypeFiveAndTwentyTwoOrException(int type)
        {
            ScnObjectInfo[] objects = { Object(61, type) };
            ObjectSnapshot[] states = { Snapshot(objects[0], active: false, nonBlocking: true) };
            var map = Map(objects, states);
            Assert.That(map.GetOwner(0, 12, 12), Is.Zero);
            Assert.That(map.CanGoTile(0, 12, 12, -1), Is.EqualTo(type is 5 or 22),
                "The native query does not discard inactive owner records; only types5/22 OR static and NonBlocking.");
        }

        [TestCase(5, 2, 2f)]
        [TestCase(5, 0, .5f)]
        [TestCase(19, 2, .5f)]
        [TestCase(22, 2, 2f)]
        [TestCase(22, 0, .5f)]
        [TestCase(29, 2, 1.7f)]
        [TestCase(33, 2, .5f)]
        [TestCase(38, 2, .5f)]
        [TestCase(40, 2, .5f)]
        [TestCase(42, 2, 2f)]
        [TestCase(42, 0, 0f)]
        public void NativeGroundHeightKeepsThePerTypeFloorAndRenderDispatch(int type, int distance, float expected)
        {
            ScnObjectInfo[] objects = { Object(61, type) };
            ObjectSnapshot[] states = { Snapshot(objects[0], position: new Vector3(144, 10, 144)) };
            NavLayer layer = HeightLayer((byte)distance);
            var map = HeightMap(objects, states, layer);
            Assert.That(map.GetOwner(0, 12, 12), Is.Zero);
            Assert.That(map.GetGroundHeight(0, new Vector3(-7.2f, 0, 7.2f)), Is.EqualTo(expected).Within(.0001f));
        }

        [Test]
        public void NativeBoxHeightPreservesTheSafeWrongRowButRejectsUndefinedMemory()
        {
            ScnObjectInfo[] objects = { Object(61, 11) };
            objects[0].Parameters[0] = 1;
            ObjectSnapshot[] states = { Snapshot(objects[0], position: new Vector3(144, 10, 144)) };
            NavLayer layer = HeightLayer(2);
            layer.Tiles[12 + 22 * layer.Width].GameBoxYPosition = 80;
            var map = HeightMap(objects, states, layer);
            Assert.That(map.GetGroundHeight(0, new Vector3(-7.2f, 0, 7.2f)), Is.EqualTo(4f),
                "Raw box height12 plus renderY10 reads native wrong tile row22, not the correct row12.");
            states[0] = Snapshot(objects[0], position: new Vector3(144, 1000, 144));
            map.Refresh();
            Assert.That(float.IsNaN(map.GetGroundHeight(0, new Vector3(-7.2f, 0, 7.2f))), Is.True);
        }

        [Test]
        public void NativeRoadHeightUsesPositiveOddInteractionAndAuthoredHeight()
        {
            ScnObjectInfo[] objects = { Object(61, 49) };
            objects[0].GameBoxPosition.Y = 75;
            ObjectSnapshot[] states = { Snapshot(objects[0], position: new Vector3(144, 10, 144), count: 1, nonBlocking: true) };
            var map = HeightMap(objects, states, HeightLayer(2));
            Assert.That(map.GetGroundHeight(0, new Vector3(-7.2f, 0, 7.2f)), Is.EqualTo(3.75f));
            states[0] = Snapshot(objects[0], position: new Vector3(144, 10, 144), count: 2, nonBlocking: true);
            map.Refresh();
            Assert.That(map.GetGroundHeight(0, new Vector3(-7.2f, 0, 7.2f)), Is.EqualTo(2f));
            states[0] = Snapshot(objects[0], position: new Vector3(144, 10, 144), count: 3, nonBlocking: false);
            map.Refresh();
            Assert.That(map.GetGroundHeight(0, new Vector3(-7.2f, 0, 7.2f)), Is.Zero);
        }

        [Test]
        public void NativeBridgeHeightFindsTheLinkedSwitchWithoutActiveOrLayerFiltering()
        {
            ScnObjectInfo[] objects = { Object(61, 54), Object(62, 55, 1) };
            objects[0].LinkedObjectGroupId = 7;
            objects[1].Parameters[0] = 7;
            objects[1].Parameters[1] = 1;
            objects[1].GameBoxPosition = new GameBoxVector3(480, 0, 480);
            ObjectSnapshot[] states =
            {
                Snapshot(objects[0], position: new Vector3(144, 10, 144)),
                Snapshot(objects[1], active: false),
            };
            var map = HeightMap(objects, states, HeightLayer(2));
            Assert.That(map.GetGroundHeight(0, new Vector3(-7.2f, 0, 7.2f)), Is.EqualTo(2.5f));
            objects[1].Parameters[1] = 0;
            Assert.That(map.GetGroundHeight(0, new Vector3(-7.2f, 0, 7.2f)), Is.EqualTo(2f));
        }

        private static NavLayer HeightLayer(byte distance)
        {
            NavLayer layer = Layer();
            for (int tile = 0; tile < layer.Tiles.Length; tile++)
            {
                layer.Tiles[tile].DistanceToNearestObstacle = distance;
                layer.Tiles[tile].GameBoxYPosition = 40;
            }
            return layer;
        }

        private static NativeMinimapObjectMap HeightMap(ScnObjectInfo[] objects, ObjectSnapshot[] states, NavLayer layer) =>
            new(new ScnSceneInfo { CityName = "m01", SceneName = "1", SceneType = SceneType.Maze },
                new[] { layer, layer }, objects, index => states[index],
                info => new NativeObb(new Vector3(96, 12, 96), Matrix4x4.identity));

        [Test]
        public void NativeRayUsesRawPointObbAndTypeTwentyAuthoredWorldBox()
        {
            ScnObjectInfo[] objects = { Object(61, 42), Object(62, 20) };
            objects[0].Times = objects[1].Times = 255;
            objects[0].Name = "+";
            objects[0].EffectModelType = 2;
            objects[1].GameBoxBoundsMin = new GameBoxVector3(500, -10, 500);
            objects[1].GameBoxBoundsMax = new GameBoxVector3(520, 10, 520);
            ObjectSnapshot[] states = objects.Select(info => Snapshot(info)).ToArray();
            var map = Map(objects, states);
            var pointRay = new Ray(new Vector3(-7.2f, 1, 0), Vector3.forward);
            Assert.That(map.TryGetInvestigationRayHit(61, pointRay, out Vector3 center), Is.True);
            Assert.That(center, Is.EqualTo(new Vector3(-7.2f, 0, 7.2f)));
            var authoredRay = new Ray(new Vector3(-25.5f, 0, 20), Vector3.forward);
            Assert.That(map.TryGetInvestigationRayHit(62, authoredRay, out _), Is.True,
                "Type20 box is authored world coordinates and must not be translated by object render position.");
            states[0] = Snapshot(objects[0], active: false);
            map.Refresh();
            Assert.That(map.TryGetInvestigationRayHit(61, pointRay, out _), Is.False);
        }

        private static ScnObjectInfo Object(byte id, int type, byte layer = 0) => new()
        {
            Id = id,
            Type = (SceneObjectType)type,
            Name = "test.pol",
            InitActive = 1,
            LayerIndex = layer,
            Parameters = new int[6],
            GameBoxPosition = new GameBoxVector3(144, 0, 144),
            TileMapTriggerRect = new GameBoxRect(10, 10, 14, 14)
        };

        private static ObjectSnapshot Snapshot(ScnObjectInfo info, bool active = true,
            Vector3? position = null, int count = 0, bool? nonBlocking = null) => new(info, active,
            position ?? new Vector3(info.GameBoxPosition.X, info.GameBoxPosition.Y, info.GameBoxPosition.Z),
            Matrix4x4.identity, count, nonBlocking);

        private static NavLayer Layer() => new()
        {
            Width = 64,
            Height = 64,
            Tiles = new NavTile[64 * 64]
        };

        private static NativeMinimapObjectMap Map(ScnObjectInfo[] objects, ObjectSnapshot[] states,
            string city = "m01", string scene = "1", SceneType sceneType = SceneType.Maze) =>
            new(new ScnSceneInfo { CityName = city, SceneName = scene, SceneType = sceneType },
                new[] { Layer(), Layer() }, objects, index => states[index],
                info => NativeMinimapObjectMap.TryGetFixedBounds(info, out NativeObb box)
                    ? box : new NativeObb(new Vector3(96, 12, 96), Matrix4x4.identity));

        private static CpkFileSystem OpenData()
        {
            string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT") ??
                          Path.GetFullPath("../Game Data/PAL3A");
            if (!Directory.Exists(root))
                Assert.Ignore("Original PAL3A data is required.");
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount("basedata/basedata.cpk", 936);
            return files;
        }

        private static byte[] BuildCvd()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
            writer.Write(Encoding.ASCII.GetBytes("cvdf"));
            writer.Write(1);
            writer.Write((byte)1);
            for (int track = 0; track < 3; track++)
            {
                writer.Write(1);
                writer.Write((byte)3);
                writer.Write(0f);
                writer.Write(0u);
                int values = track == 0 ? 3 : track == 1 ? 4 : 7;
                for (int i = 0; i < values; i++)
                    writer.Write(track == 1 ? (i == 3 ? 1f : 0f) :
                        track == 2 ? (i < 3 || i == 6 ? 1f : 0f) : 0f);
                writer.Write(new byte[(track == 2 ? 60 : 44) - 8 - values * 4]);
            }
            writer.Write(1f);
            writer.Write(2);
            writer.Write(4);
            for (int frame = 0; frame < 2; frame++)
                for (int vertex = 0; vertex < 4; vertex++)
                {
                    for (int component = 0; component < 5; component++)
                        writer.Write(0f);
                    writer.Write(frame == 1 && vertex == 3 ? 200f : (float)vertex);
                    writer.Write(frame == 1 && vertex == 3 ? 50f : 0f);
                    writer.Write(frame == 1 && vertex == 3 ? 10f : 0f);
                }
            writer.Write(0f);
            writer.Write(1f);
            writer.Write(1);
            writer.Write(new byte[85]);
            writer.Write(1);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)2);
            for (int i = 0; i < 16; i++)
                writer.Write(i % 5 == 0 ? 1f : 0f);
            writer.Write(0);
            return stream.ToArray();
        }
    }
}
#endif
