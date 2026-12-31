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
    using GamePlay;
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
        internal const float MaxGroundStep = 18f / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
        internal const float WaypointArrivalTolerance = 0.05f;

        private GameActor _actor;
        private Tilemap _tilemap;
        private Func<Vector3, bool> _hasIntermediateGround;
        private ActorActionController _actionController;
        private int _currentLayerIndex = 0;

        private readonly Path _currentPath = new();
        private float? _slideSpeed;

        internal int PathVersion
        {
            get; private set;
        }

        private bool _isMovementOnHold;
        private bool _isMovingBackwards;
        // Null for directional input, -1 for a same-floor tap, otherwise the paired NAV slot.
        private int? _tapPortal;
        private IGameEntity _tapBlocker;
        private Vector3 _tapLanding;
#if PAL3A
        private Vector3 _tapGoal;
        private long _tapSurfaceVersion;
        private bool _tapBlocked;
        private const int MaxSurfaceReplans = 2;
        private int _tapReplansLeft;
        private bool _pointerStepBlocked;

        private long CurrentSurfaceVersion => _tilemap.GroundOwners?.SurfaceVersion ?? 0;

#endif
        private List<Vector3> _tapWayPoints;
        private bool _isWaitingToResumePath;
        private Queue<Vector3> _patrolApproach;
        private NavTile[] _unusablePatrolFloor;
        private float _retryPatrolAt;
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

            var authored = new GameBoxVector3(
                actor.Info.GameBoxXPosition,
                actor.Info.GameBoxYPosition,
                actor.Info.GameBoxZPosition);
            Vector3 initPosition = authored.ToUnityPosition();
            _legacyNpcHeight = null;

            // Setup actor's initial position
            if (actor.Info.InitBehaviour != ActorBehaviourType.Hold &&
                _tilemap.TryGetTile(initPosition, _currentLayerIndex, out NavTile tile))
            {
                // An authored NPC may stand on the wall margin, for example
                // behind a counter. Ground the pose without moving it sideways.
                bool keepPlacement = actor.Info.Type is not (ActorType.MainActor or ActorType.CombatNpc) && tile.HasGround();
                if (tile.IsWalkable() || keepPlacement || actor.NoTurn != 0)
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
                    if (hasAdjacentWalkableTile)
                        Transform.Position = _tilemap.GetWorldPosition(nearestTile, _currentLayerIndex);
                    else
                    {
                        if (actor.Info.InitBehaviour == ActorBehaviourType.None &&
                            actor.Info.Type is not (ActorType.MainActor or ActorType.CombatNpc))
                        {
                            float ground = _tilemap.StationaryNpcHeight(_currentLayerIndex, authored, tile.GameBoxYPosition).ToUnityYPosition();
                            if (ground != initPosition.y)
                            {
                                _legacyNpcHeight = initPosition.y;
                                initPosition.y = ground;
                            }
                        }
                        else if (!tile.HasGround() && TryResolvePatrolLayer(initPosition, out var floor))
                        {
                            SetNavLayer(1 - _currentLayerIndex);
                            initPosition.y = floor.GameBoxYPosition.ToUnityYPosition();
                        }
                        Transform.Position = initPosition;
                    }
                }
            }
            else
            {
                Transform.Position = initPosition;
            }

            // Capture the resolved spawn before patrol or save restoration.
            // The SCN coordinate can lie on the reserved wall margin.
            SpawnPosition = Transform.Position;
            _spawnLayer = _currentLayerIndex;
        }

        private int _spawnLayer;
        private float? _legacyNpcHeight;

        // Only infer another floor when the authored spawn and its neighbours
        // are unusable, and every patrol point independently identifies it.
        private bool TryResolvePatrolLayer(Vector3 position, out NavTile floor)
        {
            floor = default;
            int other = 1 - _currentLayerIndex;
            var path = _actor.Info.Path;
            if (_actor.FieldMonsterId == 0 || !_actor.HasFixedPatrol || path.NumberOfWaypoints < 2 ||
                _tilemap.GetLayerCount() != 2 || !_tilemap.TryGetTile(position, other, out floor) || !floor.IsWalkable())
                return false;

            for (int i = 0; i < path.NumberOfWaypoints; i++)
            {
                var point = path.GameBoxWaypoints[i].ToUnityPosition();
                if (!Matches(point, other) || Matches(point, _currentLayerIndex))
                    return false;
            }
            return true;

            bool Matches(Vector3 point, int layer) =>
                _tilemap.TryGetTile(point, layer, out var tile) && tile.IsWalkable() &&
                MathF.Abs(tile.GameBoxYPosition.ToUnityYPosition() - point.y) < .01f;
        }

        internal Vector3 SpawnPosition
        {
            get; private set;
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

        internal int? MonsterReturnPortal
        {
            get; private set;
        }

        internal int PlacementVersion
        {
            get; private set;
        }

        internal bool HasVisiblePose => _actor is { IsActive: true } && isActiveAndEnabled && _actionController.HasVisiblePose;

        internal bool TryGetGroundPose(out string model, out string action, out Rendering.Renderer.Mv3ModelRenderer pose)
        {
            model = _actor?.Name;
            action = _actionController?.GetCurrentAction();
            pose = (_actionController as VertexAnimationActorActionController)?.SampledModel;
            return model != null && !string.IsNullOrEmpty(action) && pose is { IsInitialized: true } &&
                HasVisiblePose && !_spaceMovement && _slideSpeed == null && _actor.Info.Type != ActorType.CombatNpc &&
                !IsNearOrOnTopOfPlatform();
        }

        // The leading foot can already be one or two cells up a slope.
        // Project onto the current navigation layer, never onto another deck.
        internal bool TryProjectFoot(ref Vector3 position)
        {
            if ((uint)_currentLayerIndex >= _tilemap.GetLayerCount() ||
                !_tilemap.TryGetTile(position, _currentLayerIndex, out var tile) || !tile.HasGround())
            {
                return false;
            }
            float height = tile.GameBoxYPosition.ToUnityYPosition();
            if (Mathf.Abs(height - position.y) > _movementMaxYDifferential)
            {
                return false;
            }
            position.y = height;
            return true;
        }

        internal bool IsOnSpawnLayer => _currentLayerIndex == _spawnLayer;

        internal void RestoreMonsterReturnPortal(int? portal)
        {
            MonsterReturnPortal = portal is int index && _actor.CanReturnFromPursuit && !IsOnSpawnLayer &&
                _tilemap.HasPortalPair(index) ? index : null;
        }

        internal bool TryCrossMonsterPortal(int index)
        {
            var position = Transform.Position;
            int other = 1 - _currentLayerIndex;
            if (!_actor.CanReturnFromPursuit || !_tilemap.IsMonsterTileWalkable(GetTilePosition(), _currentLayerIndex) ||
                !_tilemap.TryProjectPortal(_currentLayerIndex, position, index, out var landing) ||
                !_tilemap.IsMonsterTileWalkable(_tilemap.GetTilePosition(landing, other), other))
                return false;

            RotateTowards(position, landing, MovementMode.Walk, Mathf.PI);
            SetNavLayer(other);
            Transform.Position = landing;
            PlacementVersion++;
            RestoreMonsterReturnPortal(index);
            return true;
        }

        public void SetNavLayer(int layerIndex)
        {
            if (layerIndex != _currentLayerIndex)
                MonsterReturnPortal = null;
            ArchivedPetLayer = null;
            _currentLayerIndex = layerIndex;
        }

        public bool IsDuringCollision()
        {
            return _activeColliders.Count > 0;
        }

        private bool IsNearOrOnTopOfPlatform() => TryGetLastEnteredStandingPlatform(out _);

        private bool SupportsCurrentRider(ActiveStandingPlatformInfo info)
        {
            var platform = info.Platform;
            // A disabled deck can remain in the contact list until the next physics step.
            if (platform == null || platform.GetCollider() == null)
                return false;
#if PAL3
            // The lift commits its layer before LateUpdate carries the rider.
            // Check the final foot position, including the last vertical delta.
            if (platform.CarriesAcrossLayers && platform.LayerIndex != _currentLayerIndex && platform.DeckOverhang != null)
            {
                Vector3 carried = Transform.Position + (platform.Transform.Position - info.PlatformLastKnownPosition);
                return platform.ShouldTransferRiderLayer(_actor.Id, carried) &&
                    platform.AllowsStandingAt(carried, platform.LayerIndex);
            }
#endif
            return platform.AllowsStandingAt(Transform.Position, _currentLayerIndex);
        }

        internal bool IsRidingPlatform(StandingPlatformController platform) =>
            platform != null && platform.LayerIndex == _currentLayerIndex &&
            TryGetLastEnteredStandingPlatform(out var standing) && standing.Platform == platform &&
            platform.IsPlayerOnDeck(_actor.Id, Transform.Position);

        private bool TryGetLastEnteredStandingPlatform(out ActiveStandingPlatformInfo platformInfo)
        {
            platformInfo = null;
            double latestTime = double.MinValue;

            foreach (ActiveStandingPlatformInfo info in _activeStandingPlatforms)
            {
                if (!SupportsCurrentRider(info))
                    continue;

                if (info.TimeWhenEntered > latestTime)
                {
                    latestTime = info.TimeWhenEntered;
                    platformInfo = info;
                }
            }

            return platformInfo != null;
        }

        private Vector3 GetCollisionRecoveryPosition(Vector3? beforePhysics)
        {
            // Contact can last across the entire deck. A nudge past its rim
            // should only undo that physics step, not the walk from the entrance.
            if (beforePhysics is { } previous)
            {
                foreach (var contact in _activeStandingPlatforms)
                {
                    var deck = contact.Platform;
                    if (deck.DeckOverhang != null && deck.AllowsStandingAt(previous, _currentLayerIndex))
                        return previous;
                }
            }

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

        internal int MovementGeneration => _movementGeneration;

        internal bool HasScriptedMovement => _movementWaiter?.ShouldWait() == true;

        internal bool IsWaitingToResumePath => _isWaitingToResumePath;

        public bool IsMovementInProgress()
        {
            return !_currentPath.IsEndOfPath();
        }

        public void CancelMovement()
        {
            _tapBlocker = null;
#if PAL3A
            _tapBlocked = false;
#endif
            _tapPortal = null;
            _patrolApproach?.Clear();
            _retryPatrolAt = 0f;
            _pointerMovementOwner = null;
            _pointerExit = null;
            _doorMovementMode = null;
            _waitingForPointerTalk = false;
            _savingPointMovementOwner = null;
            _movementGeneration++;
            PathVersion++;
            _slideSpeed = null;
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

        // An action script can temporarily own a monster without replacing
        // the SCN path or creating a movement waiter.
        private bool IsMonsterPatrolSuspended => _actor.FieldMonsterId != 0 && _actor.HasFixedPatrol &&
            !_actionController.CanFieldMonsterControlAction();

        public void PauseMovement()
        {
            _isMovementOnHold = true;

            if (IsMovementInProgress() && !_isMovingBackwards && !(IsFollowingAuthoredPatrol && IsMonsterPatrolSuspended))
            {
                _actionController.PerformAction(_actor.GetIdleAction());
            }
        }

        public void ResumeMovement()
        {
            if (_isMovementOnHold)
            {
                _isMovementOnHold = false;
                if (!_waitingForPointerTalk && IsMovementInProgress() && !_isMovingBackwards && !(IsFollowingAuthoredPatrol && IsMonsterPatrolSuspended))
                {
                    PerformMovementAction(_currentPath.MovementMode);
                }
            }
        }

        internal void SetFieldMonsterWalking(bool walking)
        {
            if (walking)
                _actionController.StartFieldMonsterWalk();
            else
                _actionController.StopFieldMonsterWalk();
        }

        // Horizontal velocity in native units, retained across field AI state changes.
        internal Vector3 FieldVelocity
        {
            get; set;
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
            // Opcode 208 (Role::MoveBack) uses a fixed velocity, independent of gait.
            float speed = _isMovingBackwards ? 70f.ToUnityDistance() : _slideSpeed ?? _actor.GetMovementSpeed(mode);
            if (_currentPath.EndOfPathAction == EndOfPathActionType.WaitAndReverse &&
                !HasScriptedMovement && _actor.PatrolSpeed is float patrolSpeed)
                speed = patrolSpeed;

            float distance = speed * deltaTime;
            if (_actor.Info.Type != ActorType.MainActor || IsPlayerTapPath)
                distance = Mathf.Min(distance, MaxGroundStep);

            if (_actor.Info.Type == ActorType.CombatNpc && !HasScriptedMovement &&
                _currentPath.EndOfPathAction == EndOfPathActionType.WaitAndReverse)
            {
                AdvanceMonsterPatrol(distance, _actor.GetRotationSpeed() * deltaTime);
                return;
            }

#if PAL3A
            MovementResult result = MoveTowardsInternalCore(_currentPath.GetCurrentWayPoint(),
                mode,
                _currentPath.IgnoreObstacle,
                distance,
                _actor.GetRotationSpeed() * deltaTime,
                allowLayerChange: true,
                nativeQueuedPathPositionWrite: true,
                preserveFacing: _isMovingBackwards);
#elif PAL3
            MovementResult result = MoveTowardsInternal(_currentPath.GetCurrentWayPoint(),
                mode,
                _currentPath.IgnoreObstacle,
                distance,
                _actor.GetRotationSpeed() * deltaTime,
                allowLayerChange: true,
                preserveFacing: _isMovingBackwards);
#endif

            switch (result)
            {
                case MovementResult.Blocked:
#if PAL3A
                    if (_pointerMovementOwner != null)
                        _pointerStepBlocked = true;
                    else if (_tapPortal.HasValue && _tapReplansLeft > 0 && _tapSurfaceVersion != CurrentSurfaceVersion &&
                        TryReplanGroundTap(mode))
                        return;
#endif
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
#if PAL3
            if (_actor?.Info.Type == ActorType.MainActor && _actionController is VertexAnimationActorActionController model)
            {
                string action = model.GetCurrentAction();
                bool onFoot = CanRecoverOnFoot && _savingPointMovementOwner == null &&
                    (model.IsCurrentActionIdleAction() || action == _actor.GetMovementAction(MovementMode.Walk) ||
                        action == _actor.GetMovementAction(MovementMode.Run));
                model.SetWalkingOffset(onFoot ? _tilemap.WalkingModelOffset(Transform.Position, _currentLayerIndex) : 0f);
            }
#endif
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
            if (TryGetNativeRoadDestination(Transform.Position, _currentLayerIndex, out _, out float nativeRoadY, requireOwner: true))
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
            if (TryGetLastEnteredStandingPlatform(out ActiveStandingPlatformInfo platformInfo))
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
            Vector3? beforePhysics = _positionBeforePhysics;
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
                    out _, out float nativeRoadY, requireOwner: true))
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

                if (!IsNearOrOnTopOfPlatform())
                {
                    if (!_tilemap.TryGetTile(currentPosition, _currentLayerIndex, out NavTile tile) || !tile.IsWalkable())
                        actorTransform.Position = GetCollisionRecoveryPosition(beforePhysics);
                    else
                        actorTransform.Position = new Vector3(currentPosition.x, tile.GameBoxYPosition.ToUnityYPosition(), currentPosition.z);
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
                // A pursuing monster can brush the deck at the dock without boarding it.
                if (standingPlatformController.Carrier != null && _actor.Info.Type == ActorType.CombatNpc)
                    return;
#if PAL3A
                if (standingPlatformController.GetCollider() is not { enabled: true })
                    return;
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
                LeaveStandingPlatform(standingPlatformController);
            }
        }

        internal void CancelPlatformRide(StandingPlatformController platform, Vector3 departure)
        {
            // Physics may still be one step behind the deck. Undo only the delta
            // already applied to this rider, and respect an intervening teleport.
            if (platform == null || !TryGetLastEnteredStandingPlatform(out var contact) || contact.Platform != platform)
                return;

            Vector3 position = Transform.Position;
            Vector3 offset = position - contact.PlatformLastKnownPosition;
            if (platform.ContainsStandingPoint(position))
                Transform.Position = departure + offset;
            LeaveStandingPlatform(platform);
        }

        internal void LeaveStandingPlatform(StandingPlatformController platform)
        {
            if (_activeStandingPlatforms.Count > 0)
                _activeStandingPlatforms.RemoveWhere(contact => contact.Platform == platform);
        }

#if PAL3A
        // CanGoTile_NoObj uses the monster position on the player's layer.
        // Only the NAV clearance byte matters, not other actors or scenery.
        internal bool CanEncounterAt(Vector3 enemy) =>
            _tilemap.TryGetTile(enemy, _currentLayerIndex, out var tile) && tile.DistanceToNearestObstacle > 1;
#endif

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
            NavTile tile = default;
            if (!isPositionOnStandingPlatform &&
                (!_tilemap.TryGetTile(position, layerIndex, out tile) || !tile.IsWalkable()))
                return false;

            // A successful portal interrupts the path. A rejected one leaves it running.
            CancelMovement();
            _actionController.PerformAction(_actor.GetIdleAction());
            SetNavLayer(layerIndex);
            PlacementVersion++;
            if (isPositionOnStandingPlatform)
            {
                Transform.Position = position;
                EngineLogger.LogWarning($"Portal to standing platform: {position}, layer: {layerIndex}");
            }
            else
            {
                Transform.Position = new Vector3(position.x, tile.GameBoxYPosition.ToUnityYPosition(), position.z);
                Vector2Int tilePosition = _tilemap.GetTilePosition(position, layerIndex);
                EngineLogger.LogWarning($"Portal to: {position}, " +
                                 $"layer: {layerIndex}, " +
                                 $"tile: {tilePosition}, " +
                                 $"DistanceToNearestObstacle: {tile.DistanceToNearestObstacle}, " +
                                 $"FloorKind: {tile.FloorType}");
            }

            return true;
        }

        internal bool CanRecoverOnFoot => !HasScriptedMovement && !_spaceMovement && !_teamMovement && !IsNearOrOnTopOfPlatform();

        internal string RecoverStuckPlayer(GameScene scene, float maxDistance = float.PositiveInfinity)
        {
            int layer = _currentLayerIndex;
            if (!CanRecoverOnFoot || !ReferenceEquals(scene.GetTilemap(), _tilemap))
                return "当前正在移动或乘坐机关，暂时无法脱困。";
#if PAL3A
            if (TryGetNativeRoadDestination(Transform.Position, layer, out bool open, out _) && open)
                return "当前位置可以通行，无需脱困。";
#endif
            UnityEngine.Physics.SyncTransforms();
            // NPCs can rule out a landing without authorizing a warp by themselves.
            var capsule = _actionController.GetCollider();
            var occupied = scene.GetAllActiveActorBlockingTilePositions(layer, new[] { _actor.Id }, capsule);
            // Switches and movable boxes do not share the same controller.
            var solids = new List<(BoxCollider Box, Bounds Bounds)>();
            var boxes = new List<BoxCollider>();
            var triggers = new List<GameBoxRect>();
            foreach (var item in scene.GetSceneObjects())
            {
                if (!item.IsActivated || item.ObjectInfo.LayerIndex != layer)
                    continue;
                triggers.Add(item.ObjectInfo.TileMapTriggerRect);
                if (item.GetGameEntity()?.NativeObject is not GameObject root || root == null)
                    continue;
                root.GetComponentsInChildren(false, boxes);
                foreach (var box in boxes)
                    if (box.enabled && box.gameObject.activeInHierarchy && !box.isTrigger)
                        solids.Add((box, box.bounds));
            }

            var origin = Transform.Position;
            var capsuleBounds = capsule != null ? capsule.bounds : default;
            bool hasBounds = capsuleBounds.size != Vector3.zero;
            bool Blocked(Vector3 ground)
            {
#if PAL3A
                // A closed road overrides the walkable NAV beneath it.
                if (TryGetNativeRoadDestination(ground, layer, out bool passable, out _) && !passable)
                    return true;
#endif
                // The scene is stationary during the search. Only run the
                // exact penetration test against boxes near the candidate.
                Vector3 offset = ground - origin;
                var candidate = capsuleBounds;
                candidate.center += offset;
                foreach (var (box, bounds) in solids)
                {
                    if (hasBounds && !candidate.Intersects(bounds))
                        continue;
                    if (capsule != null)
                    {
                        Vector3 center = capsule.transform.position + offset;
                        if (UnityEngine.Physics.ComputePenetration(capsule, center, capsule.transform.rotation,
                            box, box.transform.position, box.transform.rotation, out _, out float depth) &&
                            depth > (ground == origin ? UnityEngine.Physics.defaultContactOffset : 0f))
                            return true;
                    }
                    else
                    {
                        Vector3 point = ground + Vector3.up * .5f;
                        if ((box.ClosestPoint(point) - point).sqrMagnitude < .25f)
                            return true;
                    }
                }
                return false;
            }

            bool UnsafeLanding(Vector2Int cell)
            {
#if PAL3A
                if (TryGetNativeRoadDestination(_tilemap.GetWorldPosition(cell, layer), layer, out _, out _))
                    return true;
#endif
                foreach (var rect in triggers)
                    if (rect.IsPointInsideRect(cell.x, cell.y))
                        return true;
                return false;
            }
            if (!_tilemap.TryFindRecovery(Transform.Position, layer, _movementMaxYDifferential, occupied, Blocked, UnsafeLanding,
                    out Vector2Int target, out bool stuck, maxDistance))
                return stuck ? "附近没有安全的落脚点。" : "当前位置可以通行，无需脱困。";

            // Use the normal teleport notification so a recovery does not
            // count as distance walked towards clearing field poison.
            _positionBeforePhysics = null;
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(_actor.Id, target.x, target.y));
#if PAL3A
            GamePlay.NativeMainActorPoseState.Process.InvalidateLogicalY(_actor.Id);
#endif
            return "已移至最近的可通行位置。";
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

            if (!_tilemap.TryGetWalkableEdge(position, layer, out Vector3 recovered))
                return;
#if PAL3A
            if (TryGetNativeRoadDestination(position, layer, out _, out _) ||
                TryGetNativeRoadDestination(recovered, layer, out _, out _))
                return;
#endif
            Transform.Position = recovered;
        }

        // A passing actor can clear the route while the player still touches a wall.
        internal bool CanRetryBlockedTap()
        {
#if PAL3A
            if (_tapBlocked && _tapSurfaceVersion != CurrentSurfaceVersion)
                return true;
#endif
            if (_tapBlocker == null)
                return false;
            foreach (var contact in _activeColliders)
            {
                if (contact.ColliderGameEntity == _tapBlocker)
                    return false;
            }
            return true;
        }

        internal bool FollowingTapDetour => _tapPortal.HasValue && _currentPath.HasNextWayPoint();

        internal void CancelTapMovement()
        {
            // Ground taps use -1 and stair taps use the portal index. Script paths have neither.
            if (_tapPortal.HasValue && !HasScriptedMovement)
                CancelMovement();
        }

        internal void RunToTappedPoint()
        {
            if (_tapPortal.HasValue && _currentPath.TryStartRunning())
                PerformMovementAction(MovementMode.Run);
        }

        public bool MoveToTapPoint(Dictionary<int, (Vector3 point, bool isPlatform)> tapPoints, bool isDoubleTap,
            StandingPlatformController tappedPlatform = null)
        {
            MovementMode mode = isDoubleTap || _currentPath?.MovementMode == MovementMode.Run
                ? MovementMode.Run : MovementMode.Walk;
            int layer = _currentLayerIndex;
            bool same = tapPoints.TryGetValue(layer, out var current);
            int other = 1 - layer;
            // RoleCtrl::GetClickPoint tests upper NAV first. If a stair is
            // unreachable, fall back only to a real hit on the current floor.
            if (_tilemap.GetLayerCount() == 2 && tapPoints.TryGetValue(other, out var target) &&
                (!same || !current.isPlatform && (other == 1 ||
                    !_tilemap.TryGetTile(current.point, layer, out var here) || !here.IsWalkable())))
            {
                if (TryStartStairRoute(target.point, mode))
                {
#if PAL3A
                    _tapReplansLeft = MaxSurfaceReplans;
#endif
                    return true;
                }
            }
            if (!same)
                return false;

            RecoverPlayerAtNavEdge();
            _tapWayPoints ??= new List<Vector3>();
            _tapWayPoints.Clear();
            // Ordinary carriers need contact movement. A native bridge
            // is part of the navigation surface, even for a platform hit.
#if PAL3
            bool riding = TryGetLastEnteredStandingPlatform(out var rider);
            bool contact = current.isPlatform || riding;
#elif PAL3A
            bool riding = TryGetLastEnteredStandingPlatform(out var rider) && !rider.Platform.HasGroundHeightOverride;
            bool contact = riding || current.isPlatform && !TryGetNativeRoadDestination(current.point, layer, out _, out _);
#endif
            // A bank-to-deck tap has no rider yet. On the way back the hit is ordinary ground.
            if (contact)
            {
                var deck = riding ? rider.Platform : tappedPlatform;
                // At the end stones the deck overlaps walkable ground. Stay on
                // the direct bank route unless the tap actually crosses a gap.
                if (deck?.AppendTapWayPoints is { } append &&
                    !_tilemap.HasDirectWalkingRoute(layer, Transform.Position, current.point))
                    append(Transform.Position, current.point, _tapWayPoints);
            }
            if (current.isPlatform)
                tappedPlatform?.Carrier?.AppendBoardingApproach(_tilemap, Transform.Position, _tapWayPoints);
            if (contact ||
                !_tilemap.AppendStairRoute(layer, Transform.Position, current.point, _movementMaxYDifferential, _tapWayPoints))
            {
#if PAL3
                if (!contact)
                    Scene.SceneObjects.RotatingBridgeObject.AppendBankCrossing(layer, Transform.Position, current.point, _tapWayPoints);
#endif
                _tapWayPoints.Add(current.point);
            }
#if PAL3A
            _tapReplansLeft = contact ? 0 : MaxSurfaceReplans;
#endif
            StartTapPath(mode, -1);
            return true;
        }

#if PAL3A
        private bool TryReplanGroundTap(MovementMode mode)
        {
            _tapReplansLeft--;
            if (_tapPortal >= 0)
                return TryStartStairRoute(_tapGoal, mode);

            _tapWayPoints.Clear();
            if (!_tilemap.AppendStairRoute(_currentLayerIndex, Transform.Position, _tapGoal,
                _movementMaxYDifferential, _tapWayPoints))
                return false;
            StartTapPath(mode, -1);
            return true;
        }
#endif

        private bool TryStartStairRoute(Vector3 goal, MovementMode mode)
        {
            int layer = _currentLayerIndex;
            int other = 1 - layer;
            Vector3 start = Transform.Position;
            int index = _tilemap.FindPortal(layer, start, out var approach, out var landing);
            if (index < 0)
                return false;

            // Keep the paired exit as its own waypoint. The direction of a
            // click beyond a bend need not point through the stair itself.
            var points = _tapWayPoints ??= new List<Vector3>();
            points.Clear();
            if (!_tilemap.AppendStairRoute(layer, start, approach, _movementMaxYDifferential, points))
                return false;
            points.Add(landing);
            if (!_tilemap.AppendStairRoute(other, landing, goal, _movementMaxYDifferential, points))
                return false;

            _tapLanding = landing;
            StartTapPath(mode, index);
            return true;
        }

        private void StartTapPath(MovementMode mode, int portal)
        {
#if PAL3A
            _tapGoal = _tapWayPoints[^1];
            _tapSurfaceVersion = CurrentSurfaceVersion;
#endif
            SetupPath(_tapWayPoints, mode, EndOfPathActionType.Idle, ignoreObstacle: false, tapPortal: portal);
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
            float maxRadiansDelta,
            Vector3? facingDirection = null)
        {
            var result = MoveTowardsInternal(targetPosition, movementMode, ignoreObstacle: false, maxDistanceDelta,
                maxRadiansDelta, allowLayerChange: false, preserveFacing: facingDirection.HasValue);
            // A corrected step must not redirect a subsequent jump.
            if (result != MovementResult.Blocked && facingDirection is { } direction)
                FaceInput(direction, movementMode, maxRadiansDelta);
            return result;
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
            return MoveTowardsPositionWriteCore(targetPosition, movementMode, ignoreObstacle, maxDistanceDelta,
                maxRadiansDelta, allowLayerChange, navigationCheck, navigationHeight,
                nativeQueuedPathPositionWrite: false, onAcceptedPositionWrite: null, preserveFacing: preserveFacing);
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

#endif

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
            bool preserveFacing = false,
            bool crossingBank = false)
        {
            Vector3 currentPosition = Transform.Position;
#if PAL3A
            int layerBeforePositionStep = _currentLayerIndex;
#endif

            Vector2 currentXZPosition = new(currentPosition.x, currentPosition.z);
            Vector2 targetXZPosition = new(targetPosition.x, targetPosition.z);

            Vector2 goalXZPosition = Vector2.MoveTowards(currentXZPosition, targetXZPosition, maxDistanceDelta);

            float remainingDistance = Vector2.Distance(targetXZPosition, currentXZPosition);
            if (remainingDistance == 0f && ignoreObstacle && targetPosition.y != currentPosition.y && !_teamMovement)
            {
                float y = Mathf.MoveTowards(currentPosition.y, targetPosition.y, maxDistanceDelta);
                Transform.Position = new Vector3(currentPosition.x, y, currentPosition.z);
#if PAL3A
                onAcceptedPositionWrite?.Invoke();
                if (nativeQueuedPathPositionWrite)
                    GamePlay.NativeMainActorPoseState.Process.AcceptedAutoPositionStep(_actor.Id);
#endif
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
                        playerControlled: !_teamMovement && !HasScriptedMovement && navigationCheck == null,
                        pointerExit: _pointerExit))
                    return MovementResult.Blocked;
                newPosition = destination;
            }

            // A gate may close after a patrol, pursuit or return route was planned.
            // Trace the whole step, including cells skipped on a long frame.
            if (_actor.Info.Type == ActorType.CombatNpc &&
                (!allowLayerChange || _currentPath.EndOfPathAction == EndOfPathActionType.WaitAndReverse && !HasScriptedMovement) &&
                _tilemap.GetMonsterObstacles(_currentLayerIndex).Count > 0 &&
                !_tilemap.HasDirectMonsterRoute(_currentLayerIndex, currentPosition, newPosition, barriersOnly: true))
                return MovementResult.Blocked;

            if (_teamMovement)
            {
                if (!_tilemap.TryGetTile(newPosition, _currentLayerIndex, out NavTile teamTile) || !teamTile.IsWalkable())
                    return MovementResult.Blocked;
#if PAL3A
                // A scripted team path ignores ordinary contact. A bridge
                // may still close between planning and crossing this step.
                if (!_tilemap.CanTakeTeamStep(_currentLayerIndex, currentPosition, newPosition))
                    return MovementResult.Blocked;
#endif
            }

            // If actor is moving towards a collider, check if the new position is still inside the collider.
            // If yes, don't move the actor. This is to prevent the actor from moving through the collider
            // since we are not moving the rigidbody directly but instead moving the transform.
            if (navigationCheck == null && IsDuringCollision() && _actionController.GetRigidBody() is { isKinematic: false } &&
                FindBlockingEntity(currentPosition, newPosition) is { } blocker)
            {
                if (_tapPortal.HasValue)
                    _tapBlocker = blocker;
                // Ground taps end at any solid obstruction. A pointer approach
                // has its own interaction range and progress checks.
#if PAL3
                // Preserve the turn into a box before the push takes over.
                if (_tapPortal.HasValue && (IsWithinWaypointArrivalTolerance(currentPosition, targetPosition) ||
                    blocker.GetComponent<ActorController>() != null))
                    return MovementResult.Blocked;
#elif PAL3A
                if (_tapPortal.HasValue)
                    return MovementResult.Blocked;
#endif
                if (!preserveFacing)
                    RotateTowards(currentPosition, newPosition, movementMode, maxRadiansDelta);
#if PAL3
                if (_tapPortal.HasValue ||
                    IsPlayerTapPath && blocker.GetComponent<BoundsTriggerController>() is { StopsTapMovement: true })
                    return MovementResult.Blocked;
#endif
                return MovementResult.InProgress;
            }

            float newYPosition;
            bool canGotoPosition;
            if (navigationCheck != null)
            {
                canGotoPosition = false;
                newYPosition = currentPosition.y;
                if (navigationCheck(newPosition) && _tilemap.TryGetTile(newPosition, _currentLayerIndex, out var navigationTile))
                {
                    canGotoPosition = true;
                    newYPosition = navigationHeight != null ? navigationHeight(newPosition) :
                        navigationTile.GameBoxYPosition.ToUnityYPosition();
                }
            }
            else
                canGotoPosition = ResolveGroundStep(currentPosition, ref newPosition, allowLayerChange, ignoreObstacle,
                    maxDistanceDelta, out newYPosition, crossingBank);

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

#if PAL3A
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
#endif

            // Never consume a shortened step. Even the last fraction of a
            // ground tap can cross a trigger boundary on the destination floor.
            bool exact = _teamMovement || _tapPortal.HasValue || !allowLayerChange ||
                newPosition.x != goalXZPosition.x || newPosition.z != goalXZPosition.y;
            bool reached = exact
                ? newPosition.x == targetPosition.x && newPosition.z == targetPosition.z
                : IsWithinWaypointArrivalTolerance(actorTransform.Position, targetPosition);
            return reached ? MovementResult.Completed : MovementResult.InProgress;
        }

        internal void FaceInput(Vector3 direction, MovementMode movementMode, float maxRadiansDelta) =>
            RotateTowards(Vector3.zero, direction, movementMode, maxRadiansDelta);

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

        private bool IsPlayerTapPath => _actor.Info.Type == ActorType.MainActor && !_teamMovement && !HasScriptedMovement &&
            IsMovementInProgress() && _currentPath.EndOfPathAction == EndOfPathActionType.Idle;

        private static bool IsMovingIntoCollider(CapsuleCollider capsule, Collider obstacle, Vector3 step)
        {
            // A tilted prop or an offset walking pose can make contact before
            // the forward probe does. Test the actual shape one step ahead.
            var body = capsule.transform;
            var pose = obstacle.transform;
            if (!UnityEngine.Physics.ComputePenetration(capsule, body.position + step, body.rotation,
                obstacle, pose.position, pose.rotation, out Vector3 outward, out _))
                return false;

            // Preserve sliding along the face and stepping away from contact.
            float inward = -Vector3.Dot(step, outward);
            return inward > 0f && inward * inward > (step + inward * outward).sqrMagnitude;
        }

        private IGameEntity FindBlockingEntity(Vector3 currentPosition, Vector3 newPosition)
        {
            if (_actionController.GetCollider() is not { } capsuleCollider)
                return null;

            float centerY = _actionController.GetRendererBounds().center.y;
            Vector3 from = new(currentPosition.x, centerY, currentPosition.z);
            Vector3 to = new(newPosition.x, centerY, newPosition.z);
            Vector3 probe = to + (to - from).normalized * capsuleCollider.radius;
            IGameEntity blocker = null;
            bool tapPath = IsPlayerTapPath;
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
                if (_tapPortal.HasValue)
                {
                    if (blocked || (tapPath && !otherCollider.isTrigger && otherCollider is BoxCollider or CapsuleCollider &&
                        IsMovingIntoCollider(capsuleCollider, otherCollider, to - from)))
                        return entity;
                    continue;
                }
#if PAL3
                // A pushable must win over a simultaneous wall contact.
                if (tapPath)
                {
                    if (entity.GetComponent<BoundsTriggerController>() is { StopsTapMovement: true })
                    {
                        if (blocked || IsMovingIntoCollider(capsuleCollider, otherCollider, to - from))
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
        private bool TryGetNativeRoadDestination(Vector3 position, int layer, out bool passable, out float groundY,
            bool requireOwner = false)
        {
            passable = false;
            groundY = float.MinValue;
            var map = _tilemap.GroundOwners;
            if (map == null)
                return false;
            Vector2Int target = _tilemap.GetTilePosition(position, layer);
            if (!_tilemap.TryGetTile(target, layer, out NavTile tile) ||
                map.GetSurfacePassability(layer, target.x, target.y, tile.DistanceToNearestObstacle, requireOwner) is not bool open)
                return false;

            passable = open;
            groundY = map.GetMovementHeight(layer, target, tile);
            return true;
        }
#endif

        private bool HasIntermediateGround(Vector3 point) =>
            CanGotoPosition(Transform.Position, point, allowLayerChange: false, out _);

        private bool ResolveGroundStep(Vector3 current, ref Vector3 next, bool allowLayerChange,
            bool ignoreObstacle, float maxDistanceDelta, out float height, bool crossingBank)
        {
            // A queued pursuit or return step can outlive a floor change.
            // Recheck it from the feet, just like a player step. Scripted
            // and authored patrols retain their own ground handling.
            bool fieldMonster = _actor.Info.Type == ActorType.CombatNpc && !allowLayerChange;
            if (ignoreObstacle || _teamMovement || _isMovingBackwards || HasScriptedMovement ||
                _actor.Info.Type != ActorType.MainActor && !fieldMonster)
                return CanGotoPosition(current, next, allowLayerChange, out height, crossingBank);

            // The 18-unit step cap is larger than a 12-unit cell. A slow
            // frame can skip a one-cell stair or wall completely.
            int layer = _currentLayerIndex;
            var delta = _tilemap.GetTilePosition(next, layer) - _tilemap.GetTilePosition(current, layer);
            bool stairs = allowLayerChange && _pointerMovementOwner == null && _tilemap.GetLayerCount() == 2;
            bool directional = stairs && !_tapPortal.HasValue && !IsNearOrOnTopOfPlatform();
            if (directional && TryCrossStair(current, next - current, ref next, out height))
                return true;

            if (stairs && _tapPortal >= 0 && _currentPath.GetCurrentWayPoint() == _tapLanding)
            {
                // Transfer only at the selected entrance, before probing the
                // gap between floors as if it were ordinary ground.
                if (IsNearOrOnTopOfPlatform())
                {
                    height = current.y;
                    return false;
                }
                return TryCrossStair(current, _tapLanding - current, ref next, out height);
            }
            if (delta != Vector2Int.zero && (maxDistanceDelta <= MaxGroundStep || delta.sqrMagnitude <= 2) &&
                TryTakeNarrowStep(current, ref next, layer, out height))
                return true;

            // Normal single-cell steps need no trace. Check each crossed
            // edge on longer steps as well as total rise from the feet.
            if (delta.sqrMagnitude <= 1)
            {
                if (!CanGotoPosition(current, next, false, out height, crossingBank) ||
                    MathF.Abs(height - current.y) > _movementMaxYDifferential)
                    return false;
            }
            else
            {
                var trace = _tilemap.TraceTiles(layer, current, next);
                Vector3 previous = current;
                while (true)
                {
                    var from = trace.Cell;
                    trace.Advance(out var corner);
                    bool last = trace.Cell == trace.Target;
                    Vector3 point = last ? next : Vector3.Lerp(current, next, trace.Midpoint);
                    if (!CanGotoPosition(current, point, false, out height, crossingBank) ||
                        MathF.Abs(height - previous.y) > _movementMaxYDifferential)
                        return false;
                    // A long stride can reach a narrow vertex after an open
                    // one. Test the actual edge just as the route planner does.
                    // The two side cells use the same bank margin as the step
                    // itself. Height limits and missing ground still block it.
                    if (corner is { } sides &&
                        (!CanGotoPosition(current, _tilemap.GetWorldPosition(sides.A, layer), false, out float a, crossingBank) ||
                         !CanGotoPosition(current, _tilemap.GetWorldPosition(sides.B, layer), false, out float b, crossingBank) ||
                         !Tilemap.CanCrossCorner(previous.y, height, a, b, _movementMaxYDifferential)) &&
                        !CanUseNarrowStep(layer, from, trace.Cell))
                        return false;
                    // Two legal rises can exceed the height limit in a single
                    // frame. Stop on the intermediate floor and continue next tick.
                    if (MathF.Abs(height - current.y) > _movementMaxYDifferential)
                    {
                        if (maxDistanceDelta > MaxGroundStep)
                            return false;
                        next = previous;
                        height = previous.y;
                        return true;
                    }
                    if (last)
                        break;

                    point.y = height;
                    previous = point;
                    // Only a normal input step may enter a stair mid-stride.
                    if (directional && maxDistanceDelta <= MaxGroundStep &&
                        TryCrossStair(point, next - current, ref next, out float exitY))
                    {
                        height = exitY;
                        return true;
                    }
                }
            }
            next.y = height;
            if (!directional)
                return true;
            var position = next;
            if (!TryCrossStair(position, next - current, ref next, out float landingY))
                return true;
            height = landingY;
            return true;
        }

        private bool CanUseNarrowStep(int layer, Vector2Int from, Vector2Int to) =>
            !IsNearOrOnTopOfPlatform() && _tilemap.IsNarrowStep(layer, from, to,
                _actor.Info.Type == ActorType.CombatNpc ? _tilemap.GetMonsterObstacles(layer) : null);

        private bool TryTakeNarrowStep(Vector3 current, ref Vector3 next, int layer, out float height)
        {
            height = current.y;
            Vector3 heading = next - current;
            heading.y = 0f;
            if (heading.x == 0f || heading.z == 0f)
                return false;

            var from = _tilemap.GetTilePosition(current, layer);
            var diagonal = new Vector2Int(-Math.Sign(heading.x), Math.Sign(heading.z));
            var target = from + diagonal;
            if (!CanUseNarrowStep(layer, from, target))
                return false;
            var end = _tilemap.GetWorldPosition(target, layer);
            if (MathF.Abs(end.y - current.y) > _movementMaxYDifferential)
                return false;

            // A stick or an off-centre tap need not land exactly on the
            // shared vertex. Follow the centre line through the vertex and
            // never leave the actor standing on either wall margin.
            var start = _tilemap.GetWorldPosition(from, layer);
            Vector3 axis = end - start;
            axis.y = 0f;
            axis.Normalize();
            if (Vector3.Dot(heading.normalized, axis) < .8f)
                return false;

            var vertex = (start + end) * .5f;
            vertex.y = current.y;
            end.y = current.y;
            float remaining = heading.magnitude - Vector3.Distance(current, vertex);
            const float inset = .0001f;
            if (remaining < -inset)
                next = Vector3.MoveTowards(current, vertex, heading.magnitude);
            else
                next = Vector3.MoveTowards(vertex, end, Mathf.Max(inset, remaining));
            var cell = _tilemap.GetTilePosition(next, layer);
            if (cell != from && cell != target)
                next = vertex + axis * inset;
            height = _tilemap.GetWorldPosition(_tilemap.GetTilePosition(next, layer), layer).y;
            next.y = height;
            return true;
        }

        private bool TryCrossStair(Vector3 position, Vector3 heading, ref Vector3 next, out float height)
        {
            height = 0;
            heading.y = 0f;
            if (!_tilemap.TryGetPortalLanding(_currentLayerIndex, position, heading.normalized, out Vector3 landing, _tapPortal))
                return false;

            SetNavLayer(1 - _currentLayerIndex);
            if (_tapPortal.HasValue)
                _tapPortal = -1;
            next = landing;
            height = landing.y;
            return true;
        }

        private bool CanGotoPosition(Vector3 currentPosition, Vector3 newPosition, bool allowLayerChange,
            out float newYPosition, bool crossingBank = false)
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
                    if (!platformInfo.Platform.CanStepOnDeck(currentPosition, newPosition, _currentLayerIndex, _tilemap))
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
                (crossingBank ? tileAtCurrentLayer.HasGround() : tileAtCurrentLayer.IsWalkable()))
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

        private bool IsLegacyPatrolPose(Vector3 position)
        {
            var info = _actor.Info;
            if (MathF.Abs(position.y - info.GameBoxYPosition.ToUnityYPosition()) > .01f ||
                _tilemap.TryGetTile(position, info.LayerIndex, out var original) && original.HasGround() &&
                MathF.Abs(position.y - original.GameBoxYPosition.ToUnityYPosition()) <= _movementMaxYDifferential)
                return false;

            var start = SpawnPosition;
            start.y = position.y;
            for (int i = 0; i < info.Path.NumberOfWaypoints; i++)
            {
                var end = info.Path.GameBoxWaypoints[i].ToUnityPosition();
                end.y = position.y;
                var segment = end - start;
                float length = segment.sqrMagnitude;
                float t = length == 0f ? 0f : Mathf.Clamp01(Vector3.Dot(position - start, segment) / length);
                if (IsWithinWaypointArrivalTolerance(position, start + segment * t))
                    return true;
                start = end;
            }
            return false;
        }

        internal Vector3 RestoreSavedPosition(Vector3 position)
        {
            // Old saves wrote the ungrounded SCN pose. Leave scripted moves,
            // including changes in height alone, exactly as they were saved.
            if (_legacyNpcHeight is float oldHeight && IsOnSpawnLayer &&
                position == new Vector3(SpawnPosition.x, oldHeight, SpawnPosition.z))
                return SpawnPosition;

#if PAL3
            if (_actor.Info.Type == ActorType.MainActor)
                return _tilemap.RestoreMainActorPosition(position, _currentLayerIndex,
                    isPlayer: _actor.Id == ServiceLocator.GetExisting<PlayerActorManager>()?.GetPlayerActorId());
#elif PAL3A
            if (_actor.Info.Type == ActorType.MainActor)
                return _tilemap.RestoreExitPosition(position, _currentLayerIndex);
#endif
            return RestoreMonsterPosition(position);
        }

        internal Vector3 RestoreMonsterPosition(Vector3 position)
        {
            var info = _actor.Info;
            int layer = _currentLayerIndex;
            if (info.Type != ActorType.CombatNpc || (uint)layer >= (uint)_tilemap.GetLayerCount() || HasScriptedMovement ||
                IsNearOrOnTopOfPlatform())
                return position;
#if PAL3A
            if (TryGetNativeRoadDestination(position, layer, out _, out _))
                return position;
#endif
            if (layer != _spawnLayer)
            {
                // Older saves may have advanced along the wrong layer's
                // patrol with the original (ungrounded) spawn height.
                if (layer == info.LayerIndex && IsLegacyPatrolPose(position) &&
                    _tilemap.IsMonsterTileWalkable(_tilemap.GetTilePosition(position, _spawnLayer), _spawnLayer) &&
                    _tilemap.TryGetTile(position, _spawnLayer, out var floor))
                {
                    SetNavLayer(_spawnLayer);
                    position.y = floor.GameBoxYPosition.ToUnityYPosition();
                }
                return position;
            }
            bool patrol = info.InitBehaviour == ActorBehaviourType.PathFollow;
            var cell = _tilemap.GetTilePosition(position, layer);
            bool blocked = _tilemap.IsMonsterBarrier(cell, layer);
            if (blocked || patrol && (!_tilemap.TryGetTile(cell, layer, out var tile) || !tile.HasGround()))
            {
                // A legacy turnaround may be just outside the walkway. If
                // this is an actual patrol endpoint, use the same correction
                // as the live route before considering a return to spawn.
                if (!blocked)
                {
                    for (int i = 0; i < info.Path.NumberOfWaypoints; i++)
                    {
                        var point = info.Path.GameBoxWaypoints[i].ToUnityPosition();
                        if (_tilemap.GetTilePosition(point, layer) != cell)
                            continue;
                        var bank = GroundPatrolPoint(point);
                        if (_tilemap.IsMonsterTileWalkable(_tilemap.GetTilePosition(bank, layer), layer))
                            return bank;
                    }
                }

                return SafeSpawnOrSavedPosition();
            }

            // Preserve a fixed patrol's authored bank before recovering a
            // legacy chase pose. Even a stationary guard can leave its post
            // in pursuit and be saved on the old one-cell wall margin.
            var ground = patrol ? GroundPatrolPoint(position) : position;
            if (ground.x != position.x || ground.z != position.z)
                return ground;
            if (_actor.FieldMonsterId != 0 && info.InitBehaviour != ActorBehaviourType.Hold &&
                _tilemap.TryGetTile(cell, layer, out var saved) && saved.DistanceToNearestObstacle == 1 &&
                saved.HasGround() && !_tilemap.IsMonsterTileWalkable(cell, layer))
            {
                var approach = new Queue<Vector3>();
                _tilemap.BuildPatrolApproach(layer, position, SpawnPosition, approach);
                return approach.Count > 0 ? approach.Peek() : SafeSpawnOrSavedPosition();
            }
            if (!patrol)
                return position;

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

            Vector3 SafeSpawnOrSavedPosition() =>
                _tilemap.IsMonsterTileWalkable(_tilemap.GetTilePosition(SpawnPosition, layer), layer)
                    ? GroundPatrolPoint(SpawnPosition) : position;
        }

        // Monster patrols follow the ground, including after reversing.
        // M11/2 stores summit heights on the lower track. At an exact XZ
        // match those would otherwise become vertical scripted moves.
        private Vector3 GroundPatrolPoint(Vector3 point)
        {
            if (_actor.Info.Type != ActorType.CombatNpc ||
                !_tilemap.TryGetTile(point, _currentLayerIndex, out var floor))
                return point;

            if (floor.IsWalkable())
                point.y = floor.GameBoxYPosition.ToUnityYPosition();
            else if (_actor.Info.InitBehaviour == ActorBehaviourType.PathFollow &&
                floor.DistanceToNearestObstacle <= 1 && !floor.IsObstacle && floor.FloorType != FloorType.Jumpable)
            {
                // Some patrols end in the wall margin or one cell beyond it.
                // Correct only onto a nearby bank connected to this route.
                var origin = _tilemap.GetTilePosition(point, _currentLayerIndex);
                int best = 5;
                for (int i = 0; i < _actor.Info.Path.NumberOfWaypoints; i++)
                {
                    var anchor = _actor.Info.Path.GameBoxWaypoints[i].ToUnityPosition();
                    if (!_tilemap.TryGetTile(anchor, _currentLayerIndex, out var start) || !start.IsWalkable())
                        continue;

                    anchor.y = start.GameBoxYPosition.ToUnityYPosition();
                    for (int y = -2; y <= 2; y++)
                    {
                        for (int x = -2; x <= 2; x++)
                        {
                            int distance = x * x + y * y;
                            var cell = origin + new Vector2Int(x, y);
                            if (distance >= best || !_tilemap.IsMonsterTileWalkable(cell, _currentLayerIndex))
                                continue;
                            var bank = _tilemap.GetWorldPosition(cell, _currentLayerIndex);
                            if (MathF.Abs(bank.y - start.GameBoxYPosition.ToUnityYPosition()) > _movementMaxYDifferential ||
                                !_tilemap.HasDirectMonsterRoute(_currentLayerIndex, anchor, bank))
                                continue;
                            point = bank;
                            best = distance;
                        }
                    }
                }
            }
            return point;
        }

        public void SetupPath(IEnumerable<Vector3> wayPoints,
            MovementMode movementMode,
            EndOfPathActionType endOfPathAction,
            bool ignoreObstacle,
            string specialAction = null,
            int? tapPortal = null)
        {
            PathVersion++;
            _slideSpeed = null;
            _tapBlocker = null;
#if PAL3A
            _tapBlocked = false;
#endif
            _tapPortal = tapPortal;
            _patrolApproach?.Clear();
            _retryPatrolAt = 0f;
            _isMovingBackwards = false;
            _currentPath.SetPath(wayPoints, movementMode, endOfPathAction, ignoreObstacle);
            SkipReachedLeadingWayPoints();
            PerformMovementAction(movementMode, specialAction);
        }

        internal int StartSlide(Vector3[] waypoints, float speed)
        {
            CancelMovement();
            SetupPath(waypoints, MovementMode.Run, EndOfPathActionType.Idle, ignoreObstacle: true);
            _slideSpeed = speed;
            return PathVersion;
        }

        internal void StopSlide(int version)
        {
            if (version != PathVersion || !_slideSpeed.HasValue)
                return;
            CancelMovement();
            if (_actor.IsActive)
                _actionController.PerformAction(_actor.GetIdleAction());
        }

        internal void StartAuthoredPatrol()
        {
            bool monster = _actor.Info.Type == ActorType.CombatNpc;
            // Idle monsters may be asked to resume every frame. Remember an
            // empty static route only until the layer's NAV array is replaced.
            if (monster && ((uint)_currentLayerIndex >= (uint)_tilemap.GetLayerCount() ||
                ReferenceEquals(_unusablePatrolFloor, _tilemap.GetLayer(_currentLayerIndex).Tiles)))
                return;

            var path = _actor.Info.Path;
            var waypoints = new Vector3[path.NumberOfWaypoints];
            int count = 0;
            for (int i = 0; i < path.NumberOfWaypoints; i++)
            {
                var point = path.GameBoxWaypoints[i].ToUnityPosition();
                if (monster)
                {
                    point = GroundPatrolPoint(point);
                    if (!_tilemap.TryGetTile(point, _currentLayerIndex, out var floor) || !floor.IsWalkable())
                        continue;
                }
                waypoints[count++] = point;
            }
            if (count == 0)
            {
                _unusablePatrolFloor = _tilemap.GetLayer(_currentLayerIndex).Tiles;
                return;
            }
            if (count != waypoints.Length)
                Array.Resize(ref waypoints, count);

            SetupPath(waypoints, MovementMode.Walk, EndOfPathActionType.WaitAndReverse, ignoreObstacle: !monster);
        }

        internal bool IsFollowingAuthoredPatrol => IsMovementInProgress() &&
            _currentPath.EndOfPathAction == EndOfPathActionType.WaitAndReverse;

        internal bool HasPatrolMomentum => IsFollowingAuthoredPatrol && _retryPatrolAt == 0f;

        // Replan each segment, including after a reversal or a load. Keep
        // detours separate from the authored list so the next pass can
        // react to a newly opened or closed mechanism.
        private void AdvanceMonsterPatrol(float distance, float rotation)
        {
            if (Time.time < _retryPatrolAt || IsMonsterPatrolSuspended)
                return;
            if (_retryPatrolAt == 0f && _actionController.IsCurrentActionIdleAction())
                PerformMovementAction(_currentPath.MovementMode);

            int layer = _currentLayerIndex;
            var target = _currentPath.GetCurrentWayPoint();
            if (_patrolApproach == null || _patrolApproach.Count == 0)
            {
                _tilemap.BuildPatrolApproach(layer, Transform.Position, target, _patrolApproach ??= new Queue<Vector3>());
                if (_retryPatrolAt > 0f && _patrolApproach.Count > 0)
                {
                    _retryPatrolAt = 0f;
                    PerformMovementAction(_currentPath.MovementMode);
                }
            }

            var result = MovementResult.Blocked;
            if (_patrolApproach.Count > 0)
            {
                var next = _patrolApproach.Peek();
                // Only the step out of a saved wall margin may ignore its invalid origin.
                bool leaveMargin = _tilemap.CanLeavePatrolMargin(layer, Transform.Position, next);
                result = MoveTowardsInternal(next, _currentPath.MovementMode, leaveMargin, distance, rotation, allowLayerChange: false);
            }
            if (result == MovementResult.Blocked)
            {
                _patrolApproach.Clear();
                _retryPatrolAt = Time.time + 1f;
                _actionController.PerformAction(_actor.GetIdleAction());
                return;
            }

            if (result == MovementResult.Completed)
                _patrolApproach.Dequeue();
            if (_patrolApproach.Count == 0 && !_currentPath.MoveToNextWayPoint())
                ReachingToEndOfPath();
        }

        internal void RestorePatrolProgress()
        {
            if (_currentPath.EndOfPathAction != EndOfPathActionType.WaitAndReverse ||
                _currentLayerIndex != _spawnLayer)
                return;

            _currentPath.ResumePatrol(Transform.Position, Transform.Forward, WaypointArrivalTolerance);
            _patrolApproach?.Clear();
            SkipReachedLeadingWayPoints();
        }

        private void SkipReachedLeadingWayPoints()
        {
            if (_teamMovement)
                return;
            Vector3 currentPosition = Transform.Position;
            while (_currentPath.HasNextWayPoint())
            {
                // Keep the same arrival rule when skipping leading tap points.
                var point = _currentPath.GetCurrentWayPoint();
                bool reached = _tapPortal.HasValue
                    ? currentPosition.x == point.x && currentPosition.z == point.z
                    : ShouldSkipLeadingWayPoint(currentPosition, point);
                if (!reached)
                    break;
                _currentPath.MoveToNextWayPoint();
            }
        }

        private void ReachingToEndOfPath(bool reachedDestination = true)
        {
            if (!reachedDestination && _slideSpeed.HasValue)
                PathVersion++;
            _slideSpeed = null;
#if PAL3A
            _tapBlocked = !reachedDestination && _tapPortal.HasValue;
#endif
            _tapPortal = null;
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
            yield return CoroutineYieldInstruction.WaitUntil(() => cancellationToken.IsCancellationRequested ||
                !IsMovementOnHold && !IsMonsterPatrolSuspended);
            if (!cancellationToken.IsCancellationRequested)
            {
                _isWaitingToResumePath = false;
                SetupPath(waypoints, movementMode, EndOfPathActionType.WaitAndReverse,
                    ignoreObstacle: _actor.Info.Type != ActorType.CombatNpc);
            }
        }

        public IEnumerator MoveDirectlyToAsync(Vector3 position, MovementMode movementMode, bool ignoreObstacle)
        {
            return MoveDirectlyAsync(position, movementMode, ignoreObstacle, crossingBank: false);
        }

        // The tower carrier stops against the bank's one-cell NAV margin.
        // Cross that margin only on a scripted exit to a walkable destination.
        // Keep testing empty cells, height changes, gates and lifted platforms.
        internal IEnumerator MoveOffCarrierAsync(Vector3 position)
        {
            bool crossingBank = _tilemap.TryGetTile(position, _currentLayerIndex, out var bank) && bank.IsWalkable();
            return MoveDirectlyAsync(position, MovementMode.Walk, ignoreObstacle: false, crossingBank);
        }

        private IEnumerator MoveDirectlyAsync(Vector3 position, MovementMode movementMode, bool ignoreObstacle,
            bool crossingBank)
        {
#if PAL3A
            return MoveDirectlyWithPositionWriteAsync(position, movementMode, ignoreObstacle,
                onAcceptedPositionWrite: null, onUnqualifiedCompletion: null, isCurrent: null, crossingBank: crossingBank);
#elif PAL3
            CancelMovement();
            CancellationToken cancellationToken = MovementToken;
            PerformMovementAction(movementMode);
            try
            {
                while (!cancellationToken.IsCancellationRequested)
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
                        allowLayerChange: true, navigationCheck: null, navigationHeight: null,
                        nativeQueuedPathPositionWrite: false, onAcceptedPositionWrite: null, crossingBank: crossingBank);
                    bool advanced = Transform.Position != currentPosition;

                    yield return null;

                    if (result != MovementResult.InProgress || !advanced)
                        break;
                }
            }
            finally
            {
                // Hiding a lift can dispose the approach before the next step. Only
                // restore idle if this movement still owns the actor's animation.
                if (!cancellationToken.IsCancellationRequested && _actor.IsActive &&
                    _actionController != null && _actionController.isActiveAndEnabled &&
                    !_actionController.IsPerformingScriptAction &&
                    string.Equals(_actionController.GetCurrentAction(), _actor.GetMovementAction(movementMode),
                        StringComparison.OrdinalIgnoreCase))
                    _actionController.PerformAction(_actor.GetIdleAction());
            }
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
            Func<bool> isCurrent, bool crossingBank = false)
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
                    onAcceptedPositionWrite: AcceptedPositionWrite, crossingBank: crossingBank);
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
            bool[] walkability = null,
            bool allowNearbyDestination = false)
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
                    walkability: walkability,
                    allowNearbyDestination: allowNearbyDestination);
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
            if (_actor.Id == command.ActorId && ResolveWorldPosition(command) is { } target)
                PlaceOnTile(target.Layer, target.Tile, tileCommand: false);
        }

        private (int Layer, Vector2Int Tile)? ResolveWorldPosition(ActorSetWorldPositionCommand command) =>
            ResolvePosition(default, new Vector3(command.XPosition, 0f, command.ZPosition));

        public void Execute(ActorSetTilePositionCommand command)
        {
            if (_actor.Id == command.ActorId && ResolveTilePosition(command) is { } target)
                PlaceOnTile(target.Layer, target.Tile, tileCommand: true);
        }

        private (int Layer, Vector2Int Tile)? ResolveTilePosition(ActorSetTilePositionCommand command) =>
            ResolvePosition(new Vector2Int(command.TileXPosition, command.TileYPosition));

        private (int Layer, Vector2Int Tile)? ResolvePosition(Vector2Int tile, Vector3? world = null)
        {
            int layer = _currentLayerIndex;
            if ((uint)layer >= (uint)_tilemap.GetLayerCount())
                return null;

            // A world point needs a separate projection for each grid. Tile
            // commands keep their explicit index on both floors.
            if (world.HasValue)
                tile = _tilemap.GetTilePosition(world.Value, layer);
            bool inside = _tilemap.TryGetTile(tile, layer, out var floor);
            // Use the original NAV distance even if a script changed the floor kind.
            if ((!inside || floor.DistanceToNearestObstacle == 0) && _tilemap.GetLayerCount() == 2)
            {
                int other = 1 - layer;
                var candidate = world.HasValue ? _tilemap.GetTilePosition(world.Value, other) : tile;
                if (_tilemap.TryGetTile(candidate, other, out var alternative) &&
                    (!inside || alternative.DistanceToNearestObstacle > 0))
                    return (other, candidate);
            }

            // Scripts may intentionally use tile indices outside NAV.
            return inside || !world.HasValue ? (layer, tile) : null;
        }

        private void ForgetFieldMovementAfterPlacement()
        {
            if (_actor.FieldMonsterId == 0)
                return;

            // Direct script placement does not enter scripted locomotion.
            // Retire the previous route before a pause can requeue it.
            ServiceLocator.GetExisting<PlayerGamePlayManager>()?.ForgetFieldMonster(_actor.Id);
            FieldVelocity = Vector3.zero;
            // SetNavLayer invalidates the return stairs only when the floor changes.
        }

        private void PlaceOnTile(int layer, Vector2Int tile, bool tileCommand)
        {
            CancelMovement();
            ForgetFieldMovementAfterPlacement();
            if (layer != _currentLayerIndex)
                SetNavLayer(layer);
            Transform.Position = _tilemap.GetWorldPosition(tile, layer);
            PlacementVersion++;

            // A room can restore the player's tile before the gameplay manager
            // binds the new actor. Only this controller knows the applied position.
            ServiceLocator.GetExisting<PlayerGamePlayManager>()?.OnActorPlaced(_actor.Id, Transform.Position, tileCommand);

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
                (MovementMode)command.Mode, EndOfPathActionType.Idle, MovementToken,
                walkability: walkability, allowNearbyDestination: true));
        }

#if PAL3A
        public void Execute(ActorWalkToUsingActionCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;
            BeginScriptedMovement();
            StartCoroutine(FindPathAndMoveToTilePositionAsync(new Vector2Int(command.TileXPosition, command.TileYPosition),
                movementMode: 0, EndOfPathActionType.Idle, MovementToken,
                specialAction: command.Action, allowNearbyDestination: true));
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
            // A layer index valid in another room may not exist on this map.
            // Reject it before changing movement, patrol or portal state.
            if (_actor.Id != command.ActorId || (uint)command.LayerIndex >= (uint)_tilemap.GetLayerCount())
                return;
            if (_currentLayerIndex != command.LayerIndex)
            {
                CancelTeamMovement();
                ForgetFieldMovementAfterPlacement();
                _actionController.StopFieldMonsterWalk(preservePlayback: IsMovementInProgress());
            }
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
                PlacementVersion++;

                _activeColliders.Clear();
                _activeStandingPlatforms.Clear();
            }
        }
    }
}
