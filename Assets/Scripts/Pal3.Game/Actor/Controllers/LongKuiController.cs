// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor.Controllers
{
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Engine.Core.Implementation;

    public sealed class LongKuiController : GameEntityScript,
        ICommandExecutor<LongKuiSwitchModeCommand>
    {
        private ActorBase _actor;
        private ActorActionController _actionController;

        private int _currentMode = 0;

        protected override void OnEnableGameEntity()
        {
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        protected override void OnDisableGameEntity()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Init(ActorBase actor, ActorActionController actionController)
        {
            _actor = actor;
            _actionController = actionController;
        }

        public int GetCurrentMode()
        {
            return _currentMode;
        }

        public void Execute(LongKuiSwitchModeCommand command)
        {
            _currentMode = command.Mode == 0 ? 0 : 1;

#if PAL3
            _actor.ChangeName(command.Mode == 0 ?
                ActorConstants.LongKuiBlueModeActorName :
                ActorConstants.LongKuiRedModeActorName);
#elif PAL3A
            // The released PAL3A handler still changes actor 4 between these legacy models.
            _actor.ChangeName(command.Mode == 0 ? "105" : "106");
#endif

            if (_actor.IsActive)
            {
                _actionController.PerformAction(_actor.GetIdleAction(), overwrite: true);
            }
        }
    }
}
