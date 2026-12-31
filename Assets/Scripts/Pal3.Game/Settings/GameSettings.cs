// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Settings
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.IO;
    using System.Reflection;
    using System.Text;
    using Constants;
    using Core.Contract.Constants;
    using Core.Utilities;
    using Engine.Logging;
    using Engine.Utilities;
    using IngameDebugConsole;
    using UnityEngine;

    public sealed class GameSettings : SettingsBase, IDisposable
    {
        internal const string PersistentPathPrefix = "persistent://";

        public event Action<string> OnGameSettingsChanged;

        // Materials are selected at startup. Keep all dependent effects on that mode until restart.
        private bool? _startupToonRendering;

        internal bool EnhancedGraphicsActive => _startupToonRendering ?? ToonRendering;

        internal int WaterReflectionRateLimit =>
            _platform is RuntimePlatform.IPhonePlayer or RuntimePlatform.Android ? 30 : 60;

        // Only render depth of field when both the running and selected modes are enhanced.
        internal bool DepthOfFieldAvailable => EnhancedGraphicsActive && ToonRendering;

        internal int ActiveFireShadowBudget =>
            EnhancedGraphicsActive && ToonRealtimeShadows && ToonFireLighting && ToonFireShadows &&
            ToonShadowStrength > 0f && ToonFireIntensityScale > 0f && ToonFireRangeScale > 0f
                ? ToonFireShadowBudget : 0;

        public bool AllowMazeSaving
        {
            get; private set;
        }

        internal bool AlwaysEnableJusticeBook
        {
            get; private set;
        }

        private readonly string _streamingAssetsPath;
        private readonly string _persistentDataPath;
        private readonly string _executableDirectory;

        internal State.GlobalProgress Progress
        {
            get;
        }

        public string EffectiveGameDataFolderPath
        {
            get;
            private set;
        } = string.Empty;

        internal string StreamingAssetsGameDataFolderPath => CombineGameVariantPath(_streamingAssetsPath);

        internal string PersistentGameDataFolderPath => CombineGameVariantPath(_persistentDataPath);

        internal string PersistentDataRoot => _persistentDataPath;

        public GameSettings(ITransactionalKeyValueStore settingsStore)
            : this(
                settingsStore,
                Application.streamingAssetsPath,
                Application.persistentDataPath,
                Application.platform,
                ResolveExecutableDirectory(Application.platform, Application.dataPath),
                registerDebugCommands: true)
        {
        }

        internal GameSettings(
            ITransactionalKeyValueStore settingsStore,
            string streamingAssetsPath,
            string persistentDataPath,
            RuntimePlatform platform,
            string executableDirectory = null,
            bool registerDebugCommands = false) : base(settingsStore, platform)
        {
            _streamingAssetsPath = streamingAssetsPath ?? string.Empty;
            _persistentDataPath = persistentDataPath ?? string.Empty;
            _executableDirectory = executableDirectory ?? string.Empty;

            Progress = new State.GlobalProgress(settingsStore);
            if (registerDebugCommands)
            {
                InitDefaultSettings();
                RegisterDebugCommands();
            }

            PropertyChanged += OnPropertyChanged;
        }

        private void RegisterDebugCommands()
        {
            DebugLogConsole.AddCommand<int>("Settings.VSyncCount",
                "设置垂直同步设定（0：关闭，1：开启，2: 开启（每2帧刷新）)", _ => VSyncCount = _);
            DebugLogConsole.AddCommand<int>("Settings.TargetFrameRate",
                "设置帧率上限（-1：跟随屏幕，正数：帧/秒；按当前设备能力适配）", _ => TargetFrameRate = _);
            DebugLogConsole.AddCommand<float>("Settings.CameraRotationSpeed",
                "设置视角转动速度（0.5–3倍）", value => CameraRotationSpeed = value);
            DebugLogConsole.AddCommand<float>("Settings.ResolutionScale",
                "切换至自定义渲染比例（0.1–1）。原生分辨率下缩小时切换为普通缩放。", SetCustomResolutionScale);
            DebugLogConsole.AddCommand<float>("Settings.MusicVolume",
                "设置音乐音量设定（0.0：静音，1.0：最大音量）", _ => MusicVolume = _);
            DebugLogConsole.AddCommand<float>("Settings.SfxVolume",
                "设置音效音量设定（0.0：静音，1.0：最大音量）", _ => SfxVolume = _);
            DebugLogConsole.AddCommand<bool>("Settings.IsDebugInfoEnabled",
                "设置调试信息显示设定（true：开启，false：关闭）", _ => IsDebugInfoEnabled = _);
            DebugLogConsole.AddCommand<bool>("Settings.IsTurnBasedCombatEnabled",
                "设置战斗开关（true：开启，false：秒杀接触到的敌人，战斗自动判胜（除必败战斗以外））", _ => IsTurnBasedCombatEnabled = _);
            DebugLogConsole.AddCommand<string>("Settings.GameDataFolderPath",
                "设置自定义游戏数据文件夹路径", _ => GameDataFolderPath = NormalizeDirectoryPath(_));
            DebugLogConsole.AddCommand<string>("Settings.PreferredGameDataFolderPath",
                "设置下次加载优先使用的游戏数据文件夹路径", path =>
                {
                    bool saved = string.IsNullOrWhiteSpace(path)
                        ? TryClearAndSavePreferredGameDataFolderPath(out Exception error)
                        : TrySetAndSavePreferredGameDataFolderPath(path, out error);
                    if (!saved)
                    {
                        EngineLogger.LogWarning($"Settings.PreferredGameDataFolderPath 保存失败：{error?.GetBaseException().Message}");
                    }
                });

            DebugLogConsole.AddCommand<bool>("Settings.ToonRendering",
                "切换画面效果（开启为增强版，关闭为原版），重新加载后生效", enabled =>
                {
                    ToonRendering = enabled;
                    SaveSettings();
                });

            RegisterVisualOption(nameof(ToonContactShadows), "环境光遮蔽", enabled => ToonContactShadows = enabled);
            RegisterVisualOption(nameof(ToonWaterReflection), "高级水面", enabled => ToonWaterReflection = enabled);
            RegisterVisualOption(nameof(ToonSnow), "雪地足迹", enabled => ToonSnow = enabled);
            RegisterVisualOption(nameof(ToonFireShadows), "火光投影", enabled => ToonFireShadows = enabled);

            RegisterVisualOption(nameof(ToonEnvironmentContrast), "环境明暗对比", enabled => ToonEnvironmentContrast = enabled);
            if (Scene.Details.ScenePack.Catalog.HasCapabilities)
            {
                RegisterVisualOption(nameof(ToonSceneDetails), "插件全局开关", enabled => ToonSceneDetails = enabled);
            }
            RegisterVisualOption(nameof(ToonFireLighting), "火光照明", enabled => ToonFireLighting = enabled);
            RegisterVisualOption(nameof(ToonBakedShadows), "原版烘焙阴影", enabled => ToonBakedShadows = enabled);
            RegisterVisualOption(nameof(ToonRealtimeShadows), "实时投影", enabled => ToonRealtimeShadows = enabled);
            RegisterVisualStrength(nameof(ToonEnvironmentContrastStrength), "环境明暗对比强度（0–1）", value => ToonEnvironmentContrastStrength = value);
            RegisterVisualStrength(nameof(ToonCharacterLightingStrength), "角色补光强度（0–1）", value => ToonCharacterLightingStrength = value);
            RegisterVisualStrength(nameof(ToonFireIntensityScale), "火光亮度倍率（0–3）", value => ToonFireIntensityScale = value, maximum: 3f);
            RegisterVisualStrength(nameof(ToonFireRangeScale), "火光范围倍率（0–2）", value => ToonFireRangeScale = value, maximum: 2f);
            DebugLogConsole.AddCommand<int>("Settings.ToonFireShadowBudget", "设置火光投影灯上限（0–4）", value =>
            {
                if (value < 0 || value > MaximumFireShadowBudget)
                {
                    EngineLogger.LogWarning($"Settings.ToonFireShadowBudget: {value} 无效，范围为 0–{MaximumFireShadowBudget}。");
                    return;
                }
                ToonFireShadowBudget = value;
                SaveSettings();
            });
            RegisterVisualStrength(nameof(ToonShadowStrength), "实时阴影强度（0–1）", value => ToonShadowStrength = value);
            RegisterVisualStrength(nameof(ToonBakedShadowStrength), "原版烘焙阴影强度（0–1）", value => ToonBakedShadowStrength = value);

            DebugLogConsole.AddCommand("Settings.Save",
                "保存所有设置", SaveSettings);
            DebugLogConsole.AddCommand("Settings.Reset",
                "重置所有设置", ResetSettings);
            DebugLogConsole.AddCommand("Settings.Print",
                "打印所有设置", PrintCurrentSettings);
        }

        internal void SetCustomResolutionScale(float scale)
        {
            if (scale is not (>= .1f and <= 1f))
            {
                EngineLogger.LogWarning("渲染比例必须在 0.1 至 1 之间。");
                return;
            }

            // Loading a saved custom value must not override a named preset.
            // Only an explicit console command selects Custom.
            ResolutionScale = scale;
            UpscalingQuality = UpscalingQuality.Custom;
            if (Upscaling == UpscalingMethod.Native && UpscalingPolicy.CustomScale(scale) < 1f)
                Upscaling = UpscalingMethod.Basic;
        }

        private void RegisterVisualOption(string name, string label, Action<bool> apply)
        {
            DebugLogConsole.AddCommand<bool>($"Settings.{name}", $"设置{label}", enabled =>
            {
                apply(enabled);
                SaveSettings();
            });
        }

        private void RegisterVisualStrength(string name, string label, Action<float> apply, float maximum = 1f)
        {
            DebugLogConsole.AddCommand<float>($"Settings.{name}", $"设置{label}", value =>
            {
                if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f || value > maximum)
                {
                    EngineLogger.LogWarning($"Settings.{name}: {value} 无效，范围为 0–{maximum}，且必须为有限数值。");
                    return;
                }
                apply(value);
                SaveSettings();
            });
        }

        private float LoadVisualStrength(string name, float fallback, float maximum)
        {
            return SettingsStore.TryGet(name, out float value) &&
                   !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f && value <= maximum
                ? value : fallback;
        }

        public void Dispose()
        {
            PropertyChanged -= OnPropertyChanged;
        }

        private void OnPropertyChanged(object sender, PropertyChangedEventArgs args)
        {
            OnGameSettingsChanged?.Invoke(args.PropertyName);
        }

        private void InitDefaultSettings()
        {
            // Game should never trigger device sleep
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            // Hide keyboard on handheld devices
            if (UnityEngineUtility.IsHandheldDevice())
            {
                TouchScreenKeyboard.hideInput = true;
            }
        }

        public void InitOrLoadSettings()
        {
            LoadUpscalingPreferences();
            if (SettingsStore.TryGet(nameof(Language), out Language language) && Enum.IsDefined(typeof(Language), language))
            {
                Language = language;
            }
            else
            {
                // Simplified Chinese by default
                Language = Language.SimplifiedChinese;
            }

            if (SettingsStore.TryGet(nameof(VSyncCount), out int vSyncCount))
            {
                VSyncCount = vSyncCount;
            }
            else
            {
                // Missing keys, including older installs, use the desktop synchronized default.
                // An explicitly saved zero continues to disable v-sync.
                VSyncCount = UnityEngineUtility.IsDesktopDevice() ? 1 : 0;
            }

            if (SettingsStore.TryGet(nameof(AntiAliasing), out int antiAliasing))
            {
                AntiAliasing = antiAliasing;
            }
            else
            {
                // Retain the legacy key for compatibility; runtime MSAA is disabled.
                AntiAliasing = 0;
            }

            TargetFrameRate = SettingsStore.TryGet(nameof(TargetFrameRate), out int targetFrameRate) && targetFrameRate > 0
                ? targetFrameRate : -1;
            ResolutionScale = SettingsStore.TryGet(nameof(ResolutionScale), out float resolutionScale) &&
                resolutionScale is > 0 and <= 1 ? resolutionScale : .75f;
            CameraRotationSpeed = SettingsStore.TryGet(nameof(CameraRotationSpeed), out float rotationSpeed) &&
                rotationSpeed is >= .5f and <= 3f ? rotationSpeed : 1f;

            if (SettingsStore.TryGet(nameof(MusicVolume), out float musicVolume))
            {
                MusicVolume = musicVolume;
            }
            else
            {
                // 50% music volume by default
                MusicVolume = 0.5f;
            }

            if (SettingsStore.TryGet(nameof(SfxVolume), out float sfxVolume))
            {
                SfxVolume = sfxVolume;
            }
            else
            {
                // 50% sfx volume by default
                SfxVolume = 0.5f;
            }

            ToonRendering = !SettingsStore.TryGet(nameof(ToonRendering), out bool toonRendering) || toonRendering;
            _startupToonRendering ??= ToonRendering;
            SpellEffects = SettingsStore.TryGet(nameof(SpellEffects), out EffectQuality quality) && quality == EffectQuality.Original
                ? EffectQuality.Original : EffectQuality.Ultra;
            bool desktop = UnityEngineUtility.IsDesktopDevice();
            MinimapFollowsCamera = SettingsStore.TryGet(MinimapDirectionKey, out bool followCamera) && followCamera;
            GamepadVibration = SettingsStore.TryGet(nameof(GamepadVibration), out bool vibration) && vibration;
            DepthOfField = SettingsStore.TryGet(nameof(DepthOfField), out DepthOfFieldQuality depthOfField) &&
                           Enum.IsDefined(typeof(DepthOfFieldQuality), depthOfField) ? depthOfField : DepthOfFieldQuality.Off;
            ToonContactShadows = !SettingsStore.TryGet(nameof(ToonContactShadows), out bool contactShadows) || contactShadows;
            if (SettingsStore.TryGet(nameof(ToonWaterQuality), out WaterQuality water) &&
                Enum.IsDefined(typeof(WaterQuality), water))
            {
                ToonWaterQuality = water;
            }
            else
            {
                // Existing players keep the appearance of their previous on/off setting.
                ToonWaterReflection = !SettingsStore.TryGet(nameof(ToonWaterReflection), out bool enabled) || enabled;
            }
            ToonSnow = !SettingsStore.TryGet(nameof(ToonSnow), out bool toonSnow) || toonSnow;
            ToonFireShadows = SettingsStore.TryGet(FireShadowsSettingsKey, out bool fireShadows)
                ? fireShadows : true;

            ToonEnvironmentContrast = !SettingsStore.TryGet(nameof(ToonEnvironmentContrast), out bool toonEnvironmentContrast) || toonEnvironmentContrast;
            ToonSceneDetails = !SettingsStore.TryGet(nameof(ToonSceneDetails), out bool sceneDetails) || sceneDetails;
            ToonFireLighting = !SettingsStore.TryGet(nameof(ToonFireLighting), out bool toonFireLighting) || toonFireLighting;
            ToonBakedShadows = !SettingsStore.TryGet(nameof(ToonBakedShadows), out bool toonBakedShadows) || toonBakedShadows;
            ToonRealtimeShadows = !SettingsStore.TryGet(nameof(ToonRealtimeShadows), out bool toonRealtimeShadows) || toonRealtimeShadows;
            ToonEnvironmentContrastStrength = LoadVisualStrength(nameof(ToonEnvironmentContrastStrength), 1.0f, 1.0f);
            ToonCharacterLightingStrength = LoadVisualStrength(nameof(ToonCharacterLightingStrength), 0.9f, 1.0f);
            ToonFireIntensityScale = LoadVisualStrength(nameof(ToonFireIntensityScale), 1.0f, 3.0f);
            ToonFireRangeScale = LoadVisualStrength(nameof(ToonFireRangeScale), 1.0f, 2.0f);
            ToonFireShadowBudget = SettingsStore.TryGet(nameof(ToonFireShadowBudget), out int shadowBudget) &&
                                   shadowBudget is >= 0 and <= MaximumFireShadowBudget ? shadowBudget : desktop ? 4 : 1;
            ToonShadowStrength = LoadVisualStrength(nameof(ToonShadowStrength), 0.95f, 1.0f);
            ToonBakedShadowStrength = LoadVisualStrength(nameof(ToonBakedShadowStrength), 0.65f, 1.0f);

            IsVoiceOverEnabled = SettingsStore.TryGet(nameof(IsVoiceOverEnabled), out bool voiceOver) && voiceOver;
            IsDebugInfoDetailed = SettingsStore.TryGet(nameof(IsDebugInfoDetailed), out bool detailed) && detailed;

            bool hasCombatPreference = SettingsStore.TryGet(TurnBasedCombatPreference, out bool isTurnBasedCombatEnabled) ||
                SettingsStore.TryGet(nameof(IsTurnBasedCombatEnabled), out isTurnBasedCombatEnabled);
            IsTurnBasedCombatEnabled = !hasCombatPreference || isTurnBasedCombatEnabled;
            AllowMazeSaving = SettingsStore.TryGet(nameof(AllowMazeSaving), out bool mazeSaving) && mazeSaving;
            AlwaysEnableJusticeBook = SettingsStore.TryGet(nameof(AlwaysEnableJusticeBook), out bool justiceBook) && justiceBook;
            ApplyGameSpeed(SettingsStore.TryGet(nameof(GameSpeed), out float speed) && GameSpeeds.Contains(speed) ? speed : 1f);

            if (SettingsStore.TryGet(nameof(IsDebugInfoEnabled), out bool isDebugInfoEnabled))
            {
                IsDebugInfoEnabled = isDebugInfoEnabled;
            }
            else
            {
                // Enable debug info by default
                IsDebugInfoEnabled = true;
            }

            if (SettingsStore.TryGet(nameof(GameDataFolderPath), out string gameDataFolderPath))
            {
                GameDataFolderPath = DecodeGameDataFolderPath(gameDataFolderPath);
            }
            else
            {
                GameDataFolderPath = string.Empty;
            }

            if (SettingsStore.TryGet(PreferredGameDataFolderPathKey, out string preferredGameDataFolderPath))
            {
                PreferredGameDataFolderPath = DecodeGameDataFolderPath(preferredGameDataFolderPath);
            }
            else
            {
                PreferredGameDataFolderPath = string.Empty;
            }

            EngineLogger.Log($"Settings initialized");
            PrintCurrentSettings();
        }

        public IEnumerable<string> GetGameDataFolderSearchLocations()
        {
            var seen = new HashSet<string>(PathComparer);

            // Explicit user override always takes precedence over last-known and embedded data
            // on all platforms (including iOS overriding StreamingAssets).
            if (!string.IsNullOrEmpty(PreferredGameDataFolderPath))
            {
                string preferred = NormalizeDirectoryPath(PreferredGameDataFolderPath);
                if (!string.IsNullOrEmpty(preferred) && seen.Add(TrimDirectorySeparators(preferred)))
                {
                    yield return preferred;
                }
            }

            // Last explicit/compatible root (e.g. initial desktop pick, legacy 0.82 setting,
            // console override, or test PlayerPrefs override).
            if (!string.IsNullOrEmpty(GameDataFolderPath))
            {
                string saved = NormalizeDirectoryPath(GameDataFolderPath);
                if (!string.IsNullOrEmpty(saved) && seen.Add(TrimDirectorySeparators(saved)))
                {
                    yield return saved;
                }
            }

            foreach (string location in GetAutomaticGameDataFolderSearchLocations())
            {
                if (seen.Add(TrimDirectorySeparators(location)))
                {
                    yield return location;
                }
            }
        }

        internal IEnumerable<string> GetAutomaticGameDataFolderSearchLocations()
        {
            var seen = new HashSet<string>(PathComparer);

            // Try current executable directory on Windows and Linux
            if ((_platform == RuntimePlatform.WindowsPlayer ||
                 _platform == RuntimePlatform.LinuxPlayer) &&
                !string.IsNullOrEmpty(_executableDirectory))
            {
                string executablePath = NormalizeDirectoryPath(_executableDirectory);
                if (!string.IsNullOrEmpty(executablePath) && seen.Add(TrimDirectorySeparators(executablePath)))
                {
                    yield return executablePath;
                }
            }

            // Streaming assets path (embedded game data)
            string streamingPath = StreamingAssetsGameDataFolderPath;
            if (!string.IsNullOrEmpty(streamingPath) && seen.Add(TrimDirectorySeparators(streamingPath)))
            {
                yield return streamingPath;
            }

            // Persistent data path (default local copy)
            string persistentPath = PersistentGameDataFolderPath;
            if (!string.IsNullOrEmpty(persistentPath) && seen.Add(TrimDirectorySeparators(persistentPath)))
            {
                yield return persistentPath;
            }
        }

        internal void SetPreferredGameDataFolderPath(string path)
        {
            PreferredGameDataFolderPath = NormalizeDirectoryPath(path);
        }

        internal void ClearPreferredGameDataFolderPath()
        {
            PreferredGameDataFolderPath = string.Empty;
            GameDataFolderPath = string.Empty;
        }

        internal bool TrySetAndSavePreferredGameDataFolderPath(string path, out Exception error)
        {
            error = null;
            string normalized = NormalizeDirectoryPath(path);
            string previousPreferred = PreferredGameDataFolderPath;
            string previousSaved = GameDataFolderPath;
            bool snapshotCaptured = false;
            bool hadRawPreferred = false;
            string previousRawPreferred = null;

            try
            {
                hadRawPreferred = SettingsStore.TryGet(PreferredGameDataFolderPathKey, out previousRawPreferred);
                snapshotCaptured = true;

                if (string.IsNullOrEmpty(normalized))
                {
                    SettingsStore.DeleteKey(PreferredGameDataFolderPathKey);
                }
                else
                {
                    SettingsStore.Set(PreferredGameDataFolderPathKey, EncodeGameDataFolderPath(normalized));
                }

                SaveSettings();
                RestoreGameDataFolderPathFields(normalized, previousSaved);
                return true;
            }
            catch (Exception exception)
            {
                error = exception;
                if (snapshotCaptured)
                {
                    TryRestoreRawStoreKey(PreferredGameDataFolderPathKey, hadRawPreferred, previousRawPreferred);
                }

                RestoreGameDataFolderPathFields(previousPreferred, previousSaved);
                return false;
            }
        }

        internal bool TryClearAndSavePreferredGameDataFolderPath(out Exception error)
        {
            error = null;
            string previousPreferred = PreferredGameDataFolderPath;
            string previousSaved = GameDataFolderPath;
            bool snapshotCaptured = false;
            bool hadRawPreferred = false;
            string previousRawPreferred = null;
            bool hadRawSaved = false;
            string previousRawSaved = null;

            try
            {
                hadRawPreferred = SettingsStore.TryGet(PreferredGameDataFolderPathKey, out previousRawPreferred);
                hadRawSaved = SettingsStore.TryGet(nameof(GameDataFolderPath), out previousRawSaved);
                snapshotCaptured = true;

                SettingsStore.DeleteKey(PreferredGameDataFolderPathKey);
                SettingsStore.DeleteKey(nameof(GameDataFolderPath));
                SaveSettings();
                RestoreGameDataFolderPathFields(string.Empty, string.Empty);
                return true;
            }
            catch (Exception exception)
            {
                error = exception;
                if (snapshotCaptured)
                {
                    TryRestoreRawStoreKey(PreferredGameDataFolderPathKey, hadRawPreferred, previousRawPreferred);
                    TryRestoreRawStoreKey(nameof(GameDataFolderPath), hadRawSaved, previousRawSaved);
                }

                RestoreGameDataFolderPathFields(previousPreferred, previousSaved);
                return false;
            }
        }

        internal bool TrySaveGlobalSettings(bool combatEnabled, float speed, out Exception error) =>
            TrySaveGlobalSettings(combatEnabled, speed, AllowMazeSaving, AlwaysEnableJusticeBook, out error);

        internal bool TrySaveGlobalSettings(bool combatEnabled, float speed, bool allowMazeSaving,
            bool alwaysEnableJusticeBook, out Exception error)
        {
            error = null;
            if (!GameSpeeds.Contains(speed))
            {
                error = new ArgumentOutOfRangeException(nameof(speed));
                return false;
            }

            bool changeCombat = combatEnabled != IsTurnBasedCombatEnabled;
            bool changeSpeed = speed != GameSpeed;
            bool changeMaze = allowMazeSaving != AllowMazeSaving;
            bool changeBook = alwaysEnableJusticeBook != AlwaysEnableJusticeBook;
            if (!changeCombat && !changeSpeed && !changeMaze && !changeBook)
                return true;

            bool snapshotCaptured = false;
            bool previousCombat = false;
            float previousSpeed = 1f;
            bool hadCombat = false;
            bool hadSpeed = false;
            bool previousMaze = false;
            bool hadMaze = false;
            bool previousBook = false;
            bool hadBook = false;
            try
            {
                hadCombat = changeCombat && SettingsStore.TryGet(TurnBasedCombatPreference, out previousCombat);
                hadMaze = changeMaze && SettingsStore.TryGet(nameof(AllowMazeSaving), out previousMaze);
                hadBook = changeBook && SettingsStore.TryGet(nameof(AlwaysEnableJusticeBook), out previousBook);
                hadSpeed = changeSpeed && SettingsStore.TryGet(nameof(GameSpeed), out previousSpeed);
                snapshotCaptured = true;
                if (changeCombat)
                    SettingsStore.Set(TurnBasedCombatPreference, combatEnabled);
                if (changeMaze)
                    SettingsStore.Set(nameof(AllowMazeSaving), allowMazeSaving);
                if (changeBook)
                    SettingsStore.Set(nameof(AlwaysEnableJusticeBook), alwaysEnableJusticeBook);
                if (changeSpeed)
                    SettingsStore.Set(nameof(GameSpeed), speed);
                SaveSettings();
            }
            catch (Exception exception)
            {
                if (snapshotCaptured && changeCombat)
                    TryRestoreRawStoreKey(TurnBasedCombatPreference, hadCombat, previousCombat);
                if (snapshotCaptured && changeMaze)
                    TryRestoreRawStoreKey(nameof(AllowMazeSaving), hadMaze, previousMaze);
                if (snapshotCaptured && changeBook)
                    TryRestoreRawStoreKey(nameof(AlwaysEnableJusticeBook), hadBook, previousBook);
                if (snapshotCaptured && changeSpeed)
                    TryRestoreRawStoreKey(nameof(GameSpeed), hadSpeed, previousSpeed);
                error = exception;
                return false;
            }

            if (changeCombat)
                ApplyTurnBasedCombat(combatEnabled);
            AllowMazeSaving = allowMazeSaving;
            AlwaysEnableJusticeBook = alwaysEnableJusticeBook;
            ApplyGameSpeed(speed);
            return true;
        }

        private void TryRestoreRawStoreKey<T>(string key, bool hadValue, T previousValue)
        {
            try
            {
                if (hadValue)
                {
                    SettingsStore.Set(key, previousValue);
                }
                else
                {
                    SettingsStore.DeleteKey(key);
                }
            }
            catch (Exception rollbackError)
            {
                EngineLogger.LogWarning($"Unable to roll back settings key '{key}': {rollbackError.Message}");
            }
        }

        internal bool TrySaveStartupImport(string path, out Exception error)
        {
            string previousSaved = GameDataFolderPath;
            string previousEffective = EffectiveGameDataFolderPath;
            bool captured = false;
            bool hadValue = false;
            string raw = null;
            try
            {
                hadValue = SettingsStore.TryGet(nameof(GameDataFolderPath), out raw);
                captured = true;
                RecordLoadedGameDataFolderPath(path, fromExplicitUserSelection: true);
                SaveSettings();
                error = null;
                return true;
            }
            catch (Exception exception)
            {
                if (captured)
                    TryRestoreRawStoreKey(nameof(GameDataFolderPath), hadValue, raw);
                EffectiveGameDataFolderPath = previousEffective;
                RestoreGameDataFolderPathFields(PreferredGameDataFolderPath, previousSaved);
                error = exception;
                return false;
            }
        }

        internal void RecordLoadedGameDataFolderPath(string loadedPath, bool fromExplicitUserSelection = false)
        {
            string normalized = NormalizeDirectoryPath(loadedPath);
            EffectiveGameDataFolderPath = normalized;

            // Never overwrite PreferredGameDataFolderPath during startup or fallback.
            // Only persist GameDataFolderPath for non-automatic roots (initial user pick,
            // legacy custom root, or a successfully loaded preferred override).
            if (string.IsNullOrEmpty(normalized) || IsAutomaticSearchLocation(normalized))
            {
                return;
            }

            if (fromExplicitUserSelection ||
                string.IsNullOrEmpty(PreferredGameDataFolderPath) ||
                AreSameDirectoryPath(normalized, PreferredGameDataFolderPath))
            {
                GameDataFolderPath = normalized;
            }
        }

        internal bool IsAutomaticSearchLocation(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            foreach (string location in GetAutomaticGameDataFolderSearchLocations())
            {
                if (AreSameDirectoryPath(path, location))
                {
                    return true;
                }
            }

            return false;
        }

        internal bool IsEmbeddedGameDataLocation(string path)
        {
            return !string.IsNullOrWhiteSpace(path) &&
                   !string.IsNullOrEmpty(StreamingAssetsGameDataFolderPath) &&
                   AreSameDirectoryPath(path, StreamingAssetsGameDataFolderPath);
        }

        internal bool HasEmbeddedGameData()
        {
            string embedded = StreamingAssetsGameDataFolderPath;
            return !string.IsNullOrEmpty(embedded) &&
                   File.Exists(Path.Combine(embedded, FileConstants.BaseDataCpkFileRelativePath));
        }

        internal string GetExpectedAutomaticGameDataFolderPath()
        {
            foreach (string location in GetAutomaticGameDataFolderSearchLocations())
            {
                if (File.Exists(Path.Combine(location, FileConstants.BaseDataCpkFileRelativePath)))
                {
                    return location;
                }
            }

            return string.Empty;
        }

        internal bool HasAutomaticGameDataCandidate()
        {
            return !string.IsNullOrEmpty(GetExpectedAutomaticGameDataFolderPath());
        }

        internal bool HasPendingGameDataFolderChange()
        {
            if (string.IsNullOrEmpty(EffectiveGameDataFolderPath))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(PreferredGameDataFolderPath))
            {
                return !AreSameDirectoryPath(PreferredGameDataFolderPath, EffectiveGameDataFolderPath);
            }

            if (!string.IsNullOrEmpty(GameDataFolderPath))
            {
                return !AreSameDirectoryPath(GameDataFolderPath, EffectiveGameDataFolderPath);
            }

            string expectedAutomatic = GetExpectedAutomaticGameDataFolderPath();
            if (!string.IsNullOrEmpty(expectedAutomatic))
            {
                return !AreSameDirectoryPath(expectedAutomatic, EffectiveGameDataFolderPath);
            }

            return !IsAutomaticSearchLocation(EffectiveGameDataFolderPath);
        }

        internal bool CanResetGameDataFolderToAutomatic()
        {
            return !string.IsNullOrEmpty(PreferredGameDataFolderPath) ||
                   (!string.IsNullOrEmpty(GameDataFolderPath) && HasAutomaticGameDataCandidate());
        }

        internal bool AreSameDirectoryPath(string left, string right)
        {
            if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            {
                return false;
            }

            string normalizedLeft = TrimDirectorySeparators(NormalizeDirectoryPath(left));
            string normalizedRight = TrimDirectorySeparators(NormalizeDirectoryPath(right));
            return string.Equals(normalizedLeft, normalizedRight, PathComparison);
        }

        internal override string EncodeGameDataFolderPath(string path)
        {
            string normalized = NormalizeDirectoryPath(path);
            if (string.IsNullOrEmpty(normalized))
            {
                return string.Empty;
            }

            if (string.IsNullOrWhiteSpace(_persistentDataPath))
            {
                return normalized;
            }

            string persistentPrefix = NormalizeDirectoryPath(_persistentDataPath);
            string trimmedPath = TrimDirectorySeparators(normalized);
            string trimmedPersistent = TrimDirectorySeparators(persistentPrefix);
            if (trimmedPath.Length > trimmedPersistent.Length &&
                trimmedPath.StartsWith(persistentPrefix, PathComparison))
            {
                string relative = trimmedPath.Substring(persistentPrefix.Length)
                    .Replace(Path.DirectorySeparatorChar, '/')
                    .Replace(Path.AltDirectorySeparatorChar, '/')
                    .Trim('/');
                if (!string.IsNullOrEmpty(relative))
                {
                    return PersistentPathPrefix + relative;
                }
            }

            return normalized;
        }

        internal string DecodeGameDataFolderPath(string storedPath)
        {
            if (string.IsNullOrWhiteSpace(storedPath))
            {
                return string.Empty;
            }

            string trimmed = storedPath.Trim();
            if (!trimmed.StartsWith(PersistentPathPrefix, StringComparison.Ordinal))
            {
                return NormalizeDirectoryPath(trimmed);
            }

            if (string.IsNullOrWhiteSpace(_persistentDataPath))
            {
                return string.Empty;
            }

            string relative = trimmed.Substring(PersistentPathPrefix.Length).Trim('/');
            if (string.IsNullOrEmpty(relative) || relative.Contains('\\') || relative.Contains(':'))
            {
                return string.Empty;
            }

            string[] segments = relative.Split('/');
            foreach (string segment in segments)
            {
                if (string.IsNullOrEmpty(segment) || segment == "." || segment == "..")
                {
                    return string.Empty;
                }
            }

            try
            {
                string persistentPrefix = NormalizeDirectoryPath(_persistentDataPath);
                string combined = Path.GetFullPath(Path.Combine(persistentPrefix, Path.Combine(segments)));
                string normalizedCombined = NormalizeDirectoryPath(combined);
                if (!TrimDirectorySeparators(normalizedCombined).StartsWith(persistentPrefix, PathComparison))
                {
                    return string.Empty;
                }

                return normalizedCombined;
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return string.Empty;
            }
        }

        internal static string NormalizeDirectoryPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            string trimmed = path.Trim();
            try
            {
                trimmed = Path.GetFullPath(trimmed);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Preserve original string if it cannot be canonicalized.
            }

            return trimmed.EndsWith(Path.DirectorySeparatorChar)
                ? trimmed
                : trimmed + Path.DirectorySeparatorChar;
        }

        internal static string TrimDirectorySeparators(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.IsNullOrEmpty(trimmed) ? path : trimmed;
        }

        private StringComparison PathComparison =>
            _platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor or RuntimePlatform.OSXPlayer or RuntimePlatform.OSXEditor
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

        private StringComparer PathComparer =>
            PathComparison == StringComparison.OrdinalIgnoreCase
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal;

        private string CombineGameVariantPath(string root)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                return string.Empty;
            }

            return NormalizeDirectoryPath(Path.Combine(root, GameConstants.AppName));
        }

        private static string ResolveExecutableDirectory(RuntimePlatform platform, string dataPath)
        {
            if ((platform != RuntimePlatform.WindowsPlayer && platform != RuntimePlatform.LinuxPlayer) ||
                string.IsNullOrWhiteSpace(dataPath))
            {
                return string.Empty;
            }

            DirectoryInfo directoryInfo = new DirectoryInfo(dataPath).Parent;
            return directoryInfo != null ? directoryInfo.FullName : string.Empty;
        }

        public void SaveSettings()
        {
            SettingsStore.Commit();
        }

        public void ResetSettings()
        {
            // Delete all settings keys
            foreach (PropertyInfo property in typeof(SettingsBase).GetProperties())
            {
                SettingsStore.DeleteKey(property.Name);
            }

            SettingsStore.DeleteKey("ToonCharacterLighting");
            SettingsStore.DeleteKey("ToonNightFireLighting");
            SettingsStore.DeleteKey("BloomEnabled");
            SettingsStore.DeleteKey(MinimapDirectionKey);
            SettingsStore.DeleteKey(FireShadowsSettingsKey);
            SettingsStore.DeleteKey(TurnBasedCombatPreference);
            SettingsStore.DeleteKey(nameof(AllowMazeSaving));
            SettingsStore.DeleteKey(nameof(AlwaysEnableJusticeBook));
            SettingsStore.DeleteKey(PreferredGameDataFolderPathKey);

            // Re-initialize settings
            InitOrLoadSettings();

            // Save settings
            SaveSettings();
        }

        public void PrintCurrentSettings()
        {
            EngineLogger.Log($"Current settings: {this}");
        }

        public override string ToString()
        {
            StringBuilder sb = new();
            foreach (PropertyInfo property in typeof(SettingsBase).GetProperties())
            {
                sb.Append($", {property.Name}: {property.GetValue(this)}");
            }
            return sb.Length == 0 ? string.Empty : sb.ToString()[2..];
        }
    }
}
