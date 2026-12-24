// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using MiniGames;
    using NUnit.Framework;
    using ResourceBrowser;
    using Settings;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator AppraisalModelsRenderAtDisplayResolutionAcrossZoomAndResize()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            MiniGameScreen screen = Pal3MiniGameSoundsOpen(false, 913);
            yield return Pal3MiniGameSoundsReady(screen);
            AppraisalPresentation view = AppraisalNativeView(screen);
            var preview = (ResourceModelPreview)Field(Field(AppraisalNativeSession(screen), "_models"), "_preview");
            var settings = Get<GameSettings>();
            var previousMethod = settings.Upscaling;
            var previousQuality = settings.UpscalingQuality;
            var input = Vector2Int.zero;
            void Observe(Camera camera, int width, int height, int outputWidth, int outputHeight, bool post)
            {
                if (camera.gameObject.scene == preview.Root.scene)
                    input = new Vector2Int(width, height);
            }

            Action restore = SetRenderSize(new Vector2Int(1920, 1080));
            Rendering.UpscalingMetricsFeature.FrameObserved += Observe;
            try
            {
                settings.Upscaling = UpscalingMethod.Basic;
                settings.UpscalingQuality = UpscalingQuality.Performance;
                yield return AppraisalNativeUiReady();
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(Get<RenderingSettingsManager>().Upscaling.RenderScale, Is.EqualTo(.5f));
                Assert.That(input, Is.EqualTo(new Vector2Int(1440, 1080)));
                Texture overview = view.ModelsImage.texture;
                Assert.That(new Vector2Int(overview.width, overview.height), Is.EqualTo(new Vector2Int(1440, 1080)));
                view.StudyTargets[0].onClick.Invoke();
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(view.ModelsImage.texture, Is.SameAs(overview), "Zoom crops the full-resolution projection.");
                Action restoreHd = SetRenderSize(new Vector2Int(3840, 2160));
                try
                {
                    yield return AppraisalNativeUiReady();
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(input, Is.EqualTo(new Vector2Int(2880, 2160)));
                    Texture focused = view.ModelsImage.texture;
                    Assert.That(new Vector2Int(focused.width, focused.height), Is.EqualTo(new Vector2Int(2880, 2160)));
                    AppraisalNativeButton(screen, "Begin appraisal").onClick.Invoke();
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(view.ModelsImage.texture, Is.SameAs(focused));
                    AppraisalNativeButton(screen, "Magnifier 0").onClick.Invoke();
                    view.ComparisonTargets[0].onClick.Invoke();
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Magnified));
                    Assert.That(view.ModelsImage.texture, Is.SameAs(focused));
                }
                finally
                {
                    restoreHd();
                }
            }
            finally
            {
                Rendering.UpscalingMetricsFeature.FrameObserved -= Observe;
                settings.UpscalingQuality = previousQuality;
                settings.Upscaling = previousMethod;
                restore();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator AppraisalZoomGiantGeometryCanZoomOutBeyondTwoAndStopsAtItsDerivedLimit()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            MiniGameScreen screen = Pal3MiniGameSoundsOpen(false, 913);
            yield return Pal3MiniGameSoundsReady(screen);
            AppraisalPresentation view = AppraisalNativeView(screen);
            view.StudyTargets[0].onClick.Invoke();
            yield return Pal3MiniGameSoundsFrame(screen);
            object models = Field(AppraisalNativeSession(screen), "_models");
            var preview = (ResourceModelPreview)Field(models, "_preview");
            var camera = (Camera)Field(preview, "_camera");
            MeshFilter[] filters = preview.Root.GetComponentsInChildren<MeshFilter>(true)
                .Where(filter => filter.GetComponent<Renderer>()?.enabled == true).ToArray();
            Assert.That(filters, Is.Not.Empty);
            Mesh[] originals = filters.Select(filter => filter.sharedMesh).ToArray();
            var enlarged = new Mesh[filters.Length];
            try
            {
                for (int index = 0; index < filters.Length; index++)
                {
                    Mesh mesh = Object.Instantiate(originals[index]);
                    enlarged[index] = mesh;
                    // Synthetic large XY geometry exercises the real fit/input/render
                    // chain without changing cameras, zoom fields or original assets.
                    mesh.vertices = mesh.vertices.Select(vertex => new Vector3(vertex.x * 10, vertex.y * 10, vertex.z)).ToArray();
                    mesh.RecalculateBounds();
                    filters[index].sharedMesh = mesh;
                }
                yield return Pal3MiniGameSoundsFrame(screen);
                float fitted = camera.orthographicSize;
                Assert.That(fitted, Is.GreaterThan(42), "This fixture must force the rendered study zoom beyond the old fixed factor of two.");
                AppraisalZoomAssertProjection(preview, camera, view);
                AppraisalNativeButton(screen, "缩小").onClick.Invoke();
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(camera.orthographicSize, Is.GreaterThan(fitted), "The first zoom-out remains responsive above the old limit.");
                for (int press = 0; press < 100; press++)
                    AppraisalNativeButton(screen, "缩小").onClick.Invoke();
                yield return Pal3MiniGameSoundsFrame(screen);
                float maximum = camera.orthographicSize;
                Assert.That(maximum, Is.EqualTo(fitted * 2).Within(fitted * .0001f), "Zoom-out has finite twofold headroom relative to this geometry's fit.");
                for (int press = 0; press < 100; press++)
                    AppraisalNativeButton(screen, "缩小").onClick.Invoke();
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(camera.orthographicSize, Is.EqualTo(maximum), "Repeated zoom-out cannot grow the camera indefinitely.");
                for (int press = 0; press < 100; press++)
                    AppraisalNativeButton(screen, "放大").onClick.Invoke();
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(camera.orthographicSize, Is.EqualTo(fitted).Within(fitted * .0001f));
                AppraisalZoomAssertProjection(preview, camera, view);
            }
            finally
            {
                for (int index = 0; index < filters.Length; index++)
                {
                    if (filters[index] != null)
                        filters[index].sharedMesh = originals[index];
                    if (enlarged[index] != null)
                        Object.Destroy(enlarged[index]);
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(240000)]
        public IEnumerator AppraisalZoomLimitsAllTenRealExhibitsAfterRepeatedZoomAndRotation()
        {
            yield return BootAndEnter();
            Action restore = SetRenderSize(new Vector2Int(1560, 720));
            try
            {
                for (int item = 0; item < 5; item++)
                {
                    using var scope = new Pal3MiniGameSoundScope();
                    MiniGameScreen screen = Pal3MiniGameSoundsOpen(false, 913);
                    yield return Pal3MiniGameSoundsReady(screen);
                    AppraisalPresentation view = AppraisalNativeView(screen);
                    view.StudyTargets[item].onClick.Invoke(); // Exercise the ordinary accepted callback, not state writes.
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(AppraisalNativeSession(screen).State.StudyZoomed, Is.True);
                    yield return AppraisalZoomExercise(screen, "study-item" + item);
                    AppraisalNativeButton(screen, "Begin appraisal").onClick.Invoke();
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(view.ModelsImage.rectTransform.sizeDelta, Is.EqualTo(new Vector2(800, 600)), "Comparison restores its native full projection.");
                    Assert.That(view.ModelsImage.uvRect, Is.EqualTo(new Rect(0, 0, 1, 1)));
                    for (int side = 0; side < 2; side++)
                    {
                        AppraisalNativeButton(screen, "Magnifier " + side).onClick.Invoke();
                        view.ComparisonTargets[side].onClick.Invoke();
                        yield return Pal3MiniGameSoundsFrame(screen);
                        Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Magnified));
                        yield return AppraisalZoomExercise(screen, "magnified-item" + item + "-side" + side);
                        AppraisalNativeButton(screen, "返回").onClick.Invoke();
                        yield return Pal3MiniGameSoundsFrame(screen);
                    }
                    AssertQaAudioMuted();
                }
            }
            finally
            {
                restore();
            }
        }

        private static IEnumerator AppraisalZoomExercise(MiniGameScreen screen, string name)
        {
            AppraisalSession session = AppraisalNativeSession(screen);
            object models = Field(session, "_models");
            var preview = (ResourceModelPreview)Field(models, "_preview");
            var camera = (Camera)Field(preview, "_camera");
            AppraisalPresentation view = AppraisalNativeView(screen);
            for (int pose = 0; pose < 4; pose++)
            {
                if (pose > 0)
                    Call(session, "Drag", new Vector2(137, 89)); // Ordinary gated rotation path, with no model/camera field writes.
                for (int press = 0; press < 40; press++)
                    AppraisalNativeButton(screen, "放大").onClick.Invoke();
                yield return Pal3MiniGameSoundsFrame(screen);
                AppraisalZoomAssertProjection(preview, camera, view);
                float enlarged = camera.orthographicSize;
                AppraisalNativeButton(screen, "缩小").onClick.Invoke();
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(camera.orthographicSize, Is.GreaterThan(enlarged), "A saturated zoom-in must not swallow the next zoom-out.");
                AppraisalZoomAssertProjection(preview, camera, view);
            }
            AppraisalNativeButton(screen, "放大").onClick.Invoke();
            yield return Pal3MiniGameSoundsFrame(screen);
            AppraisalZoomAssertProjection(preview, camera, view);
            yield return AppraisalNativeUiReady();
            // The projection checks above run for every pose. Only the overlay
            // capture needs the visible Game view's end-of-frame callback.
            if (Application.isBatchMode)
                yield break;

            yield return new WaitForEndOfFrame();
            Texture2D image = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                Assert.That(image, Is.Not.Null);
                AppraisalOverlayWrite(image, "zoom-limit-" + name, "Real overlay after repeated zoom-in and rotation; all controls remain outside the model aperture.");
            }
            finally
            {
                Object.Destroy(image);
            }
        }

        private static void AppraisalZoomAssertProjection(ResourceModelPreview preview, Camera camera, AppraisalPresentation view)
        {
            Rect aperture = AppraisalPresentation.FocusedModelViewport;
            Renderer[] renderers = preview.Root.GetComponentsInChildren<Renderer>(true).Where(renderer => renderer.enabled).ToArray();
            Assert.That(renderers, Is.Not.Empty);
            foreach (Renderer renderer in renderers)
                for (int corner = 0; corner < 8; corner++)
                {
                    Bounds bounds = renderer.bounds;
                    Vector3 world = new((corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                        (corner & 4) == 0 ? bounds.min.z : bounds.max.z);
                    Vector3 point = camera.WorldToViewportPoint(world);
                    Assert.That(point.x * 800, Is.InRange(aperture.xMin + 3.9f, aperture.xMax - 3.9f), renderer.name);
                    Assert.That((1 - point.y) * 600, Is.InRange(aperture.yMin + 3.9f, aperture.yMax - 3.9f), renderer.name);
                }
            Assert.That(view.ModelsImage.rectTransform.sizeDelta, Is.EqualTo(aperture.size));
            Rect uv = view.ModelsImage.uvRect;
            Assert.That(uv.x, Is.EqualTo(aperture.x / 800).Within(.00001f));
            Assert.That(uv.y, Is.EqualTo(1 - aperture.yMax / 600).Within(.00001f));
            Assert.That(uv.width, Is.EqualTo(aperture.width / 800).Within(.00001f));
            Assert.That(uv.height, Is.EqualTo(aperture.height / 600).Within(.00001f));
            var texture = (RenderTexture)view.ModelsImage.texture;
            Color32[] pixels = AppraisalNativeRead(texture, "zoom-limit-model-probe", write: false);
            int opaque = 0, outside = 0;
            for (int y = 0; y < texture.height; y++)
                for (int x = 0; x < texture.width; x++)
                    if (pixels[y * texture.width + x].a > 16)
                    {
                        opaque++;
                        var logicalPixel = new Vector2((x + .5f) * 800 / texture.width,
                            (texture.height - y - .5f) * 600 / texture.height);
                        if (!aperture.Contains(logicalPixel))
                            outside++;
                    }
            Assert.That(outside, Is.Zero, "Actual model pixels escaped the exhibit aperture.");
            Assert.That(opaque, Is.GreaterThan(50), "The bound must retain visible exhibit detail.");
        }
    }
}
#endif
