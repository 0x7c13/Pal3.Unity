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
        // Front-facing slight 3/4 view: MV3 actors face +Z in Unity, so yaw 180 looks straight at them.
        private const float DefaultPreviewYaw = 160f;
        private const float DefaultPreviewPitch = 12f;

        private const int ThumbnailSize = 128;
        private const int CacheCapacity = 256;

        private readonly Func<ResourceCatalog> _openCatalog;
        private ResourceCatalog _catalog;
        private Entry _catalogFailure;

        internal bool CatalogUnavailable => _catalogFailure != null;

        internal bool CanRetryCatalog => _catalogFailure == null || _catalogFailure.NeedsRender;

        private readonly int _codepage;
        private readonly Dictionary<Key, Entry> _entries = new();
        private readonly HashSet<Texture> _boundTextures = new();
        private long _access;
        private long _page;

        internal Func<ResourceCatalog, ResourceModelPreview> CreatePreview { get; set; } = ResourceModelPreview.CreateUnscaledPreview;

        internal Func<RenderTexture, bool> CreateTarget { get; set; } = static target => target.Create();

        private readonly struct Key : IEquatable<Key>
        {
            private readonly string _model;
            private readonly string _skin;

            internal Key(string model, string skin)
            {
                _model = model.Replace('/', '\\');
                _skin = skin?.Replace('/', '\\') ?? string.Empty;
            }

            public bool Equals(Key other) => StringComparer.OrdinalIgnoreCase.Equals(_model, other._model) &&
                StringComparer.OrdinalIgnoreCase.Equals(_skin, other._skin);

            public override bool Equals(object obj) => obj is Key other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(_model), StringComparer.OrdinalIgnoreCase.GetHashCode(_skin));
        }

        private sealed class Entry
        {
            internal RenderTexture Texture;
            internal double RetryAt;

            private int _failures;
            internal long LastAccess;
            internal long Page;

            // Persistent GPU failures must not rebuild an isolated scene every
            // few seconds. A new page or a return to the app starts a fresh series.
            internal void ScheduleRetry()
            {
                Texture = null;
                RetryAt = Time.unscaledTimeAsDouble + RetryDelay(_failures++);
            }

            internal bool ResumeIfSuspended()
            {
                if (!double.IsPositiveInfinity(RetryAt))
                    return false;
                _failures = 0;
                RetryAt = Time.unscaledTimeAsDouble;
                return true;
            }

            // A missing model has no managed texture. A destroyed Unity object
            // still has a managed reference and needs a replacement.
            internal bool NeedsRender => Texture is null
                ? RetryAt > 0 && Time.unscaledTimeAsDouble >= RetryAt
                : Texture == null || !Texture.IsCreated();
        }

        internal NativeMenuItemThumbnails(Func<ResourceCatalog> openCatalog, int codepage)
        {
            _openCatalog = openCatalog;
            _codepage = codepage;
        }

        // All models share one archive. A failed mount must not trigger a fresh
        // directory scan for every visible icon or stop the rest of the page.
        private bool TryOpenCatalog()
        {
            if (_catalogFailure != null && !_catalogFailure.NeedsRender)
                return false;
            try
            {
                _catalog = _openCatalog();
                _catalogFailure = null;
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or
                InvalidOperationException or ArgumentException or NotSupportedException or OverflowException or FormatException)
            {
                Debug.LogWarning($"Unable to open item thumbnail catalog: {error.Message}");
                (_catalogFailure ??= new Entry()).ScheduleRetry();
                return false;
            }
        }

        // A null texture with no retry time is a known missing resource.
        internal (Texture Texture, double RetryAt) Get(string modelPath, string textureOverride, ResourceModelPreview initialView = null)
        {
            if (string.IsNullOrEmpty(modelPath))
                return default;
            if (_catalog == null && !TryOpenCatalog())
                return (null, _catalogFailure.RetryAt);
            var key = new Key(modelPath, textureOverride);
            if (_entries.TryGetValue(key, out Entry entry) && entry.Page != _page)
                entry.ResumeIfSuspended();
            if (entry == null || entry.NeedsRender)
            {
                if (entry == null)
                    Trim(CacheCapacity - 1);
                else
                    _entries.Remove(key); // Render takes ownership, including on failure.
                var rendered = Render(modelPath, textureOverride, entry?.Texture, initialView);
                if (rendered == null)
                {
                    // All visible copies share one retry schedule. Use the frame clock
                    // so even a slow draw cannot cause a second attempt this frame.
                    entry ??= new Entry();
                    entry.ScheduleRetry();
                }
                else
                    entry = rendered;
                _entries.Add(key, entry);
            }

            entry.LastAccess = ++_access;
            entry.Page = _page;
            return (entry.Texture, entry.RetryAt);
        }

        // The old page is inactive before this call. Its textures can now be evicted safely.
        internal void ReleasePage()
        {
            _boundTextures.Clear();
            _page++;
            _catalogFailure?.ResumeIfSuspended();
            Trim(CacheCapacity);
        }

        internal bool ResumeSuspended()
        {
            if (_catalogFailure != null)
                return _catalogFailure.ResumeIfSuspended();
            bool resumed = false;
            foreach (var entry in _entries.Values)
                if (entry.Page == _page)
                    resumed |= entry.ResumeIfSuspended();
            return resumed;
        }

        internal void ResetBindings() => _boundTextures.Clear();

        internal void KeepBound(Texture texture) => _boundTextures.Add(texture);

        // Keep retry and missing-resource state for this page, but only pin
        // textures that still have a visible consumer (possibly behind a modal).
        private bool CanEvict(Entry entry) =>
            entry.Page != _page || entry.Texture is not null && !_boundTextures.Contains(entry.Texture);

        internal void ReleaseInactive(bool pageVisible)
        {
            if (!pageVisible)
            {
                Clear();
                return;
            }

            // Collect keys once instead of repeatedly searching for the oldest entry.
            List<Key> unused = null;
            foreach (var pair in _entries)
            {
                if (CanEvict(pair.Value))
                    (unused ??= new List<Key>()).Add(pair.Key);
            }
            if (unused == null)
                return;
            foreach (Key key in unused)
            {
                if (_entries.Remove(key, out var entry))
                    Release(entry.Texture);
            }
        }

        private void Trim(int capacity)
        {
            while (_entries.Count > capacity)
            {
                Key oldestKey = default;
                long oldestAccess = long.MaxValue;
                foreach (var pair in _entries)
                {
                    if (pair.Value.LastAccess < oldestAccess && CanEvict(pair.Value))
                    {
                        oldestKey = pair.Key;
                        oldestAccess = pair.Value.LastAccess;
                    }
                }

                // Visible images can exceed the soft limit.
                if (oldestAccess == long.MaxValue)
                    return;
                Release(_entries[oldestKey].Texture);
                _entries.Remove(oldestKey);
            }
        }

        private static readonly float[] RetryDelays = { .125f, .25f, .5f, 1f, 2f };

        private static double RetryDelay(int attempt) =>
            attempt < RetryDelays.Length ? RetryDelays[attempt] : double.PositiveInfinity;

        private static bool IsTransientFailure(Exception error) =>
            error is UnityException or InvalidOperationException or UnauthorizedAccessException ||
            error is IOException and not (EndOfStreamException or FileNotFoundException or DirectoryNotFoundException);

        private static string ResolveTextureOverride(ResourceCatalog catalog, string modelPath, string textureOverride)
        {
            if (string.IsNullOrWhiteSpace(textureOverride))
            {
                return null;
            }

            string normalized = textureOverride.Replace('/', '\\');
            string directory = ResourceModelPreview.DirectoryOf(modelPath);
            string candidate = normalized.Contains('\\')
                ? normalized
                : ResourceModelPreview.CombinePath(directory, normalized);
            string dds = Path.ChangeExtension(candidate, ".dds");
            if (catalog.Find(dds) != null || catalog.Find(candidate) != null)
            {
                return normalized.Contains('\\') ? ResourceModelPreview.FileName(normalized) : normalized;
            }

            return null;
        }

        // The grid keeps only a thumbnail. A single live model belongs to the inspection view.
        internal ResourceModelPreview OpenModel(string modelPath, string textureOverride)
        {
            if (string.IsNullOrEmpty(modelPath) || _catalog == null && !TryOpenCatalog())
                return null;
            ResourceEntry entry = _catalog.Find(modelPath);
            if (entry == null)
                return null;
            object model = ResourceFormats.Read(entry, _catalog.Read(entry), _codepage);
            var preview = CreatePreview(_catalog);
            try
            {
                preview.Load(entry, model, ResolveTextureOverride(_catalog, entry.Path, textureOverride));
                preview.FrameInitialPerspective(DefaultPreviewYaw,
                    DefaultPreviewPitch, 1f, padding: 1.08f);
                // Flat meshes such as throwing rings and folded robes lie in the XZ plane.
                // Start above them so their icons and inspection view show the decorated face.
                var size = preview.InitialBounds.size;
                if (size.y < Mathf.Max(size.x, size.z) * .34f)
                    preview.SetOrbit(size.z > 1.4f * size.x ? 170 : 95, 71);
                preview.HideFromRuntimeCameras();
                return preview;
            }
            catch
            {
                preview.Dispose();
                throw;
            }
        }

        // A missing model is permanent. Transient read and drawing failures return null.
        private Entry Render(string modelPath, string textureOverride, RenderTexture thumbnail, ResourceModelPreview initialView)
        {
            bool completed = false;
            try
            {
                using (var owned = initialView == null ? OpenModel(modelPath, textureOverride) : null)
                {
                    var preview = initialView ?? owned;
                    if (preview == null)
                        return new Entry();
                    if (!Draw(preview, modelPath, textureOverride, ref thumbnail))
                        return null;
                }
                completed = true;
                return new Entry { Texture = thumbnail };
            }
            catch (Exception error) when (IsTransientFailure(error))
            {
                // GPU resources can fail during preview creation or upload as well as drawing.
                Debug.LogWarning($"Unable to draw item thumbnail '{modelPath}': {error.Message}");
                return null;
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or
                ArgumentException or FormatException or OverflowException)
            {
                // Unsupported formats and invalid input will not improve on a timer.
                Debug.LogWarning($"Unable to render item thumbnail '{modelPath}': {exception.Message}");
                return new Entry();
            }
            finally
            {
                if (!completed)
                    Release(thumbnail);
            }
        }

        private bool Draw(ResourceModelPreview preview, string modelPath, string textureOverride, ref RenderTexture thumbnail)
        {
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture rendered = preview.RenderIsolated(ThumbnailSize, ThumbnailSize, Color.clear);
                if (rendered == null || !rendered.IsCreated())
                    return false;
                // Recreate a released texture in place for all its RawImages.
                if (thumbnail == null)
                {
                    thumbnail = new RenderTexture(ThumbnailSize, ThumbnailSize, 0, RenderTextureFormat.ARGB32)
                    {
                        name = "Item thumbnail " + modelPath + " " + textureOverride,
                        hideFlags = HideFlags.HideAndDontSave,
                        filterMode = FilterMode.Trilinear,
                        wrapMode = TextureWrapMode.Clamp,
                        useMipMap = true,
                        autoGenerateMips = false,
                    };
                }
                if (!CreateTarget(thumbnail))
                    return false;
                Graphics.Blit(rendered, thumbnail);
                thumbnail.GenerateMips();
                return true;
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        private static void Release(RenderTexture texture)
        {
            if (texture == null)
                return;
            texture.Release();
            texture.Destroy();
        }

        public void Dispose() => Clear();

        private void Clear()
        {
            foreach (Entry entry in _entries.Values)
                Release(entry.Texture);
            _boundTextures.Clear();
            _entries.Clear();
            _catalogFailure = null;
        }
    }
}
