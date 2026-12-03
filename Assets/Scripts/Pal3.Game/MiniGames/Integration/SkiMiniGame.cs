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

    public sealed class SkiMiniGame : IDisposable, ICommandExecutor<ResetGameStateCommand>, ICommandExecutor<MiniGameStartSkiCommand>, ICommandExecutor<MiniGameStartLegacySkiCommand>
    {
        private readonly MiniGameHost _host;
        private int _lastCallback;

        internal SkiMiniGame(MiniGameHost host)
        {
            _host = host;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Execute(MiniGameStartSkiCommand command)
        {
            _lastCallback = command.EndGameScriptId;
            SkiSession.Open(_host.Runtime, (uint)Math.Max(0, command.EndGameScriptId));
            _host.Progress?.UnlockMiniGame(State.TitleMiniGame.Ski);
        }

        internal void OpenCurrentView() => Execute(new MiniGameStartSkiCommand(_lastCallback));

        public void Execute(ResetGameStateCommand command) => _lastCallback = 0;

        public void Execute(MiniGameStartLegacySkiCommand command) => Execute(new MiniGameStartSkiCommand(command.EndGameScriptId));

        public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
    }
}
#endif
