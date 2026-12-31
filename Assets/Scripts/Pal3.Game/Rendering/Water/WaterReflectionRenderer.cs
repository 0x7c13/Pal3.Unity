// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using System;
    using System.Collections.Generic;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Scene;
    using Scene.Details;
    using UnityEngine;
    using UnityEngine.Rendering;
    using Camera = UnityEngine.Camera;
    using PolyModelRenderer = global::Pal3.Game.Rendering.Renderer.PolyModelRenderer;

    /// <summary>
    /// Renders real-time planar water reflections on demand into a single
    /// lightweight RenderTexture via a proxy CommandBuffer pass covering scene geometry
    /// and live visible characters.
    /// </summary>
    internal sealed class WaterReflectionRenderer : IDisposable
    {
        internal const int MobileWidth = 384;
        internal const int MobileHeight = 216;
        internal const int DesktopWidth = 512;
        internal const int DesktopHeight = 288;

        private const float ProxyClipOffset = 0.018f;
        private const float ProxyFovMargin = 6f;
        private const float ProxyNearClip = 0.2f;
        // Draw the opposite bank, but avoid rendering the entire landscape behind it.
        private const float MinReflectionReach = 44f;
        private const float MaxReflectionReach = 98f;
        private const float ProxyMaxSqrDistance = 9800f;
        private const float MinProxyBoundsSqrSize = 0.49f;
        private const float SmallObjectCullStartSqrDistance = 225f;
        private const float SmallObjectSqrSizeRatio = 0.0016f;
        private const float CharacterMaxSqrDistance = 3600f;
        private const float CharacterHeightMargin = 10f;
        private const float MinCharacterAlpha = 0.001f;
        private const int FadeDepthPass = 1;
        private const int FadeColorPass = 2;

        private const string ToonOpaqueShaderName = "Pal3/ToonOpaque";
        private const string ToonCutoutShaderName = "Pal3/ToonCutout";
        private const string ToonTransparentShaderName = "Pal3/ToonTransparent";

        private const string VertexColorKeyword = "PAL3_PROXY_VERTEX_COLOR";
        private static readonly int VertexColorId = Shader.PropertyToID("_GbVertexColor");
        private static readonly int ReflectionTexId = Shader.PropertyToID("_Pal3WaterReflectionTex");
        private static readonly int ReflectionVpId = Shader.PropertyToID("_Pal3WaterReflectionVP");
        private static readonly int WaterTimeId = Shader.PropertyToID("_Pal3WaterTime");
        private static readonly int ProxyVpId = Shader.PropertyToID("_Pal3WaterProxyVP");
        private static readonly int ProxyFadeId = Shader.PropertyToID("_Pal3WaterProxyInvRange");
        private static readonly int ProxyPlaneYId = Shader.PropertyToID("_Pal3WaterProxyPlaneY");
        private static readonly int IsCharacterId = Shader.PropertyToID("_IsCharacter");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        private static readonly int MainTexStId = Shader.PropertyToID("_MainTex_ST");
        private static readonly int TintColorId = Shader.PropertyToID("_TintColor");
        private static readonly int HasShadowTexId = Shader.PropertyToID("_HasShadowTex");
        private static readonly int LightmapScaleId = Shader.PropertyToID("_LightmapScale");
        private static readonly int CutId = Shader.PropertyToID("_Cut");

        // Many static cutouts share one diffuse texture but each has its own small
        // baked lightmap. Keep the original texels and batch only compatible POLs.
        private sealed class CutoutBatch : IDisposable
        {
            private readonly Mesh _mesh = new() { name = "Water cutouts" };
            private readonly List<int> _visible = new();
            private readonly List<int> _indices = new();
            private readonly List<int> _previous = new();
            private readonly List<int> _selected = new();
            private Material _material;
            private Texture2DArray _maps;
            private Matrix4x4 _matrix;

            public void Build(List<ProxyGroup> groups, List<(int Group, Texture2D Map)> members, int start, int count, Shader shader)
            {
                ProxyGroup first = groups[members[start].Group];
                _matrix = first.StaticMatrix;
                Material source = first.Renderer.sharedMaterial;
                Texture2D map = members[start].Map;
                _material = new Material(shader) { hideFlags = HideFlags.DontSave };
                _material.CopyPropertiesFromMaterial(source);
                _material.SetFloat(CutId, .45f);
                _material.EnableKeyword("PAL3_PROXY_ARRAY");
                _maps = new Texture2DArray(map.width, map.height, count, map.graphicsFormat,
                    map.mipmapCount > 1 ? UnityEngine.Experimental.Rendering.TextureCreationFlags.MipChain : 0)
                {
                    name = "Water lightmaps",
                    filterMode = map.filterMode,
                    wrapModeU = map.wrapModeU,
                    wrapModeV = map.wrapModeV,
                    anisoLevel = map.anisoLevel,
                    mipMapBias = map.mipMapBias
                };
                _maps.Apply(false, true);
                _material.SetTexture("_ProxyMaps", _maps);
                int vertexCount = 0;
                int indexCount = 0;
                for (int i = start; i < start + count; i++)
                {
                    Mesh mesh = groups[members[i].Group].Mesh;
                    vertexCount += mesh.vertexCount;
                    indexCount += (int)mesh.GetIndexCount(0);
                }

                _indices.Capacity = indexCount;
                var points = new List<Vector3>(vertexCount);
                var uv = new List<Vector2>(vertexCount);
                var light = new List<Vector3>(vertexCount);
                var vertices = new List<Vector3>();
                var coords = new List<Vector2>();
                var triangles = new List<int>();
                for (int slice = 0; slice < count; slice++)
                {
                    var member = members[start + slice];
                    Graphics.CopyTexture(member.Map, 0, _maps, slice);
                    Mesh part = groups[member.Group].Mesh;
                    part.GetTriangles(triangles, 0);
                    foreach (int index in triangles)
                    {
                        _indices.Add(points.Count + index);
                    }

                    part.GetVertices(vertices);
                    points.AddRange(vertices);
                    part.GetUVs(0, coords);
                    uv.AddRange(coords);
                    part.GetUVs(1, coords);
                    foreach (Vector2 coord in coords)
                    {
                        light.Add(new Vector3(coord.x, coord.y, slice));
                    }
                }

                _mesh.MarkDynamic();
                _mesh.SetVertices(points);
                _mesh.SetUVs(0, uv);
                _mesh.SetUVs(1, light);
                // Submit uploads only visible triangles. Keep bounds valid for later views.
                _mesh.RecalculateBounds();
                int offset = 0;
                for (int slice = 0; slice < count; slice++)
                {
                    int id = members[start + slice].Group;
                    ProxyGroup group = groups[id];
                    group.Batch = this;
                    group.IndexStart = offset;
                    group.IndexCount = (int)group.Mesh.GetIndexCount(0);
                    groups[id] = group;
                    offset += group.IndexCount;
                }
            }

            public void BeginFrame() => _selected.Clear();

            public void Select(int group) => _selected.Add(group);

            public int Submit(CommandBuffer buffer, List<ProxyGroup> groups)
            {
                if (_selected.Count == 0)
                {
                    return 0;
                }

                bool same = _previous.Count == _selected.Count;
                for (int i = 0; same && i < _selected.Count; i++)
                {
                    same = _previous[i] == _selected[i];
                }

                if (!same)
                {
                    _visible.Clear();
                    foreach (int id in _selected)
                    {
                        ProxyGroup group = groups[id];
                        int end = group.IndexStart + group.IndexCount;
                        for (int i = group.IndexStart; i < end; i++)
                        {
                            _visible.Add(_indices[i]);
                        }
                    }

                    _mesh.SetTriangles(_visible, 0, false);
                    _previous.Clear();
                    _previous.AddRange(_selected);
                }

                buffer.DrawMesh(_mesh, _matrix, _material, 0, 0);
                return 1;
            }

            public void Dispose()
            {
                if (_maps != null)
                    _maps.Destroy();
                if (_material != null)
                    _material.Destroy();
                _mesh.Destroy();
            }
        }

        private static readonly int ShadowTexId = Shader.PropertyToID("_ShadowTex");
        private readonly List<CutoutBatch> _cutouts = new();

        private const int MinimumVisibleCutouts = 96;
        // Count only drawable, unbatched bank sections. Dense shores can use the
        // full budget without reserving extra materials for smaller scenes.
        private const int MaxPreparedSections = 1024;
        private const int MaxFadeInSections = 64;
        private Transform _pendingBatchRoot;

        private static Vector4 TextureTransform(Material source, int property)
        {
            Vector2 scale = source.GetTextureScale(property);
            Vector2 offset = source.GetTextureOffset(property);
            return new Vector4(scale.x, scale.y, offset.x, offset.y);
        }

        private string SceneShaderName(Shader shader)
        {
            if (shader == null)
            {
                return null;
            }

            if (!_sceneShaderNames.TryGetValue(shader, out string name))
            {
                name = shader.name;
                _sceneShaderNames.Add(shader, name);
            }

            return name;
        }

        private void BatchCutouts(SceneDetailLayer details, Transform root, Shader shader)
        {
            const int minimum = 48;
            if (details == null || root == null || _proxyGroups.Count < minimum ||
                !SystemInfo.supports2DArrayTextures || SystemInfo.maxTextureArraySlices < minimum ||
                (SystemInfo.copyTextureSupport & CopyTextureSupport.DifferentTypes) == 0)
            {
                return;
            }

            var buckets = new Dictionary<(Texture, Vector4, Vector4, Color, float, Matrix4x4,
                UnityEngine.Experimental.Rendering.GraphicsFormat, int, TextureWrapMode, TextureWrapMode,
                FilterMode, int, float), List<(int Group, Texture2D Map)>>();
            foreach (int i in _frustumCandidates)
            {
                ProxyGroup group = _proxyGroups[i];
                Mesh mesh = group.Mesh;
                if (!group.IsStatic || group.Renderer == null || mesh == null || !details.UsesReflectionSource(group.Renderer) ||
                    group.Transform.parent != root || !mesh.isReadable || mesh.vertexCount > 64 ||
                    mesh.subMeshCount != 1 || mesh.GetTopology(0) != MeshTopology.Triangles ||
                    // Array batches only copy positions and UVs. Keep colored POLs on the individual path.
                    mesh.GetIndexCount(0) > 384 || UsesVertexColor(group.Renderer, mesh) ||
                    !mesh.HasVertexAttribute(VertexAttribute.TexCoord0) || !mesh.HasVertexAttribute(VertexAttribute.TexCoord1))
                {
                    continue;
                }

                Material source = group.Renderer.sharedMaterial;
                if (source == null || SceneShaderName(source.shader) != ToonCutoutShaderName ||
                    source.GetFloat(IsCharacterId) > .5f || source.GetFloat(HasShadowTexId) <= .5f ||
                    source.GetTexture(ShadowTexId) is not Texture2D map ||
                    map.width != 32 || map.height != 32 || map.mipmapCount is not (1 or 6) ||
                    map.activeMipmapLimit != 0 || map.streamingMipmaps ||
                    map.format is not (TextureFormat.DXT1 or TextureFormat.RGBA32))
                {
                    continue;
                }

                var key = (source.GetTexture(MainTexId), TextureTransform(source, MainTexId),
                    TextureTransform(source, ShadowTexId), source.GetColor(TintColorId),
                    source.GetFloat(LightmapScaleId), group.StaticMatrix, map.graphicsFormat, map.mipmapCount,
                    map.wrapModeU, map.wrapModeV, map.filterMode, map.anisoLevel, map.mipMapBias);
                if (!buckets.TryGetValue(key, out var members))
                {
                    members = new List<(int Group, Texture2D Map)>();
                    buckets.Add(key, members);
                }

                members.Add((i, map));
            }

            // Bound extra lightmaps to 512 x 32² RGBA8 including a full mip chain
            // (at most 2.67 MiB). Each chunk has <= 512 x 64 vertices for UInt16.
            int remaining = 512;
            foreach (var members in buckets.Values)
            {
                int capacity = Math.Min(512, SystemInfo.maxTextureArraySlices);
                for (int start = 0; start < members.Count; start += capacity)
                {
                    int count = Math.Min(remaining, Math.Min(capacity, members.Count - start));
                    if (count < minimum)
                    {
                        break;
                    }

                    var batch = new CutoutBatch();
                    try
                    {
                        batch.Build(_proxyGroups, members, start, count, shader);
                        _cutouts.Add(batch);
                        remaining -= count;
                    }
                    catch (Exception e)
                    {
                        batch.Dispose();
                        Debug.LogWarning($"Water cutout batching unavailable: {e.Message}");
                        return;
                    }
                }
            }
        }

        private struct ProxyGroup
        {
            public readonly MeshRenderer Renderer;
            public readonly Transform Transform;
            public readonly GameObject GameObject;
            public readonly Mesh Mesh;
            public readonly Bounds StaticBounds;
            public readonly Matrix4x4 StaticMatrix;
            public readonly float StaticBoundsSizeSqr;
            public readonly bool IsStatic;
            public readonly PolyModelRenderer Model;
            public CutoutBatch Batch;
            public int IndexStart;
            public int IndexCount;
            public List<ProxyDraw> PropDraws;
            public int DrawStart;
            public int DrawCount;

            public ProxyGroup(
                MeshRenderer renderer,
                Transform transform,
                GameObject gameObject,
                Mesh mesh,
                Bounds staticBounds,
                Matrix4x4 staticMatrix,
                float staticBoundsSizeSqr,
                bool isStatic)
            {
                Renderer = renderer;
                Transform = transform;
                GameObject = gameObject;
                Mesh = mesh;
                StaticBounds = staticBounds;
                StaticMatrix = staticMatrix;
                StaticBoundsSizeSqr = staticBoundsSizeSqr;
                IsStatic = isStatic;
                Model = !isStatic && transform.parent != null
                    ? transform.parent.GetComponent<PolyModelRenderer>()
                    : null;
                Batch = null;
                IndexStart = 0;
                IndexCount = 0;
                PropDraws = null;
                DrawStart = -1;
                DrawCount = 0;
            }

            public readonly bool CanDraw(SceneDetailLayer details)
            {
                return Renderer != null && Mesh != null && Renderer.enabled && GameObject.activeInHierarchy &&
                    (!Renderer.forceRenderingOff || (details != null && details.UsesReflectionSource(Renderer))) &&
                    Renderer.shadowCastingMode != ShadowCastingMode.ShadowsOnly;
            }
        }

        private readonly struct ProxyDraw
        {
            public readonly int Submesh;
            public readonly Material ProxyMaterial;
            public readonly Material DynamicSource;
            public readonly bool VertexColor;

            public ProxyDraw(int submesh, Material proxyMaterial, Material dynamicSource, bool vertexColor)
            {
                DynamicSource = dynamicSource;
                VertexColor = vertexColor;
                Submesh = submesh;
                ProxyMaterial = proxyMaterial;
            }
        }

        private readonly List<ProxyGroup> _proxyGroups = new();
        private readonly List<int> _frustumCandidates = new();
        private Matrix4x4 _cullViewProjection;
        private Vector3 _cullEye;
        private float _cullHeight = float.NaN;
        private readonly List<ProxyDraw> _proxyDraws = new();
        private readonly Dictionary<Shader, string> _sceneShaderNames = new();
        private readonly Dictionary<Shader, float> _characterCutoffs = new();
        private readonly Dictionary<(Material Source, bool VertexColor), (Material Material, int Users)> _proxyMaterials = new();
        private readonly Dictionary<MeshRenderer, int> _propIndices = new();
        private readonly Stack<int> _freePropIndices = new();
        private readonly HashSet<MeshRenderer> _excludedWaterRenderers = new();
        private readonly List<MeshRenderer> _rendererBuffer = new();
        private readonly List<MeshRenderer> _actorRendererBuffer = new();
        private readonly List<Material> _materialBuffer = new();
        private readonly List<(Mesh Mesh, Matrix4x4 Matrix, Material Proxy, int Submesh, MaterialPropertyBlock Properties)> _fadeDraws = new();
        private readonly List<(float ViewZ, int Start, int End)> _fadeActors = new();
        private readonly List<MaterialPropertyBlock> _fadeProperties = new();
        private readonly Plane[] _frustumPlanes = new Plane[6];

        private RenderTexture _mirror;
        private CommandBuffer _proxyBuffer;
        private Material _characterProxyMaterial;
        private Material _coloredCharacterProxyMaterial;
        private MaterialPropertyBlock _proxyProperties;
        private Transform _proxySceneRoot;
        private bool _proxySceneDirty = true;
        private bool _isRendering;
        private bool _battleMirrorValid;
        private bool _battleAtRest;
        private WaterReflectionCadence _battleCadence;
        private double _lastBattleTime;
        private ProxyVariant _preparedVariants;

        [Flags]
        internal enum ProxyVariant
        {
            None = 0,
            Plain = 1,
            VertexColor = 2,
            Array = 4,
            All = Plain | VertexColor | Array
        }

        private Matrix4x4 _viewProjection = Matrix4x4.identity;
        private bool _globalsBound;
        private Texture _boundPrimaryTex;

        internal bool IsRendering => _isRendering;

        internal bool HasReflectionTexture => _mirror != null;

        internal bool HasAllocatedGpuResources =>
            _mirror != null || _proxyBuffer != null ||
            _proxyMaterials.Count > 0 || _cutouts.Count > 0 || _characterProxyMaterial != null;

        internal int RenderCount
        {
            get; private set;
        }

        internal int CachedSceneMaterialCount => _proxyMaterials.Count;

        internal int PreparedSectionCount
        {
            get; private set;
        }

        internal int StaticCullCount
        {
            get; private set;
        }

        internal int LastProxyDrawCount
        {
            get; private set;
        }

        internal int LastCharacterDrawCount
        {
            get; private set;
        }

        internal void ResetCounters()
        {
            RenderCount = 0;
            StaticCullCount = 0;
            LastProxyDrawCount = 0;
            LastCharacterDrawCount = 0;
        }

        internal void MarkProxySceneDirty()
        {
            _proxySceneDirty = true;
        }

        // Limit speculative work to fixed POL sections near a static water surface.
        // Distant scenery, moving props and any excess sections still use the visible path.
        internal void PrepareBanks(GameScene scene, Shader proxyShader,
            IReadOnlyList<WaterSurfaceCandidate> waterCandidates, IReadOnlyList<WaterCandidateSnapshot> surfaces)
        {
            var shores = new List<Bounds>(surfaces.Count);
            for (int i = 0; i < surfaces.Count; i++)
            {
                WaterCandidateSnapshot surface = surfaces[i];
                if (!surface.IsStatic)
                {
                    continue;
                }

                Bounds shore = surface.WorldBounds;
                shore.Expand(new Vector3(2f * MinReflectionReach, 0f, 2f * MinReflectionReach));
                shore.center = new Vector3(shore.center.x, surface.PlaneY + MaxReflectionReach * 0.5f, shore.center.z);
                shore.size = new Vector3(shore.size.x, MaxReflectionReach, shore.size.z);
                shores.Add(shore);
            }

            if (shores.Count == 0)
            {
                return;
            }

            Transform root = scene.StaticSceneModelRoot;
            RebuildProxyScene(scene.transform, root, proxyShader, waterCandidates);
            _proxyProperties ??= new MaterialPropertyBlock();

            // Reuse the index buffer. The first real view always culls from scratch.
            SceneDetailLayer details = scene.DetailLayer;
            int registered = 0;
            for (int i = 0; i < _proxyGroups.Count; i++)
            {
                ProxyGroup group = _proxyGroups[i];
                if (!group.IsStatic || group.Transform.parent != root)
                {
                    continue;
                }

                foreach (Bounds shore in shores)
                {
                    if (!shore.Intersects(group.StaticBounds))
                    {
                        continue;
                    }

                    _frustumCandidates.Add(i);
                    if (details != null && details.UsesReflectionSource(group.Renderer))
                    {
                        registered++;
                    }

                    break;
                }
            }

            if (registered >= MinimumVisibleCutouts)
            {
                BatchCutouts(details, root, proxyShader);
                _pendingBatchRoot = null;
            }

            PreparedSectionCount = PrepareStaticDraws(details, proxyShader, MaxPreparedSections);
            if (Application.isMobilePlatform && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Metal)
            {
                PrepareProxyPass();
            }

            _frustumCandidates.Clear();
        }

        // On mobile Metal, creating materials alone can leave a synchronous wait
        // on the first real submission. Submit one example of each bank layout
        // once per renderer, without allocating or publishing a reflection.
        internal ProxyVariant PrepareProxyPass()
        {
            ProxyVariant missing = ProxyVariant.All & ~_preparedVariants;
            if (_cutouts.Count == 0)
                missing &= ~ProxyVariant.Array;
            if (missing == ProxyVariant.None)
                return ProxyVariant.None;

            ProxyVariant submitted = ProxyVariant.None;
            CommandBuffer buffer = null;
            RenderTexture target = null;
            try
            {
                foreach (int index in _frustumCandidates)
                {
                    ProxyGroup group = _proxyGroups[index];
                    if (group.Batch == null && group.DrawCount == 0)
                        continue;

                    // CacheDraws determines vertex color once for all submeshes.
                    ProxyDraw draw = group.Batch == null ? (group.PropDraws ?? _proxyDraws)[group.DrawStart] : default;
                    ProxyVariant variant = group.Batch != null ? ProxyVariant.Array :
                        draw.VertexColor ? ProxyVariant.VertexColor : ProxyVariant.Plain;
                    if ((missing & variant) == 0)
                        continue;

                    // A scene may have no sample of a still missing variant.
                    if (buffer == null)
                    {
                        buffer = new CommandBuffer { name = "Pal3 Water Proxy Warmup" };
                        target = RenderTexture.GetTemporary(4, 4, 16, RenderTextureFormat.ARGB32);
                        buffer.SetRenderTarget(target);
                        buffer.ClearRenderTarget(true, true, Color.clear);
                    }
                    if (group.Batch != null)
                    {
                        group.Batch.BeginFrame();
                        group.Batch.Select(index);
                        group.Batch.Submit(buffer, _proxyGroups);
                    }
                    else
                    {
                        buffer.DrawMesh(group.Mesh, group.StaticMatrix, draw.ProxyMaterial, draw.Submesh, 0);
                    }

                    submitted |= variant;
                    missing &= ~variant;
                    if (missing == ProxyVariant.None)
                        break;
                }

                if (buffer != null)
                {
                    Graphics.ExecuteCommandBuffer(buffer);
                    _preparedVariants |= submitted;
                }
                return submitted;
            }
            finally
            {
                buffer?.Dispose();
                if (target != null)
                    RenderTexture.ReleaseTemporary(target);
            }
        }

        private int PrepareStaticDraws(SceneDetailLayer details, Shader proxyShader, int limit)
        {
            int prepared = 0;
            foreach (int index in _frustumCandidates)
            {
                ProxyGroup group = _proxyGroups[index];
                if (!group.IsStatic || group.DrawStart >= 0 || group.Batch != null || !group.CanDraw(details))
                {
                    continue;
                }

                CacheDraws(ref group, proxyShader);
                _proxyGroups[index] = group;
                if (group.DrawCount > 0 && ++prepared >= limit)
                {
                    break;
                }
            }

            return prepared;
        }

        internal void InvalidateBattleMirror() => _battleMirrorValid = false;

        internal bool RenderBattle(Camera camera, Transform root, WaterMaterialStyle style, float planeY,
            double unscaledTime, int rateLimit)
        {
            // The offscreen battle camera may skip entire display frames. Charge only
            // elapsed time between requests, even when the combat clock is paused.
            float deltaTime = (float)(unscaledTime - _lastBattleTime);
            _lastBattleTime = unscaledTime;
            bool reusable = _battleMirrorValid && !_battleAtRest && CanReuseMirror(root, planeY);
            // A second request in the same display frame must not reset the
            // schedule or redraw a view that was throttled on the first request.
            if (reusable && deltaTime == 0f)
                return true;

            return _battleCadence.TrySkip(deltaTime, rateLimit, reusable) ||
                Render(camera, root, null, style, planeY, null, staticBattle: true);
        }

        internal bool Render(
            Camera mainCamera,
            Transform sceneRoot,
            GameScene currentScene,
            WaterMaterialStyle style,
            float planeY,
            IReadOnlyList<WaterSurfaceCandidate> waterCandidates, bool prepareOnly = false, bool staticBattle = false,
            WaterPreviewScene preview = null)
        {
            if (_isRendering || mainCamera == null || style == null || !style.IsSupported)
            {
                return false;
            }

            bool reuseBattle = staticBattle && _battleMirrorValid && _mirror != null && _mirror.IsCreated();
            _battleMirrorValid = false;
            _battleAtRest = false;
            EnsureResources(style.ProxyShader);
            if (_mirror == null || _proxyBuffer == null)
            {
                return false;
            }

            SceneDetailLayer details = preview?.Details ?? currentScene?.DetailLayer;
            bool rebuilt = _proxySceneDirty || _proxySceneRoot != sceneRoot;
            if (rebuilt)
            {
                RebuildProxyScene(sceneRoot, staticBattle ? sceneRoot : preview?.StaticModelRoot ?? currentScene?.StaticSceneModelRoot,
                    style.ProxyShader, waterCandidates);
            }

            try
            {
                _isRendering = true;

                Matrix4x4 reflection = BuildReflectionMatrix(planeY);
                Matrix4x4 view = mainCamera.worldToCameraMatrix * reflection;
                float fov = Mathf.Clamp(mainCamera.fieldOfView + ProxyFovMargin, 10f, 120f);
                Pose pose = mainCamera.GetViewPose();
                Vector3 eye = pose.position;
                float focusDepth = Mathf.Abs(eye.y - planeY) / Mathf.Max(0.24f, Mathf.Abs(pose.forward.y));
                float reach = Mathf.Clamp(focusDepth + 22f, MinReflectionReach, MaxReflectionReach);
                Matrix4x4 projection = Matrix4x4.Perspective(fov, Mathf.Max(0.1f, mainCamera.aspect), ProxyNearClip, reach);
                Matrix4x4 cullViewProjection = projection * view;

                // A battle mirror contains only the fixed POL. Moving ripples sample
                // the cached image, whereas field actors and props must redraw.
                if (reuseBattle && !rebuilt && !prepareOnly && planeY == _cullHeight &&
                    eye.Equals(_cullEye) && cullViewProjection.Equals(_cullViewProjection))
                {
                    // A cache hit did not draw. The next camera movement can refresh immediately.
                    _battleMirrorValid = true;
                    _battleAtRest = true;
                    return true;
                }

                bool batchPending = _pendingBatchRoot != null;
                PrepareSceneProxies(planeY, eye, cullViewProjection, details, style.ProxyShader);
                // Don't stack extra work on a rebuild or a batching attempt.
                // Banks without cutouts can use the same zero-weight frame.
                if (prepareOnly)
                {
                    if (!rebuilt && !(batchPending && _pendingBatchRoot == null))
                    {
                        PrepareStaticDraws(details, style.ProxyShader, MaxFadeInSections);
                    }

                    LastCharacterDrawCount = 0;
                    LastProxyDrawCount = 0;
                    return false;
                }

                _proxyBuffer.Clear();
                // Clear both attachments, keep only the reflected color for the water pass.
                _proxyBuffer.SetRenderTarget(_mirror, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store,
                    RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                _proxyBuffer.ClearRenderTarget(true, true, Color.clear);
                _proxyBuffer.SetGlobalMatrix(ProxyVpId, GL.GetGPUProjectionMatrix(projection, true) * view);
                _proxyBuffer.SetGlobalFloat(ProxyPlaneYId, planeY + ProxyClipOffset);

                _proxyBuffer.SetGlobalFloat(ProxyFadeId, 1f / reach);
                int sceneDraws = SubmitSceneProxies(planeY, eye, details, style.ProxyShader);
                int characterDraws = currentScene != null
                    ? SubmitCharacterProxies(currentScene, planeY, eye, view)
                    : 0;

                Graphics.ExecuteCommandBuffer(_proxyBuffer);
                LastCharacterDrawCount = characterDraws;
                LastProxyDrawCount = sceneDraws + characterDraws;
                _viewProjection = GL.GetGPUProjectionMatrix(projection, false) * view;
                _battleMirrorValid = staticBattle;
                RenderCount++;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                _isRendering = false;
            }
        }

        // Offscreen cameras must not replace the field camera's globals.
        internal void BindMirror(MaterialPropertyBlock properties)
        {
            properties.SetTexture(ReflectionTexId, _mirror != null ? (Texture)_mirror : Texture2D.blackTexture);
            properties.SetMatrix(ReflectionVpId, _mirror != null ? _viewProjection : Matrix4x4.identity);
        }

        internal void BindGlobals(float waveTime)
        {
            Shader.SetGlobalFloat(WaterTimeId, waveTime);

            Texture primaryTex = _mirror != null ? (Texture)_mirror : Texture2D.blackTexture;
            if (!_globalsBound || !ReferenceEquals(_boundPrimaryTex, primaryTex))
            {
                Shader.SetGlobalTexture(ReflectionTexId, primaryTex);
                _boundPrimaryTex = primaryTex;
            }

            Shader.SetGlobalMatrix(ReflectionVpId, _viewProjection);
            _globalsBound = true;
        }

        internal void ResetBoundGlobals()
        {
            if (!_globalsBound)
                return;

            ResetGlobals();
            _globalsBound = false;
            _boundPrimaryTex = null;
        }

        internal static void ResetGlobals()
        {
            Shader.SetGlobalTexture(ReflectionTexId, Texture2D.blackTexture);
            Shader.SetGlobalMatrix(ReflectionVpId, Matrix4x4.identity);
        }

        internal void ReleaseProxyCache()
        {
            foreach (var (material, _) in _proxyMaterials.Values)
            {
                if (material != null)
                {
                    material.Destroy();
                }
            }

            foreach (CutoutBatch batch in _cutouts)
            {
                batch.Dispose();
            }

            _cutouts.Clear();
            _battleMirrorValid = false;
            _pendingBatchRoot = null;
            _proxyMaterials.Clear();
            _characterCutoffs.Clear();
            _sceneShaderNames.Clear();
            _proxyGroups.Clear();
            _propIndices.Clear();
            _freePropIndices.Clear();
            PreparedSectionCount = 0;
            _frustumCandidates.Clear();
            _cullHeight = float.NaN;
            _proxyDraws.Clear();
            _excludedWaterRenderers.Clear();
            _proxySceneRoot = null;
            _proxySceneDirty = true;
            LastProxyDrawCount = 0;
            LastCharacterDrawCount = 0;
        }

        internal bool CanReuseMirror(Transform sceneRoot, float planeY) =>
            !_proxySceneDirty && _proxySceneRoot == sceneRoot && _cullHeight == planeY &&
            _mirror != null && _mirror.IsCreated();

        internal bool CanResume(Transform sceneRoot) =>
            !_proxySceneDirty && _proxySceneRoot != null && _proxySceneRoot == sceneRoot;

        internal void ReleaseAllResources()
        {
            ReleaseProxyCache();
            ReleaseCameraResources();
        }

        internal void ReleaseCameraResources()
        {
            _cullHeight = float.NaN;
            _battleMirrorValid = false;
            ResetBoundGlobals();

            _fadeProperties.Clear();
            if (_coloredCharacterProxyMaterial != null)
            {
                _coloredCharacterProxyMaterial.Destroy();
                _coloredCharacterProxyMaterial = null;
            }

            if (_characterProxyMaterial != null)
            {
                _characterProxyMaterial.Destroy();
                _characterProxyMaterial = null;
            }

            if (_proxyBuffer != null)
            {
                _proxyBuffer.Release();
                _proxyBuffer = null;
            }

            if (_mirror != null)
            {
                if (RenderTexture.active == _mirror)
                {
                    RenderTexture.active = null;
                }

                _mirror.Release();
                _mirror.Destroy();
                _mirror = null;
            }
        }

        public void Dispose()
        {
            ReleaseAllResources();
        }

        private void EnsureResources(Shader proxyShader)
        {
            if (_mirror == null)
            {
                bool mobile = Application.isMobilePlatform;
                int width = mobile ? MobileWidth : DesktopWidth;
                int height = mobile ? MobileHeight : DesktopHeight;
                int depthBits = mobile ? 16 : 24;

                _mirror = new RenderTexture(width, height, depthBits, RenderTextureFormat.ARGB32)
                {
                    name = "Pal3 Water Reflection",
                    memorylessMode = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Metal && mobile
                        ? RenderTextureMemoryless.Depth : RenderTextureMemoryless.None,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    useMipMap = false,
                    autoGenerateMips = false,
                    antiAliasing = 1,
                    hideFlags = HideFlags.DontSave,
                };
                _mirror.Create();
            }
            else if (!_mirror.IsCreated())
            {
                _mirror.Create();
            }

            _proxyBuffer ??= new CommandBuffer { name = "Pal3 Water Reflection Proxy" };
            _proxyProperties ??= new MaterialPropertyBlock();

            if (_characterProxyMaterial == null && proxyShader != null)
            {
                _characterProxyMaterial = new Material(proxyShader)
                {
                    name = "Pal3 Character (Water Proxy)",
                    hideFlags = HideFlags.DontSave,
                };
                _characterProxyMaterial.SetFloat(HasShadowTexId, 0f);
                _characterProxyMaterial.SetFloat(LightmapScaleId, 1f);
                _characterProxyMaterial.SetColor(TintColorId, Color.white);
                _characterProxyMaterial.SetFloat(CutId, 0f);
            }
        }

        private void PrepareSceneProxies(float planeY, Vector3 eye, Matrix4x4 viewProjection, SceneDetailLayer details, Shader proxyShader)
        {
            // Reuse static bounds tests only. Recheck visibility and moving objects
            // on every mirror draw, even at a fixed camera.
            bool recull = planeY != _cullHeight || !eye.Equals(_cullEye) || !viewProjection.Equals(_cullViewProjection);
            if (recull)
            {
                _cullHeight = float.NaN;
                _frustumCandidates.Clear();
                GeometryUtility.CalculateFrustumPlanes(viewProjection, _frustumPlanes);
                StaticCullCount++;

                // Scenes without a prepared batch can still qualify as the camera moves.
                bool checkBatch = _pendingBatchRoot != null && details != null;
                int registered = 0;
                for (int i = 0; i < _proxyGroups.Count; i++)
                {
                    ProxyGroup group = _proxyGroups[i];
                    if (group.Renderer is null ||
                        (group.IsStatic && !IsVisible(group.StaticBounds, group.StaticBoundsSizeSqr, planeY, eye)))
                    {
                        continue;
                    }

                    _frustumCandidates.Add(i);
                    if (checkBatch && group.IsStatic && details.UsesReflectionSource(group.Renderer))
                    {
                        registered++;
                    }
                }

                if (registered >= MinimumVisibleCutouts)
                {
                    BatchCutouts(details, _pendingBatchRoot, proxyShader);
                    _pendingBatchRoot = null;
                }

                _cullEye = eye;
                _cullViewProjection = viewProjection;
                _cullHeight = planeY;
            }
        }

        private int SubmitSceneProxies(float planeY, Vector3 eye, SceneDetailLayer details, Shader proxyShader)
        {
            int submitted = 0;
            foreach (CutoutBatch batch in _cutouts)
            {
                batch.BeginFrame();
            }

            foreach (int groupIndex in _frustumCandidates)
            {
                ProxyGroup group = _proxyGroups[groupIndex];
                if (!group.CanDraw(details))
                {
                    continue;
                }
                if (!group.IsStatic)
                {
                    // A hidden door may keep its renderer enabled and fade via its material.
                    if (group.Model != null && group.Model.IsFullyTransparent)
                    {
                        continue;
                    }
                    Bounds bounds = group.Renderer.bounds;
                    if (!IsVisible(bounds, bounds.size.sqrMagnitude, planeY, eye))
                        continue;
                }

                if (group.Batch != null)
                {
                    group.Batch.Select(groupIndex);
                    continue;
                }

                // Sections outside the prepared banks are cached on first visibility.
                if (group.DrawStart < 0)
                {
                    CacheDraws(ref group, proxyShader);
                    _proxyGroups[groupIndex] = group;
                }

                if (group.DrawCount == 0)
                {
                    continue;
                }

                Matrix4x4 matrix = group.IsStatic ? group.StaticMatrix : group.Transform.localToWorldMatrix;
                int drawEnd = group.DrawStart + group.DrawCount;
                for (int d = group.DrawStart; d < drawEnd; d++)
                {
                    ProxyDraw draw = (group.PropDraws ?? _proxyDraws)[d];
                    if (draw.ProxyMaterial == null)
                    {
                        continue;
                    }

                    // Animated props can swap their texture in place (e.g. broken chests).
                    // Only inspect visible dynamic draws, never the static level batches.
                    if (!group.IsStatic && draw.DynamicSource != null)
                    {
                        Texture texture = draw.DynamicSource.GetTexture(MainTexId);
                        if (texture != draw.ProxyMaterial.GetTexture(MainTexId))
                        {
                            draw.ProxyMaterial.SetTexture(MainTexId, texture);
                        }
                    }

                    _proxyBuffer.DrawMesh(group.Mesh, matrix, draw.ProxyMaterial, draw.Submesh, 0);
                    submitted++;
                }
            }

            foreach (CutoutBatch batch in _cutouts)
            {
                submitted += batch.Submit(_proxyBuffer, _proxyGroups);
            }

            return submitted;
        }

        private bool IsVisible(Bounds bounds, float sizeSqr, float planeY, Vector3 eye)
        {
            if (sizeSqr < MinProxyBoundsSqrSize || bounds.max.y <= planeY)
                return false;
            float sqrDist = bounds.SqrDistance(eye);
            return sqrDist <= ProxyMaxSqrDistance &&
                (sqrDist <= SmallObjectCullStartSqrDistance || sizeSqr >= sqrDist * SmallObjectSqrSizeRatio) &&
                GeometryUtility.TestPlanesAABB(_frustumPlanes, bounds);
        }

        private int SubmitCharacterProxies(GameScene currentScene, float planeY, Vector3 eye, in Matrix4x4 view)
        {
            if (_characterProxyMaterial == null)
            {
                return 0;
            }

            Dictionary<int, IGameEntity> actors = currentScene.GetAllActorGameEntities();
            if (actors == null || actors.Count == 0)
            {
                return 0;
            }

            int submitted = 0;

            try
            {
                foreach (IGameEntity actorEntity in actors.Values)
                {
                    if (actorEntity == null || actorEntity.IsNativeObjectDisposed ||
                        actorEntity.NativeObject is not GameObject actorGo || actorGo == null ||
                        !actorGo.activeInHierarchy)
                    {
                        continue;
                    }

                    Vector3 actorPos = actorGo.transform.position;
                    if ((actorPos - eye).sqrMagnitude > CharacterMaxSqrDistance ||
                        actorPos.y + CharacterHeightMargin < planeY)
                    {
                        continue;
                    }

                    int fadeStart = _fadeDraws.Count;
                    _actorRendererBuffer.Clear();
                    actorGo.GetComponentsInChildren(includeInactive: false, _actorRendererBuffer);

                    for (int r = 0; r < _actorRendererBuffer.Count; r++)
                    {
                        MeshRenderer renderer = _actorRendererBuffer[r];
                        if (renderer == null || !renderer.enabled || renderer.forceRenderingOff ||
                            renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly ||
                            !renderer.TryGetComponent(out MeshFilter filter))
                        {
                            continue;
                        }

                        Mesh mesh = filter.sharedMesh;
                        if (mesh == null || mesh.vertexCount == 0)
                        {
                            continue;
                        }

                        Bounds bounds = renderer.bounds;
                        if (bounds.max.y <= planeY ||
                            bounds.SqrDistance(eye) > CharacterMaxSqrDistance ||
                            !GeometryUtility.TestPlanesAABB(_frustumPlanes, bounds))
                        {
                            continue;
                        }

                        _materialBuffer.Clear();
                        renderer.GetSharedMaterials(_materialBuffer);
                        int submeshCount = Math.Min(mesh.subMeshCount, _materialBuffer.Count);
                        if (submeshCount <= 0)
                        {
                            continue;
                        }

                        Material characterProxy = _characterProxyMaterial;
                        if (UsesVertexColor(renderer, mesh))
                        {
                            if (_coloredCharacterProxyMaterial == null)
                            {
                                _coloredCharacterProxyMaterial = new Material(_characterProxyMaterial) { hideFlags = HideFlags.DontSave };
                                _coloredCharacterProxyMaterial.EnableKeyword(VertexColorKeyword);
                            }

                            characterProxy = _coloredCharacterProxyMaterial;
                        }

                        Matrix4x4 localToWorld = default;
                        bool hasMatrix = false;

                        for (int submesh = 0; submesh < submeshCount; submesh++)
                        {
                            Material source = _materialBuffer[submesh];
                            Shader shader = source != null ? source.shader : null;
                            if (shader == null)
                            {
                                continue;
                            }
                            // Avoid fetching a managed shader name for every visible actor submesh every frame.
                            if (!_characterCutoffs.TryGetValue(shader, out float cutoff))
                            {
                                cutoff = shader.name switch
                                {
                                    ToonOpaqueShaderName => 0f,
                                    ToonCutoutShaderName or ToonTransparentShaderName => .45f,
                                    _ => -1f
                                };
                                _characterCutoffs.Add(shader, cutoff);
                            }
                            if (cutoff < 0)
                            {
                                continue;
                            }

                            if (!source.HasProperty(IsCharacterId) || source.GetFloat(IsCharacterId) <= 0.5f)
                            {
                                continue;
                            }

                            Texture mainTex = source.HasProperty(MainTexId) ? source.GetTexture(MainTexId) : null;
                            if (mainTex == null)
                            {
                                continue;
                            }

                            Color tint = source.HasProperty(TintColorId) ? source.GetColor(TintColorId) : Color.white;
                            if (tint.a <= MinCharacterAlpha)
                            {
                                continue;
                            }

                            if (!hasMatrix)
                            {
                                localToWorld = renderer.transform.localToWorldMatrix;
                                hasMatrix = true;
                            }

                            Vector2 scale = source.GetTextureScale(MainTexId);
                            Vector2 offset = source.GetTextureOffset(MainTexId);

                            MaterialPropertyBlock properties = _proxyProperties;
                            if (tint.a < 1f)
                            {
                                if (_fadeDraws.Count == _fadeProperties.Count)
                                {
                                    _fadeProperties.Add(new MaterialPropertyBlock());
                                }

                                properties = _fadeProperties[_fadeDraws.Count];
                                _fadeDraws.Add((mesh, localToWorld, characterProxy, submesh, properties));
                            }

                            properties.Clear();
                            properties.SetTexture(MainTexId, mainTex);
                            properties.SetVector(MainTexStId, new Vector4(scale.x, scale.y, offset.x, offset.y));
                            properties.SetColor(TintColorId, tint);
                            properties.SetFloat(CutId, cutoff);
                            if (tint.a >= 1f)
                            {
                                _proxyBuffer.DrawMesh(mesh, localToWorld, characterProxy, submesh, 0, properties);
                                submitted++;
                            }
                        }
                    }

                    if (_fadeDraws.Count > fadeStart)
                    {
                        // The reflected camera looks down -Z. Composite distant actors first.
                        float z = view.MultiplyPoint3x4(actorPos).z;
                        int index = _fadeActors.Count;
                        while (index > 0 && _fadeActors[index - 1].ViewZ > z)
                        {
                            index--;
                        }

                        _fadeActors.Insert(index, (z, fadeStart, _fadeDraws.Count));
                    }
                }

                // Finish opaque geometry before fading. Resolve each actor's depth across
                // all its parts so hidden faces do not accumulate opacity.
                foreach (var actor in _fadeActors)
                {
                    for (int pass = FadeDepthPass; pass <= FadeColorPass; pass++)
                    {
                        for (int i = actor.Start; i < actor.End; i++)
                        {
                            var draw = _fadeDraws[i];
                            _proxyBuffer.DrawMesh(draw.Mesh, draw.Matrix, draw.Proxy, draw.Submesh, pass, draw.Properties);
                            submitted++;
                        }
                    }
                }
            }
            finally
            {
                _fadeDraws.Clear();
                _fadeActors.Clear();
                _actorRendererBuffer.Clear();
                _materialBuffer.Clear();
            }

            return submitted;
        }

        // An enhancement may replace the shader while retaining the opaque POL material layout.
        // Read only its base texture and lightmap, without running its detail passes in the mirror.
        internal static bool IsOpaqueSurface(Material source) => IsOpaqueSurface(source, source.shader.name);

        private static bool IsOpaqueSurface(Material source, string name)
        {
            // ToonCutout also uses the Geometry queue. Its transparent texels
            // must not occlude reflections behind the leaf cards.
            if (name == ToonCutoutShaderName || name == ToonTransparentShaderName)
            {
                return false;
            }

            return name == ToonOpaqueShaderName ||
                (source.renderQueue == (int)RenderQueue.Geometry &&
                    source.HasProperty(MainTexId) && source.HasProperty(HasShadowTexId) &&
                    source.HasProperty(TintColorId) && source.HasProperty(LightmapScaleId));
        }

        private void RebuildProxyScene(Transform sceneRoot, Transform staticModelRoot, Shader proxyShader, IReadOnlyList<WaterSurfaceCandidate> waterCandidates)
        {
            ReleaseProxyCache();
            _pendingBatchRoot = staticModelRoot;
            _proxySceneRoot = sceneRoot;
            _proxySceneDirty = false;

            if (sceneRoot == null || proxyShader == null)
            {
                return;
            }

            _excludedWaterRenderers.Clear();
            if (waterCandidates != null)
            {
                for (int i = 0; i < waterCandidates.Count; i++)
                {
                    if (waterCandidates[i].Renderer != null)
                    {
                        _excludedWaterRenderers.Add(waterCandidates[i].Renderer);
                    }
                }
            }

            CollectMeshes(sceneRoot, staticModelRoot);
        }

        // Prop entities are destroyed on hide and recreated on activation. Keep
        // bank indices stable: cutout batches reuse their index lists across frames.
        internal void UpdateProp(Transform sceneRoot, Transform prop, bool active)
        {
            if (_proxySceneDirty || sceneRoot != _proxySceneRoot || prop == null || !prop.IsChildOf(sceneRoot))
            {
                return;
            }

            _cullHeight = float.NaN;
            CollectMeshes(prop, null, remove: !active);
        }

        private void RemovePropMesh(int index)
        {
            var draws = _proxyGroups[index].PropDraws;
            if (draws != null)
            {
                foreach (ProxyDraw draw in draws)
                {
                    var key = (draw.DynamicSource, draw.VertexColor);
                    var (material, users) = _proxyMaterials[key];
                    if (users == 1)
                    {
                        _proxyMaterials.Remove(key);
                        material.Destroy();
                    }
                    else
                    {
                        _proxyMaterials[key] = (material, users - 1);
                    }
                }
            }

            _proxyGroups[index] = default;
            _freePropIndices.Push(index);
        }

        private void CollectMeshes(Transform root, Transform staticModelRoot, bool remove = false)
        {
            _rendererBuffer.Clear();
            try
            {
                // Props can become visible without a scene change. Check live visibility at submission.
                root.GetComponentsInChildren(includeInactive: true, _rendererBuffer);
                for (int rIndex = 0; rIndex < _rendererBuffer.Count; rIndex++)
                {
                    MeshRenderer renderer = _rendererBuffer[rIndex];
                    if (renderer == null || _excludedWaterRenderers.Contains(renderer))
                    {
                        continue;
                    }

                    if (_propIndices.Remove(renderer, out int oldIndex))
                    {
                        RemovePropMesh(oldIndex);
                    }
                    if (remove)
                    {
                        continue;
                    }

                    Transform transform = renderer.transform;
                    GameObject gameObject = renderer.gameObject;
                    bool isStatic = gameObject.isStatic || (staticModelRoot != null && transform.parent == staticModelRoot);
                    // CVD sections can start folded up and grow in place. Only
                    // reject fixed geometry permanently based on its initial size.
                    Bounds bounds = isStatic ? renderer.bounds : default;
                    float boundsSizeSqr = bounds.size.sqrMagnitude;
                    if ((isStatic && boundsSizeSqr < MinProxyBoundsSqrSize) || !renderer.TryGetComponent(out MeshFilter filter))
                    {
                        continue;
                    }

                    Mesh mesh = filter.sharedMesh;
                    if (mesh == null)
                    {
                        continue;
                    }

                    Matrix4x4 staticMatrix = isStatic ? transform.localToWorldMatrix : default;

                    var group = new ProxyGroup(
                        renderer,
                        transform,
                        gameObject,
                        mesh,
                        bounds,
                        staticMatrix,
                        boundsSizeSqr,
                        isStatic);
                    if (staticModelRoot == null || transform.parent != staticModelRoot)
                    {
                        int index = _freePropIndices.Count > 0 ? _freePropIndices.Pop() : _proxyGroups.Count;
                        _propIndices.Add(renderer, index);
                        if (index < _proxyGroups.Count)
                        {
                            _proxyGroups[index] = group;
                            continue;
                        }
                    }
                    _proxyGroups.Add(group);
                }
            }
            finally
            {
                _rendererBuffer.Clear();
            }
        }

        private bool UsesVertexColor(MeshRenderer renderer, Mesh mesh)
        {
            // DrawMesh does not inherit the renderer block. COLOR alone may carry unrelated data.
            if (!mesh.HasVertexAttribute(VertexAttribute.Color) || !renderer.HasPropertyBlock())
            {
                return false;
            }

            renderer.GetPropertyBlock(_proxyProperties);
            return _proxyProperties.GetFloat(VertexColorId) > 0.5f;
        }

        private void CacheDraws(ref ProxyGroup group, Shader proxyShader)
        {
            try
            {
                bool vertexColor = UsesVertexColor(group.Renderer, group.Mesh);
                group.Renderer.GetSharedMaterials(_materialBuffer);
                int submeshCount = Math.Min(group.Mesh.subMeshCount, _materialBuffer.Count);
                // Only removable meshes need their own storage. The fixed POL
                // still shares one contiguous list across thousands of sections.
                if (_propIndices.ContainsKey(group.Renderer))
                {
                    group.PropDraws = new List<ProxyDraw>(submeshCount);
                }
                List<ProxyDraw> draws = group.PropDraws ?? _proxyDraws;
                group.DrawStart = draws.Count;
                for (int submesh = 0; submesh < submeshCount; submesh++)
                {
                    Material source = _materialBuffer[submesh];
                    if (source == null)
                    {
                        continue;
                    }

                    string shaderName = SceneShaderName(source.shader);
                    if (shaderName == null)
                    {
                        continue;
                    }

                    bool opaque = IsOpaqueSurface(source, shaderName);
                    if (!opaque &&
                        shaderName != ToonCutoutShaderName &&
                        shaderName != ToonTransparentShaderName)
                    {
                        continue;
                    }

                    if (source.HasProperty(IsCharacterId) && source.GetFloat(IsCharacterId) > 0.5f)
                    {
                        continue;
                    }

                    _proxyMaterials.TryGetValue((source, vertexColor), out var cached);
                    Material proxyMaterial = cached.Material;
                    if (proxyMaterial == null)
                    {
                        proxyMaterial = new Material(proxyShader)
                        {
                            name = "Water Proxy",
                            hideFlags = HideFlags.DontSave,
                        };
                        proxyMaterial.CopyPropertiesFromMaterial(source);
                        proxyMaterial.SetFloat(CutId, opaque ? 0f : 0.45f);
                        if (vertexColor)
                        {
                            proxyMaterial.EnableKeyword(VertexColorKeyword);
                        }
                    }

                    _proxyMaterials[(source, vertexColor)] = (proxyMaterial, cached.Users + 1);
                    draws.Add(new ProxyDraw(submesh, proxyMaterial, group.PropDraws != null ? source : null, vertexColor));
                }

                group.DrawCount = draws.Count - group.DrawStart;
            }
            finally
            {
                _materialBuffer.Clear();
            }
        }

        internal static Matrix4x4 BuildReflectionMatrix(float planeY)
        {
            Matrix4x4 reflection = Matrix4x4.identity;
            reflection.m11 = -1f;
            reflection.m13 = 2f * planeY;
            return reflection;
        }
    }
}
