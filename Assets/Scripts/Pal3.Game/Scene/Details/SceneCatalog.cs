// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using Newtonsoft.Json.Linq;

    // Only trusted build modules supply handlers. A manifest selects a registered address.
    internal sealed class SceneCapability
    {
        internal delegate void Decoder(ScenePack pack, ScenePackRule rule, string path, JObject data, Func<string, int, byte[]> read);

        internal delegate void FinalizeGroup(ScenePack pack, ScenePackRule[] rules, Func<string, int, byte[]> read, Func<string, bool> exists);

        internal readonly FinalizeGroup Finish;
        internal readonly string Target;
        internal readonly bool Layered;
        internal readonly bool Merge;
        internal readonly bool Append;
        internal readonly Decoder Decode;

        internal SceneCapability(string target, bool layered, Decoder decode, bool merge = false, bool append = false, FinalizeGroup finish = null)
        {
            const string prefix = "scene:/current/";
            if (target == null || !target.StartsWith(prefix, StringComparison.Ordinal) || !ScenePackScope.Code(target[prefix.Length..]))
            {
                throw new ArgumentException("无效的场景处理器地址", nameof(target));
            }
            Target = target;
            Layered = layered;
            Decode = decode ?? throw new ArgumentNullException(nameof(decode));
            Merge = merge;
            Append = append;
            Finish = finish;
        }

        internal bool Supports(string mode) => mode switch
        {
            "replace" or "disable" => true,
            "merge" => Merge,
            "add" => Append,
            _ => false
        };
    }

    internal sealed class SceneCatalog
    {
        private readonly Dictionary<string, SceneCapability> _handlers = new(StringComparer.Ordinal);

        internal SceneCatalog(IEnumerable<SceneCapability> handlers)
        {
            foreach (var handler in handlers)
            {
                _handlers.Add(handler.Target, handler);
            }
        }

        internal bool HasCapabilities => _handlers.Count != 0;

        internal bool Contains(string target) => _handlers.ContainsKey(target);

        internal bool Supports(string target, string mode) =>
            _handlers.TryGetValue(target, out var handler) && handler.Supports(mode);

        internal SceneCapability Resolve(string target) => _handlers.TryGetValue(target, out var handler)
            ? handler : throw new NotSupportedException("当前构建不支持场景目标 " + target);
    }
}
