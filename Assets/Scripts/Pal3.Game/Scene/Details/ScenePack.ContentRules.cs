// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Constants;
    using Core.DataReader.Scn;

    public enum SceneFeature
    {
        Grass = 1,
        Props,
        Trees,
        Geometry,
        Textures,
        Flowers,
        Stones,
        Bamboo,
        Borders,
        Litter,
        Understory,
        Herbs
    }

    internal sealed partial class ScenePackPlan
    {
        internal Winner Get(SceneFeature feature, int layer = -1) => Get(ScenePack.Address(feature), layer);

        internal IEnumerable<Winner> Props(int layer) => Chain(ScenePack.Address(SceneFeature.Props), layer);
    }

    public sealed partial class ScenePackRule
    {
        public SceneFeature feature = SceneFeature.Grass;
#if UNITY_EDITOR
        public string renderJson;
#endif

        [NonSerialized] internal SceneAppearance render;
        [NonSerialized] internal string materialHash;
        [NonSerialized] internal MaterialTable table;
        [NonSerialized] internal byte[] timber;
        [NonSerialized] internal HerbLibrary herbs;
        [NonSerialized] internal string[] surfaces;
        [NonSerialized] internal string[] fallbackSurfaces;
        public float density = 1;
        public float wind = 1;
        [NonSerialized] internal bool hasWind;
        public int seed = 731;
        [NonSerialized] internal bool hasDensity;
        [NonSerialized] internal bool hasSeed;
        public int treeQuality = 1;
        [NonSerialized] internal SceneCanopy canopy;
        public string anchor;
        public SceneDetailProfile.Prop[] props = Array.Empty<SceneDetailProfile.Prop>();

        internal void Validate(string edition, ScenePackModels models)
        {
            if (include is not { Length: > 0 and <= 256 } || exclude is not { Length: <= 256 } ||
                !Enum.IsDefined(typeof(SceneFeature), feature) || (!authored && !disable && table == null && feature is not (SceneFeature.Grass or SceneFeature.Flowers or SceneFeature.Stones or SceneFeature.Props or SceneFeature.Trees)) ||
                !(density is > 0 and <= 3) || !(wind is >= 0 and <= 2))
            {
                throw new InvalidDataException("功能、密度、风力或规则列表无效");
            }
            foreach (var scopes in new[] { include, exclude })
            {
                foreach (var scope in scopes)
                {
                    if (scope == null)
                    {
                        throw new InvalidDataException("作用域不能为空");
                    }
                    scope.Validate(edition, Layered);
                }
            }
            if (feature == SceneFeature.Trees && !disable && !authored && table == null && canopy == null)
            {
                throw new InvalidDataException("缺少树木配置");
            }
            if (append && (feature != SceneFeature.Props || disable || authored))
            {
                throw new InvalidDataException("只有手工摆件可以追加");
            }
            if (!authored && !disable && !merge && (feature is SceneFeature.Grass or SceneFeature.Flowers or SceneFeature.Stones))
            {
                if (models == null)
                {
                    throw new InvalidDataException("缺少场景构件库");
                }
                if (surfaces is not { Length: > 0 })
                {
                    throw new InvalidDataException("替换规则需要地表清单。要屏蔽已有内容，请使用禁用规则。");
                }
                if (feature == SceneFeature.Stones)
                {
                    SceneScatter.ValidateStones(surfaces, models);
                }
                else if (feature == SceneFeature.Flowers)
                {
                    models.Require("Buttercup");
                    models.Require("Peach");
                    models.Require("Aster");
                }
                else
                {
                    models.Require("Grass");
                    models.Require("Meadow");
                    models.Require("Herb");
                }
            }
            if (table != null && feature is SceneFeature.Borders or SceneFeature.Litter or SceneFeature.Understory)
            {
                string[] names = feature switch
                {
                    SceneFeature.Borders when table.HasRim => new[] { "Runner", "Fringe", "Lip", "Fall", "Ledge" },
                    SceneFeature.Borders => new[] { "Runner", "Fringe" },
                    SceneFeature.Litter => new[] { "Dry", "Twig", "Needle" },
                    _ => new[] { "Shrub", "Cap", "Fern" }
                };
                foreach (string name in names)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        models.Require(name + i);
                    }
                }
            }
            if (merge)
            {
                patch = current => new ScenePackRule
                {
                    feature = current.feature,
                    Capability = current.Capability,
                    render = current.render,
                    wind = hasWind ? wind : current.wind,
                    density = hasDensity ? density : current.density,
                    seed = hasSeed ? seed : current.seed,
                    surfaces = current.surfaces,
                    fallbackSurfaces = current.fallbackSurfaces
                };
            }
            if (authored || disable || feature != SceneFeature.Props)
            {
                return;
            }
            if (props is not { Length: > 0 and <= 4096 })
            {
                throw new InvalidDataException("请添加手工构件");
            }
            foreach (var scope in include)
            {
                if (scope.game == "*" || scope.scene == "*" || scope.layer == "*" ||
                    !string.Equals(anchor, $"{scope.game}/{scope.city}/{scope.scene}/{scope.layer}", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("手工坐标必须匹配来源作品、区域、场景和 NAV 层");
                }
            }
            foreach (var prop in props)
            {
                SceneDetailProfile.ValidateProp(prop);
                if (!models.Kit.ContainsKey(prop.kind))
                {
                    throw new InvalidDataException("找不到手工构件");
                }
            }
        }
    }

    public sealed partial class ScenePackRules
    {
        public string[] stoneSurfaces = Array.Empty<string>();
        public string[] grassSurfaces = Array.Empty<string>();

        internal void Validate(ScenePackModels models, ScenePackRule[] content)
        {
            if (!ScenePackTarget.ValidId(id) || (edition != "*" && edition != GameConstants.AppName) ||
                entries is not { Length: > 0 and <= 128 })
            {
                throw new InvalidDataException("包 ID、作品或规则数量无效");
            }
            ValidateSurfaces(grassSurfaces);
            foreach (var rule in content)
            {
                if (rule == null)
                {
                    throw new InvalidDataException("缺少规则");
                }
                if (rule.surfaces != null && rule.feature != SceneFeature.Stones)
                {
                    ValidateSurfaces(rule.surfaces);
                    if (rule.fallbackSurfaces != null &&
                        rule.fallbackSurfaces.Except(rule.surfaces, StringComparer.OrdinalIgnoreCase).Any())
                    {
                        throw new InvalidDataException("运行时植草范围不得超出烘焙地表清单");
                    }
                }
                rule.Validate(edition, models);
                // An unrelated replacement must not mask a lower priority kit on this POL.
                if (!rule.disable && !rule.authored && !rule.merge && rule.surfaces is { Length: > 0 } &&
                    rule.feature is SceneFeature.Grass or SceneFeature.Flowers or SceneFeature.Stones)
                {
                    var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    bool stones = rule.feature == SceneFeature.Stones;
                    foreach (string path in rule.surfaces)
                    {
                        int end = path.LastIndexOf('/');
                        // Stone rows have a trailing palette after the texture name.
                        covered.Add(path[..(stones ? path.LastIndexOf('/', end - 1) : end)]);
                    }
                    rule.accepts = info => (stones || info.SceneType != Core.Contract.Enums.SceneType.InDoor) &&
                        covered.Contains($"{GameConstants.AppName}/{info.CityName}/{info.Model}");
                }
            }
        }

        internal static void ValidateSurfaces(string[] grassSurfaces)
        {
            if (grassSurfaces is not { Length: <= 4096 })
            {
                throw new InvalidDataException("地表清单过长");
            }
            foreach (var surface in grassSurfaces)
            {
                string[] fields = surface?.Split('/');
                if (fields is not { Length: 4 } || fields[0] is not ("PAL3" or "PAL3A") ||
                   !ScenePackScope.Code(fields[1]) || !ScenePackScope.Code(fields[2]) ||
                   fields[3].Length > 100 || !fields[3].EndsWith(".tga", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("地表格式为 作品/区域/模型/贴图.tga");
                }
            }
        }
    }

}
