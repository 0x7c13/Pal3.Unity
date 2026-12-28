// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.ResourceBrowser
{
    using System;
    using System.Buffers;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Core.DataReader.Cvd;
    using Core.DataReader.Mov;
    using Core.DataReader.Msh;
    using Core.DataReader.Mtl;
    using Core.DataReader.Mv3;
    using Core.DataReader.Pol;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.DataLoader;
    using Engine.Extensions;
    using Engine.Utilities;
    using Game.Data;
    using Game.Rendering.Material;
    using Game.Rendering.Native;
    using Game.Rendering.Renderer;
    using UnityEngine;
    using Pool = UnityEngine.Pool;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.SceneManagement;
    using Object = UnityEngine.Object;

    public sealed partial class ResourceModelPreview : IDisposable
    {
        private const int PreviewLayer = 31;

        // A closing game has no next encounter and its home scene may already be unloading.
        internal bool ReuseBattleObjects { get; set; } = true;

        internal PreparedEnvironment PreparedEnvironment
        {
            get; set;
        }

        private readonly ResourceCatalog _catalog;
        private Mv3ModelRenderer.PreviewBuffers _vertexBuffers;

        internal void ReleaseScenePreloads()
        {
            PreparedEnvironment = null;
            _vertexBuffers = null;
        }

        private readonly Scene _scene;
        private readonly Camera _camera;
        private readonly Game.Rendering.OffscreenCameraRenderer _renderer = new();
        private readonly Scene _cameraHome;
        private readonly GameMaterialManager _materials;
        private readonly Light _toonKey;
        private readonly Dictionary<string, (ITexture2D texture, bool alpha)> _textures = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<IDisposable> _renderers = new();
        private readonly List<Action<float>> _samplers = new();
        private RenderTexture _target;
        private Vector2Int _failedTargetSize;
        private double _retryTargetAt;

        internal Func<RenderTexture, bool> CreateTarget { get; set; } = static target => target.Create();

        private RenderTexture _presented;
        private Vector2Int _presentedSize;
        private readonly DisplayFramePacer _drawPacer = new();

        public bool LimitToDisplayRefreshRate
        {
            get; set;
        }

        private Pal3.Game.Rendering.Toon.ToonLightingProfile _toonLightingProfile = Pal3.Game.Rendering.Toon.ToonLightingProfile.Default;
        private Pal3.Game.Settings.GameSettings _runtimeSettings;
        private Pal3.Game.Settings.UpscalingController _runtimeUpscaling;

        public void ApplyRuntimeSettings(Pal3.Game.Settings.GameSettings settings)
        {
            _runtimeSettings = settings;
            _runtimeUpscaling = Engine.Services.ServiceLocator.GetExisting<Pal3.Game.Settings.RenderingSettingsManager>()?.Upscaling;
            if (_toonKey == null)
                return;
            Pal3.Game.Rendering.Toon.ToonCameraLighting.AttachPreview(_camera, _toonLightingProfile, settings);
            _toonKey.shadowStrength = Mathf.Clamp01(_toonLightingProfile.ShadowStrength * settings.ToonShadowStrength / .95f);
            _toonKey.shadows = settings.ToonRealtimeShadows && _toonKey.shadowStrength > 0f ? LightShadows.Soft : LightShadows.None;
        }

        private Vector2 _orbit = new(145, 20);
        private Vector3 _center;
        private Quaternion? _cameraOrientation;
        private float? _horizontalFieldOfView;
        private Vector2? _orthographicHalfExtents;
        private (float HalfHeight, float Aspect, float PreviousNear, float PreviousFar)? _fixedOrthographic;
        private float _distance = 5;
        private Bounds? _fallbackBounds;
        private bool _disposed;
        private bool _renderingIsolated;

        public GameObject Root
        {
            get;
        }

        public float Duration
        {
            get; private set;
        }

        internal Bounds InitialBounds
        {
            get; private set;
        }

        private string _statistics;

        public string Statistics => _statistics ??= DescribeModel();

        private string DescribeModel()
        {
            MeshFilter[] meshes = Root.GetComponentsInChildren<MeshFilter>();
            return $"{meshes.Length} meshes · {meshes.Sum(m => m.sharedMesh != null ? m.sharedMesh.vertexCount : 0):N0} vertices · " +
                $"{Root.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials).Distinct().Count()} materials";
        }

        public Dictionary<string, bool> Dependencies { get; } = new(StringComparer.OrdinalIgnoreCase);

        public event Action<Camera> Rendering;

        // Effects which the original renderer submits after its screen-space
        // composite draw into the final target without replaying the scene.
        public event Action<Camera, RenderTexture> PostComposite;

        public GameBoxNativeLighting NativeLighting => _materials.NativeLighting;

        public bool UsesToonRendering => _materials.UsesToonRendering;

        public IResourcePreviewFrameEffect FrameEffect
        {
            get; set;
        }

        // Menu and mini-game targets already specify their pixel size. These
        // cameras have no reconstruction pass to undo the world's render scale.
        internal static ResourceModelPreview CreateUnscaledPreview(ResourceCatalog catalog)
        {
            var preview = new ResourceModelPreview(catalog, toon: false);
            preview._camera.cameraType = CameraType.Preview;
            return preview;
        }

        public ResourceModelPreview(ResourceCatalog catalog, bool toon, GameBoxNativeLighting nativeLighting = null)
            : this(catalog, toon, nativeLighting, null)
        {
        }

        internal ResourceModelPreview(ResourceCatalog catalog, bool toon, GameBoxNativeLighting nativeLighting, Camera battleCamera)
        {
            _catalog = catalog;
            _scene = ResourcePreviewScene.Create("Resource preview");
            try
            {
                Root = NewObject("Resource preview");
                if (battleCamera != null)
                {
                    _camera = battleCamera;
                    _cameraHome = _camera.gameObject.scene;
                    SceneManager.MoveGameObjectToScene(_camera.gameObject, _scene);
                    _camera.Reset();
                    _camera.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    _camera.enabled = false;
                    _camera.gameObject.SetActive(true);
                }
                else
                {
                    _camera = NewObject("Preview camera").AddComponent<Camera>();
                }
                _camera.enabled = false;
                _camera.scene = _scene;
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = new Color(0.12f, 0.13f, 0.15f);
                _camera.fieldOfView = 40;
                _camera.aspect = 4f / 3;
                _camera.nearClipPlane = 0.01f;
                _camera.farClipPlane = 10000;
                if (toon)
                {
                    _toonKey = Pal3.Game.Rendering.Toon.ToonLighting.CreateKey(Root.transform, Quaternion.Euler(58, -30, 0),
                        new Color(1, .94f, .86f), 1, .95f);
                    ApplyEditorPreviewHideFlags(_toonKey.gameObject);
                    if (Application.isPlaying)
                    {
                        _toonKey.cullingMask = 1 << PreviewLayer;
                        _toonKey.enabled = false;
                    }

                    Pal3.Game.Rendering.Toon.ToonCameraLighting.AttachPreview(_camera);
                }
                _materials = new GameMaterialManager(new UnityMaterialFactory(), toon, nativeLighting);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void ConfigureToonLighting(Pal3.Game.Rendering.Toon.ToonLightingProfile profile)
        {
            profile.Validate();
            _toonLightingProfile = profile;
            if (_toonKey == null)
                throw new InvalidOperationException("This preview does not own a Toon key light.");
            _toonKey.transform.rotation = profile.Rotation;
            _toonKey.color = profile.LightColor;
            _toonKey.intensity = profile.Intensity;
            _toonKey.shadowStrength = profile.ShadowStrength;
            _toonKey.shadows = profile.ShadowStrength > 0 ? LightShadows.Soft : LightShadows.None;
            Pal3.Game.Rendering.Toon.ToonCameraLighting.AttachPreview(_camera, profile);
            if (_runtimeSettings != null)
                ApplyRuntimeSettings(_runtimeSettings);
        }

        private GameObject NewObject(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            if (!Application.isPlaying)
            {
                go.hideFlags = HideFlags.HideAndDontSave;
            }

            SceneManager.MoveGameObjectToScene(go, _scene);
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
                go.layer = parent.gameObject.layer;
            }

            return go;
        }

        private static void ApplyEditorPreviewHideFlags(GameObject root)
        {
            // PlayMode preview objects live in a runtime scene managed by Dispose; assigning
            // HideAndDontSave after Init triggers OnDisable and disposes GameEntityScript renderers.
            if (Application.isPlaying || root == null)
            {
                return;
            }

            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child.gameObject.hideFlags != HideFlags.HideAndDontSave)
                {
                    child.gameObject.hideFlags = HideFlags.HideAndDontSave;
                }
            }
        }

        // Composite previews share the same isolated scene, material pool and texture cache.
        public GameObject CreateObject(string name) => NewObject(name, Root.transform);

        public Texture2D GetTexture(string resourcePath) => (Texture2D)new ModelTextures(this, DirectoryOf(resourcePath)).GetTexture(FileName(resourcePath)).NativeObject;

        // CPU-only composites can borrow the decoded pixels without allocating
        // a Unity texture. The caller must dispose the pooled source.
        internal ITextureDataSource ReadArchivedTga(string resourcePath)
        {
            var entry = PreparedEnvironment.FindTexture(_catalog, resourcePath);
            if (entry is not { IsArchived: true, Extension: ".tga" })
                return null;

            Dependencies[entry.Path] = true;
            return ModelTextures.LoadArchivedTga(_catalog, entry, out _);
        }

        public Mv3ModelRenderer SetVertexModel(GameObject target, string resourcePath, Mv3File model,
            string weaponPath = null, PolFile weapon = null, bool preserveWeaponPresentation = false, string weaponTexture = null)
        {
            if (target == null || !target.transform.IsChildOf(Root.transform))
                throw new ArgumentException("The model must belong to this preview.", nameof(target));
            var previous = target.GetComponentInChildren<Mv3ModelRenderer>();
            GameObject geometry = NewObject("Vertex geometry", target.transform);
            var renderer = geometry.AddComponent<Mv3ModelRenderer>();
            try
            {
                (_vertexBuffers ?? PreparedEnvironment?.TakeBuffers())?.Take(renderer, model.Meshes.Length, _materials.UsesToonRendering);
                renderer.Init(model, _materials, new ModelTextures(this, DirectoryOf(resourcePath)),
                    tagNodePolFile: weapon, tagNodeTextureProvider: weaponPath == null ? null : new ModelTextures(this, DirectoryOf(weaponPath), weaponTexture),
                    textureFactory: new UnityTextureFactory(), animateTagWater: false);
                renderer.SampleAnimation(0);
                if (preserveWeaponPresentation && previous != null)
                    renderer.MoveWeaponPresentationFrom(previous);
            }
            catch
            {
                renderer.Dispose();
                RetireVertexGeometry(geometry);
                throw;
            }
            if (previous != null)
            {
                _renderers.Remove(previous);
                bool recycle = previous.IsInitialized;
                previous.Dispose();
                if (recycle)
                    (_vertexBuffers ??= new Mv3ModelRenderer.PreviewBuffers()).Return(previous);
                RetireVertexGeometry(previous.gameObject);
            }
            _renderers.Add(renderer);
            ApplyEditorPreviewHideFlags(target);
            return renderer;
        }

        private static void RetireVertexGeometry(GameObject geometry)
        {
            // Battle entry can replace an initial dead pose inside a physics
            // contact callback, where Unity rejects DestroyImmediate. Detach
            // synchronously so owner queries cannot retain the retired body.
            geometry.SetActive(false);
            geometry.transform.SetParent(null, false);
            if (Application.isPlaying)
                Object.Destroy(geometry);
            else
                Object.DestroyImmediate(geometry);
        }

        public void SetCamera(Vector3 position, Vector3 target, float fieldOfView)
        {
            ClearFixedOrthographic();
            _cameraOrientation = null;
            _horizontalFieldOfView = null;
            _orthographicHalfExtents = null;
            _center = target;
            _distance = Mathf.Max(0.05f, Vector3.Distance(position, target));
            Vector3 angles = Quaternion.LookRotation(target - position).eulerAngles;
            _orbit = new Vector2(angles.y, angles.x);
            _camera.fieldOfView = fieldOfView;
        }

        internal void SetClipPlanes(float near, float far)
        {
            if (!(near > 0) || !(far > near) || !float.IsFinite(far))
                throw new ArgumentOutOfRangeException(nameof(far));
            _camera.nearClipPlane = near;
            _camera.farClipPlane = far;
        }

        internal void SetFixedOrthographicCamera(Vector3 position, Vector3 target, Vector3 up,
            float halfHeight, float aspect, float near, float far)
        {
            if (!(halfHeight > 0) || !(aspect > 0) || !(near > 0) || !(far > near) ||
                float.IsInfinity(halfHeight) || float.IsInfinity(aspect) || float.IsInfinity(far) ||
                (target - position).sqrMagnitude < float.Epsilon || Vector3.Cross(target - position, up).sqrMagnitude < float.Epsilon)
                throw new ArgumentException("Invalid fixed orthographic camera.");
            var previous = _fixedOrthographic;
            _fixedOrthographic = (halfHeight, aspect, previous?.PreviousNear ?? _camera.nearClipPlane,
                previous?.PreviousFar ?? _camera.farClipPlane);
            _center = target;
            _distance = Vector3.Distance(position, target);
            _cameraOrientation = Quaternion.LookRotation(target - position, up);
            _horizontalFieldOfView = null;
            _orthographicHalfExtents = null;
            _camera.nearClipPlane = near;
            _camera.farClipPlane = far;
        }

        private void ClearFixedOrthographic()
        {
            if (_fixedOrthographic is not { } fixedCamera)
                return;
            _camera.nearClipPlane = fixedCamera.PreviousNear;
            _camera.farClipPlane = fixedCamera.PreviousFar;
            _fixedOrthographic = null;
        }

        public void SetCameraOrientation(Vector3 position, Vector3 forward, Vector3 up, float fieldOfView)
        {
            SetCamera(position, position + forward.normalized * _distance, fieldOfView);
            _cameraOrientation = Quaternion.LookRotation(forward, up);
        }

        // GameBox describes the horizontal frustum angle, whereas Unity stores
        // its vertical angle. Keep the original angle until the viewport is known.
        public void SetHorizontalCameraOrientation(Vector3 position, Vector3 forward, Vector3 up, float fieldOfView)
        {
            SetCameraOrientation(position, forward, up, Camera.HorizontalToVerticalFieldOfView(fieldOfView, _camera.aspect));
            _horizontalFieldOfView = fieldOfView;
        }

        public float HorizontalFieldOfView => _horizontalFieldOfView ?? Camera.VerticalToHorizontalFieldOfView(_camera.fieldOfView, _camera.aspect);

        internal bool Project(Vector3 world, out Vector2 point)
        {
            Vector3 viewport = _camera.WorldToViewportPoint(world);
            point = (new Vector2(viewport.x, viewport.y) - Vector2.one * .5f);
            return viewport.z > 0 && viewport.x is >= 0 and <= 1 && viewport.y is >= 0 and <= 1;
        }

        internal bool ProjectInsideDepth(Vector3 world, out Vector2 point)
        {
            Vector3 viewport = _camera.WorldToViewportPoint(world);
            point = new Vector2(viewport.x - .5f, viewport.y - .5f);
            // P gbCamera::Project accepts both clip planes. XY is intentionally
            // unrestricted so a partially visible UI quad can still be clipped.
            return viewport.z >= _camera.nearClipPlane && viewport.z <= _camera.farClipPlane;
        }

#if PAL3A
        private Plane[] _lastNativeRenderFrustum;

        // Called after applying the isolated game camera for this frame. Keep this
        // cache separate from queued framing settings and other Unity cameras.
        internal void CaptureNativeRenderFrustum()
        {
            _lastNativeRenderFrustum = GeometryUtility.CalculateFrustumPlanes(_camera.projectionMatrix * _camera.worldToCameraMatrix);
        }

        internal bool BoxInsideLastNativeRender(Vector3 localCenter, Vector3 localSize, Matrix4x4 modelToWorld)
        {
            if (_lastNativeRenderFrustum == null)
                throw new InvalidOperationException("The preview has not captured a native game-camera frame.");
            Vector3 half = localSize * .5f;
            var corners = new Vector3[8];
            for (int i = 0; i < corners.Length; i++)
                corners[i] = modelToWorld.MultiplyPoint3x4(localCenter + new Vector3(
                    (i & 1) == 0 ? -half.x : half.x, (i & 2) == 0 ? -half.y : half.y, (i & 4) == 0 ? -half.z : half.z));
            foreach (Plane plane in _lastNativeRenderFrustum)
            {
                bool inside = false;
                foreach (Vector3 corner in corners)
                    if (plane.GetDistanceToPoint(corner) >= 0f)
                    {
                        inside = true;
                        break;
                    }
                if (!inside)
                    return false;
            }
            return true;
        }
#endif

        internal bool GroundPoint(Vector2 viewport, out Vector3 point, float height = 0)
        {
            Ray ray = _camera.ViewportPointToRay(viewport);
            if (new Plane(Vector3.up, new Vector3(0, height, 0)).Raycast(ray, out float distance))
            {
                point = ray.GetPoint(distance);
                return true;
            }
            point = default;
            return false;
        }

        // Native NDC is centered and points upward. Use the actual camera that
        // drew the image; queued framing settings may describe a later frame.
        // This is Unity/P-source projection compatibility, not A engine ULP fidelity.
        internal Vector3 PointScrToWorld(Vector2 ndc)
        {
            return _camera.ViewportToWorldPoint(new Vector3((ndc.x + 1f) * .5f,
                (ndc.y + 1f) * .5f, _camera.nearClipPlane));
        }

        internal void ProjectionRay(Vector2 ndc, out Vector3 eye, out Vector3 origin, out Vector3 direction)
        {
            eye = _camera.transform.position;
            Vector3 sample = PointScrToWorld(ndc);
            if (_camera.orthographic)
            {
                origin = sample;
                direction = _camera.transform.forward;
            }
            else
            {
                origin = eye;
                // Read the camera's direction without subtracting nearly equal
                // world positions at a small near plane far from the origin.
                direction = _camera.ViewportPointToRay(new Vector3((ndc.x + 1f) * .5f,
                    (ndc.y + 1f) * .5f, 0f)).direction;
            }
        }

        public void GetCamera(out Vector3 position, out Vector3 target, out float fieldOfView)
        {
            target = _center;
            position = _center + (_cameraOrientation ?? Quaternion.Euler(_orbit.y, _orbit.x, 0)) * new Vector3(0, 0, -_distance);
            fieldOfView = _camera.fieldOfView;
        }

        public void Load(ResourceEntry entry, object decoded) => Load(entry, decoded, textureOverride: null);

        public void Load(ResourceEntry entry, object decoded, string textureOverride)
        {
            GameObject go = NewObject(entry.Name, Root.transform);
            int previousRendererCount = _renderers.Count;
            int previousSamplerCount = _samplers.Count;
            float previousDuration = Duration;
            try
            {
                var textures = new ModelTextures(this, DirectoryOf(entry.Path));
                switch (decoded)
                {
                    case PolFile pol:
                        ITextureResourceProvider polyTextures = string.IsNullOrEmpty(textureOverride)
                            ? textures
                            : new ModelTextures(this, DirectoryOf(entry.Path), textureOverride);
                        var poly = go.AddComponent<PolyModelRenderer>();
                        _renderers.Add(poly);
                        poly.Render(pol, polyTextures, _materials, isStaticObject: true,
                            textureFactory: new UnityTextureFactory(), animateWater: false);
                        break;
                    case CvdFile cvd:
                        var cvdRenderer = go.AddComponent<CvdModelRenderer>();
                        _renderers.Add(cvdRenderer);
                        cvdRenderer.Init(cvd, textures, _materials);
                        Duration = Mathf.Max(Duration, cvd.AnimationDuration);
                        _samplers.Add(t => cvdRenderer.SetCurrentTime(Mathf.Clamp(t, 0, cvd.AnimationDuration)));
                        break;
                    case Mv3File mv3:
                        var mv3Renderer = go.AddComponent<Mv3ModelRenderer>();
                        _renderers.Add(mv3Renderer);
                        mv3Renderer.Init(mv3, _materials, textures);
                        if (!mv3Renderer.IsInitialized)
                        {
                            throw new InvalidOperationException("MV3 model renderer was not initialized after Init.");
                        }

                        Duration = Mathf.Max(Duration, (float)mv3.TotalGameBoxTicks / UnityPrimitivesConvertor.GameBoxTicksPerSecond);
                        _samplers.Add(mv3Renderer.SampleAnimation);
                        break;
                    case MshFile:
                    case MovFile:
                        string directory = DirectoryOf(entry.Path);
                        string folder = FileName(directory);
                        string mshPath = decoded is MshFile ? entry.Path : Path.ChangeExtension(entry.Path, ".msh");
                        if (_catalog.Find(mshPath) == null)
                        {
                            mshPath = CombinePath(directory, folder + ".msh");
                        }

                        string mtlPath = Path.ChangeExtension(mshPath, ".mtl");
                        if (_catalog.Find(mtlPath) == null)
                        {
                            mtlPath = CombinePath(directory, folder + ".mtl");
                        }

                        var msh = decoded as MshFile ?? (MshFile)ReadDependency(mshPath);
                        var mtl = (MtlFile)ReadDependency(mtlPath);
                        var skeletal = go.AddComponent<SkeletalModelRenderer>();
                        _renderers.Add(skeletal);
                        skeletal.Init(msh, mtl, _materials, new ModelTextures(this, DirectoryOf(mtlPath)));
                        if (decoded is MovFile mov)
                        {
                            Duration = mov.Duration;
                            _samplers.Add(t => skeletal.SampleAnimation(mov, t));
                        }

                        break;
                    default:
                        throw new NotSupportedException("No model preview for " + entry.Extension);
                }

                ApplyEditorPreviewHideFlags(go);
                Sample(0);
                _statistics = null;
                InitialBounds = ComputeRootBounds();
                Frame(InitialBounds);
            }
            catch
            {
                for (int i = _renderers.Count - 1; i >= previousRendererCount; i--)
                {
                    _renderers[i].Dispose();
                    _renderers.RemoveAt(i);
                }

                if (_samplers.Count > previousSamplerCount)
                {
                    _samplers.RemoveRange(previousSamplerCount, _samplers.Count - previousSamplerCount);
                }

                Duration = previousDuration;
                if (go != null)
                {
                    Object.DestroyImmediate(go);
                }

                throw;
            }
        }

        private object ReadDependency(string path)
        {
            ResourceEntry entry = _catalog.Find(path);
            Dependencies[path] = entry != null;
            if (entry == null)
                throw new FileNotFoundException("Missing model dependency: " + path);
            return ResourceFormats.Read(entry, _catalog.Read(entry), _catalog.Codepage);
        }

        public static string DirectoryOf(string path)
        {
            path = path.Replace('/', '\\');
            int slash = path.LastIndexOf('\\');
            return slash < 0 ? "" : path[..slash];
        }

        public static string FileName(string path) => path.Replace('/', '\\').Split('\\')[^1];

        public static string CombinePath(string directory, string name) => string.IsNullOrEmpty(directory) ? name : directory + "\\" + name;

        private sealed class ModelTextures : ITextureResourceProvider
        {
            private readonly ResourceModelPreview _owner;
            private readonly string _directory;
            private readonly string _replacement;
            private readonly BattleField _field;
            private readonly Dictionary<string, (ITexture2D texture, bool alpha)> _cache;

            public ModelTextures(ResourceModelPreview owner, string directory, string replacement = null, BattleField field = null)
            {
                _owner = owner;
                _field = field;
                _cache = field?.Textures ?? owner._textures;
                _directory = directory;
                _replacement = replacement;
            }

            public string GetTexturePath(string name) => CombinePath(_directory, _replacement ?? name);

            internal static ITextureDataSource LoadArchivedTga(ResourceCatalog catalog, ResourceEntry entry, out bool alpha)
            {
                int size = checked((int)catalog.CheckedLength(entry));
                byte[] input = ArrayPool<byte>.Shared.Rent(size);
                try
                {
                    int length = catalog.FileSystem.ReadInto(entry.Path, input);
                    return new TgaTextureLoader().Load(input, length, out alpha);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(input);
                }
            }

            public ITexture2D GetTexture(string name) => GetTexture(name, out _);

            public ITexture2D GetTexture(string name, out bool hasAlphaChannel)
            {
                name = _replacement ?? name;
                if (string.IsNullOrEmpty(name))
                {
                    hasAlphaChannel = false;
                    return new UnityTexture2D(Texture2D.whiteTexture);
                }
                string original = GetTexturePath(name);
                ResourceEntry entry = PreparedEnvironment.FindTexture(_owner._catalog, original);
                return LoadTexture(entry, entry?.Path ?? original, out hasAlphaChannel);
            }

            internal Texture GetWaterFrame(ResourceEntry entry) =>
                (Texture)LoadTexture(entry, entry.Path, out _, waterFrame: true).NativeObject;

            private ITexture2D LoadTexture(ResourceEntry entry, string path, out bool hasAlphaChannel, bool waterFrame = false)
            {
                _owner.Dependencies[path] = entry != null;
                // Missing entries have no texture to recover from the field's texture cache.
                if (_field != null)
                    _field.Dependencies[path] = entry != null;
                if (entry == null)
                {
                    hasAlphaChannel = false;
                    return new UnityTexture2D(Texture2D.whiteTexture);
                }
                if (!_cache.TryGetValue(path, out var cached))
                {
                    ITexture2D texture;
                    bool alpha;
                    if (_owner.PreparedEnvironment?.TryTakeActorTexture(path, out var actor) == true)
                    {
                        texture = actor.Texture;
                        alpha = actor.Alpha;
                    }
                    else if (_owner.PreparedEnvironment?.TryGetTexture(path, out var prepared) == true)
                    {
                        texture = _owner.PreparedEnvironment.TakeTexture(path) ?? PreparedEnvironment.UploadTexture(prepared.Pixels);
                        alpha = prepared.Alpha;
                    }
                    else if (entry.IsArchived && entry.Extension == ".tga")
                    {
                        using ITextureDataSource source = LoadArchivedTga(_owner._catalog, entry, out alpha);
                        texture = new UnityTextureFactory().CreateTexture(source, TextureCreateOptions.Readable);
                    }
                    else if (entry.Extension is ".png" or ".jpg" or ".jpeg")
                    {
                        byte[] bytes = ResourceImageData.Prepare(entry.Extension, _owner._catalog.Read(entry));
                        var native = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (!native.LoadImage(bytes))
                        {
                            Object.DestroyImmediate(native);
                            throw new InvalidDataException("Invalid image: " + path);
                        }
                        texture = new UnityTexture2D(native);
                        alpha = entry.Extension == ".png";
                    }
                    else
                    {
                        byte[] bytes = ResourceImageData.Prepare(entry.Extension, _owner._catalog.Read(entry));
                        using ITextureDataSource source = new TextureLoaderFactory().GetTextureLoader(entry.Extension).Load(bytes, out alpha);
                        // DDS animation frames are only sampled by the GPU. Keep the
                        // compressed pixel reader instead of a readable RGBA copy.
                        texture = waterFrame && entry.Extension == ".dds"
                            ? PreparedEnvironment.UploadTexture(source)
                            : new UnityTextureFactory().CreateTexture(source, TextureCreateOptions.Readable);
                    }
                    var nativeTexture = (Texture2D)texture.NativeObject;
                    nativeTexture.name = path;
                    nativeTexture.hideFlags = HideFlags.HideAndDontSave;
                    nativeTexture.wrapMode = TextureWrapMode.Repeat;
                    _cache[path] = cached = (texture, alpha);
                }
                hasAlphaChannel = cached.alpha;
                return cached.texture;
            }
        }

        public void Sample(float time)
        {
            foreach (Action<float> sample in _samplers)
                sample(time);
        }

        internal Bounds ComputeRootBounds()
        {
            Renderer[] renderers = Root.GetComponentsInChildren<Renderer>();
            Bounds bounds = renderers.Length > 0 ? renderers[0].bounds : (_fallbackBounds ?? new Bounds(Vector3.zero, Vector3.one));
            foreach (Renderer renderer in renderers)
            {
                bounds.Encapsulate(renderer.bounds);
            }

            return bounds;
        }

        public void Frame() => Frame(ComputeRootBounds());

        private void Frame(Bounds bounds)
        {
            ClearFixedOrthographic();
            _cameraOrientation = null;
            _orthographicHalfExtents = null;
            _center = bounds.center;
            _distance = Mathf.Max(0.5f, bounds.extents.magnitude / Mathf.Sin(_camera.fieldOfView * Mathf.Deg2Rad / 2) * 1.2f);
        }

        internal Vector2 Orbit => _orbit;

        internal void SetOrbit(float yaw, float pitch)
        {
            ClearFixedOrthographic();
            _cameraOrientation = null;
            _orthographicHalfExtents = null;
            _orbit = new Vector2(yaw, pitch);
        }

        internal void FrameInitialPerspective(float yaw, float pitch, float aspect, float padding = 1.2f)
        {
            ClearFixedOrthographic();
            _cameraOrientation = null;
            _orthographicHalfExtents = null;
            _horizontalFieldOfView = null;
            _orbit = new Vector2(yaw, pitch);
            var bounds = InitialBounds;
            _center = bounds.center;
            float radius = Mathf.Max(0.1f, bounds.extents.magnitude);
            float verticalHalfRadians = _camera.fieldOfView * Mathf.Deg2Rad * 0.5f;
            float safeAspect = Mathf.Max(0.1f, aspect);
            float horizontalHalfRadians = Mathf.Atan(Mathf.Tan(verticalHalfRadians) * safeAspect);
            float limitingHalfRadians = Mathf.Min(verticalHalfRadians, horizontalHalfRadians);
            _distance = Mathf.Max(0.5f, radius / Mathf.Sin(limitingHalfRadians) * padding);
        }

        internal void FrameOrthographicFront(float tiltXDegrees, float margin = 1.02f)
        {
            ClearFixedOrthographic();
            Bounds bounds = ComputeRootBounds();
            Quaternion orientation = Quaternion.Euler(tiltXDegrees, 180f, 0f);
            Vector3 right = orientation * Vector3.right;
            Vector3 up = orientation * Vector3.up;
            Vector3 extents = bounds.extents;
            float halfWidth = Mathf.Abs(right.x) * extents.x + Mathf.Abs(right.y) * extents.y + Mathf.Abs(right.z) * extents.z;
            float halfHeight = Mathf.Abs(up.x) * extents.x + Mathf.Abs(up.y) * extents.y + Mathf.Abs(up.z) * extents.z;
            float safeMargin = Mathf.Max(1f, margin);
            _center = bounds.center;
            _distance = Mathf.Max(10f, extents.magnitude * 4f);
            _cameraOrientation = orientation;
            _horizontalFieldOfView = null;
            _orthographicHalfExtents = new Vector2(
                Mathf.Max(0.1f, halfWidth * safeMargin),
                Mathf.Max(0.1f, halfHeight * safeMargin));
        }

        public void FramePoints(IEnumerable<Vector3> points)
        {
            Vector3[] positions = points.ToArray();
            var bounds = new Bounds(positions.Length > 0 ? positions[0] : Vector3.zero, Vector3.one);
            foreach (Vector3 point in positions)
                bounds.Encapsulate(point);
            _fallbackBounds = bounds;
            Frame();
        }

        public Ray ScreenRay(Vector2 point, Rect viewport)
        {
            return _camera.ViewportPointToRay(new Vector3((point.x - viewport.x) / viewport.width,
                1 - (point.y - viewport.y) / viewport.height, 0));
        }

        public bool Project(Vector3 world, Rect view, out Vector2 screen)
        {
            Vector3 point = _camera.WorldToViewportPoint(world);
            screen = new Vector2(view.x + point.x * view.width, view.y + (1 - point.y) * view.height);
            return point.z > 0;
        }

        // Combat UI coordinates use a fixed reference canvas. Configure the
        // current pose here as captures can occur before the next editor repaint.
        public Vector2 ProjectReference(Vector3 world, int width, int height)
        {
            ConfigureCamera(width, height, new Rect(0, 0, 1, 1));
            Vector3 point = _camera.WorldToViewportPoint(world);
            return new Vector2(point.x * width, (1 - point.y) * height);
        }

        private void HandleCameraInput(Event e, Rect rect, bool allowCameraInput)
        {
            if (allowCameraInput && rect.Contains(e.mousePosition))
            {
                if (e.type == EventType.MouseDrag)
                {
                    if (e.button == 2 || e.shift)
                        _center += (_camera.transform.right * -e.delta.x + _camera.transform.up * e.delta.y) * (_distance / 600);
                    else if (e.button == 0)
                    {
                        _cameraOrientation = null;
                        _orbit += e.delta * new Vector2(0.5f, -0.5f);
                    }
                    e.Use();
                }
                if (e.type == EventType.ScrollWheel)
                {
                    _distance = Mathf.Clamp(_distance * Mathf.Exp(e.delta.y * 0.06f), 0.05f, 5000);
                    e.Use();
                }
                if (e.type == EventType.KeyDown && e.keyCode == KeyCode.F && (e.modifiers & (EventModifiers.Command | EventModifiers.Control | EventModifiers.Alt)) == 0)
                {
                    Frame();
                    e.Use();
                }
            }
        }

        public void Draw(Rect rect, bool allowCameraInput = true)
        {
            Event e = Event.current;
            HandleCameraInput(e, rect, allowCameraInput);
            if (e.type != EventType.Repaint || rect.width < 2 || rect.height < 2)
                return;
            float pixels = 1f;
#if UNITY_EDITOR
            if (!Application.isPlaying)
                pixels = UnityEditor.EditorGUIUtility.pixelsPerPoint;
#endif
            PrepareFrame(Mathf.CeilToInt(rect.width * pixels), Mathf.CeilToInt(rect.height * pixels));
            DrawPrepared(rect);
        }

        // An editor input repaint can precede the next paced frame. Do not
        // present the previous selection underneath the updated HUD.
        internal void InvalidatePresentedFrame() => _presentedSize = default;

        // Player OnGUI runs inside the display camera's render submission. Submit
        // offscreen work from LateUpdate, before URP enters that camera context.
        public RenderTexture PrepareFrame(int width, int height)
        {
            if (width < 2 || height < 2)
                return _presented;
            var size = new Vector2Int(width, height);
            if (!LimitToDisplayRefreshRate || IsPreviewFrameDue() || _presented == null || !_presented.IsCreated() || _presentedSize != size)
            {
                _presented = Application.isPlaying ? RenderIsolated(size.x, size.y) : Render(size.x, size.y);
                _presentedSize = size;
            }
            return _presented;
        }

        private bool IsPreviewFrameDue()
        {
            double time = Time.realtimeSinceStartupAsDouble;
#if UNITY_EDITOR
            if (!Application.isPlaying)
                time = UnityEditor.EditorApplication.timeSinceStartup;
#endif
            return _drawPacer.TryAdvance(time, DisplayFrameRate.RefreshRate);
        }

        public void DrawPrepared(Rect rect)
        {
            if (Event.current.type == EventType.Repaint && _presented != null && rect.width >= 2 && rect.height >= 2)
                GUI.DrawTexture(rect, _presented, ScaleMode.StretchToFill, false);
        }

        private void GetPreviewRoots(List<GameObject> roots)
        {
            roots.Clear();
            if (_scene.IsValid() && _scene.isLoaded)
            {
                if (roots.Capacity < _scene.rootCount)
                    roots.Capacity = _scene.rootCount;
                _scene.GetRootGameObjects(roots);
                return;
            }
            if (Root != null)
                roots.Add(Root);
            if (_camera != null && _camera.gameObject != Root)
                roots.Add(_camera.gameObject);
        }

        private static int RestoreLateLayer(Transform transform, Dictionary<Transform, int> previousLayers, int fallbackLayer)
        {
            for (Transform parent = transform.parent; parent != null; parent = parent.parent)
            {
                if (previousLayers.TryGetValue(parent, out int layer))
                {
                    return layer;
                }

                if (parent.gameObject.layer != PreviewLayer)
                {
                    return parent.gameObject.layer;
                }
            }

            return fallbackLayer;
        }

        // Point lights are owned by the effect that samples them during Rendering.
        // Never turn them on here: a dark frame or reduced flash must stay dark.
        private static void DisablePointLights(List<GameObject> roots)
        {
            using var lightsLease = Pool.ListPool<Light>.Get(out var lights);
            foreach (GameObject root in roots)
            {
                root.GetComponentsInChildren(true, lights);
                foreach (Light light in lights)
                {
                    if (light != null && light.type == LightType.Point && light.enabled)
                        light.enabled = false;
                }
            }
        }

        internal void HideFromRuntimeCameras()
        {
            using var rootsLease = Pool.ListPool<GameObject>.Get(out var roots);
            using var renderersLease = Pool.ListPool<Renderer>.Get(out var renderers);
            GetPreviewRoots(roots);
            DisablePointLights(roots);
            foreach (GameObject root in roots)
            {
                root.GetComponentsInChildren(true, renderers);
                foreach (Renderer renderer in renderers)
                {
                    renderer.forceRenderingOff = true;
                }
            }

            if (_toonKey != null)
            {
                _toonKey.enabled = false;
            }
        }

        private void ApplyIsolation(Dictionary<Transform, int> previousLayers, bool afterCallback)
        {
            using var rootsLease = Pool.ListPool<GameObject>.Get(out var roots);
            using var transformsLease = Pool.ListPool<Transform>.Get(out var transforms);
            using var renderersLease = Pool.ListPool<Renderer>.Get(out var renderers);
            GetPreviewRoots(roots);
            foreach (GameObject root in roots)
            {
                root.GetComponentsInChildren(true, transforms);
                foreach (Transform child in transforms)
                {
                    var owner = child.gameObject;
                    int layer = owner.layer;
                    // A new child can inherit the temporary layer from a parent.
                    // RestoreLateLayer will resolve its real layer after the draw.
                    if (afterCallback && layer == PreviewLayer)
                        continue;
                    previousLayers.TryAdd(child, layer);
                    if (layer != PreviewLayer)
                        owner.layer = PreviewLayer;
                }

                root.GetComponentsInChildren(true, renderers);
                foreach (Renderer renderer in renderers)
                    if (renderer.forceRenderingOff)
                        renderer.forceRenderingOff = false;
            }
        }

        internal RenderTexture RenderIsolated(int width, int height, Color? background = null)
        {
            // Runtime additive scenes share camera visibility. Keep these models hidden
            // between explicit draws, and use an otherwise unused layer for this draw.
            bool nested = _renderingIsolated;
            int previousMask = _camera.cullingMask;
            Color previousBackground = _camera.backgroundColor;
            int previousRootLayer = Root.layer;
            bool previousToonKeyEnabled = _toonKey != null && _toonKey.enabled;
            int previousToonKeyMask = _toonKey != null ? _toonKey.cullingMask : 0;
            // Each nested render must own its buffers until the final layer restoration.
            using var layersLease = Pool.DictionaryPool<Transform, int>.Get(out var previousLayers);
            try
            {
                _renderingIsolated = true;
                if (background.HasValue)
                {
                    _camera.backgroundColor = background.Value;
                }

                ApplyIsolation(previousLayers, afterCallback: false);

                if (_toonKey != null)
                {
                    _toonKey.cullingMask = 1 << PreviewLayer;
                    _toonKey.enabled = true;
                }

                _camera.cullingMask = 1 << PreviewLayer;
                return RenderCore(width, height, previousLayers);
            }
            finally
            {
                _renderingIsolated = nested;
                _camera.cullingMask = previousMask;
                _camera.backgroundColor = previousBackground;
                if (_toonKey != null)
                {
                    _toonKey.cullingMask = previousToonKeyMask;
                    _toonKey.enabled = previousToonKeyEnabled && (nested || !Application.isPlaying);
                }

                // Rendering can create lights and then throw before isolation is reapplied.
                // Collect from the live scene and leave an enclosing draw in control.
                using var rootsLease = Pool.ListPool<GameObject>.Get(out var roots);
                using var transformsLease = Pool.ListPool<Transform>.Get(out var transforms);
                using var renderersLease = Pool.ListPool<Renderer>.Get(out var renderers);
                GetPreviewRoots(roots);
                if (!nested)
                    DisablePointLights(roots);

                foreach (KeyValuePair<Transform, int> entry in previousLayers)
                {
                    if (entry.Key != null)
                    {
                        entry.Key.gameObject.layer = entry.Value;
                    }
                }

                foreach (GameObject root in roots)
                {
                    root.GetComponentsInChildren(true, transforms);
                    foreach (Transform child in transforms)
                    {
                        if (!previousLayers.ContainsKey(child) && child.gameObject.layer == PreviewLayer)
                        {
                            child.gameObject.layer = RestoreLateLayer(child, previousLayers, previousRootLayer);
                        }
                    }

                    root.GetComponentsInChildren(true, renderers);
                    foreach (Renderer renderer in renderers)
                    {
                        if (renderer != null)
                        {
                            renderer.forceRenderingOff = !nested;
                        }
                    }
                }
            }
        }

        internal bool RequiresMotionVectors => _runtimeUpscaling?.IsTemporal == true && FrameEffect?.UsesFixedResolution != true;

        internal void ResetCameraHistory() => _runtimeUpscaling?.ResetCameraHistory(_camera);

        public RenderTexture Render(int width, int height) => RenderCore(width, height, previousLayers: null);

        private RenderTexture RenderCore(int width, int height, Dictionary<Transform, int> previousLayers)
        {
            Vector2Int size = FrameEffect?.TargetSize(width, height) ?? new Vector2Int(width, height);
            bool ready = EnsureTarget(size.x, size.y);
            // Projection belongs to the presented image; the history viewport
            // only packs that image into its fixed native render texture.
            ConfigureCamera(width, height, FrameEffect?.Viewport ?? new Rect(0, 0, 1, 1));
            // Mini-games also use this camera for visibility and input. Keep
            // its projection current even when no pixels can be presented.
            if (!ready)
            {
                _camera.rect = new Rect(0, 0, 1, 1);
                return null;
            }
            bool fixedResolution = FrameEffect?.UsesFixedResolution == true;
            if (fixedResolution)
                _runtimeUpscaling?.ReleaseRuntimeCamera(_camera);
            else
                _runtimeUpscaling?.PrepareRuntimeCamera(_camera);
            bool worldFog = RenderSettings.fog;
            try
            {
                RenderSettings.fog = false;
                if (Rendering != null)
                {
                    Rendering.Invoke(_camera);
                    if (previousLayers != null)
                        ApplyIsolation(previousLayers, afterCallback: true);
                }
                NativeLighting?.Apply(_camera);
                var cameraType = _camera.cameraType;
                try
                {
                    _water?.Prepare(_camera, _toonLightingProfile, UsesToonRendering &&
                        _runtimeSettings is { EnhancedGraphicsActive: true, ToonWaterReflection: true });
                    // URP applies the global render scale and forces temporal AA on
                    // Game cameras even when the target is already a small trail buffer.
                    if (fixedResolution)
                        _camera.cameraType = CameraType.Preview;
                    _renderer.Render(_camera, _target, isolateVolumes: _runtimeUpscaling != null);
                }
                finally
                {
                    if (fixedResolution)
                        _camera.cameraType = cameraType;
                    _water?.RestoreCamera();
                }
                RenderTexture output = FrameEffect?.Composite(_target, width, height) ?? _target;
                _camera.rect = new Rect(0, 0, 1, 1);
                PostComposite?.Invoke(_camera, output);
                return output;
            }
            finally
            {
                _camera.rect = new Rect(0, 0, 1, 1);
                RenderSettings.fog = worldFog;
            }
        }

        private void ConfigureCamera(int width, int height, Rect viewport)
        {
            Quaternion orientation = _cameraOrientation ?? Quaternion.Euler(_orbit.y, _orbit.x, 0);
            _camera.transform.SetPositionAndRotation(_center + orientation * new Vector3(0, 0, -_distance), orientation);
            _camera.rect = viewport;
            _camera.aspect = _fixedOrthographic?.Aspect ?? width / (float)height;
            if (_fixedOrthographic is { } fixedCamera)
            {
                _camera.orthographic = true;
                _camera.orthographicSize = fixedCamera.HalfHeight;
            }
            else if (_orthographicHalfExtents.HasValue)
            {
                _camera.orthographic = true;
                Vector2 half = _orthographicHalfExtents.Value;
                _camera.orthographicSize = Mathf.Max(0.1f, Mathf.Max(half.y, half.x / Mathf.Max(0.01f, _camera.aspect)));
            }
            else
            {
                _camera.orthographic = false;
                if (_horizontalFieldOfView.HasValue)
                {
                    _camera.fieldOfView = PreviewVerticalFieldOfView(_horizontalFieldOfView.Value, _camera.aspect, ExpandReferenceFraming);
                }
            }
        }

        private bool EnsureTarget(int width, int height)
        {
            if (_target != null && _target.width == width && _target.height == height && _target.IsCreated())
                return true;
            var size = new Vector2Int(width, height);
            if (_failedTargetSize == size && Time.realtimeSinceStartupAsDouble < _retryTargetAt)
                return false;

            ResetCameraHistory();
            ReleaseTarget();
            try
            {
                _target = new RenderTexture(width, height, 24) { hideFlags = HideFlags.HideAndDontSave, antiAliasing = 1 };
                if (CreateTarget(_target))
                {
                    _failedTargetSize = default;
                    _retryTargetAt = 0;
                    return true;
                }
            }
            catch (Exception error) when (error is UnityException or InvalidOperationException)
            {
                if (_failedTargetSize != size)
                    Debug.LogWarning($"Cannot allocate preview texture {width}x{height}: {error.Message}");
            }

            // Allow one immediate recovery, then limit repeated allocations.
            // A new size (for example a lower resolution) can always try immediately.
            ReleaseTarget();
            _retryTargetAt = _failedTargetSize == size ? Time.realtimeSinceStartupAsDouble + .25 : 0;
            _failedTargetSize = size;
            return false;
        }

        private void ReleaseTarget()
        {
            if (_target == null)
                return;
            _target.Release();
            Object.DestroyImmediate(_target);
            _target = null;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _water?.Dispose();
            ReleaseField(keep: ReuseBattleObjects);
            _water = null;
            _renderer.Dispose();
            _runtimeUpscaling?.ReleaseRuntimeCamera(_camera);
            if (Root != null)
            {
                DisposeEffects(Root);
            }

            // Capture partially initialized resources too: runtime renderers may not yet be IsInitialized.
            Mesh[] meshes = Root != null ? Root.GetComponentsInChildren<MeshFilter>().Select(m => m.sharedMesh).Where(m => m != null).Distinct().ToArray() : Array.Empty<Mesh>();
            Material[] materials = Root != null ? Root.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToArray() : Array.Empty<Material>();
            foreach (IDisposable renderer in _renderers)
            {
                bool recycle = renderer is Mv3ModelRenderer { IsInitialized: true };
                renderer.Dispose();
                if (recycle)
                    PreparedEnvironment?.ReturnBuffers((Mv3ModelRenderer)renderer);
            }

            _renderers.Clear();
            var environment = PreparedEnvironment;
            ReleaseScenePreloads();
            _samplers.Clear();
            Rendering = null;
            PostComposite = null;
            FrameEffect = null;
            if (Root != null)
            {
                Object.DestroyImmediate(Root);
            }

            if (_toonKey != null)
            {
                _toonKey.enabled = false;
                Object.DestroyImmediate(_toonKey.gameObject);
            }

            if (_camera != null)
            {
                _camera.enabled = false;
                _camera.targetTexture = null;
                if (ReuseBattleObjects && _cameraHome.IsValid() && _cameraHome.isLoaded)
                {
                    if (_camera.TryGetComponent(out Game.Rendering.Toon.ToonCameraLighting lighting))
                        lighting.Detach();
                    _camera.gameObject.SetActive(false);
                    // A parked camera no longer renders, so URP cannot age out its
                    // history textures. The upscaler context is cached separately.
                    if (_camera.TryGetComponent(out UniversalAdditionalCameraData data) && data.history is UniversalCameraHistory history)
                        history.Dispose();
                    _camera.scene = _cameraHome;
                    SceneManager.MoveGameObjectToScene(_camera.gameObject, _cameraHome);
                }
                else
                {
                    Object.DestroyImmediate(_camera.gameObject);
                }
            }

            _materials?.Dispose();
            foreach (Mesh mesh in meshes)
            {
                if (mesh != null)
                {
                    Object.DestroyImmediate(mesh);
                }
            }

            foreach (Material material in materials)
            {
                if (material != null)
                {
                    Object.DestroyImmediate(material);
                }
            }

            foreach (var pair in _textures)
            {
                var texture = pair.Value.texture;
                if (texture.NativeObject is Texture2D nativeTexture && nativeTexture != Texture2D.whiteTexture &&
                    environment?.ReturnTexture(pair.Key, texture) != true &&
                    environment?.ReturnActorTexture(pair.Key, texture, pair.Value.alpha) != true)
                {
                    Object.DestroyImmediate(nativeTexture);
                }
            }

            _textures.Clear();
            _presented = null;
            _presentedSize = default;
            ReleaseTarget();

            ResourcePreviewScene.Close(_scene);
        }
    }
}
