// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Threading;
    using NUnit.Framework;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
#if UNITY_EDITOR || UNITY_STANDALONE || UNITY_WSA
    using UnityEngine.InputSystem.DualShock;
    using UnityEngine.InputSystem.DualShock.LowLevel;
#endif
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class StartupNoticeScope : System.IDisposable
        {
            private readonly InputSettings.BackgroundBehavior _background = InputSystem.settings.backgroundBehavior;
            private readonly InputSettings.EditorInputBehaviorInPlayMode _editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            private readonly Canvas _canvas;
            private readonly TextMeshProUGUI _body;

            internal StartupNoticeScope()
            {
                var prefab = Resources.Load<GameObject>("Prefabs/Resource Initializer");
                _canvas = Object.Instantiate(prefab.GetComponentInChildren<Canvas>());
                var template = _canvas.GetComponentInChildren<TextMeshProUGUI>();
                template.StartCoroutine(UI.StartupNotice.Show(template, CancellationToken.None));
                _body = _canvas.transform.Find("Startup Notice/Notice Text").GetComponent<TextMeshProUGUI>();
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            }

            internal void AssertPage(string text)
            {
                Assert.That(_body != null && _body.isActiveAndEnabled, Is.True, "Notice closed before the next press.");
                Assert.That(_body.text, Does.Contain(text));
                Assert.That(_body.fontStyle, Is.EqualTo(FontStyles.Normal));
                Assert.That(_body.text, Does.Not.Contain("<b>"));
            }

            internal void AssertClosed()
            {
                Assert.That(_body == null || !_body.isActiveAndEnabled, Is.True);
            }

            public void Dispose()
            {
                InputSystem.settings.backgroundBehavior = _background;
                InputSystem.settings.editorInputBehaviorInPlayMode = _editorInput;
                Object.Destroy(_canvas.gameObject);
            }
        }

        // Let the notice coroutine observe the event and another frame with the same button held.
        private static IEnumerator SendNoticeInput<T>(InputDevice device, T state) where T : struct, IInputStateTypeInfo
        {
            InputSystem.QueueStateEvent(device, state);
            yield return NaturalOpeningInputUpdate();
            yield return null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator StartupNoticeWaitsForMouseAndTouchWithoutTimeout()
        {
            using var notice = new StartupNoticeScope();
            var mouse = CreateTestDevice<Mouse>();
            var touch = CreateTestDevice<Touchscreen>();
            // Guard against reintroducing 25 s and 6 s page timeouts.
            yield return new WaitForSecondsRealtime(26f);
            notice.AssertPage("用户须知");
            yield return SendNoticeInput(mouse, new MouseState().WithButton(MouseButton.Left));
            notice.AssertPage("抵制不良游戏");
            yield return SendNoticeInput(mouse, new MouseState());
            yield return new WaitForSecondsRealtime(7f);
            notice.AssertPage("抵制不良游戏");
            yield return SendNoticeInput(touch, new TouchState
            {
                touchId = 1,
                phase = UnityEngine.InputSystem.TouchPhase.Began,
                position = new Vector2(100, 100)
            });
            notice.AssertClosed();
        }

        [UnityTest]
        public IEnumerator StartupNoticeIgnoresStickMotionAndRequiresFreshButtonPresses()
        {
            var pad = CreateTestDevice<Gamepad>();
            foreach (var button in new[] { GamepadButton.LeftShoulder, GamepadButton.DpadLeft, GamepadButton.RightStick, GamepadButton.South })
            {
                using var notice = new StartupNoticeScope();
                yield return SendNoticeInput(pad, new GamepadState { leftStick = Vector2.right });
                notice.AssertPage("用户须知");
                var pressed = new GamepadState().WithButton(button);
                yield return SendNoticeInput(pad, pressed);
                notice.AssertPage("抵制不良游戏");
                yield return SendNoticeInput(pad, new GamepadState());
                notice.AssertPage("抵制不良游戏");
                yield return SendNoticeInput(pad, pressed);
                notice.AssertClosed();
                yield return SendNoticeInput(pad, new GamepadState());
            }
        }

#if UNITY_EDITOR || UNITY_STANDALONE || UNITY_WSA
        [UnityTest]
        public IEnumerator StartupNoticeSlowDualSenseTriggerPressAdvancesOnlyOnePage()
        {
            var pad = CreateTestDevice<DualSenseGamepadHID>();
            var neutral = new DualSenseHIDInputReport
            {
                leftStickX = 128,
                leftStickY = 128,
                rightStickX = 128,
                rightStickY = 128,
                buttons0 = 8 // Neutral D-pad.
            };
            foreach (bool left in new[] { true, false })
            {
                using var notice = new StartupNoticeScope();
                yield return SendNoticeInput(pad, neutral);
                DualSenseHIDInputReport Trigger(byte pressure)
                {
                    var report = neutral;
                    report.buttons1 = (byte)(left ? 4 : 8);
                    report.leftTrigger = left ? pressure : (byte)0;
                    report.rightTrigger = left ? (byte)0 : pressure;
                    return report;
                }

                // Hold the digital L2/R2 bit while crossing the analog press point from 20% to 70%.
                yield return SendNoticeInput(pad, Trigger(51));
                yield return SendNoticeInput(pad, Trigger(179));
                notice.AssertPage("抵制不良游戏");
                yield return SendNoticeInput(pad, neutral);
                notice.AssertPage("抵制不良游戏");
                yield return SendNoticeInput(pad, Trigger(179));
                notice.AssertClosed();
            }
        }
#endif
    }
}
