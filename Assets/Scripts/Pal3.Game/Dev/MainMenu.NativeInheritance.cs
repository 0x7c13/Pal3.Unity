// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Engine.Logging;
    using Input;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private Action _inheritanceEnter;
        private Transform _inheritancePromptContent;
        private float _inheritancePromptReadyAt;
        private InputAction _inheritanceSpace;
        private Button _inheritanceLoadButton;
        private SaveManager.SaveSlotCardData _inheritanceCard;

        private void CancelInheritancePrompt()
        {
            _inheritanceEnter = null;
            _inheritancePromptContent = null;
            _inheritanceSpace?.Disable();
        }

        private void DisposeInheritanceInput()
        {
            CancelInheritancePrompt();
            _inheritanceSpace?.Dispose();
            _inheritanceSpace = null;
        }

        private void OfferNativeInheritance()
        {
            if (!_gameSettings.Progress.HasFinished)
            {
                BeginNativeNewGame(null);
                return;
            }
            SaveManager.CompletionAvailability available;
            bool backup;
            try
            {
                available = _saveManager.InspectCompletion(out _, out _, out backup);
                if (available == SaveManager.CompletionAvailability.Missing)
                {
                    _gameSettings.Progress.SetGameFinished(false);
                    BeginNativeNewGame(null);
                    return;
                }
            }
            catch (Exception exception) when (IsInheritanceException(exception))
            {
                EngineLogger.LogWarning($"Unable to inspect completion record: {exception.Message}");
                available = SaveManager.CompletionAvailability.Unreadable;
                backup = false;
            }
            if (available == SaveManager.CompletionAvailability.Unreadable)
            {
                NativeConfirm("通关档无法读取，是否不继承开始新的故事？", "不继承开始",
                    ShowNativeTitle, () => BeginNativeNewGame(null));
                return;
            }

            string message = "是否继承通关档中的部分道具、金钱与记录？" + (backup ? "\n将使用可读取的备份通关档。" : string.Empty);
            void Yes()
            {
                _nativeSaveGroup = SaveManager.CompletionSaveSlotIndex / SaveSlotsPerGroup;
                _nativeSelectedSaveSlot = SaveManager.CompletionSaveSlotIndex;
                ShowNativeSaveSlots(NativeSaveMode.Inherit);
            }
            ShowInheritanceChoice(message, "继承通关进度", "不继承", Yes, () => BeginNativeNewGame(null));
        }

        private void ShowInheritanceChoice(string message, string yesLabel, string noLabel, Action yes, Action no)
        {
            NativeConfirm(message, yesLabel, () => SelectInheritanceChoice(no),
                () => SelectInheritanceChoice(yes), cancelText: noLabel, preferConfirm: true);
            _inheritancePromptContent = _nativeView.Content;
            _inheritancePromptReadyAt = Time.realtimeSinceStartup + .6f;
            _inheritanceEnter = () => SelectInheritanceChoice(yes);
            EnableInheritanceSpace();
            PauseInheritanceInput(.6f, selectFallbackWhenUnselected: true);
        }

        private void SelectInheritanceChoice(Action action)
        {
            if (!CanHandleInheritanceInput || _inheritancePromptContent != _nativeView.Content || Time.realtimeSinceStartup < _inheritancePromptReadyAt)
                return;
            CancelInheritancePrompt();
            action();
            if (IsOpen)
                PauseInheritanceInput(0, selectFallbackWhenUnselected: false);
        }

        private bool CanHandleInheritanceInput => IsOpen && !_gameStateManager.IsDebugging &&
            _gameStateManager.GetCurrentState() == GameState.UI && _mainMenuCanvasGroup.interactable &&
            _releaseOriginalSaveReadMenu == null && !SimpleFileBrowser.FileBrowser.IsOpen;

        private bool HandleInheritanceEnter(InputAction.CallbackContext context)
        {
            if (!CanHandleInheritanceInput || context.control is not KeyControl { keyCode: Key.Enter or Key.NumpadEnter })
                return false;
            if (_inheritanceEnter != null && _inheritancePromptContent == _nativeView.Content)
            {
                GameObject selected = _eventSystem.currentSelectedGameObject;
                if (selected != null && selected.transform.IsChildOf(_inheritancePromptContent))
                {
                    Button focused = selected.GetComponentInParent<Button>();
                    if (focused != null && focused.transform.IsChildOf(_inheritancePromptContent) &&
                        focused.interactable && focused.IsInteractable())
                    {
                        focused.onClick.Invoke();
                        return true;
                    }
                }

                _inheritanceEnter();
                return true;
            }
            if (_isInInitView && _nativeCurrentSaveMode == NativeSaveMode.Inherit && _nativePage == UI.NativeMenus.NativeMenuPage.Load)
            {
                GameObject selected = _eventSystem.currentSelectedGameObject;
                if (selected != null && selected != _inheritanceLoadButton?.gameObject &&
                    selected.GetComponentInParent<InheritanceRowSelection>() == null)
                    return false;
                LoadSelectedInheritance();
                return true;
            }
            return false;
        }

        private void EnableInheritanceSpace()
        {
            if (_inheritanceSpace == null)
            {
                _inheritanceSpace = new InputAction("Inheritance confirm", InputActionType.Button, "<Keyboard>/space");
                _inheritanceSpace.performed += _ =>
                {
                    if (!CanHandleInheritanceInput)
                        return;
                    if (_inheritanceEnter != null && _inheritancePromptContent == _nativeView.Content)
                        _inheritanceEnter();
                    else if (_isInInitView && _nativeCurrentSaveMode == NativeSaveMode.Inherit &&
                        _nativePage == UI.NativeMenus.NativeMenuPage.Load)
                        LoadSelectedInheritance();
                };
            }
            _inheritanceSpace.Enable();
        }

        private void UpdateInheritanceSelection(int slot)
        {
            _nativeSelectedSaveSlot = slot;
            if (_inheritanceLoadButton == null)
                return;
            bool enabled = CanLoadSelectedInheritance();
            if (_inheritanceLoadButton.interactable == enabled)
                return;
            _inheritanceLoadButton.interactable = enabled;
            _nativeView.RefreshNavigation();
        }

        private sealed class InheritanceRowSelection : MonoBehaviour, ISelectHandler
        {
            internal Action SelectedByKeyboard;

            public void OnSelect(BaseEventData eventData)
            {
                // Keyboard arrows select files; gamepad focus can traverse rows
                // on the way to Load without selecting a different archive.
                if (IsKeyboardNavigation(eventData))
                    SelectedByKeyboard?.Invoke();
            }

            private static bool IsKeyboardNavigation(BaseEventData eventData)
            {
                if (eventData is not AxisEventData)
                    return false;
                if (eventData.currentInputModule is InputSystemUIInputModule module &&
                    module.move?.action?.activeControl is { } control)
                    return control.device is Keyboard;
                return Keyboard.current is { } keyboard &&
                    (keyboard.upArrowKey.isPressed || keyboard.downArrowKey.isPressed ||
                        keyboard.leftArrowKey.isPressed || keyboard.rightArrowKey.isPressed);
            }
        }

        private void PauseInheritanceInput(float seconds, bool selectFallbackWhenUnselected)
        {
            Transform content = _nativeView.Content;
            GameObject selected = _eventSystem.currentSelectedGameObject;
            GameObject firstSelected = _eventSystem.firstSelectedGameObject;
            _mainMenuCanvasGroup.interactable = false;
            _eventSystem.SetSelectedGameObject(null);
            Pal3.Instance.StartCoroutine(ResumeInheritanceInput(
                content, selected, firstSelected, seconds, selectFallbackWhenUnselected));
        }

        private IEnumerator ResumeInheritanceInput(Transform content, GameObject selected, GameObject firstSelected,
            float seconds, bool selectFallbackWhenUnselected)
        {
            if (seconds > 0)
            {
                yield return new WaitForSecondsRealtime(seconds);
            }
            else
            {
                yield return null;
            }

            if (!IsOpen || _nativeView.Content != content)
            {
                yield break;
            }

            // A disabled CanvasGroup still receives pointer events. Drop
            // presses and queued clicks from the wait before reopening it.
            _nativeView.Highlights.Presses.CancelPress();
            _mainMenuCanvasGroup.interactable = true;
            if (IsInheritanceSelectionReady(firstSelected))
            {
                _eventSystem.firstSelectedGameObject = firstSelected;
            }

            if (IsInheritanceSelectionReady(selected))
            {
                _eventSystem.SetSelectedGameObject(selected);
                yield break;
            }

            if (!selectFallbackWhenUnselected &&
                TryGetNativeService<InputManager>()?.GetLastActiveInputDevice() is Pointer)
            {
                _eventSystem.SetSelectedGameObject(null);
                yield break;
            }

            if (IsInheritanceSelectionReady(firstSelected))
            {
                _eventSystem.SetSelectedGameObject(firstSelected);
            }
            else
            {
                SelectFirstButtonForEventSystem();
            }
        }

        private static bool IsInheritanceSelectionReady(GameObject target)
        {
            if (target == null || !target.activeInHierarchy)
            {
                return false;
            }

            return !target.TryGetComponent(out Selectable selectable) ||
                (selectable.enabled && selectable.interactable);
        }

        private void BeginNativeNewGame(NewGameInheritance inheritance)
        {
            Pal3.Instance.Execute(new ResetGameStateCommand());
            // Native initial items precede partial inheritance and filtering.
            _inventory.RestoreInventory(200, new Dictionary<int, int> { [6201] = 3, [6205] = 3 });
            if (inheritance != null)
                _saveManager.ApplyNewGameInheritance(inheritance);
            HideMenu();
            StartNewGame();
        }

        private void ConfirmInheritedSlot(SaveManager.SaveSlotCardData card)
        {
            if (card.Slot != SaveManager.CompletionSaveSlotIndex || !card.CompletionSave || !card.Readable)
                return;
            ShowInheritanceChoice(FormatNativeSlotConfirmSummary(card), "继承并开始", "取消", () =>
                {
                    try
                    {
                        if (_saveManager.TryPrepareInheritance(card.Revision, out var prepared))
                        {
                            BeginNativeNewGame(prepared);
                            return;
                        }
                    }
                    catch (Exception exception) when (IsInheritanceException(exception))
                    {
                        EngineLogger.LogWarning($"Unable to read completion inheritance: {exception.Message}");
                    }
                    NativeMessage("通关继承", "通关档已变化或无法读取，请返回标题重新选择。", ShowNativeTitle);
                }, () => ShowNativeSaveSlots(NativeSaveMode.Inherit));
        }

        private void LoadSelectedInheritance()
        {
            if (CanLoadSelectedInheritance())
            {
                PlayNativeUiFeedbackSfx(NativeSfxPage);
                ConfirmInheritedSlot(_inheritanceCard);
            }
        }

        private bool CanLoadSelectedInheritance()
        {
            if (_nativeSelectedSaveSlot != SaveManager.CompletionSaveSlotIndex)
                return false;
            return _inheritanceCard.Readable && _inheritanceCard.CompletionSave;
        }

        private static bool IsInheritanceException(Exception exception) => exception is IOException or InvalidDataException or
            UnauthorizedAccessException or ArgumentException or OverflowException or UnityException or PlayerPrefsException;
    }
}
#endif
