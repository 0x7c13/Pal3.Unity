// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.ResourceBrowser
{
    using System;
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
    using Engine.Extensions;
    using Engine.Utilities;
    using Game.Data;
    using Game.Rendering.Material;
    using Game.Rendering.Native;
    using Game.Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.SceneManagement;
    using Object = UnityEngine.Object;

    public sealed partial class ResourceModelPreview : IDisposable
    {
        private readonly ResourceCatalog _catalog;
        private readonly Scene _scene;
        private readonly Camera _camera;
        private readonly GameMaterialManager _materials;
        private readonly Light _toonKey;
        private readonly Dictionary<string, (ITexture2D texture, bool alpha)> _textures = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<IDisposable> _renderers = new();
        private readonly List<Action<float>> _samplers = new();
        private RenderTexture _target;
        private RenderTexture _presented;
        private Vector2Int _presentedSize;
        private readonly DisplayFramePacer _drawPacer = new();

        public bool LimitToDisplayRefreshRate
        {
            get; set;
        }

        private Vector2 _orbit = new(145, 20);
        private Vector3 _center;
        private Quaternion? _cameraOrientation;
        private float? _horizontalFieldOfView;
        private Vector2? _orthographicHalfExtents;
        private float _distance = 5;
        private Bounds? _fallbackBounds;
        private bool _disposed;

        public GameObject Root
        {
            get;
        }

        public float Duration
        {
            get; private set;
        }

        public string Statistics
        {
            get; private set;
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

        public ResourceModelPreview(ResourceCatalog catalog, bool toon, GameBoxNativeLighting nativeLighting = null)
        {
            _catalog = catalog;
            _scene = ResourcePreviewScene.Create("Resource preview");
            try
            {
                Root = NewObject("Resource preview");
                var cameraObject = NewObject("Preview camera");
                _camera = cameraObject.AddComponent<Camera>();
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
            if (_toonKey == null)
                throw new InvalidOperationException("This preview does not own a Toon key light.");
            _toonKey.transform.rotation = profile.Rotation;
            _toonKey.color = profile.LightColor;
            _toonKey.intensity = profile.Intensity;
            _toonKey.shadowStrength = profile.ShadowStrength;
            _toonKey.shadows = profile.ShadowStrength > 0 ? LightShadows.Soft : LightShadows.None;
            Pal3.Game.Rendering.Toon.ToonCameraLighting.AttachPreview(_camera, profile);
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
                Object.DestroyImmediate(geometry);
                throw;
            }
            if (previous != null)
            {
                _renderers.Remove(previous);
                previous.Dispose();
                Object.DestroyImmediate(previous.gameObject);
            }
            _renderers.Add(renderer);
            ApplyEditorPreviewHideFlags(target);
            return renderer;
        }

        public void SetCamera(Vector3 position, Vector3 target, float fieldOfView)
        {
            _cameraOrientation = null;
            _horizontalFieldOfView = null;
            _orthographicHalfExtents = null;
            _center = target;
            _distance = Mathf.Max(0.05f, Vector3.Distance(position, target));
            Vector3 angles = Quaternion.LookRotation(target - position).eulerAngles;
            _orbit = new Vector2(angles.y, angles.x);
            _camera.fieldOfView = fieldOfView;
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
                Frame();
                MeshFilter[] meshes = Root.GetComponentsInChildren<MeshFilter>();
                Statistics = $"{meshes.Length} meshes · {meshes.Sum(m => m.sharedMesh != null ? m.sharedMesh.vertexCount : 0):N0} vertices · " +
                    $"{Root.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials).Distinct().Count()} materials";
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

            public ModelTextures(ResourceModelPreview owner, string directory, string replacement = null)
            {
                _owner = owner;
                _directory = directory;
                _replacement = replacement;
            }

            public string GetTexturePath(string name) => CombinePath(_directory, _replacement ?? name);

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
                string dds = Path.ChangeExtension(original, ".dds");
                ResourceEntry entry = _owner._catalog.Find(dds) ?? _owner._catalog.Find(original);
                string path = entry?.Path ?? original;
                _owner.Dependencies[path] = entry != null;
                if (entry == null)
                {
                    hasAlphaChannel = false;
                    return new UnityTexture2D(Texture2D.whiteTexture);
                }
                if (!_owner._textures.TryGetValue(path, out var cached))
                {
                    byte[] bytes = ResourceImageData.Prepare(entry.Extension, _owner._catalog.Read(entry));
                    ITexture2D texture;
                    bool alpha;
                    if (entry.Extension is ".png" or ".jpg" or ".jpeg")
                    {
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
                        using ITextureDataSource source = new TextureLoaderFactory().GetTextureLoader(entry.Extension).Load(bytes, out alpha);
                        texture = new UnityTextureFactory().CreateTexture(source, TextureCreateOptions.Readable);
                    }
                    var nativeTexture = (Texture2D)texture.NativeObject;
                    nativeTexture.name = path;
                    nativeTexture.hideFlags = HideFlags.HideAndDontSave;
                    nativeTexture.wrapMode = TextureWrapMode.Repeat;
                    _owner._textures[path] = cached = (texture, alpha);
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

        private Bounds ComputeRootBounds()
        {
            Renderer[] renderers = Root.GetComponentsInChildren<Renderer>();
            Bounds bounds = renderers.Length > 0 ? renderers[0].bounds : (_fallbackBounds ?? new Bounds(Vector3.zero, Vector3.one));
            foreach (Renderer renderer in renderers)
            {
                bounds.Encapsulate(renderer.bounds);
            }

            return bounds;
        }

        public void Frame()
        {
            _cameraOrientation = null;
            _orthographicHalfExtents = null;
            Bounds bounds = ComputeRootBounds();
            _center = bounds.center;
            _distance = Mathf.Max(0.5f, bounds.extents.magnitude / Mathf.Sin(_camera.fieldOfView * Mathf.Deg2Rad / 2) * 1.2f);
        }

        internal void SetOrbit(float yaw, float pitch)
        {
            _cameraOrientation = null;
            _orthographicHalfExtents = null;
            _orbit = new Vector2(yaw, pitch);
        }

        internal void FramePerspective(float yaw, float pitch, float aspect, float padding = 1.2f)
        {
            _cameraOrientation = null;
            _orthographicHalfExtents = null;
            _horizontalFieldOfView = null;
            _orbit = new Vector2(yaw, pitch);
            Bounds bounds = ComputeRootBounds();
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
            double time = Time.realtimeSinceStartupAsDouble;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                pixels = UnityEditor.EditorGUIUtility.pixelsPerPoint;
                time = UnityEditor.EditorApplication.timeSinceStartup;
            }
#endif
            var size = new Vector2Int(Mathf.CeilToInt(rect.width * pixels), Mathf.CeilToInt(rect.height * pixels));
            bool due = _drawPacer.TryAdvance(time, DisplayFrameRate.RefreshRate);
            if (!LimitToDisplayRefreshRate || due || _presented == null || _presentedSize != size)
            {
                _presented = Render(size.x, size.y);
                _presentedSize = size;
            }
            GUI.DrawTexture(rect, _presented, ScaleMode.StretchToFill, false);
        }

        internal void HideFromRuntimeCameras()
        {
            foreach (Renderer renderer in Root.GetComponentsInChildren<Renderer>(true))
                renderer.forceRenderingOff = true;
        }

        internal RenderTexture RenderIsolated(int width, int height, Color? background = null)
        {
            // Runtime additive scenes share camera visibility. Keep these models hidden
            // between explicit draws, and use an otherwise unused layer for this draw.
            const int previewLayer = 31;
            Renderer[] renderers = Root.GetComponentsInChildren<Renderer>(true);
            int previousMask = _camera.cullingMask;
            Color previousBackground = _camera.backgroundColor;
            try
            {
                if (background.HasValue)
                    _camera.backgroundColor = background.Value;
                foreach (Transform child in Root.GetComponentsInChildren<Transform>(true))
                    child.gameObject.layer = previewLayer;
                foreach (Renderer renderer in renderers)
                    renderer.forceRenderingOff = false;
                _camera.cullingMask = 1 << previewLayer;
                return Render(width, height);
            }
            finally
            {
                _camera.cullingMask = previousMask;
                _camera.backgroundColor = previousBackground;
                foreach (Renderer renderer in renderers)
                    if (renderer != null)
                        renderer.forceRenderingOff = true;
            }
        }

        public RenderTexture Render(int width, int height)
        {
            Vector2Int size = FrameEffect?.TargetSize(width, height) ?? new Vector2Int(width, height);
            EnsureTarget(size.x, size.y);
            // Projection belongs to the presented image; the history viewport
            // only packs that image into its fixed native render texture.
            ConfigureCamera(width, height, FrameEffect?.Viewport ?? new Rect(0, 0, 1, 1));
            RenderTexture output;
            try
            {
                Rendering?.Invoke(_camera);
                NativeLighting?.Apply(_camera);
                RenderPipeline.SubmitRenderRequest(_camera, new UniversalRenderPipeline.SingleCameraRequest { destination = _target });
                output = FrameEffect?.Composite(_target, width, height) ?? _target;
            }
            finally
            {
                _camera.rect = new Rect(0, 0, 1, 1);
            }
            PostComposite?.Invoke(_camera, output);
            return output;
        }

        private void ConfigureCamera(int width, int height, Rect viewport)
        {
            Quaternion orientation = _cameraOrientation ?? Quaternion.Euler(_orbit.y, _orbit.x, 0);
            _camera.transform.SetPositionAndRotation(_center + orientation * new Vector3(0, 0, -_distance), orientation);
            _camera.rect = viewport;
            _camera.aspect = width / (float)height;
            if (_orthographicHalfExtents.HasValue)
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

        private void EnsureTarget(int width, int height)
        {
            if (_target != null && _target.width == width && _target.height == height)
                return;
            if (_target != null)
            {
                _target.Release();
                Object.DestroyImmediate(_target);
            }
            _target = new RenderTexture(width, height, 24) { hideFlags = HideFlags.HideAndDontSave };
            _target.Create();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (Root != null)
            {
                DisposeEffects(Root);
            }

            // Capture partially initialized resources too: runtime renderers may not yet be IsInitialized.
            Mesh[] meshes = Root != null ? Root.GetComponentsInChildren<MeshFilter>().Select(m => m.sharedMesh).Where(m => m != null).Distinct().ToArray() : Array.Empty<Mesh>();
            Material[] materials = Root != null ? Root.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToArray() : Array.Empty<Material>();
            foreach (IDisposable renderer in _renderers)
            {
                renderer.Dispose();
            }

            _renderers.Clear();
            _samplers.Clear();
            Rendering = null;
            PostComposite = null;
            FrameEffect = null;
            if (Root != null)
            {
                Object.DestroyImmediate(Root);
            }

            if (_camera != null)
            {
                _camera.enabled = false;
                _camera.targetTexture = null;
                Object.DestroyImmediate(_camera.gameObject);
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

            foreach (var texture in _textures.Values)
            {
                if (texture.texture.NativeObject is Texture2D nativeTexture && nativeTexture != Texture2D.whiteTexture)
                {
                    Object.DestroyImmediate(nativeTexture);
                }
            }

            _textures.Clear();
            _presented = null;
            _presentedSize = default;
            if (_target != null)
            {
                _target.Release();
                Object.DestroyImmediate(_target);
                _target = null;
            }

            ResourcePreviewScene.Close(_scene);
        }
    }
}
