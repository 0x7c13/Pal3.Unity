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
        internal void CaptureNativeChestStates()
        {
            foreach (var item in SceneObjectAllocations)
                item.CaptureNativeChestState();
        }

        internal void SetNativeChestActivation(SceneObject item, bool active)
        {
            if (!ContainsNativeAllocation(item))
                return;
            var updatedInfo = item.ObjectInfo;
            updatedInfo.InitActive = active ? (byte)1 : (byte)0;
            item.ObjectInfo = updatedInfo;
            if (active)
                ActivateSceneObjectAllocation(item, restoreRuntimePose: true);
            else
                DeactivateSceneObjectAllocation(item);
            item.PersistNativeChestState();
        }
    }
}
#endif
