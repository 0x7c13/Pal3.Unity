// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Renderer
{
    using System;
    using System.Collections.Generic;
    using Core.Abstraction;
    using Core.Implementation;
    using Extensions;
    using UnityEngine;
    using UnityEngine.Rendering;

    public sealed class StaticMeshRenderer : GameEntityScript, IDisposable
    {
        private MeshRenderer _meshRenderer;
        private MeshFilter _meshFilter;
        private MeshVertexHistory _vertexHistory;
        private IMaterial[] _materials;

        public bool RetainMeshOnDisable
        {
            get; set;
        }

        protected override void OnDisableGameEntity()
        {
            if (!RetainMeshOnDisable)
                Dispose();
        }

        private void OnDestroy()
        {
            // A suspended model can be destroyed by Unity before its owner is torn down.
            if (RetainMeshOnDisable)
                Dispose();
        }

        public Mesh Render(Vector3[] vertices,
            int[] triangles,
            Vector3[] normals,
            (int channel, Vector2[] uvs) mainTextureUvs,
            (int channel, Vector2[] uvs) secondaryTextureUvs,
            IMaterial[] materials,
            bool isDynamic)
        {
            Mesh mesh = CreateMesh(vertices.Length, materials);

            if (isDynamic)
            {
                mesh.MarkDynamic();
            }

            mesh.SetVertices(vertices);

            if (triangles != null)
            {
                mesh.SetTriangles(triangles, 0);
            }

            if (normals != null) // normals can be null
            {
                mesh.SetNormals(normals);
            }

            if (mainTextureUvs != default)
            {
                mesh.SetUVs(mainTextureUvs.channel, mainTextureUvs.uvs);
            }

            if (secondaryTextureUvs != default)
            {
                mesh.SetUVs(secondaryTextureUvs.channel, secondaryTextureUvs.uvs);
            }

            if (triangles == null)
            {
                // https://docs.unity3d.com/ScriptReference/Mesh.RecalculateBounds.html
                // After modifying vertices you should call this function to ensure the
                // bounding volume is correct. Assigning triangles automatically
                // recalculates the bounding volume.
                mesh.RecalculateBounds();
            }

            _meshFilter.sharedMesh = mesh;
            if (isDynamic)
            {
                _meshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
                _vertexHistory = GameEntity.AddComponent<MeshVertexHistory>();
                _vertexHistory.hideFlags = HideFlags.DontSave;
                _vertexHistory.Initialize(mesh);
            }

            return mesh;
        }

        // Dynamic models must update positions here so motion history advances on
        // the next eligible render, even when several simulation steps run first.
        public void SetDynamicVertices(Vector3[] vertices) => _vertexHistory.SetVertices(vertices);

        private Mesh CreateMesh(int vertexCount, IMaterial[] materials)
        {
            Dispose();

            _meshRenderer = gameObject.AddComponent<MeshRenderer>();
            // The newly added renderer has no extra slots to clear. Later fades
            // can still switch between one and two passes via SetMaterials.
            if (materials.Length == 1 && !_shadowsDisabled)
            {
                _meshRenderer.sharedMaterial = materials[0].NativeObject as Material;
                _materials = materials;
            }
            else
            {
                SetMaterials(materials);
            }

            _meshFilter = gameObject.AddComponent<MeshFilter>();

            Mesh mesh = new();
            if (vertexCount > ushort.MaxValue)
                mesh.indexFormat = IndexFormat.UInt32;

            return mesh;
        }

        // Unity copies each list into native storage before returning. The caller can
        // immediately reuse the buffers for the next material group.
        public Mesh RenderStatic(List<Vector3> vertices, List<int> triangles, List<Vector3> normals,
            List<Vector2> mainUvs, List<Vector2> lightmapUvs, IMaterial[] materials, List<Color32> colors = null)
        {
            Mesh mesh = CreateMesh(vertices.Count, materials);
            mesh.SetVertices(vertices);
            if (normals.Count > 0)
                mesh.SetNormals(normals);
            if (colors is { Count: > 0 })
                mesh.SetColors(colors);
            mesh.SetUVs(0, mainUvs);
            mesh.SetUVs(1, lightmapUvs);
            mesh.SetTriangles(triangles, 0);
            _meshFilter.sharedMesh = mesh;
            return mesh;
        }

        private static readonly int ReceiveShadowsId = Shader.PropertyToID("_ReceiveShadows");
        private bool _shadowsDisabled;

        public void SetMaterials(IMaterial[] materials)
        {
            var native = new Material[materials.Length];
            for (int i = 0; i < materials.Length; i++)
                native[i] = materials[i].NativeObject as Material;
            _meshRenderer.sharedMaterials = native;
            _materials = materials;
            if (_shadowsDisabled)
                DisableShadows();
        }

        public void DisableShadows()
        {
            _shadowsDisabled = true;
            if (_meshRenderer == null)
                return;

            _meshRenderer.receiveShadows = false;
            _meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            foreach (IMaterial material in _materials)
            {
                if (material.NativeObject is Material unityMaterial && unityMaterial.HasProperty(ReceiveShadowsId))
                {
                    unityMaterial.SetFloat(ReceiveShadowsId, 0f);
                }
            }
        }

        public Mesh GetMesh()
        {
            return _meshFilter == null ? null : _meshFilter.sharedMesh;
        }

        public bool IsVisible => _meshRenderer != null && _meshRenderer.isVisible;

        public Bounds GetRendererBounds()
        {
            return _meshRenderer.bounds;
        }

        public Bounds GetMeshBounds()
        {
            return _meshFilter.sharedMesh.bounds;
        }

        public void Dispose()
        {
            RetainMeshOnDisable = false;
            if (_vertexHistory != null)
            {
                _vertexHistory.Destroy();
                _vertexHistory = null;
            }
            if (_meshFilter != null)
            {
                _meshFilter.sharedMesh.Destroy();
                _meshFilter.Destroy();
                _meshFilter = null;
            }

            if (_meshRenderer != null)
            {
                _meshRenderer.enabled = false;
                _meshRenderer.Destroy();
                _meshRenderer = null;
            }

            // Do not destroy materials here, because their lifetime
            // is managed by the IMaterialFactory.
            _materials = null;
        }
    }
}
