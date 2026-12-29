// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Renderer
{
    using System.Collections.Generic;
    using UnityEngine;

    public sealed partial class Mv3ModelRenderer
    {
        private static readonly int SelectionProperty = Shader.PropertyToID("_BattleSelection");
        private MaterialPropertyBlock _selectionProperties;
        private List<(MeshRenderer Renderer, bool Owned)> _selectionBlocks;

        internal bool IsFullyTransparent => _opacity <= 0f;

        // Battle bodies have no physics colliders. The upload buffers already
        // contain the interpolated pose, without tag-node weapons or effects.
        internal bool RaycastBody(Ray localRay, out float distance)
        {
            distance = float.PositiveInfinity;
            for (int i = 0; i < _meshCount; i++)
            {
                var part = _renderMeshComponents[i];
                if (!part.Mesh.bounds.IntersectRay(localRay, out float entry) || entry >= distance)
                    continue;

                Vector3[] vertices = part.MeshDataBuffer.VertexBuffer;
                int[] indices = part.MeshDataBuffer.TriangleBuffer;
                for (int j = 0; j < indices.Length; j += 3)
                {
                    // Match the body shaders' back-face culling. The buffer
                    // already uses Unity's winding after coordinate conversion.
                    Vector3 a = vertices[indices[j]];
                    Vector3 ab = vertices[indices[j + 1]] - a;
                    Vector3 ac = vertices[indices[j + 2]] - a;
                    Vector3 p = Vector3.Cross(localRay.direction, ac);
                    float determinant = Vector3.Dot(ab, p);
                    if (determinant < 1e-8f)
                        continue;
                    float inverse = 1f / determinant;
                    Vector3 offset = localRay.origin - a;
                    float u = Vector3.Dot(offset, p) * inverse;
                    if (u < 0f || u > 1f)
                        continue;
                    Vector3 q = Vector3.Cross(offset, ab);
                    float v = Vector3.Dot(localRay.direction, q) * inverse;
                    if (v < 0f || u + v > 1f)
                        continue;
                    float hit = Vector3.Dot(ac, q) * inverse;
                    if (hit < 0f || hit >= distance)
                        continue;
                    var texture = _textures[i];
                    if (_textureHasAlphaChannel[i] && !texture.IsFullyOpaque)
                    {
                        // A cutout on a foreground part must not cover a target behind it.
                        Vector2[] uv = part.MeshDataBuffer.UvBuffer;
                        Vector2 point = uv[indices[j]] * (1f - u - v) + uv[indices[j + 1]] * u + uv[indices[j + 2]] * v;
                        if (texture.GetPixel(Mathf.FloorToInt(point.x * texture.Width), Mathf.FloorToInt(point.y * texture.Height)).a == 0f)
                            continue;
                    }
                    distance = hit;
                }
            }
            return distance < float.PositiveInfinity;
        }

        // Native selection replaces body RGB only. Tag-node weapons keep their
        // own lighting; invisibility/fade and native-light MPB values survive.
        public void SetSelectionLuminance(float luminance)
        {
            bool selected = luminance >= 0f;
            if (!IsInitialized || !selected && _selectionBlocks is not { Count: > 0 })
                return;

            // A body keeps the same parts until the next action. Determine block
            // ownership when the highlight starts, then only update the pulse.
            _selectionBlocks ??= new(_meshCount);
            _selectionProperties ??= new MaterialPropertyBlock();
            if (_selectionBlocks.Count == 0)
            {
                foreach (var entity in _meshEntities)
                {
                    var renderer = entity.GetComponent<MeshRenderer>();
                    bool owned = _materialManager.NativeLighting == null && !renderer.HasPropertyBlock();
                    _selectionBlocks.Add((renderer, owned));
                }
            }

            foreach (var (renderer, owned) in _selectionBlocks)
            {
                if (!selected && owned)
                {
                    // An otherwise empty Toon body can rejoin the SRP Batcher.
                    renderer.SetPropertyBlock(null);
                    continue;
                }
                renderer.GetPropertyBlock(_selectionProperties);
                _selectionProperties.SetFloat(SelectionProperty, luminance);
                renderer.SetPropertyBlock(_selectionProperties);
            }
            if (!selected)
                _selectionBlocks.Clear();
        }
    }
}
