// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;

    internal sealed class NativeMenuAutoScroll : MonoBehaviour,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler,
        IScrollHandler
    {
        private const float MaxFrameDelta = 0.1f;
        private const float EndEpsilon = 0.5f;
        private const float ManualDriftEpsilon = 0.5f;
        private const float VelocityEpsilon = 1f;

        private ScrollRect _scroll;
        private NativeMenuScrollInteractionRelay _scrollbarRelay;
        private float _speed;
        private float _manualPauseDuration;
        private float _pauseRemaining;
        private float _lastObservedScrollY;
        private bool _isDragging;
        private bool _isScrollbarInteracting;
        private bool _syncScrollYPending;
        private bool _hasReachedEnd;

        internal float Speed => _speed;

        internal float ManualPauseDuration => _manualPauseDuration;

        internal float PauseRemaining => _pauseRemaining;

        internal bool IsDragging => _isDragging || _isScrollbarInteracting;

        internal bool IsPausedByManualInput => IsDragging || _pauseRemaining > 0f;

        internal bool HasReachedEnd => _hasReachedEnd;

        internal float MaxScroll => GetMaxScroll();

        internal void Configure(ScrollRect scroll, float speed, float manualPauseSeconds = 1.5f)
        {
            DetachScrollbarRelay();

            _scroll = scroll;
            _speed = Mathf.Max(0f, speed);
            _manualPauseDuration = Mathf.Max(0f, manualPauseSeconds);
            _pauseRemaining = 0f;
            _isDragging = false;
            _isScrollbarInteracting = false;
            _syncScrollYPending = false;
            _lastObservedScrollY = 0f;
            _hasReachedEnd = true;

            if (_scroll == null)
            {
                return;
            }

            _scroll.StopMovement();

            float maxScroll = GetMaxScroll();
            if (_scroll.content != null)
            {
                Vector2 position = _scroll.content.anchoredPosition;
                position.y = 0f;
                _scroll.content.anchoredPosition = position;
            }

            _scroll.verticalNormalizedPosition = 1f;
            _lastObservedScrollY = _scroll.content != null ? _scroll.content.anchoredPosition.y : 0f;
            _hasReachedEnd = maxScroll <= EndEpsilon;

            AttachScrollbarRelay();
        }

        internal void NotifyManualInteraction()
        {
            _pauseRemaining = _manualPauseDuration;
            _syncScrollYPending = true;

            if (_scroll == null || _scroll.content == null)
            {
                return;
            }

            float currentY = _scroll.content.anchoredPosition.y;
            float maxScroll = GetMaxScroll();
            _lastObservedScrollY = currentY;
            _hasReachedEnd = maxScroll <= EndEpsilon || currentY >= maxScroll - EndEpsilon;
        }

        internal void SetScrollbarInteracting(bool interacting)
        {
            _isScrollbarInteracting = interacting;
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
            if (_isDragging || _isScrollbarInteracting || hasInertia)
            {
                _pauseRemaining = _manualPauseDuration;
                _lastObservedScrollY = currentY;
                _syncScrollYPending = false;
                _hasReachedEnd = currentY >= maxScroll - EndEpsilon;
                return;
            }

            if (_syncScrollYPending)
            {
                _lastObservedScrollY = currentY;
                _syncScrollYPending = false;
            }
            else if (Mathf.Abs(currentY - _lastObservedScrollY) > ManualDriftEpsilon)
            {
                _pauseRemaining = _manualPauseDuration;
                _lastObservedScrollY = currentY;
                _hasReachedEnd = currentY >= maxScroll - EndEpsilon;
                return;
            }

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

            if (currentY >= maxScroll - EndEpsilon)
            {
                if (!_hasReachedEnd || Mathf.Abs(currentY - maxScroll) > 0.01f)
                {
                    ApplyScrollY(maxScroll, maxScroll);
                }
                else
                {
                    _lastObservedScrollY = currentY;
                }

                _hasReachedEnd = true;
                return;
            }

            float nextY = Mathf.Min(maxScroll, currentY + _speed * unscaledDeltaTime);
            ApplyScrollY(nextY, maxScroll);
            _hasReachedEnd = nextY >= maxScroll - EndEpsilon;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            _isDragging = true;
            NotifyManualInteraction();
        }

        public void OnDrag(PointerEventData eventData)
        {
            _isDragging = true;
            NotifyManualInteraction();
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            _isDragging = false;
            NotifyManualInteraction();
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

        private void OnDisable()
        {
            _isDragging = false;
            _isScrollbarInteracting = false;
        }

        private void OnDestroy()
        {
            DetachScrollbarRelay();
            _scroll = null;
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

        private void AttachScrollbarRelay()
        {
            if (_scroll == null || _scroll.verticalScrollbar == null)
            {
                return;
            }

            GameObject scrollbarObject = _scroll.verticalScrollbar.gameObject;
            if (!scrollbarObject.TryGetComponent(out _scrollbarRelay))
            {
                _scrollbarRelay = scrollbarObject.AddComponent<NativeMenuScrollInteractionRelay>();
            }

            _scrollbarRelay.Owner = this;
        }

        private void DetachScrollbarRelay()
        {
            if (_scrollbarRelay == null)
            {
                return;
            }

            if (_scrollbarRelay.Owner == this)
            {
                _scrollbarRelay.Owner = null;
            }

            _scrollbarRelay = null;
        }
    }

    internal sealed class NativeMenuScrollInteractionRelay : MonoBehaviour,
        IPointerDownHandler,
        IPointerUpHandler,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler,
        IMoveHandler
    {
        internal NativeMenuAutoScroll Owner
        {
            get; set;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            Owner?.SetScrollbarInteracting(true);
            Owner?.NotifyManualInteraction();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            Owner?.SetScrollbarInteracting(false);
            Owner?.NotifyManualInteraction();
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            Owner?.SetScrollbarInteracting(true);
            Owner?.NotifyManualInteraction();
        }

        public void OnDrag(PointerEventData eventData)
        {
            Owner?.SetScrollbarInteracting(true);
            Owner?.NotifyManualInteraction();
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            Owner?.SetScrollbarInteracting(false);
            Owner?.NotifyManualInteraction();
        }

        public void OnMove(AxisEventData eventData)
        {
            Owner?.NotifyManualInteraction();
        }

        private void OnDisable()
        {
            Owner?.SetScrollbarInteracting(false);
        }

        private void OnDestroy()
        {
            Owner?.SetScrollbarInteracting(false);
            Owner = null;
        }
    }
}
