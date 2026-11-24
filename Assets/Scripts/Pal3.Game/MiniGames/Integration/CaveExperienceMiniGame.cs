// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.GameSystems.MiniGames
{
    using System;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;

    public sealed class CaveExperienceMiniGame : IDisposable,
        ICommandExecutor<MiniGameStartCaveExperienceCommand>
    {
        public CaveExperienceMiniGame()
        {
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Execute(MiniGameStartCaveExperienceCommand command)
        {
            Engine.Services.ServiceLocator.Instance.Get<Special.SceneChallengeManager>().StartWolf();
        }
    }
}

#endif
