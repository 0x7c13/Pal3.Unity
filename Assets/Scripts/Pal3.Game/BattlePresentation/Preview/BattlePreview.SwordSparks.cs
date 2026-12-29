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
    using UnityEngine;
    using UnityEngine.Rendering;
    using Object = UnityEngine.Object;

    public sealed partial class BattlePreview
    {
        private BattleSession _swordSparkOwner;
        private BattleSwordSparkProjection _swordSparks;
        private long _swordSparkTick;
        private Material _swordSparkMaterial;
        private Texture2D _swordSparkTexture;

        public IReadOnlyList<BattleSwordSparkFrame> SwordSparkFrames => _swordSparks?.Frames ?? Array.Empty<BattleSwordSparkFrame>();

        private void ApplySwordSparks(BattleSession battle, IReadOnlyList<BattleActorSnapshot> actors)
        {
            if (battle.Definitions.Variant != "PAL3" || battle.Status != BattleSessionStatus.Running)
            {
                _swordSparks?.Clear();
                return;
            }
            if (_swordSparkOwner != battle || battle.SimulationTick < _swordSparkTick)
            {
                _swordSparkOwner = battle;
                _swordSparks = new BattleSwordSparkProjection(_scenario.Seed);
                _swordSparkTick = 0;
            }
            long elapsed = battle.SimulationTick - _swordSparkTick;
            _swordSparkTick = battle.SimulationTick;
            if (elapsed == 0)
                return;
            BattleActorSnapshot actor = null;
            for (int i = 0; i < actors.Count; i++)
            {
                BattleActorSnapshot candidate = actors[i];
                if (candidate.Side == BattleSide.Ally && candidate.NativeIndex == 0 && battle.Definitions.Actors[candidate.Id].Identity == 0)
                {
                    actor = candidate;
                    break;
                }
            }
            bool visible = actor?.Alive == true && !battle.IsModalPresentation;
            _swordSparks.Advance(elapsed * BattleSession.StepSeconds, visible, actor?.MagicSword?.Energy ?? 0);
        }

        public void DrawSwordSparks(Rect viewport, Vector4 safeInsets = default, Rect? swordBar = null)
        {
            if (_swordSparkOwner?.Status != BattleSessionStatus.Running || _swordSparkOwner.IsModalPresentation ||
                Event.current.type != EventType.Repaint || viewport.width < 1 || viewport.height < 1)
                return;
            IReadOnlyList<BattleSwordSparkFrame> frames = SwordSparkFrames;
            if (frames.Count == 0)
                return;
            if (_swordSparkMaterial == null)
            {
                Shader shader = Shader.Find("Pal3/Effect") ?? throw new InvalidOperationException("The original effect shader is missing.");
                _swordSparkMaterial = new Material(shader)
                {
                    name = "Original magic sword HUD stars",
                    hideFlags = HideFlags.HideAndDontSave
                };
                _swordSparkMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                _swordSparkMaterial.SetInt("_DstBlend", (int)BlendMode.One);
                _swordSparkMaterial.SetInt("_ZTest", (int)CompareFunction.Always);
                _swordSparkMaterial.SetInt("_Cull", (int)CullMode.Off);
            }
            if (_swordSparkTexture == null)
                _swordSparkTexture = View.GetTexture("basedata.cpk\\effect\\flareBlue3.bmp");
            var context = new BattleHudViewport(viewport, safeInsets);
            using (new BattleHudCanvas(context))
            {
                int partyCount = _swordSparkOwner.HudAllyCount;
                Rect card = context.StateCard(0, partyCount);
                float nativeY = BattleHudLayout.StateCard(0).y;
                float scale = card.height / BattleHudLayout.StateCardHeight;
                Vector2 origin = new(card.x, card.y - nativeY * scale);
                if (swordBar is Rect bar)
                {
                    // The original sparks fan out around (25, 570) on the sword gauge.
                    scale = bar.height / 90;
                    origin = new Vector2(bar.center.x, bar.y + bar.height * .76f) - new Vector2(25, 570) * scale;
                }
                for (int i = 0; i < frames.Count; i++)
                {
                    BattleSwordSparkFrame frame = frames[i];
                    var rect = new Rect(origin.x + frame.X * scale, origin.y + frame.Y * scale,
                        frame.Size * scale, frame.Size * scale);
                    Graphics.DrawTexture(rect, _swordSparkTexture, new Rect(0, 0, 1, 1), 0, 0, 0, 0,
                        new Color32(255, 255, 255, frame.Alpha), _swordSparkMaterial);
                }
            }
        }

        private void DisposeSwordSparks()
        {
            if (_swordSparkMaterial != null)
                Object.DestroyImmediate(_swordSparkMaterial);
            _swordSparkMaterial = null;
            _swordSparkTexture = null;
            _swordSparks?.Clear();
            _swordSparks = null;
            _swordSparkOwner = null;
            _swordSparkTick = 0;
        }
    }
}
