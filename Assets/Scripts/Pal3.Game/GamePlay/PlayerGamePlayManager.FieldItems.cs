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
        private const float MonsterCloseDetection = 120f;
        private const float MonsterEvasionLookahead = 144f;
        private const float MonsterPursuitReplanInterval = 0.25f;

        private static float MonsterSearchRadius(byte attackRangeLevel)
        {
#if PAL3
            // Role::Init always selects FindRadiusL in PAL3.
            return 400f;
#elif PAL3A
            // PAL3A selects FindRadiusS/M/L from the GDB attack range.
            // The unconditional close-contact check remains separate.
            return attackRangeLevel switch
            {
                0 or 1 => 100f,
                2 => 200f,
                _ => 400f
            };
#endif
        }

        private sealed class MonsterPursuit
        {
            internal int? Portal;
            internal Vector2Int PlayerTile;
            internal float ReplanAt;
            internal Queue<Vector3> Route;
        }

        // Native range and speed tables from DataScript/scene.txt.
        private static readonly float[] MonsterFreeRanges = { 40f, 40f, 60f, 100f };
        private readonly Dictionary<int, Vector3> _wanderDirections = new();
        private readonly System.Random _wanderRandom = new();
        private static readonly float[] MonsterPursuitSpeeds = { 160f, 210f, 240f };
        private readonly Dictionary<int, MonsterPursuit> _pursuingMonsters = new();
        private readonly Dictionary<int, Queue<Vector3>> _returningMonsters = new();
        private readonly Dictionary<int, float> _monsterReturnReplanAt = new();

        internal bool HasPendingMonsterReturn(int id) =>
            _returningMonsters.ContainsKey(id) || _pursuingMonsters.ContainsKey(id);

        // An empty route is rebuilt against live ground after restoration.
        internal void RestoreMonsterReturn(int id)
        {
            _returningMonsters[id] = new Queue<Vector3>();
        }

        private void StandDownFieldMonsters(bool overworldHidden)
        {
            if (_pursuingMonsters.Count == 0 && _returningMonsters.Count == 0 && _wanderDirections.Count == 0)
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

            // Native monster state 3 returns home when character control
            // resumes. Opening a menu alone does not require a route.
            bool returnHome = overworldHidden || _gameStateManager.GetCurrentState() is GameState.Gameplay or GameState.Cutscene;
            foreach (int id in _wanderDirections.Keys)
            {
                StopWalk(id);
                if (returnHome)
                    _returningMonsters[id] = new Queue<Vector3>();
            }
            _wanderDirections.Clear();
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
                var movement = entity.GetComponent<ActorMovementController>();
                if (movement != null)
                    movement.FieldVelocity = Vector3.zero;
                bool scriptedMovement = movement?.IsMovementInProgress() == true;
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
                if (!actor.IsActive || actor.FieldMonsterId == 0 ||
                    !monsterTypes.TryGetValue(actor.FieldMonsterId, out CombatActorInfo monster) ||
                    scene.GetActorGameEntity(id) is not { } entity || entity.IsNullOrDisposed() ||
                    entity.GetComponent<ActorMovementController>() is not { } movement)
                {
                    ForgetFieldMonster(id);
                    continue;
                }

                int layer = movement.GetCurrentLayerIndex();
                var controller = entity.GetComponent<ActorController>();
                var animation = entity.GetComponent<ActorActionController>();
                // Keep explicit SCN patrols, including their waits and reversals.
                // Many field monsters have PathFollow set but no path at all.
                bool patrol = actor.HasFixedPatrol && controller?.GetCurrentBehaviour() == ActorBehaviourType.PathFollow;
                bool canWander = actor.CanWander;
                bool temporaryPath = movement.IsMovementInProgress() && !(patrol && movement.IsFollowingAuthoredPatrol);
                if (layer < 0 || layer >= layerCount || temporaryPath || movement.HasScriptedMovement ||
                    movement.IsMovementOnHold || !animation.CanFieldMonsterControlAction())
                {
                    if (_wanderDirections.Remove(id))
                    {
                        movement.FieldVelocity = Vector3.zero;
                        animation.StopFieldMonsterWalk(preservePlayback: movement.IsMovementInProgress());
                    }
                    continue;
                }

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
                float freeRange = MonsterFreeRanges[Math.Min((int)monster.MoveRangeLevel, 3)];
                float range = (freeRange * 10f).ToUnityDistance();
                float searchRadius = MonsterSearchRadius(monster.AttackRangeLevel).ToUnityDistance();
                float freeSpeed = GameActor.MonsterFreeSpeed(monster.MoveSpeedLevel);
                float distance = towardPlayer.magnitude;
                _pursuingMonsters.TryGetValue(id, out MonsterPursuit pursuit);
                // A final chase step can overshoot the leash. Keep the return
                // route until a new pursuit could actually continue.
                float homeDistance = Vector3.Distance(position, home);
                bool acquired = false;
                if (_returningMonsters.TryGetValue(id, out Queue<Vector3> queuedReturn) && queuedReturn.Count == 0 &&
                    !movement.MonsterReturnPortal.HasValue)
                {
                    BeginFieldMonsterReturn(id, tilemap, movement, position, freeSpeed);
                }
                else if (pursuit == null && onPlayerLayer && canDetect && (evade || homeDistance <= range) &&
                    Vector3.Distance(playerAtMonsterHeight, home) <= range * 0.8f &&
                    // An authored patrol can briefly enter the wall margin.
                    // Let it leave before handing movement over to the pathfinder.
                    (!patrol || tilemap.IsMonsterTileWalkable(movement.GetTilePosition(), layer)) &&
                    (distance < MonsterCloseDetection.ToUnityDistance() ||
                        (distance < searchRadius &&
                            Vector3.Dot(entity.Transform.Forward, towardPlayer.normalized) > 0.7f &&
                            tilemap.HasClearSight(layer, movement.GetTilePosition(), tilemap.GetTilePosition(player, layer), monster: true))))
                {
                    acquired = true;
                    if (!_wanderDirections.Remove(id) && queuedReturn == null)
                        movement.FieldVelocity = patrol && movement.HasPatrolMomentum
                            ? entity.Transform.Forward * freeSpeed
                            : Vector3.zero;
                    if (patrol)
                    {
                        movement.CancelMovement();
                        animation.AdoptFieldMonsterWalkIfWalking();
                    }
                    pursuit = new MonsterPursuit();
                    _pursuingMonsters.Add(id, pursuit);
                    ForgetFieldMonsterReturn(id);
                }

                if (pursuit != null)
                {
                    float limit = evade
                        ? searchRadius * 1.4f
                        : range;
                    float limitDistance = evade ? distance : homeDistance;
                    float speed = MonsterPursuitSpeeds[Math.Min((int)monster.ChaseSpeedLevel, 2)];
                    if (!onPlayerLayer && !evade && limitDistance <= range && movement.IsOnSpawnLayer &&
                        actor.CanReturnFromPursuit && PursueThroughStairs(actor, entity, movement, tilemap, player, speed, deltaTime, pursuit))
                        continue;

                    if (onPlayerLayer && limitDistance <= limit)
                    {
                        if (pursuit.Portal.HasValue)
                        {
                            // The player turned back before the pursuer reached the stairs.
                            pursuit.Portal = null;
                            pursuit.Route = null;
                        }
                        // Both games calculate steering before detection. Carry the previous
                        // motion through the acquisition tick, then accelerate toward the target.
                        if (acquired && movement.FieldVelocity == Vector3.zero)
                        {
                            SetFieldMonsterAction(entity, walking: distance > 0f);
                            continue;
                        }
                        if (!evade)
                        {
                            PursueFieldPlayer(actor, entity, movement, tilemap, playerAtMonsterHeight, speed, deltaTime, pursuit, acquired);
                        }
                        else
                        {
                            pursuit.Route = null;
                            if (TryGetMonsterEvasionTarget(tilemap, layer, position, entity.Transform.Forward,
                                    playerAtMonsterHeight, out Vector3 destination))
                                MoveFieldMonster(actor, entity, movement, tilemap, destination, speed, deltaTime, acquired: acquired);
                            else
                            {
                                movement.FieldVelocity = Vector3.zero;
                                SetFieldMonsterAction(entity, walking: false);
                            }
                        }

                        continue;
                    }

                    _pursuingMonsters.Remove(id);
                    if (!movement.MonsterReturnPortal.HasValue)
                    {
                        BeginFieldMonsterReturn(id, tilemap, movement, position, freeSpeed);
                        if (!_returningMonsters.ContainsKey(id))
                            SetFieldMonsterAction(entity, walking: false);
                    }
                }

                if (movement.MonsterReturnPortal is int portal)
                {
                    ReturnThroughStairs(actor, entity, movement, tilemap, portal, freeSpeed, deltaTime);
                    continue;
                }

                if (_returningMonsters.TryGetValue(id, out Queue<Vector3> waypoints))
                {
                    if (_monsterReturnReplanAt.TryGetValue(id, out float retryAt) && Time.time < retryAt)
                    {
                        SetFieldMonsterAction(entity, walking: false);
                    }
                    else
                    {
                        MovementResult result = FollowFieldMonsterRoute(actor, entity, movement, tilemap, waypoints, freeSpeed, deltaTime,
                            clearOnBlocked: patrol);
                        if (result == MovementResult.Completed || patrol && result == MovementResult.Blocked)
                        {
                            ForgetFieldMonsterReturn(id);
                            if (canWander)
                                _wanderDirections[id] = ToWanderAxes(entity.Transform.Forward);
                        }
                        else if (result == MovementResult.Blocked)
                        {
                            // Retry a transient blocker on the same path once. A lasting
                            // obstruction must not pin the monster to a stale waypoint.
                            if (_monsterReturnReplanAt.ContainsKey(id))
                                BeginFieldMonsterReturn(id, tilemap, movement, position, freeSpeed);
                            else
                                _monsterReturnReplanAt[id] = Time.time + MonsterPursuitReplanInterval;
                        }
                        else
                            _monsterReturnReplanAt.Remove(id);
                    }
                }
                if (patrol && !_returningMonsters.ContainsKey(id))
                    controller.ResumeAuthoredPatrol();
                else if (canWander && queuedReturn == null && pursuit == null)
                    WanderFieldMonster(id, entity, movement, tilemap, home, freeRange, freeSpeed, deltaTime);
            }
        }

        private void WanderFieldMonster(int id, IGameEntity entity, ActorMovementController movement,
            Tilemap tilemap, Vector3 home, float freeRange, float freeSpeed, float deltaTime)
        {
            var transform = entity.Transform;
            Vector3 position = transform.Position;
            // The first heading starts at zero. Only a completed return seeds
            // the local wander direction with the actor's forward vector.
            if (!_wanderDirections.TryGetValue(id, out var direction))
                movement.FieldVelocity = Vector3.zero;

            // gbUnitRandVec normalizes the cube sample BEFORE dropping its Y.
            // Keep per-frame randomness separate from combat and loot rolls.
            Vector3 jitter = new(Sample(), Sample(), Sample());
            Vector3 velocity = SteerWander(ref direction, jitter, transform.Forward, movement.FieldVelocity,
                (home - position) * UnityPrimitivesConvertor.GameBoxUnitToUnityUnit, freeRange, freeSpeed, deltaTime);
            _wanderDirections[id] = direction;
            Vector3 step = Vector3.ClampMagnitude(velocity * deltaTime, 18f) / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            Vector3 target = position + step;
            bool moved = tilemap.HasDirectMonsterRoute(movement.GetCurrentLayerIndex(), position, target) &&
                movement.MoveTowardsOnCurrentLayer(target, MovementMode.Walk, step.magnitude, Mathf.PI) != MovementResult.Blocked &&
                transform.Position != position;
            if (!moved && step != Vector3.zero &&
                tilemap.HasDirectMonsterRoute(movement.GetCurrentLayerIndex(), position, position - step))
            {
                // Turn away from a blocked step without borrowing a patrol or changing floors.
                transform.Forward = -step.normalized;
                _wanderDirections[id] = ToWanderAxes(transform.Forward);
            }
            movement.FieldVelocity = moved ? velocity : Vector3.zero;
            SetFieldMonsterAction(entity, moved);

            float Sample() => (float)(_wanderRandom.NextDouble() * 2 - 1);
        }

        private static Vector3 ToWanderAxes(Vector3 world) => new(-world.x, 0f, world.z);

        internal static Vector3 SteerWander(ref Vector3 direction, Vector3 jitter, Vector3 forward, Vector3 velocity,
            Vector3 toHome, float range, float freeSpeed, float deltaTime)
        {
            // Role::Wander, UpdateSteer(RB_WANDER) and Monster_Wander in GameBox units.
            const float force = 800f * 0.5f;
            const float strength = force * 0.2f;
            jitter.Normalize();
            jitter.y = 0f;
            direction = (direction + jitter * 0.2f).normalized;
            Vector3 side = new(forward.z, 0f, -forward.x);
            Vector3 steer = (forward * (1.414f + direction.z) + side * direction.x) * strength;
            steer = Vector3.ClampMagnitude(steer, force * 0.3f);

            float excess = (velocity * 1.4f - toHome).magnitude - range;
            if (excess > 0f)
            {
                Vector3 back = toHome.normalized;
                direction = ToWanderAxes(back);
                steer = Vector3.ClampMagnitude(steer + back * (excess * 1.4f), force);
            }
            return Vector3.ClampMagnitude(velocity + steer * deltaTime, freeSpeed * 0.5f);
        }

        // Role::PathToLayer is available to an existing chase only. Neither
        // sight nor the close-range detection test can acquire across floors.
        private static bool PursueThroughStairs(GameActor actor, IGameEntity entity, ActorMovementController movement,
            Tilemap map, Vector3 player, float speed, float deltaTime, MonsterPursuit pursuit)
        {
            if (!pursuit.Portal.HasValue)
            {
                int layer = movement.GetCurrentLayerIndex();
                Vector3 start = entity.Transform.Position;
                int index = map.FindPortal(layer, start, out var approach, out var landing);
                if (index < 0 || !map.TryProjectPortal(1 - layer, landing, index, out var back))
                    return false;

                // Check both banks before committing. Reuse the route buffer
                // so a transition does not allocate three independent paths.
                var route = pursuit.Route ??= new Queue<Vector3>();
                map.BuildMonsterRoute(1 - layer, landing, player, route);
                if (route.Count == 0)
                    return false;
                map.BuildMonsterRoute(layer, back, movement.SpawnPosition, route);
                if (route.Count == 0)
                    return false;
                map.BuildMonsterRoute(layer, start, approach, route);
                if (route.Count == 0)
                    return false;
                pursuit.Portal = index;
            }

            var result = FollowFieldMonsterRoute(actor, entity, movement, map, pursuit.Route, speed, deltaTime);
            if (result == MovementResult.InProgress)
                return true;
            if (result == MovementResult.Blocked || !movement.TryCrossMonsterPortal(pursuit.Portal.Value))
                return false;
            pursuit.Portal = null;
            pursuit.Route = null;
            return true;
        }

        private void ReturnThroughStairs(GameActor actor, IGameEntity entity, ActorMovementController movement,
            Tilemap map, int portal, float speed, float deltaTime)
        {
            int id = actor.Id;
            if (_monsterReturnReplanAt.TryGetValue(id, out float retryAt) && Time.time < retryAt)
                return;

            if (!_returningMonsters.TryGetValue(id, out var route))
                _returningMonsters[id] = route = new Queue<Vector3>();
            int layer = movement.GetCurrentLayerIndex();
            var start = entity.Transform.Position;
            if (route.Count == 0 && map.FindPortal(layer, start, out var approach, out _, portal) >= 0)
                map.BuildMonsterRoute(layer, start, approach, route);

            var result = FollowFieldMonsterRoute(actor, entity, movement, map, route, speed, deltaTime);
            if (result == MovementResult.InProgress)
                return;
            if (result == MovementResult.Completed && movement.TryCrossMonsterPortal(portal))
            {
                BeginFieldMonsterReturn(id, map, movement, entity.Transform.Position, speed);
                return;
            }

            // The staircase can close while the monster is away. Wait on
            // this floor instead of running the home patrol on the wrong NAV.
            route.Clear();
            _monsterReturnReplanAt[id] = Time.time + 1f;
        }

        private void BeginFieldMonsterReturn(int id, Tilemap tilemap, ActorMovementController movement,
            Vector3 position, float speed)
        {
            // The authored home still defines the detection range. Return to
            // the actual spawn, and never plan a route for a stationary guard.
            if (speed > 0f)
            {
                if (!_returningMonsters.TryGetValue(id, out var route))
                    route = new Queue<Vector3>();
                tilemap.BuildMonsterRoute(movement.GetCurrentLayerIndex(), position, movement.SpawnPosition, route);
                if (route.Count > 0)
                {
                    _returningMonsters[id] = route;
                    _monsterReturnReplanAt.Remove(id);
                    return;
                }
            }
            movement.FieldVelocity = Vector3.zero;
            ForgetFieldMonsterReturn(id);
        }

        internal void ForgetFieldMonster(int id)
        {
            _wanderDirections.Remove(id);
            _pursuingMonsters.Remove(id);
            ForgetFieldMonsterReturn(id);
        }

        private void ForgetFieldMonsterReturn(int id)
        {
            _returningMonsters.Remove(id);
            _monsterReturnReplanAt.Remove(id);
        }

        private static void PursueFieldPlayer(GameActor actor, IGameEntity entity, ActorMovementController movement,
            Tilemap tilemap, Vector3 player, float speed, float deltaTime, MonsterPursuit pursuit, bool acquired)
        {
            int layer = movement.GetCurrentLayerIndex();
            Vector3 position = entity.Transform.Position;
            bool direct = (pursuit.Route == null || pursuit.Route.Count == 0 || Time.time >= pursuit.ReplanAt) &&
                tilemap.HasDirectMonsterRoute(layer, position, player);
            if (direct && MoveFieldMonster(actor, entity, movement, tilemap, player, speed, deltaTime, acquired: acquired) != MovementResult.Blocked)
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
                tilemap.BuildMonsterRoute(layer, position, player, pursuit.Route ??= new Queue<Vector3>());
            }

            // A blocked direct step already consumed the tick.
            if (!direct)
                FollowFieldMonsterRoute(actor, entity, movement, tilemap, pursuit.Route, speed, deltaTime, acquired: acquired);
        }

        private static MovementResult FollowFieldMonsterRoute(GameActor actor, IGameEntity entity, ActorMovementController movement,
            Tilemap tilemap, Queue<Vector3> waypoints, float speed, float deltaTime, bool clearOnBlocked = true, bool acquired = false)
        {
            int layer = movement.GetCurrentLayerIndex();
            if (waypoints.Count == 0 || !tilemap.IsMonsterTileWalkable(tilemap.GetTilePosition(waypoints.Peek(), layer), layer))
            {
                if (clearOnBlocked)
                    waypoints.Clear();
                movement.FieldVelocity = Vector3.zero;
                SetFieldMonsterAction(entity, walking: false);
                return MovementResult.Blocked;
            }

            MovementResult result = MoveFieldMonster(actor, entity, movement, tilemap, waypoints.Peek(), speed,
                deltaTime, walkingAfterArrival: waypoints.Count > 1, acquired: acquired, onRoute: true);
            if (result == MovementResult.Completed)
                waypoints.Dequeue();
            else if (result == MovementResult.Blocked && clearOnBlocked)
                waypoints.Clear();
            return result == MovementResult.Blocked ? MovementResult.Blocked :
                waypoints.Count == 0 ? MovementResult.Completed : MovementResult.InProgress;
        }

        internal static Vector3 SteerMonster(Vector3 velocity, Vector3 direction, float speed, float deltaTime)
        {
            // Role::Velocity2Steer and UpdateMonster, in GameBox units. The
            // acceleration acts on velocity, including its direction on a turn.
            Vector3 force = Vector3.ClampMagnitude(direction * speed - velocity, 800f);
            return Vector3.ClampMagnitude(velocity + force * deltaTime, speed);
        }

        private static MovementResult MoveFieldMonster(GameActor actor, IGameEntity entity,
            ActorMovementController movement, Tilemap tilemap, Vector3 destination, float speed, float deltaTime,
            bool walkingAfterArrival = false, bool acquired = false, bool onRoute = false)
        {
            Vector3 position = entity.Transform.Position;
            Vector3 offset = destination - position;
            offset.y = 0f;
            Vector3 direction = offset.normalized;
            Vector3 velocity = movement.FieldVelocity;
            if (!acquired)
                velocity = SteerMonster(velocity, direction, speed, deltaTime);

            float step = Mathf.Min(velocity.magnitude * deltaTime, 18f).ToUnityDistance();
            // Follow a planned corridor without cutting its corners. In open
            // ground preserve lateral momentum when the player changes course.
            if (onRoute)
                velocity = direction * velocity.magnitude;
            else if (offset.sqrMagnitude > step * step)
            {
                Vector3 heading = velocity.normalized;
                // The line to the target was checked, but inertia can carry a
                // turning monster across a different, blocked corner.
                if (tilemap.HasDirectMonsterRoute(movement.GetCurrentLayerIndex(), position, position + heading * step))
                    destination = position + heading * offset.magnitude;
                else
                    velocity = direction * velocity.magnitude;
            }

            MovementResult result = movement.MoveTowardsOnCurrentLayer(destination, MovementMode.Walk,
                step, actor.GetRotationSpeed() * deltaTime);
            bool walking = result == MovementResult.InProgress || result == MovementResult.Completed && walkingAfterArrival;
            movement.FieldVelocity = walking ? velocity : Vector3.zero;
            SetFieldMonsterAction(entity, walking);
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
                if (offset.sqrMagnitude > 0f && tilemap.HasDirectMonsterRoute(layer, position, destination))
                    return true;

                destination = position;
                for (int angle = -90; angle <= 90; angle += 30)
                {
                    if (angle == 0)
                        continue;

                    Vector3 candidate = position + Quaternion.AngleAxis(angle, Vector3.up) * offset;
                    float distance = (candidate - player).sqrMagnitude;
                    if (distance <= bestDistance || !tilemap.HasDirectMonsterRoute(layer, position, candidate))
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

        private static bool IsInsideFieldView(UnityEngine.Camera camera, Vector3 point)
        {
            Vector3 viewport = camera.WorldToViewportPoint(point);
            return viewport.z > 0f && viewport.x is >= 0f and <= 1f && viewport.y is >= 0f and <= 1f;
        }

        private void ResetFieldItemPresentation()
        {
            _wanderDirections.Clear();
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
                font = BattleEditor.BattleGui.GameFont,
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new UnityEngine.Color32(153, 235, 255, 255) },
            };
            int fontSize = Mathf.Max(16, Mathf.RoundToInt(Screen.height * 0.03f));
            _fieldMonsterCountStyle.fontSize = fontSize;
            float size = Mathf.Ceil(fontSize * 1.4f);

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
                var rect = new Rect(
                    Mathf.Clamp(screen.x - size * 0.5f, 0f, Screen.width - size),
                    Mathf.Max(0f, Screen.height - screen.y - size),
                    size,
                    size);
                uint count = _progress.GetContactEncounterCount(actor.Info.NumberOfMonsters);
                BattleEditor.BattleGui.Fill(rect, new UnityEngine.Color32(9, 22, 35, 196));
                GUI.Label(rect, count.ToString(), _fieldMonsterCountStyle);
            }
        }
#endif
    }
}
