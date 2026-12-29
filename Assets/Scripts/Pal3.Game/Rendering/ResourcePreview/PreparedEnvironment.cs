// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.ResourceBrowser
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using Core.Contract.Constants;
    using Core.DataReader;
    using Game.Rendering.Renderer;
    using Core.DataReader.Pol;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Game.Data;

    // Read produces managed inputs only. After publication, the game thread
    // can upload textures in small batches and lend them to a single preview.
    internal sealed class PreparedEnvironment
    {
        private const int PixelBudget = 16 * 1024 * 1024;
        private const int GeometryByteBudget = 4 * 1024 * 1024;
        private readonly Dictionary<string, PolFile> _models = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (ITextureDataSource Pixels, bool Alpha)> _textures = new(StringComparer.OrdinalIgnoreCase);

        private readonly Queue<string> _pending = new();
        private readonly Dictionary<string, ITexture2D> _uploaded = new(StringComparer.OrdinalIgnoreCase);
        private bool _retired;
        private ResourceModelPreview.BattleField _field;
        private static readonly string ActorFolder = FileConstants.GetActorFolderVirtualPath(string.Empty).TrimEnd('\\') + @"\";
        private readonly Dictionary<string, (ITexture2D Texture, bool Alpha)> _actorTextures = new(StringComparer.OrdinalIgnoreCase);
        private readonly Stack<Mv3ModelRenderer.PreviewBuffers> _buffers = new();
        private long _actorBytes;

        internal ResourceModelPreview.BattleField TakeField(PolFile model)
        {
            if (_field == null || !ReferenceEquals(_field.Model, model))
                return null;

            var field = _field;
            _field = null;
            return field;
        }

        internal bool ReturnField(ResourceModelPreview.BattleField field)
        {
            if (_retired || _field != null)
                return false;
            _field = field;
            return true;
        }

        internal Mv3ModelRenderer.PreviewBuffers TakeBuffers() => _buffers.Count == 0 ? null : _buffers.Pop();

        internal void ReturnBuffers(Mv3ModelRenderer renderer)
        {
            if (_retired || _buffers.Count >= 8)
                return;
            var buffers = new Mv3ModelRenderer.PreviewBuffers();
            buffers.Return(renderer);
            _buffers.Push(buffers);
        }

        // Lend each texture to one preview at a time, including during low-memory cleanup.
        internal bool TryTakeActorTexture(string path, out (ITexture2D Texture, bool Alpha) value)
        {
            if (!_actorTextures.Remove(path, out value))
                return false;
            var native = (UnityEngine.Texture2D)value.Texture.NativeObject;
            _actorBytes -= 4L * native.width * native.height;
            return true;
        }

        internal bool ReturnActorTexture(string path, ITexture2D texture, bool alpha)
        {
            if (_retired || !path.StartsWith(ActorFolder, StringComparison.OrdinalIgnoreCase))
                return false;
            var native = (UnityEngine.Texture2D)texture.NativeObject;
            long bytes = 4L * native.width * native.height;
            if (bytes > 4 * 1024 * 1024 - _actorBytes || !_actorTextures.TryAdd(path, (texture, alpha)))
                return false;
            _actorBytes += bytes;
            return true;
        }

        // Only the maze owner and the active preview touch native textures.
        // Taking removes ownership so clearing a maze cannot invalidate a live draw.
        internal ITexture2D TakeTexture(string path) =>
            _uploaded.Remove(path, out var texture) ? texture : null;

        internal bool ReturnTexture(string path, ITexture2D texture) =>
            !_retired && _textures.ContainsKey(path) && _uploaded.TryAdd(path, texture);

        internal void ReleaseTextures()
        {
            _retired = true;
            _pending.Clear();
            _field?.Dispose();
            _field = null;
            _buffers.Clear();
            foreach (var actor in _actorTextures.Values)
                UnityEngine.Object.DestroyImmediate((UnityEngine.Texture2D)actor.Texture.NativeObject);
            _actorTextures.Clear();
            _actorBytes = 0;
            foreach (var texture in _uploaded.Values)
                UnityEngine.Object.DestroyImmediate((UnityEngine.Texture2D)texture.NativeObject);
            _uploaded.Clear();
        }

        internal void WarmTextures()
        {
            if (_pending.Count == 0)
                return;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            // Yield after half a millisecond or eight uploads, whichever comes first.
            for (int i = 0; i < 8 && _pending.Count > 0; i++)
            {
                string path = _pending.Dequeue();
                if (_uploaded.ContainsKey(path) || _field?.Textures.ContainsKey(path) == true)
                    continue;
                var pixels = _textures[path].Pixels;
                try
                {
                    ITexture2D texture = UploadTexture(pixels);
                    _uploaded.Add(path, texture);
                    ((UnityEngine.Texture2D)texture.NativeObject).hideFlags = UnityEngine.HideFlags.HideAndDontSave;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Leave the remaining images to the synchronous loader.
                    _pending.Clear();
                    break;
                }
                if (System.Diagnostics.Stopwatch.GetTimestamp() - start >= System.Diagnostics.Stopwatch.Frequency / 2000)
                    break;
            }
        }

        internal int PixelBytes
        {
            get; private set;
        }

        internal PolFile FindModel(string path) => _models.GetValueOrDefault(path);

        internal bool TryGetTexture(string path, out (ITextureDataSource Pixels, bool Alpha) texture) =>
            _textures.TryGetValue(path, out texture);

        // The pixel reader shares the immutable preload. Skip Unity's second CPU copy.
        internal static ITexture2D UploadTexture(ITextureDataSource pixels) =>
            new UnityTextureFactory().CreateTexture(pixels,
                new TextureCreateOptions(TextureMipMode.BaseOnly, preferNativeCompression: false, keepCpuReadable: false));

        internal static ResourceEntry FindTexture(ResourceCatalog catalog, string path) =>
            catalog.Find(Path.ChangeExtension(path, ".dds")) ?? catalog.Find(path);

        internal static Rgba32TextureDataSource DecodeBaseMip(ITextureDataSource source)
        {
            var rgba = new byte[checked(source.Width * source.Height * 4)];
            source.CopyMipToRgba32(0, rgba);
            return Rgba32TextureDataSource.TakeOwnership(source.Width, source.Height, rgba, !source.IsFullyOpaque);
        }

        internal static PreparedEnvironment Read(ResourceCatalog catalog, string[] geometryPaths, CancellationToken token)
        {
            var result = new PreparedEnvironment();
            var loaders = new TextureLoaderFactory();
            IFileReader<PolFile> reader = new PolFileReader();
            long geometryRemaining = GeometryByteBudget;
            foreach (string path in geometryPaths)
            {
                token.ThrowIfCancellationRequested();
                ResourceEntry geometry = catalog.Find(path);
                if (geometry == null || catalog.GetSizes(geometry).length > geometryRemaining)
                    continue;

                byte[] bytes = catalog.Read(geometry, ResourceCatalog.PreviewByteLimit, streamCompressedInput: true, token);
                geometryRemaining -= bytes.Length;
                PolFile model = reader.Read(bytes, catalog.Codepage);
                result._models[geometry.Path] = model;
                string directory = ResourceModelPreview.DirectoryOf(geometry.Path);
                var names = model.Meshes.SelectMany(mesh => mesh.Textures)
                    .SelectMany(texture => texture.Material.TextureFileNames)
                    .Where(name => !string.IsNullOrEmpty(name)).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (string name in names)
                {
                    token.ThrowIfCancellationRequested();
                    ResourceEntry entry = FindTexture(catalog, ResourceModelPreview.CombinePath(directory, name));
                    if (entry == null || result._textures.ContainsKey(entry.Path) ||
                        entry.Extension is not (".dds" or ".bmp" or ".bm" or ".tga"))
                        continue;

                    byte[] image = ResourceImageData.Prepare(entry.Extension,
                        catalog.Read(entry, ResourceCatalog.PreviewByteLimit, streamCompressedInput: true, token));
                    using ITextureDataSource source = loaders.GetTextureLoader(entry.Extension).Load(image, out bool alpha);
                    int size = checked(source.Width * source.Height * 4);
                    if (size > PixelBudget - result.PixelBytes || result._textures.Count >= 512)
                        return result;

                    result._textures.Add(entry.Path, (DecodeBaseMip(source), alpha));
                    result.PixelBytes += size;
                    if (size <= 1024 * 1024)
                        result._pending.Enqueue(entry.Path);
                }
            }

            return result;
        }
    }
}
