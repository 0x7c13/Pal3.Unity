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
    using System.Text;
    using System.Threading;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Utilities;
    using Data;
    using Engine.Animation;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using Engine.UI;
    using Input;
    using IngameDebugConsole;
    using Scene;
    using Script;
    using Script.Waiter;
    using State;
    using TMPro;
    using UI;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;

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
        private const float DIALOGUE_SHOW_HIDE_ANIMATION_Y_OFFSET = -30f;
        private const float DIALOGUE_FLASHING_ANIMATION_DURATION = 0.5f;

        private const string INFORMATION_TEXT_COLOR_HEX = "#FFCE55";

        private readonly GameResourceProvider _resourceProvider;
        private readonly GameStateManager _gameStateManager;
        private readonly SceneManager _sceneManager;
        private readonly ScriptManager _scriptManager;
        private readonly InputManager _inputManager;
        private readonly PlayerInputActions _inputActions;

        private readonly EventSystem _eventSystem;
        private readonly CanvasGroup _dialogueCanvasGroup;
        private readonly Canvas _dialogueSelectionButtonsCanvas;
        private readonly GameObject _dialogueSelectionButtonPrefab;
        private readonly Image _dialogueBackgroundImage;
        private readonly RoundedFrostedGlassImage _backgroundFrostedGlassImage;

        private readonly Image _avatarImageLeft;
        private readonly Image _avatarImageRight;
        private readonly TextMeshProUGUI _dialogueTextLeft;
        private readonly TextMeshProUGUI _dialogueTextRight;
        private readonly TextMeshProUGUI _dialogueTextDefault;

        private Texture2D _avatarTexture;
        private bool _isSkipDialogueRequested;
        private bool _isDialogueRenderingAnimationInProgress;

        private int _lastSelectedButtonIndex;
        private readonly List<GameObject> _selectionButtons = new();
        private double _totalTimeUsedBeforeSkippingTheLastDialogue;
        private double _reactionElapsed;
        private bool _trackingReactionTime;
        private CancellationTokenSource _flashingAnimationCts = new();

        private (PalScriptRunner Owner, DialogueRenderActorAvatarCommand Command) _pendingAvatar;
        private readonly Queue<(PalScriptRunner Owner, IEnumerator Routine)> _dialogueRenderQueue = new();
        private (PalScriptRunner Owner, IEnumerator Routine) _activeDialogue;
        private IEnumerator _typingRoutine;
        private IEnumerator _flashingRoutine;
        private Vector3 _dialoguePosition;
        private PalScriptRunner _selectionOwner;

        public DialogueManager(GameResourceProvider resourceProvider,
            GameStateManager gameStateManager,
            SceneManager sceneManager,
            ScriptManager scriptManager,
            InputManager inputManager,
            EventSystem eventSystem,
            CanvasGroup dialogueCanvasGroup,
            Image dialogueBackgroundImage,
            Image avatarImageLeft,
            Image avatarImageRight,
            TextMeshProUGUI textLeft,
            TextMeshProUGUI textRight,
            TextMeshProUGUI textDefault,
            Canvas dialogueSelectionButtonsCanvas,
            GameObject dialogueSelectionButtonPrefab)
        {
            _resourceProvider = Requires.IsNotNull(resourceProvider, nameof(resourceProvider));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _scriptManager = Requires.IsNotNull(scriptManager, nameof(scriptManager));
            _inputManager = Requires.IsNotNull(inputManager, nameof(inputManager));
            _eventSystem = Requires.IsNotNull(eventSystem, nameof(eventSystem));

            _dialogueCanvasGroup = Requires.IsNotNull(dialogueCanvasGroup, nameof(dialogueCanvasGroup));
            _dialogueBackgroundImage = Requires.IsNotNull(dialogueBackgroundImage, nameof(dialogueBackgroundImage));
            _backgroundFrostedGlassImage = Requires.IsNotNull(dialogueBackgroundImage.GetComponent<RoundedFrostedGlassImage>(),
                nameof(dialogueBackgroundImage));

            _avatarImageLeft = Requires.IsNotNull(avatarImageLeft, nameof(avatarImageLeft));
            _avatarImageRight = Requires.IsNotNull(avatarImageRight, nameof(avatarImageRight));

            _dialogueTextLeft = Requires.IsNotNull(textLeft, nameof(textLeft));
            _dialogueTextRight = Requires.IsNotNull(textRight, nameof(textRight));
            _dialogueTextDefault = Requires.IsNotNull(textDefault, nameof(textDefault));

            _dialogueSelectionButtonsCanvas = Requires.IsNotNull(dialogueSelectionButtonsCanvas, nameof(dialogueSelectionButtonsCanvas));
            _dialogueSelectionButtonPrefab = Requires.IsNotNull(dialogueSelectionButtonPrefab, nameof(dialogueSelectionButtonPrefab));

            _avatarImageLeft.preserveAspect = true;
            _avatarImageRight.preserveAspect = true;

            _defaultDialoguePosition = _dialogueCanvasGroup.transform.localPosition;
            _dialoguePosition = _defaultDialoguePosition;
            StyleNativeDialogue();
            ResetUI();
            DebugLogConsole.AddCommand<int>("Dialogue.Tint", "对白配色：0作品主题，1头像取色（默认），2融合取色，3备用配色", SetTintPreset);

            _inputActions = inputManager.GetPlayerInputActions();
            _inputActions.Cutscene.Continue.performed += SkipDialoguePerformed;
            _gameStateManager.DebugStateLeft += RetireChoicePresses;

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            _gameStateManager.DebugStateLeft -= RetireChoicePresses;
#if PAL3
            CancelStarForestDialogue();
#endif
            DebugLogConsole.RemoveCommand("Dialogue.Tint");
            ClearHeadDialogues();
            ClearDialogueBodyShadows();
            if (_timedDialogueIndicator != null)
                UnityEngine.Object.Destroy(_timedDialogueIndicator.gameObject);
            _dialogueSkin?.Dispose();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            _inputActions.Cutscene.Continue.performed -= SkipDialoguePerformed;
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

        private IEnumerator TypeSentenceAsync(TextMeshProUGUI textUI, string sentence, float waitSecondsBeforeRenderingChar)
        {
            object charTypingAnimationDelay = CoroutineYieldInstruction.WaitForGameSeconds(waitSecondsBeforeRenderingChar);

            _visibleCharacterCount = 0;
            _visibleDialogueText = string.Empty;
            if (!string.IsNullOrEmpty(sentence) && string.IsNullOrEmpty(textUI.text))
            {
                ApplyDialogueText(textUI, FormatDialogueText(textUI, sentence, sentence.Contains('\n')), 0);
            }
            else
            {
                textUI.maxVisibleCharacters = 0;
            }

            yield return charTypingAnimationDelay;

            if (!string.IsNullOrEmpty(sentence) && textUI.textInfo.characterCount == 0)
            {
                textUI.ForceMeshUpdate(ignoreActiveState: true);
            }

            int visibleCount = 0;
            StringBuilder visibleBuilder = new();
            while (visibleCount < textUI.textInfo.characterCount)
            {
                if (_isDialogueRenderingAnimationInProgress == false)
                {
                    yield break;
                }

                int previousCount = visibleCount;
                visibleCount++;
                TMP_CharacterInfo[] characters = textUI.textInfo.characterInfo;
                int characterCount = textUI.textInfo.characterCount;
                while (visibleCount < characterCount &&
                       IsAttachedToPreviousCharacter(characters, visibleCount))
                {
                    visibleCount++;
                }

                AppendRevealedCharacters(visibleBuilder, textUI.text, characters, previousCount, visibleCount);
                _visibleCharacterCount = visibleCount;
                _visibleDialogueText = visibleBuilder.ToString();
                textUI.maxVisibleCharacters = visibleCount;
                yield return charTypingAnimationDelay;
            }

            if (_isDialogueRenderingAnimationInProgress)
            {
                RevealAllDialogueText(textUI, sentence);
            }
        }

        private static bool IsAttachedToPreviousCharacter(TMP_CharacterInfo[] characters, int index)
        {
            if (index <= 0 || index >= characters.Length)
            {
                return false;
            }

            if (characters[index - 1].elementType == TMP_TextElementType.Character &&
                characters[index - 1].character == '\u200D')
            {
                return true;
            }

            if (characters[index].elementType != TMP_TextElementType.Character)
            {
                return false;
            }

            char ch = characters[index].character;
            if (ch is '\u200D' or '\uFE0E' or '\uFE0F')
            {
                return true;
            }

            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(ch);
            return category is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark;
        }

        private static void AppendRevealedCharacters(StringBuilder builder,
            string formattedText,
            TMP_CharacterInfo[] characters,
            int startIndex,
            int endIndex)
        {
            for (int i = startIndex; i < endIndex && i < characters.Length; i++)
            {
                TMP_CharacterInfo info = characters[i];
                if (!string.IsNullOrEmpty(formattedText) &&
                    info.index >= 0 &&
                    info.stringLength > 0 &&
                    info.index + info.stringLength <= formattedText.Length)
                {
                    builder.Append(formattedText, info.index, info.stringLength);
                }
                else if (info.elementType == TMP_TextElementType.Character)
                {
                    builder.Append(info.character);
                }
            }
        }

        public void Update(float deltaTime)
        {
            if (_trackingReactionTime && !_gameStateManager.IsDebugging && !GameTimeProvider.Instance.IsPaused)
                _reactionElapsed += deltaTime;
            UpdateHeadDialogues();
            UpdateDialogueLayout();
            UpdateChoiceLayout();
            UpdateTimedDialogueIndicator();
            if (_activeDialogue.Routine == null && _selectionButtons.Count == 0 && _dialogueRenderQueue.Count > 0)
            {
                _dialoguePosition = _dialogueCanvasGroup.transform.localPosition;
                _activeDialogue = _dialogueRenderQueue.Dequeue();
                Pal3.Instance.StartCoroutine(_activeDialogue.Routine);
            }
        }

        private TextMeshProUGUI GetRenderingTextUI(bool isAvatarPresented, bool isRightAligned)
        {
            if (!isAvatarPresented)
                return _dialogueTextDefault;
            else
                return isRightAligned ? _dialogueTextRight : _dialogueTextLeft;
        }

        private IEnumerator RenderDialogueTextWithAnimationAsync(TextMeshProUGUI dialogueTextUI,
            string text,
            float waitSecondsBeforeRenderingChar = 0.04f)
        {
            if (waitSecondsBeforeRenderingChar < float.Epsilon)
            {
                RevealAllDialogueText(dialogueTextUI, text);
            }
            else
            {
                _isDialogueRenderingAnimationInProgress = true;
                yield return null;
                yield return TypeSentenceAsync(dialogueTextUI, text, waitSecondsBeforeRenderingChar);
            }

            _isDialogueRenderingAnimationInProgress = false;
        }

        private IEnumerator RenderDialogueAndWaitAsync(string text,
            bool trackReactionTime,
            DialogueRenderActorAvatarCommand avatarCommand = null,
            Action onFinished = null)
        {
            Pal3.Instance.Execute(new DialogueRenderingStartedNotification());
            _totalTimeUsedBeforeSkippingTheLastDialogue = 0f;

            bool isRightAligned = true;
            bool isAvatarPresented = false;
            _dialogueSkin.ClearPortrait();

            if (avatarCommand != null &&
                _sceneManager.GetCurrentScene().GetActor(avatarCommand.ActorId) is { } actor &&
                _resourceProvider.GetActorAvatarSprite(actor.Name, avatarCommand.AvatarTextureName) is { } avatarSprite)
            {
                isRightAligned = avatarCommand.RightAligned == 1;
                Sprite portrait = _dialogueSkin.UsePortrait(avatarSprite);

                if (isRightAligned)
                {
                    _avatarImageRight.color = Color.white;
                    _avatarImageRight.sprite = portrait;
                }
                else
                {
                    _avatarImageLeft.color = Color.white;
                    _avatarImageLeft.sprite = portrait;
                }

                isAvatarPresented = true;
            }

            TextMeshProUGUI dialogueTextUI = GetRenderingTextUI(isAvatarPresented, isRightAligned);
#if PAL3
            // Native timed prompts have a single response, independent of paging and typing.
            bool immediateResponse = trackReactionTime;
#elif PAL3A
            bool immediateResponse = false;
#endif
            string[] pages = immediateResponse ? new[] { text } : DialogueTextProcessor.GetSubDialoguesAsync(text).ToArray();
            SetDialoguePage(dialogueTextUI, pages[0]);

            _dialogueBackgroundImage.enabled = true;
            _dialogueCanvasGroup.alpha = 0f;
            _dialogueCanvasGroup.enabled = true;
            _isSkipDialogueRequested = false;

            if (immediateResponse)
            {
                _dialogueCanvasGroup.alpha = 1f;
                RevealAllDialogueText(dialogueTextUI, text);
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
                ShowTimedDialogueIndicator();
                if (!_flashingAnimationCts.IsCancellationRequested)
                {
                    _flashingAnimationCts.Cancel();
                }
                _flashingAnimationCts = new CancellationTokenSource();
                _flashingRoutine = PlayDialogueBackgroundFlashingAnimationAsync(
                    duration: LIMIT_TIME_DIALOGUE_PLAYER_MAX_REACTION_TIME_IN_SECONDS,
                    _flashingAnimationCts.Token);
                Pal3.Instance.StartCoroutine(_flashingRoutine);
            }

            foreach (string dialogue in pages)
            {
                if (immediateResponse)
                {
                    yield return SkipDialogueRequestedAsync(true);
                    break;
                }

                SetDialoguePage(dialogueTextUI, dialogue);
                _typingRoutine = RenderDialogueTextWithAnimationAsync(dialogueTextUI, dialogue);
                Pal3.Instance.StartCoroutine(_typingRoutine);

                yield return SkipDialogueRequestedAsync(trackReactionTime);

                if (trackReactionTime && ReactionExpired(_reactionElapsed))
                    break;

                if (_isDialogueRenderingAnimationInProgress)
                {
                    _isDialogueRenderingAnimationInProgress = false;
                    Pal3.Instance.StopCoroutine(_typingRoutine);
                    RevealAllDialogueText(dialogueTextUI, dialogue);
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

            if (trackReactionTime) // Stop flashing animation and timer
            {
                _flashingAnimationCts.Cancel();
                _trackingReactionTime = false;
                HideTimedDialogueIndicator();
                _totalTimeUsedBeforeSkippingTheLastDialogue = _reactionElapsed;
                EngineLogger.LogWarning($"Reaction time: {_totalTimeUsedBeforeSkippingTheLastDialogue:0.00f}");
            }

            yield return PlayDialogueBackgroundPopAnimationAsync(false);

            ResetUI();

            _activeDialogue = default;

            onFinished?.Invoke();
        }

        private IEnumerator PlayDialogueBackgroundFlashingAnimationAsync(float duration, CancellationToken cancellationToken)
        {
            double startTime = GameTimeProvider.Instance.TimeSinceStartup;
            const float minThresholdPercentage = 0.65f;

            while (!cancellationToken.IsCancellationRequested)
            {
                yield return CoreAnimation.EnumerateValueAsync(1f, minThresholdPercentage, DIALOGUE_FLASHING_ANIMATION_DURATION / 2f,
                    AnimationCurveType.Linear, value =>
                    {
                        _nativeDialogueBackground.alpha = value;
                    }, cancellationToken);

                if (GameTimeProvider.Instance.TimeSinceStartup - startTime >= duration)
                    break;

                yield return CoreAnimation.EnumerateValueAsync(minThresholdPercentage, 1f, DIALOGUE_FLASHING_ANIMATION_DURATION / 2f,
                    AnimationCurveType.Linear, value =>
                    {
                        _nativeDialogueBackground.alpha = value;
                    }, cancellationToken);

                if (GameTimeProvider.Instance.TimeSinceStartup - startTime >= duration)
                    break;
            }

            _nativeDialogueBackground.alpha = 1;
        }

        private IEnumerator PlayDialogueBackgroundPopAnimationAsync(bool showDialogue)
        {
            const float yOffset = DIALOGUE_SHOW_HIDE_ANIMATION_Y_OFFSET;
            Transform dialogueCanvasGroupTransform = _dialogueCanvasGroup.transform;
            Vector3 finalPosition = dialogueCanvasGroupTransform.localPosition;
            Vector3 startPosition = finalPosition + new Vector3(0f, yOffset, 0);

            float startValue = showDialogue ? 0f : 1f;
            float endValue = showDialogue ? 1f : 0f;

            if (showDialogue)
            {
                dialogueCanvasGroupTransform.localPosition = startPosition;
            }

            yield return CoreAnimation.EnumerateValueAsync(startValue, endValue, DIALOGUE_SHOW_HIDE_ANIMATION_DURATION,
                AnimationCurveType.EaseIn, value =>
                {
                    _dialogueCanvasGroup.transform.localPosition = finalPosition + new Vector3(0f, yOffset * (1 - value), 0);
                    _dialogueCanvasGroup.alpha = value;
                });

            _dialogueCanvasGroup.transform.localPosition = finalPosition; // Always set to final position
            _dialogueCanvasGroup.alpha = showDialogue ? 1f : 0f;
        }

        private void ResetUI()
        {
            HideTimedDialogueIndicator();
            _layoutText = null;
            _pageText = null;
            _visibleCharacterCount = 0;
            _visibleDialogueText = string.Empty;
            _dialogueSkin.ClearPortrait();
            _dialogueCanvasGroup.alpha = 0f;
            _dialogueCanvasGroup.enabled = true;

            _dialogueTextLeft.text = string.Empty;
            _dialogueTextRight.text = string.Empty;
            _dialogueTextDefault.text = string.Empty;
            _dialogueTextLeft.maxVisibleCharacters = int.MaxValue;
            _dialogueTextRight.maxVisibleCharacters = int.MaxValue;
            _dialogueTextDefault.maxVisibleCharacters = int.MaxValue;

            _dialogueBackgroundImage.enabled = false;

            _avatarImageLeft.color = new Color(0f, 0f, 0f, 0f);
            _avatarImageRight.color = new Color(0f, 0f, 0f, 0f);
            _avatarImageLeft.sprite = null;
            _avatarImageRight.sprite = null;

            ClearSelections();
        }

        private void ClearSelections()
        {
            _dialogueSelectionButtonsCanvas.enabled = false;
            _selectionOwner = null;
            foreach (GameObject button in _selectionButtons)
            {
                Button selectionButton = button.GetComponentInChildren<Button>();
                if (selectionButton != null)
                {
                    selectionButton.interactable = false;
                    selectionButton.onClick.RemoveAllListeners();
                }

                button.SetActive(false);
                button.Destroy();
            }

            _selectionButtons.Clear();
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
            if (_gameStateManager.IsDebugging || (_trackingReactionTime && GameTimeProvider.Instance.IsPaused))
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
                        if (head.Rect != null && head.Rect.gameObject.activeInHierarchy &&
                            RectTransformUtility.RectangleContainsScreenPoint(head.Rect, point))
                            return;
                    }
                }
                CloseHeadDialogue(_heads.Keys.Last());
                return;
            }
            if (_dialogueSelectionButtonsCanvas.enabled)
                return;
            _isSkipDialogueRequested = true;
        }

        public void Execute(DialogueRenderTextCommand command)
        {
            WaitUntilCanceled skipDialogueWaiter = new();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(skipDialogueWaiter));
            DialogueRenderActorAvatarCommand avatarCommand = _pendingAvatar.Command;
            _dialogueRenderQueue.Enqueue((_scriptManager.ExecutingScript, RenderDialogueAndWaitAsync(
                DialogueTextProcessor.GetDisplayText(command.DialogueText, INFORMATION_TEXT_COLOR_HEX),
                false,
                avatarCommand,
                () => skipDialogueWaiter.CancelWait())));
            _pendingAvatar = default;
        }

        public void Execute(DialogueRenderTextWithTimeLimitCommand command)
        {
            WaitUntilCanceled skipDialogueWaiter = new();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(skipDialogueWaiter));
            DialogueRenderActorAvatarCommand avatarCommand = _pendingAvatar.Command;
            _dialogueRenderQueue.Enqueue((_scriptManager.ExecutingScript, RenderDialogueAndWaitAsync(
                DialogueTextProcessor.GetDisplayText(command.DialogueText, INFORMATION_TEXT_COLOR_HEX),
                true,
                avatarCommand,
                () => skipDialogueWaiter.CancelWait())));
            _pendingAvatar = default;
        }

        public void Execute(DialogueRenderActorAvatarCommand command)
        {
            _pendingAvatar = (_scriptManager.ExecutingScript, command);
        }

        public void Execute(DialogueAddSelectionsCommand command)
        {
            _gameStateManager.TryGoToState(GameState.UI);
            GameState returnState = _gameStateManager.PreviousState;
            _selectionOwner = _scriptManager.ExecutingScript;

            WaitUntilCanceled waiter = new();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(waiter));

            Transform canvasTransform = _dialogueSelectionButtonsCanvas.transform;
            for (int i = 0; i < command.Selections.Length; i++)
            {
                GameObject selectionButton = UnityEngine.Object.Instantiate(_dialogueSelectionButtonPrefab, canvasTransform);
                TextMeshProUGUI buttonTextUI = selectionButton.GetComponentInChildren<TextMeshProUGUI>();
                buttonTextUI.text = DialogueTextProcessor.GetSelectionDisplayText((string)command.Selections[i]);
                int buttonIndex = i;
                Button button = selectionButton.GetComponentInChildren<Button>();
                button.onClick
                    .AddListener(delegate
                    {
                        if (!CanCommitSelection(selectionButton, button))
                        {
                            return;
                        }

                        SelectionButtonClicked(buttonIndex);
                        waiter.CancelWait();
                        _gameStateManager.TryGoToState(returnState);
                    });
                _selectionButtons.Add(selectionButton);
            }

            LayoutNativeChoices();

            // Setup button navigation
            void ConfigureButtonNavigation(Button button, int index, int count)
            {
                Navigation buttonNavigation = button.navigation;
                buttonNavigation.mode = Navigation.Mode.Explicit;

                int upIndex = index == 0 ? count - 1 : index - 1;
                int downIndex = index == count - 1 ? 0 : index + 1;

                buttonNavigation.selectOnUp = _selectionButtons[upIndex].GetComponentInChildren<Button>();
                buttonNavigation.selectOnDown = _selectionButtons[downIndex].GetComponentInChildren<Button>();

                button.navigation = buttonNavigation;
            }

            for (int i = 0; i < command.Selections.Length; i++)
            {
                Button button = _selectionButtons[i].GetComponentInChildren<Button>();
                ConfigureButtonNavigation(button, i, command.Selections.Length);
            }

            Button firstButton = _selectionButtons.First().GetComponentInChildren<Button>();

            InputDevice lastActiveInputDevice = _inputManager.GetLastActiveInputDevice();
            if (lastActiveInputDevice is Keyboard or Gamepad)
            {
                _eventSystem.firstSelectedGameObject = firstButton.gameObject;
                firstButton.Select();
            }
            else
            {
                _eventSystem.firstSelectedGameObject = null;
            }

            _dialogueCanvasGroup.alpha = 1f;
            _dialogueCanvasGroup.enabled = true;
            _dialogueSelectionButtonsCanvas.enabled = true;
        }

        // The UI module stays active while a different state owns input.
        // Releasing a finger after returning must not answer the dialogue.
        public void Execute(GameStateChangedNotification command)
        {
            RetireChoicePresses();
            foreach (var head in _heads.Values)
            {
                if (head.Button != null)
                    head.Button.RetirePendingPresses();
            }
        }

        private void RetireChoicePresses()
        {
            if (_selectionButtons.Count > 0)
                _dialogueSkin.Choices.Presses.RetirePendingPresses();
        }

        public void Execute(ActiveInputDeviceChangedNotification command)
        {
            if (command.Device is not (Keyboard or Gamepad) || _selectionButtons.Count == 0 ||
                !_dialogueSelectionButtonsCanvas.enabled || _gameStateManager.IsDebugging ||
                _gameStateManager.GetCurrentState() != GameState.UI)
                return;

            _dialogueSkin.Choices.ResumeNavigation();
            Button first = null;
            foreach (GameObject choice in _selectionButtons)
            {
                Button button = choice.GetComponentInChildren<Button>();
                if (button == null || !button.isActiveAndEnabled || !button.IsInteractable())
                    continue;
                if (button.gameObject == _eventSystem.currentSelectedGameObject)
                    return;
                first ??= button;
            }
            if (first != null)
            {
                _eventSystem.firstSelectedGameObject = first.gameObject;
                first.Select();
            }
        }

        private bool CanCommitSelection(GameObject selectionButton, Button button)
        {
            if (_gameStateManager.IsDebugging || _gameStateManager.GetCurrentState() != GameState.UI ||
                !_dialogueSelectionButtonsCanvas.enabled || selectionButton == null || button == null ||
                !button.IsInteractable() || !button.gameObject.activeInHierarchy || !_selectionButtons.Contains(selectionButton))
                return false;

            var row = (RectTransform)selectionButton.transform;
            if (NativeMenuView.IsPartiallyVisibleInScroll(_choiceScroll, row))
                return !button.TryGetComponent(out DialogueChoiceFocus focus) || focus.RevealedFrame != Time.frameCount;
            ScrollChoiceIntoView(row);
            return false;
        }

        private void SelectionButtonClicked(int index)
        {
            _lastSelectedButtonIndex = index;
            ResetUI();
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
                if (_selectionOwner == null)
                    ResetUI();
            }

            if (selectionCanceled)
            {
                if (_activeDialogue.Routine == null)
                    ResetUI();
                else
                    ClearSelections();
                if (_gameStateManager.GetCurrentState() == GameState.UI)
                    _gameStateManager.TryGoToState(GameState.Cutscene);
            }
        }

        private void StopActiveDialogue()
        {
            if (_activeDialogue.Routine == null)
                return;

            Pal3.Instance.StopCoroutine(_activeDialogue.Routine);
            _activeDialogue = default;
            if (_typingRoutine != null)
            {
                Pal3.Instance.StopCoroutine(_typingRoutine);
                _typingRoutine = null;
            }

            if (_flashingRoutine != null)
            {
                Pal3.Instance.StopCoroutine(_flashingRoutine);
                _flashingRoutine = null;
            }

            _isDialogueRenderingAnimationInProgress = false;
            _isSkipDialogueRequested = false;
            _reactionElapsed = 0;
            _trackingReactionTime = false;
            HideTimedDialogueIndicator();
            _flashingAnimationCts.Cancel();
            _dialogueCanvasGroup.transform.localPosition = _dialoguePosition;
            _nativeDialogueBackground.alpha = 1;
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
#if PAL3
            CancelStarForestDialogue(restoreGameplay: true);
#endif
            ClearHeadDialogues();
        }

        public void Execute(ResetGameStateCommand command)
        {
#if PAL3
            CancelStarForestDialogue();
#endif
            ClearHeadDialogues();
            _dialoguePosition = _defaultDialoguePosition;
            _dialogueCanvasGroup.transform.localPosition = _defaultDialoguePosition;
            _pendingAvatar = default;
            _totalTimeUsedBeforeSkippingTheLastDialogue = 0f;
            _dialogueRenderQueue.Clear();
            StopActiveDialogue();
            _reactionElapsed = 0;

            if (!_flashingAnimationCts.IsCancellationRequested)
            {
                _flashingAnimationCts.Cancel();
                _flashingAnimationCts = new CancellationTokenSource();
            }

            ResetUI();
        }
    }
}
