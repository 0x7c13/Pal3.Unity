// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.DataReader.Ini;
    using Core.DataReader.Mv3;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using Engine.Extensions;
    using GameSystems.Minimap;
    using MiniGames;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using Box = MiniGames.GhostHuntGeometry.Box;

    public sealed class GhostHuntGeometryTests
    {
        [TestCase(0f, false, 2)]
        [TestCase(9f, false, 5)]
        [TestCase(100f, false, 6)]
        [TestCase(100f, true, 2)]
        public void ClearanceAppliesTheFinalNativeClampAndMainActorOverride(float width, bool mainActor, int expected)
        {
            var standing = new Box(new Vector3(width, 1, 0), Matrix4x4.identity);
            Assert.That(GhostHuntGeometry.StandingClearance(standing, mainActor), Is.EqualTo(expected));
        }

        [Test]
        public void ActorHitBoxPreservesActionCenterAndOnlyShrinksXWithoutFacing()
        {
            var action = new Box(new Vector3(4, 6, 8), Matrix4x4.Translate(new Vector3(1, 2, -3)));
            Vector3 position = new(10, -5, 20);
            Box hit = GhostHuntGeometry.ActorBox(action, position);
            Assert.That(Vector3.Distance(hit.Center, new Vector3(11, -3, 17)), Is.LessThan(1e-5f));
            Assert.That(Vector3.Distance(hit.Size, new Vector3(2.4f, 6, 8)), Is.LessThan(1e-5f));
            Assert.That(Vector3.Distance(hit.Transform.MultiplyVector(Vector3.right), Vector3.right), Is.LessThan(1e-5f));
            Assert.That(GhostHuntGeometry.StandingRadius(action), Is.EqualTo(.4f * Mathf.Sqrt(80f)).Within(1e-6f));
        }

        [Test]
        public void ObbCompatibilityKeepsTheNativeCrossOnlySeparationCase()
        {
            // Independently extracted actual 101/Z03 and JG05 sizes. This is a
            // controlled rigid pose, not a claim of a naturally played collision.
            Box actor = Box.FromNative(new Vector3(18.907253f, 68.8755f, 36.18076f), Matrix4x4.identity);
            Matrix4x4 pose = Matrix4x4.identity;
            pose.SetColumn(0, new Vector4(.667802685f, 0, .744338346f, 0));
            pose.SetColumn(1, new Vector4(-.64842199f, -.491036909f, .581748809f, 0));
            pose.SetColumn(2, new Vector4(.365497601f, -.871138768f, -.327915767f, 0));
            pose.SetColumn(3, new Vector4(25.2678327f, -2.19968504f, -40.2755951f, 1));
            Box stone = Box.FromNative(new Vector3(33.22684f, 36.734695f, 34.936768f), pose);
            Vector3 crossAxis = Vector3.Cross(Vector3.up, pose.GetColumn(0));
            float actorMaximum = Corners(actor).Max(point => Vector3.Dot(point, crossAxis));
            float stoneMinimum = Corners(stone).Min(point => Vector3.Dot(point, crossAxis));
            float actorMinimum = Corners(actor).Min(point => Vector3.Dot(point, crossAxis));
            float stoneMaximum = Corners(stone).Max(point => Vector3.Dot(point, crossAxis));
            Assert.That(Math.Max(stoneMinimum - actorMaximum, actorMinimum - stoneMaximum), Is.GreaterThan(2f),
                "The independently projected corners prove a cross-axis separating interval.");
            Assert.That(GhostHuntGeometry.Intersects(actor, stone), Is.True,
                "PAL3's cross-axis branch returns TRUE; PAL3A engine-body equivalence remains a stated boundary.");
            Assert.That(GhostHuntGeometry.Intersects(actor, GhostHuntGeometry.ObjectBox(stone,
                new Vector3(100, 0, 0), 0, 0)), Is.False, "Face-axis separation must still reject.");
        }

        [Test]
        public void WallSegmentsKeepSurfaceDirectionAndDoNotTreatTheWholeVolumeAsAHit()
        {
            var walls = new[] { new GhostHuntGeometry.Wall(1, new Box(Vector3.one * 2, Matrix4x4.identity)) };
            Assert.That(GhostHuntGeometry.TryHitWalls(walls, Vector3.zero, new Vector3(.2f, .3f, .4f), out _), Is.False);
            Assert.That(GhostHuntGeometry.TryHitWalls(walls, Vector3.zero, Vector3.forward * 5, out Vector3 exit), Is.True);
            Assert.That(exit.z, Is.EqualTo(1).Within(1e-6f));
            Assert.That(GhostHuntGeometry.TryHitWalls(walls, Vector3.forward * 5, Vector3.zero, out _), Is.False,
                "The original triangle winding is directional; callers preserve their argument order.");
            Assert.That(GhostHuntGeometry.TryHitWalls(walls, new Vector3(5, 0, 1), new Vector3(5, 0, 2), out Vector3 boundary), Is.True,
                "At t=0 the original from-hit side tests accept zero, even outside the face outline.");
            Assert.That(boundary, Is.EqualTo(new Vector3(5, 0, 1)));
        }

        [Test]
        public void WallsReturnFirstAllocatedFaceHitRatherThanTheNearestSurface()
        {
            var near = new GhostHuntGeometry.Wall(1, new Box(Vector3.one * 2, Matrix4x4.identity));
            var far = new GhostHuntGeometry.Wall(2, new Box(Vector3.one * 2, Matrix4x4.Translate(Vector3.forward * 10)));
            Assert.That(GhostHuntGeometry.TryHitWalls(new[] { far, near }, Vector3.back * 5, Vector3.forward * 20, out Vector3 farHit), Is.True);
            Assert.That(farHit.z, Is.EqualTo(11).Within(1e-5f));
            Assert.That(GhostHuntGeometry.TryHitWalls(new[] { near, far }, Vector3.back * 5, Vector3.forward * 20, out Vector3 nearHit), Is.True);
            Assert.That(nearHit.z, Is.EqualTo(1).Within(1e-5f));
        }

        [Test]
        public void OwnerClearingErasesOverlappingLaterWriterWithoutResurrectingAnEarlierOwner()
        {
            Tilemap map = MakeMap();
            var owners = new GhostHuntGeometry.OwnerGrid(map);
            var rect = new GameBoxRect(3, 3, 5, 5);
            owners.WriteRect(4, rect);
            owners.WriteRect(8, new GameBoxRect(4, 4, 6, 6));
            Assert.That(owners.GetOwner(new Vector2Int(4, 4)), Is.EqualTo(8));
            owners.WriteRect(4, rect, true);
            Assert.That(owners.GetOwner(new Vector2Int(4, 4)), Is.EqualTo(255));
            Assert.That(owners.GetOwner(new Vector2Int(6, 6)), Is.EqualTo(8));
            Assert.Throws<ArgumentOutOfRangeException>(() => owners.WriteRect(255, rect));
        }

        [TestCase(60, false)]
        [TestCase(61, true)]
        [TestCase(63, true)]
        [TestCase(68, false)]
        public void PurchasedRectsUseNativeCurrentAndAdditionalSlots(int type, bool additionalWritten)
        {
            Tilemap map = MakeMap();
            var owners = new GhostHuntGeometry.OwnerGrid(map);
            var stored = new GhostHuntGeometry.PurchasedRects
            {
                Current = new GameBoxRect(1, 1, 3, 3),
                Additional = new GameBoxRect(7, 7, 8, 8),
            };
            owners.WriteRect(7, stored.Current);
            owners.WriteRect(9, stored.Additional);
            owners.UpdatePurchased(7, type, map.GetWorldPosition(new Vector2Int(5, 5), 0), ref stored);
            Assert.That(stored.Current, Is.EqualTo(new GameBoxRect(4, 4, 6, 6)));
            Assert.That(owners.GetOwner(new Vector2Int(2, 2)), Is.EqualTo(255));
            Assert.That(owners.GetOwner(new Vector2Int(5, 5)), Is.EqualTo(7));
            Assert.That(owners.GetOwner(new Vector2Int(8, 8)), Is.EqualTo(additionalWritten ? 7 : 255));
            Assert.That(owners.TouchesPurchased(stored.Current, map.GetWorldPosition(new Vector2Int(7, 7), 0)), Is.True,
                "Inclusive 3x3 rectangles touch at the diagonal corner; a radius sphere would differ.");
            Assert.That(owners.TouchesPurchased(stored.Current, map.GetWorldPosition(new Vector2Int(8, 8), 0)), Is.False);
        }

        [Test]
        [Category("LocalGameData")]
        public void ActualGhostSceneKeepsThe139WallCacheSeparateFromEightRoundOwners()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                ScnFile scn = ReadScene(files);
                NavFile nav = ReadNav(files);
                var map = new Tilemap(nav);
                GhostHuntGeometry.Wall[] walls = GhostHuntGeometry.ReadWalls(scn, map);
                Assert.That(scn.ObjectInfos.Length, Is.EqualTo(147));
                Assert.That(walls.Length, Is.EqualTo(139));
                Assert.That(walls.Select(wall => wall.SourceObjectId), Is.EqualTo(Enumerable.Range(1, 139)));
                Assert.That(walls.All(wall => Math.Abs(wall.Bounds.Size.y - 30f) < 1e-6f), Is.True);
                ScnObjectInfo[] fixedObjects = scn.ObjectInfos.Where(info => (int)info.Type is 57 or 58).ToArray();
                var roundScene = new ScnFile(scn.SceneInfo, scn.NpcInfos, fixedObjects);
                NativeMinimapObjectMap reference = NativeMinimapObjectMap.FromAuthoredScene(roundScene, nav, files, 936);
                var owners = new GhostHuntGeometry.OwnerGrid(map);
                for (int index = 0; index < fixedObjects.Length; index++)
                {
                    ScnObjectInfo info = fixedObjects[index];
                    Box bounds = GhostHuntGeometry.ReadPol(ReadPol(files, @"basedata.cpk\object\" + info.Name));
                    owners.WriteFixed((byte)index, bounds, info.GameBoxPosition.ToUnityPosition(), info.GameBoxXRotation, info.GameBoxYRotation);
                }
                int[] counts = new int[8];
                for (int y = 0; y < nav.Layers[0].Height; y++)
                    for (int x = 0; x < nav.Layers[0].Width; x++)
                    {
                        byte owner = owners.GetOwner(new Vector2Int(x, y));
                        Assert.That(owner == 255 ? -1 : owner, Is.EqualTo(reference.GetOwner(0, x, y)), $"{x},{y}");
                        if (owner != 255)
                            counts[owner]++;
                    }
                TestContext.Progress.WriteLine("Ghost fixed owner counts: " + string.Join(",", counts));
                Assert.That(counts, Is.EqualTo(new[] { 10, 10, 5, 10, 5, 5, 5, 5 }),
                    "These are shrunk fixed footprints with native narrow ORect expansion, not raw world AABBs.");
                Assert.That(GhostHuntGeometry.ReadWalls(scn, map).Length, Is.EqualTo(139),
                    "Creating the eight live owners does not remove the independently cached wall geometry.");
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [Test]
        [Category("LocalGameData")]
        public void ActualTrapModelAndActorHeaderBoundsStayIndependentOfRenderedFacingAndMeshSamples()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                string[] models = { "JG01.POL", "JG03.POL", "JG02.POL", "JG05.POL", "JG04.CVD", "JG06.POL", "JG07.POL", "JG08.POL", "JG09.POL" };
                foreach (string name in models)
                {
                    string path = @"basedata.cpk\object\zg\" + name;
                    byte[] bytes = files.ReadAllBytes(path);
                    using var reader = new SafeBinaryReader(bytes);
                    Box bounds = name.EndsWith("CVD", StringComparison.OrdinalIgnoreCase)
                        ? GhostHuntGeometry.ReadCvd(new CvdFileReader().Read(reader, 936), bytes)
                        : GhostHuntGeometry.ReadPol(new PolFileReader().Read(reader, 936));
                    Assert.That(new[] { bounds.Size.x, bounds.Size.y, bounds.Size.z }.All(value => value > 0f && !float.IsInfinity(value)), Is.True, name);
                }
                Box spear = GhostHuntGeometry.ReadPol(ReadPol(files, @"basedata.cpk\object\zg\JG03.POL"));
                Box fired = GhostHuntGeometry.ObjectBox(spear, new Vector3(1, 2, 3), 90, 37);
                Vector3[] corners = Corners(fired);
                Assert.That((corners.Max(point => point.y) - corners.Min(point => point.y)) / 20f,
                    Is.EqualTo(7.005425f / 20f).Within(1e-5f), "Initial X90 rotates the long spear into the floor plane.");
                string folder = @"basedata.cpk\role\101\";
                var config = new Mv3ConfigFileReader().Read(files.ReadAllBytes(folder + "101.ini"), 936);
                string attackAction = config.ActorActions.Single(item => item.ActionName.Equals("z01", StringComparison.OrdinalIgnoreCase)).ActionFileName;
                using var attackReader = new SafeBinaryReader(files.ReadAllBytes(folder + attackAction));
                Box attack = GhostHuntGeometry.ReadActor(new Mv3FileReader().Read(attackReader, 936));
                Assert.That(attack.Size.x, Is.EqualTo(59.424965f / 20f).Within(1e-5f));
                Assert.That(attack.Size.z, Is.EqualTo(91.918175f / 20f).Within(1e-5f));
                Assert.That(GhostHuntGeometry.StandingRadius(attack), Is.EqualTo(43.78178f / 20f).Within(1e-5f),
                    "This attack-model sample must not be used as the Create-time standing radius.");
                string idleAction = config.ActorActions.Single(item => item.ActionName.Equals("c01", StringComparison.OrdinalIgnoreCase)).ActionFileName;
                using var actorReader = new SafeBinaryReader(files.ReadAllBytes(folder + idleAction));
                Box standing = GhostHuntGeometry.ReadActor(new Mv3FileReader().Read(actorReader, 936));
                Assert.That(standing.Size.x, Is.EqualTo(31.171055f / 20f).Within(1e-5f));
                Assert.That(standing.Size.z, Is.EqualTo(21.957617f / 20f).Within(1e-5f));
                Assert.That(GhostHuntGeometry.StandingRadius(standing), Is.EqualTo(15.251343f / 20f).Within(1e-5f));
                Assert.That(GhostHuntGeometry.StandingClearance(standing, true), Is.EqualTo(2));
                foreach (string actor in new[] { "gh01", "gh02", "gh03", "gh04" })
                {
                    string actorFolder = @"basedata.cpk\role\" + actor + "\\";
                    var actions = new Mv3ConfigFileReader().Read(files.ReadAllBytes(actorFolder + actor + ".ini"), 936);
                    string idle = actor == "gh04" ? "c01" : "z1";
                    string file = actions.ActorActions.Single(item => item.ActionName.Equals(idle, StringComparison.OrdinalIgnoreCase)).ActionFileName;
                    using var ghostReader = new SafeBinaryReader(files.ReadAllBytes(actorFolder + file));
                    Box ghostStanding = GhostHuntGeometry.ReadActor(new Mv3FileReader().Read(ghostReader, 936));
                    Assert.That(GhostHuntGeometry.StandingClearance(ghostStanding), Is.EqualTo(2),
                        actor + " receives the final Role.Create minimum, even when its radius-derived candidate is1.");
                }
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        private static Vector3[] Corners(Box box)
        {
            var points = new Vector3[8];
            for (int i = 0; i < points.Length; i++)
                points[i] = box.NativeTransform.MultiplyPoint3x4(Vector3.Scale(box.NativeSize,
                    new Vector3((i & 1) == 0 ? -.5f : .5f, (i & 2) == 0 ? -.5f : .5f, (i & 4) == 0 ? -.5f : .5f)));
            return points;
        }

        private static Tilemap MakeMap() => new(new NavFile(new[]
        {
            new NavLayer { Width = 12, Height = 12, Tiles = new NavTile[144], GameBoxMinWorldPosition = default },
        }, Array.Empty<NavMeshData>()));

        private static CpkFileSystem OpenFiles()
        {
            string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/PAL3A");
            if (!Directory.Exists(root))
                Assert.Ignore("Original PAL3A data is required.");
            var crc = new Crc32Hash();
            crc.Init();
            var files = new CpkFileSystem(root, crc, 936);
            files.Mount("basedata/basedata.cpk", 936);
            files.Mount("scene/SCN.CPK", 936);
            return files;
        }

        private static ScnFile ReadScene(CpkFileSystem files)
        {
            using var reader = new SafeBinaryReader(files.ReadAllBytes(@"SCN.CPK\SCN\y01\y01_1.scn"));
            return new ScnFileReader().Read(reader, 936);
        }

        private static NavFile ReadNav(CpkFileSystem files)
        {
            using var reader = new SafeBinaryReader(files.ReadAllBytes(@"SCN.CPK\SCN\y01\1\1.nav"));
            return new NavFileReader().Read(reader, 936);
        }

        private static PolFile ReadPol(CpkFileSystem files, string path)
        {
            using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
            return new PolFileReader().Read(reader, 936);
        }
    }
}
#endif
