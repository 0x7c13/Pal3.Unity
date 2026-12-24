// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect
{
    using System;
    using System.Collections.Generic;
    using Data;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Scene.SceneObjects;
    using UnityEngine;
    using UnityEngine.Rendering;

    using Camera = UnityEngine.Camera;

    public sealed class NativeWorldFireRenderer : TickableGameEntityScript, IDisposable
    {
        private static readonly int TintId = Shader.PropertyToID("_Tint");
        private static readonly int DrawEnabledId = Shader.PropertyToID("_DrawEnabled");
        private readonly NativeWorldFireClock _clock = new();
        private NativeWorldFireTextureLease _frames, _flareTexture;
        private GameObject _flameObject, _flareObject;
        private Mesh _flameMesh, _flareMesh;
        private Material _flameMaterial, _flareMaterial;
        private MeshRenderer _flameRenderer, _flareRenderer;
        private float _flameRadius, _flareRadius;
        private bool _initialized, _disposed;

        internal void Init(GameResourceProvider resourceProvider, NativeWorldFireProfile profile)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(NativeWorldFireRenderer));
            if (_initialized)
                throw new InvalidOperationException("A world-fire renderer already owns a session.");
            try
            {
                Shader shader = Resources.Load<Shader>("Shaders/Pal3WorldFire");
                if (shader == null || !shader.isSupported)
                    throw new InvalidOperationException("The original world-fire shader is unavailable.");
                _frames = NativeWorldFireTextureLease.AcquireFrames(resourceProvider, profile.TexturePathFormat);
                if (profile.HasFlare)
                    _flareTexture = NativeWorldFireTextureLease.AcquireFlare(resourceProvider);

                CreateLayer(shader, "Native world flame", profile.FlameWidthGB, profile.FlameHeightGB, 0,
                    _frames[0], 3000, out _flameObject, out _flameMesh, out _flameMaterial,
                    out _flameRenderer, out _flameRadius);
                if (profile.HasFlare)
                {
                    CreateLayer(shader, "Native world Flare4", profile.FlareWidthGB, profile.FlareHeightGB,
                        profile.FlareBottomGB, _flareTexture[0], 3001, out _flareObject, out _flareMesh,
                        out _flareMaterial, out _flareRenderer, out _flareRadius);
                    if (profile.IsLampOrCandle && resourceProvider.GetMaterialManager().UsesToonRendering)
                        _flareMaterial.SetFloat("_WarmFlare", 1f);
                }
                RefreshBounds();
                _initialized = true;
                CameraSubmissions.Register(this);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        protected override void OnUpdateGameEntity(float deltaTime) => Advance(deltaTime);

        // The production tick enters through TickableGameEntityScript's existing
        // pause gate. This simulation primitive never advances the render RNG.
        internal void Advance(float delta)
        {
            if (!_initialized || _disposed)
                return;
            _clock.Advance(delta);
            _flameMaterial.mainTexture = _frames[_clock.Frame];
        }

        protected override void OnDisableGameEntity() => Dispose();

        private void OnDestroy() => Dispose();

        private void CreateLayer(Shader shader, string name, float widthGB, float heightGB, float bottomGB,
            Texture2D texture, int queue, out GameObject child, out Mesh mesh, out Material material,
            out MeshRenderer renderer, out float radius)
        {
            // Assign each out field immediately: partial Init can always retire
            // the object that was allocated before the next Unity call throws.
            child = null;
            mesh = null;
            material = null;
            renderer = null;
            radius = 0;
            if (widthGB <= 0 || heightGB <= 0)
                throw new ArgumentOutOfRangeException(nameof(widthGB));
            float half = widthGB.ToUnityDistance() * .5f;
            float bottom = bottomGB.ToUnityDistance();
            float top = bottom + heightGB.ToUnityDistance();
            radius = Mathf.Sqrt(half * half + Mathf.Max(bottom * bottom, top * top));
            child = new GameObject(name);
            child.hideFlags = HideFlags.DontSave;
            child.layer = gameObject.layer;
            child.transform.SetParent(base.transform, false);
            mesh = new Mesh();
            mesh.name = name + " bottom quad";
            mesh.hideFlags = HideFlags.DontSave;
            mesh.vertices = new[]
            {
                new Vector3(-half, bottom, 0), new Vector3(half, bottom, 0),
                new Vector3(half, top, 0), new Vector3(-half, top, 0)
            };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            mesh.triangles = new[] { 0, 1, 3, 3, 1, 2 };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * (radius * 2));
            material = new Material(shader);
            material.name = name + " SrcAlpha One";
            material.hideFlags = HideFlags.DontSave;
            material.mainTexture = texture;
            material.renderQueue = queue;
            material.enableInstancing = false;
            material.SetColor(TintId, Color.white);
            material.SetFloat(DrawEnabledId, 0);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        private void RefreshBounds()
        {
            // Shader dimensions are fixed world units, independent of object
            // scale and billboard orientation. CPU culling must enclose them.
            Vector3 center = base.transform.position;
            if (_flameRenderer != null)
            {
                _flameObject.layer = gameObject.layer;
                _flameRenderer.bounds = new Bounds(center, Vector3.one * (_flameRadius * 2));
            }
            if (_flareRenderer != null)
            {
                _flareObject.layer = gameObject.layer;
                _flareRenderer.bounds = new Bounds(center, Vector3.one * (_flareRadius * 2));
            }
        }

        private void PrepareForCamera(Camera camera, Plane[] planes, bool gameCamera)
        {
            if (!_initialized || _disposed)
                return;
            // Never leave a previous camera's enable bit on a preview/SceneView.
            _flameMaterial.SetFloat(DrawEnabledId, 0);
            if (_flareMaterial != null)
                _flareMaterial.SetFloat(DrawEnabledId, 0);
            if (!gameCamera || !isActiveAndEnabled || !gameObject.activeInHierarchy)
                return;
            RefreshBounds();
            _flameMaterial.mainTexture = _frames[_clock.Frame];
            if (Eligible(_flameRenderer, camera, planes))
                _flameMaterial.SetFloat(DrawEnabledId, 1);
            if (_flareRenderer == null || !Eligible(_flareRenderer, camera, planes))
                return;
            _flareMaterial.mainTexture = _flareTexture[0];
            float gray = (200 + NativeType17Random.Next() % 55) / 255f;
            _flareMaterial.SetColor(TintId, new Color(gray, gray, gray, 1));
            _flareMaterial.SetFloat(DrawEnabledId, 1);
        }

        private static bool Eligible(MeshRenderer renderer, Camera camera, Plane[] planes) =>
            renderer != null && renderer.enabled && !renderer.forceRenderingOff &&
            renderer.gameObject.activeInHierarchy &&
            (camera.cullingMask & (1 << renderer.gameObject.layer)) != 0 &&
            GeometryUtility.TestPlanesAABB(planes, renderer.bounds);

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _initialized = false;
            CameraSubmissions.Unregister(this);
            RetireLayer(ref _flameObject, ref _flameMesh, ref _flameMaterial, ref _flameRenderer);
            RetireLayer(ref _flareObject, ref _flareMesh, ref _flareMaterial, ref _flareRenderer);
            _frames?.Dispose();
            _frames = null;
            _flareTexture?.Dispose();
            _flareTexture = null;
        }

        private static void RetireLayer(ref GameObject child, ref Mesh mesh, ref Material material,
            ref MeshRenderer renderer)
        {
            if (renderer != null)
                renderer.enabled = false;
            if (child != null)
                child.SetActive(false);
            UnityObjectExtensions.Destroy(child);
            child = null;
            renderer = null;
            UnityObjectExtensions.Destroy(material);
            material = null;
            UnityObjectExtensions.Destroy(mesh);
            mesh = null;
        }

        // One URP hook and one six-plane buffer for all live owners. Registration
        // order and the conservative bounds test are declared modern adapters;
        // they do not claim the original outer scenegraph's cull/sort history.
        private static class CameraSubmissions
        {
            private static readonly List<NativeWorldFireRenderer> Owners = new();
            private static readonly Plane[] Planes = new Plane[6];

            internal static void Register(NativeWorldFireRenderer owner)
            {
                if (Owners.Contains(owner))
                    return;
                if (Owners.Count == 0)
                    RenderPipelineManager.beginCameraRendering += BeginCamera;
                Owners.Add(owner);
            }

            internal static void Unregister(NativeWorldFireRenderer owner)
            {
                Owners.Remove(owner);
                if (Owners.Count == 0)
                    RenderPipelineManager.beginCameraRendering -= BeginCamera;
            }

            private static void BeginCamera(ScriptableRenderContext context, Camera camera)
            {
                bool gameCamera = camera != null && Rendering.WorldSnapshotRenderer.SceneCamera(camera).cameraType == CameraType.Game;
                if (gameCamera)
                    GeometryUtility.CalculateFrustumPlanes(camera, Planes);
                for (int index = 0; index < Owners.Count; index++)
                {
                    NativeWorldFireRenderer owner = Owners[index];
                    if (owner != null)
                        owner.PrepareForCamera(camera, Planes, gameCamera);
                }
            }
        }
    }
}
