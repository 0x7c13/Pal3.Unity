// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene
{
    using Core.Contract.Enums;

    internal readonly partial struct ScenePatch
    {
        // PAL3A queues a point lock only for specific source/target pairs
        // (type 2 at 0x42581B and type 27 at 0x429030). The target can still
        // run its own camera action, e.g. the ordinary lifts in M11/4.
        internal bool ShowLinkedObject(bool elemental, SceneObjectType target)
        {
            if (elemental)
            {
                return target switch
                {
                    SceneObjectType.Climbable => _scene.Is("m01", "2"),
                    SceneObjectType.Door => _scene.Is("m04", "1") || _scene.Is("m18", "2"),
                    SceneObjectType.LiftingPlatform => _scene.Is("m05", "4") || _scene.Is("m19", "4"),
                    SceneObjectType.General => _scene.Is("m18", "2"),
                    _ => false,
                };
            }

            return target switch
            {
                SceneObjectType.Door => _scene.Is("m02", "1") || _scene.Is("m06", "1") ||
                    _scene.Is("m11", "7") || _scene.Is("m13", "5") || _scene.Is("m18", "4") ||
                    _scene.Is("m19", "2") || _scene.Is("m20", "1"),
                SceneObjectType.RoadElevatorOrBlocker => _scene.Is("m05", "3") || _scene.Is("m21", "1"),
                SceneObjectType.RetractableBlocker => _scene.Is("m10", "2"),
                SceneObjectType.MovableCarrier => _scene.Is("m11", "5"),
                SceneObjectType.LiftingPlatform => _scene.Is("m11", "6") || _scene.Is("m14", "3"),
                SceneObjectType.MushroomBridge => _scene.Is("m15", "1"),
                SceneObjectType.SectorBridge => _scene.Is("m15", "2"),
                _ => false,
            };
        }
    }
}
#endif
