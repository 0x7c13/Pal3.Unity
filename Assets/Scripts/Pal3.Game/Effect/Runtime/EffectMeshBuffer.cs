// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect.Runtime
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.Rendering;

    internal class EffectQuadBuffer
    {
        private readonly bool _reverseWinding;
        private readonly List<Vector3> _vertices = new();
        private readonly List<Vector2> _uv = new();
        private readonly List<Color32> _colors = new();
        private readonly List<int> _indices = new();

        public int QuadCount => _vertices.Count / 4;

        internal EffectQuadBuffer(bool reverseWinding = false)
        {
            _reverseWinding = reverseWinding;
        }

        internal void ReserveQuads(int count)
        {
            int vertices = checked(count * 4);
            int indices = checked(count * 6);
            if (_vertices.Capacity < vertices)
                _vertices.Capacity = vertices;
            if (_uv.Capacity < vertices)
                _uv.Capacity = vertices;
            if (_colors.Capacity < vertices)
                _colors.Capacity = vertices;
            if (_indices.Capacity < indices)
                _indices.Capacity = indices;
        }

        public void Clear()
        {
            _vertices.Clear();
            _uv.Clear();
            _colors.Clear();
            _indices.Clear();
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 uv0, Vector2 uv1, Color32 color)
            => Quad(a, b, c, d, uv0, uv1, color, color, color, color);

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 uv0, Vector2 uv1,
            Color32 colorA, Color32 colorB, Color32 colorC, Color32 colorD)
        {
            int n = _vertices.Count;
            _vertices.Add(a);
            _vertices.Add(b);
            _vertices.Add(c);
            _vertices.Add(d);
            _uv.Add(uv0);
            _uv.Add(new Vector2(uv1.x, uv0.y));
            _uv.Add(uv1);
            _uv.Add(new Vector2(uv0.x, uv1.y));
            _colors.Add(colorA);
            _colors.Add(colorB);
            _colors.Add(colorC);
            _colors.Add(colorD);
            _indices.Add(n);
            _indices.Add(n + (_reverseWinding ? 2 : 1));
            _indices.Add(n + (_reverseWinding ? 1 : 2));
            _indices.Add(n);
            _indices.Add(n + (_reverseWinding ? 3 : 2));
            _indices.Add(n + (_reverseWinding ? 2 : 3));
        }

        internal void UploadTo(Mesh mesh, bool keepVertexLayout = true)
        {
            mesh.Clear(keepVertexLayout);
            mesh.SetVertices(_vertices);
            mesh.SetUVs(0, _uv);
            mesh.SetColors(_colors);
            mesh.SetTriangles(_indices, 0, true);
        }
    }

    internal sealed class EffectMeshBuffer : EffectQuadBuffer, IDisposable
    {
        private readonly Mesh _mesh;
        private readonly MeshRenderer _renderer;

        public EffectMeshBuffer(GameObject root, Material material, bool reverseWinding = false)
            : base(reverseWinding)
        {
            _mesh = new Mesh { name = "Original effect mesh", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
            _mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = root.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = material;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.lightProbeUsage = LightProbeUsage.Off;
            _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        public void Upload()
        {
            _renderer.enabled = QuadCount > 0;
            UploadTo(_mesh, keepVertexLayout: false);
        }

        public void Dispose() => EffectResources.Destroy(_mesh);
    }
}
