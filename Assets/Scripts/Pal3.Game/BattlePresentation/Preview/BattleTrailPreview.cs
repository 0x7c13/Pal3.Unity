// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using Battle;
    using ResourceBrowser;
    using UnityEngine;
    using Object = UnityEngine.Object;

    public sealed class BattleTrailPreview : IResourcePreviewFrameEffect, IDisposable
    {
        private readonly BattleTrailState _state = new();
        private readonly RenderTexture[] _history = new RenderTexture[BattleTrailState.Capacity];
        private readonly RenderTexture[] _samples = new RenderTexture[BattleTrailState.Capacity];
        private uint _lastDraw;
        private int _sampleCount;
        private bool _enabled;
        private bool _suspended;
        private RenderTexture _output;
        private Material _material;
        private bool _disposed;

        public bool Enabled
        {
            get => _enabled;
            set
            {
                if (_enabled && !value)
                    ResetHistory();
                _enabled = value;
            }
        }

        public bool Suspended
        {
            get => _suspended;
            set
            {
                if (!_suspended && value)
                    ResetHistory();
                _suspended = value;
            }
        }

        internal bool Applies => Enabled && !Suspended;

        public bool UsesFixedResolution => Applies;

        public Rect Viewport => Applies ? new Rect(0, 0, 1, .75f) : new Rect(0, 0, 1, 1);

        public Vector2Int TargetSize(int requestedWidth, int requestedHeight) => Applies ? new Vector2Int(256, 256) : new Vector2Int(requestedWidth, requestedHeight);

        internal void ResetHistory() => _sampleCount = 0;

        public void Advance(double scaledSeconds, double absoluteSeconds) => _state.Advance(scaledSeconds);

        private void Record(RenderTexture scene)
        {
            int current = _state.CurrentTexture;
            if (_history[current] == null || !_history[current].IsCreated())
            {
                Release(_history[current]);
                _history[current] = Create(256, 256);
            }
            Graphics.Blit(scene, _history[current]);

            // Simulation advances at 50 Hz. At lower display rates, give skipped
            // slots the next available image so a steady scene keeps its brightness.
            // These aliases expire before their backing texture can be overwritten.
            uint elapsed = unchecked(_state.Frame - _lastDraw);
            _lastDraw = _state.Frame;
            if (_sampleCount == 0 || elapsed >= BattleTrailState.Capacity)
            {
                _sampleCount = 1;
                _samples[current] = _history[current];
                return;
            }
            _sampleCount = Math.Min(_samples.Length, _sampleCount + (int)elapsed);
            _samples[current] = _history[current];
            for (int i = 1; i < elapsed; i++)
                _samples[(current - i + _samples.Length) % _samples.Length] = _history[current];
        }

        public RenderTexture Composite(RenderTexture scene, int requestedWidth, int requestedHeight)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(BattleTrailPreview));
            if (!Applies)
                return scene;
            RenderTexture previous = RenderTexture.active;
            try
            {
                EnsureResources(requestedWidth, requestedHeight);
                Record(scene);
                RenderTexture.active = _output;
                GL.Clear(false, true, Color.black);
                for (int order = BattleTrailState.Capacity - _sampleCount; order < BattleTrailState.Capacity; order++)
                {
                    RenderTexture sample = _samples[_state.TextureAt(order)];
                    if (sample == null || !sample.IsCreated())
                        sample = _history[_state.CurrentTexture];
                    int alpha = BattleTrailState.AlphaAt(order);
                    _material.SetVector("_Diffuse", new Vector4((alpha / 2) / 255f, (alpha / 2) / 255f, (alpha / 2) / 255f, alpha / 255f));
                    Graphics.Blit(sample, _output, _material);
                }
            }
            finally
            {
                RenderTexture.active = previous;
            }
            return _output;
        }

        private void EnsureResources(int width, int height)
        {
            if (_material == null)
            {
                Shader shader = Shader.Find("Hidden/Pal3/BattleTrail");
                if (shader == null || !shader.isSupported)
                    throw new InvalidOperationException("The original battle trail shader is unavailable.");
                _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            if (_output != null && _output.width == width && _output.height == height && _output.IsCreated())
                return;
            Release(_output);
            _output = Create(width, height);
        }

        private static RenderTexture Create(int width, int height)
        {
            var texture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            texture.Create();
            return texture;
        }

        private static void Release(RenderTexture texture)
        {
            if (texture == null)
                return;
            texture.Release();
            Object.DestroyImmediate(texture);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Release(_output);
            _output = null;
            for (int index = 0; index < _history.Length; index++)
            {
                Release(_history[index]);
                _history[index] = null;
                _samples[index] = null;
            }
            if (_material != null)
                Object.DestroyImmediate(_material);
            _material = null;
        }
    }
}
