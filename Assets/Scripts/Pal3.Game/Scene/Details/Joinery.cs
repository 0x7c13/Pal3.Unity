// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.Rendering;

    // Recipes select edges, not vertex indices. POL combines faces differently
    // depending on the active lighting and renderer. Verify both sides again.
    internal sealed class Joinery
    {
        private readonly string[] _names;
        private readonly ArraySegment<byte> _recipes;

        private Joinery(string[] names, ArraySegment<byte> recipes)
        {
            _names = names;
            _recipes = recipes;
        }

        internal static Dictionary<string, Joinery> Read(byte[] data)
        {
            var maps = new Dictionary<string, Joinery>(StringComparer.OrdinalIgnoreCase);
            using var input = new BinaryReader(new MemoryStream(data));
            var stream = input.BaseStream;
            if (data.Length <= 4 || input.ReadUInt32() != 0x31524e4a)
            {
                throw new InvalidDataException("无效建筑边缘表");
            }
            while (stream.Position < data.Length)
            {
                if (data.Length - stream.Position < 4)
                {
                    throw new InvalidDataException("建筑边缘表头缺失");
                }
                int size = input.ReadUInt16();
                int count = input.ReadUInt16();
                if (count is < 1 or > 3900 || size < 1 || size + count * 9 > data.Length - stream.Position)
                {
                    throw new InvalidDataException("建筑边缘表越界");
                }
                var names = Encoding.UTF8.GetString(input.ReadBytes(size)).Split('\n');
                var list = new ArraySegment<byte>(data, (int)stream.Position, count * 9);
                if (names.Length < 2 || names.Length > 2049 || !maps.TryAdd(names[0], new Joinery(names, list)))
                {
                    throw new InvalidDataException("建筑边缘材质缺失或重复");
                }
                for (int i = 8; i < list.Count; i += 9)
                {
                    if (list[i] is < 1 or > 5)
                    {
                        throw new InvalidDataException("未知建筑边缘类型");
                    }
                }
                stream.Position += list.Count;
            }
            return maps;
        }

        internal Builder ForModel(PolyModelRenderer model)
        {
            var names = new HashSet<string>(_names, StringComparer.OrdinalIgnoreCase);
            var textures = new HashSet<Texture>();
            foreach (var pair in model.SourceTextures)
            {
                if (names.Contains(pair.Key) && pair.Value?.NativeObject is Texture t)
                {
                    textures.Add(t);
                }
            }
            return new Builder(textures, _recipes);
        }

        internal static uint Point(Vector3 p)
        {
            unchecked
            {
                return (uint)(Mathf.RoundToInt(p.x * 256) * 73856093 ^
                    Mathf.RoundToInt(p.y * 256) * 19349663 ^ Mathf.RoundToInt(p.z * 256) * 83492791);
            }
        }

        internal static ulong Key(uint a, uint b) => a < b ? ((ulong)a << 32) | b : ((ulong)b << 32) | a;

        private sealed class Selection
        {
            public int Kind;
            public int Hits;
            public Side First;
            public Side Second;
        }

        internal sealed class Builder
        {
            private readonly HashSet<Texture> _textures;
            private readonly Dictionary<ulong, Selection> _edges;
            private readonly List<Part> _parts = new();
            private readonly List<uint> _points = new();
            private int _faces;
            private int _scanned;

            internal Builder(HashSet<Texture> textures, ArraySegment<byte> recipes)
            {
                _textures = textures;
                _edges = new Dictionary<ulong, Selection>(recipes.Count / 9);
                for (int i = 0; i < recipes.Count; i += 9)
                {
                    ulong key = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(recipes.AsSpan(i, 8));
                    _edges.TryAdd(key, new Selection { Kind = recipes[i + 8] });
                }
            }

            internal void Scan(MeshRenderer renderer, Texture source)
            {
                if (!renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh is not Mesh mesh ||
                    mesh.subMeshCount != 1 || !mesh.isReadable || mesh.GetTopology(0) != MeshTopology.Triangles)
                {
                    return;
                }
                int count = (int)mesh.GetIndexCount(0) / 3;
                _faces += count;
                if (!_textures.Contains(source) || count + _scanned > 65000 ||
                    !mesh.HasVertexAttribute(VertexAttribute.Normal) || !mesh.HasVertexAttribute(VertexAttribute.TexCoord0) ||
                    mesh.HasVertexAttribute(VertexAttribute.TexCoord2))
                {
                    return;
                }
                _scanned += count;
                var part = new Part(filter, mesh);
                _points.Clear();
                foreach (var point in part.Vertices)
                {
                    _points.Add(Point(point));
                }
                var indices = part.Indices;
                int hits = 0;
                for (int i = 0; i < indices.Count; i += 3)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        int a = indices[i + k];
                        int b = indices[i + (k + 1) % 3];
                        if (!_edges.TryGetValue(Key(_points[a], _points[b]), out var edge))
                        {
                            continue;
                        }
                        hits++;
                        var side = new Side(part, i, a, b, indices[i + (k + 2) % 3]);
                        if (++edge.Hits == 1)
                        {
                            edge.First = side;
                        }
                        else if (edge.Hits == 2)
                        {
                            edge.Second = side;
                        }
                    }
                }
                if (hits > 0)
                {
                    _parts.Add(part);
                }
            }

            internal void Bake(SceneDetailLayer owner, List<(MeshFilter, Mesh, Mesh)> bindings)
            {
                int extra = 0;
                int budget = Math.Min(5200, _faces * 20 / 100);
                var cliffs = owner.GetComponent<SceneDetailGeometry>();
                foreach (var edge in _edges.Values)
                {
                    bool hem = edge.Kind == 5;
                    int cost = hem ? 2 : 12;
                    if (edge.Hits != (hem ? 1 : 2) || extra + cost > budget || !edge.First.Available(cliffs) ||
                        (!hem && !edge.Second.Available(cliffs)))
                    {
                        continue;
                    }
                    bool success = hem ? edge.First.Hem() : edge.First.Round(edge.Second, edge.Kind);
                    if (success)
                    {
                        extra += cost;
                    }
                }
                foreach (var part in _parts)
                {
                    if (part.Changed)
                    {
                        bindings.Add((part.Filter, part.Mesh, part.Bake(owner)));
                    }
                }
            }
        }

        private sealed class Part
        {
            public readonly MeshFilter Filter;
            public readonly Mesh Mesh;
            public readonly List<Vector3> Vertices = new();
            public readonly List<int> Indices = new();
            public readonly HashSet<int> Taken = new();
            private readonly List<Vector2> _uv = new();
            private readonly List<Vector2> _light = new();
            private readonly List<Vector3> _normals = new();
            private readonly List<Color32> _colors = new();
            private readonly List<Vector3> _wear = new();

            public bool Changed => Taken.Count != 0;

            public Part(MeshFilter filter, Mesh mesh)
            {
                Filter = filter;
                Mesh = mesh;
                mesh.GetVertices(Vertices);
                mesh.GetTriangles(Indices, 0);
            }

            public int Add(Side s, Vector3 position, Vector3 normal, float b, float c, float wear)
            {
                if (_wear.Count == 0)
                {
                    Mesh.GetNormals(_normals);
                    Mesh.GetUVs(0, _uv);
                    Mesh.GetUVs(1, _light);
                    Mesh.GetColors(_colors);
                    for (int i = 0; i < Vertices.Count; i++)
                    {
                        _wear.Add(Vector3.zero);
                    }
                }
                float a = 1 - b - c;
                Vector2 Sample(List<Vector2> data) => a * data[s.A] + b * data[s.B] + c * data[s.C];
                int id = Vertices.Count;
                Vertices.Add(position);
                // Keep the painted facet shading away from the lip.
                if (wear == 0)
                {
                    var source = a * _normals[s.A] + b * _normals[s.B] + c * _normals[s.C];
                    normal = source.sqrMagnitude > .001f ? source.normalized : normal;
                }
                _normals.Add(normal);
                _uv.Add(Sample(_uv));
                if (_light.Count > 0)
                {
                    _light.Add(Sample(_light));
                }
                if (_colors.Count > 0)
                {
                    _colors.Add(a * (Color)_colors[s.A] + b * (Color)_colors[s.B] + c * (Color)_colors[s.C]);
                }
                // POL UVs have two components. Tag the third explicitly so a
                // fallback UV stream on an unmodified mesh cannot add wear.
                _wear.Add(new Vector3(wear, 0, 2));
                return id;
            }

            public void Triangle(int a, int b, int c)
            {
                Indices.Add(a);
                Indices.Add(b);
                Indices.Add(c);
            }

            public Mesh Bake(SceneDetailLayer owner)
            {
                var mesh = owner.Own(new Mesh { name = "Architectural trim", indexFormat = Vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 });
                mesh.SetVertices(Vertices);
                mesh.SetNormals(_normals);
                mesh.SetUVs(0, _uv);
                if (_light.Count > 0)
                {
                    mesh.SetUVs(1, _light);
                }
                if (_colors.Count > 0)
                {
                    mesh.SetColors(_colors);
                }
                mesh.SetUVs(2, _wear);
                mesh.SetTriangles(Indices, 0);
                mesh.UploadMeshData(true);
                return mesh;
            }
        }

        private readonly struct Side
        {
            private readonly Part _part;
            private readonly int _start;
            public readonly int A;
            public readonly int B;
            public readonly int C;

            public Side(Part part, int start, int a, int b, int c)
            {
                _part = part;
                _start = start;
                A = a;
                B = b;
                C = c;
            }

            private Vector3 Start => _part.Vertices[A];
            private Vector3 End => _part.Vertices[B];
            private Vector3 Third => _part.Vertices[C];
            private Vector3 Normal => Vector3.Cross(End - Start, Third - Start).normalized;

            public bool Available(SceneDetailGeometry cliffs) =>
                !_part.Taken.Contains(_start) && (cliffs == null || !cliffs.Owns(_part.Filter));

            // Keep both old end points. The strip tapers to zero at each junction,
            // so neighbours, UV islands and material groups need no extra stitching.
            public bool Round(Side other, int kind)
            {
                if ((Start - other.End).sqrMagnitude > .000004f || (End - other.Start).sqrMagnitude > .000004f ||
                    (_part == other._part && _start == other._start) ||
                    _part.Filter.transform.localToWorldMatrix != other._part.Filter.transform.localToWorldMatrix)
                {
                    return false;
                }
                var axis = End - Start;
                float length = axis.magnitude;
                var n = Normal;
                var m = other.Normal;
                if (length < .8f || length > 22.01f || Vector3.Dot(n, m) is < -.59f or > .46f ||
                    Vector3.Dot(n, other.Third - Start) >= -.05f || Vector3.Dot(m, Third - Start) >= -.05f)
                {
                    return false;
                }
                axis /= length;
                var left = Vector3.Cross(n, axis);
                var right = Vector3.Cross(axis, m);
                float h = Vector3.Dot(Third - Start, left);
                float g = Vector3.Dot(other.Third - End, right);
                if (h < .14f || g < .14f)
                {
                    return false;
                }
                float reach = kind switch
                {
                    1 => .132f,
                    2 => .15f,
                    3 => .142f,
                    _ => .17f
                };
                float width = Mathf.Min(reach, Mathf.Min(length * .12f, Mathf.Min(h, g) * .315f));
                float x = Vector3.Dot(Third - Start, axis) / length;
                float y = Vector3.Dot(other.Third - End, -axis) / length;
                // Limit the shoulder to the intersection of both projected triangles.
                // This also bounds barycentric weights for very oblique faces.
                float near = Mathf.Max(x / h, (1 - y) / g);
                float far = Mathf.Max((1 - x) / h, y / g);
                width = Mathf.Min(width, .4f / Mathf.Max(near, far));
                if (!(width > .024f))
                {
                    return false;
                }
                float a = Mathf.Max(.045f, width * near + .007f);
                float b = Mathf.Max(.045f, width * far + .007f);
                var ridge = (left + right) * (width * .32f);
                var p = Start + axis * (length * a) + ridge;
                var q = End - axis * (length * b) + ridge;
                var smooth = (n + m).normalized;
                Strip(a, b, p, q, left * width, smooth, width / h, x);
                other.Strip(b, a, q, p, right * width, smooth, width / g, y);
                return true;
            }

            private void Strip(float a, float b, Vector3 p, Vector3 q, Vector3 inset, Vector3 smooth, float depth, float projection)
            {
                var mesh = _part;
                var n = Normal;
                int i = mesh.Add(this, p, smooth, a, 0, 1);
                int j = mesh.Add(this, q, smooth, 1 - b, 0, 1);
                int k = mesh.Add(this, Vector3.Lerp(Start, End, a) + inset, n, a - projection * depth, depth, 0);
                int l = mesh.Add(this, Vector3.Lerp(Start, End, 1 - b) + inset, n, 1 - b - projection * depth, depth, 0);
                mesh.Taken.Add(_start);
                mesh.Indices[_start] = A;
                mesh.Indices[_start + 1] = k;
                mesh.Indices[_start + 2] = C;
                mesh.Triangle(k, l, C);
                mesh.Triangle(l, B, C);
                mesh.Triangle(A, i, k);
                mesh.Triangle(i, j, l);
                mesh.Triangle(i, l, k);
                mesh.Triangle(j, B, l);
            }

            public bool Hem()
            {
                var edge = End - Start;
                float length = edge.magnitude;
                var normal = Normal;
                var inward = Vector3.Cross(normal, edge.normalized);
                float span = Vector3.Dot(Third - Start, inward);
                if (length < 1.7f || length > 22.01f || Mathf.Abs(edge.y) > .11f * length ||
                    normal.y is < .57f or > .97f || span < .79f || inward.y < .21f)
                {
                    return false;
                }
                float depth = Mathf.Min(.12f, span * .085f);
                var down = Vector3.down * depth;
                var outside = Vector3.Cross(-edge, down).normalized;
                var mesh = _part;
                float t = Mathf.Min(.06f, depth / span);
                int i = mesh.Add(this, Start, outside, 0, 0, .3f);
                int j = mesh.Add(this, End, outside, 1, 0, .3f);
                int k = mesh.Add(this, Start + down, outside, 0, t, -1);
                int l = mesh.Add(this, End + down, outside, 1 - t, t, -1);
                mesh.Taken.Add(_start);
                mesh.Triangle(j, i, k);
                mesh.Triangle(j, k, l);
                return true;
            }
        }
    }
}
