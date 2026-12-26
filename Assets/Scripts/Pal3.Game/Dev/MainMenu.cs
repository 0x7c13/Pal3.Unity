// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.IO;
    using System.Collections;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Constants;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.Utilities;
    using Data;
    using Engine.Extensions;
    using Engine.Services;
    using GameSystems.Team;
    using GameSystems.Inventory;
    using Input;
    using Scene;
    using Script;
    using Settings;
    using SimpleFileBrowser;
    using State;
    using TMPro;
    using UI;
    using UI.NativeMenus;
    using UnityEngine;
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

        private readonly CanvasGroup _mainMenuCanvasGroup;
        private Action<bool> _releaseOriginalSaveReadMenu;
        private int _originalSaveCancelFrame = -1;
        private readonly TMP_FontAsset _menuFont;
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
            CanvasGroup mainMenuCanvasGroup,
            TMP_FontAsset menuFont,
            EventSystem eventSystem)
        {
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));
            _settingsInitialLanguage = gameSettings.Language;
            _displaySettings = Requires.IsNotNull(displaySettings, nameof(displaySettings));
            _displaySettings.Changed += RefreshNativeDisplaySettings;
            _settingsUpscalingController = ServiceLocator.GetExisting<RenderingSettingsManager>()?.Upscaling;
            if (_settingsUpscalingController != null)
                _settingsUpscalingController.Changed += RefreshNativeDisplaySettings;
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _userVariableStore = Requires.IsNotNull(userVariableStore, nameof(userVariableStore));
            _scriptManager = Requires.IsNotNull(scriptManager, nameof(scriptManager));
            _teamManager = Requires.IsNotNull(teamManager, nameof(teamManager));
            _progress = Requires.IsNotNull(progress, nameof(progress));
            _inventory = Requires.IsNotNull(inventory, nameof(inventory));
            _partyResources = Requires.IsNotNull(partyResources, nameof(partyResources));
            _saveManager = Requires.IsNotNull(saveManager, nameof(saveManager));
            _mainMenuCanvasGroup = Requires.IsNotNull(mainMenuCanvasGroup, nameof(mainMenuCanvasGroup));
            _menuFont = Requires.IsNotNull(menuFont, nameof(menuFont));
            _eventSystem = Requires.IsNotNull(eventSystem, nameof(eventSystem));

            _inputManager = Requires.IsNotNull(inputManager, nameof(inputManager));

            _mainMenuCanvasGroup.alpha = 0f;
            _mainMenuCanvasGroup.blocksRaycasts = false;
            _mainMenuCanvasGroup.interactable = false;

            var actions = _inputManager.GetPlayerInputActions();
            actions.Gameplay.ToggleMainMenu.performed += ToggleMainMenuPerformed;
            actions.UI.ToggleMainMenu.performed += ToggleMainMenuPerformed;
            actions.UI.ExitCurrentShowingMenu.performed += HideMainMenuPerformed;
            actions.UI.Navigate.performed += RestoreOriginalPickerNavigation;
            actions.UI.Submit.performed += SubmitOriginalPickerText;

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            EndTitleSession();
            ClearSaveEditor();
            CancelNativeMedicinePresentation();
            _displaySettings.Changed -= RefreshNativeDisplaySettings;
            if (_settingsUpscalingController != null)
                _settingsUpscalingController.Changed -= RefreshNativeDisplaySettings;
#if PAL3A
            CancelNativePaperweightMenuSelection();
#endif
            _cancelOriginalDocuments?.Invoke();
#if PAL3A
            DisposeInheritanceInput();
#endif
#if PAL3
            TitleReplays?.Dispose();
#endif
            CancelNativeGallerySession();
            ReleaseServicePresentation();
            _nativeView?.Dispose();
            _nativeView = null;
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            var actions = _inputManager.GetPlayerInputActions();
            actions.Gameplay.ToggleMainMenu.performed -= ToggleMainMenuPerformed;
            actions.UI.ToggleMainMenu.performed -= ToggleMainMenuPerformed;
            actions.UI.ExitCurrentShowingMenu.performed -= HideMainMenuPerformed;
            actions.UI.Navigate.performed -= RestoreOriginalPickerNavigation;
            actions.UI.Submit.performed -= SubmitOriginalPickerText;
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
            if (_releaseOriginalSaveReadMenu == null || context.ReadValue<Vector2>() == Vector2.zero)
            {
                return;
            }

            if (FileBrowser.IsOpen)
            {
                FileBrowser.RestoreNavigationFocus(keepTextFocus: context.control.device is Keyboard);
                return;
            }

            if (_originalDocumentCancelButton != null &&
                _originalDocumentCancelButton.IsInteractable() &&
                _eventSystem.currentSelectedGameObject != _originalDocumentCancelButton.gameObject)
            {
                _eventSystem.SetSelectedGameObject(_originalDocumentCancelButton.gameObject);
            }
        }

        private void SubmitOriginalPickerText(InputAction.CallbackContext context)
        {
#if PAL3A
            if (HandleInheritanceEnter(context))
                return;
#endif
            if (_releaseOriginalSaveReadMenu != null && context.control.device is not Keyboard)
                FileBrowser.QueueFocusedTextSubmit();
        }

        private void HideMainMenuPerformed(InputAction.CallbackContext _)
        {
            // The Toolkit page consumes UI.Cancel once for all bindings, including Escape and gamepad East.
            if (_titleScreen != null || _options != null || _saves != null && _releaseOriginalSaveReadMenu == null)
                return;
            if (IsNativeMedicinePresenting)
                return;
            if (_releaseOriginalSaveReadMenu is { } release)
            {
                _originalSaveCancelFrame = Time.frameCount;
                release(true);
                return;
            }

            if (IsServiceMenuOpen && _pageBack == null)
                return;

            if (_pageBack != null && _mainMenuCanvasGroup.interactable)
            {
                _pageBack();
                return;
            }

            if (_isInInitView)
                return;

            if (_mainMenuCanvasGroup.interactable)
            {
                HideMenu();
                _gameStateManager.TryGoToState(GameState.Gameplay);
            }
        }

        private void ToggleMainMenu()
        {
            if (_editDraft != null || Pal3.IsReloading)
                return;
            if (IsNativeMedicinePresenting)
                return;
            if (IsServiceMenuOpen)
                return;

            if (_isInInitView || FileBrowser.IsOpen || _releaseOriginalSaveReadMenu != null ||
                _originalSaveCancelFrame == Time.frameCount)
                return;

            if (_mainMenuCanvasGroup.interactable)
            {
                // Settings subpages replace the Toolkit screen but keep its return destination.
                if (_nativeSettingsReturn != null && NeedsSettingsReload)
                {
                    if (_options != null)
                        _options.Back();
                    else if (_saves != null)
                        _saves.Back();
                    else
                        _pageBack?.Invoke();
                    return;
                }
                HideMenu();
                _gameStateManager.TryGoToState(GameState.Gameplay);
            }
            else if (_gameStateManager.GetCurrentState() == GameState.Gameplay && CanOpenGameplayMenu())
            {
                ShowMenu();
            }
        }

        private static bool CanOpenGameplayMenu()
        {
            if (TryGetNativeService<GamePlay.PlayerActorManager>()?.IsPlayerActorControlEnabled() != false)
                return true;
#if PAL3
            return TryGetNativeService<GameSystems.MiniGames.SailingMiniGame>()?.CanOpenMenu == true;
#elif PAL3A
            return false;
#endif
        }

        public void ShowInitView() => OpenTitlePage(ShowNativeTitle);

        private void OpenTitlePage(Action showPage)
        {
#if PAL3
            TitleReplays?.Cancel(returnToMenu: false);
#endif
            _isInInitView = true;
            OpenMenu(showPage);
            Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.ThemeMusicName, -1));
        }

        internal bool IsOpen => _mainMenuCanvasGroup.alpha > 0f;

        public void ShowMenu() => OpenMenu(SetupMainMenuButtons);

        private void OpenMenu(Action showPage)
        {
            if (IsServiceMenuOpen || !_gameStateManager.TryGoToState(GameState.UI))
                return;

            _releaseOriginalSaveReadMenu?.Invoke(false);
            if (!_isInInitView)
                Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
#if PAL3A
            CaptureNativePaperweightMenuSelection();
#endif
            showPage();

            _mainMenuCanvasGroup.alpha = 1f;
            _mainMenuCanvasGroup.blocksRaycasts = true;
            _mainMenuCanvasGroup.interactable = true;
        }

        public void HideMenu()
        {
            EndTitleSession();
            ClearSaveEditor();
            CancelNativeMedicinePresentation();
#if PAL3A
            CancelNativePaperweightMenuSelection();
#endif
#if PAL3A
            CancelInheritancePrompt();
#endif
#if PAL3
            TitleReplays?.Cancel(returnToMenu: false);
#endif
            CancelNativeGallerySession();
            ResetNativeTradeScrollState();
            _nativeSettingsReturn = null;
            _settingsSaveBrowser = false;
            if (IsServiceMenuOpen)
            {
                CloseServiceMenu();
                return;
            }

            _releaseOriginalSaveReadMenu?.Invoke(false);
            _nativeView?.Hide();
            _pageBack = null;
            _gameSettings.SaveSettings();

            _mainMenuCanvasGroup.alpha = 0f;
            _mainMenuCanvasGroup.blocksRaycasts = false;
            _mainMenuCanvasGroup.interactable = false;

            _isInInitView = false;
        }

        private void BeginToolkitPage(NativeMenuPage page)
        {
            CancelNativeMedicinePresentation();
            _nativeView?.Hide();
            _nativePage = page;
            _pageBack = null;
            _mainMenuCanvasGroup.enabled = true;
            _mainMenuCanvasGroup.alpha = 1f;
            _mainMenuCanvasGroup.interactable = true;
            _mainMenuCanvasGroup.blocksRaycasts = true;
            _eventSystem.SetSelectedGameObject(null);
        }

        private void SetupMainMenuButtons()
        {
            if (_isInInitView)
                ShowNativeTitle();
            else
                ShowNativeParty(_nativeActor);
        }

        private void SetupSaveMenuButtons()
        {
            ShowNativeSaveSlots(load: false);
        }

        private void SaveSlot(int slot, SaveSlotStore.SlotRevision revision)
        {
            bool success = _saveManager.SaveGameStateToSlot(slot, revision, out bool slotChanged);
            if (slotChanged)
            {
                var (label, latestRevision, readable) = GetSlotLabel(slot);
                Pal3.Instance.Execute(new UIDisplayNoteCommand(latestRevision.CanVerify
                    ? "存档位已变化，请重新确认"
                    : "无法核对存档，保存失败"));
                if (readable && latestRevision.Occupied && latestRevision.CanVerify)
                {
                    ConfirmSlotAction(label, "覆盖存档", SetupSaveMenuButtons, () => SaveSlot(slot, latestRevision));
                    return;
                }
            }
            else
            {
                if (success)
                {
                    PlayNativeUiFeedbackSfx(NativeSfxSave);
                }

                Pal3.Instance.Execute(new UIDisplayNoteCommand(success ? "游戏保存成功" : "游戏保存失败"));
            }

            SetupSaveMenuButtons();
        }

        private void SetupLoadMenuButtons()
        {
            ShowNativeSaveSlots(load: true);
        }

        private (string Label, SaveSlotStore.SlotRevision Revision, bool Readable) GetSlotLabel(int slot)
        {
            string label = SaveSlotStore.IsAutoSaveSlot(slot) ? "自动存档" : $"存档位 {slot}";
            var (revision, preview) = _saveManager.GetSlotPreview(slot);
            if (preview is not { } saved)
                return ($"{label} · {(revision.Occupied ? "无法读取" : "空")}", revision, false);

            string backup = saved.Backup ? " · 备份" : string.Empty;
            string level = saved.Level is { } value ? $" · Lv.{value}" : string.Empty;
            return ($"{label} · {saved.Location}{level}\n{saved.Modified:g}{backup}", revision, true);
        }

        private void ConfirmSlotAction(string summary, string action, Action back, Action confirm)
        {
            NativeConfirm(summary, action, back, confirm);
        }

        private void SelectFirstButtonForEventSystem()
        {
            if (_nativeView?.DeferInitialSelection == true)
                return;
            Button firstButton = _nativeView?.Selectables.OfType<Button>()
                .FirstOrDefault(button => button != null && button.interactable);
            _eventSystem.firstSelectedGameObject = firstButton?.gameObject;
            _eventSystem.SetSelectedGameObject(firstButton?.gameObject);
        }

        private void StartNewGame()
        {
            // Init main story progress
            _userVariableStore.Set(ScriptConstants.MainStoryVariableId, 0);

            // Add init script
            _scriptManager.AddScript(ScriptConstants.InitScriptId);

            _teamManager.InitializeNewGameFormation();

#if PAL3A // Add initial task
            Pal3.Instance.Execute(new TaskOpenCommand(TaskConstants.InitTaskId));
#endif

            _gameStateManager.TryGoToState(GameState.Cutscene);
        }

        private bool CheckLoadLocation()
        {
            if (_saveManager.CanLoadFromCurrentLocation)
                return true;
            string message = T("当前场景无法读取存档", "目前場景無法讀取存檔");
            if (_saves != null)
                _saves.Notify(message);
            else
                Pal3.Instance.Execute(new UIDisplayNoteCommand(message));
            return false;
        }

        private void ShowOriginalSavePicker()
        {
            if (_openOriginalDocuments == null)
            {
                ShowOriginalSaveSandboxPicker();
                return;
            }
            if (!CanPickOriginalSave())
                return;
#if PAL3
            NativeSaveMode mode = _nativePage == NativeMenuPage.Save ? NativeSaveMode.Save : NativeSaveMode.Load;
#elif PAL3A
            NativeSaveMode mode = _nativeCurrentSaveMode;
#endif
            ShowOriginalImportSources(OriginalDocumentKind.Save, () => ShowOriginalSaveSandboxPickerWithMode(mode),
                () => ShowNativeSaveSlots(mode));
        }

        private void ShowOriginalSaveSandboxPicker()
        {
#if PAL3
            NativeSaveMode returnMode = _nativePage == NativeMenuPage.Save ? NativeSaveMode.Save : NativeSaveMode.Load;
#elif PAL3A
            NativeSaveMode returnMode = _nativeCurrentSaveMode;
#endif
            ShowOriginalSaveSandboxPickerWithMode(returnMode);
        }

        private void ShowOriginalSaveSandboxPickerWithMode(NativeSaveMode returnMode)
        {
            if (!CheckLoadLocation())
                return;
            if (FileBrowser.IsOpen || _releaseOriginalSaveReadMenu != null)
                return;

            _mainMenuCanvasGroup.interactable = false;
            _eventSystem.SetSelectedGameObject(null);
            FileBrowser.SetFilters(true, new FileBrowser.Filter("存档和截图", ".arc", ".save", ".jpg", ".jpeg"));
            if (FileBrowser.ShowLoadDialog(paths =>
                {
                    _releaseOriginalSaveReadMenu = null;
                    if (paths is { Length: 1 } && Directory.Exists(paths[0]))
                    {
                        Pal3.Instance.StartCoroutine(ReadOriginalSandboxSelection(paths, RestoreMenuFocus));
                        return;
                    }
                    if (SaveScreenshot.SelectOriginalDocuments(paths, Path.GetFileName, out string archive, out string picture))
                    {
                        if (!_saveManager.TryImportOriginalSave(archive, HideMenu, picture))
                            ReportImportFailure();
                        else if (!_saveManager.IsRestoring)
                        {
                            RestoreMenuFocus();
                            if (IsOpen)
                                ShowNativeSaveSlots(returnMode);
                        }
                        return;
                    }
                    if (paths is { Length: > 1 } &&
                        paths.All(path => !string.IsNullOrEmpty(path) && !Directory.Exists(path)) &&
                        SaveScreenshot.SelectOriginalDocumentBatch(paths, Path.GetFileName, out _))
                    {
                        Pal3.Instance.StartCoroutine(ReadOriginalSandboxSelection(paths, RestoreMenuFocus));
                        return;
                    }
                    ReportImportFailure();
                }, RestoreMenuFocus, FileBrowser.PickMode.FilesAndFolders, allowMultiSelection: true,
                title: "选择 .arc、.save 或存档文件夹", loadButtonText: "导入"))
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

            void ReportImportFailure()
            {
                RestoreMenuFocus();
                Pal3.Instance.Execute(new UIDisplayNoteCommand("读取失败，请选择当前作品的 .arc 或 .save 存档"));
            }

            void RestoreMenuFocus()
            {
                _originalSaveCancelFrame = Time.frameCount;
                _releaseOriginalSaveReadMenu = null;
                if (!IsOpen)
                    return;
                _mainMenuCanvasGroup.interactable = true;
                SelectFirstButtonForEventSystem();
            }
        }

        private void LoadSlot(int slot, SaveSlotStore.SlotRevision revision) =>
            LoadSlot(slot, revision, _nativeView?.Highlights?.Presses.CurrentMouseClick);

        private void LoadSlot(int slot, SaveSlotStore.SlotRevision revision,
            (Mouse Device, Vector2 Position, double Time)? mouseClick)
        {
            if (!CheckLoadLocation())
                return;
            if (_saveManager.TryLoadSlot(slot, revision, HideMenu, out bool slotChanged))
            {
                if (mouseClick is { } click)
                    ServiceLocator.GetExisting<GamePlay.PlayerGamePlayManager>()?.RememberLoadClick(click.Device, click.Position, click.Time);
                PlayNativeUiFeedbackSfx(NativeSfxLoad);
                return;
            }

            string message = slotChanged ? SaveChangedMessage : T("存档文件不存在或读取失败", "存檔不存在或讀取失敗");
            if (_saves != null || _titleScreen != null)
            {
                OpenSaves(UI.Saves.SavePage.Load, message);
                return;
            }

            if (slotChanged)
                ShowNativeSaveSlots(SaveSlotStore.IsAutoSaveSlot(slot) ? NativeSaveMode.Auto : NativeSaveMode.Load);
            Pal3.Instance.Execute(new UIDisplayNoteCommand(message));
        }

        public void Execute(ToggleMainMenuRequest command)
        {
            // Only the field portrait supplies an actor. Generic menu opens stay silent.
            bool fromPortrait = !IsOpen && command.ActorId.HasValue && _gameStateManager.GetCurrentState() == GameState.Gameplay;
            if (fromPortrait)
            {
                _nativeActor = command.ActorId.Value;
            }

            ToggleMainMenu();
            if (fromPortrait && IsOpen)
            {
                PlayNativeUiFeedbackSfx(NativeSfxOk);
            }
        }

        public void Execute(GameSwitchToMainMenuCommand command)
        {
            CancelNativeGallerySession();
            if (_nativeTitleView)
                CloseServiceMenu(resume: false);
            if (NeedsSettingsReload)
                Pal3.Instance.Reload();
            else
                ShowInitView();
        }

        internal void ReleaseInactiveThumbnails() => _nativeView?.ReleaseInactiveThumbnails();

        private bool _itemPreviewWarmed;

        public void Execute(ScenePostLoadingNotification command)
        {
            if (_isInInitView)
                return;

            _saveManager.EnableAutoSaveAfterSceneLoad();
            if (_itemPreviewWarmed || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return;

            // Pay the first isolated camera draw during scene loading. The starter
            // medicine's thumbnail remains available for the first inventory page.
            _itemPreviewWarmed = true;
            try
            {
                if (_inventory.TryGetItemInfo(6201, out var item) && !string.IsNullOrEmpty(item.ModelName))
                {
                    string model = FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                    if (_partyResources.FileExists(model))
                        EnsureNativeView().Art.GetItemThumbnail(model, item.ModelName + item.ImageId + ".tga");
                }
            }
            catch (Exception exception)
            {
                // Optional preview failures must not abort the scene or its entry script.
                Engine.Logging.EngineLogger.LogWarning($"Unable to prepare menu previews: {exception.Message}");
            }
        }

        public void Execute(ResetGameStateCommand command)
        {
            CancelNativeMedicinePresentation();
#if PAL3A
            _nativeInventorySort = NativeInventorySortMode.ById;
            _sceneManager.GetCurrentScene()?.CancelNativePaperweightSelection();
            CancelNativePaperweightMenuSelection();
            CancelInheritancePrompt();
#endif
            CancelNativeGallerySession();
            ResetNativeTradeScrollState();
            _nativeSettingsReturn = null;
            _releaseOriginalSaveReadMenu?.Invoke(false);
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
            if (_mainMenuCanvasGroup.interactable)
            {
                _gameStateManager.TryGoToState(GameState.UI);
            }
        }
    }
}
