// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Text;
    using Core.DataReader.Cpk;
    using Core.DataReader.Ui;
    using Core.FileSystem;
    using Core.Utilities;
    using Data;
    using Dev;
    using Engine.Core.Abstraction;
    using NUnit.Framework;
    using Settings;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;

    public sealed class NativeSystemVolumeSliderTests
    {
        [Test]
        public void NativeSystemVolumeDirectionsMatchOriginalContract()
        {
#if PAL3
            Assert.That(MainMenu.NativeMusicVolumeSliderDirection, Is.EqualTo(Slider.Direction.TopToBottom));
            Assert.That(MainMenu.NativeSfxVolumeSliderDirection, Is.EqualTo(Slider.Direction.BottomToTop));
#elif PAL3A
            Assert.That(MainMenu.NativeMusicVolumeSliderDirection, Is.EqualTo(Slider.Direction.TopToBottom));
            Assert.That(MainMenu.NativeSfxVolumeSliderDirection, Is.EqualTo(Slider.Direction.BottomToTop));
#endif
        }

        [Test]
        public void NativeVolumeSlidersMapEndpointsDragGamepadAndPersistence()
        {
            EventSystem previousEvents = EventSystem.current;
            GameObject previousSelection = previousEvents?.currentSelectedGameObject;
            var root = new GameObject("Native volume slider test", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var rootRect = (RectTransform)root.transform;
            rootRect.sizeDelta = new Vector2(800f, 600f);

            var eventRoot = new GameObject("Private volume slider events");
            eventRoot.SetActive(false);
            EventSystem events = eventRoot.AddComponent<EventSystem>();
            events.enabled = false;
            eventRoot.SetActive(true);

            var store = new InMemoryKeyValueStore();
            using var settings = new GameSettings(store);
            settings.InitOrLoadSettings();

            try
            {
                using var view = new NativeMenuView(null, null, events, root.GetComponent<CanvasGroup>());
                view.Begin("System", null);

                Button siblingLeft = view.Button("左侧按钮", new Rect(520f, 200f, 100f, 36f), null);
#if PAL3
                Rect musicRect = new(691f, 56f, 34f, 308f);
                Rect sfxRect = new(737f, 136f, 34f, 308f);
#elif PAL3A
                Rect musicRect = new(719f, 105f, 32f, 307f);
                Rect sfxRect = new(666f, 72f, 32f, 307f);
#endif
                Slider music = view.Slider("音乐", musicRect, settings.MusicVolume, value => settings.MusicVolume = value);
                MainMenu.ConfigureNativeVolumeSlider(music, MainMenu.NativeMusicVolumeSliderDirection, null);
                Slider sfx = view.Slider("音效", sfxRect, settings.SfxVolume, value => settings.SfxVolume = value);
                MainMenu.ConfigureNativeVolumeSlider(sfx, MainMenu.NativeSfxVolumeSliderDirection, null);
                view.Complete();

                Assert.That(music.direction, Is.EqualTo(Slider.Direction.TopToBottom));
                Assert.That(sfx.direction, Is.EqualTo(Slider.Direction.BottomToTop));

                // Verify visual handle anchor extremes match thick/thin artwork ends.
                music.value = 0f;
                Assert.That(music.handleRect.anchorMin.y, Is.EqualTo(1f).Within(0.001f),
                    "Music slider 0 (mute) must sit at the top thin end.");
                music.value = 1f;
                Assert.That(music.handleRect.anchorMin.y, Is.EqualTo(0f).Within(0.001f),
                    "Music slider 1 (max) must sit at the bottom thick end.");

                sfx.value = 0f;
                Assert.That(sfx.handleRect.anchorMin.y, Is.EqualTo(0f).Within(0.001f),
                    "Sfx slider 0 (mute) must sit at the bottom thin end.");
                sfx.value = 1f;
                Assert.That(sfx.handleRect.anchorMin.y, Is.EqualTo(1f).Within(0.001f),
                    "Sfx slider 1 (max) must sit at the top thick end.");

                Canvas.ForceUpdateCanvases();

                // Verify pointer/touch drag endpoints and monotonic direction on both vertical bars,
                // covering both grabbing the handle directly and dragging to extreme outer ends.
                music.value = 0.5f;
                DragSliderVertical(music, events, 0.5f, 1f);
                Assert.That(music.value, Is.EqualTo(0f).Within(0.001f), "Dragging music to top must reach 0.");
                Assert.That(settings.MusicVolume, Is.EqualTo(0f).Within(0.001f));

                music.value = 0.5f;
                DragSliderVertical(music, events, 0.5f, 0f);
                Assert.That(music.value, Is.EqualTo(1f).Within(0.001f), "Dragging music to bottom must reach 1.");
                Assert.That(settings.MusicVolume, Is.EqualTo(1f).Within(0.001f));

                DragSliderVertical(music, events, 0.5f, 0.25f);
                Assert.That(music.value, Is.EqualTo(0.75f).Within(0.02f));
                Assert.That(settings.MusicVolume, Is.EqualTo(0.75f).Within(0.02f));

                sfx.value = 0.5f;
                DragSliderVertical(sfx, events, 0.5f, 0f);
                Assert.That(sfx.value, Is.EqualTo(0f).Within(0.001f), "Dragging sfx to bottom must reach 0.");
                Assert.That(settings.SfxVolume, Is.EqualTo(0f).Within(0.001f));

                sfx.value = 0.5f;
                DragSliderVertical(sfx, events, 0.5f, 1f);
                Assert.That(sfx.value, Is.EqualTo(1f).Within(0.001f), "Dragging sfx to top must reach 1.");
                Assert.That(settings.SfxVolume, Is.EqualTo(1f).Within(0.001f));

                DragSliderVertical(sfx, events, 0.5f, 0.25f);
                Assert.That(sfx.value, Is.EqualTo(0.25f).Within(0.02f));
                Assert.That(settings.SfxVolume, Is.EqualTo(0.25f).Within(0.02f));

                // Verify gamepad/keyboard vertical step direction and horizontal navigation escape.
                music.value = 0.5f;
                events.SetSelectedGameObject(music.gameObject);
                music.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Down });
                Assert.That(music.value, Is.GreaterThan(0.5f), "Down on TopToBottom music bar must increase volume toward thick bottom.");
                Assert.That(events.currentSelectedGameObject, Is.SameAs(music.gameObject));

                music.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Up });
                Assert.That(music.value, Is.EqualTo(0.5f).Within(0.001f), "Up on TopToBottom music bar must decrease volume toward thin top.");
                Assert.That(events.currentSelectedGameObject, Is.SameAs(music.gameObject));

                for (int i = 0; i < 12; i++)
                {
                    music.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Up });
                }

                Assert.That(music.value, Is.EqualTo(0f).Within(0.001f));
                Assert.That(events.currentSelectedGameObject, Is.SameAs(music.gameObject));

                for (int i = 0; i < 12; i++)
                {
                    music.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Down });
                }

                Assert.That(music.value, Is.EqualTo(1f).Within(0.001f));
                Assert.That(events.currentSelectedGameObject, Is.SameAs(music.gameObject));

                sfx.value = 0.5f;
                events.SetSelectedGameObject(sfx.gameObject);
                sfx.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Up });
                Assert.That(sfx.value, Is.GreaterThan(0.5f), "Up on BottomToTop sfx bar must increase volume toward thick top.");
                Assert.That(events.currentSelectedGameObject, Is.SameAs(sfx.gameObject));

                sfx.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Down });
                Assert.That(sfx.value, Is.EqualTo(0.5f).Within(0.001f), "Down on BottomToTop sfx bar must decrease volume toward thin bottom.");
                Assert.That(events.currentSelectedGameObject, Is.SameAs(sfx.gameObject));

                for (int i = 0; i < 12; i++)
                {
                    sfx.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Down });
                }

                Assert.That(sfx.value, Is.EqualTo(0f).Within(0.001f));
                Assert.That(events.currentSelectedGameObject, Is.SameAs(sfx.gameObject));

                for (int i = 0; i < 12; i++)
                {
                    sfx.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Up });
                }

                Assert.That(sfx.value, Is.EqualTo(1f).Within(0.001f));
                Assert.That(events.currentSelectedGameObject, Is.SameAs(sfx.gameObject));

                // Horizontal navigation must still move between the vertical sliders and adjacent buttons.
#if PAL3
                events.SetSelectedGameObject(music.gameObject);
                music.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Right });
                Assert.That(events.currentSelectedGameObject, Is.SameAs(sfx.gameObject));
                sfx.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Left });
                Assert.That(events.currentSelectedGameObject, Is.SameAs(music.gameObject));
                music.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Left });
                Assert.That(events.currentSelectedGameObject, Is.SameAs(siblingLeft.gameObject));
#elif PAL3A
                events.SetSelectedGameObject(sfx.gameObject);
                sfx.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Right });
                Assert.That(events.currentSelectedGameObject, Is.SameAs(music.gameObject));
                music.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Left });
                Assert.That(events.currentSelectedGameObject, Is.SameAs(sfx.gameObject));
                sfx.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Left });
                Assert.That(events.currentSelectedGameObject, Is.SameAs(siblingLeft.gameObject));
#endif

                // Persistence: distinct values written through slider callbacks survive save and reload.
                music.value = 0.8f;
                sfx.value = 0.2f;
                settings.SaveSettings();

                using var reloaded = new GameSettings(store);
                reloaded.InitOrLoadSettings();
                Assert.That(reloaded.MusicVolume, Is.EqualTo(0.8f).Within(0.001f));
                Assert.That(reloaded.SfxVolume, Is.EqualTo(0.2f).Within(0.001f));

                // Ordinary settings page horizontal sliders must stay LeftToRight.
                view.Begin("Settings", null);
                Slider horizontalMusic = view.Slider("音乐音量", new Rect(260f, 103f, 340f, 34f), reloaded.MusicVolume,
                    value => reloaded.MusicVolume = value);
                Slider horizontalSfx = view.Slider("音效音量", new Rect(260f, 148f, 340f, 34f), reloaded.SfxVolume,
                    value => reloaded.SfxVolume = value);
                view.Complete();

                Assert.That(horizontalMusic.direction, Is.EqualTo(Slider.Direction.LeftToRight));
                Assert.That(horizontalSfx.direction, Is.EqualTo(Slider.Direction.LeftToRight));
                events.SetSelectedGameObject(horizontalMusic.gameObject);
                horizontalMusic.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Right });
                Assert.That(horizontalMusic.value, Is.GreaterThan(0.8f));
                horizontalMusic.OnMove(new AxisEventData(events) { moveDir = MoveDirection.Down });
                Assert.That(events.currentSelectedGameObject, Is.SameAs(horizontalSfx.gameObject));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(eventRoot);
            }

            Assert.That(EventSystem.current, Is.SameAs(previousEvents));
            Assert.That(previousEvents?.currentSelectedGameObject, Is.SameAs(previousSelection));
        }

        [Test, Category("LocalGameData")]
        public void ReleasedSystemVolumeBarTexturesMatchConfiguredDirections()
        {
#if PAL3
            const string variant = "PAL3";
            const string musicBarPath = @"ui\gamemainui\system\musicbar.tga";
            const string sfxBarPath = @"ui\gamemainui\system\musiceffect.tga";
#elif PAL3A
            const string variant = "PAL3A";
            const string musicBarPath = @"ui\gamemainui\system\musicbar.tga";
            const string sfxBarPath = @"ui\gamemainui\system\musiceffect.tga";
#endif
            string root = Environment.GetEnvironmentVariable(variant + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root))
            {
                Assert.Ignore("Set the game data root to validate native system volume bar artwork.");
            }

            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount(@"basedata/basedata.cpk", 936);

#if PAL3
            var atlas = UiAtlas.ReadTli(Encoding.GetEncoding(936).GetString(
                files.ReadAllBytes(@"basedata.cpk\ui\UILib\UI_opt.tli")));
#elif PAL3A
            var atlas = UiAtlas.ReadUiArtist(Encoding.GetEncoding(936).GetString(
                files.ReadAllBytes(@"basedata.cpk\ui\UIArtist.plug")));
#endif
            Assert.That(atlas.TryGetValue(musicBarPath, out UiAtlasEntry musicEntry), Is.True, musicBarPath);
            Assert.That(atlas.TryGetValue(sfxBarPath, out UiAtlasEntry sfxEntry), Is.True, sfxBarPath);

            var loaderFactory = new TextureLoaderFactory();
            (int musicTopSpan, int musicBottomSpan) = MeasureBarEndSpans(files, loaderFactory, musicEntry);
            (int sfxTopSpan, int sfxBottomSpan) = MeasureBarEndSpans(files, loaderFactory, sfxEntry);

            Assert.That(musicTopSpan, Is.LessThan(musicBottomSpan),
                $"{variant} MusicBar artwork must be thinner at top ({musicTopSpan}px) than bottom ({musicBottomSpan}px) for TopToBottom.");
            Assert.That(MainMenu.NativeMusicVolumeSliderDirection, Is.EqualTo(Slider.Direction.TopToBottom));

            Assert.That(sfxTopSpan, Is.GreaterThan(sfxBottomSpan),
                $"{variant} MusicEffect artwork must be wider at top ({sfxTopSpan}px) than bottom ({sfxBottomSpan}px) for BottomToTop.");
            Assert.That(MainMenu.NativeSfxVolumeSliderDirection, Is.EqualTo(Slider.Direction.BottomToTop));
        }

        private static void DragSliderVertical(Slider slider, EventSystem events, float startBottomFraction, float endBottomFraction)
        {
            var area = (RectTransform)slider.handleRect.parent;
            var corners = new Vector3[4];
            area.GetWorldCorners(corners);
            Vector2 bottom = (corners[0] + corners[3]) * 0.5f;
            Vector2 top = (corners[1] + corners[2]) * 0.5f;
            Vector2 start = Vector2.Lerp(bottom, top, startBottomFraction);
            Vector2 end = Vector2.Lerp(bottom, top, endBottomFraction);

            var pointer = new PointerEventData(events)
            {
                button = PointerEventData.InputButton.Left,
                position = start,
                pressPosition = start,
                pointerPressRaycast = new RaycastResult
                {
                    gameObject = slider.gameObject,
                    screenPosition = start,
                },
            };

            slider.OnPointerDown(pointer);
            pointer.position = end;
            slider.OnDrag(pointer);
            slider.OnPointerUp(pointer);
        }

        private static (int topSpan, int bottomSpan) MeasureBarEndSpans(
            ICpkFileSystem files,
            TextureLoaderFactory loaderFactory,
            UiAtlasEntry entry)
        {
            string sheetPath = @"basedata.cpk\ui\UILib\" + entry.Library;
            string extension = Path.GetExtension(sheetPath);
            if (!files.FileExists(sheetPath))
            {
                sheetPath = Path.ChangeExtension(sheetPath, ".dds");
                extension = ".dds";
            }

            byte[] raw = files.ReadAllBytes(sheetPath);
            ITextureLoader loader = loaderFactory.GetTextureLoader(extension);
            using ITextureDataSource source = loader.Load(raw, out _);
            byte[] rgba = new byte[source.Width * source.Height * 4];
            source.CopyMipToRgba32(0, rgba);

            // Unity bottom-up rows: bottom of sprite = LibraryHeight - entry.Y - entry.Height, top = LibraryHeight - entry.Y - 1.
            int bottomRow = entry.LibraryHeight - entry.Y - entry.Height;
            int topRow = entry.LibraryHeight - entry.Y - 1;
            int inset = Math.Min(20, Math.Max(1, entry.Height / 10));

            int topSpan = MeasureOpaqueRowSpan(rgba, source.Width, entry.X, entry.Width, topRow - inset);
            int bottomSpan = MeasureOpaqueRowSpan(rgba, source.Width, entry.X, entry.Width, bottomRow + inset);
            return (topSpan, bottomSpan);
        }

        private static int MeasureOpaqueRowSpan(byte[] rgba, int textureWidth, int xStart, int width, int rowY)
        {
            int first = -1;
            int last = -1;
            int rowBase = rowY * textureWidth * 4;
            for (int dx = 0; dx < width; dx++)
            {
                byte alpha = rgba[rowBase + (xStart + dx) * 4 + 3];
                if (alpha > 32)
                {
                    if (first < 0)
                    {
                        first = dx;
                    }

                    last = dx;
                }
            }

            return first < 0 ? 0 : last - first + 1;
        }
    }
}
