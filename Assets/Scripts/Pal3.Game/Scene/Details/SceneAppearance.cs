// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.IO;
    using Newtonsoft.Json.Linq;

    // Only visual settings. Changing these never invalidates placement tables.
    internal sealed class SceneAppearance
    {
        internal static readonly SceneLod Blades = new((39, .46875f), (60, .2f));
        internal static readonly SceneLod Blooms = new((60, .625f));

        internal readonly float Scale;
        internal readonly float Tone;
        internal readonly SceneLod Lod;
        internal readonly float Shade;
        internal readonly float TipStart;
        internal readonly float TipEnd;
        internal readonly float Grain;
        internal readonly float Relief;
        internal readonly float Radius;

        internal SceneAppearance(SceneFeature feature, JObject data)
        {
            bool scatter = feature is SceneFeature.Grass or SceneFeature.Flowers or SceneFeature.Borders or SceneFeature.Litter or SceneFeature.Understory;
            bool canopy = feature is SceneFeature.Trees or SceneFeature.Bamboo;
            foreach (var field in data.Properties())
            {
                bool valid = field.Name switch
                {
                    "scale" => scatter,
                    "tone" => scatter || feature == SceneFeature.Stones,
                    "lod" => scatter,
                    "leafShade" or "tipStart" or "tipEnd" => canopy,
                    "grain" or "relief" => feature == SceneFeature.Textures,
                    "radius" => feature == SceneFeature.Geometry,
                    _ => false
                };
                if (!valid)
                {
                    throw new InvalidDataException($"目标 {feature} 不支持 render.{field.Name}");
                }
            }

            float Number(string key, float fallback, float min, float max)
            {
                if (data[key] is not { } token)
                {
                    return fallback;
                }
                if (token.Type is JTokenType.Float or JTokenType.Integer)
                {
                    float number = (float)token;
                    if (number >= min && number <= max)
                    {
                        return number;
                    }
                }
                throw new InvalidDataException($"render.{key} 必须在 {min} 至 {max} 之间");
            }

            Scale = Number("scale", 1, .5f, 1.5f);
            Tone = Number("tone", 1, .5f, 1.5f);
            Lod = data["lod"] == null ? null : SceneLod.Read(data["lod"]);
            Shade = Number("leafShade", .34f, .01f, 1);
            TipStart = Number("tipStart", 26, 1, 255);
            TipEnd = Number("tipEnd", 48, 4, 256);
            if (TipEnd - TipStart < 1)
            {
                throw new InvalidDataException("细叶过渡距离至少为 1");
            }
            Grain = Number("grain", 1, 0, 1.5f);
            Relief = Number("relief", 1, 0, 1.5f);
            Radius = Number("radius", 1, .25f, 1);
        }
    }
}
