// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Newtonsoft.Json.Linq;
    using Rendering.Renderer;
    using UnityEngine;

    public static class SnowCatalog
    {
        internal const byte MinimumCoverage = 48;

        // The weather list is independent of the optional baked textures. Keep its
        // order stable so the baker writes reproducible map indices for each game.
        internal static readonly (string City, string[] Rooms, int Count, Vector3 Motion)[] Weather =
        {
#if PAL3
            ("q15", new[] { "q15" }, 3900, new Vector3(.38f, .12f, 1.15f)),
            ("m08", new[] { "1a", "1b" }, 4800, new Vector3(.75f, -.32f, 1.32f)),
            ("m22", new[] { "1", "2", "3", "4" }, 7600, new Vector3(1.62f, .46f, 1.64f)),
            ("m22", new[] { "5" }, 4600, new Vector3(.62f, .22f, 1.2f))
#elif PAL3A
            ("q02", new[] { "hs", "qs", "xs", "zs" }, 4200, new Vector3(-.42f, .18f, 1.12f)),
            ("m06", new[] { "2", "3" }, 5300, new Vector3(.88f, -.34f, 1.36f))
#endif
        };

#if UNITY_EDITOR
        internal static void Invalidate()
        {
            _maps = null;
            _contacts = null;
        }

        public static IEnumerable<string> Scenes
        {
            get
            {
                foreach (var entry in Weather)
                {
                    foreach (string room in entry.Rooms)
                    {
                        yield return entry.City + "/" + room;
                    }
                }
            }
        }

        // The two games reuse actor numbers but do not share all walking and
        // running actions. Both baking and release checks use this same list.
        public static IEnumerable<(int Id, string Action)> PlayerClips
        {
            get
            {
                for (int id = 101; id <= 107; id++)
                {
#if PAL3
                    if (id == 103)
#elif PAL3A
                    if (id == 106)
#endif
                    {
                        continue;
                    }
                    yield return (id, "c02");
#if PAL3A
                    if (id == 103)
                    {
                        continue;
                    }
#endif
                    yield return (id, "c03");
                }
            }
        }

        public static bool HasFootprintCoverage(byte[] page)
        {
            for (int i = 0; i < page.Length; i += 2)
            {
                if (page[i] >= MinimumCoverage)
                {
                    return true;
                }
            }
            return false;
        }
#endif

        internal const string Root = "Snow/" + Constants.GameConstants.AppName + "/";
        private static Dictionary<string, SnowSurface> _maps;
        private static Dictionary<string, Dictionary<string, SnowGait>> _contacts;

        internal static string PagePath(string key) => Root + key.Replace('/', '_');

        internal static IReadOnlyDictionary<string, SnowSurface> Maps => _maps ??= LoadMaps();

        internal static Dictionary<string, Dictionary<string, SnowGait>> Contacts =>
            _contacts ??= LoadContacts();

        internal static Dictionary<string, SnowSurface> LoadMaps() => DecodeMaps(ReadJson("Maps"));

        internal static Dictionary<string, Dictionary<string, SnowGait>> LoadContacts() =>
            SnowGait.Decode(ReadJson("Contacts"));

        private static JObject ReadJson(string name)
        {
            var asset = Resources.Load<TextAsset>(Root + name);
            if (asset == null)
            {
                throw new InvalidDataException("缺少雪地资源 " + Root + name);
            }
            try
            {
                return JObject.Parse(asset.text);
            }
            catch (Newtonsoft.Json.JsonException error)
            {
                throw new InvalidDataException("雪地配置无效 " + name, error);
            }
            finally
            {
                Resources.UnloadAsset(asset);
            }
        }

        internal static SnowSurface Find(string city, string scene)
        {
            try
            {
                Maps.TryGetValue($"{city}/{scene}", out var surface);
                return surface;
            }
            catch (Exception e) when (e is InvalidDataException or FormatException or OverflowException or ArgumentException)
            {
                // The optional map table must never block entry into an outdoor scene.
                Debug.LogWarning($"雪地配置无效，沿用原有地表 {e.Message}");
                _maps = new Dictionary<string, SnowSurface>();
                return null;
            }
        }

        internal static byte[] Read(string path, int size)
        {
            var asset = Resources.Load<TextAsset>(path);
            if (asset == null)
            {
                throw new InvalidDataException("缺少雪地资源 " + path);
            }
            try
            {
                var bytes = asset.bytes;
                if (bytes.Length != size)
                {
                    throw new InvalidDataException("雪地资源尺寸错误 " + path);
                }
                return bytes;
            }
            finally
            {
                Resources.UnloadAsset(asset);
            }
        }

        internal static Dictionary<string, SnowSurface> DecodeMaps(JObject pages)
        {
            if (pages.Count == 0)
            {
                throw new InvalidDataException("缺少积雪范围");
            }
            var maps = new Dictionary<string, SnowSurface>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in pages)
            {
                if (pair.Value is not JArray { Count: 4 } row ||
                    row[0].Type != JTokenType.Integer || row[1].Type != JTokenType.Integer ||
                    (int)row[0] is < 2 or > 1024 || (int)row[1] is < 2 or > 1024 ||
                    row[2] is not JArray { Count: 1 or 2 } origins ||
                    row[3] is not JArray { Count: > 0 } names)
                {
                    throw new InvalidDataException("积雪范围无效 " + pair.Key);
                }
                var materials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var name in names)
                {
                    if (name.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)name))
                    {
                        throw new InvalidDataException("积雪材质名称无效 " + pair.Key);
                    }
                    materials.Add((string)name);
                }
                maps.Add(pair.Key, new SnowSurface
                {
                    File = PagePath(pair.Key),
                    Width = (int)row[0],
                    Height = (int)row[1],
                    Lower = Origin(origins[0]),
                    Upper = Origin(origins[origins.Count - 1]),
                    Materials = materials
                });
            }
            return maps;

            static Vector2 Origin(JToken entry)
            {
                if (entry is not JArray { Count: 2 } coords ||
                    coords[0].Type is not (JTokenType.Float or JTokenType.Integer) ||
                    coords[1].Type is not (JTokenType.Float or JTokenType.Integer) ||
                    !(Math.Abs((float)coords[0]) < 100000 && Math.Abs((float)coords[1]) < 100000))
                {
                    throw new InvalidDataException("积雪坐标无效");
                }
                return new Vector2((float)coords[0], (float)coords[1]);
            }
        }
    }

    internal sealed class SnowGait
    {
        internal readonly struct Contact
        {
            internal readonly int Tick;
            internal readonly Vector3 Sole;
            internal readonly Vector3 Forward;
            internal readonly float Width;
            internal readonly float Length;

            internal Contact(JToken value, int duration, int side)
            {
                if (value is not JArray { Count: 6 } row || row[0].Type != JTokenType.Integer)
                {
                    throw new InvalidDataException("脚印落点格式错误");
                }
                Tick = (int)row[0];
                for (int i = 1; i < row.Count; i++)
                {
                    if (row[i].Type is not (JTokenType.Integer or JTokenType.Float))
                    {
                        throw new InvalidDataException("脚印参数类型错误");
                    }
                }
                Sole = new Vector3((float)row[1], 0, (float)row[2]);
                float angle = (float)row[3];
                Width = (float)row[4];
                Length = (float)row[5];
                if (Tick < 0 || Tick >= duration || !(Sole.x * side is > 0 and < 1) ||
                    !(Math.Abs(Sole.z) < 2 && Math.Abs(angle) <= .5f && Width is >= .1f and <= .5f && Length is >= .3f and <= 1))
                {
                    throw new InvalidDataException("脚印落点超出范围");
                }
                Forward = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle));
            }
        }

        internal readonly int Duration;
        internal readonly Contact Left;
        internal readonly Contact Right;

        private SnowGait(JArray row)
        {
            Duration = (int)row[0];
            Left = new Contact(row[1], Duration, -1);
            Right = new Contact(row[2], Duration, 1);
            if (Duration is < 100 or > 48000 || Left.Tick == Right.Tick)
            {
                throw new InvalidDataException("步态周期无效");
            }
        }

        internal static Dictionary<string, Dictionary<string, SnowGait>> Decode(JToken value)
        {
            var result = new Dictionary<string, Dictionary<string, SnowGait>>(StringComparer.OrdinalIgnoreCase);
            if (value is not JObject { Count: > 0 and <= 512 } clips)
            {
                throw new InvalidDataException("缺少步态数据");
            }
            foreach (var pair in clips)
            {
                var key = pair.Key.Split('/');
                if (key.Length != 2 || key[0].Length != 3 || key[1] is not ("c02" or "c03" or "z3") ||
                    pair.Value is not JArray { Count: 3 } row || row[0].Type != JTokenType.Integer)
                {
                    throw new InvalidDataException("步态记录无效");
                }
                if (!result.TryGetValue(key[0], out var actions))
                {
                    actions = new Dictionary<string, SnowGait>(StringComparer.OrdinalIgnoreCase);
                    result.Add(key[0], actions);
                }
                actions.Add(key[1], new SnowGait(row));
            }
            return result;
        }
    }

    internal sealed class SnowSurface
    {
        internal string File;
        internal int Width;
        internal int Height;
        internal Vector2 Lower;
        internal Vector2 Upper;
        internal HashSet<string> Materials;
    }

    public sealed partial class SceneDetailLayer
    {
        internal SnowTracks Snow;
    }

    internal sealed partial class SceneDetailTextures
    {
        internal void PrepareSnow(SceneDetailLayer owner, PolyModelRenderer model, SnowSurface map)
        {
            if (!SystemInfo.SupportsTextureFormat(TextureFormat.RG16) || SystemInfo.graphicsShaderLevel < 35)
            {
                return;
            }
            var sources = new Dictionary<Texture, int>();
            foreach (var pair in model.SourceTextures)
            {
                if (map.Materials.Contains(pair.Key) && pair.Value?.NativeObject is Texture source)
                {
                    sources[source] = 0;
                }
            }
            if (sources.Count == 0)
            {
                return;
            }
            // A matching source can belong exclusively to replaced or shadow-only renderers.
            Texture2D mask = null;
            Texture2D noise = null;
            SnowTracks tracks = null;
            BindSurfaces(owner, model, sources, (material, _, _) =>
            {
                if (tracks == null)
                {
                    tracks = CreateSnow(owner, map, out mask, out noise);
                }
                material.EnableKeyword("PAL3_SNOW");
                material.SetTexture("_SnowField", mask);
                material.SetTexture("_Powder", noise);
                material.SetVector("_SnowOrigin", new Vector4(map.Lower.x, map.Lower.y, map.Upper.x, map.Upper.y));
                tracks.Bind(material);
            });
            owner.Snow = tracks;
        }

        private static SnowTracks CreateSnow(SceneDetailLayer owner, SnowSurface map, out Texture2D mask, out Texture2D noise)
        {
            var data = SnowCatalog.Read(map.File, map.Width * map.Height * 2);
            var powder = SnowCatalog.Read("Snow/Powder", 256 * 256 * 2);
            mask = owner.Own(new Texture2D(map.Width, map.Height, TextureFormat.RG16, false, true)
            {
                name = "Snow coverage",
                wrapMode = TextureWrapMode.Clamp
            });
            mask.SetPixelData(data, 0);
            mask.Apply(false, true);
            noise = owner.Own(new Texture2D(256, 256, TextureFormat.RG16, true, true)
            {
                name = "Snow grain",
                filterMode = FilterMode.Bilinear
            });
            noise.SetPixelData(powder, 0);
            noise.Apply(true, true);
            return new SnowTracks(owner, map, data);
        }
    }
}
