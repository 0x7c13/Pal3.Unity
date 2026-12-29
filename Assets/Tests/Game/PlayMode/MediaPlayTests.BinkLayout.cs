// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Input;
    using Core.Command.SceCommands;
    using Command;
    using Command.Extensions;
    using Data;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Video;

    public sealed partial class MediaPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator StoryMovieRequiresTwoSecondsOnOneFingerOrKey()
        {
            yield return BootAndEnter();
            var manager = Get<VideoManager>();
            string skipText = Get<GameResourceProvider>().Codepage == 950 ? "長按跳過" : "长按跳过";
            Assert.That(manager.AudioPlaybackEnabled, Is.False);
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            var keyboard = _activeFieldInput.AddDevice<Keyboard>();
            var pad = _activeFieldInput.AddDevice<Gamepad>();
            var input = Get<InputManager>();
            input.RecordActiveDevice(touch);
#if PAL3
            const string movie = "Pal3op";
#elif PAL3A
            const string movie = "19f2";
#endif
            void Finger(UnityEngine.InputSystem.TouchPhase phase, int id = 5) =>
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = id, phase = phase, position = new Vector2(id * 40, 200) });
            var holds = (List<(ButtonControl Button, double Started)>)Field(manager, "_skipHolds");
            void SetHoldAge(double seconds)
            {
                Assert.That(holds.Count, Is.EqualTo(1));
                holds[0] = (holds[0].Button, Time.realtimeSinceStartupAsDouble - seconds);
            }
            try
            {
                manager.Execute(new PlayVideoCommand(movie));
                yield return null;
                var hint = (UnityEngine.UIElements.Label)Field(manager, "_skipHint");
                float Progress() => ((UnityEngine.UIElements.VisualElement)Field(manager, "_skipProgress")).style.width.value.value / 100;
                Assert.That(hint.visible, Is.False);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftArrow));
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.LeftShoulder));
                yield return null;
                Assert.That(hint.visible, Is.False);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                for (int tap = 0; tap < 2; tap++)
                {
                    Finger(UnityEngine.InputSystem.TouchPhase.Began);
                    yield return null;
                    Finger(UnityEngine.InputSystem.TouchPhase.Ended);
                    yield return null;
                    Assert.That(Field(manager, "_playback"), Is.Not.Null);
                    Assert.That(Progress(), Is.Zero);
                    Assert.That(hint.visible, Is.False);
                }
                Finger(UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                Assert.That(hint.text, Is.EqualTo(skipText));
                Assert.That(hint.visible, Is.True);
                Assert.That(hint.style.color.value, Is.EqualTo(Color.white));
                yield return null;
                Assert.That(hint.worldBound.xMin, Is.GreaterThan(GameViewport.Bounds.center.x));
                Assert.That(Screen.height - hint.worldBound.yMax, Is.GreaterThan(GameViewport.Bounds.yMin));
                Assert.That(hint.worldBound.xMax, Is.LessThan(GameViewport.Bounds.xMax));
                Assert.That(Screen.height - hint.worldBound.yMin, Is.LessThan(GameViewport.Bounds.center.y));
                yield return new WaitForSecondsRealtime(1.1f);
                Assert.That(Progress(), Is.InRange(.45f, .85f));
                yield return new WaitForSecondsRealtime(1.1f);
                Assert.That(Field(manager, "_playback"), Is.Null);
                Assert.That(hint.visible, Is.False);
                Finger(UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;

                manager.Execute(new PlayVideoCommand(movie));
                hint = (UnityEngine.UIElements.Label)Field(manager, "_skipHint");
                yield return null;
                Finger(UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                Finger(UnityEngine.InputSystem.TouchPhase.Began, 6);
                yield return null;
                Assert.That(holds.Count, Is.EqualTo(2));
                var secondFinger = holds[1];
                Finger(UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;
                Assert.That(holds, Has.Count.EqualTo(1));
                Assert.That(holds[0], Is.EqualTo(secondFinger));
                SetHoldAge(2.1);
                Finger(UnityEngine.InputSystem.TouchPhase.Canceled, 6);
                yield return null;
                Assert.That(Field(manager, "_playback"), Is.Not.Null, "Canceled touches must never skip.");
                Assert.That(Progress(), Is.Zero);
                Assert.That(hint.visible, Is.False);
                Finger(UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                SetHoldAge(2.1);
                Finger(UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;
                Assert.That(Field(manager, "_playback"), Is.Null, "Released between the threshold and the next frame.");

                manager.Execute(new PlayVideoCommand(movie));
                hint = (UnityEngine.UIElements.Label)Field(manager, "_skipHint");
                yield return null;
                // A delayed input update may deliver both events together.
                Assert.That(VideoManager.ReachedSkipThreshold(2 - 1e-10), Is.True);
                Assert.That(VideoManager.ReachedSkipThreshold(1.999), Is.False);
                double end = Time.realtimeSinceStartupAsDouble;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space), end - 2);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(), end);
                yield return null;
                Assert.That(Field(manager, "_playback"), Is.Null, "Use the event timestamps even within one input update.");

                manager.Execute(new PlayVideoCommand(movie));
                hint = (UnityEngine.UIElements.Label)Field(manager, "_skipHint");
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
                yield return null;
                Assert.That(hint.text, Is.EqualTo(skipText));
                SetHoldAge(1.5);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.North));
                yield return null;
                Assert.That(Field(manager, "_playback"), Is.Not.Null, "A new button must start its own hold.");
                Assert.That(Progress(), Is.LessThan(.2f));
                InputSystem.QueueStateEvent(pad, new GamepadState());
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
                yield return null;
                SetHoldAge(2.1);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(Field(manager, "_playback"), Is.Null);

                // Holding B while A is still pressed must neither inherit A's time
                // nor lose B's own start when A is released.
                manager.Execute(new PlayVideoCommand(movie));
                hint = (UnityEngine.UIElements.Label)Field(manager, "_skipHint");
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                yield return new WaitForSecondsRealtime(.8f);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South).WithButton(GamepadButton.East));
                yield return new WaitForSecondsRealtime(.6f);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.East));
                yield return null;
                Assert.That(Progress(), Is.InRange(.16f, .4f));
                yield return new WaitForSecondsRealtime(1.6f);
                Assert.That(Field(manager, "_playback"), Is.Null);
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;

                foreach (var button in new[] { GamepadButton.South, GamepadButton.East, GamepadButton.West, GamepadButton.North })
                {
                    manager.Execute(new PlayVideoCommand(movie));
                    hint = (UnityEngine.UIElements.Label)Field(manager, "_skipHint");
                    yield return null;
                    InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
                    yield return null;
                    Assert.That(hint.text, Is.EqualTo(skipText));
                    SetHoldAge(2.1);
                    if (button == GamepadButton.North)
                        InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                    Assert.That(Field(manager, "_playback"), Is.Null, button.ToString());
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                }
            }
            finally
            {
                manager.Execute(new ResetGameStateCommand());
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PackedBinkFramesMatchPlanarPlayback()
        {
            yield return BootAndEnter();
            var host = new GameObject("Bink frame comparison");
            var player = host.AddComponent<BinkVideoPlayer>();
            player.ManualUpdate = true;
            var target = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGB32);
            Texture2D readback = null;
            var reference = new List<Color32[]>();
            try
            {
                foreach (bool packed in new[] { false, true })
                {
                    player.UsePackedFrames = packed;
                    Assert.That(Get<Data.GameResourceProvider>().TryOpenBinkVideoStream(SecondMovie, out var stream), Is.True);
                    player.Play(stream, target, 0f, null, error => Assert.Fail(error.ToString()),
                        onVideoSize: (width, height) =>
                        {
                            target.Release();
                            target.width = width;
                            target.height = height;
                            target.Create();
                        }, audioEnabled: false);
                    readback ??= new Texture2D(target.width, target.height, TextureFormat.RGBA32, false, true);

                    // Exercise both upload buffers and reuse the first with a new frame.
                    for (int frame = 0; frame < 3; frame++)
                    {
                        player.Advance(.45);
                        yield return null;
                        Assert.That(player.IsPlaying, Is.True);
                        var previous = RenderTexture.active;
                        try
                        {
                            RenderTexture.active = target;
                            readback.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
                        }
                        finally
                        {
                            RenderTexture.active = previous;
                        }

                        Color32[] pixels = readback.GetPixels32();
                        if (!packed)
                        {
                            reference.Add(pixels);
                            continue;
                        }

                        Color32[] expected = reference[frame];
                        Assert.That(pixels.Length, Is.EqualTo(expected.Length));
                        for (int i = 0; i < pixels.Length; i++)
                        {
                            Color32 a = expected[i], b = pixels[i];
                            if (Mathf.Abs(a.r - b.r) > 2 || Mathf.Abs(a.g - b.g) > 2 || Mathf.Abs(a.b - b.b) > 2)
                                Assert.Fail($"Frame {frame}, pixel {i}: expected {a}, got {b}.");
                        }
                    }
                    player.Stop();
                }
                Assert.That(reference.Any(frame => frame.Any(p => Mathf.Abs(p.r - p.b) > 15)), Is.True);
            }
            finally
            {
                player.Stop();
                target.Release();
                Object.Destroy(readback);
                Object.Destroy(target);
                Object.Destroy(host);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalBinkFitsTheWholeViewportWithoutNestedLetterboxing()
        {
            yield return BootAndEnter();
            var manager = Get<VideoManager>();
            Assert.That(manager.AudioPlaybackEnabled, Is.False, "Ordinary QA must disable Bink audio before playing a movie.");
#if PAL3
            string[] names = { "LOGO", "1A", "Pal3op" };
#elif PAL3A
            string[] names = { "PAL3A", "19f2" };
#endif
            foreach (var size in new[] { new Vector2Int(1280, 720), new Vector2Int(1024, 768), new Vector2Int(720, 1280) })
            {
                var restoreSize = SetRenderSize(size);
                try
                {
                    yield return WaitForRenderSize(size);
                    foreach (string name in names)
                    {
                        manager.Execute(new PlayVideoCommand(name));
                        yield return null;
                        var playback = Field(manager, "_playback");
                        Assert.That(playback, Is.Not.Null, name);
                        var bink = (BinkVideoPlayer)Field(playback, "BinkPlayer");
                        Assert.That(bink, Is.Not.Null);
                        var image = (UnityEngine.UIElements.Image)Field(playback, "Image");
                        var texture = (RenderTexture)image.image;
                        Assert.That(manager.HasPicture, Is.True);
                        Assert.That(texture.width, Is.EqualTo(bink.VideoWidth));
                        Assert.That(texture.height, Is.EqualTo(bink.VideoHeight));
                        Rect viewport = image.parent.worldBound;
                        Assert.That(image.parent.style.backgroundColor.value, Is.EqualTo(Color.black));
                        Assert.That(viewport.width, Is.EqualTo(Screen.width).Within(1));
                        Assert.That(viewport.height, Is.EqualTo(Screen.height).Within(1));
                        Rect content = image.worldBound;
                        float scale = Mathf.Min(viewport.width / bink.VideoWidth, viewport.height / bink.VideoHeight);
                        Assert.That(content.width, Is.EqualTo(bink.VideoWidth * scale).Within(1), name + " must reach a viewport edge");
                        Assert.That(content.height, Is.EqualTo(bink.VideoHeight * scale).Within(1), name + " must preserve its source aspect");
                        manager.Execute(new ResetGameStateCommand());
                        yield return null;
                        Assert.That(manager.HasPicture, Is.False);
                        Assert.That(image.panel, Is.Null);
                        Assert.That(texture == null, Is.True, "Owned movie textures must be released on skip.");
                    }
                }
                finally
                {
                    manager.Execute(new ResetGameStateCommand());
                    restoreSize();
                }
            }
        }
    }
}
