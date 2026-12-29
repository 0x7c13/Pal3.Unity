// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Dialogue
{
    using Engine.Services;
    using State;
    using UI.Field;
    using UnityEngine;

    public sealed partial class DialogueManager
    {
        private readonly DialogueView _view;

        internal bool HasChoices => _view.ChoiceCount > 0;

        private float Opacity
        {
            get; set;
        }

        internal void Present()
        {
            bool visible = (_pageText != null || HasChoices || _heads.Count != 0) &&
                !GameTimeProvider.Instance.IsPaused &&
                _gameStateManager.GetCurrentState() is GameState.Gameplay or GameState.Cutscene or GameState.UI;
            _view.Show(visible);
            if (!visible)
                return;
            if (_pageText != null)
            {
                Vector2 shift = Vector2.Scale(_dialoguePosition, new Vector2(Screen.width, Screen.height));
                float remaining = LIMIT_TIME_DIALOGUE_PLAYER_MAX_REACTION_TIME_IN_SECONDS - (float)_reactionElapsed;
                _view.Present(_visibleCharacterCount, Opacity, shift, _trackingReactionTime,
                    remaining, LIMIT_TIME_DIALOGUE_PLAYER_MAX_REACTION_TIME_IN_SECONDS, ReactionExpired(_reactionElapsed), !HasChoices &&
                    _visibleCharacterCount == int.MaxValue && !_isDialogueRenderingAnimationInProgress,
                    _inputManager.GetLastActiveInputDevice());
            }
            if (HasChoices)
            {
                // Use this frame's safe area and HUD scale for both drawing and hit targets.
                _view.PresentChoices();
            }
            if (_heads.Count > 0)
                UpdateHeadDialogues();
        }
    }
}
