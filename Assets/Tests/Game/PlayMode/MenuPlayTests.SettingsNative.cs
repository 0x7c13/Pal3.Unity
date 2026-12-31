// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using System.IO;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using NUnit.Framework;
    using Settings;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator NativeInformationReflowsStreamsAndSwitchesChannels()
        {
            yield return BootAndEnter();
            var native = Get<UI.TouchControlUIManager>().Hud.Messages;
            native.Clear();
            native.Head("第一条");
            native.Head("第二条");
            native.Note("测试提示");
            yield return null;
            yield return null;
            var messages = Notices(native);
            Assert.That(messages.Select(entry => NoticeText(entry.Band)), Is.EqualTo(new[] { "第一条", "第二条", "测试提示" }));
            var shortHeight = messages.Last().Band.layout.height;
            native.Note(new string('唐', 70));
            yield return null;
            yield return null;
            Assert.That(messages.Single(entry => entry.Note).Band.layout.height, Is.GreaterThan(shortHeight));
            Assert.That(messages.Count, Is.EqualTo(3));
            native.Head("第三条");
            Assert.That(messages.Any(entry => entry.Note), Is.False);
            Assert.That(messages.Select(entry => NoticeText(entry.Band)), Is.EqualTo(new[] { "第一条", "第二条", "第三条" }));
            native.Update(4f);
            Assert.That(native.HasActiveMessages, Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator CameraSpeedScalesKeyboardAndGamepadWithoutChangingScriptOrbit()
        {
            yield return BootAndEnter();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            GameSettings settings = Get<GameSettings>();
            float previous = settings.CameraRotationSpeed;
            var keyboard = Keyboard.current;
            var pad = CreateTestDevice<Gamepad>();
            try
            {
                var inputs = new[]
                {
                    (new KeyboardState(Key.A), new GamepadState(), 1),
                    (new KeyboardState(), new GamepadState { rightStick = Vector2.right }, 1),
                    (new KeyboardState(), new GamepadState { rightStick = Vector2.left }, -1),
                    (new KeyboardState(), new GamepadState().WithButton(GamepadButton.RightShoulder), 1),
                    (new KeyboardState(), new GamepadState().WithButton(GamepadButton.LeftShoulder), -1),
                    (new KeyboardState(), new GamepadState { rightTrigger = 1f }, 0),
                    (new KeyboardState(), new GamepadState { leftTrigger = 1f }, 0),
                    (new KeyboardState(), new GamepadState(), 0),
                };
                foreach (var (keys, buttons, direction) in inputs)
                {
                    InputSystem.QueueStateEvent(keyboard, keys);
                    InputSystem.QueueStateEvent(pad, buttons);
                    InputSystem.Update();
                    foreach (float speed in new[] { .5f, 1, 2 })
                    {
                        settings.CameraRotationSpeed = speed;
                        Vector3 before = GetCameraOffset(camera);
                        Call(camera, "RotateCameraBasedOnUserInput", .1f);
                        Vector3 after = GetCameraOffset(camera);
                        float angle = SignedHorizontalAngleDelta(before, after);
                        Assert.That(angle, Is.EqualTo(direction * 12 * speed).Within(.01f));
                        before = after;
                        Call(camera, "RotateToOrbitPoint", 12f);
                        after = GetCameraOffset(camera);
                        angle = SignedHorizontalAngleDelta(before, after);
                        Assert.That(angle, Is.EqualTo(12).Within(.01f));
                    }
                }
            }
            finally
            {
                settings.CameraRotationSpeed = previous;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.RemoveDevice(pad);
                InputSystem.Update();
            }
        }

        private static IEnumerator CaptureSettingsNativeFrame(Vector2Int size, string name)
        {
            if (Application.isBatchMode)
            {
                Capture(name);
                yield break;
            }

#if UNITY_EDITOR
            while (UnityEditor.ShaderUtil.anythingCompiling)
                yield return null;
#endif
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D image = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                Assert.That(new Vector2Int(image.width, image.height), Is.EqualTo(size));
                if (PlayModeTestArtifacts.TryGetOptionalRoot(out string directory))
                {
                    File.WriteAllBytes(Path.Combine(directory, Constants.GameConstants.AppName + "-" + name + ".png"), image.EncodeToPNG());
                }
            }
            finally
            {
                UnityEngine.Object.Destroy(image);
            }
        }
    }
}
