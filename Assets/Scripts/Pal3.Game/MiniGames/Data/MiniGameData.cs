// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using Core.Contract.Constants;
    using Core.DataReader;
    using Core.DataReader.Gdb;
    using Core.DataReader.Ini;
    using Core.DataReader.Pol;
    using Core.DataReader.Mv3;
    using Core.DataReader.Cvd;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using ResourceBrowser;

    // A read-only, explicitly owned data source; never registers runtime services.
    internal sealed class MiniGameData : IDisposable
    {
        internal readonly ResourceCatalog Catalog;
        private readonly Dictionary<string, object> _cache = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _archives = new(StringComparer.OrdinalIgnoreCase) { "basedata.cpk" };
        private readonly Dictionary<string, Dictionary<string, string>> _actions = new(StringComparer.OrdinalIgnoreCase);
        private readonly GdbFile _database;

        internal string DataRoot => Catalog.Root;
        internal int Codepage => Catalog.Codepage;

        internal MiniGameData(string root, int codepage)
        {
            Catalog = ResourceCatalog.OpenBaseDataByPath(root, codepage);
            try
            {
#if PAL3A
                const string variant = "PAL3A";
#elif PAL3
                const string variant = "PAL3";
#endif
                const string databasePath = @"basedata.cpk\cbdata\" + variant + "_Softstar.gdb";
                if (!Catalog.FileSystem.FileExists(databasePath))
                    throw new InvalidDataException($"Select {variant} data, or Switch Variant before opening another game.");
                _database = GetGameResourceFile<GdbFile>(databasePath);
            }
            catch
            {
                Catalog.Dispose();
                throw;
            }
        }

        internal void MountScene(string archive)
        {
            if (_archives.Contains(archive))
                return;
            string directory = Path.Combine(DataRoot, "scene");
            string file = Directory.EnumerateFiles(directory).SingleOrDefault(path =>
                string.Equals(Path.GetFileName(path), archive, StringComparison.OrdinalIgnoreCase)) ?? throw new FileNotFoundException(archive);
            Catalog.FileSystem.Mount(Path.GetRelativePath(DataRoot, file), Codepage);
            _archives.Add(archive);
        }

        private byte[] Bytes(string path)
        {
            string archive = path.Split('\\')[0];
            if (!_archives.Contains(archive))
                MountScene(archive);
            return Catalog.FileSystem.ReadAllBytes(path);
        }

        internal T GetGameResourceFile<T>(string path)
        {
            string key = typeof(T).FullName + "|" + path;
            if (_cache.TryGetValue(key, out object value))
                return (T)value;
            object reader = typeof(T) == typeof(GdbFile) ? new GdbFileReader() :
                typeof(T) == typeof(PolFile) ? new PolFileReader() :
                typeof(T) == typeof(Mv3File) ? new Mv3FileReader() :
                typeof(T) == typeof(CvdFile) ? new CvdFileReader() :
                typeof(T) == typeof(NavFile) ? new NavFileReader() :
                typeof(T) == typeof(ScnFile) ? new ScnFileReader() :
                typeof(T) == typeof(Mv3ActionConfig) ? new Mv3ConfigFileReader() :
                throw new NotSupportedException(typeof(T).FullName);
            T result = ((IFileReader<T>)reader).Read(Bytes(path), Codepage);
            _cache.Add(key, result);
            return result;
        }

        internal IDictionary<int, GameItemInfo> GetGameItemInfos() => _database.GameItemInfos;

#if PAL3A
        internal IDictionary<int, CombatActorInfo> GetCombatActorInfos() => _database.CombatActorInfos;
#endif

        internal string ReadBaseDataText(string path) => Encoding.GetEncoding(Codepage).GetString(Bytes("basedata.cpk\\" + path));

        internal ITextureResourceProvider CreateTextureResourceProvider(string path, bool useCache = false, TextureUsage usage = TextureUsage.Sprite) =>
            new TextureProvider(Catalog.FileSystem, new TextureLoaderFactory(), new UnityTextureFactory(), path, usage: usage);

        internal string ActionPath(string actor, string action)
        {
            if (!_actions.TryGetValue(actor, out var actions))
            {
                var config = GetGameResourceFile<Mv3ActionConfig>(FileConstants.GetActorFolderVirtualPath(actor) + actor + ".ini");
                _actions[actor] = actions = config.ActorActions.ToDictionary(entry => entry.ActionName, entry => entry.ActionFileName, StringComparer.OrdinalIgnoreCase);
            }
            return FileConstants.GetActorFolderVirtualPath(actor) + actions[action];
        }

        internal string IdleAction(string actor)
        {
            foreach (string action in new[] { "z0", "z01", "z1", "c01" })
                try
                {
                    ActionPath(actor, action);
                    return action;
                }
                catch (KeyNotFoundException) { }
            throw new InvalidDataException("No idle action: " + actor);
        }

        public void Dispose() => Catalog.Dispose();
    }
}
