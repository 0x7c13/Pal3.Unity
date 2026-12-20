// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.IO;
    using Newtonsoft.Json.Linq;
    using UnityEngine;

    // Cumulative retained fractions. Zero bands explicitly request full detail.
    internal sealed class SceneLod
    {
        private readonly (int End, int Threshold)[] _bands;

        internal SceneLod(params (int End, float Keep)[] bands)
        {
            if (bands.Length > 4)
            {
                throw new InvalidDataException("最多支持四级距离过渡");
            }
            _bands = new (int, int)[bands.Length];
            for (int i = 0; i < bands.Length; i++)
            {
                var (end, keep) = bands[i];
                if (end is < 4 or > 256 || !(keep is >= 0 and <= 1) ||
                    i > 0 && (end <= bands[i - 1].End || keep >= bands[i - 1].Keep))
                {
                    throw new InvalidDataException("距离须递增，保留比例须递减");
                }
                _bands[i] = (end, (int)((1 - keep) * 256 + .5f));
            }
        }

        internal static SceneLod Read(JToken token)
        {
            if (token is not JArray rows || rows.Count > 4)
            {
                throw new InvalidDataException("无效的 lod 数组");
            }
            var bands = new (int, float)[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i] is not JObject row || row.Count != 2 || row["end"]?.Type != JTokenType.Integer ||
                    row["keep"]?.Type is not (JTokenType.Integer or JTokenType.Float))
                {
                    throw new InvalidDataException("lod 需要 end 和 keep");
                }
                bands[i] = ((int)row["end"], (float)row["keep"]);
            }
            return new SceneLod(bands);
        }

        // Stable across camera motion, render passes and changes in the order of prototypes.
        internal int EndAt(Vector3 root)
        {
            uint x = unchecked((uint)Mathf.RoundToInt(root.x * 256));
            uint z = unchecked((uint)Mathf.RoundToInt(root.z * 256));
            uint rank = unchecked(x * 0x9e3779b9u ^ z * 0x85ebca6bu);
            rank = unchecked((rank ^ (rank >> 16)) * 0x7feb352du);
            rank = (rank ^ (rank >> 15)) & 255;
            foreach (var band in _bands)
            {
                if (rank < band.Threshold)
                {
                    return band.End;
                }
            }
            return 0;
        }
    }
}
