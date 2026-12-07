// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Dev;
    using NUnit.Framework;
    using Settings;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator SystemVolumeSlidersFollowNativeDirectionsAcrossTouchGamepadSettingsAndPersistence()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();

            MainMenu menu = Get<MainMenu>();
            GameSettings settings = Get<GameSettings>();
            int[] previousDevices = InputSystem.devices.Select(device => device.deviceId).ToArray();

            try
            {
                menu.ShowMenu();
                Call(menu, "ShowNativeSystem");
                yield return null;
                Canvas.ForceUpdateCanvases();
                AssertVisibleControlsFit(View(), "System");

                Slider music = FindSystemSlider("音乐");
                Slider sfx = FindSystemSlider("音效");

                Assert.That(music.direction, Is.EqualTo(Slider.Direction.TopToBottom),
                    "Native system music slider must run TopToBottom (thin top = 0, thick bottom = 1).");
                Assert.That(sfx.direction, Is.EqualTo(Slider.Direction.BottomToTop),
                    "Native system sfx slider must run BottomToTop (thin bottom = 0, thick top = 1).");

                // Verify visual handle screen Y at min (0) and max (1) extremes and capture AFTER frames.
                music.value = 0f;
                sfx.value = 0f;
                yield return ParkPointerForCapture();
                float musicZeroY = HandleCenterScreenY(music);
                float sfxZeroY = HandleCenterScreenY(sfx);
                Assert.That(musicZeroY, Is.GreaterThan(SliderMidScreenY(music)),
                    "Music slider handle at 0 must sit at the top thin end.");
                Assert.That(sfxZeroY, Is.LessThan(SliderMidScreenY(sfx)),
                    "Sfx slider handle at 0 must sit at the bottom thin end.");
                Capture(View(), "C08-system-volume-0");

                music.value = 1f;
                sfx.value = 1f;
                yield return ParkPointerForCapture();
                float musicOneY = HandleCenterScreenY(music);
                float sfxOneY = HandleCenterScreenY(sfx);
                Assert.That(musicZeroY, Is.GreaterThan(musicOneY + 100f),
                    "Music slider handle at 0 must sit above handle at 1.");
                Assert.That(musicOneY, Is.LessThan(SliderMidScreenY(music)),
                    "Music slider handle at 1 must sit at the bottom thick end.");
                Assert.That(sfxOneY, Is.GreaterThan(sfxZeroY + 100f),
                    "Sfx slider handle at 1 must sit above handle at 0.");
                Assert.That(sfxOneY, Is.GreaterThan(SliderMidScreenY(sfx)),
                    "Sfx slider handle at 1 must sit at the top thick end.");
                Capture(View(), "C08-system-volume-1");

                // Touch drag verification across min, max, and midpoints.
                Touchscreen touch = Touchscreen.current;
                if (touch == null || touch.native)
                {
                    touch = InputSystem.AddDevice<Touchscreen>();
                    yield return null;
                }

                AssertSliderRaycastHit(music);
                AssertSliderRaycastHit(sfx);

                music.value = 0.5f;
                yield return null;
                yield return TouchDragVerticalSlider(touch, music, 0.5f, 1f);
                Assert.That(music.value, Is.EqualTo(0f).Within(0.02f), "Touching and dragging music to top must mute (0).");
                Assert.That(settings.MusicVolume, Is.EqualTo(0f).Within(0.02f));

                music.value = 0.5f;
                yield return null;
                yield return TouchDragVerticalSlider(touch, music, 0.5f, 0f);
                Assert.That(music.value, Is.EqualTo(1f).Within(0.02f), "Touching and dragging music to bottom must reach max (1).");
                Assert.That(settings.MusicVolume, Is.EqualTo(1f).Within(0.02f));

                music.value = 0.5f;
                yield return null;
                yield return TouchDragVerticalSlider(touch, music, 0.5f, 0.25f);
                Assert.That(music.value, Is.EqualTo(0.75f).Within(0.05f));
                Assert.That(settings.MusicVolume, Is.EqualTo(music.value).Within(0.001f));

                sfx.value = 0.5f;
                yield return null;
                yield return TouchDragVerticalSlider(touch, sfx, 0.5f, 0f);
                Assert.That(sfx.value, Is.EqualTo(0f).Within(0.02f), "Touching and dragging sfx to bottom must mute (0).");
                Assert.That(settings.SfxVolume, Is.EqualTo(0f).Within(0.02f));

                sfx.value = 0.5f;
                yield return null;
                yield return TouchDragVerticalSlider(touch, sfx, 0.5f, 1f);
                Assert.That(sfx.value, Is.EqualTo(1f).Within(0.02f), "Touching and dragging sfx to top must reach max (1).");
                Assert.That(settings.SfxVolume, Is.EqualTo(1f).Within(0.02f));

                sfx.value = 0.5f;
                yield return null;
                yield return TouchDragVerticalSlider(touch, sfx, 0.5f, 0.25f);
                Assert.That(sfx.value, Is.EqualTo(0.25f).Within(0.05f));
                Assert.That(settings.SfxVolume, Is.EqualTo(sfx.value).Within(0.001f));

                // Gamepad verification: vertical D-pad adjusts values along each bar's native direction;
                // horizontal D-pad still navigates between the bars.
                Gamepad pad = Gamepad.current;
                if (pad == null || pad.native)
                {
                    pad = InputSystem.AddDevice<Gamepad>();
                    yield return null;
                }

                music.value = 0.5f;
                EventSystem.current.SetSelectedGameObject(music.gameObject);
                yield return null;

                yield return PulseGamepadButton(pad, GamepadButton.DpadDown);
                Assert.That(music.value, Is.GreaterThan(0.5f), "Gamepad Down on music must move toward thick bottom (increase).");
                Assert.That(settings.MusicVolume, Is.EqualTo(music.value).Within(0.001f));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(music.gameObject));

                yield return PulseGamepadButton(pad, GamepadButton.DpadUp);
                Assert.That(music.value, Is.EqualTo(0.5f).Within(0.01f), "Gamepad Up on music must move toward thin top (decrease).");
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(music.gameObject));

                for (int i = 0; i < 6; i++)
                {
                    yield return PulseGamepadButton(pad, GamepadButton.DpadUp);
                }

                Assert.That(music.value, Is.EqualTo(0f).Within(0.001f));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(music.gameObject));

                for (int i = 0; i < 12; i++)
                {
                    yield return PulseGamepadButton(pad, GamepadButton.DpadDown);
                }

                Assert.That(music.value, Is.EqualTo(1f).Within(0.001f));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(music.gameObject));

                sfx.value = 0.5f;
                EventSystem.current.SetSelectedGameObject(sfx.gameObject);
                yield return null;

                yield return PulseGamepadButton(pad, GamepadButton.DpadUp);
                Assert.That(sfx.value, Is.GreaterThan(0.5f), "Gamepad Up on sfx must move toward thick top (increase).");
                Assert.That(settings.SfxVolume, Is.EqualTo(sfx.value).Within(0.001f));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(sfx.gameObject));

                yield return PulseGamepadButton(pad, GamepadButton.DpadDown);
                Assert.That(sfx.value, Is.EqualTo(0.5f).Within(0.01f), "Gamepad Down on sfx must move toward thin bottom (decrease).");
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(sfx.gameObject));

                for (int i = 0; i < 6; i++)
                {
                    yield return PulseGamepadButton(pad, GamepadButton.DpadDown);
                }

                Assert.That(sfx.value, Is.EqualTo(0f).Within(0.001f));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(sfx.gameObject));

                for (int i = 0; i < 12; i++)
                {
                    yield return PulseGamepadButton(pad, GamepadButton.DpadUp);
                }

                Assert.That(sfx.value, Is.EqualTo(1f).Within(0.001f));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(sfx.gameObject));

#if PAL3
                EventSystem.current.SetSelectedGameObject(music.gameObject);
                yield return null;
                yield return PulseGamepadButton(pad, GamepadButton.DpadRight);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(sfx.gameObject));
                yield return PulseGamepadButton(pad, GamepadButton.DpadLeft);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(music.gameObject));
#elif PAL3A
                EventSystem.current.SetSelectedGameObject(sfx.gameObject);
                yield return null;
                yield return PulseGamepadButton(pad, GamepadButton.DpadRight);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(music.gameObject));
                yield return PulseGamepadButton(pad, GamepadButton.DpadLeft);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(sfx.gameObject));
#endif

                // Ordinary Settings page must keep horizontal LeftToRight sliders and stay in sync.
                music.value = 0.7f;
                sfx.value = 0.3f;
                yield return Activate(ButtonFor("设置"), "touch");
                yield return null;

                Slider settingsMusic = FindSystemSlider("音乐音量");
                Slider settingsSfx = FindSystemSlider("音效音量");
                Assert.That(settingsMusic.direction, Is.EqualTo(Slider.Direction.LeftToRight));
                Assert.That(settingsSfx.direction, Is.EqualTo(Slider.Direction.LeftToRight));
                Assert.That(settingsMusic.value, Is.EqualTo(0.7f).Within(0.001f));
                Assert.That(settingsSfx.value, Is.EqualTo(0.3f).Within(0.001f));

                settingsMusic.value = 0.25f;
                settingsSfx.value = 0.85f;
                yield return Activate(ButtonFor("返回"), "touch");
                yield return null;
                Canvas.ForceUpdateCanvases();

                music = FindSystemSlider("音乐");
                sfx = FindSystemSlider("音效");
                Assert.That(music.direction, Is.EqualTo(Slider.Direction.TopToBottom));
                Assert.That(sfx.direction, Is.EqualTo(Slider.Direction.BottomToTop));
                Assert.That(music.value, Is.EqualTo(0.25f).Within(0.001f));
                Assert.That(sfx.value, Is.EqualTo(0.85f).Within(0.001f));
                Assert.That(HandleCenterScreenY(music), Is.GreaterThan(SliderMidScreenY(music)),
                    "Music at 0.25 must place handle in the upper (thinner) half.");
                Assert.That(HandleCenterScreenY(sfx), Is.GreaterThan(SliderMidScreenY(sfx)),
                    "Sfx at 0.85 must place handle in the upper (thicker) half.");

                // Persistence: adjust on native System page, close menu, reload settings, and reopen.
                music.value = 0.8f;
                sfx.value = 0.2f;
                menu.HideMenu();
                yield return null;

                Assert.That(PlayerPrefs.GetFloat(nameof(GameSettings.MusicVolume), -1f), Is.EqualTo(0.8f).Within(0.001f));
                Assert.That(PlayerPrefs.GetFloat(nameof(GameSettings.SfxVolume), -1f), Is.EqualTo(0.2f).Within(0.001f));

                settings.InitOrLoadSettings();
                Assert.That(settings.MusicVolume, Is.EqualTo(0.8f).Within(0.001f));
                Assert.That(settings.SfxVolume, Is.EqualTo(0.2f).Within(0.001f));

                menu.ShowMenu();
                Call(menu, "ShowNativeSystem");
                yield return null;
                Canvas.ForceUpdateCanvases();

                music = FindSystemSlider("音乐");
                sfx = FindSystemSlider("音效");
                Assert.That(music.value, Is.EqualTo(0.8f).Within(0.001f));
                Assert.That(sfx.value, Is.EqualTo(0.2f).Within(0.001f));
                Assert.That(HandleCenterScreenY(music), Is.LessThan(SliderMidScreenY(music)),
                    "Reloaded music at 0.8 must place handle in the lower (thicker) half.");
                Assert.That(HandleCenterScreenY(sfx), Is.LessThan(SliderMidScreenY(sfx)),
                    "Reloaded sfx at 0.2 must place handle in the lower (thinner) half.");

                AssertQaAudioMuted();
            }
            finally
            {
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                settings.SaveSettings();
                menu.HideMenu();

                foreach (InputDevice device in InputSystem.devices.ToArray())
                {
                    if (!device.native && !previousDevices.Contains(device.deviceId))
                    {
                        InputSystem.RemoveDevice(device);
                    }
                }

                AssertQaAudioMuted();
            }
        }

        private static Slider FindSystemSlider(string name)
        {
            return View().Selectables.OfType<Slider>().Single(slider => slider.name == name);
        }

        private static float HandleCenterScreenY(Slider slider)
        {
            var corners = new Vector3[4];
            slider.handleRect.GetWorldCorners(corners);
            Vector3 center = (corners[0] + corners[2]) * 0.5f;
            return RectTransformUtility.WorldToScreenPoint(null, center).y;
        }

        private static float SliderMidScreenY(Slider slider)
        {
            var area = (RectTransform)slider.handleRect.parent;
            var corners = new Vector3[4];
            area.GetWorldCorners(corners);
            Vector3 center = (corners[0] + corners[2]) * 0.5f;
            return RectTransformUtility.WorldToScreenPoint(null, center).y;
        }

        private static Vector2 SliderSlideAreaPoint(Slider slider, float bottomToTopFraction)
        {
            var area = (RectTransform)slider.handleRect.parent;
            var corners = new Vector3[4];
            area.GetWorldCorners(corners);
            Vector3 bottom = (corners[0] + corners[3]) * 0.5f;
            Vector3 top = (corners[1] + corners[2]) * 0.5f;
            return RectTransformUtility.WorldToScreenPoint(null, Vector3.Lerp(bottom, top, bottomToTopFraction));
        }

        private static void AssertSliderRaycastHit(Slider slider)
        {
            Vector2 mid = SliderSlideAreaPoint(slider, 0.5f);
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = mid }, hits);
            Assert.That(
                hits.Count > 0 && (hits[0].gameObject == slider.gameObject || hits[0].gameObject.transform.IsChildOf(slider.transform)),
                Is.True,
                $"Slider '{slider.name}' must be top raycast target at {mid}.");
        }

        private static IEnumerator TouchDragVerticalSlider(
            Touchscreen touch,
            Slider slider,
            float startBottomToTopFraction,
            float endBottomToTopFraction)
        {
            Canvas.ForceUpdateCanvases();
            Vector2 start = SliderSlideAreaPoint(slider, startBottomToTopFraction);
            Vector2 mid = SliderSlideAreaPoint(slider, (startBottomToTopFraction + endBottomToTopFraction) * 0.5f);
            Vector2 end = SliderSlideAreaPoint(slider, endBottomToTopFraction);

            InputSystem.QueueStateEvent(
                touch,
                new TouchState
                {
                    touchId = 1,
                    phase = UnityEngine.InputSystem.TouchPhase.Began,
                    position = start,
                });
            yield return null;

            InputSystem.QueueStateEvent(
                touch,
                new TouchState
                {
                    touchId = 1,
                    phase = UnityEngine.InputSystem.TouchPhase.Moved,
                    position = mid,
                });
            yield return null;

            InputSystem.QueueStateEvent(
                touch,
                new TouchState
                {
                    touchId = 1,
                    phase = UnityEngine.InputSystem.TouchPhase.Moved,
                    position = end,
                });
            yield return null;

            InputSystem.QueueStateEvent(
                touch,
                new TouchState
                {
                    touchId = 1,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = end,
                });
            yield return null;
        }

        private static IEnumerator ParkPointerForCapture()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || mouse.native)
            {
                mouse = InputSystem.AddDevice<Mouse>();
                yield return null;
            }

            InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(-100f, -100f) });
            EventSystem.current?.SetSelectedGameObject(null);
            yield return null;
            Canvas.ForceUpdateCanvases();
        }

        private static IEnumerator PulseGamepadButton(Gamepad pad, GamepadButton button)
        {
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
        }
    }
}
