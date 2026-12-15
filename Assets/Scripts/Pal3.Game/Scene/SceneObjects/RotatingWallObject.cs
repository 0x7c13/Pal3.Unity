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
    using Core.DataReader.Cpk;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Core.Utilities;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Rendering.Renderer;

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.RotatingWall)]
    public sealed class RotatingWallObject : SceneObject
    {
        private SceneObjectMeshCollider _meshCollider;

        private IGameEntity _subObjectGameEntity;
        private SceneObjectMeshCollider _subObjectMeshCollider;

        public RotatingWallObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // Add mesh collider to block player
            _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
            _meshCollider.Init(new Vector3(-1f, 0f, 0f));

            // Add sub-component to the main object.
            if (ModelFileVirtualPath.EndsWith("1.pol"))
            {
                _subObjectGameEntity = GameEntityFactory.Create($"Object_{ObjectInfo.Id}_{ObjectInfo.Type}_SubObject",
                    sceneObjectGameEntity, worldPositionStays: false);

                string subObjectModelPath = ModelFileVirtualPath.Replace("1.pol", "2.pol");
                PolFile polFile = resourceProvider.GetGameResourceFile<PolFile>(subObjectModelPath);
                ITextureResourceProvider textureProvider = resourceProvider.CreateTextureResourceProvider(
                    CoreUtility.GetDirectoryName(subObjectModelPath, CpkConstants.DirectorySeparatorChar));
                PolyModelRenderer subObjectModelRenderer = _subObjectGameEntity.AddComponent<PolyModelRenderer>();
                subObjectModelRenderer.Render(polFile,
                    textureProvider,
                    resourceProvider.GetMaterialManager(),
                    isStaticObject: false,
                    tintColor);

                // Sub-object should block player as well, so let's add mesh collider to it
                _subObjectMeshCollider = _subObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
                _subObjectMeshCollider.Init(new Vector3(0f, 0f, -1f));
            }

            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx) => RunExclusiveInteraction(RotateWallAsync());

        private IEnumerator RotateWallAsync()
        {
            PlaySfxIfAny();

            using var motion = new PendingMotion(this);
            var entity = GetGameEntity();
            ITransform objectTransform = entity.Transform;
            float angle = ObjectInfo.GameBoxYRotation + ObjectInfo.GetParameterValue(1);
            var targetRotation = new GameBoxVector3(ObjectInfo.GameBoxXRotation, angle,
                ObjectInfo.GameBoxZRotation).ToUnityQuaternion();

            yield return objectTransform.RotateAsync(targetRotation, 2.2f, AnimationCurveType.Sine);

            if (!motion.IsCurrent)
                yield break;
            motion.Commit();
            SaveYRotation(angle);
            RecordInteraction();
        }

        public override void Deactivate()
        {
            if (_meshCollider != null)
            {
                _meshCollider.Destroy();
                _meshCollider = null;
            }

            if (_subObjectMeshCollider != null)
            {
                _subObjectMeshCollider.Destroy();
                _subObjectMeshCollider = null;
            }

            if (_subObjectGameEntity != null)
            {
                _subObjectGameEntity.Destroy();
                _subObjectGameEntity = null;
            }

            base.Deactivate();
        }
    }
}

#endif
