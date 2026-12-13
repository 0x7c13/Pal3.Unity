// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Input;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.InputSystem;

    public sealed class GamepadFeedbackTests
    {
        internal sealed class RecordingGamepad : Gamepad
        {
            internal Vector2 Motors
            {
                get; private set;
            }

            public override void SetMotorSpeeds(float lowFrequency, float highFrequency)
            {
                Motors = new Vector2(lowFrequency, highFrequency);
            }

            public override void ResetHaptics()
            {
                Motors = Vector2.zero;
            }
        }

        private RecordingGamepad _pad;

        [SetUp]
        public void AddPad()
        {
            InputSystem.RegisterLayout<RecordingGamepad>();
            _pad = InputSystem.AddDevice<RecordingGamepad>();
        }

        [TearDown]
        public void RemovePad()
        {
            if (_pad.added)
            {
                InputSystem.RemoveDevice(_pad);
            }
            InputSystem.RemoveLayout(nameof(RecordingGamepad));
        }

        [Test]
        public void OnlyActivePadPulsesAndCriticalHitsLastLonger()
        {
            using var feedback = new GamepadFeedback();
            feedback.Update(true, 1);
            feedback.Hit(false);
            Assert.That(_pad.Motors, Is.EqualTo(Vector2.zero));
            feedback.SelectDevice(_pad);
            feedback.Hit(false);
            float normal = _pad.Motors.magnitude;
            Assert.That(normal, Is.Positive);
            feedback.Hit(true);
            feedback.Hit(false);
            feedback.Update(true, 1.08);
            Assert.That(_pad.Motors.magnitude, Is.GreaterThan(normal));
            feedback.Update(true, 1.15);
            Assert.That(_pad.Motors, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void ShakeIsBoundedAndPauseDisableSwitchAndDisposeStopMotors()
        {
            var feedback = new GamepadFeedback();
            using (feedback)
            {
                feedback.SelectDevice(_pad);
                feedback.Hit(true);
                Assert.That(_pad.Motors, Is.EqualTo(Vector2.zero));
                feedback.Update(true, 2);
                feedback.Shake(20);
                Assert.That(_pad.Motors.magnitude, Is.Positive);
                feedback.Update(true, 2.31);
                Assert.That(_pad.Motors, Is.EqualTo(Vector2.zero));
                feedback.Hit(true);
                feedback.SetPaused(true);
                feedback.Hit(true);
                Assert.That(_pad.Motors, Is.EqualTo(Vector2.zero));
                feedback.SetPaused(false);
                feedback.Hit(true);
                feedback.Update(false, 2.32);
                Assert.That(_pad.Motors, Is.EqualTo(Vector2.zero));
                feedback.Update(true, 3);
                feedback.Hit(true);
                feedback.SelectDevice(null);
                Assert.That(_pad.Motors, Is.EqualTo(Vector2.zero));
                feedback.SelectDevice(_pad);
                feedback.Hit(true);
                Assert.That(_pad.Motors.magnitude, Is.Positive);
            }
            Assert.That(_pad.Motors, Is.EqualTo(Vector2.zero));
        }

    }
}
