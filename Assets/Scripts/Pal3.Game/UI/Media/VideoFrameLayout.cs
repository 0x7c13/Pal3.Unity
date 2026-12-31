// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Video
{
    using System;
    using Engine.Logging;
    using UnityEngine;
    using UnityEngine.Experimental.Rendering;
    using UnityEngine.Rendering;
    using UnityEngine.UIElements;
    using UI.Toolkit;
    using UnityEngine.Video;
    using Object = UnityEngine.Object;

    // VideoPlayer owns a GPU texture, unlike Bink's CPU planes. Reduce each new
    // frame to four edge distances and consume them in the same frame.
    internal sealed class VideoFrameLayout : IDisposable
    {
        private static readonly int History = Shader.PropertyToID("_History");
        private static readonly int VideoSize = Shader.PropertyToID("_VideoSize");
        private static readonly int Samples = Shader.PropertyToID("_Samples");

        private readonly Material _scan;
        private readonly Material _display;
        private RenderTextureFormat _format;
        private Vector2Int _size;
        private RenderTexture _pending;
        private bool _fullFrame;
        private bool _scanDisabled;
        private bool _readbackFailed;
        private int _generation;
        private readonly VideoPlayer _player;
        private readonly Image _image;
        private RenderTexture _fitted;
        private Vector2Int _screen;

        internal Texture Source
        {
            get; private set;
        }

        internal float Aspect
        {
            get; private set;
        }

        internal Material ActiveMaterial => _history == null ? null : _display;

        private RenderTexture _history;
        private long _frame = -1;
        private int _samples;

        private VideoFrameLayout(VideoPlayer player, Image image, Shader scan, Shader display)
        {
            _player = player;
            _image = image;
            _scanDisabled = scan == null || display == null || !scan.isSupported || !display.isSupported;
            if (!_scanDisabled)
            {
                _scan = new Material(scan) { hideFlags = HideFlags.HideAndDontSave };
                _display = new Material(display) { hideFlags = HideFlags.HideAndDontSave };
            }
        }

        internal static VideoFrameLayout Create(VideoPlayer player, Image image)
        {
            var scan = Resources.Load<Shader>("Shaders/Pal3VideoMargins");
            var display = Resources.Load<Shader>("Shaders/Pal3VideoDisplay");
            return new VideoFrameLayout(player, image, scan, display);
        }

        // The scan and crop use texture pixels. Only the final fitted
        // rectangle needs the decoder's sample aspect ratio.
        internal static float DisplayAspect(Vector2Int size, uint numerator, uint denominator)
        {
            float aspect = (float)size.x / size.y;
            return numerator == 0 || denominator == 0 ? aspect : aspect * numerator / denominator;
        }

        internal static Texture FrameTexture(VideoPlayer player) => player.targetTexture ?? player.texture;

        internal void UpdateFrame()
        {
            if (_player == null || _image == null)
                return;
            try
            {
                long frame = _player.frame;
                if (frame >= 0)
                    Present(FrameTexture(_player), frame);
            }
            catch (Exception exception)
            {
                EngineLogger.LogWarning($"Using the full movie frame: {exception.Message}");
                DisableScanning();
            }
        }

        // Decoder surfaces can still rotate or resize after a GPU failure.
        // Keep the frame update until the owning playback is disposed.
        internal void DisableScanning()
        {
            _scanDisabled = true;
            _generation++;
            RestoreImage();
        }

        internal void Present(Texture texture, long frame = -1)
        {
            if (texture == null)
                return;

            // Some decoders rotate surfaces. Only a change of size invalidates
            // the movie's margins, even when the same texture is reinitialized.
            var size = new Vector2Int(texture.width, texture.height);
            if (size.x <= 0 || size.y <= 0)
                return;
            bool resized = size != _size;
            bool lost = _history != null && !_history.IsCreated();
            bool newFrame = resized || lost || frame < 0 || frame != _frame;
            var screen = new Vector2Int(Screen.width, Screen.height);
            if (!newFrame && texture == Source && screen == _screen && (_fitted == null || _fitted.IsCreated()))
                return;
            _screen = screen;
            _frame = frame;
            Source = texture;
            if (resized)
            {
                _size = size;
                Aspect = _player == null ? (float)size.x / size.y :
                    DisplayAspect(size, _player.pixelAspectRatioNumerator, _player.pixelAspectRatioDenominator);
            }
            if (_scanDisabled)
            {
                Fit(_image, texture, Aspect);
                return;
            }
            if (resized || lost)
            {
                _generation++;
                _samples = 0;
                // Half precision represents every integer through 2048.
                _format = size.x <= 2048 && size.y <= 2048 && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
                    ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGBFloat;
                _fullFrame = !SystemInfo.SupportsRenderTextureFormat(_format);
                var dimensions = new Vector4(size.x, size.y);
                _scan.SetVector(VideoSize, dimensions);
                _display.SetVector(VideoSize, dimensions);
            }
            if (_fullFrame)
            {
                RestoreImage();
                return;
            }

            // A replacement surface can reveal content. Inspect it immediately
            // but never count the same decoded frame twice toward confirmation.
            if (newFrame)
                _samples++;
            _scan.SetVector(Samples, new Vector4(_samples, newFrame ? 1f : 0f));
            _scan.SetTexture(History, _history);
            RenderTexture active = RenderTexture.active;
            RenderTexture reduced = null;
            try
            {
                // Each output pixel summarizes every texel in an 8x8 block.
                Texture source = texture;
                do
                {
                    RenderTexture next = Blit(source, (source.width + 7) / 8, (source.height + 7) / 8, reduced == null ? 0 : 1);
                    if (reduced != null)
                        RenderTexture.ReleaseTemporary(reduced);
                    reduced = next;
                    source = next;
                }
                // The decision pass can reduce the last block itself.
                while (reduced.width > 8 || reduced.height > 8);

                RenderTexture state = Blit(reduced, 2, 1, 2);
                ReleaseHistory();
                _history = state;
                _display.SetTexture(History, state);
                // Bink goes straight to the UI. Only replacement movies need the GPU margin pass.
                float scale = Mathf.Min(1f, Mathf.Max((float)size.x / screen.x, (float)size.y / screen.y));
                int width = Mathf.Max(1, Mathf.RoundToInt(screen.x * scale));
                int height = Mathf.Max(1, Mathf.RoundToInt(screen.y * scale));
                if (_fitted == null || _fitted.width != width || _fitted.height != height || !_fitted.IsCreated())
                {
                    if (_fitted != null)
                        RenderTexture.ReleaseTemporary(_fitted);
                    _fitted = RenderTexture.GetTemporary(width, height, 0);
                    _fitted.filterMode = FilterMode.Bilinear;
                }
                Draw(_fitted);
                Fit(_image, _fitted, (float)screen.x / screen.y);

                if (newFrame && (_samples is 1 or 6 or 30 or 90 || _samples % 120 == 0))
                    CheckForFullFrame();
            }
            finally
            {
                RenderTexture.active = active;
                if (reduced != null)
                    RenderTexture.ReleaseTemporary(reduced);
            }
        }

        private RenderTexture Blit(Texture source, int width, int height, int pass)
        {
            var target = RenderTexture.GetTemporary(width, height, 0, _format, RenderTextureReadWrite.Linear);
            try
            {
                Graphics.Blit(source, target, _scan, pass);
                return target;
            }
            catch
            {
                RenderTexture.ReleaseTemporary(target);
                throw;
            }
        }

        // A full-frame decision is permanent. Check it occasionally without
        // blocking rendering. Cropping and subtitle protection never wait for this.
        internal static bool CanReadBack(RenderTexture source) =>
            source != null && SystemInfo.supportsAsyncGPUReadback &&
            SystemInfo.IsFormatSupported(source.graphicsFormat, GraphicsFormatUsage.ReadPixels);

        private void CheckForFullFrame()
        {
            if (_pending != null || _readbackFailed || !CanReadBack(_history))
                return;

            int generation = _generation;
            var source = _history;
            _pending = source;
            try
            {
                var format = source.graphicsFormat;
                AsyncGPUReadback.Request(source, 0, request =>
                {
                    _pending = null;
                    if (source != _history)
                        RenderTexture.ReleaseTemporary(source);
                    if (generation != _generation)
                        return;
                    if (request.hasError)
                    {
                        _readbackFailed = true;
                        return;
                    }
                    // Read the native format. A half-to-float conversion is
                    // not supported by every mobile readback implementation.
                    if (format == GraphicsFormat.R16G16B16A16_SFloat)
                    {
                        var state = request.GetData<ushort>();
                        _fullFrame = Mathf.HalfToFloat(state[2]) < 0 && state[0] == 0 && state[1] == 0;
                    }
                    else if (format == GraphicsFormat.R32G32B32A32_SFloat)
                    {
                        Color state = request.GetData<Color>()[0];
                        _fullFrame = state.b < 0 && state.r == 0 && state.g == 0;
                    }
                });
            }
            catch (Exception exception)
            {
                _pending = null;
                _readbackFailed = true;
                EngineLogger.LogWarning($"Movie margin readback disabled: {exception.Message}");
            }
        }

        private void ReleaseHistory()
        {
            // The readback callback releases its source if playback has moved on.
            if (_history != null && _history != _pending)
                RenderTexture.ReleaseTemporary(_history);
            _history = null;
        }

        internal static void Fit(Image image, Texture source, float aspect)
        {
            float height = Mathf.Min(Screen.height, Screen.width / aspect);
            float width = height * aspect;
            image.image = source;
            image.scaleMode = ScaleMode.StretchToFill;
            MenuScreen.Place(image, (Screen.width - width) / 2, (Screen.height - height) / 2, width, height);
        }

        internal void Draw(RenderTexture target)
        {
            var active = RenderTexture.active;
            GL.PushMatrix();
            try
            {
                RenderTexture.active = target;
                GL.Clear(false, true, Color.black);
                GL.LoadOrtho();
                float fit = Aspect * target.height / target.width;
                float dx = .5f * Mathf.Min(1, fit);
                float dy = .5f * Mathf.Min(1, 1 / fit);
                _display.mainTexture = Source;
                if (!_display.SetPass(0))
                    throw new InvalidOperationException("Movie display pass unavailable");
                GL.Begin(GL.QUADS);
                GL.Color(Color.white);
                GL.TexCoord2(0, 0);
                GL.Vertex3(.5f - dx, .5f - dy, 0);
                GL.TexCoord2(0, 1);
                GL.Vertex3(.5f - dx, .5f + dy, 0);
                GL.TexCoord2(1, 1);
                GL.Vertex3(.5f + dx, .5f + dy, 0);
                GL.TexCoord2(1, 0);
                GL.Vertex3(.5f + dx, .5f - dy, 0);
                GL.End();
            }
            finally
            {
                GL.PopMatrix();
                RenderTexture.active = active;
            }
        }

        private void RestoreImage()
        {
            if (Source != null)
                Fit(_image, Source, Aspect);
            if (_fitted != null)
            {
                RenderTexture.ReleaseTemporary(_fitted);
                _fitted = null;
            }
            ReleaseHistory();
        }

        public void Dispose()
        {
            _generation++;
            RestoreImage();
            Object.Destroy(_scan);
            Object.Destroy(_display);
        }
    }
}
