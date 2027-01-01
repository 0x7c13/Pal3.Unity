// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Dialogue
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Utilities;
    using Data;
    using Engine.Animation;
    using Engine.Coroutine;
    using Engine.Logging;
    using Engine.Services;
    using Input;
    using IngameDebugConsole;
    using Scene;
    using Script;
    using Script.Waiter;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.InputSystem;

    public sealed partial class DialogueManager : IDisposable,
        ICommandExecutor<DialogueRenderActorAvatarCommand>,
        ICommandExecutor<DialogueRenderTextCommand>,
        ICommandExecutor<DialogueMoveWindowCommand>,
        ICommandExecutor<DialogueSetFontCommand>,
        ICommandExecutor<DialogueRenderHeadTextCommand>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<DialogueAddSelectionsCommand>,
        ICommandExecutor<ActiveInputDeviceChangedNotification>,
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<DialogueRenderTextWithTimeLimitCommand>,
        ICommandExecutor<ScriptFinishedRunningNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private const float LIMIT_TIME_DIALOGUE_PLAYER_MAX_REACTION_TIME_IN_SECONDS = 4f;
        private const float DIALOGUE_SHOW_HIDE_ANIMATION_DURATION = 0.12f;

        private const string INFORMATION_TEXT_COLOR_HEX = "#FFCE55";

        private readonly GameResourceProvider _resourceProvider;
        private readonly GameStateManager _gameStateManager;
        private readonly SceneManager _sceneManager;
        private readonly ScriptManager _scriptManager;
        private readonly InputManager _inputManager;
        private readonly PlayerInputActions _inputActions;

        private readonly DialogueSkin _dialogueSkin;
        private string _pageText;
        private int _visibleCharacterCount;
        private Sprite _portrait;
        private bool _right;
        private bool _isSkipDialogueRequested;
        private bool _isDialogueRenderingAnimationInProgress;
        private Action _finishClosingDialogue;

        private int _lastSelectedButtonIndex;
        private double _totalTimeUsedBeforeSkippingTheLastDialogue;
        private double _reactionElapsed;
        private bool _trackingReactionTime;

        internal int? FocusSpeakerId
        {
            get; private set;
        }

        private (PalScriptRunner Owner, DialogueRenderActorAvatarCommand Command) _pendingAvatar;
        private readonly Queue<(PalScriptRunner Owner, IEnumerator Routine)> _dialogueRenderQueue = new();
        private (PalScriptRunner Owner, IEnumerator Routine) _activeDialogue;
        private IEnumerator _typingRoutine;
        private Vector2 _dialoguePosition;
        private readonly Guid _dialogueControl = Guid.NewGuid();
        private PalScriptRunner _selectionOwner;
        private WaitUntilCanceled _selectionWaiter;
        private bool _choiceNavigationPending;
        private int _choiceDirection;
        private GameState? _dialogueReturnState;

        public DialogueManager(GameResourceProvider resourceProvider,
            GameStateManager gameStateManager,
            SceneManager sceneManager,
            ScriptManager scriptManager,
            InputManager inputManager)
        {
            _resourceProvider = Requires.IsNotNull(resourceProvider, nameof(resourceProvider));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _scriptManager = Requires.IsNotNull(scriptManager, nameof(scriptManager));
            _inputManager = Requires.IsNotNull(inputManager, nameof(inputManager));
            var hud = ServiceLocator.Instance.Get<TouchControlUIManager>().Hud;
            _dialogueSkin = new DialogueSkin();
            _view = new UI.Field.DialogueView(hud, _dialogueSkin, ServiceLocator.Instance.Get<Settings.GameSettings>(), CommitChoice);

            ResetUI();
            DebugLogConsole.AddCommand<int>("Dialogue.Tint", "对白姓名配色（柔焦背景不变） 0 作品主题，1 头像取色（默认），2 融合取色，3 备用配色", SetTintPreset);

            _inputActions = inputManager.GetPlayerInputActions();
            _inputActions.Cutscene.Continue.performed += SkipDialoguePerformed;
            _inputActions.UI.Navigate.performed += NavigateChoice;
            _inputActions.UI.Navigate.canceled += NavigateChoice;
            _inputActions.UI.Submit.performed += SubmitChoice;
            _gameStateManager.DebugStateLeft += RetireChoicePresses;

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            _gameStateManager.DebugStateLeft -= RetireChoicePresses;
#if PAL3
            CancelStarForestDialogue();
#endif
            _selectionWaiter?.CancelWait();
            ReleaseDialogueControl();
            DebugLogConsole.RemoveCommand("Dialogue.Tint");
            ClearHeadDialogues();
            _view.Dispose();
            _dialogueSkin.Dispose();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            _inputActions.Cutscene.Continue.performed -= SkipDialoguePerformed;
            _inputActions.UI.Navigate.performed -= NavigateChoice;
            _inputActions.UI.Navigate.canceled -= NavigateChoice;
            _inputActions.UI.Submit.performed -= SubmitChoice;
        }

        public int GetDialogueSelectionButtonIndex()
        {
            return _lastSelectedButtonIndex;
        }

        public bool PlayerReactedInTimeForLimitTimeDialogue()
        {
            return !ReactionExpired(_totalTimeUsedBeforeSkippingTheLastDialogue);
        }

        internal static bool ReactionExpired(double elapsed)
        {
            // Compare the accumulated time at microsecond precision. Summing 240 float
            // frame deltas at 60 Hz overshoots four seconds by about 0.21 microseconds.
            elapsed = Math.Round(elapsed, 6);
#if PAL3
            // UIRoleDialog accepts a response on the exact four-second boundary.
            return elapsed > LIMIT_TIME_DIALOGUE_PLAYER_MAX_REACTION_TIME_IN_SECONDS;
#elif PAL3A
            return elapsed >= LIMIT_TIME_DIALOGUE_PLAYER_MAX_REACTION_TIME_IN_SECONDS;
#endif
        }

        private void SetDialoguePage(string text)
        {
            _pageText = text;
            _visibleCharacterCount = 0;
            _view.SetPage(text, _portrait, _right);
        }

        private IEnumerator RenderDialogueTextWithAnimationAsync(string text)
        {
            _isDialogueRenderingAnimationInProgress = true;
            yield return null;
            object delay = CoroutineYieldInstruction.WaitForGameSeconds(.04f);
            yield return delay;
            // The nameplate is already visible. Keep indices in the original page for rich text.
            int bodyStart = DialogueTextProcessor.SpeakerEnd(text) + 1;
            var elements = StringInfo.GetTextElementEnumerator(text, bodyStart);
            while (elements.MoveNext() && _isDialogueRenderingAnimationInProgress)
            {
                int i = elements.ElementIndex;
                if (text[i] == '<' && (text.IndexOf("<color=", i, StringComparison.Ordinal) == i ||
                    text.IndexOf("</color>", i, StringComparison.Ordinal) == i) && text.IndexOf('>', i) is int end && end > i)
                {
                    while (elements.ElementIndex < end && elements.MoveNext())
                    {
                    }
                    continue;
                }
                _visibleCharacterCount = i + elements.GetTextElement().Length;
                yield return delay;
            }
            _visibleCharacterCount = int.MaxValue;
            _isDialogueRenderingAnimationInProgress = false;
        }

        public void Update(float deltaTime)
        {
            // A line can finish after Update. Keep its focus through that render
            // so consecutive lines don't cut to a bystander for one frame.
            if (_activeDialogue.Routine == null)
                FocusSpeakerId = null;

            // A paused menu owns input even if the state is still UI. Do not
            // start queued text or carry an unfinished gesture across the pause.
            if (GameTimeProvider.Instance.IsPaused)
            {
                RetireDialoguePresses();
                return;
            }

            // A concurrent script can switch input to Cutscene while the choice
            // owner is waiting. Restore the UI map after the script pass.
            if (_selectionWaiter != null && _gameStateManager.GetCurrentState() == GameState.Cutscene)
                _gameStateManager.TryGoToState(GameState.UI);

            if (_choiceNavigationPending)
                TryResumeChoiceNavigation();

            if (_trackingReactionTime && !_gameStateManager.IsDebugging)
                _reactionElapsed += deltaTime;
            if (_activeDialogue.Routine == null && _view.ChoiceCount == 0 && _dialogueRenderQueue.Count > 0)
            {
                _activeDialogue = _dialogueRenderQueue.Dequeue();
                Pal3.Instance.StartCoroutine(_activeDialogue.Routine);
            }
        }

        private IEnumerator RenderDialogueAndWaitAsync(string text,
            bool trackReactionTime,
            Action onFinished,
            DialogueRenderActorAvatarCommand avatarCommand = null)
        {
            // Only a displayed line owns the camera cue. Queued portraits may belong to later lines.
            FocusSpeakerId = avatarCommand?.ActorId;
            Pal3.Instance.Execute(new DialogueRenderingStartedNotification());
            _totalTimeUsedBeforeSkippingTheLastDialogue = 0f;

            _dialogueSkin.ClearPortrait();

            if (avatarCommand != null &&
                _sceneManager.GetCurrentScene().GetActor(avatarCommand.ActorId) is { } actor &&
                _resourceProvider.GetActorAvatarSprite(actor.Name, avatarCommand.AvatarTextureName) is { } avatarSprite)
            {
                _right = avatarCommand.RightAligned == 1;
                _portrait = _dialogueSkin.UsePortrait(avatarSprite);
            }

#if PAL3
            // Native timed prompts have a single response, independent of paging and typing.
            bool immediateResponse = trackReactionTime;
#elif PAL3A
            bool immediateResponse = false;
#endif
            string[] pages = immediateResponse ? new[] { text } : DialogueTextProcessor.GetSubDialoguesAsync(text, _view.PageLineLimit(text)).ToArray();
            SetDialoguePage(pages[0]);

            Opacity = 0f;
            _isSkipDialogueRequested = false;

            if (immediateResponse)
            {
                Opacity = 1f;
                _visibleCharacterCount = int.MaxValue;
            }
            else
            {
                yield return PlayDialogueBackgroundPopAnimationAsync(true);
                _isSkipDialogueRequested = false;
            }

            if (trackReactionTime) // Setup timer and start flashing animation
            {
                _reactionElapsed = 0;
                _trackingReactionTime = true;
            }

            for (int index = 0; index < pages.Length; index++)
            {
                if (immediateResponse)
                {
                    yield return SkipDialogueRequestedAsync(true);
                    break;
                }

                string dialogue = pages[index];
                if (index != 0)
                    SetDialoguePage(dialogue);
                _typingRoutine = RenderDialogueTextWithAnimationAsync(dialogue);
                Pal3.Instance.StartCoroutine(_typingRoutine);

                yield return SkipDialogueRequestedAsync(trackReactionTime);

                if (trackReactionTime && ReactionExpired(_reactionElapsed))
                    break;

                if (_isDialogueRenderingAnimationInProgress)
                {
                    _isDialogueRenderingAnimationInProgress = false;
                    Pal3.Instance.StopCoroutine(_typingRoutine);
                    _visibleCharacterCount = int.MaxValue;
                    yield return SkipDialogueRequestedAsync(trackReactionTime);
                    if (trackReactionTime && ReactionExpired(_reactionElapsed))
                        break;
                }
                _typingRoutine = null;
            }

            if (_typingRoutine != null)
            {
                Pal3.Instance.StopCoroutine(_typingRoutine);
                _typingRoutine = null;
            }
            _isDialogueRenderingAnimationInProgress = false;

            if (trackReactionTime)
            {
                _trackingReactionTime = false;
                _totalTimeUsedBeforeSkippingTheLastDialogue = _reactionElapsed;
                EngineLogger.LogWarning($"Reaction time: {_totalTimeUsedBeforeSkippingTheLastDialogue:0.00f}");
            }

            // Choices share the parent transform and must stay still while the text closes.
            if (_view.ChoiceCount == 0)
            {
                _finishClosingDialogue = onFinished;
                yield return PlayDialogueBackgroundPopAnimationAsync(false);
            }

            ResetUI(keepSelections: true);

            _activeDialogue = default;
            onFinished();
            ResumeAfterDialogueIfReady();
        }

        private IEnumerator PlayDialogueBackgroundPopAnimationAsync(bool showDialogue)
        {
            float startValue = showDialogue ? 0f : 1f;
            float endValue = showDialogue ? 1f : 0f;

            IEnumerator animation = CoreAnimation.EnumerateValueAsync(startValue, endValue, DIALOGUE_SHOW_HIDE_ANIMATION_DURATION,
                AnimationCurveType.EaseIn, value =>
                {
                    Opacity = value;
                });

            while (_view.ChoiceCount == 0 && animation.MoveNext())
                yield return animation.Current;

            Opacity = showDialogue || _view.ChoiceCount > 0 ? 1f : 0f;
        }

        private void ResetUI(bool keepSelections = false)
        {
            _finishClosingDialogue = null;
            _view.ClearPage();
            _pageText = null;
            _portrait = null;
            _right = false;
            _visibleCharacterCount = 0;
            _dialogueSkin.ClearPortrait();
            Opacity = keepSelections && _view.ChoiceCount > 0 ? 1f : 0f;
            if (!keepSelections)
                ClearSelections();
        }

        private void ClearSelections()
        {
            _selectionWaiter?.CancelWait();
            _selectionWaiter = null;
            _choiceNavigationPending = false;
            _selectionOwner = null;
            _choiceDirection = 0;
            _view.ClearChoices();
        }

        private IEnumerator SkipDialogueRequestedAsync(bool trackReactionTime)
        {
            yield return CoroutineYieldInstruction.WaitUntil(() => !_gameStateManager.IsDebugging && !GameTimeProvider.Instance.IsPaused &&
                (_isSkipDialogueRequested || (trackReactionTime &&
                    ReactionExpired(_reactionElapsed))));
            _isSkipDialogueRequested = false;
        }

        private void SkipDialoguePerformed(InputAction.CallbackContext context)
        {
            if (_gameStateManager.IsDebugging || GameTimeProvider.Instance.IsPaused || _view.ChoiceCount > 0)
                return;
            if (_heads.Count > 0)
            {
                // A direct hit belongs to the button under the pointer. The
                // global Continue action fires on Down, before a tap can cancel.
                if (context.control?.device is Pointer pointer)
                {
                    Vector2 point = pointer.position.ReadValue();
                    foreach (HeadDialogue head in _heads.Values)
                    {
                        if (head.Bubble.resolvedStyle.display != UnityEngine.UIElements.DisplayStyle.None &&
                            head.Bubble.worldBound.Contains(new Vector2(point.x, Screen.height - point.y) / _view.Unit))
                            return;
                    }
                }
                CloseHeadDialogue(_heads.Keys.Last());
                ResumeAfterDialogueIfReady();
                return;
            }
            _isSkipDialogueRequested = true;
        }

        public void Execute(DialogueRenderTextCommand command) =>
            QueueDialogue(command.DialogueText, false);

        public void Execute(DialogueRenderTextWithTimeLimitCommand command) =>
            QueueDialogue(command.DialogueText, true);

        private void QueueDialogue(string text, bool trackReactionTime)
        {
            var owner = _scriptManager.ExecutingScript;
            var waiter = new WaitUntilCanceled();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(waiter));
            _dialogueRenderQueue.Enqueue((owner, RenderDialogueAndWaitAsync(
                DialogueTextProcessor.GetDisplayText(text, INFORMATION_TEXT_COLOR_HEX),
                trackReactionTime, waiter.CancelWait, _pendingAvatar.Command)));
            _pendingAvatar = default;
            // Cancellation can arrive before the next Update dequeues the text.
            HoldControlForText(owner);
        }

        private void HoldControlForText(PalScriptRunner owner)
        {
            GameState state = _gameStateManager.GetCurrentState();
            if (state is GameState.Gameplay or GameState.UI or GameState.Cutscene)
                HoldDialogueControl(GetDialogueReturnState(state, owner));
        }

        private GameState GetDialogueReturnState(GameState state, PalScriptRunner owner)
        {
            // UI can interrupt an external cutscene. Protect standalone text
            // and choices from unrelated script completion without ending it.
            if (state == GameState.UI)
                state = _gameStateManager.PreviousState;
            if (state == GameState.Cutscene && owner != null)
                return GameState.Gameplay;
            return state == GameState.UI ? GameState.Cutscene : state;
        }

        public void Execute(DialogueRenderActorAvatarCommand command)
        {
            _pendingAvatar = (_scriptManager.ExecutingScript, command);
        }

        public void Execute(DialogueAddSelectionsCommand command)
        {
            // An empty list has no answer. Leave any pending choice and its waiter intact.
            if (command.Selections is not { Length: > 0 })
                return;

            var owner = _scriptManager.ExecutingScript;
            GameState returnState = GetDialogueReturnState(_gameStateManager.GetCurrentState(), owner);

            // The choice replaces the fade. Complete the outgoing text now,
            // even if the choice itself is canceled before the next frame.
            if (_finishClosingDialogue is { } finish)
            {
                StopActiveDialogue();
                ResetUI();
                finish();
            }
            else
            {
                ClearSelections();
            }

            // Finishing the previous script must not return control while a new choice is open.
            HoldDialogueControl(returnState);
            _gameStateManager.TryGoToState(GameState.UI);
            _selectionOwner = owner;
            _selectionWaiter = new WaitUntilCanceled();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_selectionWaiter));

            foreach (string text in command.Selections)
                _view.BindChoice(DialogueTextProcessor.GetSelectionDisplayText(text));
            _choiceNavigationPending = InputManager.IsNavigationDevice(_inputManager.GetLastActiveInputDevice());
            Opacity = 1f;
        }

        public void Execute(GameStateChangedNotification command)
        {
            // A line can finish before or during a break in dialogue updates.
            // Only carry its final frame of focus within the same game state.
            if (_activeDialogue.Routine == null)
                FocusSpeakerId = null;

            RetireDialoguePresses();
        }

        private void RetireDialoguePresses()
        {
            RetireChoicePresses();
            foreach (var head in _heads.Values)
                head.Pressed = false;
        }

        private void RetireChoicePresses() => _view.CancelPress();

        private bool CanAcceptChoiceInput() =>
            _view.ChoiceCount > 0 && !_gameStateManager.IsDebugging &&
            _gameStateManager.GetCurrentState() == GameState.UI && !GameTimeProvider.Instance.IsPaused;

        public void Execute(ActiveInputDeviceChangedNotification command)
        {
            _choiceNavigationPending = _view.ChoiceCount > 0 && InputManager.IsNavigationDevice(command.Device);
        }

        private void TryResumeChoiceNavigation()
        {
            if (!CanAcceptChoiceInput())
                return;
            _choiceNavigationPending = false;
            _view.Navigate(0);
        }

        private void NavigateChoice(InputAction.CallbackContext context)
        {
            float y = context.ReadValue<Vector2>().y;
            int direction = y >= .5f ? -1 : y <= -.5f ? 1 : 0;
            if (direction == _choiceDirection)
                return;
            _choiceDirection = direction;
            if (direction == 0 || !CanAcceptChoiceInput())
                return;
            _choiceNavigationPending = false;
            _view.Navigate(direction);
        }

        private void SubmitChoice(InputAction.CallbackContext context)
        {
            if (CanAcceptChoiceInput() && context.control.device is not Pointer)
                CommitChoice(_view.Navigate(0));
        }

        private void CommitChoice(int index)
        {
            if (!CanAcceptChoiceInput() || index < 0 || index >= _view.ChoiceCount)
                return;
            UiSound.Play(UiCue.Confirm);
            _lastSelectedButtonIndex = index;
            CloseSelections();
        }

        private void CloseSelections()
        {
            GameState returnState = _dialogueReturnState ?? GameState.Cutscene;
            if (_activeDialogue.Routine == null)
                ResetUI();
            else
                ClearSelections();

            // An input command can change the state before a canceled choice is
            // removed. The remaining text still owns its lock in that case.
            GameState state = _gameStateManager.GetCurrentState();
            if (HasPendingDialogue)
            {
                if (state == GameState.UI)
                    _gameStateManager.TryGoToState(GameState.Cutscene);
                return;
            }
            if (state != GameState.UI)
            {
                ResumeAfterDialogueIfReady();
                return;
            }

            ReleaseDialogueControl();
            if (!_gameStateManager.TryGoToState(returnState))
                _gameStateManager.TryGoToState(GameState.Cutscene);
        }

        private bool HasPendingDialogue =>
            _activeDialogue.Routine != null || _dialogueRenderQueue.Count > 0 || _heads.Count > 0;

        private void HoldDialogueControl(GameState returnState = GameState.Gameplay)
        {
            // Replacements and overlapping text share the first dialogue's return
            // state, even if another script changes the input map in between.
            if (_dialogueReturnState.HasValue)
                return;

            _dialogueReturnState = returnState;
            _gameStateManager.AddGamePlayStateLocker(_dialogueControl);
        }

        private void ReleaseDialogueControl()
        {
            _dialogueReturnState = null;
            _gameStateManager.RemoveGamePlayStateLocker(_dialogueControl);
        }

        private void ResumeAfterDialogueIfReady()
        {
            if (_dialogueReturnState is not GameState returnState || _selectionWaiter != null || HasPendingDialogue)
                return;

            ReleaseDialogueControl();
            if (returnState == GameState.Gameplay && _gameStateManager.GetCurrentState() == GameState.Cutscene)
                _gameStateManager.TryGoToState(GameState.Gameplay);
        }

        public void Execute(ScriptFinishedRunningNotification command)
        {
            if (!command.IsCanceled)
                return;

            bool IsCanceled(PalScriptRunner owner) => command.Matches(owner);

            if (IsCanceled(_pendingAvatar.Owner))
                _pendingAvatar = default;

            int count = _dialogueRenderQueue.Count;
            for (int i = 0; i < count; i++)
            {
                var dialogue = _dialogueRenderQueue.Dequeue();
                if (!IsCanceled(dialogue.Owner))
                    _dialogueRenderQueue.Enqueue(dialogue);
            }

            foreach (int slot in _heads.Where(pair => IsCanceled(pair.Value.Owner)).Select(pair => pair.Key).ToArray())
                CloseHeadDialogue(slot);

            bool selectionCanceled = IsCanceled(_selectionOwner);
            if (IsCanceled(_activeDialogue.Owner))
            {
                StopActiveDialogue();
                if (!selectionCanceled)
                    ResetUI(keepSelections: true);
            }

            if (selectionCanceled)
                CloseSelections();
            else
                ResumeAfterDialogueIfReady();
        }

        private void StopActiveDialogue()
        {
            FocusSpeakerId = null;
            if (_activeDialogue.Routine == null)
                return;

            Pal3.Instance.StopCoroutine(_activeDialogue.Routine);
            _activeDialogue = default;
            if (_typingRoutine != null)
            {
                Pal3.Instance.StopCoroutine(_typingRoutine);
                _typingRoutine = null;
            }

            _isDialogueRenderingAnimationInProgress = false;
            _isSkipDialogueRequested = false;
            _reactionElapsed = 0;
            _trackingReactionTime = false;
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            FocusSpeakerId = null;
#if PAL3
            CancelStarForestDialogue();
#endif
            ClearHeadDialogues();
            ResumeAfterDialogueIfReady();
        }

        public void Execute(ResetGameStateCommand command)
        {
#if PAL3
            CancelStarForestDialogue();
#endif
            ClearHeadDialogues();
            _dialoguePosition = default;
            _pendingAvatar = default;
            _totalTimeUsedBeforeSkippingTheLastDialogue = 0f;
            _dialogueRenderQueue.Clear();
            ReleaseDialogueControl();
            StopActiveDialogue();
            _reactionElapsed = 0;

            ResetUI();
        }
    }
}
