// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using System.IO;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using Rendering.Renderer;
    using UnityEngine;

    internal sealed partial class SceneDetailForest : MonoBehaviour
    {
        private readonly List<MeshRenderer> _originals = new();
        private readonly Mesh[] _trees = new Mesh[6];
        private Texture2D _sprays;
        private Material _material;

        public int Count
        {
            get; private set;
        }

        private void Load(SceneDetailLayer owner, ScenePackModels models)
        {
            int size = models.AtlasSize;
            _sprays = owner.Own(new Texture2D(size * 3, size, TextureFormat.R8, true, true)
            {
                filterMode = FilterMode.Trilinear,
                anisoLevel = 2,
                wrapMode = TextureWrapMode.Clamp
            });
            _sprays.SetPixelData(models.Atlas, 0);
            _sprays.Apply(true, true);
            _material = owner.CreateMaterial("Grove");
            _material.enableInstancing = true;
            _material.SetTexture("_Sprays", _sprays);
            for (int m = 0; m < _trees.Length; m++)
            {
                var data = models.Trees[m];
                var mesh = _trees[m] = owner.Own(new Mesh { name = "Grove " + m });
                mesh.vertices = data.Positions;
                mesh.uv = data.Uv;
                mesh.colors32 = data.Colors;
                mesh.triangles = data.Indices;
                mesh.RecalculateNormals();
                mesh.UploadMeshData(true);
            }
        }

        internal void PrepareTrees(SceneDetailLayer owner, PolyModelRenderer model, PolFile geometry,
            ScnSceneInfo info, ScenePackPlan.Winner trees, ScenePlantPalette palette)
        {
            if (trees.Rule?.table != null)
                Sculpt(owner, model, geometry, info, trees.Rule, palette);
            else if (trees.Rule?.canopy != null)
                PrepareCanopy(owner, model, geometry, info, trees.Rule);
            else
                Prepare(owner, model, geometry, trees.Pack.Profile, trees.Pack.Models);
        }

        internal void Prepare(SceneDetailLayer owner, PolyModelRenderer model, PolFile geometry, SceneDetailProfile profile, ScenePackModels models)
        {
            Load(owner, models);
            var textures = new HashSet<Texture>();
            foreach (var pair in model.SourceTextures)
            {
                if (profile.IsTree(pair.Key) && pair.Value?.NativeObject is Texture texture)
                {
                    textures.Add(texture);
                }
            }
            // Original cutout shadow batches are grouped by texture. Retire those too.
            foreach (var renderer in owner.Sources(model))
            {
                if (renderer.sharedMaterial != null && textures.Contains(renderer.sharedMaterial.mainTexture))
                {
                    // A legacy tree recipe is indivisible. Never hide only part of it.
                    if (owner.Replaced(renderer))
                    {
                        _originals.Clear();
                        return;
                    }
                    _originals.Add(renderer);
                }
            }
            owner.Reserve(_originals);
            var random = new System.Random(profile.seed);
            foreach (var node in geometry.Meshes)
            {
                foreach (var part in node.Textures)
                {
                    var files = part.Material.TextureFileNames;
                    string file = files.Length > 0 ? files[^1]?.ToLowerInvariant() : null;
                    int faces = part.GameBoxTriangles.Length / 3;
                    // Each trunk has its own POL group. Other groups are detached foliage cards.
                    var rule = profile.Trunk(file, faces);
                    if (rule == null)
                    {
                        continue;
                    }
                    int species = rule.species;
                    // Luluo splits some roots between the two broadleaf materials.
                    var points = node.VertexInfo.GameBoxPositions;
                    bool whole = rule.wholeNode;
                    int n = whole ? points.Length : part.GameBoxTriangles.Length;
                    Vector3 At(int i) => points[whole ? i : part.GameBoxTriangles[i]].ToUnityPosition();
                    var bounds = new Bounds(At(0), Vector3.zero);
                    for (int i = 1; i < n; i++)
                    {
                        bounds.Encapsulate(At(i));
                    }
                    var foot = new Bounds(bounds.min, Vector3.zero);
                    bool found = false;
                    for (int i = 0; i < n; i++)
                    {
                        var point = At(i);
                        if (point.y < bounds.min.y + bounds.size.y * .055f)
                        {
                            if (!found)
                            {
                                foot = new Bounds(point, Vector3.zero);
                                found = true;
                            }
                            foot.Encapsulate(point);
                        }
                    }
                    var root = foot.center;
                    root.y = bounds.min.y;
                    float height = bounds.size.y;
                    float width = height * (species == 1 ? .93f : 1);
                    height *= rule.height;
                    width *= rule.width;
                    if (rule.crownWidth)
                    {
                        width = (bounds.size.x + bounds.size.z) * .36f;
                    }
                    var tree = new GameObject("Tree");
                    tree.transform.SetParent(transform, false);
                    tree.transform.localPosition = root;
                    tree.transform.localRotation = Quaternion.Euler(0, random.Next(360), 0);
                    tree.transform.localScale = new Vector3(width, height, width) * .1f;
                    tree.AddComponent<MeshFilter>().sharedMesh = _trees[2 * species + random.Next(2)];
                    tree.AddComponent<MeshRenderer>().sharedMaterial = _material;
                    if (++Count > profile.expectedTrees)
                    {
                        throw new InvalidDataException("场景树木数量超出配置");
                    }
                }
            }
            if (Count != profile.expectedTrees)
            {
                throw new InvalidDataException("树木数量与原版场景不匹配");
            }
        }

        private void OnEnable()
        {
            if (_batches.Count > 0 || _leafTips.Count > 0)
            {
                UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += DrawTrees;
            }
            var layer = GetComponent<SceneDetailLayer>();
            foreach (var renderer in _originals)
            {
                if (renderer != null)
                {
                    layer.SetReflectionSource(renderer, true);
                }
            }
        }

        private void OnDisable()
        {
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= DrawTrees;
            var layer = GetComponent<SceneDetailLayer>();
            foreach (var renderer in _originals)
            {
                if (renderer != null)
                {
                    layer.SetReflectionSource(renderer, false);
                }
            }
        }
    }
}
