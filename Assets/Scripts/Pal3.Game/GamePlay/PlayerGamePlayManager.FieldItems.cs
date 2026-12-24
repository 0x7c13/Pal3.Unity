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

        // Clearing waypoints on pause must preserve the limit for the next
        // search. Pursuit and authored patrols use unrestricted queues.
        private sealed class WanderReturnRoute : Queue<Vector3>
        {
            public void Plan(Tilemap map, ActorMovementController movement, Vector3 position, float leash)
            {
                Vector3 home = movement.SpawnPosition;
                if (!movement.IsOnSpawnLayer || (position - home).sqrMagnitude > leash * leash)
                {
                    Clear();
                    return;
                }

                map.BuildMonsterRoute(movement.GetCurrentLayerIndex(), position, home, this, searchRange: leash);
                foreach (Vector3 waypoint in this)
                {
                    leash -= Vector3.Distance(position, waypoint);
                    if (leash < 0f)
                    {
                        Clear();
                        return;
                    }
                    position = waypoint;
                }
            }
        }

        private readonly struct WanderCenter
        {
            public readonly Vector3 Position;
            public readonly long RouteVersion;

            public WanderCenter(Vector3 position, long routeVersion)
            {
                Position = position;
                RouteVersion = routeVersion;
            }
        }

        // Native range and speed tables from DataScript/scene.txt.
        internal static float MonsterWanderRadius(byte level) => (level switch
        {
            0 or 1 => 40f,
            2 => 60f,
            _ => 100f
        }).ToUnityDistance();

        private readonly Dictionary<int, (Vector3 Target, WanderCenter? LocalCenter, float RetryAt)> _wanderTargets = new();
        private readonly Dictionary<int, (WanderCenter Center, Vector3 Position, int Layer)> _pausedWanderCenters = new();
        private readonly System.Random _wanderRandom = new();
        private static readonly float[] MonsterPursuitSpeeds = { 160f, 210f, 240f };
        private readonly Dictionary<int, MonsterPursuit> _pursuingMonsters = new();
        private readonly Dictionary<int, Queue<Vector3>> _returningMonsters = new();
        private readonly Dictionary<int, float> _monsterReturnReplanAt = new();

        internal bool HasPendingMonsterReturn(int id) =>
            _returningMonsters.ContainsKey(id) || _pursuingMonsters.ContainsKey(id);

        // A local return can be rediscovered from the saved position. Saving
        // it as a chase would bypass the distance limit on load.
        internal bool ShouldSaveMonsterReturn(int id) =>
            _pursuingMonsters.ContainsKey(id) || _returningMonsters.TryGetValue(id, out var route) && route is not WanderReturnRoute;

        internal Vector3? GetWanderCenter(int id, Vector3 position, int layer)
        {
            if (_wanderTargets.TryGetValue(id, out var leg))
                return leg.LocalCenter?.Position;
            if (_pausedWanderCenters.TryGetValue(id, out var paused) && paused.Layer == layer && paused.Position == position)
                return paused.Center.Position;
            return null;
        }

        internal void RestoreWanderCenter(int id, Vector3 center, Vector3 position, int layer)
        {
            // Navigation revisions belong to the old scene. Recheck the route
            // once against the restored gates before resuming local movement.
            _pausedWanderCenters[id] = (new WanderCenter(center, -1), position, layer);
        }

        // An empty route is rebuilt against live ground after restoration.
        internal void RestoreMonsterReturn(int id)
        {
            _returningMonsters[id] = new Queue<Vector3>();
        }

        private void StandDownFieldMonsters(bool overworldHidden)
        {
            if (_pursuingMonsters.Count == 0 && _returningMonsters.Count == 0 && _wanderTargets.Count == 0)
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
            foreach (var (id, leg) in _wanderTargets)
            {
                StopWalk(id, leg.LocalCenter);
                // A local center means the route home was blocked or too long.
                if (returnHome && !leg.LocalCenter.HasValue)
                    _returningMonsters[id] = new WanderReturnRoute();
            }
            _wanderTargets.Clear();
            foreach (int id in _pursuingMonsters.Keys)
            {
                StopWalk(id);
                // An empty route is planned from the monster's current position after control resumes.
                _returningMonsters[id] = new Queue<Vector3>();
            }
            _pursuingMonsters.Clear();

            void StopWalk(int id, WanderCenter? localCenter = null)
            {
                IGameEntity entity = scene?.GetActorGameEntity(id);
                if (entity.IsNullOrDisposed())
                    return;

                var animation = entity.GetComponent<ActorActionController>();
                var movement = entity.GetComponent<ActorMovementController>();
                if (movement != null)
                    movement.FieldVelocity = Vector3.zero;
                // Repeated pauses must not move the roaming center along with the actor.
                if (localCenter.HasValue && movement != null)
                    _pausedWanderCenters[id] = (localCenter.Value, entity.Transform.Position, movement.GetCurrentLayerIndex());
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
                if (actor.FieldMonsterId == 0)
                    continue;
                if (!actor.IsActive ||
                    !monsterTypes.TryGetValue(actor.FieldMonsterId, out CombatActorInfo monster) ||
                    scene.GetActorGameEntity(id) is not { } entity || entity.IsNullOrDisposed() ||
                    entity.GetComponent<ActorMovementController>() is not { } movement)
                {
                    ForgetFieldMonster(id);
                    continue;
                }

                int layer = movement.GetCurrentLayerIndex();
                var controller = actor.HasFixedPatrol ? entity.GetComponent<ActorController>() : null;
                var animation = entity.GetComponent<ActorActionController>();
                // Keep explicit SCN patrols, including their waits and reversals.
                // Many field monsters have PathFollow set but no path at all.
                bool patrol = controller?.GetCurrentBehaviour() == ActorBehaviourType.PathFollow;
                bool canWander = actor.CanWander;
                bool temporaryPath = movement.IsMovementInProgress() && !(patrol && movement.IsFollowingAuthoredPatrol);
                if (layer < 0 || layer >= layerCount || temporaryPath || movement.HasScriptedMovement ||
                    movement.IsMovementOnHold || !animation.CanFieldMonsterControlAction())
                {
                    // A brief animation or movement hold need not discard
                    // the center. Resume only if the layer and position match.
                    if (_wanderTargets.Remove(id, out var leg))
                    {
                        if (leg.LocalCenter.HasValue)
                            _pausedWanderCenters[id] = (leg.LocalCenter.Value, entity.Transform.Position, layer);
                        movement.FieldVelocity = Vector3.zero;
                        animation.StopFieldMonsterWalk(preservePlayback: movement.IsMovementInProgress());
                    }
                    continue;
                }

                Vector3 position = entity.Transform.Position;
                if (!IsInsideFieldView(camera, position))
                {
                    if (!movement.IsMovementInProgress())
                        movement.SetFieldMonsterWalking(walking: false);
                    continue;
                }

                bool onPlayerLayer = layer == playerLayer;
                Vector3 towardPlayer = player - position;
                towardPlayer.y = 0f;
                Vector3 home = new GameBoxVector3(actor.Info.GameBoxXPosition, actor.Info.GameBoxYPosition,
                    actor.Info.GameBoxZPosition).ToUnityPosition();
                home.y = position.y;
                Vector3 playerAtMonsterHeight = new(player.x, position.y, player.z);
                float radius = MonsterWanderRadius(monster.MoveRangeLevel);
                float range = radius * 10f;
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
                    BeginFieldMonsterReturn(id, tilemap, movement, position, freeSpeed, range);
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
                    _pausedWanderCenters.Remove(id);
                    if (!_wanderTargets.Remove(id) && queuedReturn == null)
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
                            movement.SetFieldMonsterWalking(walking: distance > 0f);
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
                                movement.SetFieldMonsterWalking(walking: false);
                            }
                        }

                        continue;
                    }

                    _pursuingMonsters.Remove(id);
                    if (!movement.MonsterReturnPortal.HasValue)
                    {
                        BeginFieldMonsterReturn(id, tilemap, movement, position, freeSpeed);
                        if (!_returningMonsters.ContainsKey(id))
                            movement.SetFieldMonsterWalking(walking: false);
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
                        movement.SetFieldMonsterWalking(walking: false);
                    }
                    else
                    {
                        MovementResult result = FollowFieldMonsterRoute(actor, entity, movement, tilemap, waypoints, freeSpeed, deltaTime,
                            clearOnBlocked: patrol);
                        if (result == MovementResult.Completed || patrol && result == MovementResult.Blocked)
                        {
                            ForgetFieldMonsterReturn(id);
                            if (canWander)
                                _wanderTargets[id] = (entity.Transform.Position, null, 0f);
                        }
                        else if (result == MovementResult.Blocked)
                        {
                            // Retry a transient blocker on the same path once. A lasting
                            // obstruction must not pin the monster to a stale waypoint.
                            if (_monsterReturnReplanAt.ContainsKey(id))
                                BeginFieldMonsterReturn(id, tilemap, movement, position, freeSpeed, range);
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
                    WanderFieldMonster(actor, entity, movement, tilemap, radius, range, freeSpeed, deltaTime);
            }
        }

        private void WanderFieldMonster(GameActor actor, IGameEntity entity, ActorMovementController movement,
            Tilemap tilemap, float radius, float leash, float freeSpeed, float deltaTime)
        {
            var transform = entity.Transform;
            Vector3 position = transform.Position;
            Vector3 home = movement.SpawnPosition;
            home.y = position.y;
            int layer = movement.GetCurrentLayerIndex();
            bool CanReachHome() => movement.IsOnSpawnLayer && (position - home).sqrMagnitude <= leash * leash &&
                (position == home || tilemap.HasDirectMonsterRoute(layer, position, home));

            WanderCenter? local = null;
            Vector3 target;
            bool checkReturn = false;
            bool turnAtBoundary = false;
            if (_wanderTargets.TryGetValue(actor.Id, out var leg))
            {
                if (Time.time < leg.RetryAt)
                    return;
                target = leg.Target;
                local = leg.LocalCenter;
            }
            else if (_pausedWanderCenters.Remove(actor.Id, out var paused) && paused.Layer == layer && paused.Position == position)
            {
                // Pick a fresh destination against live ground, unless a script relocated the actor.
                local = paused.Center;
                target = position;
            }
            else
            {
                movement.FieldVelocity = Vector3.zero;
                // Resolve a displaced monster behind a wall immediately. Even a
                // first-frame interruption must respect the local roaming center.
                float distance = Vector3.Distance(position, home);
                checkReturn = !CanReachHome();
                // Keep the short forward probe for wall turns. Treat an outward
                // probe at the boundary as blocked, even on open ground.
                const float probe = .05f;
                target = checkReturn ? position : position + transform.Forward * Mathf.Max(radius - distance, probe);
                turnAtBoundary = !checkReturn && radius - distance < probe &&
                    (target - home).sqrMagnitude > Mathf.Max(radius * radius, distance * distance);
            }

            // Keep a world-space destination for the whole leg. Applying a persistent
            // local steering offset to each new facing made slow actors orbit in place.
            target.y = position.y;
            Vector3 center = local?.Position ?? home;
            center.y = position.y;
            if (target == position && !checkReturn)
            {
                if (local.HasValue && CanReachHome())
                {
                    local = null;
                    center = home;
                }
                // A gate can open around a bend. Retry once per map change
                // at a leg boundary, keeping the old center on failure.
                checkReturn = local.HasValue && local.Value.RouteVersion != tilemap.MonsterRouteVersion;
                if (!checkReturn)
                    target = ChooseWanderTarget(tilemap, layer, position, center, radius);
            }

            Vector3 velocity = WanderVelocity(target - position, movement.FieldVelocity, freeSpeed, deltaTime);
            float step = Mathf.Min(velocity.magnitude * deltaTime, 18f).ToUnityDistance();
            Vector3 next = Vector3.MoveTowards(position, target, step);
            bool moved = !turnAtBoundary && next != position && tilemap.HasDirectMonsterRoute(layer, position, next) &&
                movement.MoveTowardsOnCurrentLayer(target, MovementMode.Walk, step, actor.GetRotationSpeed() * deltaTime) != MovementResult.Blocked &&
                transform.Position != position;
            bool blocked = turnAtBoundary || !moved && next != position;
            if (blocked)
            {
                // Only face a route we can actually take. A blocked turn must not
                // become another local steering input on the following frame.
                Vector3 retreat = position - (target - position).normalized * (radius * .5f);
                target = (retreat - center).sqrMagnitude <= Mathf.Max(radius * radius, (position - center).sqrMagnitude) &&
                    tilemap.HasDirectMonsterRoute(layer, position, retreat)
                    ? retreat : ChooseWanderTarget(tilemap, layer, position, center, radius);
                if (target != position)
                    transform.Forward = (target - position).normalized;
            }
            // A tiny first step can compare equal to the current position.
            // Preserve acceleration until a step is large enough to test against the map.
            movement.FieldVelocity = blocked ? Vector3.zero : velocity;
            movement.SetFieldMonsterWalking(moved);
            if (checkReturn || target == position && !local.HasValue && position != home)
            {
                // A save can place a monster around a bend. A short way back
                // is fine, but idle wandering must not send it across the maze.
                if (TryStartWanderReturn(actor.Id, tilemap, movement, position, leash))
                    return;

                // Roam locally until the way home opens or another owner takes over.
                if (!local.HasValue)
                    center = position;
                local = new WanderCenter(center, tilemap.MonsterRouteVersion);
                target = ChooseWanderTarget(tilemap, layer, position, center, radius);
            }
            _wanderTargets[actor.Id] = (target, local, target == position ? Time.time + 1f : 0f);
        }

        private bool TryStartWanderReturn(int id, Tilemap map, ActorMovementController movement, Vector3 position, float leash)
        {
            var route = new WanderReturnRoute();
            route.Plan(map, movement, position, leash);
            if (route.Count == 0)
                return false;

            _wanderTargets.Remove(id);
            _returningMonsters[id] = route;
            return true;
        }

        private Vector3 ChooseWanderTarget(Tilemap map, int layer, Vector3 position, Vector3 home, float radius)
        {
            // Try different headings around the spawn, shortening the legs in narrow corridors.
            // No path search and no draws from the battle or loot streams.
            float angle = (float)_wanderRandom.NextDouble() * Mathf.PI * 2f;
            for (int i = 0; i < 8; i++)
            {
                Vector3 direction = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 target = home + direction * (i < 4 ? radius : radius * .5f);
                // A half-radius leg from the center meets the minimum by construction.
                if ((position == home || (target - position).sqrMagnitude >= radius * radius * .25f) &&
                    map.HasDirectMonsterRoute(layer, position, target))
                    return target;
                angle += Mathf.PI * .75f;
            }
            if (position != home)
                return map.HasDirectMonsterRoute(layer, position, home) ? home : position;

            // A narrow passage may fall between the sampled headings. Check
            // adjacent cells before treating the center as completely sealed.
            Vector2Int cell = map.GetTilePosition(position, layer);
            for (int i = 0; i < 4; i++)
            {
                var neighbor = cell + (i == 0 ? Vector2Int.right : i == 1 ? Vector2Int.left :
                    i == 2 ? Vector2Int.up : Vector2Int.down);
                if (!map.IsMonsterTileWalkable(neighbor, layer))
                    continue;
                Vector3 target = map.GetWorldPosition(neighbor, layer);
                target.y = position.y;
                if (map.HasDirectMonsterRoute(layer, position, target))
                    return target;
            }
            return position;
        }

        internal static Vector3 WanderVelocity(Vector3 offset, Vector3 velocity, float freeSpeed, float deltaTime)
        {
            // Role::Wander halves walk speed and caps steering at 30% of half force.
            const float acceleration = 800f * .5f * .3f;
            float speed = Mathf.Min(freeSpeed * .5f, velocity.magnitude + acceleration * deltaTime);
            return offset.normalized * speed;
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
            Vector3 position, float speed, float leash = float.PositiveInfinity)
        {
            // The authored home still defines the detection range. Return to
            // the actual spawn, and never plan a route for a stationary guard.
            if (speed > 0f)
            {
                if (!_returningMonsters.TryGetValue(id, out var route))
                    route = new Queue<Vector3>();
                if (route is WanderReturnRoute wander)
                {
                    wander.Plan(tilemap, movement, position, leash);
                    // The limited search already failed. Start a local leg next
                    // tick without running the same search again on unchanged ground.
                    if (wander.Count == 0)
                        _wanderTargets[id] = (position, new WanderCenter(position, tilemap.MonsterRouteVersion), 0f);
                }
                else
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
            _wanderTargets.Remove(id);
            _pausedWanderCenters.Remove(id);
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
                movement.SetFieldMonsterWalking(walking: false);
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
            movement.SetFieldMonsterWalking(walking);
            return result;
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
            _wanderTargets.Clear();
            _pausedWanderCenters.Clear();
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
