// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Services
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Abstraction;
    using Logging;

    /// <summary>
    /// Texture2D in-memory cache.
    /// </summary>
    public sealed class TextureCache : ITextureCache
    {
        private readonly Dictionary<string, (ITexture2D texture, bool hasAlphaChannel)> _textureCache = new();

        // Only retired world textures are eligible for eviction. A cache hit pins the
        // texture again until its owner leaves the scene, even if the budget is full.
        private readonly LinkedList<(string key, long bytes)> _unused = new();
        private readonly Dictionary<string, LinkedListNode<(string key, long bytes)>> _retired = new();
        private long _unusedBytes;

        public void Add(string key, ITexture2D texture, bool hasAlphaChannel)
        {
            if (texture == null) return;

            key = key.ToLowerInvariant();

            if (_textureCache.ContainsKey(key))
            {
                EngineLogger.LogError($"Texture {key} already existed in cache");
            }
            else
            {
                _textureCache[key] = (texture, hasAlphaChannel);
            }
        }

        public bool TryGet(string key, out (ITexture2D texture, bool hasAlphaChannel) texture)
        {
            key = key.ToLowerInvariant();

            if (!_textureCache.TryGetValue(key, out texture))
                return false;

            Untrack(key);
            if (!texture.texture.IsNativeObjectDisposed)
                return true;

            _textureCache.Remove(key);
            texture = default;
            return false;
        }

        public void RetireWhere(Func<string, bool> matches, long budgetBytes)
        {
            List<string> disposed = null;
            foreach (var entry in _textureCache)
            {
                if (!matches(entry.Key) || _retired.ContainsKey(entry.Key))
                    continue;
                ITexture2D texture = entry.Value.texture;
                if (texture.IsNativeObjectDisposed)
                {
                    (disposed ??= new List<string>()).Add(entry.Key);
                    continue;
                }
                // Approximate both the GPU mip chain and backing pixels, plus bookkeeping.
                long cost = 1024L + 8L * texture.Width * texture.Height;
                _retired.Add(entry.Key, _unused.AddLast((entry.Key, cost)));
                _unusedBytes += cost;
            }
            if (disposed != null)
            {
                foreach (string key in disposed)
                    _textureCache.Remove(key);
            }
            TrimUnused(budgetBytes);
        }

        private void Untrack(string key)
        {
            if (_retired.Count == 0 || !_retired.Remove(key, out var node))
                return;
            _unusedBytes -= node.Value.bytes;
            _unused.Remove(node);
        }

        private void DisposeTexture(string key)
        {
            Untrack(key);
            _textureCache[key].texture.Destroy();
            _textureCache.Remove(key);
        }

        public void TrimUnused(long budgetBytes = 0)
        {
            while (_unused.First is { } node && _unusedBytes > budgetBytes)
                DisposeTexture(node.Value.key);
        }

        public void DisposeWhere(Func<string, bool> matches)
        {
            foreach (string key in _textureCache.Keys.Where(matches).ToArray())
                DisposeTexture(key);
        }

        public void DisposeAll()
        {
            EngineLogger.Log($"Disposing {_textureCache.Count} cached textures");
            foreach ((ITexture2D texture, _) in _textureCache.Values)
            {
                texture.Destroy();
            }
            _textureCache.Clear();
            _retired.Clear();
            _unused.Clear();
            _unusedBytes = 0;
        }
    }
}