// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.Rendering;

    // Resample only the selected opaque surfaces. Original materials, texture caches,
    // character models, painted signs and light maps must remain untouched.
    internal sealed partial class SceneDetailTextures : MonoBehaviour
    {
        internal const string SurfaceShader = "SceneSurfaceDetail";
        internal const string SurfaceShaderName = "Hidden/Pal3/" + SurfaceShader;

        private readonly Dictionary<Texture, (RenderTexture Detail, float Style)> _targets = new();
        private readonly List<(MeshFilter Filter, Mesh Source, Mesh Revised)> _trim = new();
        private Material _filter;
        private SceneFinishes.Cache _finishes;

        internal int Count => _targets.Count + _reliefCount;

        internal void Prepare(SceneDetailLayer owner, PolyModelRenderer model, SceneDetailProfile profile, byte[] relief, Core.DataReader.Pol.PolFile pol, SceneAppearance render = null)
        {
            var styles = new Dictionary<Texture, float>();
            foreach (var pair in model.SourceTextures)
            {
                int style = profile.SurfaceFor(pair.Key).style;
                if (style > 0 && pair.Value?.NativeObject is Texture texture)
                {
                    styles[texture] = style;
                }
            }
            Shelter volume = null;
            if (profile.structuralDetail)
            {
                volume = Shelter.Prepare(owner, model, pol, profile, styles);
            }
            if (styles.Count == 0)
            {
                return;
            }
            Shader landscape = null;
            var materials = new Dictionary<Material, Material>();
            var resampled = new Dictionary<Material, Material>();
            bool fieldNeeded = System.Array.Exists(profile.surfaces, s => s.style is -1 or 8 or 9);
            Texture2D grain = null;
            Texture2D shade = null;
            Texture2D seams = null;
            Vector4 projection = default;
            float heightStep = .5f;
            var joinery = profile.joinery?.ForModel(model);
            foreach (var target in owner.Sources(model))
            {
                if (target.shadowCastingMode == ShadowCastingMode.ShadowsOnly || owner.Replaced(target) ||
                    target.sharedMaterial == null || target.sharedMaterial.shader.name != "Pal3/ToonOpaque" ||
                    target.sharedMaterial.GetFloat("_UnlitBackground") > .5f ||
                    target.sharedMaterial.mainTexture is not Texture source || !styles.TryGetValue(source, out var style))
                {
                    continue;
                }
                if (style >= 5 && relief != null && relief.Length == 512 * 512 * 4)
                {
                    var original = target.sharedMaterial;
                    if (!materials.TryGetValue(original, out var revised))
                    {
                        if (grain == null)
                        {
                            grain = owner.Own(new Texture2D(512, 512, TextureFormat.RGBA32, true, true));
                            grain.SetPixelData(relief, 0);
                            grain.filterMode = FilterMode.Trilinear;
                            grain.Apply(true, true);
                        }
                        if (landscape == null)
                        {
                            revised = owner.CreateMaterial(SurfaceShader);
                            landscape = revised.shader;
                        }
                        else
                        {
                            revised = owner.Own(new Material(landscape));
                        }
                        revised.CopyMatchingPropertiesFromMaterial(original);
                        revised.SetFloat("_Habitat", style);
                        revised.SetVector("_DetailStrength", new Vector4(render?.Grain ?? 1, render?.Relief ?? 1, 0, 0));
                        revised.SetTexture("_Pattern", grain);
                        volume?.Bind(revised);
                        if (style == 12)
                        {
                            revised.EnableKeyword("PAL3_MASONRY");
                        }
                        else if (fieldNeeded)
                        {
                            shade ??= ContactField(owner, pol, profile, out seams, out projection, out heightStep);
                            revised.SetTexture("_Contact", shade);
                            revised.SetTexture("_Margins", seams);
                            revised.SetVector("_ContactGrid", projection);
                            revised.SetFloat("_ContactStep", heightStep);
                        }
                        else
                        {
                            revised.EnableKeyword("PAL3_DRY_GROUND");
                        }
                        materials.Add(original, revised);
                        _reliefCount++;
                    }
                    _surfaceBindings.Add((target, original, revised));
                    if (style == 12)
                    {
                        joinery?.Scan(target, source);
                    }
                    continue;
                }
                if (!_targets.TryGetValue(source, out var surface))
                {
                    _filter ??= owner.CreateMaterial("Surface");
                    int zoom = Mathf.Clamp(1024 / Mathf.Max(source.width, source.height), 1, 4);
                    var detail = owner.Own(new RenderTexture(source.width * zoom, source.height * zoom, 0, RenderTextureFormat.ARGB32)
                    {
                        wrapMode = source.wrapMode,
                        useMipMap = true,
                        filterMode = FilterMode.Trilinear,
                        anisoLevel = 4
                    });
                    surface = (detail, style);
                    _targets.Add(source, surface);
                    Render(source, detail, style);
                }
                // Plane fog and other scene effects own renderer property blocks.
                // Swap shared materials on both paths so late writes survive a toggle.
                var basic = target.sharedMaterial;
                if (!resampled.TryGetValue(basic, out var replacement))
                {
                    replacement = owner.Own(new Material(basic));
                    replacement.SetTexture("_MainTex", surface.Detail);
                    resampled.Add(basic, replacement);
                }
                _surfaceBindings.Add((target, basic, replacement));
            }
            joinery?.Bake(owner, _trim);
            _finishes = profile.finishes?.Bake(owner, model, materials.Values);
        }

        private void Render(Texture source, RenderTexture detail, float style)
        {
            _filter.SetFloat("_Style", style);
            var previous = RenderTexture.active;
            try
            {
                if (!detail.IsCreated() && !detail.Create())
                {
                    throw new System.InvalidOperationException("创建场景增强纹理失败");
                }
                Graphics.Blit(source, detail, _filter);
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        private void RestoreLostTextures()
        {
            _finishes?.Restore();
            foreach (var pair in _targets)
            {
                var (detail, style) = pair.Value;
                if (!detail.IsCreated() && pair.Key != null)
                {
                    Render(pair.Key, detail, style);
                }
            }
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused && isActiveAndEnabled)
            {
                RestoreLostTextures();
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused && isActiveAndEnabled)
            {
                RestoreLostTextures();
            }
        }

        private void OnEnable()
        {
            RestoreLostTextures();
            foreach (var (filter, original, revised) in _trim)
            {
                if (filter != null && filter.sharedMesh == original)
                {
                    filter.sharedMesh = revised;
                }
            }
            foreach (var binding in _surfaceBindings)
            {
                if (binding.renderer != null && binding.renderer.sharedMaterial == binding.original)
                {
                    binding.renderer.sharedMaterial = binding.detailed;
                }
            }
        }

        private void OnDisable()
        {
            foreach (var (filter, original, revised) in _trim)
            {
                if (filter != null && filter.sharedMesh == revised)
                {
                    filter.sharedMesh = original;
                }
            }
            foreach (var binding in _surfaceBindings)
            {
                if (binding.renderer != null && binding.renderer.sharedMaterial == binding.detailed)
                {
                    binding.renderer.sharedMaterial = binding.original;
                }
            }
        }
    }
}
