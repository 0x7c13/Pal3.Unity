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
            Effects = new EffectRuntime(_fileSystem, _codepage);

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

        public T GetGameResourceFile<T>(string fileVirtualPath, bool useCache = true, byte[] data = null)
        {
            fileVirtualPath = fileVirtualPath.ToLower();

            if (useCache &&
                _gameResourceFileCache.ContainsKey(typeof(T)) &&
                _gameResourceFileCache[typeof(T)].ContainsKey(fileVirtualPath))
            {
                return (T)_gameResourceFileCache[typeof(T)][fileVirtualPath];
            }

            T file = ServiceLocator.Instance.Get<IFileReader<T>>().Read(
                data ?? _fileSystem.ReadAllBytes(fileVirtualPath), _codepage);

            if (useCache)
            {
                // initialize cache for this type of file if not exists
                if (!_gameResourceFileCache.ContainsKey(typeof(T)))
                {
                    _gameResourceFileCache[typeof(T)] = new Dictionary<string, object>();
                }
                _gameResourceFileCache[typeof(T)][fileVirtualPath] = file;
            }

            return file;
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

        private ITexture2D GetActorAvatarTexture(string actorName, string avatarTextureName)
        {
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

            if (!FileExists(actorConfigFilePath))
            {
                return null;
            }

            byte[] configData = _fileSystem.ReadAllBytes(actorConfigFilePath);
            string configHeaderStr = Encoding.ASCII.GetString(configData[..MV3_ACTOR_CONFIG_HEADER.Length]);

            if (string.Equals(MV3_ACTOR_CONFIG_HEADER, configHeaderStr))
            {
                return GetGameResourceFile<Mv3ActionConfig>(actorConfigFilePath, data: configData);
            }
            else // MOV actor config
            {
                return GetGameResourceFile<MovActionConfig>(actorConfigFilePath, data: configData);
            }
        }

        public string GetVideoFilePath(string videoName)
        {
            string videoFolder = $"{_fileSystem.GetRootPath()}{FileConstants.MovieFolderName}{Path.DirectorySeparatorChar}";

            if (!Directory.Exists(videoFolder))
            {
                throw new DirectoryNotFoundException($"Video directory does not exists: {videoFolder}");
            }

            HashSet<string> supportedVideoFormats = UnitySupportedVideoFormats.GetSupportedVideoFormats(Application.platform);

            if (TryGetVideoFilePathInternal(videoFolder, videoName, supportedVideoFormats, out string matchedPath))
            {
                return matchedPath;
            }

            throw new FileNotFoundException($"Cannot find video file: {videoName} under path: {videoFolder}. " +
                                $"Supported video formats are: {string.Join(" ", supportedVideoFormats)}");
        }

        public bool TryGetVideoFilePath(string videoName, out string videoFilePath)
        {
            string videoFolder = $"{_fileSystem.GetRootPath()}{FileConstants.MovieFolderName}{Path.DirectorySeparatorChar}";
            if (!Directory.Exists(videoFolder))
            {
                videoFilePath = null;
                return false;
            }

            HashSet<string> supportedVideoFormats = UnitySupportedVideoFormats.GetSupportedVideoFormats(Application.platform);
            return TryGetVideoFilePathInternal(videoFolder, videoName, supportedVideoFormats, out videoFilePath);
        }

        public bool HasVideo(string videoName)
        {
            if (string.IsNullOrEmpty(videoName))
            {
                return false;
            }

            if (TryGetVideoFilePath(videoName, out string videoFilePath) &&
                !string.IsNullOrEmpty(videoFilePath) &&
                File.Exists(videoFilePath))
            {
                return true;
            }

            string videoFolder = $"{_fileSystem.GetRootPath()}{FileConstants.MovieFolderName}{Path.DirectorySeparatorChar}";
            return TryFindLooseBinkVideo(videoFolder, videoName, out _) ||
                TryFindBinkVideoInArchives(videoName, out _);
        }

        public HashSet<string> GetAvailableVideoNames(IEnumerable<string> archiveCandidates = null)
        {
            HashSet<string> videos = new(StringComparer.OrdinalIgnoreCase);

            string videoFolder = $"{_fileSystem.GetRootPath()}{FileConstants.MovieFolderName}{Path.DirectorySeparatorChar}";
            if (Directory.Exists(videoFolder))
            {
                HashSet<string> supported = UnitySupportedVideoFormats.GetSupportedVideoFormats(Application.platform);
                foreach (FileInfo file in new DirectoryInfo(videoFolder).GetFiles("*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(file.Name).ToLowerInvariant();
                    if (!supported.Contains(ext) && !ext.Equals(".bik", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string stem = Path.GetFileNameWithoutExtension(file.Name);
                    if (!string.IsNullOrEmpty(stem))
                    {
                        videos.Add(stem);
                    }
                }
            }

            // The gallery knows its complete movie list. Resolve those paths via the CPK
            // index without reading the filenames of every mounted scene and sound archive.
            if (archiveCandidates != null)
            {
                foreach (string stem in archiveCandidates)
                {
                    if (!string.IsNullOrEmpty(stem) && !videos.Contains(stem) && TryFindBinkVideoInArchives(stem, out _))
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
                if (!string.IsNullOrEmpty(stem) && TryFindBinkVideoInArchives(stem, out _))
                {
                    videos.Add(stem);
                }
            }

            return videos;
        }

        public bool TryOpenBinkVideoStream(string videoName, out Stream binkStream)
        {
            if (string.IsNullOrEmpty(videoName))
            {
                binkStream = null;
                return false;
            }

            // 1. Check loose .bik files under the movie directory first
            string videoFolder = $"{_fileSystem.GetRootPath()}{FileConstants.MovieFolderName}{Path.DirectorySeparatorChar}";
            if (TryFindLooseBinkVideo(videoFolder, videoName, out string looseFilePath))
            {
                binkStream = File.OpenRead(looseFilePath);
                return true;
            }

            // 2. Fall back to mounted movie.cpk / movie_end.cpk archives
            if (TryFindBinkVideoInArchives(videoName, out string virtualPath))
            {
                binkStream = _fileSystem.OpenRead(virtualPath);
                return true;
            }

            binkStream = null;
            return false;
        }

        private static bool TryFindLooseBinkVideo(string videoFolder, string videoName, out string filePath)
        {
            if (Directory.Exists(videoFolder))
            {
                foreach (FileInfo file in new DirectoryInfo(videoFolder).GetFiles("*.*", SearchOption.AllDirectories))
                {
                    if (Path.GetExtension(file.Name).Equals(".bik", StringComparison.OrdinalIgnoreCase) &&
                        Path.GetFileNameWithoutExtension(file.Name).Equals(videoName, StringComparison.OrdinalIgnoreCase))
                    {
                        filePath = file.FullName;
                        return true;
                    }
                }
            }

            filePath = null;
            return false;
        }

        private bool TryFindBinkVideoInArchives(string videoName, out string matchedVirtualPath)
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
                    if (_fileSystem.FileExists(virtualPath))
                    {
                        matchedVirtualPath = virtualPath;
                        return true;
                    }
                }
            }

            matchedVirtualPath = null;
            return false;
        }

        private static bool TryGetVideoFilePathInternal(
            string videoFolder,
            string videoName,
            HashSet<string> supportedVideoFormats,
            out string videoFilePath)
        {
            foreach (FileInfo file in new DirectoryInfo(videoFolder).GetFiles($"*.*", SearchOption.AllDirectories))
            {
                string fileExtension = Path.GetExtension(file.Name).ToLower();
                if (supportedVideoFormats.Contains(fileExtension) &&
                    Path.GetFileNameWithoutExtension(file.Name).Equals(videoName, StringComparison.OrdinalIgnoreCase))
                {
                    videoFilePath = file.FullName;
                    return true;
                }
            }

            videoFilePath = null;
            return false;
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

        internal void UpdateSceneUploads()
        {
            if (_uploadPolicy is { Observing: true })
                _uploadPolicy.Sample(Time.realtimeSinceStartupAsDouble);
        }

        private ScnSceneInfo? _currentSceneInfo;
        private AsyncOperation _unload;

        public void Execute(ScenePreLoadingNotification notification)
        {
            if (_uploadPolicy != null && _textureFactory is UnityTextureFactory factory)
                _uploadPolicy.BeginLoad(factory.UploadCount);
            ScnSceneInfo next = notification.NewSceneInfo;
            ScnSceneInfo? previous = _currentSceneInfo;
            _currentSceneInfo = next;
            if (previous is not { } outgoing)
                return;

            if (!string.Equals(next.CityName, outgoing.CityName, StringComparison.OrdinalIgnoreCase))
            {
                DisposeTemporaryInMemoryGameResources();
            }
            else if (outgoing.SceneType == SceneType.Maze &&
                     !string.Equals(next.Model, outgoing.Model, StringComparison.OrdinalIgnoreCase))
            {
                // The old scene is detached. Rooms sharing a model can keep reusing its resources.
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
