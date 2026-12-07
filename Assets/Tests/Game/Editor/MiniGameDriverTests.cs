// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using System.Reflection;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.EventSystems;

    public sealed class MiniGameDriverTests
    {
        [TestCase("OnApplicationFocus", false)]
        [TestCase("OnApplicationPause", true)]
        public void HeldPointerReleasesOnFocusLossOrPauseAndCanBePressedAgain(string message, bool losesInput)
        {
            var host = new GameObject("MiniGameHeldPointer", typeof(RectTransform));
            try
            {
                var pointer = host.AddComponent<MiniGamePointer>();
                MethodInfo lifecycle = typeof(MiniGamePointer).GetMethod(message, BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(lifecycle, Is.Not.Null);
                Vector2 held = Vector2.zero;
                int releases = 0;
                pointer.Pressed = _ => held = Vector2.left;
                pointer.Released = () =>
                {
                    held = Vector2.zero;
                    releases++;
                };
                var input = new PointerEventData(null) { button = PointerEventData.InputButton.Left };
                pointer.OnPointerDown(input);
                Assert.That(held, Is.EqualTo(Vector2.left));
                lifecycle.Invoke(pointer, new object[] { !losesInput });
                Assert.That(held, Is.EqualTo(Vector2.left));
                Assert.That(releases, Is.Zero);

                lifecycle.Invoke(pointer, new object[] { losesInput });
                Assert.That(held, Is.EqualTo(Vector2.zero));
                Assert.That(releases, Is.EqualTo(1));
                lifecycle.Invoke(pointer, new object[] { !losesInput });
                pointer.OnPointerDown(input);
                Assert.That(held, Is.EqualTo(Vector2.left));
                pointer.OnPointerUp(input);
                Assert.That(held, Is.EqualTo(Vector2.zero));
                Assert.That(releases, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void LivePumpClampsHitchesToMaxStepAndMaximumDeltaTimeWithSingleCallbackPerFrame()
        {
            var host = new GameObject("MiniGameDriverTest");
            try
            {
                var driver = host.AddComponent<MiniGameDriver>();
                var deltas = new List<float>();
                driver.Step = deltas.Add;

                driver.Pump(0.016f, 0.33333334f);
                driver.Pump(15f, 0.33333334f);
                driver.Pump(0.08f, 0.05f);
                driver.Pump(float.NaN, 0.33333334f);
                driver.Pump(float.PositiveInfinity, 0.33333334f);
                driver.Pump(-0.5f, 0.33333334f);

                Assert.That(deltas, Is.EqualTo(new[] { 0.016f, 0.1f, 0.05f, 0f, 0f, 0f }).Within(1e-6f));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ApplicationPauseClearsHeldInputStopsAdvancingAndZerosFirstResumedFrame()
        {
            var host = new GameObject("MiniGameDriverPauseTest");
            try
            {
                var driver = host.AddComponent<MiniGameDriver>();
                var deltas = new List<float>();
                int pauseNotifications = 0;
                driver.Step = deltas.Add;
                driver.Paused = () => pauseNotifications++;

                // Unpaired resume when never paused must not zero a normal frame.
                driver.OnApplicationPause(false);
                driver.Pump(0.02f, 0.33333334f);
                Assert.That(pauseNotifications, Is.Zero);
                Assert.That(deltas, Is.EqualTo(new[] { 0.02f }).Within(1e-6f));

                // Pause notifies held-direction reset and suppresses steps while paused.
                driver.OnApplicationPause(true);
                Assert.That(pauseNotifications, Is.EqualTo(1));
                driver.Pump(5f, 0.33333334f);
                driver.Pump(0.016f, 0.33333334f);
                Assert.That(deltas.Count, Is.EqualTo(1));

                // First frame after resume delivers 0f regardless of elapsed suspend spike;
                // subsequent frames resume normal clamped single-callback delivery.
                driver.OnApplicationPause(false);
                driver.Pump(12.5f, 0.33333334f);
                driver.Pump(0.025f, 0.33333334f);
                driver.Pump(8f, 0.33333334f);

                Assert.That(deltas, Is.EqualTo(new[] { 0.02f, 0f, 0.025f, 0.1f }).Within(1e-6f));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
