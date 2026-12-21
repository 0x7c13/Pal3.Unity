// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Linq;
    using NUnit.Framework;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed class NativeMenuAutoScrollTests
    {
        private sealed class AutoScrollHarness : IDisposable
        {
            private readonly EventSystem _previousEvents;
            private readonly GameObject _previousSelection;
            private readonly GameObject _root;
            private readonly GameObject _eventRoot;

            internal CanvasGroup Parent => _root.GetComponent<CanvasGroup>();

            internal NativeMenuView View
            {
                get;
            }

            internal EventSystem Events
            {
                get;
            }

            internal ScrollRect Scroll
            {
                get;
            }

            internal NativeMenuAutoScroll AutoScroll
            {
                get;
            }

            internal AutoScrollHarness(float contentHeight = 900f, float speed = 22.68f, float pauseSeconds = 1.5f)
            {
                _previousEvents = EventSystem.current;
                _previousSelection = _previousEvents?.currentSelectedGameObject;
                _root = new GameObject("AutoScroll test root", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
                _eventRoot = new GameObject("AutoScroll test events");
                _eventRoot.SetActive(false);
                Events = _eventRoot.AddComponent<EventSystem>();
                Events.enabled = false;
                _eventRoot.SetActive(true);

                View = new NativeMenuView(null, null, Events, _root.GetComponent<CanvasGroup>());
                View.Begin("制作群", null);
                Scroll = View.Scroll("Credits", new Rect(236f, 162f, 328f, 300f), contentHeight, focusScrollbar: true);
                AutoScroll = Scroll.gameObject.AddComponent<NativeMenuAutoScroll>();
                AutoScroll.Configure(Scroll, speed, pauseSeconds);
                View.Complete();
            }

            public void Dispose()
            {
                View?.Dispose();
                if (_root != null)
                {
                    Object.DestroyImmediate(_root);
                }

                if (_eventRoot != null)
                {
                    Object.DestroyImmediate(_eventRoot);
                }

                Assert.That(EventSystem.current, Is.SameAs(_previousEvents));
                Assert.That(_previousEvents?.currentSelectedGameObject, Is.SameAs(_previousSelection));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AutoFinishWaitsForContentAndViewport(bool missingContent)
        {
            using var harness = new AutoScrollHarness();
            var scroll = harness.Scroll;
            var content = scroll.content;
            var viewport = scroll.viewport;
            if (missingContent)
            {
                scroll.content = null;
            }
            else
            {
                scroll.viewport = null;
            }

            bool finished = false;
            var roll = harness.AutoScroll;
            roll.Configure(scroll, 20f, onFinished: () => finished = true);
            roll.Advance(60f);
            roll.NotifyManualInteraction();
            Assert.That(finished, Is.False);

            scroll.content = content;
            scroll.viewport = viewport;
            roll.Configure(scroll, 20f, onFinished: () => finished = true);
            roll.NotifyManualInteraction();
            Assert.That(roll.MaxScroll, Is.EqualTo(300f).Within(0.1f));
            roll.Configure(scroll, 20f, onFinished: () => finished = true);
            roll.Configure(scroll, 20f, onFinished: () => finished = true);
            Assert.That(roll.MaxScroll, Is.EqualTo(600f).Within(0.1f));
            roll.Advance(31f);
            Assert.That(finished, Is.True);
        }

        [Test]
        public void StartsAtTopAdvancesUpwardAndClampsCleanlyAtEnd()
        {
            using var harness = new AutoScrollHarness(contentHeight: 900f, speed: 22.68f, pauseSeconds: 1.5f);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(0f).Within(0.01f));
            Assert.That(harness.Scroll.verticalNormalizedPosition, Is.EqualTo(1f).Within(0.001f));
            Assert.That(harness.AutoScroll.MaxScroll, Is.EqualTo(600f).Within(0.1f));
            Assert.That(harness.AutoScroll.HasReachedEnd, Is.False);

            harness.AutoScroll.Advance(2f);
            float expected = 45.36f;
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(expected).Within(0.1f));
            Assert.That(harness.Scroll.verticalNormalizedPosition, Is.EqualTo(1f - expected / 600f).Within(0.002f));
            Assert.That(harness.AutoScroll.HasReachedEnd, Is.False);

            harness.AutoScroll.Advance(60f);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(600f).Within(0.1f));
            Assert.That(harness.Scroll.verticalNormalizedPosition, Is.EqualTo(0f).Within(0.002f));
            Assert.That(harness.AutoScroll.HasReachedEnd, Is.True);

            harness.AutoScroll.Advance(10f);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(600f).Within(0.1f));
            Assert.That(harness.Scroll.verticalNormalizedPosition, Is.EqualTo(0f).Within(0.002f));
            Assert.That(harness.AutoScroll.HasReachedEnd, Is.True);
        }

        [Test]
        public void ABlankPressWithAnAncestorClickHandlerRetiresThePreviousArrow()
        {
            using var harness = new AutoScrollHarness();
            var arrow = harness.Scroll.GetComponentsInChildren<Button>().Single(b => b.name == "ScrollDown");
            var first = new PointerEventData(harness.Events) { pointerId = 1, pointerClick = arrow.gameObject };
            arrow.OnPointerDown(first);
            Assert.That(harness.View.Highlights.Presses.OwnsPress(arrow, first), Is.True);

            // The input module falls back to the ancestor click handler on an empty viewport.
            GameObject viewport = harness.Scroll.viewport.gameObject;
            var second = new PointerEventData(harness.Events)
            {
                pointerId = 2,
                pointerPress = ExecuteEvents.GetEventHandler<IPointerClickHandler>(viewport),
            };
            Assert.That(second.pointerPress, Is.Not.Null);
            harness.Scroll.OnInitializePotentialDrag(second);
            arrow.OnPointerUp(first);
            Assert.That(first.pointerClick, Is.Null);
        }

        [Test]
        public void PendingBlankDragCannotCancelANewerArrowPress()
        {
            using var harness = new AutoScrollHarness();
            var first = new PointerEventData(harness.Events) { pointerId = 1 };
            var second = new PointerEventData(harness.Events) { pointerId = 2 };
            var arrow = harness.Scroll.GetComponentsInChildren<Button>().Single(b => b.name == "ScrollDown");
            harness.Scroll.OnInitializePotentialDrag(first);
            arrow.OnPointerDown(second);
            harness.Scroll.OnBeginDrag(first);
            harness.Scroll.OnEndDrag(first);
            Assert.That(harness.View.Highlights.Presses.OwnsPress(arrow, second), Is.True);
            arrow.OnPointerUp(second);
        }

        [Test]
        public void DisabledParentRejectsWheelAndCannotStartADragThatSurvivesReactivation()
        {
            using var harness = new AutoScrollHarness();
            var scroll = harness.Scroll;
            var pointer = new PointerEventData(harness.Events)
            {
                pointerId = 1,
                pointerDrag = scroll.gameObject,
                scrollDelta = Vector2.down,
            };
            harness.Parent.interactable = false;
            float before = scroll.content.anchoredPosition.y;
            scroll.OnScroll(pointer);
            scroll.OnInitializePotentialDrag(pointer);
            Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(before));
            Assert.That(pointer.pointerDrag, Is.Null);
            harness.Parent.interactable = true;
            scroll.OnScroll(pointer);
            Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(before));
        }

        [Test]
        public void ManualDragInertiaWheelScrollbarArrowsAndExternalMovePauseWithoutFightingThenResume()
        {
            using var harness = new AutoScrollHarness(contentHeight: 900f, speed: 22.68f, pauseSeconds: 1.5f);
            harness.AutoScroll.Advance(5f);
            float startedY = harness.Scroll.content.anchoredPosition.y;
            Assert.That(startedY, Is.GreaterThan(100f));

            var pointer = new PointerEventData(harness.Events)
            {
                button = PointerEventData.InputButton.Left,
            };

            harness.Scroll.OnInitializePotentialDrag(pointer);
            harness.Scroll.OnBeginDrag(pointer);
            harness.Scroll.content.anchoredPosition = new Vector2(0f, 60f);
            harness.AutoScroll.Advance(5f);
            Assert.That(harness.AutoScroll.IsDragging, Is.True);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(60f).Within(0.1f));

            harness.Scroll.OnEndDrag(pointer);
            Assert.That(harness.AutoScroll.IsDragging, Is.False);
            Assert.That(harness.AutoScroll.IsPausedByManualInput, Is.True);

            harness.Scroll.velocity = new Vector2(0f, -150f);
            harness.AutoScroll.Advance(2f);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(60f).Within(0.1f));
            Assert.That(harness.Scroll.velocity.y, Is.EqualTo(-150f).Within(0.1f));

            harness.Scroll.StopMovement();
            harness.Scroll.content.anchoredPosition = new Vector2(0f, 40f);
            harness.AutoScroll.OnScroll(pointer);
            harness.AutoScroll.Advance(1f);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(40f).Within(0.1f));
            Assert.That(harness.AutoScroll.IsPausedByManualInput, Is.True);

            harness.AutoScroll.Advance(1f);
            Assert.That(harness.AutoScroll.IsPausedByManualInput, Is.False);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(40f + 0.5f * 22.68f).Within(0.2f));

            var bar = harness.Scroll.verticalScrollbar;
            Assert.That(bar, Is.Not.Null);
            pointer.position = RectTransformUtility.WorldToScreenPoint(null, bar.handleRect.TransformPoint(bar.handleRect.rect.center));
            pointer.pointerPressRaycast = new RaycastResult { screenPosition = pointer.position };
            float beforeScrollbarHold = harness.Scroll.content.anchoredPosition.y;
            bar.OnPointerDown(pointer);
            harness.AutoScroll.Advance(5f);
            Assert.That(harness.AutoScroll.IsDragging, Is.True);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(beforeScrollbarHold).Within(0.1f));

            bar.OnPointerUp(pointer);
            harness.AutoScroll.Advance(0.5f);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(beforeScrollbarHold).Within(0.1f));

            Button scrollDown = harness.Scroll.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "ScrollDown");
            scrollDown.onClick.Invoke();
            float afterArrowY = harness.Scroll.content.anchoredPosition.y;
            Assert.That(afterArrowY, Is.GreaterThan(beforeScrollbarHold + 30f));
            Assert.That(harness.AutoScroll.IsPausedByManualInput, Is.True);
            harness.AutoScroll.Advance(0.5f);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(afterArrowY).Within(0.1f));

            harness.AutoScroll.Advance(2f);
            harness.Scroll.content.anchoredPosition = new Vector2(0f, 15f);
            harness.AutoScroll.Advance(0.5f);
            Assert.That(harness.AutoScroll.IsPausedByManualInput, Is.True);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(15f).Within(0.1f));
        }

        [Test]
        public void HideAndClearDestroyAutoScrollAndScrollbarWithoutLingeringReferences()
        {
            using var harness = new AutoScrollHarness();
            NativeMenuAutoScroll autoScroll = harness.AutoScroll;
            var scrollbar = harness.Scroll.verticalScrollbar;
            Assert.That(autoScroll, Is.Not.Null);
            Assert.That(scrollbar, Is.Not.Null);

            harness.View.Hide();

            Assert.That(autoScroll == null, Is.True);
            Assert.That(scrollbar == null, Is.True);
        }
    }
}
