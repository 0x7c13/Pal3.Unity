// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect.Runtime
{
    using System;
    using System.Collections.Generic;
    using Rendering.Native;
    using Settings;
    using UnityEngine;
    using UnityEngine.Rendering;

    // The order is shared with Pal3ModernEffect.shader. Each quad carries its own
    // brush and animation phase so translucent and luminous strokes can interleave.
    internal enum ModernBrush
    {
        Solid,
        // Uniform emission for the filled faces of a blade, never a sprite.
        Glow,
        Spark,
        Ribbon,
        Smoke,
        Flame,
        Mist,
        Silk,
        Fissure,
        Seal,
        Mineral
    }

    internal sealed class ModernCanvas : IDisposable
    {
        private readonly GameObject _root;
        private readonly Mesh _mesh;
        private readonly MeshRenderer _renderer;

        // Mesh upload copies the data. Sequential casts can share a single
        // spare set of value buffers, even when their meshes coexist. A
        // nested Begin rents a distinct set until the outer End returns.
        private sealed class Geometry
        {
            public readonly List<Vector3> Points = new();

            public readonly List<Vector4> Uv = new();

            public readonly List<Color> Colors = new();

            public readonly List<int> Indices = new();
        }

        private static Geometry _spare;

        private Geometry _geometry;

        private int _lastCount;

        private static readonly int WorldLightLayers = LayerMask.GetMask("Default", "VFX");

        private Light _light;
        private int _cameraMask;
        private readonly EffectQuality _quality;
        private float _energy;

        internal Vector3 Right
        {
            get; private set;
        }

        internal Vector3 Up
        {
            get; private set;
        }

        internal Vector3 Forward
        {
            get; private set;
        }

        internal Vector3[] Targets { get; set; } = Array.Empty<Vector3>();

        private float _opacity = 1f;

        internal float Opacity
        {
            get => _opacity * (_quality == EffectQuality.ReducedFlash ? .53f : 1f);
            set => _opacity = Mathf.Clamp01(value);
        }

        internal void SetOrigin(Vector3 position) => _root.transform.localPosition = position;

        internal int DetailCount(int full) => _quality switch
        {
            EffectQuality.Low => (full + 2) / 3,
            EffectQuality.Medium => (full + 1) / 2,
            _ => full
        };

        internal int Count => _geometry == null ? _lastCount : _geometry.Points.Count / 4;

        internal bool DrawsMist => _quality != EffectQuality.Low;

        internal ModernCanvas(GameObject parent, Material material, float scale, bool battle, bool aboveLineup = false,
            EffectQuality? quality = null)
        {
            _quality = quality ?? ModernEffects.Quality;
            _root = new GameObject("Spirit strokes") { hideFlags = HideFlags.DontSave, layer = parent.layer };
            _root.transform.SetParent(parent.transform, false);
            _root.transform.localScale = Vector3.one * scale;
            _mesh = new Mesh { name = "Spirit strokes", hideFlags = HideFlags.DontSave };
            _mesh.MarkDynamic();
            _root.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = _root.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = material;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.lightProbeUsage = LightProbeUsage.Off;
            _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            if (battle)
            {
                // The stone faces use transparent blending and do not write depth.
                // Share the floor glyph's order: the brush queue (+4) then draws
                // the mountain over the glyph instead of projecting it onto rock.
                _renderer.sortingOrder = aboveLineup ? GameBoxBattleRenderOrder.FiveSpiritLineup : GameBoxBattleRenderOrder.DirectEffects;
            }
        }

        internal void Begin(Camera camera)
        {
            _energy = 0;
            _cameraMask = camera ? camera.cullingMask : ~0;
            if (_geometry == null)
            {
                _geometry = _spare ?? new Geometry();
                _spare = null;
            }
            _geometry.Points.Clear();
            _geometry.Uv.Clear();
            _geometry.Colors.Clear();
            // SceneRotateWorld changes the view matrix without moving the camera transform.
            // Unity camera space looks along -Z.
            Quaternion local = Quaternion.Inverse(_root.transform.rotation);
            Matrix4x4 view = camera ? camera.cameraToWorldMatrix : Matrix4x4.identity;
            Right = local * (Vector3)view.GetColumn(0);
            Up = local * (Vector3)view.GetColumn(1);
            Forward = local * (camera ? -(Vector3)view.GetColumn(2) : Vector3.forward);
        }

        internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color ca, Color cb, Color cc, Color cd, ModernBrush brush, float phase = 0f)
        {
            // Trim low-energy detail by brush and size instead of by call
            // order. This keeps fast-moving highlights stable across frames.
            if (_quality == EffectQuality.Low && brush is ModernBrush.Mist or ModernBrush.Smoke)
                return;
            if (brush == ModernBrush.Smoke && _quality == EffectQuality.Medium && ca.a < .32f && cb.a < .32f && cc.a < .32f && cd.a < .32f)
                return;
            if (brush == ModernBrush.Spark && _quality is EffectQuality.Low or EffectQuality.Medium or EffectQuality.High)
            {
                float limit = _quality == EffectQuality.Low ? .13f : _quality == EffectQuality.Medium ? .067f : .025f;
                if ((c - a).sqrMagnitude < limit * limit)
                    return;
            }
            var buffer = _geometry;
            int n = buffer.Points.Count;
            float opacity = Opacity;
            if (opacity <= 0 || n >= 65532 || ca.a <= 0 && cb.a <= 0 && cc.a <= 0 && cd.a <= 0)
                return;
            buffer.Points.Add(a);
            buffer.Points.Add(b);
            buffer.Points.Add(c);
            buffer.Points.Add(d);
            if (opacity < 1f)
            {
                ca.a *= opacity;
                cb.a *= opacity;
                cc.a *= opacity;
                cd.a *= opacity;
            }
            buffer.Colors.Add(ca);
            buffer.Colors.Add(cb);
            buffer.Colors.Add(cc);
            buffer.Colors.Add(cd);
            buffer.Uv.Add(new Vector4(0, 0, (int)brush, phase));
            buffer.Uv.Add(new Vector4(1, 0, (int)brush, phase));
            buffer.Uv.Add(new Vector4(1, 1, (int)brush, phase));
            buffer.Uv.Add(new Vector4(0, 1, (int)brush, phase));
            if (n / 4 * 6 == buffer.Indices.Count)
            {
                buffer.Indices.Add(n);
                buffer.Indices.Add(n + 1);
                buffer.Indices.Add(n + 2);
                buffer.Indices.Add(n);
                buffer.Indices.Add(n + 2);
                buffer.Indices.Add(n + 3);
            }
        }

        internal void Light(Vector3 position, Color color, float intensity, float range)
        {
            if (_quality is EffectQuality.Low or EffectQuality.ReducedFlash)
                return;
            intensity = Mathf.Clamp01(intensity * Opacity);
            if (intensity <= _energy || range <= 0f)
                return;
            _energy = intensity;
            if (!_light)
            {
                var source = new GameObject("Spell light") { hideFlags = HideFlags.DontSave, layer = _root.layer };
                source.transform.SetParent(_root.transform, false);
                _light = source.AddComponent<Light>();
                _light.enabled = false;
                _light.type = LightType.Point;
                _light.shadows = LightShadows.None;
            }
            _light.transform.localPosition = position;
            _light.color = color;
            float scale = Mathf.Abs(_root.transform.lossyScale.x);
            _light.range = range * scale;
            _light.intensity = Mathf.Min(45f, intensity * scale * scale * 1.25f);
        }

        internal void End()
        {
            if (_geometry == null)
                return;

            if (_light)
            {
                // A preview temporarily moves the effect to its own camera layer.
                // Recompute on reuse, including switches between direct and isolated draws.
                if (_energy > 0)
                    _light.cullingMask = _cameraMask & (WorldLightLayers | (1 << _root.layer));
                _light.enabled = _energy > 0;
            }
            _lastCount = Count;
            _renderer.enabled = _lastCount > 0;
            if (_lastCount > 0)
            {
                var buffer = _geometry;
                bool resize = _mesh.vertexCount != buffer.Points.Count;
                if (resize)
                    _mesh.Clear();
                _mesh.SetVertices(buffer.Points, 0, buffer.Points.Count, MeshUpdateFlags.DontRecalculateBounds);
                _mesh.SetUVs(0, buffer.Uv);
                _mesh.SetColors(buffer.Colors);
                if (resize)
                    _mesh.SetTriangles(buffer.Indices, 0, _lastCount * 6, 0, false);
                _mesh.RecalculateBounds();
            }
            ReturnGeometry();
        }

        private void ReturnGeometry()
        {
            if (_geometry == null)
                return;
            if (_spare == null || _geometry.Points.Capacity > _spare.Points.Capacity)
                _spare = _geometry;
            _geometry = null;
        }

        public void Dispose()
        {
            ReturnGeometry();
            if (_root)
                _root.SetActive(false);
            EffectResources.Destroy(_root);
            EffectResources.Destroy(_mesh);
        }
    }
}
