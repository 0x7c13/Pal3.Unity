// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;
    using UnityEngine.Video;
    using Video;

    public sealed class VideoFrameLayoutTests
    {
        private const int Width = 163;
        private const int Height = 103;

        private Image _image;
        private Texture2D _frame;
        private Texture2D _readback;
        private VideoFrameLayout _layout;

        [SetUp]
        public void SetUp()
        {
            _image = new Image();
            _frame = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            _image.image = _frame;
            _readback = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            _layout = VideoFrameLayout.Create(null, _image);
            Assert.That(_layout, Is.Not.Null);
        }

        [TearDown]
        public void TearDown()
        {
            _layout?.Dispose();
            Object.Destroy(_frame);
            Object.Destroy(_readback);
        }

        private void Fill(int left, int bottom, int right, int top)
        {
            var pixels = new Color32[Width * Height];
            for (int y = bottom; y < Height - top; y++)
                for (int x = left; x < Width - right; x++)
                    pixels[y * Width + x] = new Color32(160, 160, 160, 255);
            _frame.SetPixels32(pixels);
        }

        private Vector2 Present(int frames = 1)
        {
            _frame.Apply();
            for (int i = 0; i < frames; i++)
                _layout.Present(_frame);
            return ReadInsets();
        }

        private Vector2 ReadInsets()
        {
            if (_layout.ActiveMaterial == null)
                return Vector2.zero;
            RenderTexture active = RenderTexture.active;
            try
            {
                RenderTexture.active = (RenderTexture)_layout.ActiveMaterial.GetTexture("_History");
                _readback.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                Color state = _readback.GetPixel(0, 0);
                return state.b < 0 ? new Vector2(state.r, state.g) : Vector2.zero;
            }
            finally
            {
                RenderTexture.active = active;
            }
        }

        [TestCase(0, 16)]
        [TestCase(25, 0)]
        public void CropsOnlyConfirmedBandsAndRevealsTheFirstSubtitleFrame(int x, int y)
        {
            Fill(x, y, x, y);
            Assert.That(Present(5), Is.EqualTo(Vector2.zero));
            Assert.That(Present(), Is.EqualTo(new Vector2(x, y)));
            // A thin, colored mark off the sampling grid must not disappear.
            _frame.SetPixel(x > 0 ? 3 : 69, y > 0 ? 3 : 47, Color.blue);
            Assert.That(Present(), Is.EqualTo(Vector2.zero));
            Fill(x, y, x, y);
            Assert.That(Present(8), Is.EqualTo(Vector2.zero));
            _layout.Dispose();
            _layout = null;
            Assert.That(_image.image, Is.SameAs(_frame));
        }

        [TestCase(0, 0, 0, 0)]
        [TestCase(0, 12, 0, 0)]
        [TestCase(0, 12, 0, 20)]
        [TestCase(41, 0, 41, 0)]
        [TestCase(14, 14, 14, 14)]
        [TestCase(Width, Height, 0, 0)]
        public void FullFramesAsymmetricBandsLogosAndBlackFramesStayIntact(int left, int bottom, int right, int top)
        {
            Fill(left, bottom, right, top);
            Assert.That(Present(10), Is.EqualTo(Vector2.zero));
        }

        [TestCase(0, 16, 326, 142)]
        [TestCase(25, 0, 226, 206)]
        [TestCase(0, 16, 390, 142)]
        [TestCase(25, 0, 226, 270)]
        public void DisplayFitsTheVisiblePictureWithoutStretching(int x, int y, int width, int height)
        {
            Fill(x, y, x, y);
            Present(6);
            // Draw the centered quad produced by FitInParent into an offscreen
            // viewport. Check the actual output of the UI shader at all edges.
            var target = RenderTexture.GetTemporary(width, height, 0);
            var active = RenderTexture.active;
            var result = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                _layout.Draw(target);
                RenderTexture.active = target;
                result.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);

                int marginX = width / 2 - (Width - 2 * x);
                int marginY = height / 2 - (Height - 2 * y);
                float center = result.GetPixel(width / 2, height / 2).r;
                Assert.That(result.GetPixel(marginX, marginY).r, Is.EqualTo(center).Within(.02f),
                    "Bilinear filtering must not blend the cropped black bar into the first visible pixel.");
                for (int i = 0; i < width; i++)
                    Assert.That(result.GetPixel(i, height / 2).r > .2f, Is.EqualTo(i >= marginX && i < width - marginX), $"Column {i}");
                for (int j = 0; j < height; j++)
                    Assert.That(result.GetPixel(width / 2, j).r > .2f, Is.EqualTo(j >= marginY && j < height - marginY), $"Row {j}");
            }
            finally
            {
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(result);
            }
        }

        [Test]
        public void RebindingOneDecodedFrameCannotConfirmACropOrHideNewContent()
        {
            Fill(0, 16, 0, 16);
            _frame.Apply();
            var other = Object.Instantiate(_frame);
            try
            {
                for (int i = 0; i < 10; i++)
                    _layout.Present(i % 2 == 0 ? _frame : other, 0);
                Assert.That(_layout.Source, Is.SameAs(other));
                Assert.That(ReadInsets(), Is.EqualTo(Vector2.zero));
                for (int i = 1; i <= 5; i++)
                    _layout.Present(_frame, i);
                Assert.That(ReadInsets(), Is.EqualTo(new Vector2(0, 16)));
                other.SetPixel(33, 4, Color.white);
                other.Apply();
                _layout.Present(other, 5);
                Assert.That(ReadInsets(), Is.EqualTo(Vector2.zero));
            }
            finally
            {
                Object.Destroy(other);
            }
        }

        [Test]
        public void RotatingSurfacesKeepEvidenceAndResizingResetsTheCrop()
        {
            Fill(0, 16, 0, 16);
            _frame.Apply();
            var other = Object.Instantiate(_frame);
            try
            {
                for (int i = 0; i < 6; i++)
                    _layout.Present(i % 2 == 0 ? other : _frame, i);
                Assert.That(ReadInsets(), Is.EqualTo(new Vector2(0, 16)));
                Assert.That(_frame.Reinitialize(160, 90), Is.True);
                _frame.SetPixels32(new Color32[160 * 90]);
                _frame.Apply();
                _layout.Present(_frame, 5);
                Assert.That(ReadInsets(), Is.EqualTo(Vector2.zero));
                Assert.That(_layout.Aspect, Is.EqualTo(160f / 90f).Within(.001f));
                _layout.Present(other, 5);
                Assert.That(_layout.Aspect, Is.EqualTo((float)Width / Height).Within(.001f));
                Assert.That(ReadInsets(), Is.EqualTo(Vector2.zero));
            }
            finally
            {
                Object.Destroy(other);
            }
        }

        [TestCase(RuntimePlatform.Android, ".WeBm", VideoRenderMode.RenderTexture)]
        [TestCase(RuntimePlatform.Android, ".mp4", VideoRenderMode.APIOnly)]
        [TestCase(RuntimePlatform.IPhonePlayer, ".webm", VideoRenderMode.APIOnly)]
        [TestCase(RuntimePlatform.WindowsPlayer, ".webm", VideoRenderMode.APIOnly)]
        public void OnlyAndroidWebMUsesARenderTarget(RuntimePlatform platform, string extension, VideoRenderMode expected)
        {
            Assert.That(VideoManager.GetRenderMode(platform, extension), Is.EqualTo(expected));
        }

        [Test]
        public void RenderTargetFeedsTheSameMarginScanAndSubtitleProtection()
        {
            var active = RenderTexture.active;
            var player = new GameObject("WebM target").AddComponent<VideoPlayer>();
            var target = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32);
            try
            {
                player.playOnAwake = false;
                player.renderMode = VideoRenderMode.RenderTexture;
                player.targetTexture = target;
                Fill(0, 16, 0, 16);
                _frame.Apply();
                Graphics.Blit(_frame, target);
                for (int i = 0; i < 6; i++)
                    _layout.Present(VideoFrameLayout.FrameTexture(player), i);
                Assert.That(_layout.Source, Is.SameAs(target));
                Assert.That(ReadInsets(), Is.EqualTo(new Vector2(0, 16)));

                _frame.SetPixel(69, 3, Color.blue);
                _frame.Apply();
                Graphics.Blit(_frame, target);
                _layout.Present(VideoFrameLayout.FrameTexture(player), 6);
                Assert.That(ReadInsets(), Is.EqualTo(Vector2.zero));
            }
            finally
            {
                RenderTexture.active = active;
                player.targetTexture = null;
                Object.Destroy(player.gameObject);
                target.Release();
                Object.Destroy(target);
            }
        }

        [TestCase(32, 27, 16f / 9)]
        [TestCase(8, 9, 4f / 3)]
        [TestCase(0, 1, 1.5f)]
        [TestCase(1, 0, 1.5f)]
        public void FittedAspectUsesValidPixelAspectOnly(int numerator, int denominator, float expected)
        {
            var size = new Vector2Int(720, 480);
            Assert.That(VideoFrameLayout.DisplayAspect(size, (uint)numerator, (uint)denominator), Is.EqualTo(expected).Within(.0001f));
        }

        [Test]
        public void UnconfirmedBlackIntroTimesOutWithoutCroppingALaterScene()
        {
            Fill(Width, Height, 0, 0);
            Assert.That(Present(90), Is.EqualTo(Vector2.zero));
            Fill(0, 16, 0, 16);
            Assert.That(Present(6), Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void WideFrameKeepsSinglePixelDetailAndResetsAfterSurfaceLoss()
        {
            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
                Assert.Ignore("Full precision margin textures unavailable.");
            const int width = 2051, height = 40;
            Assert.That(_frame.Reinitialize(width, height), Is.True);
            var pixels = new Color32[width * height];
            for (int y = 6; y < height - 6; y++)
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = new Color32(130, 140, 150, 255);
            _frame.SetPixels32(pixels);
            Assert.That(Present(6), Is.EqualTo(new Vector2(0, 6)));
            var history = (RenderTexture)_layout.ActiveMaterial.GetTexture("_History");
            Assert.That(history.format, Is.EqualTo(RenderTextureFormat.ARGBFloat));
            history.Release();
            Assert.That(Present(), Is.EqualTo(Vector2.zero));
            Assert.That(Present(5), Is.EqualTo(new Vector2(0, 6)));
            _frame.SetPixel(width - 1, 0, Color.white);
            Assert.That(Present(), Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void DisabledScannerKeepsFollowingTheDecoderTextureAndAspect()
        {
            Fill(0, 16, 0, 16);
            Assert.That(Present(6), Is.EqualTo(new Vector2(0, 16)));
            _layout.DisableScanning();
            var other = new Texture2D(160, 90);
            try
            {
                _layout.Present(other, 7);
                Assert.That(_layout.Source, Is.SameAs(other));
                Assert.That(_layout.ActiveMaterial, Is.Null);
                Assert.That(_layout.Aspect, Is.EqualTo(160f / 90f).Within(.001f));
                Assert.That(Present(8), Is.EqualTo(Vector2.zero));
                Assert.That(_layout.Source, Is.SameAs(_frame));
                Assert.That(_layout.ActiveMaterial, Is.Null);
            }
            finally
            {
                Object.Destroy(other);
            }
        }

        [UnityTest]
        public IEnumerator FullFrameStopsScanningWithoutAffectingTheNextSize()
        {
            Fill(0, 0, 0, 0);
            _frame.Apply();
            _layout.Present(_frame, 0);
            if (!VideoFrameLayout.CanReadBack((RenderTexture)_layout.ActiveMaterial.GetTexture("_History")))
                Assert.Ignore("GPU readback unavailable.");
            for (int i = 1; i <= 30 && _layout.ActiveMaterial != null; i++)
            {
                yield return null;
                _layout.Present(_frame, i);
            }
            Assert.That(_layout.ActiveMaterial, Is.Null);
            Assert.That(_frame.Reinitialize(160, 90), Is.True);
            _frame.SetPixels32(new Color32[160 * 90]);
            _frame.Apply();
            _layout.Present(_frame, 31);
            Assert.That(_layout.ActiveMaterial, Is.Not.Null);
        }

        [Test]
        public void SlowlyExpandingPictureDoesNotConfirmTransientMargins()
        {
            // A fade can reveal one or two rows per frame. The tolerance
            // applies to the whole confirmation window, not to each pair.
            for (int inset = 24; inset >= 10; inset -= 2)
            {
                Fill(0, inset, 0, inset);
                Assert.That(Present(), Is.EqualTo(Vector2.zero), $"Inset {inset}");
            }
            Assert.That(Present(6), Is.EqualTo(new Vector2(0, 10)));
        }

        [Test]
        public void CompressionFringeExpandsThePictureWithoutLosingTheMatte()
        {
            Fill(0, 16, 0, 16);
            Assert.That(Present(6), Is.EqualTo(new Vector2(0, 16)));
            _frame.SetPixel(50, 13, new Color32(20, 16, 19, 255));
            Assert.That(Present(), Is.EqualTo(new Vector2(0, 13)));
            _frame.SetPixel(50, 10, Color.white);
            Assert.That(Present(), Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void FadeInKeepsBothUnequalEdgesAndLaterFullFrame()
        {
            Fill(Width, Height, 0, 0);
            Assert.That(Present(8), Is.EqualTo(Vector2.zero));
            Fill(0, 14, 0, 16);
            Assert.That(Present(5), Is.EqualTo(Vector2.zero));
            Assert.That(Present(), Is.EqualTo(new Vector2(0, 14)));
            Fill(0, 0, 0, 0);
            Assert.That(Present(), Is.EqualTo(Vector2.zero));
        }
    }
}
