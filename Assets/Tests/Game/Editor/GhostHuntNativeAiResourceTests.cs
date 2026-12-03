// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Text.RegularExpressions;
    using Core.Contract.Constants;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Gdb;
    using Core.DataReader.Ini;
    using Core.DataReader.Mv3;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using MiniGames;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using V = Core.Primitives.GameBoxVector3;

    [Category("LocalGameData")]
    public sealed class GhostHuntNativeAiResourceTests
    {
        [Test]
        public void ActualFourGhostDefinitionsSelectRangeRatherThanMoveSpeedAndUseTheRealSceneScalars()
        {
            CpkFileSystem files = Open();
            try
            {
                using var dbReader = new SafeBinaryReader(files.ReadAllBytes(FileConstants.CombatDataFolderVirtualPath + "PAL3A_Softstar.gdb"));
                GdbFile db = new GdbFileReader().Read(dbReader, 936);
                string text = Encoding.GetEncoding(936).GetString(files.ReadAllBytes(@"basedata.cpk\datascript\scene.txt"));
                int[] move = { 2, 1, 1, 3 };
                for (int index = 0; index < 4; index++)
                {
                    var actor = db.CombatActorInfos[7814 + index];
                    Assert.That(actor.MoveSpeedLevel, Is.EqualTo(move[index]));
                    Assert.That(actor.MoveRangeLevel, Is.EqualTo(3));
                    Assert.That(actor.ChaseSpeedLevel, Is.EqualTo(0));
                    GhostHuntAiConfig config = GhostHuntAiConfig.Read(key => Scalar(text, key), actor.MoveSpeedLevel, actor.ChaseSpeedLevel, actor.MoveRangeLevel);
                    Assert.That(config.CreatedHomeRange, Is.EqualTo(100f));
                    Assert.That(config.CreatedHomeRange * config.AttackRange, Is.EqualTo(1000f));
                    Assert.That(config.FreeSpeedL * .5f, Is.EqualTo(50f));
                    Assert.That(config.WalkForce * .5f, Is.EqualTo(400f));
                    Assert.That(config.AttackSpeed[0], Is.EqualTo(160f));
                    Assert.That(config.AttackSpeedL, Is.EqualTo(240f));
                    Assert.That(config.RunSpeed, Is.EqualTo(200f));
                    Assert.That(config.RunForce, Is.EqualTo(1200f));
                }
            }
            finally { files.DisposeAllInMemoryArchives(); }
        }

        [Test]
        public void RealStandingHeadersSupplyTheCachedRadiusWhileCurrentActionBoundsRemainIndependent()
        {
            CpkFileSystem files = Open();
            try
            {
                foreach (string actor in new[] { "101", "gh01", "gh02", "gh03", "gh04" })
                {
                    string folder = @"basedata.cpk\role\" + actor + @"\";
                    var ini = new Mv3ConfigFileReader().Read(files.ReadAllBytes(folder + actor + ".ini"), 936);
                    if (actor == "gh04")
                    {
                        Assert.That(ini.ActorActions.Any(item => item.ActionName.Equals("z1", StringComparison.OrdinalIgnoreCase)), Is.False);
                        Assert.That(ini.ActorActions.Any(item => item.ActionName.Equals("z3", StringComparison.OrdinalIgnoreCase)), Is.False);
                    }
                    string action = actor.StartsWith("gh", StringComparison.Ordinal) && actor != "gh04" ? "z1" : "c01";
                    string path = folder + ini.ActorActions.Single(item => item.ActionName.Equals(action, StringComparison.OrdinalIgnoreCase)).ActionFileName;
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    GhostHuntGeometry.Box raw = GhostHuntGeometry.ReadActor(new Mv3FileReader().Read(reader, 936));
                    float radius = GhostHuntAiMath.StandingRadius(raw.NativeSize.x, raw.NativeSize.z);
                    Assert.That(radius, Is.GreaterThan(0f));
                    Assert.That(GhostHuntAiMath.StandingClearance(raw.NativeSize.x, raw.NativeSize.z), Is.InRange(2, 6));
                    if (actor == "101")
                        Assert.That(radius, Is.EqualTo(15.251343f).Within(.000002f));
                    TestContext.Progress.WriteLine(actor + "/" + action + " radiusGB=" + radius.ToString("R", CultureInfo.InvariantCulture));
                }
            }
            finally { files.DisposeAllInMemoryArchives(); }
        }

        [Test]
        public void ActualY01FixedOwnersAndLiveCangoFeedTheSameNativePolicyComponent()
        {
            CpkFileSystem files = Open();
            try
            {
                using var navReader = new SafeBinaryReader(files.ReadAllBytes(@"SCN.CPK\SCN\y01\1\1.nav"));
                NavFile nav = new NavFileReader().Read(navReader, 936);
                using var scnReader = new SafeBinaryReader(files.ReadAllBytes(@"SCN.CPK\SCN\y01\y01_1.scn"));
                ScnFile scn = new ScnFileReader().Read(scnReader, 936);
                Assert.That(scn.ObjectInfos.Length, Is.EqualTo(147));
                Assert.That(scn.ObjectInfos.Count(info => (int)info.Type == 0), Is.EqualTo(139));
                ScnObjectInfo[] fixedObjects = scn.ObjectInfos.Where(info => (int)info.Type == 57 || (int)info.Type == 58).ToArray();
                Assert.That(fixedObjects.Length, Is.EqualTo(8));
                var map = new Tilemap(nav);
                var grid = new GhostHuntGeometry.OwnerGrid(map);
                for (int i = 0; i < fixedObjects.Length; i++)
                {
                    ScnObjectInfo info = fixedObjects[i];
                    Assert.That(info.InitActive, Is.EqualTo(1));
                    Assert.That(info.IsNonBlocking, Is.EqualTo(1));
                    string path = FileConstants.GetGameObjectModelFileVirtualPath(info.Name);
                    using var modelReader = new SafeBinaryReader(files.ReadAllBytes(path));
                    var box = GhostHuntGeometry.ReadPol(new PolFileReader().Read(modelReader, 936));
                    grid.WriteFixed((byte)i, box, info.GameBoxPosition.ToUnityPosition(), info.GameBoxXRotation, info.GameBoxYRotation);
                }
                var layer = nav.Layers.Single();
                Assert.That(layer.Width, Is.EqualTo(210));
                Assert.That(layer.Height, Is.EqualTo(289));
                int blocked = -1;
                var policy = new GhostHuntAiNavigation(layer.Width, layer.Height, layer.GameBoxMinWorldPosition,
                    (x, y) => layer.Tiles[x + y * layer.Width].DistanceToNearestObstacle, (x, y) => layer.Tiles[x + y * layer.Width].GameBoxYPosition,
                    (x, y) =>
                    {
                        byte owner = grid.GetOwner(new Vector2Int(x, y));
                        return owner < 8 ? new GhostHuntAiOwner(true, owner != blocked) : default;
                    });
                int owned = 0, qualified = 0;
                for (int y = 0; y < layer.Height; y++)
                    for (int x = 0; x < layer.Width; x++)
                    {
                        byte owner = grid.GetOwner(new Vector2Int(x, y));
                        if (owner >= 8)
                            continue;
                        owned++;
                        if (layer.Tiles[x + y * layer.Width].DistanceToNearestObstacle < 2)
                            continue;
                        Assert.That(policy.Planner(x, y, 2), Is.True);
                        Assert.That(policy.Ordinary(x, y), Is.True);
                        blocked = owner;
                        Assert.That(policy.Planner(x, y, 2), Is.False);
                        Assert.That(policy.Ordinary(x, y), Is.False);
                        Assert.That(grid.GetOwner(new Vector2Int(x, y)), Is.EqualTo(owner), "Queryinglivecango mustnotrepaintgeometry");
                        blocked = -1;
                        qualified++;
                    }
                Assert.That(owned, Is.GreaterThan(0));
                Assert.That(qualified, Is.GreaterThan(0));
                TestContext.Progress.WriteLine("y01 fixedownerCells=" + owned + " passableOwned=" + qualified);
            }
            finally { files.DisposeAllInMemoryArchives(); }
        }

        private static float Scalar(string text, string key)
        {
            Match line = Regex.Match(text, @"(?m)^[ \t]*" + Regex.Escape(key) + @"[ \t]+\$([^&\r\n]+)&");
            Assert.That(line.Success, Is.True, key);
            return float.Parse(line.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        private static CpkFileSystem Open()
        {
            string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/PAL3A");
            if (!Directory.Exists(root))
                Assert.Ignore("OriginalPAL3Adata isrequired.");
            var crc = new Crc32Hash();
            crc.Init();
            var files = new CpkFileSystem(root, crc, 936);
            files.Mount("basedata/basedata.cpk", 936);
            files.Mount("scene/SCN.CPK", 936);
            return files;
        }
    }
}
#endif
