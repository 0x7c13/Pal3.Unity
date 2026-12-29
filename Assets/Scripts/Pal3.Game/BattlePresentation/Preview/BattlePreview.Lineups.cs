// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using Battle;
    using Battle.Presentation;
    using Game.Effect.Runtime;
    using Game.Rendering.Native;
    using UnityEngine;
    using UnityEngine.Rendering;
    using Object = UnityEngine.Object;

    public sealed partial class BattlePreview
    {
        private sealed class LineupView
        {
            public GameObject Object;
            public Mesh Mesh;
            public Material Material;
            public MeshRenderer Renderer;
            public int SceneElement;
            public readonly List<Color32> Colors = new();
        }

        private readonly Dictionary<(BattleSide Side, bool Center), LineupView> _lineups = new();

        private readonly List<BattleLineupFrame> _lineupFrames = new();
        private readonly List<BattleLineupTiming> _lineupTimings = new();
        private readonly List<Vector3> _lineupVertices = new();
        private readonly List<Vector2> _lineupUv = new();
        private readonly List<int> _lineupIndices = new();
        private IReadOnlyList<BattleLineupFrame> _lineupSnapshot;

        // Only inspection needs an immutable point in time.
        public IReadOnlyList<BattleLineupFrame> LineupFrames => _lineupSnapshot ??= Array.AsReadOnly(_lineupFrames.ToArray());

        private LineupView Lineup(BattleSide side, bool center)
        {
            var key = (side, center);
            if (_lineups.TryGetValue(key, out LineupView view))
                return view;
            view = new LineupView { Object = View.CreateObject("Original " + side + (center ? " lineup center" : " five-spirit lineup")) };
            try
            {
                Shader shader = Shader.Find("Pal3/Effect") ?? throw new InvalidOperationException("The original effect shader is missing.");
                var lineup = center ? _data.LineupCenter : _data.Lineup;
                view.Material = new Material(shader)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    mainTexture = lineup.Texture ?? View.GetTexture(lineup.Path)
                };
                view.Material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                view.Material.SetInt("_DstBlend", (int)BlendMode.One);
                view.Material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                view.Material.SetInt("_Cull", (int)CullMode.Off);
                view.Mesh = new Mesh { name = view.Object.name, hideFlags = HideFlags.HideAndDontSave };
                view.Mesh.MarkDynamic();
                view.Object.AddComponent<MeshFilter>().sharedMesh = view.Mesh;
                var renderer = view.Object.AddComponent<MeshRenderer>();
                view.Renderer = renderer;
                renderer.sharedMaterial = view.Material;
                renderer.sortingOrder = GameBoxBattleRenderOrder.FiveSpiritLineup; // Native RenderLineup follows effects and sparks, before Trail.End.
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                _lineups.Add(key, view);
                return view;
            }
            catch
            {
                ReleaseLineup(view);
                throw;
            }
        }

        private void ApplyLineups(BattleSession battle)
        {
            BattleLineupProjection.CopyFrames(battle, _lineupFrames, _lineupTimings);
            _lineupSnapshot = null;
            bool modern = ModernEffects.Enabled;
            UpdateLineup(BattleSide.Ally, false, battle.SceneElement, modern);
            UpdateLineup(BattleSide.Ally, true, battle.SceneElement, modern);
            UpdateLineup(BattleSide.Enemy, false, battle.SceneElement, modern);
        }

        private void UpdateLineup(BattleSide side, bool center, int sceneElement, bool modern)
        {
            int layers = 0;
            float total = 0;
            foreach (var frame in _lineupFrames)
            {
                if (frame.Side != side || frame.Alpha == 0)
                    continue;
                layers++;
                total += frame.Alpha / 255f;
            }
            if (layers == 0)
            {
                if (_lineups.TryGetValue((side, center), out LineupView hidden) && hidden.Renderer.enabled)
                    hidden.Renderer.enabled = false;
                return;
            }

            // Geometry changes only when layers appear/disappear or the
            // formation rotates. A normal fade only updates vertex colors.
            LineupView view = Lineup(side, center);
            bool rebuild = view.Colors.Count != layers * 4 || view.SceneElement != sceneElement;
            if (rebuild)
                RebuildLineup(view, side, center, sceneElement, layers);

            // Cap overlapping opening and casting layers together.
            const float LineupOpacity = .48f;
            float gain = modern ? LineupOpacity / Mathf.Max(1f, total) : 1f;
            uint rgb = center ? BattleLineupProjection.CenterColor(sceneElement) : 0xffffffu;
            bool dirty = rebuild;
            int offset = 0;
            foreach (var frame in _lineupFrames)
            {
                if (frame.Side != side || frame.Alpha == 0)
                    continue;
                byte alpha = (byte)Mathf.RoundToInt(frame.Alpha * gain);
                if (rebuild || view.Colors[offset].a != alpha)
                {
                    var color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, alpha);
                    for (int corner = 0; corner < 4; corner++)
                        view.Colors[offset + corner] = color;
                    dirty = true;
                }
                offset += 4;
            }
            if (dirty)
                view.Mesh.SetColors(view.Colors);
            if (!view.Renderer.enabled)
                view.Renderer.enabled = true;
        }

        private void RebuildLineup(LineupView view, BattleSide side, bool center, int sceneElement, int layers)
        {
            view.SceneElement = sceneElement;
            view.Colors.Clear();
            _lineupVertices.Clear();
            _lineupUv.Clear();
            _lineupIndices.Clear();
            var config = side == BattleSide.Ally ? _data.Layout.AllyFormationConfig : _data.Layout.EnemyFormationConfig;
            var origin = new BattleMovementPoint(config.CenterGameBoxPosition.X, config.CenterGameBoxPosition.Y, config.CenterGameBoxPosition.Z);
            float roll = side == BattleSide.Ally ? BattleLineupProjection.AllyRoll(config.RollRadians, sceneElement) : config.RollRadians;
            for (int layer = 0; layer < layers; layer++)
            {
                int offset = _lineupVertices.Count;
                for (int corner = 0; corner < 4; corner++)
                {
                    _lineupVertices.Add(BattleAnimationCatalog.UnityPosition(BattleLineupProjection.Corner(origin, config.GameBoxRadius, roll, corner, center)));
                    view.Colors.Add(default);
                }
                _lineupUv.Add(Vector2.zero);
                _lineupUv.Add(Vector2.right);
                _lineupUv.Add(Vector2.one);
                _lineupUv.Add(Vector2.up);
                _lineupIndices.Add(offset);
                _lineupIndices.Add(offset + 3);
                _lineupIndices.Add(offset + 1);
                _lineupIndices.Add(offset + 3);
                _lineupIndices.Add(offset + 2);
                _lineupIndices.Add(offset + 1);
            }
            view.Mesh.Clear();
            view.Mesh.SetVertices(_lineupVertices);
            view.Mesh.SetUVs(0, _lineupUv);
            view.Mesh.SetTriangles(_lineupIndices, 0, true);
        }

        private void ReleaseLineup(LineupView view)
        {
            if (view.Object != null)
                View.ReleaseCompositeObject(view.Object);
            if (view.Mesh != null)
                Object.DestroyImmediate(view.Mesh);
            if (view.Material != null)
                Object.DestroyImmediate(view.Material);
        }

        private void DisposeLineups()
        {
            foreach (LineupView view in _lineups.Values)
                ReleaseLineup(view);
            _lineups.Clear();
            _lineupFrames.Clear();
            _lineupTimings.Clear();
            _lineupVertices.Clear();
            _lineupUv.Clear();
            _lineupIndices.Clear();
            _lineupSnapshot = null;
        }
    }
}
