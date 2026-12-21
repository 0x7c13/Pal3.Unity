// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using GameSystems.Team;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using UI.NativeMenus;
    using Camera = UnityEngine.Camera;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FlyInitializationFailureCancelsItsScriptOwnerAndPreservesUnrelatedScripts()
        {
            yield return BootAndEnter();
            using var world = new EncampM06WorldScope();
            using var scope = new EncampNativeScope();
            var scripts = Get<ScriptManager>();
            var host = Get<MiniGameHost>();
            var states = Get<GameStateManager>();
            var variables = Get<IUserVariableStore<ushort, int>>();
            var file = (SceFile)Field(scripts, "_currentSceFile");
            const uint ownerId = 64387, otherId = 64388;
            const ushort ownerTail = 0xf6d1, otherTail = 0xf6d2;
            int oldOwner = variables.Get(ownerTail), oldOther = variables.Get(otherTail);
            Func<Texture2D> capture = host.Runtime.Context.CaptureFlyBackground;
            Assert.That(file.ScriptBlocks.ContainsKey(ownerId) || file.ScriptBlocks.ContainsKey(otherId), Is.False);
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
            try
            {
                variables.Set(ownerTail, 0);
                variables.Set(otherTail, 0);
                foreach (var entry in new[] { (Id: ownerId, Marker: ownerTail), (Id: otherId, Marker: otherTail) })
                {
                    using var stream = new MemoryStream();
                    using var writer = new BinaryWriter(stream);
                    writer.Write(entry.Id == ownerId ? (ushort)105 : (ushort)1);
                    writer.Write((ushort)0);
                    if (entry.Id == otherId)
                        writer.Write(30f);
                    writer.Write((ushort)13);
                    writer.Write((ushort)1);
                    writer.Write(99);
                    writer.Write(entry.Marker);
                    file.ScriptBlocks.Add(entry.Id, new SceScriptBlock
                    {
                        Id = entry.Id,
                        Description = "Controlled failed Fly admission and independent waiting script",
                        ScriptData = stream.ToArray(),
                        UserVariables = Array.Empty<SceUserVarInfo>(),
                    });
                }
                const string fault = "Controlled production Fly script admission failure";
                host.Runtime.Context.CaptureFlyBackground = () => throw new IOException(fault);
                Assert.That(scripts.TryAddScript(otherId, false, out var other), Is.True);
                Assert.That(scripts.TryAddScript(ownerId, false, out var owner), Is.True);
                Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
                var failure = Assert.Throws<System.Reflection.TargetInvocationException>(() => scripts.Update(0f));
                Assert.That(failure.InnerException, Is.TypeOf<IOException>());
                Assert.That(failure.InnerException.Message, Is.EqualTo(fault));
                Assert.That(host.Current, Is.Null);
                Assert.That(scripts.IsRunnerActive(owner), Is.False);
                Assert.That(scripts.IsRunnerActive(other), Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene), "The unrelated script still owns a cutscene, with no empty UI left behind.");
                Assert.That(variables.Get(ownerTail), Is.Zero);
                scripts.Update(0f);
                scripts.Update(30f);
                Assert.That(variables.Get(ownerTail), Is.Zero);
                Assert.That(variables.Get(otherTail), Is.EqualTo(99));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }
            finally
            {
                host.Runtime.Context.CaptureFlyBackground = capture;
                Call(scripts, "ClearScripts");
                file.ScriptBlocks.Remove(ownerId);
                file.ScriptBlocks.Remove(otherId);
                variables.Set(ownerTail, oldOwner);
                variables.Set(otherTail, oldOther);
                states.TryGoToState(GameState.Gameplay);
            }
        }

        private static FlyPresentation FlyFullView(MiniGameScreen screen) =>
            ((List<IDisposable>)Field(screen, "_owned")).OfType<FlyPresentation>().Single();

        private static T FlyFullNode<T>(MiniGameScreen screen, string name) where T : Component =>
            screen.Root.GetComponentsInChildren<T>(true).Single(item => item.name == name);

        private static string FlyFullTextureHash(Texture2D texture)
        {
            Color32[] pixels = texture.GetPixels32();
            var bytes = new byte[pixels.Length * 4];
            for (int i = 0; i < pixels.Length; i++)
            {
                bytes[i * 4] = pixels[i].r;
                bytes[i * 4 + 1] = pixels[i].g;
                bytes[i * 4 + 2] = pixels[i].b;
                bytes[i * 4 + 3] = pixels[i].a;
            }
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        private sealed class FlyFullCaptureObserver : IDisposable
        {
            private readonly MiniGameContext _context = Get<MiniGameHost>().Runtime.Context;
            internal readonly Func<Texture2D> Original;
            internal readonly List<Texture2D> Textures = new();
            internal readonly List<string> Scenes = new();
            internal int Calls;

            internal FlyFullCaptureObserver()
            {
                Original = _context.CaptureFlyBackground;
                Assert.That(Original, Is.Not.Null, "Formal Pal3 must bind its actual world owner, not the preview null-background policy.");
                _context.CaptureFlyBackground = Capture;
            }

            private Texture2D Capture()
            {
                var camera = (Camera)Field(Get<global::Pal3.Game.Camera.CameraManager>(), "_camera");
                RenderTexture target = camera.targetTexture, active = RenderTexture.active;
                var info = Get<SceneManager>().GetCurrentScene().GetSceneInfo();
                Calls++;
                Texture2D texture = null;
                try
                {
                    texture = Original(); // Observe the real service; never fabricate pixels.
                    Assert.That(camera.targetTexture, Is.SameAs(target));
                    Assert.That(RenderTexture.active, Is.SameAs(active));
                    Assert.That(texture, Is.Not.Null);
                    Assert.That(texture.width, Is.EqualTo(800));
                    Assert.That(texture.height, Is.EqualTo(600));
                    Assert.That(texture.format, Is.EqualTo(TextureFormat.RGB24));
                    if (Calls == 1)
                        Assert.That(texture.GetPixels32().Distinct().Count(), Is.GreaterThan(32), "First capture is the actual scene; the controlled-camera negative may be uniform.");
                    Textures.Add(texture);
                    Scenes.Add(info.CityName + "/" + info.SceneName);
                    Debug.Log("NativeFly actual world capture " + Newtonsoft.Json.JsonConvert.SerializeObject(new
                    {
                        call = Calls,
                        scene = Scenes.Last(),
                        width = texture.width,
                        height = texture.height,
                        hash = FlyFullTextureHash(texture),
                        targetRestored = true,
                        activeRestored = true,
                    }));
                    return texture;
                }
                catch
                {
                    // Ownership has not returned to the presentation yet.
                    if (texture != null)
                        Object.Destroy(texture);
                    throw;
                }
            }

            internal void AssertOwned(MiniGameScreen screen, string city = null, string room = null)
            {
                Assert.That(Calls, Is.EqualTo(Textures.Count));
                RawImage background = FlyFullNode<RawImage>(screen, "Native fly background");
                Assert.That(background.texture, Is.SameAs(Textures.Last()));
                Assert.That(background.enabled && FlyFullView(screen).HasBackground, Is.True);
                Assert.That(background.color.a, Is.EqualTo(62f / 255).Within(.00001));
                if (city != null)
                    Assert.That(Scenes.Last(), Is.EqualTo(city + "/" + room).IgnoreCase);
            }

            public void Dispose() => _context.CaptureFlyBackground = Original;
        }

        private static void FlyFullAssertFrame(RawImage fly, int bottomY)
        {
            Assert.That(fly.texture, Is.Not.Null);
            Assert.That(fly.texture.width, Is.EqualTo(1024));
            Assert.That(fly.texture.height, Is.EqualTo(1024));
            Assert.That(fly.rectTransform.sizeDelta, Is.EqualTo(new Vector2(48, 48)));
            Assert.That(fly.uvRect, Is.EqualTo(new Rect(894f / 1024, bottomY / 1024f, 32f / 1024, 32f / 1024)));
        }

        private static void FlyFullAssertDead(MiniGameScreen screen, RawImage fly)
        {
            FlyFullAssertFrame(fly, 134);
            Assert.That(fly.texture, Is.SameAs(screen.Art.Get(@"SubGame\KillFlyer\FlyerDie.tga").texture));
        }

        private static IEnumerator FlyFullResultReady(MiniGameScreen screen)
        {
            FlyPresentation view = FlyFullView(screen);
            Assert.That(view.State.ResultVisible, Is.True);
            if (view.State.ResultElapsed < .5f)
            {
                screen.Primary();
                Assert.That(screen.IsOpen, Is.True, "Old death/press is not a fresh result confirmation.");
                while (view.State.ResultElapsed < .5f)
                {
                    yield return null;
                    screen.Advance(.25f, default);
                }
                Assert.That(view.CanConfirm, Is.False, "The completion callback itself cannot consume old input.");
            }
            // The existing once-economy regression deliberately advances an
            // additional second before this helper. Do not press a result
            // that is already ready, as the primary action would start another round.
            if (!view.CanConfirm)
            {
                screen.Primary();
                Assert.That(screen.IsOpen, Is.True);
                yield return null;
            }
            Assert.That(view.CanConfirm, Is.True);
        }

        private static void FlyFullAssertLayout(MiniGameScreen screen)
        {
            Assert.That(screen.Board.sizeDelta, Is.EqualTo(new Vector2(800, 600)));
            Assert.That(screen.Board.anchoredPosition, Is.EqualTo(Vector2.zero));
            foreach (string name in new[] { "Panel fill" }.Concat(Enumerable.Range(0, 8).Select(index => "Frame " + index)))
            {
                Transform old = screen.Board.Find(name);
                Assert.That(old, Is.Not.Null);
                Assert.That(old.gameObject.activeSelf, Is.False, "Opaque old decoration may not cover a correct snapshot: " + name);
            }
            Assert.That(screen.Root.parent.GetComponent<Image>().color, Is.EqualTo(Color.black));
            Assert.That(FlyFullNode<RawImage>(screen, "Native fly background").raycastTarget, Is.False);
        }

        private static void FlyFullAssertNote(MiniGameScreen screen, int reward)
        {
            Assert.That(FlyFullView(screen).State.NoteRect, Is.EqualTo(new Rect(300, 158, 132, 132)));
            Image center = FlyFullNode<Image>(screen, "Native fly note 8");
            Assert.That(center.enabled && center.gameObject.activeInHierarchy, Is.True);
            Assert.That(center.rectTransform.anchoredPosition, Is.EqualTo(new Vector2(-34, 76)));
            Assert.That(center.rectTransform.sizeDelta, Is.EqualTo(new Vector2(68, 68)));
            Assert.That(center.sprite.rect.size, Is.EqualTo(new Vector2(32, 32)));
            Color32[] pixels = ((Texture2D)center.sprite.texture).GetPixels32();
            Assert.That(pixels.Length, Is.EqualTo(1024));
            Assert.That(pixels.All(pixel => pixel.r == 0 && pixel.g == 0 && pixel.b == 0 && pixel.a == 207), Is.True,
                "Note8 retains native black/alpha207; Frame() would clear it.");
            TextMeshProUGUI text = FlyFullNode<TextMeshProUGUI>(screen, "Native fly result");
            Assert.That(text.gameObject.activeInHierarchy, Is.True);
            Assert.That(text.GetParsedText(), Does.Contain("打死苍蝇").And.Contain("获得金钱").And.Contain(reward.ToString()));
            Assert.That(text.GetParsedText(), Does.Not.Contain("\\n"));
            Assert.That(text.color, Is.EqualTo((Color)new Color32(31, 251, 255, 255)));
        }

        private static float[] FlyFullBounds(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector2 low = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
            Vector2 high = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
            return new[] { low.x, low.y, high.x, high.y };
        }

        private static float[] FlyFullLogicalBounds(MiniGameScreen screen, Rect rect)
        {
            Vector2 low = RectTransformUtility.WorldToScreenPoint(null, screen.Root.TransformPoint(rect.min));
            Vector2 high = RectTransformUtility.WorldToScreenPoint(null, screen.Root.TransformPoint(rect.max));
            return new[] { low.x, low.y, high.x, high.y };
        }

        private static Color32[] FlyFullCapture(MiniGameScreen screen, Vector2Int size, string name)
        {
            Assert.That(screen.Canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size));
            Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                Assert.That(shot.width, Is.EqualTo(size.x));
                Assert.That(shot.height, Is.EqualTo(size.y));
                Color32[] pixels = shot.GetPixels32();
                Assert.That(pixels.Distinct().Count(), Is.GreaterThan(32));
                if (PlayModeTestArtifacts.TryGetOptionalDirectory(out string directory, "FlyFullNative"))
                {
                    string stem = size.x + "x" + size.y + "-" + name;
                    File.WriteAllBytes(Path.Combine(directory, stem + ".png"), shot.EncodeToPNG());
                    RawImage background = FlyFullNode<RawImage>(screen, "Native fly background");
                    FlyPresentationState state = FlyFullView(screen).State;
                    var scene = Get<SceneManager>().GetCurrentScene().GetSceneInfo();
                    var warningCorners = new Vector3[4];
                    screen.Status.rectTransform.GetWorldCorners(warningCorners);
                    Button discard = Pal3MiniGameSoundsButton(screen, "离开");
                    var discardCorners = new Vector3[4];
                    ((RectTransform)discard.transform).GetWorldCorners(discardCorners);
                    File.WriteAllText(Path.Combine(directory, stem + ".json"), Newtonsoft.Json.JsonConvert.SerializeObject(new
                    {
                        scope = "Actual normal Overlay and world-owner snapshot; controlled world, virtual/component input; not phone/native-D3D pixels",
                        stage = name,
                        width = size.x,
                        height = size.y,
                        scene = scene.CityName + "/" + scene.SceneName,
                        hasBackground = FlyFullView(screen).HasBackground,
                        snapshotFormat = ((Texture2D)background.texture).format.ToString(),
                        snapshotSize = new[] { background.texture.width, background.texture.height },
                        inputFrame = screen.InputFrame,
                        canConfirm = FlyFullView(screen).CanConfirm,
                        warningVisible = screen.Status.gameObject.activeInHierarchy,
                        warning = screen.Status.GetParsedText(),
                        warningBounds = new[] { warningCorners[0].x, warningCorners[0].y, warningCorners[2].x, warningCorners[2].y },
                        discardVisible = discard.gameObject.activeInHierarchy && discard.GetComponentInChildren<TextMeshProUGUI>().text == "放弃并离开",
                        discardBounds = new[] { discardCorners[0].x, discardCorners[0].y, discardCorners[2].x, discardCorners[2].y },
                        discardLabel = discard.GetComponentInChildren<TextMeshProUGUI>().GetParsedText(),
                        backgroundAlpha = background.color.a,
                        backgroundEnabled = background.enabled,
                        flies = screen.Board.GetComponentsInChildren<RawImage>(true)
                            .Where(item => item.name.StartsWith(@"SubGame\KillFlyer\Flyer", StringComparison.OrdinalIgnoreCase))
                            .Select(item => new
                            {
                                item.name,
                                active = item.gameObject.activeSelf,
                                uv = new[] { item.uvRect.x, item.uvRect.y, item.uvRect.width, item.uvRect.height },
                                position = new[] { item.rectTransform.anchoredPosition.x, item.rectTransform.anchoredPosition.y },
                                angle = item.rectTransform.localEulerAngles.z,
                            }).ToArray(),
                        resultTextVisible = FlyFullNode<TextMeshProUGUI>(screen, "Native fly result").gameObject.activeInHierarchy,
                        noteCenterEnabled = FlyFullNode<Image>(screen, "Native fly note 8").enabled,
                        snapshotHash = FlyFullTextureHash((Texture2D)background.texture),
                        boardSize = new[] { screen.Board.rect.width, screen.Board.rect.height },
                        state.Elapsed,
                        state.ResultElapsed,
                        state.ResultVisible,
                        state.CostVisible,
                        state.CostAlpha,
                        paddleAim = new[] { FlyNativeView(screen).State.Aim.x, FlyNativeView(screen).State.Aim.y },
                        paddlePosition = new[] { FlyNativeImage(screen).rectTransform.anchoredPosition.x, FlyNativeImage(screen).rectTransform.anchoredPosition.y },
                        paddleEnabled = FlyNativeImage(screen).enabled,
                        paddleBounds = FlyFullBounds(FlyNativeImage(screen).rectTransform),
                        paddleSprite = FlyNativeImage(screen).sprite.name,
                        paddleSpriteRect = new[] { FlyNativeImage(screen).sprite.rect.x, FlyNativeImage(screen).sprite.rect.y,
                            FlyNativeImage(screen).sprite.rect.width, FlyNativeImage(screen).sprite.rect.height },
                        boardBounds = FlyFullBounds(screen.Board),
                        costBounds = FlyFullBounds(FlyFullNode<TextMeshProUGUI>(screen, "Native fly cost").rectTransform),
                        noteCenterBounds = FlyFullBounds(FlyFullNode<Image>(screen, "Native fly note 8").rectTransform),
                        insideEdgeBounds = FlyFullLogicalBounds(screen, new Rect(370, 52, 28, 56)),
                        outsideEdgeBounds = FlyFullLogicalBounds(screen, new Rect(402, 50, 28, 60)),
                        frozenProbeBounds = FlyFullLogicalBounds(screen, new Rect(-340, -100, 80, 80)),
                        clipEnabled = screen.Board.GetComponent<RectMask2D>().enabled,
                        clipSoftness = new[] { screen.Board.GetComponent<RectMask2D>().softness.x, screen.Board.GetComponent<RectMask2D>().softness.y },
                        clipPadding = new[] { screen.Board.GetComponent<RectMask2D>().padding.x, screen.Board.GetComponent<RectMask2D>().padding.y,
                            screen.Board.GetComponent<RectMask2D>().padding.z, screen.Board.GetComponent<RectMask2D>().padding.w },
                        nativeNoteRect = new[] { state.NoteRect.x, state.NoteRect.y, state.NoteRect.width, state.NoteRect.height },
                        oldDecorationsHidden = !screen.Board.Find("Panel fill").gameObject.activeSelf &&
                            Enumerable.Range(0, 8).All(index => !screen.Board.Find("Frame " + index).gameObject.activeSelf),
                    }, Newtonsoft.Json.Formatting.Indented));
                }

                return pixels;
            }
            finally { Object.Destroy(shot); }
        }

        private static IEnumerator FlyFullOverflowVisual(MiniGameScreen screen, Button discard)
        {
            Assert.That(Application.isBatchMode, Is.False, "Overflow visual proof requires the same real nonbatch Overlay run.");
            yield return new WaitForEndOfFrame();
            var size = new Vector2Int(Screen.width, Screen.height);
            FlyFullCapture(screen, size, "overflow-warning-discard");
            var warning = new Vector3[4];
            var button = new Vector3[4];
            screen.Status.rectTransform.GetWorldCorners(warning);
            ((RectTransform)discard.transform).GetWorldCorners(button);
            float gapPixels = Math.Max(Math.Max(warning[0].x - button[2].x, button[0].x - warning[2].x),
                Math.Max(warning[0].y - button[2].y, button[0].y - warning[2].y));
            Assert.That(gapPixels, Is.GreaterThan(0),
                "The actual visible overflow warning and discard control require a positive physical-pixel separation.");
            Debug.Log("NativeFly overflow visual bounds " + Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                width = size.x,
                height = size.y,
                gapPixels,
                warning = new[] { warning[0].x, warning[0].y, warning[2].x, warning[2].y },
                discard = new[] { button[0].x, button[0].y, button[2].x, button[2].y },
                message = screen.Status.GetParsedText(),
                label = discard.GetComponentInChildren<TextMeshProUGUI>().GetParsedText(),
            }));
        }

        private static int FlyFullChanged(RectTransform rect, Vector2Int size, Color32[] first, Color32[] second)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector2 low = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
            Vector2 high = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
            int changed = 0;
            for (int y = Math.Max(0, Mathf.CeilToInt(low.y) + 2); y < Math.Min(size.y, Mathf.FloorToInt(high.y) - 2); y++)
                for (int x = Math.Max(0, Mathf.CeilToInt(low.x) + 2); x < Math.Min(size.x, Mathf.FloorToInt(high.x) - 2); x++)
                    if (!first[y * size.x + x].Equals(second[y * size.x + x]))
                        changed++;
            return changed;
        }

        private static float FlyFullMagentaFraction(Color32[] pixels, int width, int height, Rect normalized)
        {
            int count = 0, matches = 0;
            for (int y = Math.Max(0, Mathf.CeilToInt(normalized.yMin * height)); y < Math.Min(height, Mathf.FloorToInt(normalized.yMax * height)); y++)
                for (int x = Math.Max(0, Mathf.CeilToInt(normalized.xMin * width)); x < Math.Min(width, Mathf.FloorToInt(normalized.xMax * width)); x++)
                {
                    Color32 pixel = pixels[y * width + x];
                    count++;
                    if (pixel.r > 240 && pixel.b > 240 && pixel.g < 16)
                        matches++;
                }
            Assert.That(count, Is.GreaterThan(0));
            return (float)matches / count;
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FlyFullNativeOverlay800x600FreezesItsWorldAndShowsTheOriginalResult() => FlyFullOverlay(new Vector2Int(800, 600));

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FlyFullNativeOverlay1280x720FreezesItsWorldAndShowsTheOriginalResult() => FlyFullOverlay(new Vector2Int(1280, 720));

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FlyFullNativeOverlay1560x720FreezesItsWorldAndShowsTheOriginalResult() => FlyFullOverlay(new Vector2Int(1560, 720));

        private static IEnumerator FlyFullOverlay(Vector2Int size)
        {
            Assert.That(Application.isBatchMode, Is.False, "Actual normal Overlay requires real Game-view frames.");
            yield return BootAndEnter();
            using var logs = new WorldFireLogs();
            using var paused = new Native17PausedWorld();
            using var world = new EncampM06WorldScope();
            using var scope = new EncampNativeScope();
            using var devices = new AppraisalNativeDevices();
            using var capture = new FlyFullCaptureObserver();
            Action restoreSize = SetRenderSize(size);
            var camera = (Camera)Field(Get<global::Pal3.Game.Camera.CameraManager>(), "_camera");
            int mask = camera.cullingMask;
            CameraClearFlags clear = camera.clearFlags;
            Color backgroundColor = camera.backgroundColor;
            var markerObject = new GameObject("QA UI-only snapshot exclusion marker", typeof(RectTransform), typeof(Canvas));
            var markerCanvas = markerObject.GetComponent<Canvas>();
            markerCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            markerCanvas.sortingOrder = 32000;
            var marker = MiniGameScreen.Rect("UI-only magenta", markerObject.transform, new Vector2(64, 48), Vector2.zero);
            marker.anchorMin = marker.anchorMax = marker.pivot = Vector2.one;
            marker.anchoredPosition = new Vector2(-8, -8);
            var markerImage = marker.gameObject.AddComponent<Image>();
            markerImage.color = Color.magenta;
            markerImage.raycastTarget = false;
            MiniGameScreen screen = null;
            try
            {
                yield return null;
                var inventory = Get<InventoryManager>();
                inventory.RestoreInventory(0, inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value));
                var progress = Get<PlayerProgressManager>();
                progress.Execute(new ActorSetAttributeValueCommand(0, 0, Math.Min(200, progress.GetMaximumAttributes(0)[0])));
                int health = progress.GetCurrentAttributes(0)[0];
                Assert.That(health, Is.GreaterThan(1));
                screen = FlyNativeOpen();
                yield return FlyNativeReady(screen);
                capture.AssertOwned(screen);
                Assert.That(capture.Calls, Is.EqualTo(1));
                FlyFullAssertLayout(screen);
                RawImage fly = FlyNativeLiveFly(screen);
                FlyFullAssertFrame(fly, 101);
                FlyPresentation view = FlyFullView(screen);
                TextMeshProUGUI cost = FlyFullNode<TextMeshProUGUI>(screen, "Native fly cost");
                Assert.That(cost.gameObject.activeInHierarchy, Is.True);
                Assert.That(cost.GetParsedText(), Is.EqualTo("精减少 " + Math.Max(1, health / 100)));
                Assert.That(cost.color.r, Is.EqualTo(31f / 255).Within(.0001));
                Assert.That(cost.color.g, Is.EqualTo(251f / 255).Within(.0001));
                Assert.That(cost.rectTransform.anchoredPosition, Is.EqualTo(new Vector2(-16, 126)));
                var expected = new System.Random(1);
                Assert.That(expected.NextDouble(), Is.GreaterThanOrEqualTo(.1));
                expected.Next(-6, 6);
                expected.Next(1, 21);
                expected.NextDouble();
                expected.NextDouble();
                Assert.That(screen.Random.Value, Is.EqualTo((float)expected.NextDouble()), "No additional display/capture/Heading RNG draw.");
                Vector2 previous = fly.rectTransform.anchoredPosition;
                screen.Advance(.1f, default);
                Vector2 motion = fly.rectTransform.anchoredPosition - previous;
                Assert.That(motion.sqrMagnitude, Is.GreaterThan(0));
                float wantedHeading = -Mathf.Atan2(motion.x, motion.y) * Mathf.Rad2Deg;
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(fly.rectTransform.localEulerAngles.z, wantedHeading)), Is.LessThan(.01f));
                Assert.That(cost.color.a, Is.LessThan(1));
                string frozen = FlyFullTextureHash(capture.Textures[0]);
                yield return new WaitForEndOfFrame();
                Color32[] running = FlyFullCapture(screen, size, "running-ui-probe");
                var corners = new Vector3[4];
                marker.GetWorldCorners(corners);
                Rect markerUv = Rect.MinMaxRect((corners[0].x + 4) / size.x, (corners[0].y + 4) / size.y,
                    (corners[2].x - 4) / size.x, (corners[2].y - 4) / size.y);
                Assert.That(FlyFullMagentaFraction(running, size.x, size.y, markerUv), Is.GreaterThan(.9f));
                Assert.That(FlyFullMagentaFraction(capture.Textures[0].GetPixels32(), 800, 600, markerUv), Is.LessThan(.1f), "World capture excludes actual visible UI marker/new minigame.");
                markerObject.SetActive(false);
                // Actual Mouse hover followed by sampled pad direction reaches
                // the logical edge. Do not set the swatter/mesh pose privately.
                yield return FlyNativeMouse(devices.Mouse, screen, new Vector2(380, 80), false);
                InputSystem.QueueStateEvent(devices.Pad, new GamepadState { leftStick = Vector2.right });
                yield return null;
                MiniGameInput edgeInput = MiniGameInput.Devices();
                Assert.That(edgeInput.Direction.x, Is.GreaterThan(.9f));
                screen.Advance(.25f, edgeInput);
                InputSystem.QueueStateEvent(devices.Pad, new GamepadState());
                yield return null;
                screen.Advance(0, MiniGameInput.Devices());
                Assert.That(FlyNativeView(screen).State.Aim.x, Is.EqualTo(400).Within(.01f));
                Image paddle = FlyNativeImage(screen);
                Assert.That(paddle.enabled, Is.True);
                var insideEdge = MiniGameScreen.Rect("QA inside native pane", screen.Root, new Vector2(28, 56), new Vector2(384, 80));
                var outsideEdge = MiniGameScreen.Rect("QA outside native pane", screen.Root, new Vector2(28, 60), new Vector2(416, 80));
                try
                {
                    yield return new WaitForEndOfFrame();
                    Color32[] edgeVisible = FlyFullCapture(screen, size, "edge-visible");
                    paddle.enabled = false;
                    Color32[] edgeHidden;
                    try
                    {
                        yield return new WaitForEndOfFrame();
                        edgeHidden = FlyFullCapture(screen, size, "edge-hidden-negative");
                    }
                    finally { paddle.enabled = true; }
                    Assert.That(FlyFullChanged(insideEdge, size, edgeVisible, edgeHidden), Is.GreaterThan(40));
                    if (size.x > 800)
                        Assert.That(FlyFullChanged(outsideEdge, size, edgeVisible, edgeHidden), Is.Zero,
                            "Actual native RectMask clips the would-be paddle right edge432.5; metadata alone is insufficient.");
                    else
                        Debug.Log("NativeFly4:3 outside-paddle region is beyond Screen; no independent wide-bar mask claim for this ratio.");
                }
                finally
                {
                    Object.Destroy(insideEdge.gameObject);
                    Object.Destroy(outsideEdge.gameObject);
                }
                camera.cullingMask = 0;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.magenta;
                yield return new WaitForEndOfFrame();
                Color32[] changedWorld = FlyFullCapture(screen, size, "frozen-world-negative");
                Assert.That(FlyFullTextureHash(capture.Textures[0]), Is.EqualTo(frozen));
                var probe = MiniGameScreen.Rect("QA frozen region", screen.Board, new Vector2(80, 80), new Vector2(-300, -60));
                try
                {
                    Assert.That(FlyFullChanged(probe, size, running, changedWorld), Is.Zero,
                        "Scene snapshot must stay visibly frozen, not merely have stable metadata.");
                    RawImage snapshotGraphic = FlyFullNode<RawImage>(screen, "Native fly background");
                    snapshotGraphic.enabled = false; // Graphics-only negative: no texture/source/time mutation.
                    Texture2D invisible = null;
                    try
                    {
                        yield return new WaitForEndOfFrame();
                        invisible = ScreenCapture.CaptureScreenshotAsTexture();
                        Assert.That(invisible.width, Is.EqualTo(size.x));
                        Assert.That(invisible.height, Is.EqualTo(size.y));
                        int changed = FlyFullChanged(probe, size, changedWorld, invisible.GetPixels32());
                        Assert.That(changed, Is.GreaterThan(40), "A stable but occluded/blank snapshot cannot pass freeze proof.");
                        Debug.Log("NativeFly snapshot visible-negative " + Newtonsoft.Json.JsonConvert.SerializeObject(new
                        {
                            width = size.x,
                            height = size.y,
                            changedPixels = changed,
                            bounds = FlyFullBounds(probe),
                            snapshotHash = FlyFullTextureHash(capture.Textures[0]),
                        }));
                    }
                    finally
                    {
                        snapshotGraphic.enabled = true;
                        Object.Destroy(invisible);
                    }
                }
                finally { Object.Destroy(probe.gameObject); }
                camera.cullingMask = mask;
                camera.clearFlags = clear;
                camera.backgroundColor = backgroundColor;
                MiniGamePointer pointer = screen.Board.GetComponent<MiniGamePointer>();
                Vector2 aim = fly.rectTransform.anchoredPosition + new Vector2(10, -7);
                pointer.OnPointerMove(new PointerEventData(EventSystem.current) { position = FlyNativeScreenPoint(screen, aim) });
                screen.Advance(0, new MiniGameInput { Primary = true });
                FlyFullAssertDead(screen, fly);
                yield return FlyNativeDrop(screen);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(FlyNativeReward()));
                Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(FlyNativeHealthAfter(health)));
                Assert.That(view.State.ResultElapsed, Is.Zero);
                Assert.That(FlyFullNode<TextMeshProUGUI>(screen, "Native fly result").gameObject.activeSelf, Is.False);
                Assert.That(cost.gameObject.activeSelf, Is.False);
                Button resultTarget = FlyFullNode<Button>(screen, "确认结果");
                yield return null; // Real UGUI admission, UI simulation stays at0.
                Canvas.ForceUpdateCanvases();
                Vector2 heldPoint = AppraisalNativePoint(resultTarget);
                var heldHits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = heldPoint }, heldHits);
                Assert.That(heldHits.Count > 0 && heldHits[0].gameObject == resultTarget.gameObject, Is.True);
                InputSystem.QueueStateEvent(devices.Touch, new TouchState
                {
                    touchId = 21,
                    phase = UnityEngine.InputSystem.TouchPhase.Began,
                    position = heldPoint,
                });
                yield return null;
                Assert.That(screen.IsOpen, Is.True);
                screen.Primary();
                Assert.That(screen.IsOpen, Is.True);
                yield return null;
                screen.Advance(.25f, default);
                Assert.That(view.State.NoteRect.xMin, Is.EqualTo(325).Within(1));
                Assert.That(view.State.NoteRect.width, Is.EqualTo(82).Within(2));
                Assert.That(FlyFullNode<TextMeshProUGUI>(screen, "Native fly result").gameObject.activeSelf, Is.False);
                yield return null;
                screen.Advance(.25f, default);
                Assert.That(view.CanConfirm, Is.False);
                screen.Primary();
                Assert.That(screen.IsOpen, Is.True);
                yield return null;
                Assert.That(view.CanConfirm, Is.True);
                InputSystem.QueueStateEvent(devices.Touch, new TouchState
                {
                    touchId = 21,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = heldPoint,
                });
                yield return null;
                Assert.That(screen.IsOpen, Is.True, "A down held across Note completion cannot confirm on old release.");
                FlyFullAssertNote(screen, FlyNativeReward());
                yield return new WaitForEndOfFrame();
                Color32[] result = FlyFullCapture(screen, size, "result-note");
                Image center = FlyFullNode<Image>(screen, "Native fly note 8");
                center.enabled = false;
                Color32[] hidden;
                try
                {
                    yield return new WaitForEndOfFrame();
                    hidden = FlyFullCapture(screen, size, "note8-hidden-negative");
                }
                finally { center.enabled = true; }
                Assert.That(FlyFullChanged(center.rectTransform, size, result, hidden), Is.GreaterThan(40));
                yield return Activate(FlyFullNode<Button>(screen, "确认结果"), "touch");
                Assert.That(screen.IsOpen, Is.False);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(FlyNativeReward()));
                Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(FlyNativeHealthAfter(health)));
                yield return null;
                Assert.That(capture.Textures[0] == null, Is.True);
                camera.cullingMask = 0;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.magenta;
                int goldSeed = Enumerable.Range(0, 200).First(seed => new System.Random(seed).NextDouble() < .1);
                screen = FlyNativeOpen(goldSeed, 1);
                yield return FlyNativeReady(screen);
                RawImage gold = screen.Board.GetComponentsInChildren<RawImage>().Single(item => item.name.EndsWith("Flyer_gold.tga", StringComparison.OrdinalIgnoreCase));
                FlyFullAssertFrame(gold, 67);
                Assert.That(screen.Board.GetComponentsInChildren<RawImage>().Count(item => item.name.EndsWith("Flyer_nor.tga", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(2));
                screen.Advance(.5f, default); // Actual normal motion separates overlapping initial sprites.
                Assert.That(gold.gameObject.activeSelf, Is.True);
                if (size.x == 800)
                {
                    yield return new WaitForEndOfFrame();
                    FlyFullCapture(screen, size, "gold-reentry-camera-negative");
                }
                Assert.That(capture.Calls, Is.EqualTo(2));
                Assert.That(ReferenceEquals(capture.Textures[0], capture.Textures[1]), Is.False);
                Assert.That(FlyFullTextureHash(capture.Textures[1]), Is.Not.EqualTo(frozen));
                screen.Cancel();
                yield return null;
                Assert.That(capture.Textures[1] == null, Is.True);
                AssertQaAudioMuted();
            }
            finally
            {
                screen?.Dispose();
                camera.cullingMask = mask;
                camera.clearFlags = clear;
                camera.backgroundColor = backgroundColor;
                Object.Destroy(markerObject);
                restoreSize();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FlyFullNativeCaptureFailureAndPartialOwnerCleanupRestoreCameraAndLayout()
        {
            yield return BootAndEnter();
            using var logs = new WorldFireLogs();
            using var world = new EncampM06WorldScope();
            using var scope = new EncampNativeScope();
            var host = Get<MiniGameHost>();
            var context = host.Runtime.Context;
            Func<Texture2D> originalCapture = context.CaptureFlyBackground;
            Assert.That(originalCapture, Is.Not.Null);
            var cameraObject = new GameObject("Controlled real NativeFly capture camera", typeof(Camera));
            Camera camera = cameraObject.GetComponent<Camera>();
            camera.enabled = false;
            camera.cullingMask = 0;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.125f, .75f, .25f, 1);
            var sentinelTarget = new RenderTexture(16, 16, 24);
            var sentinelActive = new RenderTexture(8, 8, 0);
            RenderTexture oldActive = RenderTexture.active;
            Texture2D image = null;
            MiniGameScreen screen = null;
            try
            {
                sentinelTarget.Create();
                sentinelActive.Create();
                camera.targetTexture = sentinelTarget;
                RenderTexture.active = sentinelActive;
                Assert.Throws<ArgumentNullException>(() => MiniGameWorldSnapshot.Capture(null));
                Assert.That(RenderTexture.active, Is.SameAs(sentinelActive));
                image = MiniGameWorldSnapshot.Capture(camera);
                Assert.That(camera.targetTexture, Is.SameAs(sentinelTarget));
                Assert.That(RenderTexture.active, Is.SameAs(sentinelActive));
                Assert.That(image.width, Is.EqualTo(800));
                Assert.That(image.height, Is.EqualTo(600));
                Assert.That(image.format, Is.EqualTo(TextureFormat.RGB24));
                Color32 pixel = image.GetPixel(400, 300);
                Assert.That(pixel.g, Is.GreaterThan(pixel.r + 50).And.GreaterThan(pixel.b + 50));
                RenderTexture.active = oldActive;
                host.OpenNativeFrame(() => screen = host.Runtime.Open("NativeFly layout lease fixture"));
                screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
                yield return FlyNativeReady(screen);
                Image board = screen.Board.GetComponent<Image>();
                screen.Board.sizeDelta = new Vector2(701, 333);
                screen.Board.anchoredPosition = new Vector2(13, -7);
                screen.Board.localScale = new Vector3(.9f, .8f, 1);
                screen.Board.localRotation = Quaternion.Euler(0, 0, 3);
                board.color = new Color(.2f, .3f, .4f, .7f);
                board.enabled = false;
                board.raycastTarget = false;
                board.alphaHitTestMinimumThreshold = .2f;
                var decorators = Enumerable.Range(0, screen.Board.childCount).Select(index => screen.Board.GetChild(index).gameObject).ToArray();
                decorators[1].SetActive(false);
                bool[] active = decorators.Select(item => item.activeSelf).ToArray();
                Image.Type type = board.type;
                Sprite sprite = board.sprite;
                Vector2 anchorMin = screen.Board.anchorMin, anchorMax = screen.Board.anchorMax, pivot = screen.Board.pivot;
                IDisposable lease = screen.UseFlyLayout();
                try
                {
                    Assert.That(screen.Board.sizeDelta, Is.EqualTo(new Vector2(800, 600)));
                    Assert.That(decorators.All(item => !item.activeSelf), Is.True);
                    RectMask2D ownedMask = screen.Board.GetComponent<RectMask2D>();
                    Assert.That(ownedMask != null && ownedMask.enabled, Is.True);
                    Assert.That(ownedMask.padding, Is.EqualTo(Vector4.zero));
                    Assert.That(ownedMask.softness, Is.EqualTo(Vector2Int.zero));
                    Assert.Throws<InvalidOperationException>(() => screen.UseFlyLayout());
                    var child = MiniGameScreen.Rect("New fly after layout", screen.Board, new Vector2(32, 32), Vector2.zero);
                    try
                    {
                        Assert.That(child.gameObject.activeInHierarchy, Is.True);
                    }
                    finally { Object.Destroy(child.gameObject); }
                }
                finally { lease.Dispose(); }
                lease.Dispose();
                Assert.That(screen.Board.sizeDelta, Is.EqualTo(new Vector2(701, 333)));
                Assert.That(screen.Board.anchoredPosition, Is.EqualTo(new Vector2(13, -7)));
                Assert.That(screen.Board.localScale, Is.EqualTo(new Vector3(.9f, .8f, 1)));
                Assert.That(Quaternion.Angle(screen.Board.localRotation, Quaternion.Euler(0, 0, 3)), Is.LessThan(.001f));
                Assert.That(screen.Board.anchorMin, Is.EqualTo(anchorMin));
                Assert.That(screen.Board.anchorMax, Is.EqualTo(anchorMax));
                Assert.That(screen.Board.pivot, Is.EqualTo(pivot));
                Assert.That(board.color, Is.EqualTo(new Color(.2f, .3f, .4f, .7f)));
                Assert.That(board.enabled || board.raycastTarget, Is.False);
                Assert.That(board.alphaHitTestMinimumThreshold, Is.EqualTo(.2f));
                Assert.That(board.type, Is.EqualTo(type));
                Assert.That(board.sprite, Is.SameAs(sprite));
                CollectionAssert.AreEqual(active, decorators.Select(item => item.activeSelf));
                RectMask2D retiringMask = screen.Board.GetComponent<RectMask2D>();
                Assert.That(retiringMask == null || !retiringMask.enabled, Is.True, "A newly owned mask is disabled before deferred Destroy.");
                yield return null;
                Assert.That(screen.Board.GetComponent<RectMask2D>(), Is.Null);
                RectMask2D existingMask = screen.Board.gameObject.AddComponent<RectMask2D>();
                existingMask.enabled = false;
                existingMask.padding = new Vector4(1, 2, 3, 4);
                existingMask.softness = new Vector2Int(3, 5);
                using (screen.UseFlyLayout())
                {
                    Assert.That(screen.Board.GetComponent<RectMask2D>(), Is.SameAs(existingMask));
                    Assert.That(existingMask.enabled, Is.True);
                    Assert.That(existingMask.padding, Is.EqualTo(Vector4.zero));
                    Assert.That(existingMask.softness, Is.EqualTo(Vector2Int.zero));
                }
                Assert.That(existingMask.enabled, Is.False);
                Assert.That(existingMask.padding, Is.EqualTo(new Vector4(1, 2, 3, 4)));
                Assert.That(existingMask.softness, Is.EqualTo(new Vector2Int(3, 5)));
                // Controlled resource-availability fault, not a claim that
                // original Note8 is missing. All real bytes/providers remain
                // untouched. Frame has already cached Note8, so temporarily
                // retire its sprite entries as well as changing availability;
                // restore the original entries without destroying live sprites.
                var existsField = typeof(NativeMenuArt).GetField("_fileExists", Members);
                var actualExists = (Func<string, bool>)existsField.GetValue(screen.Art);
                var spriteCache = (Dictionary<(string, int, Rect?), Sprite>)Field(screen.Art, "_sprites");
                var cachedNote8 = spriteCache.Where(pair =>
                    pair.Key.Item1.Equals(@"UI\Flex\Note8.tga", StringComparison.OrdinalIgnoreCase)).ToArray();
                int preflightCaptureCalls = 0;
                Func<Texture2D> beforePreflightCapture = context.CaptureFlyBackground;
                try
                {
                    foreach (var cached in cachedNote8)
                        spriteCache.Remove(cached.Key);
                    existsField.SetValue(screen.Art, (Func<string, bool>)(path =>
                        !path.EndsWith(@"\UI\Flex\Note8.tga", StringComparison.OrdinalIgnoreCase) &&
                        !path.EndsWith(@"\UI\Flex\Note8.dds", StringComparison.OrdinalIgnoreCase) && actualExists(path)));
                    context.CaptureFlyBackground = () =>
                    {
                        preflightCaptureCalls++;
                        return beforePreflightCapture();
                    };
                    FileNotFoundException missing = Assert.Throws<FileNotFoundException>(() => new FlyPresentation(screen, 1));
                    Assert.That(missing.FileName, Is.EqualTo(@"UI\Flex\Note8.tga"));
                    Assert.That(preflightCaptureCalls, Is.Zero, "Required art is checked before capturing/borrowing a layout.");
                    Assert.That(Field(screen, "_nativeLayoutOwner"), Is.Null);
                    Assert.That(screen.Root.Find("Native fly background"), Is.Null);
                    Assert.That(screen.Board.sizeDelta, Is.EqualTo(new Vector2(701, 333)));
                }
                finally
                {
                    existsField.SetValue(screen.Art, actualExists);
                    foreach (var cached in cachedNote8)
                        spriteCache[cached.Key] = cached.Value;
                    context.CaptureFlyBackground = beforePreflightCapture;
                }
                screen.Close();
                yield return null;
                const string fault = "Controlled NativeFly capture admission failure";
                MiniGameScreen failed = null;
                GameObject failedCanvas = null;
                context.CaptureFlyBackground = () =>
                {
                    failed = host.Current;
                    failedCanvas = failed.Canvas.gameObject;
                    throw new IOException(fault);
                };
                var admissionFailure = Assert.Throws<System.Reflection.TargetInvocationException>(() => FlyNativeOpen());
                Assert.That(admissionFailure.InnerException, Is.TypeOf<IOException>());
                Assert.That(admissionFailure.InnerException.Message, Is.EqualTo(fault));
                Assert.That(host.Current, Is.Null);
                Assert.That(failed.IsOpen, Is.False);
                context.CaptureFlyBackground = originalCapture;
                yield return null;
                Assert.That(failedCanvas == null, Is.True);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay), "A failed native entry must restore the world without a test-side state repair.");
                Texture2D owned = null;
                context.CaptureFlyBackground = () => owned = originalCapture();
                const string partial = "Controlled NativeFly after owned presentation failure";
                var failure = Assert.Throws<IOException>(() => host.OpenNativeFrame(() => host.Runtime.Open("NativeFly partial initializer", value =>
                {
                    value.Own(new FlyPresentation(value, 1));
                    Assert.That(FlyFullView(value).HasBackground, Is.True);
                    throw new IOException(partial);
                })));
                Assert.That(failure.Message, Is.EqualTo(partial));
                Assert.That(host.Current, Is.Null);
                yield return null;
                Assert.That(owned == null, Is.True);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay), "Failure after taking presentation ownership also restores the world.");
                Assert.That(Get<GameStateManager>().TryGoToState(GameState.Cutscene), Is.True);
                Assert.Throws<IOException>(() => host.Runtime.Open("Ordinary failed initialization", _ => throw new IOException(partial)));
                Assert.That(host.Current, Is.Null);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay), "Ordinary waiter-owning initialization failures also restore the world.");
                context.CaptureFlyBackground = null; // Explicit resource-preview policy only, never a formal-scene positive.
                host.OpenNativeFrame(() => screen = host.Runtime.Open("Explicit NativeFly resource preview", value => value.Own(new FlyPresentation(value, 0))));
                screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
                yield return FlyNativeReady(screen);
                Assert.That(FlyFullView(screen).HasBackground, Is.False);
                Assert.That(FlyFullNode<RawImage>(screen, "Native fly background").enabled, Is.False);
                Assert.That(FlyFullNode<TextMeshProUGUI>(screen, "Native fly cost").gameObject.activeSelf, Is.False);
                screen.Close();
                context.CaptureFlyBackground = originalCapture;
                screen = FlyNativeOpen();
                yield return FlyNativeReady(screen);
                Assert.That(FlyFullView(screen).HasBackground, Is.True);
                FlyPresentation retired = FlyFullView(screen);
                Action oldConfirm = retired.Confirm;
                screen.Cancel();
                float retiredElapsed = retired.State.Elapsed;
                int moneyAfterCancel = Get<InventoryManager>().GetTotalMoney();
                int healthAfterCancel = Get<PlayerProgressManager>().GetCurrentAttributes(0)[0];
                retired.Advance(10);
                retired.BeginResult(99, 999);
                oldConfirm?.Invoke();
                Assert.That(retired.State.Elapsed, Is.EqualTo(retiredElapsed));
                Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(moneyAfterCancel));
                Assert.That(Get<PlayerProgressManager>().GetCurrentAttributes(0)[0], Is.EqualTo(healthAfterCancel));
                Assert.That(host.Current, Is.Null);
                AssertQaAudioMuted();
            }
            finally
            {
                context.CaptureFlyBackground = originalCapture;
                screen?.Dispose();
                RenderTexture.active = oldActive;
                camera.targetTexture = null;
                Object.Destroy(image);
                sentinelTarget.Release();
                sentinelActive.Release();
                Object.Destroy(sentinelTarget);
                Object.Destroy(sentinelActive);
                Object.Destroy(cameraObject);
            }
        }
    }
}
#endif
