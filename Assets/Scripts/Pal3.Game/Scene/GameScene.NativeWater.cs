// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene
{
    using SceneObjects;

    public sealed partial class GameScene
    {
        private void BindWaterObject(WaterSurfaceObject water)
        {
            if (_sceneStateManager.UseLegacyWaterCheckpoint)
                water.BindLegacyWaterCheckpoint(this);
            else
                water.BindNativeWater(this, _sceneStateManager.NativeWater53);
        }

        internal void CaptureNativeWaterStates()
        {
            foreach (SceneObject item in SceneObjectAllocations)
            {
                if (item is WaterSurfaceObject { UsesNativeWater: true } water)
                    water.PersistNativeWaterState();
            }
        }

        internal void DiscardNativeWaterCheckpoints()
        {
            foreach (SceneObject item in SceneObjectAllocations)
            {
                if (item is WaterSurfaceObject { UsesNativeWater: true } water &&
                    ReferenceEquals(GetSceneObject(item.ObjectInfo.Id), water))
                    _sceneStateManager.DiscardNativeWaterCheckpoint(ScnFile.SceneInfo, item.ObjectInfo.Id);
            }
        }

        internal void PersistNativeWaterState(WaterSurfaceObject water)
        {
            // The ordered archive publisher samples every allocation. The
            // older ID-keyed remake override belongs only to its first owner.
            if (!water.UsesNativeWater || !ContainsNativeAllocation(water) ||
                !ReferenceEquals(GetSceneObject(water.ObjectInfo.Id), water))
                return;
            _sceneStateManager.SetNativeWaterState(ScnFile.SceneInfo, water.ObjectInfo.Id, water.CaptureNativeWaterRecord());
        }
    }
}
#endif
