// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering
{
    using System;
    using Engine.Extensions;
    using Engine.Services;
    using Settings;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using Camera = UnityEngine.Camera;

    // Rendering a small target on the world camera invalidates its full-size temporal context.
    internal sealed class WorldSnapshotRenderer : IDisposable
    {
        private readonly OffscreenCameraRenderer _renderer = new();
        private Camera _camera;
        private Skybox _skybox;
        private static (Camera Snapshot, Camera Source) _capture;

        // During a synchronous capture the source owns the world's effects and
        // lighting. Culling and draw calls still target the independent preview.
        internal static Camera SceneCamera(Camera camera) =>
            ReferenceEquals(camera, _capture.Snapshot) ? _capture.Source : camera;

        internal static void Capture(Camera source, RenderTexture target)
        {
            var owner = ServiceLocator.GetExisting<RenderingSettingsManager>();
            if (owner != null)
            {
                owner.Snapshots.Render(source, target);
                return;
            }

            // Standalone tools can render without a running game.
            using var snapshots = new WorldSnapshotRenderer();
            snapshots.Render(source, target);
        }

        internal void Render(Camera source, RenderTexture target)
        {
            if (_camera == null)
            {
                var host = new GameObject("World snapshot") { hideFlags = HideFlags.HideAndDontSave };
                _camera = host.AddComponent<Camera>();
                _skybox = host.AddComponent<Skybox>();
                _camera.enabled = false;
            }

            RenderTexture previous = RenderTexture.active;
            var previousCapture = _capture;
            try
            {
                _camera.CopyFrom(source);
                _camera.enabled = false;
                _camera.cameraType = CameraType.Preview;
                _camera.depthTextureMode &= ~DepthTextureMode.MotionVectors;
                _camera.allowDynamicResolution = false;
                _camera.allowMSAA = false;
                _camera.targetTexture = target;
                // Camera.CopyFrom does not include the scene's per-camera sky.
                if (source.clearFlags == CameraClearFlags.Skybox)
                {
                    _skybox.material = source.TryGetComponent(out Skybox sky) ? sky.material : RenderSettings.skybox;
                    if (_skybox.material == null)
                        _camera.clearFlags = CameraClearFlags.SolidColor;
                }
                _camera.transform.SetPoseFromView(source);
                _camera.worldToCameraMatrix = source.worldToCameraMatrix;
                _capture = (_camera, source);
                if (GraphicsSettings.currentRenderPipeline != null)
                {
                    var data = _camera.GetUniversalAdditionalCameraData();
                    source.TryGetComponent(out UniversalAdditionalCameraData original);
                    data.requiresDepthOption = original?.requiresDepthOption ?? CameraOverrideOption.UsePipelineSettings;
                    data.requiresColorOption = original?.requiresColorOption ?? CameraOverrideOption.UsePipelineSettings;
                    data.renderShadows = original == null || original.renderShadows;
                    // Only the source's active grading callback can enable post processing.
                    // In particular, never copy TAA or the world upscaler's history.
                    data.renderPostProcessing = false;
                    _renderer.Render(_camera, target, isolateVolumes: false);
                }
                else
                    _camera.Render();
            }
            finally
            {
                _capture = previousCapture;
                _skybox.material = null;
                _camera.targetTexture = null;
                RenderTexture.active = previous;
            }
        }

        public void Dispose()
        {
            _renderer.Dispose();
            if (_camera != null)
                _camera.gameObject.Destroy();
            _camera = null;
            _skybox = null;
        }
    }
}
