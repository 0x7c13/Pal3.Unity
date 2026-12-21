// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.Rendering;

    // Work in POL space. Weld positions for curvature only, never weld UV/lightmap islands.
    internal sealed partial class SceneDetailGeometry : MonoBehaviour
    {
        private readonly List<(MeshFilter Filter, Mesh Source, Mesh Rounded)> _bindings = new();

        public int Count => _bindings.Count;

        // Landform and cliffs append bindings in order during preparation.
        // Joinery may then query the same filter for each candidate edge.
        private HashSet<MeshFilter> _filters;
        private int _indexed;

        internal bool Owns(MeshFilter filter)
        {
            if (_bindings.Count == 0)
            {
                return false;
            }
            _filters ??= new HashSet<MeshFilter>(_bindings.Count);
            while (_indexed < _bindings.Count)
            {
                _filters.Add(_bindings[_indexed++].Filter);
            }
            return _filters.Contains(filter);
        }

        private enum Surface
        {
            Building, Rock, Cliff, Shelf, Boulder
        }

        private readonly struct Vertex
        {
            public readonly Vector3 Position;
            public readonly Vector2 Uv;
            public readonly Vector2 Light;
            public readonly Color Color;

            public Vertex(Vector3 p, Vector2 uv, Vector2 light, Color color)
            {
                Position = p;
                Uv = uv;
                Light = light;
                Color = color;
            }

            public Vertex Towards(Vertex b, float t) => new(Vector3.Lerp(Position, b.Position, t),
                Vector2.Lerp(Uv, b.Uv, t), Vector2.Lerp(Light, b.Light, t), Color.Lerp(Color, b.Color, t));
        }

        private sealed class Patch
        {
            public readonly MeshFilter Filter;
            public readonly List<Vertex> Vertices = new();
            public List<int> Faces;

            public bool Modified;

            public Patch(MeshFilter filter)
            {
                Filter = filter;
                var mesh = filter.sharedMesh;
                var points = mesh.vertices;
                var uv = mesh.uv;
                var light = mesh.uv2;
                var colors = mesh.colors32;
                for (int i = 0; i < points.Length; i++)
                {
                    Vertices.Add(new Vertex(points[i], uv[i], light.Length > 0 ? light[i] : uv[i], colors.Length > 0 ? colors[i] : Color.white));
                }
                Faces = new List<int>(mesh.triangles);
            }

            public void Move(int i, Vector3 position)
            {
                var v = Vertices[i];
                Vertices[i] = new Vertex(position, v.Uv, v.Light, v.Color);
                Modified = true;
            }

            public Mesh Bake(SceneDetailLayer owner)
            {
                var mesh = owner.Own(new Mesh { name = "Rounded POL", indexFormat = Vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 });
                mesh.SetVertices(Vertices.ConvertAll(v => v.Position));
                mesh.SetUVs(0, Vertices.ConvertAll(v => v.Uv));
                mesh.SetUVs(1, Vertices.ConvertAll(v => v.Light));
                if (Filter.sharedMesh.HasVertexAttribute(VertexAttribute.Color))
                {
                    mesh.SetColors(Vertices.ConvertAll(v => v.Color));
                }
                mesh.SetTriangles(Faces, 0);
                mesh.RecalculateNormals();
                mesh.UploadMeshData(true);
                return mesh;
            }
        }

        private sealed class Edge
        {
            public int Count;
            public Vector3 Inward;
            public float Span = float.MaxValue;
        }

        private sealed class Corner
        {
            public int Index;
            public Vector3 Offset;
            public bool Boundary;
            public int Degree;
        }

        private sealed class Topology
        {
            private readonly Dictionary<Vector3, Corner> _points = new();
            private readonly Dictionary<(Corner, Corner), Edge> _edges = new();
            private readonly Surface _surface;

            public Topology(Surface surface, List<Patch> patches, float amount)
            {
                _surface = surface;
                foreach (var patch in patches)
                {
                    var faces = patch.Faces;
                    for (int i = 0; i < faces.Count; i += 3)
                    {
                        var a = patch.Vertices[faces[i]].Position;
                        var b = patch.Vertices[faces[i + 1]].Position;
                        var c = patch.Vertices[faces[i + 2]].Position;
                        Record(a, b, c);
                        Record(b, c, a);
                        Record(c, a, b);
                    }
                }
                foreach (var pair in _edges)
                {
                    var (a, b) = pair.Key;
                    var edge = pair.Value;
                    if (edge.Count != 2)
                    {
                        a.Boundary = b.Boundary = true;
                        edge.Inward = Vector3.zero;
                        continue;
                    }
                    // Half-angle fillet on timber. Larger rolls follow the local face size on rock.
                    float radius = surface switch
                    {
                        Surface.Building => Mathf.Min(.135f, edge.Span * .22f),
                        Surface.Rock => Mathf.Min(.38f, edge.Span * .21f),
                        Surface.Boulder => Mathf.Min(.31f, edge.Span * .28f),
                        _ => Mathf.Min(.85f, edge.Span * .21f)
                    };
                    edge.Inward *= amount * radius * (surface == Surface.Building ? .32f : .55f);
                    a.Offset += edge.Inward;
                    b.Offset += edge.Inward;
                    a.Degree++;
                    b.Degree++;
                }
                foreach (var point in _points.Values)
                {
                    point.Offset = point.Boundary ? Vector3.zero : point.Offset * (surface == Surface.Building ? .58f : 2.8f / Mathf.Max(point.Degree, 1));
                }
            }

            private Corner Get(Vector3 p)
            {
                if (!_points.TryGetValue(p, out var corner))
                {
                    corner = new Corner { Index = _points.Count };
                    _points.Add(p, corner);
                }
                return corner;
            }

            private (Corner, Corner) Key(Vector3 a, Vector3 b)
            {
                var x = Get(a);
                var y = Get(b);
                return x.Index < y.Index ? (x, y) : (y, x);
            }

            private void Record(Vector3 a, Vector3 b, Vector3 c)
            {
                var key = Key(a, b);
                if (!_edges.TryGetValue(key, out var edge))
                {
                    edge = new Edge();
                    _edges.Add(key, edge);
                }
                var toward = Vector3.ProjectOnPlane(c - a, b - a);
                edge.Count++;
                edge.Inward += toward.normalized;
                edge.Span = Mathf.Min(edge.Span, Mathf.Min(toward.magnitude, (b - a).magnitude));
            }

            public void Refine(Patch patch)
            {
                var vertices = patch.Vertices;
                int original = vertices.Count;
                var faces = patch.Faces;
                var result = patch.Faces = new List<int>(faces.Count * (_surface == Surface.Building ? 13 : 4));
                var splits = new Dictionary<(int, int), int>();
                int Add(Vertex v, Vector3 shift)
                {
                    vertices.Add(new Vertex(v.Position + shift, v.Uv, v.Light, v.Color));
                    return vertices.Count - 1;
                }
                void Triangle(int a, int b, int c)
                {
                    result.Add(a);
                    result.Add(b);
                    result.Add(c);
                }
                int Split(int i, int j)
                {
                    bool trim = _surface == Surface.Building;
                    var key = trim || i < j ? (i, j) : (j, i);
                    if (splits.TryGetValue(key, out int cached))
                    {
                        return cached;
                    }
                    Vertex a = vertices[i], b = vertices[j];
                    var edge = _edges[Key(a.Position, b.Position)];
                    float t = trim ? Mathf.Min(.29f, .15f / Mathf.Max(.001f, (b.Position - a.Position).magnitude)) : .5f;
                    return splits[key] = Add(a.Towards(b, t), edge.Inward);
                }
                int Inset(int i, int j, int k)
                {
                    var a = vertices[i];
                    float Step(int b) => Mathf.Min(.25f, .16f / Mathf.Max(.001f, Vector3.Distance(a.Position, vertices[b].Position)));
                    float x = Step(j), y = Step(k);
                    return Add(a.Towards(vertices[j], x / (1 - y)).Towards(vertices[k], y), Vector3.zero);
                }
                void Strip(int a, int b, int x, int y)
                {
                    int u = Split(a, b), v = Split(b, a);
                    Triangle(a, u, x);
                    Triangle(u, v, y);
                    Triangle(u, y, x);
                    Triangle(v, b, y);
                }
                for (int i = 0; i < faces.Count; i += 3)
                {
                    int a = faces[i], b = faces[i + 1], c = faces[i + 2];
                    if (_surface == Surface.Building)
                    {
                        int x = Inset(a, b, c), y = Inset(b, c, a), z = Inset(c, a, b);
                        Strip(a, b, x, y);
                        Strip(b, c, y, z);
                        Strip(c, a, z, x);
                        Triangle(x, y, z);
                    }
                    else
                    {
                        int u = Split(a, b), v = Split(b, c), w = Split(c, a);
                        Triangle(a, u, w);
                        Triangle(u, b, v);
                        Triangle(w, v, c);
                        Triangle(u, v, w);
                    }
                }
                for (int i = 0; i < original; i++)
                {
                    var v = vertices[i];
                    if (_points.TryGetValue(v.Position, out var p))
                    {
                        vertices[i] = new Vertex(v.Position + p.Offset, v.Uv, v.Light, v.Color);
                    }
                }
            }
        }

        internal void Prepare(SceneDetailLayer owner, PolyModelRenderer model, SceneDetailProfile profile, float amount = 1)
        {
            var selected = new Dictionary<Texture, Surface>();
            foreach (var pair in model.SourceTextures)
            {
                var rule = profile.SurfaceFor(pair.Key);
                if (rule.geometry > 0 && pair.Value?.NativeObject is Texture tex)
                {
                    selected[tex] = (Surface)(rule.geometry - 1);
                }
            }
            var groups = new Dictionary<Surface, List<Patch>>();
            foreach (var target in owner.Sources(model))
            {
                if (target.shadowCastingMode == ShadowCastingMode.ShadowsOnly || target.sharedMaterial == null || owner.Replaced(target)
                    || target.sharedMaterial.mainTexture is not Texture tex || !selected.TryGetValue(tex, out var kind))
                {
                    continue;
                }
                var filter = target.GetComponent<MeshFilter>();
                if (filter == null || Owns(filter) || filter.sharedMesh == null || !filter.sharedMesh.isReadable || filter.sharedMesh.subMeshCount != 1)
                {
                    continue;
                }
                if (!groups.TryGetValue(kind, out var patches))
                {
                    groups.Add(kind, patches = new());
                }
                if (kind != Surface.Boulder || filter.sharedMesh.GetIndexCount(0) is 120 or 54)
                    patches.Add(new Patch(filter));
            }
            if (groups.Remove(Surface.Shelf, out var tops) && groups.TryGetValue(Surface.Cliff, out var banks))
            {
                RoundBanks(tops, banks, amount);
                foreach (var patch in tops)
                {
                    if (patch.Modified)
                        _bindings.Add((patch.Filter, patch.Filter.sharedMesh, patch.Bake(owner)));
                }
            }
            foreach (var group in groups)
            {
                for (int i = 0; i < (group.Key == Surface.Rock ? 2 : 1); i++)
                {
                    var topology = new Topology(group.Key, group.Value, amount);
                    foreach (var patch in group.Value)
                    {
                        topology.Refine(patch);
                    }
                }
                foreach (var patch in group.Value)
                {
                    if (group.Key == Surface.Boulder)
                        WeatherRock(patch);
                    _bindings.Add((patch.Filter, patch.Filter.sharedMesh, patch.Bake(owner)));
                }
            }
        }

        private void OnEnable()
        {
            _filters = null;
            _indexed = 0;
            foreach (var item in _bindings)
            {
                if (item.Filter != null && item.Filter.sharedMesh == item.Source)
                {
                    item.Filter.sharedMesh = item.Rounded;
                }
            }
        }

        private void OnDisable()
        {
            foreach (var item in _bindings)
            {
                if (item.Filter != null && item.Filter.sharedMesh == item.Rounded)
                {
                    item.Filter.sharedMesh = item.Source;
                }
            }
        }
    }
}
