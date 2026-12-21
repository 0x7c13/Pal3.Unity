// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Linq;
    using Battle.Presentation;

    public sealed partial class BattleHudView
    {
        private void PlayMenuSound(string sound)
        {
            if (_hasInputFocus && _preview?.Audio is { PlaybackEnabled: true, Muted: false } audio)
            {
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
                intent.Kind == BattleHudIntentKind.Confirm && IsDeniedAbility(control)))
            {
                PlayMenuSound("wa004");
                return;
            }
            bool activate = accepted && intent.Kind is BattleHudIntentKind.Confirm or BattleHudIntentKind.PointerUp;
            bool categoryChanged = previousPage is BattleHudPage.Magic or BattleHudPage.Items && previousCategory != _presenter.Category;
            if (activate)
            {
                if (control?.StartsWith("ability:", StringComparison.Ordinal) == true)
                    PlayMenuSound("wa002");
                else if (previousPage is BattleHudPage.Commands or BattleHudPage.Formation or BattleHudPage.Ai or BattleHudPage.Protection ||
                    control?.StartsWith("category:", StringComparison.Ordinal) == true)
                    PlayMenuSound("wa001");
            }
            else if (accepted && categoryChanged)
                PlayMenuSound("wa001");
            // World target selection has no window-pop sound. Returning to a
            // list or the command wheel opens that native panel once again.
            if (_presenter.Controller != null &&
                (_presenter.Page != previousPage || _presenter.Controller != previousController) &&
                _presenter.Page != BattleHudPage.Targets)
                PlayMenuSound("wa003");
        }
    }
}
