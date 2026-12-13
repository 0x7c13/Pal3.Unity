// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using GamePlay;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        internal void OpenLeaderPicker(PlayerActorManager player)
        {
            if (IsOpen || IsServiceMenuOpen || _isInInitView || _gameStateManager.IsDebugging ||
                _gameStateManager.GetCurrentState() != GameState.Gameplay || !CanSwitchFormationLeader())
                return;

            var team = _teamManager.GetActorsInMenuOrder();
            PlayerActorId current = FieldLeader(player);
            if (team.Count < 2 || !team.Contains(current) || !_gameStateManager.TryGoToState(GameState.UI))
                return;

            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
            NativeMenuView view = NativeBegin(NativeMenuPage.Dialog, "切换领队", CloseNativeMenu, navigation: false);
            view.DismissOnBackdrop = true;
            float width = 124f * team.Count + 40f;
            float left = (800f - width) / 2f;
            RectTransform panel = view.Rect("Leader picker", new Rect(left, 154, width, 292));
            NativeMenuSkin.Frame(panel, view.Art);
            view.Text("Title", "切换领队", new Rect(320, 172, 160, 38), 26, NativeLight).alignment = TextAlignmentOptions.Center;
            DrawNativeSolidBox(view, "Left rule", new Rect(left + 28, 191, width / 2 - 102, 1), NativeGoldBorder);
            DrawNativeSolidBox(view, "Right rule", new Rect(474, 191, width / 2 - 102, 1), NativeGoldBorder);

            Button preferred = null;
            for (int i = 0; i < team.Count; i++)
            {
                PlayerActorId actor = team[i];
                bool active = actor == current;
                float x = left + 26 + 124 * i;
                Button choice = NativeButton(string.Empty, new Rect(x, 224, 112, 132),
                    () => SelectLeader(player, actor), enabled: !active);
                choice.name = "Leader " + (int)actor;
                int portrait = NativePortraitIndex(actor);
                view.Picture($@"ui\GameMainUI\Communal\RoleHead{portrait}0.tga",
                    new Rect(23, 6, 65, 86), choice.transform);
                view.Text("Name", _progress.GetName((int)actor), new Rect(2, 94, 108, 30),
                    21, NativeInk, choice.transform).alignment = TextAlignmentOptions.Center;
                if (active)
                {
                    view.Text("Current leader", "当前领队", new Rect(x, 357, 112, 26), 16, NativeLight)
                        .alignment = TextAlignmentOptions.Center;
                }
                else
                {
                    preferred ??= choice;
                }
            }

            NativeButton("取消", new Rect(332, 387, 136, 42), NativeClick(CloseNativeMenu));
            NativeComplete(preferred);
            PlayNativeUiFeedbackSfx(NativeSfxPopup);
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
            if (!CanActivateNativeRow() || !CanSwitchFormationLeader() || !player.IsPlayerInputEnabled() ||
                !player.IsPlayerActorControlEnabled() || !_teamManager.IsActorInTeam(actor) || actor == FieldLeader(player))
            {
                PlayNativeUiFeedbackSfx(NativeSfxError);
                return;
            }

            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)actor));
            _nativeActor = (int)actor;
            CloseNativeMenu();
            PlayNativeUiFeedbackSfx(NativeSfxLineup);
        }
    }
}
