// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor.Controllers
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Core.Contract.Enums;
    using Engine.Logging;
    using Engine.Services;
    using Engine.Navigation;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using UnityEngine;

    public sealed partial class ActorMovementController
    {
        private object _pointerMovementOwner;
        private Scene.Tilemap.SceneryExitPlan _pointerExit;
        private MovementMode? _doorMovementMode;
        private bool _waitingForPointerTalk;
        private Quaternion _patrolRotation;

        internal bool IsMovementOnHold => _isMovementOnHold || _waitingForPointerTalk;

        internal bool WaitForPointerTalk(Vector3 player)
        {
            // Only interrupt the NPC's own patrol, including the pause at a waypoint.
            // Scripted movement and the battle suspension have separate lifetimes.
            if (IsMovementOnHold || HasScriptedMovement || _actor.NoTurn != 0 ||
                GetComponent<ActorController>().GetCurrentBehaviour() != ActorBehaviourType.PathFollow ||
                (!_isWaitingToResumePath && _currentPath.EndOfPathAction != EndOfPathActionType.WaitAndReverse))
                return false;

            _waitingForPointerTalk = true;
            _patrolRotation = Transform.Rotation;
            _actionController.PerformAction(_actor.GetIdleAction());
            player.y = Transform.Position.y;
            if (_actor.TurnsForInteraction && player != Transform.Position)
                Transform.LookAt(player);
            return true;
        }

        internal void ResumeAfterPointerTalk()
        {
            if (!_waitingForPointerTalk)
                return;
            _waitingForPointerTalk = false;
            if (!_actor.IsActive)
                return;
            Transform.Rotation = _patrolRotation;
            if (!_isMovementOnHold && IsMovementInProgress())
                PerformMovementAction(_currentPath.MovementMode);
        }

        internal void RunToPointerDoor(object owner)
        {
            if (!ReferenceEquals(owner, _pointerMovementOwner) || _doorMovementMode != MovementMode.Walk)
                return;

            // MultiTap can finish either during the search or between waypoints.
            _doorMovementMode = MovementMode.Run;
            if (IsMovementInProgress())
                PerformMovementAction(MovementMode.Run);
        }

        internal void CancelPointerMovement(object owner)
        {
            if (!ReferenceEquals(owner, _pointerMovementOwner))
                return;
            CancelMovement();
            if (_actor.IsActive)
                _actionController.PerformAction(_actor.GetIdleAction());
        }

        private StandingPlatformController FindCarryingPlatform(Scene.GameScene scene, int objectId)
        {
            foreach (var obj in scene.GetAllSceneObjects().Values)
            {
                if (obj is LiftingPlatformObject { IsActivated: true } && obj.ObjectInfo.LayerIndex == _currentLayerIndex &&
                    obj.ObjectInfo.Parameters[2] == objectId)
                    return obj.GetGameEntity().GetComponent<StandingPlatformController>();
            }
            return null;
        }

        internal IEnumerator ApproachFromPointerAsync(Vector3 target, int? targetActorId, float maxDistance, object owner, Func<bool> isCurrent,
            Func<bool> canInteract, Action<bool> finished, int? targetObjectId = null,
            List<Vector2Int> doorTiles = null, bool groundTarget = false)
        {
            bool running = _currentPath.MovementMode == MovementMode.Run;
            CancelMovement();
            _pointerMovementOwner = owner;
            if (doorTiles != null)
                _doorMovementMode = running ? MovementMode.Run : MovementMode.Walk;
            var token = MovementToken;
            bool Current() => ReferenceEquals(owner, _pointerMovementOwner) &&
                !token.IsCancellationRequested && isCurrent();
            bool reached = false;
            try
            {
                _actionController.PerformAction(_actor.GetIdleAction());
                if (!Current())
                    yield break;
                if (doorTiles is { Count: > 0 } && GetTilePosition() == doorTiles[0])
                {
                    reached = true;
                    yield break;
                }
                // Keep the original interaction owner and cancellation token
                // across a detour. Do not restart a stalled or cancelled order.
#if PAL3A
                int retries = MaxSurfaceReplans;
#endif
                bool retry;
                do
                {
                    retry = false;
                    _pointerExit = null;
#if PAL3A
                    long? surfaceVersion = null;
#endif
                    Vector2Int? doorTile = null;
                    Vector3[] waypoints;
                    // A lift carries its switch across a shaft with no static NAV. Walk on
                    // the actual deck, retaining normal collision and interaction checks.
                    if (targetObjectId is > 0 && TryGetLastEnteredStandingPlatform(out var standing) &&
                        standing.Platform.CarriedObjectId == targetObjectId && standing.Platform.LayerIndex == _currentLayerIndex &&
                        standing.Platform.IsPlayerOnDeck(_actor.Id, Transform.Position))
                    {
                        target.y = standing.Platform.GetPlatformHeight();
                        waypoints = new[] { standing.Platform.GetCollider().ClosestPoint(target) };
                    }
                    else
                    {
                        // Candidate NAV positions are actor roots; compare their idle
                        // centers with the captured target center on the worker.
                        Vector3 idleCenterOffset = _actionController.GetRendererBounds().center - Transform.Position;
                        Vector3 approachTarget = groundTarget ? target : target - idleCenterOffset;
                        int layer = _currentLayerIndex;
                        Vector2Int from = _tilemap.GetTilePosition(Transform.Position, layer);
                        var scene = ServiceLocator.Instance.Get<Scene.SceneManager>().GetCurrentScene();
                        var obstacles = scene.GetAllActiveActorBlockingTilePositions(layer,
                            targetActorId is { } id ? new[] { _actor.Id, id } : new[] { _actor.Id }, _actionController.GetCollider());
                        // From a corridor, first reach a static tile overlapping the
                        // deck. Only the final segment can use the moving surface.
                        var carrier = targetObjectId is > 0 ? FindCarryingPlatform(scene, targetObjectId.Value) : null;
                        Bounds? landing = null;
                        if (carrier != null)
                        {
                            var bounds = carrier.GetCollider().bounds;
                            target.y = carrier.GetPlatformHeight();
                            target = carrier.GetCollider().ClosestPoint(target);
                            landing = new Bounds(new Vector3(bounds.center.x, target.y, bounds.center.z),
                                new Vector3(bounds.size.x, 2f * _movementMaxYDifferentialCrossPlatform, bounds.size.z));
                        }
#if PAL3A
                        if (!landing.HasValue)
                            surfaceVersion = CurrentSurfaceVersion;
#endif
                        bool occupiedStart = obstacles.Contains(from);
                        var snapshot = _tilemap.CapturePointerMap(layer, obstacles, from);
                        var search = NpcPointerApproachPath.FindPathAsync(snapshot, layer, from, approachTarget, maxDistance,
                            obstacles, token, doorTiles, landing);
                        while (!search.IsCompleted)
                        {
                            if (!Current())
                                yield break;
                            yield return null;
                        }
                        if (search.IsFaulted)
                        {
                            EngineLogger.LogError($"Pointer path search failed: {search.Exception}");
                            yield break;
                        }
                        if (!Current() || layer != _currentLayerIndex)
                            yield break;
                        Vector2Int[] path = search.Result;
                        if (path.Length == 0)
                        {
#if PAL3A
                            if (surfaceVersion.HasValue && surfaceVersion != CurrentSurfaceVersion && retries-- > 0)
                            {
                                retry = true;
                                continue;
                            }
#endif
                            yield break;
                        }

                        if (doorTiles != null)
                            doorTile = path[^1];
                        // Use the same centered, strict segments as party navigation.
                        waypoints = new Vector3[path.Length + (landing.HasValue ? 2 : 1)];
                        if (landing.HasValue)
                            waypoints[^1] = target;
                        // An actor may overlap the cell center while the player is
                        // clear at the edge. Leave along the same row or column
                        // without stepping back into them. Keep diagonal entries centered.
                        bool straightExit = path[0].x == from.x || path[0].y == from.y;
                        waypoints[0] = occupiedStart && straightExit && GetTilePosition() == from
                            ? Transform.Position : snapshot.RoutePosition(from, layer);
                        for (int index = 0; index < path.Length; index++)
                            waypoints[index + 1] = snapshot.RoutePosition(path[index], layer);
                        _pointerExit = snapshot.PointerExit;
                    }
#if PAL3A
                    _pointerStepBlocked = false;
#endif
                    SetupPath(waypoints, _doorMovementMode ?? MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: false);
                    Vector3 waypoint = default;
                    float bestDistance = float.PositiveInfinity;
                    float withoutProgress = 0;
                    while (Current())
                    {
                        if (canInteract?.Invoke() == true)
                        {
                            // Stopping changes the model bounds. Qualify the idle
                            // pose before retiring the path, or the interaction handoff
                            // can reject a position that was close enough mid-stride.
                            _actionController.PerformAction(_actor.GetIdleAction());
                            if (!Current())
                                break;
                            if (canInteract())
                            {
                                reached = true;
                                break;
                            }
                            _actionController.PerformAction(_actor.GetMovementAction(MovementMode.Walk));
                        }
                        if (!IsMovementInProgress())
                        {
                            reached = doorTile is { } tile && GetTilePosition() == tile;
#if PAL3A
                            if (!reached && _pointerStepBlocked && surfaceVersion.HasValue && surfaceVersion != CurrentSurfaceVersion && retries-- > 0)
                                retry = true;
#endif
                            break;
                        }
                        // Collision resolution can push the player back every physics tick.
                        // Only closing in on a waypoint counts as forward progress.
                        Vector3 next = _currentPath.GetCurrentWayPoint();
                        Vector3 offset = next - Transform.Position;
                        offset.y = 0;
                        float distance = offset.magnitude;
                        if (next != waypoint || distance < bestDistance - .01f)
                        {
                            waypoint = next;
                            bestDistance = distance;
                            withoutProgress = 0;
                        }
                        else if (!_isMovementOnHold)
                        {
                            withoutProgress += GameTimeProvider.Instance.DeltaTime;
                            if (withoutProgress >= 1f)
                                break;
                        }
                        yield return null;
                    }
                }
                while (retry && Current());
            }
            finally
            {
                CancelPointerMovement(owner);
                finished?.Invoke(reached);
            }
        }
    }
}
