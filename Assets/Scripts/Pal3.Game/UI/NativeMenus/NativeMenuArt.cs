// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using Core.DataReader;
    using Core.DataReader.Ui;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Core.Implementation;
    using global::Pal3.ResourceBrowser;
    using UnityEngine;

    internal sealed class NativeMenuArt : IDisposable
    {
        private readonly string _dataRoot;
        private readonly int _codepage;
        private readonly Func<string, bool> _fileExists;
        private readonly Func<string, ITextureResourceProvider> _createProvider;
        private readonly Dictionary<string, UiAtlasEntry> _entries;
        private readonly Dictionary<string, ITexture2D> _textures = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(string, int, Rect?), Sprite> _sprites = new();
        private readonly Dictionary<string, Sprite> _frameSprites = new();
        private readonly List<Texture2D> _frameTextures = new();
        private readonly HashSet<Texture2D> _isolatedTextures = new();
        private ResourceCatalog _models;
        private NativeMenuItemThumbnails _itemThumbnails;
        private bool _disposed;

        internal ResourceCatalog Models
        {
            get
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(NativeMenuArt));
                }

                return _models ??= ResourceCatalog.OpenBaseDataByPath(_dataRoot, _codepage);
            }
        }

        internal NativeMenuArt(GameResourceProvider resources) : this(resources.DataRoot, resources.Codepage,
            resources.FileExists, resources.ReadBaseDataText,
            path => resources.CreateTextureResourceProvider(path, useCache: false, usage: TextureUsage.Sprite))
        {
        }

        internal NativeMenuArt(ResourceCatalog resources) : this(resources.Root, resources.Codepage,
            resources.FileSystem.FileExists,
            path => Encoding.GetEncoding(resources.Codepage).GetString(resources.FileSystem.ReadAllBytes("basedata.cpk\\" + path)),
            path => new TextureProvider(resources.FileSystem, new TextureLoaderFactory(), new UnityTextureFactory(), path, usage: TextureUsage.Sprite))
        {
        }

        private NativeMenuArt(string dataRoot, int codepage, Func<string, bool> fileExists,
            Func<string, string> readText, Func<string, ITextureResourceProvider> createProvider)
        {
            _dataRoot = dataRoot;
            _codepage = codepage;
            _fileExists = fileExists;
            _createProvider = createProvider;
#if PAL3
            _entries = UiAtlas.ReadTli(readText("ui\\UILib\\UI_opt.tli"));
#elif PAL3A
            _entries = UiAtlas.ReadUiArtist(readText("ui\\UIArtist.plug"));
#endif
        }

        internal bool Contains(string path) => _entries.ContainsKey(UiAtlasEntry.Normalize(path)) ||
            _fileExists("basedata.cpk\\" + path) ||
            _fileExists("basedata.cpk\\" + Path.ChangeExtension(path, ".dds"));

        internal bool ContainsAtlasEntry(string path) =>
            !string.IsNullOrEmpty(path) && _entries.ContainsKey(UiAtlasEntry.Normalize(path));

        internal NativeMenuItemThumbnails ItemThumbnails =>
            _itemThumbnails ??= new NativeMenuItemThumbnails(() => Models, _codepage);

        internal Texture GetItemThumbnail(string modelPath, string textureOverride) =>
            ItemThumbnails.Get(modelPath, textureOverride).Texture;

        internal void ResetThumbnailBindings() => _itemThumbnails?.ResetBindings();

        internal void ReleasePageThumbnails() => _itemThumbnails?.ReleasePage();

        internal void ReleaseInactiveThumbnails(bool pageVisible) => _itemThumbnails?.ReleaseInactive(pageVisible);

        internal bool ResumeSuspendedThumbnails() => _itemThumbnails?.ResumeSuspended() == true;

        internal Sprite Get(string path, int border = 0, Rect? crop = null)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            path = UiAtlasEntry.Normalize(path);
            if (_sprites.TryGetValue((path, border, crop), out Sprite sprite))
                return sprite;
            string file;
            Rect rectangle;
            if (_entries.TryGetValue(path, out UiAtlasEntry entry))
            {
                file = "ui\\UILib\\" + entry.Library;
                rectangle = new Rect(entry.X, entry.LibraryHeight - entry.Y - entry.Height, entry.Width, entry.Height);
            }
            else
            {
                if (!Contains(path))
                    return null;
                file = path;
                rectangle = default;
            }
            if (!_textures.TryGetValue(file, out ITexture2D texture))
            {
                int split = file.LastIndexOf('\\');
                var provider = _createProvider("basedata.cpk\\" + file[..(split + 1)]);
                texture = provider.GetTexture(file[(split + 1)..]) ?? throw new InvalidDataException("Missing menu artwork: " + file);
                texture.SetWrapMode(Engine.Core.Abstraction.WrapMode.Clamp);
                _textures.Add(file, texture);
            }
            if (rectangle == default)
            {
                rectangle = new Rect(0, 0, texture.Width, texture.Height);
            }
            // Atlas entries can contain the same transparent padding as standalone artwork.
            if (border > 0 && crop == null)
                rectangle = GetVisibleBounds(texture, rectangle);
            if (crop is { } region)
            {
                if (region.xMin < 0 || region.yMin < 0 || region.width <= 0 || region.height <= 0 ||
                    region.xMax > rectangle.width || region.yMax > rectangle.height)
                    throw new InvalidDataException("Invalid menu artwork crop: " + path);
                rectangle = new Rect(rectangle.x + region.x, rectangle.y + region.y, region.width, region.height);
            }
            float edge = Mathf.Min(border, Mathf.Min(rectangle.width, rectangle.height) * .5f);
            Texture2D spriteTexture = (Texture2D)texture.NativeObject;
            Rect spriteRect = rectangle;
            if (IsSubRegion(texture, rectangle) && HasOpaqueAtlasNeighbor(texture, rectangle))
            {
                spriteTexture = IsolateAtlasRegion(texture, rectangle);
                spriteRect = new Rect(0f, 0f, rectangle.width, rectangle.height);
            }

            sprite = Sprite.Create(spriteTexture, spriteRect, Vector2.one * .5f, 100, 0,
                SpriteMeshType.FullRect, Vector4.one * edge);
            sprite.name = path;
            _sprites.Add((path, border, crop), sprite);
            return sprite;
        }

        private static bool IsSubRegion(ITexture2D texture, Rect region)
        {
            return (int)region.x > 0 ||
                (int)region.y > 0 ||
                (int)region.width < texture.Width ||
                (int)region.height < texture.Height;
        }

        private static bool HasOpaqueAtlasNeighbor(ITexture2D texture, Rect region)
        {
            int xMin = (int)region.x;
            int yMin = (int)region.y;
            int xMax = xMin + (int)region.width;
            int yMax = yMin + (int)region.height;

            int leftX = xMin - 1;
            int rightX = xMax;
            int bottomY = yMin - 1;
            int topY = yMax;

            int scanYStart = Math.Max(0, bottomY);
            int scanYEnd = Math.Min(texture.Height - 1, topY);
            if (leftX >= 0)
            {
                for (int y = scanYStart; y <= scanYEnd; y++)
                {
                    if (texture.GetPixel(leftX, y).a > 0f)
                    {
                        return true;
                    }
                }
            }

            if (rightX < texture.Width)
            {
                for (int y = scanYStart; y <= scanYEnd; y++)
                {
                    if (texture.GetPixel(rightX, y).a > 0f)
                    {
                        return true;
                    }
                }
            }

            int scanXStart = Math.Max(0, xMin);
            int scanXEnd = Math.Min(texture.Width - 1, xMax - 1);
            if (bottomY >= 0)
            {
                for (int x = scanXStart; x <= scanXEnd; x++)
                {
                    if (texture.GetPixel(x, bottomY).a > 0f)
                    {
                        return true;
                    }
                }
            }

            if (topY < texture.Height)
            {
                for (int x = scanXStart; x <= scanXEnd; x++)
                {
                    if (texture.GetPixel(x, topY).a > 0f)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private Texture2D IsolateAtlasRegion(ITexture2D source, Rect region)
        {
            int xMin = (int)region.x;
            int yMin = (int)region.y;
            int width = (int)region.width;
            int height = (int)region.height;

            Color[] pixels;
            if (source.NativeObject is Texture2D nativeTexture && nativeTexture.isReadable)
            {
                pixels = nativeTexture.GetPixels(xMin, yMin, width, height);
            }
            else
            {
                pixels = new Color[width * height];
                for (int y = 0; y < height; y++)
                {
                    int rowOffset = y * width;
                    for (int x = 0; x < width; x++)
                    {
                        (float r, float g, float b, float a) pixel = source.GetPixel(xMin + x, yMin + y);
                        pixels[rowOffset + x] = new Color(pixel.r, pixel.g, pixel.b, pixel.a);
                    }
                }
            }

            Texture2D isolated = new(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            isolated.SetPixels(pixels);
            isolated.Apply();
            _frameTextures.Add(isolated);
            _isolatedTextures.Add(isolated);
            return isolated;
        }

        internal Sprite Frame(string path)
        {
            if (_frameSprites.TryGetValue(path, out Sprite cached))
                return cached;
            Sprite original = Get(path);
            if (original == null)
                return null;
            Rect rect = original.rect;
            Color[] pixels = original.texture.GetPixels((int)rect.x, (int)rect.y, (int)rect.width, (int)rect.height);
            for (int i = 0; i < pixels.Length; i++)
                if (Mathf.Max(pixels[i].r, Mathf.Max(pixels[i].g, pixels[i].b)) <= 24f / 255)
                    pixels[i].a = 0;
            var texture = new Texture2D((int)rect.width, (int)rect.height, TextureFormat.RGBA32, false);
            texture.SetPixels(pixels);
            texture.Apply();
            _frameTextures.Add(texture);
            Sprite frame = Sprite.Create(texture, new Rect(0, 0, rect.width, rect.height), Vector2.one * .5f, 100);
            _frameSprites.Add(path, frame);
            return frame;
        }

        private static Rect GetVisibleBounds(ITexture2D texture, Rect region)
        {
            int left = (int)region.xMax, bottom = (int)region.yMax, right = -1, top = -1;
            for (int y = (int)region.y; y < (int)region.yMax; y++)
            {
                for (int x = (int)region.x; x < (int)region.xMax; x++)
                {
                    if (texture.GetPixel(x, y).a <= 0f)
                        continue;
                    left = Math.Min(left, x);
                    bottom = Math.Min(bottom, y);
                    right = Math.Max(right, x);
                    top = Math.Max(top, y);
                }
            }
            return right < left ? region :
                new Rect(left, bottom, right - left + 1, top - bottom + 1);
        }

        internal bool Hit(Sprite sprite, Vector2 uv)
        {
            if (sprite == null || uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1)
                return false;
            if (_isolatedTextures.Contains(sprite.texture))
            {
                Rect rect = sprite.rect;
                int x = (int)rect.x + Mathf.Clamp((int)(uv.x * rect.width), 0, (int)rect.width - 1);
                int y = (int)rect.y + Mathf.Clamp((int)(uv.y * rect.height), 0, (int)rect.height - 1);
                return sprite.texture.GetPixel(x, y).a >= 6 / 255f;
            }

            foreach (ITexture2D texture in _textures.Values)
            {
                if (!ReferenceEquals(texture.NativeObject, sprite.texture))
                    continue;
                Rect rect = sprite.rect;
                int x = (int)rect.x + Mathf.Clamp((int)(uv.x * rect.width), 0, (int)rect.width - 1);
                int y = (int)rect.y + Mathf.Clamp((int)(uv.y * rect.height), 0, (int)rect.height - 1);
                return texture.GetPixel(x, y).a >= 6 / 255f;
            }
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (Sprite sprite in _sprites.Values)
            {
                sprite.Destroy();
            }

            _sprites.Clear();
            foreach (Sprite frame in _frameSprites.Values)
                frame.Destroy();
            _frameSprites.Clear();
            foreach (Texture2D texture in _frameTextures)
                texture.Destroy();
            _frameTextures.Clear();
            _isolatedTextures.Clear();
            foreach (ITexture2D texture in _textures.Values)
            {
                texture.Destroy();
            }

            _textures.Clear();
            _itemThumbnails?.Dispose();
            _itemThumbnails = null;
            _models?.Dispose();
            _models = null;
        }
    }
}
