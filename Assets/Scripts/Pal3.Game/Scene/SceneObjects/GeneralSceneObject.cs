// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Renderer;

    using Color = Core.Primitives.Color;

    [ScnSceneObject(SceneObjectType.General)]
    public sealed class GeneralSceneObject : SceneObject
    {
        private SceneObjectMeshCollider _meshCollider;

        public GeneralSceneObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

#if PAL3
        internal bool UsesPaddedBarrier => Patch.IsDivineTreeFlower(ObjectInfo);
#endif

        internal UnityEngine.Vector2Int? NavigationOpening => Patch.NavigationOpening(ObjectInfo);

        internal bool UsesNavigationBarrier => ObjectInfo.Parameters[0] == 0 &&
            ModelType == SceneObjectModelType.PolModel && !Patch.UsesMeshCollider(ObjectInfo) &&
            !Patch.IgnoreSceneryBarrier(ObjectInfo);

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated) return GetGameEntity();

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // Don't cast shadow on the map entrance/exit indicator.
            // Those indicators are general objects which have Info.Parameters[0] set to 1
            if (ObjectInfo.Parameters[0] == 1)
            {
                foreach (StaticMeshRenderer meshRenderer in
                         sceneObjectGameEntity.GetComponentsInChildren<StaticMeshRenderer>())
                {
                    meshRenderer.DisableShadows();
                }
            }

            if (Patch.UsesMeshCollider(ObjectInfo))
            {
                _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
#if PAL3A
                if (Patch.MeshColliderOffset(ObjectInfo.Id) is { } offset)
                    _meshCollider.Init(offset);
#endif
            }

            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => false;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            yield break;
        }

        public override void Deactivate()
        {
            if (_meshCollider != null)
            {
                _meshCollider.Destroy();
                _meshCollider = null;
            }

            base.Deactivate();
        }
    }
}