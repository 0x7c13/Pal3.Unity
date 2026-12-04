// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using UnityEngine;

    // ActorMovementController inherits the default-order LateUpdate from
    // TickableGameEntityScript. Observe after that production ground sample,
    // without depending on batch-mode rendering or invoking it from the test.
    [DefaultExecutionOrder(32000)]
    public sealed class NativeRoadRiderLateSampler : MonoBehaviour
    {
        internal Action Observe;

        private void LateUpdate()
        {
            Observe?.Invoke();
        }
    }
}
#endif
