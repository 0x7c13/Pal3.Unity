// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Constants;
    using Core.DataReader.Scn;

    internal sealed class MaterialTable
    {
        private readonly Dictionary<string, Dictionary<string, string>> _maps = new(StringComparer.OrdinalIgnoreCase);

        internal bool UsesRelief => System.Linq.Enumerable.Any(_maps.Values, map => map.ContainsValue("turf") || map.ContainsValue("bank") || map.ContainsValue("marsh") || map.ContainsValue("boulder"));

        internal bool UsesTimber => System.Linq.Enumerable.Any(_maps.Values, map => map.ContainsValue("fallen") || map.ContainsValue("stump"));

        internal bool HasRim => System.Linq.Enumerable.Any(_maps.Values, map => map.ContainsValue("rim"));

        internal IEnumerable<string> Maps => _maps.Keys;

        private readonly bool _structural;

        internal Dictionary<string, Joinery> Edges;

        internal Dictionary<string, SceneFinishes> Finishes;

        internal bool UseStructure(ScnSceneInfo info) => _structural &&
            info.SceneType is Core.Contract.Enums.SceneType.OutDoor or Core.Contract.Enums.SceneType.Maze;

        internal MaterialTable(SceneFeature feature, string[] rows, bool structural = false)
        {
            _structural = structural;
            if (rows.Length == 0)
            {
                throw new InvalidDataException("缺少材质表");
            }
            foreach (string row in rows)
            {
                string[] p = row.Split('/');
                if (p.Length != 6 || p[0] is not ("PAL3" or "PAL3A") || p[3] is not ("0" or "1") ||
                    Array.Exists(p, x => x.Length is 0 or > 128 || x.Contains('*')))
                {
                    throw new InvalidDataException("材质定位错误");
                }
                string key = string.Join("/", p, 0, 4);
                if (!_maps.TryGetValue(key, out var map))
                {
                    _maps.Add(key, map = new(StringComparer.OrdinalIgnoreCase));
                }
                if (!map.TryAdd(p[4], p[5]) || !Valid(feature, p[5]))
                {
                    throw new InvalidDataException("重复或无效材质 " + p[4]);
                }
            }
        }

        private static bool Valid(SceneFeature feature, string value) => feature switch
        {
            SceneFeature.Trees when value is "fallen" or "stump" => true,
            SceneFeature.Trees or SceneFeature.Bamboo => ValidSprig(value),
            SceneFeature.Herbs => int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id) && id < 4096,
            SceneFeature.Geometry => value is "cliff" or "shelf" or "boulder",
            SceneFeature.Textures => value is "sand" or "mud" or "gravel" or "turf" or "bank" or "marsh" or "root" or "boulder",
            SceneFeature.Borders => value is "grass" or "rim" or "verge",
            SceneFeature.Understory => value is "grass" or "tree",
            SceneFeature.Litter => value is "grass" or "pine" or "tree",
            _ => value == "grass"
        };

        private static bool ValidSprig(string value)
        {
            if (value.Length != 17 || value[0] != 'L')
            {
                return false;
            }
            Span<byte> data = stackalloc byte[12];
            return Convert.TryFromBase64String(value.Substring(1).Replace('_', '/'), data, out int size) &&
                size == 12 && (data[0] <= 13 || data[0] == 16 || data[0] == 17) && data[1] < data[2] &&
                data[9] <= 1 && data[10] <= data[2];
        }

        internal SceneDetailProfile SurfaceProfile(ScnSceneInfo info)
        {
            var rules = new List<SceneDetailProfile.SurfaceRule>();
            foreach (var entry in Find(info) ?? new Dictionary<string, string>())
            {
                rules.Add(new SceneDetailProfile.SurfaceRule
                {
                    texture = entry.Key,
                    geometry = entry.Value switch { "cliff" => 3, "shelf" => 4, "boulder" => 5, _ => 0 },
                    style = entry.Value switch { "sand" => 5, "mud" => 6, "gravel" => 7, "turf" => 8, "bank" => 9, "marsh" => 10, "boulder" => 11, "root" => -1, _ => 0 }
                });
            }
            var profile = new SceneDetailProfile { surfaces = rules.ToArray(), structuralDetail = UseStructure(info) };
            if (profile.structuralDetail && Edges != null)
            {
                Edges.TryGetValue(Key(info), out profile.joinery);
            }
            if (profile.structuralDetail && Finishes != null)
            {
                Finishes.TryGetValue(Key(info), out profile.finishes);
            }
            return profile;
        }

        private static string Key(ScnSceneInfo info)
        {
            int night = info.LightMap == 1 ? 1 : 0;
            return $"{GameConstants.AppName}/{info.CityName}/{info.Model}/{night}";
        }

        internal Dictionary<string, string> Find(ScnSceneInfo info)
        {
            _maps.TryGetValue(Key(info), out var map);
            return map;
        }
    }
}
