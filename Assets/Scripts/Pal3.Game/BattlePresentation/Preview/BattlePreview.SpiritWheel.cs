// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using Battle;
    using UnityEngine;

    public sealed partial class BattlePreview
    {
        // The original wheel is right anchored at (710, 20). The first
        // segment starts at the top of the backdrop, above the beast button.
        internal static readonly Rect BeastButton = new(718, 65, 37, 39);

        public static BattleSpiritRect SpiritWheelTarget(int coreElement) => coreElement switch
        {
            0 => new BattleSpiritRect(722, 20, 750, 65),
            1 => new BattleSpiritRect(732, 22, 764, 71),
            2 => new BattleSpiritRect(753, 54, 799, 86),
            3 => new BattleSpiritRect(742, 32, 788, 78),
            4 => new BattleSpiritRect(755, 72, 802, 101),
            _ => throw new ArgumentOutOfRangeException(nameof(coreElement))
        };

        private Texture2D SpiritTexture(int coreElement)
        {
            int ui = coreElement switch
            {
                2 => 3,
                3 => 2,
                _ => coreElement
            };
            return View.GetTexture($"basedata.cpk\\ui\\combat\\control\\ImbibeNimbus{ui}.tga");
        }

        public void DrawBattleOverlay(BattleSession combat, Rect viewport, Vector4 safeInsets = default, bool wheelControls = true, string focusedControl = null)
        {
            if (combat.Definitions.Variant != "PAL3A" || combat.IsModalPresentation || combat.Status != BattleSessionStatus.Running)
                return;
            var context = new BattleHudViewport(viewport, safeInsets);
            Rect CanvasRect(float x, float y, float width, float height)
            {
                Vector2 center = context.NativeToViewport(new Vector2(x + width / 2, y + height / 2));
                Vector2 size = new(width * context.Scale, height * context.Scale);
                return new Rect(center - size / 2, size);
            }
            void Sprite(string name, float x, float y, float width, float height)
            {
                Texture2D texture = View.GetTexture("basedata.cpk\\ui\\combat\\control\\" + name + ".tga");
                GUI.DrawTextureWithTexCoords(CanvasRect(x, y, width, height), texture,
                    BattleHudCanvas.SpriteUv(texture, new Vector2(width, height)), true);
            }
            bool hasWheel = combat.HasSpiritWheel;
            // Released UI 0x50b63f / 0x513941: a 90x140 padded backdrop,
            // followed by five cropped pieces. Charge tiers use unwtN0..2;
            // the full tier uses wtN0. Native core order swaps wind/thunder.
            // The closed housing stays visible through field changes. Only
            // Nangong's command panel or a capture animation opens the petals.
            if (hasWheel)
            {
                Sprite("wll", 710, 20, 90, 140);
                if (!wheelControls)
                    Sprite("unbs", BeastButton.x, BeastButton.y, BeastButton.width, BeastButton.height);
            }
            int stage = wheelControls ? 3 : combat.SpiritCaptureWheelStage;
            if (hasWheel && stage > 0)
            {
                var charges = combat.Pal3AState.SpiritWheel.Charges;
                for (int element = 0; element < 5; element++)
                {
                    BattleSpiritRect target = SpiritWheelTarget(element);
                    int ui = element switch
                    {
                        2 => 3,
                        3 => 2,
                        _ => element
                    };
                    if (Math.Abs(ui - 2) >= stage)
                        continue;
                    int tier = charges[element] / 3;
                    string image = (tier < 3 ? "unwt" : "wt") + (4 - ui) + (tier < 3 ? tier : 0);
                    int skill = element switch
                    {
                        2 => 267,
                        3 => 266,
                        _ => 264 + element
                    };
                    Color previous = GUI.color;
                    try
                    {
                        if (wheelControls && focusedControl == "wheel:" + skill)
                        {
                            float pulse = .65f + .35f * MathF.Sin((float)BattleGui.TimeSeconds * 7.8f);
                            GUI.color *= new Color(pulse, pulse, pulse, 1);
                        }
                        Sprite(image, target.Left, target.Top, target.Right - target.Left, target.Bottom - target.Top);
                    }
                    finally
                    {
                        GUI.color = previous;
                    }
                }
            }
            DrawSpiritOrbs(combat, context);
        }

        internal void DrawSpiritOrbs(BattleSession combat, BattleHudViewport context, BattleHudView hud = null)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            Rect viewport = context.Viewport;
            for (int index = 0; index < combat.SpiritOrbCount; index++)
            {
                BattleSpiritOrbSnapshot orb = combat.SpiritOrbAt(index);
                Vector2 destination = hud?.SpiritTarget(orb.Element) ??
                    context.NativeToViewport(new Vector2(orb.Destination.Center.X, orb.Destination.Center.Y));
                Vector2 point = context.SpiritOrbPoint(orb, View.ReferenceProjectionScale(viewport), destination);
                float size = 32 * context.Scale;
                Texture2D glow = SpiritTexture(orb.Element);
                if (RemasterCombat)
                {
                    Vector2 backwards = (point - destination).normalized;
                    Vector2 side = new(-backwards.y, backwards.x);
                    Color previous = GUI.color;
                    try
                    {
                        // The last grains collapse into the wheel instead of
                        // continuing across its housing after the orb arrives.
                        float reach = Mathf.Clamp01((point - destination).magnitude / Mathf.Max(1f, size * 2));
                        for (int i = reach > 0 ? 12 : 0; i > 0; i--)
                        {
                            float t = i / 13f;
                            float width = size * (1 - t) * .72f;
                            float phase = orb.Position.X * .05f + orb.Position.Y * .08f - i * .76f;
                            Vector2 axis = point + size * t * reach * backwards * 1.74f;
                            Vector2 offset = side * (.41f * Mathf.Sin(phase) * size * t * reach);
                            Vector2 p = axis + offset;
                            GUI.color = new Color(previous.r, previous.g, previous.b, previous.a * .51f * (1 - t) * reach);
                            GUI.DrawTexture(new Rect(p.x - width / 2, p.y - width / 2, width, width), glow);
                            if ((i & 1) == 0)
                            {
                                Vector2 mote = axis - offset;
                                float radius = width * .31f;
                                GUI.DrawTexture(new Rect(mote.x - radius, mote.y - radius, radius * 2, radius * 2), glow);
                            }
                        }
                    }
                    finally
                    {
                        GUI.color = previous;
                    }
                }
                GUI.DrawTexture(new Rect(point.x - size / 2, point.y - size / 2, size, size), glow, ScaleMode.ScaleToFit, true);
            }
        }
    }
}
