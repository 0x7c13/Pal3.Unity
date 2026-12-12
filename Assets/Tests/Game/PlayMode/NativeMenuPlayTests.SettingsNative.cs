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
        public IEnumerator SettingsNativeLayoutAndNotifications()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            GameSettings settings = Get<GameSettings>();
            var previousSpeed = settings.CameraRotationSpeed;
            var previousMusic = settings.MusicVolume;
            var previousSfx = settings.SfxVolume;
            var previousRate = settings.TargetFrameRate;
            var previousResolution = settings.ResolutionScale;
            var previousUpscaling = settings.Upscaling;
            var previousUpscalingQuality = settings.UpscalingQuality;
            int[] previousDevices = InputSystem.devices.Select(device => device.deviceId).ToArray();
            try
            {
                foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1680, 720) })
                {
                    Action restore = SetRenderSize(size);
                    try
                    {
                        yield return WaitForRenderSize(size);
                        menu.ShowMenu();
                        Call(menu, "ShowNativeSettings");
                        yield return null;
                        AssertVisibleControlsFit(View(), "Settings");
                        AssertExtraSettingsPageHasNoDuplicateAudioSlidersAndCompactLayout($"Settings {size.x}x{size.y}");
                        yield return Activate(ButtonFor("操作"), "mouse");
                        Slider speed = View().Selectables.OfType<Slider>().Single(slider => slider.name == "视角转动速度");
                        speed.value = 2;
                        Assert.That(settings.CameraRotationSpeed, Is.EqualTo(2));
                        speed.value = .5f;
                        Assert.That(settings.CameraRotationSpeed, Is.EqualTo(.5f));
                        Assert.That(View().Content.GetComponentsInChildren<TextMeshProUGUI>().Single(text => text.name == "Camera speed value").text,
                            Does.Contain("0.50"));
                        yield return CaptureSettingsNativeFrame(size, $"SettingsNative-{size.x}x{size.y}");
                        yield return Activate(ButtonFor("画面"), "mouse");
                        Call(menu, "ShowNativeDisplaySettings");
                        AssertVisibleControlsFit(View(), "Display settings");
                        var display = Get<RenderingSettingsManager>().DisplaySettings;
                        int[] allowed = display.AvailableRates.ToArray();
                        Assert.That(allowed[0], Is.EqualTo(-1));
                        Assert.That(allowed, Has.Member(30));
                        Assert.That(allowed, Has.Member(60));
                        foreach (int selected in allowed)
                        {
                            Button rate = View().Selectables.OfType<Button>().Single(button => button.name.StartsWith("帧率上限：", StringComparison.Ordinal));
                            yield return Activate(rate, "pad");
                            string choice = selected < 0 ? "自动（跟随屏幕）" : selected + " 帧";
                            for (int page = 0; !View().Selectables.OfType<Button>().Any(button => button.name == choice); page++)
                            {
                                Assert.That(page, Is.LessThan(10), "A selectable rate must be reachable through the paged choices.");
                                yield return Activate(ButtonFor("下一页"), "pad");
                            }
                            yield return Activate(ButtonFor(choice), "pad");
                            yield return null;
                            Assert.That(settings.TargetFrameRate, Is.EqualTo(selected));
                            Assert.That(Application.targetFrameRate, Is.EqualTo(display.Plan.FrameRate));
                            Assert.That(QualitySettings.vSyncCount, Is.EqualTo(display.Plan.VSyncCount));
                        }
                        yield return CaptureSettingsNativeFrame(size, $"DisplayNative-{size.x}x{size.y}");
                        settings.Upscaling = UpscalingMethod.Basic;
                        settings.UpscalingQuality = UpscalingQuality.Custom;
                        Call(menu, "ShowNativeDisplaySettings");
                        Slider resolution = View().Selectables.OfType<Slider>().Single(slider => slider.name == "渲染比例");
                        resolution.value = .5f;
                        yield return null;
                        Assert.That(settings.ResolutionScale, Is.EqualTo(.5f));
                        Assert.That(UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset.renderScale,
                            Is.EqualTo(settings.ResolutionScale).Within(.001f));
                        var saves = Get<SaveManager>();
                        menu.HideMenu();
                        Assert.That(saves.SaveGameStateToSlot(1), Is.True);
                        menu.ShowMenu();
                        Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Load, 0);
                        yield return null;
                        Slider systemMusic = View().Selectables.OfType<Slider>().Single(slider => slider.name == "音乐");
                        Slider systemSfx = View().Selectables.OfType<Slider>().Single(slider => slider.name == "音效");
                        systemMusic.value = 0.65f;
                        systemSfx.value = 0.35f;
                        Assert.That(settings.MusicVolume, Is.EqualTo(0.65f).Within(0.001f),
                            "Original System menu music slider must remain functional.");
                        Assert.That(settings.SfxVolume, Is.EqualTo(0.35f).Within(0.001f),
                            "Original System menu sfx slider must remain functional.");
                        systemMusic.value = previousMusic;
                        systemSfx.value = previousSfx;
                        yield return WaitForSaveRows();
                        Button slotOne = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_01");
                        RawImage shot = slotOne.GetComponentInChildren<RawImage>();
                        Assert.That(shot, Is.Not.Null);
                        Assert.That(shot.rectTransform.anchoredPosition.x, Is.GreaterThanOrEqualTo(484));
#if PAL3A
                        Assert.That(shot.rectTransform.anchoredPosition, Is.EqualTo(new Vector2(488f, -12f)));
                        Assert.That(shot.rectTransform.sizeDelta, Is.EqualTo(new Vector2(100f, 66f)));
                        TextMeshProUGUI savedDate = slotOne.transform.Find("SavedDate").GetComponent<TextMeshProUGUI>();
                        TextMeshProUGUI money = slotOne.transform.Find("Money").GetComponent<TextMeshProUGUI>();
                        TextMeshProUGUI location = slotOne.transform.Find("Location").GetComponent<TextMeshProUGUI>();
                        TextMeshProUGUI modeTag = slotOne.transform.Find("ModeTag").GetComponent<TextMeshProUGUI>();
                        TextMeshProUGUI[] rows = { savedDate, money, location, modeTag };
                        foreach (TextMeshProUGUI row in rows)
                        {
                            Assert.That(row.alignment, Is.EqualTo(TextAlignmentOptions.MidlineLeft));
                            Assert.That(row.rectTransform.anchoredPosition.x, Is.EqualTo(338f).Within(0.1f));
                            Assert.That(row.rectTransform.sizeDelta.x, Is.EqualTo(140f).Within(0.1f));
                            Assert.That(row.rectTransform.anchoredPosition.x + row.rectTransform.sizeDelta.x,
                                Is.LessThan(shot.rectTransform.anchoredPosition.x),
                                "Text column rows must not overlap the right-hand screenshot.");
                        }

                        for (int rowIndex = 1; rowIndex < rows.Length; rowIndex++)
                        {
                            float previousBottom = -rows[rowIndex - 1].rectTransform.anchoredPosition.y + rows[rowIndex - 1].rectTransform.sizeDelta.y;
                            float currentTop = -rows[rowIndex].rectTransform.anchoredPosition.y;
                            Assert.That(currentTop, Is.GreaterThanOrEqualTo(previousBottom - 0.1f),
                                "Save card text rows must not overlap vertically.");
                        }

                        Assert.That(modeTag.color, Is.Not.EqualTo(Color.white),
                            "ModeTag must preserve its status/warning color.");
#endif
                        yield return CaptureSettingsNativeFrame(size, "SaveNative-right-screenshot");
                        menu.HideMenu();
                        var information = Get<InformationManager>();
                        Pal3.Instance.Execute(new UIDisplayNoteCommand("唐家堡"));
                        yield return null;
                        var native = (NativeInformationView)Field(information, "_nativeInformation");
                        Assert.That(native, Is.Not.Null);
                        var panel = (RectTransform)Field(native, "_note");
                        var headBackdrop = (RectTransform)Field(native, "_headBackdrop");
                        var headBackdropGroup = (CanvasGroup)Field(native, "_headBackdropGroup");
                        Assert.That(panel.gameObject.activeInHierarchy, Is.True);
                        Assert.That(headBackdrop.gameObject.activeSelf, Is.False);
                        yield return CaptureSettingsNativeFrame(size, $"NativeNote-{size.x}x{size.y}");
                        int item = Get<GameResourceProvider>().GetGameItemInfos().Keys.First();
                        Pal3.Instance.Execute(new InventoryAddItemCommand(item, 1));
                        Pal3.Instance.Execute(new InventoryAddMoneyCommand(100));
                        yield return null;
                        Assert.That(panel.gameObject.activeSelf, Is.False);
                        Assert.That(headBackdrop.gameObject.activeInHierarchy, Is.True);
                        Assert.That(headBackdropGroup.alpha, Is.EqualTo(1f).Within(0.05f));
                        RectTransform root = (RectTransform)Field(native, "_root");
                        TextMeshProUGUI[] heads = root.GetComponentsInChildren<TextMeshProUGUI>().Where(text => text.name == "Head message").ToArray();
                        Assert.That(heads.Length, Is.EqualTo(2));
                        Assert.That(heads[0].rectTransform.anchoredPosition.y, Is.EqualTo(-40f).Within(0.1f));
                        Assert.That(heads[1].rectTransform.anchoredPosition.y,
                            Is.LessThanOrEqualTo(heads[0].rectTransform.anchoredPosition.y - heads[0].rectTransform.rect.height));
                        Assert.That(headBackdrop.GetSiblingIndex(), Is.LessThan(heads[0].transform.GetSiblingIndex()));
                        Assert.That(headBackdrop.anchoredPosition.y, Is.GreaterThan(heads[0].rectTransform.anchoredPosition.y));
                        Assert.That(headBackdrop.anchoredPosition.y - headBackdrop.sizeDelta.y,
                            Is.LessThan(heads[1].rectTransform.anchoredPosition.y - heads[1].rectTransform.sizeDelta.y));
                        yield return CaptureSettingsNativeFrame(size, $"NativeItems-{size.x}x{size.y}");
                        native.Update(1.6f);
                        Assert.That(heads[0].alpha, Is.InRange(.6f, .99f));
                        Assert.That(headBackdropGroup.alpha, Is.EqualTo(heads[0].alpha).Within(0.01f));
                        native.Update(3f);
                        yield return null;
                        Assert.That(root.GetComponentsInChildren<TextMeshProUGUI>().Count(text => text.name == "Head message"), Is.Zero);
                        Assert.That(headBackdrop.gameObject.activeSelf, Is.False);
                    }
                    finally
                    {
                        restore();
                    }
                }
            }
            finally
            {
                settings.CameraRotationSpeed = previousSpeed;
                settings.MusicVolume = previousMusic;
                settings.SfxVolume = previousSfx;
                settings.TargetFrameRate = previousRate;
                settings.ResolutionScale = previousResolution;
                settings.Upscaling = previousUpscaling;
                settings.UpscalingQuality = previousUpscalingQuality;
                menu.HideMenu();
                foreach (InputDevice device in InputSystem.devices.ToArray())
                    if (!device.native && !previousDevices.Contains(device.deviceId))
                        InputSystem.RemoveDevice(device);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator NativeInformationReflowsStreamsAndSwitchesChannels()
        {
            yield return BootAndEnter();
            var information = Get<InformationManager>();
            var native = (NativeInformationView)Field(information, "_nativeInformation");
            Assert.That(native, Is.Not.Null);
            var art = (NativeMenuArt)Field(native, "_art");
            var root = (RectTransform)Field(native, "_root");
            var note = (RectTransform)Field(native, "_note");
            var headBackdrop = (RectTransform)Field(native, "_headBackdrop");
            var headBackdropGroup = (CanvasGroup)Field(native, "_headBackdropGroup");

            GameObject smallFrameObject = new("SmallFlexFrameProbe", typeof(RectTransform));
            try
            {
                RectTransform smallRect = smallFrameObject.GetComponent<RectTransform>();
                smallRect.SetParent(root, false);
                smallRect.sizeDelta = new Vector2(30f, 30f);
                NativeMenuSkin.Frame(smallRect, art, 18f);

                Image corner = smallRect.Find("Frame 0").GetComponent<Image>();
                Image leftEdge = smallRect.Find("Frame 4").GetComponent<Image>();
                Image topEdge = smallRect.Find("Frame 7").GetComponent<Image>();
                Image body = smallRect.Find("Panel fill").GetComponent<Image>();
                Assert.That(corner.enabled, Is.True);
                Assert.That(corner.rectTransform.rect.size, Is.EqualTo(new Vector2(15f, 15f)));
                Assert.That(leftEdge.enabled, Is.False);
                Assert.That(topEdge.enabled, Is.False);
                Assert.That(body.enabled, Is.False);

                smallRect.sizeDelta = new Vector2(100f, 36f);
                Assert.That(corner.rectTransform.rect.size, Is.EqualTo(new Vector2(18f, 18f)));
                Assert.That(topEdge.enabled, Is.True);
                Assert.That(leftEdge.enabled, Is.False);
                Assert.That(body.enabled, Is.False);

                smallRect.sizeDelta = new Vector2(160f, 96f);
                Assert.That(leftEdge.enabled, Is.True);
                Assert.That(topEdge.enabled, Is.True);
                Assert.That(body.enabled, Is.True);
                Assert.That(body.rectTransform.offsetMin, Is.EqualTo(new Vector2(18f, 18f)));
                Assert.That(body.rectTransform.offsetMax, Is.EqualTo(new Vector2(-18f, -18f)));

                native.Clear();
                int item = Get<GameResourceProvider>().GetGameItemInfos().Keys.First();
                Pal3.Instance.Execute(new InventoryAddItemCommand(item, 1));
                native.Update(1.5f);
                Pal3.Instance.Execute(new UIDisplayHeadMessageCommand("第一行提示\n第二行提示"));

                TextMeshProUGUI[] live = root.GetComponentsInChildren<TextMeshProUGUI>()
                    .Where(text => text.name == "Head message").ToArray();
                Assert.That(live.Length, Is.EqualTo(2));
                Assert.That(live[0].rectTransform.anchoredPosition.y, Is.EqualTo(-40f).Within(0.1f));
                Assert.That(live[1].rectTransform.sizeDelta.y, Is.GreaterThan(24f));
                Assert.That(live[1].rectTransform.anchoredPosition.y,
                    Is.EqualTo(live[0].rectTransform.anchoredPosition.y - live[0].rectTransform.sizeDelta.y).Within(0.1f));
                Assert.That(headBackdrop.gameObject.activeSelf, Is.True);
                Assert.That(headBackdropGroup.alpha, Is.EqualTo(1f).Within(0.01f));
                Assert.That(headBackdrop.anchoredPosition.y - headBackdrop.sizeDelta.y,
                    Is.LessThan(live[1].rectTransform.anchoredPosition.y - live[1].rectTransform.sizeDelta.y));

                // Expire the first message and verify the surviving multiline message reflows back to y = -40.
                native.Update(2.6f);
                live = root.GetComponentsInChildren<TextMeshProUGUI>()
                    .Where(text => text.name == "Head message").ToArray();
                Assert.That(live.Length, Is.EqualTo(1));
                Assert.That(live[0].text, Is.EqualTo("第一行提示\n第二行提示"));
                Assert.That(live[0].rectTransform.anchoredPosition.y, Is.EqualTo(-40f).Within(0.1f));
                Assert.That(headBackdrop.gameObject.activeSelf, Is.True);
                Assert.That(headBackdropGroup.alpha, Is.EqualTo(live[0].alpha).Within(0.01f));

                // Continued stream arriving faster than the 4s lifetime must stay anchored at y = -40 and never drift off-screen.
                for (int step = 0; step < 8; step++)
                {
                    Pal3.Instance.Execute(new InventoryAddMoneyCommand(10));
                    native.Update(1.5f);
                    live = root.GetComponentsInChildren<TextMeshProUGUI>()
                        .Where(text => text.name == "Head message").ToArray();
                    Assert.That(live.Length, Is.InRange(1, 3));
                    Assert.That(live[0].rectTransform.anchoredPosition.y, Is.EqualTo(-40f).Within(0.1f));
                    Assert.That(live[^1].rectTransform.anchoredPosition.y, Is.GreaterThan(-200f));
                    Assert.That(headBackdrop.gameObject.activeSelf, Is.True);
                }

                // Channel switching: Note clears active Head messages and hides Head backdrop immediately.
                Pal3.Instance.Execute(new UIDisplayNoteCommand("唐家堡"));
                Assert.That(note.gameObject.activeSelf, Is.True);
                Assert.That(note.rect.width, Is.InRange(110f, 140f), "A three-character native note has one set of 30px side margins.");
                Assert.That(note.rect.height, Is.EqualTo(48f).Within(.1f));
                Assert.That(headBackdrop.gameObject.activeSelf, Is.False);
                Assert.That(root.GetComponentsInChildren<TextMeshProUGUI>().Count(text => text.name == "Head message"), Is.Zero);

                var noteLabel = (TextMeshProUGUI)Field(native, "_noteText");
                foreach (int length in new[] { 35, 70 })
                {
                    native.Note(new string('唐', length));
                    noteLabel.ForceMeshUpdate();
                    Assert.That(noteLabel.textInfo.lineCount, Is.GreaterThanOrEqualTo(2));
                    float glyphHeightWithPadding = noteLabel.textBounds.size.y + noteLabel.margin.y + noteLabel.margin.w;
                    Assert.That(note.rect.height + .5f, Is.GreaterThanOrEqualTo(glyphHeightWithPadding),
                        "The actual wrapped glyphs and internal padding must fit the native note frame.");
                }

                // Channel switching back: Head hides Note immediately and shows Head backdrop.
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(25));
                Assert.That(note.gameObject.activeSelf, Is.False);
                Assert.That(headBackdrop.gameObject.activeSelf, Is.True);
                live = root.GetComponentsInChildren<TextMeshProUGUI>()
                    .Where(text => text.name == "Head message").ToArray();
                Assert.That(live.Length, Is.EqualTo(1));
                Assert.That(live[0].rectTransform.anchoredPosition.y, Is.EqualTo(-40f).Within(0.1f));
            }
            finally
            {
                UnityEngine.Object.Destroy(smallFrameObject);
                native.Clear();
            }

            yield return null;
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator CameraSpeedScalesKeyboardAndGamepadWithoutChangingScriptOrbit()
        {
            yield return BootAndEnter();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            GameSettings settings = Get<GameSettings>();
            float previous = settings.CameraRotationSpeed;
            var keyboard = Keyboard.current;
            var pad = InputSystem.AddDevice<Gamepad>();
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
                Capture(View(), name);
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
