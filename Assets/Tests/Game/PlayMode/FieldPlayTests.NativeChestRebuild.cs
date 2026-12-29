// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Contract.Enums;
    using Core.Primitives;
    using Engine.Extensions;
    using GamePlay;
    using GameSystems.Inventory;
    using UnityEngine;
    using Core.Command.SceCommands;
    using Core.DataReader.Scn;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class FieldPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeChest41RaisedAboveTheInnFloorCanBeOpenedFromTheAisle()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q06", "n03");
            var chest = scene.GetSceneObject(2);
            var player = scene.GetActorGameEntity(0);
            var inventory = Get<InventoryManager>();
            int count = inventory.GetQuantity(6401);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 14, 4));
            Vector3 center = chest.ScriptMovementPosition;
            player.Transform.LookAt(new Vector3(center.x, player.Transform.Position.y, center.z));
            Physics.SyncTransforms();
            yield return null;
            Assert.That(center.y - player.Transform.Position.y, Is.GreaterThan(2f));
            Assert.That(chest.CanInteractNativeChest41FromPointer(scene, player), Is.True);
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Wait(() => !chest.IsActivated, "open Q06/N03 chest 2 from below");
            Assert.That(inventory.GetQuantity(6401), Is.EqualTo(count + 1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeChest41DoesNotLoseTheFloorHeightOnItsBlockedTile()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q02", "x");
            var chest = scene.GetSceneObject(17);
            var player = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 53, 48));
            Assert.That(player.Transform.Position.y, Is.GreaterThan(25f));
            Assert.That(chest.CanInteractNativeChest41FromPointer(scene, player), Is.True);
            Vector3 offset = player.Transform.Position - chest.ScriptMovementPosition;
            offset.y = 0f;
            Assert.That(chest.CanInteractNativeChest41FromSpace(scene, player, offset.sqrMagnitude), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator NativeChest41SpaceRejectsTheUpperCliffButOpensFromTheAisle()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m09", "1");
            var chest = scene.GetSceneObject(8);
            var player = scene.GetActorGameEntity(0);
            var inventory = Get<InventoryManager>();
            int count = inventory.GetQuantity(6406);

            void FaceChest(int x, int y)
            {
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, x, y));
                Vector3 center = chest.GetGameEntity().Transform.Position;
                player.Transform.LookAt(new Vector3(center.x, player.Transform.Position.y, center.z));
                Physics.SyncTransforms();
            }

            FaceChest(128, 301);
            yield return null;
            Assert.That(player.Transform.Position.y - chest.GetGameEntity().Transform.Position.y, Is.GreaterThan(3f));
            Assert.That(chest.CanInteractNativeChest41FromPointer(scene, player), Is.False);
            Vector3 offset = player.Transform.Position - chest.ScriptMovementPosition;
            offset.y = 0f;
            Assert.That(chest.PassesNativeChestSpaceRange(offset.sqrMagnitude), Is.True);
            Assert.That(chest.CanInteractNativeChest41FromSpace(scene, player, offset.sqrMagnitude), Is.False);
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return null;
            Assert.That(chest.NativeChestRecord.InteractionState, Is.Zero, "Opening an A41 chest from the upper cliff");
            Assert.That(chest.IsActivated, Is.True);
            Assert.That(inventory.GetQuantity(6406), Is.EqualTo(count));

            FaceChest(136, 305);
            yield return null;
            Assert.That(chest.CanInteractNativeChest41FromPointer(scene, player), Is.True);
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Native17WaitForRendered(() => !chest.IsActivated, "open M09/1 chest 8 from below");
            Assert.That(inventory.GetQuantity(6406), Is.EqualTo(count + 1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeChest41PointerRejectsRemoteLayerAndBarrierBeforeRewardButAdmitsAnAccessibleNearChest()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var economy = new RareChestWorldScope();
            using var world = new NativeChestAllocationWorldScope();
            GameScene scene = ObjectMovementLoad("m04", "1");
            SceneObject actualChest = scene.GetSceneObject(68);
            Assert.That((int)actualChest.ObjectInfo.Type, Is.EqualTo(41));
            Assert.That(actualChest, Is.TypeOf<ChestObject>());
            var chest = (ChestObject)actualChest;
            Assert.That(chest.UsesNativeChest && chest.IsActivated, Is.True);
            foreach (SceneObject peer in scene.GetSceneObjects().Where(item => item.IsActivated && !ReferenceEquals(item, chest)).ToArray())
                scene.Execute(new SceneActivateObjectCommand(peer.ObjectInfo.Id, 0));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, chest.ObjectInfo.LayerIndex));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            var player = scene.GetActorGameEntity(0);
            var tiles = scene.GetTilemap();
            int layer = chest.ObjectInfo.LayerIndex;
            var nav = tiles.GetLayer(layer);
            var originalTiles = (Core.DataReader.Nav.NavTile[])nav.Tiles.Clone();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            var transform = camera.GetCameraTransform();
            Vector3 cameraPosition = transform.Position;
            Quaternion cameraRotation = transform.Rotation;
            var gameplay = Get<PlayerGamePlayManager>();
            object previousTap = Field(gameplay, "_lastInputTapPosition");
            byte originalLayer = chest.ObjectInfo.LayerIndex;
            var inventory = Get<InventoryManager>();
            int beforeMoney = inventory.GetTotalMoney();
            var beforeItems = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            var map = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            map.Refresh();
            var distances = (Dictionary<int, byte>[])Field(map, "_distanceOverrides");
            var originalDistances = distances.Select(values => new Dictionary<int, byte>(values)).ToArray();
            try
            {
                // Controlled open NAV isolates pointer admission from this
                // scene's unrelated door/terrain history; model and SCN reward
                // data, selector, ownership map and interaction stay real.
                Vector2Int centerTile = tiles.GetTilePosition(chest.ScriptMovementPosition, layer);
                float ground = nav.Tiles[centerTile.x + centerTile.y * nav.Width].GameBoxYPosition;
                for (int y = Math.Max(0, centerTile.y - 35); y <= Math.Min(nav.Height - 1, centerTile.y + 35); y++)
                    for (int x = Math.Max(0, centerTile.x - 35); x <= Math.Min(nav.Width - 1, centerTile.x + 35); x++)
                        nav.Tiles[x + y * nav.Width] = new Core.DataReader.Nav.NavTile
                        {
                            GameBoxYPosition = ground,
                            DistanceToNearestObstacle = 7,
                            FloorType = FloorType.Default,
                        };
                Vector3 near = default;
                int blocked = -1;
                bool found = false;
                for (int y = centerTile.y - 5; y <= centerTile.y + 5 && !found; y++)
                    for (int x = centerTile.x - 5; x <= centerTile.x + 5 && !found; x++)
                    {
                        var tile = new Vector2Int(x, y);
                        if (!tiles.TryGetTile(tile, layer, out _))
                            continue;
                        Vector3 candidate = tiles.GetWorldPosition(tile, layer) + Vector3.up * .1f;
                        float distance = Vector3.Distance(candidate, chest.ScriptMovementPosition);
                        if (distance <= 1.9f || distance >= 2.9f)
                            continue;
                        player.Transform.Position = candidate;
                        if (!chest.CanInteractNativeChest41FromPointer(scene, player))
                            continue;
                        // Qualify a nonzero approach line on this actual model:
                        // native footprint writes can override raw NAV distance.
                        for (int barrierY = Math.Max(0, centerTile.y - 6); barrierY <= Math.Min(nav.Height - 1, centerTile.y + 6) && !found; barrierY++)
                            for (int barrierX = Math.Max(0, centerTile.x - 6); barrierX <= Math.Min(nav.Width - 1, centerTile.x + 6) && !found; barrierX++)
                            {
                                if (new Vector2Int(barrierX, barrierY) == tile)
                                    continue;
                                int index = barrierX + barrierY * nav.Width;
                                bool hadDistance = distances[layer].TryGetValue(index, out byte previousDistance);
                                try
                                {
                                    distances[layer][index] = 0;
                                    if (!chest.CanInteractNativeChest41FromPointer(scene, player))
                                    {
                                        near = candidate;
                                        blocked = index;
                                        found = true;
                                    }
                                }
                                finally
                                {
                                    if (hadDistance)
                                        distances[layer][index] = previousDistance;
                                    else
                                        distances[layer].Remove(index);
                                }
                            }
                    }
                Assert.That(found, Is.True, "A real type41 model must have an accessible near stance with a nonzero approach line.");
                player.Transform.Position = near;
                var bounds = (NativeMinimapObjectMap.NativeObb)typeof(SceneObject).GetField("_nativeChestBounds", Members).GetValue(chest);
                Quaternion rotation = new GameBoxVector3(chest.ObjectInfo.GameBoxXRotation, chest.ObjectInfo.GameBoxYRotation,
                    chest.ObjectInfo.GameBoxZRotation).ToUnityQuaternion();
                Vector3 center = chest.ScriptMovementPosition + rotation *
                    new GameBoxVector3(bounds.Transform.m03, bounds.Transform.m13, bounds.Transform.m23).ToUnityPosition();
                transform.Position = center + new Vector3(6, 7, -9);
                transform.LookAt(center);
                var unityCamera = (UnityEngine.Camera)Field(camera, "_camera");
                Vector2 tap = unityCamera.WorldToScreenPoint(center);
                Ray ray = camera.GetScreenPointRay(tap);
                Assert.That(map.TryGetInvestigationRayHit(chest.ObjectInfo.Id, ray, out _), Is.True);
                Assert.That(Call(gameplay, "SelectNativeInteractionActor", (Ray?)ray), Is.Null);
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, (Vector2?)tap);
                bool CanOpenWithSpace()
                {
                    Vector3 offset = player.Transform.Position - chest.ScriptMovementPosition;
                    offset.y = 0f;
                    return chest.CanInteractNativeChest41FromSpace(scene, player, offset.sqrMagnitude);
                }

                void AssertRejected()
                {
                    Assert.That(CanOpenWithSpace(), Is.False);
                    Assert.That((bool)Call(gameplay, "TryInteractWithTappedTarget"), Is.False);
                    Assert.That(chest.NativeChestRecord.InteractionState, Is.Zero);
                    Assert.That(chest.NativeChestRecord.SubState, Is.Zero);
                    Assert.That(chest.IsActivated, Is.True);
                    Assert.That(inventory.GetTotalMoney(), Is.EqualTo(beforeMoney));
                    Assert.That(inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value), Is.EquivalentTo(beforeItems));
                }
                player.Transform.Position = near + (near - chest.ScriptMovementPosition).normalized * 15f;
                AssertRejected();
                player.Transform.Position = near;
                var updatedInfo = chest.ObjectInfo;
                updatedInfo.LayerIndex = checked((byte)(layer + 1));
                chest.ObjectInfo = updatedInfo; // controlled other-floor record
                AssertRejected();
                var updatedInfo2 = chest.ObjectInfo;
                updatedInfo2.LayerIndex = originalLayer;
                chest.ObjectInfo = updatedInfo2;
                map.Refresh(); // finish restoring the controlled other-floor footprint first
                Assert.That(chest.CanInteractNativeChest41FromPointer(scene, player), Is.True);
                Assert.That(CanOpenWithSpace(), Is.True);
                Assert.That(blocked, Is.GreaterThanOrEqualTo(0), "A controlled intervening distance barrier must block this nonzero approach line.");
                bool hadBarrierDistance = distances[layer].TryGetValue(blocked, out byte barrierDistance);
                try
                {
                    distances[layer][blocked] = 0;
                    Assert.That(chest.CanInteractNativeChest41FromPointer(scene, player), Is.False);
                    AssertRejected();
                }
                finally
                {
                    if (hadBarrierDistance)
                        distances[layer][blocked] = barrierDistance;
                    else
                        distances[layer].Remove(blocked);
                }
                Assert.That(chest.CanInteractNativeChest41FromPointer(scene, player), Is.True);
                Assert.That((bool)Call(gameplay, "TryInteractWithTappedTarget"), Is.True);
                Assert.That(chest.NativeChestRecord.InteractionState, Is.EqualTo(1));
                Assert.That(chest.CanInteractNativeChest41FromPointer(scene, player), Is.False, "An opening chest cannot be selected again.");
                yield return Wait(() => chest.NativeChestRecord.SubState == 2 && !chest.IsActivated,
                    "the accessible real chest still completes its actual model animation and reward action");
                foreach (var item in Enumerable.Range(0, 4).Select(chest.ObjectInfo.GetParameterValue).Where(item => item > 0).GroupBy(item => (int)item))
                    Assert.That(inventory.GetQuantity(item.Key), Is.EqualTo((beforeItems.TryGetValue(item.Key, out int count) ? count : 0) + item.Count()));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(beforeMoney + Math.Max(0, (int)chest.ObjectInfo.GetParameterValue(5))));
            }
            finally
            {
                var updatedInfo3 = chest.ObjectInfo;
                updatedInfo3.LayerIndex = originalLayer;
                chest.ObjectInfo = updatedInfo3;
                Array.Copy(originalTiles, nav.Tiles, originalTiles.Length);
                for (int index = 0; index < distances.Length; index++)
                {
                    distances[index].Clear();
                    foreach (var entry in originalDistances[index])
                        distances[index].Add(entry.Key, entry.Value);
                }
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, previousTap);
                transform.Position = cameraPosition;
                transform.Rotation = cameraRotation;
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeChestActualRebuildResetsFreshCangoButTypedAndDisplayRestorePreserveRawBytes()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var world = new NativeChestAllocationWorldScope();
            GameScene scene = ObjectMovementLoad("m04", "1");
            FieldInfo sceneFileField = typeof(SceneBase).GetField("ScnFile", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(sceneFileField, Is.Not.Null);
            var original = (ScnFile)sceneFileField.GetValue(scene);
            var controlled = new ScnFile(original.SceneInfo, original.NpcInfos,
                original.ObjectInfos.Select(NativeObjectInfo.Copy).ToArray());
            var states = Get<SceneStateManager>();
            var map = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            Assert.That(map, Is.Not.Null);
            try
            {
                // Only this scene owns the changed authored bytes. The cached
                // real resource and its initial map are never edited/reloaded.
                sceneFileField.SetValue(scene, controlled);
                foreach (int id in new[] { 63, 68 })
                {
                    int index = Array.FindIndex(controlled.ObjectInfos, info => info.Id == id);
                    Assert.That(index, Is.GreaterThanOrEqualTo(0));
                    Assert.That((int)controlled.ObjectInfos[index].Type, Is.EqualTo(id == 63 ? 26 : 41));
                    controlled.ObjectInfos[index].IsNonBlocking = 255; // controlled authored input
                    var key = (controlled.SceneInfo.CityName, controlled.SceneInfo.SceneName, id);
                    states.GetSceneObjectStateOverrides().Remove(key);
                    scene.RestoreObjectState(id);
                    SceneObject fresh = scene.GetSceneObject(id);
                    Assert.That(fresh.UsesNativeChest && fresh.IsActivated, Is.True);
                    Assert.That(fresh.ObjectInfo.IsNonBlocking, Is.Zero,
                        "Reconstructing fresh state reproduces the completed initial map cango0.");
                    Assert.That(fresh.NativeChestRecord.Info.IsNonBlocking, Is.Zero);
                    map.Refresh();
                    Assert.That(Get<MinimapManager>().GetNativeObjectOwnershipMap(scene), Is.SameAs(map));
                    Assert.That(NativeMinimapObjectMap.ResolveRuntimeNonBlocking(fresh), Is.False);

                    ScnObjectInfo savedInfo = NativeObjectInfo.Copy(fresh.ObjectInfo);
                    savedInfo.IsNonBlocking = 255;
                    var child = fresh.NativeChestRecord with
                    {
                        Info = savedInfo
                    };
                    states.GetSceneObjectStateOverrides()[key] = new SceneObjectStateOverride
                    {
                        NativeChestRecord = child,
                        ScriptMovementRecordEligible = true,
                    };
                    scene.RestoreObjectState(id);
                    SceneObject typed = scene.GetSceneObject(id);
                    Assert.That(typed, Is.Not.SameAs(fresh));
                    Assert.That(typed.UsesNativeChest && typed.IsActivated, Is.True);
                    Assert.That(typed.ObjectInfo.IsNonBlocking, Is.EqualTo(255),
                        "Typed OnLoad runs after the rebuild initialization and restores the raw byte.");
                    map.Refresh();
                    Assert.That(NativeMinimapObjectMap.ResolveRuntimeNonBlocking(typed), Is.True);
                    scene.Execute(new SceneActivateObjectCommand(id, 0));
                    Assert.That(typed.IsActivated, Is.False);
                    scene.Execute(new SceneActivateObjectCommand(id, 1));
                    Assert.That(typed.IsActivated, Is.True);
                    map.Refresh();
                    Assert.That(typed.ObjectInfo.IsNonBlocking, Is.EqualTo(255));
                    Assert.That(typed.NativeChestRecord.Info.IsNonBlocking, Is.EqualTo(255),
                        "Show, capture and later map refresh do not repeat fresh initialization.");

                    controlled.ObjectInfos[index].Name = "+3";
                    states.GetSceneObjectStateOverrides().Remove(key);
                    scene.RestoreObjectState(id);
                    SceneObject bypass = scene.GetSceneObject(id);
                    Assert.That(bypass.UsesNativeChest, Is.True);
                    Assert.That(bypass.ObjectInfo.Name, Is.EqualTo("+3"));
                    Assert.That(bypass.ObjectInfo.IsNonBlocking, Is.EqualTo(255),
                        "The original +3 return bypasses post-Fill initialization on reconstruction too.");
                    Assert.That(original.ObjectInfos[index].Name, Is.Not.EqualTo("+3"));
                }
                AssertQaAudioMuted();
            }
            finally
            {
                sceneFileField.SetValue(scene, original);
            }
        }
    }
}
#endif
