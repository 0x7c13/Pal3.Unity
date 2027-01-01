// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Options
{
    using System;
    using Settings;
    using UnityEngine;

    internal enum SettingsTab
    {
        Common, Display, Effects, Controls, Advanced, Plugins
    }

    internal enum SettingPreview
    {
        Music, Sound, Camera, FrameRate, Vibration,
        Upscaling, Quality, Scale, Sync, Information,
        Style, Spell, Ambient, Water, Snow, Fire, Depth,
        Prompts, Bindings, Language, Recovery, Plugins, Pack, PackAction, Saves, Data, TextOnly
    }

    // A snapshot of one control. The owner supplies only the choices available in this session.
    internal sealed class SettingItem
    {
        internal readonly string Title;
        internal readonly string Icon;
        internal readonly SettingPreview Preview;
        internal string Description;
        internal string Note;
        internal string PackId;
        internal bool BuiltInPack;
        internal string ToggleCaption;
        internal string[] Choices;
        internal int Value;
        internal int SampleRate;
        internal bool IsFallback;
        internal int Min;
        internal int Max;
        internal int Step;
        internal Action<int> Write;
        internal Action Open;
        internal string LinkCaption;
        internal bool ApplyOnRelease;
        internal bool Multiplier;

        internal SettingItem(string title, string icon, SettingPreview preview, string description, string note)
        {
            Title = title;
            Icon = icon;
            Preview = preview;
            Description = description;
            Note = note;
        }

        internal bool Slider => Step > 0;

        internal bool Toggle => Choices == null && LinkCaption == null && !Slider;

        internal bool Enabled => Write != null || Open != null;

        internal int Snap(int value)
        {
            value = Mathf.Clamp(Mathf.RoundToInt((float)value / Step) * Step, Min, Max);
            return Preview == SettingPreview.Scale ? Mathf.RoundToInt(UpscalingPolicy.CustomScale(value / 100f) * 100) : value;
        }

        internal string ChoiceLabel => Choices?[Value];

        internal string Display => LinkCaption ?? (Slider ? Multiplier ? $"{Value / 100f:0.00}×" : $"{Value}%"
            : ChoiceLabel);
    }
}
