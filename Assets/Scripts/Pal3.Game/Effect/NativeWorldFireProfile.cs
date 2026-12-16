// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect
{
    using System;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.Primitives;

    internal readonly struct NativeWorldFireProfile
    {
        internal const string FlareTextureVirtualPath = @"basedata.cpk\effect\Flare4.bmp";
        internal readonly uint Subtype;
        internal readonly GameBoxVector3 Anchor;
        internal readonly float FlameWidthGB, FlameHeightGB;
        internal readonly float FlareWidthGB, FlareHeightGB, FlareBottomGB;
        internal readonly string TexturePathFormat, ModelPath;

        internal bool HasFlare => FlareWidthGB > 0;

#if PAL3
        internal bool IsLampOrCandle => Subtype is 2 or 4;
#elif PAL3A
        internal bool IsLampOrCandle => Subtype is 2 or 3 or 4 or 5;
#endif

        private NativeWorldFireProfile(uint subtype, float width, float height, GameBoxVector3 anchor,
            float flareWidth = 0, float flareHeight = 0, float flareBottom = 0)
        {
            Subtype = subtype;
            Anchor = anchor;
            FlameWidthGB = width;
            FlameHeightGB = height;
            FlareWidthGB = flareWidth;
            FlareHeightGB = flareHeight;
            FlareBottomGB = flareBottom;
            var resources = EffectConstants.FireEffectInfo[(FireEffectType)subtype];
            TexturePathFormat = resources.TexturePathFormat;
            ModelPath = resources.ModelPath;
        }

        internal static NativeWorldFireProfile From(uint subtype)
        {
#if PAL3
            return subtype switch
            {
                0 => new(subtype, 40, 50, new(0, 0, 0), 100, 85, -32),
                1 => new(subtype, 12, 14, new(0, 0, 0)),
                2 => new(subtype, 12, 20, new(0, 30, 0), 60, 50, -22),
                3 => new(subtype, 70, 80, new(0, 0, 0)),
                4 => new(subtype, 8, 8, new(-3.4f, 10, -3.4f), 30, 25, -10),
                _ => throw new ArgumentOutOfRangeException(nameof(subtype)),
            };
#elif PAL3A
            return subtype switch
            {
                0 => new(subtype, 70, 80, new(0, 0, 0)),
                1 => new(subtype, 40, 70, new(0, 0, 0), 100, 85, -32),
                2 => new(subtype, 8, 8, new(-3.4f, 10, -3.4f), 30, 25, -10),
                3 => new(subtype, 12, 20, new(0, 30, 0), 60, 50, -22),
                4 => new(subtype, 8, 8, new(0, 1, 0), 30, 25, -10),
                5 => new(subtype, 12, 20, new(0, 1, 0), 60, 50, -22),
                _ => throw new ArgumentOutOfRangeException(nameof(subtype)),
            };
#endif
        }
    }
}
