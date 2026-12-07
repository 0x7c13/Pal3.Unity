// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.ScreenEffects
{
    using System;
    using Engine.Extensions;
    using Engine.Services;
    using UnityEngine;

    // P gbSnow: camera-space births, a bounded allocation pool and textured
    // squares. The injected owner-local RNG is a compatibility policy, not
    // the original engine's shared random history or a gameplay RNG stream.
    internal sealed class SnowRenderer : MonoBehaviour
    {
        private const int Capacity = 500;
        private const float EmissionRate = 200f;
        private const float MaximumDelta = .2f;
        private const float HalfSize = .25f / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;

        // Simulation stays in original GB camera coordinates (front is -Z).
        // Mesh positions are Unity camera-local units (front is +Z).
        private readonly float[] _life = new float[Capacity];
        private readonly Vector3[] _positions = new Vector3[Capacity];
        private readonly Vector3[] _velocity = new Vector3[Capacity];
        private readonly Vector3[] _vertices = new Vector3[Capacity * 4];
        private readonly Vector2[] _uv = new Vector2[Capacity * 4];
        private readonly Color32[] _colors = new Color32[Capacity * 4];
        private readonly int[] _indices = new int[Capacity * 6];
        private Camera _camera;
        private Pal3ScreenEffects _owner;
        private Func<Texture2D> _textureSource;
        private Texture2D _texture;
        private System.Random _random;
        private Mesh _mesh;
        private Material _material;
        private float _emission;
        private double _lastSimulationTime;
        private bool _usesGameClock;
        private int _lastSimulatedFrame = -1;
        private int _lastSubmittedFrame = -1;
        private bool _initializing;
        private bool _initialized;
        private bool _disposed;

        internal int AliveCount
        {
            get; private set;
        }

        internal void Initialize(Camera camera, Pal3ScreenEffects owner, Func<Texture2D> textureSource,
            System.Random random = null)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(SnowRenderer));
            if (_initialized || _initializing)
                throw new InvalidOperationException("The snow renderer is already initialized.");
            if (camera == null)
                throw new ArgumentNullException(nameof(camera));
            if (owner == null)
                throw new ArgumentNullException(nameof(owner));
            if (owner.gameObject != camera.gameObject)
                throw new ArgumentException("The snow owner must belong to its camera.", nameof(owner));
            if (textureSource == null)
                throw new ArgumentNullException(nameof(textureSource));

            _initializing = true;
            Mesh mesh = null;
            Material material = null;
            try
            {
                Shader shader = Resources.Load<Shader>("Shaders/Pal3SnowParticles");
                if (shader == null || !shader.isSupported)
                    throw new InvalidOperationException("The original snow particle shader is missing or unsupported.");
                Texture2D texture = textureSource();
                if (_disposed)
                    throw new ObjectDisposedException(nameof(SnowRenderer));
                if (texture == null)
                    throw new InvalidOperationException("The original snow texture could not be loaded.");
                double now = ReadTime(out bool usesGameClock, out _);
                if (_disposed || camera == null || owner == null)
                    throw new InvalidOperationException("The snow owner was retired during initialization.");
                material = new Material(shader)
                {
                    name = "Original snow particles",
                    hideFlags = HideFlags.DontSave,
                    mainTexture = texture,
                };
                mesh = new Mesh { name = "Original snow quads", hideFlags = HideFlags.DontSave };
                mesh.MarkDynamic();
                PrepareStaticGeometry();
                _camera = camera;
                _owner = owner;
                _textureSource = textureSource;
                _texture = texture;
                _random = random ?? new System.Random();
                _mesh = mesh;
                _material = material;
                _lastSimulationTime = now;
                _usesGameClock = usesGameClock;
                _initialized = true;
                // The original constructor leaves every life at0. Do not
                // seed a visible pool to imitate the old fullscreen noise.
            }
            catch
            {
                DestroyOwned(mesh);
                DestroyOwned(material);
                throw;
            }
            finally
            {
                _initializing = false;
            }
        }

        private void PrepareStaticGeometry()
        {
            for (int index = 0; index < Capacity; index++)
            {
                int vertex = index * 4;
                _uv[vertex] = new Vector2(0f, 1f);
                _uv[vertex + 1] = new Vector2(0f, 0f);
                _uv[vertex + 2] = new Vector2(1f, 0f);
                _uv[vertex + 3] = new Vector2(1f, 1f);
                for (int corner = 0; corner < 4; corner++)
                    _colors[vertex + corner] = new Color32(255, 255, 255, 255);
                int triangle = index * 6;
                _indices[triangle] = vertex;
                _indices[triangle + 1] = vertex + 1;
                _indices[triangle + 2] = vertex + 2;
                _indices[triangle + 3] = vertex;
                _indices[triangle + 4] = vertex + 2;
                _indices[triangle + 5] = vertex + 3;
            }
        }

        private bool HasBinding => !_disposed && _initialized && _camera != null && _owner != null &&
            ReferenceEquals(_owner.ParticleSnow, this);

        private bool IsCurrentOwner => HasBinding && _owner.enabled && _owner.Snow && isActiveAndEnabled;

        private static double ReadTime(out bool usesGameClock, out bool paused)
        {
            GameTimeProvider clock = GameTimeProvider.Instance;
            usesGameClock = clock.PauseRequested != null;
            paused = usesGameClock && clock.IsPaused;
            double now = usesGameClock ? clock.TimeSinceStartup : Time.timeAsDouble;
            if (!double.IsFinite(now))
                throw new InvalidOperationException("The snow clock is not finite.");
            return now;
        }

        private void LateUpdate()
        {
            if (!_initialized || _disposed)
                return;
            double now = ReadTime(out bool usesGameClock, out bool paused);
            if (usesGameClock != _usesGameClock || now < _lastSimulationTime)
            {
                _usesGameClock = usesGameClock;
                _lastSimulationTime = now;
            }
            if (paused)
            {
                // Freeze without building a wall-clock backlog. Render is
                // still allowed to prepare the already frozen geometry.
                _lastSimulationTime = now;
                Render();
                return;
            }
            if (!IsCurrentOwner)
            {
                if (!HasBinding)
                    _lastSimulationTime = now;
                // Ordinary Snow=false preserves the pool and last active
                // time; re-enable takes only the original capped elapsed.
                return;
            }
            if (_lastSimulatedFrame != Time.frameCount)
            {
                float elapsed = (float)Math.Min(now - _lastSimulationTime, MaximumDelta);
                _lastSimulationTime = now;
                Advance(elapsed);
                _lastSimulatedFrame = Time.frameCount;
            }
            Render();
        }

        private void RequireInitialized()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(SnowRenderer));
            if (!_initialized)
                throw new InvalidOperationException("The snow renderer has not been initialized.");
        }

        private float Range(float minimum, float maximum) =>
            minimum + (float)_random.NextDouble() * (maximum - minimum);

        // Explicit single-step API: no global clock, pause, frame or gameplay
        // owner reads. The production adapter above owns those admission gates.
        internal void Advance(float deltaTime)
        {
            RequireInitialized();
            if (!float.IsFinite(deltaTime) || deltaTime < 0f)
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            float delta = Math.Min(deltaTime, MaximumDelta);
            _emission += delta;
            int births = (int)(_emission * EmissionRate);
            if (births > 0)
                _emission -= births / EmissionRate;
            // Debit all requested births even when capacity is full; the
            // original does not carry a backlog of unavailable allocations.
            for (int index = 0; index < Capacity && births > 0; index++)
            {
                if (_life[index] > 0f)
                    continue;
                float x = Range(-50f, 50f);
                float z = Range(-100f, -50f);
                float y = Range(-10f, 50f);
                _positions[index] = new Vector3(x, y, z);
                _life[index] = Range(1f, 3f);
                _velocity[index] = new Vector3(0f, -Range(6f, 10f), 0f);
                births--;
            }
            AliveCount = 0;
            for (int index = 0; index < Capacity; index++)
            {
                if (_life[index] <= 0f)
                    continue;
                _positions[index] += _velocity[index] * delta;
                _life[index] -= delta;
                // gbf2i is truncation, including a death step crossing zero.
                // New wind affects the next displacement, never this one.
                if (((int)(_life[index] * 15f) & 1) == 0)
                {
                    _velocity[index].x = Range(-2f, 2f);
                    _velocity[index].z = Range(-2f, 2f);
                }
                if (_life[index] > 0f)
                    AliveCount++;
            }
            BuildGeometry();
        }

        private void BuildGeometry()
        {
            int vertex = 0;
            Vector3 minimum = Vector3.zero;
            Vector3 maximum = Vector3.zero;
            for (int index = 0; index < Capacity; index++)
            {
                if (_life[index] <= 0f)
                    continue;
                Vector3 point = _positions[index] / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
                point.z = -point.z;
                Vector3 leftTop = point + new Vector3(-HalfSize, HalfSize, 0f);
                Vector3 rightBottom = point + new Vector3(HalfSize, -HalfSize, 0f);
                _vertices[vertex] = leftTop;
                _vertices[vertex + 1] = point + new Vector3(-HalfSize, -HalfSize, 0f);
                _vertices[vertex + 2] = rightBottom;
                _vertices[vertex + 3] = point + new Vector3(HalfSize, HalfSize, 0f);
                Vector3 low = Vector3.Min(leftTop, rightBottom);
                Vector3 high = Vector3.Max(leftTop, rightBottom);
                minimum = vertex == 0 ? low : Vector3.Min(minimum, low);
                maximum = vertex == 0 ? high : Vector3.Max(maximum, high);
                vertex += 4;
            }
            // Fixed buffers avoid reallocating or shrinking vertices under
            // old indices. Only the packed live quads have submitted indices.
            _mesh.vertices = _vertices;
            _mesh.uv = _uv;
            _mesh.colors32 = _colors;
            _mesh.SetTriangles(_indices, 0, AliveCount * 6, 0, false);
            _mesh.bounds = new Bounds((minimum + maximum) * .5f, maximum - minimum);
        }

        internal void Render()
        {
            RequireInitialized();
            if (!IsCurrentOwner || AliveCount == 0)
                return;
            // Scene/effect cache trimming can destroy a borrowed texture.
            // Repeated preparation never submits, ages particles or draws RNG.
            if (_texture == null)
            {
                Texture2D replacement = _textureSource();
                if (_disposed || !_initialized)
                    return;
                if (replacement == null)
                    throw new InvalidOperationException("The original snow texture could not be reloaded.");
                _texture = replacement;
            }
            _material.mainTexture = _texture;
        }

        private bool CanDraw(Camera camera) => IsCurrentOwner && camera == _camera && AliveCount > 0 &&
            _mesh != null && _material != null && (camera.cullingMask & (1 << camera.gameObject.layer)) != 0;

        // Called while recording the owner's render graph on the main thread.
        // Preparation can reacquire a trimmed texture, but never simulates or
        // queues a transient Graphics.DrawMesh outside the camera's graph.
        internal bool TryGetDrawData(Camera camera, out Mesh mesh, out Material material, out Matrix4x4 matrix)
        {
            mesh = null;
            material = null;
            matrix = Matrix4x4.identity;
            if (!CanDraw(camera))
                return false;
            Render();
            if (!CanDraw(camera) || _texture == null)
                return false;
            mesh = _mesh;
            material = _material;
            // The mesh faces +Z, while Unity view coordinates face -Z.
            // Inverting the actual view also handles scripted scene rotation.
            matrix = camera.cameraToWorldMatrix * Matrix4x4.Scale(new Vector3(1f, 1f, -1f));
            return true;
        }

        // Render-graph execution must not draw retired or replaced owners.
        // Texture loading belongs to preparation, not this read-only check.
        internal bool IsDrawDataCurrent(Camera camera, Mesh mesh, Material material) =>
            CanDraw(camera) && mesh != null && mesh == _mesh && material != null && material == _material &&
            _texture != null && material.mainTexture == _texture;

        internal void RecordDrawSubmission(Camera camera, Mesh mesh, Material material)
        {
            if (IsDrawDataCurrent(camera, mesh, material))
                _lastSubmittedFrame = Time.frameCount;
        }

        internal void Clear()
        {
            Array.Clear(_life, 0, _life.Length);
            Array.Clear(_positions, 0, _positions.Length);
            Array.Clear(_velocity, 0, _velocity.Length);
            Array.Clear(_vertices, 0, _vertices.Length);
            _emission = 0f;
            AliveCount = 0;
            if (_mesh != null)
                _mesh.Clear();
            _lastSimulationTime = ReadTime(out bool usesGameClock, out _);
            _usesGameClock = usesGameClock;
            _lastSimulatedFrame = -1;
            // Keep the last actual raster-command submission for diagnostics.
            // Clear does not submit a draw or reset that historical marker.
        }

        private static void DestroyOwned(UnityEngine.Object value)
        {
            if (value == null)
                return;
            if (Application.isPlaying)
                Destroy(value);
            else
                DestroyImmediate(value);
        }

        private void OnDestroy()
        {
            _disposed = true;
            _initialized = false;
            AliveCount = 0;
            if (_mesh != null)
                _mesh.Clear();
            DestroyOwned(_mesh);
            DestroyOwned(_material);
            _mesh = null;
            _material = null;
            _texture = null;
            _textureSource = null;
            _owner = null;
            _camera = null;
        }
    }
}
