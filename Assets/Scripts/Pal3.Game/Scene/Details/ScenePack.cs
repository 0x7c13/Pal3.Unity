// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Security.Cryptography;
    using System.Text;
    using Constants;
    using UnityEngine;

    public sealed class ScenePackTarget
    {
        public readonly string Id;
        public readonly string Name;

        private ScenePackTarget(string id, string name)
        {
            Id = id;
            Name = name;
        }

        public const string Suffix = ".pal3pack";

        internal string Extension => Suffix;

        internal static bool ValidId(string id) =>
            id is { Length: > 0 and <= 80 } && id != "profile.json" && id[0] != '.' && id[^1] != '.' && !id.Contains("..") &&
            Array.TrueForAll(id.ToCharArray(), ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_');

        internal static ScenePackTarget FromDirectory(string id)
        {
            if (!ValidId(id))
            {
                return null;
            }
            return new ScenePackTarget(id, id);
        }

    }

    internal sealed partial class ScenePack
    {
        internal const int MaximumBytes = 64 * 1024 * 1024;
        private Dictionary<string, string> _sceneFiles;

        internal bool HasSceneFiles => _sceneFiles.Count > 0;

        internal string InstalledPath;
        private byte[] _previewArchive;

        private static readonly UTF8Encoding Utf8 = new(false, true);
        internal readonly ScenePackTarget Target;
        internal readonly ScenePackRules Rules;
        internal readonly Version Version;
        internal readonly string[] Requires;

        internal readonly struct Info
        {
            internal readonly Version Version;
            internal readonly bool Universal;
            internal readonly string Title;
            internal readonly string Description;
            internal readonly bool Supported;
            internal readonly string[] Addresses;

            internal Info(Version version, bool universal, string title, string description, bool supported, string[] addresses)
            {
                Version = version;
                Universal = universal;
                Title = title;
                Description = description;
                Supported = supported;
                Addresses = addresses;
            }

            internal Info(ScenePack pack)
            {
                Version = pack.Version;
                Universal = pack.Rules.edition == "*";
                Title = pack.Rules.title;
                Description = pack.Rules.description;
                Supported = pack._supported;
                Addresses = pack._addresses;
            }
        }

        private bool _supported = true;
        private string[] _addresses = Array.Empty<string>();

        private ScenePack(ScenePackTarget target, Version version, string[] requires, ScenePackRules rules)
        {
            Target = target ?? throw new InvalidDataException("无效的插件 ID");
            Version = version;
            Requires = requires;
            Rules = rules;
        }

        internal static Version RevisionVersion(int revision)
        {
            if (revision <= 0)
            {
                throw new InvalidDataException("修订号须为正整数");
            }
            return new Version(1, 0, revision);
        }

        internal static string Digest(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        // Keep a stable snapshot while an installer atomically replaces or removes the path.
        private static FileStream OpenSnapshot(string path) =>
            new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

        // A single scene build shares archive handles across layers. It owns the returned
        // bytes and disposes this reader at the end of the build. Only previews retain ZIP bytes.
        internal sealed class SceneFiles : IDisposable
        {
            private readonly Dictionary<ScenePack, ZipArchive> _archives = new();

            internal byte[] Read(ScenePack pack, string name, int limit)
            {
                if (!pack._sceneFiles.TryGetValue(name, out string hash))
                {
                    return null;
                }
                if (!_archives.TryGetValue(pack, out var archive))
                {
                    Stream stream = pack._previewArchive != null
                        ? new MemoryStream(pack._previewArchive, writable: false)
                        : OpenSnapshot(pack.InstalledPath);
                    try
                    {
                        archive = new ZipArchive(stream, ZipArchiveMode.Read);
                    }
                    catch
                    {
                        stream.Dispose();
                        throw;
                    }
                    _archives.Add(pack, archive);
                }
                var entry = archive.GetEntry(name);
                if (entry == null || entry.Length > Math.Min(limit, SceneFileLimit))
                {
                    throw new InvalidDataException("场景资源缺失或大小超限 " + name);
                }
                using var input = entry.Open();
                byte[] data = ReadExact(input, (int)entry.Length);
                if (Digest(data) != hash)
                {
                    throw new InvalidDataException("场景资源摘要不符 " + name);
                }
                return data;
            }

            public void Dispose()
            {
                foreach (var archive in _archives.Values)
                {
                    archive.Dispose();
                }
                _archives.Clear();
            }
        }

        internal static string FileDigest(string path)
        {
            using var stream = OpenSnapshot(path);
            return FileDigest(stream);
        }

        private static string FileDigest(Stream stream)
        {
            if (stream.Length <= 0 || stream.Length > MaximumBytes)
            {
                throw new InvalidDataException("文件大小超出限制");
            }
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        internal static byte[] ReadFile(string path, int limit = MaximumBytes)
        {
            using var stream = OpenSnapshot(path);
            if (stream.Length <= 0 || stream.Length > limit)
            {
                throw new InvalidDataException("文件大小超出限制");
            }
            return ReadExact(stream, (int)stream.Length);
        }

        internal static byte[] ReadExact(Stream stream, int size)
        {
            var buffer = new byte[size];
            int offset = 0;
            while (offset < size)
            {
                int n = stream.Read(buffer, offset, size - offset);
                if (n == 0)
                {
                    throw new EndOfStreamException("文件不完整");
                }
                offset += n;
            }
            if (stream.ReadByte() != -1)
            {
                throw new InvalidDataException("数据长度不一致");
            }
            return buffer;
        }

        // Built once on first use, including when the first caller is the preloader.
        internal static readonly SceneCatalog Catalog = CreateCatalog();

        private static SceneCatalog CreateCatalog()
        {
            var handlers = new System.Collections.Generic.List<SceneCapability>();
            Register(handlers);
            return new SceneCatalog(handlers);
        }

        static partial void Register(System.Collections.Generic.List<SceneCapability> handlers);
    }
}
