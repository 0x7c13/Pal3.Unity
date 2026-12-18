// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Camera
{
    using Engine.Extensions;

    public sealed partial class CameraManager
    {
        // The modern camera represents ordinary current-player following by
        // a null scripted-focus entity. A nonnull player would also hit the
        // scripted-focus early return and suppress user orbit after CG close.
        // Bind without adding cancellation or spring/velocity initialization.
        internal void BindGhostNativePlayer()
        {
            var player = _sceneManager.GetCurrentScene()?.GetActorGameEntity(
                _playerActorManager.GetPlayerActorId());
            _mechanismFocus = null;
            _lookAtGameEntity = null;
            _fixedLookAtPoint = null;
            if (!player.IsNullOrDisposed())
                _lastLookAtPoint = player.Transform.Position;
        }
    }
}
#endif
