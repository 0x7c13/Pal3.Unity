// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR
namespace Pal3.Game.Diagnostics
{
    using Core.Primitives;
    using Engine.Core.Implementation;

    public sealed class MaterialDebugInfo : GameEntityScript
    {
        [UnityEngine.SerializeField] public GameBoxBlendFlag blendFlag;
        [UnityEngine.SerializeField] public GameBoxMaterial material;
    }
}
#endif
