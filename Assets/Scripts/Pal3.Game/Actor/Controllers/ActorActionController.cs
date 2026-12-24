// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor.Controllers
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using Camera;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Mov;
    using Core.DataReader.Msh;
    using Core.DataReader.Mtl;
    using Core.DataReader.Mv3;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using GamePlay;
    using Script.Waiter;
    using State;
    using UnityEngine;
    using UnityEngine.UI;

    public abstract class ActorActionController : GameEntityScript,
        ICommandExecutor<ActorStopActionAndStandCommand>,
        ICommandExecutor<ActorEnablePlayerControlCommand>,
        ICommandExecutor<ActorShowEmojiCommand>,
        ICommandExecutor<ActorFadeInCommand>,
        ICommandExecutor<ActorFadeOutCommand>,
        ICommandExecutor<ActorLoadActionCommand>,
        ICommandExecutor<ActorChangeTextureCommand>,
        ICommandExecutor<ActorChangeColliderSettingCommand>,
#if PAL3A
        ICommandExecutor<ActorShowEmoji2Command>,
        ICommandExecutor<ActorChangeTransparencyCommand>,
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
        private float _actionTimeScale = 1f;
        private float? _pendingActionTimeScale;
        private bool _fieldMonsterOwnsWalk;
        private bool _isFieldMonsterWalkPaused;
        private bool _startingScriptOwnedAction;
        private (string Name, int Loops)? _pendingPose;
        private WaitUntilCanceled _currentActionWaiter;

        internal bool IsPerformingScriptAction
        {
            get; private set;
        }

        public int CurrentActionLoopCount
        {
            get; private set;
        }

        public float CurrentActionTimeScale => _actionTimeScale;

        // Releasing a scene pose changes the default, but an explicit
        // ActorAutoStand command still controls subsequent gestures.
        internal bool DefaultAutoStand
        {
            get; set;
        }

        private bool? _autoStandOverride;

        protected bool AutoStand
        {
            get => _autoStandOverride ?? DefaultAutoStand;
            set => _autoStandOverride = value;
        }

#if PAL3
        internal void SetOwnedActionTimeScale(WaitUntilCanceled owner, float scale)
        {
            if (owner == null || !ReferenceEquals(_currentActionWaiter, owner))
                return;
            _actionTimeScale = scale;
            ApplyAnimationTimeScale(scale);
        }
#elif PAL3A
        internal bool NativeActionIsWaiting => _currentActionWaiter?.ShouldWait() == true;
#endif

        private bool _hasColliderAndRigidBody;
        private float _opacity = 1f;
        private (string Path, ITexture2D Texture, bool HasAlphaChannel) _textureOverride;
        private WaitUntilCanceled _fadeWaiter;
        private WaitUntilCanceled _emojiWaiter;
        private Image _emoji;
        private ActorEmojiType _emojiType;
        private Coroutine _emojiRoutine;
        private Rigidbody _rigidbody;

        internal bool AllowsActorOverlap
        {
            get; private set;
        }

        protected float Opacity => _opacity;

        internal virtual bool HasVisiblePose => _opacity > 0 && !string.IsNullOrEmpty(_currentAction);

        private CapsuleCollider _collider;
        private readonly HashSet<ActorActionController> _teamCollisionPartners = new();

        internal Func<IEnumerable<IGameEntity>> GetSceneActors
        {
            get; set;
        }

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
            if (ownCollider == null || partnerCollider == null || _teamCollisionPartners.Contains(partner))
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
            UpdateActorCollision(partner);
        }

        private void RestoreTeamCollisions()
        {
            // RestoreTeamCollision removes both ends. Snapshot just the occupied
            // entries without allocating a list for every actor on scene exit.
            var partners = new ActorActionController[_teamCollisionPartners.Count];
            _teamCollisionPartners.CopyTo(partners);
            foreach (var partner in partners)
                RestoreTeamCollision(partner);
        }

        private void UpdateActorCollision(ActorActionController partner)
        {
            CapsuleCollider own = GetCollider();
            CapsuleCollider other = partner.GetCollider();
            if (own != null && other != null)
                Physics.IgnoreCollision(own, other, AllowsActorOverlap || partner.AllowsActorOverlap ||
                    _teamCollisionPartners.Contains(partner));
        }

        private void RefreshActorCollisions()
        {
            if (GetSceneActors == null)
                return;

            foreach (IGameEntity entity in GetSceneActors())
            {
                var partner = entity.GetComponent<ActorActionController>();
                if (partner != null && partner != this && (AllowsActorOverlap || partner.AllowsActorOverlap ||
                        PhysicsIgnoreMightHaveChanged(partner)))
                    UpdateActorCollision(partner);
            }
        }

        private bool PhysicsIgnoreMightHaveChanged(ActorActionController partner) =>
            GetCollider() is { } own && partner.GetCollider() is { } other && Physics.GetIgnoreCollision(own, other);

        private void SetOpacity(float opacity)
        {
            _opacity = Mathf.Clamp01(opacity);
            ApplyModelOpacity(_opacity);
            if (_shadowSpriteRenderer != null)
                _shadowSpriteRenderer.color = new Color(0f, 0f, 0f, 0.6f * _opacity);
        }

        protected abstract void ApplyModelOpacity(float opacity);

        protected abstract void ApplyModelTexture(string texturePath, ITexture2D texture, bool hasAlphaChannel);

        protected virtual void ApplyAnimationTimeScale(float timeScale)
        {
        }

        protected void ApplyPendingActionTimeScale()
        {
            float timeScale = _pendingActionTimeScale ?? 1f;
            _actionTimeScale = float.IsFinite(timeScale) && timeScale >= 0f ? timeScale : 1f;
            ApplyAnimationTimeScale(_actionTimeScale);
        }

        internal void PerformActionWithTimeScale(string actionName, float timeScale, bool overwrite = false)
        {
            _pendingActionTimeScale = timeScale;
            try
            {
                PerformAction(actionName, overwrite);
            }
            finally
            {
                _pendingActionTimeScale = null;
            }
        }

        protected void ApplyTextureOverride()
        {
            if (_textureOverride.Texture != null)
                ApplyModelTexture(_textureOverride.Path, _textureOverride.Texture, _textureOverride.HasAlphaChannel);
        }

        public void Execute(ActorChangeTextureCommand command)
        {
            if (_actor.Id != command.ActorId || string.IsNullOrEmpty(command.TextureName))
                return;

            string textureName = Path.HasExtension(command.TextureName) ? command.TextureName : command.TextureName + ".tga";
            var textures = _resourceProvider.CreateTextureResourceProvider(FileConstants.GetActorFolderVirtualPath(_actor.Name));
            string texturePath = textures.GetTexturePath(textureName);
            if (!_resourceProvider.FileExists(texturePath) && !_resourceProvider.FileExists(Path.ChangeExtension(texturePath, ".dds")))
                return;

            ITexture2D texture = textures.GetTexture(textureName, out bool hasAlphaChannel);
            if (texture == null)
                return;

            // Keep the original resource path when a role switches models or rebuilds its renderer.
            _textureOverride = (texturePath, texture, hasAlphaChannel);
            ApplyTextureOverride();
        }

        private IEnumerator FadeActorAsync(float from, float to, WaitUntilCanceled waiter)
        {
            const float duration = 5f;
            float time = 0f;
            while (time < duration && waiter.ShouldWait())
            {
                if (GameTimeProvider.Instance.IsPaused)
                {
                    yield return null;
                    continue;
                }

                float progress = time / duration;
                float eased = (1f - Mathf.Cos(Mathf.PI * progress)) * 0.5f;
                SetOpacity(Mathf.Lerp(from, to, eased));
                yield return null;
                time += GameTimeProvider.Instance.DeltaTime;
            }

            if (waiter.ShouldWait())
            {
                SetOpacity(to);
                waiter.CancelWait();
            }

            if (ReferenceEquals(_fadeWaiter, waiter))
                _fadeWaiter = null;
        }

        private void StartActorFade(float from, float to)
        {
            _fadeWaiter?.CancelWait();
            _fadeWaiter = new WaitUntilCanceled();
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_fadeWaiter));
            StartCoroutine(FadeActorAsync(from, to, _fadeWaiter));
        }

        public void Execute(ActorFadeInCommand command)
        {
            if (command.ActorId == _actor.Id)
                StartActorFade(0f, 1f);
        }

        public void Execute(ActorFadeOutCommand command)
        {
            if (command.ActorId == _actor.Id)
                StartActorFade(1f, 0f);
        }

        public void Execute(ActorChangeColliderSettingCommand command)
        {
            if (command.ActorId != _actor.Id)
                return;
            AllowsActorOverlap = command.DisableCollider != 0;
            RefreshActorCollisions();
        }

#if PAL3A
        public void Execute(ActorChangeTransparencyCommand command)
        {
            if (command.ActorId != _actor.Id || !float.IsFinite(command.Alpha))
                return;
            _fadeWaiter?.CancelWait();
            SetOpacity(command.Alpha);
        }
#endif

        public void PerformAction(ActorActionType actorActionType,
            bool overwrite = false,
            int loopCount = -1,
            WaitUntilCanceled waiter = null)
        {
            string actionName = ActorConstants.ActionToNameMap[actorActionType];
#if PAL3
            // A save can restore red Long Kui after leader binding. Model 106 lacks
            // c04 and c07. Use the normal player form only when that action is needed.
            if (actorActionType is ActorActionType.Jump or ActorActionType.Skill &&
                _actor.Id == (int)PlayerActorId.LongKui && _actor.Name == ActorConstants.LongKuiRedModeActorName &&
                !_actor.HasAction(actionName) && ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId() == _actor.Id)
            {
                Pal3.Instance.Execute(new LongKuiSwitchModeCommand(0));
            }
#endif
            PerformAction(actionName, overwrite, loopCount, waiter);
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
            _pendingPose = null;
            _fieldMonsterOwnsWalk = false;
            _isFieldMonsterWalkPaused = false;
            IsPerformingScriptAction = _startingScriptOwnedAction;
            _currentActionWaiter = waiter;
            _currentAction = actionName.ToLower();
            ApplyPendingActionTimeScale();
            Scene.ScenePlaneFog.ApplyToModel(GameEntity);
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

        internal bool CanFieldMonsterControlAction()
        {
            // A scripted idle can yield to patrol, but it still replaces a scene pose.
            if (_currentActionWaiter?.ShouldWait() == true ||
                (IsPerformingScriptAction && !IsCurrentActionIdleAction()))
                return false;

            if (string.IsNullOrEmpty(_currentAction))
                return true;

            if (CurrentActionLoopCount == -2)
                return false;

            if (CurrentActionLoopCount > 0)
                return _currentActionWaiter != null && IsCurrentActionIdleAction();

            return true;
        }

        internal void AdoptFieldMonsterWalkIfWalking()
        {
            if (CanFieldMonsterControlAction() && !_isFieldMonsterWalkPaused &&
                string.Equals(_currentAction, _actor.GetMovementAction(MovementMode.Walk), StringComparison.OrdinalIgnoreCase))
            {
                _fieldMonsterOwnsWalk = true;
            }
        }

        internal void StartFieldMonsterWalk()
        {
            if (!CanFieldMonsterControlAction())
                return;

            string walking = _actor.GetMovementAction(MovementMode.Walk);
            if (string.Equals(_currentAction, walking, StringComparison.OrdinalIgnoreCase) &&
                !_isFieldMonsterWalkPaused)
            {
                _fieldMonsterOwnsWalk = true;
                ApplyPendingActionTimeScale();
                return;
            }

            PerformAction(walking, overwrite: _isFieldMonsterWalkPaused);
            _fieldMonsterOwnsWalk = string.Equals(_currentAction, walking, StringComparison.OrdinalIgnoreCase);
        }

        internal void PauseFieldMonsterWalk()
        {
            if (_fieldMonsterOwnsWalk)
            {
                _isFieldMonsterWalkPaused = true;
                PauseAnimation();
            }
        }

        internal void StopFieldMonsterWalk(bool preservePlayback = false)
        {
            if (!_fieldMonsterOwnsWalk)
                return;

            _fieldMonsterOwnsWalk = false;
            _isFieldMonsterWalkPaused = false;
            if (!preservePlayback)
                PerformAction(_actor.GetIdleAction());
        }

        internal void RestoreFieldMonsterWalkAfterBattle(bool hasScriptedPath)
        {
            if (!_fieldMonsterOwnsWalk)
                return;

            // A pending script can finish pathfinding during battle and request the same paused walk.
            if (hasScriptedPath)
                PerformActionWithTimeScale(_currentAction, _actionTimeScale, overwrite: true);
            else
                StopFieldMonsterWalk();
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
            _fieldMonsterOwnsWalk = false;
            _isFieldMonsterWalkPaused = false;
            IsPerformingScriptAction = false;
            _currentActionWaiter = null;
            _currentAction = string.Empty;
            _actionTimeScale = 1f;
            CurrentActionLoopCount = 0;
        }

        internal void DeActivate(bool preserveScriptLoop = false)
        {
            // M19 alternates two actors without ending their scripted loops.
            // Keep only the action name, never the renderer or a script waiter.
            if (!preserveScriptLoop)
                ClearPendingPose();
            else if (IsPerformingScriptAction && CurrentActionLoopCount == -1)
                _pendingPose = (_currentAction, -1);

            DisposeCurrentAction();
            ClearEmoji();
            _fadeWaiter?.CancelWait();
            _fadeWaiter = null;
            _opacity = 1f;

            if (_shadow != null)
            {
                _shadow.Destroy();
                _shadow = null;
            }

            // A script can show this actor again before Unity processes deferred destruction.
            if (_teamCollisionPartners.Count > 0)
                RestoreTeamCollisions();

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
            if (_actor.Id == (int)PlayerActorId.HuaYing)
                return;
#elif PAL3A
            switch (_actor.Id)
            {
                case (int)PlayerActorId.TaoZi:
                case (int)FengYaSongActorId.Feng:
                case (int)FengYaSongActorId.Ya:
                case (int)FengYaSongActorId.Song:
                    return;
            }
#endif

            // Disable shadow for some actions
            if (actionType.HasValue && ActorConstants.ActionWithoutShadow.Contains(actionType.Value))
            {
                if (!_shadow.IsNullOrDisposed())
                    _shadowSpriteRenderer.enabled = false;
            }
            else
            {
                if (_shadow.IsNullOrDisposed())
                    RenderShadow();
                else
                    _shadowSpriteRenderer.enabled = true;
            }
        }

        internal static Vector3 ResolveColliderCenter(Bounds meshBounds, ActorBase actor)
        {
            // Combat NPC pursuit and ambush geometry operate around Transform.Position.
            // Keep their horizontal capsule centered on that origin so asymmetric meshes
            // (such as PAL3 343 火云狐 with a long trailing tail) do not place the capsule
            // behind the actor where front-body pursuit contact cannot intersect the player.
            if (actor is GameActor { Info: { Type: ActorType.CombatNpc } })
                return new Vector3(0f, meshBounds.center.y, 0f);

            return meshBounds.center;
        }

        private void SetupCollider()
        {
            if (_collider == null)
            {
                _collider = GameEntity.AddComponent<CapsuleCollider>();
                _collider.enabled = false;
            }

            bool colliderWasEnabled = _collider.enabled;
            _collider.enabled = true;
            if (!colliderWasEnabled)
                RefreshActorCollisions();
            Bounds bounds = GetMeshBounds();
            _collider.center = ResolveColliderCenter(bounds, _actor);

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

        protected void SetShadowHeightOffset(float height)
        {
            if (!_shadow.IsNullOrDisposed())
                _shadow.Transform.LocalPosition = new Vector3(0f, .07f + height, 0f);
        }

        private void RenderShadow()
        {
            _shadow = GameEntityFactory.Create("Shadow",
                GameEntity, worldPositionStays: false);
            ITransform shadowTransform = _shadow.Transform;
            shadowTransform.LocalRotation = Quaternion.Euler(90f, 0f, 0f);
            shadowTransform.LocalScale = new Vector3(1.4f, 1.4f, 1f);
            SetShadowHeightOffset(0f);

            _shadowSpriteRenderer = _shadow.AddComponent<SpriteRenderer>();
            _shadowSpriteRenderer.sprite = _resourceProvider.GetShadowSprite().NativeObject as Sprite;
            _shadowSpriteRenderer.color = new Color(0f, 0f, 0f, 0.6f * _opacity);
        }

        protected virtual Vector3 GetEmojiAnchor() => new(0f, GetActorHeight(), 0f);

        private void ClearEmoji()
        {
            if (_emojiRoutine != null)
                StopCoroutine(_emojiRoutine);
            _emojiRoutine = null;
            _emojiWaiter?.CancelWait();
            _emojiWaiter = null;
            // Include a destroyed Unity image that still owns an event subscription.
            if (!ReferenceEquals(_emoji, null))
                Canvas.preWillRenderCanvases -= PositionEmoji;
            if (_emoji != null)
            {
                _emoji.gameObject.SetActive(false);
                Destroy(_emoji.gameObject);
            }
            _emoji = null;
        }

        private void ShowEmoji(ActorEmojiType emojiType, bool waitForAnimation)
        {
            if (!_actor.IsActive || !ActorEmojiConstants.TextureInfo.ContainsKey(emojiType))
                return;

            ClearEmoji();
            _emojiRoutine = StartCoroutine(ShowEmojiAnimationAsync(emojiType, waitForAnimation));
        }

        private void PositionEmoji()
        {
            var camera = ServiceLocator.Instance.Get<CameraManager>();
            Vector3 head = transform.TransformPoint(GetEmojiAnchor());
#if PAL3A
            head.y += 1f.ToUnityDistance();
#endif
            if (_emojiType == ActorEmojiType.Sweat)
                head.y -= 20f.ToUnityDistance();

            // UIEmote::ComputePos aligns the bottom centre of a fixed-size frame to the head.
            _emoji.enabled = camera.TryProjectToScreen(head, out Vector2 point);
            if (!_emoji.enabled)
                return;

            Rect screen = camera.SceneOverlay.rect;
            _emoji.rectTransform.sizeDelta = _emoji.sprite.rect.size * Mathf.Min(screen.width / 800f, screen.height / 600f);
            _emoji.rectTransform.anchoredPosition = point;
        }

        private IEnumerator ShowEmojiAnimationAsync(ActorEmojiType emojiType, bool waitForAnimation)
        {
            ISprite[] sprites = _resourceProvider.GetEmojiSprites(emojiType);
            var overlay = ServiceLocator.Instance.Get<CameraManager>().SceneOverlay;
            var image = new GameObject($"Emoji_{emojiType}", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.rectTransform.SetParent(overlay, false);
            image.rectTransform.SetAsFirstSibling();
            image.rectTransform.anchorMin = image.rectTransform.anchorMax = Vector2.zero;
            image.rectTransform.pivot = new Vector2(.5f, 0f);
            image.raycastTarget = false;
            _emoji = image;
            _emojiType = emojiType;
            Canvas.preWillRenderCanvases += PositionEmoji;

            if (waitForAnimation)
            {
                _emojiWaiter = new WaitUntilCanceled();
                Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_emojiWaiter));
            }

#if PAL3
            string emojiSfx = ActorEmojiConstants.EmojiSfxInfo[emojiType];
            if (!string.IsNullOrEmpty(emojiSfx))
            {
                Pal3.Instance.Execute(new PlaySfxCommand(emojiSfx, 1));
            }
#endif

            object frame = CoroutineYieldInstruction.WaitForGameSeconds(1f / EMOJI_ANIMATION_FPS);
            for (int loop = 0; loop < ActorEmojiConstants.AnimationLoopCountInfo[emojiType]; loop++)
            {
                foreach (ISprite sprite in sprites)
                {
                    image.sprite = (Sprite)sprite.NativeObject;
                    yield return frame;
                }
            }

            if (ReferenceEquals(_emoji, image))
            {
                _emojiRoutine = null;
                ClearEmoji();
            }
        }

        public void Execute(ActorLoadActionCommand command)
        {
            if (command.ActorId != _actor.Id || !_actor.HasAction(command.ActionName))
                return;

            try
            {
                string action = _actor.GetActionFilePath(command.ActionName);
                if (_actor.AnimationType == ActorAnimationType.Vertex)
                    _resourceProvider.GetGameResourceFile<Mv3File>(action);
                else
                {
                    _resourceProvider.GetGameResourceFile<MshFile>(_actor.GetMeshFilePath(command.ActionName));
                    _resourceProvider.GetGameResourceFile<MtlFile>(_actor.GetMaterialFilePath(command.ActionName));
                    _resourceProvider.GetGameResourceFile<MovFile>(action);
                }
            }
            catch (Exception exception)
            {
                EngineLogger.LogWarning($"Unable to preload actor {_actor.Id} action {command.ActionName}: {exception.Message}");
            }
        }

        public void Execute(ActorPerformActionCommand command)
        {
            if (command.ActorId != _actor.Id || command.LoopCount == 0)
                return;

            if (!_actor.IsActive)
            {
                // Q01/1015 prepares the hero's loop before replacing the stand-in.
                // No hidden role renders or owns an action waiter.
                _pendingPose = _actor is GameActor { Info: { Type: ActorType.MainActor } } && command.LoopCount is -1 or -2
                    ? (command.ActionName, command.LoopCount) : null;
                return;
            }

            WaitUntilCanceled waiter = null;
            if (command.LoopCount is > 0 or -2)
            {
                waiter = new WaitUntilCanceled();
                Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(waiter));
            }
            PerformScriptAction(command.ActionName, command.LoopCount, waiter);
        }

        internal void ClearPendingPose() => _pendingPose = null;

        internal bool TryRestorePendingPose()
        {
            if (_pendingPose is not { } pose)
                return false;

            ClearPendingPose();
            if (!_actor.HasAction(pose.Name))
                return false;

            PerformScriptAction(pose.Name, pose.Loops, null);
            return !string.IsNullOrEmpty(_currentAction);
        }

        private void PerformScriptAction(string name, int loops, WaitUntilCanceled waiter)
        {
            _startingScriptOwnedAction = true;
            try
            {
                PerformAction(name, true, loops, waiter);
            }
            finally
            {
                _startingScriptOwnedAction = false;
            }
        }

#if PAL3A
        public void Execute(ActorPerformAttackCommand command)
        {
            if (_actor.Id != command.ActorId || !_actor.IsMainActor() || command.LoopCount == 0 ||
                !ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)command.ActorId))
                return;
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

        protected void FinishAction()
        {
            // A finite script action replaces the scene pose. Playing a paused
            // NPC animation during ordinary interaction does not.
            if (IsPerformingScriptAction && CurrentActionLoopCount > 0 && !DefaultAutoStand &&
                _actor is GameActor { Info: { InitBehaviour: ActorBehaviourType.Hold } })
                GameEntity.GetComponent<ActorController>()?.ReleaseScenePose();

            if (AutoStand)
                ReturnToLoopingIdle();
        }

        protected void ReturnToLoopingIdle()
        {
            // The idle itself may be a finite or hold action. Only an existing
            // infinite loop can reuse the same animation without restarting.
            PerformAction(_actor.GetIdleAction(), overwrite: CurrentActionLoopCount != -1);
        }

        public void Execute(ActorStopActionAndStandCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;
            ClearPendingPose();
            if (_actor.IsActive)
                ReturnToLoopingIdle();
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
            {
                rigidbody.isKinematic = _isKinematic;
                // A contact deferred during a long cutscene needs a fresh physics
                // update. Sleeping bodies do not receive OnCollisionStay.
                if (!_isKinematic && rigidbody.IsSleeping())
                    rigidbody.WakeUp();
            }
        }

        public void Execute(ActorShowEmojiCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;
            ShowEmoji((ActorEmojiType)command.EmojiId, waitForAnimation: true);
        }

#if PAL3A
        public void Execute(ActorShowEmoji2Command command)
        {
            if (_actor.Id != command.ActorId)
                return;
            ShowEmoji((ActorEmojiType)command.EmojiId, waitForAnimation: false);
        }
#endif
    }
}
