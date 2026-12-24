// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Camera
{
    using System.Linq;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Primitives;
    using Engine.Extensions;
    using State;
    using UnityEngine;

    public sealed partial class CameraManager : ICommandExecutor<SceneApplyLegacyCameraHintCommand>,
        ICommandExecutor<CameraLockLegacyPositionCommand>, ICommandExecutor<CameraUnlockLegacyPositionCommand>
    {
        private Vector3 _legacyConstraintPosition;
        private Vector3 _legacyPositionArgument;
        private bool _legacyPositionLocked;

        public void Execute(CameraLockLegacyPositionCommand command)
        {
            _scriptAngles ??= GetScriptAngles();
            _legacyPositionArgument = new GameBoxVector3(command.X, command.Y, command.Z).ToUnityPosition();
            _legacyPositionLocked = true;
            _shouldResetVelocity = true;
        }

        public void Execute(CameraUnlockLegacyPositionCommand command)
        {
            _legacyPositionArgument = Vector3.up / 20f;
            _legacyPositionLocked = false;
            _shouldResetVelocity = true;
            _restoreLookDirectionAfterConstraint = true;
        }

        public void Execute(SceneApplyLegacyCameraHintCommand command)
        {
            if (_sceneManager.GetCurrentScene()?.GetAllSceneObjects().Values.Any(item => (int)item.ObjectInfo.Type == 7) != true)
                return;
            Vector2 angles = GetScriptAngles();
            float yaw = HorizontalDirectionConstraint is { } direction
                ? Mathf.Atan2(-direction.x, -direction.z) * Mathf.Rad2Deg : angles.x;
            // The original overwrites its computed object hint with the current view direction.
            angles.x = Mathf.Repeat(yaw + 180, 360) - 180;
            ApplyScriptAngles(angles, _cameraOffset.magnitude, orbit: true, instant: true);
        }

        private void ResetLegacyPositionLock()
        {
            _legacyConstraintPosition = Vector3.zero;
            _legacyPositionArgument = Vector3.zero;
            _legacyPositionLocked = false;
        }

        private void ApplyLegacyPositionLock(Vector3 lookAt)
        {
            if (!_legacyPositionLocked)
                return;
            _cameraTransform.Position = _legacyConstraintPosition;
            if (Vector3.SqrMagnitude(lookAt - _legacyConstraintPosition) > .000001f)
                _cameraTransform.LookAt(lookAt);
        }

        internal void CaptureLegacyCamera(SavedCamera saved)
        {
            Vector2 angles = GetScriptAngles();
            saved.Legacy = new SavedLegacyCamera
            {
                PositionLocked = _legacyPositionLocked,
                ConstraintPosition = new[] { _legacyConstraintPosition.x, _legacyConstraintPosition.y, _legacyConstraintPosition.z },
                PositionArgument = new[] { _legacyPositionArgument.x, _legacyPositionArgument.y, _legacyPositionArgument.z },
                Offset = new[] { _cameraOffset.x, _cameraOffset.y, _cameraOffset.z },
                Yaw = angles.x,
                Pitch = angles.y,
            };
        }

        internal void RestoreLegacyCamera(SavedCamera saved)
        {
            if (saved.Legacy is not { } legacy)
                return;
            _legacyPositionLocked = legacy.PositionLocked;
            _legacyConstraintPosition = new Vector3(legacy.ConstraintPosition[0], legacy.ConstraintPosition[1], legacy.ConstraintPosition[2]);
            _legacyPositionArgument = new Vector3(legacy.PositionArgument[0], legacy.PositionArgument[1], legacy.PositionArgument[2]);
            if (_legacyPositionLocked)
            {
                _cameraOffset = new Vector3(legacy.Offset[0], legacy.Offset[1], legacy.Offset[2]);
                _scriptAngles = new Vector2(legacy.Yaw, legacy.Pitch);
            }
            _shouldResetVelocity = true;
        }
    }
}
#endif
