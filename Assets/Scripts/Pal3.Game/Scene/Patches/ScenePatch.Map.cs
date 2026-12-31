// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using Core.Contract.Enums;

    internal readonly partial struct ScenePatch
    {
        // Match native FillMapRect projection before publishing object ownership.
        internal bool UseAxisAlignedFootprint(SceneObjectType type) =>
#if PAL3
            type == SceneObjectType.Switch && _scene.Is("m15", "2") || type == SceneObjectType.LiftingPlatform && _scene.Is("m22", "3");
#elif PAL3A
            type == SceneObjectType.RoadElevatorOrBlocker && !_scene.Is("m17", "2") || type == SceneObjectType.Switch && _scene.Is("m15", "2");
#endif

#if PAL3
        internal bool ReverseMapLayers =>
            _scene.Is("q08", "q08") || _scene.Is("q08", "q08f") || _scene.Is("q08", "q08p");

        internal bool UseMazeMap => _scene.Is("m25", "3");
#elif PAL3A
        internal bool ShowLiftSurface(byte distance, bool nonBlocking) =>
            !_scene.Is("m05", "4") || distance is 1 or 2 && !nonBlocking;

        internal bool ShowRoadSurface(int interactions) =>
            !_scene.Is("m18", "2") && (!_scene.Is("m06", "2") || interactions > 0);

        // All dimensions here are NAV tiles.
        internal float? DoorExpansion => _scene.Is("m10", "1") ? 3f : null;

        internal float? LiftWidthAdjustment => _scene.Is("m09", "2") ? -1.6f : null;

        internal bool KeepRoadFootprint => _scene.Is("m05", "3") || _scene.Is("m17", "2");
#endif
    }
}
