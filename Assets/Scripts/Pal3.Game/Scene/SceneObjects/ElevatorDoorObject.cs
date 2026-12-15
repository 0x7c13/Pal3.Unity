// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using System.Linq;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.ElevatorDoor)]
    public sealed class ElevatorDoorObject : SceneObject
    {
        // Leave the top of the door below the player's collision capsule.
        private const float OpenClearance = 0.5f;

        private SceneObjectMeshCollider _meshCollider;

        public ElevatorDoorObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        internal static float? GetOpenTravelInGameBoxUnits(PolFile model)
        {
            if (model.Meshes.Length == 0)
                return null;
            float height = model.Meshes.Max(mesh => mesh.GameBoxBoundsMax.Y) -
                model.Meshes.Min(mesh => mesh.GameBoxBoundsMin.Y);
            return height + OpenClearance * UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
        }

        internal void RestoreLegacyDoorHeight(ScnObjectInfo authored)
        {
            // Earlier M21 imports left the open door one clearance too high. Closing
            // it preserved the same error. Only recognize those two exact endpoints.
            var info = ObjectInfo;
            var position = info.GameBoxPosition;
            var origin = authored.GameBoxPosition;
            const float tolerance = .01f;
            if (!string.Equals(SceneInfo.CityName, "m21", StringComparison.OrdinalIgnoreCase) ||
                info.SwitchState > 1 || !info.Name.EndsWith(".pol", StringComparison.OrdinalIgnoreCase) ||
                MathF.Abs(position.X - origin.X) > tolerance || MathF.Abs(position.Z - origin.Z) > tolerance)
                return;

            float expectedY = origin.Y;
            if (info.SwitchState == 1)
            {
                var resources = ServiceLocator.Instance.Get<GameResourceProvider>();
                var model = resources.GetGameResourceFile<PolFile>(ModelFileVirtualPath);
                if (GetOpenTravelInGameBoxUnits(model) is not { } travel)
                    return;
                expectedY -= travel;
            }
            float legacyY = expectedY + OpenClearance * UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            if (MathF.Abs(position.Y - legacyY) > tolerance)
                return;

            position.Y = expectedY;
            info.GameBoxPosition = position;
            ObjectInfo = info;
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);
            // Add collider to block player
            _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (!IsActivated || HasPendingMotion || ObjectInfo.Times == 0)
                yield break;
            using var motion = new PendingMotion(this);

            PlaySfx("wg005");

            IGameEntity doorEntity = GetGameEntity();
            Vector3 currentPosition = doorEntity.Transform.Position;
            Vector3 toPosition = currentPosition +
                (ObjectInfo.SwitchState == 0 ? Vector3.down : Vector3.up) * (GetMeshBounds().size.y + OpenClearance);

            yield return doorEntity.Transform.MoveAsync(toPosition, 2f);
            if (!motion.IsCurrent || !IsInteractableBasedOnTimesCount())
                yield break;

            motion.Commit();
            FlipAndSaveSwitchState();
            SaveCurrentPosition(updateAnchor: true);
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

#endif
