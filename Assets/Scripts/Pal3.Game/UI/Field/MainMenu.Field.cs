// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Linq;
    using System.Threading.Tasks;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using GamePlay;
    using Input;
    using State;
    using UI.Toolkit;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private LeaderPicker _leaderPicker;

        internal void OpenLeaderPicker(PlayerActorManager player, PointerFrame hold)
        {
            if (IsOpen || IsServiceMenuOpen || _isInInitView || _gameStateManager.IsDebugging ||
                _gameStateManager.GetCurrentState() != GameState.Gameplay || !CanSwitchFormationLeader())
                return;

            var team = _teamManager.GetActorsInMenuOrder();
            PlayerActorId current = FieldLeader(player);
            if (team.Count < 2 || !team.Contains(current) || !_gameStateManager.TryGoToState(GameState.UI))
                return;

            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
            BeginPage();
            _leaderPicker = LeaderPicker.Create(_menuHost, _inputManager,
                _gameSettings.InputPrompts, CanUseMenu, Expansion, team.Select(actor =>
                    new LeaderPicker.Choice(_progress.GetName((int)actor),
                        MenuAssets.Get($@"ui\GameMainUI\Communal\AttFrameHead{PortraitIndex(actor)}.tga"),
                        actor == current ? null : () => SelectLeader(player, actor))).ToArray(), ReturnToGameplay, hold);
            PlayUiFeedbackSfx(SfxPopup);
        }

        private static PlayerActorId FieldLeader(PlayerActorManager player)
        {
            var actor = (PlayerActorId)player.GetPlayerActorId();
#if PAL3A
            if (actor == PlayerActorId.TaoZi)
                return PlayerActorId.WangPengXu;
#endif
            return actor;
        }

        private void SelectLeader(PlayerActorManager player, PlayerActorId actor)
        {
            if (!CanUseMenu() || !CanSwitchFormationLeader() || !player.IsPlayerInputEnabled() ||
                !player.IsPlayerActorControlEnabled() || !_teamManager.IsActorInTeam(actor) || actor == FieldLeader(player))
            {
                PlayUiFeedbackSfx(SfxError);
                return;
            }

            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)actor));
            _selectedActor = (int)actor;
            ReturnToGameplay();
            PlayUiFeedbackSfx(SfxLineup);
        }

        private UI.Toolkit.PanoramaScreen _panorama;

        internal void OpenPanorama(string title, Func<Task<UI.Toolkit.PanoramaScreen.Layer[]>> buildLayers, Vector3 position, float yaw)
        {
            if (IsOpen || IsServiceMenuOpen || _isInInitView || _gameStateManager.IsDebugging || !CanOpenGameplayMenu() ||
                _gameStateManager.GetCurrentState() != GameState.Gameplay || !_gameStateManager.TryGoToState(GameState.UI))
                return;
            BeginPage();
            _panorama = UI.Toolkit.PanoramaScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, Expansion, UseTraditionalChinese, title, buildLayers, position, yaw, ReturnToGameplay);
            PlayUiFeedbackSfx(SfxPopup);
        }

        internal bool ClosePanorama()
        {
            if (_panorama == null || !CanUseMenu())
                return false;
            ReturnToGameplay();
            return true;
        }
    }
}
