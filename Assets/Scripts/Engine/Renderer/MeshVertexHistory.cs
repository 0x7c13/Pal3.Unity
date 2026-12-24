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
        // Use one pipeline callback for the scene. A multicast delegate per
        // animated mesh copies its invocation list on every spawn and despawn.
        private static readonly HashSet<MeshVertexHistory> Active = new();

        private Mesh _mesh;
        private bool _positionsChanged;

        internal void Initialize(Mesh mesh)
        {
            _mesh = mesh;
            Capture();
        }

        internal void SetVertices(Vector3[] vertices)
        {
            _mesh.SetVertices(vertices);
            _positionsChanged = true;
        }

        private void OnEnable()
        {
            // Hidden animation samples have no visible previous pose.
            if (_positionsChanged)
                Capture();
            if (Active.Add(this) && Active.Count == 1)
                RenderPipelineManager.endContextRendering += EndFrame;
        }

        private void OnDisable()
        {
            if (Active.Remove(this) && Active.Count == 0)
                RenderPipelineManager.endContextRendering -= EndFrame;
        }

        private static void EndFrame(ScriptableRenderContext context, List<Camera> cameras)
        {
            // Switching to temporal rendering invalidates its first frame. Until
            // then leave animation samples pending without copying vertex data.
            foreach (Camera camera in cameras)
            {
                if (camera == null || camera.cameraType != CameraType.Game ||
                    (camera.depthTextureMode & DepthTextureMode.MotionVectors) == 0)
                    continue;
                int mask = camera.cullingMask;
                if (mask == 0)
                    continue;
                // Only an explicit scene override restricts a camera to its scene.
                var scene = camera.scene;
                bool isolated = scene.IsValid();
                foreach (var history in Active)
                {
                    if (!history._positionsChanged)
                        continue;
                    var owner = history.gameObject;
                    if ((mask & (1 << owner.layer)) != 0 && (!isolated || owner.scene == scene))
                        history.Capture();
                }
            }
        }

        private void Capture()
        {
            if (_mesh == null || !_mesh.isReadable)
                return;

            // Multiple animation samples can precede one render. Commit the last pose
            // once, then reuse that history until another position upload.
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
            _positionsChanged = false;
        }
    }
}
