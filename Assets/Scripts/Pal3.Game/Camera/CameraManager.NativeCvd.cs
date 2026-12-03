// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Camera
{
    using System.Diagnostics;
    using GameSystems.Battle;
    using UnityEngine;
    using UnityEngine.Rendering;

    public sealed partial class CameraManager
    {
        private readonly NativeCvdRenderClock _nativeCvdRenderClock = new();
        private bool _nativeCvdRenderClockSubscribed;

        internal double NativeCvdFrameDelta => _nativeCvdRenderClock.Delta;

        internal int NativeCvdRenderFrameCount => _nativeCvdRenderClock.RenderFrameCount;

        private void SubscribeNativeCvdRenderClock()
        {
            if (_nativeCvdRenderClockSubscribed)
                return;
            Camera.onPreCull += OnNativeCvdCameraRendering;
            RenderPipelineManager.beginCameraRendering += OnNativeCvdBeginCameraRendering;
            _nativeCvdRenderClockSubscribed = true;
        }

        private void UnsubscribeNativeCvdRenderClock()
        {
            if (!_nativeCvdRenderClockSubscribed)
                return;
            Camera.onPreCull -= OnNativeCvdCameraRendering;
            RenderPipelineManager.beginCameraRendering -= OnNativeCvdBeginCameraRendering;
            _nativeCvdRenderClockSubscribed = false;
        }

        private void OnNativeCvdBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            OnNativeCvdCameraRendering(camera);
        }

        private void OnNativeCvdCameraRendering(Camera camera)
        {
            if (!_nativeCvdRenderClockSubscribed || camera == null)
                return;
            bool isWorldCamera = camera == _camera;
            // Formal combat suspends the world camera and creates a display
            // camera on BattleGameOverlay. Its offscreen preview camera is not
            // this process render boundary. Titles/minigames keep _camera alive.
            bool isBattleDisplay = _sceneManager.IsOverworldSuspendedForBattle &&
                camera.targetTexture == null && camera.TryGetComponent<BattleGameOverlay>(out var overlay) && overlay.isActiveAndEnabled;
            if (!isWorldCamera && !isBattleDisplay)
                return;
            // gbUpdateCurTime uses an absolute performance counter, not a
            // model/scene or application-relative timer. The first render also
            // goes through the normal threshold rule with previous time zero.
            double timestamp = (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
            _nativeCvdRenderClock.Record(timestamp, Time.frameCount);
        }
    }
}
