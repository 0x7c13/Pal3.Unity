// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Command;
    using Common;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using Vector2 = UnityEngine.Vector2;
    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.MovableCarrier)]
    public sealed class MovableCarrierObject : SceneObject
    {
        private const float MOVE_SPEED = 5f;

        private StandingPlatformController _platformController;

        private bool _isInteractionInProgress;

        internal bool? NativeCarrierAtEnd
        {
            get; set;
        }

        public MovableCarrierObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

#if PAL3
        internal bool RequiresFootContact =>
            (SceneInfo.Is("m17", "7") && ObjectInfo.Id is 18 or 19 or 21 or 26) ||
            (SceneInfo.Is("m25", "2") && ObjectInfo.Id == 7);

        // Cover the last walkable step without increasing disembark distance.
        private float BoardingPadding
        {
            get
            {
                if (RequiresFootContact)
                    return SceneInfo.Is("m17", "7") && ObjectInfo.Id != 26
                        ? 18f.ToUnityDistance()
                        : 12f.ToUnityDistance();

                if (SceneInfo.Is("m17", "4") || (SceneInfo.Is("m17", "6") && ObjectInfo.Id is 7 or 10))
                    return 18f.ToUnityDistance();

                return 0f;
            }
        }
#endif

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            Bounds bounds = GetMeshBounds();
            float padding = 12f.ToUnityDistance();
#if PAL3
            // These stops leave a gap beyond the last walkable tile. Use the
            // horizontal padding from PAL3 SceneObj::FillMapRect (type 5).
            if (SceneInfo.Is("m20", "3") || SceneInfo.Is("m20", "4") ||
                (SceneInfo.Is("m25", "2") && ObjectInfo.Id == 7))
                padding *= 2.5f;
            padding += BoardingPadding;
#endif
            bounds.size += new Vector3(padding, 0.2f, padding);

#if PAL3
            if (SceneInfo.Is("m23", "5") &&
                ObjectInfo.Name.Equals("_d.pol", StringComparison.OrdinalIgnoreCase))
            {
                bounds = new Bounds
                {
                    center = bounds.center,
                    size = new Vector3(8.5f, 13.5f, 8.5f),
                };
            }
#elif PAL3A
            if (SceneInfo.Is("m10", "2") &&
                (ObjectInfo.Name.Equals("_f.pol", StringComparison.OrdinalIgnoreCase) ||
                 ObjectInfo.Name.Equals("_g.pol", StringComparison.OrdinalIgnoreCase)))
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, -0.3f, 0f),
                    size = new Vector3(6f, 0.7f, 6f),
                };
            }
#endif

            _platformController = sceneObjectGameEntity.AddComponent<StandingPlatformController>();
            _platformController.Init(bounds, ObjectInfo.LayerIndex);
            _platformController.Carrier = this;
            _platformController.OnPlayerActorEntered += OnPlayerActorEntered;

            return sceneObjectGameEntity;
        }

        // At these corners a straight tap hits the bank edge before it reaches
        // the deck. Approach the walkable tile opposite the mooring first.
        internal void AppendBoardingApproach(Tilemap map, Vector3 from, List<Vector3> path)
        {
            int layer = ObjectInfo.LayerIndex;
#if PAL3
            if ((SceneInfo.Is("m17", "7") && ObjectInfo.Id is 18 or 19 or >= 21 and <= 27) ||
                (SceneInfo.Is("m17", "6") && (ObjectInfo.Id == 8 || ObjectInfo.Id == 9 && IsNearFirstWaypoint())))
            {
                if (FindTowerBank(map, from, layer) is { } route)
                {
                    // Approach the water only when level with the selected raft.
                    // Cutting diagonally across the bank can board a neighbour.
                    var start = map.GetTilePosition(from, layer);
                    if (start != map.GetTilePosition(route.Bank, layer))
                    {
                        if (StartsBesideMooredRaft(start))
                            path.Add(map.GetWorldPosition(start + Vector2Int.up, layer));
                        else
                        {
                            // From the waterside half of the same 0.6-unit strip,
                            // step inland to its centreline before walking along it.
                            float offset = Vector3.Dot(from - route.Bank, route.TowardWater);
                            if (offset is > 0f and < .3f)
                                path.Add(from - route.TowardWater * offset);
                        }
                        path.Add(route.Bank);
                    }
                    // Stop just inside the last tile so a running step can't skip the shore.
                    path.Add(route.Bank + route.TowardWater * .29f);
                }
                return;
            }
#endif
            if (GetBoardingTile() is not { } tile)
                return;

            var bank = map.GetWorldPosition(tile, layer);
            if (map.HasDirectWalkingRoute(layer, from, bank))
                path.Add(bank);
        }

#if PAL3
        // These two crossings start beside a return dock. Step one cell
        // inland before turning across the bow of the raft parked there.
        private bool StartsBesideMooredRaft(Vector2Int start)
        {
            int neighbour = ObjectInfo.Id switch
            {
                22 when start.y == 201 && start.x <= 171 => 19,
                25 when start.y == 277 && start.x >= 190 => 21,
                _ => -1,
            };
            if (neighbour < 0)
                return false;

            var scene = Engine.Services.ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene();
            return scene?.GetSceneObject(neighbour) is MovableCarrierObject raft &&
                raft.IsActivated && !raft.IsNearFirstWaypoint();
        }

        // At an L-shaped corner, favour the shore the player is following
        // by measuring distance perpendicular to each bank.
        private (Vector3 Bank, Vector3 TowardWater)? FindTowerBank(Tilemap map, Vector3 from, int layer)
        {
            var center = map.GetTilePosition(ScriptMovementPosition, layer);
            float best = float.MaxValue;
            (Vector3 Bank, Vector3 TowardWater)? route = null;
            CheckSide(Vector2Int.left);
            CheckSide(Vector2Int.right);
            CheckSide(Vector2Int.up);
            CheckSide(Vector2Int.down);
            return route;

            void CheckSide(Vector2Int direction)
            {
                // The tower's moorings are at most five cells from the deck centre.
                for (int step = 1; step <= 5; step++)
                {
                    var cell = center + direction * step;
                    if (!map.TryGetTile(cell, layer, out var floor) || !floor.IsWalkable())
                        continue;

                    var bank = map.GetWorldPosition(cell, layer);
                    float distance = MathF.Abs(direction.x != 0 ? bank.x - from.x : bank.z - from.z);
                    if (distance < best && map.HasDirectWalkingRoute(layer, from, bank))
                    {
                        best = distance;
                        route = (bank, new Vector3(direction.x, 0f, -direction.y));
                    }
                    break;
                }
            }
        }
#endif

        private Vector2Int? GetBoardingTile()
        {
#if PAL3
            if (SceneInfo.Is("m17", "6") && !IsNearFirstWaypoint())
            {
                if (ObjectInfo.Id == 7)
                    return new(155, 134);
                if (ObjectInfo.Id == 9)
                    return new(191, 171);
            }
            if (SceneInfo.Is("m25", "2"))
            {
                if (ObjectInfo.Id == 7 && !IsNearFirstWaypoint())
                    return new(224, 66);
                if (ObjectInfo.Id == 8 && IsNearFirstWaypoint())
                    return new(51, 116);
            }
#elif PAL3A
            if (SceneInfo.Is("m07", "3") && ObjectInfo.Id == 3 && !IsNearFirstWaypoint())
                return new(127, 127);
#endif
            return null;
        }

        internal bool CanBoard()
        {
#if PAL3
            // The bank reached by carrier 7 also leads to the back of carrier
            // 10. It must wait for switch 6 even when approached from that side.
            if (!SceneInfo.Is("m17", "6") || ObjectInfo.Id != 10)
                return true;
#elif PAL3A
            // M11/5 checks the carrier switch at touch time (0x425F65).
            if (HasPendingMotion)
                return false;
            if (!SceneInfo.Is("m11", "5"))
                return true;
#endif
            // Remake saves can record only the linked switch.
            if (ObjectInfo.SwitchState != 0)
                return true;
            var scene = Engine.Services.ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene();
            return scene?.GetSceneObject(ObjectInfo.DependentObjectId)?.ObjectInfo.SwitchState > 0;
        }

#if PAL3A
        private PendingMotion _emptyTrip;
        private int _nextWaypoint;
        private int _travelDirection;

        internal bool TryEnableLinkedCarrier(GameScene scene)
        {
            var path = ObjectInfo.Path;
            if (HasPendingMotion || _isInteractionInProgress || _platformController == null ||
                path.NumberOfWaypoints < 2 || path.GameBoxWaypoints == null || path.NumberOfWaypoints > path.GameBoxWaypoints.Length)
                return false;

            // M11/5 sends an empty carrier along the route (0x43741E).
            if (ObjectInfo.SwitchState == 0)
                FlipAndSaveSwitchState();
            StartEmptyTrip(scene);
            return true;
        }

        private void StartEmptyTrip(GameScene scene)
        {
            var path = ObjectInfo.Path;
            // M07/2 carriers 9 and 10 have very different route lengths. The
            // player can return on the short one while the other is still moving.
            if (_emptyTrip?.IsCurrent == true)
            {
                _nextWaypoint -= _travelDirection;
                _travelDirection = -_travelDirection;
                _emptyTrip.Commit();
            }
            else
            {
                bool forward = IsNearFirstWaypoint();
                _travelDirection = forward ? 1 : -1;
                _nextWaypoint = forward ? 1 : path.NumberOfWaypoints - 2;
            }

            // Reserve the destination even if the room is unloaded mid-trip.
            int stop = _travelDirection > 0 ? path.NumberOfWaypoints - 1 : 0;
            Vector3 destination = path.GameBoxWaypoints[stop].ToUnityPosition();
            NativeCarrierAtEnd = null;
            SavePosition(destination, updateAnchor: true);
            _emptyTrip = new PendingMotion(this, destination);
            _platformController.GetCollider().enabled = false;
            // Disabling a trigger does not guarantee OnTriggerExit. Drop existing
            // riders before the first empty step, even if the trip finishes this frame.
            foreach (var actor in scene.GetAllActorGameEntities().Values)
                actor.GetComponent<ActorMovementController>()?.LeaveStandingPlatform(_platformController);
        }

        internal void TickEmptyTrip(float deltaTime)
        {
            if (_emptyTrip?.IsCurrent != true)
                return;

            var deck = GetGameEntity().Transform;
            var path = ObjectInfo.Path;
            float remaining = MOVE_SPEED * deltaTime;
            while (remaining > 0f)
            {
                Vector3 target = path.GameBoxWaypoints[_nextWaypoint].ToUnityPosition();
                float distance = Vector3.Distance(deck.Position, target);
                deck.Position = Vector3.MoveTowards(deck.Position, target, remaining);
                if (distance > remaining)
                    return;
                remaining -= distance;
                _nextWaypoint += _travelDirection;
                if (_nextWaypoint < 0 || _nextWaypoint >= path.NumberOfWaypoints)
                {
                    _emptyTrip.Commit();
                    _emptyTrip = null;
                    _platformController.GetCollider().enabled = true;
                    return;
                }
            }
        }
#endif

        private void MoveToOppositeStop(bool nearFirst)
        {
            int stop = nearFirst ? ObjectInfo.Path.NumberOfWaypoints - 1 : 0;
            GetGameEntity().Transform.Position = ObjectInfo.Path.GameBoxWaypoints[stop].ToUnityPosition();
            SaveArrival();
        }

        private void OnPlayerActorEntered(object sender, IGameEntity playerActorGameEntity)
        {
            if (_isInteractionInProgress || !CanBoard())
                return;

            // Make sure player is at the same height as the platform
            if (MathF.Abs(playerActorGameEntity.Transform.Position.y -
                          _platformController.GetPlatformHeight()) <= 0.5f)
            {
                _isInteractionInProgress = true;
                RequestForInteraction();
            }
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            // A slot load or scene change can retire the carrier during boarding
            // or a nested move. Do not resume against a replacement entity or
            // publish a stale arrival into the newly restored scene.
            var entity = GetGameEntity();
            return GamePlay.PlayerGamePlayManager.RunInteractionAsync(TravelAsync(ctx),
                () => !ReferenceEquals(entity, GetGameEntity()) || entity.IsNullOrDisposed());
        }

        private IEnumerator TravelAsync(InteractionContext ctx)
        {
            if (HasPendingMotion)
                yield break;
#if PAL3
            if (SceneInfo.Is("m23", "5") &&
                ObjectInfo.Name.Equals("_d.pol", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    yield return MoveWithIntermediateStopsAsync(ctx);
                }
                finally
                {
                    _isInteractionInProgress = false;
                }
                yield break;
            }
#endif

            IGameEntity carrierEntity = GetGameEntity();
            bool isNearFirstWaypoint = IsNearFirstWaypoint();

            // Triggered by other objects
            if (ctx.InitObjectId != ObjectInfo.Id)
            {
                MoveToOppositeStop(isNearFirstWaypoint);
                yield break;
            }
#if PAL3A
            // 0x43205C starts same-group carriers without a passenger.
            if (SceneInfo.Is("m07", "2") && ObjectInfo.LinkedObjectGroupId != 0)
            {
                foreach (var obj in ctx.CurrentScene.GetAllSceneObjects().Values)
                {
                    if (obj is MovableCarrierObject other && other != this && other.IsActivated &&
                        other.ObjectInfo.LinkedObjectGroupId == ObjectInfo.LinkedObjectGroupId)
                        other.StartEmptyTrip(ctx.CurrentScene);
                }
            }
#endif

            ActorMovementController actorMovementController = ctx.PlayerActorGameEntity.GetComponent<ActorMovementController>();
            List<Vector3> waypoints = new();

            // Move player to center of the carrier
            {
                Vector3 platformPosition = _platformController.Transform.Position;
                Vector3 actorStandingPosition = new(
                    platformPosition.x,
                    _platformController.GetPlatformHeight(),
                    platformPosition.z);

                yield return actorMovementController.MoveDirectlyToAsync(actorStandingPosition, 0, true);
            }

            using var orbit = BeginRideCameraOrbit(ctx);
            using var motion = new PendingMotion(this);
            motion.TrackPassenger(ctx.PlayerActorGameEntity);
            // Move carrier to final waypoint
            {
                for (int i = 0; i < ObjectInfo.Path.NumberOfWaypoints; i++)
                {
                    Vector3 waypoint = ObjectInfo.Path.GameBoxWaypoints[i].ToUnityPosition();
                    if (isNearFirstWaypoint)
                    {
                        waypoints.Add(waypoint);
                    }
                    else
                    {
                        waypoints.Insert(0, waypoint);
                    }
                }

                ITransform carrierObjectTransform = carrierEntity.Transform;

                for (int i = 1; i < waypoints.Count; i++)
                {
                    float duration = Vector3.Distance(waypoints[i], carrierObjectTransform.Position) / MOVE_SPEED;
                    yield return carrierObjectTransform.MoveAsync(waypoints[i],
                        duration);
                }
            }

            Bounds bounds = _platformController.GetCollider().bounds;
            var deckSize = new Vector2(bounds.size.x, bounds.size.z);
#if PAL3
            deckSize -= Vector2.one * BoardingPadding;
#endif
            float deckRadius = deckSize.magnitude * .5f;
            Vector3 actorPositionOnCarrier = ctx.PlayerActorGameEntity.Transform.Position;

            // Move actor out of carrier to the final standing position
            {
                Vector3 lastSectionForwardVector = (waypoints[^1] - waypoints[^2]).normalized;
                lastSectionForwardVector.y = 0f;
#if PAL3A
                // The short final segment at the upper dock points across a blocked
                // corner. Leave along the deck so the same path works in reverse.
                if (SceneInfo.Is("m07", "3") && ObjectInfo.Id == 7 && !isNearFirstWaypoint)
                    lastSectionForwardVector = carrierEntity.Transform.Forward;
#endif

                Vector3 actorFinalPosition = actorPositionOnCarrier + lastSectionForwardVector * (deckRadius + 1.5f);

                // Do not ignore obstacles when moving out of the carrier in
                // PAL3 scene m17-7 and PAL3A scene m11-4 (锁妖塔4层)
                // since the final position might be blocked by a lifted platform
#if PAL3
                bool ignoreObstacle = !SceneInfo.Is("m17", "7");
#elif PAL3A
                bool ignoreObstacle = !SceneInfo.Is("m11", "4");
#else
                bool ignoreObstacle = true;
#endif

                // A rotated deck's world AABB can overshoot the bank. If
                // the usual dismount is off the road, measure the real edge
                // along the departure direction and keep the same clearance.
                int layer = actorMovementController.GetCurrentLayerIndex();
                var map = ctx.CurrentScene.GetTilemap();
                if (ignoreObstacle && (!map.TryGetTile(actorFinalPosition, layer, out var floor) || !floor.IsWalkable()))
                {
                    Vector3 direction = lastSectionForwardVector.normalized;
                    Vector3 origin = actorFinalPosition;
                    origin.y = bounds.center.y;
                    if (_platformController.GetCollider().Raycast(new UnityEngine.Ray(origin, -direction),
                        out var edge, bounds.size.magnitude))
                    {
                        Vector3 bank = edge.point + direction * 1.5f;
                        if (map.TryGetTile(bank, layer, out var tile) && tile.HasGround())
                        {
                            // A one-cell wall margin still belongs to this bank.
                            // Stay ahead of the deck, on the same height and side.
                            var center = map.GetTilePosition(bank, layer);
                            float best = float.PositiveInfinity;
                            for (int y = -1; y <= 1; y++)
                            {
                                for (int x = -1; x <= 1; x++)
                                {
                                    var cell = center + new UnityEngine.Vector2Int(x, y);
                                    if (!map.TryGetTile(cell, layer, out var candidate) || !candidate.IsWalkable())
                                        continue;
                                    var point = map.GetWorldPosition(cell, layer);
                                    float distance = (point - bank).sqrMagnitude;
                                    if (distance >= best || Vector3.Dot(point - edge.point, direction) < .6f ||
                                        MathF.Abs(point.y - actorPositionOnCarrier.y) > ctx.CurrentScene.MaxWalkingStep)
                                        continue;
                                    actorFinalPosition = point;
                                    best = distance;
                                }
                            }
                        }
                    }
                }

                yield return ignoreObstacle
                    ? actorMovementController.MoveDirectlyToAsync(actorFinalPosition, 0, true)
                    : actorMovementController.MoveOffCarrierAsync(actorFinalPosition);

                // Verify if actor is able to move to final position,
                // if so, end the interaction
                if (Vector2.Distance(
                        new Vector2(actorFinalPosition.x, actorFinalPosition.z),
                        new Vector2(ctx.PlayerActorGameEntity.Transform.Position.x,
                            ctx.PlayerActorGameEntity.Transform.Position.z)) < 0.1f)
                {
                    motion.Commit();
                    SaveArrival();
                    _isInteractionInProgress = false;
                    yield break;
                }
            }

            // Actor is not able to move to final position, meaning it is blocked by something.
            // Move the actor back to carrier. And move the carrier back to original position.
            {
                yield return actorMovementController.MoveDirectlyToAsync(actorPositionOnCarrier, 0, true);

                waypoints.Reverse(); // Reverse the waypoints
                ITransform carrierObjectTransform = carrierEntity.Transform;

                for (int i = 1; i < waypoints.Count; i++)
                {
                    float duration = Vector3.Distance(waypoints[i], carrierObjectTransform.Position) / MOVE_SPEED;
                    yield return carrierObjectTransform.MoveAsync(waypoints[i],
                        duration);
                }

                Vector3 lastSectionForwardVector = (waypoints[^1] - waypoints[^2]).normalized;
                lastSectionForwardVector.y = 0f;

                actorPositionOnCarrier = ctx.PlayerActorGameEntity.Transform.Position;
                Vector3 actorFinalPosition = actorPositionOnCarrier + lastSectionForwardVector * (deckRadius + 1.4f);

                yield return actorMovementController.MoveDirectlyToAsync(actorFinalPosition, 0, true);
            }

            motion.Commit();
            SaveArrival();
            _isInteractionInProgress = false;
        }

        private void SaveArrival()
        {
            // The new endpoint now determines direction, including a blocked
            // crossing that returned the player to the departure side.
            NativeCarrierAtEnd = null;
            SaveCurrentPosition();
        }

#if PAL3
        internal static int CarrierDirection(IReadOnlyList<Vector3> points, int index, Vector3 approach)
        {
            if (index == 0)
                return 1;
            if (index == points.Count - 1)
                return -1;
            Vector3 forward = points[index + 1] - points[index];
            Vector3 backward = points[index - 1] - points[index];
            forward.y = backward.y = approach.y = 0f;
            return Vector3.Dot(forward.normalized, approach) < Vector3.Dot(backward.normalized, approach) ? -1 : 1;
        }

        private IEnumerator MoveWithIntermediateStopsAsync(InteractionContext ctx)
        {
            var points = new List<Vector3>();
            for (int i = 0; i < ObjectInfo.Path.NumberOfWaypoints; i++)
                points.Add(ObjectInfo.Path.GameBoxWaypoints[i].ToUnityPosition());
            if (points.Count < 2 || ctx.InitObjectId != ObjectInfo.Id)
                yield break;
            ITransform carrier = GetGameEntity().Transform;
            ITransform actor = ctx.PlayerActorGameEntity.Transform;
            Vector3 approach = carrier.Position - actor.Position;
            int current = 0;
            for (int i = 1; i < points.Count; i++)
                if ((points[i] - carrier.Position).sqrMagnitude < (points[current] - carrier.Position).sqrMagnitude)
                    current = i;
            int direction = CarrierDirection(points, current, approach);
            var movement = ctx.PlayerActorGameEntity.GetComponent<ActorMovementController>();
            yield return movement.MoveDirectlyToAsync(new Vector3(carrier.Position.x,
                _platformController.GetPlatformHeight(), carrier.Position.z), 0, true);
            using var orbit = BeginRideCameraOrbit(ctx);
            // Reboarding at a middle dock selects the route by the player's approach.
            while (current + direction >= 0 && current + direction < points.Count)
            {
                int next = current + direction;
                Vector3 heading = points[next] - carrier.Position;
                using var leg = new PendingMotion(this);
                leg.TrackPassenger(ctx.PlayerActorGameEntity);
                yield return carrier.MoveAsync(points[next], heading.magnitude / 4.5f);
                leg.Commit();
                current = next;
                SaveCurrentPosition();
                heading.y = 0f;
                if (heading.sqrMagnitude < .0001f)
                    continue;
                Vector3 landing = carrier.Position + heading.normalized * 7.2f;
                if (ctx.CurrentScene.GetTilemap().TryGetTile(landing, ObjectInfo.LayerIndex, out var tile) && tile.IsWalkable())
                {
                    landing.y = tile.GameBoxYPosition.ToUnityYPosition();
                    yield return movement.MoveDirectlyToAsync(landing, 0, true);
                    yield break;
                }
            }
        }
#endif

        internal bool? RememberStopForScriptMovement()
        {
            if (ObjectInfo.GetParameterValue(0) == 1f || ObjectInfo.Path.NumberOfWaypoints <= 0 ||
                ObjectInfo.Path.GameBoxWaypoints == null || ObjectInfo.Path.NumberOfWaypoints > ObjectInfo.Path.GameBoxWaypoints.Length)
                return null;

            // Opcode 90 changes Info.pos without changing SubObj.state. Capture the
            // departure side before the first queued move can cross the midpoint.
            NativeCarrierAtEnd ??= !IsNearFirstWaypoint();
            return NativeCarrierAtEnd;
        }

        private bool IsNearFirstWaypoint()
        {
            if (NativeCarrierAtEnd is { } atEnd)
                return !atEnd;

            Vector3 position = ScriptMovementPosition;
            Vector3 firstWaypoint = ObjectInfo.Path.GameBoxWaypoints[0].ToUnityPosition();
            Vector3 lastWaypoint = ObjectInfo.Path.GameBoxWaypoints[ObjectInfo.Path.NumberOfWaypoints - 1].ToUnityPosition();
            return Vector3.Distance(position, firstWaypoint) < Vector3.Distance(position, lastWaypoint);
        }

        public override void Deactivate()
        {
            CancelPendingMotion();
            _isInteractionInProgress = false;
            if (_platformController != null)
            {
                _platformController.OnPlayerActorEntered -= OnPlayerActorEntered;
                _platformController.Destroy();
                _platformController = null;
            }

            base.Deactivate();
#if PAL3A
            _emptyTrip = null;
#endif
        }
    }
}
