// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect
{
    using System;
    using System.Collections.Generic;
    using Core.Contract.Enums;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using UnityEngine;

    // Main-thread leases own only private clones. The provider's cached textures
    // remain borrowed, and neither clearing that cache nor its asset trim can
    // destroy a texture retained by a live world-fire owner.
    internal sealed class NativeWorldFireTextureLease : IDisposable
    {
        private sealed class Entry
        {
            internal GameResourceProvider Provider;
            internal string Key;
            internal Texture2D[] Textures;
            internal int References;
        }

        private static readonly List<Entry> Entries = new();
        private Entry _entry;

        private NativeWorldFireTextureLease(Entry entry)
        {
            _entry = entry;
            entry.References++;
        }

        internal Texture2D this[int index]
        {
            get
            {
                if (_entry == null)
                    throw new ObjectDisposedException(nameof(NativeWorldFireTextureLease));
                Texture2D texture = _entry.Textures[index];
                if (texture == null)
                    throw new InvalidOperationException("A live world-fire texture lease lost its private texture.");
                return texture;
            }
        }

        internal static NativeWorldFireTextureLease AcquireFrames(GameResourceProvider provider, string format)
        {
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            if (string.IsNullOrEmpty(format))
                throw new ArgumentException("World fire requires its original frame format.", nameof(format));
            string key = "frames:" + format;
            Entry existing = Find(provider, key);
            if (existing != null)
                return new NativeWorldFireTextureLease(existing);

            Texture2D[] copies = new Texture2D[NativeWorldFireClock.FrameCount];
            try
            {
                var originals = provider.GetEffectTextures(GraphicsEffectType.Fire, format);
                if (originals.Length != copies.Length)
                    throw new InvalidOperationException("World fire requires all sixteen original frames.");
                for (int index = 0; index < copies.Length; index++)
                    copies[index] = Clone(originals[index].texture, $"World fire {format} frame {index}");
                return Publish(provider, key, copies);
            }
            catch
            {
                DestroyCopies(copies);
                throw;
            }
        }

        internal static NativeWorldFireTextureLease AcquireFlare(GameResourceProvider provider)
        {
            if (provider == null)
                throw new ArgumentNullException(nameof(provider));
            string path = NativeWorldFireProfile.FlareTextureVirtualPath;
            string key = "flare:" + path;
            Entry existing = Find(provider, key);
            if (existing != null)
                return new NativeWorldFireTextureLease(existing);

            Texture2D[] copies = new Texture2D[1];
            try
            {
                int slash = path.LastIndexOf('\\');
                if (slash < 0)
                    throw new InvalidOperationException("The original world flare requires its full virtual path.");
                ITextureResourceProvider textures = provider.CreateTextureResourceProvider(
                    path[..(slash + 1)], usage: TextureUsage.Sprite);
                copies[0] = Clone(textures.GetTexture(path[(slash + 1)..]), "World fire Flare4");
                return Publish(provider, key, copies);
            }
            catch
            {
                DestroyCopies(copies);
                throw;
            }
        }

        private static Entry Find(GameResourceProvider provider, string key)
        {
            foreach (Entry entry in Entries)
            {
                if (ReferenceEquals(entry.Provider, provider) &&
                    string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase))
                    return entry;
            }
            return null;
        }

        private static NativeWorldFireTextureLease Publish(GameResourceProvider provider, string key, Texture2D[] textures)
        {
            Entry entry = new()
            {
                Provider = provider,
                Key = key,
                Textures = textures
            };
            Entries.Add(entry);
            return new NativeWorldFireTextureLease(entry);
        }

        private static Texture2D Clone(ITexture2D source, string name)
        {
            if (source?.NativeObject is not Texture2D original || original == null)
                throw new InvalidOperationException($"The original world-fire texture is unavailable: {name}");
            Texture2D copy = UnityEngine.Object.Instantiate(original);
            try
            {
                copy.name = name;
                copy.hideFlags = HideFlags.DontSave;
                return copy;
            }
            catch
            {
                UnityObjectExtensions.Destroy(copy);
                throw;
            }
        }

        private static void DestroyCopies(Texture2D[] textures)
        {
            foreach (Texture2D texture in textures)
                UnityObjectExtensions.Destroy(texture);
        }

        public void Dispose()
        {
            Entry entry = _entry;
            if (entry == null)
                return;
            _entry = null;
            entry.References--;
            if (entry.References != 0)
                return;
            Entries.Remove(entry);
            // Drop the provider reference before releasing any native objects.
            entry.Provider = null;
            DestroyCopies(entry.Textures);
            entry.Textures = Array.Empty<Texture2D>();
        }
    }
}
