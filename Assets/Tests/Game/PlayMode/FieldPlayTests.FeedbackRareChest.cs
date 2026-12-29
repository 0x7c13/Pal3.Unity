// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using GameSystems.Inventory;
    using GameSystems.Minimap;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class FieldPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FeedbackPanguChestsOpenFromTheFireLedgeAndWaterSlope()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new RareChestUnexpectedErrors();
            using var world = new RareChestWorldScope();
            foreach (var (room, id, role, x, y) in new[] { ("1", 12, 0, 55, 107), ("3", 9, 1, 118, 8) })
            {
                var scene = LoadMazeWithoutCombatNpcs("m18", room);
                var chest = (RareChestObject)scene.GetSceneObject(id);
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(role));
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(role, 0));
                Pal3.Instance.Execute(new ActorSetYPositionCommand(role, 0));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(role, x, y));
                var player = scene.GetActorGameEntity(role);
                var map = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
                map.Refresh();
                var position = scene.GetTilemap().GetWorldPosition(new Vector2Int(x, y), 0);
                position.y = map.GetGroundHeight(0, position) + .1f;
                player.Transform.Position = position + Vector3.up * 5f;
                Assert.That(chest.TryFindNativeChestApproach(scene, player, out _), Is.False);
                player.Transform.Position = position;
                Assert.That(chest.TryFindNativeChestApproach(scene, player, out var target), Is.True, room);
                var cell = scene.GetTilemap().GetTilePosition(target, 0);
                Assert.That(GamePlay.SavingPointInteractionRules.IsStraightLineClear(new Vector2Int(x, y), cell,
                    (tx, ty) => scene.GetTilemap().TryGetTile(new Vector2Int(tx, ty), 0, out var tile) &&
                        map.CanGoMovementTile(0, tx, ty, tile.DistanceToNearestObstacle)), Is.True);
                NativeBattleRandom.Restore(0, 31);
                RareChestRunFormalCoordinator(chest);
                yield return Native17WaitForRendered(() => chest.NativeChestLastDecision.HasValue && !chest.HasNativeChestAction,
                    $"M18/{room} chest {id} from {position} via {target}");
                Assert.That(chest.NativeChestLastDecision.Value.Result, Is.EqualTo(NativeRareChestRules.Outcome.Open));
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FeedbackShaoyangChestApproachesTheNativeFrontAndAwardsOnce()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new RareChestUnexpectedErrors();
            using var world = new RareChestWorldScope();
            var scene = ObjectMovementLoad("m04", "1");
            var chest = (RareChestObject)scene.GetSceneObject(63);
            Assert.That(chest.IsActivated && chest.UsesNativeChest, Is.True);
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(1, chest.ObjectInfo.LayerIndex));
            Pal3.Instance.Execute(new ActorSetYPositionCommand(1, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(1, 73, 264));
            var role = scene.GetActorGameEntity(1);
            Assert.That(chest.TryFindNativeChestApproach(scene, role, out Vector3 target), Is.True,
                $"Native -X chest front must admit this real approach: {target}");
            var tilemap = scene.GetTilemap();
            Vector2Int tile = tilemap.GetTilePosition(target, chest.ObjectInfo.LayerIndex);
            Assert.That(tile.x, Is.LessThan(79));
            Assert.That(tile.y, Is.EqualTo(264));
            Assert.That(tilemap.TryGetTile(tile, chest.ObjectInfo.LayerIndex, out var step), Is.True);
            Assert.That(Get<MinimapManager>().GetNativeObjectOwnershipMap(scene)
                .CanGoTile(chest.ObjectInfo.LayerIndex, tile.x, tile.y, chest.ObjectInfo.Id, step.DistanceToNearestObstacle), Is.True);
            var inventory = Get<InventoryManager>();
            var before = chest.ObjectInfo.Parameters.ToDictionary(id => id, inventory.GetQuantity);
            NativeBattleRandom.Restore(0, 31);
            RareChestRunFormalCoordinator(chest);
            yield return Native17WaitForRendered(() => chest.NativeChestRecord.SubState == 1 && !chest.HasNativeChestAction,
                "Shaoyang real approach, skill animation and chest reward complete");
            Assert.That(chest.NativeChestLastDecision.Value.Result, Is.EqualTo(NativeRareChestRules.Outcome.Open));
            foreach (var item in before)
                Assert.That(inventory.GetQuantity(item.Key), Is.EqualTo(item.Value + 1));
            for (int frame = 0; frame < 5; frame++)
                yield return null;
            foreach (var item in before)
                Assert.That(inventory.GetQuantity(item.Key), Is.EqualTo(item.Value + 1), "Rewards must not repeat.");
            AssertQaAudioMuted();
        }
    }
}
#endif
