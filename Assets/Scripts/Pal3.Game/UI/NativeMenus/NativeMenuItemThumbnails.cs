// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Engine.Extensions;
    using global::Pal3.ResourceBrowser;
    using UnityEngine;

    // Owned by one menu's resource set, so variants and data directories never share thumbnails.
    internal sealed class NativeMenuItemThumbnails : IDisposable
    {
        private const int ThumbnailSize = 128;
        private const int CacheCapacity = 256;

        private readonly ResourceCatalog _catalog;
        private readonly int _codepage;
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private long _access;
        private long _page;

        private sealed class Entry
        {
            internal RenderTexture Texture;
            internal long LastAccess;
            internal long Page;
        }

        internal NativeMenuItemThumbnails(ResourceCatalog catalog, int codepage)
        {
            _catalog = catalog;
            _codepage = codepage;
        }

        internal Texture Get(string modelPath, string textureOverride)
        {
            string key = modelPath.Replace('/', '\\') + "|" + textureOverride?.Replace('/', '\\');
            if (!_entries.TryGetValue(key, out Entry entry) || entry.Texture != null && !entry.Texture.IsCreated())
            {
                if (entry == null)
                    Trim(CacheCapacity - 1);
                else
                    _entries.Remove(key); // Render takes ownership, including on failure.
                entry = Render(modelPath, textureOverride, entry?.Texture);
                if (entry == null)
                    return null;
                _entries.Add(key, entry);
            }

            entry.LastAccess = ++_access;
            entry.Page = _page;
            return entry.Texture;
        }

        // The old page is inactive before this call. Its textures can now be evicted safely.
        internal void ReleasePage()
        {
            _page++;
            Trim(CacheCapacity);
        }

        private void Trim(int capacity)
        {
            while (_entries.Count > capacity)
            {
                string oldestKey = null;
                long oldestAccess = long.MaxValue;
                foreach (var pair in _entries)
                {
                    if (pair.Value.Page != _page && pair.Value.LastAccess < oldestAccess)
                    {
                        oldestKey = pair.Key;
                        oldestAccess = pair.Value.LastAccess;
                    }
                }

                // Keep every texture referenced by the current page, including off-screen rows.
                if (oldestKey == null)
                    return;
                Release(_entries[oldestKey].Texture);
                _entries.Remove(oldestKey);
            }
        }

        // An empty entry caches a missing model. A null result is not cacheable.
        private Entry Render(string modelPath, string textureOverride, RenderTexture thumbnail)
        {
            bool completed = false;
            try
            {
                ResourceEntry entry = _catalog.Find(modelPath);
                if (entry == null)
                    return new Entry();
                object model = ResourceFormats.Read(entry, _catalog.Read(entry), _codepage);
                using var preview = ResourceModelPreview.CreateUnscaledPreview(_catalog);
                preview.Load(entry, model, NativeMenuModelPreview.ResolveTextureOverride(_catalog, entry.Path, textureOverride));
                preview.FramePerspective(NativeMenuModelPreview.DefaultPreviewYaw,
                    NativeMenuModelPreview.DefaultPreviewPitch, 1f, padding: 1.08f);
                preview.HideFromRuntimeCameras();
                RenderTexture previous = RenderTexture.active;
                try
                {
                    RenderTexture rendered = preview.RenderIsolated(ThumbnailSize, ThumbnailSize, Color.clear);
                    // Recreate in place so all RawImages sharing this icon recover.
                    thumbnail ??= new RenderTexture(ThumbnailSize, ThumbnailSize, 0, RenderTextureFormat.ARGB32)
                    {
                        name = "Item thumbnail " + modelPath + " " + textureOverride,
                        hideFlags = HideFlags.HideAndDontSave,
                        filterMode = FilterMode.Trilinear,
                        wrapMode = TextureWrapMode.Clamp,
                        useMipMap = true,
                        autoGenerateMips = false,
                    };
                    if (!thumbnail.Create())
                        return null;
                    Graphics.Blit(rendered, thumbnail);
                    thumbnail.GenerateMips();
                    completed = true;
                    return new Entry { Texture = thumbnail };
                }
                catch (Exception error) when (error is UnityException or InvalidOperationException or ArgumentException or NotSupportedException)
                {
                    // Keep the remaining icons and input responsive during device recovery.
                    Debug.LogWarning($"Unable to draw item thumbnail '{modelPath}': {error.Message}");
                    return null;
                }
                finally
                {
                    RenderTexture.active = previous;
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException)
            {
                // Cache the absence too; never display the model's unwrapped texture as an icon.
                Debug.LogWarning($"Unable to render item thumbnail '{modelPath}': {exception.Message}");
                return new Entry();
            }
            finally
            {
                if (!completed)
                    Release(thumbnail);
            }
        }

        private static void Release(RenderTexture texture)
        {
            if (texture == null)
                return;
            texture.Release();
            texture.Destroy();
        }

        public void Dispose()
        {
            foreach (Entry entry in _entries.Values)
                Release(entry.Texture);
            _entries.Clear();
        }
    }
}
