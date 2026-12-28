// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Video
{
    using System.Collections.Generic;
    using UI.Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.UIElements;

    public sealed partial class VideoManager
    {
        private const double SkipHoldSeconds = 2;
        // Keep presses in chronological order. The oldest held button drives the hint.
        private readonly List<(ButtonControl Button, double Started)> _skipHolds = new(8);
        private Label _skipHint;
        private VisualElement _skipProgress;
        private Rect _skipSafeArea;
        private Vector2Int _skipScreenSize;

        private void SkipVideoPerformed(InputAction.CallbackContext context)
        {
            if (!Owns(_playback) || context.control is not ButtonControl button)
                return;
            if (!button.isPressed)
            {
                for (int i = 0; i < _skipHolds.Count; i++)
                {
                    if (_skipHolds[i].Button != button)
                        continue;
                    // Release can arrive after the threshold but before the next Update.
                    double elapsed = context.time - _skipHolds[i].Started;
                    _skipHolds.RemoveAt(i);
                    if (ReachedSkipThreshold(elapsed) && button.device.added && button.device.enabled &&
                        (button.parent is not TouchControl touch || touch.phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Ended))
                        Finish(_playback, restoreState: true);
                    break;
                }
                return;
            }
            // Keep the desktop Escape shortcut, including during media preparation.
            if (button is KeyControl { keyCode: Key.Escape })
            {
                Finish(_playback, restoreState: true);
                return;
            }

            // Each physical finger or key owns its own press. Never accumulate
            // time by alternating keys or handing off the primary touch.
            if (!button.wasPressedThisFrame)
                return;
            foreach (var hold in _skipHolds)
            {
                if (hold.Button == button)
                    return;
            }
            _skipHolds.Add((button, context.time));
        }

        // Input events cross two clock origins. Round off sub-microsecond drift at release.
        internal static bool ReachedSkipThreshold(double elapsed) => System.Math.Round(elapsed, 6) >= SkipHoldSeconds;

        internal void CancelSkipHold()
        {
            _skipHolds.Clear();
            if (_skipHint != null && _skipHint.visible)
            {
                _skipProgress.style.width = 0;
                _skipHint.visible = false;
            }
        }

        internal void UpdateSkip()
        {
            if (!Owns(_playback))
                return;
            _playback.Layout?.UpdateFrame();
            if (!_inputActions.VideoPlaying.SkipVideo.enabled)
                CancelSkipHold();
            for (int i = _skipHolds.Count - 1; i >= 0; i--)
            {
                var button = _skipHolds[i].Button;
                if (!button.device.added || !button.device.enabled || !button.isPressed)
                    _skipHolds.RemoveAt(i);
            }

            if (_skipHolds.Count == 0)
            {
                CancelSkipHold();
                return;
            }

            double elapsed = Time.realtimeSinceStartupAsDouble - _skipHolds[0].Started;
            if (ReachedSkipThreshold(elapsed))
            {
                Finish(_playback, restoreState: true);
                return;
            }
            if (_skipHint == null)
                return;
            Rect safe = GameViewport.Bounds;
            var size = new Vector2Int(Screen.width, Screen.height);
            if (!_skipHint.visible || safe != _skipSafeArea || size != _skipScreenSize)
            {
                _skipHint.visible = true;
                _skipSafeArea = safe;
                _skipScreenSize = size;
                float u = Mathf.Max(14, Mathf.Min(safe.width / 36, safe.height / 34));
                _skipHint.style.fontSize = u;
                float width = Mathf.Min(safe.width - 2 * u, 7 * u);
                MenuScreen.Place(_skipHint, safe.xMax - width - u, size.y - safe.yMin - 3.8f * u, width, 2.55f * u);
                _skipProgress.style.height = Mathf.Max(2, u * .13f);
            }
            _skipProgress.style.width = Length.Percent((float)(100 * elapsed / SkipHoldSeconds));
        }

        private void CreateSkipHint(VisualElement root)
        {
            _skipHint = MenuPage.Add(root, new GameLabel(_resourceProvider.Codepage == 950 ? "長按跳過" : "长按跳过") { name = "Video skip hint" }, default);
            _skipHint.style.backgroundColor = new Color(.03f, .07f, .12f, .86f);
            _skipHint.style.unityTextAlign = TextAnchor.MiddleCenter;
            _skipHint.style.color = Color.white;
            _skipHint.visible = false;
            _skipProgress = MenuPage.Box(_skipHint, default);
            _skipProgress.style.top = StyleKeyword.Auto;
            _skipProgress.style.bottom = 0;
            _skipProgress.style.backgroundColor = (Color)new Color32(255, 214, 124, 255);
        }
    }
}
