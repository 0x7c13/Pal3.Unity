// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Scene
{
    using System;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Extensions;
    using Engine.Services;
    using SceneObjects;
    using State;

    internal readonly partial struct ScenePatch
    {
        private bool RestorePairedDoors => _scene.IsCity("m21");

        internal void RestoreDoorHeight(ElevatorDoorObject door, in ScnObjectInfo authored)
        {
            // Earlier M21 imports left the open door one clearance too high. Closing
            // it preserved the same error. Only recognize those two exact endpoints.
            var info = door.ObjectInfo;
            var position = info.GameBoxPosition;
            var origin = authored.GameBoxPosition;
            const float tolerance = .01f;
            if (!RestorePairedDoors ||
                info.SwitchState > 1 || !info.Name.EndsWith(".pol", StringComparison.OrdinalIgnoreCase) ||
                MathF.Abs(position.X - origin.X) > tolerance || MathF.Abs(position.Z - origin.Z) > tolerance)
                return;

            float expectedY = origin.Y;
            if (info.SwitchState == 1)
            {
                var resources = ServiceLocator.Instance.Get<GameResourceProvider>();
                var model = resources.GetGameResourceFile<PolFile>(door.ModelFileVirtualPath);
                if (ElevatorDoorObject.GetOpenTravelInGameBoxUnits(model) is not { } travel)
                    return;
                expectedY -= travel;
            }
            float legacyY = expectedY + ElevatorDoorObject.OpenClearance * UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            if (MathF.Abs(position.Y - legacyY) > tolerance)
                return;

            position.Y = expectedY;
            info.GameBoxPosition = position;
            door.ObjectInfo = info;
        }

        internal int? LegacyPushDirection(ScnObjectInfo authored, SceneObjectStateOverride state, SceneStateManager states)
        {
            if (!RestorePairedDoors || authored.Parameters[0] != 2 ||
                state.BidirectionalPushableObjectState is not (1 or -1) || state.GameBoxPosition is not { } saved ||
                !authored.Name.EndsWith(".pol", StringComparison.OrdinalIgnoreCase))
                return null;

            // Old original-save imports kept the native Z offset but reversed the push
            // direction. Require both the exact old endpoint and its linked door pair.
            int direction = -state.BidirectionalPushableObjectState.Value;
            var origin = authored.GameBoxPosition;
            const float tolerance = .01f;
            if (MathF.Abs(saved.X - origin.X) > tolerance || MathF.Abs(saved.Y - origin.Y) > tolerance ||
                MathF.Abs(saved.Z - origin.Z - direction * 50f) > tolerance)
                return null;

            var scene = _scene;
            int DoorState(int index) => states.TryGetSceneObjectStateOverride(
                scene.CityName, scene.SceneName, authored.Parameters[index], out var door) ? door.SwitchState ?? 0 : 0;
            if (DoorState(1) != (direction == -1 ? 1 : 0) || DoorState(2) != (direction == 1 ? 1 : 0))
                return null;

            return direction;
        }
    }
}
#endif
