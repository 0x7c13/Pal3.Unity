// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using SceneObjects;
    using State;

    public sealed partial class GameScene
    {
        // Sampling does not advance models/actions, persist overrides, replay
        // records or publish anything. Build a complete ordered payload first.
        internal NativeArchiveQueryScene CaptureNativeArchiveQueryScene()
        {
            var result = new NativeArchiveQueryScene
            {
                City = ScnFile.SceneInfo.CityName,
                Room = ScnFile.SceneInfo.SceneName,
            };
            foreach (SceneObject sceneObject in SceneObjectAllocations)
            {
                var info = sceneObject.ObjectInfo;
#if PAL3A
                if (!NativeArchiveQueryEligibility.IsEligible(info))
                    continue;
                byte? subState = null;
                bool legacyChestCheckpoint = false;
                byte? legacyChestState = null;
                if ((int)info.Type is 26 or 41)
                {
                    if (sceneObject.TryCaptureNativeChestSubState(out byte value))
                    {
                        subState = value;
                    }
                    else if (sceneObject.UsesLegacyChestCheckpoint)
                    {
                        legacyChestCheckpoint = true;
                        legacyChestState = sceneObject.LegacyChestCheckpointState;
                    }
                    else
                    {
                        throw new NotSupportedException($"The native chest byte is unknown for {result.City}/{result.Room}/{info.Id}.");
                    }
                }
                if (sceneObject is WaterSurfaceObject unboundWater &&
                    !unboundWater.UsesNativeWater && !unboundWater.UsesLegacyWaterCheckpoint)
                    throw new NotSupportedException($"The water allocation has no publication source for {result.City}/{result.Room}/{info.Id}.");
#elif PAL3
                if (!NativeArchiveQueryEligibility.IsEligible(info, ScnFile.SceneInfo))
                    continue;
                byte? subState = null;
#endif
                result.Records.Add(new NativeArchiveQueryRecord
                {
                    Id = info.Id,
                    Type = checked((byte)info.Type),
                    Switch = info.SwitchState,
                    SubState = subState,
#if PAL3A
                    LegacyChestCheckpoint = legacyChestCheckpoint,
                    LegacyChestState = legacyChestState,
                    ObjectInfo = sceneObject is WaterSurfaceObject { UsesNativeWater: true } ? null : NativeObjectInfo.Copy(info),
                    RuntimeRecord = sceneObject is WaterSurfaceObject { UsesNativeWater: true } water ? water.CaptureNativeWaterRecord() : null,
#endif
                });
            }
            return result;
        }
    }
}
