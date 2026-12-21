// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Settings
{
    using System;
    using System.Runtime.CompilerServices;
    using UnityEngine;

    public abstract partial class SettingsBase
    {
        private UpscalingMethod _upscaling = UpscalingMethod.Basic;
        private UpscalingQuality _upscalingQuality;
        private InputPromptStyle _inputPrompts;

        public UpscalingMethod Upscaling
        {
            get => _upscaling;
            internal set => SetEnumOption(ref _upscaling, AllowsUpscalingMethod(value) ? value : UpscalingMethod.Basic);
        }

        // Keep the saved IDs for macOS. On iOS, avoid native MetalFX context creation
        // even when an older preference or a runtime command requests it.
        internal bool AllowsUpscalingMethod(UpscalingMethod method) =>
            _platform != RuntimePlatform.IPhonePlayer ||
            method is not (UpscalingMethod.MetalFXTemporal or UpscalingMethod.MetalFXSpatial);

        public UpscalingQuality UpscalingQuality
        {
            get => _upscalingQuality;
            internal set => SetEnumOption(ref _upscalingQuality, value);
        }

        public InputPromptStyle InputPrompts
        {
            get => _inputPrompts;
            internal set => SetEnumOption(ref _inputPrompts, value);
        }

        private void SetEnumOption<T>(ref T field, T value, [CallerMemberName] string name = null) where T : struct, Enum
        {
            if (!Enum.IsDefined(typeof(T), value))
                return;
            // Reinitializing after ResetSettings must restore even unchanged defaults.
            SettingsStore.Set(name, value);
            if (field.Equals(value))
                return;
            field = value;
            NotifyPropertyChanged(name);
        }

        internal void LoadUpscalingPreferences()
        {
            bool legacy = SettingsStore.TryGet(nameof(ResolutionScale), out float _) ||
                SettingsStore.TryGet(nameof(AntiAliasing), out int _) ||
                SettingsStore.TryGet(nameof(ToonRendering), out bool _) ||
                SettingsStore.TryGet(nameof(GameDataFolderPath), out string _) ||
                SettingsStore.TryGet(nameof(MusicVolume), out float _);
            Upscaling = SettingsStore.TryGet(nameof(Upscaling), out UpscalingMethod method) && Enum.IsDefined(typeof(UpscalingMethod), method)
                ? method : UpscalingMethod.Basic;
            UpscalingQuality = SettingsStore.TryGet(nameof(UpscalingQuality), out UpscalingQuality quality) && Enum.IsDefined(typeof(UpscalingQuality), quality)
                ? quality : legacy ? UpscalingQuality.Custom : UpscalingQuality.Quality;
            InputPrompts = SettingsStore.TryGet(nameof(InputPrompts), out InputPromptStyle prompts) && Enum.IsDefined(typeof(InputPromptStyle), prompts)
                ? prompts : InputPromptStyle.Automatic;
        }
    }
}
