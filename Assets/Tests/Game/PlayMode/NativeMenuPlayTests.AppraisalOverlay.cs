// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using MiniGames;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AppraisalNormalOverlayKeepsItsControlsAcrossRealFramesAndQualifiesTemporaryCameraCaptures()
        {
            Assert.That(Application.isBatchMode, Is.False, "End-of-frame screen capture requires the visible QA Game view.");
            yield return BootAndEnter();
            yield return NaturalRouteFocusGameView();
            using var scope = new Pal3MiniGameSoundScope();
            using var devices = new AppraisalNativeDevices();
            MiniGameScreen screen = Pal3MiniGameSoundsOpen(false, 913);
            yield return Pal3MiniGameSoundsReady(screen);
            Assert.That(screen.Canvas.GetComponent<MiniGameDriver>().enabled, Is.False);
            AppraisalPresentation view = AppraisalNativeView(screen);
            yield return AppraisalOverlayPhase(screen, "overview", controls: true, timer: false);

            yield return AppraisalOverlayReady(screen);
            yield return Activate(view.StudyTargets[4], "mouse");
            Assert.That(AppraisalNativeSession(screen).State.StudyZoomed, Is.True);
            yield return AppraisalOverlayPhase(screen, "study-zoom-item4", controls: true, timer: false);

            yield return AppraisalOverlayReady(screen);
            yield return Activate(AppraisalNativeButton(screen, "Begin appraisal"), "mouse");
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Comparing));
            Assert.That(AppraisalNativeSession(screen).State.CurrentItem, Is.EqualTo(4));
            yield return AppraisalOverlayPhase(screen, "comparison-item4", controls: true, timer: true);

            yield return AppraisalOverlayReady(screen);
            yield return Activate(AppraisalNativeButton(screen, "Magnifier 0"), "mouse");
            yield return Activate(view.ComparisonTargets[1], "mouse");
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Magnified));
            Assert.That(AppraisalNativeSession(screen).State.MagnifiersRemaining, Is.EqualTo(2));
            yield return AppraisalOverlayPhase(screen, "magnified-item4-side1", controls: true, timer: true);

            yield return AppraisalOverlayReady(screen);
            yield return Activate(AppraisalNativeButton(screen, "返回"), "mouse");
            yield return AppraisalNativeEnd(screen);
            Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Result));
            yield return AppraisalOverlayPhase(screen, "result-no-success", controls: false, timer: true);
            Assert.That(AppraisalNativeSession(screen).State.SuccessfulMask, Is.Zero);
            AssertQaAudioMuted();
        }

        private static IEnumerator AppraisalOverlayReady(MiniGameScreen screen)
        {
            yield return AppraisalNativeUiReady();
            yield return Pal3MiniGameSoundsFrame(screen); // Ordinary delta-zero callback fits the current safe area.
            yield return new WaitForEndOfFrame();
            Assert.That(screen.Canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(Application.isFocused, Is.True);
        }

        private static IEnumerator AppraisalOverlayPhase(MiniGameScreen screen, string phase, bool controls, bool timer)
        {
            foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1560, 720) })
            {
                Action restore = SetRenderSize(size);
                try
                {
                    yield return AppraisalOverlayReady(screen);
                    Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size));
                    string name = phase + "-" + size.x + "x" + size.y;
                    string state = AppraisalOverlayState(screen);
                    AppraisalOverlayObserve(screen, name + "-overlay-before", controls, timer, assertVisible: true);
                    Texture2D image = ScreenCapture.CaptureScreenshotAsTexture();
                    try
                    {
                        Assert.That(image, Is.Not.Null);
                        Assert.That(new Vector2Int(image.width, image.height), Is.EqualTo(size));
                        AppraisalOverlayWrite(image, name + "-normal-overlay", "Actual ScreenCapture after a real Overlay end-of-frame");
                        Assert.That(image.GetPixels32().Distinct().Count(), Is.GreaterThan(32), "A nonblank screen is necessary, but does not alone prove each control visible.");
                    }
                    finally
                    {
                        if (image != null)
                            Object.Destroy(image);
                    }

                    // Existing instantaneous helper is retained unchanged; it writes its own PNG in AppraisalNative.
                    // No delayed result can substitute for this original-path output or the normal Overlay assertion.
                    AppraisalNativeCapture(screen, "overlay-qualification-" + name + "-instant-camera");
                    AppraisalOverlayObserve(screen, name + "-after-instant-restored", controls, timer, assertVisible: false);
                    using (var capture = new AppraisalOverlayCamera(screen))
                    {
                        AppraisalOverlayObserve(screen, name + "-delayed-camera-entry", controls, timer, assertVisible: false);
                        yield return null;
                        yield return new WaitForEndOfFrame();
                        AppraisalOverlayObserve(screen, name + "-delayed-camera-rendered", controls, timer, assertVisible: false);
                        Color32[] pixels = AppraisalNativeRead(capture.Target, "overlay-qualification-" + name + "-delayed-camera", write: true);
                        Assert.That(pixels.Length, Is.EqualTo(size.x * size.y));
                    }
                    yield return AppraisalOverlayReady(screen);
                    AppraisalOverlayObserve(screen, name + "-overlay-restored", controls, timer, assertVisible: true);
                    Assert.That(AppraisalOverlayState(screen), Is.EqualTo(state), "Capture must not advance the appraisal clock, selection, reward state or model pose.");
                }
                finally
                {
                    restore();
                }
            }
            yield return AppraisalOverlayReady(screen);
        }

        private static string AppraisalOverlayState(MiniGameScreen screen)
        {
            AppraisalState state = AppraisalNativeSession(screen).State;
            object models = Field(AppraisalNativeSession(screen), "_models");
            // Passive local transforms prove that neither camera comparison secretly rotates or fits the models.
            Transform[] transforms = ((global::Pal3.ResourceBrowser.ResourceModelPreview)Field(models, "_preview")).Root.GetComponentsInChildren<Transform>(true);
            return JsonConvert.SerializeObject(new
            {
                mode = (int)state.Mode,
                state.StudyItem,
                state.StudyZoomed,
                state.CurrentItem,
                state.SelectedSide,
                state.CompletedMask,
                state.SuccessfulMask,
                state.MagnifiersRemaining,
                state.RemainingSeconds,
                state.ProgressValue,
                uiMilliseconds = (double)Field(AppraisalNativeSession(screen), "_uiMilliseconds"),
                poses = transforms.Select(item => new
                {
                    item.name,
                    position = new[] { item.localPosition.x, item.localPosition.y, item.localPosition.z },
                    rotation = new[] { item.localRotation.x, item.localRotation.y, item.localRotation.z, item.localRotation.w },
                    scale = new[] { item.localScale.x, item.localScale.y, item.localScale.z },
                }).ToArray(),
            });
        }

        private static void AppraisalOverlayObserve(MiniGameScreen screen, string name, bool controls, bool timer, bool assertVisible)
        {
            Button back = AppraisalNativeButton(screen, "返回");
            Button help = AppraisalNativeButton(screen, "说明");
            Image timerImage = screen.Canvas.GetComponentsInChildren<Image>(true).Single(item => item.name == "Timer background");
            // Inspect the visible faces and captions, not the transparent hit surfaces.
            Graphic[] graphics =
            {
                back.targetGraphic, back.GetComponentInChildren<TMPro.TextMeshProUGUI>(true),
                help.targetGraphic, help.GetComponentInChildren<TMPro.TextMeshProUGUI>(true), timerImage,
            };
            if (PlayModeTestArtifacts.TryGetOptionalDirectory(out string folder, "AppraisalOverlay"))
            {
                var mask = screen.Canvas.GetComponentsInChildren<RectMask2D>(true).Single(item => item.name == "Native appraisal");
                Rect clip = mask.canvasRect;
                var observations = graphics.Select(graphic =>
                {
                    var corners = new Vector3[4];
                    graphic.rectTransform.GetWorldCorners(corners);
                    Camera camera = screen.Canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : screen.Canvas.worldCamera;
                    return new
                    {
                        graphic.name,
                        type = graphic.GetType().Name,
                        graphic.enabled,
                        active = graphic.gameObject.activeInHierarchy,
                        depth = graphic.canvasRenderer.absoluteDepth,
                        graphic.canvasRenderer.cull,
                        alpha = graphic.canvasRenderer.GetAlpha(),
                        colorAlpha = graphic.color.a,
                        material = graphic.materialForRendering != null ? graphic.materialForRendering.name : null,
                        screenCorners = corners.Select(point =>
                        {
                            Vector2 value = RectTransformUtility.WorldToScreenPoint(camera, point);
                            return new[] { value.x, value.y };
                        }).ToArray(),
                    };
                }).ToArray();
                File.WriteAllText(Path.Combine(folder, name + ".json"), JsonConvert.SerializeObject(new
                {
                    frame = Time.frameCount,
                    focused = Application.isFocused,
                    renderMode = screen.Canvas.renderMode.ToString(),
                    camera = screen.Canvas.worldCamera != null ? screen.Canvas.worldCamera.name : null,
                    expectedControls = controls,
                    expectedTimer = timer,
                    backActive = back.gameObject.activeInHierarchy,
                    helpActive = help.gameObject.activeInHierarchy,
                    backInteractable = back.IsInteractable(),
                    helpInteractable = help.IsInteractable(),
                    maskRect = new[] { clip.x, clip.y, clip.width, clip.height },
                    graphics = observations,
                }, Formatting.Indented));
            }
            if (!assertVisible)
                return; // Camera output is diagnostic: a delayed positive must never excuse missing Overlay controls.
            Assert.That(back.gameObject.activeInHierarchy, Is.EqualTo(controls));
            Assert.That(help.gameObject.activeInHierarchy, Is.EqualTo(controls));
            Assert.That(timerImage.gameObject.activeInHierarchy, Is.EqualTo(timer));
            foreach (Graphic graphic in graphics.Where(item => item.gameObject.activeInHierarchy))
            {
                Assert.That(graphic.enabled, Is.True, name + ": " + graphic.name);
                Assert.That(graphic.canvasRenderer.absoluteDepth, Is.GreaterThanOrEqualTo(0), name + ": " + graphic.name);
                Assert.That(graphic.canvasRenderer.cull, Is.False, name + ": " + graphic.name);
                Assert.That(graphic.canvasRenderer.GetAlpha() * graphic.color.a, Is.GreaterThan(.1f), name + ": " + graphic.name);
            }
        }

        private static void AppraisalOverlayWrite(Texture2D image, string name, string scope)
        {
            if (!PlayModeTestArtifacts.TryGetOptionalDirectory(out string folder, "AppraisalOverlay"))
            {
                return;
            }

            File.WriteAllBytes(Path.Combine(folder, name + ".png"), image.EncodeToPNG());
            File.WriteAllText(Path.Combine(folder, name + ".json"), JsonConvert.SerializeObject(new
            {
                image.width,
                image.height,
                frame = Time.frameCount,
                scope,
                gameOnlyMuted = true,
            }));
        }

        private sealed class AppraisalOverlayCamera : IDisposable
        {
            private readonly Canvas _canvas;
            private readonly RenderMode _mode;
            private readonly Camera _beforeCamera;
            private readonly float _distance;
            private readonly Transform[] _transforms;
            private readonly int[] _layers;
            private GameObject _cameraObject;
            private Camera _camera;

            internal RenderTexture Target
            {
                get; private set;
            }

            internal AppraisalOverlayCamera(MiniGameScreen screen)
            {
                _canvas = screen.Canvas;
                _mode = _canvas.renderMode;
                _beforeCamera = _canvas.worldCamera;
                _distance = _canvas.planeDistance;
                _transforms = _canvas.GetComponentsInChildren<Transform>(true);
                _layers = _transforms.Select(item => item.gameObject.layer).ToArray();
                try
                {
                    _cameraObject = new GameObject("Appraisal delayed real-frame capture camera");
                    Camera camera = _cameraObject.AddComponent<Camera>();
                    _camera = camera;
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = Color.black;
                    camera.cullingMask = 1 << 30;
                    Target = new RenderTexture(Screen.width, Screen.height, 24);
                    camera.targetTexture = Target;
                    foreach (Transform item in _transforms)
                        item.gameObject.layer = 30;
                    _canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    _canvas.worldCamera = camera;
                    _canvas.planeDistance = 1;
                    // Enabled camera/target survives a normal player-loop render; not a private mask or render update.
                    camera.enabled = true;
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                if (_canvas != null)
                {
                    _canvas.renderMode = _mode;
                    _canvas.worldCamera = _beforeCamera;
                    _canvas.planeDistance = _distance;
                    for (int index = 0; index < _transforms.Length; index++)
                        if (_transforms[index] != null)
                            _transforms[index].gameObject.layer = _layers[index];
                }
                if (_camera != null)
                {
                    _camera.enabled = false;
                    _camera.targetTexture = null;
                }
                if (_cameraObject != null)
                    Object.Destroy(_cameraObject);
                if (Target != null)
                {
                    Target.Release();
                    Object.Destroy(Target);
                }
            }
        }
    }
}
#endif
