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
    using Newtonsoft.Json.Linq;
    using UnityEngine;

    // Only the build can reserve an ID. An imported manifest cannot grant itself built-in status.
    internal sealed class ScenePackBundle
    {
        private readonly Dictionary<string, string> _hashes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ScenePack.Info> _summaries = new(StringComparer.Ordinal);
        private readonly string _cache;
        private readonly Func<string, byte[]> _read;

        internal IEnumerable<string> Ids => _hashes.Keys;

        internal ScenePackBundle(string cache, byte[] index, Func<string, byte[]> read, SceneCatalog catalog)
        {
            _cache = Path.Combine(cache, "Pal3Packs", GameConstants.AppName);
            _read = read;
            foreach (var item in ScenePack.Document(index).Properties())
            {
                string hash = ScenePack.Text(item.Value["hash"]);
                if (!ScenePackTarget.ValidId(item.Name) || hash.Length != 64 || !hash.All(Uri.IsHexDigit))
                {
                    throw new InvalidDataException("内置插件清单无效");
                }
                _hashes.Add(item.Name, hash);
                var row = item.Value;
                _summaries.Add(item.Name, new ScenePack.Info(
                    Version.Parse(ScenePack.Text(row["version"])), (bool)row["universal"],
                    ScenePack.Text(row["title"], item.Name), (string)row["description"] ?? "",
                    row["entries"] is JArray entries && entries.Count > 0 && entries.All(entry =>
                        catalog.Supports(ScenePack.Text(entry["target"]), ScenePack.Text(entry["mode"], "replace"))),
                    row["entries"]?.Select(entry => ScenePack.Text(entry["target"])).ToArray() ?? Array.Empty<string>()));
            }
        }

        internal static ScenePackBundle FromResources()
        {
            byte[] index = ReadResource(GameConstants.AppName);
            return index == null ? null : new ScenePackBundle(Application.temporaryCachePath, index, ReadResource, ScenePack.Catalog);
        }

        private static byte[] ReadResource(string name)
        {
            var asset = Resources.Load<TextAsset>("Pal3Packs/" + name);
            if (asset == null)
            {
                return null;
            }
            try
            {
                return asset.bytes;
            }
            finally
            {
                Resources.UnloadAsset(asset);
            }
        }

        internal ScenePack.Info Inspect(string id) => _summaries[id];

        internal string Hash(string id) => _hashes.TryGetValue(id, out string hash) ? hash : null;

        internal string PathFor(string id) => Path.Combine(_cache, id, _hashes[id] + ScenePackTarget.Suffix);

        // Only the main thread can acquire bytes from Resources. Both synchronous
        // recovery and startup staging verify this private snapshot before decoding.
        internal byte[] ReadBytes(string id) => _read(_hashes[id]);

        internal void Verify(string id, byte[] bytes)
        {
            if (bytes == null || bytes.Length > ScenePack.MaximumBytes || ScenePack.Digest(bytes) != _hashes[id])
            {
                throw new InvalidDataException("内置插件缺失或内容不符 " + id);
            }
        }
    }
}
