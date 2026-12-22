// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Camera
{
    using Engine.Extensions;
    using UnityEngine;

    public sealed partial class CameraManager
    {
        private const float NativeSpringRate = 4.6f;

        private bool _returningFromScriptPoint;
        private bool _nativeThreePhaseSpring;
        private Vector3 _nativeThreePhaseLookAt;

        internal void BindNativeThreePhasePoint(Vector3 point)
        {
            BeginNativeThreePhaseSpring();
            _lookAtGameEntity = null;
            _fixedLookAtPoint = point;
        }

        internal void BindNativeThreePhasePlayer()
        {
            BeginNativeThreePhaseSpring();
            var player = _sceneManager.GetCurrentScene()?.GetActorGameEntity(_playerActorManager.GetPlayerActorId());
            // Ordinary following resolves the current role after leader switches.
            _lookAtGameEntity = null;
            _fixedLookAtPoint = null;
            if (!player.IsNullOrDisposed())
                _lastLookAtPoint = player.Transform.Position;
        }

        private void BeginNativeThreePhaseSpring()
        {
            _returningFromScriptPoint = false;
            _mechanismFocus = null;
            if (!_nativeThreePhaseSpring)
                _nativeThreePhaseLookAt = _actualLookAtPoint;
            _nativeThreePhaseSpring = true;
        }

        private void EndScriptReturnPan(Vector3 velocity = default)
        {
            if (!_returningFromScriptPoint)
                return;

            _returningFromScriptPoint = false;
            _nativeThreePhaseSpring = false;
            _cameraMoveVelocity = velocity;
        }

        internal static Vector3 StepNativeThreePhaseSpring(Vector3 currentLookAt, Vector3 target, float deltaTime)
        {
            const float snapThreshold = .05f / 20f;

            if (deltaTime <= 0f || !float.IsFinite(deltaTime))
                return currentLookAt;

            Vector3 oldDirection = currentLookAt - target;
            float length = oldDirection.magnitude;
            if (length <= snapThreshold)
                return target;

            // PAL3A RoleCamera::Update (0x419afd..0x419c41) uses springConst=4.6 and
            // 0.05 GB (0.05/20 Unity m) snap threshold with a 20 GB (1 m) rest length
            // that stalls 1 m off-target and repels inside 1 m. Intentionally use zero
            // rest length so look-at converges monotonically to target in finite time.
            Vector3 nextLookAt = currentLookAt + oldDirection.normalized * (-NativeSpringRate * length * deltaTime);
            Vector3 newDirection = nextLookAt - target;
            if (Vector3.Dot(oldDirection, newDirection) <= 0f || newDirection.magnitude <= snapThreshold)
                return target;

            return nextLookAt;
        }

        private void UpdateNativeThreePhaseSpring(float deltaTime, Vector3 target, Vector3 offset)
        {
            _nativeThreePhaseLookAt = StepNativeThreePhaseSpring(_nativeThreePhaseLookAt, target, deltaTime);
            _actualLookAtPoint = _nativeThreePhaseLookAt;
            _actualPosition = _legacyPositionLocked ? _legacyConstraintPosition : _actualLookAtPoint + offset;
            _cameraTransform.Position = _actualPosition;
            _cameraTransform.LookAt(_actualLookAtPoint + new Vector3(0, _lookAtPointYOffset, 0));
            _shouldResetVelocity = false;

            // At 10 m/s a running leader stays about 10 / 4.6 metres ahead of
            // the spring. Hand over above that lag, with room below the snap limit.
            const float handoffDistance = CAMERA_SMOOTH_FOLLOW_MAX_DISTANCE * .5f;
            if (_returningFromScriptPoint)
            {
                Vector3 remaining = target - _actualLookAtPoint;
                // A locked camera can only rotate. Ordinary position smoothing
                // cannot carry its look direction through the handoff.
                if (_legacyPositionLocked ? _actualLookAtPoint == target : remaining.magnitude <= handoffDistance)
                    EndScriptReturnPan(remaining * NativeSpringRate);
            }

            if (_lookAtGameEntity.IsNullOrDisposed() && !_fixedLookAtPoint.HasValue &&
                _freeToRotate && !HorizontalDirectionConstraint.HasValue && !_legacyPositionLocked)
                RotateCameraBasedOnUserInput(deltaTime);
        }
    }
}
#endif
