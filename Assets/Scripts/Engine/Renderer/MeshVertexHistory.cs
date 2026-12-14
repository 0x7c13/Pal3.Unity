// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Renderer
{
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.Pool;
    using UnityEngine.Rendering;

    [DisallowMultipleComponent]
    public sealed class MeshVertexHistory : MonoBehaviour
    {
        private Mesh _mesh;

        internal void Initialize(Mesh mesh)
        {
            _mesh = mesh;
            Capture();
        }

        private void OnEnable() => RenderPipelineManager.endContextRendering += EndFrame;

        private void OnDisable() => RenderPipelineManager.endContextRendering -= EndFrame;

        private void EndFrame(ScriptableRenderContext context, List<Camera> cameras)
        {
            // An ordinary camera sees loaded scenes even when its owner is persistent.
            // Only an explicit scene override restricts its rendering to one scene.
            foreach (Camera camera in cameras)
            {
                if (camera != null && camera.cameraType == CameraType.Game &&
                    (!camera.scene.IsValid() || camera.scene == gameObject.scene) &&
                    (camera.cullingMask & (1 << gameObject.layer)) != 0)
                {
                    Capture();
                    break;
                }
            }
        }

        private void Capture()
        {
            if (_mesh == null || !_mesh.isReadable)
                return;

            // Commit after every camera has rendered, including stationary animation frames.
            // Animation can update several times before rendering; history must describe the
            // previous displayed frame rather than the previous animation sample.
            // SetUVs copies the data into this mesh. Only the staging lists are shared.
            using var positionsLease = ListPool<Vector3>.Get(out var positions);
            using var previousLease = ListPool<Vector4>.Get(out var previous);
            _mesh.GetVertices(positions);
            if (previous.Capacity < positions.Count)
                previous.Capacity = positions.Count;
            foreach (Vector3 position in positions)
                // W=2 distinguishes history from a missing vertex attribute (default W=0 or 1).
                previous.Add(new Vector4(position.x, position.y, position.z, 2f));
            _mesh.SetUVs(4, previous);
        }
    }
}
