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
        private const float MOVEMENT_ANIMATION_DURATION = 3f;
#if PAL3
        private const float CountdownSeconds = 4f;
        private bool _descending;
        private float _elapsed;

        internal static int SelectScript(int upper, int lower, bool landedFromJump) =>
            landedFromJump ? lower : upper;

        private int Destination(bool landedFromJump) =>
            SelectScript(ObjectInfo.Parameters[0], ObjectInfo.Parameters[1], landedFromJump);

        internal bool TryAdvanceCountdown(float deltaTime)
        {
            if (!_isCountdownPending || _isInteractionInProgress || !IsActivated)
                return false;
            _elapsed += deltaTime;
            if (_elapsed < CountdownSeconds)
                return false;
            _isCountdownPending = false;
            ServiceLocator.GetExisting<InformationManager>()?.ClearContextNote(this);
            _isInteractionInProgress = true;
            return true;
        }

        internal bool TryBeginDescent()
        {
            if (!IsActivated || _isInteractionInProgress || Destination(true) == ScriptConstants.InvalidScriptId)
                return false;

            CancelCountdown();
            _cancellationTokenSource = new CancellationTokenSource();
            _descending = true;
            _isInteractionInProgress = true;
            return true;
        }
#elif PAL3A
        private const float CountdownSeconds = 3f;
#endif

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

#if PAL3A
            _platformController.OnPlayerActorEntered += OnPlayerActorEntered;
            _platformController.OnPlayerActorExited += OnPlayerActorExited;
#endif

            return sceneObjectGameEntity;
        }

#if PAL3A
        private void OnPlayerActorEntered(object sender, IGameEntity playerActorGameEntity) => EnterPlatform();

        private void OnPlayerActorExited(object sender, IGameEntity playerActorGameEntity) => CancelCountdown();
#endif

        internal void EnterPlatform()
        {
            if (_isInteractionInProgress || _isCountdownPending)
                return;

            var information = ServiceLocator.GetExisting<InformationManager>();
            #if PAL3
            bool canAscend = Destination(false) != ScriptConstants.InvalidScriptId;
            bool canDescend = Destination(true) != ScriptConstants.InvalidScriptId;
            if (!canAscend && !canDescend)
                return;

            information?.ShowContextNote(this, !canAscend ? "在莲台上原地跳跃可降至下层。" :
                canDescend ? "站立四秒上升，原地跳跃下降。" : "站立四秒后，莲台将带你上升。");
            if (!canAscend)
                return;
            _descending = false;
            _elapsed = 0;
            #elif PAL3A
            information?.ShowContextNote(this, "等待三秒后，会开始传送哦。");
            #endif
            _isCountdownPending = true;
            _cancellationTokenSource.Cancel();
            _cancellationTokenSource = new CancellationTokenSource();
#if PAL3A
            Pal3.Instance.StartCoroutine(CountDownForInteractionAsync(_cancellationTokenSource.Token));
#endif
        }

        internal void CancelCountdown()
        {
            if (_isInteractionInProgress) return;
            _isCountdownPending = false;
            ServiceLocator.GetExisting<InformationManager>()?.ClearContextNote(this);
            _cancellationTokenSource.Cancel();
        }

#if PAL3A
        private IEnumerator CountDownForInteractionAsync(CancellationToken cancellationToken)
        {
            var scenes = ServiceLocator.Instance.Get<SceneManager>();
            var states = ServiceLocator.Instance.Get<GameStateManager>();
            float elapsed = 0f;
            while (elapsed < CountdownSeconds)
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
#endif

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            #if PAL3
            if (!_isInteractionInProgress)
                yield break;
            bool shouldGoUp = !_descending;
            int destination = Destination(_descending);
            #elif PAL3A
            bool shouldGoUp = ObjectInfo.Parameters[0] == 1;
            #endif

            IGameEntity portalEntity = GetGameEntity();
            CancellationToken lifetime = _cancellationTokenSource.Token;
            bool IsCurrent() => !lifetime.IsCancellationRequested && IsActivated && !portalEntity.IsNullOrDisposed();
            try
            {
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
                finalPosition.y += shouldGoUp ? 10f : -10f;

                using var motion = new PendingMotion(this);
                motion.TrackPassenger(ctx.PlayerActorGameEntity);
                using (BeginRideCameraOrbit(ctx))
                {
                    yield return portalEntity.Transform.MoveAsync(finalPosition,
                        MOVEMENT_ANIMATION_DURATION,
                        AnimationCurveType.Sine, lifetime);
                }

                yield return null;
                if (!IsCurrent())
                    yield break;

                motion.Commit();
#if PAL3
                Pal3.Instance.Execute(new ScriptExecuteCommand(destination));
#elif PAL3A
                ExecuteScriptIfAny();
#endif
            }
            finally
            {
                if (lifetime == _cancellationTokenSource.Token)
                    _isInteractionInProgress = false;
            }
        }

        public override void Deactivate()
        {
            CancelPendingMotion();
            _isCountdownPending = false;
            ServiceLocator.GetExisting<InformationManager>()?.ClearContextNote(this);
            if (!_cancellationTokenSource.IsCancellationRequested)
            {
                _cancellationTokenSource.Cancel();
            }

            _isInteractionInProgress = false;

            if (_platformController != null)
            {
#if PAL3A
                _platformController.OnPlayerActorEntered -= OnPlayerActorEntered;
                _platformController.OnPlayerActorExited -= OnPlayerActorExited;
#endif
                _platformController.Destroy();
                _platformController = null;
            }

            base.Deactivate();
        }
    }
}