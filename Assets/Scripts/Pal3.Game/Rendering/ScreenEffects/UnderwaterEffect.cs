// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Rendering.ScreenEffects
{
    using System;
    using UnityEngine;

    // The original primary path generates one signed bump map, then scrolls
    // its two-triangle UVs. The RNG and explicit filtering are compatibility
    // policies; this does not replay the original process-global CRT history.
    internal sealed class UnderwaterEffect : IDisposable
    {
        private const int TextureSize = 256;
        private static readonly int BumpMapId = Shader.PropertyToID("_UnderwaterBumpMap");
        private readonly Camera _camera;
        private readonly Pal3ScreenEffects _owner;
        private Texture2D _texture;
        private Material _material;
        private bool _disposed;

        internal float Time
        {
            get; private set;
        }

        internal float Phase => Time * .5f;

        internal bool HasUpdated
        {
            get; private set;
        }

        internal bool IsDisposed => _disposed;

        internal Texture2D Texture => _texture;

        internal Material Material => _material;

        internal UnderwaterEffect(Camera camera, Pal3ScreenEffects owner, System.Random random = null)
        {
            if (camera == null)
                throw new ArgumentNullException(nameof(camera));
            if (owner == null)
                throw new ArgumentNullException(nameof(owner));
            if (owner.gameObject != camera.gameObject)
                throw new ArgumentException("The underwater owner must belong to its camera.", nameof(owner));
            if (owner.NativeUnderwater != null)
                throw new InvalidOperationException("This camera already has an underwater presentation owner.");

            Shader shader = Resources.Load<Shader>("Shaders/Pal3Underwater");
            if (shader == null || !shader.isSupported)
                throw new InvalidOperationException("The original underwater shader is missing or unsupported.");
            Texture2D texture = null;
            Material material = null;
            try
            {
                random ??= new System.Random();
                var pixels = new Color32[TextureSize * TextureSize];
                for (int y = 0; y < TextureSize; y++)
                {
                    for (int x = 0; x < TextureSize; x++)
                    {
                        float fx = x / (float)TextureSize - .5f;
                        float fy = y / (float)TextureSize - .5f;
                        float angle = 4f * (fx + fy) * Mathf.PI;
                        float u = 48f * Mathf.Cos(angle) + random.Next(16);
                        float v = 48f * Mathf.Sin(angle) + random.Next(16);
                        int du = (int)((u + v) * .5f);
                        int dv = (int)(u - v);
                        // The generated range excludes -128. Biasing signed
                        // bytes permits affine /127 decoding after filtering.
                        pixels[y * TextureSize + x] = new Color32((byte)(du + 128), (byte)(dv + 128), 0, 255);
                    }
                }
                texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false, true)
                {
                    name = "Original underwater signed bump",
                    hideFlags = HideFlags.DontSave,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Repeat,
                };
                // Data row zero represents the original top row. This is a
                // data texture, so the shader samples its canonical UV as-is.
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                material = new Material(shader)
                {
                    name = "Original underwater",
                    hideFlags = HideFlags.DontSave,
                };
                material.SetTexture(BumpMapId, texture);
                _camera = camera;
                _owner = owner;
                _texture = texture;
                _material = material;
            }
            catch
            {
                DestroyOwned(material);
                DestroyOwned(texture);
                throw;
            }
        }

        // Pure single tick, including zero: the original first successful
        // Update changes the initial ordinary UV into the folded UV.
        internal void Advance(float deltaSeconds)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(UnderwaterEffect));
            if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            float next = Time + deltaSeconds * .4f;
            if (!float.IsFinite(next))
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            if (next > 2f)
                next -= 2f;
            Time = next;
            HasUpdated = true;
        }

        internal bool IsActiveFor(Camera camera) => !_disposed && _camera != null && camera == _camera &&
            _owner != null && ReferenceEquals(_owner.NativeUnderwater, this) && _owner.isActiveAndEnabled &&
            _owner.Distortion && _texture != null && _material != null;

        internal bool TryGetDrawData(Camera camera, out Material material, out float phase, out bool hasUpdated)
        {
            material = null;
            phase = 0f;
            hasUpdated = false;
            if (!IsActiveFor(camera))
                return false;
            material = _material;
            phase = Phase;
            hasUpdated = HasUpdated;
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_owner != null && ReferenceEquals(_owner.NativeUnderwater, this))
            {
                _owner.NativeUnderwater = null;
                _owner.Distortion = false;
            }
            DestroyOwned(_material);
            DestroyOwned(_texture);
            _material = null;
            _texture = null;
        }

        private static void DestroyOwned(UnityEngine.Object value)
        {
            if (value == null)
                return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(value);
            else
                UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
#endif
