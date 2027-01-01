// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Camera
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using Actor;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Core.Utilities;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using Engine.Utilities;
    using GamePlay;
    using Input;
    using Rendering.Renderer;
    using Scene;
    using Script;
    using Script.Waiter;
    using State;
    using Settings;
    using UnityEngine;
    using UI;
    using UnityEngine.InputSystem;
    using UnityEngine.Rendering;
    using UI.Toolkit;
    using DisplayStyle = UnityEngine.UIElements.DisplayStyle;
    using VisualElement = UnityEngine.UIElements.VisualElement;
    using Length = UnityEngine.UIElements.Length;
    using Color = UnityEngine.Color;

    public sealed partial class CameraManager : IDisposable,
        ICommandExecutor<CameraSetTransformCommand>,
        ICommandExecutor<CameraInterpolateTransformCommand>,
        ICommandExecutor<CameraSetDefaultTransformCommand>,
        ICommandExecutor<CameraShakeEffectCommand>,
        ICommandExecutor<CameraOrbitCommand>,
        ICommandExecutor<CameraRotateCommand>,
        ICommandExecutor<CameraOrbitHorizontalCommand>,
        ICommandExecutor<CameraOrbitVerticalCommand>,
#if PAL3A
        ICommandExecutor<CameraSetHorizontalDirectionCommand>,
        ICommandExecutor<CameraResetHorizontalDirectionCommand>,
        ICommandExecutor<CameraMoveToLookAtPointCommand>,
        ICommandExecutor<CameraMoveToDefaultLookAtPointCommand>,
#endif
        ICommandExecutor<CameraFadeInCommand>,
        ICommandExecutor<CameraFadeInWhiteCommand>,
        ICommandExecutor<CameraFadeOutCommand>,
        ICommandExecutor<CameraFadeOutWhiteCommand>,
        ICommandExecutor<CameraPushCommand>,
        ICommandExecutor<CameraMoveCommand>,
        ICommandExecutor<CameraFollowPlayerCommand>,
        ICommandExecutor<CameraSetYawCommand>,
        ICommandExecutor<CameraFocusOnPositionCommand>,
        ICommandExecutor<CameraPushStateCommand>,
        ICommandExecutor<SceneRotateWorldCommand>,
        ICommandExecutor<SceneRotateWorldInverseCommand>,
        ICommandExecutor<CameraPopStateCommand>,
        ICommandExecutor<CameraFocusOnActorCommand>,
        ICommandExecutor<CameraFocusOnSceneObjectCommand>,
        ICommandExecutor<ScenePreLoadingNotification>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<CameraSetInitialStateOnNextSceneLoadCommand>,
        ICommandExecutor<CameraSetFieldOfViewCommand>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private readonly GameSettings _settings;

        private const float FADE_ANIMATION_DURATION = 3f;
        private const float SCENE_IN_DOOR_ROOM_FLOOR_HEIGHT = 1.6f;
        private const float CAMERA_DEFAULT_DISTANCE = 46f;
        private const float CAMERA_IN_DOOR_DISTANCE = 34f;
        private const float CAMERA_ROTATION_SPEED_PER_SECOND_KEYBOARD = 120f;
        private const float CAMERA_ROTATION_SPEED_PER_SECOND_MOUSE_SCROLL = 520f;
        // Touch delta is already a displacement. Preserve the original 60 Hz sensitivity.
        private const float CAMERA_ROTATION_DEGREES_PER_PIXEL = 10f / 60f;
        private const float CAMERA_SMOOTH_FOLLOW_TIME = 0.2f;
        private const float CAMERA_SMOOTH_FOLLOW_MAX_DISTANCE = 7f;

        private static readonly Quaternion[] DefaultCameraRotations =
        {
            UnityPrimitivesConvertor.ToUnityQuaternion(-30.37f, -52.65f, 0f),
            UnityPrimitivesConvertor.ToUnityQuaternion(-19.48f, 33.24f, 0f),
            UnityPrimitivesConvertor.ToUnityQuaternion(-19.48f, -33.24f, 0f),
            UnityPrimitivesConvertor.ToUnityQuaternion(-19.48f, 0f, 0f)
        };

        private readonly Camera _camera;
        private readonly ITransform _cameraTransform;
        private readonly VisualOverlay _sceneOverlay;
        private readonly VisualElement _curtainImage;
        private bool _isScreenFadedOut;

        internal bool IsScreenFadedOut => _isScreenFadedOut;

        // The fade command changes its logical flag before the animation runs.
        internal Color CurtainColor => _curtainImage.style.backgroundColor.value;

        internal bool IsCurtainOpaque => CurtainColor.a >= 1f;

        private readonly Stack<ScriptCameraState> _scriptStates = new();
        private int _sceneVersion;
        private int _manualViewDepth;

        private struct ScriptCameraState
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 LookAt;
            public Vector3 Offset;
            public Vector3? FixedPoint;
            public IGameEntity Target;
            public Vector2? Angles;
            public float FieldOfView;
            public float LookAtPointYOffset;
            public int SceneVersion;
            public int Option;
            public bool Follow;
            public bool UserRotation;
#if PAL3A
            public Vector3? HorizontalDirection;
            public bool RestoreDirection;
            public Vector3 LegacyConstraintPosition;
            public Vector3 LegacyPositionArgument;
            public bool LegacyPositionLocked;
#endif
        }

        private IGameEntity _lookAtGameEntity;
        private Vector3? _fixedLookAtPoint;
        private Vector2? _scriptAngles;
        private Vector3 _sceneRotation;
        private Pose _scriptPose;
        private int _rotatedRenderDepth;
        private WaitUntilCanceled _sceneRotationWaiter;
        private Vector3 _lastLookAtPoint = Vector3.zero;
        private Vector3 _cameraMoveVelocity = Vector3.zero;
        private Vector3 _actualPosition = Vector3.zero;
        private Vector3 _actualLookAtPoint = Vector3.zero;
        private bool _checkpointFocusPending;
        private Vector3 _cameraOffset = Vector3.zero;
        private float _lookAtPointYOffset;

#if PAL3A
        public Vector3? HorizontalDirectionConstraint
        {
            get; private set;
        }

        private bool _restoreLookDirectionAfterConstraint;
#endif
        private bool _freeToRotate;
        private bool _cameraFollowPlayer = true;
        private bool _shouldResetVelocity = false;
        private int _currentAppliedDefaultTransformOption = 0;

        private readonly PlayerInputActions _inputActions;
        private readonly InputManager _inputManager;
        private readonly Action _onCameraCut;
        private readonly SceneManager _sceneManager;
        private readonly GameStateManager _gameStateManager;
        private readonly PlayerActorManager _playerActorManager;

        private readonly TouchControlUIManager _touchControls;
        private readonly bool _isTouchEnabled;

        private sealed class ClimbCameraLease : IDisposable
        {
            private readonly CameraManager _camera;
            internal readonly Func<bool> IsOwnerCurrent;
            internal readonly IDisposable RideFocus;

            internal ClimbCameraLease(CameraManager camera, Func<bool> isOwnerCurrent, IDisposable rideFocus)
            {
                _camera = camera;
                IsOwnerCurrent = isOwnerCurrent;
                RideFocus = rideFocus;
            }

            public void Dispose() => _camera.EndClimbCameraOrbitLease(this);
        }

        private ClimbCameraLease _climbCameraLease;

        private int _cameraAnimationsInProgress;
        private Vector3? _cameraPositionBeforeShake;
        private readonly ScriptCameraMotionWaiter _scriptCameraMotionWaiter;
        private CancellationTokenSource _scriptCameraAnimationCts = new();
        private CancellationTokenSource _cameraFadeAnimationCts = new();
        private CancellationTokenSource _restFadeAnimation;
        private readonly ScriptManager _scripts;
        private PalScriptRunner _scriptFadeOwner;

#if PAL3
        private float? _sceneDefaultDistance;
#endif

        private Quaternion? _initRotationOnSceneLoad = null;
        private int? _initTransformOptionOnSceneLoad = null;

        private (ScnSceneInfo Scene, Quaternion Rotation, int TransformOption)? _lastOutdoorCamera;

        private sealed class ScriptCameraMotionWaiter : IScriptRunnerWaiter
        {
            private readonly CameraManager _cameraManager;

            public ScriptCameraMotionWaiter(CameraManager cameraManager)
            {
                _cameraManager = cameraManager;
            }

            public bool ShouldWait(float deltaTime = 0f)
            {
                return _cameraManager._cameraAnimationsInProgress > 0;
            }
        }

        public CameraManager(PlayerInputActions inputActions,
            SceneManager sceneManager,
            GameStateManager gameStateManager,
            PlayerActorManager playerActorManager,
            Camera mainCamera,
            ITransform cameraTransform,
            TouchControlUIManager touchControls,
            ScriptManager scripts = null,
            GameSettings settings = null,
            InputManager inputManager = null,
            Action onCameraCut = null)
        {
            _scriptCameraMotionWaiter = new ScriptCameraMotionWaiter(this);
            _scripts = scripts;
            _settings = settings;
            if (_scripts != null)
                _scripts.ServiceScriptsCanceled += ClearFadeForCanceledScripts;

            _inputActions = Requires.IsNotNull(inputActions, nameof(inputActions));
            _inputManager = inputManager;
            _onCameraCut = onCameraCut;
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _playerActorManager = Requires.IsNotNull(playerActorManager, nameof(playerActorManager));

            _camera = Requires.IsNotNull(mainCamera, nameof(mainCamera));
            _cameraTransform = Requires.IsNotNull(cameraTransform, nameof(cameraTransform));

            _camera.fieldOfView = HorizontalToVerticalFov(24.05f, 4f / 3f);

            _sceneOverlay = VisualOverlay.Create(mainCamera.transform, "Scene overlay", 0);
            _curtainImage = MenuPage.Box(_sceneOverlay.Root, default);
            _curtainImage.style.width = _curtainImage.style.height = Length.Percent(100);
            _curtainImage.style.backgroundColor = Color.clear;
            _sceneManager.OverworldBattleSuspensionChanged += OnOverworldBattleSuspensionChanged;

#if UNITY_EDITOR
            _isTouchEnabled = true;
#else
            _isTouchEnabled = UnityEngineUtility.IsHandheldDevice();
#endif

            _touchControls = Requires.IsNotNull(touchControls, nameof(touchControls));

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
            // Register before scene renderers so culling and URP see the same eye.
            RenderPipelineManager.beginCameraRendering += BeginRotatedView;
            RenderPipelineManager.endCameraRendering += EndRotatedView;
            RenderPipelineManager.endContextRendering += EndRotatedContext;
            SubscribeNativeCvdRenderClock();
        }

        public void Dispose()
        {
            _sceneManager.OverworldBattleSuspensionChanged -= OnOverworldBattleSuspensionChanged;
            _sceneOverlay.Close();
            ClearClimbCameraLease();
            RenderPipelineManager.beginCameraRendering -= BeginRotatedView;
            RenderPipelineManager.endCameraRendering -= EndRotatedView;
            RenderPipelineManager.endContextRendering -= EndRotatedContext;
            RestoreScriptPose();
            UnsubscribeNativeCvdRenderClock();
            _scriptCameraAnimationCts.Cancel();
            _scriptCameraAnimationCts.Dispose();
            _cameraFadeAnimationCts.Cancel();
            _cameraFadeAnimationCts.Dispose();
            ResetSceneRotation();

            if (_scripts != null)
                _scripts.ServiceScriptsCanceled -= ClearFadeForCanceledScripts;
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        internal IDisposable BeginClimbCameraOrbitLease(Func<bool> isOwnerCurrent, IDisposable rideFocus = null)
        {
            if (isOwnerCurrent == null || !isOwnerCurrent())
                return null;

            ClimbCameraLease lease = new(this, isOwnerCurrent, rideFocus);
            _climbCameraLease = lease;
            SyncClimbCameraOrbitInput();
            return lease;
        }

        internal void EndClimbCameraOrbitLease(object lease)
        {
            if (lease == null || !ReferenceEquals(_climbCameraLease, lease))
                return;

            ClearClimbCameraLease();
        }

        private void ClearClimbCameraLease()
        {
            _climbCameraLease = null;
            _inputManager?.SetClimbCameraOrbitRequested(false);
        }

        // A passenger can orbit the lift's own display point. A later camera
        // command owns the view even if it targets exactly the same position.
        private bool OwnsRideFocus => _mechanismFocus != null &&
            ReferenceEquals(_mechanismFocus, _climbCameraLease?.RideFocus);

        private bool CanCameraAllowClimbOrbit()
        {
            if (_inputManager == null ||
                _manualViewDepth != 0 ||
                !_cameraFollowPlayer ||
                _cameraAnimationsInProgress > 0 ||
                !_lookAtGameEntity.IsNullOrDisposed() ||
                (_fixedLookAtPoint.HasValue && !OwnsRideFocus) ||
                !_freeToRotate ||
                _gameStateManager.GetCurrentState() != GameState.Cutscene ||
                !_playerActorManager.IsPlayerInputEnabled() ||
                !_playerActorManager.IsPlayerActorControlEnabled() ||
                (_scripts != null && _scripts.GetNumberOfRunningScripts() > 0))
            {
                return false;
            }
#if PAL3A
            if (HorizontalDirectionConstraint.HasValue || _legacyPositionLocked)
            {
                return false;
            }
#endif
            return true;
        }

        private void SyncClimbCameraOrbitInput()
        {
            if (_climbCameraLease == null)
                return;

            if (!_climbCameraLease.IsOwnerCurrent())
            {
                ClearClimbCameraLease();
                return;
            }

            _inputManager?.SetClimbCameraOrbitRequested(CanCameraAllowClimbOrbit());
        }

        // LateUpdate synchronizes the owner and input map before either follow
        // path processes rotation. Reading the result must not request input again.
        private bool CanUseClimbCameraOrbit() => _climbCameraLease != null &&
            !_gameStateManager.IsDebugging && _inputManager?.IsClimbCameraOrbitMapEnabled == true;

        public void LateUpdate(float deltaTime)
        {
            SyncClimbCameraOrbitInput();
            // Present the archived spring position once before following the live target again.
            bool keepFocus = _checkpointFocusPending && !_shouldResetVelocity;
            _checkpointFocusPending = false;
            if (!keepFocus)
                UpdateCameraTransform(deltaTime);
            if (_sceneRotation == Vector3.zero)
                return;

            Quaternion rotation = Quaternion.AngleAxis(_sceneRotation.x, Vector3.right) *
                Quaternion.AngleAxis(-_sceneRotation.y, Vector3.up) *
                Quaternion.AngleAxis(-_sceneRotation.z, Vector3.forward);
            _camera.ResetWorldToCameraMatrix();
            _camera.worldToCameraMatrix *= Matrix4x4.Rotate(rotation);
        }

        private Vector3 GetEffectiveFollowOffset()
        {
            Vector3 followOffset = _cameraOffset;
#if PAL3A
            if (HorizontalDirectionConstraint.HasValue)
            {
                // The original replaces the normalized view direction's horizontal
                // components, then normalizes again. This slightly changes pitch.
                Vector3 direction = -_cameraOffset.normalized;
                direction.x = HorizontalDirectionConstraint.Value.x;
                direction.z = HorizontalDirectionConstraint.Value.z;
                followOffset = -direction.normalized * _cameraOffset.magnitude;
            }
#endif
            return followOffset;
        }

        private Vector3 GetFollowPosition(Vector3 lookAtPoint, Vector3 offset)
        {
#if PAL3A
            if (_legacyPositionLocked)
                return _legacyConstraintPosition;
#endif
            return lookAtPoint + offset;
        }

        private bool TryGetLivePlayerPosition(out Vector3 position)
        {
            IGameEntity player = _sceneManager.GetCurrentScene()?.GetActorGameEntity(_playerActorManager.GetPlayerActorId());
            if (!player.IsNullOrDisposed())
            {
                position = player.Transform.Position;
                return true;
            }

            if (_playerActorManager.LastKnownPosition.HasValue)
            {
                position = _playerActorManager.LastKnownPosition.Value;
                return true;
            }

            position = default;
            return false;
        }

        private bool CanSynchronizeOrdinaryPlayerFollow()
        {
            if (_manualViewDepth != 0 ||
                !_cameraFollowPlayer ||
                _cameraAnimationsInProgress > 0 ||
                !_lookAtGameEntity.IsNullOrDisposed() ||
                _fixedLookAtPoint.HasValue ||
                _cameraTransform == null ||
                _cameraTransform.IsNativeObjectDisposed)
            {
                return false;
            }

            return true;
        }

        internal void SynchronizeAfterGameplayResume()
        {
            if (_checkpointFocusPending || !CanSynchronizeOrdinaryPlayerFollow())
            {
                return;
            }

            if (!TryGetLivePlayerPosition(out Vector3 targetLookAtPoint))
            {
                _cameraMoveVelocity = Vector3.zero;
                _shouldResetVelocity = true;
                return;
            }

            SnapToPlayer(targetLookAtPoint);
        }

        private void SnapToPlayer(Vector3 targetLookAtPoint)
        {
            Vector3 targetPosition = GetFollowPosition(targetLookAtPoint, GetEffectiveFollowOffset());
            EndReturnPan();

            _cameraTransform.GetPositionAndRotation(out var previousPosition, out var previousRotation);
            _lastLookAtPoint = targetLookAtPoint;
            _actualLookAtPoint = targetLookAtPoint;
            _actualPosition = targetPosition;
            _cameraMoveVelocity = Vector3.zero;
            _shouldResetVelocity = false;
            _cameraTransform.Position = _actualPosition;

            Vector3 yOffset = new(0f, _lookAtPointYOffset, 0f);
            Vector3 lookAtTarget = _actualLookAtPoint + yOffset;
            bool shouldLookAt = !_freeToRotate;
#if PAL3A
            if (_restoreLookDirectionAfterConstraint)
            {
                shouldLookAt = true;
                _restoreLookDirectionAfterConstraint = false;
            }
            else if (HorizontalDirectionConstraint.HasValue || _legacyPositionLocked || IsNativeSpringActive)
            {
                shouldLookAt = true;
            }
#endif
            if (shouldLookAt && Vector3.SqrMagnitude(lookAtTarget - _actualPosition) > 0.000001f)
            {
                _cameraTransform.LookAt(lookAtTarget);
            }

            // A locked camera can turn in place when the player is teleported.
            NotifyCameraCut(previousPosition, previousRotation);
        }

        private void SetCutTransform(Vector3 position, Quaternion rotation)
        {
            _cameraTransform.GetPositionAndRotation(out var previousPosition, out var previousRotation);
            _cameraTransform.SetPositionAndRotation(position, rotation);
            NotifyCameraCut(previousPosition, previousRotation);
        }

        private void NotifyCameraCut(Vector3 previousPosition, Quaternion previousRotation)
        {
            // Opposite quaternion signs can describe the same camera orientation.
            _cameraTransform.GetPositionAndRotation(out var position, out var rotation);
            if (position != previousPosition || Quaternion.Angle(rotation, previousRotation) > 0f)
                _onCameraCut?.Invoke();
        }

        private void UpdateCameraTransform(float deltaTime)
        {
            if (!_cameraFollowPlayer)
            {
                _shouldResetVelocity = true;
                return;
            }

            if (_cameraAnimationsInProgress > 0)
                return;
            Vector3 followOffset = GetEffectiveFollowOffset();

            if (!_lookAtGameEntity.IsNullOrDisposed())
            {
                _lastLookAtPoint = _lookAtGameEntity.Transform.Position;
            }
            else if (_fixedLookAtPoint.HasValue)
            {
                _lastLookAtPoint = _fixedLookAtPoint.Value;
            }
            else if (TryGetLivePlayerPosition(out Vector3 playerPosition))
            {
                _lastLookAtPoint = playerPosition;
            }

            if (IsNativeSpringActive)
            {
                UpdateNativeSpring(deltaTime, _lastLookAtPoint, followOffset);
                return;
            }

            Vector3 yOffset = new(0f, _lookAtPointYOffset, 0f);
            Vector3 targetPosition = GetFollowPosition(_lastLookAtPoint, followOffset);
            Vector3 currentPosition = _cameraTransform.Position;

            Vector3 previousLookAtPoint = _lastLookAtPoint + (currentPosition - targetPosition);

            // A distant mechanism is a continuous pan, not a player teleport.
            bool snap = _shouldResetVelocity ||
                (_mechanismFocus == null && Vector3.Distance(targetPosition, currentPosition) > CAMERA_SMOOTH_FOLLOW_MAX_DISTANCE);
            var previousRotation = snap ? _cameraTransform.Rotation : default;
            if (snap)
            {
                _actualPosition = targetPosition;
                _actualLookAtPoint = _lastLookAtPoint;
                // A teleport also ends any velocity inherited from a return pan.
                _cameraMoveVelocity = Vector3.zero;
                _shouldResetVelocity = false;
            }
            else if (deltaTime > 0f && float.IsFinite(deltaTime))
            {
                _actualPosition = Vector3.SmoothDamp(currentPosition,
                    targetPosition, ref _cameraMoveVelocity, CAMERA_SMOOTH_FOLLOW_TIME,
                    Mathf.Infinity, deltaTime);
                _actualLookAtPoint = previousLookAtPoint + (_actualPosition - currentPosition);
            }
            else
            {
                _actualPosition = currentPosition;
                _actualLookAtPoint = previousLookAtPoint;
            }

            _cameraTransform.Position = _actualPosition;
            UpdateFollowRotation(deltaTime, yOffset);
            if (snap)
                NotifyCameraCut(currentPosition, previousRotation);
        }

        private void UpdateFollowRotation(float deltaTime, Vector3 yOffset)
        {
#if PAL3A
            if (_restoreLookDirectionAfterConstraint)
            {
                // Restore orientation after the unconstrained position is applied,
                // including free-rotation scenes with no camera input this frame.
                _cameraTransform.LookAt(_actualLookAtPoint + yOffset);
                _restoreLookDirectionAfterConstraint = false;
            }
#endif

            if (!_lookAtGameEntity.IsNullOrDisposed() ||
                (_fixedLookAtPoint.HasValue && (!OwnsRideFocus || !CanUseClimbCameraOrbit())))
                return;

            if (!_freeToRotate
#if PAL3A
                || HorizontalDirectionConstraint.HasValue || _legacyPositionLocked
#endif
                )
            {
                _cameraTransform.LookAt(_actualLookAtPoint + yOffset);
                return;
            }

            RotateCameraBasedOnUserInput(deltaTime);
        }

        private void RotateCameraBasedOnUserInput(float deltaTime)
        {
            bool isClimbCutsceneOrbit = false;
            InputAction rotateClockwise;
            InputAction rotateCounterClockwise;
            InputAction scroll;
            InputAction touch0Start;
            InputAction touch0Delta;
            InputAction touch1Start;
            InputAction touch1Delta;

            if (CanUseClimbCameraOrbit())
            {
                isClimbCutsceneOrbit = true;
                InputManager.CameraOrbitInputActions climbActions = _inputManager.ClimbCameraOrbitActions;
                rotateClockwise = climbActions.RotateClockwise;
                rotateCounterClockwise = climbActions.RotateCounterClockwise;
                scroll = climbActions.Scroll;
                touch0Start = climbActions.Touch0Start;
                touch0Delta = climbActions.Touch0Delta;
                touch1Start = climbActions.Touch1Start;
                touch1Delta = climbActions.Touch1Delta;
            }
            else
            {
                PlayerInputActions.GameplayActions gameplayActions = _inputActions.Gameplay;
                rotateClockwise = gameplayActions.RotateCameraClockwise;
                rotateCounterClockwise = gameplayActions.RotateCameraCounterClockwise;
                scroll = gameplayActions.OnScroll;
                touch0Start = gameplayActions.Touch0Start;
                touch0Delta = gameplayActions.Touch0Delta;
                touch1Start = gameplayActions.Touch1Start;
                touch1Delta = gameplayActions.Touch1Delta;
            }

            float sensitivity = _settings?.CameraRotationSpeed ?? 1f;
            deltaTime *= sensitivity;
            if (rotateClockwise.inProgress)
            {
                RotateToOrbitPoint(deltaTime * CAMERA_ROTATION_SPEED_PER_SECOND_KEYBOARD);
            }
            else if (rotateCounterClockwise.inProgress)
            {
                RotateToOrbitPoint(-deltaTime * CAMERA_ROTATION_SPEED_PER_SECOND_KEYBOARD);
            }

            float mouseScroll = scroll.ReadValue<float>();
            if (mouseScroll != 0)
            {
                float direction = mouseScroll > 0 ? 1 : -1;
                RotateToOrbitPoint(direction * deltaTime * CAMERA_ROTATION_SPEED_PER_SECOND_MOUSE_SCROLL);
            }

            if (!_isTouchEnabled || deltaTime <= 0f)
                return;

            float touch0DeltaValue = touch0Delta.ReadValue<float>();
            if (touch0DeltaValue != 0)
            {
                Vector2 startPosition = touch0Start.ReadValue<Vector2>();

                if (_touchControls.AllowsCameraDrag(startPosition, isClimbCutsceneOrbit))
                {
                    RotateToOrbitPoint(touch0DeltaValue * sensitivity * CAMERA_ROTATION_DEGREES_PER_PIXEL);
                }
            }

            float touch1DeltaValue = touch1Delta.ReadValue<float>();
            if (touch1DeltaValue != 0)
            {
                Vector2 startPosition = touch1Start.ReadValue<Vector2>();

                if (_touchControls.AllowsCameraDrag(startPosition, isClimbCutsceneOrbit))
                {
                    RotateToOrbitPoint(touch1DeltaValue * sensitivity * CAMERA_ROTATION_DEGREES_PER_PIXEL);
                }
            }
        }

        private void RotateToOrbitPoint(float yaw)
        {
            Vector3 yOffset = new Vector3(0f, _lookAtPointYOffset, 0f);
            _scriptAngles = null;
            _cameraOffset = Quaternion.AngleAxis(yaw, Vector3.up) * _cameraOffset;
            _cameraTransform.Position = _actualLookAtPoint + _cameraOffset;
            _cameraTransform.LookAt(_actualLookAtPoint + yOffset);
#if PAL3A
            if (_legacyPositionLocked)
            {
                _scriptAngles = GetScriptAngles();
                ApplyLegacyPositionLock(_actualLookAtPoint + yOffset);
            }
#endif
        }

        internal static float HorizontalToVerticalFov(float horizontalFov, float aspect)
        {
            const float rad2Deg = 57.29578f;
            const float deg2Rad = 0.017453292f;
            return rad2Deg * 2 * MathF.Atan(MathF.Tan((horizontalFov * deg2Rad) / 2f) / aspect);
        }

        private IEnumerator ShakeAsync(float duration, float amplitude, CancellationToken cancellationToken)
        {
            _cameraAnimationsInProgress++;
            _cameraPositionBeforeShake = _cameraTransform.Position;
            try
            {
                yield return _cameraTransform.ShakeAsync(duration,
                    amplitude / 5f,
                    amplitude,  // More amplitude on y-axis
                    amplitude / 5f,
                    cancellationToken);
            }
            finally
            {
                if (!cancellationToken.IsCancellationRequested)
                    _cameraPositionBeforeShake = null;
                _cameraAnimationsInProgress--;
            }
        }

        private IEnumerator AnimateCameraPositionAsync(Vector3 position, float duration, AnimationCurveType curveType,
            bool moveLookAtPoint, CancellationToken cancellationToken, Action onFinished = null)
        {
            _cameraAnimationsInProgress++;
            try
            {
                Vector3 startPosition = _cameraTransform.Position;
                Vector3 startLookAtPoint = _lastLookAtPoint;
                IEnumerator motion = _cameraTransform.MoveAsync(position, duration, curveType, cancellationToken);
                while (!cancellationToken.IsCancellationRequested && !_cameraTransform.IsNativeObjectDisposed &&
                       motion.MoveNext())
                {
                    Vector3 currentPosition = _cameraTransform.Position;
                    if (duration <= 0f && currentPosition != startPosition)
                        _onCameraCut?.Invoke();
                    if (moveLookAtPoint)
                        _lastLookAtPoint = startLookAtPoint + (currentPosition - startPosition);
                    _cameraOffset = currentPosition - _lastLookAtPoint;
                    yield return motion.Current;
                }
            }
            finally
            {
                _cameraAnimationsInProgress--;
                onFinished?.Invoke();
            }
        }

        private Vector2 GetScriptAngles()
        {
            if (_scriptAngles.HasValue)
                return _scriptAngles.Value;

            Vector3 direction = _cameraTransform.Forward;
            return new Vector2(Mathf.Atan2(-direction.x, -direction.z) * Mathf.Rad2Deg,
                Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg);
        }

        private void ApplyScriptAngles(Vector2 angles, float distance, bool orbit, bool instant = false)
        {
            var previousRotation = instant ? _cameraTransform.Rotation : default;
            Quaternion rotation = UnityPrimitivesConvertor.ToUnityQuaternion(angles.y, angles.x, 0f);
            Vector3 previousPosition = _cameraTransform.Position;
            Vector3 position = previousPosition;
            if (orbit)
                position = _lastLookAtPoint - (rotation * Vector3.forward) * distance;

            _cameraTransform.SetPositionAndRotation(position, rotation);
            _scriptAngles = angles;
            if (!orbit)
                _lastLookAtPoint = position + (rotation * Vector3.forward) * distance;
            _cameraOffset = position - _lastLookAtPoint;
#if PAL3A
            if (orbit)
                ApplyLegacyPositionLock(_lastLookAtPoint);
#endif
            if (instant)
                NotifyCameraCut(previousPosition, previousRotation);
        }

        private IEnumerator AnimateScriptAngles(Vector2 target, float? distance, bool orbit,
            float duration, int curveType, CancellationToken token)
        {
            _cameraAnimationsInProgress++;
            try
            {
                Vector2 start = GetScriptAngles();
                float startDistance = _cameraOffset.magnitude;
                float endDistance = distance ?? startDistance;
                float elapsed = 0f;
                while (elapsed < duration && !token.IsCancellationRequested)
                {
                    if (GameTimeProvider.Instance.IsPaused)
                    {
                        yield return null;
                        continue;
                    }

                    float fraction = Mathf.Clamp01(elapsed / duration);
                    float progress = curveType == 1 ? 0.5f * (1f - Mathf.Cos(fraction * Mathf.PI)) : fraction;
                    ApplyScriptAngles(Vector2.LerpUnclamped(start, target, progress),
                        Mathf.LerpUnclamped(startDistance, endDistance, progress), orbit);
                    yield return null;
                    elapsed += GameTimeProvider.Instance.DeltaTime;
                }

                if (!token.IsCancellationRequested)
                    ApplyScriptAngles(target, endDistance, orbit, instant: duration <= 0f);
            }
            finally
            {
                _cameraAnimationsInProgress--;
            }
        }

        private void StartScriptAngleAnimation(float yaw, float pitch, float duration, int curveType,
            bool synchronous, bool orbit, float? distance = null)
        {
            CancellationToken token = StartScriptCameraMotion(synchronous);
            Pal3.Instance.StartCoroutine(AnimateScriptAngles(new Vector2(yaw, pitch), distance, orbit,
                duration, curveType, token));
        }

        public IEnumerator PushAsync(float distance,
            float duration,
            AnimationCurveType curveType,
            Action onFinished = null,
            CancellationToken cancellationToken = default)
        {
            return AnimateDistanceAsync(distance, duration, curveType, cancellationToken, onFinished);
        }

        private IEnumerator AnimateDistanceAsync(float distance, float duration, AnimationCurveType curveType,
            CancellationToken token, Action onFinished)
        {
            _cameraAnimationsInProgress++;
            try
            {
                Vector2 angles = GetScriptAngles();
                yield return CoreAnimation.EnumerateValueAsync(_cameraOffset.magnitude, distance, duration, curveType,
                    value => ApplyScriptAngles(angles, value, orbit: true, instant: duration <= 0f), token);
            }
            finally
            {
                _cameraAnimationsInProgress--;
                onFinished?.Invoke();
            }
        }

        private void OnOverworldBattleSuspensionChanged(bool suspended)
        {
            // A script can fade out before combat and wait until after combat to fade back in.
            // Hide only the curtain so the script retains its fade state and timing.
            _curtainImage.style.display = suspended ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private IEnumerator FadeAsync(bool fadeIn,
            float duration,
            Color color,
            Action onFinished = null,
            CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                onFinished?.Invoke();
                yield break;
            }

            _curtainImage.style.backgroundColor = color;

            float from = 1f, to = 0f;
            if (!fadeIn)
            {
                from = 0f;
                to = 1f;
            }

            yield return CoreAnimation.EnumerateValueAsync(from, to, duration, AnimationCurveType.Linear,
                alpha =>
            {
                _curtainImage.style.backgroundColor = new Color(color.r, color.g, color.b, alpha);
            }, cancellationToken);

            if (!cancellationToken.IsCancellationRequested)
            {
                _curtainImage.style.backgroundColor = new Color(color.r, color.g, color.b, to);
            }

            onFinished?.Invoke();
        }

        public int GetCurrentAppliedDefaultTransformOption()
        {
            return _currentAppliedDefaultTransformOption;
        }

        // Scene overlays belong under the fade curtain and the dialogue UI.
        internal VisualElement SceneOverlay => _sceneOverlay.Root;

        internal bool TryProjectToScreen(Vector3 position, out Vector2 point)
        {
            Vector3 screen = _camera.WorldToScreenPoint(position);
            point = screen;
            return _camera.isActiveAndEnabled && screen.z >= _camera.nearClipPlane && screen.z <= _camera.farClipPlane;
        }

        internal Ray GetScreenPointRay(Vector2 point)
        {
            Ray ray = _camera.ScreenPointToRay(point);
            return _camera.orthographic ? ray : new Ray(_camera.GetViewPosition(), ray.direction);
        }

        private readonly Plane[] _interactionPlanes = new Plane[6];

        internal Plane[] GetInteractionFrustumPlanes()
        {
            GeometryUtility.CalculateFrustumPlanes(_camera, _interactionPlanes);
            return _interactionPlanes;
        }

        public ITransform GetCameraTransform()
        {
            return _cameraTransform;
        }

        private void ApplySceneSettings(ScnSceneInfo sceneInfo,
            int? initTransformOption = null, Quaternion? initRotation = null)
        {
#if PAL3
            _sceneDefaultDistance = ScenePatch.For(sceneInfo).CameraDistance;
#endif
            switch (sceneInfo.SceneType)
            {
                case SceneType.OutDoor:
                    _lookAtPointYOffset = 0;
                    _camera.nearClipPlane = 2f;
                    _camera.farClipPlane = 800f;
                    ApplyDefaultSettings(initTransformOption ?? 0, initRotation);
                    break;
                case SceneType.InDoor:
                    _lookAtPointYOffset = SCENE_IN_DOOR_ROOM_FLOOR_HEIGHT;
                    _camera.nearClipPlane = 1f;
                    _camera.farClipPlane = 500f;
                    ApplyDefaultSettings(initTransformOption ?? 1, initRotation);
                    break;
                case SceneType.Maze:
                    _lookAtPointYOffset = 0;
                    _camera.nearClipPlane = 2f;
                    _camera.farClipPlane = 800f;
                    ApplyDefaultSettings(initTransformOption ?? 0, initRotation);
                    break;
                default:
                    _lookAtPointYOffset = 0;
                    _camera.nearClipPlane = 1f;
                    _camera.farClipPlane = 500f;
                    ApplyDefaultSettings(initTransformOption ?? 0, initRotation);
                    break;
            }

            _shouldResetVelocity = true;
        }

        private void ApplyDefaultSettings(int transformOption, Quaternion? initRotation = null,
            float? distance = null, float? fieldOfView = null)
        {
            _scriptAngles = null;
            _currentAppliedDefaultTransformOption = transformOption;

            float cameraDistance;
            float cameraFov;

            switch (transformOption)
            {
                case 0:
                    _freeToRotate = true;
                    cameraFov = HorizontalToVerticalFov(26.0f, 4f / 3f);
                    cameraDistance = CAMERA_DEFAULT_DISTANCE;
#if PAL3
                    // Old M26 checkpoints store the previous default explicitly.
                    // Preserve any other distance supplied by a script or archive.
                    if (_sceneDefaultDistance.HasValue && (!distance.HasValue || Mathf.Approximately(distance.Value, CAMERA_DEFAULT_DISTANCE)))
                        distance = _sceneDefaultDistance;
#endif
                    break;
                case 1:
                    _freeToRotate = false;
                    cameraFov = HorizontalToVerticalFov(24.05f, 4f / 3f);
                    cameraDistance = CAMERA_IN_DOOR_DISTANCE;
                    break;
                case 2:
                    _freeToRotate = false;
                    cameraFov = HorizontalToVerticalFov(24.05f, 4f / 3f);
                    cameraDistance = CAMERA_IN_DOOR_DISTANCE;
                    break;
                case 3:
                    _freeToRotate = false;
                    cameraFov = HorizontalToVerticalFov(24.05f, 4f / 3f);
                    cameraDistance = CAMERA_IN_DOOR_DISTANCE;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(transformOption));
            }

            Quaternion cameraRotation = initRotation ?? DefaultCameraRotations[transformOption];

            SetCutFieldOfView(fieldOfView ?? cameraFov);

            Vector3 yOffset = new(0f, _lookAtPointYOffset, 0f);

            Vector3 cameraFacingDirection = (cameraRotation * Vector3.forward).normalized;
            Vector3 cameraPosition = _lastLookAtPoint - cameraFacingDirection * (distance ?? cameraDistance) + yOffset;

            SetCutTransform(cameraPosition, cameraRotation);
            _cameraOffset = cameraPosition - _lastLookAtPoint;
        }

        internal Action SetTeamTransitionDistance(float distance)
        {
            float previous = GetCheckpointDistance();
            SetTeamDistance(distance);
            return () => SetTeamDistance(previous);
        }

        private void SetTeamDistance(float distance)
        {
            _cameraTransform.GetPositionAndRotation(out var previousPosition, out var previousRotation);
            Vector3 offset = Vector3.up * _lookAtPointYOffset;
            _cameraOffset = (_cameraOffset - offset).normalized * distance + offset;
            _cameraTransform.Position = _lastLookAtPoint + _cameraOffset;
            _shouldResetVelocity = true;
#if PAL3A
            ApplyLegacyPositionLock(_lastLookAtPoint + offset);
#endif
            NotifyCameraCut(previousPosition, previousRotation);
        }

        internal Vector3? GetDepthOfFieldFocus(int? speakerId = null)
        {
            if (_manualViewDepth != 0)
                return null;

            // Shake offsets the displayed view without replacing its tracking target.
            bool following = _cameraFollowPlayer && (_cameraAnimationsInProgress == 0 || _cameraPositionBeforeShake.HasValue);
            if (_mechanismFocus != null || (IsNativeSpringActive && following))
                return _actualLookAtPoint;

            // Disabling follow retains the binding for later, but a detached
            // camera can now frame a different subject.
            if (_cameraFollowPlayer && !_lookAtGameEntity.IsNullOrDisposed())
            {
                Vector3 center = GetLockedModelCenter(_lookAtGameEntity);
                if (following)
                    return center;

                // A scripted rotation suspends tracking without clearing the
                // binding. Keep push/orbit focus only while the target is in view.
                Vector3 view = _camera.WorldToViewportPoint(center);
                if (view.z > _camera.nearClipPlane && view.z < _camera.farClipPlane && FrameMargin(view) > 0f)
                    return center;
            }
            if (_fixedLookAtPoint is { } point && (following || _lastLookAtPoint == point))
                return _lastLookAtPoint;

            // A script can move or orbit the camera without first disabling follow.
            Vector3 fallback = following ? _lastLookAtPoint + Vector3.up * .9f : _lastLookAtPoint;
            if (following && _gameStateManager.GetCurrentState() != GameState.Cutscene)
                return fallback;

            return GetCutsceneFocus(speakerId, following, fallback);
        }

        private static Vector3 GetLockedModelCenter(IGameEntity entity)
        {
            // The camera tracks the script origin. The model can be offset from it
            // and animated nodes can move even when the origin stays still.
            if (entity.GetComponent<CvdModelRenderer>() is { } cvd)
                return cvd.GetRendererBounds().center;
            if (entity.GetComponent<PolyModelRenderer>() is { } poly)
                return poly.GetRendererBounds().center;
            if (entity.GetComponent<ActorActionController>() is { isActiveAndEnabled: true, HasVisiblePose: true } actor)
                return actor.GetRendererBounds().center;
            return entity.Transform.Position;
        }

        private Vector3 GetCutsceneFocus(int? speakerId, bool following, Vector3 fallback)
        {
            // Script distance is an orbit pivot, not necessarily the subject's depth.
            // Keep that pivot intact for later commands and only adjust the lens.
            var scene = _sceneManager.GetCurrentScene();
            if (scene == null)
                return fallback;

            if (speakerId.HasValue && GetFramedActor(scene, scene.GetActor(speakerId.Value)) is { } speaker)
                return speaker.Center;

            // Climbing and ordinary interactions can enter Cutscene without
            // directing the camera away from the leader.
            if (following && GetFramedActor(scene, scene.GetActor(_playerActorManager.GetPlayerActorId())).HasValue)
                return fallback;

            // Use framing to rank candidates only. Blending an edge subject with
            // the orbit pivot can leave the focal plane in empty space.
            Vector3 subject = fallback;
            float bestScore = 0f;
            foreach (var (id, actor) in scene.GetAllActors())
            {
                if (id == speakerId || actor.Info.Type == ActorType.CombatNpc)
                    continue;

                if (GetFramedActor(scene, actor) is { } candidate && candidate.Score > bestScore)
                {
                    subject = candidate.Center;
                    bestScore = candidate.Score;
                }
            }

            return subject;
        }

        private (Vector3 Center, float Score)? GetFramedActor(GameScene scene, GameActor actor)
        {
            if (actor is not { IsActive: true })
                return default;

            var entity = scene.GetActorGameEntity(actor.Id);
            if (entity.IsNullOrDisposed() ||
                entity.GetComponent<ActorActionController>() is not { isActiveAndEnabled: true, HasVisiblePose: true } action)
                return default;

            Bounds bounds = action.GetRendererBounds();
            Vector3 view = _camera.WorldToViewportPoint(bounds.center);
            if (view.z <= _camera.nearClipPlane || view.z >= _camera.farClipPlane || bounds.size.y <= 0f)
                return default;

            float margin = FrameMargin(view);
            if (view.y < .5f)
            {
                // Clip the upper body before projection. The middle can remain
                // visible even when the head passes behind the near plane.
                Vector3 top = bounds.center + Vector3.up * bounds.extents.y;
                Vector3 head = _camera.WorldToViewportPoint(top);
                float depth = Mathf.Clamp(head.z, _camera.nearClipPlane, _camera.farClipPlane);
                if (depth != head.z)
                {
                    float t = (depth - view.z) / (head.z - view.z);
                    head = _camera.WorldToViewportPoint(Vector3.Lerp(bounds.center, top, t));
                }

                // Along a projected segment the nearest viewport edge changes
                // at the diagonals. Sample those crossings and both endpoints.
                float first = Mathf.InverseLerp(view.x - view.y, head.x - head.y, 0f);
                float second = Mathf.InverseLerp(view.x + view.y, head.x + head.y, 1f);
                margin = Mathf.Max(margin, FrameMargin(head));
                margin = Mathf.Max(margin, FrameMargin(Vector2.Lerp(view, head, first)));
                margin = Mathf.Max(margin, FrameMargin(Vector2.Lerp(view, head, second)));
            }
            if (margin <= 0f)
                return default;

            float coverage = Mathf.SmoothStep(0f, 1f, margin / .15f);
            return (bounds.center, coverage * margin * bounds.size.y / view.z);
        }

        private static float FrameMargin(Vector2 point) =>
            .5f - Mathf.Max(Mathf.Abs(point.x - .5f), Mathf.Abs(point.y - .5f));

        internal float GetCheckpointDistance() => (_cameraOffset - Vector3.up * _lookAtPointYOffset).magnitude;

        internal GameBoxVector3 CaptureCheckpointFocus()
        {
#if PAL3A
            // The constrained indoor view has a different sight-line length from the free orbit.
            if (_legacyPositionLocked || HorizontalDirectionConstraint.HasValue)
                return (_actualLookAtPoint + Vector3.up * _lookAtPointYOffset).ToGameBoxPosition();
#endif
            // The displayed focus can lag behind the actor while the camera follows.
            return (_cameraTransform.Position + _cameraTransform.Forward * GetCheckpointDistance()).ToGameBoxPosition();
        }

        internal void RestoreCheckpointFocus(GameBoxVector3? focus)
        {
            if (focus is not { } saved || _manualViewDepth != 0 ||
                !_lookAtGameEntity.IsNullOrDisposed() || _fixedLookAtPoint.HasValue)
                return;

            Vector3 target = saved.ToUnityPosition();
            _actualLookAtPoint = target - Vector3.up * _lookAtPointYOffset;
            _actualPosition = GetFollowPosition(_actualLookAtPoint, GetEffectiveFollowOffset());
            float followLimit = CAMERA_SMOOTH_FOLLOW_MAX_DISTANCE;
#if PAL3A
            if (_legacyPositionLocked)
            {
                // A fixed position leaves no movement for SmoothDamp to turn into a pan.
                followLimit = NativeSpringSnapDistance;
            }
#endif
            _cameraTransform.GetPositionAndRotation(out var previousPosition, out var previousRotation);
            _cameraTransform.Position = _actualPosition;
#if PAL3A
            if ((_legacyPositionLocked || HorizontalDirectionConstraint.HasValue) &&
                Vector3.SqrMagnitude(target - _actualPosition) > 0.000001f)
                _cameraTransform.LookAt(target);
#endif
            _cameraMoveVelocity = Vector3.zero;
            _shouldResetVelocity = false;
            // An autosave can land on the first frame of a long return pan.
            // Without its spring, ordinary follow treats the gap as a teleport.
            if (!IsNativeSpringActive && TryGetLivePlayerPosition(out Vector3 player) &&
                Vector3.Distance(_actualLookAtPoint, player) > followLimit)
                BindSpringPlayer(SpringMode.Returning);
            _checkpointFocusPending = true;
            NotifyCameraCut(previousPosition, previousRotation);
        }

        internal void RestoreCheckpointView(Vector3 playerPosition, Vector3 rotation, int transformOption,
            float? distance, float? fieldOfView)
        {
            CancelScriptCameraMotion();
            if (_cameraFollowPlayer)
                _lastLookAtPoint = playerPosition;

            ApplyDefaultSettings(transformOption, Quaternion.Euler(rotation), distance, fieldOfView);
            _shouldResetVelocity = true;
        }

        public float GetFieldOfView()
        {
            return _camera.fieldOfView;
        }

        public void Execute(CameraSetDefaultTransformCommand command)
        {
            CancelScriptCameraMotion();
            FocusOnPlayer();

            if (TryGetLivePlayerPosition(out Vector3 playerPosition))
            {
                _lastLookAtPoint = playerPosition;
            }

            ApplyDefaultSettings(command.Option);
            _cameraFollowPlayer = true;
        }

        public void Execute(CameraInterpolateTransformCommand command)
        {
            FocusOnPlayer();
            _cameraFollowPlayer = false;
            CancellationToken token = StartScriptCameraMotion(synchronous: true);
            Pal3.Instance.StartCoroutine(InterpolateTransform(command, token));
        }

        private IEnumerator InterpolateTransform(CameraInterpolateTransformCommand command, CancellationToken token)
        {
            _cameraAnimationsInProgress++;
            try
            {
                Vector3 start = _cameraTransform.Position;
                Quaternion previousRotation = _cameraTransform.Rotation;
                Vector3 end = new GameBoxVector3(command.GameBoxXPosition, command.GameBoxYPosition,
                    command.GameBoxZPosition).ToUnityPosition();
                Vector2 angles = GetScriptAngles();
                float distance = _cameraOffset.magnitude;
                float elapsed = 0;
                do
                {
                    if (command.Duration > 0 && GameTimeProvider.Instance.IsPaused)
                    {
                        yield return null;
                        continue;
                    }

                    float fraction = command.Duration > 0 ? Mathf.Clamp01(elapsed / command.Duration) : 1;
                    float t = .5f * (1 - Mathf.Cos(fraction * Mathf.PI));
                    _cameraTransform.Position = Vector3.LerpUnclamped(start, end, t);
                    ApplyScriptAngles(Vector2.LerpUnclamped(angles, new Vector2(command.Yaw, command.Pitch), t),
                        Mathf.LerpUnclamped(distance, command.Distance.ToUnityDistance(), t), orbit: false);
                    if (command.Duration <= 0f)
                        NotifyCameraCut(start, previousRotation);
                    if (fraction >= 1)
                        break;
                    yield return null;
                    elapsed += GameTimeProvider.Instance.DeltaTime;
                } while (!token.IsCancellationRequested);
            }
            finally
            {
                _cameraAnimationsInProgress--;
            }
        }

        public void Execute(CameraSetTransformCommand command)
        {
            CancelScriptCameraMotion();
            FocusOnPlayer();
            _scriptAngles = new Vector2(command.Yaw, command.Pitch);

            Vector3 cameraPosition = new GameBoxVector3(
                command.GameBoxXPosition,
                command.GameBoxYPosition,
                command.GameBoxZPosition).ToUnityPosition();
            Quaternion cameraRotation = UnityPrimitivesConvertor.ToUnityQuaternion(command.Pitch, command.Yaw, 0f);

            SetCutTransform(cameraPosition, cameraRotation);

            _lastLookAtPoint = cameraPosition +
                               _cameraTransform.Forward * command.GameBoxDistance.ToUnityDistance();
            _cameraOffset = cameraPosition - _lastLookAtPoint;

            if (_gameStateManager.GetCurrentState() != GameState.Gameplay)
            {
                _cameraFollowPlayer = false;
            }
        }

        public void Execute(CameraFollowPlayerCommand command)
        {
            CancelScriptCameraMotion();
            _cameraFollowPlayer = command.Follow != 0;
        }

        // A later lock (including a script targeting the same coordinates) owns
        // the view even if the previous mechanism's delayed release is still queued.
        private MechanismFocus _mechanismFocus;

        internal sealed class MechanismFocus : IDisposable
        {
            private readonly CameraManager _camera;

            internal MechanismFocus(CameraManager camera) => _camera = camera;

#if PAL3
            // Only a completed hold can start the return. Disposal alone also
            // runs when a scene, script or cancelled interaction takes over.
            internal void Complete()
            {
                if (ReferenceEquals(_camera._mechanismFocus, this))
                    _camera.BindSpringPlayer(SpringMode.Returning);
            }
#endif

            public void Dispose()
            {
                if (ReferenceEquals(_camera._mechanismFocus, this))
                    _camera.FocusOnPlayer();
            }
        }

        internal MechanismFocus BeginMechanismFocus(Vector3 point)
        {
            if (!_cameraFollowPlayer || _manualViewDepth != 0 || _cameraAnimationsInProgress > 0 ||
                !_lookAtGameEntity.IsNullOrDisposed() || (_fixedLookAtPoint.HasValue && _mechanismFocus == null))
                return null;

            _checkpointFocusPending = false;
            if (_shouldResetVelocity)
                SynchronizeAfterGameplayResume();
            EndReturnPan();
            _fixedLookAtPoint = point;
            _cameraMoveVelocity = Vector3.zero;
            _mechanismFocus = new MechanismFocus(this);
            return _mechanismFocus;
        }

        internal void ReturnToPlayer()
        {
            CancelScriptCameraMotion();
            FocusOnPlayer();
            _cameraFollowPlayer = true;
        }

        private void FocusOnPlayer()
        {
            _mechanismFocus = null;
            _lookAtGameEntity = null;
            _fixedLookAtPoint = null;
            _shouldResetVelocity = true;
        }

        private void CancelScriptCameraMotion(bool preserveMechanismFocus = false)
        {
            if (!preserveMechanismFocus)
            {
                _mechanismFocus?.Dispose();
                _springMode = SpringMode.Off;
            }
            _checkpointFocusPending = false;
            _scriptCameraAnimationCts.Cancel();
            _scriptCameraAnimationCts.Dispose();
            _scriptCameraAnimationCts = new CancellationTokenSource();

            if (_cameraPositionBeforeShake is { } position && !_cameraTransform.IsNativeObjectDisposed)
                _cameraTransform.Position = position;
            _cameraPositionBeforeShake = null;
        }

        private CancellationToken StartScriptCameraMotion(bool synchronous, bool preserveMechanismFocus = false)
        {
            // Native scripts share the controller's wait object when one motion replaces another.
            CancelScriptCameraMotion(preserveMechanismFocus);
            CancellationToken token = _scriptCameraAnimationCts.Token;
            if (synchronous)
            {
                Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_scriptCameraMotionWaiter));
            }
            return token;
        }

        private void FocusOnPoint(Vector3 point)
        {
            CancelScriptCameraMotion();
            _lookAtGameEntity = null;
            _fixedLookAtPoint = point;
            _lastLookAtPoint = point;
        }

        public void Execute(CameraFocusOnPositionCommand command)
        {
            FocusOnPoint(new GameBoxVector3(command.GameBoxXPosition, command.GameBoxYPosition,
                command.GameBoxZPosition).ToUnityPosition());
        }

        private ScriptCameraState CaptureScriptCameraState() => new ScriptCameraState
        {
            Position = _cameraPositionBeforeShake ?? _cameraTransform.Position,
            Rotation = _cameraTransform.Rotation,
            LookAt = _lastLookAtPoint,
            Offset = _cameraOffset,
            FixedPoint = _mechanismFocus == null ? _fixedLookAtPoint : null,
            Target = _lookAtGameEntity,
            Angles = _scriptAngles,
            FieldOfView = _camera.fieldOfView,
            LookAtPointYOffset = _lookAtPointYOffset,
            SceneVersion = _sceneVersion,
            Option = _currentAppliedDefaultTransformOption,
            Follow = _cameraFollowPlayer,
            UserRotation = _freeToRotate,
#if PAL3A
            HorizontalDirection = HorizontalDirectionConstraint,
            RestoreDirection = _restoreLookDirectionAfterConstraint,
            LegacyConstraintPosition = _legacyConstraintPosition,
            LegacyPositionArgument = _legacyPositionArgument,
            LegacyPositionLocked = _legacyPositionLocked,
#endif
        };

        public void Execute(CameraPushStateCommand command) => _scriptStates.Push(CaptureScriptCameraState());

        public void Execute(CameraPopStateCommand command)
        {
            if (!_scriptStates.TryPop(out ScriptCameraState state))
                return;

            RestoreScriptCameraState(state);
        }

        private void RestoreScriptCameraState(ScriptCameraState state)
        {
            CancelScriptCameraMotion();

            bool changedRoom = state.SceneVersion != _sceneVersion;
            if (changedRoom || (state.Target != null && state.Target.IsNullOrDisposed()))
            {
                // Portals set the destination tile before popping. Read the live actor
                // position because the next player update has not necessarily run.
                Vector3 playerPosition = TryGetLivePlayerPosition(out Vector3 livePosition)
                    ? livePosition
                    : _lastLookAtPoint;
                if (changedRoom)
                {
                    float sourceHeight = state.Follow ? state.LookAtPointYOffset : 0f;
                    float distance = (state.Offset - Vector3.up * sourceHeight).magnitude;
                    state.Offset = Vector3.up * _lookAtPointYOffset - (state.Rotation * Vector3.forward) * distance;
                }

                state.LookAt = playerPosition;
                state.Position = playerPosition + state.Offset;
                state.FixedPoint = null;
                state.Target = null;
            }

            SetCutTransform(state.Position, state.Rotation);
            _actualPosition = state.Position;
            _lastLookAtPoint = state.LookAt;
            _actualLookAtPoint = state.LookAt;
            _cameraOffset = state.Offset;
            _fixedLookAtPoint = state.FixedPoint;
            _lookAtGameEntity = state.Target;
            _scriptAngles = state.Angles;
            SetCutFieldOfView(state.FieldOfView);
            _shouldResetVelocity = true;
            if (!changedRoom)
            {
                _currentAppliedDefaultTransformOption = state.Option;
                _cameraFollowPlayer = state.Follow;
                _freeToRotate = state.UserRotation;
#if PAL3A
                HorizontalDirectionConstraint = state.HorizontalDirection;
                _restoreLookDirectionAfterConstraint = state.RestoreDirection;
                _legacyConstraintPosition = state.LegacyConstraintPosition;
                _legacyPositionArgument = state.LegacyPositionArgument;
                _legacyPositionLocked = state.LegacyPositionLocked;
#endif
            }
        }

        // Detached from the script push/pop stack: scene loading clears that stack.
        // A mini-game can hold it across its own scene transfers, then restore the field view.
        internal Action BeginManualView(float verticalFieldOfView)
        {
            ScriptCameraState saved = CaptureScriptCameraState();
            CancelScriptCameraMotion();
            _manualViewDepth++;
            _cameraFollowPlayer = false;
            SetCutFieldOfView(verticalFieldOfView);
            SyncClimbCameraOrbitInput();
            bool released = false;
            return () =>
            {
                if (released)
                    return;
                released = true;
                _manualViewDepth--;
                bool resumeGameplayFollow = saved.SceneVersion != _sceneVersion &&
                    _gameStateManager.GetCurrentState() == GameState.Gameplay;
                RestoreScriptCameraState(saved);
                _cameraFollowPlayer = _manualViewDepth == 0 && (resumeGameplayFollow || saved.Follow);
                if (_manualViewDepth == 0 && _cameraFollowPlayer &&
                    _gameStateManager.GetCurrentState() == GameState.Gameplay)
                {
                    SynchronizeAfterGameplayResume();
                }
                SyncClimbCameraOrbitInput();
            };
        }

        internal void SetManualView(Vector3 position, Quaternion rotation, float verticalFieldOfView)
        {
            // Reassert the temporary pose after scene defaults or a scripted view.
            // Ordinary gameplay follow resumes only after the lease is released.
            _cameraFollowPlayer = false;
            _camera.fieldOfView = verticalFieldOfView;
            _cameraTransform.SetPositionAndRotation(position, rotation);
        }

        public void Execute(CameraShakeEffectCommand command)
        {
            // A shake offsets the current view. M24/2 runs it during the lift's arrival hold.
            CancellationToken token = StartScriptCameraMotion(synchronous: true, preserveMechanismFocus: true);
            Pal3.Instance.StartCoroutine(ShakeAsync(command.Duration,
                command.Amplitude.ToUnityDistance(), token));
        }

        public void Execute(CameraOrbitCommand command)
        {
#if PAL3
            const bool synchronous = true;
#elif PAL3A
            bool synchronous = command.Synchronous > 0;
#endif
            StartScriptAngleAnimation(command.Yaw, command.Pitch, command.Duration, command.CurveType,
                synchronous, orbit: true);
        }

#if PAL3A
        public void Execute(CameraSetHorizontalDirectionCommand command)
        {
            Vector3 direction = new GameBoxVector3(command.X2 - command.X1, 0, command.Z2 - command.Z1).ToUnityPosition();
            if (direction.sqrMagnitude > 0.000001f)
            {
                HorizontalDirectionConstraint = direction.normalized;
                _legacyConstraintPosition = direction.normalized / 20f;
            }
            _shouldResetVelocity = true;
        }

        public void Execute(CameraResetHorizontalDirectionCommand command)
        {
            _legacyConstraintPosition = Vector3.up / 20f;
            _restoreLookDirectionAfterConstraint |= HorizontalDirectionConstraint.HasValue;
            HorizontalDirectionConstraint = null;
            _shouldResetVelocity = true;
        }

        public Vector3 GetUnconstrainedCameraEulerAngles()
        {
            Vector3 direction = new Vector3(0, _lookAtPointYOffset, 0) - _cameraOffset;
            return direction.sqrMagnitude > 0.000001f
                ? Quaternion.LookRotation(direction).eulerAngles
                : _cameraTransform.EulerAngles;
        }
#endif

        public void Execute(CameraRotateCommand command)
        {
#if PAL3
            const bool synchronous = true;
#elif PAL3A
            bool synchronous = command.Synchronous > 0;
#endif
            StartScriptAngleAnimation(command.Yaw, command.Pitch, command.Duration, command.CurveType,
                synchronous, orbit: false);
        }

#if PAL3
        internal void CoverUntilScriptFade()
        {
            _cameraFadeAnimationCts.Cancel();
            _cameraFadeAnimationCts = new CancellationTokenSource();
            _scriptFadeOwner = null;
            _isScreenFadedOut = true;
            _curtainImage.style.backgroundColor = Color.black;
            Pal3.Instance.StartCoroutine(ReleaseInterruptedCover(_sceneVersion, _cameraFadeAnimationCts.Token));
        }

        private IEnumerator ReleaseInterruptedCover(int sceneVersion, CancellationToken token)
        {
            // The next fade takes ownership by canceling this token. Only uncover
            // here if the cutscene ended or was interrupted before that happened.
            while (!token.IsCancellationRequested && sceneVersion == _sceneVersion && _scripts.GetNumberOfRunningScripts() > 0)
                yield return null;

            if (!token.IsCancellationRequested)
            {
                _isScreenFadedOut = false;
                _curtainImage.style.backgroundColor = Color.clear;
            }
        }
#endif

        internal IEnumerator FadeForRest(bool fadeIn, out CancellationToken cancellationToken)
        {
            _cameraFadeAnimationCts.Cancel();
            _cameraFadeAnimationCts = new CancellationTokenSource();
            _restFadeAnimation = _cameraFadeAnimationCts;
            _scriptFadeOwner = null;
            _isScreenFadedOut = !fadeIn;
            cancellationToken = _restFadeAnimation.Token;
            return FadeAsync(fadeIn, FADE_ANIMATION_DURATION, Color.black, cancellationToken: cancellationToken);
        }

        internal void CancelRestFade()
        {
            if (_restFadeAnimation != null && !_restFadeAnimation.IsCancellationRequested &&
                ReferenceEquals(_restFadeAnimation, _cameraFadeAnimationCts))
            {
                _restFadeAnimation.Cancel();
                _isScreenFadedOut = false;
                if (_curtainImage != null)
                    _curtainImage.style.backgroundColor = Color.clear;
            }
            _restFadeAnimation = null;
        }

        public void Execute(CameraFadeInCommand command) => StartScriptFade(command, fadeIn: true, Color.black);

        public void Execute(CameraFadeInWhiteCommand command) => StartScriptFade(command, fadeIn: true, Color.white);

        public void Execute(CameraFadeOutCommand command) => StartScriptFade(command, fadeIn: false, Color.black);

        public void Execute(CameraFadeOutWhiteCommand command) => StartScriptFade(command, fadeIn: false, Color.white);

        private void StartScriptFade(ICommand command, bool fadeIn, Color color)
        {
            _cameraFadeAnimationCts.Cancel();
            _cameraFadeAnimationCts = new CancellationTokenSource();
            _scriptFadeOwner = _scripts?.GetCommandCallRoot(command);
            _isScreenFadedOut = !fadeIn;
            WaitUntilCanceled waiter = new();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(waiter));
            Pal3.Instance.StartCoroutine(FadeAsync(fadeIn,
                FADE_ANIMATION_DURATION,
                color,
                () => waiter.CancelWait(),
                _cameraFadeAnimationCts.Token));
        }

        private void ClearFadeForCanceledScripts(IReadOnlyList<PalScriptRunner> scripts)
        {
            if (_scriptFadeOwner == null || !scripts.Contains(_scriptFadeOwner))
                return;

            _scriptFadeOwner = null;
            _cameraFadeAnimationCts.Cancel();
            _isScreenFadedOut = false;
            if (_curtainImage != null)
                _curtainImage.style.backgroundColor = Color.clear;
        }

        public void Execute(CameraPushCommand command)
        {
#if PAL3
            const bool synchronous = true;
#elif PAL3A
            bool synchronous = command.Synchronous > 0;
#endif
            CancellationToken token = StartScriptCameraMotion(synchronous);
            Pal3.Instance.StartCoroutine(PushAsync(command.GameBoxDistance.ToUnityDistance(),
                command.Duration, (AnimationCurveType)command.CurveType, cancellationToken: token));
        }

        public void Execute(CameraMoveCommand command)
        {
#if PAL3
            const bool synchronous = true;
#elif PAL3A
            bool synchronous = command.Synchronous > 0;
#endif
            Vector3 position = new GameBoxVector3(command.GameBoxXPosition, command.GameBoxYPosition,
                command.GameBoxZPosition).ToUnityPosition();
            CancellationToken token = StartScriptCameraMotion(synchronous);
            Pal3.Instance.StartCoroutine(AnimateCameraPositionAsync(position, command.Duration,
                (AnimationCurveType)command.CurveType, moveLookAtPoint: true, token));
        }

        public void Execute(CameraSetYawCommand command)
        {
            CancelScriptCameraMotion();
            Vector2 angles = GetScriptAngles();
            angles.x = command.Yaw * Mathf.Rad2Deg;
            ApplyScriptAngles(angles, _cameraOffset.magnitude, orbit: true, instant: true);
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            ClearClimbCameraLease();
            if (_sceneManager.GetCurrentScene() is not { } currentScene)
                return;

            // Remember the current scene's camera position and rotation
            if (_cameraFollowPlayer && currentScene.GetSceneInfo().SceneType != SceneType.InDoor)
            {
                _lastOutdoorCamera = (currentScene.GetSceneInfo(), _cameraTransform.Rotation,
                    _currentAppliedDefaultTransformOption);
            }
        }

        public void Execute(CameraSetInitialStateOnNextSceneLoadCommand command)
        {
            _initRotationOnSceneLoad = Quaternion.Euler(
                new Vector3(command.XEulerAngle, command.YEulerAngle, command.ZEulerAngle));
            _initTransformOptionOnSceneLoad = command.InitTransformOption;
        }

        public void Execute(ScenePreLoadingNotification notification)
        {
            ClearClimbCameraLease();
            ResetSceneRotation();
            CancelScriptCameraMotion();
            _sceneVersion++;
#if PAL3
            _scriptStates.Clear();
#endif
            FocusOnPlayer();
#if PAL3A
            HorizontalDirectionConstraint = null;
            _restoreLookDirectionAfterConstraint = false;
            ResetLegacyPositionLock();
#endif
            Quaternion? initRotation = _initRotationOnSceneLoad;
            int? initTransformOption = _initTransformOptionOnSceneLoad;

            // A scripted or restored pose takes priority over the last outdoor view.
            if (!initRotation.HasValue && !initTransformOption.HasValue && _cameraFollowPlayer &&
                notification.NewSceneInfo.SceneType != SceneType.InDoor &&
                _lastOutdoorCamera is { } previous && previous.Scene.ModelEquals(notification.NewSceneInfo))
            {
                initRotation = previous.Rotation;
                initTransformOption = previous.TransformOption;
            }

#if PAL3A
            if (!_initRotationOnSceneLoad.HasValue && !_initTransformOptionOnSceneLoad.HasValue &&
                ScenePatch.For(notification.NewSceneInfo).EntryCamera(notification.PreviousSceneInfo) is { } camera)
            {
                initRotation = Quaternion.AngleAxis(camera.Yaw, Vector3.up) * DefaultCameraRotations[camera.Option];
                initTransformOption = camera.Option;
            }
#endif
            ApplySceneSettings(notification.NewSceneInfo, initTransformOption, initRotation);

            // Reset
            _initTransformOptionOnSceneLoad = null;
            _initRotationOnSceneLoad = null;
        }

        public void Execute(CameraFocusOnActorCommand command)
        {
            CancelScriptCameraMotion();
            IGameEntity lookAtEntity = _sceneManager.GetCurrentScene()?.GetActorGameEntity(command.ActorId);
            if (!lookAtEntity.IsNullOrDisposed())
            {
                _fixedLookAtPoint = null;
                _lookAtGameEntity = lookAtEntity;
            }
        }

        public void Execute(CameraFocusOnSceneObjectCommand command)
        {
            CancelScriptCameraMotion();
            IGameEntity lookAtEntity = _sceneManager.GetCurrentScene()?.GetSceneObject(command.SceneObjectId)?.GetGameEntity();
            if (!lookAtEntity.IsNullOrDisposed())
            {
                _fixedLookAtPoint = null;
                _lookAtGameEntity = lookAtEntity;
            }
        }

        public void Execute(GameStateChangedNotification command)
        {
            if (_gameStateManager.GetCurrentState() != command.NewState ||
                (command.TransitionGeneration != 0 && command.TransitionGeneration != _gameStateManager.TransitionGeneration))
            {
                return;
            }

            SyncClimbCameraOrbitInput();

            if (command.NewState == GameState.Gameplay && _manualViewDepth == 0)
            {
                _cameraFollowPlayer = true;
                // Releasing input often coincides with the first frame of a return pan.
                if (_springMode == SpringMode.Returning && command.PreviousState == GameState.Cutscene)
                    return;
                if (command.PreviousState != GameState.Gameplay)
                {
                    SynchronizeAfterGameplayResume();
                }
            }
        }

        public void Execute(ResetGameStateCommand command)
        {
            ClearClimbCameraLease();
#if PAL3A
            HorizontalDirectionConstraint = null;
            _restoreLookDirectionAfterConstraint = false;
            ResetLegacyPositionLock();
#endif
            CancelScriptCameraMotion();
            _cameraFadeAnimationCts.Cancel();
            _scriptFadeOwner = null;

            FocusOnPlayer();
            _cameraMoveVelocity = Vector3.zero;
            _scriptStates.Clear();
            ResetSceneRotation();
            _scriptAngles = null;
            _curtainImage.style.backgroundColor = Color.black;
            _isScreenFadedOut = true;
            _currentAppliedDefaultTransformOption = 0;
            _initTransformOptionOnSceneLoad = null;
            _initRotationOnSceneLoad = null;
            _lastOutdoorCamera = null;
#if PAL3
            _sceneDefaultDistance = null;
#endif
            _cameraFollowPlayer = true;
        }

        private void ResetSceneRotation()
        {
            _sceneRotationWaiter?.CancelWait();
            _sceneRotationWaiter = null;
            SetSceneRotation(Vector3.zero, instant: false);
        }

        private void BeginRotatedView(ScriptableRenderContext context, Camera camera)
        {
            if (camera != _camera || _sceneRotation == Vector3.zero)
                return;
            _rotatedRenderDepth++;
            if (_rotatedRenderDepth > 1)
                return;

            // URP records the transform position separately from the view matrix
            // for temporal reprojection. Keep the script pose outside rendering.
            Transform transform = camera.transform;
            transform.GetPositionAndRotation(out _scriptPose.position, out _scriptPose.rotation);
            transform.SetPoseFromView(camera);
        }

        private void EndRotatedView(ScriptableRenderContext context, Camera camera)
        {
            if (camera != _camera || _rotatedRenderDepth == 0)
                return;
            if (_rotatedRenderDepth > 1)
                _rotatedRenderDepth--;
            else
                RestoreScriptPose();
        }

        private void EndRotatedContext(ScriptableRenderContext context, List<Camera> cameras)
        {
            // A later beginCameraRendering handler can throw before URP enters
            // its camera scope. The enclosing context still unwinds in that case.
            if (_rotatedRenderDepth != 0 && cameras.Contains(_camera))
                RestoreScriptPose();
        }

        private void RestoreScriptPose()
        {
            if (_rotatedRenderDepth != 0 && _camera != null)
                _camera.transform.SetPositionAndRotation(_scriptPose.position, _scriptPose.rotation);
            _rotatedRenderDepth = 0;
        }

        private void SetSceneRotation(Vector3 rotation, bool instant)
        {
            // LateUpdate skips a zero rotation. Clear any previous matrix on
            // the same frame that consumes the cut, including a restarted pan.
            if (instant && _sceneRotation != rotation)
                _onCameraCut?.Invoke();
            _sceneRotation = rotation;
            if (rotation == Vector3.zero && _camera != null)
                _camera.ResetWorldToCameraMatrix();
        }

        private IEnumerator RotateSceneAsync(Vector3 from, Vector3 to, float duration, WaitUntilCanceled waiter)
        {
            float elapsed = 0f;
            while (elapsed < duration && waiter.ShouldWait())
            {
                if (GameTimeProvider.Instance.IsPaused)
                {
                    yield return null;
                    continue;
                }

                float progress = 0.5f * (1f - Mathf.Cos(Mathf.PI * elapsed / duration));
                SetSceneRotation(Vector3.LerpUnclamped(from, to, progress), instant: elapsed == 0f);
                yield return null;
                elapsed += GameTimeProvider.Instance.DeltaTime;
            }

            if (ReferenceEquals(waiter, _sceneRotationWaiter))
            {
                SetSceneRotation(to, instant: duration <= 0f);
                _sceneRotationWaiter = null;
            }

            waiter.CancelWait();
        }

        private void StartSceneRotation(Vector3 from, Vector3 to, float duration)
        {
            _sceneRotationWaiter?.CancelWait();
            _sceneRotationWaiter = new WaitUntilCanceled();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_sceneRotationWaiter));
            Pal3.Instance.StartCoroutine(RotateSceneAsync(from, to, duration, _sceneRotationWaiter));
        }

        public void Execute(SceneRotateWorldCommand command)
        {
            Vector3 angle = new(command.XDegrees, command.YDegrees, command.ZDegrees);
#if PAL3
            StartSceneRotation(angle, Vector3.zero, 5f);
#elif PAL3A
            if (command.Inverse != 0)
                StartSceneRotation(Vector3.zero, angle, command.Duration);
            else
                StartSceneRotation(angle, Vector3.zero, command.Duration);
#endif
        }

        public void Execute(SceneRotateWorldInverseCommand command)
        {
            StartSceneRotation(Vector3.zero, new Vector3(command.XDegrees, command.YDegrees, command.ZDegrees), 5f);
        }

        public void Execute(CameraSetFieldOfViewCommand command)
        {
            SetCutFieldOfView(command.FieldOfView);
        }

        private void SetCutFieldOfView(float fieldOfView)
        {
            float previous = _camera.fieldOfView;
            _camera.fieldOfView = fieldOfView;
            if (!Mathf.Approximately(previous, _camera.fieldOfView))
                _onCameraCut?.Invoke();
        }

        public void Execute(CameraOrbitHorizontalCommand command)
        {
            StartScriptAngleAnimation(command.Yaw, command.Pitch, command.Duration, command.CurveType,
                command.Synchronous > 0, orbit: true, command.GameBoxDistance.ToUnityDistance());
        }

        public void Execute(CameraOrbitVerticalCommand command)
        {
            StartScriptAngleAnimation(command.Yaw, command.Pitch, command.Duration, command.CurveType,
                command.Synchronous > 0, orbit: true, command.GameBoxDistance.ToUnityDistance());
        }

#if PAL3A
        private void SetLookAtInputState(ICommand source, int enableInput)
        {
            var input = new PlayerEnableInputCommand(enableInput);
            if (_scripts != null)
                _scripts.ExecuteDerivedCommand(source, input);
            else
                Pal3.Instance.Execute(input);
        }

        // 188/189 bind RoleCamera targets (0x4194A5/0x419474) just like
        // the three-phase bridges. Neither command waits for arrival.
        private void PrepareScriptPan()
        {
            // Consume pending scene resets before cancellation can release a
            // mechanism and request a reset of its own.
            if (_shouldResetVelocity)
                SynchronizeAfterGameplayResume();
            CancelScriptCameraMotion();

            // Scripted shots can move while follow is suspended. A locked view
            // already tracks its displayed focus independently of its position.
            if (!_cameraFollowPlayer && !_legacyPositionLocked)
                _actualLookAtPoint = _cameraTransform.Position - GetEffectiveFollowOffset();
            _shouldResetVelocity = false;
        }

        public void Execute(CameraMoveToLookAtPointCommand command)
        {
            PrepareScriptPan();
            BindNativeThreePhasePoint(new GameBoxVector3(command.GameBoxXPosition, command.GameBoxYPosition,
                command.GameBoxZPosition).ToUnityPosition());
            SetLookAtInputState(command, command.EnableInput);
        }

        public void Execute(CameraMoveToDefaultLookAtPointCommand command)
        {
            PrepareScriptPan();
            BindSpringPlayer(SpringMode.Returning);
            SetLookAtInputState(command, command.EnableInput);
        }
#endif
    }
}
