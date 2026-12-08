// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System;
    using System.Collections;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.Primitives;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Renderer;
    using Engine.Services;
    using Scene;
    using Scene.SceneObjects;
    using Script.Waiter;

    using Quaternion = UnityEngine.Quaternion;
    using Vector3 = UnityEngine.Vector3;

    public partial class PlayerGamePlayManager :
        ICommandExecutor<ActorPerformClimbActionCommand>
    {
        public void Execute(ActorPerformClimbActionCommand command)
        {
            GameScene scene = _sceneManager.GetCurrentScene();
            SceneObject climbableSceneObject = scene.GetSceneObject(command.ObjectId);
            IGameEntity climbableEntity = climbableSceneObject.GetGameEntity();
            if (climbableEntity.IsNullOrDisposed())
            {
                EngineLogger.LogError($"Scene object not found or not activated yet: {command.ObjectId}");
                return;
            }

            Vector3 climbableObjectPosition = climbableEntity.Transform.Position;
            Vector3 climbableObjectFacing = new GameBoxVector3(0f, climbableSceneObject.ObjectInfo.GameBoxYRotation, 0f)
                .ToUnityQuaternion() * Vector3.forward;

            Vector3 lowerPosition = climbableObjectFacing.normalized * 0.5f + climbableObjectPosition;
            Vector3 lowerStandingPosition = climbableObjectFacing.normalized * 1.5f + climbableObjectPosition;
            Vector3 upperPosition = -climbableObjectFacing.normalized * 0.5f + climbableObjectPosition;
            Vector3 upperStandingPosition = -climbableObjectFacing.normalized * 1.5f + climbableObjectPosition;

            int currentPlayerLayer = _playerActorMovementController.GetCurrentLayerIndex();

            bool climbUp = (command.ClimbUp == 1);
            float climbableHeight = climbableEntity.GetComponentInChildren<StaticMeshRenderer>()
                                      .GetRendererBounds().max.y / 2f; // Half is enough for the animation

            Vector3 playerCurrentPosition = _playerActorGameEntity.Transform.Position;
            if (command.ClimbUp == 1)
            {
                lowerPosition.y = playerCurrentPosition.y;
                lowerStandingPosition.y = playerCurrentPosition.y;
                upperPosition.y = playerCurrentPosition.y + climbableHeight;
                upperStandingPosition.y = playerCurrentPosition.y + climbableHeight;
            }
            else
            {
                lowerPosition.y = playerCurrentPosition.y - climbableHeight;
                lowerStandingPosition.y = playerCurrentPosition.y - climbableHeight;
                upperPosition.y = playerCurrentPosition.y;
                upperStandingPosition.y = playerCurrentPosition.y;
            }

            WaitUntilCanceled waiter = new();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(waiter));

            bool climbAnimationOnly = command.ClimbUp != -1;
            IEnumerator routine = PlayerActorMoveToClimbableObjectAndClimbAsync(climbableEntity,
                climbUp,
                climbAnimationOnly,
                climbableHeight,
                lowerPosition,
                lowerStandingPosition,
                upperPosition,
                upperStandingPosition,
                currentPlayerLayer,
                currentPlayerLayer,
                onFinished: null);
            Pal3.Instance.StartCoroutine(ReleaseScriptWaiterAsync());

            IEnumerator ReleaseScriptWaiterAsync()
            {
                try
                {
                    yield return routine;
                }
                finally
                {
                    // Release only this command's waiter, including cancellation;
                    // the public success callback must not run for a stale owner.
                    waiter.CancelWait();
                }
            }
        }

        private object _activeClimbCameraLease;

        private int AdvanceSpecialActionGeneration()
        {
            ReleaseClimbCameraLease();
            return ++_specialActionGeneration;
        }

        private void ReleaseClimbCameraLease(object lease = null)
        {
            if (_activeClimbCameraLease == null)
                return;

            if (lease != null && !ReferenceEquals(_activeClimbCameraLease, lease))
                return;

            object activeLease = _activeClimbCameraLease;
            _activeClimbCameraLease = null;
            _cameraManager.EndClimbCameraOrbitLease(activeLease);
        }

        public IEnumerator PlayerActorMoveToClimbableObjectAndClimbAsync(
            IGameEntity climbableGameEntity,
            bool climbUp,
            bool climbOnly,
            float climbableHeight,
            Vector3 lowerPosition,
            Vector3 lowerStandingPosition,
            Vector3 upperPosition,
            Vector3 upperStandingPosition,
            int lowerLayer,
            int upperLayer,
            Action onFinished = null,
            bool allowCameraOrbit = false)
        {
            GameScene ownerScene = _sceneManager.GetCurrentScene();
            var climbActor = _playerActor;
            var climbEntity = _playerActorGameEntity;
            var climbMovement = _playerActorMovementController;
            var climbAction = _playerActorActionController;
            int climbActorId = climbActor?.Id ?? -1;
            int interactionGeneration = _interactionGeneration;
            int queuedSpecialGeneration = _specialActionGeneration;
            bool HasSameOwner() => ownerScene != null &&
                interactionGeneration == _interactionGeneration &&
                ReferenceEquals(ownerScene, _sceneManager.GetCurrentScene()) &&
                ReferenceEquals(climbActor, _playerActor) && ReferenceEquals(climbEntity, _playerActorGameEntity) &&
                ReferenceEquals(climbMovement, _playerActorMovementController) &&
                ReferenceEquals(climbAction, _playerActorActionController) && !climbEntity.IsNullOrDisposed() &&
                !climbableGameEntity.IsNullOrDisposed();
            return RunClimbAsync();

            IEnumerator RunClimbAsync()
            {
                if (!HasSameOwner() || queuedSpecialGeneration != _specialActionGeneration)
                    yield break;
                int specialGeneration = AdvanceSpecialActionGeneration();
                bool IsCurrentClimb() => HasSameOwner() && specialGeneration == _specialActionGeneration;
                object climbCameraLease = null;
                if (allowCameraOrbit && IsCurrentClimb())
                {
                    climbCameraLease = _cameraManager.BeginClimbCameraOrbitLease(IsCurrentClimb);
                    _activeClimbCameraLease = climbCameraLease;
                }

                try
                {
#if PAL3A
                    yield return RunInteractionAsync(climbMovement
                        .MoveDirectlyToForNativeClimbAsync(climbUp ? lowerPosition : upperPosition, 0, true, isCurrent: IsCurrentClimb), () => !IsCurrentClimb());
#elif PAL3
                    yield return RunInteractionAsync(climbMovement
                        .MoveDirectlyToAsync(climbUp ? lowerPosition : upperPosition, 0, true), () => !IsCurrentClimb());
#endif
                    if (!IsCurrentClimb())
                        yield break;

                    climbAction.PerformAction(climbUp ? ActorActionType.Climb : ActorActionType.ClimbDown);
                    if (!IsCurrentClimb())
                        yield break;

                    Vector3 newPosition = new Vector3(lowerPosition.x, climbEntity.Transform.Position.y, lowerPosition.z);
                    float objectRotationY = climbableGameEntity.Transform.EulerAngles.y;
                    Quaternion newRotation = Quaternion.Euler(0f, objectRotationY + 180f, 0f);

                    climbEntity.Transform.SetPositionAndRotation(newPosition, newRotation);

                    if (climbUp)
                    {
                        float currentHeight = 0f;
                        while (currentHeight < climbableHeight)
                        {
                            if (!IsCurrentClimb())
                                yield break;
                            float deltaHeight = GameTimeProvider.Instance.DeltaTime * ActorConstants.PlayerActorClimbSpeed;
                            currentHeight += deltaHeight;
                            climbEntity.Transform.Position += new Vector3(0f, deltaHeight, 0f);
                            yield return null;
                            if (!IsCurrentClimb())
                                yield break;
                        }

                        if (!climbOnly)
                        {
                            climbMovement.SetNavLayer(upperLayer);
#if PAL3A
                            yield return RunInteractionAsync(climbMovement
                                .MoveDirectlyToForNativeClimbAsync(upperStandingPosition, MovementMode.Walk, ignoreObstacle: true, isCurrent: IsCurrentClimb), () => !IsCurrentClimb());
#elif PAL3
                            yield return RunInteractionAsync(climbMovement
                                .MoveDirectlyToAsync(upperStandingPosition, MovementMode.Walk, ignoreObstacle: true), () => !IsCurrentClimb());
#endif
                            if (!IsCurrentClimb())
                                yield break;
                            climbEntity.Transform.Position = upperStandingPosition;
#if PAL3A
                            // Native special7 finishes by copying its end then clearing
                            // logicalY. Script-only special8 has no such final write.
                            NativeMainActorPoseState.Process.SetLogicalY(climbActorId, 0f);
#endif
                        }
                    }
                    else
                    {
                        float currentHeight = climbableHeight;
                        while (currentHeight > 0f)
                        {
                            if (!IsCurrentClimb())
                                yield break;
                            float deltaHeight = GameTimeProvider.Instance.DeltaTime * ActorConstants.PlayerActorClimbSpeed;
                            currentHeight -= deltaHeight;
                            climbEntity.Transform.Position -= new Vector3(0f, deltaHeight, 0f);
                            yield return null;
                            if (!IsCurrentClimb())
                                yield break;
                        }

                        if (!climbOnly)
                        {
                            climbMovement.SetNavLayer(lowerLayer);
#if PAL3A
                            yield return RunInteractionAsync(climbMovement
                                .MoveDirectlyToForNativeClimbAsync(lowerStandingPosition, MovementMode.Walk, ignoreObstacle: true, isCurrent: IsCurrentClimb), () => !IsCurrentClimb());
#elif PAL3
                            yield return RunInteractionAsync(climbMovement
                                .MoveDirectlyToAsync(lowerStandingPosition, MovementMode.Walk, ignoreObstacle: true), () => !IsCurrentClimb());
#endif
                            if (!IsCurrentClimb())
                                yield break;
                            climbEntity.Transform.Position = lowerStandingPosition;
#if PAL3A
                            // Native special7 finishes by copying its end then clearing
                            // logicalY. Script-only special8 has no such final write.
                            NativeMainActorPoseState.Process.SetLogicalY(climbActorId, 0f);
#endif
                        }
                    }

                    if (IsCurrentClimb())
                        onFinished?.Invoke();
                }
                finally
                {
                    if (climbCameraLease != null)
                        ReleaseClimbCameraLease(climbCameraLease);
                }
            }
        }

    }
}