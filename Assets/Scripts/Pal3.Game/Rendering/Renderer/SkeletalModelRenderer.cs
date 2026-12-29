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
    using Core.DataReader.Msh;
    using Core.DataReader.Mov;
    using Core.DataReader.Mtl;
    using Core.Primitives;
    using Core.Utilities;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Renderer;
    using Engine.Services;
    using Material;
    using Rendering;
    using UnityEngine;
    using Color = Core.Primitives.Color;

    internal sealed class Bone
    {
        public string Name
        {
            get;
        }

        public IGameEntity GameEntity
        {
            get;
        }

        public BoneNode BoneNode
        {
            get;
        }

        public Matrix4x4 BindPoseModelToBoneSpace
        {
            get; set;
        }

        public Matrix4x4 CurrentPoseToModelMatrix
        {
            get; set;
        }

        public Matrix4x4 SkinningMatrix
        {
            get; set;
        }

        public MovBoneAnimationTrack? AnimationTrack
        {
            get; private set;
        }

        public uint[] FrameTicks
        {
            get; private set;
        }

        public Bone(string name, IGameEntity gameEntity, BoneNode boneNode)
        {
            Name = name;
            GameEntity = gameEntity;
            BoneNode = boneNode;
            BindPoseModelToBoneSpace = Matrix4x4.identity;
            CurrentPoseToModelMatrix = Matrix4x4.identity;
        }

        public bool IsRoot()
        {
            return BoneNode.ParentId == -1;
        }

        public void SetAnimationTrack(MovBoneAnimationTrack track)
        {
            AnimationTrack = track;

            if (FrameTicks == null || FrameTicks.Length != track.KeyFrames.Length)
            {
                FrameTicks = new uint[track.KeyFrames.Length];
            }

            for (int i = 0; i < track.KeyFrames.Length; i++)
            {
                FrameTicks[i] = track.KeyFrames[i].KeySeconds.SecondsToGameBoxTick();
            }
        }

        public void DisposeAnimationTrack()
        {
            AnimationTrack = null;
            CurrentPoseToModelMatrix = Matrix4x4.identity;
        }
    }

    /// <summary>
    /// Skeletal animation model renderer
    /// MSH(.msh) + MOV(.mov)
    /// </summary>
    public sealed class SkeletalModelRenderer : GameEntityScript, IDisposable
    {
        private IMaterialManager _materialManager;

        private MshFile _mshFile;
        private MovFile _movFile;

        private (string textureName, ITexture2D texture) _mainTexture;
        private ITexture2D _texture;
        private Color _tintColor;
        private RenderModelOpacity _materials;

        private readonly Dictionary<int, Bone> _bones = new();

        private IGameEntity _rootBoneEntity;
        private IGameEntity[] _meshEntities;
        private RenderMeshComponent[] _renderMeshComponents;

        private CancellationTokenSource _animationCts;
        private float? _heldAt;
        private float _animationTimeScale = 1f;

        public bool IsActionInHoldState => _heldAt.HasValue;

        public float AnimationTimeScale => _animationTimeScale;

        public void SetAnimationTimeScale(float timeScale)
        {
            _animationTimeScale = float.IsFinite(timeScale) && timeScale >= 0f ? timeScale : 1f;
        }

        private int[][] _indexBuffer;
        private Vector3[][] _allVerticesBuffer;
        private int[][] _normalIndices;
        private Vector3[][] _bindNormals;
        private Vector3[][] _posedNormals;

        public bool IsInitialized
        {
            get; private set;
        }

        protected override void OnEnableGameEntity()
        {
        }

        protected override void OnDisableGameEntity()
        {
            Dispose();
        }

        public void Init(MshFile mshFile,
            MtlFile mtlFile,
            IMaterialManager materialManager,
            ITextureResourceProvider textureProvider,
            Color? tintColor = default)
        {
            Dispose();

            _mshFile = mshFile;
            _materialManager = materialManager;
            _tintColor = tintColor ?? Color.White;

            // All .mtl files in PAL3 contain only one material,
            // and there is only one texture in the material
            // so we only need to load the first texture from the
            // first material to use as the main texture for the whole model
            string textureName = mtlFile.Materials[0].TextureFileNames[0];
            _mainTexture = (mtlFile.Materials[0].TextureFileNames[0], textureProvider.GetTexture(textureName));

            SetupBone(_mshFile.RootBoneNode, parentBone: null);
            RenderMesh();

            IsInitialized = true;
        }

        public void SetOpacity(float opacity)
        {
            if (_materials == null)
                return;

            IMaterial[] previous = _materials.Materials;
            _materials.SetOpacity(RenderModelOpacity.Normalize(opacity));
            if (_materials.Materials == previous)
                return;

            foreach (RenderMeshComponent mesh in _renderMeshComponents)
                mesh.MeshRenderer.SetMaterials(_materials.Materials);
        }

        internal void ChangeTexture(string texturePath, ITexture2D texture) =>
            _materials?.ChangeTexture(texturePath, texture);

        public void StartAnimation(MovFile movFile, int loopCount = -1, Action onCompleted = null)
        {
            if (!IsInitialized)
            {
                throw new Exception("Animation model not initialized");
            }

            SetupAnimationTrack(movFile);
            _heldAt = null;
            float? holdPoint = null;
            if (loopCount == -2 && movFile.AnimationEvents != null)
            {
                int index = Array.FindIndex(movFile.AnimationEvents, animationEvent =>
                    string.Equals(animationEvent.Name, "hold", StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                    holdPoint = Mathf.Clamp(movFile.AnimationEvents[index].KeySeconds, 0f, movFile.Duration);
            }

            BeginAnimation(loopCount, 0f, holdPoint, onCompleted);
        }

        public void ResumeAction(Action onCompleted)
        {
            if (!_heldAt.HasValue)
                return;

            float resumeFrom = _heldAt.Value;
            _heldAt = null;
            BeginAnimation(1, resumeFrom, holdPoint: null, onCompleted);
        }

        private void BeginAnimation(int loopCount, float from, float? holdPoint, Action onCompleted)
        {
            PauseAnimation();
            _animationCts?.Dispose();
            _animationCts = new CancellationTokenSource();
            StartCoroutine(PlayAnimationInternalAsync(loopCount, from, holdPoint, _animationCts.Token, onCompleted));
        }

        /// <summary>Sample a pose in seconds without starting playback or changing the game clock.</summary>
        public void SampleAnimation(MovFile animation, float seconds)
        {
            if (!IsInitialized)
                throw new InvalidOperationException("Animation model not initialized");
            if (animation == null)
                throw new ArgumentNullException(nameof(animation));
            if (!float.IsFinite(seconds))
                throw new ArgumentOutOfRangeException(nameof(seconds));
            if (!ReferenceEquals(_movFile, animation))
                SetupAnimationTrack(animation);
            uint tick = Mathf.Clamp(seconds, 0, _movFile.Duration).SecondsToGameBoxTick();
            UpdateBone(_bones[0], tick);
            UpdateSkinning();
        }

        public void PauseAnimation()
        {
            if (_animationCts is { IsCancellationRequested: false })
            {
                _animationCts.Cancel();
            }
        }

        private void SetupAnimationTrack(MovFile movFile)
        {
            // Reset all existing bone animation tracks
            foreach (Bone bone in _bones.Values)
            {
                bone.DisposeAnimationTrack();
            }

            _movFile = movFile;

            // Bind animation tracks from mov file
            foreach (MovBoneAnimationTrack track in _movFile.BoneAnimationTracks)
            {
                if (_bones.TryGetValue(track.BoneId, out Bone bonne))
                {
                    bonne.SetAnimationTrack(track);
                }
            }
        }

        private IEnumerator PlayAnimationInternalAsync(int loopCount, float from, float? holdPoint,
            CancellationToken cancellationToken, Action onCompleted)
        {
            switch (loopCount)
            {
                // Infinite loop until cancelled
                case -1:
                {
                    while (!cancellationToken.IsCancellationRequested)
                    {
                        yield return PlayOneTimeAnimationInternalAsync(0f, _movFile.Duration, cancellationToken);
                    }

                    break;
                }
                case -2:
                    yield return PlayOneTimeAnimationInternalAsync(0f, holdPoint ?? _movFile.Duration, cancellationToken);
                    if (!cancellationToken.IsCancellationRequested)
                        _heldAt = holdPoint;
                    break;
                // Finite loop
                case > 0:
                {
                    while (!cancellationToken.IsCancellationRequested && --loopCount >= 0)
                    {
                        yield return PlayOneTimeAnimationInternalAsync(from, _movFile.Duration, cancellationToken);
                    }

                    break;
                }
            }
            if (!cancellationToken.IsCancellationRequested)
                onCompleted?.Invoke();
        }

        private IEnumerator PlayOneTimeAnimationInternalAsync(float from, float to, CancellationToken cancellationToken)
        {
            double lastTime = GameTimeProvider.Instance.TimeSinceStartup;
            double scaledElapsed = 0d;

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

                float seconds = from + (float)scaledElapsed;

                bool finished = seconds >= to;
                if (finished || IsVisibleToCamera())
                {
                    uint tick = Mathf.Min(seconds, to).SecondsToGameBoxTick();
                    UpdateBone(_bones[0], tick);
                    UpdateSkinning();
                }

                if (finished)
                    yield break;
                yield return null;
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

        private void UpdateBone(Bone bone, uint tick)
        {
            IGameEntity boneEntity = bone.GameEntity;
            MovBoneAnimationTrack? track = bone.AnimationTrack;
            BoneNode boneNode = bone.BoneNode;

            if (track != null)
            {
                int currentFrameIndex = Math.Max(0, CoreUtility.GetFloorIndex(bone.FrameTicks, tick));
                uint currentFrameTick = bone.FrameTicks[currentFrameIndex];
                int nextFrameIndex = currentFrameIndex < bone.FrameTicks.Length - 1 ? currentFrameIndex + 1 : 0;
                uint nextFrameTick = bone.FrameTicks[nextFrameIndex];

                float influence = nextFrameTick > currentFrameTick
                    ? Mathf.Clamp01(((float)tick - currentFrameTick) / (nextFrameTick - currentFrameTick)) : 0;

                Vector3 localPosition = Vector3.Lerp(
                    track.Value.KeyFrames[currentFrameIndex].GameBoxTranslation.ToUnityPosition(),
                    track.Value.KeyFrames[nextFrameIndex].GameBoxTranslation.ToUnityPosition(),
                    influence);

                Quaternion localRotation = Quaternion.Slerp(
                    track.Value.KeyFrames[currentFrameIndex].GameBoxRotation.MshQuaternionToUnityQuaternion(),
                    track.Value.KeyFrames[nextFrameIndex].GameBoxRotation.MshQuaternionToUnityQuaternion(),
                    influence);

                boneEntity.Transform.SetLocalPositionAndRotation(localPosition, localRotation);

                Matrix4x4 curPoseToModelMatrix = Matrix4x4.Translate(localPosition) * Matrix4x4.Rotate(localRotation);

                if (!bone.IsRoot())
                {
                    curPoseToModelMatrix = _bones[boneNode.ParentId].CurrentPoseToModelMatrix * curPoseToModelMatrix;
                }

                bone.CurrentPoseToModelMatrix = curPoseToModelMatrix;
            }

            // Update children
            for (int i = 0; i < boneNode.Children.Length; i++)
            {
                Bone childBone = _bones[boneNode.Children[i].Id];
                UpdateBone(childBone, tick);
            }
        }

        private void UpdateSkinning()
        {
            foreach (Bone bone in _bones.Values)
            {
                bone.SkinningMatrix = bone.CurrentPoseToModelMatrix * bone.BindPoseModelToBoneSpace;
            }

            for (int subMeshIndex = 0; subMeshIndex < _renderMeshComponents.Length; subMeshIndex++)
            {
                UpdateVerticesWithCurrentSkeleton(subMeshIndex);
                var component = _renderMeshComponents[subMeshIndex];
                component.MeshRenderer.SetDynamicVertices(component.MeshDataBuffer.VertexBuffer);
                if (_bindNormals != null)
                    component.Mesh.SetNormals(component.MeshDataBuffer.NormalBuffer);
                component.Mesh.RecalculateBounds();
            }
        }

        private void SetupBone(BoneNode boneNode, Bone parentBone)
        {
            IGameEntity boneEntity = GameEntityFactory.Create($"{boneNode.Id}_{boneNode.Name}_{boneNode.Type}",
                parentBone == null ? GameEntity : parentBone.GameEntity, worldPositionStays: true);

            boneEntity.Transform.SetLocalPositionAndRotation(boneNode.GameBoxTranslation.ToUnityPosition(),
                boneNode.GameBoxRotation.MshQuaternionToUnityQuaternion());

            Bone bone = new(boneNode.Name, boneEntity, boneNode);

            if (parentBone == null)
            {
                _rootBoneEntity = boneEntity;
            }
            else
            {
                _bones.Add(boneNode.Id, bone);
                Matrix4x4 translationMatrix = Matrix4x4.Translate(boneNode.GameBoxTranslation.ToUnityPosition());
                Matrix4x4 rotationMatrix = Matrix4x4.Rotate(boneNode.GameBoxRotation.MshQuaternionToUnityQuaternion());
                bone.BindPoseModelToBoneSpace = Matrix4x4.Inverse(rotationMatrix)
                                                * Matrix4x4.Inverse(translationMatrix)
                                                * parentBone.BindPoseModelToBoneSpace;
            }

            // Render child bones
            foreach (BoneNode subBone in boneNode.Children)
            {
                SetupBone(subBone, bone);
            }
        }

        private void RenderMesh()
        {
            if (_mshFile.SubMeshes.Length == 0)
                return;

            if (_renderMeshComponents == null ||
                _renderMeshComponents.Length != _mshFile.SubMeshes.Length)
            {
                _renderMeshComponents = new RenderMeshComponent[_mshFile.SubMeshes.Length];
                _meshEntities = new IGameEntity[_mshFile.SubMeshes.Length];
                _indexBuffer = new int[_mshFile.SubMeshes.Length][];
                _allVerticesBuffer = new Vector3[_mshFile.SubMeshes.Length][];
                if (_materialManager.UsesToonRendering)
                {
                    _normalIndices = new int[_mshFile.SubMeshes.Length][];
                    _bindNormals = new Vector3[_mshFile.SubMeshes.Length][];
                    _posedNormals = new Vector3[_mshFile.SubMeshes.Length][];
                }
            }

            for (int i = 0; i < _mshFile.SubMeshes.Length; i++)
            {
                MshMesh subMesh = _mshFile.SubMeshes[i];
                RenderSubMesh(subMesh, i);
            }
        }

        private void RenderSubMesh(MshMesh subMesh, int subMeshIndex)
        {
            _meshEntities[subMeshIndex] = GameEntityFactory.Create($"SubMesh_{subMeshIndex}",
                GameEntity, worldPositionStays: false);

            int numOfIndices = subMesh.Faces.Length * 3;

            RenderMeshComponent renderMeshComponent = _renderMeshComponents[subMeshIndex] ??= new RenderMeshComponent();

            renderMeshComponent.MeshDataBuffer ??= new MeshDataBuffer();
            renderMeshComponent.MeshDataBuffer.AllocateOrResizeBuffers(
                vertexBufferSize: numOfIndices,
                normalBufferSize: _bindNormals != null ? numOfIndices : 0,
                uvBufferSize: numOfIndices,
                triangleBufferSize: numOfIndices);

            if (_indexBuffer[subMeshIndex] == null ||
                _indexBuffer[subMeshIndex].Length != numOfIndices)
            {
                _indexBuffer[subMeshIndex] = new int[numOfIndices];
            }

            if (_allVerticesBuffer[subMeshIndex] == null ||
                _allVerticesBuffer[subMeshIndex].Length != subMesh.Vertices.Length)
            {
                _allVerticesBuffer[subMeshIndex] = new Vector3[subMesh.Vertices.Length];
            }

            int index = 0;
            foreach (PhyFace phyFace in subMesh.Faces)
            {
                for (int i = 0; i < phyFace.Indices.Length; i++)
                {
                    _indexBuffer[subMeshIndex][index] = phyFace.Indices[i];
                    renderMeshComponent.MeshDataBuffer.UvBuffer[index].x = phyFace.U[i, 0];
                    renderMeshComponent.MeshDataBuffer.UvBuffer[index].y = phyFace.V[i, 0];
                    renderMeshComponent.MeshDataBuffer.TriangleBuffer[index] = index;
                    index++;
                }
            }

            renderMeshComponent.MeshDataBuffer.TriangleBuffer.ToUnityTrianglesInPlace();

            for (int i = 0; i < numOfIndices; i++)
            {
                renderMeshComponent.MeshDataBuffer.VertexBuffer[i] =
                    subMesh.Vertices[_indexBuffer[subMeshIndex][i]].GameBoxPosition.ToUnityPosition();
            }

            if (_bindNormals != null)
            {
                BuildBindNormals(subMeshIndex, subMesh.Vertices, renderMeshComponent.MeshDataBuffer);
            }

            _materials ??= new RenderModelOpacity(_materialManager, RendererType.Msh, _mainTexture,
                default, _tintColor, GameBoxBlendFlag.Opaque);

            StaticMeshRenderer meshRenderer = _meshEntities[subMeshIndex].AddComponent<StaticMeshRenderer>();
            Mesh renderMesh = meshRenderer.Render(
                vertices: renderMeshComponent.MeshDataBuffer.VertexBuffer,
                triangles: renderMeshComponent.MeshDataBuffer.TriangleBuffer,
                normals: _bindNormals != null ? renderMeshComponent.MeshDataBuffer.NormalBuffer : null,
                mainTextureUvs: (channel: 0, uvs: renderMeshComponent.MeshDataBuffer.UvBuffer),
                secondaryTextureUvs: default, // Skeletal model does not have secondary texture
                materials: _materials.Materials,
                isDynamic: true);

            renderMesh.RecalculateBounds();

            renderMeshComponent.Mesh = renderMesh;
            renderMeshComponent.MeshRenderer = meshRenderer;
        }

        private void BuildBindNormals(int subMeshIndex, PhyVertex[] vertices, MeshDataBuffer mesh)
        {
            var verticesByBinding = new Dictionary<(float x, float y, float z, byte bone), int>(vertices.Length);
            var vertexRepresentatives = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                PhyVertex vertex = vertices[i];
                GameBoxVector3 position = vertex.GameBoxPosition;
                // The pose uses the first bone only, so coincident positions with different bones can separate.
                var key = (position.X, position.Y, position.Z, vertex.BoneIds[0]);
                if (!verticesByBinding.TryGetValue(key, out int first))
                {
                    first = i;
                    verticesByBinding.Add(key, first);
                }
                vertexRepresentatives[i] = first;
            }

            var (indices, count) = CoreUtility.GetNormalIndices(_indexBuffer[subMeshIndex], vertices.Length, vertexRepresentatives);
            var normals = new Vector3[count];
            _normalIndices[subMeshIndex] = indices;
            _bindNormals[subMeshIndex] = normals;
            _posedNormals[subMeshIndex] = new Vector3[count];

            mesh.RebuildNormalsBySourceVertex(indices, normals);
        }

        private void UpdateVerticesWithCurrentSkeleton(int subMeshIndex)
        {
            MshMesh subMesh = _mshFile.SubMeshes[subMeshIndex];
            Vector3[] allVertices = _allVerticesBuffer[subMeshIndex];
            Vector3[] bindNormals = _bindNormals?[subMeshIndex];
            Vector3[] posedNormals = _posedNormals?[subMeshIndex];
            int[] normalIndices = _normalIndices?[subMeshIndex];
            int vertexCount = subMesh.Vertices.Length;
            bool hasBackNormals = posedNormals?.Length > vertexCount;

            for (int i = 0; i < vertexCount; i++)
            {
                PhyVertex vert = subMesh.Vertices[i];

                int boneId = vert.BoneIds[0];
                Bone bone = _bones[boneId];

                Vector3 originalPosition = vert.GameBoxPosition.ToUnityPosition();
                Vector4 currentPosition = bone.SkinningMatrix *
                                          new Vector4(originalPosition.x, originalPosition.y, originalPosition.z, 1.0f);

                allVertices[i].x = currentPosition.x / currentPosition.w;
                allVertices[i].y = currentPosition.y / currentPosition.w;
                allVertices[i].z = currentPosition.z / currentPosition.w;
                if (posedNormals != null)
                {
                    posedNormals[i] = bone.SkinningMatrix.MultiplyVector(bindNormals[i]);
                    if (hasBackNormals)
                    {
                        int backIndex = i + vertexCount;
                        posedNormals[backIndex] = bone.SkinningMatrix.MultiplyVector(bindNormals[backIndex]);
                    }
                }
            }

            var mesh = _renderMeshComponents[subMeshIndex].MeshDataBuffer;
            int[] sourceIndices = _indexBuffer[subMeshIndex];
            for (int i = 0; i < sourceIndices.Length; i++)
            {
                int sourceIndex = sourceIndices[i];
                mesh.VertexBuffer[i] = allVertices[sourceIndex];
                if (posedNormals != null)
                    mesh.NormalBuffer[i] = posedNormals[normalIndices[i]];
            }
        }

        public Bounds GetRendererBounds()
        {
            if (!IsInitialized)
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
            if (!IsInitialized)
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

        public void Dispose()
        {
            if (!IsInitialized)
                return;

            IsInitialized = false;
            _heldAt = null;
            _animationTimeScale = 1f;

            PauseAnimation();
            _animationCts?.Dispose();
            _animationCts = null;

            if (_renderMeshComponents != null)
            {
                foreach (RenderMeshComponent renderMeshComponent in _renderMeshComponents)
                {
                    if (renderMeshComponent == null)
                        continue;
                    if (renderMeshComponent.MeshRenderer != null)
                    {
                        renderMeshComponent.MeshRenderer.Dispose();
                        renderMeshComponent.MeshRenderer.Destroy();
                    }

                }
            }

            _materials?.Dispose();
            _materials = null;

            if (_meshEntities != null)
            {
                foreach (IGameEntity meshEntity in _meshEntities)
                {
                    meshEntity?.Destroy();
                }
            }

            if (_bones != null)
            {
                foreach (Bone bone in _bones.Values)
                {
                    bone.GameEntity?.Destroy();
                }

                _bones.Clear();
            }

            if (_rootBoneEntity != null)
            {
                _rootBoneEntity.Destroy();
                _rootBoneEntity = null;
            }
        }
    }
}
