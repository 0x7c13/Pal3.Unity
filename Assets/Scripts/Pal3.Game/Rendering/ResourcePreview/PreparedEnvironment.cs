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
    using Core.DataReader;
    using Core.DataReader.Pol;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Game.Data;

    // Managed inputs only. Unity meshes, textures and materials still belong to each preview.
    internal sealed class PreparedEnvironment
    {
        private const int PixelBudget = 16 * 1024 * 1024;
        private const int GeometryByteBudget = 4 * 1024 * 1024;
        private readonly Dictionary<string, PolFile> _models = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (ITextureDataSource Pixels, bool Alpha)> _textures = new(StringComparer.OrdinalIgnoreCase);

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
                    if (size > PixelBudget - result.PixelBytes)
                        return result;

                    var rgba = new byte[size];
                    source.CopyMipToRgba32(0, rgba);
                    // Match the readable base mip and opacity hint used by ModelTextures.
                    var pixels = Rgba32TextureDataSource.TakeOwnership(source.Width, source.Height, rgba, !source.IsFullyOpaque);
                    result._textures.Add(entry.Path, (pixels, alpha));
                    result.PixelBytes += size;
                }
            }

            return result;
        }
    }
}
