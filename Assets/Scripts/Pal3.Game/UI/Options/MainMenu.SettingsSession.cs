// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Actor.Controllers;
    using Constants;
    using Engine.Services;
    using GamePlay;

    public sealed partial class MainMenu
    {
        private readonly Language _settingsInitialLanguage;
        private Action _settingsReturn;
        private bool _settingsSaveBrowser;

        private bool _reloadDataFolder;
        private (bool Toon, Language Language, string Folder, string Preferred)? _deferredReload;

        private bool NeedsSettingsReload => _gameSettings.ToonRendering != _gameSettings.EnhancedGraphicsActive ||
            _gameSettings.Language != _settingsInitialLanguage || _reloadDataFolder;

        private void ExitSettings()
        {
            try
            {
                _gameSettings.SaveSettings();
            }
            catch (Exception exception)
            {
                LibraryMessage("设置保存失败", "设置尚未保存，请重试。\n" + exception.GetBaseException().Message, ResumeSettings);
                return;
            }

            var requested = (_gameSettings.ToonRendering, _gameSettings.Language,
                _gameSettings.GameDataFolderPath, _gameSettings.PreferredGameDataFolderPath);
            if (!NeedsSettingsReload)
            {
                _deferredReload = null;
                LeaveSettings();
            }
            else if (_isInInitView)
                Pal3.Instance.Reload();
            else if (_deferredReload == requested)
                LeaveSettings();
            else
                _options.ConfirmReload(() =>
                {
                    _deferredReload = requested;
                    LeaveSettings();
                }, Pal3.Instance.Reload);
        }

        private void LeaveSettings()
        {
            Action destination = _settingsReturn;
            _settingsReturn = null;
            destination();
        }

        private void RecoverStuckPlayer()
        {
            var scene = _sceneManager.GetCurrentScene();
            var players = ServiceLocator.Instance.Get<PlayerActorManager>();
            var movement = scene?.GetActorGameEntity(players.GetPlayerActorId())?.GetComponent<ActorMovementController>();
            string message = _isInInitView || movement == null || _sceneManager.IsLoadingScene ||
                _sceneManager.IsOverworldSuspendedForBattle || _saveManager.IsRestoring ||
                _scriptManager.GetNumberOfRunningScripts() != 0 || !players.IsPlayerInputEnabled() ||
                !players.IsPlayerActorControlEnabled()
                ? "请在可自由行动时使用脱困。"
                : movement.RecoverStuckPlayer(scene);
            LibraryMessage("脱困", message, ResumeSettings);
        }

        private void ReturnToSettingsFromSaves()
        {
            _settingsSaveBrowser = false;
            ResumeSettings();
        }

        private Action SystemBack => _settingsSaveBrowser ? ReturnToSettingsFromSaves : _isInInitView ? ShowTitle : HasToolbarSession
            ? ClosePartyPage : () => CloseServiceMenu();

        private void ShowSystem()
        {
            OpenSaves(UI.Saves.SavePage.System);
        }

        private void ShowSettingsFromSavePage(Action returnToPage)
        {
            _settingsReturn = returnToPage;
            ShowSettings();
        }
    }
}
