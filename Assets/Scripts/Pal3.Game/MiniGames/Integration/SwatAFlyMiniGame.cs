// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.MiniGames
{
    using System;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;
    using global::Pal3.Game.MiniGames;

    public sealed class SwatAFlyMiniGame : IDisposable, ICommandExecutor<MiniGameStartSwatAFlyCommand>
    {
        private readonly MiniGameHost _host;

        internal SwatAFlyMiniGame(MiniGameHost host)
        {
            _host = host;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Execute(MiniGameStartSwatAFlyCommand command) => FlySession.Open(_host.Runtime);

        public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
    }
}
#endif
