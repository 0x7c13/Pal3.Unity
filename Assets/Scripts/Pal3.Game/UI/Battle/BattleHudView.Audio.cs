// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Linq;
    using Battle.Presentation;
    using Engine.Services;
    using Game.Audio;
    using Game.UI;

    public sealed partial class BattleHudView
    {
        private void PlayMenuSound(string sound, UiCue cue = UiCue.Tap)
        {
            if (_hasInputFocus && _preview?.Audio is { PlaybackEnabled: true, Muted: false } audio)
            {
                if (ServiceLocator.GetExisting<AudioManager>() is { } runtime)
                {
                    runtime.PlayButton(sound switch
                    {
                        "wa002" => UiCue.Confirm,
                        "wa003" => UiCue.Open,
                        "wa004" => UiCue.Deny,
                        _ => cue
                    });
                }
                else if (sound != null)
                    audio.Play(sound);
            }
        }

        private bool IsDeniedAbility(string control) =>
            AbilityMenuOpen && control?.StartsWith("ability:", StringComparison.Ordinal) == true &&
            _presenter.Abilities().Any(row => row.ControlId == control && row.Denied != null);

        private void PlayInputSounds(BattleHudIntent intent, BattleHudPage previousPage, string previousController,
            string previousFocus, int previousCategory, bool accepted)
        {
            string control = intent.ControlId ?? previousFocus;
            if (!accepted && (_presenter.ActivatedControl != null && _presenter.Message != null ||
                intent.Kind == BattleHudIntentKind.Confirm && (_spiritShortcut || IsDeniedAbility(control))))
            {
                PlayMenuSound("wa004");
                return;
            }
            bool activate = accepted && intent.Kind is BattleHudIntentKind.Confirm or BattleHudIntentKind.PointerUp;
            bool categoryChanged = previousPage is BattleHudPage.Magic or BattleHudPage.Items && previousCategory != _presenter.Category;
            if (accepted && intent.Kind == BattleHudIntentKind.Back)
                PlayMenuSound(null, UiCue.Back);
            else if (activate)
            {
                if (control?.StartsWith("ability:", StringComparison.Ordinal) == true)
                    PlayMenuSound("wa002");
                else if (previousPage is BattleHudPage.Commands or BattleHudPage.Formation or BattleHudPage.Ai or BattleHudPage.Protection ||
                    control?.StartsWith("category:", StringComparison.Ordinal) == true)
                    PlayMenuSound("wa001", previousPage == BattleHudPage.Commands ? UiCue.Wheel :
                        categoryChanged ? UiCue.Tab : UiCue.Tap);
                else
                    PlayMenuSound(null, previousPage == BattleHudPage.Targets ? UiCue.Confirm : UiCue.Tap);
            }
            else if (accepted && categoryChanged)
                PlayMenuSound("wa001", UiCue.Tab);
            else if (accepted && intent.Kind is BattleHudIntentKind.Normal or BattleHudIntentKind.Repeat or
                BattleHudIntentKind.Primary or BattleHudIntentKind.SelectSword or BattleHudIntentKind.SelectSpirit)
                PlayMenuSound(null, UiCue.Wheel);
            // World target selection has no window-pop sound. Returning to a
            // list or the command wheel opens that native panel once again.
            if (_presenter.Controller != null &&
                (_presenter.Page != previousPage || _presenter.Controller != previousController) &&
                _presenter.Page != BattleHudPage.Targets)
                PlayMenuSound("wa003");
        }
    }
}
