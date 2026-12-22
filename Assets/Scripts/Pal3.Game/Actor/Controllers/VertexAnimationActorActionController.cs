// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor.Controllers
{
    using System;
    using System.IO;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Cpk;
    using Core.DataReader.Mv3;
    using Core.DataReader.Pol;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Logging;
    using Rendering.Material;
    using Rendering.Renderer;
    using Script.Waiter;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;

    public sealed class VertexAnimationActorActionController : ActorActionController,
        ICommandExecutor<ActorAutoStandCommand>,
        ICommandExecutor<ActorStopActionCommand>
    {
        public event EventHandler<string> AnimationEventTriggered
        {
            add => _mv3ModelRenderer.AnimationEventTriggered += value;
            remove
            {
                // Sibling components can unsubscribe after this renderer has been disposed.
                if (_mv3ModelRenderer != null)
                    _mv3ModelRenderer.AnimationEventTriggered -= value;
            }
        }

        private GameResourceProvider _resourceProvider;
        private IMaterialManager _materialManager;
        private ActorBase _actor;
        private Color? _tintColor;

        // Auto perform idle action when the current action is finished.
        private bool _autoStand;
        private bool _canPerformHoldAnimation;

        private Mv3ModelRenderer _mv3ModelRenderer;

        internal Mv3ModelRenderer SampledModel => _mv3ModelRenderer;

        private WaitUntilCanceled _animationLoopPointWaiter;

        private Bounds _rendererBounds;
        private Bounds _meshBounds;

        private bool _isHoldAnimationStarted = false;

#if PAL3
        internal void SetWalkingOffset(float height)
        {
            _mv3ModelRenderer?.SetWalkingOffset(height);
            SetShadowHeightOffset(height);
        }

        private VertexAnimationActorActionController _skillCompanion;
        private int _presentationSuppressions;
        private WaitUntilCanceled _completedActionWaiter;

        internal override bool HasVisiblePose => _presentationSuppressions == 0 && base.HasVisiblePose;

        // Replacing an action also releases its waiter. Only the final animation
        // loop authorizes a mechanism to consume its use.
        internal bool DidFinishAction(WaitUntilCanceled waiter) =>
            waiter != null && ReferenceEquals(waiter, _completedActionWaiter);
#endif

        protected override void OnEnableGameEntity()
        {
            base.OnEnableGameEntity();
            _mv3ModelRenderer = GameEntity.AddComponent<Mv3ModelRenderer>();
            _mv3ModelRenderer.AnimationLoopPointReached += AnimationLoopPointReached;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        protected override void OnDisableGameEntity()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);

            DeActivate();

            if (_mv3ModelRenderer != null)
            {
                _mv3ModelRenderer.AnimationLoopPointReached -= AnimationLoopPointReached;
                _mv3ModelRenderer.Destroy();
                _mv3ModelRenderer = null;
            }

            base.OnDisableGameEntity();
        }

        public void Init(GameResourceProvider resourceProvider,
            ActorBase actor,
            bool hasColliderAndRigidBody,
            bool isDropShadowEnabled,
            bool autoStand,
            bool canPerformHoldAnimation,
            Color? tintColor = default)
        {
            base.Init(resourceProvider, actor, hasColliderAndRigidBody, isDropShadowEnabled);

            _resourceProvider = resourceProvider;
            _actor = actor;
            _autoStand = autoStand;
            _canPerformHoldAnimation = canPerformHoldAnimation;
            _tintColor = tintColor;

            _materialManager = resourceProvider.GetMaterialManager();
        }

        // A scene script may be waiting for a finite action to finish.
        internal void RefreshWeapon()
        {
            string action = GetCurrentAction();
            if (_actor.IsActive && CurrentActionLoopCount == -1 &&
                ActorConstants.NameToActionMap.TryGetValue(action.ToLowerInvariant(), out ActorActionType type) &&
                ActorConstants.ActionNameToWeaponArmTypeMap[type] != WeaponArmType.None)
                PerformAction(action, overwrite: true);
        }

        public override void PerformAction(string actionName,
            bool overwrite = false,
            int loopCount = -1,
            WaitUntilCanceled waiter = null)
        {
            bool isNewActionSameAsCurrent =
                string.Equals(GetCurrentAction(), actionName, StringComparison.OrdinalIgnoreCase);

            bool shouldPlayHoldAnimation = !_isHoldAnimationStarted &&
                                           isNewActionSameAsCurrent &&
                                           loopCount == 1 &&
                                           _canPerformHoldAnimation;

            // Skip if the action is the same as current and not overwrite or hold animation.
            if (isNewActionSameAsCurrent && !overwrite && !shouldPlayHoldAnimation)
            {
                ApplyPendingActionTimeScale();
                return;
            }

            if (shouldPlayHoldAnimation)
            {
                _isHoldAnimationStarted = true;
            }

            if (!_actor.HasAction(actionName))
            {
                EngineLogger.LogError($"Action {actionName} not found for actor {_actor.Name}");
                _animationLoopPointWaiter?.CancelWait();
                waiter?.CancelWait();
                return;
            }

            Mv3File mv3File;
            ITextureResourceProvider textureProvider;
            try
            {
                string mv3FilePath = _actor.GetActionFilePath(actionName);
                mv3File = _resourceProvider.GetGameResourceFile<Mv3File>(mv3FilePath);
                textureProvider = _resourceProvider.CreateTextureResourceProvider(
                    CoreUtility.GetDirectoryName(mv3FilePath, CpkConstants.DirectorySeparatorChar));
            }
            catch (Exception ex)
            {
                EngineLogger.LogException(ex);
                _animationLoopPointWaiter?.CancelWait();
                waiter?.CancelWait();
                return;
            }

            DisposeCurrentAction();

            _animationLoopPointWaiter = waiter;

            ActorActionType? actionType = ActorConstants.NameToActionMap.ContainsKey(actionName.ToLower()) ?
                ActorConstants.NameToActionMap[actionName.ToLower()] : null;

            if (actionType.HasValue &&
                mv3File.TagNodes is { Length: > 0 } &&
                _actor.GetWeaponPresentation() is ({ } weaponName, var weaponTexture) &&
                ActorConstants.ActionNameToWeaponArmTypeMap[actionType.Value] != WeaponArmType.None)
            {
                string weaponPath = FileConstants.GetWeaponModelFileVirtualPath(weaponName);
                PolFile polFile = _resourceProvider.FileExists(weaponPath)
                    ? _resourceProvider.GetGameResourceFile<PolFile>(weaponPath)
                    : null;
                string directory = CoreUtility.GetDirectoryName(weaponPath, CpkConstants.DirectorySeparatorChar);
                if (weaponTexture != null && !_resourceProvider.FileExists(directory + CpkConstants.DirectorySeparatorChar + weaponTexture) &&
                    !_resourceProvider.FileExists(directory + CpkConstants.DirectorySeparatorChar + Path.ChangeExtension(weaponTexture, ".dds")))
                    weaponTexture = null;
                ITextureResourceProvider weaponTextureProvider = _resourceProvider.CreateTextureResourceProvider(
                    directory, textureOverride: weaponTexture);
                var sockets = (_actor as GameActor)?.GetSceneWeaponSockets(actionType.Value) ?? (Left: true, Right: true);
                _mv3ModelRenderer.Init(mv3File,
                    _materialManager,
                    textureProvider,
                    _tintColor,
                    polFile,
                    weaponTextureProvider,
                    attachLeft: sockets.Left,
                    attachRight: sockets.Right);
            }
            else
            {
                _mv3ModelRenderer.Init(mv3File,
                    _materialManager,
                    textureProvider,
                    _tintColor);
            }

            ApplyTextureOverride();
            _mv3ModelRenderer.StartAnimation(loopCount);

            _rendererBounds = _mv3ModelRenderer.GetRendererBounds();
            _meshBounds = _mv3ModelRenderer.GetMeshBounds();

            ApplyModelOpacity(Opacity);
            base.PerformAction(actionName, overwrite, loopCount, waiter);
#if PAL3
            SuppressSkillCompanion(actionType);
#endif
        }

        protected override void ApplyModelOpacity(float opacity)
        {
#if PAL3
            if (_presentationSuppressions > 0)
                opacity = 0f;
#endif
            _mv3ModelRenderer?.SetOpacity(opacity);
        }

#if PAL3
        private void SuppressSkillCompanion(ActorActionType? actionType)
        {
            // Native Role::ShowAct hides the independent Hua Ying while model
            // 104's skill animation supplies its own Hua Ying mesh.
            if (_actor.Name != "104" || actionType != ActorActionType.Skill || GetSceneActors == null)
                return;
            foreach (IGameEntity entity in GetSceneActors())
            {
                if (entity.IsNullOrDisposed() ||
                    entity.GetComponent<ActorController>()?.GetActor().Id != (int)PlayerActorId.HuaYing)
                    continue;
                _skillCompanion = entity.GetComponent<VertexAnimationActorActionController>();
                if (_skillCompanion != null)
                {
                    _skillCompanion._presentationSuppressions++;
                    _skillCompanion.ApplyModelOpacity(_skillCompanion.Opacity);
                }
                break;
            }
        }

        private void RestoreSkillCompanion()
        {
            if (_skillCompanion == null)
                return;
            _skillCompanion._presentationSuppressions--;
            _skillCompanion.ApplyModelOpacity(_skillCompanion.Opacity);
            _skillCompanion = null;
        }
#endif

        protected override void ApplyAnimationTimeScale(float timeScale) => _mv3ModelRenderer?.SetAnimationTimeScale(timeScale);

        public override void PauseAnimation()
        {
            if (_mv3ModelRenderer != null)
            {
                _mv3ModelRenderer.PauseAnimation();
            }
        }

        protected override UnityEngine.Vector3 GetEmojiAnchor()
        {
            if (_mv3ModelRenderer == null || !_mv3ModelRenderer.IsInitialized)
                return base.GetEmojiAnchor();
#if PAL3A
            if (_mv3ModelRenderer.GetTagPosition("tag_headpos") is { } head)
                return head;
#endif
            // Role::GetHeadPos uses the action box height. A floating model
            // such as B16 starts above its origin, so keep the anchor at its top.
            Bounds bounds = _mv3ModelRenderer.NativeBounds;
            float height = bounds.size.y;
            // Standing poses such as Nangong's C01 can start a fraction of a unit off the floor.
            if (bounds.min.y >= 1f.ToUnityDistance())
                height = Math.Max(height, GetMeshBounds().max.y);
            return new UnityEngine.Vector3(0f, height, 0f);
        }

        public override float GetActorHeight()
        {
            if (_mv3ModelRenderer == null || !_mv3ModelRenderer.IsInitialized)
            {
                return _meshBounds.size.y;
            }

            return _mv3ModelRenderer.GetMeshBounds().size.y;
        }

        public override Bounds GetRendererBounds()
        {
            return (_mv3ModelRenderer == null || !_mv3ModelRenderer.IsInitialized) ? _rendererBounds :
                _mv3ModelRenderer.GetRendererBounds();
        }

        public override Bounds GetMeshBounds()
        {
            return (_mv3ModelRenderer == null || !_mv3ModelRenderer.IsInitialized) ? _meshBounds :
                _mv3ModelRenderer.GetMeshBounds();
        }

        private void AnimationLoopPointReached(object mv3ModelRenderer, int loopCount)
        {
            if (loopCount is not (0 or -2))
                return;

            // A hold point releases the script waiter but keeps the current pose.
            bool completed = loopCount == 0 || !_mv3ModelRenderer.IsActionInHoldState();
#if PAL3
            if (loopCount == 0)
                _completedActionWaiter = _animationLoopPointWaiter;
            if (completed)
                RestoreSkillCompanion();
#endif
            _animationLoopPointWaiter?.CancelWait();
            if (completed && _autoStand && _mv3ModelRenderer.IsInitialized)
                ReturnToLoopingIdle();
        }

        internal override void DisposeCurrentAction()
        {
#if PAL3
            RestoreSkillCompanion();
#endif
            _animationLoopPointWaiter?.CancelWait();
            if (_mv3ModelRenderer != null)
            {
                _mv3ModelRenderer.Dispose();
            }
            base.DisposeCurrentAction();
        }

        internal override void DeActivate()
        {
            DisposeCurrentAction();
            base.DeActivate();
        }

        public void Execute(ActorAutoStandCommand command)
        {
            if (command.ActorId == _actor.Id)
                _autoStand = (command.AutoStand == 1);
        }

        public void Execute(ActorStopActionCommand command)
        {
            if (command.ActorId != _actor.Id ||
                _mv3ModelRenderer == null ||
                !_mv3ModelRenderer.IsInitialized)
                return;

            if (_mv3ModelRenderer.IsActionInHoldState())
            {
                _animationLoopPointWaiter?.CancelWait();
                _animationLoopPointWaiter = new WaitUntilCanceled();
                Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(_animationLoopPointWaiter));
                _mv3ModelRenderer.ResumeAction();
            }
            else
            {
                _animationLoopPointWaiter?.CancelWait();
                ReturnToLoopingIdle();
            }
        }

        protected override void ApplyModelTexture(string texturePath, ITexture2D texture, bool hasAlphaChannel) =>
            _mv3ModelRenderer?.ChangeTexture(texturePath, texture, hasAlphaChannel);
    }
}
