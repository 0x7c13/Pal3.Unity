// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using Core.DataReader.Scn;
    using UnityEngine;
    using Model = ScenePackModels.Model;

    // A build-local palette. Packed prototypes are shared by ordinary and distressed maps.
    internal sealed class ScenePlantPalette
    {
        private readonly Dictionary<Model, Model> _plants = new();
        private readonly Vector3 _tint;

        private ScenePlantPalette(float red, float green, float blue)
        {
            _tint = new Vector3(red, green, blue);
        }

        internal static ScenePlantPalette Find(ScnSceneInfo info)
        {
#if PAL3A
            if (info.IsCity("q02"))
            {
                // Match the POL variants of the original grass atlas. Only the T
                // maps have a distressed night counterpart. Plain Y is still green.
                return info.Model?.ToLowerInvariant() switch
                {
                    "qh" or "hh" or "xh" or "zh" => new(1.33f, .86f, .34f),
                    "ql" or "hl" or "xl" or "zl" => new(1.27f, .68f, .39f),
                    "qs" or "hs" or "xs" or "zs" => new(1.02f, .91f, .77f),
                    "qt" or "ht" or "xt" or "zt" or "qty" or "hty" or "xty" => new(1.13f, .63f, .36f),
                    _ => null
                };
            }
#endif
            return null;
        }

        internal Model Apply(string name, Model model)
        {
            if (_plants.TryGetValue(model, out var cached))
            {
                return cached;
            }

            // The understory and wall kits add smaller plants between the blade patches.
            // Leave mushrooms, litter and rocks (including their packed UVs) alone.
            bool plant = model.IsBladePatch || model.IsBloom || model.IsHerb ||
                name.StartsWith("Shrub", StringComparison.Ordinal) || name.StartsWith("Fern", StringComparison.Ordinal) ||
                name.StartsWith("Runner", StringComparison.Ordinal) || name.StartsWith("Fringe", StringComparison.Ordinal);
            var result = plant ? model.WithColors(Array.ConvertAll(model.Colors, Tint)) : model;
            _plants.Add(model, result);
            return result;
        }

        // The original atlas already supplies the bark and bare branches with some local color.
        internal Color32 TintAtlas(Color32 neutral) => Color32.Lerp(neutral, Tint(neutral), .55f);

        internal void TintLeaves(byte[] recipe)
        {
            // Preserve branch type, UV limits and flags. The second pigment is the accent.
            for (int i = 3; i <= 6; i += 3)
            {
                var color = Tint(new Color32(recipe[i], recipe[i + 1], recipe[i + 2], 255));
                recipe[i] = color.r;
                recipe[i + 1] = color.g;
                recipe[i + 2] = color.b;
            }
        }

        private Color32 Tint(Color32 color)
        {
            // Preserve the root-to-tip shading and a trace of the original petal hue.
            // Alpha encodes wind weight, not opacity.
            float value = .27f * color.r + .64f * color.g + .09f * color.b;
            byte Channel(byte source, float scale) =>
                (byte)Mathf.Min(255, Mathf.RoundToInt(.16f * source + .84f * value * scale));

            return new Color32(Channel(color.r, _tint.x), Channel(color.g, _tint.y), Channel(color.b, _tint.z), color.a);
        }
    }
}
