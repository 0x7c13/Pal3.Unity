// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.IO;
    using UnityEngine;
    using UnityEngine.UI;

    internal sealed class FlySwatterPresentation : IDisposable
    {
        private const string NormalPath = @"SubGame\KillFlyer\Kill.tga";
        private const string PressedPath = @"SubGame\KillFlyer\Kill_pa.tga";
        private readonly MiniGameScreen _screen;
        private readonly Sprite _normal;
        private readonly Sprite _pressed;
        private readonly Image _image;
        private int _pressedFrame = int.MinValue;
        private bool _disposed;

        internal FlySwatterState State { get; private set; } = new();

        internal FlySwatterPresentation(MiniGameScreen screen)
        {
            _screen = screen ?? throw new ArgumentNullException(nameof(screen));
            if (!screen.IsOpen)
                throw new ObjectDisposedException(nameof(screen));
            // screen.Art owns these original UI_opt/TLI sprites/textures. A
            // standalone128x128 POT fallback is not the native64x57 artwork.
            _normal = RequireAtlasFrame(NormalPath);
            _pressed = RequireAtlasFrame(PressedPath);
            RectTransform root = null;
            try
            {
                root = MiniGameScreen.Rect("Native fly swatter", screen.Board,
                    new Vector2(64.5f, 57.5f), new Vector2(.25f, .75f));
                _image = root.gameObject.AddComponent<Image>();
                _image.type = Image.Type.Simple;
                _image.preserveAspect = false;
                _image.color = Color.white;
                _image.raycastTarget = false;
                Render();
            }
            catch
            {
                if (root != null)
                    MiniGameScreen.DestroyOwned(root.gameObject);
                throw;
            }
        }

        private Sprite RequireAtlasFrame(string path)
        {
            Sprite sprite = _screen.Art.Get(path, 0);
            if (sprite == null)
                throw new FileNotFoundException("Missing native fly swatter atlas frame", path);
            if (sprite.rect.width != 64 || sprite.rect.height != 57)
                throw new InvalidDataException("Expected native64x57 fly swatter atlas frame: " + path);
            return sprite;
        }

        internal void MovePointer(Vector2 point)
        {
            if (_disposed || !_screen.IsOpen)
                return;
            State.MoveTo(point);
            Render();
        }

        internal void LeavePointer()
        {
            if (_disposed || !_screen.IsOpen)
                return;
            State.Hide();
            Render();
        }

        internal bool Press(Vector2 point)
        {
            if (_disposed || !_screen.IsOpen || !State.Press(point))
                return false;
            _pressedFrame = _screen.InputFrame;
            Render();
            return true;
        }

        internal void Advance(float deltaTime)
        {
            if (_disposed || !_screen.IsOpen)
                return;
            // Primary/PointerDown can arrive before this frame's Tick. Its
            // delta describes the interval before the new press, so don't
            // immediately deduct it from newly admitted visual feedback.
            if (_pressedFrame != _screen.InputFrame)
                State.Advance(deltaTime);
            Render();
        }

        internal void Restart()
        {
            State = new FlySwatterState();
            _pressedFrame = int.MinValue;
            _image.transform.SetAsLastSibling();
            Render();
        }

        internal void Finish()
        {
            State.Finish();
            Render();
        }

        private void Render()
        {
            if (_disposed || _image == null)
                return;
            _image.enabled = _screen.IsOpen && State.IsVisible && !State.IsFinished;
            _image.rectTransform.anchoredPosition = State.Aim + new Vector2(.25f, .75f);
            _image.sprite = State.IsPressed ? _pressed : _normal;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            State.Finish();
            _disposed = true;
            if (_image != null)
            {
                _image.enabled = false;
                _image.sprite = null;
                MiniGameScreen.DestroyOwned(_image.gameObject);
            }
        }
    }
}
#endif
