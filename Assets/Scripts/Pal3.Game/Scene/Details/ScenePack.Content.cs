// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using Constants;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using UnityEngine;

    internal sealed partial class ScenePack
    {
        internal SceneDetailProfile Profile;
        internal string KitHash;
        internal byte[] Relief;
        internal ScenePackModels Models;
        private bool _needsKit;
        private ScenePackModels.Model[] _library;

        internal static string Address(SceneFeature feature) => "scene:/current/" + feature.ToString().ToLowerInvariant();

        static partial void Register(List<SceneCapability> handlers)
        {
            handlers.Add(new SceneCapability(LandAddress, false, (pack, rule, _, data, _) => rule.DecodeLand(pack, data)));
            handlers.Add(new SceneCapability(ScenePackRule.WildlifeAddress, false,
                (_, rule, _, data, read) => rule.ReadWildlife(data, read)));
            handlers.Add(new SceneCapability(ArtAddress, false, (pack, rule, _, data, read) => pack.DecodeArt(rule, data, read)));
            foreach (SceneFeature feature in Enum.GetValues(typeof(SceneFeature)))
            {
                bool scatter = feature is SceneFeature.Grass or SceneFeature.Flowers or SceneFeature.Stones;
                bool layered = scatter || feature is SceneFeature.Props or SceneFeature.Borders or SceneFeature.Litter or SceneFeature.Understory;
                handlers.Add(new SceneCapability(Address(feature), layered, (pack, rule, path, data, read) =>
                {
                    rule.feature = feature;
                    pack.Decode(rule, path, data, read);
                }, merge: scatter, append: feature == SceneFeature.Props, finish: FinishContent));
            }
        }

        private void Decode(ScenePackRule rule, string source, JObject value, Func<string, int, byte[]> read)
        {
            var feature = rule.feature;
            var mode = rule.append ? "add" : rule.merge ? "merge" : "replace";
            if (value["render"] is { } options)
            {
                if (mode != "replace" || options is not JObject settings || settings.Count == 0 ||
                    feature == SceneFeature.Props || source == "profile.json" ||
                    (feature is SceneFeature.Trees or SceneFeature.Bamboo && value["materials"] == null))
                {
                    throw new InvalidDataException("render 只适用于替换型的散布和材质表条目");
                }
                rule.render = new SceneAppearance(feature, settings);
#if UNITY_EDITOR
                rule.renderJson = settings.ToString(Formatting.None);
#endif
                value.Remove("render");
            }
            if (mode == "replace" && value["materials"] != null &&
                feature is SceneFeature.Trees or SceneFeature.Bamboo or SceneFeature.Borders or SceneFeature.Understory or SceneFeature.Litter or SceneFeature.Herbs or SceneFeature.Geometry or SceneFeature.Textures)
            {
                bool structural = false;
                if (feature == SceneFeature.Textures && value["structuralDetail"] != null)
                {
                    Fields(value, "materials", "structuralDetail", "joinery", "finishes");
                    if (value["structuralDetail"].Type != JTokenType.Boolean)
                        throw new InvalidDataException("建筑表面选项应为布尔值");
                    structural = (bool)value["structuralDetail"];
                }
                else
                {
                    Fields(value, "materials");
                }
                var rows = Strings(value["materials"], 4096);
                rule.table = new MaterialTable(feature, rows, structural);
                if (value["joinery"] != null)
                {
                    if (!structural || value["joinery"].Type != JTokenType.Boolean)
                    {
                        throw new InvalidDataException("建筑边缘需要启用结构材质");
                    }
                    if ((bool)value["joinery"])
                    {
                        rule.table.Edges = Joinery.Read(read("Joinery.bytes", 2 * 1024 * 1024));
                    }
                }
                if (value["finishes"] != null)
                {
                    if (!structural || value["finishes"].Type != JTokenType.Boolean)
                    {
                        throw new InvalidDataException("建筑细节需要启用结构材质");
                    }
                    if ((bool)value["finishes"])
                    {
                        rule.table.Finishes = SceneFinishes.Read(read("Finishes.bytes", 5 * 1024 * 1024), read("Grain.bytes", 256 * 256 * 4));
                    }
                }
                rule.materialHash = Digest(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", rows)));
                rule.wind = feature == SceneFeature.Litter ? 0 : .34f;
                rule.accepts = info => rule.table.Find(info) != null || rule.table.UseStructure(info);
                if (feature == SceneFeature.Herbs)
                {
                    rule.herbs = new HerbLibrary(read("Herbs.bytes", 4 * 1024 * 1024), rows);
                }
                if (feature == SceneFeature.Textures && (structural || rule.table.UsesRelief))
                {
                    const int bytes = 512 * 512 * 4;
                    Relief ??= read("Relief.bytes", bytes);
                    if (Relief.Length != bytes)
                    {
                        throw new InvalidDataException("地貌纹理尺寸错误");
                    }
                }
                _needsKit |= feature is SceneFeature.Borders or SceneFeature.Understory or SceneFeature.Litter;
                return;
            }
            if (mode == "replace" && source == "profile.json" && Rules.edition != "*" &&
                rule.include.Length == 1 && Target.Id == rule.include[0].city + "-" + rule.include[0].scene &&
                feature is SceneFeature.Grass or SceneFeature.Props or SceneFeature.Trees or SceneFeature.Geometry or SceneFeature.Textures)
            {
                rule.authored = true;
                Profile ??= JsonUtility.FromJson<SceneDetailProfile>(value.ToString());
                Profile.Validate(Target.Id);
                _needsKit = true;
                return;
            }

            if ((feature is SceneFeature.Grass or SceneFeature.Flowers or SceneFeature.Stones) && !rule.append)
            {
                bool stones = feature == SceneFeature.Stones;
                string list = stones ? "stoneSurfaces" : "grassSurfaces";
                if (stones)
                {
                    Fields(value, "density", "seed", list);
                }
                else if (feature == SceneFeature.Grass && !rule.merge)
                {
                    Fields(value, "density", "seed", "wind", list, "fallbackSurfaces");
                    if (value["fallbackSurfaces"] != null)
                    {
                        rule.fallbackSurfaces = Strings(value["fallbackSurfaces"], 4096);
                    }
                }
                else
                {
                    Fields(value, "density", "seed", "wind", list);
                }
                rule.hasWind = value["wind"] != null;
                rule.hasDensity = value["density"] != null;
                rule.hasSeed = value["seed"] != null;
                if (rule.hasWind && value["wind"].Type is not (JTokenType.Float or JTokenType.Integer)
                    || rule.hasDensity && value["density"].Type is not (JTokenType.Float or JTokenType.Integer)
                    || rule.hasSeed && value["seed"].Type != JTokenType.Integer)
                {
                    throw new InvalidDataException("构件密度、风力或种子无效");
                }
                rule.wind = stones ? 0 : (float?)value["wind"] ?? 1;
                rule.density = (float?)value["density"] ?? 1;
                rule.seed = (int?)value["seed"] ?? 731;
                if (rule.merge)
                {
                    if (value.Count == 0 || value[list] != null)
                    {
                        throw new InvalidDataException("参数合并不得留空或修改地表清单");
                    }
                    return;
                }
                rule.surfaces = Strings(value[list], 4096);
            }
            else if (feature == SceneFeature.Trees && mode == "replace")
            {
                Fields(value, "quality", "matches");
                if (value["quality"]?.Type != JTokenType.Integer || (long)value["quality"] is < 0 or > 2)
                {
                    throw new InvalidDataException("树木档位无效");
                }
                rule.treeQuality = (int)value["quality"];
                _library ??= SceneCanopy.ReadLibrary(read("Canopy.bytes", 1024 * 1024));
                rule.canopy = new SceneCanopy(_library, Strings(value["matches"], 512));
                rule.accepts = info => rule.canopy.Find(info) != null;
                return;
            }
            else if (feature == SceneFeature.Props && !rule.merge)
            {
                Fields(value, "anchor", "props");
                rule.anchor = Text(value["anchor"]);
                rule.props = JsonUtility.FromJson<ScenePackRule>(value.ToString(Formatting.None)).props;
            }
            else
            {
                throw new InvalidDataException("目标不支持该操作或资源格式 " + source);
            }
            _needsKit = true;
        }

        private static void FinishContent(ScenePack pack, ScenePackRule[] rules, Func<string, int, byte[]> read, Func<string, bool> exists) =>
            pack.LoadAssets(rules, read, exists);

        private void LoadAssets(ScenePackRule[] rules, Func<string, int, byte[]> read, Func<string, bool> exists)
        {
            if (_needsKit)
            {
                var kit = read("Kit.bytes", 2 * 1024 * 1024);
                KitHash = Digest(kit);
                Models = new ScenePackModels(kit, Profile == null ? null : read("Trees.bytes", 5242880), Profile);
            }
            // Living trees can reuse the bark strip even in editions without fallen logs.
            byte[] timber = null;
            foreach (var rule in rules)
            {
                if (rule.feature == SceneFeature.Trees && rule.table != null &&
                    (rule.table.UsesTimber || exists("Timber.bytes")))
                {
                    const int size = 512 * 512 * 4;
                    timber ??= read("Timber.bytes", size);
                    if (timber.Length != size)
                    {
                        throw new InvalidDataException("树皮图集尺寸错误");
                    }
                    rule.timber = timber;
                }
            }
            Rules.Validate(Models, rules);
            if (_needsKit && exists("Mineral.bytes"))
            {
                const int pixels = ScenePackModels.MineralSize * ScenePackModels.MineralSize;
                byte[] grain = read("Mineral.bytes", pixels);
                if (grain.Length != pixels)
                {
                    throw new InvalidDataException("山石纹理必须为 512 × 512 单通道数据");
                }
                foreach (var model in Models.Kit.Values)
                {
                    if (model.Colors[0].a == 244)
                    {
                        model.Mineral = grain;
                    }
                }
            }
        }
    }
}
