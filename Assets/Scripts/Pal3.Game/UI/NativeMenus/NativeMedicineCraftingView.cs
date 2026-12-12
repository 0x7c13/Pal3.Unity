// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI.NativeMenus
{
    using System;
    using GameSystems.Special;
    using UnityEngine;
    using UnityEngine.UI;

    internal sealed class NativeMedicineCraftingView : MonoBehaviour
    {
        private CanvasGroup _input;
        private bool _previousInteractable;
        private bool _finished;
        private double _last;
        private Action _complete, _cancel;
        private System.Collections.IEnumerator _audioRoutine;
        private Coroutine _audioCoroutine;
        private MedicineCraftingParticles _particles;
        private readonly Image[] _images = new Image[MedicineCraftingParticles.Count];
        private Rect _bounds;

        internal bool IsRunning => !_finished;

        internal double Elapsed
        {
            get; private set;
        }

        internal void Init(NativeMenuView view, CanvasGroup input, Rect bounds, Action complete, Action cancel)
        {
            // Native ui_par_tex_color.gbf uses SRCALPHA/ONE. Reuse the shared
            // UI additive asset; it belongs to Resources, not this page.
            Material additive = Resources.Load<Material>("UI/Pal3NativeUiAdditive");
            if (additive == null)
                throw new InvalidOperationException("The original UI additive material is unavailable.");
            _bounds = bounds;
            _complete = complete;
            _cancel = cancel;
            _input = input;
            _previousInteractable = _input.interactable;
            _input.interactable = false;
            _particles = new MedicineCraftingParticles(Environment.TickCount);
            _last = Time.realtimeSinceStartupAsDouble;
            for (int i = 0; i < _images.Length; i++)
            {
                _images[i] = view.Picture(@"ui\GameMainUI\Par_Effect\spark.tga", new Rect(bounds.x, bounds.y, 32, 32));
                if (_images[i] == null)
                    throw new InvalidOperationException("The original medicine spark texture is unavailable.");
                _images[i].material = additive;
                _images[i].gameObject.name = "Medicine spark " + i;
                _images[i].enabled = false;
            }
        }

        private void Update()
        {
            if (_finished || _particles == null)
                return;
            double now = Time.realtimeSinceStartupAsDouble;
            Advance(now - _last);
            _last = now;
        }

        internal void Advance(double seconds)
        {
            if (_finished || seconds <= 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
                return;
            Elapsed += seconds;
            _particles.Advance(Math.Min(seconds, Math.Max(0, 5 - (Elapsed - seconds))));
            for (int i = 0; i < _images.Length; i++)
            {
                var p = _particles.Particles[i];
                Image image = _images[i];
                if (image == null)
                    continue;
                image.enabled = p.Visible && Elapsed <= 5;
                image.color = p.Color;
                image.rectTransform.anchoredPosition = new Vector2(_bounds.x + p.X - 16, -(_bounds.y + p.Y - 16));
            }
            if (Elapsed <= 5)
                return;
            Finish();
            _complete?.Invoke();
            _complete = _cancel = null;
        }

        internal void BeginStartSound(Audio.AudioManager audio, string path)
        {
            if (audio == null || _finished)
                return;
            audio.BeginUiFeedbackPlayback("wa025", path, null, null, out _audioRoutine);
            if (_audioRoutine != null)
                _audioCoroutine = StartCoroutine(_audioRoutine);
        }

        private void Finish()
        {
            _finished = true;
            if (_audioCoroutine != null)
                StopCoroutine(_audioCoroutine);
            (_audioRoutine as IDisposable)?.Dispose();
            _audioRoutine = null;
            _audioCoroutine = null;
            if (_input != null)
                _input.interactable = _previousInteractable;
            for (int i = 0; i < _images.Length; i++)
            {
                Image image = _images[i];
                _images[i] = null;
                if (image == null)
                    continue;
                image.enabled = false;
                Destroy(image.gameObject);
            }
        }

        internal void Cancel()
        {
            if (_finished)
                return;
            Finish();
            _complete = null;
            _cancel?.Invoke();
            _cancel = null;
        }

        private void OnDisable() => Cancel();
    }
}
#endif
