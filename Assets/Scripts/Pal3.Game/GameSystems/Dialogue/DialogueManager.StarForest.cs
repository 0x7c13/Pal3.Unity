// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Dialogue
{
    using State;
    using System;
    using System.Collections;
    using Actor.Controllers;
    using GamePlay;

    public sealed partial class DialogueManager
    {
        private IEnumerator _starForestDialogue;

        internal bool HasStarForestDialogue => _starForestDialogue != null;

        private void CancelStarForestDialogue()
        {
            if (_starForestDialogue == null)
                return;
            var routine = _starForestDialogue;
            _starForestDialogue = null;
            if (ReferenceEquals(_activeDialogue.Routine, routine))
            {
                StopActiveDialogue();
                ResetUI(keepSelections: true);
            }
            int count = _dialogueRenderQueue.Count;
            for (int i = 0; i < count; i++)
            {
                var entry = _dialogueRenderQueue.Dequeue();
                if (!ReferenceEquals(entry.Routine, routine))
                    _dialogueRenderQueue.Enqueue(entry);
            }
        }

        internal bool TryQueueStarForestDialogue(string text, Func<bool> commit = null)
        {
            if (HasPendingDialogue || _selectionButtons.Count != 0 ||
                _gameStateManager.GetCurrentState() != GameState.Gameplay ||
                !_gameStateManager.TryGoToState(GameState.Cutscene))
                return false;
            if (commit != null && !commit())
            {
                _gameStateManager.TryGoToState(GameState.Gameplay);
                return false;
            }
            var player = _sceneManager.GetCurrentScene().GetActorGameEntity(
                Engine.Services.ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId());
            player?.GetComponent<ActorMovementController>().CancelMovement();
            if (player?.GetComponent<ActorController>() is { } controller)
                player.GetComponent<ActorActionController>().PerformAction(controller.GetActor().GetIdleAction());
            _starForestDialogue = RenderDialogueAndWaitAsync(
                DialogueTextProcessor.GetDisplayText(text, INFORMATION_TEXT_COLOR_HEX), false,
                onFinished: () => _starForestDialogue = null);
            HoldDialogueControl();
            _dialogueRenderQueue.Enqueue((null, _starForestDialogue));
            return true;
        }
    }
}
#endif
