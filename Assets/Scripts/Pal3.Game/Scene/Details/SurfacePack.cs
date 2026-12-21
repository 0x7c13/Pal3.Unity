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

    internal sealed partial class ScenePack
    {
        internal const string ArtAddress = "scene:/current/surfaceart";
        internal byte[] ArtAtlas;

        internal void DecodeArt(ScenePackRule rule, JObject data, Func<string, int, byte[]> read)
        {
            const int size = 12 * 256 * 256 * 4;
            ArtAtlas ??= read("Atlas.bytes", size);
            if (ArtAtlas.Length != size)
            {
                throw new InvalidDataException("材质图集尺寸错误");
            }
            rule.ArtKinds = new();
            foreach (var map in data)
            {
                var kinds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in (JObject)map.Value)
                {
                    if (item.Value.Type != JTokenType.Integer || (int)item.Value is < 0 or > 11)
                    {
                        throw new InvalidDataException("材质类别无效 " + item.Key);
                    }
                    kinds.Add(item.Key, (int)item.Value);
                }
                rule.ArtKinds.Add(map.Key, kinds);
            }
            rule.accepts = info => rule.ArtKinds.ContainsKey(VisualKey(info));
        }
    }

    public sealed partial class ScenePackRule
    {
        internal Dictionary<string, Dictionary<string, int>> ArtKinds;
    }
}
