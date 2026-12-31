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
    using Core.DataReader.Pol;
    using GameBoxBlendFlag = Core.Primitives.GameBoxBlendFlag;
    using Game.Rendering.Renderer;
    using Game.Rendering.Toon;
    using Game.Rendering.Water;
    using Game.Settings;
    using UnityEngine.Rendering.Universal;
    using UnityEngine;

    public sealed partial class ResourceModelPreview
    {
        // Battle water can use standard native materials, transparent passes or
        // an opaque painted background. Override only the water texture stage.
        private sealed class BattleWater : IDisposable
        {
            // Both games ship w00_cfg.txt with 30 frames at 50 ms each.
            // Z04A has the same sequence without the configuration file.
            private const int FrameCount = 30;
            private const int FramesPerSecond = 20;
            private static readonly int MainTexture = Shader.PropertyToID("_MainTex");
            private static readonly int MainTransform = Shader.PropertyToID("_MainTex_ST");

            private readonly MaterialPropertyBlock _properties = new();
            private readonly List<(MeshRenderer Surface, MaterialPropertyBlock Original)> _surfaces = new();
            private readonly List<ResourceEntry> _frames = new(FrameCount);
            private ModelTextures _textures;
            private int _first;
            private int _last = -1;
            private readonly Texture[] _loaded = new Texture[FrameCount];

            private static readonly int WaterTime = Shader.PropertyToID("_Pal3WaterTime");
            private static readonly int Weight = Shader.PropertyToID("_ReflectionWeight");
            private readonly List<(MeshRenderer Surface, Material[] Original, Material Pool, Waterfall Falls)> _enhanced = new();
            private readonly Plane[] _frustum = new Plane[6];
            private Transform _root;
            private bool _opaque;
            private float _waveSpeed = 1f;
            private Color _pigment;
            private double _seconds;
            private WaterReflectionRenderer _mirror;
            private WaterMaterialStyle _style;
            private UniversalAdditionalCameraData _cameraData;
            private CameraOverrideOption _depth;
            private CameraOverrideOption _color;

            internal static BattleWater Bind(PolyModelRenderer model, PolFile file, ModelTextures textures, ResourceCatalog catalog, string modelName)
            {
                foreach (var pair in model.SourceTextures)
                {
                    bool pond = pair.Key.Equals("shui.tga", StringComparison.OrdinalIgnoreCase);
                    if (!pond && !pair.Key.Equals("w0001.tga", StringComparison.OrdinalIgnoreCase) &&
                        !pair.Key.Equals("w0030.tga", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var original = (Texture)pair.Value.NativeObject;
                    if (original == null || original == Texture2D.whiteTexture)
                        continue;

                    var water = new BattleWater
                    {
                        _root = model.transform,
                        _textures = textures,
                        _pigment = WaterMaterialStyle.SamplePaletteCpu(pair.Value),
                        _opaque = file.Meshes.SelectMany(mesh => mesh.Textures).Any(t =>
                            string.Equals(t.Material.TextureFileNames.LastOrDefault(), pair.Key, StringComparison.OrdinalIgnoreCase) && t.BlendFlag == GameBoxBlendFlag.Opaque)
                    };
#if PAL3A
                    // The broad current around the Yangming Baina platform
                    // moves faster than the default lake. Keep the POL clock.
                    if (modelName.Equals("m07b.pol", StringComparison.OrdinalIgnoreCase))
                        water._waveSpeed = 2f;
#endif
                    foreach (MeshRenderer renderer in model.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (renderer.sharedMaterial.mainTexture == original)
                        {
                            var originalProperties = new MaterialPropertyBlock();
                            renderer.GetPropertyBlock(originalProperties);
                            water._surfaces.Add((renderer, originalProperties));
                        }
                    }

                    if (water._surfaces.Count == 0)
                        continue;
                    if (pond)
                        return water;

                    for (int i = 1; i <= FrameCount; i++)
                    {
                        string name = $"w00{i:00}.tga";
                        ResourceEntry frame = PreparedEnvironment.FindTexture(catalog, textures.GetTexturePath(name));
                        if (frame == null)
                            continue;

                        if (name.Equals(pair.Key, StringComparison.OrdinalIgnoreCase))
                        {
                            water._first = water._frames.Count;
                            water._loaded[water._first] = original;
                        }
                        water._frames.Add(frame);
                    }
                    return water._frames.Count > 1 ? water : null;
                }
                return null;
            }

            internal void Sample(double seconds)
            {
                _seconds = seconds;
                if (_enhanced.Count > 0)
                    return;
                int tick = (int)(seconds * FramesPerSecond);
                if (tick == _last)
                    return;
                _last = tick;

                int count = _frames.Count;
                Vector4 transform = default;
                Texture texture = null;
                if (count == 0)
                {
                    // Z28's lily pond has one tiled image. Drift its ripples
                    // gently while keeping the lightmap and lily pads fixed.
                    float t = tick / (float)FramesPerSecond;
                    transform = new Vector4(1, 1, .022f * Mathf.Sin(t * 1.15f), .015f * Mathf.Sin(t * 1.73f));
                }
                else
                {
                    // Keep the POL's starting frame. Reverse incomplete sequences
                    // at the ends so Z04 never jumps directly from 30 to 10.
                    int period = count == FrameCount ? count : (count - 1) * 2;
                    int index = (_first + tick) % period;
                    // Avoid decoding and uploading unused frames for enhanced water.
                    int frame = index < count ? index : period - index;
                    texture = _loaded[frame] ??= LoadFrame(_frames[frame]);
                }

                foreach (var (surface, _) in _surfaces)
                {
                    surface.GetPropertyBlock(_properties);
                    if (texture != null)
                        _properties.SetTexture(MainTexture, texture);
                    else
                        _properties.SetVector(MainTransform, transform);
                    surface.SetPropertyBlock(_properties);
                }
            }

            private Texture LoadFrame(ResourceEntry frame)
            {
                try
                {
                    return _textures.GetWaterFrame(frame);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException)
                {
                    // MiniLzo reports a corrupt CPK entry as an overflow. Only skip this optional frame.
                    Debug.LogWarning($"Cannot load battle water frame {frame.Path}: {ex.Message}");
                    return _loaded[_first];
                }
            }

            internal void Prepare(Camera camera, ToonLightingProfile lighting, GameSettings settings)
            {
                if (settings is not { EnhancedGraphicsActive: true, ToonWaterQuality: not WaterQuality.Off })
                {
                    if (_enhanced.Count > 0)
                    {
                        Dispose();
                        Sample(_seconds);
                    }
                    return;
                }

                _style ??= new WaterMaterialStyle();
                bool reflections = settings.ToonWaterReflection && _style.IsSupported;
                if (!reflections && _mirror != null)
                {
                    _mirror.Dispose();
                    _mirror = null;
                    foreach (var (surface, original) in _surfaces)
                    {
                        surface.SetPropertyBlock(original);
                    }
                }

                if (_enhanced.Count == 0)
                {
                    if (!_style.IsSurfaceSupported)
                        return;

                    var style = WaterSceneStyle.Resolve(default, lighting.LightColor, lighting.Night, lighting.Indoors);
                    foreach (var (surface, originalProperties) in _surfaces)
                    {
                        // Remove the frame or UV offset left by the original animation.
                        surface.SetPropertyBlock(originalProperties);
                        Material[] original = surface.sharedMaterials;
                        Bounds bounds = surface.bounds;
                        WaterLook look = style.ForSurface(WaterMaterialStyle.DefaultPalette, bounds.size.x * bounds.size.z, _opaque);
                        var pool = _style.CreateReflectionMaterial(original[0], look);
                        // Battles have no field address. Use the sequence as the local
                        // color once, including opaque backdrops with no river bed.
                        pool.SetColor("_WavePalette", Color.Lerp(look.Water, _pigment, .65f));
                        Vector4 waves = look.Waves;
                        waves.y *= _waveSpeed;
                        pool.SetVector(WaterMaterialStyle.WavesId, waves);
                        surface.sharedMaterials = new[] { pool };
                        Waterfall falls = bounds.size.y > .1f ? Waterfall.SplitCurtain(surface, pool) : null;
                        _enhanced.Add((surface, original, pool, falls));
                    }
                }

                // This camera renders offscreen, so Renderer.isVisible may reflect a
                // different view. Choose the highest visible level (M16C has two).
                GeometryUtility.CalculateFrustumPlanes(camera, _frustum);
                MeshRenderer primary = null;
                bool visible = false;
                float eyeY = camera.transform.position.y;
                foreach (var (surface, _) in _surfaces)
                {
                    Bounds bounds = surface.bounds;
                    if (!GeometryUtility.TestPlanesAABB(_frustum, bounds))
                        continue;

                    visible = true;
                    if (reflections && bounds.size.y < .4f && eyeY > bounds.center.y &&
                        (primary == null || bounds.center.y > primary.bounds.center.y))
                        primary = surface;
                }

                if (!visible)
                    return;

                if (!_opaque)
                {
                    _cameraData = camera.GetUniversalAdditionalCameraData();
                    _depth = _cameraData.requiresDepthOption;
                    _color = _cameraData.requiresColorOption;
                    _cameraData.requiresDepthOption = CameraOverrideOption.On;
                    _cameraData.requiresColorOption = CameraOverrideOption.On;
                }

                bool reflected = false;
                if (primary != null)
                {
                    // Editor repaints can advance without a player frame.
                    double now = Application.isPlaying ? Time.unscaledTimeAsDouble : Time.realtimeSinceStartupAsDouble;
                    _mirror ??= new WaterReflectionRenderer();
                    reflected = _mirror.RenderBattle(camera, _root, _style, primary.bounds.center.y, now, settings.WaterReflectionRateLimit);
                }

                foreach (var (surface, _) in _surfaces)
                {
                    surface.GetPropertyBlock(_properties);
                    _properties.SetFloat(WaterTime, (float)_seconds);
                    bool visibleMirror = reflected && surface == primary;
                    _properties.SetFloat(Weight, visibleMirror ? 1f : 0f);
                    if (visibleMirror)
                        _mirror.BindMirror(_properties);
                    surface.SetPropertyBlock(_properties);
                }
            }

            internal void ResetCameraHistory() => _mirror?.InvalidateBattleMirror();

            internal void RestoreCamera()
            {
                if (_cameraData == null)
                    return;
                _cameraData.requiresDepthOption = _depth;
                _cameraData.requiresColorOption = _color;
                _cameraData = null;
            }

            public void Dispose()
            {
                RestoreCamera();
                foreach (var (surface, original, pool, falls) in _enhanced)
                {
                    falls?.Dispose();
                    if (surface != null)
                        surface.sharedMaterials = original;
                    var material = pool;
                    WaterMaterialStyle.DestroyMaterial(ref material);
                }
                _enhanced.Clear();
                // The ordinary animation can also override the main texture or UV
                // transform. Never leave a retired frame on a reusable field.
                foreach (var (surface, original) in _surfaces)
                {
                    if (surface != null)
                        surface.SetPropertyBlock(original);
                }
                _mirror?.Dispose();
                _mirror = null;
                _style?.Dispose();
                _style = null;
                _last = -1;
            }
        }
    }
}
