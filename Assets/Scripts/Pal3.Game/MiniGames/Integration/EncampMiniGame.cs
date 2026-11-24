// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.MiniGames
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using global::Pal3.Game.MiniGames;

    public sealed class EncampMiniGame : IDisposable, ICommandExecutor<ResetGameStateCommand>, ICommandExecutor<MiniGameStartEncampCommand>
    {
        private readonly MiniGameHost _host;
        private int _lastFlag;

        internal EncampMiniGame(MiniGameHost host)
        {
            _host = host;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Execute(MiniGameStartEncampCommand command)
        {
            Engine.Services.ServiceLocator.Instance.Get<Team.PlayerProgressManager>().RecalculatePartyAttributes(clampVitals: true);
            _lastFlag = command.Flag;
            EncampSession.Open(_host.Runtime, command.Flag);
        }

        internal void OpenCurrentView() => Execute(new MiniGameStartEncampCommand(_lastFlag));

        public void Execute(ResetGameStateCommand command) => _lastFlag = 0;

        public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
    }
}
#endif
