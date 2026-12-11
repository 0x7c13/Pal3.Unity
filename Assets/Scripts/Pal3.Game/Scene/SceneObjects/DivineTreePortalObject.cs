// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using System.Threading;
    using Actor.Controllers;
    using Command;
    using Common;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Services;
    using State;
    using UI;
    using Engine.Extensions;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.DivineTreePortal)]
    public sealed class DivineTreePortalObject : SceneObject
    {
        private float MOVEMENT_ANIMATION_DURATION = 3f;

        private StandingPlatformController _platformController;
        private CancellationTokenSource _cancellationTokenSource = new ();
        private bool _isInteractionInProgress;
        private bool _isCountdownPending;

        public DivineTreePortalObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider,
            Color tintColor)
        {
            if (IsActivated) return GetGameEntity();

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            Bounds bounds = new()
            {
                center = new Vector3(0f, -1f, 0f),
                size = new Vector3(9f, 2f, 9f),
            };

            _platformController = sceneObjectGameEntity.AddComponent<StandingPlatformController>();
            _platformController.Init(bounds, ObjectInfo.LayerIndex);

            _platformController.OnPlayerActorEntered += OnPlayerActorEntered;
            _platformController.OnPlayerActorExited += OnPlayerActorExited;

            return sceneObjectGameEntity;
        }

        private void OnPlayerActorEntered(object sender, IGameEntity playerActorGameEntity)
        {
            if (_isInteractionInProgress || _isCountdownPending)
                return;

            _isCountdownPending = true;
            var information = ServiceLocator.GetExisting<InformationManager>();
            #if PAL3
            information?.ShowContextNote(this, "等待三秒后，根据当前人物，会向上或向下传送哦。");
            #elif PAL3A
            information?.ShowContextNote(this, "等待三秒后，会开始传送哦。");
            #endif
            _cancellationTokenSource.Cancel();
            _cancellationTokenSource = new CancellationTokenSource();
            Pal3.Instance.StartCoroutine(CountDownForInteractionAsync(_cancellationTokenSource.Token));
        }

        private void OnPlayerActorExited(object sender, IGameEntity playerActorGameEntity)
        {
            if (_isInteractionInProgress) return;
            _isCountdownPending = false;
            ServiceLocator.GetExisting<InformationManager>()?.ClearContextNote(this);
            _cancellationTokenSource.Cancel();
        }

        private IEnumerator CountDownForInteractionAsync(CancellationToken cancellationToken)
        {
            var scenes = ServiceLocator.Instance.Get<SceneManager>();
            var states = ServiceLocator.Instance.Get<GameStateManager>();
            float elapsed = 0f;
            while (elapsed < 3f)
            {
                yield return null;
                if (cancellationToken.IsCancellationRequested)
                    yield break;
                // Battle owns the frame while the field is suspended. A pending
                // lotus must remain cancellable instead of queuing a transport.
                if (!scenes.IsOverworldSuspendedForBattle && states.GetCurrentState() != GameState.Combat)
                    elapsed += GameTimeProvider.Instance.DeltaTime;
            }
            _isCountdownPending = false;
            ServiceLocator.GetExisting<InformationManager>()?.ClearContextNote(this);
            _isInteractionInProgress = true;
            RequestForInteraction();
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            #if PAL3
            int upperLevelScriptId = ObjectInfo.Parameters[0];
            int lowerLevelScriptId = ObjectInfo.Parameters[1];

            bool? shouldGoUp = null;

            if (upperLevelScriptId == ScriptConstants.InvalidScriptId)
            {
                shouldGoUp = false;
            }
            if (lowerLevelScriptId == ScriptConstants.InvalidScriptId)
            {
                shouldGoUp = true;
            }

            if (!shouldGoUp.HasValue)
            {
                shouldGoUp = (PlayerActorId) ctx.PlayerActorGameEntity.GetComponent<ActorController>().GetActor().Id is
                    PlayerActorId.JingTian or PlayerActorId.XueJian;
            }
            #elif PAL3A
            bool? shouldGoUp = ObjectInfo.Parameters[0] == 1;
            #endif

            IGameEntity portalEntity = GetGameEntity();
            CancellationToken lifetime = _cancellationTokenSource.Token;
            bool IsCurrent() => !lifetime.IsCancellationRequested && IsActivated && !portalEntity.IsNullOrDisposed();
            if (!IsCurrent())
                yield break;
            Vector3 platformPosition = _platformController.Transform.Position;
            Vector3 actorStandingPosition = new(
                platformPosition.x,
                _platformController.GetPlatformHeight(),
                platformPosition.z);

            ActorMovementController actorMovementController = ctx.PlayerActorGameEntity.GetComponent<ActorMovementController>();

            yield return actorMovementController.MoveDirectlyToAsync(actorStandingPosition, 0, true);

            if (!IsCurrent())
                yield break;
            Vector3 finalPosition = portalEntity.Transform.Position;
            finalPosition.y += shouldGoUp.Value ? 10f : -10f;

            yield return portalEntity.Transform.MoveAsync(finalPosition,
                MOVEMENT_ANIMATION_DURATION,
                AnimationCurveType.Sine, lifetime);

            yield return null;
            if (!IsCurrent())
                yield break;

            #if PAL3
            Pal3.Instance.Execute(new ScriptExecuteCommand(shouldGoUp.Value ? upperLevelScriptId : lowerLevelScriptId));
            #elif PAL3A
            ExecuteScriptIfAny();
            #endif

            _isInteractionInProgress = false;
        }

        public override void Deactivate()
        {
            _isCountdownPending = false;
            ServiceLocator.GetExisting<InformationManager>()?.ClearContextNote(this);
            if (!_cancellationTokenSource.IsCancellationRequested)
            {
                _cancellationTokenSource.Cancel();
            }

            _isInteractionInProgress = false;

            if (_platformController != null)
            {
                _platformController.OnPlayerActorEntered -= OnPlayerActorEntered;
                _platformController.OnPlayerActorExited -= OnPlayerActorExited;
                _platformController.Destroy();
                _platformController = null;
            }

            base.Deactivate();
        }
    }
}