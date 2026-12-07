// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.EventSystems;

    public sealed class MiniGameDebugIsolationTests
    {
        [Test]
        public void MiniGameDriverExternalPauseClearsHeldInputDropsResumeFrameAndPreservesClamping()
        {
            var host = new GameObject("MiniGameDriverExternalPauseTest");
            try
            {
                var driver = host.AddComponent<MiniGameDriver>();
                var deltas = new List<float>();
                int pauseNotifications = 0;
                int resumeSteps = 0;
                bool debugging = false;
                driver.IsExternallyPaused = () => debugging;
                driver.Step = deltas.Add;
                driver.ResumeStep = () => resumeSteps++;
                driver.Paused = () => pauseNotifications++;

                driver.Pump(0.02f, 0.33333334f);
                Assert.That(deltas, Is.EqualTo(new[] { 0.02f }).Within(1e-6f));
                Assert.That(pauseNotifications, Is.Zero);
                Assert.That(resumeSteps, Is.Zero);

                // Entering external pause clears held input once and stops live steps.
                debugging = true;
                driver.Pump(0.05f, 0.33333334f);
                driver.Pump(10f, 0.33333334f);
                Assert.That(pauseNotifications, Is.EqualTo(1));
                Assert.That(deltas.Count, Is.EqualTo(1));
                Assert.That(resumeSteps, Is.Zero);

                // First frame after leaving external pause invokes ResumeStep (0f, suppressed input)
                // instead of forwarding stale device edges or a multi-second delta spike.
                debugging = false;
                driver.Pump(12f, 0.33333334f);
                Assert.That(resumeSteps, Is.EqualTo(1));
                Assert.That(deltas.Count, Is.EqualTo(1));

                // Subsequent frames resume normal clamped single-callback delivery.
                driver.Pump(0.025f, 0.33333334f);
                driver.Pump(5f, 0.33333334f);
                Assert.That(deltas, Is.EqualTo(new[] { 0.02f, 0.025f, 0.1f }).Within(1e-6f));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void MiniGameButtonBlocksDownClickAndSubmitWhileBlockedAndDropsStaleRelease()
        {
            var host = new GameObject("MiniGameButtonDebugTest", typeof(RectTransform));
            try
            {
                var button = host.AddComponent<MiniGameButton>();
                bool blocked = true;
                int clicks = 0;
                button.IsInputBlocked = () => blocked;
                button.PressOnPointerDown = () => true;
                button.onClick.AddListener(() => clicks++);

                var press = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    pointerId = 19,
                };
                button.OnPointerDown(press);
                button.OnPointerClick(press);
                button.OnSubmit(new BaseEventData(null));
                Assert.That(clicks, Is.Zero, "Blocked MiniGameButton must reject down, click, and submit.");

                // Start a press during debug, release after debug closes: stale pointerId must stay suppressed.
                var stale = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    pointerId = 23,
                };
                button.OnPointerDown(stale);
                blocked = false;
                button.OnPointerClick(stale);
                Assert.That(clicks, Is.Zero, "Pointer pressed while blocked must not click after unblock.");

                // Fresh press after unblock fires normally.
                var fresh = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    pointerId = 23,
                };
                button.PressOnPointerDown = () => false;
                button.OnPointerDown(fresh);
                button.OnPointerClick(fresh);
                Assert.That(clicks, Is.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void MiniGamePointerBlocksPressAndMoveWhenBlockedWhileStillAllowingRelease()
        {
            var host = new GameObject("MiniGamePointerDebugTest", typeof(RectTransform));
            try
            {
                var pointer = host.AddComponent<MiniGamePointer>();
                bool blocked = false;
                int presses = 0;
                int releases = 0;
#if PAL3
                int moves = 0;
                pointer.Moved = _ => moves++;
#elif PAL3A
                // PAL3A builds omit MiniGamePointer hover/move callbacks.
#endif
                pointer.IsInputBlocked = () => blocked;
                pointer.Pressed = _ => presses++;
                pointer.Released = () => releases++;

                var input = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                };
                pointer.OnPointerDown(input);
                Assert.That(presses, Is.EqualTo(1));

                blocked = true;
                pointer.OnPointerDown(input);
#if PAL3
                pointer.OnPointerMove(input);
                Assert.That(moves, Is.Zero, "Blocked MiniGamePointer must ignore hover movement.");
#elif PAL3A
                // PAL3A builds omit MiniGamePointer.OnPointerMove.
#endif
                Assert.That(presses, Is.EqualTo(1), "Blocked MiniGamePointer must ignore pointer down.");

                pointer.OnPointerUp(input);
                Assert.That(releases, Is.EqualTo(1), "Release must remain allowed while blocked so held inputs clear.");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
