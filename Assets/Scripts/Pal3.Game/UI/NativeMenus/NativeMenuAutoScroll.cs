// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;

    internal sealed class NativeMenuAutoScroll : MonoBehaviour, IScrollHandler
    {
        private const float MaxFrameDelta = 0.1f;
        private const float EndEpsilon = 0.5f;
        private const float ManualDriftEpsilon = 0.5f;
        private const float VelocityEpsilon = 1f;

        private ScrollRect _scroll;
        private float _speed;
        private float _manualPauseDuration;
        private float _pauseRemaining;
        private float _lastObservedScrollY;
        private bool _syncScrollYPending;
        private bool _hasReachedEnd;
        private System.Action _onFinished;
        private (RectTransform Content, float Height)? _trimmedContent;

        internal float Speed => _speed;

        internal float ManualPauseDuration => _manualPauseDuration;

        internal float PauseRemaining => _pauseRemaining;

        // Only accepted presses pause the credits. Removing a device can
        // cancel capture without sending EndDrag or PointerUp to observers.
        internal bool IsDragging => _scroll is NativeMenuScrollRect list && list != null &&
            (list.Highlights.Presses.HasActivePress(list) ||
                list.verticalScrollbar != null && list.Highlights.Presses.HasActivePress(list.verticalScrollbar));

        internal bool IsPausedByManualInput => IsDragging || _pauseRemaining > 0f;

        internal bool HasReachedEnd => _hasReachedEnd;

        internal float MaxScroll => GetMaxScroll();

        internal void Configure(ScrollRect scroll, float speed, float manualPauseSeconds = 1.5f,
            System.Action onFinished = null)
        {
            // Undo the previous manual trim before starting another roll.
            if (_trimmedContent is { } trimmed && trimmed.Content != null)
            {
                trimmed.Content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, trimmed.Height);
            }

            _trimmedContent = null;
            _scroll = scroll;
            _speed = Mathf.Max(0f, speed);
            _manualPauseDuration = Mathf.Max(0f, manualPauseSeconds);
            _pauseRemaining = 0f;
            _syncScrollYPending = false;
            _lastObservedScrollY = 0f;
            _hasReachedEnd = true;

            _onFinished = null;
            if (_scroll == null || _scroll.content == null || _scroll.viewport == null)
            {
                return;
            }

            _scroll.StopMovement();
            _onFinished = onFinished;
            float maxScroll = GetMaxScroll();
            Vector2 position = _scroll.content.anchoredPosition;
            position.y = 0f;
            _scroll.content.anchoredPosition = position;
            _scroll.verticalNormalizedPosition = 1f;
            _lastObservedScrollY = _scroll.content.anchoredPosition.y;
            _hasReachedEnd = maxScroll <= EndEpsilon;
        }

        internal void NotifyManualInteraction()
        {
            _pauseRemaining = _manualPauseDuration;
            _syncScrollYPending = true;

            if (_scroll == null || _scroll.content == null || _scroll.viewport == null)
            {
                return;
            }

            // Once the user takes control, keep the final page readable.
            if (_onFinished != null)
            {
                _onFinished = null;
                _trimmedContent = (_scroll.content, _scroll.content.rect.height);
                _scroll.content.sizeDelta -= Vector2.up * _scroll.viewport.rect.height;
                if (_scroll.content.anchoredPosition.y > GetMaxScroll())
                    _scroll.verticalNormalizedPosition = 0f;
            }
            float currentY = _scroll.content.anchoredPosition.y;
            float maxScroll = GetMaxScroll();
            _lastObservedScrollY = currentY;
            _hasReachedEnd = maxScroll <= EndEpsilon || currentY >= maxScroll - EndEpsilon;
        }

        internal void Advance(float unscaledDeltaTime)
        {
            if (!isActiveAndEnabled ||
                _scroll == null ||
                !_scroll.isActiveAndEnabled ||
                _scroll.content == null ||
                _scroll.viewport == null ||
                _speed <= 0f ||
                unscaledDeltaTime <= 0f)
            {
                return;
            }

            float maxScroll = GetMaxScroll();
            float currentY = _scroll.content.anchoredPosition.y;
            if (maxScroll <= EndEpsilon)
            {
                _lastObservedScrollY = currentY;
                _syncScrollYPending = false;
                _hasReachedEnd = true;
                return;
            }

            bool hasInertia = Mathf.Abs(_scroll.velocity.y) > VelocityEpsilon;
            if (IsDragging || hasInertia ||
                !_syncScrollYPending && Mathf.Abs(currentY - _lastObservedScrollY) > ManualDriftEpsilon)
            {
                NotifyManualInteraction();
                _syncScrollYPending = false;
                return;
            }
            _syncScrollYPending = false;

            if (_pauseRemaining > 0f)
            {
                if (unscaledDeltaTime <= _pauseRemaining)
                {
                    _pauseRemaining -= unscaledDeltaTime;
                    _lastObservedScrollY = currentY;
                    _hasReachedEnd = currentY >= maxScroll - EndEpsilon;
                    return;
                }

                unscaledDeltaTime -= _pauseRemaining;
                _pauseRemaining = 0f;
            }

            float nextY = Mathf.Min(maxScroll, currentY + _speed * unscaledDeltaTime);
            if (!_hasReachedEnd || Mathf.Abs(currentY - maxScroll) > 0.01f)
                ApplyScrollY(nextY, maxScroll);
            _hasReachedEnd = nextY >= maxScroll - EndEpsilon;
            if (_hasReachedEnd && _onFinished != null)
            {
                var finished = _onFinished;
                _onFinished = null;
                finished();
            }
        }

        public void OnScroll(PointerEventData eventData)
        {
            NotifyManualInteraction();
        }

        private void Update()
        {
            float delta = Time.unscaledDeltaTime;
            if (delta <= 0f)
            {
                return;
            }

            Advance(Mathf.Min(delta, MaxFrameDelta));
        }

        private float GetMaxScroll()
        {
            if (_scroll == null || _scroll.content == null || _scroll.viewport == null)
            {
                return 0f;
            }

            return Mathf.Max(0f, _scroll.content.rect.height - _scroll.viewport.rect.height);
        }

        private void ApplyScrollY(float y, float maxScroll)
        {
            float clampedY = Mathf.Clamp(y, 0f, maxScroll);
            Vector2 position = _scroll.content.anchoredPosition;
            position.y = clampedY;
            _scroll.content.anchoredPosition = position;

            if (maxScroll > EndEpsilon)
            {
                _scroll.verticalNormalizedPosition = 1f - clampedY / maxScroll;
            }
            else
            {
                _scroll.verticalNormalizedPosition = 1f;
            }

            _lastObservedScrollY = _scroll.content.anchoredPosition.y;
        }
    }
}
