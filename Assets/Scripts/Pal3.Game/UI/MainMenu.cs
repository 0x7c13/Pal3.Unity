// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Utilities;
    using Data;
    using Engine.Services;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Input;
    using Scene;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;

    public sealed partial class MainMenu : IDisposable,
        ICommandExecutor<ToggleMainMenuRequest>,
        ICommandExecutor<GameSwitchToMainMenuCommand>,
        ICommandExecutor<ScenePostLoadingNotification>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private readonly GameSettings _gameSettings;
        private readonly Engine.Display.IDisplaySettings _displaySettings;
        private readonly UpscalingController _settingsUpscalingController;
        private readonly EventSystem _eventSystem;
        private readonly InputManager _inputManager;
        private readonly IUserVariableStore<ushort, int> _userVariableStore;
        private readonly ScriptManager _scriptManager;
        private readonly TeamManager _teamManager;
        private readonly GameStateManager _gameStateManager;
        private readonly SceneManager _sceneManager;
        private readonly SaveManager _saveManager;

        private readonly Transform _menuHost;
        private bool _menuInteractive;
        private Action<bool> _releaseDocumentPicker;
        private int _documentCancelFrame = -1;
        private bool _isInInitView = true;

        public MainMenu(GameSettings gameSettings,
            Engine.Display.IDisplaySettings displaySettings,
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
            Transform menuHost,
            EventSystem eventSystem)
        {
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));
            _settingsInitialLanguage = gameSettings.Language;
            _displaySettings = Requires.IsNotNull(displaySettings, nameof(displaySettings));
            _displaySettings.Changed += RefreshDisplaySettings;
            _settingsUpscalingController = ServiceLocator.GetExisting<RenderingSettingsManager>()?.Upscaling;
            if (_settingsUpscalingController != null)
                _settingsUpscalingController.Changed += RefreshDisplaySettings;
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _userVariableStore = Requires.IsNotNull(userVariableStore, nameof(userVariableStore));
            _scriptManager = Requires.IsNotNull(scriptManager, nameof(scriptManager));
            _teamManager = Requires.IsNotNull(teamManager, nameof(teamManager));
            _progress = Requires.IsNotNull(progress, nameof(progress));
            _inventory = Requires.IsNotNull(inventory, nameof(inventory));
            _partyResources = Requires.IsNotNull(partyResources, nameof(partyResources));
            _saveManager = Requires.IsNotNull(saveManager, nameof(saveManager));
            _menuHost = Requires.IsNotNull(menuHost, nameof(menuHost));
            _eventSystem = Requires.IsNotNull(eventSystem, nameof(eventSystem));

            _inputManager = Requires.IsNotNull(inputManager, nameof(inputManager));

            IsOpen = false;
            _menuInteractive = false;

            var actions = _inputManager.GetPlayerInputActions();
            actions.Gameplay.ToggleMainMenu.performed += ToggleMainMenuPerformed;
            actions.UI.ToggleMainMenu.performed += ToggleMainMenuPerformed;
            actions.UI.ExitCurrentShowingMenu.performed += CancelDocumentPickerPerformed;

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            _slotProgress?.Close();
            _slotProgress = null;
            EndTitleSession();
            ClearSaveEditor();
            CancelMedicinePresentation();
            _displaySettings.Changed -= RefreshDisplaySettings;
            if (_settingsUpscalingController != null)
                _settingsUpscalingController.Changed -= RefreshDisplaySettings;
#if PAL3A
            CancelPaperweightMenuSelection();
#endif
            _releaseDocumentPicker?.Invoke(false);
#if PAL3
            TitleReplays?.Dispose();
#endif
            _gallery?.Cancel();
            ReleaseServicePresentation();
            _menuArt?.Dispose();
            _menuArt = null;
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            var actions = _inputManager.GetPlayerInputActions();
            actions.Gameplay.ToggleMainMenu.performed -= ToggleMainMenuPerformed;
            actions.UI.ToggleMainMenu.performed -= ToggleMainMenuPerformed;
            actions.UI.ExitCurrentShowingMenu.performed -= CancelDocumentPickerPerformed;
        }

        private bool CanUseMenu() => _menuInteractive && IsOpen && _slotProgress == null &&
            _documentCancelFrame != Time.frameCount &&
            !_gameStateManager.IsDebugging && _gameStateManager.GetCurrentState() == GameState.UI;

        private void ToggleMainMenuPerformed(InputAction.CallbackContext context)
        {
            if (_gameStateManager.GetCurrentState() == GameState.UI &&
                context.control is KeyControl { keyCode: Key.Escape })
            {
                return;
            }

            ToggleMainMenu();
        }

        private void CancelDocumentPickerPerformed(InputAction.CallbackContext _)
        {
            // Toolkit pages handle Cancel themselves. A system picker has no Toolkit input handler.
            if (_releaseDocumentPicker is { } release)
            {
                _documentCancelFrame = Time.frameCount;
                release(true);
            }
        }

        private void ToggleMainMenu()
        {
            if (_editor != null || Pal3.IsReloading || _slotProgress != null)
                return;
            if (IsMedicinePresenting)
                return;
            if (IsServiceMenuOpen)
                return;

            if (_isInInitView || _releaseDocumentPicker != null ||
                _documentCancelFrame == Time.frameCount)
                return;

            if (_menuInteractive)
            {
                // Settings subpages replace the Toolkit screen but keep its return destination.
                if (_settingsReturn != null && NeedsSettingsReload)
                {
                    if (_options != null)
                        _options.Back();
                    else if (_saves != null)
                        _saves.Back();
                    else
                        _library?.Back();
                    return;
                }
                ReturnToGameplay();
            }
            else if (_gameStateManager.GetCurrentState() == GameState.Gameplay && CanOpenGameplayMenu())
            {
                ShowMenu();
            }
        }

        private static bool CanOpenGameplayMenu()
        {
            if (ServiceLocator.GetExisting<GamePlay.PlayerActorManager>()?.IsPlayerActorControlEnabled() != false)
                return true;
#if PAL3
            return ServiceLocator.GetExisting<GameSystems.MiniGames.SailingMiniGame>()?.CanOpenMenu == true;
#elif PAL3A
            return false;
#endif
        }

        public void ShowInitView() => OpenTitlePage(ShowTitle);

        private void OpenTitlePage(Action showPage)
        {
#if PAL3
            TitleReplays?.Cancel(returnToMenu: false);
#endif
            _isInInitView = true;
            OpenMenu(showPage);
            Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.ThemeMusicName, -1));
        }

        internal bool CoversWorld => IsOpen &&
            (_saves != null || _options != null || _panorama != null || _library != null || _gameOver != null ||
                _party != null && _party is not UI.Services.ServiceScreen { Transparent: true });

        internal bool IsOpen
        {
            get; private set;
        }

        public void ShowMenu() => OpenMenu(ShowDefaultPage);

        private void OpenMenu(Action showPage)
        {
            if (IsServiceMenuOpen || !_gameStateManager.TryGoToState(GameState.UI))
                return;

            _releaseDocumentPicker?.Invoke(false);
            if (!_isInInitView)
                Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
#if PAL3A
            CapturePaperweightMenuSelection();
#endif
            showPage();

            IsOpen = true;
            _menuInteractive = true;
        }

        // Closing a menu must release its input gates and resume any waiting script even if persistence fails.
        private void SaveSettingsOnClose()
        {
            try
            {
                _gameSettings.SaveSettings();
            }
            catch (Exception exception)
            {
                Engine.Logging.EngineLogger.LogWarning($"Unable to save settings on menu close: {exception.Message}");
            }
        }

        public void HideMenu()
        {
            EndTitleSession();
            ClearSaveEditor();
            CancelMedicinePresentation();
#if PAL3A
            CancelPaperweightMenuSelection();
#endif
#if PAL3
            TitleReplays?.Cancel(returnToMenu: false);
#endif
            _gallery?.Cancel();
            _settingsReturn = null;
            _settingsSaveBrowser = false;
            if (IsServiceMenuOpen)
            {
                CloseServiceMenu();
                return;
            }

            _releaseDocumentPicker?.Invoke(false);
            SaveSettingsOnClose();

            IsOpen = false;
            _menuInteractive = false;

            _isInInitView = false;
        }

        private void ClosePages()
        {
            _gameOver?.Close();
            _gameOver = null;
            _leaderPicker?.Close();
            _leaderPicker = null;
            _panorama?.Close();
            _panorama = null;
            _credits?.Close();
            _credits = null;
            CloseLibrary();
            CloseParty();
            CloseSettings();
            CloseSaves();
            CloseTitleScreen();
        }

        private void BeginPage()
        {
            ClosePages();
            CancelMedicinePresentation();
            IsOpen = true;
            _menuInteractive = true;
            _eventSystem.SetSelectedGameObject(null);
        }

        private void ShowDefaultPage()
        {
            if (_isInInitView)
                ShowTitle();
            else
                ShowPartyStatus(_selectedActor);
        }

        public void Execute(ToggleMainMenuRequest command)
        {
            // Only the field portrait supplies an actor. Generic menu opens stay silent.
            bool fromPortrait = !IsOpen && command.ActorId.HasValue && _gameStateManager.GetCurrentState() == GameState.Gameplay;
            if (fromPortrait)
            {
                _selectedActor = command.ActorId.Value;
            }

            ToggleMainMenu();
            if (fromPortrait && IsOpen)
            {
                PlayUiFeedbackSfx(SfxOk);
            }
        }

        public void Execute(GameSwitchToMainMenuCommand command)
        {
            _gallery?.Cancel();
            if (_titleView)
                CloseServiceMenu(resume: false);
            // The system menu opens the title only after every reset and leave handler has returned.
            if (ReturningToTitle)
                return;
            if (NeedsSettingsReload)
                Pal3.Instance.Reload();
            else
                ShowInitView();
        }

        public void Execute(ResetGameStateCommand command)
        {
            CancelMedicinePresentation();
#if PAL3A
            _inventorySort = InventorySortMode.ById;
            _sceneManager.GetCurrentScene()?.CancelNativePaperweightSelection();
            CancelPaperweightMenuSelection();
#endif
            _gallery?.Cancel();
            _settingsReturn = null;
            _releaseDocumentPicker?.Invoke(false);
            CloseServiceMenu(resume: false);
            if (IsOpen && !_isInInitView)
            {
                HideMenu();
                if (_gameStateManager.GetCurrentState() == GameState.UI)
                    _gameStateManager.TryGoToState(GameState.Cutscene);
            }
            ClearServiceTalk();
        }

        public void Execute(GameStateChangedNotification command)
        {
            // If menu is still active, go to UI state
            // When turn on/off real time lighting and shadow, the game will reload the scene
            // and run scene script again, so we need to check if the menu is still active
            // and set the game state to UI
            if (_menuInteractive)
            {
                _gameStateManager.TryGoToState(GameState.UI);
            }
        }
    }
}
