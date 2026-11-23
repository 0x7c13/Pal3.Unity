// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using Command;
    using Command.Extensions;
    using Constants;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.Utilities;
    using Data;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Engine.Services;
    using Engine.UI;
    using GameSystems.Battle;
    using GameSystems.Team;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using IngameDebugConsole;
    using Input;
    using Scene;
    using Script;
    using Script.Waiter;
    using Settings;
    using SimpleFileBrowser;
    using State;
    using TMPro;
    using UI;
    using UnityEngine;
    using UnityEngine.Events;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.UI;

    public sealed partial class MainMenu : IDisposable,
        ICommandExecutor<ToggleMainMenuRequest>,
        ICommandExecutor<GameSwitchToMainMenuCommand>,
        ICommandExecutor<ScenePostLoadingNotification>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private readonly GameSettings _gameSettings;
        private readonly EventSystem _eventSystem;
        private readonly PlayerInputActions _playerInputActions;
        private readonly IUserVariableStore<ushort, int> _userVariableStore;
        private readonly ScriptManager _scriptManager;
        private readonly TeamManager _teamManager;
        private readonly GameStateManager _gameStateManager;
        private readonly SceneManager _sceneManager;
        private readonly SaveManager _saveManager;
        private readonly MazeSkipper _mazeSkipper;

        private readonly CanvasGroup _mainMenuCanvasGroup;
        private Action<bool> _releaseOriginalSaveReadMenu;
        private int _originalSaveCancelFrame = -1;
        private readonly GameObject _menuButtonPrefab;
        private readonly RectTransform _backgroundTransform;
        private readonly RectTransform _contentTransform;
        private readonly GridLayoutGroup _contentGridLayoutGroup;
        private readonly ScrollRect _contentScrollRect;

        private bool _isInInitView = true;
        private CancellationTokenSource _initViewCameraOrbitAnimationCts = new ();

        private List<string> _initViewCommands;

        private readonly List<GameObject> _menuItems = new();

        public MainMenu(GameSettings gameSettings,
            InputManager inputManager,
            SceneManager sceneManager,
            GameStateManager gameStateManager,
            IUserVariableStore<ushort, int> userVariableStore,
            ScriptManager scriptManager,
            TeamManager teamManager,
            PlayerProgressManager progress,
            InventoryManager inventory,
            GameResourceProvider partyResources,
            SaveManager saveManager,
            MazeSkipper mazeSkipper,
            CanvasGroup mainMenuCanvasGroup,
            GameObject menuButtonPrefab,
            ScrollRect contentScrollRect,
            RectTransform backgroundTransform,
            RectTransform contentTransform,
            EventSystem eventSystem)
        {
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _userVariableStore = Requires.IsNotNull(userVariableStore, nameof(userVariableStore));
            _scriptManager = Requires.IsNotNull(scriptManager, nameof(scriptManager));
            _teamManager = Requires.IsNotNull(teamManager, nameof(teamManager));
            _progress = Requires.IsNotNull(progress, nameof(progress));
            _inventory = Requires.IsNotNull(inventory, nameof(inventory));
            _partyResources = Requires.IsNotNull(partyResources, nameof(partyResources));
            _saveManager = Requires.IsNotNull(saveManager, nameof(saveManager));
            _mazeSkipper = Requires.IsNotNull(mazeSkipper, nameof(mazeSkipper));
            _mainMenuCanvasGroup = Requires.IsNotNull(mainMenuCanvasGroup, nameof(mainMenuCanvasGroup));
            _menuButtonPrefab = Requires.IsNotNull(menuButtonPrefab, nameof(menuButtonPrefab));
            _contentScrollRect = Requires.IsNotNull(contentScrollRect, nameof(contentScrollRect));
            _backgroundTransform = Requires.IsNotNull(backgroundTransform, nameof(backgroundTransform));
            _contentTransform = Requires.IsNotNull(contentTransform, nameof(contentTransform));
            _eventSystem = Requires.IsNotNull(eventSystem, nameof(eventSystem));

            _contentGridLayoutGroup = Requires.IsNotNull(
                _contentTransform.GetComponent<GridLayoutGroup>(), "ContentTransform's GridLayoutGroup");

            _playerInputActions = Requires.IsNotNull(inputManager, nameof(inputManager)).GetPlayerInputActions();

            _mainMenuCanvasGroup.alpha = 0f;
            _mainMenuCanvasGroup.blocksRaycasts = false;
            _mainMenuCanvasGroup.interactable = false;

            _playerInputActions.Gameplay.ToggleStorySelector.performed += ToggleMainMenuPerformed;
            _playerInputActions.UI.ToggleStorySelector.performed += ToggleMainMenuPerformed;
            _playerInputActions.UI.ExitCurrentShowingMenu.performed += HideMainMenuPerformed;
            _playerInputActions.UI.Navigate.performed += RestoreOriginalPickerNavigation;
            _playerInputActions.UI.Submit.performed += SubmitOriginalPickerText;

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            _playerInputActions.Gameplay.ToggleStorySelector.performed -= ToggleMainMenuPerformed;
            _playerInputActions.UI.ToggleStorySelector.performed -= ToggleMainMenuPerformed;
            _playerInputActions.UI.ExitCurrentShowingMenu.performed -= HideMainMenuPerformed;
            _playerInputActions.UI.Navigate.performed -= RestoreOriginalPickerNavigation;
            _playerInputActions.UI.Submit.performed -= SubmitOriginalPickerText;
        }

        private void ToggleMainMenuPerformed(InputAction.CallbackContext context)
        {
            if (_gameStateManager.GetCurrentState() == GameState.UI &&
                context.control is KeyControl { keyCode: Key.Escape })
            {
                return;
            }

            ToggleMainMenu();
        }

        private void RestoreOriginalPickerNavigation(InputAction.CallbackContext context)
        {
            if (_releaseOriginalSaveReadMenu != null && FileBrowser.IsOpen && context.ReadValue<Vector2>() != Vector2.zero)
                FileBrowser.RestoreNavigationFocus(keepTextFocus: context.control.device is Keyboard);
        }

        private void SubmitOriginalPickerText(InputAction.CallbackContext context)
        {
            if (_releaseOriginalSaveReadMenu != null && context.control.device is not Keyboard)
                FileBrowser.QueueFocusedTextSubmit();
        }

        private void HideMainMenuPerformed(InputAction.CallbackContext _)
        {
            if (_releaseOriginalSaveReadMenu is { } release)
            {
                _originalSaveCancelFrame = Time.frameCount;
                release(true);
                return;
            }

            if (_pageBack != null && _mainMenuCanvasGroup.interactable)
            {
                _pageBack();
                return;
            }

            if (_isInInitView) return;

            if (_mainMenuCanvasGroup.interactable)
            {
                HideMenu();
                _gameStateManager.TryGoToState(GameState.Gameplay);
            }
        }

        private void ToggleMainMenu()
        {
            if (IsServiceMenuOpen)
                return;

            if (_isInInitView || FileBrowser.IsOpen || _releaseOriginalSaveReadMenu != null ||
                _originalSaveCancelFrame == Time.frameCount)
                return;

            if (_mainMenuCanvasGroup.interactable)
            {
                HideMenu();
                _gameStateManager.TryGoToState(GameState.Gameplay);
            }
            else if (_gameStateManager.GetCurrentState() == GameState.Gameplay)
            {
                ShowMenu();
            }
        }

        public void ShowInitView()
        {
            _initViewCommands = new List<string>();
            #if PAL3
            // 景天房间
            _initViewCommands.Add("SceneActivateObject 14 0");
            _initViewCommands.Add("SceneActivateObject 15 0");
            _initViewCommands.Add("PlayerEnableInput 0");
            _initViewCommands.Add("CameraFollowPlayer 0");
            _initViewCommands.Add("CameraSetTransform -33.24 -19.48 688.0 308.31 240.44 480.61");
            _initViewCommands.Add("CameraFadeIn");
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "yn09a"));
            Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.ThemeMusicName, -1));
            #elif PAL3A
            // 南宫煌房间
            _initViewCommands.Add("PlayerEnableInput 0");
            _initViewCommands.Add("CameraFollowPlayer 0");
            _initViewCommands.Add("CameraSetTransform -21.69 -22.48 688.0 182.87 263.07 531.61");
            _initViewCommands.Add("CameraFadeIn");
            Pal3.Instance.Execute(new SceneLoadCommand("q02", "qn08y"));
            Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.ThemeMusicName, -1));
            #endif

            if (!_initViewCameraOrbitAnimationCts.IsCancellationRequested)
            {
                _initViewCameraOrbitAnimationCts.Cancel();
            }
            _initViewCameraOrbitAnimationCts = new CancellationTokenSource();
            Pal3.Instance.StartCoroutine(StartCameraOrbitAnimationAsync(_initViewCameraOrbitAnimationCts.Token));

            _gameStateManager.TryGoToState(GameState.UI);
        }

        private IEnumerator StartCameraOrbitAnimationAsync(CancellationToken cancellationToken)
        {
            #if PAL3
            Pal3.Instance.Execute(new CameraSetFieldOfViewCommand(14f));
            #elif PAL3A
            Pal3.Instance.Execute(new CameraSetFieldOfViewCommand(16f));
            #endif

            yield return CoroutineYieldInstruction.WaitUntil(() => _initViewCommands == null || cancellationToken.IsCancellationRequested);

            if (!_isInInitView || cancellationToken.IsCancellationRequested)
            {
                yield break;
            }

            const float animationDuration = 20f;
            object waitDuration = CoroutineYieldInstruction.WaitForSeconds(animationDuration + 3f);

            while (_isInInitView && !cancellationToken.IsCancellationRequested)
            {
                #if PAL3
                Pal3.Instance.Execute(new CameraOrbitHorizontalCommand(
                    -46.67f, -30.73f, 688.0f, animationDuration, 1, 0));
                #elif PAL3A
                Pal3.Instance.Execute(new CameraOrbitHorizontalCommand(
                    -39.99f, -27.73f, 688.0f, animationDuration, 1, 0));
                #endif
                yield return waitDuration;
                if (!_isInInitView || cancellationToken.IsCancellationRequested) { yield break; }
                #if PAL3
                Pal3.Instance.Execute(new CameraOrbitHorizontalCommand(
                    -33.24f, -19.48f, 688.0f, animationDuration, 1, 0));
                #elif PAL3A
                Pal3.Instance.Execute(new CameraOrbitHorizontalCommand(
                    -21.69f, -22.48f, 688.0f, animationDuration, 1, 0));
                #endif
                yield return waitDuration;
            }
        }

        internal bool IsOpen => _mainMenuCanvasGroup.alpha > 0f;

        public void ShowMenu()
        {
            if (IsServiceMenuOpen || !_gameStateManager.TryGoToState(GameState.UI))
                return;

            _releaseOriginalSaveReadMenu = null;
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
            SetupMainMenuButtons();

            _mainMenuCanvasGroup.alpha = 1f;
            _mainMenuCanvasGroup.blocksRaycasts = true;
            _mainMenuCanvasGroup.interactable = true;
        }

        public void HideMenu()
        {
            if (IsServiceMenuOpen)
            {
                CloseServiceMenu();
                return;
            }

            _pageBack = null;
            _releaseOriginalSaveReadMenu = null;
            _gameSettings.SaveSettings();

            _mainMenuCanvasGroup.alpha = 0f;
            _mainMenuCanvasGroup.blocksRaycasts = false;
            _mainMenuCanvasGroup.interactable = false;
            DestroyAllMenuItems();

            _isInInitView = false;
            _initViewCommands = null;
            if (!_initViewCameraOrbitAnimationCts.IsCancellationRequested)
            {
                _initViewCameraOrbitAnimationCts.Cancel();
            }
        }

        private void SetupMainMenuButtons()
        {
            _pageBack = null;
            SetupMenuLayout(isVertical: true);

            if (!_isInInitView)
            {
               CreateMenuButton("返回游戏", _ => delegate
               {
                   HideMenu();
                   _gameStateManager.TryGoToState(GameState.Gameplay);
               });
            }

            CreateMenuButton("新的游戏", _ => delegate
            {
                Pal3.Instance.Execute(new ResetGameStateCommand());
                HideMenu();
                StartNewGame();
            });

            if (!_isInInitView)
            {
                CreateMenuButton("队伍与背包", _ => () => ShowPartyMenu());
                CreateMenuButton("保存游戏", _ => delegate
                {
                    DestroyAllMenuItems();
                    SetupSaveMenuButtons();
                });
            }

            CreateMenuButton("读取存档", _ => delegate
            {
                DestroyAllMenuItems();
                SetupLoadMenuButtons();
            });

            CreateMenuButton("剧情选择", _ => delegate
            {
                DestroyAllMenuItems();
                SetupStorySelectionButtons();
            });

            if (!_isInInitView &&
                _mazeSkipper.IsMazeSceneAndHasSkipperCommands(_sceneManager.GetCurrentScene().GetSceneInfo()))
            {
                CreateMenuButton("迷宫入口", _ => delegate
                {
                    _mazeSkipper.PortalToEntrance();
                    HideMenu();
                    _gameStateManager.TryGoToState(GameState.Gameplay);
                });
                CreateMenuButton("迷宫出口或剧情点", _ => delegate
                {
                    _mazeSkipper.PortalToExitOrNextStoryPoint();
                    HideMenu();
                    _gameStateManager.TryGoToState(GameState.Gameplay);
                });
            }

            CreateMenuButton("游戏设置", _ => delegate
            {
                DestroyAllMenuItems();
                SetupSettingButtons();
            });

            #if UNITY_STANDALONE
            CreateMenuButton("退出游戏", _ => delegate
            {
                #if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
                #else
                Application.Quit();
                #endif
            });
            #endif

            SetupButtonNavigations(isUpAndDown: true);

            SelectFirstButtonForEventSystem();

            UpdateRectTransformWidthAndHeight(_backgroundTransform,
                _contentGridLayoutGroup.cellSize.x,
                (_contentGridLayoutGroup.cellSize.y + _contentGridLayoutGroup.spacing.y) * _menuItems.Count
                - _contentGridLayoutGroup.spacing.y);
        }

        private void SetupSettingButtons()
        {
            SetupMenuLayout(isVertical: true);

            string GetRenderingStyleButtonText() => _gameSettings.ToonRendering
                ? "画风：卡通与实时光影"
                : "画风：原版";
            CreateMenuButton(GetRenderingStyleButtonText(), buttonText => delegate
            {
                _gameSettings.ToonRendering = !_gameSettings.ToonRendering;
                _gameSettings.SaveSettings();
                buttonText.text = GetRenderingStyleButtonText();
                Pal3.Instance.Execute(new UIDisplayNoteCommand("画风将在重启游戏后生效"));
            });

            CreateMenuButton("画面与特效设置", _ => delegate
            {
                DestroyAllMenuItems();
                SetupVisualEffectButtons();
            });

            #if UNITY_STANDALONE
            const string vsyncEnabledText = "垂直同步：开启";
            const string vsyncDisabledText = "垂直同步：关闭";
            string GetVsyncButtonText() => _gameSettings.VSyncCount == 0 ? vsyncDisabledText : vsyncEnabledText;
            CreateMenuButton(GetVsyncButtonText(), buttonTextUGUI => delegate
            {
                _gameSettings.VSyncCount = _gameSettings.VSyncCount == 0 ? 1 : 0;

                buttonTextUGUI.text = GetVsyncButtonText();

                Pal3.Instance.Execute(new UIDisplayNoteCommand("垂直同步已" +
                    (_gameSettings.VSyncCount == 0 ? "关闭" : "开启") + ""));
            });
            #endif

            #if UNITY_IOS || UNITY_ANDROID
            const string fullResolutionScaleText = "渲染分辨率：100%";
            const string halfResolutionScaleText = "渲染分辨率：75%";
            const string quarterResolutionScaleText = "渲染分辨率：50%";
            string GetResolutionButtonText() => MathF.Abs(_gameSettings.ResolutionScale - 1f) < 0.01f ? fullResolutionScaleText :
                MathF.Abs(_gameSettings.ResolutionScale - 0.75f) < 0.01f ? halfResolutionScaleText : quarterResolutionScaleText;
            CreateMenuButton(GetResolutionButtonText(), buttonTextUGUI => delegate
            {
                _gameSettings.ResolutionScale = MathF.Abs(_gameSettings.ResolutionScale - 1f) < 0.01f ? 0.75f :
                    MathF.Abs(_gameSettings.ResolutionScale - 0.75f) < 0.01f ? 0.5f : 1f;

                buttonTextUGUI.text = GetResolutionButtonText();

                Pal3.Instance.Execute(new UIDisplayNoteCommand("渲染分辨率已" +
                    (MathF.Abs(_gameSettings.ResolutionScale - 1f) < 0.01f ? "调整为100%" :
                        (MathF.Abs(_gameSettings.ResolutionScale - 0.75f) < 0.01f ? "调整为75%" : "调整为50%"))));
            });
            #endif

            // #if UNITY_STANDALONE
            // Dictionary<int, string> antiAliasingText = new ()
            // {
            //     [0] = "抗锯齿：关闭",
            //     [2] = "抗锯齿：2x",
            //     [4] = "抗锯齿：4x",
            //     [8] = "抗锯齿：8x",
            // };
            //
            // string antiAliasingButtonText = antiAliasingText[0];
            // if (antiAliasingText.ContainsKey(_gameSettings.AntiAliasing))
            // {
            //     antiAliasingButtonText = antiAliasingText[_gameSettings.AntiAliasing];
            // }
            //
            // CreateMenuButton(antiAliasingButtonText, buttonTextUGUI => delegate
            // {
            //     _gameSettings.AntiAliasing = _gameSettings.AntiAliasing switch
            //     {
            //         0 => 2, 2 => 4, 4 => 8, 8 => 0, _ => 0,
            //     };
            //
            //     buttonTextUGUI.text = antiAliasingText[_gameSettings.AntiAliasing];
            //
            //     Pal3.Instance.Execute(_gameSettings.AntiAliasing == 0
            //         ? new UIDisplayNoteCommand("抗锯齿已关闭")
            //         : new UIDisplayNoteCommand("抗锯齿已开启，等级：" + _gameSettings.AntiAliasing));
            // });
            // #endif

            const string musicEnabledText = "音乐：开启";
            const string musicDisabledText = "音乐：关闭";
            string GetMusicButtonText() => _gameSettings.MusicVolume == 0f ? musicDisabledText : musicEnabledText;
            CreateMenuButton(GetMusicButtonText(), buttonTextUGUI => delegate
            {
                _gameSettings.MusicVolume = _gameSettings.MusicVolume == 0f ? 0.5f : 0f;

                buttonTextUGUI.text = GetMusicButtonText();

                Pal3.Instance.Execute(new UIDisplayNoteCommand("音乐已" +
                    (_gameSettings.MusicVolume == 0f ? "关闭" : "开启") + ""));
            });

            const string sfxEnabledText = "音效：开启";
            const string sfxDisabledText = "音效：关闭";
            string GetSfxButtonText() => _gameSettings.SfxVolume == 0f ? sfxDisabledText : sfxEnabledText;
            CreateMenuButton(GetSfxButtonText(), buttonTextUGUI => delegate
            {
                _gameSettings.SfxVolume = _gameSettings.SfxVolume == 0f ? 0.5f : 0f;

                buttonTextUGUI.text = GetSfxButtonText();

                Pal3.Instance.Execute(new UIDisplayNoteCommand("音效已" +
                    (_gameSettings.SfxVolume == 0f ? "关闭" : "开启") + ""));
            });

            #if !UNITY_IOS
            const string languageSimplifiedChineseText = "数据包版本：简体中文版";
            const string languageTraditionalChineseText = "数据包版本：繁体中文版";
            string GetLanguageButtonText() => _gameSettings.Language == Language.SimplifiedChinese ?
                languageSimplifiedChineseText : languageTraditionalChineseText;
            CreateMenuButton(GetLanguageButtonText(), buttonTextUGUI => delegate
            {
                _gameSettings.Language = _gameSettings.Language == Language.SimplifiedChinese ?
                    Language.TraditionalChinese : Language.SimplifiedChinese;

                buttonTextUGUI.text = GetLanguageButtonText();

                Pal3.Instance.Execute(new UIDisplayNoteCommand("游戏版本已切换为" +
                    (_gameSettings.Language == Language.SimplifiedChinese ? "简体中文版" : "繁体中文版") +
                    "\n注意：游戏版本需要与数据文件一致（否则会出现乱码），且重启游戏后才会生效"));
            });
            #endif

            const string debugInfoEnabledText = "调试信息：开启";
            const string debugInfoDisabledText = "调试信息：关闭";
            string GetDebugInfoButtonText() => _gameSettings.IsDebugInfoEnabled ? debugInfoEnabledText : debugInfoDisabledText;
            CreateMenuButton(GetDebugInfoButtonText(), buttonTextUGUI => delegate
            {
                _gameSettings.IsDebugInfoEnabled = !_gameSettings.IsDebugInfoEnabled;

                buttonTextUGUI.text = GetDebugInfoButtonText();

                Pal3.Instance.Execute(new UIDisplayNoteCommand("调试信息已" +
                    (_gameSettings.IsDebugInfoEnabled ? "开启" : "关闭") + ""));
            });

            CreateMenuButton("返回", _ => delegate
            {
                _gameSettings.SaveSettings();
                DestroyAllMenuItems();
                SetupMainMenuButtons();
            });

            SetupButtonNavigations(isUpAndDown: true);

            SelectFirstButtonForEventSystem();

            UpdateRectTransformWidthAndHeight(_backgroundTransform,
                _contentGridLayoutGroup.cellSize.x,
                (_contentGridLayoutGroup.cellSize.y + _contentGridLayoutGroup.spacing.y) * _menuItems.Count
                - _contentGridLayoutGroup.spacing.y);
        }

        private void SetupVisualEffectButtons()
        {
            SetupMenuLayout(isVertical: true);
            AddOption("接触阴影", () => _gameSettings.ToonContactShadows,
                value => _gameSettings.ToonContactShadows = value);
            AddOption("角色光照", () => _gameSettings.ToonCharacterLighting,
                value => _gameSettings.ToonCharacterLighting = value);
            AddOption("增强夜景火光", () => _gameSettings.ToonNightFireBoost,
                value => _gameSettings.ToonNightFireBoost = value);
            AddOption("火光投影", () => _gameSettings.ToonFireShadows,
                value => _gameSettings.ToonFireShadows = value);
            AddOption("泛光", () => _gameSettings.BloomEnabled,
                value => _gameSettings.BloomEnabled = value);

            CreateMenuButton("返回", _ => delegate
            {
                DestroyAllMenuItems();
                SetupSettingButtons();
            });
            SetupButtonNavigations(isUpAndDown: true);
            SelectFirstButtonForEventSystem();

            UpdateRectTransformWidthAndHeight(_backgroundTransform,
                _contentGridLayoutGroup.cellSize.x + _contentGridLayoutGroup.padding.horizontal,
                _menuItems.Count * (_contentGridLayoutGroup.cellSize.y + _contentGridLayoutGroup.spacing.y)
                + _contentGridLayoutGroup.padding.vertical - _contentGridLayoutGroup.spacing.y);

            void AddOption(string label, Func<bool> get, Action<bool> set)
            {
                string Text() => $"{label}：{(get() ? "开启" : "关闭")}";
                CreateMenuButton(Text(), text => delegate
                {
                    set(!get());
                    _gameSettings.SaveSettings();
                    text.text = Text();
                });
            }
        }

        private void SetupSaveMenuButtons()
        {
            BeginProgressPage(SetupMainMenu, "保存游戏");
            bool canSave = _saveManager.CanSave();
            if (!canSave)
                CreateMenuButton("请在可以自由行动时存档", null);

            for (int slot = 1; slot <= SaveSlotStore.ManualSlotCount; slot++)
            {
                int index = slot;
                (string summary, SaveSlotStore.SlotRevision revision, _) = GetSlotLabel(index);
                if (!revision.CanVerify)
                    summary += "\n无法核对，不能覆盖";

                CreateMenuButton(summary, canSave && revision.CanVerify ? _ => () =>
                {
                    if (revision.Occupied)
                        ConfirmSlotAction(summary, "覆盖存档", SetupSaveMenuButtons, () => SaveSlot(index, revision));
                    else
                        SaveSlot(index, revision);
                }
                : null);
            }

            EndProgressPage();
        }

        private void SaveSlot(int slot, SaveSlotStore.SlotRevision revision)
        {
            bool success = _saveManager.SaveGameStateToSlot(slot, revision, out bool slotChanged);
            if (slotChanged)
            {
                var (label, latestRevision, _) = GetSlotLabel(slot);
                Pal3.Instance.Execute(new UIDisplayNoteCommand(latestRevision.CanVerify
                    ? "存档位已变化，请重新确认"
                    : "无法核对存档，保存失败"));
                if (latestRevision.Occupied && latestRevision.CanVerify)
                {
                    ConfirmSlotAction(label, "覆盖存档", SetupSaveMenuButtons, () => SaveSlot(slot, latestRevision));
                    return;
                }
            }
            else
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand(success ? "游戏保存成功" : "游戏保存失败"));
            }

            SetupSaveMenuButtons();
        }

        private void SetupLoadMenuButtons()
        {
            BeginProgressPage(SetupMainMenu, "读取存档");
            for (int slot = SaveManager.AutoSaveSlotIndex; slot <= SaveSlotStore.ManualSlotCount; slot++)
            {
                int index = slot;
                (string summary, SaveSlotStore.SlotRevision revision, bool readable) = GetSlotLabel(index);
                CreateMenuButton(summary, readable ? _ => () =>
                {
                    if (_isInInitView)
                        LoadSlot(index, revision);
                    else
                        ConfirmSlotAction(summary, "读取此存档", SetupLoadMenuButtons, () => LoadSlot(index, revision));
                }
                : null);
            }

            CreateMenuButton("导入原版存档", _ => ShowOriginalSavePicker);
            EndProgressPage();
        }

        private (string Label, SaveSlotStore.SlotRevision Revision, bool Readable) GetSlotLabel(int slot)
        {
            string label = slot == SaveManager.AutoSaveSlotIndex ? "自动存档" : $"存档位 {slot}";
            var (revision, preview) = _saveManager.GetSlotPreview(slot);
            if (preview is not { } saved)
                return ($"{label} · {(revision.Occupied ? "无法读取" : "空")}", revision, false);

            string backup = saved.Backup ? " · 备份" : string.Empty;
            string level = saved.Level is { } value ? $" · Lv.{value}" : string.Empty;
            return ($"{label} · {saved.Location}{level}\n{saved.Modified:g}{backup}", revision, true);
        }

        private void ConfirmSlotAction(string summary, string action, Action back, Action confirm)
        {
            BeginProgressPage(back, summary);
            CreateMenuButton(action, _ => () => confirm());
            EndProgressPage(focusBack: true);
        }

        private void SetupStorySelectionButtons()
        {
            SetupMenuLayout(isVertical: false);

            CreateMenuButton("返回", _ => delegate
            {
                _contentTransform.anchoredPosition = Vector2.zero;
                DestroyAllMenuItems();
                SetupMainMenuButtons();
            });

            foreach (KeyValuePair<string, string> story in DevCommands.StoryJumpPoints)
            {
                CreateMenuButton(story.Key, _ => () => LoadStoryJump(story.Value));
#if PAL3A
                if (story.Key == DevCommands.WenHuiStoryJump)
                    CreateMenuButton("花圃\n\n完美结局路线", _ => () => LoadStoryJump(story.Value, spiritWheelUses: 360));
#endif
            }

            SetupButtonNavigations(isUpAndDown: false);

            SelectFirstButtonForEventSystem();

            UpdateRectTransformWidthAndHeight(_backgroundTransform,
                (_contentGridLayoutGroup.cellSize.x + _contentGridLayoutGroup.spacing.x) * _menuItems.Count
                - _contentGridLayoutGroup.spacing.x,
                _contentGridLayoutGroup.cellSize.y);
        }

        private void UpdateRectTransformWidthAndHeight(RectTransform rectTransform, float width, float height)
        {
            const float padding = 60f;
            rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width + padding);
            rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height + padding);
            rectTransform.ForceUpdateRectTransforms();
        }

        private void SelectFirstButtonForEventSystem()
        {
            Button firstButton = _menuItems.Select(item => item.GetComponent<Button>())
                .FirstOrDefault(button => button != null && button.interactable);
            _eventSystem.firstSelectedGameObject = firstButton?.gameObject;
            _eventSystem.SetSelectedGameObject(firstButton?.gameObject);
        }

        private void CreateMenuButton(string text, Func<TextMeshProUGUI, UnityAction> onSelection)
        {
            GameObject menuButtonGo = UnityEngine.Object.Instantiate(_menuButtonPrefab, _contentTransform);
            TextMeshProUGUI buttonTextUI = menuButtonGo.GetComponentInChildren<TextMeshProUGUI>();
            buttonTextUI.text = text;
            buttonTextUI.enableAutoSizing = true;
            buttonTextUI.fontSizeMax = buttonTextUI.fontSize;
            buttonTextUI.fontSizeMin = 18f;
            // Pointer hover and keyboard/gamepad focus are independent when input devices are mixed.
            if (menuButtonGo.TryGetComponent(out ButtonHighlightingFixer hoverSelection))
                hoverSelection.enabled = false;

            Button button = menuButtonGo.GetComponent<Button>();
            ColorBlock colors = UITheme.GetButtonColors();
            colors.highlightedColor = Color.Lerp(colors.normalColor, colors.selectedColor, 0.55f);
            button.colors = colors;
            if (onSelection != null)
            {
                button.onClick.AddListener(onSelection(buttonTextUI));
            }
            else
            {
                button.interactable = false;
                button.targetGraphic.raycastTarget = false;
                buttonTextUI.raycastTarget = false;
            }
            _menuItems.Add(menuButtonGo);
        }

        private void SetupMenuLayout(bool isVertical)
        {
            if (isVertical)
            {
                _contentGridLayoutGroup.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                _contentGridLayoutGroup.constraintCount = 1;
                _contentGridLayoutGroup.cellSize = new Vector2(500, 75);
                _contentGridLayoutGroup.spacing = new Vector2(20, 20);
                _contentScrollRect.horizontal = false;
                _contentScrollRect.vertical = false;
            }
            else
            {
                _contentGridLayoutGroup.constraint = GridLayoutGroup.Constraint.FixedRowCount;
                _contentGridLayoutGroup.constraintCount = 1;
                _contentGridLayoutGroup.cellSize = new Vector2(45, 500);
                _contentGridLayoutGroup.spacing = new Vector2(10, 30);
                _contentScrollRect.horizontal = true;
                _contentScrollRect.vertical = false;
            }
        }

        private void SetupButtonNavigations(bool isUpAndDown)
        {
            Button[] buttons = _menuItems.Select(item => item.GetComponent<Button>())
                .Where(button => button != null && button.interactable).ToArray();

            // Setup button navigation
            void ConfigureButtonNavigation(Button button, int index, int count)
            {
                Navigation buttonNavigation = button.navigation;
                buttonNavigation.mode = Navigation.Mode.Explicit;

                int previousIndex = index == 0 ? count - 1 : index - 1;
                int nextIndex = index == count - 1 ? 0 : index + 1;

                if (isUpAndDown)
                {
                    buttonNavigation.selectOnUp = buttons[previousIndex];
                    buttonNavigation.selectOnDown = buttons[nextIndex];
                }
                else
                {
                    buttonNavigation.selectOnLeft = buttons[previousIndex];
                    buttonNavigation.selectOnRight = buttons[nextIndex];
                }

                button.navigation = buttonNavigation;
            }

            for (int i = 0; i < buttons.Length; i++)
            {
                Button button = buttons[i];
                ConfigureButtonNavigation(button, i, buttons.Length);
            }
        }

        private void DestroyAllMenuItems()
        {
            foreach (GameObject item in _menuItems)
            {
                item.SetActive(false);
                item.GetComponent<Button>()?.onClick.RemoveAllListeners();
                item.Destroy();
            }
            _menuItems.Clear();
        }

        private void StartNewGame()
        {
            // Init main story progress
            _userVariableStore.Set(ScriptConstants.MainStoryVariableId, 0);

            // Add init script
            _scriptManager.AddScript(ScriptConstants.InitScriptId);

            // Both original games start the protagonist in the Wind slot.
            const PlayerActorId protagonist = 0;
            _teamManager.AddActor(protagonist);
            _teamManager.TrySetFormationPosition(protagonist, ElementPosition.AllyWind);

            #if PAL3A // Add initial task
            Pal3.Instance.Execute(new TaskOpenCommand(TaskConstants.InitTaskId));
            #endif

            _gameStateManager.TryGoToState(GameState.Cutscene);
        }

        private void LoadStoryJump(string commands, int spiritWheelUses = 0)
        {
            HideMenu();
            _saveManager.IsAutoSaveEnabled = false;
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ServiceLocator.Instance.Get<BattleManager>().Progress.StartStoryPreview(spiritWheelUses);
            ExecuteCommands(commands);
#if PAL3
            _progress.RestoreLegacyStoryWeapon(_userVariableStore.Get(ScriptConstants.MainStoryVariableId));
            AppraisalsMiniGame.RestoreSkippedRewards(_inventory, _userVariableStore);
#endif
        }

        private void ExecuteCommands(string commands)
        {
            foreach (string command in commands.Split('\n'))
            {
                if (!string.IsNullOrEmpty(command))
                {
                    DebugLogConsole.ExecuteCommand(command);
                }
            }
        }

        private void ShowOriginalSavePicker()
        {
            if (FileBrowser.IsOpen || _releaseOriginalSaveReadMenu != null)
                return;

            if (!_saveManager.HasFreeManualSlot())
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand("导入原版存档需要空闲手动存档位"));
                return;
            }

            _mainMenuCanvasGroup.interactable = false;
            _eventSystem.SetSelectedGameObject(null);
#if !UNITY_EDITOR && UNITY_ANDROID
            Pal3.Instance.StartCoroutine(PickOriginalSaveOnAndroid(RestoreMenuFocus, ReportImportFailure));
#else
            if (FileBrowser.ShowLoadDialog(paths =>
                {
                    _releaseOriginalSaveReadMenu = null;
                    if (paths.Length != 1 || !_saveManager.TryImportOriginalSave(paths[0], HideMenu))
                        ReportImportFailure();
                }, RestoreMenuFocus, FileBrowser.PickMode.Files, title: "选择原版 .arc 存档", loadButtonText: "导入"))
            {
                _releaseOriginalSaveReadMenu = fromBack =>
                {
                    if (!fromBack || !FileBrowser.TryDismissNavigationPopup())
                        FileBrowser.HideDialog(invokeCancelCallback: true);
                };
                FileBrowser.FocusFileList("Tab / 肩键切换控件", filenameCompletionExtension: ".arc",
                    renameConflictMessage: "重命名失败，已有同名文件或文件夹。",
                    renameFailureMessage: "重命名失败，请检查名称和目录权限。");
            }
            else
            {
                RestoreMenuFocus();
            }
#endif

            void ReportImportFailure()
            {
                RestoreMenuFocus();
                Pal3.Instance.Execute(new UIDisplayNoteCommand("读取失败，请选择当前作品的原版 .arc 存档"));
            }

            void RestoreMenuFocus()
            {
                _releaseOriginalSaveReadMenu = null;
                _mainMenuCanvasGroup.interactable = true;
                SelectFirstButtonForEventSystem();
            }
        }

#if !UNITY_EDITOR && UNITY_ANDROID
        private IEnumerator PickOriginalSaveOnAndroid(Action restoreMenuFocus, Action onRejected)
        {
            using var picker = OpenAndroidOriginalSavePicker();
            Action<bool> releaseMenu = ReleaseMenu;
            _releaseOriginalSaveReadMenu = releaseMenu;

            bool OwnsMenu() => ReferenceEquals(_releaseOriginalSaveReadMenu, releaseMenu);

            void ReleaseMenu(bool fromBack)
            {
                if (picker != null && !picker.Call<bool>("tryCancelPendingLaunch") &&
                    fromBack && !picker.Call<bool>("isComplete"))
                {
                    return;
                }

                restoreMenuFocus();
            }
            void ReportUnavailable() =>
                Pal3.Instance.Execute(new UIDisplayNoteCommand("无法打开系统文件选择器"));

            try
            {
                if (picker == null)
                {
                    ReportUnavailable();
                    yield break;
                }

                while (OwnsMenu() && !picker.Call<bool>("isComplete"))
                    yield return null;
                if (!OwnsMenu())
                    yield break;

                if (picker.Call<bool>("hasFailed"))
                {
                    ReportUnavailable();
                    yield break;
                }

                string uri = picker.Call<string>("getSelectedUri");
                if (!string.IsNullOrEmpty(uri))
                    yield return _saveManager.ImportOriginalSafSave(uri, OwnsMenu, HideMenu, onRejected);
            }
            finally
            {
                if (OwnsMenu())
                    releaseMenu(false);
            }
        }

        private static AndroidJavaObject OpenAndroidOriginalSavePicker()
        {
            try
            {
                using var picker = new AndroidJavaClass("com.jackil.pal3.OriginalSavePicker");
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                return activity == null ? null : picker.CallStatic<AndroidJavaObject>("open", activity);
            }
            catch (AndroidJavaException exception)
            {
                Engine.Logging.EngineLogger.LogWarning($"Unable to open Android file picker: {exception.Message}");
                return null;
            }
        }
#endif

        private void LoadSlot(int slot, SaveSlotStore.SlotRevision revision)
        {
            if (_saveManager.TryLoadSlot(slot, revision, HideMenu, out bool slotChanged))
                return;

            if (slotChanged)
                SetupLoadMenuButtons();
            Pal3.Instance.Execute(new UIDisplayNoteCommand(slotChanged
                ? "存档位已变化，请重新选择"
                : "存档文件不存在或读取失败"));
        }

        public void Execute(ToggleMainMenuRequest command) => ToggleMainMenu();

        public void Execute(GameSwitchToMainMenuCommand command)
        {
            _isInInitView = true;
            DestroyAllMenuItems();
            ShowInitView();
            ShowMenu();
        }

        public void Execute(ScenePostLoadingNotification command)
        {
            if (!_isInInitView)
            {
                _saveManager.EnableAutoSaveAfterSceneLoad();
                return;
            }

            if (_initViewCommands is not { } commands)
                return;

            if (command.SceneScriptId == ScriptConstants.InvalidScriptId)
                FinishInitView(commands);
            else
                Pal3.Instance.StartCoroutine(FinishInitViewAfterSceneScript(command.SceneScriptId, commands));
        }

        private IEnumerator FinishInitViewAfterSceneScript(uint scriptId, List<string> commands)
        {
            using var completion = new WaitUntilScriptFinished(PalScriptType.Scene, scriptId);
            yield return completion;
            if (!completion.IsCanceled)
                FinishInitView(commands);
        }

        private void FinishInitView(List<string> commands)
        {
            if (!ReferenceEquals(commands, _initViewCommands))
                return;

            _initViewCommands = null;
            ExecuteCommands(string.Join('\n', commands));
        }

        public void Execute(ResetGameStateCommand command)
        {
            CloseServiceMenu(resume: false);
            ClearServiceTalk();
            _releaseOriginalSaveReadMenu?.Invoke(false);
            _initViewCommands = null;
            _initViewCameraOrbitAnimationCts.Cancel();
        }

        public void Execute(GameStateChangedNotification command)
        {
            // If menu is still active, go to UI state
            // When turn on/off real time lighting and shadow, the game will reload the scene
            // and run scene script again, so we need to check if the menu is still active
            // and set the game state to UI
            if (_mainMenuCanvasGroup.interactable)
            {
                _gameStateManager.TryGoToState(GameState.UI);
            }
        }
    }
}
