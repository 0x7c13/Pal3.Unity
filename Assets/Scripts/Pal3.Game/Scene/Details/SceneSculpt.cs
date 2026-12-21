// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.Rendering;

    internal sealed partial class SceneDetailForest
    {
        private readonly List<(Mesh Mesh, Material Material)> _leafTips = new();
        private static readonly int TipEye = Shader.PropertyToID("_TipEye");
        private MaterialPropertyBlock _tipProperties;
        private float _tipLimitSquared;

        // Only the tiny folded leaves retire. Trunks and the curved
        // canopy layers remain ordinary renderers and always cast their shadows.
        private void DrawTips(UnityEngine.Camera camera, Matrix4x4 world)
        {
            if (_leafTips.Count == 0)
            {
                return;
            }
            var eye = transform.InverseTransformPoint(camera.transform.position);
            float scale = SceneDetailLayer.LodScale(camera) * world.GetColumn(0).magnitude;
            _tipProperties ??= new MaterialPropertyBlock();
            _tipProperties.SetVector(TipEye, new Vector4(eye.x, eye.y, eye.z, scale));
            foreach (var (mesh, material) in _leafTips)
            {
                Bounds bounds = mesh.bounds;
                if (bounds.SqrDistance(eye) * scale * scale > _tipLimitSquared)
                {
                    continue;
                }
                var settings = new RenderParams(material)
                {
                    camera = camera,
                    layer = gameObject.layer,
                    shadowCastingMode = ShadowCastingMode.On,
                    receiveShadows = true,
                    matProps = _tipProperties,
                    lightProbeUsage = LightProbeUsage.Off,
                    motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
                };
                Graphics.RenderMesh(settings, mesh, 0, world);
            }
        }

        internal int SculptFaces
        {
            get; private set;
        }

        internal void Sculpt(SceneDetailLayer owner, PolyModelRenderer model, PolFile pol, ScnSceneInfo info, ScenePackRule rule)
        {
            float end = rule.render?.TipEnd ?? 48;
            _tipLimitSquared = (end + 1) * (end + 1);
            var map = rule.table.Find(info);
            Texture2D sprigs = null;
            Texture2D timber = null;
            Reduction reduction = null;
            foreach (var pair in model.SourceTextures)
            {
                if (!map.TryGetValue(pair.Key, out string value) || pair.Value?.NativeObject is not Texture atlas || atlas.width < 32)
                {
                    continue;
                }
                if (!owner.TryGetSources(model, atlas, out var targets) || targets.Exists(owner.Replaced))
                {
                    continue;
                }
                if (value is "fallen" or "stump")
                {
                    if (timber == null)
                    {
                        timber = owner.Own(new Texture2D(512, 512, TextureFormat.RGBA32, true));
                        timber.SetPixelData(rule.timber, 0);
                        timber.filterMode = FilterMode.Trilinear;
                        timber.anisoLevel = 4;
                        timber.Apply(true, true);
                    }
                    if (SculptTimber(owner, pol, pair.Key, value == "stump", timber))
                    {
                        owner.Reserve(targets);
                        _originals.AddRange(targets);
                    }
                    continue;
                }
                var cells = new Dictionary<Vector2Int, (List<Vector3> pos, List<Vector2> uv)>();
                int vertices = 0;
                foreach (var node in pol.Meshes)
                {
                    foreach (var part in node.Textures)
                    {
                        string[] names = part.Material.TextureFileNames;
                        int slot = names.Length == 1 ? 0 : 1;
                        if (names.Length <= slot || !string.Equals(names[slot], pair.Key, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        int[] indices = part.GameBoxTriangles;
                        if (indices.Length == 0 || (vertices += indices.Length) > 180000)
                        {
                            continue;
                        }
                        var positions = node.VertexInfo.GameBoxPositions;
                        var origin = positions[indices[0]].ToUnityPosition();
                        var cell = new Vector2Int(Mathf.FloorToInt(origin.x / 24), Mathf.FloorToInt(origin.z / 24));
                        if (!cells.TryGetValue(cell, out var group))
                        {
                            cells.Add(cell, group = (new(), new()));
                        }
                        foreach (int index in indices)
                        {
                            group.pos.Add(positions[index].ToUnityPosition());
                            group.uv.Add(node.VertexInfo.Uvs[slot][index].ToUnityVector2());
                        }
                    }
                }
                if (cells.Count == 0 || vertices > 180000)
                {
                    continue;
                }
                sprigs ??= Resources.Load<Texture2D>("SceneDetails/Sprigs");
                if (sprigs == null)
                {
                    continue;
                }
                byte[] recipe = Convert.FromBase64String(value.Substring(1).Replace('_', '/'));
                var mat = owner.CreateMaterial("Grove");
                mat.EnableKeyword("PAL3_CANOPY");
                mat.SetTexture("_Sprays", atlas);
                mat.SetTexture("_Sprigs", sprigs);
                mat.SetColor("_Accent", new Color32(recipe[6], recipe[7], recipe[8], 255));
                mat.SetFloat("_LeafShade", rule.render?.Shade ?? .34f);
                mat.SetVector("_TipRange", new Vector4(rule.render?.TipStart ?? 26, end, 0, 0));
                var sources = cells.Values.ToArray();
                var groups = new Branches[sources.Length];
                void Generate(int i) => groups[i] = Refine(sources[i].pos.ToArray(), sources[i].uv.ToArray(), recipe);
#if !UNITY_WEBGL || UNITY_EDITOR
                if (vertices >= 900 && sources.Length > 1)
                {
                    Parallel.For(0, sources.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, Generate);
                }
                else
#endif
                {
                    for (int i = 0; i < sources.Length; i++)
                    {
                        Generate(i);
                    }
                }
                Material tips = null;
                foreach (var group in groups)
                {
                    if (group.Tips.Points.Count > 0)
                    {
                        if (tips == null)
                        {
                            tips = owner.Own(new Material(mat));
                            tips.EnableKeyword("PAL3_TIPS");
                        }
                        var leaves = group.Tips.Create(owner);
                        SculptFaces += (int)leaves.GetIndexCount(0) / 3;
                        leaves.UploadMeshData(true);
                        _leafTips.Add((leaves, tips));
                    }
                    var mesh = group.Main.Create(owner);
                    SculptFaces += (int)mesh.GetIndexCount(0) / 3;
                    var go = new GameObject("枝影 " + pair.Key);
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var close = go.AddComponent<MeshRenderer>();
                    close.sharedMaterial = mat;
                    if (group.Main.Coarse.Count > 0 && group.Main.Coarse.Count * 4 < group.Main.Faces.Count * 3)
                    {
                        var far = new GameObject("远景");
                        far.transform.SetParent(go.transform, false);
                        var reduced = (reduction ??= new Reduction()).Create(owner, group.Main, mesh);
                        reduced.UploadMeshData(true);
                        far.AddComponent<MeshFilter>().sharedMesh = reduced;
                        var distant = far.AddComponent<MeshRenderer>();
                        distant.sharedMaterial = mat;

                        // Unity selects one renderer for the entire crown cell, including shadows.
                        // Include its radius so a nearby tree cannot lose detail in a wide cell.
                        var lod = go.AddComponent<LODGroup>();
                        float radius = mesh.bounds.extents.magnitude;
                        lod.localReferencePoint = mesh.bounds.center;
                        lod.size = 2 * radius;
                        float threshold = lod.size * QualitySettings.lodBias / (.87f * (radius + 38));
                        lod.SetLODs(new[]
                        {
                            new LOD(Mathf.Clamp(threshold, .001f, .95f), new Renderer[] { close }),
                            new LOD(0, new Renderer[] { distant })
                        });
                    }
                    mesh.UploadMeshData(true);
                    Count++;
                }
                owner.Reserve(targets);
                _originals.AddRange(targets);
            }
        }

        private sealed class Branches
        {
            internal readonly Geometry Main = new();
            internal readonly Geometry Tips = new();
        }

        private sealed class Geometry
        {
            internal readonly List<Vector3> Points = new();
            internal readonly List<Vector3> UV = new();
            internal readonly List<Vector4> Anchors = new();
            internal readonly List<Color32> Colors = new();
            internal readonly List<int> Faces = new();

            internal readonly List<int> Coarse = new();

            internal void CoarseTriangle(int a, int b, int c)
            {
                Coarse.Add(a);
                Coarse.Add(b);
                Coarse.Add(c);
            }

            internal void Reserve(int vertices, int indices, int coarse, bool anchors = false)
            {
                Points.Capacity = Math.Max(Points.Capacity, Points.Count + vertices);
                UV.Capacity = Points.Capacity;
                Colors.Capacity = Points.Capacity;
                Faces.Capacity = Math.Max(Faces.Capacity, Faces.Count + indices);
                Coarse.Capacity = Math.Max(Coarse.Capacity, Coarse.Count + coarse);
                if (anchors)
                {
                    Anchors.Capacity = Points.Capacity;
                }
            }

            internal void Triangle(int a, int b, int c)
            {
                Faces.Add(a);
                Faces.Add(b);
                Faces.Add(c);
            }

            internal Mesh Create(SceneDetailLayer owner, List<Vector3> normals = null)
            {
                var mesh = owner.Own(new Mesh());
                mesh.name = "枝影";
                mesh.indexFormat = Points.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.SetVertices(Points);
                mesh.SetUVs(0, UV);
                if (Anchors.Count != 0)
                {
                    mesh.SetUVs(1, Anchors);
                }
                mesh.SetColors(Colors);
                mesh.SetTriangles(Faces, 0);
                if (normals == null)
                {
                    mesh.RecalculateNormals();
                }
                else
                {
                    mesh.SetNormals(normals);
                }
                var bounds = mesh.bounds;
                bounds.Expand(.4f);
                mesh.bounds = bounds;
                return mesh;
            }
        }

        // Unity copies the buffers in Create. Reuse one set of scratch lists for
        // all distant meshes in this forest, without retaining them across scenes.
        private sealed class Reduction
        {
            private readonly Geometry _compact = new();
            private readonly List<Vector3> _normals = new();
            private readonly List<Vector3> _shared = new();
            private int[] _remap = Array.Empty<int>();

            internal Mesh Create(SceneDetailLayer owner, Geometry geometry, Mesh source)
            {
                int count = geometry.Points.Count;
                if (_remap.Length < count)
                {
                    _remap = new int[Mathf.NextPowerOfTwo(count)];
                }
                else
                {
                    Array.Clear(_remap, 0, count);
                }
                _compact.Points.Clear();
                _compact.UV.Clear();
                _compact.Colors.Clear();
                _compact.Faces.Clear();
                _shared.Clear();
                source.GetNormals(_normals);
                foreach (int i in geometry.Coarse)
                {
                    if (_remap[i] == 0)
                    {
                        _compact.Points.Add(geometry.Points[i]);
                        _compact.UV.Add(geometry.UV[i]);
                        _compact.Colors.Add(geometry.Colors[i]);
                        _shared.Add(_normals[i]);
                        _remap[i] = _compact.Points.Count;
                    }
                    _compact.Faces.Add(_remap[i] - 1);
                }
                var reduced = _compact.Create(owner, _shared);
                reduced.bounds = source.bounds;
                return reduced;
            }
        }

        private struct Fan
        {
            internal Bounds Bounds;
            internal int Faces;

            internal bool CanGrow(int kind)
            {
                var size = Bounds.size;
                float span = Mathf.Max(size.x, size.z);
                return kind < 16 && Faces >= 2 && span > .28f && span < 25 && size.y < 20;
            }

            internal void Add(Vector3 a, Vector3 b, Vector3 c)
            {
                if (Faces++ == 0)
                {
                    Bounds = new Bounds(a, Vector3.zero);
                }
                Bounds.Encapsulate(a);
                Bounds.Encapsulate(b);
                Bounds.Encapsulate(c);
            }
        }

        // Trace a short support to the closest trunk edge. Use a horizontal
        // index so a grove does not compare every sprig to every bamboo pole.
        private sealed class Twigs
        {
            private readonly Dictionary<Vector2Int, List<(Vector3 A, Vector3 D)>> _edges = new();

            private static Vector2Int Cell(Vector3 p) => new(Mathf.FloorToInt(p.x / 4), Mathf.FloorToInt(p.z / 4));

            internal void Register(Vector3 a, Vector3 b)
            {
                if (a.y >= b.y || (b - a).sqrMagnitude < .04f)
                {
                    return;
                }
                var key = Cell((a + b) * .5f);
                if (!_edges.TryGetValue(key, out var list))
                {
                    _edges.Add(key, list = new());
                }
                list.Add((a, b - a));
            }

            internal void Connect(Geometry mesh, Vector3 tip, float radius, bool bamboo)
            {
                float length = Mathf.Min(radius * 1.36f, 3.7f);
                float best = length * length;
                var target = tip - Vector3.up * Mathf.Min(radius * .29f, .58f);
                var root = tip;
                var key = Cell(target);
                for (int x = -1; x <= 1; x++)
                {
                    for (int z = -1; z <= 1; z++)
                    {
                        if (!_edges.TryGetValue(key + new Vector2Int(x, z), out var list))
                        {
                            continue;
                        }
                        foreach (var (a, d) in list)
                        {
                            var q = a + d * Mathf.Clamp01(Vector3.Dot(target - a, d) / d.sqrMagnitude);
                            float distance = (q - target).sqrMagnitude;
                            if (distance < best)
                            {
                                best = distance;
                                root = q;
                            }
                        }
                    }
                }
                var axis = tip - root;
                if (axis.sqrMagnitude < .018f)
                {
                    return;
                }
                var side = Vector3.Cross(axis, Vector3.up);
                if (side.sqrMagnitude < .0001f)
                {
                    side = Vector3.right;
                }
                side.Normalize();
                var up = Vector3.Cross(side, axis).normalized;
                int first = mesh.Points.Count;
                float width = Mathf.Min(radius * .034f, bamboo ? .028f : .085f);
                for (int ring = 0; ring < 3; ring++)
                {
                    float t = ring * .5f;
                    var p = Vector3.Lerp(root, tip, t) + up * (ring == 1 ? width * 1.9f : 0);
                    for (int i = 0; i < 3; i++)
                    {
                        var radial = i == 0 ? up : side * (i == 1 ? .866f : -.866f) - up * .5f;
                        mesh.Points.Add(p + radial * (width * (1 - .8f * t)));
                        mesh.UV.Add(new Vector3(0, 0, 2));
                        mesh.Colors.Add(bamboo ? new Color32(66, 83, 42, 0) : new Color32(74, 51, 32, 0));
                        if (ring > 0)
                        {
                            int a = first + ring * 3 + i;
                            int b = first + ring * 3 + (i + 1) % 3;
                            mesh.Triangle(a - 3, b - 3, a);
                            mesh.Triangle(a, b - 3, b);
                            if (ring == 2)
                            {
                                mesh.CoarseTriangle(a - 6, b - 6, a);
                                mesh.CoarseTriangle(a, b - 6, b);
                            }
                        }
                    }
                }
            }
        }

        // Each culm ends in a long cone with three different UVs at its apex.
        // Shorten it as a unit, bending its last internode into a leafy crown.
        private static void FinishBamboo(Geometry mesh, Vector3[] p, Vector2[] uv, byte[] recipe)
        {
            var rings = new Dictionary<Vector3, Fan>();
            for (int i = 0; i < p.Length; i++)
            {
                if (uv[i].x >= .14f || uv[i].y < .90f)
                {
                    continue;
                }
                int face = i - i % 3;
                var a = p[face + (i + 1) % 3];
                var b = p[face + (i + 2) % 3];
                if (Mathf.Max(a.y, b.y) >= p[i].y - .5f)
                {
                    continue;
                }
                rings.TryGetValue(p[i], out var ring);
                ring.Add(a, b, a);
                rings[p[i]] = ring;
            }
            var tops = new Dictionary<Vector3, Vector3>();
            // Three four-segment sprays per eligible culm.
            int crowns = rings.Values.Count(ring => ring.Faces == 3);
            mesh.Reserve(45 * crowns, 144 * crowns, 72 * crowns);
            foreach (var pair in rings)
            {
                if (pair.Value.Faces != 3)
                {
                    continue;
                }
                var top = pair.Key;
                var joint = pair.Value.Bounds.center;
                float seed = Mathf.Repeat(top.x * 1.83f + top.z * 3.29f, 1);
                var fork = Vector3.Lerp(joint, top, .64f + .075f * seed);
                tops.Add(top, fork);
                float span = (top.y - joint.y) * .32f;
                var tint = new Vector3(recipe[3], recipe[4], recipe[5]);
                for (int j = 0; j < 3; j++)
                {
                    float angle = seed * 6.283185f + j * 2.4f;
                    var axis = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                    var side = new Vector3(-axis.z, .21f * Mathf.Sin(angle), axis.x);
                    var end = fork + (axis * (.52f + j * .16f) + Vector3.up * (.66f - .34f * j)) * span;
                    Spray(mesh, fork, end, side * (span * .39f), span * .19f, 4 + j % 2,
                        tint * (1.04f - j * .09f), 178, false);
                }
            }
            for (int i = 0; i < p.Length; i++)
            {
                if (tops.TryGetValue(p[i], out var fork))
                {
                    p[i] = fork;
                }
            }
        }

        // Keep bark smooth across UV seams, but join leaf cards only at a
        // shared position AND UV. Two crossed cards may share a world pivot.
        private static Branches Refine(Vector3[] p, Vector2[] uv, byte[] recipe)
        {
            var result = new Branches();
            var main = result.Main;
            var normals = new Dictionary<Vector3, Vector3>();
            var corners = new Dictionary<(Vector3, Vector2), int>();
            var parent = new int[p.Length / 3];
            var fans = new Fan[parent.Length];
            int kind = recipe[0];
            if (kind == 4)
            {
                FinishBamboo(main, p, uv, recipe);
            }
            var supports = (kind is 0 or 1 or 2 or 4 or 5 or 6 or 10 or 11) && recipe[9] == 0 ? new Twigs() : null;
            float low = recipe[1] / 255f;
            float high = recipe[2] / 255f;
            int Root(int i)
            {
                while (parent[i] != i)
                {
                    parent[i] = parent[parent[i]];
                    i = parent[i];
                }
                return i;
            }
            for (int i = 0; i < p.Length; i += 3)
            {
                int face = i / 3;
                float u = (uv[i].x + uv[i + 1].x + uv[i + 2].x) / 3;
                bool leaf = kind != 17 && (low == 0 || u >= low) && (high == 1 || u <= high);
                if (leaf && recipe[10] > 0 && u < recipe[10] / 255f)
                {
                    leaf = (uv[i].y + uv[i + 1].y + uv[i + 2].y) / 3 >= recipe[11] / 255f;
                }
                parent[face] = leaf ? face : -1;
                if (!leaf)
                {
                    var normal = Vector3.Cross(p[i + 1] - p[i], p[i + 2] - p[i]).normalized;
                    for (int j = i; j < i + 3; j++)
                    {
                        supports?.Register(p[j], p[i + (j - i + 1) % 3]);
                        normals.TryGetValue(p[j], out var sum);
                        normals[p[j]] = sum + normal;
                    }
                }
                else if (kind < 16)
                {
                    for (int j = i; j < i + 3; j++)
                    {
                        var key = (p[j], uv[j]);
                        if (corners.TryGetValue(key, out int other))
                        {
                            parent[Root(other)] = face;
                        }
                        else
                        {
                            corners.Add(key, face);
                        }
                    }
                }
            }
            for (int i = 0; i < p.Length; i += 3)
            {
                if (parent[i / 3] >= 0)
                {
                    fans[Root(i / 3)].Add(p[i], p[i + 1], p[i + 2]);
                }
            }
            // Count connected crowns once. A fan may contain many triangles,
            // but only its root emits sprays. Reserve their buffers before growth.
            int vertices = 0, indices = 0, coarse = 0, tips = 0;
            for (int i = 0; i < parent.Length; i++)
            {
                if (parent[i] < 0)
                {
                    vertices += 6;
                    indices += 12;
                    coarse += 3;
                }
                else if (parent[i] == i)
                {
                    ref var fan = ref fans[i];
                    if (fan.CanGrow(kind))
                    {
                        float radius = Mathf.Max(fan.Bounds.extents.x, fan.Bounds.extents.z);
                        bool shrub = (recipe[9] & 1) != 0;
                        int sprays = SprayCount(kind, radius, shrub);
                        for (int j = 0; j < sprays; j++)
                        {
                            int segments = Segments(Tile(kind, shrub, j), false);
                            vertices += 3 * (segments + 1);
                            indices += 12 * segments;
                            coarse += 6 * segments;
                        }
                        if (supports != null)
                        {
                            // At most one three-ring support per crown.
                            vertices += 9;
                            indices += 36;
                            coarse += 18;
                        }
                        if (HasTips(kind, radius, shrub))
                        {
                            tips += (sprays + 1) / 2;
                        }
                    }
                    else
                    {
                        vertices += 3 * fan.Faces;
                        indices += 3 * fan.Faces;
                        coarse += 3 * fan.Faces;
                    }
                }
            }
            main.Reserve(vertices, indices, coarse);
            int tipSegments = Segments(kind is 6 or 7 or 8 ? kind : 14, true);
            result.Tips.Reserve(tips * 3 * (tipSegments + 1), tips * 12 * tipSegments, 0, anchors: true);
            for (int i = 0; i < p.Length; i += 3)
            {
                bool leaf = parent[i / 3] >= 0;
                if (leaf)
                {
                    int id = Root(i / 3);
                    Fan fan = fans[id];
                    // Leave atlas strips and large background scenery in place.
                    if (fan.CanGrow(kind))
                    {
                        if (i / 3 == id)
                        {
                            Grow(result, fan.Bounds, recipe, supports);
                        }
                        continue;
                    }
                }
                int start = main.Points.Count;
                for (int j = 0; j < (leaf ? 3 : 6); j++)
                {
                    int a = i + j % 3;
                    int b = j < 3 ? a : i + (j + 1) % 3;
                    var q = (p[a] + p[b]) * .5f;
                    if (a != b)
                    {
                        var d = p[b] - p[a];
                        var na = normals[p[a]].normalized;
                        var nb = normals[p[b]].normalized;
                        q += Vector3.ClampMagnitude((nb * Vector3.Dot(d, nb) - na * Vector3.Dot(d, na)) * .135f, d.magnitude * .095f);
                    }
                    main.Points.Add(q);
                    main.UV.Add((uv[a] + uv[b]) * .5f);
                    main.Colors.Add(new Color32(197, 197, 197, (byte)(leaf ? 74 : 0)));
                }
                main.CoarseTriangle(start, start + 1, start + 2);
                if (leaf)
                {
                    main.Triangle(start, start + 1, start + 2);
                }
                else
                {
                    main.Triangle(start, start + 3, start + 5);
                    main.Triangle(start + 3, start + 1, start + 4);
                    main.Triangle(start + 5, start + 4, start + 2);
                    main.Triangle(start + 3, start + 4, start + 5);
                }
            }
            return result;
        }

        private static int SprayCount(int kind, float radius, bool shrub)
        {
            if (radius < .78f || kind is 4 or 13)
            {
                return 5;
            }
            return kind is 5 or 6 ? 8 : kind == 9 ? 11 : kind is 7 or 8 ? 10 : shrub ? 7 : 9;
        }

        private static int Tile(int kind, bool shrub, int index)
        {
            if (kind is 10 or 11 && index % 3 != 0)
            {
                return shrub ? 3 : 2;
            }
            return kind == 5 ? 0 : kind == 0 ? 1 + (index & 1) : kind == 4 ? 4 + (index & 1) : kind;
        }

        private static int Segments(int tile, bool tip) => tile is 3 or 4 or 5 or 11 || (tip && tile >= 14) ? 4 : 2;

        private static bool HasTips(int kind, float radius, bool shrub) =>
            radius > .56f && kind != 13 && !(shrub && kind is 3 or 11);

        private static void Grow(Branches mesh, Bounds bounds, byte[] recipe, Twigs supports)
        {
            var center = bounds.center;
            var r = bounds.extents;
            int kind = recipe[0];
            bool shrub = (recipe[9] & 1) != 0;
            bool bamboo = kind == 4;
            bool fir = kind == 7 || kind == 8;
            bool willow = kind == 13;
            bool palm = kind == 9;
            bool pine = kind == 6;
            bool broad = kind == 5;
            bool round = shrub && (kind == 3 || kind == 11);
            float radius = Mathf.Max(r.x, r.z);
            float seed = Mathf.Repeat(Vector3.Dot(center, new Vector3(2.128f, .717f, 3.197f)), 1);
            float yaw = seed * Mathf.PI * 2;
            var color = new Vector3(recipe[3], recipe[4], recipe[5]);
            int count = SprayCount(kind, radius, shrub);
            var basePoint = center + Vector3.up * r.y * (willow ? 1 : fir ? .85f : palm ? .3f : bamboo ? 0 : .35f);
            supports?.Connect(mesh.Main, basePoint, radius, bamboo);
            for (int j = 0; j < count; j++)
            {
                float wave = Mathf.Sin(j * 19.81f + 7.67f * seed);
                float tier = Mathf.Repeat(seed + j * .618034f, 1);
                float angle = yaw + j * 2.39996f + wave * .16f;
                var dir = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                var side = new Vector3(-dir.z, 0, dir.x);
                float len = Mathf.Max(.5f * radius, Mathf.Sqrt(dir.x * dir.x * r.x * r.x + dir.z * dir.z * r.z * r.z));
                float reach = len * (bamboo ? 1.15f : pine ? 1.18f : 1.045f) * (1.03f - .32f * tier + .11f * wave);
                float drop = (fir ? r.y * 1.85f : r.y * 1.3f) * (1 - .85f * tier);
                drop += len * ((bamboo ? .38f : .19f) - .33f * tier);
                float arch = len * ((shrub ? .26f : .19f) + tier * .16f);
                float width = len * (palm ? .35f : bamboo ? .53f : pine ? .69f : .59f);
                // Keep the old spreading outline. Offset the tips in height
                // to show the gaps between the upper and lower branch tiers.
                if (broad)
                {
                    reach *= 1.05f;
                    width = len * .495f;
                    arch = len * (.07f + tier * .115f);
                    drop = r.y * (.86f - tier) + len * (.105f - .16f * tier);
                }
                else if (pine)
                {
                    reach *= .88f;
                    width = len * .53f;
                    arch = len * .025f;
                    drop = -len * (.10f + tier * .54f) + r.y * .24f;
                }
                else if (round)
                {
                    reach = len * (.93f - tier * .15f + wave * .045f);
                    width = len * .52f;
                    arch = len * (.105f + tier * .075f);
                    drop = r.y * (1.1f - tier * .56f) + len * (.12f - tier * .14f);
                }
                var start = basePoint;
                if (willow)
                {
                    start += new Vector3((j * .47f - .94f) * r.x, 0, wave * r.z);
                    drop = r.y * (1.68f + .27f * wave);
                    reach = radius * .18f;
                    width = radius * .34f;
                    arch = 0;
                }
                var end = start + dir * reach - Vector3.up * drop;
                if (kind == 12)
                {
                    arch *= .82f;
                    width *= .69f;
                }
                var cross = side * width + Vector3.up * (width * wave * .32f);
                float light = .79f + .29f * tier + .068f * wave;
                if (kind == 1 || shrub)
                {
                    light *= .84f;
                }
                if (broad || round)
                {
                    light = .70f + .34f * tier + .085f * wave;
                }
                int tile = Tile(kind, shrub, j);
                float wind = bamboo || willow ? 188 : shrub ? 122 : 145;
                var mid = Spray(mesh.Main, start, end, cross, arch, tile, color * light, wind, false);
                // Near tips share the parent midrib. Both ends of that join
                // use the same wind weight in every pass, including shadows.
                if (j % 2 == 0 && HasTips(kind, radius, shrub))
                {
                    var tip = mid + dir * (reach * .24f) + side * (width * wave * .43f)
                        + Vector3.up * ((bamboo ? -.32f : .07f) * len - .29f * drop);
                    if (pine)
                    {
                        tip = mid + (dir * .12f + side * (.18f * wave) + Vector3.up * .39f) * len;
                    }
                    bool slender = bamboo || kind == 12 || palm;
                    var lateral = Vector3.Cross(tip - mid, Vector3.up).normalized;
                    float halfWidth = (tip - mid).magnitude * (slender ? .074f : pine ? .64f : fir ? .33f : .17f);
                    Spray(mesh.Tips, mid, tip, lateral * halfWidth, len * .06f,
                        pine || fir ? tile : slender ? 15 : 14, color * light * .89f, wind, true);
                }
            }
        }

        // A curved grid carries the complete silhouette. The two halves
        // meet on the midrib, with different normals and a gentle edge curl.
        private static Vector3 Spray(Geometry mesh, Vector3 start, Vector3 end, Vector3 side,
            float arch, int tile, Vector3 color, float wind, bool tip)
        {
            int first = mesh.Points.Count;
            float fold = side.magnitude * (tip ? .33f : .21f);
            bool rounded = tile == 3 || tile == 11;
            int segments = Segments(tile, tip);
            for (int row = 0; row <= segments; row++)
            {
                float t = (float)row / segments;
                var point = Vector3.Lerp(start, end, t);
                point.y += arch * (4 * t * (1 - t));
                if (rounded)
                {
                    point.y += (start.y - end.y) * t * (1 - t);
                }
                float weight = tip ? .59f + .55f * t : t * (1.36f - .36f * t);
                for (int col = 0; col < 3; col++)
                {
                    int offset = col - 1;
                    float edge = Mathf.Abs(offset);
                    var position = point + side * (offset * (row == 0 ? .61f : 1f));
                    position.y -= fold * edge;
                    if (rounded)
                    {
                        position -= (end - start) * (.16f * edge * t * t);
                    }
                    mesh.Points.Add(position);
                    if (tip)
                    {
                        mesh.Anchors.Add(new Vector4(start.x, start.y, start.z, (int)(wind * .59f) / 255f));
                    }
                    float u = (tile % 4 + .019f + col * .481f) * .25f;
                    float v = 1 - (tile / 4 + .981f - t * .962f) * .25f;
                    mesh.UV.Add(new Vector3(u, v, 1));
                    float exposure = (tip ? 1.04f : .67f + .49f * t) * (1 - edge * .105f + offset * .057f);
                    var rgb = color * exposure;
                    mesh.Colors.Add(new Color32((byte)Mathf.Min(255, rgb.x), (byte)Mathf.Min(255, rgb.y),
                        (byte)Mathf.Min(255, rgb.z), (byte)(wind * weight)));
                }
            }
            for (int row = first; row <= first + (segments - 1) * 3; row += 3)
            {
                for (int i = row; i < row + 2; i++)
                {
                    mesh.Triangle(i, i + 1, i + 3);
                    mesh.Triangle(i + 1, i + 4, i + 3);
                }
            }
            if (!tip)
            {
                // Keep both ends and the midpoint of each spray. Keep the fold on
                // long bamboo leaves and drop the central crease on short sprays.
                int step = segments / 2 * 3;
                int width = segments == 4 ? 1 : 2;
                for (int row = first; row < first + segments * 3; row += step)
                {
                    for (int i = row; i < row + 2; i += width)
                    {
                        mesh.CoarseTriangle(i, i + width, i + step);
                        mesh.CoarseTriangle(i + width, i + width + step, i + step);
                    }
                }
            }
            return mesh.Points[first + segments / 2 * 3 + 1];
        }
    }
}
