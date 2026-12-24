// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Display.Tests
{
    using System;
    using Engine.Display;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class AndroidBridgeTests
    {
        [SetUp]
        public void Reset() => BridgeStub.Reset();

        private static FrameRatePlan Plan(int fps) => new(fps, 0, new DisplayMode(2, 120));

        private static void Tick(AndroidDisplayPlatform platform, int fps = 120)
        {
            platform.ReadCapabilities();
            platform.Apply(Plan(fps));
        }

        [Test]
        public void ControllerReceivesDisplayChangesDuringTheSubmissionCooldown()
        {
            using var controller = new DisplayController(new AndroidDisplayPlatform());
            controller.Update(0, -1, 0);
            Assert.That(BridgeStub.Requests, Is.EqualTo(1));
            BridgeStub.Complete(BridgeStub.Generation, true, true, 120);
            Time.realtimeSinceStartup = 1;
            controller.Update(1, -1, 0);
            Assert.That(controller.AdaptedFrameRate, Is.EqualTo(120));
            Assert.That(BridgeStub.Requests, Is.EqualTo(1));
            Assert.That(BridgeStub.Polls, Is.EqualTo(2));
        }

        [Test]
        public void ControllerInvalidationSubmitsOnlyTheLatestPlanOnce()
        {
            using var controller = new DisplayController(new AndroidDisplayPlatform());
            controller.Update(0, -1, 0);
            BridgeStub.Complete(BridgeStub.Generation, true, true, 90);
            BridgeStub.Snapshot = BridgeStub.Snapshot.Replace("[1,2]", "[11,12]").Replace("[60,120]", "[60,90]");
            controller.Invalidate();
            Time.realtimeSinceStartup = .1f;
            controller.Update(.1, -1, 0);
            Assert.That(BridgeStub.Requests, Is.EqualTo(2), "A refresh must not first resubmit the obsolete 120-Hz plan.");
            Assert.That(BridgeStub.Target, Is.EqualTo(90));
            Assert.That(BridgeStub.ModeId, Is.EqualTo(12));
            Assert.That(BridgeStub.Polls, Is.EqualTo(2), "Applying a plan must not perform a second capability read.");
        }

        [Test]
        public void CapabilityReadsDoNotSubmitAnExpiredRetryBeforeSelection()
        {
            using var platform = new AndroidDisplayPlatform();
            platform.Apply(Plan(120));
            Time.realtimeSinceStartup = 3;
            platform.ReadCapabilities();
            Assert.That(BridgeStub.Requests, Is.EqualTo(1));
            platform.Apply(Plan(60));
            Assert.That(BridgeStub.Requests, Is.EqualTo(2));
            Assert.That(BridgeStub.Target, Is.EqualTo(60));
        }

        [Test]
        public void QueriedModeZeroIsDistinctFromAnUnknownFallbackMode()
        {
            BridgeStub.Snapshot = "";
            using var controller = new DisplayController(new AndroidDisplayPlatform());
            controller.Update(0, -1, 0);
            Assert.That(controller.Plan.Mode.HasNativeId, Is.False);
            Assert.That(BridgeStub.Requests, Is.Zero);
            BridgeStub.Complete(0, false, false);
            BridgeStub.Snapshot = BridgeStub.Snapshot.Replace("[1,2]", "[0,2]");
            Time.realtimeSinceStartup = 1;
            controller.Update(1, 60, 0);
            Assert.That(controller.Plan.Mode.HasNativeId, Is.True);
            Assert.That(BridgeStub.Requests, Is.EqualTo(1));
            Assert.That(BridgeStub.ModeId, Is.Zero);
        }

        [Test]
        public void BackoffDiagnosticsAreThrottledWithTheNativeAttempts()
        {
            var warnings = new System.Collections.Generic.List<string>();
            using var platform = new AndroidDisplayPlatform(warnings.Add);
            BridgeStub.HasActivity = false;
            for (int tick = 0; tick < 30; tick++)
            {
                Time.realtimeSinceStartup = tick / 10f;
                platform.ReadCapabilities();
            }
            Assert.That(warnings.Count, Is.EqualTo(1));
            Assert.That(warnings[0], Does.Contain("Activity"));
            Time.realtimeSinceStartup = 3;
            platform.ReadCapabilities();
            Assert.That(warnings.Count, Is.EqualTo(2));
        }

        [Test]
        public void IncompleteReceiptDiagnosticsAreEmittedOnlyWhenRetrying()
        {
            var warnings = new System.Collections.Generic.List<string>();
            using var platform = new AndroidDisplayPlatform(warnings.Add);
            platform.Apply(Plan(120));
            BridgeStub.Complete(BridgeStub.Generation, false, true);
            Time.realtimeSinceStartup = 1;
            Tick(platform);
            Assert.That(warnings, Is.Empty);
            Time.realtimeSinceStartup = 3;
            Tick(platform);
            Assert.That(warnings.Count, Is.EqualTo(1));
            Assert.That(warnings[0], Does.Contain("window=False, surface=True"));
            Time.realtimeSinceStartup = 4;
            Tick(platform);
            Assert.That(warnings.Count, Is.EqualTo(1));
        }

        [Test]
        public void PersistentSurfaceFailureBacksOffUntilSuccessOrPreferenceChange()
        {
            var warnings = new System.Collections.Generic.List<string>();
            using var platform = new AndroidDisplayPlatform(warnings.Add);
            for (int second = 0; second <= 10; second++)
            {
                Time.realtimeSinceStartup = second;
                BridgeStub.Complete(BridgeStub.Generation, true, false);
                Tick(platform);
            }
            Assert.That(BridgeStub.Requests, Is.EqualTo(3), "Expected attempts at 0, 3 and 9 seconds.");
            Assert.That(warnings.Count, Is.EqualTo(1));
            BridgeStub.Complete(BridgeStub.Generation, true, true);
            Tick(platform);
            BridgeStub.Complete(BridgeStub.Generation, true, false);
            Tick(platform);
            Assert.That(BridgeStub.Requests, Is.EqualTo(4), "A recreated surface must recover immediately.");
            Time.realtimeSinceStartup = 13;
            Tick(platform);
            Assert.That(BridgeStub.Requests, Is.EqualTo(5));
            Tick(platform, 60);
            Assert.That(BridgeStub.Requests, Is.EqualTo(6));
            Assert.That(BridgeStub.Target, Is.EqualTo(60));
        }

        [Test]
        public void OldSuccessReceiptCannotSuppressANewPreference()
        {
            using var platform = new AndroidDisplayPlatform();
            platform.Apply(Plan(60));
            int first = BridgeStub.Generation;
            BridgeStub.Complete(first, true, true);
            Time.realtimeSinceStartup = 3;
            Tick(platform, 60);
            platform.Apply(Plan(120));
            Assert.That(BridgeStub.Requests, Is.EqualTo(2));
            Assert.That(BridgeStub.Target, Is.EqualTo(120));
            Assert.That(BridgeStub.Generation, Is.GreaterThan(first));
        }

        [Test]
        public void PostingWithoutAReceiptRetriesButACompletedRequestStopsSubmitting()
        {
            using var platform = new AndroidDisplayPlatform();
            platform.Apply(Plan(120));
            for (int tick = 1; tick < 30; tick++)
            {
                Time.realtimeSinceStartup = tick / 10f;
                Tick(platform);
            }
            Assert.That(BridgeStub.Requests, Is.EqualTo(1));
            Time.realtimeSinceStartup = 3;
            BridgeStub.Complete(BridgeStub.Generation, false, true);
            Tick(platform);
            Assert.That(BridgeStub.Requests, Is.EqualTo(2), "Window failure must not be cached as success.");
            BridgeStub.Complete(BridgeStub.Generation, true, true);
            Time.realtimeSinceStartup = 6;
            Tick(platform);
            Time.realtimeSinceStartup = 7;
            Tick(platform);
            Assert.That(BridgeStub.Requests, Is.EqualTo(2));
            Assert.That(platform.ReadCapabilities().Modes.Count, Is.EqualTo(2));
        }

        [Test]
        public void ARecreatedSurfaceCanInvalidateAPreviouslySuccessfulReceipt()
        {
            using var platform = new AndroidDisplayPlatform();
            platform.Apply(Plan(120));
            BridgeStub.Complete(BridgeStub.Generation, true, true);
            Time.realtimeSinceStartup = 3;
            Tick(platform);
            BridgeStub.Complete(BridgeStub.Generation, true, false);
            Time.realtimeSinceStartup = 4;
            Tick(platform);
            Assert.That(BridgeStub.Requests, Is.EqualTo(2));
        }

        [Test]
        public void MissingActivityUsesTheSameBackoffAsExceptions()
        {
            BridgeStub.HasActivity = false;
            using var platform = new AndroidDisplayPlatform();
            for (int frame = 0; frame < 120; frame++)
            {
                Time.realtimeSinceStartup = frame / 60f;
                Tick(platform);
            }
            Assert.That(BridgeStub.ActivityQueries, Is.EqualTo(1));
            BridgeStub.HasActivity = true;
            Time.realtimeSinceStartup = 3;
            platform.Apply(Plan(120));
            Assert.That(BridgeStub.Requests, Is.EqualTo(1));
        }

        [Test]
        public void FocusInvalidationCannotReuseThePreviousSuccessReceipt()
        {
            using var platform = new AndroidDisplayPlatform();
            platform.Apply(Plan(120));
            BridgeStub.Complete(BridgeStub.Generation, true, true);
            Time.realtimeSinceStartup = 3;
            Tick(platform);
            platform.Invalidate();
            Tick(platform);
            Assert.That(BridgeStub.Requests, Is.EqualTo(2));
        }

        [Test]
        public void NativeExceptionsRecoverAndDisposeClosesTheOwnedBridge()
        {
            var platform = new AndroidDisplayPlatform();
            BridgeStub.Throw = true;
            platform.Apply(Plan(120));
            Assert.That(BridgeStub.Requests, Is.Zero);
            BridgeStub.Throw = false;
            Time.realtimeSinceStartup = 3;
            Tick(platform);
            Assert.That(BridgeStub.Requests, Is.EqualTo(1));
            platform.Dispose();
            Assert.That(BridgeStub.Closes, Is.EqualTo(1));
        }
    }

    // Minimal JNI/time port doubles. The production Android adapter is compiled
    // unchanged, so its receipt and retry behavior is exercised directly.
    internal static class BridgeStub
    {
        internal static bool HasActivity;
        internal static bool Throw;
        internal static int ActivityQueries;
        internal static int Requests;
        internal static int Polls;
        internal static int ModeId;
        internal static int Generation;
        internal static float Target;
        internal static int Closes;
        internal static string Snapshot;

        internal static void Reset()
        {
            HasActivity = true;
            Throw = false;
            ActivityQueries = Requests = Polls = ModeId = Generation = Closes = 0;
            Target = 0;
            Time.realtimeSinceStartup = 0;
            Complete(0, false, false);
        }

        internal static void Complete(int generation, bool window, bool surface, int refresh = 60) =>
            Snapshot = "{\"modeIds\":[1,2],\"refreshRates\":[60,120],"
                + $"\"currentRefreshRate\":{refresh},"
                + $"\"completedGeneration\":{generation},\"windowApplied\":{window.ToString().ToLowerInvariant()},"
                + $"\"surfaceApplied\":{surface.ToString().ToLowerInvariant()}" + "}";
    }
}

namespace UnityEngine
{
    using System;
    using System.Text.Json;
    using Pal3.Display.Tests;

    public static class Time
    {
        public static float realtimeSinceStartup;
    }

    public static class JsonUtility
    {
        public static T FromJson<T>(string text) => JsonSerializer.Deserialize<T>(text,
            new JsonSerializerOptions { IncludeFields = true });
    }

    public class AndroidJavaObject : IDisposable
    {
        public AndroidJavaObject(string name) { }

        public T Call<T>(string name, params object[] arguments)
        {
            if (BridgeStub.Throw)
                throw new InvalidOperationException("Simulated JNI failure");
            BridgeStub.Polls++;
            return (T)(object)BridgeStub.Snapshot;
        }

        public void Call(string name, params object[] arguments)
        {
            if (BridgeStub.Throw)
                throw new InvalidOperationException("Simulated JNI failure");
            if (name == "request")
            {
                BridgeStub.Requests++;
                BridgeStub.Generation = (int)arguments[1];
                BridgeStub.ModeId = (int)arguments[2];
                BridgeStub.Target = (float)arguments[4];
            }
            if (name == "close")
                BridgeStub.Closes++;
        }

        public void Dispose() { }
    }

    public sealed class AndroidJavaClass : AndroidJavaObject
    {
        public AndroidJavaClass(string name) : base(name) { }

        public T GetStatic<T>(string name) where T : class
        {
            BridgeStub.ActivityQueries++;
            return BridgeStub.HasActivity ? (T)(object)new AndroidJavaObject("activity") : null;
        }
    }
}
