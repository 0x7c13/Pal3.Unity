// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System;
    using System.Collections.Generic;
    using Actor;
    using Actor.Controllers;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Scene;
    using State;
    using UnityEngine;
    using FieldEffects = GameSystems.Team.PlayerProgressManager.FieldEffects;
#if PAL3
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Engine.Core.Implementation;
    using Engine.Coroutine;
    using Scene.SceneObjects;
#endif

    public partial class PlayerGamePlayManager
    {
        private const float MonsterSearchRadius = 400f;
        private const float MonsterCloseDetection = 120f;
        private const float MonsterEvasionLookahead = 144f;
        private const float MonsterPursuitReplanInterval = 0.25f;
#if PAL3
        private const float NativeMonsterPursuitMaxStep = 18f;
#endif

        private sealed class MonsterPursuit
        {
            internal Vector2Int PlayerTile;
            internal float ReplanAt;
            internal Queue<Vector3> Route;
#if PAL3
            internal float? IdleChaseSpeed;
#endif
        }

        // Native range and speed tables from DataScript/scene.txt.
        private static readonly float[] MonsterPursuitRanges = { 400f, 400f, 600f, 1000f };
        private static readonly float[] MonsterPursuitSpeeds = { 160f, 210f, 240f };
        private static readonly float[] MonsterReturnSpeeds = { 0f, 30f, 50f, 100f };
        private readonly Dictionary<int, MonsterPursuit> _pursuingMonsters = new();
        private readonly Dictionary<int, Queue<Vector3>> _returningMonsters = new();
        private readonly Dictionary<int, float> _monsterReturnReplanAt = new();

        private void StandDownFieldMonsters(bool overworldHidden)
        {
            if (_pursuingMonsters.Count == 0 && _returningMonsters.Count == 0)
                return;

            _monsterReturnReplanAt.Clear();
            GameScene scene = _sceneManager.GetCurrentScene();
            foreach ((int id, Queue<Vector3> route) in _returningMonsters)
            {
                if (route.Count == 0)
                    continue;

                StopWalk(id);
                route.Clear();
            }

            foreach (int id in _pursuingMonsters.Keys)
            {
                StopWalk(id);
                // An empty route is planned from the monster's current position after control resumes.
                _returningMonsters[id] = new Queue<Vector3>();
            }
            _pursuingMonsters.Clear();

            void StopWalk(int id)
            {
                IGameEntity entity = scene?.GetActorGameEntity(id);
                if (entity.IsNullOrDisposed())
                    return;

                var animation = entity.GetComponent<ActorActionController>();
                bool scriptedMovement = entity.GetComponent<ActorMovementController>()?.IsMovementInProgress() == true;
                if (overworldHidden && !scriptedMovement)
                    animation?.PauseFieldMonsterWalk();
                else
                    animation?.StopFieldMonsterWalk(preservePlayback: scriptedMovement);
            }
        }

        private void UpdateFieldMonsters(float deltaTime)
        {
            if (deltaTime <= 0f || _sceneManager.GetCurrentScene() is not { } scene ||
                UnityEngine.Camera.main is not { } camera)
                return;

            bool canDetect = !_progress.HasFieldEffect(FieldEffects.RepelDetection);
            bool evade = _progress.HasFieldEffect(FieldEffects.Evade);
            int playerLayer = _playerActorMovementController.GetCurrentLayerIndex();
            Tilemap tilemap = scene.GetTilemap();
            int layerCount = tilemap.GetLayerCount();
            if (playerLayer < 0 || playerLayer >= layerCount)
                return;

            var monsterTypes = _resourceProvider.GetCombatActorInfos();
            Vector3 player = _playerActorGameEntity.Transform.Position;
            foreach ((int id, GameActor actor) in scene.GetAllActors())
            {
                if (!actor.IsActive || actor.Info.Type != ActorType.CombatNpc || Array.Find(actor.Info.MonsterIds, value => value != 0) == 0 ||
                    !monsterTypes.TryGetValue((int)Array.Find(actor.Info.MonsterIds, value => value != 0), out CombatActorInfo monster) ||
                    scene.GetActorGameEntity(id) is not { } entity || entity.IsNullOrDisposed() ||
                    entity.GetComponent<ActorMovementController>() is not { } movement)
                {
                    _pursuingMonsters.Remove(id);
                    ForgetFieldMonsterReturn(id);
                    continue;
                }

                int layer = movement.GetCurrentLayerIndex();
                var controller = entity.GetComponent<ActorController>();
                bool patrol = controller?.GetCurrentBehaviour() == ActorBehaviourType.PathFollow && !movement.HasScriptedMovement;
                if (layer < 0 || layer >= layerCount || movement.IsMovementInProgress() && !patrol)
                    continue;

                Vector3 position = entity.Transform.Position;
                if (!IsInsideFieldView(camera, position))
                {
                    if (!movement.IsMovementInProgress())
                        SetFieldMonsterAction(entity, walking: false);
                    continue;
                }

                bool onPlayerLayer = layer == playerLayer;
                Vector3 towardPlayer = player - position;
                towardPlayer.y = 0f;
                Vector3 home = new GameBoxVector3(actor.Info.GameBoxXPosition, actor.Info.GameBoxYPosition,
                    actor.Info.GameBoxZPosition).ToUnityPosition();
                home.y = position.y;
                Vector3 playerAtMonsterHeight = new(player.x, position.y, player.z);
                float range = MonsterPursuitRanges[Math.Min((int)monster.MoveRangeLevel, 3)].ToUnityDistance();
                float distance = towardPlayer.magnitude;
                _pursuingMonsters.TryGetValue(id, out MonsterPursuit pursuit);
#if PAL3
                bool firstPursuitFrame = pursuit == null;
#endif
                if (_returningMonsters.TryGetValue(id, out Queue<Vector3> queuedReturn) && queuedReturn.Count == 0)
                {
                    BeginFieldMonsterReturn(id, tilemap, layer, position, home);
                }
                else if (pursuit == null && onPlayerLayer && canDetect && Vector3.Distance(playerAtMonsterHeight, home) < range * 0.8f &&
                    (distance < MonsterCloseDetection.ToUnityDistance() ||
                        (distance < MonsterSearchRadius.ToUnityDistance() &&
                            Vector3.Dot(entity.Transform.Forward, towardPlayer.normalized) > 0.7f &&
                            HasFieldMonsterSight(tilemap, layer, position, player))))
                {
#if PAL3
                    bool startsFromRest = !evade && monster.MoveSpeedLevel == 0 &&
                        queuedReturn == null && !movement.IsMovementInProgress();
#endif
                    if (patrol || movement.IsMovementInProgress())
                    {
                        movement.CancelMovement();
                        entity.GetComponent<ActorActionController>()?.AdoptFieldMonsterWalkIfWalking();
                    }
                    pursuit = new MonsterPursuit();
#if PAL3
                    if (startsFromRest)
                        pursuit.IdleChaseSpeed = 0f;
#endif
                    _pursuingMonsters.Add(id, pursuit);
                    ForgetFieldMonsterReturn(id);
                }

                if (pursuit != null)
                {
                    float limit = evade
                        ? MonsterSearchRadius.ToUnityDistance() * 1.4f
                        : range;
                    float limitDistance = evade ? distance : Vector3.Distance(position, home);
                    if (onPlayerLayer && limitDistance <= limit)
                    {
                        float speed = MonsterPursuitSpeeds[Math.Min((int)monster.ChaseSpeedLevel, 2)];
                        if (!evade)
                        {
#if PAL3
                            if (pursuit.IdleChaseSpeed is float currentSpeed)
                            {
                                // PAL3 evaluates steering before entering pursuit. From the next
                                // tick, the speed error contributes over that tick's time step.
                                if (!firstPursuitFrame)
                                    currentSpeed = Mathf.Lerp(currentSpeed, speed, deltaTime);

                                pursuit.IdleChaseSpeed = currentSpeed;
                                speed = Mathf.Min(currentSpeed, NativeMonsterPursuitMaxStep / deltaTime);
                            }
#endif
                            PursueFieldPlayer(actor, entity, movement, tilemap, playerAtMonsterHeight, speed, deltaTime, pursuit);
                        }
                        else
                        {
#if PAL3
                            pursuit.IdleChaseSpeed = null;
#endif
                            pursuit.Route = null;
                            if (TryGetMonsterEvasionTarget(tilemap, layer, position, entity.Transform.Forward,
                                    playerAtMonsterHeight, out Vector3 destination))
                                MoveFieldMonster(actor, entity, movement, destination, speed, deltaTime);
                            else
                                SetFieldMonsterAction(entity, walking: false);
                        }

                        continue;
                    }

                    _pursuingMonsters.Remove(id);
                    BeginFieldMonsterReturn(id, tilemap, layer, position, home);
                    if (!_returningMonsters.ContainsKey(id))
                        SetFieldMonsterAction(entity, walking: false);
                }

                if (_returningMonsters.TryGetValue(id, out Queue<Vector3> waypoints))
                {
                    float speed = MonsterReturnSpeeds[Math.Min((int)monster.MoveSpeedLevel, 3)];
                    if (speed <= 0f)
                    {
                        SetFieldMonsterAction(entity, walking: false);
                        ForgetFieldMonsterReturn(id);
                    }
                    else if (_monsterReturnReplanAt.TryGetValue(id, out float retryAt) && Time.time < retryAt)
                    {
                        SetFieldMonsterAction(entity, walking: false);
                    }
                    else
                    {
                        MovementResult result = FollowFieldMonsterRoute(actor, entity, movement, waypoints, speed, deltaTime,
                            clearOnBlocked: patrol);
                        if (result == MovementResult.Completed || patrol && result == MovementResult.Blocked)
                            ForgetFieldMonsterReturn(id);
                        else if (result == MovementResult.Blocked)
                            _monsterReturnReplanAt[id] = Time.time + MonsterPursuitReplanInterval;
                    }
                }
                if (patrol && !_pursuingMonsters.ContainsKey(id) && !_returningMonsters.ContainsKey(id))
                    controller.ResumeAuthoredPatrol();
            }
        }

        private void BeginFieldMonsterReturn(int id, Tilemap tilemap, int layer, Vector3 position, Vector3 home)
        {
            Queue<Vector3> route = GetFieldMonsterRoute(tilemap, layer, position, home);
            if (route.Count > 0)
            {
                _returningMonsters[id] = route;
                _monsterReturnReplanAt.Remove(id);
            }
            else
            {
                ForgetFieldMonsterReturn(id);
            }
        }

        private void ForgetFieldMonsterReturn(int id)
        {
            _returningMonsters.Remove(id);
            _monsterReturnReplanAt.Remove(id);
        }

        private static void PursueFieldPlayer(GameActor actor, IGameEntity entity, ActorMovementController movement,
            Tilemap tilemap, Vector3 player, float speed, float deltaTime, MonsterPursuit pursuit)
        {
            int layer = movement.GetCurrentLayerIndex();
            Vector3 position = entity.Transform.Position;
            if (HasDirectMonsterRoute(tilemap, layer, position, player) &&
                MoveFieldMonster(actor, entity, movement, player, speed, deltaTime) != MovementResult.Blocked)
            {
                pursuit.Route = null;
                return;
            }

            Vector2Int playerTile = tilemap.GetTilePosition(player, layer);
            if (pursuit.Route == null || (Time.time >= pursuit.ReplanAt &&
                (pursuit.PlayerTile != playerTile || pursuit.Route.Count == 0)))
            {
                pursuit.PlayerTile = playerTile;
                pursuit.ReplanAt = Time.time + MonsterPursuitReplanInterval;
                pursuit.Route = GetFieldMonsterRoute(tilemap, layer, position, player);
            }

            FollowFieldMonsterRoute(actor, entity, movement, pursuit.Route, speed, deltaTime);
        }

        private static MovementResult FollowFieldMonsterRoute(GameActor actor, IGameEntity entity, ActorMovementController movement,
            Queue<Vector3> waypoints, float speed, float deltaTime, bool clearOnBlocked = true)
        {
            if (waypoints.Count == 0 || speed <= 0f)
            {
                SetFieldMonsterAction(entity, walking: false);
                return waypoints.Count == 0 ? MovementResult.Blocked : MovementResult.Completed;
            }

            MovementResult result = MoveFieldMonster(actor, entity, movement, waypoints.Peek(), speed,
                deltaTime, walkingAfterArrival: waypoints.Count > 1);
            if (result == MovementResult.Completed)
                waypoints.Dequeue();
            else if (result == MovementResult.Blocked && clearOnBlocked)
                waypoints.Clear();
            return result == MovementResult.Blocked ? MovementResult.Blocked :
                waypoints.Count == 0 ? MovementResult.Completed : MovementResult.InProgress;
        }

        private static MovementResult MoveFieldMonster(GameActor actor, IGameEntity entity,
            ActorMovementController movement, Vector3 destination, float speed, float deltaTime,
            bool walkingAfterArrival = false)
        {
            MovementResult result = movement.MoveTowardsOnCurrentLayer(destination, MovementMode.Walk,
                speed.ToUnityDistance() * deltaTime, actor.GetRotationSpeed() * deltaTime);
            SetFieldMonsterAction(entity, result == MovementResult.InProgress ||
                (result == MovementResult.Completed && walkingAfterArrival));
            return result;
        }

        private static void SetFieldMonsterAction(IGameEntity entity, bool walking)
        {
            var animation = entity.GetComponent<ActorActionController>();
            if (walking)
                animation.StartFieldMonsterWalk();
            else
                animation.StopFieldMonsterWalk();
        }

        private static bool TryGetMonsterEvasionTarget(Tilemap tilemap, int layer, Vector3 position, Vector3 forward,
            Vector3 player, out Vector3 destination)
        {
            Vector3 away = position - player;
            away.y = 0f;
            forward.y = 0f;
            Vector3 heading = away.sqrMagnitude > 0f ? away.normalized : forward.normalized;
            float lookahead = MonsterEvasionLookahead.ToUnityDistance();

            // Use a shorter clear route when a corridor cannot fit the full lookahead.
            for (int divisor = 1; divisor <= 16; divisor *= 2)
            {
                Vector3 offset = heading * (lookahead / divisor);
                float bestDistance = (position - player).sqrMagnitude;
                destination = position + offset;
                if (offset.sqrMagnitude > 0f && HasDirectMonsterRoute(tilemap, layer, position, destination))
                    return true;

                destination = position;
                for (int angle = -90; angle <= 90; angle += 30)
                {
                    if (angle == 0)
                        continue;

                    Vector3 candidate = position + Quaternion.AngleAxis(angle, Vector3.up) * offset;
                    float distance = (candidate - player).sqrMagnitude;
                    if (distance <= bestDistance || !HasDirectMonsterRoute(tilemap, layer, position, candidate))
                        continue;

                    bestDistance = distance;
                    destination = candidate;
                }

                if (destination != position)
                    return true;
            }

            destination = position;
            return false;
        }

        private static bool HasFieldMonsterSight(Tilemap tilemap, int layer, Vector3 position, Vector3 player)
        {
            // The original field sight test visits the tile centers along this line.
            // Movement separately checks every tile crossed by the world-space ray.
            Vector2Int current = tilemap.GetTilePosition(position, layer);
            Vector2Int target = tilemap.GetTilePosition(player, layer);
            int dx = Math.Abs(target.x - current.x);
            int dy = Math.Abs(target.y - current.y);
            int stepX = Math.Sign(target.x - current.x);
            int stepY = Math.Sign(target.y - current.y);
            int error = dx - dy;
            while (tilemap.TryGetTile(current, layer, out var floor) && floor.IsWalkable())
            {
                if (current == target)
                    return true;

                int doubled = error * 2;
                if (doubled >= -dy)
                {
                    error -= dy;
                    current.x += stepX;
                }
                if (doubled <= dx)
                {
                    error += dx;
                    current.y += stepY;
                }
            }

            return false;
        }

        private static Queue<Vector3> GetFieldMonsterRoute(Tilemap tilemap, int layer, Vector3 position, Vector3 destination)
        {
            var route = new Queue<Vector3>();
            Vector2Int from = tilemap.GetTilePosition(position, layer);
            Vector2Int to = tilemap.GetTilePosition(destination, layer);
            if (from != to)
            {
                Vector2Int[] tiles = tilemap.FindPathToTilePositionThreadSafe(from, to, layer,
                    new HashSet<Vector2Int>(), requireReachable: true);
                if (tiles.Length == 0)
                    return route;

                // The pathfinder tests tile-center segments. Start at the center before following those segments.
                route.Enqueue(tilemap.GetWorldPosition(from, layer));
                foreach (Vector2Int tile in tiles)
                    route.Enqueue(tilemap.GetWorldPosition(tile, layer));
            }

            if (tilemap.TryGetTile(to, layer, out var floor) && floor.IsWalkable())
            {
                destination.y = floor.GameBoxYPosition.ToUnityYPosition();
                route.Enqueue(destination);
            }
            return route;
        }

        private static bool HasDirectMonsterRoute(Tilemap tilemap, int layer, Vector3 start, Vector3 end)
        {
            GameBoxVector3 minimum = tilemap.GetLayer(layer).GameBoxMinWorldPosition;
            Vector2 origin = ToGridPosition(start);
            Vector2 destination = ToGridPosition(end);
            Vector2Int current = Vector2Int.FloorToInt(origin);
            Vector2Int target = Vector2Int.FloorToInt(destination);
            if (!IsWalkable(current) || !IsWalkable(target))
                return false;

            // Visit every tile crossed by the ray. Sampling at fixed intervals can miss a corner.
            Vector2 delta = destination - origin;
            Vector2Int step = new(Math.Sign(delta.x), Math.Sign(delta.y));
            Vector2 interval = new(1f / Math.Abs(delta.x), 1f / Math.Abs(delta.y));
            float crossingX = FirstCrossing(origin.x, current.x, step.x, delta.x);
            float crossingY = FirstCrossing(origin.y, current.y, step.y, delta.y);
            while (current != target)
            {
                bool crossX = current.x != target.x && (current.y == target.y || crossingX <= crossingY);
                bool crossY = current.y != target.y && (current.x == target.x || crossingY <= crossingX);
                if (crossX && crossY &&
                    (!IsWalkable(current + new Vector2Int(step.x, 0)) ||
                        !IsWalkable(current + new Vector2Int(0, step.y))))
                    return false;

                if (crossX)
                {
                    current.x += step.x;
                    crossingX += interval.x;
                }
                if (crossY)
                {
                    current.y += step.y;
                    crossingY += interval.y;
                }
                if (!IsWalkable(current))
                    return false;
            }

            return true;

            Vector2 ToGridPosition(Vector3 world)
            {
                const float tileSize = 12f;
                GameBoxVector3 point = world.ToGameBoxPosition();
                return new Vector2((point.X - minimum.X) / tileSize, (point.Z - minimum.Z) / tileSize);
            }

            bool IsWalkable(Vector2Int position) => tilemap.TryGetTile(position, layer, out var tile) && tile.IsWalkable();

            static float FirstCrossing(float origin, int tile, int step, float delta) =>
                step == 0 ? float.PositiveInfinity : (tile + (step > 0 ? 1 : 0) - origin) / delta;
        }

        private static bool IsInsideFieldView(UnityEngine.Camera camera, Vector3 point)
        {
            Vector3 viewport = camera.WorldToViewportPoint(point);
            return viewport.z > 0f && viewport.x is >= 0f and <= 1f && viewport.y is >= 0f and <= 1f;
        }

        private void ResetFieldItemPresentation()
        {
            _pursuingMonsters.Clear();
            _returningMonsters.Clear();
            _monsterReturnReplanAt.Clear();
#if PAL3
            _seekingMouse?.Destroy();
            _seekingMouse = null;
            _seekingMouseScene = null;
            _gameStateManager.RemoveGamePlayStateLocker(_seekingMouseLocker);
#endif
        }

#if PAL3
        private readonly Guid _seekingMouseLocker = Guid.NewGuid();
        private GameScene _seekingMouseScene;
        private IGameEntity _seekingMouse;
        private GUIStyle _fieldMonsterCountStyle;

        internal bool TryShowSeekingMouse()
        {
            GameScene scene = _sceneManager.GetCurrentScene();
            if (scene == null || _seekingMouseScene != null || _playerActorGameEntity.IsNullOrDisposed() ||
                scene.GetAllSceneObjects().Values.OfType<CollectableObject>().FirstOrDefault(
                    item => item.IsAvailableHiddenTreasure) is not { } treasure)
                return false;

            Vector3 position = treasure.GetGameEntity()?.Transform.Position ?? treasure.ObjectInfo.GameBoxPosition.ToUnityPosition();
            _seekingMouseScene = scene;
            _gameStateManager.AddGamePlayStateLocker(_seekingMouseLocker);
            _gameStateManager.TryGoToState(GameState.Cutscene);
            Pal3.Instance.StartCoroutine(ShowSeekingMouse(scene, position));
            return true;
        }

        private IEnumerator ShowSeekingMouse(GameScene scene, Vector3 position)
        {
            try
            {
                const string model = "dxd";
                if (_resourceProvider.GetActorActionConfig(model, model + ".ini") != null)
                {
                    var actor = new GameActor(_resourceProvider, new ScnNpcInfo
                    {
                        Id = 254,
                        Name = model,
                        InitActive = 1,
                        InitBehaviour = ActorBehaviourType.None,
                        Type = ActorType.StoryNpc,
                    });
                    _seekingMouse = GameEntityFactory.Create("Seeking mouse");
                    _seekingMouse.Transform.Position = position;
                    var animation = _seekingMouse.AddComponent<VertexAnimationActorActionController>();
                    animation.Init(_resourceProvider, actor, hasColliderAndRigidBody: false, isDropShadowEnabled: false,
                        autoStand: false, canPerformHoldAnimation: false);
                    animation.PerformAction("z2");
                }

                Pal3.Instance.Execute(new CameraFollowPlayerCommand(1));
                GameBoxVector3 focus = position.ToGameBoxPosition();
                Pal3.Instance.Execute(new CameraFocusOnPositionCommand(focus.X, focus.Y, focus.Z));
                yield return CoroutineYieldInstruction.WaitForGameSeconds(1f);
            }
            finally
            {
                if (ReferenceEquals(_seekingMouseScene, scene))
                {
                    _seekingMouse?.Destroy();
                    _seekingMouse = null;
                    _seekingMouseScene = null;
                    _cameraManager.ReturnToPlayer();
                    _gameStateManager.RemoveGamePlayStateLocker(_seekingMouseLocker);
                    _gameStateManager.TryGoToState(GameState.Gameplay);
                }
            }
        }

        internal void DrawFieldMonsterCounts()
        {
            if (Event.current.type != EventType.Repaint ||
                _gameStateManager.GetCurrentState() is not (GameState.Gameplay or GameState.Cutscene) ||
                !_progress.HasFieldEffect(FieldEffects.RevealEnemyCount) ||
                _sceneManager.GetCurrentScene() is not { } scene || UnityEngine.Camera.main is not { } camera)
                return;

            _fieldMonsterCountStyle ??= new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 16,
                normal = { textColor = new UnityEngine.Color32(200, 200, 200, 128) },
            };

            foreach ((int id, GameActor actor) in scene.GetAllActors())
            {
                if (!actor.IsActive || actor.Info.Type != ActorType.CombatNpc ||
                    scene.GetActorGameEntity(id) is not { } entity || entity.IsNullOrDisposed() ||
                    entity.GetComponent<ActorActionController>() is not { } animation)
                    continue;

                Bounds bounds = animation.GetRendererBounds();
                Vector3 head = new(bounds.center.x, bounds.max.y, bounds.center.z);
                if (!IsInsideFieldView(camera, head))
                    continue;

                Vector3 screen = camera.WorldToScreenPoint(head);
                GUI.Label(new Rect(screen.x - 24f, Screen.height - screen.y - 22f, 48f, 22f),
                    actor.Info.NumberOfMonsters.ToString(), _fieldMonsterCountStyle);
            }
        }
#endif
    }
}
