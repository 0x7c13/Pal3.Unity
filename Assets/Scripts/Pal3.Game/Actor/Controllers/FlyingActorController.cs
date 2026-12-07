// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor.Controllers
{
    using System;
    using System.Collections;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.Primitives;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using Script.Waiter;

    using Vector3 = UnityEngine.Vector3;

    public class FlyingActorController : TickableGameEntityScript,
        ICommandExecutor<FlyingActorFlyToCommand>
    {
        public const float DefaultFlySpeed = 7.5f;
        public const float MaxFlySpeed = 11f;

        private const float SCRIPT_FLY_SPEED = 144f / 20f;

        private IEnumerator _flight;

        private sealed class FlightWaiter : IScriptRunnerWaiter
        {
            private readonly FlyingActorController _owner;

            internal FlightWaiter(FlyingActorController owner) => _owner = owner;

            public bool ShouldWait(float deltaTime = 0) => _owner._flight != null;
        }

        private ActorBase _actor;
        private ActorController _actorController;
        private ActorActionController _actionController;

        protected override void OnEnableGameEntity()
        {
            // Register derived controllers' command interfaces as well as flight.
            CommandExecutorRegistry<ICommand>.Instance.Register((object)this);
        }

        protected override void OnDisableGameEntity()
        {
            CancelScriptFlight();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister((object)this);
        }

        public void Init(ActorBase actor, ActorController actorController, ActorActionController actionController)
        {
            _actor = actor;
            _actorController = actorController;
            _actionController = actionController;
        }

        public virtual void Execute(FlyingActorFlyToCommand command)
        {
            CancelScriptFlight();
            Vector3 targetPosition = new GameBoxVector3(
                command.GameBoxXPosition,
                command.GameBoxYPosition,
                command.GameBoxZPosition).ToUnityPosition();

            // The remake uses a synthetic position before the first authored placement.
            if (Vector3.Distance(Transform.Position, NpcInfoFactory.ActorInitPosition) < float.Epsilon)
            {
                Transform.Position = targetPosition;
                return;
            }

            float duration = Vector3.Distance(targetPosition, Transform.Position) / SCRIPT_FLY_SPEED;
            if (_actorController.IsActive)
                _actionController.PerformAction(_actor.GetMovementAction(MovementMode.Run));
            _flight = FlyToAsync(targetPosition, duration);
            StartCoroutine(_flight);
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(new FlightWaiter(this)));
        }

        protected void CancelScriptFlight()
        {
            if (_flight == null)
                return;
            StopCoroutine(_flight);
            _flight = null;
        }

        private IEnumerator FlyToAsync(Vector3 targetPosition, float duration)
        {
            Vector3 oldPosition = Transform.Position;

            // Facing towards target position, ignoring y
            if (new Vector3(targetPosition.x, oldPosition.y, targetPosition.z) != oldPosition)
                Transform.LookAt(new Vector3(targetPosition.x, oldPosition.y, targetPosition.z));

            float timePast = 0f;
            while (timePast < duration)
            {
                if (GameTimeProvider.Instance.IsPaused)
                {
                    yield return null;
                    continue;
                }

                Vector3 newPosition = oldPosition;
                newPosition += (timePast / duration) * (targetPosition - oldPosition);

                Transform.Position = newPosition;

                timePast += GameTimeProvider.Instance.DeltaTime;
                yield return null;
            }

            Transform.Position = targetPosition;
            if (_actorController.IsActive)
                _actionController.PerformAction(_actor.GetIdleAction());
            _flight = null;
        }
    }
}
