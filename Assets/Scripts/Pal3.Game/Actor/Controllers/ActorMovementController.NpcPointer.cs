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
    using UnityEngine;

    public sealed partial class ActorMovementController
    {
        private object _npcPointerMovementOwner;

        internal void CancelNpcPointerMovement(object owner)
        {
            if (!ReferenceEquals(owner, _npcPointerMovementOwner))
                return;
            CancelMovement();
            if (_actor.IsActive)
                _actionController.PerformAction(_actor.GetIdleAction());
        }

        internal IEnumerator ApproachNpcFromPointerAsync(Vector3 target, int targetActorId, float maxDistance, object owner, Func<bool> isCurrent,
            Func<bool> canTalk, Action<bool> finished)
        {
            CancelMovement();
            _npcPointerMovementOwner = owner;
            var token = MovementToken;
            bool Current() => ReferenceEquals(owner, _npcPointerMovementOwner) &&
                !token.IsCancellationRequested && isCurrent();
            bool reached = false;
            try
            {
                _actionController.PerformAction(_actor.GetIdleAction());
                if (!Current())
                    yield break;
                // Candidate NAV positions are actor roots; compare their idle
                // centers with the captured target center on the worker.
                Vector3 idleCenterOffset = _actionController.GetRendererBounds().center - Transform.Position;
                Vector3 approachTarget = target - idleCenterOffset;
                int layer = _currentLayerIndex;
                Vector2Int from = _tilemap.GetTilePosition(Transform.Position, layer);
                var obstacles = _getAllActiveActorBlockingTilePositions(layer, new[] { _actor.Id, targetActorId });
                var search = NpcPointerApproachPath.FindPathAsync(_tilemap, layer, from, approachTarget, maxDistance, obstacles, token);
                while (!search.IsCompleted)
                {
                    if (!Current())
                        yield break;
                    yield return null;
                }
                if (search.IsFaulted)
                {
                    EngineLogger.LogError($"NPC pointer path search failed: {search.Exception}");
                    yield break;
                }
                if (!Current() || layer != _currentLayerIndex)
                    yield break;
                Vector2Int[] path = search.Result;
                if (path.Length == 0)
                    yield break;
                // Use the same centered, strict segments as party navigation.
                var waypoints = new Vector3[path.Length + 1];
                waypoints[0] = _tilemap.GetWorldPosition(from, layer);
                for (int index = 0; index < path.Length; index++)
                    waypoints[index + 1] = _tilemap.GetWorldPosition(path[index], layer);
                SetupPath(waypoints, MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: false);
                Vector3 lastProgress = Transform.Position;
                float withoutProgress = 0;
                while (Current())
                {
                    if (canTalk())
                    {
                        // Stopping changes the model bounds. Qualify the idle
                        // pose before retiring the path, or the talk handoff
                        // can reject a position that was close enough mid-stride.
                        _actionController.PerformAction(_actor.GetIdleAction());
                        if (!Current())
                            break;
                        if (canTalk())
                        {
                            reached = true;
                            break;
                        }
                        _actionController.PerformAction(_actor.GetMovementAction(MovementMode.Walk));
                    }
                    if (!IsMovementInProgress())
                        break;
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
                CancelNpcPointerMovement(owner);
                finished(reached);
            }
        }
    }
}
