// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Renderer
{
    using System;
    using System.Collections;
    using System.Threading;
    using Core.DataReader.Mv3;
    using Core.DataReader.Pol;
    using Core.Primitives;
    using Core.Utilities;
    using Dev.Presenters;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Renderer;
    using Engine.Services;
    using Material;
    using Rendering;
    using UnityEngine;
    using Color = Core.Primitives.Color;

    /// <summary>
    /// MV3(.mv3) model renderer
    /// </summary>
    public sealed partial class Mv3ModelRenderer : GameEntityScript, IDisposable
    {
        public event EventHandler<int> AnimationLoopPointReached;

        public event EventHandler<string> AnimationEventTriggered;

        private const string MV3_ANIMATION_HOLD_EVENT_NAME = "hold";
        private const string MV3_MODEL_DEFAULT_TEXTURE_EXTENSION = ".tga";

        private ITextureResourceProvider _textureProvider;
        private bool _normalizedTextureOrigin;
        private IMaterialManager _materialManager;
        private Color _tintColor;

        private Mv3AnimationEvent[] _events;
        private uint _totalGameBoxTicks;

        internal uint AnimationDurationTicks => _totalGameBoxTicks;

        private Mv3Mesh[] _meshes;
        private int _meshCount;
        private bool _hasSampledGeometry;
        private uint _lastGeometryTick;
        private uint _lastGeometryEndTick;
        private int _lastGeometryLighting;

        // Mv3 mesh data
        private RenderMeshComponent[] _renderMeshComponents;
        private GameBoxMaterial[] _gbMaterials;
        private ITexture2D[] _textures;
        private bool[] _textureHasAlphaChannel;
        private RenderModelOpacity[] _materials;
        private float _opacity = 1f;
        private bool _fieldHit;
        private Vector3[][] _sourceNormals;
        private Vector3 _nativeLightAnchor;

        // A preview can keep one retired model's CPU buffers. The live model stays
        // untouched until its replacement has initialized and sampled successfully.
        internal sealed class PreviewBuffers
        {
            private (MeshDataBuffer Mesh, Vector3[] Normals)[] _slots;

            internal void Return(Mv3ModelRenderer retired)
            {
                if (retired._hasResources)
                    throw new InvalidOperationException("Cannot recycle a live model.");
                if (_slots == null || _slots.Length != retired._meshCount)
                    _slots = new (MeshDataBuffer, Vector3[])[retired._meshCount];
                for (int i = 0; i < _slots.Length; i++)
                {
                    RenderMeshComponent component = retired._renderMeshComponents[i];
                    _slots[i] = (component.MeshDataBuffer, retired._sourceNormals?[i]);
                    component.MeshDataBuffer = null;
                }
                retired._sourceNormals = null;
            }

            internal void Take(Mv3ModelRenderer next, int meshCount, bool toon)
            {
                if (_slots == null || _slots.Length != meshCount)
                    return;
                if (toon)
                    next._sourceNormals = new Vector3[meshCount][];
                next._renderMeshComponents = new RenderMeshComponent[meshCount];
                for (int i = 0; i < meshCount; i++)
                {
                    next._renderMeshComponents[i] = new RenderMeshComponent { MeshDataBuffer = _slots[i].Mesh };
                    if (toon)
                        next._sourceNormals[i] = _slots[i].Normals;
                    _slots[i] = default;
                }
            }
        }

        private string[] _animationName;
        private uint[][] _frameTicks;
        private IGameEntity[] _meshEntities;

        // Tag node
        private PolFile _tagNodePolFile;
        private Mv3TagNode[] _tagNodesInfo;
        private uint[][] _tagNodeFrameTicks;
        private IGameEntity[] _tagNodes;
        private PolyModelRenderer[] _tagNodeRenderers;

        // State
        public bool IsInitialized
        {
            get; private set;
        }

        private bool _hasResources;
        private bool _isActionInHoldState;
        private uint _actionHoldingTick;
        private int _lastCheckedTick = -1; // Track the last checked tick
        private float _animationTimeScale = 1f;
        private CancellationTokenSource _animationCts;

        public float AnimationTimeScale => _animationTimeScale;

        public void SetAnimationTimeScale(float timeScale)
        {
            _animationTimeScale = float.IsFinite(timeScale) && timeScale >= 0f ? timeScale : 1f;
        }

        protected override void OnEnableGameEntity()
        {
        }

        protected override void OnDisableGameEntity()
        {
            Dispose();
        }

        public void Init(Mv3File mv3File,
            IMaterialManager materialManager,
            ITextureResourceProvider textureProvider,
            Color? tintColor = default,
            PolFile tagNodePolFile = default,
            ITextureResourceProvider tagNodeTextureProvider = default,
            Color? tagNodeTintColor = default,
            ITextureFactory textureFactory = null,
            bool animateTagWater = true,
            bool attachLeft = true,
            bool attachRight = true,
            bool normalizedTextureOrigin = false)
        {
            Dispose();

            _hasResources = true;
            try
            {
                _materialManager = materialManager;
                _textureProvider = textureProvider;
                _normalizedTextureOrigin = normalizedTextureOrigin;
                _tintColor = tintColor ?? Color.White;
                _tagNodePolFile = tagNodePolFile;

                _events = mv3File.AnimationEvents;
                _totalGameBoxTicks = mv3File.TotalGameBoxTicks;
                _meshes = mv3File.Meshes;
                _meshCount = mv3File.Meshes.Length;
                var nativeBounds = new Bounds(_meshes[0].GameBoxBoundsMin.ToUnityPosition(), Vector3.zero);
                foreach (Mv3Mesh mesh in _meshes)
                {
                    nativeBounds.Encapsulate(mesh.GameBoxBoundsMin.ToUnityPosition());
                    nativeBounds.Encapsulate(mesh.GameBoxBoundsMax.ToUnityPosition());
                }
                _nativeLightAnchor = nativeBounds.center;
                _tagNodesInfo = mv3File.TagNodes;

                // Only allocate memory when needed, reuse memory when possible
                if (_renderMeshComponents == null || _renderMeshComponents.Length != _meshCount)
                {
                    _renderMeshComponents = new RenderMeshComponent[_meshCount];
                }

                if (_gbMaterials == null || _gbMaterials.Length != _meshCount)
                {
                    _gbMaterials = new GameBoxMaterial[_meshCount];
                    _textures = new ITexture2D[_meshCount];
                    _textureHasAlphaChannel = new bool[_meshCount];
                    _materials = new RenderModelOpacity[_meshCount];
                    _animationName = new string[_meshCount];
                    _frameTicks = new uint[_meshCount][];
                    _meshEntities = new IGameEntity[_meshCount];
                }

                if (_materialManager.UsesToonRendering && (_sourceNormals == null || _sourceNormals.Length != _meshCount))
                {
                    _sourceNormals = new Vector3[_meshCount][];
                }

                // Same for tag nodes
                if (_tagNodesInfo.Length > 0)
                {
                    if (_tagNodeFrameTicks == null || _tagNodeFrameTicks.Length != _tagNodesInfo.Length)
                    {
                        _tagNodeFrameTicks = new uint[_tagNodesInfo.Length][];
                    }

                    if (_tagNodes == null || _tagNodes.Length != _tagNodesInfo.Length)
                    {
                        _tagNodes = new IGameEntity[_tagNodesInfo.Length];
                        _tagNodeRenderers = new PolyModelRenderer[_tagNodesInfo.Length];
                    }
                }

                for (int i = 0; i < _tagNodesInfo.Length; i++)
                {
                    Mv3TagFrame[] tagFrames = _tagNodesInfo[i].TagFrames;
                    int tagFramesCount = tagFrames.Length;

                    if (_tagNodeFrameTicks[i] == null || _tagNodeFrameTicks[i].Length != tagFramesCount)
                    {
                        _tagNodeFrameTicks[i] = new uint[tagFramesCount];
                    }

                    for (int j = 0; j < tagFramesCount; j++)
                    {
                        _tagNodeFrameTicks[i][j] = tagFrames[j].GameBoxTick;
                    }
                }

                for (int i = 0; i < _meshCount; i++)
                {
                    Mv3Mesh mesh = mv3File.Meshes[i];
                    int materialId = mesh.Attributes[0].MaterialId;
                    GameBoxMaterial material = mv3File.Materials[materialId];

                    InitSubMeshes(i, ref mesh, ref material);
                }

                if (_tagNodePolFile != null)
                {
                    for (int i = 0; i < _tagNodesInfo.Length; i++)
                    {
                        // Head/effect tags describe anchors, never equipped weapon sockets.
                        string tag = _tagNodesInfo[i].Name;
                        if (!(attachRight && tag.Equals("tag_weapon1", StringComparison.OrdinalIgnoreCase)) &&
                            !(attachLeft && tag.Equals("tag_weapon2", StringComparison.OrdinalIgnoreCase)))
                        {
                            _tagNodes[i] = null;
                            continue;
                        }

                        _tagNodes[i] = GameEntityFactory.Create(_tagNodePolFile.NodeDescriptions[0].Name,
                            GameEntity, worldPositionStays: true);

                        PolyModelRenderer tagNodeRenderer = _tagNodes[i].AddComponent<PolyModelRenderer>();
                        _tagNodeRenderers[i] = tagNodeRenderer;
                        tagNodeRenderer.SetOpacity(_opacity);
                        tagNodeRenderer.Render(_tagNodePolFile,
                            tagNodeTextureProvider,
                            _materialManager,
                            isStaticObject: false,
                            tagNodeTintColor,
                            textureFactory: textureFactory,
                            animateWater: animateTagWater,
                            characterAttachment: true);

                        _tagNodes[i].Transform.SetLocalPositionAndRotation(
                            mv3File.TagNodes[i].TagFrames[0].GameBoxPosition
                                .ToUnityPosition(UnityPrimitivesConvertor.GameBoxMv3UnitToUnityUnit),
                            mv3File.TagNodes[i].TagFrames[0].GameBoxRotation
                                .Mv3QuaternionToUnityQuaternion());
                    }
                }

                IsInitialized = true;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void InitSubMeshes(int index,
            ref Mv3Mesh mv3Mesh,
            ref GameBoxMaterial material)
        {
            string textureName = material.TextureFileNames[0];

            _gbMaterials[index] = material;
            _textures[index] = _textureProvider.GetTexture(textureName, out bool hasAlphaChannel);
            _textureHasAlphaChannel[index] = hasAlphaChannel;
            _animationName[index] = mv3Mesh.Name;

            Mv3AnimationKeyFrame[] keyFrames = mv3Mesh.KeyFrames;
            int keyFramesCount = keyFrames.Length;

            if (_frameTicks[index] == null || _frameTicks[index].Length != keyFramesCount)
            {
                _frameTicks[index] = new uint[keyFramesCount];
            }

            for (int i = 0; i < keyFramesCount; i++)
            {
                _frameTicks[index][i] = keyFrames[i].GameBoxTick;
            }

            _meshEntities[index] = GameEntityFactory.Create(mv3Mesh.Name,
                GameEntity, worldPositionStays: false);

            // Attach BlendFlag and GameBoxMaterial to the GameEntity for better debuggability
#if UNITY_EDITOR
            MaterialInfoPresenter materialInfoPresenter = _meshEntities[index].AddComponent<MaterialInfoPresenter>();
            materialInfoPresenter.blendFlag = _textureHasAlphaChannel[index] ?
                GameBoxBlendFlag.AlphaBlend :
                GameBoxBlendFlag.Opaque;
            materialInfoPresenter.material = _gbMaterials[index];
#endif

            StaticMeshRenderer meshRenderer = _meshEntities[index].AddComponent<StaticMeshRenderer>();

            string texturePath = _textureProvider.GetTexturePath(textureName);
            _materials[index] = CreateMaterials(texturePath, _textures[index], hasAlphaChannel, _gbMaterials[index]);
            _materials[index].SetOpacity(_opacity, _fieldHit);

            _renderMeshComponents[index] ??= new RenderMeshComponent();
            _renderMeshComponents[index].MeshDataBuffer ??= new MeshDataBuffer();

            MeshDataBuffer buffer = _renderMeshComponents[index].MeshDataBuffer;
            bool usesToon = _materialManager.UsesToonRendering;
            Mv3Positions positions = mv3Mesh.KeyFrames[0].Positions;
            int vertexCount = positions.Length;
            buffer.AllocateOrResizeBuffers(vertexBufferSize: vertexCount,
                    normalBufferSize: _materialManager.RequiresNormals ? vertexCount : 0,
                    uvBufferSize: mv3Mesh.Uvs.Length,
                    triangleBufferSize: mv3Mesh.GameBoxTriangles.Length);

            for (int vertex = 0; vertex < vertexCount; vertex++)
                buffer.VertexBuffer[vertex] = positions[vertex].ToUnityPosition(UnityPrimitivesConvertor.GameBoxMv3UnitToUnityUnit);
            mv3Mesh.GameBoxTriangles.ToUnityTriangles(buffer.TriangleBuffer);
            mv3Mesh.Uvs.ToUnityVector2s(buffer.UvBuffer);

            if (usesToon)
            {
                if (_sourceNormals[index]?.Length != mv3Mesh.NormalCount)
                {
                    _sourceNormals[index] = new Vector3[mv3Mesh.NormalCount];
                }
                buffer.RebuildNormalsBySourceVertex(mv3Mesh.NormalIndices, _sourceNormals[index]);
            }

            if (_materialManager.NativeLighting != null)
                FillNativeNormals(mv3Mesh, buffer.NormalBuffer, 0, 0, 0);

            Mesh renderMesh = meshRenderer.Render(
                vertices: buffer.VertexBuffer,
                triangles: buffer.TriangleBuffer,
                normals: _materialManager.RequiresNormals ? buffer.NormalBuffer : null,
                mainTextureUvs: (channel: 0, uvs: buffer.UvBuffer),
                secondaryTextureUvs: default, // MV3 models don't have secondary texture
                materials: _materials[index].Materials,
                isDynamic: true);

            _materials[index].Bind(meshRenderer, apply: false, anchor: _nativeLightAnchor,
                vertexUnits: UnityPrimitivesConvertor.GameBoxMv3UnitToUnityUnit / 64f);
            _renderMeshComponents[index].Mesh = renderMesh;
            _renderMeshComponents[index].MeshRenderer = meshRenderer;
        }

        public void StartAnimation(int loopCount = -1)
        {
            if (!IsInitialized)
            {
                throw new Exception("Animation model not initialized");
            }

            PauseAnimation();

            _animationCts = new CancellationTokenSource();
            StartCoroutine(PlayAnimationInternalAsync(loopCount, _animationCts.Token));
        }

        private RenderModelOpacity CreateMaterials(string texturePath, ITexture2D texture, bool hasAlphaChannel, GameBoxMaterial sourceMaterial)
        {
            return new RenderModelOpacity(_materialManager, RendererType.Mv3, (texturePath, texture), default,
                _tintColor, hasAlphaChannel ? GameBoxBlendFlag.AlphaBlend : GameBoxBlendFlag.Opaque,
                // Resource previews and battles already normalize top-origin TGA
                // pixels. Only the raw field loader needs the legacy UV correction.
                configure: _normalizedTextureOrigin ? null : ApplyTextureScale,
                returnMaterials: ReturnMaterials, sourceMaterial: sourceMaterial);
        }

        // Body materials can be replaced when the hit animation starts.
        // Keep the flash across that rebind without changing opacity or attachments.
        internal void SetFieldHit(bool active)
        {
            if (_fieldHit == active)
                return;
            _fieldHit = active;
            if (IsInitialized)
                foreach (RenderModelOpacity materials in _materials)
                    materials?.SetOpacity(_opacity, active);
        }

        public void SetOpacity(float opacity)
        {
            _opacity = RenderModelOpacity.Normalize(opacity);
            if (!IsInitialized)
                return;
            foreach (RenderModelOpacity materials in _materials)
                materials?.SetOpacity(_opacity, _fieldHit);
            if (_tagNodeRenderers != null)
                foreach (PolyModelRenderer renderer in _tagNodeRenderers)
                    renderer?.SetOpacity(_opacity);
        }

        private static void ApplyTextureScale(IMaterial[] materials, string texturePath)
        {
#if PAL3A
            float scaleY = Dev.TexturePatcher.TextureFileHasWrongTiling(texturePath) ? -1f : 1f;
            foreach (IMaterial material in materials)
            {
                material.SetMainTextureScale(1f, scaleY);
            }
#endif
        }

        public void ChangeTexture(string textureName)
        {
            if (!IsInitialized || _meshCount == 0 || string.IsNullOrEmpty(textureName))
                return;
            if (!textureName.Contains("."))
                textureName += MV3_MODEL_DEFAULT_TEXTURE_EXTENSION;

            ITexture2D texture = _textureProvider.GetTexture(textureName, out bool hasAlphaChannel);
            ChangeTexture(_textureProvider.GetTexturePath(textureName), texture, hasAlphaChannel);
        }

        internal void ChangeTexture(string texturePath, ITexture2D texture, bool hasAlphaChannel)
        {
            if (!IsInitialized || _meshCount == 0 || texture == null)
                return;

            // ActorChangeTexture targets the first sub-mesh and all of its material passes.
            RenderModelOpacity materials = _materials[0];
            if (_textureHasAlphaChannel[0] != hasAlphaChannel)
            {
                RenderModelOpacity replacement = CreateMaterials(texturePath, texture, hasAlphaChannel, _gbMaterials[0]);
                replacement.SetOpacity(_opacity, _fieldHit);
                replacement.Bind(_renderMeshComponents[0].MeshRenderer, anchor: _nativeLightAnchor,
                    vertexUnits: UnityPrimitivesConvertor.GameBoxMv3UnitToUnityUnit / 64f);
                _materials[0] = replacement;
                materials.Dispose();
            }
            else
                materials.ChangeTexture(texturePath, texture);

            _textures[0] = texture;
            _textureHasAlphaChannel[0] = hasAlphaChannel;
        }

        private void ReturnMaterials(IMaterial[] materials)
        {
#if PAL3A
            foreach (IMaterial material in materials)
            {
                material.SetMainTextureScale(1f, 1f);
            }
#endif

            _materialManager.ReturnToPool(materials);
        }

        public void PauseAnimation()
        {
            if (_animationCts is { IsCancellationRequested: false })
            {
                _animationCts.Cancel();
            }
        }

        public Bounds GetRendererBounds()
        {
            if (_renderMeshComponents.Length == 0)
            {
                return new Bounds(Transform.Position, Vector3.one);
            }
            Bounds bounds = _renderMeshComponents[0].MeshRenderer.GetRendererBounds();
            for (int i = 1; i < _renderMeshComponents.Length; i++)
            {
                bounds.Encapsulate(_renderMeshComponents[i].MeshRenderer.GetRendererBounds());
            }
            return bounds;
        }

        public Bounds GetMeshBounds()
        {
            if (_renderMeshComponents.Length == 0)
            {
                return new Bounds(Vector3.zero, Vector3.one);
            }
            Bounds bounds = _renderMeshComponents[0].MeshRenderer.GetMeshBounds();
            for (int i = 1; i < _renderMeshComponents.Length; i++)
            {
                bounds.Encapsulate(_renderMeshComponents[i].MeshRenderer.GetMeshBounds());
            }
            return bounds;
        }

        public bool IsActionInHoldState()
        {
            return _isActionInHoldState;
        }

        public void ResumeAction()
        {
            StartCoroutine(ResumeActionInternalAsync());
        }

        private IEnumerator ResumeActionInternalAsync()
        {
            if (!_isActionInHoldState)
                yield break;
            _animationCts = new CancellationTokenSource();
            CancellationToken cancellationToken = _animationCts.Token;
            yield return PlayOneTimeAnimationInternalAsync(_actionHoldingTick,
                _totalGameBoxTicks, cancellationToken);
            _isActionInHoldState = false;
            _actionHoldingTick = 0;

            if (!cancellationToken.IsCancellationRequested)
            {
                AnimationLoopPointReached?.Invoke(this, -2);
            }
        }

        private IEnumerator PlayAnimationInternalAsync(int loopCount,
            CancellationToken cancellationToken)
        {
            const uint startTick = 0;

            switch (loopCount)
            {
                // Infinite loop until cancelled
                case -1:
                {
                    while (!cancellationToken.IsCancellationRequested)
                    {
                        yield return PlayOneTimeAnimationInternalAsync(startTick, _totalGameBoxTicks, cancellationToken);
                        if (!cancellationToken.IsCancellationRequested)
                        {
                            AnimationLoopPointReached?.Invoke(this, loopCount);
                        }
                    }

                    break;
                }
                // Finite loop
                case > 0:
                {
                    while (!cancellationToken.IsCancellationRequested && --loopCount >= 0)
                    {
                        yield return PlayOneTimeAnimationInternalAsync(startTick, _totalGameBoxTicks, cancellationToken);
                        if (!cancellationToken.IsCancellationRequested)
                        {
                            AnimationLoopPointReached?.Invoke(this, loopCount);
                        }
                    }

                    break;
                }
                // Play until action holding point
                case -2:
                {
                    if (TryGetLastHoldingTick(out uint holdingTick))
                    {
                        _actionHoldingTick = holdingTick;
                        yield return PlayOneTimeAnimationInternalAsync(startTick, _actionHoldingTick, cancellationToken);
                        _isActionInHoldState = true;
                    }
                    else
                    {
                        yield return PlayOneTimeAnimationInternalAsync(startTick, _totalGameBoxTicks, cancellationToken);
                    }

                    if (!cancellationToken.IsCancellationRequested)
                    {
                        AnimationLoopPointReached?.Invoke(this, loopCount);
                    }

                    break;
                }
            }
        }

        private bool TryGetLastHoldingTick(out uint holdingTick)
        {
            for (int i = _events.Length - 1; i >= 0; i--)
            {
                Mv3AnimationEvent currentEvent = _events[i];
                if (currentEvent.Name.Equals(MV3_ANIMATION_HOLD_EVENT_NAME, StringComparison.OrdinalIgnoreCase))
                {
                    holdingTick = currentEvent.GameBoxTick;
                    return true;
                }
            }

            holdingTick = 0;
            return false;
        }

        private void CheckForAnimationEvents(uint currentTick)
        {
            foreach (Mv3AnimationEvent animationEvent in _events)
            {
                if (animationEvent.GameBoxTick > _lastCheckedTick && animationEvent.GameBoxTick <= currentTick)
                {
                    AnimationEventTriggered?.Invoke(this, animationEvent.Name);
                    break;
                }
            }

            _lastCheckedTick = (int)currentTick;
        }

        private IEnumerator PlayOneTimeAnimationInternalAsync(uint startTick,
            uint endTick,
            CancellationToken cancellationToken)
        {
            double lastTime = GameTimeProvider.Instance.TimeSinceStartup;
            double scaledElapsed = 0d;
            _lastCheckedTick = -1;

            CheckForAnimationEvents(startTick); // In case the startTick is an event tick

            while (!cancellationToken.IsCancellationRequested)
            {
                if (GameTimeProvider.Instance.IsPaused)
                {
                    lastTime = GameTimeProvider.Instance.TimeSinceStartup;
                    yield return null;
                    continue;
                }

                double currentTime = GameTimeProvider.Instance.TimeSinceStartup;
                double delta = currentTime - lastTime;
                lastTime = currentTime;
                if (delta > 0d)
                {
                    scaledElapsed += delta * _animationTimeScale;
                }

                uint tick = ((float)scaledElapsed).SecondsToGameBoxTick() + startTick;

                // Trigger animation events
                CheckForAnimationEvents(tick);

                if (tick >= endTick)
                {
                    yield break;
                }

                if (!IsVisibleToCamera())
                {
                    yield return null;
                    continue;
                }

                if (cancellationToken.IsCancellationRequested)
                    yield break;

                SampleGeometry(tick, endTick);

                yield return null;
            }
        }

        /// <summary>Sample a pose without starting a coroutine, advancing game time, or dispatching events.</summary>
        public void SampleAnimation(float seconds)
        {
            if (!IsInitialized)
                throw new InvalidOperationException("Animation model not initialized");
            if (!float.IsFinite(seconds))
                throw new ArgumentOutOfRangeException(nameof(seconds));
            SampleGeometry(AnimationTick(seconds), _totalGameBoxTicks);
        }

        private uint AnimationTick(float seconds) =>
            Mathf.Clamp(seconds, 0, (float)_totalGameBoxTicks / UnityPrimitivesConvertor.GameBoxTicksPerSecond).SecondsToGameBoxTick();

        // PAL3A samples attachments on the fixed battle clock. Defer the more
        // expensive vertex/normal upload until the interpolated frame is shown.
        internal void SampleBattleAttachments(float seconds)
        {
            if (UseRenderBladeClock || _tagNodePolFile == null)
                return;
            _hasSampledGeometry = false;
            SampleTagNodes(AnimationTick(seconds), _totalGameBoxTicks);
        }

        private static void FillNativeNormals(Mv3Mesh mesh, Vector3[] destination, int current, int next, float influence)
        {
            ushort[] first = mesh.KeyFrames[current].NativeNormals;
            ushort[] second = mesh.KeyFrames[next].NativeNormals;
            if (first == null || second == null || first.Length != destination.Length || second.Length != destination.Length)
                throw new InvalidOperationException("The MV3 has no original per-keyframe normals.");
            for (int vertex = 0; vertex < destination.Length; vertex++)
            {
                Vector3 a = Mv3NativeNormals.Decode(first[vertex]).ToUnityNormal();
                Vector3 b = Mv3NativeNormals.Decode(second[vertex]).ToUnityNormal();
                destination[vertex] = a * (1 - influence) + b * influence;
            }
        }

        private void SampleGeometry(uint tick, uint endTick)
        {
            int lighting = _materialManager.UsesToonRendering ? 1 : _materialManager.NativeLighting != null ? 2 : 0;
            // A fixed battle step and the render frame can request the same pose.
            // Keep the sampled geometry; clocks, events and weapon trails advance separately.
            if (_hasSampledGeometry && _lastGeometryTick == tick && _lastGeometryEndTick == endTick && _lastGeometryLighting == lighting)
                return;
            _hasSampledGeometry = false;
            // Animates the mesh
            for (int i = 0; i < _meshCount; i++)
            {
                RenderMeshComponent meshComponent = _renderMeshComponents[i];

                uint[] frameTicks = _frameTicks[i];

                int currentFrameIndex = Math.Max(0, CoreUtility.GetFloorIndex(frameTicks, tick));
                uint currentFrameTick = _frameTicks[i][currentFrameIndex];
                int nextFrameIndex = currentFrameIndex < frameTicks.Length - 1 ? currentFrameIndex + 1 : 0;
                uint nextFrameTick = nextFrameIndex == 0 ? endTick : _frameTicks[i][nextFrameIndex];

                float influence = nextFrameTick > currentFrameTick
                        ? Mathf.Clamp01(((float)tick - currentFrameTick) / (nextFrameTick - currentFrameTick)) : 0;

                Vector3[] vertices = meshComponent.MeshDataBuffer.VertexBuffer;
                Mv3AnimationKeyFrame[] frames = _meshes[i].KeyFrames;
                const float scale = UnityPrimitivesConvertor.GameBoxMv3UnitToUnityUnit;
                if (frames[currentFrameIndex].GameBoxVertices is { } start)
                {
                    GameBoxVector3[] end = frames[nextFrameIndex].GameBoxVertices;
                    for (int j = 0; j < vertices.Length; j++)
                        vertices[j] = Vector3.LerpUnclamped(start[j].ToUnityPosition(scale), end[j].ToUnityPosition(scale), influence);
                }
                else
                {
                    // All frames in this material share the same source mapping.
                    Mv3Positions positions = frames[currentFrameIndex].Positions;
                    ReadOnlySpan<int> indices = positions.Indices;
                    ReadOnlySpan<Mv3Vert> first = positions.Packed;
                    ReadOnlySpan<Mv3Vert> second = frames[nextFrameIndex].Positions.Packed;
                    for (int j = 0; j < vertices.Length; j++)
                    {
                        int source = indices[j];
                        // Match ToUnityPosition before interpolation, without constructing two GameBox vectors.
                        ref readonly Mv3Vert a = ref first[source];
                        ref readonly Mv3Vert b = ref second[source];
                        var from = new Vector3(-(float)a.X / scale, a.Y / scale, a.Z / scale);
                        var to = new Vector3(-(float)b.X / scale, b.Y / scale, b.Z / scale);
                        vertices[j] = Vector3.LerpUnclamped(from, to, influence);
                    }
                }

                meshComponent.Mesh.SetVertices(vertices);
                if (_materialManager.UsesToonRendering)
                {
                    meshComponent.MeshDataBuffer.RebuildNormalsBySourceVertex(_meshes[i].NormalIndices, _sourceNormals[i]);
                    meshComponent.Mesh.SetNormals(meshComponent.MeshDataBuffer.NormalBuffer);
                }
                else if (_materialManager.NativeLighting != null)
                {
                    FillNativeNormals(_meshes[i], meshComponent.MeshDataBuffer.NormalBuffer, currentFrameIndex, nextFrameIndex, influence);
                    meshComponent.Mesh.SetNormals(meshComponent.MeshDataBuffer.NormalBuffer);
                }
                // SetVertices alone leaves stale bounds on the dynamic MV3 mesh.
                meshComponent.Mesh.RecalculateBounds();
            }

            SampleTagNodes(tick, endTick);
            _lastGeometryTick = tick;
            _lastGeometryEndTick = endTick;
            _lastGeometryLighting = lighting;
            _hasSampledGeometry = true;
        }

        private void SampleTagNodes(uint tick, uint endTick)
        {
            if (_tagNodePolFile != null)
            {
                for (int i = 0; i < _tagNodesInfo.Length; i++)
                {
                    if (_tagNodes[i] == null)
                        continue;

                    uint[] frameTicks = _tagNodeFrameTicks[i];

                    int currentFrameIndex = Math.Max(0, CoreUtility.GetFloorIndex(frameTicks, tick));
                    uint currentFrameTick = _tagNodeFrameTicks[i][currentFrameIndex];
                    int nextFrameIndex = currentFrameIndex < frameTicks.Length - 1 ? currentFrameIndex + 1 : 0;
                    uint nextFrameTick = nextFrameIndex == 0 ? endTick : _tagNodeFrameTicks[i][nextFrameIndex];

                    float influence = nextFrameTick > currentFrameTick
                        ? Mathf.Clamp01(((float)tick - currentFrameTick) / (nextFrameTick - currentFrameTick)) : 0;

                    Vector3 position = Vector3.Lerp(
                        _tagNodesInfo[i].TagFrames[currentFrameIndex].GameBoxPosition.ToUnityPosition(),
                        _tagNodesInfo[i].TagFrames[nextFrameIndex].GameBoxPosition.ToUnityPosition(), influence);
                    Quaternion rotation = Quaternion.Slerp(
                        _tagNodesInfo[i].TagFrames[currentFrameIndex].GameBoxRotation.Mv3QuaternionToUnityQuaternion(),
                        _tagNodesInfo[i].TagFrames[nextFrameIndex].GameBoxRotation.Mv3QuaternionToUnityQuaternion(), influence);

                    _tagNodes[i].Transform.SetLocalPositionAndRotation(position, rotation);
                }
            }
        }

        public bool IsVisibleToCamera()
        {
            if (!IsInitialized)
                return false;

            foreach (RenderMeshComponent renderMeshComponent in _renderMeshComponents)
            {
                if (renderMeshComponent.MeshRenderer.IsVisible)
                    return true;
            }

            return false;
        }

        public void Dispose()
        {
            _hasSampledGeometry = false;
            if (!_hasResources)
                return;

            _hasResources = false;
            DisposeWeaponPresentation();
            _selectionBlocks.Clear();
            IsInitialized = false;

            PauseAnimation();

            _animationCts?.Dispose();
            _animationCts = null;

            if (_renderMeshComponents != null)
            {
                foreach (RenderMeshComponent renderMeshComponent in _renderMeshComponents)
                {
                    if (renderMeshComponent?.MeshRenderer == null)
                        continue;
                    renderMeshComponent.MeshRenderer.Dispose();
                    renderMeshComponent.MeshRenderer.Destroy();
                }
            }

            for (int i = 0; i < (_materials?.Length ?? 0); i++)
            {
                RenderModelOpacity materials = _materials[i];
                if (materials == null)
                    continue;

                materials.Dispose();
                _materials[i] = null;
            }

            if (_meshEntities != null)
            {
                foreach (IGameEntity meshEntity in _meshEntities)
                {
                    meshEntity?.Destroy();
                }
            }

            if (_tagNodeRenderers != null)
            {
                foreach (PolyModelRenderer renderer in _tagNodeRenderers)
                    renderer?.Dispose();
                Array.Clear(_tagNodeRenderers, 0, _tagNodeRenderers.Length);
            }

            if (_tagNodes != null)
            {
                foreach (IGameEntity tagNode in _tagNodes)
                {
                    tagNode?.Destroy(); // tagNode can be null
                }
                Array.Clear(_tagNodes, 0, _tagNodes.Length);
            }

            _isActionInHoldState = false;
            _actionHoldingTick = 0;
            _animationTimeScale = 1f;
        }
    }
}
