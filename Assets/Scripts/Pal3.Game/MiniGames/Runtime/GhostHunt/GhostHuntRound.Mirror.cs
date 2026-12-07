// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using V = Core.Primitives.GameBoxVector3;

    internal sealed partial class GhostHuntRound
    {
        // The context outlives rounds and retains the native accumulator/quad.
        // Textures and Unity geometry instead belong to this round's stage.
        private readonly GhostHuntFrameShadowState _frameShadow;

        private void BeginNativeMirror()
        {
            ClearNativeMirror();
            int generation = _nativePropGeneration;
            _nativeMirrorStart = _ =>
            {
                if (!AcceptsCallbacks || generation != _nativePropGeneration)
                    return;
                _stage.StartNativeFrameShadow();
                _frameShadow.Start(8, 10);
            };
        }

        private void ClearNativeMirror()
        {
            _nativeMirrorStart = null;
            _frameShadow.Clear();
            _stage.ClearNativeFrameShadow();
        }

        private void RenderNativeMirror()
        {
            if (_frameShadow.Active && !_editing && _nativePlayerActorEnabled)
            {
                GhostHuntGeometry.Box bounds = GhostHuntGeometry.ReadActor(_player.Model);
                bool inView = _stage.BoxInsideLastNativeRender(bounds.Center, bounds.Size,
                    _player.Root.transform.localToWorldMatrix);
                if (inView)
                {
                    // Native CG control mode 5 uses render pose, with the
                    // standing radius cached at actor creation. No jump shrink.
                    float angle = _nativePlayerYaw * (MathF.PI / 180f);
                    float sine = MathF.Sin(angle);
                    float cosine = MathF.Cos(angle);
                    V forward = new(sine, 0, cosine);
                    V side = new(-cosine, 0, sine); // Cross(forward, up).
                    float half = Math.Min(24f, _nativePlayerAiRadius) * 2.5f * _player.Root.transform.localScale.x;
                    V center = _playerPose.Render + new V(0, 1, 0);
                    _frameShadow.UpdateCachedQuad(true,
                        center + (-side - forward) * half,
                        center + (side - forward) * half,
                        center + (side + forward) * half,
                        center + (-side + forward) * half);
                }
            }
            // GetShadowQuad's false return does not cancel native submission.
            // Hidden/out-of-view actors retain the previous quad while active.
            _stage.RenderNativeFrameShadow(_frameShadow);
        }
    }
}
#endif
