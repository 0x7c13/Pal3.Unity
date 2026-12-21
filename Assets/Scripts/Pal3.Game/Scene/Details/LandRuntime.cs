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
    using Newtonsoft.Json.Linq;
    using Rendering.Renderer;
    using UnityEngine;

    internal sealed partial class ScenePack
    {
        internal const string LandAddress = "scene:/current/landform";

        internal static string VisualKey(ScnSceneInfo info) =>
            $"{GameConstants.AppName}/{info.CityName}/{info.SceneName}".ToLowerInvariant();
    }

    public sealed partial class ScenePackRule
    {
        private Dictionary<string, (string Name, int Start, int Size)> _land;

        internal void DecodeLand(ScenePack pack, JObject data)
        {
            _land = new();
            foreach (var pair in data)
            {
                if (pair.Value is not JArray { Count: 3 } item ||
                    item[0].Type != JTokenType.String || item[1].Type != JTokenType.Integer || item[2].Type != JTokenType.Integer ||
                    !pack.HasLandFile((string)item[0]) || (int)item[1] < 0 ||
                    (int)item[2] is < 4 or > 524288 || (int)item[1] > 2097152 - (int)item[2])
                {
                    throw new InvalidDataException("地形数据索引引用无效 " + pair.Key);
                }
                _land.Add(pair.Key, ((string)item[0], (int)item[1], (int)item[2]));
            }
            accepts = info => _land.ContainsKey(ScenePack.VisualKey(info));
        }

        internal BinaryReader ReadTerrain(ScenePack pack, ScnSceneInfo info)
        {
            var (name, start, size) = _land[ScenePack.VisualKey(info)];
            using var files = new ScenePack.SceneFiles();
            var bytes = files.Read(pack, name, 2097152);
            return bytes == null || bytes.Length - size < start ? null :
                new BinaryReader(new MemoryStream(bytes, start, size, false));
        }
    }

    internal sealed partial class ScenePack
    {
        internal bool HasLandFile(string name) => name != null && _sceneFiles.ContainsKey(name);
    }

    internal sealed partial class SceneDetailGeometry
    {
        internal int RimCount
        {
            get; private set;
        }

        internal int Sculpted
        {
            get; private set;
        }

        internal void PrepareTerrain(SceneDetailLayer owner, PolyModelRenderer model, BinaryReader reader, bool paintEnabled)
        {
            if (reader == null)
            {
                return;
            }
            var cuts = new Dictionary<(string, ulong), (List<(int, int, Vector3)> Edges, uint[] Paint, LandRim[] Rims)>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int total = 0;
            int entries = reader.ReadInt32();
            bool hasRims = entries == LandRim.Header;
            int remaining = 2 * LandRim.Budget;
            if (hasRims)
            {
                entries = reader.ReadInt32();
            }
            if (entries is <= 0 or > 4096)
            {
                return;
            }
            for (int i = 0; i < entries; i++)
            {
                string name = reader.ReadString();
                ulong signature = reader.ReadUInt64();
                int count = reader.ReadInt32();
                if (count is < 0 or > 5000 || (total += count) > 16000)
                {
                    return;
                }
                var edges = new List<(int, int, Vector3)>(count);
                for (int j = 0; j < count; j++)
                {
                    edges.Add((reader.ReadUInt16(), reader.ReadUInt16(),
                        new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle())));
                }
                int length = reader.ReadUInt16();
                if (reader.BaseStream.Length - reader.BaseStream.Position < length * 4)
                {
                    return;
                }
                if (!paintEnabled)
                {
                    reader.BaseStream.Position += length * 4;
                    length = 0;
                }
                var paint = new uint[length];
                for (int j = 0; j < paint.Length; j++)
                {
                    paint[j] = reader.ReadUInt32();
                }
                int size = hasRims ? reader.ReadUInt16() : 0;
                if (size > remaining || size * LandRim.Bytes > reader.BaseStream.Length - reader.BaseStream.Position)
                {
                    return;
                }
                if (size == 0 && edges.Count == 0 && paint.Length == 0)
                {
                    continue;
                }
                remaining -= size;
                var rims = new LandRim[size];
                for (int j = 0; j < size; j++)
                {
                    rims[j] = LandRim.Read(reader);
                }
                names.Add(name);
                if (!cuts.TryAdd((name.ToLowerInvariant(), signature), (edges, paint, rims)))
                {
                    return;
                }
            }
            if (cuts.Count == 0 || reader.BaseStream.Position != reader.BaseStream.Length)
            {
                return;
            }
            foreach (var (name, filter) in LandSource.Find(model, owner.Sources(model)))
            {
                if (!names.Contains(name) || owner.Replaced(filter.GetComponent<MeshRenderer>()))
                {
                    continue;
                }
                var source = filter.sharedMesh;
                var key = (name.ToLowerInvariant(), LandSource.Signature(source.vertices, source.triangles));
                if (!cuts.TryGetValue(key, out var edges))
                {
                    continue;
                }
                var revised = LandRefine.Build(owner, source, edges.Edges, edges.Paint, edges.Rims, paintEnabled);
                if (revised != null)
                {
                    _bindings.Add((filter, source, revised));
                    Sculpted++;
                    foreach (var rim in edges.Rims)
                    {
                        if (!rim.Wall)
                        {
                            RimCount++;
                        }
                    }
                }
            }
        }
    }
}
