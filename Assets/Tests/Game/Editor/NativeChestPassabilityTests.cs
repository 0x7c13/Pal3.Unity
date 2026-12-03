// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;

    public sealed class NativeChestPassabilityTests
    {
        [TestCase(26, 0)]
        [TestCase(26, 1)]
        [TestCase(26, 255)]
        [TestCase(41, 0)]
        [TestCase(41, 1)]
        [TestCase(41, 255)]
        public void InitialMapCompletionClearsCangoOnceBeforeAnyArchiveRecord(int type, int authoredByte)
        {
            ScnObjectInfo authored = Info(type, (byte)authoredByte);
            SceneObject chest = Create(authored);
            Assert.That(chest.ObjectInfo.IsNonBlocking, Is.EqualTo(authoredByte), "Create copies Info; the map hook owns the subsequent reset.");
            int completed = 0;
            NativeMinimapObjectMap map = Map(chest, authored, () => completed++);
            Assert.That(chest.ObjectInfo.IsNonBlocking, Is.Zero);
            Assert.That(chest.NativeChestRecord.Info.IsNonBlocking, Is.Zero);
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(map.GetOwner(0, 12, 12), Is.Zero);
            Assert.That(map.CanGoMovementTile(0, 12, 12, 3), Is.False);
            map.Refresh();
            Assert.That(completed, Is.EqualTo(1), "Refresh is a sample, not another initial map creation.");
        }

        [TestCase(26, 0)]
        [TestCase(26, 1)]
        [TestCase(26, 255)]
        [TestCase(41, 0)]
        [TestCase(41, 1)]
        [TestCase(41, 255)]
        public void TypedRestoreAndProductionCaptureFeedTheOrdinaryOwnedTilePredicate(int type, int savedByte)
        {
            ScnObjectInfo authored = Info(type, 0);
            SceneObject chest = Create(authored);
            int completed = 0;
            NativeMinimapObjectMap map = Map(chest, authored, () => completed++);
            ScnObjectInfo archived = Info(type, (byte)savedByte);
            var state = new SceneObjectStateOverride
            {
                NativeChestRecord = new NativeChestObjectRecord { Info = archived, SubState = 0 },
            };
            NativeScriptObjectRestore restore = NativeScriptObjectRestore.Create(authored, state);
            Assert.That(restore, Is.Not.Null);
            chest.BeginNativeChestRestore(restore);
            Assert.That(chest.ObjectInfo.IsNonBlocking, Is.EqualTo(savedByte));
            Assert.That(NativeMinimapObjectMap.ResolveRuntimeNonBlocking(chest), Is.EqualTo(savedByte != 0));
            NativeMinimapObjectMap.ObjectSnapshot captured = NativeMinimapObjectMap.Capture(chest, authored);
            Assert.That(captured.Info.IsNonBlocking, Is.EqualTo(savedByte));
            Assert.That(captured.NonBlocking, Is.EqualTo(savedByte != 0));
            map.Refresh();
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(map.GetOwner(0, 12, 12), Is.Zero, "This is an ordinary owned tile, not the preline own-ID exemption.");
            Assert.That(map.GetDistance(0, 12, 12, 3), Is.GreaterThan(1));
            Assert.That(map.CanGoMovementTile(0, 12, 12, 3), Is.EqualTo(savedByte != 0));
            Assert.That(chest.NativeChestRecord.Info.IsNonBlocking, Is.EqualTo(savedByte), "A nonzero raw byte is not normalized to bool1.");
        }

        [TestCase(26)]
        [TestCase(41)]
        public void PlusThreeEarlyReturnDoesNotInventTheCangoReset(int type)
        {
            ScnObjectInfo info = Info(type, 255);
            info.Name = "+3";
            SceneObject chest = Create(info);
            Assert.That(chest.CompleteNativeChestMapCreation(), Is.False);
            Assert.That(chest.ObjectInfo.IsNonBlocking, Is.EqualTo(255));
            Assert.That(chest.NativeChestRecord.Info.IsNonBlocking, Is.EqualTo(255));
        }

        [TestCase(26)]
        [TestCase(41)]
        public void LegacyOverridesKeepTheirExistingDerivedMapPolicy(int type)
        {
            ScnObjectInfo info = Info(type, 255);
            SceneObject chest = Create(info);
            chest.ConfigureNativeChest(new SceneObjectStateOverride { ChestState = type == 26 ? (byte)1 : (byte)2 });
            Assert.That(chest.UsesNativeChest, Is.False);
            Assert.That(chest.CompleteNativeChestMapCreation(), Is.False);
            Assert.That(NativeMinimapObjectMap.ResolveRuntimeNonBlocking(chest), Is.Null);
            Assert.That(NativeMinimapObjectMap.Capture(chest, info).NonBlocking, Is.False);
            Assert.That(chest.ObjectInfo.IsNonBlocking, Is.EqualTo(255));
        }

        [TestCase(26)]
        [TestCase(41)]
        public void AnObjectOutsideEveryMapLayerDoesNotReceiveOnCreateMap(int type)
        {
            ScnObjectInfo info = Info(type, 255);
            info.LayerIndex = 1;
            SceneObject chest = Create(info);
            int completed = 0;
            NativeMinimapObjectMap map = Map(chest, info, () => completed++);
            Assert.That(completed, Is.Zero);
            Assert.That(chest.ObjectInfo.IsNonBlocking, Is.EqualTo(255));
            Assert.That(map.GetOwner(0, 12, 12), Is.EqualTo(-1));
        }

        private static NativeMinimapObjectMap Map(SceneObject chest, ScnObjectInfo authored, Action created)
        {
            var layer = new NavLayer { Width = 32, Height = 32, Tiles = new NavTile[32 * 32] };
            for (int index = 0; index < layer.Tiles.Length; index++)
                layer.Tiles[index].DistanceToNearestObstacle = 3;
            return new NativeMinimapObjectMap(new ScnSceneInfo { CityName = "m04", SceneName = "1", SceneType = SceneType.Maze },
                new[] { layer }, new[] { authored }, _ =>
                {
                    NativeMinimapObjectMap.ObjectSnapshot state = NativeMinimapObjectMap.Capture(chest, authored);
                    // Active owner and bounds are a controlled NAV fixture;
                    // all live Info/passability bytes come from real Capture.
                    // No renderer, actual scene or natural interaction is claimed.
                    return new NativeMinimapObjectMap.ObjectSnapshot(state.Info, true, state.Position, state.Rotation,
                        state.InteractionCount, state.NonBlocking, state.ModelPath, state.NativeType17);
                }, _ => new NativeMinimapObjectMap.NativeObb(new Vector3(96, 12, 96), Matrix4x4.identity),
                completeMapCreation: _ =>
                {
                    created();
                    return chest.CompleteNativeChestMapCreation();
                });
        }

        private static SceneObject Create(ScnObjectInfo info) => (int)info.Type == 26
            ? new RareChestObject(info, new ScnSceneInfo()) : new ChestObject(info, new ScnSceneInfo());

        private static ScnObjectInfo Info(int type, byte cango) => new()
        {
            Id = 63,
            Type = (SceneObjectType)type,
            InitActive = 1,
            Times = 255,
            IsNonBlocking = cango,
            Name = "wz02_1.cvd",
            Parameters = new int[6],
            RawParameters = new float[6],
            Reserved = new uint[44],
            Path = new ScnPath { GameBoxWaypoints = new GameBoxVector3[16] },
            GameBoxPosition = new GameBoxVector3(144, 0, 144),
            FailedMessage = "",
            DependentSceneName = "",
            SfxName = "",
        };
    }
}
#endif
