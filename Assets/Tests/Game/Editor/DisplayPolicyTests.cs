// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using System.Linq;
    using Engine.Display;
    using NUnit.Framework;
    using Settings;

    public sealed class DisplayPolicyTests
    {
        private static DisplayCapabilities Mobile(params double[] rates) =>
            new(DisplayPlatformKind.Android, rates[0], rates.Select((rate, i) => new DisplayMode(i + 1, rate)));

        [TestCase(60, 60)]
        [TestCase(59.94, 60)]
        [TestCase(59, 59)]
        [TestCase(119.88, 120)]
        [TestCase(143.98, 144)]
        [TestCase(239.76, 240)]
        [TestCase(double.NaN, 60)]
        [TestCase(double.PositiveInfinity, 60)]
        public void NominalRatesPreserveFractionalDisplayFamilies(double input, int expected) =>
            Assert.That(FrameRatePolicy.NominalRate(input), Is.EqualTo(expected));

        [Test]
        public void MobileOptionsDependOnModesRatherThanTheCurrentlyActiveRate()
        {
            Assert.That(FrameRatePolicy.AvailableRates(Mobile(90)), Is.EqualTo(new[] { -1, 30, 60, 90 }));
            Assert.That(FrameRatePolicy.Resolve(Mobile(90), 60, 0).PresentationRate, Is.EqualTo(45));
            Assert.That(FrameRatePolicy.AvailableRates(Mobile(60)), Is.EqualTo(new[] { -1, 30, 60 }));
            Assert.That(FrameRatePolicy.AvailableRates(Mobile(60, 90)), Is.EqualTo(new[] { -1, 30, 60, 90 }));
            Assert.That(FrameRatePolicy.AvailableRates(Mobile(60, 120)), Is.EqualTo(new[] { -1, 30, 60, 120 }));
            Assert.That(FrameRatePolicy.AvailableRates(Mobile(60, 90, 120)), Is.EqualTo(new[] { -1, 30, 60, 90, 120 }));
            Assert.That(FrameRatePolicy.AvailableRates(Mobile(60, 120, 144)), Is.EqualTo(new[] { -1, 30, 60, 120, 144 }));
            Assert.That(FrameRatePolicy.AvailableRates(Mobile(60, 165)), Is.EqualTo(new[] { -1, 30, 60, 165 }));
        }

        [TestCase(120)]
        [TestCase(119.88)]
        public void ProMotionOffersAndSubmitsNinetyAsACap(double maximum)
        {
            var ios = new DisplayCapabilities(DisplayPlatformKind.IOS, maximum, new[] { new DisplayMode(0, maximum, false) });
            IReadOnlyList<int> rates = FrameRatePolicy.AvailableRates(ios);
            Assert.That(rates, Is.EqualTo(new[] { -1, 30, 60, 90, 120 }));
            Assert.That(FrameRatePolicy.NextRate(rates, 60), Is.EqualTo(90));
            Assert.That(FrameRatePolicy.NextRate(rates, 90), Is.EqualTo(120));
            FrameRatePlan plan = FrameRatePolicy.Resolve(ios, 90, 1);
            Assert.That(plan.FrameRate, Is.EqualTo(90));
            Assert.That(plan.VSyncCount, Is.Zero);
            Assert.That(plan.Mode.RefreshRate, Is.EqualTo(maximum));
            Assert.That(plan.PresentationRate, Is.EqualTo(60), "Use conservative pacing for adaptive quality.");
            Assert.That(FrameRatePolicy.Resolve(ios, 40, 1).FrameRate, Is.EqualTo(40), "Explicit legacy targets still adapt.");
        }

        [Test]
        public void SavedNinetyCapSurvivesAnIosRefreshLimitAndResume()
        {
            var platform = new FakePlatform { Capabilities = new DisplayCapabilities(DisplayPlatformKind.IOS, 60, null) };
            using var display = new DisplayController(platform);
            display.Update(0, 90, 1);
            Assert.That(display.AvailableRates, Is.EqualTo(new[] { -1, 30, 60 }));
            Assert.That(display.Plan.FrameRate, Is.EqualTo(60));
            platform.Capabilities = new DisplayCapabilities(DisplayPlatformKind.IOS, 120, null);
            display.Invalidate();
            display.Update(.1, 90, 1);
            Assert.That(display.AvailableRates.Contains(90), Is.True);
            Assert.That(display.Plan.FrameRate, Is.EqualTo(90));
            Assert.That(display.AdaptedFrameRate, Is.EqualTo(60));
            display.Update(.2, -1, 1);
            Assert.That(display.Plan.FrameRate, Is.EqualTo(120));
            platform.Capabilities = new DisplayCapabilities(DisplayPlatformKind.IOS, 60, null);
            display.Update(2, 90, 1);
            Assert.That(display.AvailableRates.Contains(90), Is.False);
            Assert.That(display.Plan.FrameRate, Is.EqualTo(60));
        }

        [Test]
        public void UnsupportedMobileCapChoosesTheHighestAchievableRateThenTheLowestDisplayRate()
        {
            FrameRatePlan plan = FrameRatePolicy.Resolve(Mobile(60, 100, 120), 90, 0);
            Assert.That(plan.FrameRate, Is.EqualTo(60));
            Assert.That(plan.Mode.RefreshRate, Is.EqualTo(60));
            plan = FrameRatePolicy.Resolve(Mobile(60, 120), 90, 0);
            Assert.That(plan.FrameRate, Is.EqualTo(60));
            Assert.That(plan.Mode.RefreshRate, Is.EqualTo(60), "120 Hz buys no extra rendered frames here.");
            plan = FrameRatePolicy.Resolve(Mobile(60, 144), 90, 0);
            Assert.That(plan.FrameRate, Is.EqualTo(72));
            Assert.That(plan.Mode.RefreshRate, Is.EqualTo(144));
        }

        [TestCase(59.94, 60, 60)]
        [TestCase(119.88, 120, 120)]
        public void ExactModesWinWithinTheSameNominalRefreshFamily(double fractional, double exact, int cap)
        {
            Assert.That(FrameRatePolicy.Resolve(Mobile(fractional, exact), cap, 0).Mode.RefreshRate, Is.EqualTo(exact));
            Assert.That(FrameRatePolicy.Resolve(Mobile(exact, fractional), cap, 0).Mode.RefreshRate, Is.EqualTo(exact));
        }

        [Test]
        public void FractionalPresentationUsesACeilUnityTargetWithoutAnExtraDivision()
        {
            FrameRatePlan plan = FrameRatePolicy.Resolve(Mobile(60, 165), 120, 0);
            Assert.That(plan.PresentationRate, Is.EqualTo(82.5));
            Assert.That(plan.FrameRate, Is.EqualTo(83));
            Assert.That(FrameRatePolicy.MobileFrameRate(plan.FrameRate, 165), Is.EqualTo(82.5));
        }

        [TestCase(90, 120, 60)]
        [TestCase(120, 144, 72)]
        [TestCase(120, 165, 82.5)]
        [TestCase(60, 90, 45)]
        [TestCase(60, 59.94, 60)]
        [TestCase(30, 59.4, 29.7)]
        [TestCase(-1, 59.4, 59.4)]
        [TestCase(-1, 240, 240)]
        public void MobilePacingPreservesFractionalPresentationRates(int cap, double refresh, double expected) =>
            Assert.That(FrameRatePolicy.MobileFrameRate(cap, refresh), Is.EqualTo(expected));

        [TestCase(DisplayPlatformKind.Android, 144)]
        [TestCase(DisplayPlatformKind.IOS, 120)]
        [TestCase(DisplayPlatformKind.Desktop, 165)]
        public void FollowDisplayAlwaysProducesAConcreteTargetWithoutTheOld120Cap(DisplayPlatformKind platform, int maximum)
        {
            var capabilities = new DisplayCapabilities(platform, maximum, new[] { new DisplayMode(1, maximum) });
            Assert.That(FrameRatePolicy.Resolve(capabilities, -1, 0).FrameRate, Is.EqualTo(maximum));
        }

        [TestCase(60, 30, true, 2)]
        [TestCase(120, 60, true, 2)]
        [TestCase(120, 30, true, 4)]
        [TestCase(144, 60, true, 0)]
        [TestCase(239.984, 180, true, 0)]
        [TestCase(239.984, 60, true, 4)]
        [TestCase(239.984, 240, true, 1)]
        [TestCase(120, 60, false, 0)]
        [TestCase(144, 144, false, 1)]
        [TestCase(59.94, 60, false, 1)]
        public void DesktopSyncRespectsTheCapAndBackendSupport(double refresh, int cap, bool dividedSync, int expectedVSync)
        {
            var capabilities = new DisplayCapabilities(DisplayPlatformKind.Desktop, refresh, null, dividedSync);
            FrameRatePlan plan = FrameRatePolicy.Resolve(capabilities, cap, 1);
            Assert.That(plan.VSyncCount, Is.EqualTo(expectedVSync));
            Assert.That(plan.FrameRate, Is.LessThanOrEqualTo(cap));
            Assert.That(plan.FrameRate, Is.GreaterThan(0));
        }

        [TestCase(165, -1, 2, 82.5)]
        [TestCase(239.984, 60, 1, 59.996)]
        [TestCase(239.984, 180, 1, 180)]
        public void DesktopPresentationUsesRefreshIntervalsOnlyWhileSynchronized(double refresh, int cap, int sync, double expected)
        {
            var platform = new FakePlatform { Capabilities = new DisplayCapabilities(DisplayPlatformKind.Desktop, refresh, null, true) };
            using var display = new DisplayController(platform);
            display.Update(0, cap, sync);
            Assert.That(display.Plan.PresentationRate, Is.EqualTo(expected).Within(.0001));
            Assert.That(display.AdaptedFrameRate, Is.EqualTo(expected).Within(.0001));
        }

        [Test]
        public void DesktopCapsDoNotRequireMobileIntegerDivisors()
        {
            var capabilities = new DisplayCapabilities(DisplayPlatformKind.Desktop, 144, null);
            Assert.That(FrameRatePolicy.AvailableRates(capabilities), Is.EqualTo(new[] { -1, 30, 60, 90, 120, 144 }));
            Assert.That(FrameRatePolicy.Resolve(capabilities, 90, 1).FrameRate, Is.EqualTo(90));
            Assert.That(FrameRatePolicy.Resolve(capabilities, -1, 0).FrameRate, Is.EqualTo(144));
        }

        [Test]
        public void MenuCycleAlwaysReturnsToAutomaticAndCanLeaveAnUnavailableSavedPreference()
        {
            IReadOnlyList<int> rates = FrameRatePolicy.AvailableRates(Mobile(60, 120));
            Assert.That(FrameRatePolicy.NextRate(rates, -1), Is.EqualTo(30));
            Assert.That(FrameRatePolicy.NextRate(rates, 120), Is.EqualTo(-1));
            Assert.That(FrameRatePolicy.NextRate(rates, 90), Is.EqualTo(120));
            Assert.That(FrameRatePolicy.NextRate(rates, 240), Is.EqualTo(-1));
        }

        [Test]
        public void ControllerPollsAtLowFrequencyAndReappliesAfterInvalidation()
        {
            var platform = new FakePlatform { Capabilities = Mobile(60, 120) };
            using var controller = new DisplayController(platform);
            controller.Update(0, 90, 0);
            Assert.That(controller.Plan.FrameRate, Is.EqualTo(60));
            for (int frame = 1; frame < 60; frame++)
                controller.Update(frame / 60d, 90, 0);
            Assert.That(platform.Reads, Is.EqualTo(1));
            Assert.That(platform.Requests, Is.EqualTo(1));
            platform.Capabilities = Mobile(60, 90, 120);
            controller.Update(1, 90, 0);
            Assert.That(controller.Plan.FrameRate, Is.EqualTo(90));
            Assert.That(platform.Requests, Is.EqualTo(2));
            controller.Invalidate();
            controller.Update(1.1, 90, 0);
            Assert.That(platform.Invalidations, Is.EqualTo(1));
            Assert.That(platform.Reads, Is.EqualTo(3));
            Assert.That(platform.Requests, Is.EqualTo(3));
            controller.Dispose();
            controller.Update(2, 30, 0);
            Assert.That(platform.Disposals, Is.EqualTo(1));
            Assert.That(platform.Requests, Is.EqualTo(3));
        }

        [Test]
        public void ControllerRespondsToCrossDisplayAndSystemRateChangesWithoutOverwritingPreference()
        {
            var platform = new FakePlatform { Capabilities = Mobile(60, 120) };
            using var controller = new DisplayController(platform);
            controller.Update(0, -1, 0);
            Assert.That(controller.Plan.FrameRate, Is.EqualTo(120));
            Assert.That(controller.AdaptedFrameRate, Is.EqualTo(60), "A posted preference is not a confirmed display switch.");
            platform.Capabilities = new DisplayCapabilities(DisplayPlatformKind.Desktop, 165, null);
            controller.Update(1, -1, 0);
            Assert.That(controller.Plan.FrameRate, Is.EqualTo(165));
            platform.Capabilities = new DisplayCapabilities(DisplayPlatformKind.Desktop, 60, null);
            controller.Update(2, -1, 0);
            Assert.That(controller.Plan.FrameRate, Is.EqualTo(60));
        }

        [Test]
        public void ControllerStartsWithPlatformCapabilitiesWithoutASecondInitialRead()
        {
            var platform = new FakePlatform { Capabilities = new DisplayCapabilities(DisplayPlatformKind.IOS, 120, null) };
            using var controller = new DisplayController(platform);
            Assert.That(controller.Capabilities.CanConfigureVSync, Is.False);
            Assert.That(controller.Plan.FrameRate, Is.EqualTo(120));
            Assert.That(platform.Reads, Is.EqualTo(1));
            controller.Update(0, -1, 0);
            Assert.That(platform.Reads, Is.EqualTo(1));
        }

        [Test]
        public void ReportingNoiseDoesNotNotifyButRealDisplayChangesStillDo()
        {
            var platform = new FakePlatform { Capabilities = new DisplayCapabilities(DisplayPlatformKind.Desktop, 59.94, null) };
            using var controller = new DisplayController(platform);
            int notifications = 0;
            controller.Changed += () => notifications++;
            controller.Update(0, -1, 1);
            platform.Capabilities = new DisplayCapabilities(DisplayPlatformKind.Desktop, 59.940059, null);
            controller.Update(1, -1, 1);
            Assert.That(notifications, Is.EqualTo(1));
            platform.Capabilities = new DisplayCapabilities(DisplayPlatformKind.Desktop, 60, null);
            controller.Update(2, -1, 1);
            Assert.That(notifications, Is.EqualTo(2), "Do not collapse all rates to a nominal family.");
            platform.Capabilities = new DisplayCapabilities(DisplayPlatformKind.Desktop, 75, null);
            controller.Update(3, -1, 1);
            Assert.That(notifications, Is.EqualTo(3));
            Assert.That(controller.Plan.FrameRate, Is.EqualTo(75));
        }

        [TestCase(false, 0, 60)]
        [TestCase(true, 2, 60)]
        public void ExplicitDividedSyncFallsBackToTheSameSoftwareRate(bool dividedSync, int expectedVSync, int expectedRate)
        {
            var capabilities = new DisplayCapabilities(DisplayPlatformKind.Desktop, 120, null, dividedSync);
            FrameRatePlan plan = FrameRatePolicy.Resolve(capabilities, -1, 2);
            Assert.That(plan.FrameRate, Is.EqualTo(expectedRate));
            Assert.That(plan.VSyncCount, Is.EqualTo(expectedVSync));
        }

        [Test]
        public void AdaptiveTransitionsDiscardPartialWindowsButKeepTheCurrentPreset()
        {
            var adaptive = new AdaptiveResolution();
            using var display = new DisplayController(new FakePlatform { Capabilities = Mobile(60) });
            display.Update(0, 60, 0);
            void Sample(int frames, int rate)
            {
                for (int i = 0; i < frames; i++)
                    adaptive.Sample(1d / rate, display);
            }

            Sample(40, 30);
            adaptive.ResetSamples();
            Sample(40, 30);
            Assert.That(adaptive.Quality, Is.EqualTo(UpscalingQuality.Quality));
            Sample(25, 30);
            Assert.That(adaptive.Quality, Is.EqualTo(UpscalingQuality.Balanced));

            Sample(490, 60);
            adaptive.ResetSamples();
            Sample(250, 60);
            Assert.That(adaptive.Quality, Is.EqualTo(UpscalingQuality.Balanced));
            Sample(370, 60);
            Assert.That(adaptive.Quality, Is.EqualTo(UpscalingQuality.Quality));
        }

        [Test]
        public void AdaptiveRequiresSustainedLoadThenLongerRecovery()
        {
            var adaptive = new AdaptiveResolution();
            using var display = new DisplayController(new FakePlatform { Capabilities = Mobile(60) });
            display.Update(0, 60, 0);
            for (int i = 0; i < 10; i++)
            {
                for (int j = 0; j < 30; j++)
                    adaptive.Sample(1d / 30, display);
                adaptive.Sample(.5, display);
            }
            Assert.That(adaptive.Quality, Is.EqualTo(UpscalingQuality.Quality));
            // Stop exactly at the drop. Slow frames left in the next window
            // would delay recovery by a window even after frame rate improves.
            for (int i = 0; i < 65 && adaptive.Quality == UpscalingQuality.Quality; i++)
                adaptive.Sample(1d / 30, display);
            Assert.That(adaptive.Quality, Is.EqualTo(UpscalingQuality.Balanced));
            for (int i = 0; i < 300; i++)
                adaptive.Sample(1d / 60, display);
            Assert.That(adaptive.Quality, Is.EqualTo(UpscalingQuality.Balanced));
            for (int i = 0; i < 350; i++)
                adaptive.Sample(1d / 60, display);
            Assert.That(adaptive.Quality, Is.EqualTo(UpscalingQuality.Quality));
            display.Update(20, 30, 0);
            for (int i = 0; i < 150; i++)
                adaptive.Sample(1d / 30, display);
            Assert.That(adaptive.Quality, Is.EqualTo(UpscalingQuality.Quality));
        }

        [Test]
        public void AdaptiveWaitsForTheRequestedRefreshModeToBecomeActive()
        {
            var platform = new FakePlatform { Capabilities = Mobile(60, 120) };
            using var display = new DisplayController(platform);
            display.Update(0, 120, 0);
            Assert.That(display.Plan.FrameRate, Is.EqualTo(120));
            var adaptive = new AdaptiveResolution();
            for (int i = 0; i < 360; i++)
                adaptive.Sample(1d / 60, display);
            Assert.That(adaptive.Quality, Is.EqualTo(UpscalingQuality.Quality));

            platform.Capabilities = Mobile(120, 60);
            display.Update(6, 120, 0);
            for (int i = 0; i < 130; i++)
                adaptive.Sample(1d / 60, display);
            Assert.That(adaptive.Quality, Is.EqualTo(UpscalingQuality.Balanced));
        }

        private sealed class FakePlatform : IDisplayPlatform
        {
            public DisplayCapabilities Capabilities;
            public int Reads;
            public int Requests;
            public int Invalidations;
            public int Disposals;

            public DisplayCapabilities ReadCapabilities()
            {
                Reads++;
                return Capabilities;
            }

            public void Apply(FrameRatePlan plan) => Requests++;

            public void Invalidate() => Invalidations++;

            public void Dispose() => Disposals++;
        }
    }
}
