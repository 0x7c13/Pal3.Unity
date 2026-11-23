// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Command.Extensions;
    using Script;
    using Script.Waiter;
    using State;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private Action _pageBack;
        private WaitUntilCanceled _serviceWaiter;
        private GameState _serviceReturnState;
        private WaitUntilCanceled _talkWaiter;
        private PalScriptRunner _talkCallback;

        internal bool IsServiceMenuOpen => _serviceWaiter != null;

        internal bool TryOpenServiceMenu(Action render)
        {
            GameState previous = _gameStateManager.GetCurrentState();
            if (IsOpen || _talkWaiter != null || previous is not (GameState.Gameplay or GameState.Cutscene) ||
                !_gameStateManager.TryGoToState(GameState.UI))
            {
                return false;
            }

            _serviceReturnState = previous;
            _serviceWaiter = new WaitUntilCanceled();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_serviceWaiter, interruptsGroup: true));
            _mainMenuCanvasGroup.alpha = 1f;
            _mainMenuCanvasGroup.blocksRaycasts = true;
            _mainMenuCanvasGroup.interactable = true;
            try
            {
                render();
                // Gameplay interaction and UI submit share the gamepad confirm button.
                GameObject selection = _eventSystem.currentSelectedGameObject;
                _eventSystem.SetSelectedGameObject(null);
                Pal3.Instance.StartCoroutine(FocusNewServiceMenu(_serviceWaiter, selection));
                return true;
            }
            catch
            {
                CloseServiceMenu();
                throw;
            }
        }

        private IEnumerator FocusNewServiceMenu(WaitUntilCanceled waiter, GameObject selection)
        {
            yield return null;
            if (ReferenceEquals(_serviceWaiter, waiter) && _eventSystem.currentSelectedGameObject == null &&
                selection != null && selection.activeInHierarchy)
            {
                _eventSystem.SetSelectedGameObject(selection);
            }
        }

        internal WaitUntilCanceled CloseServiceMenu(bool keepWaiting = false, bool resume = true)
        {
            WaitUntilCanceled waiter = _serviceWaiter;
            if (waiter == null)
                return null;

            _serviceWaiter = null;
            _pageBack = null;
            _mainMenuCanvasGroup.alpha = 0f;
            _mainMenuCanvasGroup.blocksRaycasts = false;
            _mainMenuCanvasGroup.interactable = false;
            DestroyAllMenuItems();

            if (!keepWaiting)
                waiter.CancelWait();

            if (_gameStateManager.GetCurrentState() == GameState.UI &&
                (!resume || !_gameStateManager.TryGoToState(_serviceReturnState)))
            {
                _gameStateManager.TryGoToState(GameState.Cutscene);
            }

            return waiter;
        }

        internal void TalkToServiceNpc(uint scriptId)
        {
            WaitUntilCanceled waiter = CloseServiceMenu(keepWaiting: true, resume: false);
            if (waiter == null)
                return;

            _talkWaiter = waiter;
            Pal3.Instance.StartCoroutine(TalkAndResume(scriptId, waiter));
        }

        private IEnumerator TalkAndResume(uint scriptId, WaitUntilCanceled waiter)
        {
            if (!ReferenceEquals(_talkWaiter, waiter))
                yield break;

            try
            {
                if (_scriptManager.TryAddScript(scriptId, false, out _talkCallback))
                {
                    using var completion = new WaitUntilScriptFinished(_talkCallback.ScriptType, _talkCallback.ScriptId);
                    yield return completion;
                }
            }
            finally
            {
                if (ReferenceEquals(_talkWaiter, waiter))
                {
                    ClearServiceTalk();
                    if (_gameStateManager.GetCurrentState() == GameState.Cutscene)
                        _gameStateManager.TryGoToState(GameState.Gameplay);
                }
            }
        }

        private void ClearServiceTalk()
        {
            _talkWaiter?.CancelWait();
            _talkWaiter = null;
            _talkCallback = null;
        }

        internal void RenderServicePage(string title, string description, Action back,
            IEnumerable<(string Text, Action Select)> rows)
        {
            BeginProgressPage(back, title);
            if (!string.IsNullOrWhiteSpace(description))
                CreateMenuButton(description, null);
            foreach ((string text, Action select) in rows)
                CreateMenuButton(text, select == null ? null : _ => () => select());
            EndProgressPage();
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            if (_sceneManager.IsDisposing)
                return;

            if (CloseServiceMenu(keepWaiting: true, resume: false) is { } menuWaiter)
            {
                try
                {
                    _scriptManager.CancelServiceScripts(menuWaiter);
                }
                finally
                {
                    menuWaiter.CancelWait();
                }
            }

            if (_talkWaiter != null && !_scriptManager.IsExecutingSceneLoad(_talkCallback))
            {
                try
                {
                    _scriptManager.CancelServiceScripts(_talkWaiter, _talkCallback);
                }
                finally
                {
                    ClearServiceTalk();
                }
            }
        }
    }
}
