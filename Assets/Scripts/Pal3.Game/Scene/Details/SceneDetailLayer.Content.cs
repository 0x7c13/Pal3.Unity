// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using Model = ScenePackModels.Model;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using UnityEngine;
    using UnityEngine.Rendering;

    // Owned by the scene, outside the POL room cache. No physics, navigation or shadow casters.
    public sealed partial class SceneDetailLayer : MonoBehaviour
    {
        private readonly struct Instance
        {
            public readonly Model Model;
            public readonly SceneLod Lod;
            public readonly Vector3 Position;
            private readonly Quaternion _rotation;
            private readonly float _size;
            public readonly float Tone;
            public readonly float Wind;

            public Instance(Model model, Vector3 position, Quaternion rotation, float size, float tone, float wind, SceneLod lod)
            {
                Model = model;
                Lod = lod;
                Position = position;
                _rotation = rotation;
                _size = size;
                Tone = tone;
                Wind = wind;
            }

            public Matrix4x4 CreatePose() => Matrix4x4.TRS(Position, _rotation, Vector3.one * _size);
        }

        // Positions arrive interleaved across cells. Grow only small index lists in
        // each cell, keeping the larger transforms in fixed pages until upload.
        private sealed class InstancePages
        {
            private const int PageSize = 256;
            private readonly List<Instance[]> _pages = new();
            private int _count;

            public ref readonly Instance this[int index] => ref _pages[index / PageSize][index % PageSize];

            public int Add(Instance item)
            {
                if (_count % PageSize == 0)
                {
                    _pages.Add(new Instance[PageSize]);
                }
                _pages[_count / PageSize][_count % PageSize] = item;
                return _count++;
            }
        }

        // Components prepare together on an inactive root. forceRenderingOff is
        // only set later by OnEnable, so track replacements during preparation.
        private readonly HashSet<MeshRenderer> _replacements = new();

        // All modules prepare against the same inactive layer. Original POL renderers
        // and their texture assignments cannot change until the layer is activated.
        private MeshRenderer[] _sources;
        private Dictionary<Texture, List<MeshRenderer>> _byTexture;

        internal MeshRenderer[] Sources(Rendering.Renderer.PolyModelRenderer model) =>
            _sources ??= model.GetComponentsInChildren<MeshRenderer>();

        internal bool TryGetSources(Rendering.Renderer.PolyModelRenderer model, Texture atlas, out List<MeshRenderer> targets)
        {
            if (_byTexture == null)
            {
                _byTexture = new Dictionary<Texture, List<MeshRenderer>>();
                foreach (var source in Sources(model))
                {
                    var material = source.sharedMaterial;
                    if (material == null || material.mainTexture is not Texture texture)
                    {
                        continue;
                    }
                    if (!_byTexture.TryGetValue(texture, out var group))
                    {
                        _byTexture.Add(texture, group = new List<MeshRenderer>());
                    }
                    group.Add(source);
                }
            }
            return _byTexture.TryGetValue(atlas, out targets);
        }

        internal void EndPreparation()
        {
            _sources = null;
            _byTexture = null;
            _replacements.Clear();
            _minerals.Clear();
        }

        internal bool Replaced(MeshRenderer renderer) => renderer.forceRenderingOff || _replacements.Contains(renderer);

        internal void Reserve(MeshRenderer renderer) => _replacements.Add(renderer);

        internal void Reserve(IEnumerable<MeshRenderer> renderers) => _replacements.UnionWith(renderers);

        private readonly Dictionary<byte[], Material> _minerals = new();

        // Share one mipmapped texture per stone kit, including when different NAV layers
        // resolve to different packs. Other detail types keep the original material.
        private Material MaterialFor(Model model)
        {
            if (model.Mineral == null)
            {
                return _material;
            }
            if (!_minerals.TryGetValue(model.Mineral, out var material))
            {
                const int size = ScenePackModels.MineralSize;
                var texture = Own(new Texture2D(size, size, TextureFormat.R8, true, true)
                {
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Repeat
                });
                texture.SetPixelData(model.Mineral, 0);
                texture.Apply(true, true);
                material = Own(new Material(_material));
                material.SetTexture("_Mineral", texture);
                _minerals.Add(model.Mineral, material);
            }
            return material;
        }

        public int Instances
        {
            get; private set;
        }

        public int BakedLayers
        {
            get; internal set;
        }

        public int Triangles
        {
            get; private set;
        }

        public int Chunks
        {
            get; private set;
        }

        public int RoundedMeshes => GetComponent<SceneDetailGeometry>()?.Count ?? 0;

        public int Trees
        {
            get
            {
                int total = 0;
                foreach (var forest in GetComponents<SceneDetailForest>())
                {
                    total += forest.Count;
                }
                return total;
            }
        }

        public int Surfaces => GetComponent<SceneDetailTextures>()?.Count ?? 0;

        internal delegate void AddInstance(ScenePackModels models, string name, Vector3 point, float size, float yaw, float tone, float wind = 1, Vector3 normal = default, SceneAppearance render = null);

        internal void Build(Rendering.Renderer.PolyModelRenderer modelRenderer, System.Action<AddInstance> populate, ScenePlantPalette palette)
        {
            int vertices = 0;
            int indices = 0;
            var instances = new InstancePages();
            var chunks = new Dictionary<Vector2Int, List<int>>();
            populate((models, name, point, size, yaw, tone, wind, normal, render) =>
            {
                if (!models.Kit.TryGetValue(name, out var model))
                {
                    throw new InvalidDataException("Unknown scene detail " + name);
                }
                if (palette != null)
                {
                    model = palette.Apply(name, model);
                }
                _hasBendablePlants |= model.BendMode != 0;
                if (render != null)
                {
                    size *= render.Scale;
                    tone *= render.Tone;
                }
                // A contact prototype reserves style.w for its footprint depth, never a fade distance.
                SceneLod lod = null;
                if (model.Colors[0].a != 244)
                {
                    lod = render?.Lod ?? (model.IsBladePatch ? SceneAppearance.Blades : model.IsBloom ? SceneAppearance.Blooms : null);
                }
                vertices += model.Positions.Length;
                indices += model.Indices.Length;
                if (vertices > 3500000 || indices > 9000000)
                {
                    throw new InvalidDataException("场景构件超过网格预算");
                }
                var key = new Vector2Int(Mathf.FloorToInt(point.x / 24), Mathf.FloorToInt(point.z / 24));
                if (!chunks.TryGetValue(key, out var chunk))
                {
                    chunks.Add(key, chunk = new List<int>());
                }
                var rotation = Quaternion.Euler(0, yaw, 0);
                if (normal.y > 0)
                {
                    // Keep widely spaced roots on the plane of the sampled POL triangle.
                    rotation = Quaternion.FromToRotation(Vector3.up, normal) * rotation;
                }
                chunk.Add(instances.Add(new Instance(model, point, rotation, size, tone, wind, lod)));
                Instances++;
            });

            if (chunks.Count == 0)
            {
                return;
            }
            _material = CreateMaterial("Foliage");
            foreach (var pair in modelRenderer.SourceTextures)
            {
                if ((pair.Key.ToLowerInvariant() is "q03_st2.tga" or "po-1.tga" or "m02_1_13.tga") &&
                    pair.Value?.NativeObject is Texture texture)
                {
                    _material.SetTexture("_Stone", texture);
                    break;
                }
            }
            if (SystemInfo.supportsInstancing && SystemInfo.supportsComputeShaders &&
                SystemInfo.graphicsShaderLevel >= 45 && SystemInfo.maxComputeBufferInputsVertex >= 2)
            {
                UploadInstances(instances, chunks);
                return;
            }

            var points = new List<Vector3>();
            var colors = new List<Color32>();
            var motion = new List<Vector3>();
            var faces = new List<int>();
            Material current = null;
            void Upload()
            {
                var mesh = Own(new Mesh { name = "Scene details" });
                Chunks++;
                mesh.SetVertices(points);
                mesh.SetColors(colors);
                mesh.SetUVs(0, motion);
                mesh.SetTriangles(faces, 0);
                mesh.RecalculateNormals();
                var bounds = mesh.bounds;
                bounds.Expand(new Vector3(1.2f, .8f, 1.2f));
                mesh.bounds = bounds;
                mesh.UploadMeshData(true);
                var block = new GameObject("Detail cluster");
                block.transform.SetParent(transform, false);
                block.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = block.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = current;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                Triangles += faces.Count / 3;
                points.Clear();
                colors.Clear();
                motion.Clear();
                faces.Clear();
            }

            foreach (var chunk in chunks.Values)
            {
                // A bank may alternate stones and plants hundreds of times. Group
                // within the same culling cell before splitting at the index limit.
                foreach (var group in chunk.GroupBy(offset => MaterialFor(instances[offset].Model)))
                {
                    current = group.Key;
                    foreach (int offset in group)
                    {
                        ref readonly var item = ref instances[offset];
                        var pose = item.CreatePose();
                        var model = item.Model;
                        float tone = item.Tone;
                        byte Tint(byte v) => (byte)Mathf.Min(255, v * tone);
                        if (points.Count + model.Positions.Length > 65000)
                        {
                            Upload();
                        }
                        int start = points.Count;
                        for (int i = 0; i < model.Positions.Length; i++)
                        {
                            var point = pose.MultiplyPoint3x4(model.Positions[i]);
                            points.Add(point);
                            // A blade samples the breeze locally. A flower head shares its stem's phase.
                            float height = model.IsBladePatch ? model.Positions[i].y * pose.m11 : point.y - pose.m13;
                            float wind = ScenePlantTrail.EncodeMotion(item.Wind, model.BendMode, height);
                            motion.Add(model.IsBladePatch
                                ? new Vector3(point.x, point.z, wind)
                                : new Vector3(pose.m03, pose.m23, wind));
                            Color32 c = model.Colors[i];
                            colors.Add(new Color32(Tint(c.r), Tint(c.g), Tint(c.b), c.a));
                        }
                        foreach (int index in model.Indices)
                        {
                            faces.Add(start + index);
                        }
                    }
                    Upload();
                }
            }
        }

    }
}
