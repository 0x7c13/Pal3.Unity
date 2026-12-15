// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;

    using Color = Core.Primitives.Color;

    [ScnSceneObject(SceneObjectType.SectorBridge)]
    public sealed class SectorBridgeObject : SceneObject
    {
        private StandingPlatformController _standingPlatformController;

        internal bool RuntimeNonBlocking => _standingPlatformController != null;

        private bool IsExtended => SavedAnimationCompleted() ?? ObjectInfo.SwitchState == 1;

        public SectorBridgeObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            if (IsExtended)
                FinishExtension();

            return sceneObjectGameEntity;
        }

        // In M15/2 the last one-use switch buys both #20 and #21.
        // Save both with the switch. The usual link traversal still plays
        // each animation in order, and disposal settles any unfinished span.
        internal System.IDisposable CommitLinkedExtension(GameScene scene)
        {
            var next = scene.GetSceneObject(ObjectInfo.LinkedObjectId) as SectorBridgeObject;
            CommitExtension();
            next?.CommitExtension();
            return new LinkedExtension(this, next);
        }

        private sealed class LinkedExtension : System.IDisposable
        {
            private readonly SectorBridgeObject _first;
            private readonly SectorBridgeObject _second;

            internal LinkedExtension(SectorBridgeObject first, SectorBridgeObject second)
            {
                _first = first;
                _second = second;
            }

            public void Dispose()
            {
                _first.FinishExtension();
                _second?.FinishExtension();
            }
        }

        private void CommitExtension()
        {
            if (IsExtended)
                return;
            if (ModelType == SceneObjectModelType.CvdModel)
                SaveCompletedAnimation();
            else
                FlipAndSaveSwitchState();
            RecordInteraction();
        }

        private void FinishExtension()
        {
            if (!IsActivated || _standingPlatformController != null || GetGameEntity().IsNullOrDisposed())
                return;
            if (ModelType == SceneObjectModelType.CvdModel)
            {
                var renderer = GetCvdModelRenderer();
                renderer.SetCurrentTime(renderer.GetDefaultAnimationDuration());
            }
            _standingPlatformController = GetGameEntity().AddComponent<StandingPlatformController>();
            _standingPlatformController.Init(GetMeshBounds(), ObjectInfo.LayerIndex);
            NotifyNativeMapChanged();
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx) => RunExclusiveInteraction(ExtendAsync());

        private IEnumerator ExtendAsync()
        {
            if (_standingPlatformController != null || ObjectInfo.Times == 0)
                yield break;

            var entity = GetGameEntity();
            PlaySfxIfAny();
            if (ModelType == SceneObjectModelType.CvdModel)
            {
                yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true);
                if (!IsActivated || !ReferenceEquals(entity, GetGameEntity()))
                    yield break;
            }

            CommitExtension();
            FinishExtension();
        }

        public override void Deactivate()
        {
            if (_standingPlatformController != null)
            {
                _standingPlatformController.Destroy();
                _standingPlatformController = null;
            }

            base.Deactivate();
        }
    }
}

#endif
