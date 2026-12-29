// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using MiniGames;
    using NUnit.Framework;
    using ResourceBrowser;
    using Settings;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MiniGamePlayTests : PlayTestBase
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
                Texture overview = view.ModelsImage.image;
                Assert.That(new Vector2Int(overview.width, overview.height), Is.EqualTo(new Vector2Int(1440, 1080)));
                Call(AppraisalNativeSession(screen), "SelectStudy", 0);
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(view.ModelsImage.image, Is.SameAs(overview), "Zoom crops the full-resolution projection.");
                Action restoreHd = SetRenderSize(new Vector2Int(3840, 2160));
                try
                {
                    yield return AppraisalNativeUiReady();
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(input, Is.EqualTo(new Vector2Int(2880, 2160)));
                    Texture focused = view.ModelsImage.image;
                    Assert.That(new Vector2Int(focused.width, focused.height), Is.EqualTo(new Vector2Int(2880, 2160)));
                    Call(AppraisalNativeSession(screen), "Begin");
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(view.ModelsImage.image, Is.SameAs(focused));
                    Call(AppraisalNativeSession(screen), "ArmMagnifier", 0);
                    Call(AppraisalNativeSession(screen), "Magnify", 0);
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Magnified));
                    Assert.That(view.ModelsImage.image, Is.SameAs(focused));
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
    }
}
#endif
