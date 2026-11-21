// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor.Controllers
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Renderer;
    using Engine.Services;
    using GamePlay;
    using Script.Waiter;
    using State;
    using UnityEngine;

    public abstract class ActorActionController : GameEntityScript,
        ICommandExecutor<ActorStopActionAndStandCommand>,
        ICommandExecutor<ActorEnablePlayerControlCommand>,
        ICommandExecutor<ActorShowEmojiCommand>,
        #if PAL3A
        ICommandExecutor<ActorShowEmoji2Command>,
        ICommandExecutor<ActorPerformAttackCommand>,
        #endif
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<ActorPerformActionCommand>
    {
        private const float EMOJI_ANIMATION_FPS = 5f;
        private const float ACTOR_COLLIDER_RADIUS_MIN = 0.5f;
        private const float ACTOR_COLLIDER_RADIUS_MAX = 1.5f;

        private GameResourceProvider _resourceProvider;
        private ActorBase _actor;

        private bool _isDropShadowEnabled;
        private IGameEntity _shadow;
        private SpriteRenderer _shadowSpriteRenderer;

        private string _currentAction = string.Empty;
        public int CurrentActionLoopCount { get; private set; }

        private bool _hasColliderAndRigidBody;
        private Rigidbody _rigidbody;
        private CapsuleCollider _collider;
        private readonly HashSet<ActorActionController> _teamCollisionPartners = new();

        // By default, all none-player actors are kinematic.
        // Also, the player actor is only non-kinematic during gameplay state.
        private bool _isKinematic = true;

        internal void Init(GameResourceProvider resourceProvider,
            ActorBase actor,
            bool hasColliderAndRigidBody,
            bool isDropShadowEnabled)
        {
            _resourceProvider = resourceProvider;
            _actor = actor;
            _hasColliderAndRigidBody = hasColliderAndRigidBody;
            _isDropShadowEnabled = isDropShadowEnabled;
        }

        public string GetCurrentAction()
        {
            return _currentAction;
        }

        public bool IsCurrentActionIdleAction()
        {
            return !string.IsNullOrEmpty(_currentAction) &&
                   string.Equals(_currentAction, _actor.GetIdleAction(), StringComparison.OrdinalIgnoreCase);
        }

        public Rigidbody GetRigidBody()
        {
            return _rigidbody != null && _rigidbody.detectCollisions ? _rigidbody : null;
        }

        public CapsuleCollider GetCollider()
        {
            return _collider != null && _collider.enabled ? _collider : null;
        }

        internal bool TryIgnoreTeamCollision(ActorActionController partner)
        {
            CapsuleCollider ownCollider = GetCollider();
            CapsuleCollider partnerCollider = partner.GetCollider();
            if (ownCollider == null || partnerCollider == null || Physics.GetIgnoreCollision(ownCollider, partnerCollider))
                return false;

            Physics.IgnoreCollision(ownCollider, partnerCollider);
            _teamCollisionPartners.Add(partner);
            partner._teamCollisionPartners.Add(this);
            return true;
        }

        internal void RestoreTeamCollision(ActorActionController partner)
        {
            if (!_teamCollisionPartners.Remove(partner))
                return;

            partner._teamCollisionPartners.Remove(this);
            CapsuleCollider ownCollider = GetCollider();
            CapsuleCollider partnerCollider = partner.GetCollider();
            if (ownCollider != null && partnerCollider != null)
                Physics.IgnoreCollision(ownCollider, partnerCollider, ignore: false);
        }

        public void PerformAction(ActorActionType actorActionType,
            bool overwrite = false,
            int loopCount = -1,
            WaitUntilCanceled waiter = null)
        {
            PerformAction(ActorConstants.ActionToNameMap[actorActionType], overwrite, loopCount, waiter);
        }

        /// <summary>
        /// Start playing the specified action.
        /// </summary>
        /// <param name="actionName">Name of the action to play.</param>
        /// <param name="overwrite">Whether to overwrite the current action.</param>
        /// <param name="loopCount">How many times to play the action. -1 for infinite loop. -2 for playing until the holding point.</param>
        /// <param name="waiter">Waiter to wait until the action is done.</param>
        public virtual void PerformAction(string actionName,
            bool overwrite = false,
            int loopCount = -1,
            WaitUntilCanceled waiter = null)
        {
            _currentAction = actionName.ToLower();
            CurrentActionLoopCount = loopCount;

            if (_isDropShadowEnabled)
            {
                SetupShadow(_currentAction);
            }

            if (_hasColliderAndRigidBody)
            {
                SetupCollider();
                SetupRigidBody();
            }
        }

        /// <summary>
        /// Perform one-time action and wait until it's done.
        /// </summary>
        public IEnumerator PerformActionAsync(string actionName)
        {
            WaitUntilCanceled waiter = new();
            PerformAction(actionName, overwrite: true, loopCount: 1, waiter);
            yield return CoroutineYieldInstruction.WaitUntil(() => !waiter.ShouldWait());
        }

        public abstract void PauseAnimation();

        public abstract float GetActorHeight();

        public abstract Bounds GetRendererBounds();

        public abstract Bounds GetMeshBounds();

        internal virtual void DisposeCurrentAction()
        {
            _currentAction = string.Empty;
            CurrentActionLoopCount = 0;
        }

        internal virtual void DeActivate()
        {
            DisposeCurrentAction();

            if (_shadow != null)
            {
                _shadow.Destroy();
                _shadow = null;
            }

            // A script can show this actor again before Unity processes deferred destruction.
            foreach (ActorActionController partner in new List<ActorActionController>(_teamCollisionPartners))
                RestoreTeamCollision(partner);

            if (_collider != null)
                _collider.enabled = false;

            if (_rigidbody != null)
            {
                if (!_rigidbody.isKinematic)
                {
                    _rigidbody.linearVelocity = Vector3.zero;
                    _rigidbody.angularVelocity = Vector3.zero;
                }

                _rigidbody.isKinematic = true;
                _rigidbody.detectCollisions = false;
            }
        }

        private void SetupShadow(string actionName)
        {
            ActorActionType? actionType = ActorConstants.NameToActionMap.ContainsKey(actionName.ToLower()) ?
                ActorConstants.NameToActionMap[actionName.ToLower()] : null;

            // Disable shadow for some of the actors.
            #if PAL3
            if (_actor.Id == (int) PlayerActorId.HuaYing) return;
            #elif PAL3A
            switch (_actor.Id)
            {
                case (int) PlayerActorId.TaoZi:
                case (int) FengYaSongActorId.Feng:
                case (int) FengYaSongActorId.Ya:
                case (int) FengYaSongActorId.Song:
                    return;
            }
            #endif

            // Disable shadow for some actions
            if (actionType.HasValue && ActorConstants.ActionWithoutShadow.Contains(actionType.Value))
            {
                if (!_shadow.IsNullOrDisposed()) _shadowSpriteRenderer.enabled = false;
            }
            else
            {
                if (_shadow.IsNullOrDisposed()) RenderShadow();
                else _shadowSpriteRenderer.enabled = true;
            }
        }

        private void SetupCollider()
        {
            if (_collider == null)
            {
                _collider = GameEntity.AddComponent<CapsuleCollider>();
            }

            _collider.enabled = true;
            Bounds bounds = GetMeshBounds();
            _collider.center = bounds.center;

            // Add a little bit of height to make sure the bottom point of the
            // collider is below the ground. This is to make sure actor can
            // interact with StandingPlatform correctly.
            _collider.height = bounds.size.y + 1f;

            if (_actor.IsMainActor())
            {
                // Unify the radius of the collider for main actor.
                // This is to make sure the main actor can always have
                // expected behavior when interacting with standing platform.
                _collider.radius = ACTOR_COLLIDER_RADIUS_MIN;
            }
            else
            {
                _collider.radius = MathF.Min(MathF.Max(
                        MathF.Sqrt(bounds.size.x * bounds.size.x + bounds.size.z * bounds.size.z) * 0.3f,
                        ACTOR_COLLIDER_RADIUS_MIN),
                    ACTOR_COLLIDER_RADIUS_MAX);
            }
        }

        private void SetupRigidBody()
        {
            if (_rigidbody == null)
            {
                _rigidbody = GameEntity.AddComponent<Rigidbody>();
                _rigidbody.useGravity = false;
                _rigidbody.constraints = RigidbodyConstraints.FreezePositionY |
                                         RigidbodyConstraints.FreezeRotation;
            }

            GameState currentGameState = ServiceLocator.Instance.Get<GameStateManager>().GetCurrentState();
            _rigidbody.isKinematic = currentGameState != GameState.Gameplay || _isKinematic;
            _rigidbody.detectCollisions = true;
        }

        private void RenderShadow()
        {
            _shadow = GameEntityFactory.Create("Shadow",
                GameEntity, worldPositionStays: false);
            ITransform shadowTransform = _shadow.Transform;
            shadowTransform.LocalRotation = Quaternion.Euler(90f, 0f, 0f);
            shadowTransform.LocalScale = new Vector3(1.4f, 1.4f, 1f);
            shadowTransform.LocalPosition = new Vector3(0f, 0.07f, 0f);

            _shadowSpriteRenderer = _shadow.AddComponent<SpriteRenderer>();
            _shadowSpriteRenderer.sprite = _resourceProvider.GetShadowSprite().NativeObject as Sprite;
            _shadowSpriteRenderer.color = new Color(0f, 0f, 0f, 0.6f);
        }

        private IEnumerator ShowEmojiAnimationAsync(ActorEmojiType emojiType)
        {
            if (!_actor.IsActive) yield break;

            // For some reason, there are 12 emoji types exist in the game script,
            // but only 11 sprite sheet in the data folder (PAL3A has 12 but PAL3 has 11).
            if (!Enum.IsDefined(typeof(ActorEmojiType), emojiType)) yield break;

            WaitUntilCanceled waiter = new();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(waiter));

            ISprite[] sprites = _resourceProvider.GetEmojiSprites(emojiType);

            IGameEntity emojiGameEntity = GameEntityFactory.Create($"Emoji_{emojiType.ToString()}",
                GameEntity, worldPositionStays: false);
            emojiGameEntity.Transform.LocalScale = new Vector3(1.5f, 1.5f, 1.5f);
            emojiGameEntity.Transform.LocalPosition = new Vector3(0f, GetActorHeight(), 0f);

            AnimatedBillboardRenderer billboardRenderer = emojiGameEntity.AddComponent<AnimatedBillboardRenderer>();
            billboardRenderer.Init(sprites, EMOJI_ANIMATION_FPS);

            #if PAL3
            string emojiSfx = ActorEmojiConstants.EmojiSfxInfo[emojiType];
            if (!string.IsNullOrEmpty(emojiSfx))
            {
                Pal3.Instance.Execute(new PlaySfxCommand(emojiSfx, 1));
            }
            #endif

            yield return billboardRenderer.PlayAnimationAsync(ActorEmojiConstants.AnimationLoopCountInfo[emojiType]);

            billboardRenderer.Destroy();
            emojiGameEntity.Destroy();
            waiter.CancelWait();
        }

        public void Execute(ActorPerformActionCommand command)
        {
            if (command.ActorId == _actor.Id)
            {
                if (!_actor.IsActive && !_actor.IsMainActor())
                {
                    EngineLogger.LogError("Failed to perform action " +
                                   $"since actor {command.ActorId} is inactive");
                    return;
                }

                // We can safely assume that when loop count > 0 or == -2 (1 time),
                // the requested action will be played for finite times, which means
                // it has to be triggered by the story script and we should wait for
                // the action sequence to complete before executing next command.
                WaitUntilCanceled waiter = null;
                if (command.LoopCount is > 0 or -2)
                {
                    waiter = new WaitUntilCanceled();
                    Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(waiter));
                }
                PerformAction(command.ActionName, true, command.LoopCount, waiter);
            }
        }

        #if PAL3A
        public void Execute(ActorPerformAttackCommand command)
        {
            if (_actor.Id != command.ActorId || !_actor.IsMainActor() || command.LoopCount == 0 ||
                !ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)command.ActorId)) return;
            int weaponType = ServiceLocator.Instance.Get<GameSystems.Team.PlayerProgressManager>().GetWeaponType(command.ActorId);
            string action = weaponType switch
            {
                1 or 3 or 5 or 7 or 8 => "z01",
                2 or 4 or 6 or 9 or 10 => "z02",
                _ => null
            };
            if (action != null && _actor.HasAction(action))
                Execute(new ActorPerformActionCommand(command.ActorId, action, command.LoopCount));
            else if (action != null)
                EngineLogger.LogWarning($"Attack action {action} is not available for actor {_actor.Id} ({_actor.Name})");
        }
        #endif

        public void Execute(ActorStopActionAndStandCommand command)
        {
            if (_actor.Id != command.ActorId) return;
            PerformAction(_actor.GetIdleAction());
        }

        public void Execute(ActorEnablePlayerControlCommand command)
        {
            _isKinematic = _actor.Id != command.ActorId;

            if (GetRigidBody() is { } rigidbody)
                rigidbody.isKinematic = _isKinematic;
        }

        public void Execute(GameStateChangedNotification command)
        {
            if (command.NewState != GameState.Gameplay)
            {
                _isKinematic = true;
            }
            else if (command.NewState == GameState.Gameplay)
            {
                int playerActorId = ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId();
                _isKinematic = _actor.Id != playerActorId;
            }

            if (GetRigidBody() is { } rigidbody)
                rigidbody.isKinematic = _isKinematic;
        }

        public void Execute(ActorShowEmojiCommand command)
        {
            if (_actor.Id != command.ActorId) return;
            StartCoroutine(ShowEmojiAnimationAsync((ActorEmojiType) command.EmojiId));
        }

        #if PAL3A
        public void Execute(ActorShowEmoji2Command command)
        {
            if (_actor.Id != command.ActorId) return;
            StartCoroutine(ShowEmojiAnimationAsync((ActorEmojiType) command.EmojiId));
        }
        #endif
    }
}
