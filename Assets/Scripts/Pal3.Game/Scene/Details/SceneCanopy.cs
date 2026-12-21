// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Constants;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.Rendering;
    using Model = ScenePackModels.Model;

    // A local POL atlas is only safe to retire when all its parts belong to the
    // same surveyed family. Counts include the detached crown and branch meshes.
    internal sealed class SceneCanopy
    {
        internal enum Family
        {
            Broad, Grove, Pine, Fir, Bamboo, Umbrella, Sapling, Vine, VineCrown
        }

        internal readonly struct Match
        {
            internal readonly string Atlas;
            internal readonly string Foliage;
            internal readonly Family Kind;
            internal readonly int Trees;
            internal readonly int Parts;
            internal readonly float LeafShade;

            internal Match(string atlas, string foliage, Family kind, int trees, int parts, int leafShade)
            {
                Atlas = atlas;
                Foliage = foliage;
                Kind = kind;
                Trees = trees;
                Parts = parts;
                LeafShade = leafShade * .01f;
            }
        }

        internal readonly Model[] Library;
        private readonly Dictionary<string, List<Match>> _maps = new(StringComparer.OrdinalIgnoreCase);

        internal static Model[] ReadLibrary(byte[] data)
        {
            using var reader = new BinaryReader(new MemoryStream(data));
            int families = reader.ReadInt32() switch
            {
                1 => 5,
                2 => 9,
                _ => throw new InvalidDataException("不支持的树木库格式")
            };
            var library = new Model[families * 3];
            for (int i = 0; i < library.Length; i++)
            {
                var mesh = ScenePackModels.ReadModel(reader, true);
                if (mesh.Indices.Length > 3 * (i % 3 == 2 ? 1280 : 512) || mesh.Positions.Length > 1792)
                {
                    throw new InvalidDataException("树木模型超出预算");
                }
                library[i] = mesh;
            }
            if (reader.BaseStream.Position != data.Length)
            {
                throw new InvalidDataException("树木库尾部数据异常");
            }
            return library;
        }

        private static bool AtlasName(string name)
        {
            return name.EndsWith(".tga", StringComparison.OrdinalIgnoreCase) && ScenePackScope.Code(name[..^4]);
        }

        internal SceneCanopy(Model[] library, string[] rows)
        {
            if (rows.Length == 0)
            {
                throw new InvalidDataException("缺少树木匹配表");
            }
            Library = library;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string row in rows)
            {
                var s = row.Split('/');
                int shade = 0;
                if (s.Length is < 8 or > 9 || (s.Length == 9 && (!int.TryParse(s[8], out shade) || shade is < 0 or > 100)) ||
                    s[0] is not ("PAL3" or "PAL3A") || !ScenePackScope.Code(s[1]) ||
                    !ScenePackScope.Code(s[2]) || s[3] is not ("0" or "1") || !Enum.TryParse<Family>(s[5], out var kind) ||
                    kind == Family.VineCrown ||
                    !Enum.IsDefined(typeof(Family), kind) || (int)kind >= library.Length / 3 ||
                    !int.TryParse(s[6], out int trees) || trees is < 1 or > 500 ||
                    !int.TryParse(s[7], out int parts) || parts < trees || parts > 6000)
                {
                    throw new InvalidDataException("树木匹配表格式无效");
                }
                string key = string.Join("/", s, 0, 4);
                var names = s[4].Split('+');
                if (names.Length != (kind == Family.Vine ? 2 : 1))
                {
                    throw new InvalidDataException("树木贴图数量不符");
                }
                foreach (string name in names)
                {
                    if (!AtlasName(name) || !keys.Add(key + "/" + name))
                    {
                        throw new InvalidDataException("树木贴图无效或重复");
                    }
                }
                if (!_maps.TryGetValue(key, out var matches))
                {
                    _maps[key] = matches = new List<Match>();
                }
                if (matches.Count >= 8)
                {
                    throw new InvalidDataException("单图树木材质过多");
                }
                matches.Add(new Match(names[0], names.Length == 2 ? names[1] : null, kind, trees, parts, shade));
            }
        }

        internal List<Match> Find(ScnSceneInfo info)
        {
            int night = info.LightMap == 1 ? 1 : 0;
            _maps.TryGetValue($"{GameConstants.AppName}/{info.CityName}/{info.Model}/{night}", out var entries);
            return entries;
        }
    }

    internal sealed partial class SceneDetailForest
    {
        private sealed class TreeBatch
        {
            internal Material Material;
            internal Mesh[] Levels;
            internal Matrix4x4[] Trees;
            internal Matrix4x4[] Near;
            internal Matrix4x4[] Far;
            internal float CullSize;
            internal int NearCount;
            internal int FarCount;
        }

        private readonly List<TreeBatch> _batches = new();
        private readonly Plane[] _planes = new Plane[6];

        private Matrix4x4 _treeWorld;
        private Matrix4x4 _treeViewProjection;
        private Vector3 _treeEye;
        private int _preparedQuality = -1;

        internal int Quality
        {
            get; set;
        }

        internal int DrawnTriangles
        {
            get; private set;
        }

        internal int DrawnBatches
        {
            get; private set;
        }

        internal void PrepareCanopy(SceneDetailLayer owner, PolyModelRenderer model, PolFile pol, ScnSceneInfo info, ScenePackRule rule)
        {
            var matches = rule.canopy.Find(info);
            if (matches == null || !SystemInfo.supportsInstancing)
            {
                return;
            }
            Quality = rule.treeQuality;
            var levels = new Dictionary<SceneCanopy.Family, Mesh[]>();
            foreach (var match in matches)
            {
                var trees = Locate(pol, match);
                if (trees == null || !FindTargets(match.Atlas, out var atlas, out var targets))
                {
                    continue;
                }
                // Retire a split tree only when both renderers can be replaced.
                if (match.Foliage != null)
                {
                    if (!FindTargets(match.Foliage, out var foliage, out var leaves) || foliage == atlas)
                    {
                        continue;
                    }
                    AddBatch(SceneCanopy.Family.VineCrown, foliage, trees, match.LeafShade);
                    owner.Reserve(leaves);
                    _originals.AddRange(leaves);
                }
                AddBatch(match.Kind, atlas, trees, match.LeafShade);
                Count += trees.Length;
                owner.Reserve(targets);
                _originals.AddRange(targets);
            }

            bool FindTargets(string name, out Texture texture, out List<MeshRenderer> targets)
            {
                texture = null;
                targets = null;
                foreach (var pair in model.SourceTextures)
                {
                    if (!string.Equals(name, pair.Key, StringComparison.OrdinalIgnoreCase) ||
                        pair.Value?.NativeObject is not Texture source || source.width < 32 || source.height < 32)
                    {
                        continue;
                    }
                    texture = source;
                    return owner.TryGetSources(model, source, out targets) && !targets.Exists(owner.Replaced);
                }
                return false;
            }

            void AddBatch(SceneCanopy.Family kind, Texture atlas, Matrix4x4[] trees, float leafShade)
            {
                if (!levels.TryGetValue(kind, out var meshes))
                {
                    meshes = new Mesh[3];
                    for (int i = 0; i < meshes.Length; i++)
                    {
                        var data = rule.canopy.Library[3 * (int)kind + i];
                        var mesh = owner.Own(new Mesh { name = $"{kind} {i}" });
                        mesh.vertices = data.Positions;
                        mesh.uv = data.Uv;
                        mesh.colors32 = data.Colors;
                        mesh.triangles = data.Indices;
                        mesh.RecalculateNormals();
                        mesh.UploadMeshData(true);
                        meshes[i] = mesh;
                    }
                    levels.Add(kind, meshes);
                }
                var material = owner.CreateMaterial("Grove");
                material.enableInstancing = true;
                material.EnableKeyword("PAL3_CANOPY");
                material.SetTexture("_Sprays", atlas);
                material.SetFloat("_LeafShade", leafShade);
                _preparedQuality = -1;
                _batches.Add(new TreeBatch
                {
                    Material = material,
                    CullSize = kind is SceneCanopy.Family.Pine or SceneCanopy.Family.Umbrella ? 20 : 16,
                    Levels = meshes,
                    Trees = trees,
                    Near = new Matrix4x4[trees.Length],
                    Far = new Matrix4x4[trees.Length]
                });
            }
        }

        private static Matrix4x4[] Locate(PolFile pol, SceneCanopy.Match match)
        {
            var poses = new Matrix4x4[match.Trees];
            int count = 0, parts = 0;
            int trunk = match.Kind switch
            {
                SceneCanopy.Family.Broad => 88,
                SceneCanopy.Family.Grove or SceneCanopy.Family.Umbrella => 116,
                SceneCanopy.Family.Pine => 70,
                SceneCanopy.Family.Fir => 40,
                SceneCanopy.Family.Sapling => 32,
                SceneCanopy.Family.Vine => 158,
                _ => 9
            };
            foreach (var node in pol.Meshes)
            {
                foreach (var part in node.Textures)
                {
                    var names = part.Material.TextureFileNames;
                    bool foliage = match.Foliage != null && names.Length > 0 &&
                        string.Equals(names[^1], match.Foliage, StringComparison.OrdinalIgnoreCase);
                    if (!foliage && (names.Length == 0 || !string.Equals(names[^1], match.Atlas, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    parts++;
                    int[] indices = part.GameBoxTriangles;
                    int faces = indices.Length / 3;
                    bool wood = match.Foliage != null && !foliage;
                    var blend = wood ? Core.Primitives.GameBoxBlendFlag.Opaque : Core.Primitives.GameBoxBlendFlag.AlphaBlend;
                    if (part.BlendFlag != blend || (wood && faces != trunk) || (foliage && faces != 4))
                    {
                        return null;
                    }
                    if (faces != trunk)
                    {
                        if (match.Kind == SceneCanopy.Family.Pine ? faces is not (18 or 60) : faces != 4)
                        {
                            return null;
                        }
                        continue;
                    }
                    if (count == poses.Length)
                    {
                        return null;
                    }
                    var points = node.VertexInfo.GameBoxPositions;
                    var bounds = new Bounds(points[indices[0]].ToUnityPosition(), Vector3.zero);
                    foreach (int i in indices)
                    {
                        bounds.Encapsulate(points[i].ToUnityPosition());
                    }
                    float height = bounds.size.y;
                    if (height is < 2 or > 32 || bounds.size.x > 34 || bounds.size.z > 34)
                    {
                        return null;
                    }
                    // Reconstructing Bounds.min from center and extents can put it
                    // fractionally above every vertex on a flat base.
                    var foot = BandCenter(points, indices, float.NegativeInfinity, bounds.min.y + height * .04f);
                    if (!foot.HasValue)
                    {
                        return null;
                    }
                    var root = foot.Value;
                    root.y = bounds.min.y - .04f;
                    bool mirror = false;
                    float angle = Mathf.Repeat(root.x * 97 + root.z * 73, 360);
                    float width = height * (.96f + .08f * Mathf.Sin(angle));
                    if (match.Kind == SceneCanopy.Family.Broad)
                    {
                        width = (bounds.size.x + bounds.size.z) * .47f;
                    }
                    if (match.Kind == SceneCanopy.Family.Fir)
                    {
                        height *= 1.25f;
                        width *= 1.14f;
                    }
                    if (match.Kind == SceneCanopy.Family.Vine)
                    {
                        angle = 0;
                        width = height;
                    }
                    if (match.Kind == SceneCanopy.Family.Umbrella)
                    {
                        // The lowest lateral branch ends at 64% of trunk height.
                        // In the mesh it points 14.4 degrees left of local +Z.
                        float y = bounds.min.y;
                        var tip = BandCenter(points, indices, y + height * .638f, y + height * .645f);
                        if (!tip.HasValue)
                        {
                            return null;
                        }
                        var offset = tip.Value - root;
                        angle = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg + 14.4f;
                        width = height;
                    }
                    if (match.Kind == SceneCanopy.Family.Pine)
                    {
                        // The two bends survive rotation and mirroring. On the reference
                        // pine their horizontal separation is 11.55% of trunk height,
                        // pointing 10.8 degrees from local +Z towards +X.
                        float y = bounds.min.y;
                        var fork = BandCenter(points, indices, y + height * .42f, y + height * .48f);
                        var leader = BandCenter(points, indices, y + height * .64f, y + height * .69f);
                        if (!fork.HasValue || !leader.HasValue)
                        {
                            return null;
                        }
                        var offset = fork.Value - leader.Value;
                        offset.y = 0;
                        width = offset.magnitude / .1155f;
                        if (width < height * .55f || width > height * 1.35f)
                        {
                            return null;
                        }
                        mirror = Vector3.Cross(fork.Value - root, offset).y > 0;
                        angle = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg + (mirror ? 10.8f : -10.8f);
                    }
                    if (match.Kind == SceneCanopy.Family.Bamboo)
                    {
                        var lean = bounds.center - root;
                        angle = Mathf.Atan2(-lean.z, lean.x) * Mathf.Rad2Deg;
                    }
                    poses[count++] = Matrix4x4.TRS(root, Quaternion.Euler(0, angle, 0), new Vector3(mirror ? -width : width, height, width) * .1f);
                }
            }
            return count == poses.Length && parts == match.Parts ? poses : null;
        }

        private static Vector3? BandCenter(Core.Primitives.GameBoxVector3[] points, int[] indices, float low, float high)
        {
            Bounds? band = null;
            foreach (int i in indices)
            {
                var point = points[i].ToUnityPosition();
                if (point.y >= low && point.y <= high)
                {
                    var bounds = band ?? new Bounds(point, Vector3.zero);
                    bounds.Encapsulate(point);
                    band = bounds;
                }
            }
            return band?.center;
        }

        private void DrawTrees(ScriptableRenderContext context, UnityEngine.Camera camera)
        {
            if (camera.cameraType is not (CameraType.Game or CameraType.SceneView) ||
                (camera.cullingMask & (1 << gameObject.layer)) == 0)
            {
                return;
            }
            DrawnBatches = DrawnTriangles = 0;
            var world = transform.localToWorldMatrix;
            DrawTips(camera, world);
            if (_batches.Count == 0)
            {
                return;
            }

            // Only reuse the CPU partition. Submit again for each camera and frame.
            var position = camera.transform.position;
            var viewProjection = camera.projectionMatrix * camera.worldToCameraMatrix;
            if (_preparedQuality != Quality || !_treeWorld.Equals(world) ||
                !_treeViewProjection.Equals(viewProjection) || !_treeEye.Equals(position))
            {
                GeometryUtility.CalculateFrustumPlanes(viewProjection, _planes);
                foreach (var batch in _batches)
                {
                    int near = 0, far = 0;
                    foreach (var tree in batch.Trees)
                    {
                        var pose = world * tree;
                        var center = pose.MultiplyPoint3x4(Vector3.up * 5);
                        float size = Mathf.Max(pose.GetColumn(0).magnitude, pose.GetColumn(1).magnitude);
                        if (!GeometryUtility.TestPlanesAABB(_planes, new Bounds(center, Vector3.one * (size * batch.CullSize))))
                        {
                            continue;
                        }
                        if (Quality > 0 && (center - position).sqrMagnitude > 1600 * size * size)
                        {
                            batch.Far[far++] = pose;
                        }
                        else
                        {
                            batch.Near[near++] = pose;
                        }
                    }
                    batch.NearCount = near;
                    batch.FarCount = far;
                }
                _treeWorld = world;
                _treeViewProjection = viewProjection;
                _treeEye = position;
                _preparedQuality = Quality;
            }

            foreach (var batch in _batches)
            {
                var settings = new RenderParams(batch.Material)
                {
                    camera = camera,
                    layer = gameObject.layer,
                    shadowCastingMode = ShadowCastingMode.On,
                    receiveShadows = true,
                    lightProbeUsage = LightProbeUsage.Off,
                    motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
                };
                Submit(settings, batch.Levels[Quality], batch.Near, batch.NearCount);
                Submit(settings, batch.Levels[0], batch.Far, batch.FarCount);
            }
        }

        private void Submit(RenderParams settings, Mesh mesh, Matrix4x4[] poses, int count)
        {
            if (count > 0)
            {
                Graphics.RenderMeshInstanced(settings, mesh, 0, poses, count);
                DrawnTriangles += (int)mesh.GetIndexCount(0) / 3 * count;
                DrawnBatches++;
            }
        }
    }
}
