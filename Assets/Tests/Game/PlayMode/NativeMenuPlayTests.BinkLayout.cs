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
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Video;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator StoryMovieRequiresThreeSecondsOnOneFingerOrKey()
        {
            yield return BootAndEnter();
            var manager = Get<VideoManager>();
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
                var hint = (TMPro.TextMeshProUGUI)Field(manager, "_skipHint");
                var progress = (RectTransform)Field(manager, "_skipProgress");
                Assert.That(hint.gameObject.activeSelf, Is.False);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftArrow));
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.LeftShoulder));
                yield return null;
                Assert.That(hint.gameObject.activeSelf, Is.False);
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
                    Assert.That(progress.anchorMax.x, Is.Zero);
                    Assert.That(hint.gameObject.activeSelf, Is.False);
                }
                Finger(UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                Assert.That(hint.text, Does.Contain("屏幕"));
                Assert.That(hint.gameObject.activeInHierarchy, Is.True);
                Assert.That(hint.color, Is.EqualTo(Color.white));
                Assert.That(hint.faceColor, Is.EqualTo((Color32)Color.white));
                Assert.That(hint.outlineColor, Is.EqualTo((Color32)Color.black));
                Assert.That(hint.outlineWidth, Is.Positive);
                var corners = new Vector3[4];
                hint.rectTransform.GetWorldCorners(corners);
                Assert.That(corners[0].x, Is.GreaterThan(Screen.safeArea.center.x));
                Assert.That(corners[0].y, Is.GreaterThan(Screen.safeArea.yMin));
                Assert.That(corners[2].x, Is.LessThan(Screen.safeArea.xMax));
                Assert.That(corners[2].y, Is.LessThan(Screen.safeArea.center.y));
                yield return new WaitForSecondsRealtime(1.6f);
                Assert.That(progress.anchorMax.x, Is.InRange(.45f, .85f));
                yield return new WaitForSecondsRealtime(1.6f);
                Assert.That(Field(manager, "_playback"), Is.Null);
                Assert.That(hint.gameObject.activeSelf, Is.False);
                Finger(UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;

                manager.Execute(new PlayVideoCommand(movie));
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
                SetHoldAge(3.1);
                Finger(UnityEngine.InputSystem.TouchPhase.Canceled, 6);
                yield return null;
                Assert.That(Field(manager, "_playback"), Is.Not.Null, "Canceled touches must never skip.");
                Assert.That(progress.anchorMax.x, Is.Zero);
                Assert.That(hint.gameObject.activeSelf, Is.False);
                Finger(UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                SetHoldAge(3.1);
                Finger(UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;
                Assert.That(Field(manager, "_playback"), Is.Null, "Released between the threshold and the next frame.");

                manager.Execute(new PlayVideoCommand(movie));
                yield return null;
                // A delayed input update may deliver both events together.
                Assert.That(VideoManager.ReachedSkipThreshold(3 - 1e-10), Is.True);
                Assert.That(VideoManager.ReachedSkipThreshold(2.999), Is.False);
                double end = Time.realtimeSinceStartupAsDouble;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space), end - 3);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(), end);
                yield return null;
                Assert.That(Field(manager, "_playback"), Is.Null, "Use the event timestamps even within one input update.");

                manager.Execute(new PlayVideoCommand(movie));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
                yield return null;
                Assert.That(hint.text, Does.Contain("空格"));
                SetHoldAge(2.5);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.North));
                yield return null;
                Assert.That(Field(manager, "_playback"), Is.Not.Null, "A new button must start its own hold.");
                Assert.That(progress.anchorMax.x, Is.LessThan(.2f));
                InputSystem.QueueStateEvent(pad, new GamepadState());
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
                yield return null;
                SetHoldAge(3.1);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(Field(manager, "_playback"), Is.Null);

                // Holding B while A is still pressed must neither inherit A's time
                // nor lose B's own start when A is released.
                manager.Execute(new PlayVideoCommand(movie));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                yield return new WaitForSecondsRealtime(.8f);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South).WithButton(GamepadButton.East));
                yield return new WaitForSecondsRealtime(.6f);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.East));
                yield return null;
                Assert.That(progress.anchorMax.x, Is.InRange(.16f, .4f));
                yield return new WaitForSecondsRealtime(2.6f);
                Assert.That(Field(manager, "_playback"), Is.Null);
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;

                foreach (var button in new[] { GamepadButton.South, GamepadButton.East, GamepadButton.West, GamepadButton.North })
                {
                    manager.Execute(new PlayVideoCommand(movie));
                    yield return null;
                    InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
                    yield return null;
                    Assert.That(hint.text, Does.Contain("A/B/X/Y"));
                    SetHoldAge(3.1);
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
            var canvas = (Canvas)Field(manager, "_videoPlayerUI");
            var template = (UnityEngine.Video.VideoPlayer)Field(manager, "_videoPlayerTemplate");
            RawImage image = canvas.GetComponentsInChildren<RawImage>(true).Single(i => i.texture == template.targetTexture);
            Texture original = image.texture;
            var fitter = image.GetComponent<AspectRatioFitter>();
            float previousAspect = fitter.aspectRatio;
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
                    foreach (string name in names)
                    {
                        manager.Execute(new PlayVideoCommand(name));
                        yield return null;
                        Canvas.ForceUpdateCanvases();
                        var playback = Field(manager, "_playback");
                        Assert.That(playback, Is.Not.Null, name);
                        var bink = (BinkVideoPlayer)Field(playback, "BinkPlayer");
                        Assert.That(bink, Is.Not.Null);
                        var texture = (RenderTexture)image.texture;
                        Assert.That(texture, Is.Not.SameAs(original));
                        Assert.That(texture.width, Is.EqualTo(bink.VideoWidth));
                        Assert.That(texture.height, Is.EqualTo(bink.VideoHeight));
                        Rect viewport = ((RectTransform)image.transform.parent).rect;
                        Image background = canvas.GetComponentsInChildren<Image>(true).Single(i => i.name == "Video black background");
                        Assert.That(background.color, Is.EqualTo(Color.black));
                        Assert.That(background.rectTransform.rect.size, Is.EqualTo(viewport.size));
                        Rect content = image.rectTransform.rect;
                        float scale = Mathf.Min(viewport.width / bink.VideoWidth, viewport.height / bink.VideoHeight);
                        Assert.That(content.width, Is.EqualTo(bink.VideoWidth * scale).Within(1), name + " must reach a viewport edge");
                        Assert.That(content.height, Is.EqualTo(bink.VideoHeight * scale).Within(1), name + " must preserve its source aspect");
                        manager.Execute(new ResetGameStateCommand());
                        yield return null;
                        Assert.That(image.texture, Is.SameAs(original));
                        Assert.That(fitter.aspectRatio, Is.EqualTo(previousAspect));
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
