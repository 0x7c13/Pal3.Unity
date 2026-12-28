// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Favor;
    using UI.Party;

    public sealed partial class MainMenu
    {
        internal void ShowFormation(PlayerActorId actor)
        {
            var team = _teamManager.GetActorsInMenuOrder().ToList();
            if (!CheckPartyMember(actor))
                return;
            var menu = BeginPartyPage(team, actor);
            var player = ServiceLocator.GetExisting<PlayerActorManager>();
            var battle = ServiceLocator.Instance.Get<BattleManager>().Progress;
            var lineup = new FormationMenu
            {
                Positions = team.Select(member => (int)_teamManager.GetFormationPosition(member)).ToArray(),
                Leader = player == null ? -1 : team.IndexOf((PlayerActorId)player.GetPlayerActorId()),
                CanLead = player != null && CanSwitchFormationLeader(),
                Sailing = IsSailingActive(),
                Move = (index, slot) =>
                {
                    bool moved = _teamManager.TrySetFormationPosition(team[index], (ElementPosition)slot);
                    PlayUiFeedbackSfx(moved ? SfxLineup : SfxError);
                    return moved;
                },
                Lead = index =>
                {
                    if (!CanSwitchFormationLeader() || !CheckPartyMember(team[index]))
                        return false;
                    Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)team[index]));
                    PlayUiFeedbackSfx(SfxLineup);
                    return player.GetPlayerActorId() == (int)team[index];
                },
                Strategy = index => battle.GetAiProfile(team[index]),
                Toggle = (index, bit) => battle.ToggleStrategy(team[index], bit)
            };
#if PAL3A
            var favor = ServiceLocator.Instance.Get<FavorManager>();
            lineup.Guardian = team.IndexOf(PlayerActorId.NanGongHuang);
            lineup.Candidates = ProtectionChoices.Select(member => team.IndexOf(member)).Where(i => i >= 0).ToArray();
            lineup.Favor = team.Select(member => favor.GetFavorByActor((int)member) / 100f).ToArray();
            lineup.Protected = _teamManager.ProtectionTarget is 1 or 2 ? team.IndexOf((PlayerActorId)_teamManager.ProtectionTarget.Value) : -1;
            lineup.Protect = index => _teamManager.ProtectionTarget = index < 0 ? -1 : (int)team[index];
#endif
            _party = FormationScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, menu, lineup);
        }

        private bool CanSwitchFormationLeader()
        {
            return IsInMaze() && !IsSailingActive();
        }

        private static bool IsSailingActive()
        {
#if PAL3
            return ServiceLocator.GetExisting<GameSystems.MiniGames.SailingMiniGame>()?.IsRunning == true;
#elif PAL3A
            return false;
#endif
        }

#if PAL3A
        private static readonly PlayerActorId[] ProtectionChoices = { PlayerActorId.WenHui, PlayerActorId.WangPengXu };

#endif
    }
}
