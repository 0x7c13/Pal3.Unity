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

            internal NativeMenuScrollInteractionRelay Relay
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
                Relay = Scroll.verticalScrollbar.GetComponent<NativeMenuScrollInteractionRelay>();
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

            harness.AutoScroll.OnBeginDrag(pointer);
            harness.Scroll.content.anchoredPosition = new Vector2(0f, 60f);
            harness.AutoScroll.Advance(5f);
            Assert.That(harness.AutoScroll.IsDragging, Is.True);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(60f).Within(0.1f));

            harness.AutoScroll.OnEndDrag(pointer);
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

            Assert.That(harness.Relay, Is.Not.Null);
            float beforeScrollbarHold = harness.Scroll.content.anchoredPosition.y;
            harness.Relay.OnPointerDown(pointer);
            harness.AutoScroll.Advance(5f);
            Assert.That(harness.AutoScroll.IsDragging, Is.True);
            Assert.That(harness.Scroll.content.anchoredPosition.y, Is.EqualTo(beforeScrollbarHold).Within(0.1f));

            harness.Relay.OnPointerUp(pointer);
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
        public void HideAndClearDestroyAutoScrollAndRelayWithoutLingeringReferences()
        {
            using var harness = new AutoScrollHarness();
            NativeMenuAutoScroll autoScroll = harness.AutoScroll;
            NativeMenuScrollInteractionRelay relay = harness.Relay;
            Assert.That(autoScroll, Is.Not.Null);
            Assert.That(relay, Is.Not.Null);

            harness.View.Hide();

            Assert.That(autoScroll == null, Is.True);
            Assert.That(relay == null, Is.True);
        }
    }
}
