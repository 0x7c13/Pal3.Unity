// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Renderer
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading;
    using Core.DataReader.Cvd;
    using Core.Utilities;
    using Dev.Presenters;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Renderer;
    using Engine.Services;
    using Material;
    using Water;
    using UnityEngine;
    using Color = Core.Primitives.Color;

    /// <summary>
    /// CVD(.cvd) model renderer
    /// </summary>
    public sealed class CvdModelRenderer : GameEntityScript, IDisposable
    {
        private readonly Dictionary<string, ITexture2D> _textureCache = new();
        private readonly List<CvdNodeRenderState> _renderers = new();
        private readonly List<IDisposable> _nativeLightingBindings = new();

        private sealed class CvdNodeRenderState
        {
            public readonly CvdGeometryNode Node;
            public readonly int NativeNodeIndex;
            public readonly List<(int index, RenderMeshComponent renderMesh)> Sections = new();
            public readonly (bool positions, bool uvs)[] AnimatedChannels;
            public readonly bool[] ToonNormalsDirty;
            public (Matrix4x4 matrix, int frameIndex, float influence) Pose;

            public CvdNodeRenderState(CvdGeometryNode node, int nativeNodeIndex, (Matrix4x4 matrix, int frameIndex, float influence) pose)
            {
                Node = node;
                NativeNodeIndex = nativeNodeIndex;
                Pose = pose;
                AnimatedChannels = new (bool, bool)[node.Mesh.MeshSections.Length];
                ToonNormalsDirty = new bool[AnimatedChannels.Length];
            }
        }

        private List<Waterfall> _waterfalls;

        internal void SetWaterfalls(WaterLook? look, WaterSurfaceRegistry registry = null)
        {
            if (_waterfalls != null)
            {
                foreach (Waterfall waterfall in _waterfalls)
                    waterfall.Dispose();
                _waterfalls = null;
            }
            if (!look.HasValue)
                return;

            foreach (CvdNodeRenderState node in _renderers)
            {
                foreach (var (index, section) in node.Sections)
                {
                    string name = node.Node.Mesh.MeshSections[index].Material.TextureFileNames[0];
                    if (!Waterfall.IsFlowTexture(name))
                        continue;

                    var renderer = section.MeshRenderer.GetComponent<MeshRenderer>();
                    if (Waterfall.ForStream(renderer, section.Mesh, look.Value, registry ?? WaterSurfaceRegistry.Shared) is { } waterfall)
                        (_waterfalls ??= new()).Add(waterfall);
                }
            }
        }

        private Color _tintColor;

        private float _currentAnimationTime;
        private float _animationDuration;
        private CvdFile _cvdFile;
        private CancellationTokenSource _animationCts;
        private IGameEntity _meshRoot;

        private IMaterialManager _materialManager;

        internal IGameEntity MeshRoot => _meshRoot;

        protected override void OnEnableGameEntity()
        {
        }

        protected override void OnDisableGameEntity()
        {
            Dispose();
        }

        public void Init(CvdFile cvdFile,
            ITextureResourceProvider textureProvider,
            IMaterialManager materialManager,
            Color? tintColor = default,
            float initTime = 0f)
        {
            Dispose();
            _materialManager = materialManager;
            _animationDuration = cvdFile.AnimationDuration;
            _cvdFile = cvdFile;
            _tintColor = tintColor ?? Color.White;
            _currentAnimationTime = initTime;

            foreach (CvdGeometryNode node in cvdFile.RootNodes)
            {
                BuildTextureCache(node, textureProvider, _textureCache);
            }

            _meshRoot = GameEntityFactory.Create("Cvd Mesh",
                GameEntity, worldPositionStays: false);

            int nativeNodeIndex = 0;
            for (int i = 0; i < cvdFile.RootNodes.Length; i++)
            {
                string hashKey = $"{i}";
                RenderMeshInternal(
                    initTime,
                    hashKey,
                    cvdFile.RootNodes[i],
                    _textureCache,
                    _meshRoot,
                    ref nativeNodeIndex);
            }
        }

#if PAL3A
        internal void ChangeNativeChestTexture(ITexture2D texture)
        {
            if (texture == null)
                throw new ArgumentNullException(nameof(texture));
            foreach (var node in _renderers)
                foreach (var (_, section) in node.Sections)
                    foreach (IMaterial material in section.Materials)
                        material.SetMainTexture(texture);
        }
#endif

        internal void DisableShadows()
        {
            foreach (var node in _renderers)
                foreach (var (_, section) in node.Sections)
                    section.MeshRenderer.DisableShadows();
        }

        public float GetCurrentAnimationTime()
        {
            return _currentAnimationTime;
        }

        public void SetCurrentTime(float time)
        {
            UpdateMesh(time);
        }

        public float GetDefaultAnimationDuration(float timeScale = 1f)
        {
            if (timeScale == 0f)
                return 0f;
            return _animationDuration / MathF.Abs(timeScale);
        }

        public Bounds GetRendererBounds()
        {
            bool boundsInitialized = false;
            Bounds bounds = new(Transform.Position, Vector3.one);

            foreach (CvdNodeRenderState node in _renderers)
            {
                foreach (var (_, meshComponent) in node.Sections)
                {
                    Bounds rendererBounds = meshComponent.MeshRenderer.GetRendererBounds();
                    if (!boundsInitialized)
                    {
                        bounds = rendererBounds;
                        boundsInitialized = true;
                    }
                    else
                    {
                        bounds.Encapsulate(rendererBounds);
                    }
                }
            }

            return bounds;
        }

        public Bounds GetMeshBounds()
        {
            bool boundsInitialized = false;
            Bounds bounds = new(Vector3.zero, Vector3.one);

            foreach (CvdNodeRenderState node in _renderers)
            {
                foreach (var (_, meshComponent) in node.Sections)
                {
                    Bounds meshBounds = meshComponent.MeshRenderer.GetMeshBounds();
                    if (!boundsInitialized)
                    {
                        bounds = meshBounds;
                        boundsInitialized = true;
                    }
                    else
                    {
                        bounds.Encapsulate(meshBounds);
                    }
                }
            }

            return bounds;
        }

        private void BuildTextureCache(CvdGeometryNode node,
            ITextureResourceProvider textureProvider,
            Dictionary<string, ITexture2D> textureCache)
        {
            if (node.IsGeometryNode)
            {
                foreach (CvdMeshSection meshSection in node.Mesh.MeshSections)
                {
                    if (meshSection.GameBoxTriangles.Length == 0)
                        continue;
                    string textureName = meshSection.Material.TextureFileNames[0];
                    if (string.IsNullOrEmpty(textureName))
                        continue;
                    if (textureCache.ContainsKey(textureName))
                        continue;
                    ITexture2D texture2D = textureProvider.GetTexture(textureName);
                    if (texture2D != null)
                        textureCache[textureName] = texture2D;
                }
            }

            foreach (CvdGeometryNode childNode in node.Children)
            {
                BuildTextureCache(childNode, textureProvider, textureCache);
            }
        }

        private static (bool positions, bool uvs) ClassifyAnimatedChannels(CvdMeshSection section)
        {
            if (section.FrameVertices.Length <= 1)
                return (false, false);
            CvdVertex[] first = section.FrameVertices[0];
            bool positions = false;
            bool uvs = false;
            // A later frame with identical bits has the same self-Lerp result.
            // Check numerical stability once, and stop scanning each channel as
            // soon as it is known to animate.
            for (int i = 0; i < first.Length; i++)
            {
                if (!positions)
                {
                    Vector3 p = first[i].GameBoxPosition.CvdPositionToUnityPosition();
                    Vector3 midpoint = Vector3.Lerp(p, p, .5f);
                    positions = !Same(p.x, midpoint.x) || !Same(p.y, midpoint.y) || !Same(p.z, midpoint.z);
                }
                if (!uvs)
                {
                    Vector2 uv = first[i].Uv.ToUnityVector2();
                    Vector2 midpoint = Vector2.Lerp(uv, uv, .5f);
                    uvs = !Same(uv.x, midpoint.x) || !Same(uv.y, midpoint.y);
                }
                if (positions && uvs)
                    return (true, true);
            }
            for (int frameIndex = 1; frameIndex < section.FrameVertices.Length; frameIndex++)
            {
                CvdVertex[] frame = section.FrameVertices[frameIndex];
                if (frame.Length != first.Length)
                    return (true, true);
                for (int i = 0; i < frame.Length; i++)
                {
                    if (!positions)
                    {
                        Vector3 p = frame[i].GameBoxPosition.CvdPositionToUnityPosition();
                        Vector3 p0 = first[i].GameBoxPosition.CvdPositionToUnityPosition();
                        positions = !Same(p.x, p0.x) || !Same(p.y, p0.y) || !Same(p.z, p0.z);
                    }
                    if (!uvs)
                    {
                        Vector2 uv = frame[i].Uv.ToUnityVector2();
                        Vector2 uv0 = first[i].Uv.ToUnityVector2();
                        uvs = !Same(uv.x, uv0.x) || !Same(uv.y, uv0.y);
                    }
                    if (positions && uvs)
                        return (true, true);
                }
            }
            return (positions, uvs);

            static bool Same(float a, float b) => !float.IsNaN(a) && !float.IsInfinity(a) &&
                BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
        }

        private static int GetFrameIndex(float[] keyTimes, float time)
        {
            int frameIndex = 0;

            if (keyTimes.Length == 1 ||
                time >= keyTimes[^1])
            {
                frameIndex = keyTimes.Length - 1;
            }
            else
            {
                frameIndex = CoreUtility.GetFloorIndex(keyTimes, time);
            }

            return frameIndex;
        }

        private static Matrix4x4 GetFrameMatrix(float time, CvdGeometryNode node)
        {
            Vector3 position = GetPosition(time, node.PositionKeyInfos);
            Quaternion rotation = GetRotation(time, node.RotationKeyInfos);
            (Vector3 scale, Quaternion scaleRotation) = GetScale(time, node.ScaleKeyInfos);

            Quaternion scalePreRotation = scaleRotation;
            Quaternion scaleInverseRotation = Quaternion.Inverse(scalePreRotation);

            return Matrix4x4.Translate(position)
                   * Matrix4x4.Scale(new Vector3(node.Scale, node.Scale, node.Scale))
                   * Matrix4x4.Rotate(rotation)
                   * Matrix4x4.Rotate(scalePreRotation)
                   * Matrix4x4.Scale(scale)
                   * Matrix4x4.Rotate(scaleInverseRotation);
        }

        private void RenderMeshInternal(
            float initTime,
            string meshName,
            CvdGeometryNode node,
            Dictionary<string, ITexture2D> textureCache,
            IGameEntity parent,
            ref int nativeNodeIndex)
        {
            int fileNodeIndex = nativeNodeIndex++;
            IGameEntity meshEntity = GameEntityFactory.Create(meshName, parent, worldPositionStays: false);

            if (node.IsGeometryNode)
            {
                var nodeMeshes = new CvdNodeRenderState(node, fileNodeIndex, SamplePose(node, initTime));
                var (frameMatrix, frameIndex, influence) = nodeMeshes.Pose;
                bool usesToon = _materialManager.UsesToonRendering;

                for (int i = 0; i < node.Mesh.MeshSections.Length; i++)
                {
                    CvdMeshSection meshSection = node.Mesh.MeshSections[i];
                    if (meshSection.GameBoxTriangles.Length == 0)
                        continue;

                    string sectionHashKey = $"{meshName}_{i}";

                    string textureName = meshSection.Material.TextureFileNames[0];
                    if (string.IsNullOrEmpty(textureName) || !textureCache.TryGetValue(textureName, out ITexture2D texture))
                        continue;

                    int vertexCount = meshSection.FrameVertices[frameIndex].Length;
                    // Source frames belong to this renderer lifetime. Reinitializing
                    // an edited resource rebuilds channel classification.
                    nodeMeshes.AnimatedChannels[i] = ClassifyAnimatedChannels(meshSection);
                    MeshDataBuffer meshDataBuffer = new(vertexCount, _materialManager.NativeLighting != null ? vertexCount : 0,
                        vertexCount, meshSection.GameBoxTriangles.Length);
                    meshSection.GameBoxTriangles.ToUnityTriangles(meshDataBuffer.TriangleBuffer);
                    UpdateMeshDataBuffer(meshDataBuffer, meshSection, frameIndex, influence, frameMatrix);

                    IGameEntity meshSectionEntity = GameEntityFactory.Create($"{sectionHashKey}",
                        meshEntity, worldPositionStays: false);

                    // Attach BlendFlag and GameBoxMaterial to the GameEntity for better debuggability.
#if UNITY_EDITOR
                    MaterialInfoPresenter materialInfoPresenter = meshEntity.AddComponent<MaterialInfoPresenter>();
                    materialInfoPresenter.blendFlag = meshSection.BlendFlag;
                    materialInfoPresenter.material = meshSection.Material;
#endif

                    IMaterial[] materials = _materialManager.CreateStandardMaterials(
                        RendererType.Cvd,
                        mainTexture: (textureName, texture),
                        bakedLightmap: default, // CVD models don't have shadow textures
                        tintColor: _tintColor,
                        blendFlag: meshSection.BlendFlag,
                        sourceMaterial: meshSection.Material);

                    StaticMeshRenderer meshRenderer = meshSectionEntity.AddComponent<StaticMeshRenderer>();
                    Mesh renderMesh = meshRenderer.Render(
                        vertices: meshDataBuffer.VertexBuffer,
                        triangles: meshDataBuffer.TriangleBuffer,
                        normals: _materialManager.NativeLighting != null ? meshDataBuffer.NormalBuffer : null,
                        mainTextureUvs: (channel: 0, uvs: meshDataBuffer.UvBuffer),
                        secondaryTextureUvs: default, // CVD models don't have secondary texture
                        materials: materials,
                        isDynamic: true);

                    if (usesToon)
                        renderMesh.RecalculateNormals();

                    if (_materialManager.NativeLighting != null)
                    {
                        // The IPOL loader retains VertStart from its last loaded
                        // frame as the section's light-selection point.
                        Vector3 anchor = meshSection.FrameVertices[^1][0].GameBoxPosition.CvdPositionToUnityPosition();
                        _nativeLightingBindings.Add(_materialManager.NativeLighting.Bind(
                            meshRenderer.GetComponent<MeshRenderer>(), anchor, false, false, false,
                            UnityPrimitivesConvertor.GameBoxUnitToUnityUnit, () => nodeMeshes.Pose.matrix));
                    }

                    nodeMeshes.Sections.Add((i, new RenderMeshComponent
                    {
                        Mesh = renderMesh,
                        MeshRenderer = meshRenderer,
                        Materials = materials,
                        MeshDataBuffer = meshDataBuffer
                    }));
                }

                _renderers.Add(nodeMeshes);
            }

            for (int i = 0; i < node.Children.Length; i++)
            {
                string childMeshName = $"{meshName}-{i}";
                RenderMeshInternal(initTime,
                    childMeshName,
                    node.Children[i],
                    textureCache,
                    meshEntity,
                    ref nativeNodeIndex);
            }
        }

        private (Matrix4x4 matrix, int frameIndex, float influence) SamplePose(CvdGeometryNode node, float time)
        {
            float[] times = node.Mesh.AnimationTimeKeys;
            int frameIndex = GetFrameIndex(times, time);
            float influence = time > float.Epsilon && frameIndex + 1 < times.Length
                ? (time - times[frameIndex]) / (times[frameIndex + 1] - times[frameIndex])
                : 0f;
            return (GetFrameMatrix(time, node), frameIndex, influence);
        }

        private static void UpdateMeshDataBuffer(MeshDataBuffer meshDataBuffer,
            CvdMeshSection meshSection,
            int frameIndex,
            float influence,
            Matrix4x4 matrix,
            bool updateUvs = true,
            bool updateNormals = true,
            bool updatePositions = true)
        {
            CvdVertex[] frameVertices = meshSection.FrameVertices[frameIndex];
            if (updateNormals && meshDataBuffer.NormalBuffer?.Length > 0)
            {
                // gbIpolMesh::DrawSubSet copies the current frame's authored
                // normals while interpolating only positions and UVs. Keep
                // normals in source space; the lighting binding undoes the
                // node matrix baked into positions, including nonuniform scale.
                for (int i = 0; i < frameVertices.Length; i++)
                    meshDataBuffer.NormalBuffer[i] = frameVertices[i].GameBoxNormal.CvdPositionToUnityPosition(1);
            }

            if (!updatePositions && !updateUvs)
                return;
            if (influence < float.Epsilon)
            {
                for (int i = 0; i < frameVertices.Length; i++)
                {
                    if (updatePositions)
                        meshDataBuffer.VertexBuffer[i] = matrix.MultiplyPoint3x4(
                            frameVertices[i].GameBoxPosition.CvdPositionToUnityPosition());
                    if (updateUvs)
                        meshDataBuffer.UvBuffer[i] = frameVertices[i].Uv.ToUnityVector2();
                }
            }
            else
            {
                CvdVertex[] toFrameVertices = meshSection.FrameVertices[frameIndex + 1];
                for (int i = 0; i < frameVertices.Length; i++)
                {
                    if (updatePositions)
                    {
                        Vector3 lerpPosition = Vector3.Lerp(
                            frameVertices[i].GameBoxPosition.CvdPositionToUnityPosition(),
                            toFrameVertices[i].GameBoxPosition.CvdPositionToUnityPosition(), influence);
                        meshDataBuffer.VertexBuffer[i] = matrix.MultiplyPoint3x4(lerpPosition);
                    }
                    if (updateUvs)
                    {
                        meshDataBuffer.UvBuffer[i] = Vector2.Lerp(frameVertices[i].Uv.ToUnityVector2(),
                            toFrameVertices[i].Uv.ToUnityVector2(), influence);
                    }
                }
            }
        }

        private void UpdateMesh(float time)
        {
            _currentAnimationTime = time;
            foreach (CvdNodeRenderState node in _renderers)
                ApplyNodePose(node, SamplePose(node.Node, time));
        }

        internal void SetNativePlaybackSamples(CvdFile file, CvdNativeTiming timing,
            IReadOnlyList<NativeCvdNodeSample> samples, float rootTime)
        {
            if (!ReferenceEquals(file, _cvdFile))
                throw new ArgumentException("Native CVD samples belong to a different model.", nameof(file));
            if (samples.Count != timing.Nodes.Count)
                throw new ArgumentException("Every CVD file node requires a sample.", nameof(samples));
            StopCurrentAnimation();
            _currentAnimationTime = rootTime;
            foreach (CvdNodeRenderState node in _renderers)
            {
                CvdNativeTiming.Node nativeNode = timing.Nodes[node.NativeNodeIndex];
                NativeCvdNodeSample sample = samples[node.NativeNodeIndex];
                ApplyNodePose(node, SampleNativePose(nativeNode, sample));
                foreach (var (sectionIndex, renderMesh) in node.Sections)
                {
                    if (nativeNode.MaterialTimes[sectionIndex].Length == 0)
                        continue;
                    var material = SampleNativeMaterial(node.Node.Mesh.MeshSections[sectionIndex],
                        nativeNode.MaterialTimes[sectionIndex], sample.MeshTime);
                    ApplyNativeMaterial(renderMesh.Materials, material);
                }
            }
        }

        internal static (Matrix4x4 matrix, int frameIndex, float influence) SampleNativePose(
            CvdNativeTiming.Node node, NativeCvdNodeSample sample)
        {
            float[] times = node.VertexTimes;
            int frame = GetFrameIndex(times, sample.MeshTime);
            float influence = sample.MeshTime > float.Epsilon && frame + 1 < times.Length
                ? (sample.MeshTime - times[frame]) / (times[frame + 1] - times[frame])
                : 0f;
            // File-parent entities carry no local transform: all native nodes
            // share the synthetic root. The matrix is baked into mesh vertices.
            return (GetFrameMatrix(sample.CachedTransformTime, node.SamplingGeometry), frame, influence);
        }

        internal static Core.Primitives.GameBoxMaterial SampleNativeMaterial(CvdMeshSection section,
            float[] times, float meshTime)
        {
            if (times.Length == 0)
                return section.Material;
            int frame = GetFrameIndex(times, meshTime);
            var from = section.AnimationMaterials[frame];
            if (frame + 1 == times.Length)
                return from;
            var to = section.AnimationMaterials[frame + 1];
            float t = (meshTime - times[frame]) / (times[frame + 1] - times[frame]);
            float inverse = 1f - t;
            return new Core.Primitives.GameBoxMaterial
            {
                // gbIpolMesh::IpolColorFlt uses these reversed weights.
                Diffuse = Interpolate(from.Diffuse, to.Diffuse),
                Ambient = Interpolate(from.Ambient, to.Ambient),
                Specular = Interpolate(from.Specular, to.Specular),
                Emissive = Interpolate(from.Emissive, to.Emissive),
                SpecularPower = from.SpecularPower * t + to.SpecularPower * inverse,
                TextureFileNames = section.Material.TextureFileNames
            };

            Color Interpolate(Color a, Color b)
            {
                return new Color(a.R * t + b.R * inverse, a.G * t + b.G * inverse,
                    a.B * t + b.B * inverse, a.A * t + b.A * inverse);
            }
        }

        private void ApplyNativeMaterial(IMaterial[] materials, Core.Primitives.GameBoxMaterial source)
        {
            // These are the existing shader's material inputs. Each section owns
            // its rented materials; resource/shared template materials stay intact.
            foreach (IMaterial material in materials)
            {
                if (_materialManager.UsesToonRendering)
                {
                    material.SetFloat(ShaderUtility.GetPropertyIdByName("_SourceDiffuseAlpha"), source.Diffuse.A);
                }
                else
                {
                    material.SetColor(ShaderUtility.GetPropertyIdByName("_GbMaterialDiffuse"), source.Diffuse);
                    material.SetColor(ShaderUtility.GetPropertyIdByName("_GbMaterialAmbient"), source.Ambient);
                }
            }
        }

        private void ApplyNodePose(CvdNodeRenderState node,
            (Matrix4x4 matrix, int frameIndex, float influence) pose)
        {
            var previous = node.Pose;
            bool matrixChanged = !pose.matrix.Equals(previous.matrix);
            bool vertexFrameChanged = pose.frameIndex != previous.frameIndex || pose.influence != previous.influence;
            if (!matrixChanged && !vertexFrameChanged)
                return;
            node.Pose = pose;
            bool usesToon = _materialManager.UsesToonRendering;
            // Native authored normals depend only on the discrete vertex frame,
            // not its position interpolation or the matrix baked into positions.
            bool updateNormals = usesToon || _materialManager.NativeLighting == null ||
                pose.frameIndex != previous.frameIndex;
            bool normalTransformChanged = usesToon &&
                (!pose.matrix.GetColumn(0).Equals(previous.matrix.GetColumn(0)) ||
                 !pose.matrix.GetColumn(1).Equals(previous.matrix.GetColumn(1)) ||
                 !pose.matrix.GetColumn(2).Equals(previous.matrix.GetColumn(2)));
            foreach (var (sectionIndex, renderMesh) in node.Sections)
            {
                Mesh mesh = renderMesh.Mesh;
                MeshDataBuffer buffer = renderMesh.MeshDataBuffer;
                CvdMeshSection source = node.Node.Mesh.MeshSections[sectionIndex];
                var animated = node.AnimatedChannels[sectionIndex];
                // Mixed custom managers retain their old authored/Toon normal
                // ordering. Non-finite interpolation must retain full arithmetic.
                bool fullUpdate = usesToon && _materialManager.NativeLighting != null ||
                    float.IsNaN(pose.influence) || float.IsInfinity(pose.influence) ||
                    float.IsNaN(previous.influence) || float.IsInfinity(previous.influence);
                bool positionsChanged = fullUpdate || matrixChanged || vertexFrameChanged && animated.positions;
                bool uvsChanged = vertexFrameChanged && (fullUpdate || animated.uvs);
                UpdateMeshDataBuffer(buffer, source, pose.frameIndex, pose.influence, pose.matrix,
                    uvsChanged, updateNormals, positionsChanged);
                if (positionsChanged)
                {
                    renderMesh.MeshRenderer.SetDynamicVertices(buffer.VertexBuffer);
                    node.ToonNormalsDirty[sectionIndex] = true;
                }
                if (_materialManager.NativeLighting != null && updateNormals)
                    mesh.SetNormals(buffer.NormalBuffer);
                if (usesToon && (vertexFrameChanged || normalTransformChanged) &&
                    (fullUpdate || node.ToonNormalsDirty[sectionIndex]))
                {
                    mesh.RecalculateNormals();
                    node.ToonNormalsDirty[sectionIndex] = false;
                }
                if (uvsChanged)
                    mesh.SetUVs(0, buffer.UvBuffer);
                if (positionsChanged)
                    mesh.RecalculateBounds();
            }
        }

        public IEnumerator PlayOneTimeAnimationAsync(bool startFromBeginning, float timeScale = 1f)
        {
            yield return PlayAnimationAsync(timeScale, 1, 1f, startFromBeginning);
        }

        public void StartOneTimeAnimation(bool startFromBeginning, float timeScale = 1f, Action onFinished = null)
        {
            StartCoroutine(PlayAnimationAsync(timeScale, 1, 1f, startFromBeginning, onFinished));
        }

        public void LoopAnimation(float timeScale = 1f)
        {
            StartCoroutine(PlayAnimationAsync(timeScale, -1, 1f, true));
        }

        /// <summary>
        /// Play CVD animation.
        /// </summary>
        /// <param name="timeScale">1f: default scale of time, -1f: reverse animation with default speed</param>
        /// <param name="loopCount">Loop count, -1 means loop forever</param>
        /// <param name="durationPercentage">1f: full length of the animation, .5f: half of the animation</param>
        /// <param name="startFromBeginning">Start the animation from beginning instead of current time</param>
        /// <param name="onFinished">On animation finished playing</param>
        public IEnumerator PlayAnimationAsync(float timeScale,
            int loopCount,
            float durationPercentage,
            bool startFromBeginning,
            Action onFinished = null)
        {
            if (timeScale == 0f ||
                durationPercentage is <= 0f or > 1f ||
                _animationDuration < float.Epsilon ||
                _renderers.Count == 0)
            {
                EngineLogger.LogError("Invalid parameters for playing CVD animation");
                yield break;
            }

            StopCurrentAnimation();

            _animationCts?.Dispose();
            _animationCts = new CancellationTokenSource();

            yield return PlayAnimationInternalAsync(timeScale,
                _animationDuration * durationPercentage,
                loopCount,
                startFromBeginning,
                onFinished,
                _animationCts.Token);
        }

        private IEnumerator PlayAnimationInternalAsync(float timeScale,
            float duration,
            int loopCount,
            bool startFromBeginning,
            Action onFinished,
            CancellationToken cancellationToken)
        {
            if (loopCount == -1)
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    yield return PlayOneTimeAnimationInternalAsync(timeScale, duration, startFromBeginning, cancellationToken);
                    startFromBeginning = true;
                }
            }
            else if (loopCount > 0)
            {
                while (!cancellationToken.IsCancellationRequested && --loopCount >= 0)
                {
                    yield return PlayOneTimeAnimationInternalAsync(timeScale, duration, startFromBeginning, cancellationToken);
                    startFromBeginning = true;
                }
            }

            onFinished?.Invoke();
        }

        private IEnumerator PlayOneTimeAnimationInternalAsync(float timeScale,
            float duration,
            bool startFromBeginning,
            CancellationToken cancellationToken)
        {
            double startTime = GameTimeProvider.Instance.TimeSinceStartup;
            float initialTime = startFromBeginning ? timeScale > 0f ? 0f : duration : _currentAnimationTime;

            while (!cancellationToken.IsCancellationRequested)
            {
                if (GameTimeProvider.Instance.IsPaused)
                {
                    yield return null;
                    continue;
                }

                // Calculate the elapsed time and adjust it based on the time scale.
                float elapsed = (float)(GameTimeProvider.Instance.TimeSinceStartup - startTime);
                float adjustedTime = initialTime + elapsed * timeScale;

                // Check if the animation is complete based on the time scale and either the duration or the zero-bound.
                bool isComplete = timeScale > 0 ? adjustedTime >= duration : adjustedTime <= 0;
                if (isComplete)
                {
                    UpdateMesh(timeScale > 0 ? duration : 0f);
                    yield break;
                }

                UpdateMesh(adjustedTime);

                yield return null;
            }
        }

        private static Vector3 GetPosition(float time, CvdAnimationPositionKeyFrame[] nodePositionInfo)
        {
            if (nodePositionInfo.Length == 1)
                return nodePositionInfo[0].GameBoxPosition.CvdPositionToUnityPosition();

            // Find the two keyframes that the current time lies between
            // using binary search
            int startIndex = 0;
            int endIndex = nodePositionInfo.Length - 1;
            while (endIndex - startIndex > 1)
            {
                int midIndex = (startIndex + endIndex) / 2;
                if (nodePositionInfo[midIndex].Time > time)
                {
                    endIndex = midIndex;
                }
                else
                {
                    startIndex = midIndex;
                }
            }

            // Interpolate between the two keyframes based on the time
            CvdAnimationPositionKeyFrame fromKeyFrame = nodePositionInfo[startIndex];
            CvdAnimationPositionKeyFrame toKeyFrame = nodePositionInfo[endIndex];
            float influence = (time - fromKeyFrame.Time) / (toKeyFrame.Time - fromKeyFrame.Time);
            return Vector3.Lerp(fromKeyFrame.GameBoxPosition.CvdPositionToUnityPosition(),
                toKeyFrame.GameBoxPosition.CvdPositionToUnityPosition(), influence);
        }

        private static (Vector3 Scale, Quaternion Rotation) GetScale(float time,
            CvdAnimationScaleKeyFrame[] nodeScaleInfo)
        {
            if (nodeScaleInfo.Length == 1)
            {
                CvdAnimationScaleKeyFrame scaleKeyFrame = nodeScaleInfo[0];
                return (scaleKeyFrame.GameBoxScale.CvdScaleToUnityScale(),
                    scaleKeyFrame.GameBoxRotation.CvdQuaternionToUnityQuaternion());
            }

            // Find the two keyframes that the current time lies between
            // using binary search
            int startIndex = 0;
            int endIndex = nodeScaleInfo.Length - 1;
            while (endIndex - startIndex > 1)
            {
                int midIndex = (startIndex + endIndex) / 2;
                if (nodeScaleInfo[midIndex].Time > time)
                {
                    endIndex = midIndex;
                }
                else
                {
                    startIndex = midIndex;
                }
            }

            // Interpolate between the two keyframes based on the time
            CvdAnimationScaleKeyFrame fromKeyFrame = nodeScaleInfo[startIndex];
            CvdAnimationScaleKeyFrame toKeyFrame = nodeScaleInfo[endIndex];
            float influence = (time - fromKeyFrame.Time) / (toKeyFrame.Time - fromKeyFrame.Time);
            Quaternion calculatedRotation = Quaternion.Slerp(
                fromKeyFrame.GameBoxRotation.CvdQuaternionToUnityQuaternion(),
                toKeyFrame.GameBoxRotation.CvdQuaternionToUnityQuaternion(), influence);
            Vector3 calculatedScale = Vector3.Lerp(
                fromKeyFrame.GameBoxScale.CvdScaleToUnityScale(),
                toKeyFrame.GameBoxScale.CvdScaleToUnityScale(), influence);
            return (calculatedScale, calculatedRotation);
        }

        private static Quaternion GetRotation(float time,
            CvdAnimationRotationKeyFrame[] nodeRotationInfo)
        {
            if (nodeRotationInfo.Length == 1)
                return nodeRotationInfo[0].GameBoxRotation.CvdQuaternionToUnityQuaternion();

            // Find the two keyframes that the current time lies between
            int startIndex = 0;
            int endIndex = nodeRotationInfo.Length - 1;
            while (endIndex - startIndex > 1)
            {
                int midIndex = (startIndex + endIndex) / 2;
                if (nodeRotationInfo[midIndex].Time > time)
                {
                    endIndex = midIndex;
                }
                else
                {
                    startIndex = midIndex;
                }
            }

            // Interpolate between the two keyframes based on the curve type
            CvdAnimationRotationKeyFrame fromKeyFrame = nodeRotationInfo[startIndex];
            CvdAnimationRotationKeyFrame toKeyFrame = nodeRotationInfo[endIndex];
            float influence = (time - fromKeyFrame.Time) / (toKeyFrame.Time - fromKeyFrame.Time);
            return Quaternion.Slerp(
                fromKeyFrame.GameBoxRotation.CvdQuaternionToUnityQuaternion(),
                toKeyFrame.GameBoxRotation.CvdQuaternionToUnityQuaternion(), influence);
        }

        public void StopCurrentAnimation()
        {
            if (_animationCts != null && !_animationCts.IsCancellationRequested)
            {
                _animationCts.Cancel();
            }
        }

        public void Dispose()
        {
            SetWaterfalls(null);
            StopCurrentAnimation();
            _animationCts?.Dispose();
            _animationCts = null;
            foreach (IDisposable binding in _nativeLightingBindings)
                binding.Dispose();
            _nativeLightingBindings.Clear();

            foreach (CvdNodeRenderState node in _renderers)
            {
                foreach (var (_, component) in node.Sections)
                {
                    if (component.MeshRenderer != null)
                    {
                        component.MeshRenderer.Dispose();
                        component.MeshRenderer.Destroy();
                    }
                    _materialManager.ReturnToPool(component.Materials);
                }
            }
            _renderers.Clear();
            _meshRoot?.Destroy();
            _meshRoot = null;
            // Textures are borrowed from the provider; release only our references.
            _textureCache.Clear();
            _materialManager = null;
            _cvdFile = null;
        }
    }
}
