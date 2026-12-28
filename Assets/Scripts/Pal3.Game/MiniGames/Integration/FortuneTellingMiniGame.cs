// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.MiniGames
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Script;
    using UnityEngine;
    using global::Pal3.Game.MiniGames;

    // The original two symbols return 1/2. Story ownership uses the same host as other games.
    public sealed partial class FortuneTellingMiniGame : IDisposable,
        ICommandExecutor<MiniGameStartFortuneTellingCommand>,
        ICommandExecutor<ScriptVarSetFortuneTellingResultCommand>, ICommandExecutor<ResetGameStateCommand>
    {
        private readonly MiniGameHost _host;
        private readonly IUserVariableStore<ushort, int> _variables;
        private MiniGameScreen _screen;
        private int _result;

        public bool IsOpen => _screen?.IsOpen == true;
        public int Result => _result;

        internal FortuneTellingMiniGame(MiniGameHost host, IUserVariableStore<ushort, int> variables)
        {
            _host = host;
            _variables = variables;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Execute(MiniGameStartFortuneTellingCommand command)
        {
            _result = 0;
            _host.Runtime.Open("请选择你的回应", screen => ShowChoices(screen, command));
        }

        public void Execute(ScriptVarSetFortuneTellingResultCommand command) => _variables.Set(command.Variable, _result);

        public void Execute(ResetGameStateCommand command)
        {
            _screen?.Dispose();
            _result = 0;
        }

        public void Dispose()
        {
            try
            {
                _screen?.Dispose();
            }
            finally { CommandExecutorRegistry<ICommand>.Instance.UnRegister(this); }
        }
    }
}
#endif
