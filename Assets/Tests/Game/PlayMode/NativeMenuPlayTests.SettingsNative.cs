// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using System.IO;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Dev;
    using Data;
    using Input;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using Engine.Utilities;
    using GameSystems.Inventory;
    using NUnit.Framework;
    using Settings;
    using State;
    using TMPro;
    using UI;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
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
                foreach (bool gamepad in new[] { false, true })
                {
                    InputSystem.QueueStateEvent(keyboard, gamepad ? new KeyboardState() : new KeyboardState(Key.A));
                    InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = gamepad ? Vector2.right : Vector2.zero });
                    InputSystem.Update();
                    foreach (float speed in new[] { .5f, 1, 2 })
                    {
                        settings.CameraRotationSpeed = speed;
                        Vector3 before = (Vector3)Field(camera, "_cameraOffset");
                        Call(camera, "RotateCameraBasedOnUserInput", .1f);
                        Vector3 after = (Vector3)Field(camera, "_cameraOffset");
                        float angle = Vector3.Angle(Vector3.ProjectOnPlane(before, Vector3.up), Vector3.ProjectOnPlane(after, Vector3.up));
                        Assert.That(angle, Is.EqualTo(12 * speed).Within(.01f));
                        before = after;
                        Call(camera, "RotateToOrbitPoint", 12f);
                        after = (Vector3)Field(camera, "_cameraOffset");
                        angle = Vector3.Angle(Vector3.ProjectOnPlane(before, Vector3.up), Vector3.ProjectOnPlane(after, Vector3.up));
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

        private static void AssertExtraSettingsPageHasNoDuplicateAudioSlidersAndCompactLayout(string context)
        {
            Canvas.ForceUpdateCanvases();
            AssertVisibleControlsFit(View(), context);
            foreach (string category in new[] { "画面", "声音", "操作", "游戏", "数据与存档" })
                Assert.That(View().Selectables.OfType<Button>().Any(button => button.name == category), Is.True, context);
            Assert.That(View().Content.GetComponentsInChildren<TextMeshProUGUI>().Count(label => label.name == "Settings title"), Is.EqualTo(1));
            Assert.That(View().Content.GetComponentsInChildren<TextMeshProUGUI>().Any(label => label.text.StartsWith("人物配音")), Is.False);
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
