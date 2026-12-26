// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Renderer
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Core.DataReader.Pol;
    using Core.Primitives;
    using Dev.Presenters;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Renderer;
    using Engine.Services;
    using Material;
    using UnityEngine;
    using UnityEngine.Rendering;
    using Water;
    using Color = Core.Primitives.Color;

    /// <summary>
    /// Poly(.pol) model renderer
    /// </summary>
    public sealed class PolyModelRenderer : GameEntityScript, IDisposable
    {
        private const string ANIMATED_WATER_TEXTURE_DEFAULT_NAME_PREFIX = "w00";
        private const string ANIMATED_WATER_TEXTURE_DEFAULT_NAME = "w0001";
        private const string ANIMATED_WATER_TEXTURE_DEFAULT_EXTENSION = ".dds";
        private const int ANIMATED_WATER_ANIMATION_FRAMES = 30;
        private const float ANIMATED_WATER_ANIMATION_FPS = 20f;

        private ITextureResourceProvider _textureProvider;
        private ITextureFactory _textureFactory;
        private IMaterialManager _materialManager;

        internal IReadOnlyDictionary<string, ITexture2D> SourceTextures => _textureCache;

        private Dictionary<string, ITexture2D> _textureCache;
        private ITexture2D _whiteTexture;
        private readonly List<StaticMeshRenderer> _meshRenderers = new();
        private readonly List<IGameEntity> _meshEntities = new();
        private float _opacity = 1f;
        // Materials share one tint and texture provider within this POL instance.
        private readonly Dictionary<(string main, string lightmap, GameBoxBlendFlag blend, int nativeMaterial, bool vertexAlpha), RenderModelOpacity> _meshMaterials = new();
        private readonly Dictionary<(Color diffuse, Color ambient, bool vertexColors), int> _nativeMaterialIds = new();

        private List<Mesh> _shadowMeshes;
        private bool _isStaticObject;
        private Color _tintColor;
        private bool _forceOpaqueWater;
        private bool _animateWater;

        internal WaterSurfaceRegistry WaterRegistry { get; set; } = WaterSurfaceRegistry.Shared;

        private PolModelMode _modelMode;
        private List<(RenderModelOpacity materials, ITexture2D firstFrame, WaterSurfaceCandidate candidate)> _waterSurfaces;
        private List<WaterSurfaceCandidate> _waterCandidates;
        private UnityEngine.Coroutine _waterAnimation;

        private bool _suspended;

        protected override void OnDisableGameEntity()
        {
            if (!_suspended)
                Dispose();
        }

        private void OnDestroy()
        {
            if (_suspended)
                Dispose();
        }

        internal void SuspendSceneModel()
        {
            StopWaterAnimation();
            UnregisterWaterCandidates();
            _suspended = true;
            foreach (StaticMeshRenderer renderer in _meshRenderers)
                renderer.RetainMeshOnDisable = true;
            gameObject.SetActive(false);
            GameEntity.SetParent(null, worldPositionStays: false);
        }

        internal void ResumeSceneModel(IGameEntity parent)
        {
            GameEntity.SetParent(parent, worldPositionStays: false);
            _suspended = false;
            foreach (StaticMeshRenderer renderer in _meshRenderers)
                renderer.RetainMeshOnDisable = false;
            gameObject.SetActive(true);
            RegisterWaterCandidates();
            if (_animateWater && _waterSurfaces != null)
                _waterAnimation = StartCoroutine(AnimateWaterTextures());
        }

        public void Render(PolFile polFile,
            ITextureResourceProvider textureProvider,
            IMaterialManager materialManager,
            bool isStaticObject,
            Color? tintColor = default,
            bool forceOpaqueWater = false,
            ITextureFactory textureFactory = null,
            bool animateWater = true,
            PolModelMode modelMode = PolModelMode.Game,
            Func<int, int, PolSurfaceAppearance?> surfaceAppearance = null,
            bool characterAttachment = false)
        {
            Dispose();
            _textureFactory = textureFactory ?? ServiceLocator.Instance.Get<ITextureFactory>();
            // Static battle fields can outlive the preview that supplied the textures.
            // Only animated POL water requests additional frames after Render.
            _textureProvider = animateWater ? textureProvider : null;
            _materialManager = materialManager;
            _isStaticObject = isStaticObject;
            _tintColor = tintColor ?? Color.White;
            _forceOpaqueWater = forceOpaqueWater;
            _animateWater = animateWater;
            _modelMode = modelMode;
            _textureCache = BuildTextureCache(polFile, textureProvider);

            var batches = new Dictionary<(RenderModelOpacity materials, Vector3Int cell, PolSurfaceAppearance? appearance), PolMeshBatch>();
            var textures = new List<(string name, ITexture2D texture)>(2);
            var immediate = new PolMeshBatch();
            RendererType rendererType = characterAttachment ? RendererType.PolAttachment : RendererType.Pol;
            for (int i = 0; i < polFile.Meshes.Length; i++)
            {
                RenderMeshInternal(polFile.NodeDescriptions[i], polFile.Meshes[i], batches, i, surfaceAppearance, textures, immediate, rendererType);
            }
            foreach (var entry in batches)
                RenderGeometry("POL " + entry.Key.cell, entry.Value, entry.Key.materials, appearance: entry.Key.appearance);

            if (animateWater && _waterSurfaces != null)
            {
                _waterAnimation = StartCoroutine(AnimateWaterTextures());
            }
        }

        // Only called on the immutable level POL. Its child meshes share one local space.
        // The Toon shadow pass ignores baked lightmaps and tint. Cutouts additionally
        // sample the transformed main texture using the original alpha threshold.
        internal void BatchSceneShadows()
        {
            if (!_isStaticObject || !_materialManager.UsesToonRendering || _materialManager.NativeLighting != null ||
                _modelMode != PolModelMode.Game || _meshRenderers.Count < 4 || _shadowMeshes != null)
                return;

            const float cellSize = 12f;
            Shader opaque = Shader.Find(GameMaterialManager.ToonOpaqueShaderName);
            Shader cutout = Shader.Find(GameMaterialManager.ToonCutoutShaderName);
            var groups = new Dictionary<(Vector3Int cell, Shader shader, Texture texture, Vector2 scale, Vector2 offset, float threshold),
                List<(MeshRenderer renderer, Mesh mesh)>>();
            foreach (StaticMeshRenderer source in _meshRenderers)
            {
                var renderer = source.GetComponent<MeshRenderer>();
                if (renderer.shadowCastingMode != ShadowCastingMode.On || !renderer.enabled)
                    continue;
                var material = renderer.sharedMaterial;
                if (material == null || (material.shader != opaque && material.shader != cutout))
                    continue;
                Mesh mesh = source.GetMesh();
                Bounds bounds = mesh.bounds;
                if (bounds.size.x > cellSize || bounds.size.y > cellSize || bounds.size.z > cellSize ||
                    mesh.vertexCount > PolMeshBatch.MaximumVertices || !mesh.isReadable || mesh.subMeshCount != 1)
                    continue;
                bool masked = material.shader == cutout;
                // A combined shadow renderer does not inherit per-renderer color bindings.
                if (masked && mesh.HasVertexAttribute(VertexAttribute.Color))
                    continue;
                var key = (Vector3Int.FloorToInt(bounds.center / cellSize), material.shader,
                    masked ? material.mainTexture : null, masked ? material.mainTextureScale : default,
                    masked ? material.mainTextureOffset : default, masked ? material.GetFloat("_Threshold") : 0f);
                if (!groups.TryGetValue(key, out var group))
                    groups.Add(key, group = new());
                group.Add((renderer, mesh));
            }

            foreach (var group in groups.Values)
            {
                if (group.Count < 4)
                    continue;
                int vertices = 0;
                foreach (var part in group)
                    vertices += part.mesh.vertexCount;
                if (vertices > PolMeshBatch.MaximumVertices)
                    continue;

                var parts = new CombineInstance[group.Count];
                for (int i = 0; i < parts.Length; i++)
                    parts[i].mesh = group[i].mesh;
                var combined = new Mesh { name = "POL shadows" };
                (_shadowMeshes ??= new()).Add(combined);
                combined.CombineMeshes(parts, mergeSubMeshes: true, useMatrices: false);
                combined.UploadMeshData(true);

                var entity = GameEntityFactory.Create("POL shadows", GameEntity, worldPositionStays: false);
                _meshEntities.Add(entity);
                entity.IsStatic = true;
                entity.AddComponent<MeshFilter>().sharedMesh = combined;
                var shadow = entity.AddComponent<MeshRenderer>();
                shadow.sharedMaterial = group[0].renderer.sharedMaterial;
                shadow.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                foreach (var part in group)
                    part.renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        internal bool IsFullyTransparent => _opacity == 0f;

        public void SetOpacity(float opacity)
        {
            _opacity = RenderModelOpacity.Normalize(opacity);
            foreach (RenderModelOpacity materials in _meshMaterials.Values)
                materials.SetOpacity(_opacity);
            if (_waterSurfaces != null)
                foreach (var (materials, _, _) in _waterSurfaces)
                    materials.SetOpacity(_opacity);
        }

        public Bounds GetRendererBounds()
        {
            using var lease = UnityEngine.Pool.ListPool<StaticMeshRenderer>.Get(out var renderers);
            GetComponentsInChildren(false, renderers);
            if (renderers.Count == 0)
            {
                return new Bounds(Transform.Position, Vector3.one);
            }
            Bounds bounds = renderers[0].GetRendererBounds();
            for (int i = 1; i < renderers.Count; i++)
            {
                bounds.Encapsulate(renderers[i].GetRendererBounds());
            }
            return bounds;
        }

        public Bounds GetMeshBounds()
        {
            StaticMeshRenderer[] renderers = GameEntity.GetComponentsInChildren<StaticMeshRenderer>();
            if (renderers.Length == 0)
            {
                return new Bounds(Vector3.zero, Vector3.one);
            }
            Bounds bounds = renderers[0].GetMeshBounds();
            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].GetMeshBounds());
            }
            return bounds;
        }

        private Dictionary<string, ITexture2D> BuildTextureCache(PolFile polFile,
            ITextureResourceProvider textureProvider)
        {
            Dictionary<string, ITexture2D> textureCache = new();
            foreach (PolMesh mesh in polFile.Meshes)
            {
                foreach (PolTexture texture in mesh.Textures)
                {
                    foreach (string textureName in texture.Material.TextureFileNames)
                    {
                        if (string.IsNullOrEmpty(textureName))
                            continue;
                        if (textureCache.ContainsKey(textureName))
                            continue;

                        textureCache[textureName] = textureProvider.GetTexture(textureName);
                    }
                }
            }
            return textureCache;
        }

        private void RenderMeshInternal(PolGeometryNode meshNode, PolMesh mesh,
            Dictionary<(RenderModelOpacity materials, Vector3Int cell, PolSurfaceAppearance? appearance), PolMeshBatch> batches,
            int nodeIndex, Func<int, int, PolSurfaceAppearance?> surfaceAppearance,
            List<(string name, ITexture2D texture)> textures, PolMeshBatch immediate, RendererType rendererType)
        {
            ReadOnlySpan<GameBoxVector3> positions = mesh.VertexInfo.GameBoxPositions;
            GameBoxVector3[] normals = _materialManager.RequiresNormals ? mesh.VertexInfo.GameBoxNormals : null;
            Core.Primitives.Color32[] colors = (mesh.VertexFvfFlag & GameBoxVertexType.Diffuse) != 0 &&
                mesh.VertexInfo.DiffuseColors?.Length == positions.Length ? mesh.VertexInfo.DiffuseColors : null;
            bool regular = _modelMode == PolModelMode.Game && _materialManager.NativeLighting == null && surfaceAppearance == null;
            bool vertexAlpha = false;
            if (colors != null)
            {
                // Plain white only modulates by one in exploration. Native lighting and
                // painted backgrounds also use the presence of the channel to select a stage.
                bool keepColors = !regular;
                foreach (var color in colors)
                {
                    if (color.A != byte.MaxValue)
                    {
                        vertexAlpha = true;
                        break;
                    }
                    if (color.R != byte.MaxValue || color.G != byte.MaxValue || color.B != byte.MaxValue)
                        keepColors = true;
                }
                if (!keepColors && !vertexAlpha)
                    colors = null;
            }

            Bounds? sourceBounds = null;
            if (_modelMode == PolModelMode.Authored && positions.Length > 0)
            {
                var bounds = new Bounds(positions[0].ToUnityPosition(), Vector3.zero);
                foreach (GameBoxVector3 position in positions)
                    bounds.Encapsulate(position.ToUnityPosition());
                sourceBounds = bounds;
            }

            for (int i = 0; i < mesh.Textures.Length; i++)
            {
                textures.Clear();
                foreach (string textureName in mesh.Textures[i].Material.TextureFileNames)
                {
                    if (string.IsNullOrEmpty(textureName))
                    {
                        textures.Add((string.Empty, _whiteTexture ??= _textureFactory.CreateWhiteTexture()));
                        continue;
                    }

                    if (_textureCache.TryGetValue(textureName, out ITexture2D textureInCache))
                    {
                        textures.Add((textureName, textureInCache));
                    }
                }

                if (textures.Count == 0)
                {
                    EngineLogger.LogWarning($"0 texture found for {meshNode.Name}");
                    return;
                }

                PolSurfaceAppearance? appearance = surfaceAppearance?.Invoke(nodeIndex, i);
                appearance?.Validate();
                GameBoxBlendFlag blendFlag = mesh.Textures[i].BlendFlag;
                int mainTextureIndex = textures.Count == 1 ? 0 : 1;
                if (_modelMode == PolModelMode.Authored && mainTextureIndex == 1 && string.IsNullOrEmpty(textures[1].name))
                    mainTextureIndex = 0;
                int lightmapIndex = mainTextureIndex == 0 ? -1 : 0;
                var mainTexture = textures[mainTextureIndex];
                var bakedLightmap = lightmapIndex >= 0 ? textures[lightmapIndex] : default;

                RenderModelOpacity materials;
                ITexture2D lightweightWaterTexture = null;
                int waterSurfaceIndex = -1;
                if (_modelMode == PolModelMode.Game && _materialManager.NativeLighting == null && appearance?.UnlitBackground != true &&
                    mainTexture.name.StartsWith(ANIMATED_WATER_TEXTURE_DEFAULT_NAME, StringComparison.OrdinalIgnoreCase))
                {
                    // Water mutates its main texture, so it owns a separate material.
                    materials = new RenderModelOpacity(_materialManager, RendererType.Pol, mainTexture, bakedLightmap,
                        _tintColor, GameBoxBlendFlag.Opaque,
                        waterAlpha: _forceOpaqueWater ? null : mainTexture.texture.GetPixel(0, 0).a);
                    materials.SetOpacity(_opacity);
                    _waterSurfaces ??= new();
                    waterSurfaceIndex = _waterSurfaces.Count;
                    _waterSurfaces.Add((materials, mainTexture.texture, null));
                    if (_animateWater && _materialManager.UsesToonRendering)
                    {
                        lightweightWaterTexture = mainTexture.texture;
                    }
                }
                else
                {
                    int materialId = NativeMaterialId(mesh.Textures[i].Material, colors != null, appearance?.UnlitBackground == true);
                    var key = (mainTexture.name, bakedLightmap.name, blendFlag, materialId, vertexAlpha && blendFlag == GameBoxBlendFlag.AlphaBlend);
                    if (!_meshMaterials.TryGetValue(key, out materials))
                    {
                        materials = new RenderModelOpacity(_materialManager, rendererType, mainTexture, bakedLightmap, _tintColor, blendFlag,
                            sourceMaterial: mesh.Textures[i].Material,
                            allowOpaqueAlphaOptimization: !vertexAlpha && _modelMode == PolModelMode.Game && _materialManager.UsesToonRendering &&
                                _materialManager.NativeLighting == null && appearance?.UnlitBackground != true);
                        // Fresh opaque materials already have the requested tint.
                        if (_opacity != 1f || blendFlag != GameBoxBlendFlag.Opaque)
                            materials.SetOpacity(_opacity);
                        _meshMaterials.Add(key, materials);
                    }
                }

                // Most hand-held POLs carry baked diffuse colors but no normals. The
                // reader's constant up vector rotates with the hand and can darken
                // the entire model. Split shared thin faces before reconstructing.
                bool flatNormals = rendererType == RendererType.PolAttachment && _materialManager.UsesToonRendering &&
                    (mesh.VertexFvfFlag & GameBoxVertexType.Normal) == 0;
                var map = new PolMeshIndexMap(positions.Length, mesh.Textures[i].GameBoxTriangles, splitFaces: flatNormals);
                if (map.SourceIndices.Length == 0)
                    continue;
                bool sharedLighting = _materialManager.NativeLighting == null || bakedLightmap.texture != null || colors != null;
                bool batchable = _modelMode == PolModelMode.Game && sharedLighting && _isStaticObject && blendFlag == GameBoxBlendFlag.Opaque &&
                    !mainTexture.name.StartsWith(ANIMATED_WATER_TEXTURE_DEFAULT_NAME, StringComparison.OrdinalIgnoreCase);
                Vector3Int cell = default;
                batchable = batchable && PolMeshBatch.TryGetCell(map, positions, out cell);
                PolMeshBatch geometry;
                if (batchable)
                {
                    var key = (materials, cell, appearance);
                    if (batches.TryGetValue(key, out geometry) &&
                        geometry.Positions.Count + map.SourceIndices.Length > PolMeshBatch.MaximumVertices)
                    {
                        RenderGeometry("POL " + cell, geometry, materials, appearance: appearance);
                        batches.Remove(key);
                        geometry = null;
                    }
                    if (geometry == null)
                        batches.Add(key, geometry = new PolMeshBatch(map.SourceIndices.Length, map.Triangles.Length));
                }
                else
                {
                    // Unbatched groups are uploaded synchronously inside this iteration.
                    immediate.Clear();
                    geometry = immediate;
                }

#if UNITY_EDITOR
                geometry.Sources.Add(new PolMeshBatchInfoPresenter.SourceGroup
                {
                    nodeName = meshNode.Name,
                    materialGroupIndex = i,
                    blendFlag = blendFlag,
                    material = mesh.Textures[i].Material,
                    vertexStart = geometry.Positions.Count,
                    vertexCount = map.SourceIndices.Length,
                });
#endif
                geometry.Add(map, positions, normals, mesh.VertexInfo.Uvs[mainTextureIndex],
                    mesh.VertexInfo.Uvs[Math.Max(lightmapIndex, 0)], colors,
                    geometricNormals: flatNormals || appearance?.GeometricNormals == true,
                    opaqueVertexAlpha: regular && blendFlag == GameBoxBlendFlag.Opaque);
                if (!batchable)
                {
                    IGameEntity entity = RenderGeometry(meshNode.Name, geometry, materials, sourceBounds, appearance, lightweightWaterTexture, waterSurfaceIndex);
#if UNITY_EDITOR
                    MaterialInfoPresenter presenter = entity.AddComponent<MaterialInfoPresenter>();
                    presenter.blendFlag = blendFlag;
                    presenter.material = mesh.Textures[i].Material;
#endif
                }
            }
        }

        private int NativeMaterialId(GameBoxMaterial material, bool vertexColors, bool painted)
        {
            if (_materialManager.NativeLighting == null && !painted)
                return vertexColors ? -1 : 0;
            var key = (material.Diffuse, material.Ambient, vertexColors);
            if (!_nativeMaterialIds.TryGetValue(key, out int id))
                _nativeMaterialIds.Add(key, id = _nativeMaterialIds.Count + 1);
            return id;
        }

        private IGameEntity RenderGeometry(string name, PolMeshBatch geometry, RenderModelOpacity materials, Bounds? sourceBounds = null, PolSurfaceAppearance? appearance = null, ITexture2D lightweightWaterTexture = null, int waterSurfaceIndex = -1)
        {
            IGameEntity entity = GameEntityFactory.Create(name, GameEntity, worldPositionStays: false);
            entity.IsStatic = _isStaticObject;
            StaticMeshRenderer renderer = entity.AddComponent<StaticMeshRenderer>();
            _meshRenderers.Add(renderer);
            _meshEntities.Add(entity);
            Mesh mesh = renderer.RenderStatic(geometry.Positions, geometry.Triangles, geometry.Normals,
                geometry.MainUvs, geometry.LightmapUvs, materials.Materials, geometry.Colors);
            if (sourceBounds.HasValue)
                mesh.bounds = sourceBounds.Value;
            materials.Bind(renderer, apply: false, vertexColors: geometry.Colors.Count > 0, environment: _isStaticObject);
            if (lightweightWaterTexture != null &&
                materials.Materials is { Length: > 0 } waterMaterials &&
                waterMaterials[0].NativeObject is UnityEngine.Material originalWaterMaterial &&
                WaterSurfaceCandidate.TryAnalyzeHorizontalGeometry(geometry.Positions, geometry.Triangles, out WaterGeometryAnalysis analysis))
            {
                var candidate = new WaterSurfaceCandidate(
                    renderer.GetComponent<MeshRenderer>(),
                    originalWaterMaterial,
                    lightweightWaterTexture,
                    analysis,
                    _isStaticObject,
                    _forceOpaqueWater);
                (_waterCandidates ??= new()).Add(candidate);
                if (waterSurfaceIndex >= 0 && _waterSurfaces != null && waterSurfaceIndex < _waterSurfaces.Count)
                {
                    var entry = _waterSurfaces[waterSurfaceIndex];
                    _waterSurfaces[waterSurfaceIndex] = (entry.materials, entry.firstFrame, candidate);
                }

                WaterRegistry.Register(candidate);
            }
            if (appearance?.UnlitBackground == true)
            {
                // Authored painted backgrounds remain independent of scene lights.
                // A property block keeps this choice local even when materials are pooled.
                var meshRenderer = renderer.GetComponent<MeshRenderer>();
                var properties = new MaterialPropertyBlock();
                meshRenderer.GetPropertyBlock(properties);
                properties.SetFloat(Shader.PropertyToID("_UnlitBackground"), 1);
                properties.SetFloat(Shader.PropertyToID("_BackgroundBrightness"), appearance.Value.Brightness);
                // Painted POL layers use the original texture-stage gain even
                // when a water texture selected a different material template.
                properties.SetFloat(Shader.PropertyToID("_LightmapScale"), GameMaterialManager.PolLightmapScale);
                meshRenderer.SetPropertyBlock(properties);
                meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                meshRenderer.receiveShadows = false;
            }
#if UNITY_EDITOR
            PolMeshBatchInfoPresenter presenter = entity.AddComponent<PolMeshBatchInfoPresenter>();
            presenter.sources = geometry.Sources.ToArray();
#endif
            return entity;
        }

        private IEnumerator AnimateWaterTextures()
        {
            var frames = new ITexture2D[ANIMATED_WATER_ANIMATION_FRAMES];
            for (int i = 1; i < frames.Length; i++)
            {
                string name = ANIMATED_WATER_TEXTURE_DEFAULT_NAME_PREFIX +
                    $"{i + 1:00}" + ANIMATED_WATER_TEXTURE_DEFAULT_EXTENSION;
                frames[i] = _textureCache.TryGetValue(name, out ITexture2D texture)
                    ? texture
                    : _textureProvider.GetTexture(name);
            }

            object delay = CoroutineYieldInstruction.WaitForGameSeconds(1 / ANIMATED_WATER_ANIMATION_FPS);
            while (true)
            {
                foreach (var (materials, firstFrame, candidate) in _waterSurfaces)
                {
                    if (candidate is { IsUsingReflectionMaterial: true })
                    {
                        continue;
                    }

                    materials.ChangeTexture(ANIMATED_WATER_TEXTURE_DEFAULT_NAME, firstFrame);
                }
                yield return delay;

                for (int i = 1; i < frames.Length; i++)
                {
                    ITexture2D frame = frames[i];
                    if (frame != null)
                    {
                        foreach (var (materials, _, candidate) in _waterSurfaces)
                        {
                            if (candidate is { IsUsingReflectionMaterial: true })
                            {
                                continue;
                            }

                            materials.ChangeTexture(ANIMATED_WATER_TEXTURE_DEFAULT_NAME, frame);
                        }
                    }

                    yield return delay;
                }
            }
        }

        private void StopWaterAnimation()
        {
            if (_waterAnimation != null)
            {
                StopCoroutine(_waterAnimation);
                _waterAnimation = null;
            }
        }

        private void RegisterWaterCandidates()
        {
            if (_waterCandidates == null)
            {
                return;
            }

            foreach (WaterSurfaceCandidate candidate in _waterCandidates)
            {
                WaterRegistry.Register(candidate);
            }
        }

        private void UnregisterWaterCandidates()
        {
            if (_waterCandidates == null)
            {
                return;
            }

            foreach (WaterSurfaceCandidate candidate in _waterCandidates)
            {
                WaterRegistry.Unregister(candidate);
            }
        }

        public void Dispose()
        {
            _suspended = false;
            StopWaterAnimation();
            UnregisterWaterCandidates();
            _waterCandidates = null;

            foreach (StaticMeshRenderer meshRenderer in _meshRenderers)
            {
                if (meshRenderer == null)
                    continue;
                meshRenderer.Dispose();
                meshRenderer.Destroy();
            }
            _meshRenderers.Clear();
            foreach (IGameEntity entity in _meshEntities)
                entity.Destroy();
            _meshEntities.Clear();
            if (_shadowMeshes != null)
            {
                foreach (Mesh mesh in _shadowMeshes)
                    mesh.Destroy();
                _shadowMeshes = null;
            }

            foreach (RenderModelOpacity materials in _meshMaterials.Values)
            {
                materials.Dispose();
            }
            _meshMaterials.Clear();
            _nativeMaterialIds.Clear();

            if (_waterSurfaces != null)
            {
                foreach (var (materials, _, _) in _waterSurfaces)
                {
                    materials.Dispose();
                }
                _waterSurfaces = null;
            }
            // The texture factory exposes Unity's shared built-in white texture.
            _whiteTexture = null;
            _textureCache = null;
        }
    }
}
