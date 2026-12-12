// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using NUnit.Framework;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;

    public sealed class MobileRenderingTests
    {
        [Test]
        public void RenderScaleDragPreviewsThenCommitsOnceAndCancelsOnDisable()
        {
            var root = new GameObject("Scale", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            var eventRoot = new GameObject("Scale events");
            eventRoot.SetActive(false);
            var events = eventRoot.AddComponent<EventSystem>();
            events.enabled = false;
            eventRoot.SetActive(true);
            try
            {
                using var view = new NativeMenuView(null, null, events, root.GetComponent<CanvasGroup>());
                view.Begin("Graphics", null);
                float preview = 0;
                int changes = 0;
                var slider = view.Slider("Scale", new Rect(240, 260, 180, 30), .5f, _ => changes++, preview: v => preview = v);
                view.Complete();
                var pointer = new PointerEventData(events) { pointerId = 3 };
                slider.OnPointerDown(pointer);
                slider.value = .6f;
                slider.value = .7f;
                slider.OnPointerUp(new PointerEventData(events) { pointerId = 4 });
                Assert.That(preview, Is.EqualTo(.7f));
                Assert.That(changes, Is.Zero);
                slider.OnPointerUp(pointer);
                Assert.That(changes, Is.EqualTo(1));
                slider.value = .8f;
                Assert.That(changes, Is.EqualTo(2), "Non-pointer changes remain immediate.");
                slider.OnPointerDown(pointer);
                slider.value = .9f;
                slider.gameObject.SetActive(false);
                slider.OnPointerUp(pointer);
                Assert.That(changes, Is.EqualTo(2));
                Assert.That(slider.value, Is.EqualTo(.8f));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(eventRoot);
            }
        }
    }
}
