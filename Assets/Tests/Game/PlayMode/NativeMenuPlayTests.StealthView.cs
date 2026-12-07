// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using Actor;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Dev;
    using Engine.Core.Abstraction;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using NUnit.Framework;
    using Scene;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator StealthGuardViewsTrackGuardsGateStatesAndReleaseResources()
        {
            yield return BootAndEnter();

            var challenge = Get<SceneChallengeManager>();
            var states = Get<GameStateManager>();
            var inventory = Get<InventoryManager>();
            StealthGuardViewOverlay overlay = challenge.StealthViews;

            try
            {
                foreach (int targetItem in new[] { 6308, 6309, 6310 })
                {
                    while (inventory.HaveItem(targetItem))
                    {
                        Pal3.Instance.Execute(new InventoryRemoveItemCommand(targetItem));
                    }
                }

                GameScene yn11 = SceneStorageLoad("q01", "yn11");
                List<(int Id, IGameEntity Entity)> yn11Guards = CollectActiveGuards(yn11);
                Assert.That(yn11Guards.Count, Is.GreaterThanOrEqualTo(2));
                MovePlayerFarFromGuards(yn11, yn11Guards);

                challenge.Restore(null);
                yield return null;
                Assert.That(overlay.HasResources, Is.False);
                Assert.That(overlay.IsVisible, Is.False);

                challenge.StartStealth();
                Assert.That(overlay.HasResources, Is.True,
                    "First StartStealth must allocate overlay resources immediately.");
                Assert.That(overlay.IsVisible, Is.True,
                    "First StartStealth must show guard views immediately without waiting a frame.");
                Assert.That(overlay.SharedMesh.vertexCount, Is.EqualTo(yn11Guards.Count * 3),
                    "First StartStealth must populate all guard triangles immediately.");
                Assert.That(overlay.SharedMesh.triangles.Length, Is.EqualTo(yn11Guards.Count * 3),
                    "First StartStealth must populate triangle indices immediately.");

                yield return null;

                Assert.That(overlay.HasResources, Is.True);
                Assert.That(overlay.IsVisible, Is.True);
                Assert.That(overlay.SharedMesh.vertexCount, Is.EqualTo(yn11Guards.Count * 3));
                Assert.That(overlay.RootObject.GetComponentsInChildren<Collider>(true), Is.Empty);
                int ignoreRaycast = LayerMask.NameToLayer("Ignore Raycast");
                if (ignoreRaycast >= 0)
                {
                    Assert.That(overlay.RootObject.layer, Is.EqualTo(ignoreRaycast));
                }

                (int guardId, IGameEntity guardEntity) = yn11Guards[0];
                var guardMovement = guardEntity.GetComponent<ActorMovementController>();
                guardMovement.CancelMovement();
                yield return null;

                GuardViewTriangle beforeTriangle = StealthGuardViewOverlay.BuildTriangle(
                    guardEntity.Transform.Position,
                    guardEntity.Transform.Forward,
                    yn11.GetTilemap(),
                    guardMovement.GetCurrentLayerIndex());
                Assert.That(ContainsTriangle(overlay.SharedMesh.vertices, beforeTriangle), Is.True,
                    "Initial stealth view mesh must contain the active guard triangle.");

                Vector3 beforeForward = guardEntity.Transform.Forward;
                Vector3 rotatedForward = Vector3.Cross(Vector3.up, beforeForward).normalized;
                guardEntity.Transform.Forward = rotatedForward;
                yield return null;

                GuardViewTriangle expectedTriangle = StealthGuardViewOverlay.BuildTriangle(
                    guardEntity.Transform.Position,
                    guardEntity.Transform.Forward,
                    yn11.GetTilemap(),
                    guardMovement.GetCurrentLayerIndex());
                Vector3[] afterVertices = overlay.SharedMesh.vertices;
                Assert.That(ContainsTriangle(afterVertices, expectedTriangle), Is.True,
                    "Stealth view mesh must track guard position and facing.");
                if (Vector3.Dot(beforeForward, guardEntity.Transform.Forward) < 0.9f)
                {
                    Assert.That(ContainsTriangle(afterVertices, beforeTriangle), Is.False,
                        "Rotated guard must replace its previous vision triangle.");
                }

                Pal3.Instance.Execute(new ActorActivateCommand(guardId, 0));
                yield return null;
                Assert.That(overlay.SharedMesh.vertexCount, Is.EqualTo((yn11Guards.Count - 1) * 3));

                Pal3.Instance.Execute(new ActorActivateCommand(guardId, 1));
                yield return null;
                Assert.That(overlay.SharedMesh.vertexCount, Is.EqualTo(yn11Guards.Count * 3));

                states.TryGoToState(GameState.UI);
                yield return null;
                Assert.That(overlay.IsVisible, Is.False);

                states.TryGoToState(GameState.Gameplay);
                yield return null;
                Assert.That(overlay.IsVisible, Is.True);

                GameObject yn11Root = overlay.RootObject;
                Mesh yn11Mesh = overlay.SharedMesh;
                Material yn11Material = overlay.SharedMaterial;

                GameScene yn12 = SceneStorageLoad("q01", "yn12");
                List<(int Id, IGameEntity Entity)> yn12Guards = CollectActiveGuards(yn12);
                Assert.That(yn12Guards.Count, Is.GreaterThanOrEqualTo(2));
                MovePlayerFarFromGuards(yn12, yn12Guards);
                yield return null;

                Assert.That(yn11Root == null, Is.True);
                Assert.That(yn11Mesh == null, Is.True);
                Assert.That(yn11Material == null, Is.True);
                Assert.That(overlay.IsVisible, Is.True);
                Assert.That(overlay.SharedMesh.vertexCount, Is.EqualTo(yn12Guards.Count * 3));

                GameObject yn12Root = overlay.RootObject;
                Mesh yn12Mesh = overlay.SharedMesh;
                Material yn12Material = overlay.SharedMaterial;

                challenge.Restore(new SceneChallengeState { Kind = 0 });
                yield return null;

                Assert.That(overlay.HasResources, Is.False);
                Assert.That(yn12Root == null, Is.True);
                Assert.That(yn12Mesh == null, Is.True);
                Assert.That(yn12Material == null, Is.True);

                challenge.Restore(new SceneChallengeState { Kind = 1, Elapsed = 10f });
                Assert.That(overlay.HasResources, Is.True,
                    "Restoring active stealth must recreate overlay resources immediately.");
                Assert.That(overlay.IsVisible, Is.True,
                    "Restoring active stealth must render immediately without losing the initial batch.");
                Assert.That(overlay.SharedMesh.vertexCount, Is.EqualTo(yn12Guards.Count * 3),
                    "Restoring active stealth must populate all active guard triangles immediately.");
                yield return null;
                Assert.That(overlay.HasResources, Is.True);
                Assert.That(overlay.IsVisible, Is.True);

                GameObject restoredRoot = overlay.RootObject;
                Mesh restoredMesh = overlay.SharedMesh;
                Material restoredMaterial = overlay.SharedMaterial;

                challenge.Execute(new ResetGameStateCommand());
                yield return null;

                Assert.That(overlay.HasResources, Is.False);
                Assert.That(restoredRoot == null, Is.True);
                Assert.That(restoredMesh == null, Is.True);
                Assert.That(restoredMaterial == null, Is.True);
            }
            finally
            {
                challenge.Restore(null);
                Get<MainMenu>()?.HideMenu();
                states.TryGoToState(GameState.Gameplay);
            }
        }

        private static List<(int Id, IGameEntity Entity)> CollectActiveGuards(GameScene scene)
        {
            var guards = new List<(int Id, IGameEntity Entity)>();
            foreach (GameActor actor in scene.GetAllActors().Values)
            {
                if (actor.Info.Type != ActorType.Soldier)
                {
                    continue;
                }

                IGameEntity entity = scene.GetActorGameEntity(actor.Id);
                if (entity != null && entity.GetComponent<ActorController>() is { IsActive: true })
                {
                    guards.Add((actor.Id, entity));
                }
            }

            return guards;
        }

        private static void MovePlayerFarFromGuards(GameScene scene, List<(int Id, IGameEntity Entity)> guards)
        {
            Tilemap tilemap = scene.GetTilemap();
            NavLayer layer = tilemap.GetLayer(0);
            Vector2Int bestTile = Vector2Int.zero;
            float bestMinDistanceSq = -1f;

            for (int y = 0; y < layer.Height; y++)
            {
                for (int x = 0; x < layer.Width; x++)
                {
                    NavTile tile = layer.Tiles[x + y * layer.Width];
                    if (!tile.IsWalkable())
                    {
                        continue;
                    }

                    Vector2Int candidate = new(x, y);
                    Vector3 world = tilemap.GetWorldPosition(candidate, 0);
                    float minDistanceSq = float.MaxValue;
                    foreach ((int _, IGameEntity guard) in guards)
                    {
                        float distSq = (world - guard.Transform.Position).sqrMagnitude;
                        if (distSq < minDistanceSq)
                        {
                            minDistanceSq = distSq;
                        }
                    }

                    if (minDistanceSq > bestMinDistanceSq)
                    {
                        bestMinDistanceSq = minDistanceSq;
                        bestTile = candidate;
                    }
                }
            }

            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, bestTile.x, bestTile.y));
        }

        private static bool ContainsTriangle(Vector3[] vertices, GuardViewTriangle expected)
        {
            for (int index = 0; index + 2 < vertices.Length; index += 3)
            {
                if (Vector3.Distance(vertices[index], expected.Apex) < 1e-3f &&
                    Vector3.Distance(vertices[index + 1], expected.Left) < 1e-3f &&
                    Vector3.Distance(vertices[index + 2], expected.Right) < 1e-3f)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
#endif
