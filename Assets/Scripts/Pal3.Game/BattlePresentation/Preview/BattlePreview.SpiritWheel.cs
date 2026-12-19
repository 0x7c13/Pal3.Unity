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
            // Released UI 0x50b63f / 0x513941: a 90x140 padded backdrop,
            // followed by five cropped pieces. Charge tiers use unwtN0..2;
            // the full tier uses wtN0. Native core order swaps wind/thunder.
            // Capture also opens the wheel, without registering command buttons
            // or giving focus to Nangong while the player controls another actor.
            // An enemy field can seal magic during another ally's turn.
            // Show the wheel as a status display without granting controls.
            bool enemyField = combat.NangongAbilitiesEnabled && combat.FiveSpiritForce == 2 &&
                combat.FiveSpiritElement is >= 1 and <= 5;
            int stage = wheelControls || enemyField ? 3 : combat.SpiritCaptureWheelStage;
            if (stage > 0)
            {
                Sprite("wll", 710, 20, 90, 140);
                if (!wheelControls)
                    Sprite("unbs", BeastButton.x, BeastButton.y, BeastButton.width, BeastButton.height);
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
            foreach (BattleSpiritOrbSnapshot orb in combat.SpiritOrbs)
            {
                Vector2 point = context.SpiritOrbPoint(orb, View.ReferenceProjectionScale(viewport));
                float size = 32 * context.Scale;
                GUI.DrawTexture(new Rect(point.x - size / 2, point.y - size / 2, size, size), SpiritTexture(orb.Element), ScaleMode.ScaleToFit, true);
            }
        }
    }
}
