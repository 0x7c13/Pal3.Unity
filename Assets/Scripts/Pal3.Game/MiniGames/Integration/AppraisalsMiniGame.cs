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
    using Script;
    using global::Pal3.Game.MiniGames;

    public sealed class AppraisalsMiniGame : IDisposable, ICommandExecutor<MiniGameStartAppraisalsCommand>
    {
        private const ushort ResultVariable = 0xFFFD;
        internal const ushort StartedVariable = 0xFFFC;
        private readonly MiniGameHost _host;
        private readonly IUserVariableStore<ushort, int> _variables;

        internal AppraisalsMiniGame(MiniGameHost host, IUserVariableStore<ushort, int> variables)
        {
            _host = host;
            _variables = variables;
            if (host != null)
            {
                host.Runtime.Context.AppraisalStarted = () => variables.Set(StartedVariable, 1);
                host.Runtime.Context.AppraisalResult = result => variables.Set(ResultVariable, result);
            }
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public bool GetResult() => _variables.Get(ResultVariable) == 1;

        public void Execute(MiniGameStartAppraisalsCommand command)
        {
            if (_variables.Get(StartedVariable) == 0 && _variables.Get(ResultVariable) == 0)
            {
                AppraisalSession.Open(_host.Runtime);
                _host.Progress?.UnlockMiniGame(State.TitleMiniGame.Appraisal);
            }
        }

        public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);

    }
}
#endif
