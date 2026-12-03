// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.ScreenEffects
{
    using System;
    using Engine.Services;
    using UnityEngine;

    // gbRain renders 500 untextured streaks in camera space, independent of world navigation.
    internal sealed class RainRenderer : MonoBehaviour
    {
        private const int Capacity = 500;
        private readonly Vector3[] _positions = new Vector3[Capacity];
        private readonly float[] _life = new float[Capacity];
        private readonly float[] _speed = new float[Capacity];
        private readonly Vector3[] _vertices = new Vector3[Capacity * 4];
        private readonly System.Random _random = new(151);
        private Mesh _mesh;
        private Material _material;
        private MeshRenderer _renderer;
        private float _emission;

        internal Func<bool> SuspendRequested
        {
            get; set;
        }

        internal bool IsSuspended => SuspendRequested?.Invoke() == true;

        internal bool IsRendererEnabled => _renderer != null && _renderer.enabled;

        internal void SyncVisibility()
        {
            if (_renderer != null)
            {
                _renderer.enabled = !IsSuspended;
            }
        }

        private float Range(float min, float max) => min + (float)_random.NextDouble() * (max - min);

        private void Awake()
        {
            _mesh = new Mesh { name = "Native rain streaks" };
            _mesh.MarkDynamic();
            var colors = new Color32[Capacity * 4];
            var triangles = new int[Capacity * 6];
            for (int i = 0; i < Capacity; i++)
            {
                for (int j = 0; j < 4; j++)
                    colors[i * 4 + j] = new Color32(255, 255, 255, (byte)(j is 1 or 2 ? 150 : 128));
                int t = i * 6, v = i * 4;
                triangles[t] = v;
                triangles[t + 1] = v + 1;
                triangles[t + 2] = v + 2;
                triangles[t + 3] = v;
                triangles[t + 4] = v + 2;
                triangles[t + 5] = v + 3;
            }
            _mesh.vertices = _vertices;
            _mesh.colors32 = colors;
            _mesh.triangles = triangles;
            _mesh.bounds = new Bounds(new Vector3(0, 0, 3.75f), new Vector3(6, 10, 6));
            gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _material = new Material(Resources.Load<Shader>("Shaders/Pal3Rain"));
            _renderer = gameObject.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = _material;
            _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
        }

        private void OnEnable()
        {
            Array.Clear(_life, 0, _life.Length);
            Array.Clear(_vertices, 0, _vertices.Length);
            _mesh.vertices = _vertices;
            _emission = 0;
            SyncVisibility();
        }

        private void LateUpdate()
        {
            bool suspended = IsSuspended;
            if (_renderer != null && _renderer.enabled == suspended)
            {
                _renderer.enabled = !suspended;
            }

            if (suspended || GameTimeProvider.Instance.IsPaused)
            {
                return;
            }
            float delta = Mathf.Min(Time.deltaTime, .2f);
            _emission += delta * 500;
            int emit = (int)_emission;
            _emission -= emit;
            for (int i = 0; i < Capacity; i++)
            {
                if (_life[i] <= 0 && emit > 0)
                {
                    _positions[i] = new Vector3(Range(-2.5f, 2.5f), Range(-.5f, 2.5f), Range(2.5f, 5));
                    _life[i] = Range(.4f, 2);
                    _speed[i] = Range(1, 2);
                    emit--;
                }
                int v = i * 4;
                if (_life[i] <= 0)
                {
                    for (int j = 0; j < 4; j++)
                        _vertices[v + j] = Vector3.zero;
                    continue;
                }
                _positions[i] += Vector3.down * (_speed[i] * delta);
                _life[i] -= delta;
                Vector3 end = _positions[i];
                // Keep the streak visible above 60 Hz while simulation still advances by actual frame time.
                Vector3 start = end + Vector3.up * (_speed[i] * Mathf.Max(delta, 1f / 60f));
                _vertices[v] = start + Vector3.left * .002f;
                _vertices[v + 1] = end + Vector3.left * .002f;
                _vertices[v + 2] = end + Vector3.right * .002f;
                _vertices[v + 3] = start + Vector3.right * .002f;
            }
            _mesh.vertices = _vertices;
        }

        private void OnDestroy()
        {
            SuspendRequested = null;
            _renderer = null;
            Destroy(_mesh);
            Destroy(_material);
        }
    }
}
