// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using UI;

    public sealed class NativeDialogueLayoutTests
    {
        private const float Tolerance = .01f;

#if PAL3
        [TestCase(800, 600)]
        [TestCase(1024, 768)]
        public void FourByThreeScreenMatchesTheOriginalWindow(float width, float height)
        {
            float scale = width / 800;
            var layout = new NativeDialogueLayout(width, height, 0, 0, 0, 0, true, false, false);
            float top = layout.GetFrameTop(3 * 22 * scale);
            Assert.That(height - top, Is.EqualTo(450 * scale).Within(Tolerance));
            Assert.That(height - layout.FrameBottom, Is.EqualTo(594 * scale).Within(Tolerance));
            Assert.That(height - layout.GetTextTop(top), Is.EqualTo(466 * scale).Within(Tolerance));
            Assert.That(layout.TextLeft, Is.EqualTo(276 * scale).Within(Tolerance));
            Assert.That((width - layout.TextLeft - layout.TextRight) / layout.FontSize, Is.EqualTo(24).Within(Tolerance));
            Assert.That(layout.FontSize, Is.EqualTo(20 * scale).Within(Tolerance));
            Assert.That(layout.PageArrowOffset, Is.EqualTo(-40).Within(Tolerance));
        }

        [Test]
        public void PortraitSidesMirrorTheTextColumn()
        {
            var left = new NativeDialogueLayout(800, 600, 0, 0, 0, 0, true, false, false);
            var right = new NativeDialogueLayout(800, 600, 0, 0, 0, 0, true, true, false);
            Assert.That(right.TextLeft, Is.EqualTo(left.TextRight));
            Assert.That(right.TextRight, Is.EqualTo(left.TextLeft));
        }

        [Test]
        public void WideScreenOnlyExtendsTheWindow()
        {
            // A 20:9 phone with a display cutout on the left.
            const float width = 768f * 20 / 9;
            var layout = new NativeDialogueLayout(width, 768, 80, 0, 0, 0, true, false, false);
            Assert.That(layout.Scale, Is.EqualTo(1.28f).Within(Tolerance));
            Assert.That(layout.Stacked, Is.False);
            Assert.That(layout.TextLeft, Is.EqualTo(276 * 1.28f).Within(Tolerance), "The portrait stays on the screen edge.");
            Assert.That(layout.GetFrameTop(0) - layout.FrameBottom, Is.EqualTo(144 * 1.28f).Within(Tolerance));
            var plain = new NativeDialogueLayout(width, 768, 80, 0, 0, 0, false, false, false);
            Assert.That(plain.TextLeft, Is.EqualTo(80 + 44 * 1.28f).Within(Tolerance), "Plain text avoids the cutout.");
        }
#elif PAL3A
        [TestCase(800, 600)]
        [TestCase(1024, 768)]
        public void FourByThreeScreenMatchesTheOriginalWindow(float width, float height)
        {
            float scale = width / 800;
            foreach (bool onRight in new[] { false, true })
            {
                var layout = new NativeDialogueLayout(width, height, 0, 0, 0, 0, true, onRight, false);
                float top = layout.GetFrameTop(5 * 22 * scale);
                Assert.That(height - top, Is.EqualTo(472 * scale).Within(Tolerance), "Five lines fit the original frame.");
                Assert.That(layout.FrameBottom, Is.EqualTo(0).Within(Tolerance));
                Assert.That(height - layout.GetTextTop(top), Is.EqualTo(485 * scale).Within(Tolerance));
                Assert.That(layout.TextLeft, Is.EqualTo((onRight ? 36 : 248) * scale).Within(Tolerance));
                Assert.That(width / scale + layout.PageArrowOffset, Is.EqualTo(onRight ? 548 : 760).Within(Tolerance));
                Assert.That((int)((width - layout.TextLeft - layout.TextRight) / layout.FontSize), Is.EqualTo(25));
            }
        }

        [Test]
        public void WideScreenKeepsThePortraitOnTheEdgeAndTheFrameOffTheCutout()
        {
            const float width = 768f * 20 / 9;
            var layout = new NativeDialogueLayout(width, 768, 80, 0, 0, 0, true, false, false);
            Assert.That(layout.Scale, Is.EqualTo(1.28f).Within(Tolerance));
            Assert.That(layout.Stacked, Is.False);
            Assert.That(layout.TextLeft, Is.EqualTo(248 * 1.28f).Within(Tolerance));
            Assert.That(layout.GetFrameTop(0), Is.EqualTo(128 * 1.28f).Within(Tolerance));
            var plain = new NativeDialogueLayout(width, 768, 80, 0, 0, 0, false, false, false);
            Assert.That(plain.TextLeft, Is.EqualTo(80 + 36 * 1.28f).Within(Tolerance), "Plain text avoids the cutout.");
        }

        // 1023.99 is a 1024 pixel window after scaling. 803 is where the second picture takes over.
        [TestCase(800, 0)]
        [TestCase(802.9f, 0)]
        [TestCase(803, 0)]
        [TestCase(960, 0)]
        [TestCase(1023.99f, 1)]
        [TestCase(1024, 1)]
        [TestCase(1067, 1)]
        [TestCase(1333, 2)]
        [TestCase(1400, 2)]
        public void WindowRepeatsThePatternWithoutHolesOrScaling(float width, int repeats)
        {
            var columns = new List<DialogueWindowGraphic.Column>();
            DialogueWindowGraphic.GetColumns(width, columns);
            Assert.That(columns[0].Left, Is.EqualTo(0));
            Assert.That(columns[^1].Right, Is.EqualTo(width).Within(Tolerance));
            int patterns = 0;
            for (int index = 0; index < columns.Count; index++)
            {
                var column = columns[index];
                Assert.That(column.Right, Is.GreaterThan(column.Left));
                Assert.That(column.IsEnd, Is.EqualTo(index == 0 || index == columns.Count - 1));
                if (index > 0)
                {
                    Assert.That(column.Left, Is.EqualTo(columns[index - 1].Right).Within(Tolerance));
                }

                bool plain = column.SourceLeft == column.SourceRight;
                if (!plain && !DialogueWindowGraphic.UsesNarrowArt(width))
                {
                    Assert.That(column.Right - column.Left, Is.EqualTo(column.SourceRight - column.SourceLeft).Within(.05f));
                }
                if (column.SourceLeft == DialogueWindowGraphic.PatternStart)
                {
                    patterns++;
                }
            }
            Assert.That(patterns, Is.EqualTo(repeats));
        }
#endif

        [Test]
        public void LongTextGrowsTheFrameWithoutLeavingTheScreen()
        {
            var layout = new NativeDialogueLayout(800, 600, 0, 0, 0, 0, true, false, false);
            Assert.That(layout.GetFrameTop(5 * 22), Is.EqualTo(layout.FrameBottom + NativeDialogueLayout.FrameHeight).Within(Tolerance),
                "Five lines fit the original frame.");
            float top = layout.GetFrameTop(8 * 22);
            Assert.That(layout.GetTextTop(top) - layout.TextBottom, Is.EqualTo(8 * 22).Within(Tolerance));
            Assert.That(layout.GetFrameTop(5000), Is.EqualTo(600).Within(Tolerance));
        }

        [TestCase(800, 600)]
        [TestCase(1365, 768)]
        [TestCase(354, 768)]
        public void TimeBarStaysBelowTheText(float width, float height)
        {
            var layout = new NativeDialogueLayout(width, height, 0, 0, 0, 0, false, false, true);
            Assert.That(layout.TextBottom, Is.GreaterThanOrEqualTo(NativeDialogueLayout.TimeBarHeight * layout.Scale));
        }

        [Test]
        public void NarrowWindowStacksThePortraitAndKeepsReadableText()
        {
            var layout = new NativeDialogueLayout(320, 768, 0, 0, 0, 0, true, false, false);
            Assert.That(layout.Stacked, Is.True);
            Assert.That(layout.FontSize, Is.EqualTo(18));
            Assert.That(layout.TextLeft, Is.EqualTo(NativeDialogueLayout.TextInset * layout.Scale).Within(Tolerance));
        }
    }
}
