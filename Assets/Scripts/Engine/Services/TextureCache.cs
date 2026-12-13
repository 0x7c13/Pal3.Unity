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

            if (_textureCache.TryGetValue(key, out (ITexture2D texture, bool hasAlphaChannel) textureInCache))
            {
                texture = textureInCache;
                return true;
            }

            texture = default;
            return false;
        }

        public void DisposeWhere(Func<string, bool> matches)
        {
            foreach (string key in _textureCache.Keys.Where(matches).ToArray())
            {
                _textureCache[key].texture.Destroy();
                _textureCache.Remove(key);
            }
        }

        public void DisposeAll()
        {
            EngineLogger.Log($"Disposing {_textureCache.Count} cached textures");
            foreach ((ITexture2D texture, _) in _textureCache.Values)
            {
                texture.Destroy();
            }
            _textureCache.Clear();
        }
    }
}