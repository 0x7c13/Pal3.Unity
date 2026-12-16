// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Video
{
    using System.Collections.Generic;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.UI;

    public sealed partial class VideoManager
    {
        private const double SkipHoldSeconds = 3;
        // Keep presses in chronological order. The oldest held button drives the hint.
        private readonly List<(ButtonControl Button, double Started)> _skipHolds = new(8);
        private TextMeshProUGUI _skipHint;
        private RectTransform _skipProgress;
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
            if (!_playback.Started || !button.wasPressedThisFrame)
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
            if (_skipHint != null && _skipHint.gameObject.activeSelf)
            {
                _skipProgress.anchorMax = Vector2.zero;
                _skipHint.gameObject.SetActive(false);
            }
        }

        internal void UpdateSkip()
        {
            if (!Owns(_playback) || !_playback.Started)
                return;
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
            string label = _skipHolds[0].Button.device switch
            {
                Gamepad => "长按 A/B/X/Y 任一键 3 秒跳过",
                Touchscreen => "长按屏幕 3 秒跳过",
                _ => "长按空格 3 秒跳过"
            };
            Rect safe = Screen.safeArea;
            var size = new Vector2Int(Screen.width, Screen.height);
            if (!_skipHint.gameObject.activeSelf || _skipHint.text != label || safe != _skipSafeArea || size != _skipScreenSize)
            {
                _skipHint.gameObject.SetActive(true);
                _skipHint.text = label;
                _skipSafeArea = safe;
                _skipScreenSize = size;
                float scale = Mathf.Max(.6f, Mathf.Min(size.x / 800f, size.y / 600f));
                float fontSize = 18f * scale;
                _skipHint.fontSize = fontSize;
                var rect = _skipHint.rectTransform;
                rect.sizeDelta = new Vector2(Mathf.Min(safe.width - 24 * scale, _skipHint.preferredWidth + 8 * scale), 30 * scale);
                rect.anchoredPosition = new Vector2(safe.xMax - size.x - 20 * scale, safe.yMin + 14 * scale);
                _skipProgress.sizeDelta = new Vector2(0, 2 * scale);
            }
            _skipProgress.anchorMax = new Vector2((float)(elapsed / SkipHoldSeconds), 0);
        }

        private void CreateSkipHint(TMP_FontAsset font)
        {
            if (font == null)
                return;
            var hint = new GameObject("Video skip hint", typeof(RectTransform), typeof(TextMeshProUGUI));
            hint.layer = _videoPlayerUI.gameObject.layer;
            hint.SetActive(false);
            _skipHint = hint.GetComponent<TextMeshProUGUI>();
            var rect = _skipHint.rectTransform;
            rect.SetParent(_videoPlayerUI.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.right;
            _skipHint.font = font;
            _skipHint.alignment = TextAlignmentOptions.MidlineRight;
            _skipHint.raycastTarget = false;
            _skipHint.color = Color.white;
            _skipHint.faceColor = Color.white;
            _skipHint.outlineColor = Color.black;
            _skipHint.outlineWidth = .12f;
            // Expand outwards so the outline does not swallow thin strokes at small sizes.
            _skipHint.fontMaterial.SetFloat(ShaderUtilities.ID_FaceDilate, .22f);

            var bar = new GameObject("Hold progress", typeof(RectTransform), typeof(Image));
            bar.layer = hint.layer;
            var image = bar.GetComponent<Image>();
            image.raycastTarget = false;
            image.color = new Color32(255, 214, 124, 255);
            _skipProgress = image.rectTransform;
            _skipProgress.SetParent(rect, false);
            _skipProgress.anchorMin = _skipProgress.anchorMax = _skipProgress.pivot = Vector2.zero;
            _skipProgress.anchoredPosition = Vector2.zero;
        }
    }
}
