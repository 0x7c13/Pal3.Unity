// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Data
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading.Tasks;
    using Command;
    using Command.Extensions;
    using Constants;
    using Core.Command;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.DataReader.Gdb;
    using Core.DataReader.Ini;
    using Core.DataReader.Mv3;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Utilities;
    using Effect;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.DataLoader;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using Engine.Utilities;
    using Rendering.Material;
    using Settings;
    using UnityEngine;
    using WrapMode = Engine.Core.Abstraction.WrapMode;

    /// <summary>
    /// Single resource provider for accessing game data.
    /// Also manages the lifecycle of the resource it provides.
    /// </summary>
    public sealed partial class GameResourceProvider : IDisposable,
        ICommandExecutor<ScenePreLoadingNotification>
    {
        private const string MV3_ACTOR_CONFIG_HEADER = ";#MV3#";

        private const char DIR_SEPARATOR = CpkConstants.DirectorySeparatorChar;

        private readonly ICpkFileSystem _fileSystem;
        private readonly ITextureLoaderFactory _textureLoaderFactory;
        private readonly ITextureFactory _textureFactory;
        private readonly IMaterialManager _materialManager;
        private readonly GameSettings _gameSettings;

        internal RoomTransitionCache RoomCache
        {
            get;
        }

        private readonly GdbFile _gameDatabase;

        private ITextureCache _textureCache;

        private readonly Dictionary<string, ISprite> _spriteCache = new();
        private readonly Dictionary<string, ITexture2D> _partyPortraits = new();
        private readonly Dictionary<string, AudioClip> _audioClipCache = new();

        private readonly Dictionary<Type, Dictionary<string, object>> _gameResourceFileCache = new();

        private readonly int _codepage;

        internal int Codepage => _codepage;

        internal string DataRoot => _fileSystem.GetRootPath();

        internal EffectRuntime Effects
        {
            get;
        }

        public GameResourceProvider(ICpkFileSystem fileSystem,
            ITextureLoaderFactory textureLoaderFactory,
            ITextureFactory textureFactory,
            IMaterialManager materialManager,
            GameSettings gameSettings)
        {
            _fileSystem = Requires.IsNotNull(fileSystem, nameof(fileSystem));
            _textureLoaderFactory = Requires.IsNotNull(textureLoaderFactory, nameof(textureLoaderFactory));
            _textureFactory = Requires.IsNotNull(textureFactory, nameof(textureFactory));
            _materialManager = Requires.IsNotNull(materialManager, nameof(materialManager));
            RoomCache = new RoomTransitionCache(materialManager, UnityEngineUtility.IsDesktopDevice() ||
                (Application.isMobilePlatform && MobileResourcePolicy.CanKeepStreet(SystemInfo.systemMemorySize)));
#if UNITY_ANDROID && !UNITY_EDITOR
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3)
                _uploadPolicy = new MobileResourcePolicy(SystemInfo.systemMemorySize);
#endif
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));

            _codepage = _gameSettings.Language == Language.SimplifiedChinese ? 936 : 950;
            _gameDatabase = GetGameDatabaseFile(); // Initialize game database file
            Effects = new EffectRuntime(_fileSystem, _codepage, _materialManager.UsesToonRendering);

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        private GdbFile GetGameDatabaseFile()
        {
            string gdbFilePath = FileConstants.CombatDataFolderVirtualPath + $"{GameConstants.AppName}_Softstar.gdb";
            return GetGameResourceFile<GdbFile>(gdbFilePath);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            RoomCache.Clear();

            _textureCache?.DisposeAll();

            foreach (ISprite sprite in _spriteCache.Values)
            {
                sprite.Destroy();
            }
            _spriteCache.Clear();
            foreach (var portrait in _partyPortraits.Values)
                portrait.Destroy();
            _partyPortraits.Clear();

            foreach (AudioClip audioClip in _audioClipCache.Values)
            {
                audioClip.Destroy();
            }
            _audioClipCache.Clear();

            Effects.Dispose();

            _materialManager.Dispose();

            _gameResourceFileCache.Clear();
        }

        public void UseTextureCache(ITextureCache textureCache)
        {
            _textureCache = textureCache;
        }

        internal string ReadBaseDataText(string relativePath) =>
            System.Text.Encoding.GetEncoding(_codepage).GetString(
                _fileSystem.ReadAllBytes(Path.GetFileName(FileConstants.BaseDataCpkFileRelativePath) + DIR_SEPARATOR + relativePath));

        public bool FileExists(string path)
        {
            return _fileSystem.FileExists(path);
        }

        // No need to deallocate the shadow texture/sprite since it is been used almost every where.
        private static ISprite _shadowSprite;

        public ISprite GetShadowSprite()
        {
            if (_shadowSprite != null)
                return _shadowSprite;

            ITexture2D shadowTexture = new UnityTexture2D(Resources.Load<Texture2D>("Textures/shadow"));
            _shadowSprite = shadowTexture.CreateSprite(0, 0,
                shadowTexture.Width, shadowTexture.Height,
                0.5f, 0.5f);

            return _shadowSprite;
        }

        public Effect.Runtime.EffectResources EffectResources => Effects.Resources;

        public IMaterialManager GetMaterialManager() => _materialManager;

        public ITextureResourceProvider CreateTextureResourceProvider(string relativeDirectoryPath, bool useCache = true,
            TextureUsage usage = TextureUsage.World, string textureOverride = null)
        {
            return (_textureCache != null && useCache) ?
                new TextureProvider(_fileSystem, _textureLoaderFactory, _textureFactory, relativeDirectoryPath, _textureCache, usage, textureOverride) :
                new TextureProvider(_fileSystem, _textureLoaderFactory, _textureFactory, relativeDirectoryPath, usage: usage, textureOverride: textureOverride);
        }

        // Keep the content identity with the parsed resource, without retaining its raw bytes.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, string> SceneDigests = new();

        internal static string SceneDigest(object file) => SceneDigests.TryGetValue(file, out var digest) ? digest : null;

        public T GetGameResourceFile<T>(string fileVirtualPath, bool useCache = true, byte[] data = null)
        {
            fileVirtualPath = fileVirtualPath.ToLower();

            if (useCache && TryGetFile(fileVirtualPath, out T cached))
                return cached;

            data ??= _fileSystem.ReadAllBytes(fileVirtualPath);
            T file = ServiceLocator.Instance.Get<IFileReader<T>>().Read(data, _codepage);
            PublishFile(fileVirtualPath, file, data, useCache);
            return file;
        }

        private bool TryGetFile<T>(string path, out T file)
        {
            if (_gameResourceFileCache.TryGetValue(typeof(T), out var files) && files.TryGetValue(path, out var value))
            {
                file = (T)value;
                return true;
            }
            file = default;
            return false;
        }

        private void PublishFile<T>(string path, T file, byte[] data, bool useCache)
        {
            if (file is ScnFile or NavFile or PolFile && Scene.Details.ScenePack.Catalog.HasCapabilities)
                SceneDigests.Add(file, Hash128.Compute(data).ToString());

            if (!useCache)
                return;
            if (!_gameResourceFileCache.TryGetValue(typeof(T), out var files))
                _gameResourceFileCache.Add(typeof(T), files = new Dictionary<string, object>());
            files[path] = file;
        }

        // Only the stateless scene readers can overlap the outgoing scene. CPK
        // reads use an independent stream or a snapshot of the resident archive.
        internal SceneRead<T> PrepareSceneFile<T>(string path)
        {
            if (!RoomCache.CanOverlapLoads || _fileSystem is not CpkFileSystem cpk ||
                (typeof(T) != typeof(PolFile) && typeof(T) != typeof(NavFile)))
                return null;

            path = path.ToLower();
            if (TryGetFile<T>(path, out _))
                return null;

            var reader = ServiceLocator.Instance.Get<IFileReader<T>>();
            if (reader is not PolFileReader && reader is not NavFileReader)
                return null;
            return new SceneRead<T>(cpk, path, reader, _codepage);
        }

        internal sealed class SceneRead<T> : IDisposable
        {
            private readonly string _path;
            // Reuse the non-generic worker path. Specializing Task and its
            // awaiter for every result tuple is costly on IL2CPP.
            private Task _read;
            private byte[] _data;
            private T _file;

            internal SceneRead(CpkFileSystem cpk, string path, IFileReader<T> reader, int codepage)
            {
                _path = path;
                _read = Task.Run(() =>
                {
                    _data = cpk.ReadAllBytes(path);
                    _file = reader.Read(_data, codepage);
                });
            }

            // Cache retirement, Unity digest calculation and publication all
            // happen on the main thread, in that order. Keep any live owner.
            internal void Publish(GameResourceProvider owner)
            {
                var read = _read;
                _read = null;
                read.GetAwaiter().GetResult();
                if (!owner.TryGetFile<T>(_path, out _))
                    owner.PublishFile(_path, _file, _data, true);
                _file = default;
                _data = null;
            }

            public void Dispose()
            {
                // If an earlier step failed, drain both workers without masking
                // the original exception or publishing an abandoned destination.
                try
                {
                    _read?.Wait();
                }
                catch (AggregateException)
                {
                }
                _read = null;
            }
        }

        public IDictionary<int, GameItemInfo> GetGameItemInfos()
        {
            return _gameDatabase.GameItemInfos;
        }

        public IDictionary<int, CombatActorInfo> GetCombatActorInfos()
        {
            return _gameDatabase.CombatActorInfos;
        }

        internal IReadOnlyList<int> SkillOrder => _gameDatabase.SkillOrder;

        public IDictionary<int, SkillInfo> GetSkillInfos()
        {
            return _gameDatabase.SkillInfos;
        }

        public IDictionary<int, ComboSkillInfo> GetComboSkillInfos()
        {
            return _gameDatabase.ComboSkillInfos;
        }

        internal Stream OpenMusic(string virtualPath) => _fileSystem.OpenRead(virtualPath);

        public string GetSfxFilePath(string sfxName)
        {
#if PAL3
            string sfxFileName = (sfxName + ".wav").ToLower();
#elif PAL3A
            string sfxFileName = (sfxName + ".wav").ToUpper();
#endif

            string sfxFileRelativePath = $"{FileConstants.SfxFolderName}{Path.DirectorySeparatorChar}" + sfxFileName;

            string rootPath = _fileSystem.GetRootPath();
            string sfxFilePath = $"{rootPath}{sfxFileRelativePath}";
#if PAL3
            // The original stealth floors refer to the same effect as wc020 and wc20.
            // Preserve an exact file supplied by the player, including custom data packs.
            if (sfxFileName == "wc20.wav" && !File.Exists(sfxFilePath))
            {
                string padded = Path.Combine(rootPath, FileConstants.SfxFolderName, "wc020.wav");
                if (File.Exists(padded))
                    return padded;
            }
#endif
            return sfxFilePath;
        }

        public IEnumerator LoadAudioClipAsync(string filePath,
            AudioType audioType,
            bool streamAudio,
            Action<AudioClip> onLoaded)
        {
            string cacheKey = filePath.ToLower();

            if (_audioClipCache.ContainsKey(cacheKey) &&
                _audioClipCache[cacheKey] != null)
            {
                onLoaded?.Invoke(_audioClipCache[cacheKey]);
                yield break;
            }

            yield return AudioClipLoader.LoadAudioClipAsync(filePath,
                audioType,
                streamAudio,
                audioClip =>
                {
                    // Concurrent first plays can complete in the same frame.
                    if (_audioClipCache.TryGetValue(cacheKey, out AudioClip cached) && cached != null)
                    {
                        UnityEngine.Object.Destroy(audioClip);
                        audioClip = cached;
                    }
                    else
                    {
                        _audioClipCache[cacheKey] = audioClip;
                    }
                    onLoaded?.Invoke(audioClip);
                });
        }

        public ISprite GetLogoSprite()
        {
#if PAL3
            const string mainLogoTextureFileName = "11.tga";
            Rect mainLogoSpriteRect = new Rect(0, 600, 375, 145);
#elif PAL3A
            const string mainLogoTextureFileName = "12.tga";
            Rect mainLogoSpriteRect = new Rect(0, 770, 500, 253);
#endif

            ITextureResourceProvider uiLibTextureProvider = CreateTextureResourceProvider(FileConstants.UILibFolderVirtualPath, usage: TextureUsage.Sprite);
            ITexture2D logoTexture = uiLibTextureProvider.GetTexture(mainLogoTextureFileName);
            return logoTexture.CreateSprite(mainLogoSpriteRect.x, mainLogoSpriteRect.y,
                mainLogoSpriteRect.width, mainLogoSpriteRect.height,
                0.5f, 0.5f);
        }

        // Field and battle forms can have different portraits, shared across city changes.
        // Keep their ownership separate from the scene texture cache.
        internal void WarmPartyPortraits()
        {
            foreach (var actor in ActorConstants.MainActorCombatActorIdMap)
            {
                WarmPortrait(ActorConstants.MainActorNameMap[actor.Key]);
                WarmPortrait(actor.Value.ToString());
            }

            void WarmPortrait(string name)
            {
                if (_partyPortraits.ContainsKey(name))
                    return;

                var provider = CreateTextureResourceProvider(FileConstants.GetActorFolderVirtualPath(name),
                    useCache: false, usage: TextureUsage.Sprite);
                if (provider.GetTexture(name + "a.tga") is { } texture)
                    _partyPortraits.Add(name, texture);
            }
        }

        internal ITexture2D GetActorAvatarTexture(string actorName, string avatarTextureName)
        {
            if (_partyPortraits.TryGetValue(actorName, out var portrait) && avatarTextureName == actorName + "a" &&
                !portrait.IsNativeObjectDisposed)
                return portrait;

            string roleAvatarTextureRelativePath = FileConstants.GetActorFolderVirtualPath(actorName);
            ITextureResourceProvider textureProvider = CreateTextureResourceProvider(roleAvatarTextureRelativePath, usage: TextureUsage.Sprite);
            return textureProvider.GetTexture($"{avatarTextureName}.tga");
        }

        public ISprite GetActorAvatarSprite(string actorName, string avatarName)
        {
            string cacheKey = $"ActorAvatar_{actorName}_{avatarName}";

            if (_spriteCache.TryGetValue(cacheKey, out ISprite sprite))
            {
                if (sprite is { Texture: { IsNativeObjectDisposed: false } })
                    return sprite;
            }

            ITexture2D texture = GetActorAvatarTexture(
                actorName, avatarName);

            if (texture == null)
                return null;

            ISprite avatarSprite = texture.CreateSprite(
                // Cut 2f to hide artifacts near edges for some of the avatar textures
                2f, 0f,
                texture.Width - 2f, texture.Height,
                0.5f, 0f);

            _spriteCache[cacheKey] = avatarSprite;
            return avatarSprite;
        }

        private ITexture2D GetEmojiSpriteSheetTexture(ActorEmojiType emojiType)
        {
            string emojiSpriteSheetRelativePath = FileConstants.EmojiSpriteSheetFolderVirtualPath;
            ITextureResourceProvider textureProvider = CreateTextureResourceProvider(emojiSpriteSheetRelativePath, usage: TextureUsage.Sprite);
            return textureProvider.GetTexture($"EM_{(int)emojiType:00}.tga");
        }

        public ITexture2D GetCaptionTexture(string name)
        {
            string captionTextureRelativePath = FileConstants.CaptionFolderVirtualPath;
            // No need to cache caption texture since it is a one time thing
            ITextureResourceProvider textureProvider = CreateTextureResourceProvider(captionTextureRelativePath, useCache: false, usage: TextureUsage.Sprite);
            return textureProvider.GetTexture($"{name}.tga");
        }

        public ITexture2D[] GetSkyBoxTextures(int skyBoxId)
        {
            string relativeFilePath = string.Format(FileConstants.SkyBoxTexturePathFormat.First(), skyBoxId);

            ITextureResourceProvider textureProvider = CreateTextureResourceProvider(
                CoreUtility.GetDirectoryName(relativeFilePath, DIR_SEPARATOR), usage: TextureUsage.Skybox);

            ITexture2D[] textures = new ITexture2D[FileConstants.SkyBoxTexturePathFormat.Length];
            for (int i = 0; i < FileConstants.SkyBoxTexturePathFormat.Length; i++)
            {
                string textureNameFormat = CoreUtility.GetFileName(
                    string.Format(FileConstants.SkyBoxTexturePathFormat[i], skyBoxId), DIR_SEPARATOR);
                ITexture2D texture = textureProvider.GetTexture(string.Format(textureNameFormat, i));
                // Set wrap mode to clamp to remove "edges" between sides
                texture.SetWrapMode(WrapMode.Clamp);
                textures[i] = texture;
            }

            return textures;
        }

        public ITexture2D GetEffectTexture(string name, out bool hasAlphaChannel)
        {
            string effectFolderRelativePath = FileConstants.EffectFolderVirtualPath;
            ITextureResourceProvider textureProvider = CreateTextureResourceProvider(effectFolderRelativePath, usage: TextureUsage.Sprite);
            return textureProvider.GetTexture(name, out hasAlphaChannel);
        }

        public ISprite[] GetEmojiSprites(ActorEmojiType emojiType)
        {
            (int Width, int Height, int Frames) textureInfo = ActorEmojiConstants.TextureInfo[emojiType];
            ITexture2D spriteSheetTexture = GetEmojiSpriteSheetTexture(emojiType);

            float widthIndex = 0f;
            ISprite[] sprites = new ISprite[textureInfo.Frames];

            for (int i = 0; i < textureInfo.Frames; i++)
            {
                string cacheKey = $"EmojiSprite_{emojiType}_{i}";

                if (_spriteCache.TryGetValue(cacheKey, out ISprite sprite))
                {
                    if (sprite is { Texture: { IsNativeObjectDisposed: false } })
                    {
                        sprites[i] = sprite;
                        continue;
                    }
                }

                ISprite emojiSprite = spriteSheetTexture.CreateSprite(widthIndex, 0f,
                    textureInfo.Width, textureInfo.Height,
                    0.5f, 0f);

                _spriteCache[cacheKey] = emojiSprite;
                sprites[i] = emojiSprite;

                widthIndex += textureInfo.Width;
            }

            return sprites;
        }

        public ISprite[] GetJumpIndicatorSprites()
        {
            string relativePath = FileConstants.UISceneFolderVirtualPath;
            ITextureResourceProvider textureProvider = CreateTextureResourceProvider(relativePath, usage: TextureUsage.Sprite);

            ISprite[] sprites = new ISprite[4];

            for (int i = 0; i < 4; i++)
            {
                string cacheKey = $"JumpIndicatorSprite_{i}";

                if (_spriteCache.TryGetValue(cacheKey, out ISprite sprite))
                {
                    if (sprite is { Texture: { IsNativeObjectDisposed: false } })
                    {
                        sprites[i] = sprite;
                        continue;
                    }
                }

                ITexture2D texture = textureProvider.GetTexture($"tiao{i}.tga");
                ISprite jumpIndicatorSprite = texture.CreateSprite(0f, 0f,
                    40f, 32f,
                    0.5f, 0f);
                _spriteCache[cacheKey] = jumpIndicatorSprite;
                sprites[i] = jumpIndicatorSprite;
            }

            return sprites;
        }

        public ActorActionConfig GetActorActionConfig(string actorName, string configFileName)
        {
            string actorConfigFilePath = FileConstants.GetActorFolderVirtualPath(actorName) + configFileName;

            actorConfigFilePath = actorConfigFilePath.ToLower();
            if (TryGetFile(actorConfigFilePath, out Mv3ActionConfig mv3))
                return mv3;
            if (TryGetFile(actorConfigFilePath, out MovActionConfig mov))
                return mov;

            if (!FileExists(actorConfigFilePath))
            {
                return null;
            }

            byte[] configData = _fileSystem.ReadAllBytes(actorConfigFilePath);
            string configHeaderStr = Encoding.ASCII.GetString(configData, 0, MV3_ACTOR_CONFIG_HEADER.Length);

            if (string.Equals(MV3_ACTOR_CONFIG_HEADER, configHeaderStr))
            {
                return GetGameResourceFile<Mv3ActionConfig>(actorConfigFilePath, data: configData);
            }
            else // MOV actor config
            {
                return GetGameResourceFile<MovActionConfig>(actorConfigFilePath, data: configData);
            }
        }

        public bool TryGetVideoFilePath(string videoName, out string videoFilePath)
        {
            videoFilePath = GetVideoFilePaths(videoName).FirstOrDefault();
            return videoFilePath != null;
        }

        internal static string[] GetMovieFolders(string dataRoot)
        {
            if (!Directory.Exists(dataRoot))
                return Array.Empty<string>();

            // A mod installer may create movie/ alongside the original MOVIE/ on Linux.
            try
            {
                return Directory.EnumerateDirectories(dataRoot)
                    .Where(path => Path.GetFileName(path).Equals(FileConstants.MovieFolderName, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(path => Path.GetFileName(path) == FileConstants.MovieFolderName)
                    .ThenBy(path => path, StringComparer.Ordinal)
                    .ToArray();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                EngineLogger.LogWarning($"Cannot list {dataRoot}: {exception.Message}");
                return Array.Empty<string>();
            }
        }

        // Optional movie packs may be moved or unmounted between resolving
        // their folder and iterating it. Isolate failures to that folder.
        internal static IEnumerable<FileInfo> ReadMovieFolder(string folder, EnumerationOptions options)
        {
            IEnumerator<FileInfo> files = null;
            try
            {
                while (true)
                {
                    try
                    {
                        files ??= new DirectoryInfo(folder).EnumerateFiles("*", options).GetEnumerator();
                        if (!files.MoveNext())
                            yield break;
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        EngineLogger.LogWarning($"Cannot list {folder}: {exception.Message}");
                        yield break;
                    }
                    yield return files.Current;
                }
            }
            finally
            {
                files?.Dispose();
            }
        }

        private static IEnumerable<FileInfo> EnumerateMovieFiles(string[] folders, string videoName = null)
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = 0,
                IgnoreInaccessible = true,
            };
            foreach (string folder in folders)
            {
                IEnumerable<FileInfo> files = ReadMovieFolder(folder, options);
                if (videoName != null)
                {
                    // Preserve folder precedence. Only ties within the same root use path order.
                    files = files.Where(file => Path.GetFileNameWithoutExtension(file.Name)
                            .Equals(videoName, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(file => file.FullName, StringComparer.Ordinal);
                }
                foreach (FileInfo file in files)
                    yield return file;
            }
        }

        internal string[] GetVideoFilePaths(string videoName) =>
            FindVideoFiles(GetMovieFolders(DataRoot), videoName, Application.platform);

        internal static string[] FindVideoFiles(string[] folders, string videoName, RuntimePlatform platform)
        {
            if (string.IsNullOrWhiteSpace(videoName))
                return Array.Empty<string>();

            var supported = UnitySupportedVideoFormats.GetSupportedVideoFormats(platform);
            // A directory can contain multiple encodings for different players.
            // File-system enumeration order varies across platforms.
            return EnumerateMovieFiles(folders, videoName)
                .Where(file => supported.Contains(file.Extension))
                .OrderBy(file => file.Extension.ToLowerInvariant() switch { ".webm" => 0, ".mp4" => 1, _ => 2 })
                .Select(file => file.FullName)
                .ToArray();
        }

        public bool HasVideo(string videoName)
        {
            if (string.IsNullOrWhiteSpace(videoName))
                return false;
            if (FindArchivedBinkMovies(_fileSystem, videoName).Any())
                return true;

            var supported = UnitySupportedVideoFormats.GetSupportedVideoFormats(Application.platform);
            return EnumerateMovieFiles(GetMovieFolders(DataRoot)).Any(file =>
                (supported.Contains(file.Extension) || file.Extension.Equals(".bik", StringComparison.OrdinalIgnoreCase)) &&
                Path.GetFileNameWithoutExtension(file.Name).Equals(videoName, StringComparison.OrdinalIgnoreCase));
        }

        public HashSet<string> GetAvailableVideoNames(IEnumerable<string> archiveCandidates = null)
        {
            HashSet<string> videos = new(StringComparer.OrdinalIgnoreCase);

            var supported = UnitySupportedVideoFormats.GetSupportedVideoFormats(Application.platform);
            foreach (FileInfo file in EnumerateMovieFiles(GetMovieFolders(DataRoot)))
            {
                if (!supported.Contains(file.Extension) && !file.Extension.Equals(".bik", StringComparison.OrdinalIgnoreCase))
                    continue;

                string stem = Path.GetFileNameWithoutExtension(file.Name);
                if (!string.IsNullOrEmpty(stem))
                    videos.Add(stem);
            }

            // The gallery knows its complete movie list. Resolve those paths via the CPK
            // index without reading the filenames of every mounted scene and sound archive.
            if (archiveCandidates != null)
            {
                foreach (string stem in archiveCandidates)
                {
                    if (!string.IsNullOrEmpty(stem) && !videos.Contains(stem) && FindArchivedBinkMovies(_fileSystem, stem).Any())
                        videos.Add(stem);
                }

                return videos;
            }

            foreach (string virtualPath in _fileSystem.Search(".bik"))
            {
                if (string.IsNullOrEmpty(virtualPath) ||
                    !virtualPath.EndsWith(".bik", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int sepIndex = virtualPath.IndexOf(DIR_SEPARATOR);
                if (sepIndex <= 0)
                {
                    continue;
                }

                string archiveName = virtualPath.Substring(0, sepIndex);
                bool isMovieArchive = false;
                foreach (string movieCpkName in FileConstants.MovieCpkFileNames)
                {
                    if (archiveName.Equals(movieCpkName, StringComparison.OrdinalIgnoreCase))
                    {
                        isMovieArchive = true;
                        break;
                    }
                }

                if (!isMovieArchive)
                {
                    continue;
                }

                string fileName = CoreUtility.GetFileName(virtualPath, DIR_SEPARATOR);
                string stem = Path.GetFileNameWithoutExtension(fileName);
                if (!string.IsNullOrEmpty(stem) && FindArchivedBinkMovies(_fileSystem, stem).Any())
                {
                    videos.Add(stem);
                }
            }

            return videos;
        }

        public bool TryOpenBinkVideoStream(string videoName, out Stream binkStream)
        {
            binkStream = OpenBinkVideoStreams(videoName).FirstOrDefault().Stream;
            return binkStream != null;
        }

        // Open only the next candidate. The caller owns each stream it receives,
        // including a candidate whose decoder rejects the header or first frame.
        internal IEnumerable<(string Path, Stream Stream)> OpenBinkVideoStreams(string videoName)
        {
            if (string.IsNullOrEmpty(videoName))
                yield break;

            foreach (var movie in OpenLooseBinkVideos(GetMovieFolders(DataRoot), videoName))
                yield return movie;
            foreach (var movie in OpenArchivedBinkVideos(_fileSystem, videoName))
                yield return movie;
        }

        internal static IEnumerable<(string Path, Stream Stream)> OpenArchivedBinkVideos(ICpkFileSystem files, string videoName)
        {
            foreach (string path in FindArchivedBinkMovies(files, videoName))
            {
                Stream stream;
                try
                {
                    stream = files.OpenRead(path);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
                {
                    // MiniLzo reports invalid compressed data as OverflowException.
                    EngineLogger.LogWarning($"Cannot open {path}: {exception.Message}");
                    continue;
                }
                yield return (path, stream);
            }
        }

        internal static IEnumerable<(string Path, Stream Stream)> OpenLooseBinkVideos(string[] folders, string videoName)
        {
            var candidates = EnumerateMovieFiles(folders, videoName)
                .Where(file => file.Extension.Equals(".bik", StringComparison.OrdinalIgnoreCase));
            foreach (FileInfo file in candidates)
            {
                Stream stream;
                try
                {
                    stream = file.OpenRead();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    EngineLogger.LogWarning($"Cannot open {file.FullName}: {exception.Message}");
                    continue;
                }
                yield return (file.FullName, stream);
            }
        }

        private static IEnumerable<string> FindArchivedBinkMovies(ICpkFileSystem files, string videoName)
        {
            foreach (string movieCpkName in FileConstants.MovieCpkFileNames)
            {
                string[] candidatePaths =
                {
                    $"{movieCpkName}{DIR_SEPARATOR}{FileConstants.MovieFolderName}{DIR_SEPARATOR}{videoName}.bik",
                    $"{movieCpkName}{DIR_SEPARATOR}2DEFFECT{DIR_SEPARATOR}{videoName}.bik",
                    $"{movieCpkName}{DIR_SEPARATOR}{videoName}.bik",
                };

                foreach (string virtualPath in candidatePaths)
                {
                    if (files.FileExists(virtualPath))
                        yield return virtualPath;
                }
            }
        }

        public (ITexture2D texture, bool hasAlphaChannel)[] GetEffectTextures(GraphicsEffectType effect, string texturePathFormat)
        {
            ITextureResourceProvider textureProvider = CreateTextureResourceProvider(
                CoreUtility.GetDirectoryName(texturePathFormat, DIR_SEPARATOR), usage: TextureUsage.Sprite);

            if (effect == GraphicsEffectType.Fire)
            {
                int numberOfFrames = EffectConstants.AnimatedFireEffectFrameCount;
                (ITexture2D texture, bool hasAlphaChannel)[] textures = new (ITexture2D texture, bool hasAlphaChannel)[numberOfFrames];
                for (int i = 0; i < numberOfFrames; i++)
                {
                    string textureNameFormat = CoreUtility.GetFileName(texturePathFormat, DIR_SEPARATOR);
                    ITexture2D texture = textureProvider.GetTexture(string.Format(textureNameFormat, i + 1), out var hasAlphaChannel);
                    textures[i] = (texture, hasAlphaChannel);
                }

                return textures;
            }

            return Array.Empty<(ITexture2D, bool)>();
        }

        internal ITexture2D GetCursorTexture(string name)
        {
            string cursorSpriteRelativePath = FileConstants.CursorSpriteFolderVirtualPath;
            // CursorManager owns these across city changes, which discard the scene texture cache.
            ITextureResourceProvider textureProvider = CreateTextureResourceProvider(cursorSpriteRelativePath,
                useCache: false, usage: TextureUsage.Sprite);
            return textureProvider.GetTexture(name);
        }

        private readonly MobileResourcePolicy _uploadPolicy;

        internal void FinishSceneUploads(bool completed)
        {
            if (_uploadPolicy == null)
                return;

            // Preloading can retire two sets even if loading or a scene listener throws.
            if (_textureCache is TextureCache cache)
                cache.TrimUnused(_uploadPolicy.BudgetBytes);

            if (completed && _textureFactory is UnityTextureFactory factory)
                _uploadPolicy.EndLoad(factory.UploadCount, Time.realtimeSinceStartupAsDouble);
            else
                _uploadPolicy.Cancel();
        }

        internal void CancelUploadObservation() => _uploadPolicy?.Cancel();

        internal void CollectManagedMemory()
        {
            double start = Time.realtimeSinceStartupAsDouble;
            GC.Collect();
            _uploadPolicy?.ExcludeCollectionTime(Time.realtimeSinceStartupAsDouble - start);
        }

        internal void UpdateSceneUploads()
        {
            if (_uploadPolicy is { Observing: true })
                _uploadPolicy.Sample(Time.realtimeSinceStartupAsDouble);
        }

        // Retain the street separately. A room may share its model directory with
        // the active street or a different room, even when scene names differ.
        private const int RecentRoomLimit = 2;
        private readonly List<ScnSceneInfo> _recentRooms = new(RecentRoomLimit);
        private ScnSceneInfo? _currentRoom;

        private bool TrackRoomTransition(ScnSceneInfo? previous, ScnSceneInfo next)
        {
            var room = _currentRoom;
            _currentRoom = next.SceneType == SceneType.InDoor ? next : null;
            if (previous is not { } outgoing || !outgoing.IsCity(next.CityName))
            {
                _recentRooms.Clear();
                return false;
            }

            // Compare actual directory names. ModelEquals also groups day/night
            // variants that can have different files.
            for (int i = 0; i < _recentRooms.Count; i++)
            {
                if (string.Equals(_recentRooms[i].Model, next.Model, StringComparison.OrdinalIgnoreCase))
                {
                    _recentRooms.RemoveAt(i);
                    break;
                }
            }
            if (room is not { } departed ||
                string.Equals(departed.Model, next.Model, StringComparison.OrdinalIgnoreCase) ||
                outgoing.SceneType == SceneType.OutDoor &&
                string.Equals(departed.Model, outgoing.Model, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            bool evicted = _recentRooms.Count == RecentRoomLimit;
            if (evicted)
            {
                RetireModel(_recentRooms[0]);
                _recentRooms.RemoveAt(0);
            }
            _recentRooms.Add(departed);
            return evicted;
        }

        private void RetireModel(ScnSceneInfo outgoing)
        {
            string directory = FileConstants.GetGameObjectModelFileVirtualPath(outgoing, string.Empty);
            bool OutgoingTexture(string key) => TextureProvider.IsWorldTextureInDirectory(key, directory);
            if (_uploadPolicy?.BudgetBytes > 0 && _textureCache is TextureCache cache)
                cache.RetireWhere(OutgoingTexture, _uploadPolicy.TransitionBudgetBytes);
            else
                _textureCache?.DisposeWhere(OutgoingTexture);
            RemoveModelFiles<PolFile>(directory);
            RemoveModelFiles<CvdFile>(directory);
            if (_gameResourceFileCache.TryGetValue(typeof(NavFile), out var navigation))
                navigation.Remove(FileConstants.GetNavFileVirtualPath(outgoing.CityName, outgoing.Model).ToLower());
        }

        private ScnSceneInfo? _resourceScene;
        private AsyncOperation _unload;

        public void Execute(ScenePreLoadingNotification notification)
        {
            if (_uploadPolicy != null && _textureFactory is UnityTextureFactory factory)
                _uploadPolicy.BeginLoad(factory.UploadCount);
            ScnSceneInfo next = notification.NewSceneInfo;
            ScnSceneInfo? previous = _resourceScene;
            bool evictedRoom = TrackRoomTransition(previous, next);
            _resourceScene = next;
            if (previous is not { } outgoing)
                return;

            if (!outgoing.IsCity(next.CityName))
            {
                DisposeTemporaryInMemoryGameResources();
            }
            else if (outgoing.SceneType == SceneType.OutDoor &&
                (next.SceneType == SceneType.InDoor || outgoing.Is(next.CityName, next.SceneName)))
            {
                // Keep the street through connected rooms. Scanning the whole
                // Unity heap for each doorway is wasteful until a model retires.
                if (next.SceneType == SceneType.InDoor)
                    _resourceScene = outgoing;
                if (!evictedRoom && RoomCache.CanOverlapLoads && RoomCache.HasRetainedStreet)
                    return;
            }
            else if (outgoing.SceneType is SceneType.Maze or SceneType.OutDoor &&
                     !string.Equals(next.Model, outgoing.Model, StringComparison.OrdinalIgnoreCase))
            {
                RetireModel(outgoing);
            }

            UnloadUnusedAssets();
        }

        private void RemoveModelFiles<T>(string directory)
        {
            if (!_gameResourceFileCache.TryGetValue(typeof(T), out var files))
                return;

            foreach (string path in files.Keys.Where(key => key.StartsWith(directory, StringComparison.OrdinalIgnoreCase)).ToArray())
                files.Remove(path);
        }

        internal void ReleaseReloadableCaches()
        {
            RoomCache.OnLowMemory();
            foreach (var room in _recentRooms)
            {
                RetireModel(room);
            }
            _recentRooms.Clear();
            _uploadPolicy?.OnLowMemory();
            if (_textureCache is TextureCache cache)
                cache.TrimUnused();
            // Hidden animated objects and chests retain playback state bound to a specific CVD
            // instance. Keep those models until scene teardown so reactivation reuses the same file.
            _fileSystem.DisposeAllInMemoryArchives();
            _gameResourceFileCache.Remove(typeof(PolFile));
            _gameResourceFileCache.Remove(typeof(Mv3File));
            UnloadUnusedAssets();
        }

        private void UnloadUnusedAssets()
        {
            if (_unload == null || _unload.isDone)
                _unload = Resources.UnloadUnusedAssets();
        }

        /// <summary>
        /// Dispose temporary in-memory resources that are only used in current scene block.
        /// </summary>
        private void DisposeTemporaryInMemoryGameResources()
        {
            RoomCache.Clear();
            if (_uploadPolicy?.BudgetBytes > 0 && _textureCache is TextureCache cache)
            {
                cache.DisposeWhere(key => !TextureProvider.IsWorldTexture(key));
                cache.RetireWhere(TextureProvider.IsWorldTexture, _uploadPolicy.TransitionBudgetBytes);
            }
            else
                _textureCache?.DisposeAll();

            // Clean up sprite cache after exiting current scene block
            foreach (ISprite sprite in _spriteCache.Values)
            {
                sprite.Destroy();
            }
            _spriteCache.Clear();

            // Dispose in-memory game resource files
            foreach (KeyValuePair<Type, Dictionary<string, object>> fileCache in _gameResourceFileCache)
            {
                if (fileCache.Key == typeof(Mv3File))
                {
                    // Dispose non-main actor mv3 files
                    // All main actor names start with "1"
                    string mainActorMv3 = $"{FileConstants.GetActorFolderName()}{DIR_SEPARATOR}1".ToLower();
                    string[] mv3FilesToDispose = fileCache.Value.Keys
                        .Where(mv3FilePath => !mv3FilePath.Contains(mainActorMv3))
                        .ToArray();
                    foreach (string mv3File in mv3FilesToDispose)
                    {
                        fileCache.Value.Remove(mv3File);
                    }
                }
                else if (fileCache.Key == typeof(ActorActionConfig) ||
                         fileCache.Key.IsSubclassOf(typeof(ActorActionConfig)))
                {
                    // These files are used/cached across scenes
                    // Do not dispose them since they will be used in next scene block
                }
                else // Dispose all other files during scene block transition
                {
                    fileCache.Value.Clear();
                }
            }

            Effects.InvalidatePreloads();
        }

    }
}
