// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Dialogue
{
    using System;

    /// <summary>
    /// Geometry of the original UIRoleDialog window. Constants are 800x600 screen pixels
    /// measured from the released game; everything else is in canvas units.
    /// A 4:3 screen reproduces the original exactly. A wider screen keeps the original
    /// height and only extends the middle of the frame and the text column.
    /// </summary>
    internal readonly struct NativeDialogueLayout
    {
        internal const float ScreenWidth = 800f;
        internal const float ScreenHeight = 600f;

#if PAL3
        // The frame covers (0, 450) - (800, 594).
        internal const float FrameHeight = 144f;
        internal const float FrameBottomMargin = 6f;

        // Text starts at (276, 466) beside a portrait and ends at x = 756: 24 full-width characters.
        internal const float TextInset = 44f;
        internal const float ChoiceTextInset = 44f;
        private const float TextTopInset = 16f;
        private const float TextEndInset = 44f;
        private const float PortraitTextInset = 276f;
        private const float PortraitTextEndInset = 276f;
        private const float TextBottomInset = 12f;
        private const float TimedTextBottomInset = 28f;
        internal const float PageArrowBottom = 10f;
        private const float PageArrowGap = 4f;
#elif PAL3A
        // The frame covers (0, 472) - (800, 600).
        internal const float FrameHeight = 128f;
        internal const float FrameBottomMargin = 0f;

        // Text covers x = 248 - 760 beside a left portrait and x = 36 - 548 beside a right one:
        // 25 full-width characters. The page arrow follows at the lower end of the text.
        // Characters start at y = 488. The remake's font sits 3 pixels lower in its line.
        internal const float TextInset = 36f;
        internal const float ChoiceTextInset = 64f; // Clear of the vine in the lower left corner.
        private const float TextTopInset = 13f;
        private const float TextEndInset = 40f;
        private const float PortraitTextInset = 248f;
        private const float PortraitTextEndInset = 252f;
        private const float TextBottomInset = 2f;
        private const float TimedTextBottomInset = 34f;
        internal const float PageArrowBottom = 16f;
        private const float PageArrowGap = 0f;
#endif
        internal const float TextSize = 20f;
        internal const string LineHeightTag = "<line-height=1.1em>"; // 22 pixels
        internal const float PortraitWidth = 256f;

        // timebk.tga / timeclose.tga are centered on the lower rim, down to the screen edge.
        internal const float TimeBarWidth = 134f;
        internal const float TimeBarHeight = 32f;

        internal const float PageArrowSize = 32f;

        // The original never ran below 800 pixels. Keep text readable on narrower windows.
        private const float MinimumTextSize = 18f;
        private const float MinimumColumnEm = 12f;

        internal readonly float Scale;
        internal readonly float FontSize;
        internal readonly float SafeLeft;
        internal readonly float SafeRight;
        internal readonly float SafeBottom;
        internal readonly float TextLeft;
        internal readonly float TextRight;
        internal readonly float FrameBottom;
        internal readonly float TextBottom;
        internal readonly bool Stacked;

        private readonly float _maximumFrameHeight;

        internal NativeDialogueLayout(float width, float height,
            float safeLeft, float safeRight, float safeTop, float safeBottom,
            bool hasPortrait, bool portraitOnRight, bool timed)
        {
            SafeLeft = safeLeft;
            SafeRight = safeRight;
            SafeBottom = safeBottom;
            Scale = Math.Max(.01f, Math.Min((width - safeLeft - safeRight) / ScreenWidth,
                (height - safeTop - safeBottom) / ScreenHeight));
            FontSize = Math.Max(TextSize * Scale, MinimumTextSize);
            TextLeft = safeLeft + TextInset * Scale;
            TextRight = safeRight + TextEndInset * Scale;
            Stacked = false;
            if (hasPortrait)
            {
                // The portrait art is cut at its outer side, so it stays on the physical
                // screen edge even when a display cutout moves the frame inwards.
                float left = portraitOnRight ? TextLeft : Math.Max(TextLeft, PortraitTextInset * Scale);
                float right = portraitOnRight ? Math.Max(TextRight, PortraitTextEndInset * Scale) : TextRight;
                Stacked = width - left - right < MinimumColumnEm * FontSize;
                if (!Stacked)
                {
                    TextLeft = left;
                    TextRight = right;
                }
            }

            FrameBottom = safeBottom + FrameBottomMargin * Scale;
            TextBottom = FrameBottom + (timed ? TimedTextBottomInset : TextBottomInset) * Scale;
            _maximumFrameHeight = Math.Max(FrameHeight * Scale, height - safeTop - FrameBottom);
        }

        /// <summary>
        /// The original frame has a fixed height that fits five lines. Text that wraps
        /// further on a narrow window or below a time bar grows the frame upwards.
        /// </summary>
        internal float GetFrameTop(float textHeight)
        {
            float required = TextBottom - FrameBottom + textHeight + TextTopInset * Scale;
            return FrameBottom + Math.Min(Math.Max(FrameHeight * Scale, required), _maximumFrameHeight);
        }

        internal float GetTextTop(float frameTop) => Math.Max(TextBottom, frameTop - TextTopInset * Scale);

        /// <summary>
        /// Left edge of the page arrow from the right end of the frame, in reference pixels.
        /// </summary>
        internal float PageArrowOffset => PageArrowGap - (TextRight - SafeRight) / Scale;
    }
}
