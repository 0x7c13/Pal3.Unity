// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game
{
    using System;
    using System.Collections;
    using Core.Command.SceCommands;
    using UI;
    using UI.Title;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;

    public sealed partial class Pal3
    {
        private Text _titleRecovery;
        private int _recoveryFrame;

        internal void ReturnToTitle()
        {
            if (!IsReloading && !_mainMenu.ReturningToTitle && _titleRecovery == null)
                OpenReturnedTitle(afterReload: false);
        }

        private void OpenReturnedTitle(bool afterReload)
        {
            string stage = afterReload ? "preload" : "reset";
            string failedCommand = null;
            var source = _sceneManager.CurrentSceneAddress;
            Debug.Log($"[TitleReturn] stage={stage} source={source} reload={afterReload}");
            _mainMenu.ReturningToTitle = true;
            _commandDispatcher.OnExecutorFailure = (command, receiver) =>
                failedCommand ??= $"{command.GetType().Name} -> {receiver.GetType().FullName}";
            try
            {
                if (afterReload)
                    _menuAssets = _mainMenu.PreloadMenuAssets();
                else
                {
                    Execute(new GameSwitchToMainMenuCommand());
                    if (_sceneManager.GetCurrentScene() != null)
                        throw new InvalidOperationException("The outgoing scene was not released.");

                    if (_mainMenu.ReloadOnReturn)
                    {
                        stage = "reload";
                        Reload();
                        if (!IsReloading)
                            throw new InvalidOperationException("Game scene reload did not start.");
                        return;
                    }
                }

                stage = "open";
                _mainMenu.ShowInitView();
                var title = _mainMenu.ActiveTitle;
                if (title == null || !_mainMenu.IsOpen || !_mainMenu.IsInInitView)
                    throw new InvalidOperationException("The title menu did not open.");
            }
            catch (Exception error)
            {
                FailTitleReturn($"stage={stage} source={source} executor={failedCommand}", error);
            }
            finally
            {
                _commandDispatcher.OnExecutorFailure = null;
                _mainMenu.ReturningToTitle = false;
            }
        }

        internal void ShowStaticTitle(TitleScreen owner)
        {
            owner.ShowStaticTitle();
            StartCoroutine(FinishTitleReturn(owner));
        }

        private IEnumerator FinishTitleReturn(TitleScreen owner)
        {
            float elapsed = 0;
            bool titleShown = false;
            // Let the static title render first. A different page owns its own backdrop and input.
            while (true)
            {
                yield return null;
                if (IsReloading || _titleRecovery != null || !ReferenceEquals(_mainMenu.ActiveTitle, owner))
                    yield break;
                if (_gameStateManager.IsDebugging || (owner != null && owner.InputSuspended))
                    continue;

                bool ready = owner != null && owner.ReturnViewReady;
                // A user may go back to the animated entrance while the old map is still retiring.
                titleShown |= ready;
                if (ready && !_sceneManager.CollectionPending && !_sceneManager.IsLoadingScene)
                {
                    Debug.Log("[TitleReturn] Title ready and old scene released. Loading landscape.");
                    owner.ShowLandscape(_mainMenu.ResizeTitleBackdrop);
                    yield break;
                }
                // A suspended app can resume with a large delta before its first repaint.
                elapsed += Mathf.Min(Time.unscaledDeltaTime, Time.maximumDeltaTime);
                if (elapsed < 5f)
                    continue;

                if (!titleShown || owner == null || !owner.PanelAttached)
                    FailTitleReturn("stage=layout", new TimeoutException("Title controls unavailable."));
                else
                    Debug.LogWarning("[TitleReturn] Scene retirement timed out. Keeping the static title.");
                yield break;
            }
        }

        private void FailTitleReturn(string stage, Exception error)
        {
            var title = _mainMenu.ActiveTitle;
            Debug.LogError($"[TitleReturn] {stage} reload={IsReloading} scene={_sceneManager.CurrentSceneAddress} " +
                $"state={_gameStateManager.GetCurrentState()} title={title != null} panel={title != null && title.PanelAttached} " +
                $"collection={_sceneManager.CollectionPending} curtain={_cameraManager.IsCurtainOpaque}\n{error.GetBaseException()}");

            // The title layout, styles or panel itself may be unavailable. Use an independent overlay.
            var host = new GameObject("Title recovery", typeof(Canvas), typeof(CanvasScaler));
            host.transform.SetParent(transform, false);
            var canvas = host.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
            var scaler = host.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = .5f;
            var background = new GameObject("Background", typeof(Image)).GetComponent<Image>();
            background.color = new Color32(15, 28, 44, 255);
            Stretch(background.rectTransform, host.transform);
            _titleRecovery = new GameObject("Retry", typeof(Text)).GetComponent<Text>();
            Stretch(_titleRecovery.rectTransform, background.transform);
            var font = Resources.Load<Font>("Fonts/LXGWWenKai-Regular");
            _titleRecovery.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _titleRecovery.alignment = TextAnchor.MiddleCenter;
            _titleRecovery.fontSize = 30;
            _titleRecovery.text = font == null
                ? "Could not open the title screen.\n\nTap or press Enter to reload."
                : _gameSettings.Language == Constants.Language.TraditionalChinese
                    ? "返回標題失敗\n\n點擊螢幕或按確認鍵重新載入遊戲"
                    : "返回标题失败\n\n点击屏幕或按确认键重新加载游戏";
            _recoveryFrame = Time.frameCount;

            // A failed leave notification can leave the old map active. Keep its independent
            // entity updates paused even after the menu releases its lock, until Reload replaces this host.
            _gameTimeProvider.PauseRequested = () => true;
            try
            {
                _mainMenu.AbortTitleReturn();
            }
            catch (Exception cleanup)
            {
                Debug.LogException(cleanup);
            }

            // Closing a service menu can switch the active input map.
            _inputManager.DisablePlayerInput();

            static void Stretch(RectTransform rect, Transform parent)
            {
                rect.SetParent(parent, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }
        }

        private void UpdateTitleRecovery()
        {
            if (IsReloading || Time.frameCount == _recoveryFrame ||
                !(StartupNotice.Pressed() || Keyboard.current?.enterKey.wasPressedThisFrame == true))
                return;

            // A partially reset game must not dispatch another reset or resume the old scene.
            try
            {
                Reload();
                if (!IsReloading)
                    Debug.LogError("[TitleReturn] Could not start recovery reload.");
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
        }
    }
}
