// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using Engine.Extensions;
    using GamePlay;
    using UnityEngine;
    using V = Core.Primitives.GameBoxVector3;

    internal sealed partial class GhostHuntRound
    {
        private bool _nativePlayerActorEnabled = true;
        private bool _nativePlayerYawKnown;

        // Native21 accepts tileXZ and preserves the role's independently owned
        // logicalY. A missing rawY stays unknown, never inferred from ground.
        // The editing cursor has its own position and must not follow this role.
        internal void SetNativeFramePlayerTile(int x, int y, float? logicalYGB)
        {
            if (!AcceptsCallbacks)
                return;
            if (logicalYGB.HasValue && (float.IsNaN(logicalYGB.Value) || float.IsInfinity(logicalYGB.Value)))
                throw new ArgumentOutOfRangeException(nameof(logicalYGB));
            V old = _playerPose.Logical;
            if (logicalYGB.HasValue)
                _playerPose.SetLogical(new V(old.X, logicalYGB.Value, old.Z));
            _nativeEntryLogicalYKnown = logicalYGB.HasValue;
            _playerPose.SetNativePosition(NativeSpawnTileCenter(x, y));
            _player.Root.transform.position = _playerPose.Render.ToUnityPosition();
            if (!_editing)
                _position = _playerPose.Logical.ToUnityPosition();
        }

        internal void SetNativeFramePlayerYaw(float nativeYaw)
        {
            if (!AcceptsCallbacks)
                return;
            if (float.IsNaN(nativeYaw) || float.IsInfinity(nativeYaw))
                throw new ArgumentOutOfRangeException(nameof(nativeYaw));
            SetNativePlayerYaw(nativeYaw, compatibleHeading: false);
            _player.Root.transform.rotation = Quaternion.Euler(0f, -nativeYaw, 0f);
            if (!_editing)
                _aim = _player.Root.transform.rotation * Vector3.forward;
        }

        internal void SetNativeFramePlayerActive(bool enabled)
        {
            if (!AcceptsCallbacks)
                return;
            _nativePlayerActorEnabled = enabled;
            MiniGameModelStage.SetVisible(_player.Root, !_editing && enabled);
        }

        internal void SetNativeFrameInput(bool enabled)
        {
            if (!AcceptsCallbacks)
                return;
            // The same57CF50 last-writer channel used by fixed actions. No
            // additional AND gate/refcount that could defeat native27 is added.
            _fixedControls = !enabled;
            // Formal native frames share this last-writer data channel with
            // the world role bank. Notify after the local write; detached
            // sessions and pre-bind construction have no world subscriber.
            _screen.Context.GhostNativeControlChanged?.Invoke(_screen, enabled);
        }

        internal NativePlayerEntryPose CaptureNativeFramePlayerPose() => new NativePlayerEntryPose(
            _nativeEntryLogicalYKnown ? _playerPose.Logical.Y : (float?)null,
            _nativePlayerYawKnown ? _nativePlayerYaw : (float?)null,
            _nativeEntryHeadingCompatible);
    }
}
#endif
