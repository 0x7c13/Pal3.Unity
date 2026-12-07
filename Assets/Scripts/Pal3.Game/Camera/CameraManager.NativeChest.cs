// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Camera
{
    using UnityEngine;

    public sealed partial class CameraManager
    {
        internal Camera NativeChestProjectionCamera => _camera;
    }
}
#endif
