// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.IO;
    using System.Linq;
    using System.Text;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using GameSystems.Minimap;
    using Engine.Core.Implementation;
    using Engine.Core.Abstraction;
    using NUnit.Framework;
    using State;

    public sealed class MinimapExplorationTests
    {
        [Test]
        public void MapDistinguishesContoursGroundAndElevatedPaths()
        {
            var layer = new NavLayer
            {
                Width = 64,
                Height = 32,
                Tiles = Enumerable.Range(0, 64 * 32).Select(index => new NavTile
                {
                    DistanceToNearestObstacle = (byte)(index % 64 / 16),
                }).ToArray(),
            };
            var creator = new MinimapTextureCreator(new UnityTextureFactory());
            var ground = creator.CreateMinimapTexture(layer);
            var upper = creator.CreateMinimapTexture(layer, rank: 1);
            try
            {
                Assert.That(ground.Width, Is.EqualTo(256));
                Assert.That(ground.Height, Is.EqualTo(256));
                var native = (UnityEngine.Texture2D)ground.NativeObject;
                var other = (UnityEngine.Texture2D)upper.NativeObject;
                Assert.That((UnityEngine.Color32)native.GetPixel(16, 200), Is.EqualTo(new UnityEngine.Color32(29, 57, 73, 229)));
                Assert.That((UnityEngine.Color32)native.GetPixel(80, 200), Is.EqualTo(new UnityEngine.Color32(218, 144, 69, 245)));
                Assert.That((UnityEngine.Color32)native.GetPixel(144, 200), Is.EqualTo(new UnityEngine.Color32(245, 199, 125, 248)));
                Assert.That(native.GetPixel(208, 200).a, Is.GreaterThan(.9f), "Walkable interiors have a terrain fill.");
                Assert.That(other.GetPixel(16, 200).a, Is.Zero);
                Assert.That((UnityEngine.Color32)other.GetPixel(208, 200), Is.EqualTo(new UnityEngine.Color32(232, 170, 99, 250)));
#if PAL3
                Assert.That(native.GetPixel(255, 200).a, Is.Zero, "PAL3 excludes the last column.");
                Assert.That(native.GetPixel(80, 0).a, Is.Zero, "NAV is flipped into Unity texture coordinates.");
#elif PAL3A
                Assert.That((UnityEngine.Color32)native.GetPixel(255, 200), Is.EqualTo(new UnityEngine.Color32(29, 57, 73, 229)),
                    "PAL3A includes all four borders and shades explored border pixels.");
                Assert.That((UnityEngine.Color32)native.GetPixel(80, 0), Is.EqualTo(new UnityEngine.Color32(29, 57, 73, 229)));
#endif
            }
            finally
            {
                ground.Destroy();
                upper.Destroy();
            }
        }

        [Test]
        public void NativeRevealClipsAfterTextureProjectionAndRefreshesChangedTilesWithoutWalking()
        {
            var layer = new NavLayer
            {
                Width = 64,
                Height = 64,
                Tiles = Enumerable.Range(0, 64 * 64).Select(_ => new NavTile { DistanceToNearestObstacle = 2 }).ToArray(),
            };
            var mask = new MinimapLayerExploration(0, 64, 64);
            var creator = new MinimapTextureCreator(new UnityTextureFactory());
            var texture = creator.CreateMinimapTexture(layer, mask);
            try
            {
                var native = (UnityEngine.Texture2D)texture.NativeObject;
                Assert.That(native.GetPixel(254, 1).a, Is.Zero);
                creator.Reveal(texture, layer, mask, 63, 63);
                Assert.That(native.GetPixel(254, 1).a, Is.GreaterThan(0));
#if PAL3
                Assert.That(native.GetPixel(255, 1).a, Is.Zero);
#elif PAL3A
                Assert.That((UnityEngine.Color32)native.GetPixel(255, 1), Is.EqualTo(new UnityEngine.Color32(29, 57, 73, 229)));
#endif
                Assert.That(mask.IsRevealed(63, 63), Is.True);
                layer.Tiles[63 + 63 * 64].DistanceToNearestObstacle = 0;
                creator.Reveal(texture, layer, mask, 63, 63);
                Assert.That(native.GetPixel(254, 1).r, Is.LessThan(.2f),
                    "Runtime mechanism changes must refresh even when the exploration mask is unchanged.");
            }
            finally
            {
                texture.Destroy();
            }
        }

#if PAL3A
        [Test]
        public void RevealedUpperVoidMatchesRebuiltExploration()
        {
            var layer = new NavLayer
            {
                Width = 64,
                Height = 64,
                Tiles = Enumerable.Range(0, 64 * 64).Select(_ => new NavTile()).ToArray(),
            };
            layer.Tiles[20 + 20 * 64].DistanceToNearestObstacle = 2;
            var mask = new MinimapLayerExploration(1, 64, 64);
            var creator = new MinimapTextureCreator(new UnityTextureFactory());
            var live = creator.CreateMinimapTexture(layer, mask, rank: 1);
            ITexture2D rebuilt = null;
            try
            {
                creator.Reveal(live, layer, mask, 20, 20, 1);
                rebuilt = creator.CreateMinimapTexture(layer, mask.Copy(), rank: 1);
                var liveTexture = (UnityEngine.Texture2D)live.NativeObject;
                var restoredTexture = (UnityEngine.Texture2D)rebuilt.NativeObject;
                CollectionAssert.AreEqual(restoredTexture.GetPixels32(), liveTexture.GetPixels32(),
                    "Restoring the same exploration must preserve the visible terrain.");
                Assert.That(liveTexture.GetPixel(100, 155).a, Is.Zero,
                    "Explored upper-layer void must let the lower map show through.");
                Assert.That((UnityEngine.Color32)liveTexture.GetPixel(240, 15),
                    Is.EqualTo(default(UnityEngine.Color32)), "Unexplored layers stay transparent.");
            }
            finally
            {
                live.Destroy();
                rebuilt?.Destroy();
            }
        }

        [Test]
        public void UpperUnknownPixelsDoNotRevealOrCoverThePrimaryMap()
        {
            var layer = new NavLayer
            {
                Width = 100,
                Height = 100,
                Tiles = Enumerable.Range(0, 10000).Select(_ => new NavTile { DistanceToNearestObstacle = 2 }).ToArray(),
            };
            var mask = new MinimapLayerExploration(0, 100, 100);
            var creator = new MinimapTextureCreator(new UnityTextureFactory());
            var primary = creator.CreateMinimapTexture(layer, mask);
            var secondary = creator.CreateMinimapTexture(layer, mask, 1);
            try
            {
                var ground = (UnityEngine.Texture2D)primary.NativeObject;
                var upper = (UnityEngine.Texture2D)secondary.NativeObject;
                var unknown = default(UnityEngine.Color32);
                Assert.That(ground.GetPixel(240, 15).a, Is.Zero);
                Assert.That((UnityEngine.Color32)upper.GetPixel(240, 15), Is.EqualTo(unknown));
                creator.Reveal(primary, layer, mask, 20, 20);
                creator.Reveal(secondary, layer, mask, 20, 20, 1);
                Assert.That(ground.GetPixel(240, 15).a, Is.Zero);
                Assert.That((UnityEngine.Color32)upper.GetPixel(240, 15), Is.EqualTo(unknown));
                Assert.That((UnityEngine.Color32)upper.GetPixel(50, 205), Is.EqualTo(new UnityEngine.Color32(245, 199, 125, 248)));
                // PAL3A updates explored primary pixels when a bridge/moving
                // object removes their old shading; upper dist0 preserves it.
                int tile = 19 + 19 * layer.Width;
                layer.Tiles[tile].DistanceToNearestObstacle = 3;
                creator.Reveal(primary, layer, mask, 20, 20);
                Assert.That(ground.GetPixel(50, 205).b, Is.GreaterThan(.6f));
                layer.Tiles[tile].DistanceToNearestObstacle = 0;
                creator.Reveal(secondary, layer, mask, 20, 20, 1);
                Assert.That((UnityEngine.Color32)upper.GetPixel(50, 205), Is.EqualTo(new UnityEngine.Color32(245, 199, 125, 248)));
            }
            finally
            {
                primary.Destroy();
                secondary.Destroy();
            }
        }
#endif

        [Test]
        public void WalkingRevealsACircleAndPreservesEarlierAreas()
        {
            var layer = new MinimapLayerExploration(0, 100, 100);
            Assert.That(layer.Reveal(20, 20), Is.True);
            Assert.That(layer.IsRevealed(4, 4), Is.False);
            Assert.That(layer.IsRevealed(36, 20), Is.True);
            Assert.That(layer.IsRevealed(3, 20), Is.False);
            Assert.That(layer.IsRevealed(37, 20), Is.False);
            Assert.That(layer.Reveal(20, 20), Is.False);
            layer.Reveal(80, 80);
            Assert.That(layer.IsRevealed(20, 20), Is.True);
            Assert.That(layer.IsRevealed(80, 80), Is.True);
            Assert.That(layer.IsRevealed(50, 50), Is.False);
        }

        [Test]
        public void OnlyTownsOpenInFullAndPastMazesKeepIndividualMasks()
        {
            var state = new MinimapExplorationState();
            state.VisitedScenes.Add("m09/1");
            state.Enter("m09/1");
            var layer = state.GetMapLayer(0, 100, 100, SceneType.Maze).Mask;
            Assert.That(layer.IsRevealed(99, 99), Is.False);
            layer.Reveal(20, 20);
            state.Enter("q01/q01");
            Assert.That(state.GetMapLayer(0, 100, 100, SceneType.OutDoor).Mask.IsRevealed(99, 99), Is.True);
            var resumed = state.Copy();
            layer.Reveal(90, 90);
            resumed.Enter("m09/1");
            var returned = resumed.GetMapLayer(0, 100, 100, SceneType.Maze).Mask;
            Assert.That(returned.IsRevealed(20, 20), Is.True);
            Assert.That(returned.IsRevealed(90, 90), Is.False);
        }

        [Test]
        public void VisitedRoomKeepsSavedMaskAndOnlyBuildsMissingOrResizedLayers()
        {
            var state = new MinimapExplorationState();
            state.Enter("m03/1");
            state.VisitedScenes.Add(state.CurrentScene);
            var saved = state.GetLayer(0, 9, 7, false);
            saved.Reveal(2, 3, 0);
            byte[] expected = (byte[])saved.Bits.Clone();

            var restored = state.Copy();
            Assert.That(restored.GetLayer(0, 9, 7, true).Bits, Is.EqualTo(expected));
            Assert.That(restored.GetLayer(1, 9, 7, true).IsRevealed(8, 6), Is.True);
            Assert.That(restored.GetLayer(0, 10, 8, true).IsRevealed(9, 7), Is.True);
            Assert.That(restored.Layers.Count, Is.EqualTo(2));
        }

        [Test]
        public void OnlyExtendedMinimapDataRequiresVersionSix()
        {
            var snapshot = new GameSaveSnapshot { City = "m09", Scene = "1", Minimap = new MinimapExplorationState() };
            var legacy = Newtonsoft.Json.Linq.JObject.FromObject(snapshot);
            Assert.That((int)legacy["Version"], Is.EqualTo(GameSaveSnapshot.CurrentVersion));
            Assert.That(legacy["Minimap"]["MazeHistory"], Is.Null);
            Assert.That(legacy["Minimap"]["RevealCurrent"], Is.Null);

            snapshot.Minimap.RevealCurrent = true;
            Assert.That(snapshot.Version, Is.EqualTo(6));
            snapshot.Minimap.RevealCurrent = false;
            snapshot.Minimap.MazeHistory.Add("m03/1", new());
            Assert.That(snapshot.Version, Is.EqualTo(6));
        }

        [Test]
        public void SlotRoundTripKeepsExplorationAndRejectsMalformedMasks()
        {
            string root = Path.Combine(Path.GetTempPath(), "pal3-minimap-" + Guid.NewGuid().ToString("N"));
            try
            {
                var snapshot = new GameSaveSnapshot { City = "m09", Scene = "1", Minimap = new MinimapExplorationState() };
                snapshot.Minimap.Enter("m03/1");
                snapshot.Minimap.GetMapLayer(0, 100, 100, SceneType.Maze).Mask.Reveal(30, 30);
                snapshot.Minimap.Enter("m09/1");
                snapshot.Minimap.GetLayer(0, 100, 100, false).Reveal(10, 10);
                snapshot.Minimap.VisitedScenes.Add("q01/q01");
                var store = new SaveSlotStore(root);
                Assert.That(store.Write(1, snapshot, save => save.Minimap.IsValid()), Is.True);
                var loaded = new SaveSlotStore(root).Read(1, save => save.Minimap.IsValid()).Snapshot.Minimap;
                Assert.That(loaded.CurrentScene, Is.EqualTo("m09/1"));
                Assert.That(loaded.VisitedScenes, Does.Contain("q01/q01"));
                Assert.That(loaded.Layers[0].IsRevealed(10, 10), Is.True);
                Assert.That(loaded.Layers[0].IsRevealed(99, 99), Is.False);
                Assert.That(loaded.MazeHistory["m03/1"][0].IsRevealed(30, 30), Is.True);
                loaded.Layers[0].Bits = new byte[1];
                Assert.That(loaded.IsValid(), Is.False);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

#if PAL3A
        [TestCase(0x3F0)]
        [TestCase(0x3FE)]
        public void OriginalMasksMustAccountForEveryByteBeforeTheNpcTable(int size)
        {
            const int past = 0x200;
            const int misc = past + 4;
            int first = misc + size;
            int second = first + 20;
            int end = second + 20;
            var bytes = new byte[end + 8];
            var nav = new NavFile(Enumerable.Range(0, 2).Select(_ => new NavLayer { Width = 4, Height = 3 }).ToArray(),
                Array.Empty<NavMeshData>());
            foreach (int start in new[] { first, second })
            {
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(start), 4);
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(start + 4), 3);
            }

            int Read(int lower, int upper, int boundary)
            {
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0xB8), lower);
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0xBC), upper);
                return OriginalSaveImporter.ReadMinimap(bytes, nav, past, misc, boundary, "m09", "1", out _).Layers.Count;
            }

            Assert.That(Read(0, 0, first), Is.Zero);
            Assert.That(Read(first, 0, second), Is.EqualTo(1));
            Assert.That(Read(0, first, second), Is.EqualTo(1));
            Assert.That(Read(first, second, end), Is.EqualTo(2));
            Assert.Throws<InvalidDataException>(() => Read(0, 0, second));
            Assert.Throws<InvalidDataException>(() => Read(0, second, end));
            Assert.Throws<InvalidDataException>(() => Read(first, 0, end));
            Assert.Throws<InvalidDataException>(() => Read(first, first, end));
            Assert.Throws<InvalidDataException>(() => Read(first, second, end - 1));
            Assert.Throws<InvalidDataException>(() => Read(first, second, end + 1));
        }
#endif

        [Test]
        public void OriginalArchiveImportsBothLayerMasksAndPastRoomsAndChecksDimensions()
        {
#if PAL3
            const int header = 0x98;
            const int miscSize = 0x128;
#elif PAL3A
            const int header = 0xA0;
            const int miscSize = 0x3FE;
#endif
            const int past = 0x200;
            const int misc = past + 4 + 64;
            int firstMap = misc + miscSize;
            int secondMap = firstMap + 8 + 12;
            int npcs = secondMap + 8 + 12;
            byte[] bytes = new byte[npcs + 4];
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(past), 1);
            Encoding.ASCII.GetBytes("Q01").CopyTo(bytes, past + 4);
            Encoding.ASCII.GetBytes("Q01").CopyTo(bytes, past + 36);
            for (int i = 0; i < 2; i++)
            {
                int offset = i == 0 ? firstMap : secondMap;
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(header + 24 + i * 4), offset);
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), 4);
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset + 4), 3);
                bytes[offset + 8 + i * 5] = 1;
            }
            var nav = new NavFile(Enumerable.Range(0, 2).Select(_ => new NavLayer { Width = 4, Height = 3 }).ToArray(), Array.Empty<NavMeshData>());
            var imported = OriginalSaveImporter.ReadMinimap(bytes, nav, past, misc, npcs, "m09", "1", out _);
            Assert.That(imported.VisitedScenes, Does.Contain("q01/q01"));
            Assert.That(imported.Layers[0].IsRevealed(0, 0), Is.True);
            Assert.That(imported.Layers[0].IsRevealed(1, 1), Is.False);
            Assert.That(imported.Layers[1].IsRevealed(1, 1), Is.True);
            Assert.That(imported.Layers[1].IsRevealed(0, 0), Is.False);
#if PAL3A
            foreach (int prefixOffset in new[] { 0x284, 0x2E8, 0x368, 0x3FD })
            {
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(header + 24), misc + prefixOffset);
                Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadMinimap(bytes, nav, past, misc, npcs, "m09", "1", out _));
            }
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(header + 24), firstMap);
#endif
            bytes[secondMap] = 5;
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadMinimap(bytes, nav, past, misc, npcs, "m09", "1", out _));
        }
    }
}
