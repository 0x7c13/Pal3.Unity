// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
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
    using UnityEngine.Scripting;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;

    [Preserve]
    internal sealed class GhostHuntProgress : MiniGameGhostProgress
    {

        internal bool IsValid() => LastWonLevel is >= -1 and <= 4;

        internal GhostHuntProgress Copy() => new() { LastWonLevel = LastWonLevel, PrizeClaimed = PrizeClaimed };
    }

    public sealed class GhostHuntingMiniGame : IDisposable,
        ICommandExecutor<MiniGameStartGhostHuntingCommand>, ICommandExecutor<ResetGameStateCommand>
    {
        private readonly MiniGameHost _host;
        private GhostHuntProgress _progress = new();

        internal GhostHuntingMiniGame(MiniGameHost host)
        {
            _host = host;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        internal GhostHuntProgress Capture() => _progress.Copy();

        internal static GhostHuntProgress ResolveProgress(GhostHuntProgress progress, bool taskCompleted)
        {
            var result = progress?.Copy() ?? new GhostHuntProgress();
            if (taskCompleted)
            {
                if (progress == null)
                    result.LastWonLevel = 4;
                result.PrizeClaimed = true;
            }
            return result;
        }

        internal void Restore(GhostHuntProgress progress, bool taskCompleted)
        {
            _progress = ResolveProgress(progress, taskCompleted);
        }

        public void Execute(ResetGameStateCommand command) => _progress = new GhostHuntProgress();

        public void Execute(MiniGameStartGhostHuntingCommand command)
        {
            _host.OpenNativeGhostFrame(() => _host.Runtime.Open("永安当捉鬼", screen =>
            {
                // Runtime.Opened must succeed before the native SceneLoad
                // boundary. Archive the old world before constructing y01.
                var fixedObjects = screen.Context.PrepareGhostNativeScene?.Invoke(screen);
                var round = screen.Own(new GhostHuntRound(screen, screen.Context.Economy, _progress,
                    startingLevel: _host.Progress?.GhostStartingLevel, nativeInitialFixedObjects: fixedObjects));
                _host.BindNativeGhostRound(screen, round);
            }));
        }

        public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
    }
}
#endif
