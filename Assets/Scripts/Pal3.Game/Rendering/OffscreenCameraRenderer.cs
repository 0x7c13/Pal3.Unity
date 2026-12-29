// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering
{
    using System;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using Camera = UnityEngine.Camera;

    // SingleCameraRequest skips URP's volume update. Battles need neutral defaults,
    // while a world snapshot can install its source camera's grading during rendering.
    internal sealed class OffscreenCameraRenderer : IDisposable
    {
        private readonly UniversalRenderPipeline.SingleCameraRequest _request = new();
        private VolumeStack _neutral;

        internal void Render(Camera camera, RenderTexture target, bool isolateVolumes)
        {
            var volumes = VolumeManager.instance;
            var previous = volumes.stack;
            var previousTarget = camera.targetTexture;
            var active = RenderTexture.active;
            try
            {
                if (isolateVolumes)
                {
                    if (_neutral?.isValid != true)
                    {
                        _neutral = volumes.CreateStack();
                        volumes.Update(_neutral, null, 0);
                    }
                    volumes.stack = _neutral;
                }

                _request.destination = target;
                RenderPipeline.SubmitRenderRequest(camera, _request);
            }
            finally
            {
                _request.destination = null;
                // URP normally restores the camera target at the end of the request.
                // A failed submission must also leave the caller's bindings intact.
                if (camera != null && camera.targetTexture != previousTarget)
                    camera.targetTexture = previousTarget;
                if (RenderTexture.active != active)
                    RenderTexture.active = active;
                if (previous?.isValid == true)
                    volumes.stack = previous;
                else if (volumes.stack != previous)
                    volumes.ResetMainStack();
            }
        }

        public void Dispose()
        {
            if (_neutral?.isValid != true)
                return;
            var volumes = VolumeManager.instance;
            if (volumes.stack == _neutral)
                volumes.ResetMainStack();
            volumes.DestroyStack(_neutral);
            _neutral = null;
        }
    }
}
