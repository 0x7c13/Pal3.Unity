// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.ScreenEffects
{
    using System;
    using Settings;
    using UnityEngine;
    using UnityEngine.Rendering;

    [DisallowMultipleComponent]
    internal sealed class Pal3ScreenEffects : MonoBehaviour
    {
        internal Func<(DepthOfFieldQuality Mode, Vector3 Focus)> DepthOfField
        {
            get; set;
        }

        internal float StoryBlur
        {
            get; set;
        }

        internal (RTHandle Target, Rect Region) DialogueBackdrop
        {
            get; set;
        }

        internal Color Curtain
        {
            get; set;
        }

        internal RTHandle NoticeBackdrop
        {
            get; set;
        }

        public bool Distortion { get; set; }

        public bool Snow { get; set; }

        internal (Mesh Mesh, Material Material) BattleHitFlash
        {
            get; set;
        }

        internal SnowRenderer ParticleSnow
        {
            get; set;
        }

#if PAL3
        internal UnderwaterEffect NativeUnderwater
        {
            get; set;
        }
#endif
    }
}
