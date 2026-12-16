// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor.Controllers
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.Primitives;
    using Core.Utilities;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Navigation;
    using Engine.Services;
    using Engine.Utilities;
    using Scene;
    using Scene.SceneObjects.Common;
    using Script.Waiter;
    using UnityEngine;

    public enum MovementResult
    {
        InProgress,
        Blocked,
        Completed,
    }

    internal sealed class ActiveColliderInfo
    {
        public IGameEntity ColliderGameEntity;
        public Vector3 ActorPositionWhenCollisionEnter;
    }

    internal sealed class ActiveStandingPlatformInfo
    {
        public StandingPlatformController Platform;
        public Vector3 PlatformLastKnownPosition;
        public double TimeWhenEntered;
    }

    public sealed partial class ActorMovementController : TickableGameEntityScript,
        ICommandExecutor<ActorSetTilePositionCommand>,
        ICommandExecutor<ActorSetWorldPositionCommand>,
        ICommandExecutor<ActorPathToCommand>,
#if PAL3A
        ICommandExecutor<ActorWalkToUsingActionCommand>,
#endif
        ICommandExecutor<ActorMoveBackwardsCommand>,
        ICommandExecutor<ActorMoveToCommand>,
        ICommandExecutor<ActorWalkInSpaceCommand>,
        ICommandExecutor<ActorStopActionAndStandCommand>,
        ICommandExecutor<ActorMoveOutOfScreenCommand>,
        ICommandExecutor<ActorActivateCommand>,
        ICommandExecutor<ActorEnablePlayerControlCommand>,
        ICommandExecutor<ActorSetNavLayerCommand>
    {
        internal const float WaypointArrivalTolerance = 0.05f;

        private GameActor _actor;
        private Tilemap _tilemap;
#if PAL3
        private Func<Vector3, bool> _hasIntermediateGround;
#endif
        private ActorActionController _actionController;
        private int _currentLayerIndex = 0;

        private readonly Path _currentPath = new();
        private bool _isMovementOnHold;
        private bool _isMovingBackwards;
        private bool _isWaitingToResumePath;
        private WaitUntilCanceled _movementWaiter;
        private CancellationTokenSource _movementCts;

        private CancellationToken MovementToken => (_movementCts ??= new CancellationTokenSource()).Token;

        private bool _teamMovement;
        private ActorActionController _teamLeader;
        private bool _ownsTeamCollisionIgnore;

        private readonly HashSet<ActiveColliderInfo> _activeColliders = new();
        private readonly HashSet<ActiveStandingPlatformInfo> _activeStandingPlatforms = new();

        private Vector3? _positionBeforePhysics;

        private float _movementMaxYDifferential;
        private float _movementMaxYDifferentialCrossLayer;
        private float _movementMaxYDifferentialCrossPlatform;

        private Func<int, int[], HashSet<Vector2Int>> _getAllActiveActorBlockingTilePositions;

        protected override void OnEnableGameEntity()
        {
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        protected override void OnDisableGameEntity()
        {
            CancelMovement();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Init(GameActor actor,
            Tilemap tilemap,
            ActorActionController actionController,
            float movementMaxYDifferential,
            float movementMaxYDifferentialCrossLayer,
            float movementMaxYDifferentialCrossPlatform,
            Func<int, int[], HashSet<Vector2Int>> getAllActiveActorBlockingTilePositions)
        {
            _actor = actor;
            _tilemap = tilemap;
            _actionController = actionController;
            SetNavLayer(actor.Info.LayerIndex);
            _movementMaxYDifferential = movementMaxYDifferential;
            _movementMaxYDifferentialCrossLayer = movementMaxYDifferentialCrossLayer;
            _movementMaxYDifferentialCrossPlatform = movementMaxYDifferentialCrossPlatform;
            _getAllActiveActorBlockingTilePositions = getAllActiveActorBlockingTilePositions;

            Vector3 initPosition = new GameBoxVector3(
                actor.Info.GameBoxXPosition,
                actor.Info.GameBoxYPosition,
                actor.Info.GameBoxZPosition).ToUnityPosition();

            // Setup actor's initial position
            if (actor.Info.InitBehaviour != ActorBehaviourType.Hold &&
                _tilemap.TryGetTile(initPosition, _currentLayerIndex, out NavTile tile))
            {
                // If the actor is initially placed on a walkable tile, snap to the tile
                // Same for the case when actor is configured to not facing the player actor during dialogue
                if (tile.IsWalkable() || actor.NoTurn != 0)
                {
                    Transform.Position = new Vector3(initPosition.x,
                        tile.GameBoxYPosition.ToUnityYPosition(),
                        initPosition.z);
                }
                else // This is to handle the case where the actor is initially placed on a non-walkable tile
                {
                    Vector2Int tilePosition = _tilemap.GetTilePosition(initPosition, _currentLayerIndex);
                    // Snap to the nearest adjacent tile if exists
                    bool hasAdjacentWalkableTile = _tilemap.TryGetAdjacentWalkableTile(tilePosition,
                        _currentLayerIndex, out Vector2Int nearestTile);
                    Transform.Position = hasAdjacentWalkableTile ?
                        _tilemap.GetWorldPosition(nearestTile, _currentLayerIndex) :
                        initPosition;
                }
            }
            else
            {
                Transform.Position = initPosition;
            }
        }

        // A flying pet can carry layer 1 into a single-layer scene. Keep it out of tile lookups.
        internal int? ArchivedPetLayer
        {
            get; private set;
        }

        internal void RestorePetLayer(int layerIndex)
        {
            if (layerIndex == 1 && _tilemap.GetLayerCount() == 1)
            {
                _currentLayerIndex = 0;
                ArchivedPetLayer = layerIndex;
                return;
            }

            SetNavLayer(layerIndex);
        }

        public void SetNavLayer(int layerIndex)
        {
            ArchivedPetLayer = null;
            _currentLayerIndex = layerIndex;
        }

        public bool IsDuringCollision()
        {
            return _activeColliders.Count > 0;
        }

        private bool IsNearOrOnTopOfPlatform()
        {
            foreach (ActiveStandingPlatformInfo info in _activeStandingPlatforms)
                if (info.Platform != null && info.Platform.AllowsStandingAt(Transform.Position, _currentLayerIndex))
                    return true;
            return false;
        }

#if PAL3A
        internal bool IsRidingPlatform(StandingPlatformController platform) =>
            platform != null && platform.LayerIndex == _currentLayerIndex &&
            TryGetLastEnteredStandingPlatform(out var standing) && standing.Platform == platform &&
            platform.IsPlayerOnDeck(_actor.Id, Transform.Position);
#endif

        private bool TryGetLastEnteredStandingPlatform(out ActiveStandingPlatformInfo platformInfo)
        {
            platformInfo = null;
            double latestTime = double.MinValue;

            foreach (ActiveStandingPlatformInfo info in _activeStandingPlatforms)
            {
                if (info.Platform == null || !info.Platform.AllowsStandingAt(Transform.Position, _currentLayerIndex))
                {
                    continue; // In case the platform is destroyed
                }

                if (info.TimeWhenEntered > latestTime)
                {
                    latestTime = info.TimeWhenEntered;
                    platformInfo = info;
                }
            }

            return platformInfo != null;
        }

        private Vector3 GetNearestLastKnownPositionWhenCollisionEnter()
        {
            Vector3 nearestPosition = Transform.Position;
            float distance = float.MaxValue;

            foreach (ActiveColliderInfo colliderInfo in _activeColliders)
            {
                float distanceToLastKnownPosition = Vector3.Distance(
                    colliderInfo.ActorPositionWhenCollisionEnter, Transform.Position);
                if (distanceToLastKnownPosition < distance)
                {
                    distance = distanceToLastKnownPosition;
                    nearestPosition = colliderInfo.ActorPositionWhenCollisionEnter;
                }
            }

            return nearestPosition;
        }

        internal bool HasScriptedMovement => _movementWaiter?.ShouldWait() == true;

        internal bool IsWaitingToResumePath => _isWaitingToResumePath;

        public bool IsMovementInProgress()
        {
            return !_currentPath.IsEndOfPath();
        }

        public void CancelMovement()
        {
            _pointerMovementOwner = null;
            _doorMovementMode = null;
            _waitingForPointerTalk = false;
            _savingPointMovementOwner = null;
            _movementGeneration++;
            _isWaitingToResumePath = false;
            _movementWaiter?.CancelWait();
            _movementWaiter = null;
            _movementCts?.Cancel();
            _movementCts?.Dispose();
            _movementCts = null;
            FinishTeamMovement();
            _spaceMovement = false;
            _isMovingBackwards = false;
            _currentPath.Clear();
        }

        internal void CancelTeamMovement()
        {
            if (!_teamMovement)
                return;

            CancelMovement();
            if (_actor.IsActive)
                _actionController.PerformAction(_actor.GetIdleAction());
        }

        public void PauseMovement()
        {
            _isMovementOnHold = true;

            if (IsMovementInProgress() && !_isMovingBackwards)
            {
                _actionController.PerformAction(_actor.GetIdleAction());
            }
        }

        public void ResumeMovement()
        {
            if (_isMovementOnHold)
            {
                _isMovementOnHold = false;
                if (!_waitingForPointerTalk && IsMovementInProgress() && !_isMovingBackwards)
                {
                    PerformMovementAction(_currentPath.MovementMode);
                }
            }
        }

        private bool _spaceMovement;
        private int _movementGeneration;
        private Vector3 _spaceStart;
        private float _spaceElapsed, _spaceDuration;

        protected override void OnUpdateGameEntity(float deltaTime)
        {
            if (IsMovementOnHold || _currentPath.IsEndOfPath())
                return;

            if (_spaceMovement)
            {
#if PAL3A
                GamePlay.NativeMainActorPoseState.Process.NativeSpaceStep(_actor.Id);
#endif
                Vector3 target = _currentPath.GetCurrentWayPoint();
                _spaceElapsed += deltaTime;
                float t = _spaceDuration > 0 ? Mathf.Clamp01(_spaceElapsed / _spaceDuration) : 1;
                Vector3 position = Vector3.LerpUnclamped(_spaceStart, target, t);
                if (t < 1 && _actor.Id != 5 && !string.Equals(_actor.Name, "DXA", StringComparison.OrdinalIgnoreCase))
                    position = ProjectSpaceMovementToGround(_tilemap, _currentLayerIndex, position);
                Transform.Position = position;
                if (t >= 1)
                {
                    _spaceMovement = false;
                    _actionController.PerformAction(_actor.GetIdleAction());
                    ReachingToEndOfPath();
                }
                return;
            }

            MovementMode mode = _doorMovementMode ?? _currentPath.MovementMode;
#if PAL3A
            MovementResult result = MoveTowardsInternalCore(_currentPath.GetCurrentWayPoint(),
                mode,
                _currentPath.IgnoreObstacle,
                _actor.GetMovementSpeed(mode) * deltaTime,
                _actor.GetRotationSpeed() * deltaTime,
                allowLayerChange: true,
                nativeQueuedPathPositionWrite: true,
                preserveFacing: _isMovingBackwards);
#elif PAL3
            MovementResult result = MoveTowardsInternal(_currentPath.GetCurrentWayPoint(),
                mode,
                _currentPath.IgnoreObstacle,
                _actor.GetMovementSpeed(mode) * deltaTime,
                _actor.GetRotationSpeed() * deltaTime,
                allowLayerChange: true,
                preserveFacing: _isMovingBackwards);
#endif

            switch (result)
            {
                case MovementResult.Blocked:
                    ReachingToEndOfPath(reachedDestination: false);
                    break;
                case MovementResult.Completed:
                {
                    if (!_currentPath.MoveToNextWayPoint())
                    {
                        ReachingToEndOfPath();
                    }
                    break;
                }
            }
        }

        protected override void OnLateUpdateGameEntity(float deltaTime)
        {
            if (_savingPointMovementOwner != null)
            {
                // Native ground sampling already includes platform height.
                // Keep the delta baseline current without applying it twice.
                foreach (ActiveStandingPlatformInfo platform in _activeStandingPlatforms)
                    if (platform.Platform != null)
                        platform.PlatformLastKnownPosition = platform.Platform.Transform.Position;
                return;
            }
            if (_spaceMovement)
                return;
#if PAL3A
            if (TryGetNativeRoadDestination(Transform.Position, _currentLayerIndex, out _, out float nativeRoadY))
            {
                Vector3 position = Transform.Position;
                position.y = nativeRoadY;
                Transform.Position = position;
                foreach (ActiveStandingPlatformInfo platform in _activeStandingPlatforms)
                    if (platform.Platform != null)
                        platform.PlatformLastKnownPosition = platform.Platform.Transform.Position;
                return;
            }
#endif
            // To sync with the platform movement
            if (IsNearOrOnTopOfPlatform() && TryGetLastEnteredStandingPlatform(
                    out ActiveStandingPlatformInfo platformInfo))
            {
                Vector3 currentPlatformPosition = platformInfo.Platform.Transform.Position;
#if PAL3A
                if (platformInfo.Platform.HasGroundHeightOverride)
                {
                    var ground = platformInfo.Platform.QueryNativeGround(Transform.Position);
                    if (platformInfo.Platform.LayerIndex == _currentLayerIndex && ground.Owned && ground.Passable)
                    {
                        Vector3 position = Transform.Position;
                        position.y = platformInfo.Platform.GetPlatformHeight(Transform.Position);
                        Transform.Position = position;
                    }
                    // Native ground sampling already uses this frame's InfoY.
                    // Do not add a second carry delta, or carry across an owner
                    // overwritten by another real scene object.
                    platformInfo.PlatformLastKnownPosition = currentPlatformPosition;
                    return;
                }
#endif
                if (currentPlatformPosition != platformInfo.PlatformLastKnownPosition)
                {
                    Transform.Position += currentPlatformPosition - platformInfo.PlatformLastKnownPosition;
                    platformInfo.PlatformLastKnownPosition = currentPlatformPosition;
                }
#if PAL3
                // A carried switch can own the tile under the rider. Follow the
                // same platform as the physical movement, also on old saves
                // that restored the deck height but not the player's layer.
                if (platformInfo.Platform.LayerIndex != _currentLayerIndex &&
                    platformInfo.Platform.ShouldTransferRiderLayer(_actor.Id, Transform.Position))
                    SetNavLayer(platformInfo.Platform.LayerIndex);
#endif
            }
        }

        protected override void OnFixedUpdateGameEntity(float fixedDeltaTime)
        {
            _positionBeforePhysics = null;

            // Sanity cleanup
            if (_activeColliders.Count > 0)
            {
                _activeColliders.RemoveWhere(_ => _.ColliderGameEntity.IsNullOrDisposed() ||
                                                  // Just in case the collider is destroyed during the collision
                                                  !IsBlockingCollider(_.ColliderGameEntity.GetComponent<Collider>()));
            }

            // Sanity cleanup
            if (_activeStandingPlatforms.Count > 0)
            {
                _activeStandingPlatforms.RemoveWhere(_ => _.Platform == null);
            }

            if (_savingPointMovementOwner != null)
                return;
#if PAL3A
            if (!_spaceMovement && TryGetNativeRoadDestination(Transform.Position, _currentLayerIndex,
                    out _, out float nativeRoadY))
            {
                // Ground sampling is independent of whether a new step is
                // allowed. In particular, endpoint cango0 returns ground0;
                // the generic collision correction must not restore NAVY.
                Vector3 position = Transform.Position;
                position.y = nativeRoadY;
                Transform.Position = position;
                return;
            }
#endif
            // To prevent actor from bouncing into un-walkable tile position,
            // we need to reset its position during the collision.
            // Also we need to adjust Y position based on tile information
            // during the collision since we are locking Y movement for the
            // player actor's rigidbody.
            if (IsDuringCollision() && _actionController.GetRigidBody() is { isKinematic: false } _)
            {
                ITransform actorTransform = Transform;
                Vector3 currentPosition = actorTransform.Position;

                if (IsNearOrOnTopOfPlatform())
                {
                    // Do nothing.
                }
                else if (!_tilemap.TryGetTile(currentPosition, _currentLayerIndex, out NavTile tile))
                {
                    actorTransform.Position = GetNearestLastKnownPositionWhenCollisionEnter();
                }
                else
                {
                    if (!tile.IsWalkable())
                    {
                        actorTransform.Position = GetNearestLastKnownPositionWhenCollisionEnter();
                    }
                    else
                    {
                        Vector3 adjustedPosition = new(currentPosition.x,
                            tile.GameBoxYPosition.ToUnityYPosition(),
                            currentPosition.z);
                        actorTransform.Position = adjustedPosition;
                    }
                }
            }

            if (_actor?.Info.Type == ActorType.MainActor && !_spaceMovement &&
                _actionController.GetRigidBody() is { isKinematic: false })
                _positionBeforePhysics = Transform.Position;
        }

        protected override void OnCollisionEnterGameEntity(IGameEntity otherGameEntity)
        {
            Vector3 currentActorPosition = Transform.Position;

            Vector3 actorPosition;
            if (IsNearOrOnTopOfPlatform() ||
                (_tilemap.TryGetTile(currentActorPosition, _currentLayerIndex, out NavTile tile) && tile.IsWalkable()))
            {
                actorPosition = currentActorPosition;
            }
            else if (_positionBeforePhysics is { } before &&
                _tilemap.TryGetTile(before, _currentLayerIndex, out var previous) && previous.IsWalkable())
            {
                // A contact battle can make the body kinematic and remove the enemy
                // before the next fixed update. Undo the solver's displacement now.
                actorPosition = before;
                Transform.Position = before;
            }
            else
            {
                Vector2Int currentTilePosition = _tilemap.GetTilePosition(currentActorPosition, _currentLayerIndex);
                actorPosition =
                    _tilemap.TryGetAdjacentWalkableTile(currentTilePosition,
                        _currentLayerIndex,
                        out Vector2Int nearestWalkableTilePosition)
                        ? _tilemap.GetWorldPosition(nearestWalkableTilePosition, _currentLayerIndex)
                        : currentActorPosition; // Highly unlikely to happen, but this is the best effort
            }

            _activeColliders.Add(new ActiveColliderInfo()
            {
                ColliderGameEntity = otherGameEntity,
                ActorPositionWhenCollisionEnter = actorPosition
            });
        }

        protected override void OnCollisionExitGameEntity(IGameEntity otherGameEntity)
        {
            _activeColliders.RemoveWhere(_ => _.ColliderGameEntity.Equals(otherGameEntity));

            if (_actionController.GetRigidBody() is { isKinematic: false } actorRigidbody)
            {
                actorRigidbody.linearVelocity = Vector3.zero;
            }
        }

        protected override void OnTriggerEnterGameEntity(IGameEntity otherGameEntity)
        {
            if (otherGameEntity.GetComponent<StandingPlatformController>() is { } standingPlatformController)
            {
#if PAL3A
                if (standingPlatformController.HasGroundHeightOverride)
                {
                    var ground = standingPlatformController.QueryNativeGround(Transform.Position);
                    if (standingPlatformController.LayerIndex != _currentLayerIndex || !ground.Owned || !ground.Passable)
                        return;
                }
#endif
                _activeStandingPlatforms.Add(new ActiveStandingPlatformInfo()
                {
                    Platform = standingPlatformController,
                    PlatformLastKnownPosition = otherGameEntity.Transform.Position,
                    TimeWhenEntered = GameTimeProvider.Instance.RealTimeSinceStartup,
                });

                // Move actor on to the platform if platform is higher than current position
                Vector3 currentPosition = Transform.Position;
                if (!standingPlatformController.AllowsStandingAt(currentPosition, _currentLayerIndex))
                    return;
                float targetYPosition = standingPlatformController.GetPlatformHeight(Transform.Position);
                if (_savingPointMovementOwner == null &&
                    MathF.Abs(currentPosition.y - targetYPosition) <= _movementMaxYDifferentialCrossPlatform &&
                    currentPosition.y < targetYPosition) // Don't move the actor if platform is lower
                {
                    Transform.Position = new Vector3(currentPosition.x, targetYPosition, currentPosition.z);
                }
            }
        }

        protected override void OnTriggerExitGameEntity(IGameEntity otherGameEntity)
        {
            if (otherGameEntity.GetComponent<StandingPlatformController>() is { } standingPlatformController)
            {
                _activeStandingPlatforms.RemoveWhere(_ => _.Platform == standingPlatformController);
            }
        }

        public int GetCurrentLayerIndex()
        {
            return _currentLayerIndex;
        }

        public Vector3 GetWorldPosition()
        {
            return Transform.Position;
        }

        public Vector2Int GetTilePosition()
        {
            return _tilemap.GetTilePosition(Transform.Position, _currentLayerIndex);
        }

        public bool PortalToPosition(Vector3 position, int layerIndex, bool isPositionOnStandingPlatform)
        {
            if (isPositionOnStandingPlatform)
            {
                _isMovingBackwards = false;
                _currentPath?.Clear();
                _actionController.PerformAction(_actor.GetIdleAction());
                SetNavLayer(layerIndex);
                Transform.Position = position;

                EngineLogger.LogWarning($"Portal to standing platform: {position}, " +
                                 $"layer: {layerIndex}");
            }
            else if (_tilemap.TryGetTile(position, layerIndex, out NavTile tile) && tile.IsWalkable())
            {
                _isMovingBackwards = false;
                _currentPath?.Clear();
                _actionController.PerformAction(_actor.GetIdleAction());
                SetNavLayer(layerIndex);
                Transform.Position = new Vector3(
                    position.x,
                    tile.GameBoxYPosition.ToUnityYPosition(),
                    position.z);

                Vector2Int tilePosition = _tilemap.GetTilePosition(position, layerIndex);
                EngineLogger.LogWarning($"Portal to: {position}, " +
                                 $"layer: {layerIndex}, " +
                                 $"tile: {tilePosition}, " +
                                 $"DistanceToNearestObstacle: {tile.DistanceToNearestObstacle}, " +
                                 $"FloorKind: {tile.FloorType}");
            }
            else
                return false;

            return true;
        }

        // Older checkpoints may already be on the wrong side of the NAV boundary.
        // Only correct a small displacement when the player actually requests movement.
        internal void RecoverPlayerAtNavEdge()
        {
            Vector3 position = Transform.Position;
            int layer = _currentLayerIndex;
            if (!_tilemap.TryGetTile(position, layer, out var tile) || tile.DistanceToNearestObstacle != 0 ||
                tile.IsObstacle || tile.FloorType == FloorType.Jumpable || IsDuringCollision() ||
                IsNearOrOnTopOfPlatform() || _tilemap.IsPositionInsidePortalArea(position, layer) ||
                (_tilemap.GetLayerCount() > 1 && _tilemap.IsPositionInsidePortalArea(position, (layer + 1) % 2)))
                return;

#if PAL3A
            // Old saves after leaving Shushan carrier 19 can be slightly
            // farther than half a cell into the cliff. Only exit to its
            // adjacent bank, never across the switch or onto the lower road.
            if (layer == 0 && _tilemap.GetTilePosition(position, layer) == new Vector2Int(139, 62) &&
                ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene() is { } scene &&
                ReferenceEquals(scene.GetTilemap(), _tilemap) && scene.GetSceneInfo().Is("m10", "2"))
            {
                Vector3 bank = _tilemap.GetWorldPosition(new Vector2Int(138, 62), layer);
                if (MathF.Abs(position.y - bank.y) <= .2f)
                    Transform.Position = bank;
                return;
            }
#endif
            if (!_tilemap.TryGetWalkableEdge(position, layer, out Vector3 recovered))
                return;
#if PAL3A
            if (TryGetNativeRoadDestination(position, layer, out _, out _) ||
                TryGetNativeRoadDestination(recovered, layer, out _, out _))
                return;
#endif
            Transform.Position = recovered;
        }

        public void MoveToTapPoint(Dictionary<int, (Vector3 point, bool isPlatform)> tapPoints, bool isDoubleTap)
        {
            Vector3 targetPosition = Vector3.zero;
            bool targetPositionFound = false;
            if (tapPoints.ContainsKey(_currentLayerIndex))
            {
                if (tapPoints[_currentLayerIndex].isPlatform ||
                    (_tilemap.TryGetTile(tapPoints[_currentLayerIndex].point, _currentLayerIndex, out NavTile tile) &&
                    tile.IsWalkable()))
                {
                    targetPosition = tapPoints[_currentLayerIndex].point;
                    targetPositionFound = true;
                }
            }

            int nextLayer = (_currentLayerIndex + 1) % 2;
            if (!targetPositionFound &&
                nextLayer < _tilemap.GetLayerCount() &&
                tapPoints.TryGetValue(nextLayer, out (Vector3 point, bool isPlatform) tapPoint))
            {
                targetPosition = tapPoint.point;
                targetPositionFound = true;
            }

            if (!targetPositionFound)
            {
                targetPosition = tapPoints.First().Value.point;
            }

            MovementMode movementMode = isDoubleTap ? MovementMode.Run : MovementMode.Walk;

            // Keep running when actor is already in running mode regardless of the tap behavior
            if (_currentPath?.MovementMode == MovementMode.Run)
                movementMode = MovementMode.Run;

            RecoverPlayerAtNavEdge();
            SetupPath(new[] { targetPosition }, movementMode, EndOfPathActionType.Idle, ignoreObstacle: false);
        }

        public MovementResult MoveTowards(Vector3 targetPosition,
            MovementMode movementMode,
            bool ignoreObstacle,
            float maxDistanceDelta,
            float maxRadiansDelta)
        {
            return MoveTowardsInternal(targetPosition, movementMode, ignoreObstacle, maxDistanceDelta,
                maxRadiansDelta, allowLayerChange: true);
        }

        internal MovementResult MoveTowardsOnCurrentLayer(Vector3 targetPosition,
            MovementMode movementMode,
            float maxDistanceDelta,
            float maxRadiansDelta)
        {
            return MoveTowardsInternal(targetPosition, movementMode, ignoreObstacle: false, maxDistanceDelta,
                maxRadiansDelta, allowLayerChange: false);
        }

        private MovementResult MoveTowardsInternal(Vector3 targetPosition,
            MovementMode movementMode,
            bool ignoreObstacle,
            float maxDistanceDelta,
            float maxRadiansDelta,
            bool allowLayerChange,
            Func<Vector3, bool> navigationCheck = null,
            Func<Vector3, float> navigationHeight = null,
            bool preserveFacing = false)
        {
#if PAL3A
            return MoveTowardsInternalCore(targetPosition, movementMode, ignoreObstacle, maxDistanceDelta,
                maxRadiansDelta, allowLayerChange, navigationCheck, navigationHeight,
                nativeQueuedPathPositionWrite: false, preserveFacing: preserveFacing);
#elif PAL3
            Vector3 currentPosition = Transform.Position;

            Vector2 currentXZPosition = new(currentPosition.x, currentPosition.z);
            Vector2 targetXZPosition = new(targetPosition.x, targetPosition.z);

            Vector2 goalXZPosition = Vector2.MoveTowards(currentXZPosition, targetXZPosition, maxDistanceDelta);

            float remainingDistance = Vector2.Distance(targetXZPosition, currentXZPosition);
            if (remainingDistance == 0f && ignoreObstacle && targetPosition.y != currentPosition.y && !_teamMovement)
            {
                float y = Mathf.MoveTowards(currentPosition.y, targetPosition.y, maxDistanceDelta);
                Transform.Position = new Vector3(currentPosition.x, y, currentPosition.z);
                return y == targetPosition.y ? MovementResult.Completed : MovementResult.InProgress;
            }

            float goalYPosition = targetPosition.y;
            if (MathF.Abs(targetPosition.y - currentPosition.y) >= 0.01f)
            {
                float fraction = remainingDistance > 0f
                    ? Vector2.Distance(goalXZPosition, currentXZPosition) / remainingDistance
                    : 0f;
                goalYPosition = Mathf.Lerp(currentPosition.y, targetPosition.y, fraction);
            }

            Vector3 newPosition = new(goalXZPosition.x, goalYPosition, goalXZPosition.y);

            if (!ignoreObstacle && _actor.Info.Type == ActorType.MainActor)
            {
                if (!_tilemap.TryResolvePlayerStep(_currentLayerIndex, currentPosition, newPosition, out var destination,
                        _hasIntermediateGround ??= HasIntermediateGround,
                        playerControlled: !_teamMovement && !HasScriptedMovement && navigationCheck == null))
                    return MovementResult.Blocked;
                newPosition = destination;
                goalXZPosition = new Vector2(newPosition.x, newPosition.z);
            }

            // Authored patrols ignore static NAV, but like pursuit and
            // return routes must respect active mechanisms, even on long frames.
            if (_actor.Info.Type == ActorType.CombatNpc &&
                (!allowLayerChange || _currentPath.EndOfPathAction == EndOfPathActionType.WaitAndReverse && !HasScriptedMovement) &&
                _tilemap.GetMonsterObstacles(_currentLayerIndex).Count > 0 &&
                !_tilemap.HasDirectMonsterRoute(_currentLayerIndex, currentPosition, newPosition, barriersOnly: true))
                return MovementResult.Blocked;

            if (_teamMovement && (!_tilemap.TryGetTile(newPosition, _currentLayerIndex, out NavTile teamTile) ||
                !teamTile.IsWalkable()))
                return MovementResult.Blocked;

            // If actor is moving towards a collider, check if the new position is still inside the collider.
            // If yes, don't move the actor. This is to prevent the actor from moving through the collider
            // since we are not moving the rigidbody directly but instead moving the transform.
            if (navigationCheck == null && IsDuringCollision() && _actionController.GetRigidBody() is { isKinematic: false } &&
                FindBlockingEntity(currentPosition, newPosition) is { } blocker)
            {
                if (!preserveFacing)
                    RotateTowards(currentPosition, newPosition, movementMode, maxRadiansDelta);
                // A legal push takes control on contact. End a blocked tap even
                // when the player clicked the ground or another box behind this one.
                if (IsPlayerTapPath && blocker.GetComponent<BoundsTriggerController>() is { StopsTapMovement: true })
                    return MovementResult.Blocked;
                return MovementResult.InProgress;
            }

            float newYPosition;
            bool canGotoPosition;
            if (navigationCheck != null)
            {
                canGotoPosition = navigationCheck(newPosition) &&
                    _tilemap.TryGetTile(newPosition, _currentLayerIndex, out _);
                newYPosition = currentPosition.y;
                if (canGotoPosition && _tilemap.TryGetTile(newPosition, _currentLayerIndex, out NavTile navigationTile))
                    newYPosition = navigationHeight != null ? navigationHeight(newPosition) :
                        navigationTile.GameBoxYPosition.ToUnityYPosition();
            }
            else
                canGotoPosition = CanGotoPosition(currentPosition, newPosition, allowLayerChange, out newYPosition);

            if (!float.IsFinite(newYPosition))
                return MovementResult.Blocked;

            if (!canGotoPosition && !ignoreObstacle)
            {
                return MovementResult.Blocked;
            }

            switch (ignoreObstacle)
            {
                case false when navigationCheck == null && MathF.Abs(newYPosition - newPosition.y) > _movementMaxYDifferential:
                    return MovementResult.Blocked;
                case true when MathF.Abs(newYPosition - newPosition.y) > _movementMaxYDifferential:
                    newYPosition = currentPosition.y;
                    break;
            }

            bool alreadyAtWaypoint = !_teamMovement && allowLayerChange &&
                IsWithinWaypointArrivalTolerance(currentPosition, targetPosition);
            if (!preserveFacing && !alreadyAtWaypoint)
            {
                RotateTowards(currentPosition, newPosition, movementMode, maxRadiansDelta);
            }

            ITransform actorTransform = Transform;
            actorTransform.Position = new Vector3(
                newPosition.x,
                newYPosition,
                newPosition.z);

            if (_teamMovement || !allowLayerChange ? goalXZPosition.Equals(targetXZPosition) :
                IsWithinWaypointArrivalTolerance(actorTransform.Position, targetPosition))
            {
                return MovementResult.Completed;
            }

            return MovementResult.InProgress;
#endif
        }

#if PAL3A
        private MovementResult MoveTowardsInternalCore(Vector3 targetPosition,
            MovementMode movementMode,
            bool ignoreObstacle,
            float maxDistanceDelta,
            float maxRadiansDelta,
            bool allowLayerChange,
            Func<Vector3, bool> navigationCheck = null,
            Func<Vector3, float> navigationHeight = null,
            bool nativeQueuedPathPositionWrite = false,
            bool preserveFacing = false)
        {
            return MoveTowardsPositionWriteCore(targetPosition, movementMode, ignoreObstacle, maxDistanceDelta,
                maxRadiansDelta, allowLayerChange, navigationCheck, navigationHeight,
                nativeQueuedPathPositionWrite, onAcceptedPositionWrite: null, preserveFacing: preserveFacing);
        }

        private MovementResult MoveTowardsPositionWriteCore(Vector3 targetPosition,
            MovementMode movementMode,
            bool ignoreObstacle,
            float maxDistanceDelta,
            float maxRadiansDelta,
            bool allowLayerChange,
            Func<Vector3, bool> navigationCheck,
            Func<Vector3, float> navigationHeight,
            bool nativeQueuedPathPositionWrite,
            Action onAcceptedPositionWrite,
            bool preserveFacing = false)
        {
            Vector3 currentPosition = Transform.Position;
            int layerBeforePositionStep = _currentLayerIndex;

            Vector2 currentXZPosition = new(currentPosition.x, currentPosition.z);
            Vector2 targetXZPosition = new(targetPosition.x, targetPosition.z);

            Vector2 goalXZPosition = Vector2.MoveTowards(currentXZPosition, targetXZPosition, maxDistanceDelta);

            float remainingDistance = Vector2.Distance(targetXZPosition, currentXZPosition);
            if (remainingDistance == 0f && ignoreObstacle && targetPosition.y != currentPosition.y && !_teamMovement)
            {
                float y = Mathf.MoveTowards(currentPosition.y, targetPosition.y, maxDistanceDelta);
                Transform.Position = new Vector3(currentPosition.x, y, currentPosition.z);
                onAcceptedPositionWrite?.Invoke();
                if (nativeQueuedPathPositionWrite)
                    GamePlay.NativeMainActorPoseState.Process.AcceptedAutoPositionStep(_actor.Id);
                return y == targetPosition.y ? MovementResult.Completed : MovementResult.InProgress;
            }

            float goalYPosition = targetPosition.y;
            if (MathF.Abs(targetPosition.y - currentPosition.y) >= 0.01f)
            {
                float fraction = remainingDistance > 0f
                    ? Vector2.Distance(goalXZPosition, currentXZPosition) / remainingDistance
                    : 0f;
                goalYPosition = Mathf.Lerp(currentPosition.y, targetPosition.y, fraction);
            }

            Vector3 newPosition = new(goalXZPosition.x, goalYPosition, goalXZPosition.y);

            if (_teamMovement && (!_tilemap.TryGetTile(newPosition, _currentLayerIndex, out NavTile teamTile) ||
                !teamTile.IsWalkable()))
                return MovementResult.Blocked;

            // If actor is moving towards a collider, check if the new position is still inside the collider.
            // If yes, don't move the actor. This is to prevent the actor from moving through the collider
            // since we are not moving the rigidbody directly but instead moving the transform.
            if (navigationCheck == null && IsDuringCollision() && _actionController.GetRigidBody() is { isKinematic: false } &&
                FindBlockingEntity(currentPosition, newPosition) != null)
            {
                if (!preserveFacing)
                    RotateTowards(currentPosition, newPosition, movementMode, maxRadiansDelta);
                return MovementResult.InProgress;
            }

            float newYPosition;
            bool canGotoPosition;
            if (navigationCheck != null)
            {
                canGotoPosition = navigationCheck(newPosition) &&
                    _tilemap.TryGetTile(newPosition, _currentLayerIndex, out _);
                newYPosition = currentPosition.y;
                if (canGotoPosition && _tilemap.TryGetTile(newPosition, _currentLayerIndex, out NavTile navigationTile))
                    newYPosition = navigationHeight != null ? navigationHeight(newPosition) :
                        navigationTile.GameBoxYPosition.ToUnityYPosition();
            }
            else
                canGotoPosition = CanGotoPosition(currentPosition, newPosition, allowLayerChange, out newYPosition);

            if (!float.IsFinite(newYPosition))
                return MovementResult.Blocked;

            if (!canGotoPosition && !ignoreObstacle)
            {
                return MovementResult.Blocked;
            }

            switch (ignoreObstacle)
            {
                case false when navigationCheck == null && MathF.Abs(newYPosition - newPosition.y) > _movementMaxYDifferential:
                    return MovementResult.Blocked;
                case true when MathF.Abs(newYPosition - newPosition.y) > _movementMaxYDifferential:
                    newYPosition = currentPosition.y;
                    break;
            }

            bool alreadyAtWaypoint = !_teamMovement && allowLayerChange &&
                IsWithinWaypointArrivalTolerance(currentPosition, targetPosition);
            if (!preserveFacing && !alreadyAtWaypoint)
            {
                RotateTowards(currentPosition, newPosition, movementMode, maxRadiansDelta);
            }

            ITransform actorTransform = Transform;
            actorTransform.Position = new Vector3(
                newPosition.x,
                newYPosition,
                newPosition.z);

            // Logical-Y writes cannot be inferred from displayed displacement.
            // A queued endpoint may accept Y0 even at the same XZ or delta0.
            if (nativeQueuedPathPositionWrite)
                GamePlay.NativeMainActorPoseState.Process.AcceptedAutoPositionStep(_actor.Id);
            // Only automatic cross-layer position commits lose this separate
            // qualification. Explicit navigation/tile setters preserve raw Y.
            if (_currentLayerIndex != layerBeforePositionStep)
                GamePlay.NativeMainActorPoseState.Process.InvalidateLogicalY(_actor.Id);
            // A proven special-owner write can restore an exact qualification
            // after the general automatic-layer transition policy.
            onAcceptedPositionWrite?.Invoke();

            if (_teamMovement || !allowLayerChange ? goalXZPosition.Equals(targetXZPosition) :
                IsWithinWaypointArrivalTolerance(actorTransform.Position, targetPosition))
            {
                return MovementResult.Completed;
            }

            return MovementResult.InProgress;
        }
#endif

        private void RotateTowards(Vector3 currentPosition,
            Vector3 targetPosition,
            MovementMode movementMode,
            float maxRadiansDelta)
        {
            Vector3 moveDirection = new Vector3(
                targetPosition.x - currentPosition.x,
                0f,
                targetPosition.z - currentPosition.z).normalized;

            if (moveDirection == Vector3.zero)
                return;

            // Special handling for stepping backwards
            if (movementMode == MovementMode.StepBack)
            {
                Transform.Forward = moveDirection;
            }
#if PAL3
            else if (_actor.Info.Type == ActorType.Soldier)
            {
                Transform.Forward = moveDirection;
            }
#endif
            else
            {
                Transform.Forward = Vector3.RotateTowards(Transform.Forward,
                    moveDirection, maxRadiansDelta, 0.0f);
            }
#if PAL3A
            // Current movement is already a managed compatibility backend;
            // preserve its actual heading, never call it original atan2 ULP.
            GamePlay.NativeMainActorPoseState.Process.SetNativeYaw(_actor.Id,
                -Transform.EulerAngles.y, compatible: true);
#endif
        }

        private static bool IsBlockingCollider(Collider collider) =>
            collider != null && collider.enabled && collider.gameObject.activeInHierarchy;

#if PAL3
        private bool IsPlayerTapPath => _actor.Info.Type == ActorType.MainActor && !_teamMovement && !HasScriptedMovement &&
            IsMovementInProgress() && _currentPath.EndOfPathAction == EndOfPathActionType.Idle;

        private static bool IsMovingIntoBox(CapsuleCollider capsule, Collider box, Vector3 step)
        {
            // During a walk cycle the capsule can extend beyond the origin-based
            // probe. Short steps can then keep pressing into a box indefinitely.
            Vector3 center = capsule.transform.TransformPoint(capsule.center);

            // Check the closest height on the upright capsule axis so a box
            // beneath a standing platform does not block movement across it.
            float halfSegment = Mathf.Max(0f, capsule.height * .5f - capsule.radius);
            center.y = Mathf.Clamp(box.bounds.center.y, center.y - halfSegment, center.y + halfSegment);

            // Let physics slide the player when most of the step runs along
            // the face. Even a nearly parallel tap may point slightly inward.
            Vector3 normal = (box.ClosestPoint(center) - center).normalized;
            float inward = Vector3.Dot(step, normal);
            if (inward <= 0f || inward * inward <= (step - inward * normal).sqrMagnitude)
                return false;

            Vector3 next = center + step;
            return (box.ClosestPoint(next) - next).sqrMagnitude < capsule.radius * capsule.radius;
        }
#endif

        private IGameEntity FindBlockingEntity(Vector3 currentPosition, Vector3 newPosition)
        {
            if (_actionController.GetCollider() is not { } capsuleCollider)
                return null;

            float centerY = _actionController.GetRendererBounds().center.y;
            Vector3 from = new(currentPosition.x, centerY, currentPosition.z);
            Vector3 to = new(newPosition.x, centerY, newPosition.z);
            Vector3 probe = to + (to - from).normalized * capsuleCollider.radius;
            IGameEntity blocker = null;
            foreach (ActiveColliderInfo colliderInfo in _activeColliders)
            {
                var entity = colliderInfo.ColliderGameEntity;
                if (entity.IsNullOrDisposed())
                    continue;

                Collider otherCollider = entity.GetComponent<Collider>();
#if PAL3A
                if (otherCollider != null && otherCollider.isTrigger &&
                    entity.GetComponent<StandingPlatformController>() is { HasGroundHeightOverride: true })
                    continue; // A removed legacy Road box is now only a native floor trigger.
#endif
                if (!IsBlockingCollider(otherCollider))
                    continue;

                bool blocked = UnityEngineUtility.IsPointInsideCollider(otherCollider, probe);
#if PAL3
                // A wall and a box can block the same step in either contact order.
                if (IsPlayerTapPath)
                {
                    if (entity.GetComponent<BoundsTriggerController>() is { StopsTapMovement: true })
                    {
                        if (blocked || IsMovingIntoBox(capsuleCollider, otherCollider, to - from))
                            return entity;
                    }
                    else if (blocked)
                        blocker ??= entity;
                    continue;
                }
#endif
                if (blocked)
                    return entity;
            }

            return blocker;
        }

#if PAL3A
        private static bool IsNativeGroundObject(Scene.SceneObjects.SceneObject sceneObject) =>
            sceneObject is Scene.SceneObjects.RoadElevatorOrBlockerObject { HasNativeRoadState: true } or
                Scene.SceneObjects.NativeThreePhaseObject { IsNativeThreePhase: true };

        private bool TryGetNativeRoadDestination(Vector3 position, int layer, out bool passable, out float groundY)
        {
            passable = false;
            groundY = float.MinValue;
            var sceneManager = ServiceLocator.GetExisting<SceneManager>();
            GameScene scene = sceneManager?.GetCurrentScene();
            if (scene == null || !ReferenceEquals(scene.GetTilemap(), _tilemap) ||
                !_tilemap.TryGetTile(position, layer, out NavTile tile))
                return false;
            var minimap = ServiceLocator.GetExisting<GameSystems.Minimap.MinimapManager>();
            var map = minimap?.GetNativeObjectOwnershipMap(scene);
            Vector2Int target = _tilemap.GetTilePosition(position, layer);
            if (map == null || !map.TryGetObjectOwnerId(layer, target.x, target.y, out int ownerId) ||
                !IsNativeGroundObject(scene.GetSceneObject(ownerId)))
                return false;
            passable = map.CanGoMovementTile(layer, target.x, target.y, tile.DistanceToNearestObstacle);
            groundY = map.GetGroundHeight(layer, position) + 2f / 20f;
            return true;
        }
#endif

#if PAL3
        private bool HasIntermediateGround(Vector3 point) =>
            CanGotoPosition(Transform.Position, point, allowLayerChange: false, out _);
#endif

        private bool CanGotoPosition(Vector3 currentPosition, Vector3 newPosition, bool allowLayerChange,
            out float newYPosition)
        {
            newYPosition = float.MinValue;
            bool isNewPositionValid = false;
            bool nativeRoadCell = false;
#if PAL3A
            nativeRoadCell = TryGetNativeRoadDestination(newPosition, _currentLayerIndex,
                out bool roadPassable, out float roadGroundY);
            if (nativeRoadCell && roadPassable)
            {
                newYPosition = roadGroundY;
                return true;
            }
#endif
            // A native Road owner gates the whole cell, including non-standing
            // count0/even and cango0 states. A mesh hit is not that native gate.
            // Trigger membership is only broad-phase: an adjacent NAV cell
            // must still be allowed to enter a platform's actual footprint.
            if (!nativeRoadCell && _activeStandingPlatforms.Count > 0)
            {
                // Check if the new position is still on top of the nearest platform(s)
                foreach (ActiveStandingPlatformInfo platformInfo in _activeStandingPlatforms)
                {
                    if (platformInfo.Platform == null)
                        continue;
#if PAL3A
                    if (platformInfo.Platform.HasGroundHeightOverride)
                        continue; // The actual native owner was resolved above.
#endif
                    if (!platformInfo.Platform.AllowsStandingAt(newPosition, _currentLayerIndex))
                        continue;
                    float targetYPosition = platformInfo.Platform.GetPlatformHeight(Transform.Position);

                    if ((platformInfo.Platform.StandablePositionPredicate != null ||
                         platformInfo.Platform.ContainsStandingPoint(new Vector3(newPosition.x, targetYPosition, newPosition.z))) &&
                        MathF.Abs(currentPosition.y - targetYPosition) <= _movementMaxYDifferentialCrossPlatform)
                    {
                        newYPosition = targetYPosition;
                        isNewPositionValid = true;
                        break;
                    }
                }
            }

            // New position is not blocked at current layer
            if (!nativeRoadCell && _tilemap.TryGetTile(newPosition, _currentLayerIndex, out NavTile tileAtCurrentLayer) &&
                tileAtCurrentLayer.IsWalkable())
            {
                float tileYPosition = tileAtCurrentLayer.GameBoxYPosition.ToUnityYPosition();

                // Choose a higher position if possible
                if (tileYPosition > newYPosition)
                {
                    newYPosition = tileYPosition;
                }

                isNewPositionValid = true;
            }

            if (isNewPositionValid)
                return true;

            if (!allowLayerChange || _tilemap.GetLayerCount() <= 1)
                return false;

            int nextLayer = (_currentLayerIndex + 1) % 2;
            bool nextNativeRoadCell = false;
#if PAL3A
            nextNativeRoadCell = TryGetNativeRoadDestination(newPosition, nextLayer,
                out bool nextRoadPassable, out float nextRoadGroundY);
            if (nextNativeRoadCell && nextRoadPassable)
            {
                if (MathF.Abs(currentPosition.y - nextRoadGroundY) > _movementMaxYDifferentialCrossLayer)
                    return false;
                SetNavLayer(nextLayer);
                newYPosition = nextRoadGroundY;
                return true;
            }
#endif
            // New position is not blocked at next layer and y offset is within range
            if (!nextNativeRoadCell && _tilemap.TryGetTile(newPosition, nextLayer, out NavTile tileAtNextLayer) &&
                tileAtNextLayer.IsWalkable())
            {
                float yPositionAtNextLayer = tileAtNextLayer.GameBoxYPosition.ToUnityYPosition();

                if (MathF.Abs(currentPosition.y - yPositionAtNextLayer) > _movementMaxYDifferentialCrossLayer)
                {
                    return false;
                }

                // Switching layer
                SetNavLayer(nextLayer);
                newYPosition = yPositionAtNextLayer;
                return true;
            }

            // Special handling for moving between layers (Across portal area)
            if ((!nativeRoadCell || !nextNativeRoadCell) &&
                (_tilemap.IsPositionInsidePortalArea(newPosition, _currentLayerIndex) ||
                 _tilemap.IsPositionInsidePortalArea(newPosition, nextLayer) ||
                 _tilemap.CanLeaveLegacyPortal(currentPosition, newPosition, _currentLayerIndex, nextLayer)))
            {
                newYPosition = currentPosition.y;
                return true;
            }

            return false;
        }

        private void PerformMovementAction(MovementMode movementMode, string specialAction = null)
        {
            string actionName = specialAction ?? _actor.GetMovementAction(movementMode);
            float timeScale = specialAction == null
                ? _actor.GetMovementAnimationTimeScale(movementMode)
                : 1f;
            _actionController.PerformActionWithTimeScale(actionName, timeScale);
        }

        internal static bool IsWithinWaypointArrivalTolerance(Vector3 currentPosition, Vector3 targetPosition)
        {
            return MathF.Abs(currentPosition.x - targetPosition.x) < WaypointArrivalTolerance &&
                   MathF.Abs(currentPosition.z - targetPosition.z) < WaypointArrivalTolerance;
        }

        internal static bool ShouldSkipLeadingWayPoint(Vector3 currentPosition, Vector3 targetPosition)
        {
            if (!IsWithinWaypointArrivalTolerance(currentPosition, targetPosition))
            {
                return false;
            }

            // Preserve intentional pure-vertical waypoint steps at the exact same XZ.
            return currentPosition.x != targetPosition.x ||
                   currentPosition.z != targetPosition.z ||
                   MathF.Abs(currentPosition.y - targetPosition.y) < 0.01f;
        }

#if PAL3
        internal Vector3 RestoreMonsterPosition(Vector3 position, bool checkGate)
        {
            var info = _actor.Info;
            if (info.Type != ActorType.CombatNpc || _currentLayerIndex != info.LayerIndex)
                return position;

            // A monster saved inside a newly solid panel cannot start any
            // route. Only use its spawn if that is clear on the same floor.
            if (checkGate && _tilemap.IsMonsterBarrier(_tilemap.GetTilePosition(position, _currentLayerIndex), _currentLayerIndex))
            {
                var spawn = new GameBoxVector3(info.GameBoxXPosition, info.GameBoxYPosition, info.GameBoxZPosition).ToUnityPosition();
                if (_tilemap.IsMonsterTileWalkable(_tilemap.GetTilePosition(spawn, _currentLayerIndex), _currentLayerIndex))
                    return GroundPatrolPoint(spawn);
            }

            if (info.InitBehaviour != ActorBehaviourType.PathFollow)
                return position;

            // M17/5 could keep the walkway height while entering the wall.
            // A horizontal correction still applies at that same height.
            var ground = GroundPatrolPoint(position);
            if (ground.x != position.x || ground.z != position.z)
                return ground;

            // Only correct height on routes with a waypoint more than a step off the floor.
            if (MathF.Abs(position.y - ground.y) > _movementMaxYDifferential)
            {
                for (int i = 0; i < info.Path.NumberOfWaypoints; i++)
                {
                    var point = info.Path.GameBoxWaypoints[i].ToUnityPosition();
                    if (MathF.Abs(point.y - GroundPatrolPoint(point).y) > _movementMaxYDifferential)
                        return ground;
                }
            }
            return position;
        }

        // Monster patrols follow the ground, including after reversing.
        // M11/2 stores summit heights on the lower track. At an exact XZ
        // match those would otherwise become vertical scripted moves.
        internal Vector3 GroundPatrolPoint(Vector3 point)
        {
            if (_actor.Info.Type != ActorType.CombatNpc ||
                !_tilemap.TryGetTile(point, _currentLayerIndex, out var floor))
                return point;

            if (floor.IsWalkable())
                point.y = floor.GameBoxYPosition.ToUnityYPosition();
            else if (_actor.Id == 11 && _currentLayerIndex == 0 &&
                ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene() is { } scene &&
                ReferenceEquals(scene.GetTilemap(), _tilemap) && scene.GetSceneInfo().Is("m17", "5"))
            {
                // The end of this route and old saves on the return leg can be
                // one row inside the wall, below the walkway.
                var tile = _tilemap.GetTilePosition(point, 0);
                var bank = tile + Vector2Int.up;
                if (tile.y == 9 && _tilemap.TryGetTile(bank, 0, out var road) && road.IsWalkable())
                    return _tilemap.GetWorldPosition(bank, 0);
            }
            return point;
        }
#endif

        public void SetupPath(Vector3[] wayPoints,
            MovementMode movementMode,
            EndOfPathActionType endOfPathAction,
            bool ignoreObstacle,
            string specialAction = null)
        {
            _isMovingBackwards = false;
            _currentPath.SetPath(wayPoints, movementMode, endOfPathAction, ignoreObstacle);
            SkipReachedLeadingWayPoints();
            PerformMovementAction(movementMode, specialAction);
        }

        private void SkipReachedLeadingWayPoints()
        {
            if (_teamMovement)
                return;
            Vector3 currentPosition = Transform.Position;
            while (_currentPath.HasNextWayPoint() &&
                   ShouldSkipLeadingWayPoint(currentPosition, _currentPath.GetCurrentWayPoint()))
            {
                _currentPath.MoveToNextWayPoint();
            }
        }

        private void ReachingToEndOfPath(bool reachedDestination = true)
        {
            bool preservePoseAndFacing = _isMovingBackwards;
            _isMovingBackwards = false;

            EndOfPathActionType endOfPathAction = _currentPath.EndOfPathAction;
            if (_teamMovement && !reachedDestination)
                _currentPath.Clear();

            if (reachedDestination)
                TurnAfterTeamSpread(endOfPathAction);

            _movementWaiter?.CancelWait();
            FinishTeamMovement();

            if (!preservePoseAndFacing)
            {
                switch (endOfPathAction)
                {
                    case EndOfPathActionType.DisposeSelf:
                        Pal3.Instance.Execute(new ActorActivateCommand(_actor.Id, 0));
                        break;
                    case EndOfPathActionType.Idle:
                        _actionController.PerformAction(_actor.GetIdleAction());
                        break;
                    case EndOfPathActionType.WaitAndReverse:
                    {
                        _actionController.PerformAction(_actor.GetIdleAction());
                        Vector3[] waypoints = _currentPath.GetAllWayPoints();
                        Array.Reverse(waypoints);
                        _isWaitingToResumePath = true;
                        StartCoroutine(WaitForSomeTimeAndFollowPathAsync(waypoints,
                            _currentPath.MovementMode,
                            MovementToken));
                        break;
                    }
                }

                // Special handling for final rotation after stepping backwards
                if (_currentPath.MovementMode == MovementMode.StepBack)
                {
                    Transform.Forward = -Transform.Forward;
                }
            }

            _currentPath.Clear();
        }

        private IEnumerator WaitForSomeTimeAndFollowPathAsync(Vector3[] waypoints,
            MovementMode movementMode,
            CancellationToken cancellationToken)
        {
            yield return CoroutineYieldInstruction.WaitForGameSeconds(RandomGenerator.Range(3f, 8f));
            yield return CoroutineYieldInstruction.WaitUntil(() => !IsMovementOnHold);
            if (!cancellationToken.IsCancellationRequested)
            {
                _isWaitingToResumePath = false;
                SetupPath(waypoints, movementMode, EndOfPathActionType.WaitAndReverse, ignoreObstacle: true);
            }
        }

        public IEnumerator MoveDirectlyToAsync(Vector3 position, MovementMode movementMode, bool ignoreObstacle)
        {
#if PAL3A
            return MoveDirectlyWithPositionWriteAsync(position, movementMode, ignoreObstacle,
                onAcceptedPositionWrite: null, onUnqualifiedCompletion: null, isCurrent: null);
#elif PAL3
            CancelMovement();
            CancellationToken cancellationToken = MovementToken;
            PerformMovementAction(movementMode);
            while (!cancellationToken.IsCancellationRequested)
            {
                float deltaTime = GameTimeProvider.Instance.DeltaTime;
                if (deltaTime <= 0f)
                {
                    yield return null;
                    continue;
                }

                Vector3 currentPosition = Transform.Position;
                MovementResult result = MoveTowards(position,
                    movementMode,
                    ignoreObstacle,
                    _actor.GetMovementSpeed(movementMode) * deltaTime,
                    _actor.GetRotationSpeed() * deltaTime);
                bool advanced = Transform.Position != currentPosition;

                yield return null;

                if (result != MovementResult.InProgress || !advanced)
                    break;
            }

            if (!cancellationToken.IsCancellationRequested)
                _actionController.PerformAction(_actor.GetIdleAction());
#endif
        }

#if PAL3A
        // Only the two native climbing approaches own this raw-Y write policy.
        // Ordinary public movement keeps its existing binding and behavior.
        internal IEnumerator MoveDirectlyToForNativeClimbAsync(Vector3 position,
            MovementMode movementMode, bool ignoreObstacle, Func<bool> isCurrent = null)
        {
            int actorId = _actor.Id;
            return MoveDirectlyWithPositionWriteAsync(position, movementMode, ignoreObstacle,
                onAcceptedPositionWrite: () => GamePlay.NativeMainActorPoseState.Process.SetLogicalY(actorId, 0f),
                onUnqualifiedCompletion: () => GamePlay.NativeMainActorPoseState.Process.AcceptedAutoPositionStep(actorId),
                isCurrent: isCurrent);
        }

        private IEnumerator MoveDirectlyWithPositionWriteAsync(Vector3 position, MovementMode movementMode,
            bool ignoreObstacle, Action onAcceptedPositionWrite, Action onUnqualifiedCompletion,
            Func<bool> isCurrent)
        {
            if (isCurrent != null && !isCurrent())
                yield break;
            CancelMovement();
            CancellationToken cancellationToken = MovementToken;
            PerformMovementAction(movementMode);
            bool wrotePosition = false;
            void AcceptedPositionWrite()
            {
                if (isCurrent != null && !isCurrent())
                    return;
                wrotePosition = true;
                onAcceptedPositionWrite?.Invoke();
            }
            while (!cancellationToken.IsCancellationRequested && (isCurrent == null || isCurrent()))
            {
                float deltaTime = GameTimeProvider.Instance.DeltaTime;
                if (deltaTime <= 0f)
                {
                    yield return null;
                    continue;
                }

                Vector3 currentPosition = Transform.Position;
                MovementResult result = MoveTowardsPositionWriteCore(position,
                    movementMode,
                    ignoreObstacle,
                    _actor.GetMovementSpeed(movementMode) * deltaTime,
                    _actor.GetRotationSpeed() * deltaTime,
                    allowLayerChange: true,
                    navigationCheck: null,
                    navigationHeight: null,
                    nativeQueuedPathPositionWrite: false,
                    onAcceptedPositionWrite: AcceptedPositionWrite);
                bool advanced = Transform.Position != currentPosition;

                yield return null;

                if (result != MovementResult.InProgress || !advanced)
                    break;
            }

            if (!cancellationToken.IsCancellationRequested && (isCurrent == null || isCurrent()))
            {
                if (!wrotePosition)
                    onUnqualifiedCompletion?.Invoke();
                _actionController.PerformAction(_actor.GetIdleAction());
            }
        }

#endif

        private IEnumerator FindPathAndMoveToTilePositionAsync(Vector2Int toTilePosition,
            MovementMode movementMode,
            EndOfPathActionType endOfPathAction,
            CancellationToken cancellationToken,
            bool moveTowardsPositionIfNoPathFound = false,
            string specialAction = default,
            bool isTeamMovement = false,
            HashSet<Vector2Int> obstacles = null,
            Action onUnreachable = null,
            bool[] walkability = null)
        {
            int layer = _currentLayerIndex;
            Vector2Int fromTilePosition = _tilemap.GetTilePosition(Transform.Position, layer);

            if (fromTilePosition == toTilePosition)
            {
                TurnAfterTeamSpread(endOfPathAction);
                CompletePathSearch(endOfPathAction, isTeamMovement);
                yield break;
            }

            Vector2Int[] path = Array.Empty<Vector2Int>();
            obstacles ??= _actionController.AllowsActorOverlap
                ? new HashSet<Vector2Int>()
                : _getAllActiveActorBlockingTilePositions(layer, new[] { _actor.Id });

            Thread pathFindingThread = new(() =>
            {
                path = _tilemap.FindPathToTilePositionThreadSafe(
                    fromTilePosition,
                    toTilePosition,
                    layer,
                    obstacles,
                    requireReachable: isTeamMovement,
                    walkability: walkability);
            })
            {
                IsBackground = true,
                Priority = System.Threading.ThreadPriority.Highest
            };
            pathFindingThread.Start();

            while (pathFindingThread.IsAlive)
            {
                yield return null;
            }

            if (cancellationToken.IsCancellationRequested)
                yield break;

            if (layer != _currentLayerIndex)
            {
                CompletePathSearch(EndOfPathActionType.Idle, isTeamMovement);
                yield break;
            }

            if (path.Length <= 0)
            {
                if (moveTowardsPositionIfNoPathFound)
                {
                    Vector3[] directWayPoints =
                    {
                        _tilemap.GetWorldPosition(toTilePosition, _currentLayerIndex),
                    };

                    SetupPath(directWayPoints, movementMode, endOfPathAction, ignoreObstacle: true, specialAction);
                }
                else
                {
                    CompletePathSearch(endOfPathAction, isTeamMovement);
                    onUnreachable?.Invoke();
                    if (!isTeamMovement)
                        EngineLogger.LogError($"Failed to find path from tile position {fromTilePosition} " +
                                       $"to tile position: {toTilePosition}");
                }
                yield break;
            }

            // Team line-of-sight checks are between tile centers. Start smoothed segments from that same point.
            bool centerStart = isTeamMovement && _tilemap.TryGetTile(fromTilePosition, layer, out NavTile startTile) &&
                startTile.IsWalkable();
            int firstWaypoint = centerStart ? 1 : 0;
            Vector3[] wayPoints = new Vector3[path.Length + firstWaypoint];
            if (centerStart)
                wayPoints[0] = _tilemap.GetWorldPosition(fromTilePosition, layer);
            for (int i = 0; i < path.Length; i++)
            {
                wayPoints[i + firstWaypoint] = _tilemap.GetWorldPosition(path[i], layer);
            }

            SetupPath(wayPoints, movementMode, endOfPathAction, ignoreObstacle: true, specialAction);
        }

        private void CompletePathSearch(EndOfPathActionType endOfPathAction, bool isTeamMovement)
        {
            _movementWaiter?.CancelWait();
            if (!isTeamMovement)
                return;

            FinishTeamMovement();
            if (endOfPathAction == EndOfPathActionType.DisposeSelf)
                Pal3.Instance.Execute(new ActorActivateCommand(_actor.Id, 0));
            else
                _actionController.PerformAction(_actor.GetIdleAction());
        }

        private void BeginTeamMovement(ActorActionController leader)
        {
            BeginScriptedMovement();
            _teamMovement = true;
            _teamLeader = leader;
            _ownsTeamCollisionIgnore = _actionController.TryIgnoreTeamCollision(leader);
        }

        internal void SpreadFromLeader(Vector3 destination, ActorActionController leader)
        {
            BeginTeamMovement(leader);
            RotateTowards(Transform.Position, destination, MovementMode.Walk, float.PositiveInfinity);
            SetupPath(new[] { destination }, MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: true);
        }

        internal void MoveForTeam(Vector2Int destination, HashSet<Vector2Int> obstacles,
            ActorActionController leader, bool hideOnArrival, Action onUnreachable = null)
        {
            BeginTeamMovement(leader);
            StartCoroutine(FindPathAndMoveToTilePositionAsync(destination, MovementMode.Walk,
                hideOnArrival ? EndOfPathActionType.DisposeSelf : EndOfPathActionType.Idle,
                MovementToken, isTeamMovement: true, obstacles: obstacles, onUnreachable: onUnreachable));
        }

        private void FinishTeamMovement()
        {
            _teamMovement = false;
            if (_ownsTeamCollisionIgnore)
                _actionController.RestoreTeamCollision(_teamLeader);

            _ownsTeamCollisionIgnore = false;
            _teamLeader = null;
        }

        private void TurnAfterTeamSpread(EndOfPathActionType endOfPathAction)
        {
#if PAL3
            if (_teamLeader == null || endOfPathAction != EndOfPathActionType.Idle)
                return;

            // Role's team-open action reverses the final walking direction.
            Transform.Forward = -Transform.Forward;
#endif
        }

        private void BeginScriptedMovement()
        {
            CancelMovement();
            _movementWaiter = new WaitUntilCanceled();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_movementWaiter));
        }

        private void MoveToTilePosition(Vector2Int position, MovementMode movementMode)
        {
            MoveTo(_tilemap.GetWorldPosition(position, _currentLayerIndex), movementMode);
        }

        private void MoveTo(Vector3 position, MovementMode movementMode, bool waitForArrival = true)
        {
            if (waitForArrival)
                BeginScriptedMovement();
            else
                CancelMovement();

            Vector3[] wayPoints = { position };
            SetupPath(wayPoints, movementMode, EndOfPathActionType.Idle, ignoreObstacle: false);
        }

        private void MoveBackwards(Vector3 position)
        {
            CancelMovement();
            _isMovingBackwards = true;
            _currentPath.SetPath(new[] { position },
                MovementMode.Walk,
                EndOfPathActionType.Idle,
                ignoreObstacle: false);
        }

        public void Execute(ActorSetWorldPositionCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;

            Vector2Int tilePosition = _tilemap.GetTilePosition(
                new Vector3(command.XPosition, 0f, command.ZPosition), _currentLayerIndex);

            if (_tilemap.IsTilePositionInsideTileMap(tilePosition, _currentLayerIndex))
            {
                Execute(new ActorSetTilePositionCommand(command.ActorId, tilePosition.x, tilePosition.y));
            }
            else // Try next layer
            {
                tilePosition = _tilemap.GetTilePosition(
                    new Vector3(command.XPosition, 0f, command.ZPosition), (_currentLayerIndex + 1) % 2);

                if (_tilemap.IsTilePositionInsideTileMap(tilePosition, (_currentLayerIndex + 1) % 2))
                {
                    Execute(new ActorSetTilePositionCommand(command.ActorId, tilePosition.x, tilePosition.y));
                }
            }
        }

        public void Execute(ActorSetTilePositionCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;

            CancelMovement();

            Vector2Int tilePosition = new(command.TileXPosition, command.TileYPosition);

            // Check if position at current layer exists, if not, auto switch
            // to next layer (if tile at next layer is valid).
            // Also, switch to next layer if tile at current layer is obstacle.
            if (_tilemap.GetLayerCount() > 1)
            {
                bool isTileExistsInCurrentLayer = _tilemap.TryGetTile(tilePosition,
                    _currentLayerIndex, out NavTile tileAtCurrentLayer);
                bool isTileExistsInNextLayer = _tilemap.TryGetTile(tilePosition,
                    (_currentLayerIndex + 1) % 2, out NavTile tileAtNextLayer);

                if (!isTileExistsInCurrentLayer && isTileExistsInNextLayer)
                {
                    SetNavLayer((_currentLayerIndex + 1) % 2);
                }
                else if (isTileExistsInCurrentLayer && isTileExistsInNextLayer &&
                         tileAtCurrentLayer.DistanceToNearestObstacle == 0 &&
                         tileAtNextLayer.DistanceToNearestObstacle > 0)
                // DO NOT USE IsWalkable() to check if tile is obstacle, because it can be
                // overwritten by script (Ex: Tilemap.MarkFloorKindAsObstacle())
                {
                    SetNavLayer((_currentLayerIndex + 1) % 2);
                }
            }

            Transform.Position = _tilemap.GetWorldPosition(tilePosition, _currentLayerIndex);

            // Cancel current action if any
            if (_actionController.GetCurrentAction() != string.Empty)
            {
                _actionController.PerformAction(_actor.GetIdleAction());
            }
        }

        public void Execute(ActorPathToCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;
            BeginScriptedMovement();
            bool[] walkability = null;
#if PAL3
            var sceneManager = ServiceLocator.GetExisting<SceneManager>();
            GameScene scene = sceneManager?.GetCurrentScene();
            if (scene != null && ReferenceEquals(scene.GetTilemap(), _tilemap))
            {
                var minimap = ServiceLocator.GetExisting<GameSystems.Minimap.MinimapManager>();
                walkability = minimap?.GetInteractionNavigationMap(scene)?.CaptureSwordBridgeWalkability(_currentLayerIndex);
            }
#endif
            StartCoroutine(FindPathAndMoveToTilePositionAsync(new Vector2Int(command.TileXPosition, command.TileYPosition),
                (MovementMode)command.Mode, EndOfPathActionType.Idle, MovementToken, walkability: walkability));
        }

#if PAL3A
        public void Execute(ActorWalkToUsingActionCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;
            BeginScriptedMovement();
            StartCoroutine(FindPathAndMoveToTilePositionAsync(new Vector2Int(command.TileXPosition, command.TileYPosition),
                movementMode: 0, EndOfPathActionType.Idle, MovementToken, specialAction: command.Action));
        }
#endif

        internal int MoveInSpace(Vector3 target, MovementMode mode, bool teamTransition = false)
        {
            CancelMovement();
            SetupPath(new[] { target }, mode, EndOfPathActionType.DisposeSelf, ignoreObstacle: true);
            _spaceStart = Transform.Position;
            _spaceElapsed = 0;
            _spaceDuration = Vector3.Distance(_spaceStart, target) / _actor.GetMovementSpeed(mode);
            RotateTowards(_spaceStart, target, mode, float.PositiveInfinity);
            _spaceMovement = true;
            _teamMovement = teamTransition;
            return _movementGeneration;
        }

        internal static Vector3 ProjectSpaceMovementToGround(Tilemap map, int layer, Vector3 position, bool addRoleOffset = true)
        {
            if (map.TryGetTile(position, layer, out var tile))
            {
#if PAL3
                const float offset = 1f / 20f;
#elif PAL3A
                const float offset = 2f / 20f;
#endif
                position.y = tile.GameBoxYPosition.ToUnityYPosition() + (addRoleOffset ? offset : 0);
            }
            return position;
        }

        internal bool IsSpaceMovement(int generation) => _spaceMovement && _movementGeneration == generation;

        internal void CancelSpaceMovement(int generation)
        {
            if (!IsSpaceMovement(generation))
                return;
            CancelMovement();
            if (_actor.IsActive)
                _actionController.PerformAction(_actor.GetIdleAction());
        }

        public void Execute(ActorWalkInSpaceCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;
            MoveInSpace(new GameBoxVector3(command.GameBoxXPosition, command.GameBoxYPosition,
                command.GameBoxZPosition).ToUnityPosition(), MovementMode.Walk);
        }

        public void Execute(ActorMoveToCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;
            MoveToTilePosition(new Vector2Int(command.TileXPosition, command.TileYPosition), (MovementMode)command.Mode);
        }

        public void Execute(ActorMoveBackwardsCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;
            float moveDistance = command.GameBoxDistance.ToUnityDistance();
            Vector3 newPosition = Transform.Position + (-Transform.Forward * moveDistance);
            MoveBackwards(newPosition);
        }

        public void Execute(ActorMoveOutOfScreenCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;

            BeginScriptedMovement();

            StartCoroutine(FindPathAndMoveToTilePositionAsync(
                new Vector2Int(command.TileXPosition, command.TileYPosition),
                (MovementMode)command.Mode,
                EndOfPathActionType.DisposeSelf,
                MovementToken,
                true));
        }

        public void Execute(ActorStopActionAndStandCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;
            CancelMovement();
        }

        public void Execute(ActorEnablePlayerControlCommand command)
        {
            if (_actor.Id == command.ActorId)
                CancelTeamMovement();
        }

        public void Execute(ActorSetNavLayerCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;
            if (_currentLayerIndex != command.LayerIndex)
                CancelTeamMovement();
            SetNavLayer(command.LayerIndex);
        }

        public void Execute(ActorActivateCommand command)
        {
            // Manually remove the active actor collider when it is being deactivated by script if any
            if (_activeColliders.Count > 0 && command.IsActive == 0)
            {
                _activeColliders.RemoveWhere(
                    _ => _.ColliderGameEntity.GetComponent<ActorController>() is { } actorController &&
                                                  actorController.GetActor().Id == command.ActorId);
            }

            // When self is being deactivated, cancel the movement
            if (_actor.Id == command.ActorId && command.IsActive == 0)
            {
                CancelMovement();

                _activeColliders.Clear();
                _activeStandingPlatforms.Clear();
            }
        }
    }
}
