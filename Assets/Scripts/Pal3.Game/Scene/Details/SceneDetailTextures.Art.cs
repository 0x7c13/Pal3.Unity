// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.Rendering;

    public sealed partial class SceneDetailLayer
    {
        // Leaf tips and instanced canopies have no MeshRenderer. All Grove materials,
        // including those draws, are private to this layer.
        internal IEnumerable<Material> GroveMaterials()
        {
            for (int i = _resources.Count - 1; i >= 0; i--)
            {
                if (_resources[i] is Material material && material.shader.name == "Pal3/Scene Grove")
                {
                    yield return material;
                }
            }
        }
    }

    internal sealed partial class SceneDetailTextures
    {
        private const int ArtSize = 256;
        private const int ArtLayers = 12;
        private const int ArtSliceBytes = ArtSize * ArtSize * 4;
        private const int Wood = 7;
        private const int Foliage = 10;
        private const int Bamboo = 11;

        private static Texture2DArray UploadArt(SceneDetailLayer owner, byte[] atlas)
        {
            var texture = owner.Own(new Texture2DArray(ArtSize, ArtSize, ArtLayers, TextureFormat.RGBA32, true, true)
            {
                name = "Scene Surface Art",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 2
            });
            for (int layer = 0; layer < ArtLayers; layer++)
            {
                texture.SetPixelData(atlas, 0, layer, layer * ArtSliceBytes);
            }
            texture.Apply(true, true);
            return texture;
        }

        internal static bool SupportsArt =>
            SystemInfo.supports2DArrayTextures && SystemInfo.maxTextureArraySlices >= ArtLayers &&
            SystemInfo.SupportsTextureFormat(TextureFormat.RGBA32) && SystemInfo.graphicsShaderLevel >= 35;

        internal void PrepareArt(SceneDetailLayer owner, PolyModelRenderer model, byte[] atlas, Dictionary<string, int> kinds)
        {
            if (atlas == null || atlas.Length != ArtLayers * ArtSliceBytes || !SupportsArt)
            {
                return;
            }

            var sources = new Dictionary<Texture, int>();
            if (kinds != null && kinds.Count > 0)
            {
                foreach (var pair in model.SourceTextures)
                {
                    if (kinds.TryGetValue(pair.Key, out int kind) && kind >= 0 && kind < ArtLayers &&
                        pair.Value?.NativeObject is Texture source)
                    {
                        sources[source] = kind;
                    }
                }
            }

            Texture2DArray texture = null;
            void Bind(Material material, int kind, bool keyword)
            {
                texture ??= UploadArt(owner, atlas);
                material.SetTexture("_ArtAtlas", texture);
                material.SetFloat("_ArtKind", kind);
                if (keyword)
                {
                    material.EnableKeyword("PAL3_SURFACE_ART");
                }
            }

            foreach (var grove in owner.GroveMaterials())
            {
                if (!grove.HasProperty("_ArtAtlas"))
                {
                    continue;
                }
                int kind = Foliage;
                if (grove.GetTexture("_Sprays") is Texture sprays && sources.TryGetValue(sprays, out int mapped))
                {
                    kind = mapped == Bamboo ? Bamboo : Foliage;
                }
                else if (grove.IsKeywordEnabled("PAL3_CANOPY") && grove.GetFloat("_LeafShade") == 0)
                {
                    kind = Wood;
                }
                Bind(grove, kind, true);
            }
            if (sources.Count == 0)
            {
                return;
            }

            BindSurfaces(owner, model, sources, Bind);
        }

        private void BindSurfaces(SceneDetailLayer owner, PolyModelRenderer model, Dictionary<Texture, int> sources,
            System.Action<Material, int, bool> bind)
        {
            var opaque = Resources.Load<Shader>("SceneDetails/ArtOpaque");
            bool supported = opaque != null && opaque.isSupported;

            // Prepare already owns these copies. Keep its generated textures, relief
            // and finishes, and reuse the same enable/disable pair for every renderer.
            var prepared = new HashSet<Material>();
            foreach (var (_, original, detailed) in _surfaceBindings)
            {
                if (!prepared.Add(original) || !sources.TryGetValue(original.mainTexture, out int kind))
                {
                    continue;
                }
                if (detailed.shader.name == SurfaceShaderName && detailed.HasProperty("_ArtAtlas"))
                {
                    bind(detailed, kind, true);
                }
                else if (supported && (detailed.shader.name == "Pal3/ToonOpaque" || detailed.shader == opaque))
                {
                    if (detailed.shader != opaque)
                    {
                        detailed.shader = opaque;
                    }
                    bind(detailed, kind, false);
                }
            }
            if (!supported)
            {
                return;
            }

            var copies = new Dictionary<Material, Material>();
            foreach (var target in owner.Sources(model))
            {
                var original = target.sharedMaterial;
                if (original == null || prepared.Contains(original) || owner.Replaced(target) ||
                    target.shadowCastingMode == ShadowCastingMode.ShadowsOnly || original.shader.name != "Pal3/ToonOpaque" ||
                    original.GetFloat("_UnlitBackground") > .5f || original.GetFloat("_IsCharacter") > .5f ||
                    original.mainTexture is not Texture source || !sources.TryGetValue(source, out int kind))
                {
                    continue;
                }
                if (!copies.TryGetValue(original, out var detailed))
                {
                    detailed = owner.Own(new Material(original) { shader = opaque });
                    bind(detailed, kind, false);
                    copies.Add(original, detailed);
                    _reliefCount++;
                }
                _surfaceBindings.Add((target, original, detailed));
            }
        }
    }
}
