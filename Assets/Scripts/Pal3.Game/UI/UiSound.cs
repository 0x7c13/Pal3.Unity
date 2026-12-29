// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using Engine.Services;

    internal enum UiCue
    {
        Tap, Tab, On, Off, Open, Back, Confirm, Deny, Wheel
    }

    internal enum UiEffect
    {
        Result, Gather, Purify, Reveal, Seal
    }

    internal static class UiSound
    {
        internal static void Play(UiCue cue = UiCue.Tap) =>
            ServiceLocator.GetExisting<Audio.AudioManager>()?.PlayButton(cue);

        internal static void Play(UiEffect effect) =>
            ServiceLocator.GetExisting<Audio.AudioManager>()?.PlayEffect(effect);

        internal static void StopEffects() =>
            ServiceLocator.GetExisting<Audio.AudioManager>()?.StopUiEffects();
    }
}
