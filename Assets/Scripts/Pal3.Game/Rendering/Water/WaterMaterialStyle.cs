// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using System;
    using System.Collections.Generic;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using UnityEngine;

    /// <summary>
    /// Resolves water shaders, samples pigment palettes on CPU without GPU readback,
    /// and synchronizes reflection material properties with the original ToonWater material.
    /// </summary>
    internal sealed class WaterMaterialStyle : IDisposable
    {
        internal const string ReflectionShaderResourceName = "Pal3ToonWaterReflection";
        internal const string ReflectionShaderName = "Pal3/ToonWaterReflection";
        internal const string ProxyShaderResourceName = "Pal3WaterReflectionProxy";
        internal const string ProxyShaderName = "Hidden/Pal3WaterReflectionProxy";

        internal static readonly Color DefaultPalette = new(0f, 0.45f, 0.4f, 1f);

        private static readonly int WaterSkyId = Shader.PropertyToID("_WaterSky");
        private static readonly int BowId = Shader.PropertyToID("_WaterBow");
        private static readonly int DepthWriteId = Shader.PropertyToID("_WaterZWrite");
        internal static readonly int WavesId = Shader.PropertyToID("_WaterWaves");
        private static readonly int EffectsId = Shader.PropertyToID("_WaterEffects");
        private static readonly int WavePaletteId = Shader.PropertyToID("_WavePalette");
        private static readonly int ReflectionWeightId = Shader.PropertyToID("_ReflectionWeight");
        private static readonly int ShadowTexId = Shader.PropertyToID("_ShadowTex");
        private static readonly int HasShadowTexId = Shader.PropertyToID("_HasShadowTex");
        private static readonly int LightmapScaleId = Shader.PropertyToID("_LightmapScale");
        private static readonly int AlphaId = Shader.PropertyToID("_Alpha");
        private static readonly int ReceiveShadowsId = Shader.PropertyToID("_ReceiveShadows");
        private static readonly int TintColorId = Shader.PropertyToID("_TintColor");

        private const int PaletteSampleGridSize = 8;

        private readonly Dictionary<ITexture2D, Color> _paletteCache = new();
        private Shader _reflectionShader;
        private Shader _proxyShader;
        private bool _shadersResolved;

        internal Shader ReflectionShader
        {
            get
            {
                EnsureShadersLoaded();
                return _reflectionShader;
            }
        }

        internal Shader ProxyShader
        {
            get
            {
                EnsureShadersLoaded();
                return _proxyShader;
            }
        }

        internal bool IsSupported
        {
            get
            {
                EnsureShadersLoaded();
                return _reflectionShader != null && _reflectionShader.isSupported &&
                    _proxyShader != null && _proxyShader.isSupported;
            }
        }

        private void EnsureShadersLoaded()
        {
            if (_shadersResolved)
            {
                return;
            }

            _shadersResolved = true;
            _reflectionShader = Resources.Load<Shader>(ReflectionShaderResourceName) ?? Shader.Find(ReflectionShaderName);
            _proxyShader = Resources.Load<Shader>(ProxyShaderResourceName) ?? Shader.Find(ProxyShaderName);
        }

        internal Color ResolvePalette(ITexture2D sourceTexture)
        {
            if (sourceTexture == null || sourceTexture.IsNativeObjectDisposed)
            {
                return DefaultPalette;
            }

            if (_paletteCache.TryGetValue(sourceTexture, out Color cached))
            {
                return cached;
            }

            Color sampled = SamplePaletteCpu(sourceTexture);
            _paletteCache[sourceTexture] = sampled;
            return sampled;
        }

        internal static Color SamplePaletteCpu(ITexture2D sourceTexture)
        {
            if (sourceTexture == null || sourceTexture.IsNativeObjectDisposed)
            {
                return DefaultPalette;
            }

            int width = sourceTexture.Width;
            int height = sourceTexture.Height;
            if (width <= 0 || height <= 0)
            {
                return DefaultPalette;
            }

            try
            {
                float r = 0f;
                float g = 0f;
                float b = 0f;
                int count = 0;

                for (int gy = 0; gy < PaletteSampleGridSize; gy++)
                {
                    int py = Math.Clamp((int)((gy + 0.5f) * height / PaletteSampleGridSize), 0, height - 1);
                    for (int gx = 0; gx < PaletteSampleGridSize; gx++)
                    {
                        int px = Math.Clamp((int)((gx + 0.5f) * width / PaletteSampleGridSize), 0, width - 1);
                        var pixel = sourceTexture.GetPixel(px, py);
                        r += pixel.r;
                        g += pixel.g;
                        b += pixel.b;
                        count++;
                    }
                }

                if (count <= 0)
                {
                    return DefaultPalette;
                }

                float inv = 1f / count;
                return new Color(Mathf.Clamp01(r * inv), Mathf.Clamp01(g * inv), Mathf.Clamp01(b * inv), 1f);
            }
            catch (Exception)
            {
                // GPU-only textures without a CPU pixel reader fall back cleanly without ReadPixels.
                return DefaultPalette;
            }
        }

        internal Material CreateReflectionMaterial(Material originalMaterial, in WaterLook look)
        {
            if (originalMaterial == null || !IsSupported)
            {
                return null;
            }

            var material = new Material(_reflectionShader)
            {
                name = originalMaterial.name + " (Lightweight Water)",
                hideFlags = HideFlags.DontSave,
            };
            if (look.Opaque)
            {
                // Keep the original occlusion contract without reading the opaque color or depth buffers.
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry + 20;
                material.SetFloat(DepthWriteId, 1f);
                string keyword = look.Bow == Vector4.zero ? "PAL3_SOLID_WATER" : "PAL3_SHIP_WATER";
                material.EnableKeyword(look.Sailing ? "PAL3_SAILING_WATER" : keyword);
            }
            SyncProperties(material, originalMaterial, look.Water, 0f);
            material.SetColor(WaterSkyId, look.Sky);
            material.SetVector(WavesId, look.Waves);
            material.SetVector(EffectsId, look.Effects);
            material.SetVector(BowId, look.Bow);
            return material;
        }

        internal static void SyncProperties(Material target, Material source, Color palette, float reflectionWeight)
        {
            if (target == null || source == null)
            {
                return;
            }

            if (source.HasProperty(ShadowTexId))
            {
                target.SetTexture(ShadowTexId, source.GetTexture(ShadowTexId));
                target.SetTextureScale(ShadowTexId, source.GetTextureScale(ShadowTexId));
                target.SetTextureOffset(ShadowTexId, source.GetTextureOffset(ShadowTexId));
            }
            else
            {
                target.SetTexture(ShadowTexId, null);
            }
            target.SetFloat(HasShadowTexId, source.HasProperty(HasShadowTexId) ? source.GetFloat(HasShadowTexId) : 0f);
            target.SetFloat(LightmapScaleId, source.HasProperty(LightmapScaleId) ? source.GetFloat(LightmapScaleId) : 1.428571f);
            target.SetFloat(AlphaId, source.HasProperty(AlphaId) ? source.GetFloat(AlphaId) : 0.5f);
            target.SetFloat(ReceiveShadowsId, source.HasProperty(ReceiveShadowsId) ? source.GetFloat(ReceiveShadowsId) : 1f);
            target.SetColor(TintColorId, source.HasProperty(TintColorId) ? source.GetColor(TintColorId) : Color.white);
            target.SetColor(WavePaletteId, palette);
            target.SetFloat(ReflectionWeightId, Mathf.Clamp01(reflectionWeight));
        }

        internal static bool HasAlphaProperty(Material material) => material != null && material.HasProperty(AlphaId);

        internal static bool HasReceiveShadowsProperty(Material material) => material != null && material.HasProperty(ReceiveShadowsId);

        internal static void SyncDynamicProperties(
            Material target,
            Material source,
            bool sourceHasAlpha,
            bool sourceHasReceiveShadows,
            float reflectionWeight,
            ref float appliedWeight,
            ref float appliedAlpha,
            ref float appliedReceiveShadows)
        {
            if (target == null)
            {
                return;
            }

            if (source != null)
            {
                if (sourceHasAlpha)
                {
                    float alpha = source.GetFloat(AlphaId);
                    if (alpha != appliedAlpha)
                    {
                        target.SetFloat(AlphaId, alpha);
                        appliedAlpha = alpha;
                    }
                }

                if (sourceHasReceiveShadows)
                {
                    float receiveShadows = source.GetFloat(ReceiveShadowsId);
                    if (receiveShadows != appliedReceiveShadows)
                    {
                        target.SetFloat(ReceiveShadowsId, receiveShadows);
                        appliedReceiveShadows = receiveShadows;
                    }
                }
            }

            float clampedWeight = Mathf.Clamp01(reflectionWeight);
            if (clampedWeight != appliedWeight)
            {
                target.SetFloat(ReflectionWeightId, clampedWeight);
                appliedWeight = clampedWeight;
            }
        }

        internal static void DestroyMaterial(ref Material material)
        {
            if (material != null)
            {
                material.Destroy();
                material = null;
            }
        }

        internal void ClearPaletteCache()
        {
            _paletteCache.Clear();
        }

        public void Dispose()
        {
            _paletteCache.Clear();
        }
    }
}
