// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Actor;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using UI;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Navigation;
    using Engine.Services;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class ScenePlayTests : PlayTestBase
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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StealthYn14ToYn15UpstairsTransitionAndReloadPreventSpuriousGuardTurnWhilePreservingDetection()
        {
            yield return BootAndEnter();
            using var permission = new MazeSavingScope(true);
            // An asynchronous missing clip can surface only after the scene has already unloaded.
            string effect = Get<Data.GameResourceProvider>().GetSfxFilePath("wc20");
            Assert.That(System.IO.File.Exists(effect), Is.True, effect);

            var scenes = Get<SceneManager>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            var inventory = Get<InventoryManager>();
            var challenge = Get<SceneChallengeManager>();
            var saves = Get<SaveManager>();
            Func<bool> previousPause = GameTimeProvider.Instance.PauseRequested;

            try
            {
                foreach (int targetItem in new[] { 6308, 6309, 6310 })
                {
                    while (inventory.HaveItem(targetItem))
                    {
                        Pal3.Instance.Execute(new InventoryRemoveItemCommand(targetItem));
                    }
                }

                // Enter Yong'an Pawnshop small warehouse 1F (next to Jingtian's room) in active stealth,
                // then execute the real upstairs portal script 139 (yn14 -> yn15, tile 75,20).
                GameScene yn14 = SceneStorageLoad("q01", "yn14");
                List<(int Id, IGameEntity Entity)> yn14Guards = CollectActiveGuards(yn14);
                MovePlayerFarFromGuards(yn14, yn14Guards);
                challenge.Restore(null);
                states.TryGoToState(GameState.Gameplay);
                challenge.StartStealth();
                Assert.That(challenge.Capture().Kind, Is.EqualTo(1));

                Assert.That(scripts.AddScript(139), Is.True, "Expected q01 script 139 (yn14 -> yn15).");
                yield return Wait(() =>
                    scenes.GetCurrentScene() is { } current &&
                    current.GetSceneInfo().Is("q01", "yn15") &&
                    scripts.GetNumberOfRunningScripts() == 0,
                    "real yn14 -> yn15 upstairs portal transition");

                GameScene yn15 = scenes.GetCurrentScene();
                IGameEntity playerEntity = yn15.GetActorGameEntity(0);
                ActorMovementController playerMovement = playerEntity.GetComponent<ActorMovementController>();
                Assert.That(playerMovement.GetTilePosition(), Is.EqualTo(new Vector2Int(75, 20)));
                Assert.That(challenge.Capture().Kind, Is.EqualTo(1),
                    "Transitioning upstairs from yn14 to yn15 must not fail stealth.");

                GameActor guard11 = yn15.GetActor(11);
                IGameEntity guard11Entity = yn15.GetActorGameEntity(11);
                ActorController guard11Controller = guard11Entity.GetComponent<ActorController>();
                ActorMovementController guard11Movement = guard11Entity.GetComponent<ActorMovementController>();
                ScnNpcInfo guard11Info = guard11.Info;
                Tilemap yn15Map = yn15.GetTilemap();
                Vector3 guard11AuthoredPosition = new GameBoxVector3(
                    guard11Info.GameBoxXPosition,
                    guard11Info.GameBoxYPosition,
                    guard11Info.GameBoxZPosition).ToUnityPosition();
                if (yn15Map.TryGetTile(guard11AuthoredPosition, guard11Info.LayerIndex, out NavTile guardTile))
                {
                    guard11AuthoredPosition.y = guardTile.GameBoxYPosition.ToUnityYPosition();
                }

                Quaternion guard11AuthoredRotation = Quaternion.Euler(0f, -guard11Info.FacingDirection, 0f);

                // Deterministically reproduce the 26ms-90ms scene-load hitch window that previously caused
                // Guard 11 to normalize its 0.0031 GB wp[0] residual and sweep east across (75, 20).
                GameTimeProvider.Instance.PauseRequested = () => true;
                foreach (float hitchDelta in new[] { 0.0333f, 0.050f, 0.070f, 0.080f })
                {
                    guard11Movement.CancelMovement();
                    guard11Entity.Transform.Position = guard11AuthoredPosition;
                    guard11Entity.Transform.Rotation = guard11AuthoredRotation;
                    Call(guard11Controller, "StartAuthoredPatrol");

                    for (int frame = 0; frame < 6; frame++)
                    {
                        float dt = frame == 0 ? hitchDelta : 0.0167f;
                        Call(guard11Movement, "OnUpdateGameEntity", dt);
                        challenge.Update(dt);

                        Assert.That(Vector3.Dot(guard11Entity.Transform.Forward.normalized, Vector3.forward),
                            Is.GreaterThan(0.99f),
                            $"Guard 11 must stay aimed along its north-south patrol (dt1={hitchDelta}, frame={frame}).");
                        Assert.That(challenge.Capture().Kind, Is.EqualTo(1),
                            $"Player at stair arrival (75,20) must not be caught (dt1={hitchDelta}, frame={frame}).");
                        Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
                    }
                }

                // Team movement must first reach its exact center waypoint before following the next segment.
                guard11Movement.CancelMovement();
                guard11Entity.Transform.Position = guard11AuthoredPosition;
                Vector3 teamCenter = guard11AuthoredPosition + new Vector3(0.02f, 0f, 0.01f);
                typeof(ActorMovementController).GetField("_teamMovement", Members).SetValue(guard11Movement, true);
                try
                {
                    guard11Movement.SetupPath(new[] { teamCenter, teamCenter + Vector3.forward },
                        MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: false);
                    var teamPath = (Engine.Navigation.Path)Field(guard11Movement, "_currentPath");
                    Assert.That(teamPath.GetCurrentWayPoint(), Is.EqualTo(teamCenter),
                        "Team paths retain their exact center-start point even inside ordinary NPC arrival tolerance.");
                }
                finally
                {
                    typeof(ActorMovementController).GetField("_teamMovement", Members).SetValue(guard11Movement, false);
                    guard11Movement.CancelMovement();
                }

                // Guard 11 reversing 180 degrees at wp[0] after returning north must also not sweep east.
                Vector3 wp0 = guard11Info.Path.GameBoxWaypoints[0].ToUnityPosition();
                Vector3 wp1 = guard11Info.Path.GameBoxWaypoints[1].ToUnityPosition();
                guard11Movement.CancelMovement();
                guard11Entity.Transform.Position = new Vector3(wp0.x, guard11AuthoredPosition.y, wp0.z);
                guard11Entity.Transform.Forward = -Vector3.forward;
                guard11Movement.SetupPath(new[] { wp0, wp1 }, MovementMode.Walk,
                    EndOfPathActionType.WaitAndReverse, ignoreObstacle: true);
                for (int frame = 0; frame < 10; frame++)
                {
                    Call(guard11Movement, "OnUpdateGameEntity", 0.0167f);
                    challenge.Update(0.0167f);
                    Assert.That(Vector3.Dot(guard11Entity.Transform.Forward.normalized, Vector3.forward),
                        Is.GreaterThan(0.99f),
                        $"Guard 11 turnaround at wp[0] must align south without sweeping east (frame={frame}).");
                    Assert.That(challenge.Capture().Kind, Is.EqualTo(1));
                }

                // Save and reload in yn15 at (75, 20) during active stealth, then step a 50ms hitch frame.
                GameTimeProvider.Instance.PauseRequested = previousPause;
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 75, 20));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                states.TryGoToState(GameState.Gameplay);
                Assert.That(saves.SaveGameStateToSlot(3), Is.True);
                Assert.That(saves.TryLoadSlot(3, saves.GetSlotCardData(3).Revision, () => { }, out bool changed), Is.True);
                Assert.That(changed, Is.False);
                yield return Wait(() => !saves.IsRestoring, "reload active stealth save in q01/yn15");

                GameScene reloadedYn15 = scenes.GetCurrentScene();
                Assert.That(reloadedYn15.GetSceneInfo().Is("q01", "yn15"), Is.True);
                Assert.That(challenge.Capture().Kind, Is.EqualTo(1));
                Assert.That(reloadedYn15.GetActorGameEntity(0).GetComponent<ActorMovementController>().GetTilePosition(),
                    Is.EqualTo(new Vector2Int(75, 20)));

                IGameEntity reloadedGuard11 = reloadedYn15.GetActorGameEntity(11);
                ActorMovementController reloadedGuard11Movement = reloadedGuard11.GetComponent<ActorMovementController>();
                GameTimeProvider.Instance.PauseRequested = () => true;
                Call(reloadedGuard11Movement, "OnUpdateGameEntity", 0.050f);
                challenge.Update(0.050f);
                Assert.That(Vector3.Dot(reloadedGuard11.Transform.Forward.normalized, Vector3.forward),
                    Is.GreaterThan(0.99f));
                Assert.That(challenge.Capture().Kind, Is.EqualTo(1));

                // Genuine same-floor line-of-sight detection in yn15 must still trigger stealth failure (1702).
                reloadedGuard11Movement.CancelMovement();
                reloadedGuard11.Transform.Position = guard11AuthoredPosition;
                reloadedGuard11.Transform.Rotation = guard11AuthoredRotation;
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 48, 12));
                challenge.Update(0.0167f);
                Assert.That(challenge.Capture().Kind, Is.Zero,
                    "Standing directly inside Guard 11's same-floor cone must still fail stealth.");
                Assert.That(scripts.GetNumberOfRunningScripts(), Is.GreaterThan(0),
                    "Genuine detection must queue stealth failure script 1702.");
            }
            finally
            {
                GameTimeProvider.Instance.PauseRequested = previousPause;
                Call(scripts, "ClearScripts");
                challenge.Execute(new ResetGameStateCommand());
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
