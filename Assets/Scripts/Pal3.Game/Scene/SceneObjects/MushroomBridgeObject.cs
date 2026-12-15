// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Common;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using Quaternion = UnityEngine.Quaternion;
    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.MushroomBridge)]
    public sealed class MushroomBridgeObject : SceneObject
    {
        private const float ROTATION_DEGREES_PER_SECOND = 45f;

        private StandingPlatformController _platformController;
        private readonly Tilemap _tilemap;
        private bool _turned;
        private float _displayYaw;

        private Vector3 Pivot => _tilemap.GetWorldPosition(
            new Vector2Int(ObjectInfo.Parameters[0], ObjectInfo.Parameters[1]), ObjectInfo.LayerIndex);

        public MushroomBridgeObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            _tilemap = ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene().GetTilemap();
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            Bounds bounds = new()
            {
                center = new Vector3(0f, -0.5f, 0f),
                size = new Vector3(9f, 1f, 4f),
            };

            // Add a standing platform controller to make sure the player can walk on the bridge
            _platformController = sceneObjectGameEntity.AddComponent<StandingPlatformController>();
            _platformController.Init(bounds, ObjectInfo.LayerIndex);

            // M15/1 #12 and #19 store absolute XYZ and signed yaw (361
            // and 179), not the switch or count of the linked type 27.
            // Recover the direction from this bridge's own authored pose.
            var file = resourceProvider.GetGameResourceFile<ScnFile>(
                FileConstants.GetScnFileVirtualPath(SceneInfo.CityName, SceneInfo.SceneName));
            _displayYaw = ObjectInfo.GameBoxYRotation;
            _turned = false;
            foreach (var authored in file.ObjectInfos)
            {
                if (authored.Id != ObjectInfo.Id || authored.Type != ObjectInfo.Type)
                    continue;
                float angle = ObjectInfo.GetParameterValue(2);
                _turned = UnityEngine.Mathf.Abs(UnityEngine.Mathf.DeltaAngle(
                    authored.GameBoxYRotation - angle, _displayYaw)) < 0.01f;
                // Older remake slots saved only a switch. A visibility
                // toggle already has the rotated pose, so never apply it twice.
                if (!_turned && ObjectInfo.SwitchState == 1)
                {
                    _turned = true;
                    _displayYaw -= angle;
                    if (!IsActivatingForDisplay || RetainedRuntimePose == null)
                        sceneObjectGameEntity.Transform.RotateAround(Pivot, Vector3.up, angle);
                }
                break;
            }

            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx) => RunExclusiveInteraction(TurnAsync());

        private IEnumerator TurnAsync()
        {
            using var motion = new PendingMotion(this);
            PlaySfxIfAny();

            var transform = GetGameEntity().Transform;
            var center = Pivot;
            var offset = transform.Position - center;
            var rotation = transform.Rotation;
            float angle = ObjectInfo.GetParameterValue(2) * (_turned ? -1f : 1f);
            float current = 0f;
            // Evaluate every frame from the starting pose. Incremental
            // RotateAround would accumulate drift across saves and returns.
            while (current != angle)
            {
                if (!motion.IsCurrent)
                    yield break;
                current = UnityEngine.Mathf.MoveTowards(current, angle,
                    ROTATION_DEGREES_PER_SECOND * GameTimeProvider.Instance.DeltaTime);
                var turn = Quaternion.AngleAxis(current, Vector3.up);
                transform.SetPositionAndRotation(center + turn * offset, turn * rotation);
                if (current != angle)
                    yield return null;
            }

            motion.Commit();
            _turned = !_turned;
            _displayYaw -= angle;
            SaveCurrentPosition(updateAnchor: true);
            SaveYRotation(_displayYaw);
            if (ObjectInfo.SwitchState == 1)
                FlipAndSaveSwitchState();
        }

        public override void Deactivate()
        {
            if (_platformController != null)
            {
                _platformController.Destroy();
                _platformController = null;
            }

            base.Deactivate();
        }
    }
}

#endif
