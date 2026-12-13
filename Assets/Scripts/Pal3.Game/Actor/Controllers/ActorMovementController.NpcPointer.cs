// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor.Controllers
{
    using System;
    using System.Collections;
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
        private MovementMode? _doorMovementMode;
        private bool _waitingForPointerTalk;
        private Quaternion _patrolRotation;

        private bool IsMovementOnHold => _isMovementOnHold || _waitingForPointerTalk;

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

        private StandingPlatformController FindCarryingPlatform(int objectId)
        {
            var scene = ServiceLocator.Instance.Get<Scene.SceneManager>().GetCurrentScene();
            foreach (var obj in scene.GetAllSceneObjects().Values)
            {
                if (obj is LiftingPlatformObject { IsActivated: true } && obj.ObjectInfo.LayerIndex == _currentLayerIndex &&
                    obj.ObjectInfo.Parameters[2] == objectId)
                    return obj.GetGameEntity().GetComponent<StandingPlatformController>();
            }
            return null;
        }

        internal IEnumerator ApproachFromPointerAsync(Vector3 target, int? targetActorId, float maxDistance, object owner, Func<bool> isCurrent,
            Func<bool> canInteract, Action<bool> finished, int? targetObjectId = null, Vector2Int? doorTile = null)
        {
            bool running = _currentPath.MovementMode == MovementMode.Run;
            CancelMovement();
            _pointerMovementOwner = owner;
            if (doorTile.HasValue)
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
                if (doorTile is { } destination && GetTilePosition() == destination)
                {
                    reached = true;
                    yield break;
                }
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
                    Vector3 approachTarget = target - idleCenterOffset;
                    int layer = _currentLayerIndex;
                    Vector2Int from = _tilemap.GetTilePosition(Transform.Position, layer);
                    var obstacles = _getAllActiveActorBlockingTilePositions(layer, targetActorId is { } id ? new[] { _actor.Id, id } : new[] { _actor.Id });
#if PAL3
                    from = _tilemap.PreparePointerApproach(layer, from, obstacles);
#endif
                    // From a corridor, first reach a static tile overlapping the
                    // deck. Only the final segment can use the moving surface.
                    var carrier = targetObjectId is > 0 ? FindCarryingPlatform(targetObjectId.Value) : null;
                    Bounds? landing = null;
                    if (carrier != null)
                    {
                        var bounds = carrier.GetCollider().bounds;
                        target.y = carrier.GetPlatformHeight();
                        target = carrier.GetCollider().ClosestPoint(target);
                        landing = new Bounds(new Vector3(bounds.center.x, target.y, bounds.center.z),
                            new Vector3(bounds.size.x, 2f * _movementMaxYDifferentialCrossPlatform, bounds.size.z));
                    }
                    var search = NpcPointerApproachPath.FindPathAsync(_tilemap, layer, from, approachTarget, maxDistance,
                        obstacles, token, doorTile, landing);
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
                        yield break;
                    // Use the same centered, strict segments as party navigation.
                    waypoints = new Vector3[path.Length + (landing.HasValue ? 2 : 1)];
                    if (landing.HasValue)
                        waypoints[^1] = target;
                    waypoints[0] = _tilemap.GetWorldPosition(from, layer);
                    for (int index = 0; index < path.Length; index++)
                        waypoints[index + 1] = _tilemap.GetWorldPosition(path[index], layer);
                }
                SetupPath(waypoints, _doorMovementMode ?? MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: false);
                Vector3 lastProgress = Transform.Position;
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
                        break;
                    }
                    Vector3 progress = Transform.Position - lastProgress;
                    progress.y = 0;
                    if (progress.sqrMagnitude > .0001f)
                    {
                        lastProgress = Transform.Position;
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
            finally
            {
                CancelPointerMovement(owner);
                finished?.Invoke(reached);
            }
        }
    }
}
