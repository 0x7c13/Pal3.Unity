// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Settings
{
    using System;
    using System.Collections.ObjectModel;
    using System.ComponentModel;
    using System.Runtime.CompilerServices;
    using Constants;
    using Core.Utilities;
    using UnityEngine;

    public enum EffectQuality
    {
        Original = 0,
        Low = 1,
        Medium = 2,
        High = 3,
        Ultra = 4,
        ReducedFlash = 5
    }

    public enum WaterQuality
    {
        Off = 0,
        Enhanced = 1,
        RealtimeReflection = 2,
    }

    public enum DepthOfFieldQuality
    {
        Off = 0,
        Light = 1,
        Enhanced = 2,
    }

    /// <summary>
    /// Base class to hold all settings properties.
    /// </summary>
    public abstract partial class SettingsBase : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        internal readonly ITransactionalKeyValueStore SettingsStore;

        private protected readonly RuntimePlatform _platform;

        internal SettingsBase(ITransactionalKeyValueStore settingsStore, RuntimePlatform platform)
        {
            SettingsStore = Requires.IsNotNull(settingsStore, nameof(settingsStore));
            _platform = platform;
        }

        private void NotifyPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        #region Settings Properties

        private Language _language = Language.SimplifiedChinese; // Default to simplified chinese
        public Language Language
        {
            get => _language;
            internal set
            {
                if (_language != value)
                {
                    _language = value;
                    SettingsStore.Set(nameof(Language), value);
                    NotifyPropertyChanged();
                }
            }
        }

        private int _vSyncCount = 0; // Default to 0 for no v-sync
        public int VSyncCount
        {
            get => _vSyncCount;
            internal set
            {
                if (_vSyncCount != value && value >= 0)
                {
                    _vSyncCount = value;
                    SettingsStore.Set(nameof(VSyncCount), value);
                    NotifyPropertyChanged();
                }
            }
        }

        private int _antiAliasing = 0; // Default to 0 for no anti-aliasing
        public int AntiAliasing
        {
            get => _antiAliasing;
            internal set
            {
                if (_antiAliasing != value && value is 0 or 2 or 4 or 8)
                {
                    _antiAliasing = value;
                    SettingsStore.Set(nameof(AntiAliasing), value);
                    NotifyPropertyChanged();
                }
            }
        }

        private int _targetFrameRate = -1; // -1 follows the display; never pass it directly to Unity on mobile.

        public int TargetFrameRate
        {
            get => _targetFrameRate;
            internal set
            {
                if (_targetFrameRate != value && value is > 0 or -1)
                {
                    _targetFrameRate = value;
                    if (value == -1)
                    {
                        SettingsStore.DeleteKey(nameof(TargetFrameRate));
                    }
                    else
                    {
                        SettingsStore.Set(nameof(TargetFrameRate), value);
                    }

                    NotifyPropertyChanged();
                }
            }
        }

        private float _cameraRotationSpeed = 1f;

        public float CameraRotationSpeed
        {
            get => _cameraRotationSpeed;
            internal set
            {
                if (value is >= .5f and <= 3f && _cameraRotationSpeed != value)
                {
                    _cameraRotationSpeed = value;
                    SettingsStore.Set(nameof(CameraRotationSpeed), value);
                    NotifyPropertyChanged();
                }
            }
        }

        private float _resolutionScale = .75f;

        public float ResolutionScale
        {
            get => _resolutionScale;
            internal set
            {
                if (MathF.Abs(_resolutionScale - value) > float.Epsilon && value is > 0 and <= 1.0f)
                {
                    _resolutionScale = value;
                    SettingsStore.Set(nameof(ResolutionScale), value);
                    NotifyPropertyChanged();
                }
            }
        }

        private float _musicVolume = 0.5f; // Default to half volume
        public float MusicVolume
        {
            get => _musicVolume;
            internal set
            {
                if (MathF.Abs(_musicVolume - value) > float.Epsilon && value is >= 0 and <= 1.0f)
                {
                    _musicVolume = value;
                    SettingsStore.Set(nameof(MusicVolume), value);
                    NotifyPropertyChanged();
                }
            }
        }

        private float _sfxVolume = 0.5f; // Default to half volume
        public float SfxVolume
        {
            get => _sfxVolume;
            internal set
            {
                if (MathF.Abs(_sfxVolume - value) > float.Epsilon && value is >= 0 and <= 1.0f)
                {
                    _sfxVolume = value;
                    SettingsStore.Set(nameof(SfxVolume), value);
                    NotifyPropertyChanged();
                }
            }
        }

        private bool _toonRendering;
        public bool ToonRendering
        {
            get => _toonRendering;
            internal set
            {
                if (_toonRendering != value)
                {
                    _toonRendering = value;
                    SettingsStore.Set(nameof(ToonRendering), value);
                    NotifyPropertyChanged();
                }
            }
        }

        internal const string MinimapDirectionKey = "MinimapFollowsPlayer";

        private bool _minimapFollowsCamera;

        public bool MinimapFollowsCamera
        {
            get => _minimapFollowsCamera;
            internal set => SetBooleanOption(ref _minimapFollowsCamera, value, settingsKey: MinimapDirectionKey);
        }

        private bool _gamepadVibration;

        public bool GamepadVibration
        {
            get => _gamepadVibration;
            internal set => SetBooleanOption(ref _gamepadVibration, value);
        }

        private DepthOfFieldQuality _depthOfField;

        public DepthOfFieldQuality DepthOfField
        {
            get => _depthOfField;
            internal set => SetEnumOption(ref _depthOfField, value);
        }

        private bool _toonContactShadows = true;

        public bool ToonContactShadows
        {
            get => _toonContactShadows;
            internal set => SetBooleanOption(ref _toonContactShadows, value);
        }

        internal const string FireShadowsSettingsKey = "ToonNightFireShadows";

        private bool _toonFireShadows;
        public bool ToonFireShadows
        {
            get => _toonFireShadows;
            internal set => SetBooleanOption(ref _toonFireShadows, value, settingsKey: FireShadowsSettingsKey);
        }

        private bool _toonEnvironmentContrast;
        public bool ToonEnvironmentContrast
        {
            get => _toonEnvironmentContrast;
            internal set => SetBooleanOption(ref _toonEnvironmentContrast, value);
        }

        private bool _toonSceneDetails;

        public bool ToonSceneDetails
        {
            get => _toonSceneDetails;
            internal set => SetBooleanOption(ref _toonSceneDetails, value);
        }

        private bool _toonSnow;

        public bool ToonSnow
        {
            get => _toonSnow;
            internal set => SetBooleanOption(ref _toonSnow, value);
        }

        private WaterQuality _toonWaterQuality;

        public WaterQuality ToonWaterQuality
        {
            get => _toonWaterQuality;
            internal set => SetEnumOption(ref _toonWaterQuality, value);
        }

        // The legacy console switch still selects the two original endpoints.
        public bool ToonWaterReflection
        {
            get => ToonWaterQuality == WaterQuality.RealtimeReflection;
            internal set => ToonWaterQuality = value ? WaterQuality.RealtimeReflection : WaterQuality.Off;
        }

        private EffectQuality _effectQuality;

        public EffectQuality SpellEffects
        {
            get => _effectQuality;
            internal set => SetEnumOption(ref _effectQuality, value);
        }

        private bool _toonFireLighting;
        public bool ToonFireLighting
        {
            get => _toonFireLighting;
            internal set => SetBooleanOption(ref _toonFireLighting, value);
        }

        private bool _toonBakedShadows;
        public bool ToonBakedShadows
        {
            get => _toonBakedShadows;
            internal set => SetBooleanOption(ref _toonBakedShadows, value);
        }

        private bool _toonRealtimeShadows;
        public bool ToonRealtimeShadows
        {
            get => _toonRealtimeShadows;
            internal set => SetBooleanOption(ref _toonRealtimeShadows, value);
        }

        private float _toonEnvironmentContrastStrength = 1.0f;
        public float ToonEnvironmentContrastStrength
        {
            get => _toonEnvironmentContrastStrength;
            internal set => SetFloatOption(ref _toonEnvironmentContrastStrength, value, 1.0f);
        }

        private float _toonCharacterLightingStrength = 0.9f;
        public float ToonCharacterLightingStrength
        {
            get => _toonCharacterLightingStrength;
            internal set => SetFloatOption(ref _toonCharacterLightingStrength, value, 1.0f);
        }

        private float _toonFireIntensityScale = 1.0f;
        public float ToonFireIntensityScale
        {
            get => _toonFireIntensityScale;
            internal set => SetFloatOption(ref _toonFireIntensityScale, value, 3.0f);
        }

        private float _toonFireRangeScale = 1.0f;
        public float ToonFireRangeScale
        {
            get => _toonFireRangeScale;
            internal set => SetFloatOption(ref _toonFireRangeScale, value, 2.0f);
        }

        internal const int MaximumFireShadowBudget = 4;

        private int _toonFireShadowBudget = 1;
        public int ToonFireShadowBudget
        {
            get => _toonFireShadowBudget;
            internal set
            {
                if (_toonFireShadowBudget == value || value < 0 || value > MaximumFireShadowBudget) return;
                _toonFireShadowBudget = value;
                SettingsStore.Set(nameof(ToonFireShadowBudget), value);
                NotifyPropertyChanged();
            }
        }

        private float _toonShadowStrength = 0.95f;
        public float ToonShadowStrength
        {
            get => _toonShadowStrength;
            internal set => SetFloatOption(ref _toonShadowStrength, value, 1.0f);
        }

        private float _toonBakedShadowStrength = 0.65f;
        public float ToonBakedShadowStrength
        {
            get => _toonBakedShadowStrength;
            internal set => SetFloatOption(ref _toonBakedShadowStrength, value, 1.0f);
        }

        private void SetFloatOption(ref float option, float value, float maximum,
            [CallerMemberName] string propertyName = null)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f || value > maximum || option == value)
                return;
            option = value;
            SettingsStore.Set(propertyName, value);
            NotifyPropertyChanged(propertyName);
        }

        private void SetBooleanOption(ref bool option, bool value,
            [CallerMemberName] string propertyName = null, string settingsKey = null)
        {
            if (option == value) return;
            option = value;
            SettingsStore.Set(settingsKey ?? propertyName, value);
            NotifyPropertyChanged(propertyName);
        }

        // Reserved preference: character voice playback is not exposed in the current UI.
        private bool _isVoiceOverEnabled;

        public bool IsVoiceOverEnabled
        {
            get => _isVoiceOverEnabled;
            internal set => SetBooleanOption(ref _isVoiceOverEnabled, value);
        }

        private bool _isDebugInfoDetailed = false; // Default to compact debug info

        public bool IsDebugInfoDetailed
        {
            get => _isDebugInfoDetailed;
            internal set => SetBooleanOption(ref _isDebugInfoDetailed, value);
        }

        private bool _isDebugInfoEnabled = true; // Default to enable debug info
        public bool IsDebugInfoEnabled
        {
            get => _isDebugInfoEnabled;
            internal set
            {
                if (_isDebugInfoEnabled != value)
                {
                    _isDebugInfoEnabled = value;
                    SettingsStore.Set(nameof(IsDebugInfoEnabled), value);
                    NotifyPropertyChanged();
                }
            }
        }

        internal virtual string EncodeGameDataFolderPath(string path) => path ?? string.Empty;

        private string _gameDataFolderPath = string.Empty;
        public string GameDataFolderPath
        {
            get => _gameDataFolderPath;
            internal set
            {
                string normalized = value ?? string.Empty;
                if (_gameDataFolderPath != normalized)
                {
                    if (string.IsNullOrEmpty(normalized))
                    {
                        SettingsStore.DeleteKey(nameof(GameDataFolderPath));
                    }
                    else
                    {
                        SettingsStore.Set(nameof(GameDataFolderPath), EncodeGameDataFolderPath(normalized));
                    }

                    _gameDataFolderPath = normalized;
                    NotifyPropertyChanged();
                }
            }
        }

        internal const string PreferredGameDataFolderPathKey = nameof(PreferredGameDataFolderPath);

        private string _preferredGameDataFolderPath = string.Empty;

        public string PreferredGameDataFolderPath
        {
            get => _preferredGameDataFolderPath;
            internal set
            {
                string normalized = value ?? string.Empty;
                if (_preferredGameDataFolderPath != normalized)
                {
                    if (string.IsNullOrEmpty(normalized))
                    {
                        SettingsStore.DeleteKey(PreferredGameDataFolderPathKey);
                    }
                    else
                    {
                        SettingsStore.Set(PreferredGameDataFolderPathKey, EncodeGameDataFolderPath(normalized));
                    }

                    _preferredGameDataFolderPath = normalized;
                    NotifyPropertyChanged();
                }
            }
        }

        internal void RestoreGameDataFolderPathFields(string preferredGameDataFolderPath, string gameDataFolderPath)
        {
            string normalizedPreferred = preferredGameDataFolderPath ?? string.Empty;
            string normalizedSaved = gameDataFolderPath ?? string.Empty;

            if (_preferredGameDataFolderPath != normalizedPreferred)
            {
                _preferredGameDataFolderPath = normalizedPreferred;
                NotifyPropertyChanged(nameof(PreferredGameDataFolderPath));
            }

            if (_gameDataFolderPath != normalizedSaved)
            {
                _gameDataFolderPath = normalizedSaved;
                NotifyPropertyChanged(nameof(GameDataFolderPath));
            }
        }

        internal static readonly ReadOnlyCollection<float> GameSpeeds = Array.AsReadOnly(new[] { 1f, 1.2f, 1.5f, 2f });

        public float GameSpeed { get; private set; } = 1f;

        protected void ApplyGameSpeed(float speed)
        {
            if (GameSpeed == speed)
                return;

            GameSpeed = speed;
            NotifyPropertyChanged(nameof(GameSpeed));
        }

        internal const string TurnBasedCombatPreference = "TurnBasedCombatEnabled";

        private bool _isTurnBasedBattleEnabled = true;

        public bool IsTurnBasedCombatEnabled
        {
            get => _isTurnBasedBattleEnabled;
            internal set
            {
                if (_isTurnBasedBattleEnabled != value)
                {
                    SettingsStore.Set(TurnBasedCombatPreference, value);
                    ApplyTurnBasedCombat(value);
                }
            }
        }

        protected void ApplyTurnBasedCombat(bool enabled)
        {
            _isTurnBasedBattleEnabled = enabled;
            NotifyPropertyChanged(nameof(IsTurnBasedCombatEnabled));
        }

        #endregion
    }
}
