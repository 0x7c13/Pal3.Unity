// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Command.Extensions;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.WaterSurfaceRoadBlocker)]
    public sealed class WaterSurfaceRoadBlockerObject : SceneObject
    {
        private const float WATER_ANIMATION_DURATION = 4f;

        private readonly SceneManager _sceneManager;
        private (Tilemap Map, FloorType Floor)? _barrier;

        public WaterSurfaceRoadBlockerObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            _sceneManager = ServiceLocator.Instance.Get<SceneManager>();
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            if (Patch.SubmergedFloor is { } floor)
            {
                var map = _sceneManager.GetCurrentScene().GetTilemap();
                map.MarkFloorTypeAsObstacle(floor, true);
                _barrier = (map, floor);
            }

            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            // Type 31 never spends Times (even M01/1 #22 keeps its one use).
            if (!IsActivated || ObjectInfo.Times == 0 || ctx.CurrentScene == null ||
                !ReferenceEquals(ctx.CurrentScene, _sceneManager.GetCurrentScene()))
                yield break;

            IGameEntity waterSurfaceGameEntity = GetGameEntity();
            Vector3 finalPosition = waterSurfaceGameEntity.Transform.Position;
            finalPosition.y = ((float)ObjectInfo.Parameters[0]).ToUnityYPosition();

            // The one-use drain switch is spent. Remember the open passage
            // even if the room unloads before the water finishes receding.
            Pal3.Instance.Execute(new SceneSaveGlobalObjectActivationStateCommand(
                SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id, false));
            PlaySfx("wc007");

            try
            {
                yield return waterSurfaceGameEntity.Transform.MoveAsync(finalPosition,
                    WATER_ANIMATION_DURATION,
                    AnimationCurveType.Sine);
            }
            finally
            {
                // Replacing the parent switch can dispose this child mid-drain.
                // Release M09's soil tiles in the live room as well as on load.
                if (IsActivated && ReferenceEquals(waterSurfaceGameEntity, GetGameEntity()) &&
                    ReferenceEquals(ctx.CurrentScene, _sceneManager.GetCurrentScene()))
                    ctx.CurrentScene.SetNativeMechanismActivation(this, false);
            }
        }

        public override void Deactivate()
        {
            if (_barrier is { } barrier)
            {
                barrier.Map.MarkFloorTypeAsObstacle(barrier.Floor, false);
                _barrier = null;
            }
            base.Deactivate();
        }
    }
}

#endif
