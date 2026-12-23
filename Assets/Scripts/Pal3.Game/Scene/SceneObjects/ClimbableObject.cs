// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Actor.Controllers;
    using Common;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using Rendering.Material;
    using Rendering.Renderer;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.Climbable)]
    public sealed class ClimbableObject : SceneObject
    {
        private const float MAX_INTERACTION_DISTANCE = 5f;

        private readonly PlayerGamePlayManager _playerGamePlayManager;

#if PAL3A
        private float _modelRadiusSquared;

        // M01/2 chains are vertical strips in model space. Several lean in both
        // axes, so their top can be more than two tiles from the object's origin.
        private bool IsDengyunChain => SceneInfo.Is("m01", "2") && GetGameEntity().Transform.Up.y > .001f;

        private Vector3 ChainPosition(float height, float clearance)
        {
            ITransform model = GetGameEntity().Transform;
            Vector3 origin = model.Position + model.Forward * clearance;
            Vector3 axis = model.Up;
            return origin + axis * ((height - origin.y) / axis.y);
        }
#endif

        private Vector3 IndicatorPosition(float height)
        {
#if PAL3A
            if (IsDengyunChain)
                return ChainPosition(height, .15f);
#endif
            ITransform model = GetGameEntity().Transform;
            return new Vector3(model.Position.x, height, model.Position.z) + model.Forward * .7f;
        }

        private const string INTERACTION_INDICATOR_MODEL_FILE_NAME = "g02.cvd";

        private CvdModelRenderer _upperInteractionIndicatorRenderer;
        private CvdModelRenderer _lowerInteractionIndicatorRenderer;

        private IGameEntity _upperInteractionIndicatorGameEntity;
        private IGameEntity _lowerInteractionIndicatorGameEntity;

        public ClimbableObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            _playerGamePlayManager = ServiceLocator.Instance.Get<PlayerGamePlayManager>();
        }

        // M05/2 includes two ladder models with no script and no endpoints.
        // Times is also zero on the usable ladder, so it cannot distinguish them.
        internal static bool HasClimbAction(in ScnObjectInfo info) =>
            info.ScriptId != ScriptConstants.InvalidScriptId ||
            info.Parameters[0] != 0 || info.Parameters[1] != 0 ||
            info.Parameters[2] != 0 || info.Parameters[3] != 0;

        public override bool IsDirectlyInteractable(float distance)
        {
            return IsActivated && HasClimbAction(ObjectInfo) && distance < MAX_INTERACTION_DISTANCE;
        }

#if PAL3A
        internal bool IsInInteractionRange(Vector3 player, Vector3 forward)
        {
            Vector3 origin = GetGameEntity().Transform.Position;
            Vector3 offset = origin - player;
            offset.y = 0f;
            return offset.sqrMagnitude - _modelRadiusSquared < MAX_INTERACTION_DISTANCE * MAX_INTERACTION_DISTANCE &&
                SavingPointInteractionRules.IsInView(player, origin, forward);
        }
#endif

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IGameEntity Activate(GameResourceProvider resourceProvider,
            Color tintColor)
        {
            if (IsActivated) return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            if (!HasClimbAction(ObjectInfo))
                return sceneObjectGameEntity;

#if PAL3A
            // Native Space tests the ground distance to the object origin minus
            // the squared model radius. Measure the POL before adding the arrows.
            Vector3 extents = GetMeshBounds().extents;
            _modelRadiusSquared = extents.x * extents.x + extents.z * extents.z;
#endif
            Bounds bounds = GetRendererBounds();
            Vector3 upperPosition = IndicatorPosition(bounds.max.y);
            Vector3 lowerPosition = IndicatorPosition(bounds.min.y + 1f);

            IMaterialManager materialManager = resourceProvider.GetMaterialManager();

            string indicatorModelPath = FileConstants.GetGameObjectModelFileVirtualPath(INTERACTION_INDICATOR_MODEL_FILE_NAME);
            CvdFile indicatorCvdFile = resourceProvider.GetGameResourceFile<CvdFile>(indicatorModelPath);
            ITextureResourceProvider textureProvider = resourceProvider.CreateTextureResourceProvider(
                CoreUtility.GetDirectoryName(indicatorModelPath, CpkConstants.DirectorySeparatorChar));

            // Upper indicator
            {
                _upperInteractionIndicatorGameEntity = GameEntityFactory.Create("Climbable_Interaction_Indicator_Upper",
                    sceneObjectGameEntity, worldPositionStays: false);
                _upperInteractionIndicatorGameEntity.Transform.LocalScale = new Vector3(1f, -1f, 1f);
                _upperInteractionIndicatorGameEntity.Transform.Position = upperPosition;
                _upperInteractionIndicatorRenderer = _upperInteractionIndicatorGameEntity.AddComponent<CvdModelRenderer>();
                _upperInteractionIndicatorRenderer.Init(indicatorCvdFile,
                    textureProvider,
                    materialManager,
                    tintColor);
                _upperInteractionIndicatorRenderer.DisableShadows();
                _upperInteractionIndicatorRenderer.LoopAnimation();
            }

            // Lower indicator
            {
                _lowerInteractionIndicatorGameEntity = GameEntityFactory.Create("Climbable_Interaction_Indicator_Lower",
                    sceneObjectGameEntity, worldPositionStays: false);
                _lowerInteractionIndicatorGameEntity.Transform.LocalScale = new Vector3(1f, 1f, 1f);
                _lowerInteractionIndicatorGameEntity.Transform.Position = lowerPosition;
                _lowerInteractionIndicatorRenderer = _lowerInteractionIndicatorGameEntity.AddComponent<CvdModelRenderer>();
                _lowerInteractionIndicatorRenderer.Init(indicatorCvdFile,
                    textureProvider,
                    materialManager,
                    tintColor);
                _lowerInteractionIndicatorRenderer.DisableShadows();
                _lowerInteractionIndicatorRenderer.LoopAnimation();
            }

            return sceneObjectGameEntity;
        }

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (ObjectInfo.ScriptId != ScriptConstants.InvalidScriptId)
            {
                yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
                yield break;
            }

            // We should not execute further if interaction is initially
            // triggered by another object.
            if (!HasClimbAction(ObjectInfo) || ctx.InitObjectId != ObjectInfo.Id)
            {
                yield break;
            }

            Vector2Int fromTilePosition = new (ObjectInfo.Parameters[0], ObjectInfo.Parameters[1]);
            Vector2Int toTilePosition = new (ObjectInfo.Parameters[2], ObjectInfo.Parameters[3]);
            bool crossLayer = ObjectInfo.Parameters[4] == 1;

            ActorMovementController actorMovementController = ctx.PlayerActorGameEntity.GetComponent<ActorMovementController>();
            IGameEntity climbableGameEntity = GetGameEntity();

            Vector3 climbableObjectPosition = climbableGameEntity.Transform.Position;
            Vector3 climbableObjectFacing = new GameBoxVector3(0f, ObjectInfo.GameBoxYRotation, 0f)
                .ToUnityQuaternion() * Vector3.forward;

            Tilemap tileMap = ctx.CurrentScene.GetTilemap();

            int upperLayer, lowerLayer;

            if (crossLayer)
            {
                upperLayer = 1;
                lowerLayer = 0;
            }
            else
            {
                int playerCurrentLayer = actorMovementController.GetCurrentLayerIndex();
                upperLayer = playerCurrentLayer;
                lowerLayer = playerCurrentLayer;
            }

            Vector3 fromPosition = tileMap.GetWorldPosition(fromTilePosition, lowerLayer);
            Vector3 toPosition = tileMap.GetWorldPosition(toTilePosition, upperLayer);

            Vector3 upperStandingPosition, lowerStandingPosition;
            if (fromPosition.y > toPosition.y)
            {
                upperStandingPosition = fromPosition;
                lowerStandingPosition = toPosition;
            }
            else
            {
                upperStandingPosition = toPosition;
                lowerStandingPosition = fromPosition;
            }

            Vector3 upperPosition = -climbableObjectFacing.normalized * 1f + climbableObjectPosition;
            Vector3 lowerPosition = climbableObjectFacing.normalized * 1f + climbableObjectPosition;
            upperPosition.y = upperStandingPosition.y;
            lowerPosition.y = lowerStandingPosition.y;

            bool followIncline = false;
#if PAL3A
            followIncline = IsDengyunChain && (ObjectInfo.GameBoxXRotation != 0 || ObjectInfo.GameBoxZRotation != 0);
            if (followIncline)
            {
                lowerPosition = ChainPosition(lowerStandingPosition.y, 1f);
                upperPosition = ChainPosition(upperStandingPosition.y, 1f);
            }
#endif
            Vector3 playerActorPosition = actorMovementController.GetWorldPosition();
            bool climbUp = MathF.Abs(playerActorPosition.y - lowerPosition.y) <
                              MathF.Abs(playerActorPosition.y - upperPosition.y);

            float climbableHeight = upperPosition.y - lowerPosition.y;

            yield return _playerGamePlayManager.PlayerActorMoveToClimbableObjectAndClimbAsync(climbableGameEntity,
                climbUp,
                false,
                climbableHeight,
                lowerPosition,
                lowerStandingPosition,
                upperPosition,
                upperStandingPosition,
                lowerLayer,
                upperLayer,
                allowCameraOrbit: true,
                followIncline: followIncline);
        }

        public override void Deactivate()
        {
            if (_upperInteractionIndicatorRenderer != null)
            {
                _upperInteractionIndicatorRenderer.Dispose();
                _upperInteractionIndicatorRenderer.Destroy();
                _upperInteractionIndicatorRenderer = null;
            }

            if (_lowerInteractionIndicatorRenderer != null)
            {
                _lowerInteractionIndicatorRenderer.Dispose();
                _lowerInteractionIndicatorRenderer.Destroy();
                _lowerInteractionIndicatorRenderer = null;
            }

            if (_upperInteractionIndicatorGameEntity != null)
            {
                _upperInteractionIndicatorGameEntity.Destroy();
                _upperInteractionIndicatorGameEntity = null;
            }

            if (_lowerInteractionIndicatorGameEntity != null)
            {
                _lowerInteractionIndicatorGameEntity.Destroy();
                _lowerInteractionIndicatorGameEntity = null;
            }

            base.Deactivate();
        }
    }
}