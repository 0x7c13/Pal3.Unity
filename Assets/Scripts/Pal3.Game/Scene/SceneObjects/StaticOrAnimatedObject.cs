// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using System.Threading;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Engine.Services;
    using Rendering.Renderer;
#if PAL3
    using State;
#endif

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.StaticOrAnimated)]
    public sealed partial class StaticOrAnimatedObject : SceneObject
    {
#if PAL3
        private bool _legacyStoryAnimationStarted;

        internal bool StoryAnimationStarted
        {
            get => UsesNativeType17 ? IsStoryAnimation && NativeType17Record.SubState == 1 : _legacyStoryAnimationStarted;
            set => _legacyStoryAnimationStarted = value;
        }

        internal void RestoreStoryAnimation(bool started)
        {
            if (UsesNativeType17)
                return;
            StoryAnimationStarted = started;
            if (IsActivated && IsStoryAnimation && GetCvdModelRenderer() is { } renderer)
                renderer.SetCurrentTime(started ? renderer.GetDefaultAnimationDuration() : 0f);
        }
#endif

        public StaticOrAnimatedObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated) return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

#if PAL3
            if (!UsesNativeType17 && IsStoryAnimation && StoryAnimationStarted)
            {
                CvdModelRenderer renderer = GetCvdModelRenderer();
                renderer.SetCurrentTime(renderer.GetDefaultAnimationDuration());
            }
#endif

            // Should block the player if Parameters[0] is 0
            if (!UsesNativeType17 && ObjectInfo.Parameters[0] == 0)
            {
                sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
            }

            if (UsesNativeType17)
            {
                SynchronizeNativeType17Collision();
                SynchronizeNativeType17Pose();
                return sceneObjectGameEntity;
            }
            sceneObjectGameEntity.AddComponent<StaticOrAnimatedObjectController>().Init(ObjectInfo.Parameters,
                () => ObjectInfo.GameBoxPosition.Y.ToUnityYPosition());
            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => !UsesNativeType17;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (UsesNativeType17)
            {
                EnqueueNativeType17Interaction(ctx);
                yield break;
            }
            if (IsActivated && ModelType == SceneObjectModelType.CvdModel)
            {
#if PAL3
                if (IsStoryAnimation)
                {
                    if (StoryAnimationStarted)
                        yield break;

                    StoryAnimationStarted = true;
                    ServiceLocator.Instance.Get<SceneStateManager>().MarkStoryAnimationStarted(SceneInfo, ObjectInfo.Id);
                }
#endif
                GetCvdModelRenderer().StartOneTimeAnimation(true);
            }

            yield break;
        }

#if PAL3
        private bool IsStoryAnimation => ModelType == SceneObjectModelType.CvdModel && ObjectInfo.Parameters[1] != 0;
#endif
    }

    internal sealed class StaticOrAnimatedObjectController : TickableGameEntityScript
    {
        private int[] _parameters;
        private float _initYPosition;
        private Func<float> _currentAnchorY;
        private CancellationTokenSource _animationCts;

        protected override void OnEnableGameEntity()
        {
        }

        protected override void OnDisableGameEntity()
        {
            if (_animationCts is {IsCancellationRequested: false})
            {
                _animationCts.Cancel();
            }
        }

        public void Init(int[] parameters, Func<float> currentAnchorY = null)
        {
            _parameters = parameters;

            _initYPosition = Transform.LocalPosition.y;
            _currentAnchorY = currentAnchorY;

            // Randomly play animation if Parameters[1] == 0 for Cvd modeled objects.
            if (_parameters[1] == 0)
            {
                if (GameEntity.GetComponent<CvdModelRenderer>() is {} cvdModelRenderer)
                {
                    _animationCts = new CancellationTokenSource();
                    StartCoroutine(PlayAnimationRandomlyAsync(cvdModelRenderer, _animationCts.Token));
                }
            }
        }

        // Play animation with random wait time.
        private IEnumerator PlayAnimationRandomlyAsync(CvdModelRenderer cvdModelRenderer,
            CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                yield return CoroutineYieldInstruction.WaitForGameSeconds(RandomGenerator.Range(0.5f, 3.5f));
                if (cancellationToken.IsCancellationRequested) yield break;
                yield return cvdModelRenderer.PlayOneTimeAnimationAsync(true);
            }
        }

        protected override void OnLateUpdateGameEntity(float deltaTime)
        {
            switch (_parameters[2])
            {
                // Parameters[2] describes animated object's default animation.
                // 0 means no animation.
                // 1 means the object is animated up and down (sine curve).
                // 2 means the object is animated with constant rotation.
                case 1:
                {
                    Vector3 currentPosition = Transform.LocalPosition;
                    // Info.pos uses scene coordinates. Keep this animation in
                    // the local frame so viewer/battle parent offsets remain
                    // independent of the mutable native savepos anchor.
                    Transform.LocalPosition = new Vector3(currentPosition.x,
                        (_currentAnchorY?.Invoke() ?? _initYPosition) +
                        MathF.Sin((float)GameTimeProvider.Instance.TimeSinceStartup) / 6f,
                        currentPosition.z);
                    break;
                }
                case 2:
                {
                    Transform.RotateAround(Transform.Position,
                        Transform.Up,
                        deltaTime * 80f);
                    break;
                }
            }
        }
    }
}
