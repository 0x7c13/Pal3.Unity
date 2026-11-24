// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Script
{
    using System;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;

    internal sealed partial class Pal3ALegacyCommandExecutor : IDisposable,
        ICommandExecutor<MiniGamePawnshopShowNoteCommand>,
        ICommandExecutor<MiniGameStartCaveExperienceCommand>,
        ICommandExecutor<MiniGameStartHideFightCommand>,
        ICommandExecutor<GameOpenLegacyFrameCommand>,
        ICommandExecutor<Command.Extensions.ResetGameStateCommand>,
        ICommandExecutor<LegacyNoOp101Command>,
        ICommandExecutor<LegacyNoOp103Command>,
        ICommandExecutor<LegacyNoOp104Command>,
        ICommandExecutor<LegacyNoOp105Command>,
        ICommandExecutor<LegacyNoOp106Command>,
        ICommandExecutor<LegacyNoOp107Command>,
        ICommandExecutor<LegacyNoOp108Command>,
        ICommandExecutor<LegacyNoOp120Command>,
        ICommandExecutor<LegacyNoOp121Command>,
        ICommandExecutor<LegacyNoOp122Command>,
        ICommandExecutor<LegacyNoOp123Command>,
        ICommandExecutor<LegacyNoOp127Command>,
        ICommandExecutor<LegacyNoOp129Command>
    {
        internal Pal3ALegacyCommandExecutor(Data.GameResourceProvider resources, Scene.SceneManager scenes,
            State.SceneStateManager sceneStates, Dev.MainMenu menu)
        {
            _resources = resources;
            _scenes = scenes;
            _sceneStates = sceneStates;
            _menu = menu;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);

        internal int LastUnavailableNativeState
        {
            get; private set;
        }

        private void RejectUnavailableState(int state)
        {
            LastUnavailableNativeState = state;
            Engine.Logging.EngineLogger.LogWarning($"PAL3A legacy state {state} has no implementation in the original executable; keeping the current view.");
        }

        public void Execute(MiniGameStartCaveExperienceCommand command) => RejectUnavailableState(5);

        public void Execute(MiniGameStartHideFightCommand command) => RejectUnavailableState(6);

        public void Execute(GameOpenLegacyFrameCommand command) => RejectUnavailableState(16);

        public void Execute(Command.Extensions.ResetGameStateCommand command)
        {
            LastUnavailableNativeState = 0;
            FlowerToggled = false;
        }

        public void Execute(MiniGamePawnshopShowNoteCommand command) => Pal3.Instance.Execute(new UIDisplayNoteCommand(command.Note));

        public void Execute(LegacyNoOp101Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp103Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp104Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp105Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp106Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp107Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp108Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp120Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp121Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp122Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp123Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp127Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }

        public void Execute(LegacyNoOp129Command command)
        {
            // Native handler 0x004b7d29 returns without changing state.
        }
    }
}
#endif
