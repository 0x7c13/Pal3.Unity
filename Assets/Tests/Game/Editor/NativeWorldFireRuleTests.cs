// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Globalization;
    using Effect;
    using NUnit.Framework;

    public sealed class NativeWorldFireRuleTests
    {
        // Literal expectations come from the separate native P source and A
        // machine-code tables. These cases do not read production constants to
        // generate their expected geometry or resource family.
#if PAL3
        [TestCase(0u, 40f, 50f, 0f, 0f, 0f, 100f, 85f, -32f, @"Fire1\torch{0:00}.tga", "", "torch01.tga", "torch16.tga")]
        [TestCase(1u, 12f, 14f, 0f, 0f, 0f, 0f, 0f, 0f, @"Fire2\{0:00}.tga", "", "01.tga", "16.tga")]
        [TestCase(2u, 12f, 20f, 0f, 30f, 0f, 60f, 50f, -22f, @"Candle\{0:000}.tga", @"Candle\candle.pol", "001.tga", "016.tga")]
        [TestCase(3u, 70f, 80f, 0f, 0f, 0f, 0f, 0f, 0f, @"Fire4\{0:00}.tga", "", "01.tga", "16.tga")]
        [TestCase(4u, 8f, 8f, -3.4f, 10f, -3.4f, 30f, 25f, -10f, @"Candle\{0:000}.tga", @"Lamp\lamp.pol", "001.tga", "016.tga")]
#elif PAL3A
        [TestCase(0u, 70f, 80f, 0f, 0f, 0f, 0f, 0f, 0f, @"Fire4\{0:00}.tga", "", "01.tga", "16.tga")]
        [TestCase(1u, 40f, 70f, 0f, 0f, 0f, 100f, 85f, -32f, @"Fire1\torch{0:00}.tga", "", "torch01.tga", "torch16.tga")]
        [TestCase(2u, 8f, 8f, -3.4f, 10f, -3.4f, 30f, 25f, -10f, @"Fire2\{0:00}.tga", @"Lamp\lamp.pol", "01.tga", "16.tga")]
        [TestCase(3u, 12f, 20f, 0f, 30f, 0f, 60f, 50f, -22f, @"Candle\{0:000}.tga", @"Candle\candle.pol", "001.tga", "016.tga")]
        [TestCase(4u, 8f, 8f, 0f, 1f, 0f, 30f, 25f, -10f, @"Fire2\{0:00}.tga", "", "01.tga", "16.tga")]
        [TestCase(5u, 12f, 20f, 0f, 1f, 0f, 60f, 50f, -22f, @"Candle\{0:000}.tga", "", "001.tga", "016.tga")]
#endif
        public void ZeroBasedProfilesPreserveNativeRectanglesAnchorsFlareAndFrameFamilies(
            uint subtype, float width, float height, float x, float y, float z,
            float flareWidth, float flareHeight, float flareBottom,
            string frameFormat, string modelPath, string firstFrame, string lastFrame)
        {
            NativeWorldFireProfile profile = NativeWorldFireProfile.From(subtype);
            Assert.That(profile.Subtype, Is.EqualTo(subtype), "Do not add one to the native subtype.");
            Assert.That(new[] { profile.FlameWidthGB, profile.FlameHeightGB }, Is.EqualTo(new[] { width, height }),
                "The native width is the full width, not a half width or a uniform sprite scale.");
            Assert.That(new[] { profile.Anchor.X, profile.Anchor.Y, profile.Anchor.Z }, Is.EqualTo(new[] { x, y, z }),
                "The original local anchor is independent of model bounds and includes both lamp X/Z offsets.");
            Assert.That(new[] { profile.FlareWidthGB, profile.FlareHeightGB, profile.FlareBottomGB },
                Is.EqualTo(new[] { flareWidth, flareHeight, flareBottom }));
            Assert.That(profile.HasFlare, Is.EqualTo(flareWidth != 0),
                "P0/2/4 and A1..5 have a separate flare; the variants are not the same index table.");

            const string virtualRoot = @"basedata.cpk\EffectScn\";
            Assert.That(profile.TexturePathFormat, Is.EqualTo(virtualRoot + frameFormat).IgnoreCase,
                "A2 uses Fire2 with Lamp; P4 uses Candle with Lamp. Same model does not mean same flame family.");
            Assert.That(profile.ModelPath, Is.EqualTo(modelPath.Length == 0 ? "" : virtualRoot + modelPath).IgnoreCase);
            Assert.That(NativeWorldFireProfile.FlareTextureVirtualPath,
                Is.EqualTo(@"basedata.cpk\effect\Flare4.bmp").IgnoreCase);

            string actualFirst = string.Format(CultureInfo.InvariantCulture, profile.TexturePathFormat, 1);
            string actualLast = string.Format(CultureInfo.InvariantCulture, profile.TexturePathFormat, 16);
            Assert.That(actualFirst[(actualFirst.LastIndexOf('\\') + 1)..], Is.EqualTo(firstFrame));
            Assert.That(actualLast[(actualLast.LastIndexOf('\\') + 1)..], Is.EqualTo(lastFrame),
                "The 16-frame requests start at1; Fire4 is two-digit, Candle three-digit.");
        }

        [Test]
        public void ClockUsesStrictThresholdOneStepAndRetainsDebtForAZeroDeltaCallback()
        {
            var clock = new NativeWorldFireClock();
            clock.Advance(0);
            Assert.That(clock.Frame, Is.Zero);
            Assert.That(clock.Remainder, Is.Zero);
            clock.Advance(.1f);
            Assert.That(clock.Frame, Is.Zero, "The native branch is>, not>= at the stored Single constant.");
            Assert.That(clock.Remainder, Is.EqualTo(.1f));
            clock.Advance(1f / 1024);
            Assert.That(clock.Frame, Is.EqualTo(1));
            Assert.That(clock.Remainder, Is.EqualTo(1f / 1024).Within(1e-7f));

            // Quarter-second is an exact binary input. Independent decimal
            // remainder values allow less than1e-7s for Single subtraction.
            var hitched = new NativeWorldFireClock();
            hitched.Advance(.25f);
            Assert.That(hitched.Frame, Is.EqualTo(1), "No floor(total*10) or while-loop catch-up.");
            Assert.That(hitched.Remainder, Is.EqualTo(.15f).Within(1e-7f));
            hitched.Advance(0);
            Assert.That(hitched.Frame, Is.EqualTo(2), "Zero new time still consumes already retained debt.");
            Assert.That(hitched.Remainder, Is.EqualTo(.05f).Within(1e-7f));
            hitched.Advance(0);
            Assert.That(hitched.Frame, Is.EqualTo(2));
            Assert.That(hitched.Remainder, Is.EqualTo(.05f).Within(1e-7f));
        }

        [Test]
        public void SixteenCallbacksWrapTheFirstOwnerWithoutAdvancingTheSecondOwner()
        {
            var first = new NativeWorldFireClock();
            var second = new NativeWorldFireClock();
            for (int index = 1; index <= 15; index++)
            {
                first.Advance(1f / 8);
                Assert.That(first.Frame, Is.EqualTo(index));
            }
            first.Advance(1f / 8);
            Assert.That(first.Frame, Is.Zero, "Exactly sixteen one-step callbacks wrap to native frame0.");
            Assert.That(first.Remainder, Is.EqualTo(.4f).Within(5e-7f),
                "Two seconds admitted minus sixteen stored Single .1 intervals; no debt reset at wrap.");
            Assert.That(second.Frame, Is.Zero);
            Assert.That(second.Remainder, Is.Zero);
            second.Advance(.1f);
            Assert.That(second.Frame, Is.Zero);
            first.Advance(0);
            Assert.That(first.Frame, Is.EqualTo(1));
            Assert.That(second.Frame, Is.Zero);
            Assert.That(second.Remainder, Is.EqualTo(.1f), "Clocks must not share frame or accumulator state.");
        }

        [Test]
        public void InvalidInputsAreRejectedWithoutChangingAnAlreadyRunningClock()
        {
            var clock = new NativeWorldFireClock();
            clock.Advance(.25f);
            int frame = clock.Frame;
            float remainder = clock.Remainder;
            foreach (float delta in new[] { -.125f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(delta));
                Assert.That(clock.Frame, Is.EqualTo(frame));
                Assert.That(clock.Remainder, Is.EqualTo(remainder));
            }

#if PAL3
            Assert.Throws<ArgumentOutOfRangeException>(() => NativeWorldFireProfile.From(5));
#elif PAL3A
            Assert.Throws<ArgumentOutOfRangeException>(() => NativeWorldFireProfile.From(6));
#endif
            Assert.Throws<ArgumentOutOfRangeException>(() => NativeWorldFireProfile.From(uint.MaxValue));
        }
    }
}
