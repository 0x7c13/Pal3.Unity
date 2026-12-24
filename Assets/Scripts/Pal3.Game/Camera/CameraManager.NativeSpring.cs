// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Camera
{
    using Engine.Extensions;
    using State;
    using UnityEngine;

    public sealed partial class CameraManager
    {
        private const float NativeSpringRate = 4.6f;
        private const float NativeSpringSnapDistance = .05f / 20f;

        private enum SpringMode
        {
            Off,
            Tracking,
            Returning
        }

        private SpringMode _springMode;

        internal bool IsNativeSpringActive => _springMode != SpringMode.Off;

#if PAL3A
        internal void BindNativeThreePhasePoint(Vector3 point)
        {
            _springMode = SpringMode.Tracking;
            _mechanismFocus = null;
            _lookAtGameEntity = null;
            _fixedLookAtPoint = point;
        }

        // The three-phase bridge keeps the spring even after reaching the player.
        internal void BindNativeThreePhasePlayer() => BindSpringPlayer(SpringMode.Tracking);
#endif

        private void BindSpringPlayer(SpringMode mode)
        {
            _springMode = mode;
            _mechanismFocus = null;
            _lookAtGameEntity = null;
            _fixedLookAtPoint = null;
            _shouldResetVelocity = false;
            if (TryGetLivePlayerPosition(out Vector3 player))
                _lastLookAtPoint = player;
        }

        // Role::SetPosition flushes the spring even for an adjacent tile.
        // SetCtrl only rebinds the leader, even if both occur in one script tick.
        internal void OnPlayerPlaced(Vector3 destination)
        {
            // Keep an existing scene or script reset pending until its own target is known.
            if (_springMode == SpringMode.Tracking || (_springMode == SpringMode.Off && _shouldResetVelocity))
                return;

            if (CanSynchronizeOrdinaryPlayerFollow())
            {
                // Another target can take over before LateUpdate. Reset at the
                // resolved destination while the camera still follows the player.
                _checkpointFocusPending = false;
                SnapToPlayer(destination);
            }
            else if (_springMode == SpringMode.Returning)
            {
                // A shake can temporarily own the transform during a return.
                EndReturnPan();
                _shouldResetVelocity = true;
            }
        }

        private void EndReturnPan(Vector3 velocity = default)
        {
            if (_springMode != SpringMode.Returning)
                return;

            _springMode = SpringMode.Off;
            _cameraMoveVelocity = velocity;
        }

        internal static Vector3 StepNativeSpring(Vector3 currentLookAt, Vector3 target, float deltaTime)
        {
            if (deltaTime <= 0f || !float.IsFinite(deltaTime))
                return currentLookAt;

            Vector3 oldDirection = currentLookAt - target;
            float length = oldDirection.magnitude;
            if (length <= NativeSpringSnapDistance)
                return target;

            // Both games use RoleCamera::Update (PAL3A 0x419afd) with a rate of 4.6 and a
            // 0.05 GB (0.05/20 Unity m) snap threshold with a 20 GB (1 m) rest length
            // that stalls 1 m off-target and repels inside 1 m. Intentionally use zero
            // rest length so look-at converges monotonically to target in finite time.
            Vector3 nextLookAt = currentLookAt + oldDirection.normalized * (-NativeSpringRate * length * deltaTime);
            Vector3 newDirection = nextLookAt - target;
            if (Vector3.Dot(oldDirection, newDirection) <= 0f || newDirection.magnitude <= NativeSpringSnapDistance)
                return target;

            return nextLookAt;
        }

        private void UpdateNativeSpring(float deltaTime, Vector3 target, Vector3 offset)
        {
#if PAL3A
            // Compare the new constraint at the old focus before the spring
            // advances. Repeating the same lock during a pan keeps history.
            if (_shouldResetVelocity && GetFollowPosition(_actualLookAtPoint, offset) != _cameraTransform.Position)
                _onCameraCut?.Invoke();
#endif
            _actualLookAtPoint = StepNativeSpring(_actualLookAtPoint, target, deltaTime);
            _actualPosition = GetFollowPosition(_actualLookAtPoint, offset);
            bool canRotate = _freeToRotate && !_fixedLookAtPoint.HasValue && _lookAtGameEntity.IsNullOrDisposed();
            // At 10 m/s a running leader stays about 10 / 4.6 metres ahead of
            // the spring. Hand over above that lag, with room below the snap limit.
            float handoffDistance = CAMERA_SMOOTH_FOLLOW_MAX_DISTANCE * .5f;
#if PAL3A
            _restoreLookDirectionAfterConstraint = false;
            canRotate &= !HorizontalDirectionConstraint.HasValue && !_legacyPositionLocked;
            if (_legacyPositionLocked)
            {
                // Position smoothing cannot carry a locked view's direction.
                handoffDistance = 0f;
            }
#endif
            _cameraTransform.Position = _actualPosition;
            Vector3 lookAt = _actualLookAtPoint + Vector3.up * _lookAtPointYOffset;
            if (Vector3.SqrMagnitude(lookAt - _actualPosition) > .000001f)
                _cameraTransform.LookAt(lookAt);
            _shouldResetVelocity = false;

            Vector3 remaining = target - _actualLookAtPoint;
            // A parent interaction may keep the cutscene alive after the hold.
            // Handing off early would let gameplay resume snap the last few metres.
            if (_springMode == SpringMode.Returning && remaining.magnitude <= handoffDistance &&
                _gameStateManager.GetCurrentState() != GameState.Cutscene)
                EndReturnPan(remaining * NativeSpringRate);

            if (canRotate)
                RotateCameraBasedOnUserInput(deltaTime);
        }
    }
}
