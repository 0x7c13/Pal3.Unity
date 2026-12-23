// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Dev;
    using NUnit.Framework;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator CreditsFinishAfterTheLastLineLeavesTheFrame()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen && View().Title == "标题", "title menu ready");
            Call(menu, "ShowNativeCredits");
            yield return null;
            var scroll = View().Scrolls.Single(candidate => candidate.name == "Credits");
            var roll = scroll.GetComponent<NativeMenuAutoScroll>();

            // The original starts at y=518 and ends when y+1024 reaches 36.
            roll.Advance(65f);
            Assert.That(View().Title, Is.EqualTo("制作群"));
            Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(65f * 22.68f).Within(5f));
            roll.Advance(2f);
            yield return null;
            Assert.That(View().Title, Is.EqualTo("标题"));
            Assert.That(roll == null, Is.True);
            Assert.That(ButtonFor("制作群").interactable, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CreditsResumeAfterDeviceRemoval()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen && View().Title == "标题", "title menu ready");
            Call(menu, "ShowNativeCredits");
            yield return null;
            var scroll = View().Scrolls.Single(candidate => candidate.name == "Credits");
            var autoScroll = scroll.GetComponent<NativeMenuAutoScroll>();
            foreach (bool thumb in new[] { false, true })
            {
                var touch = CreateTestDevice<Touchscreen>();
                Vector2 start = ScreenCenter(thumb ? scroll.verticalScrollbar.handleRect : scroll.viewport);
                SendContact(touch, 1, start, UnityEngine.InputSystem.TouchPhase.Began);
                yield return null;
                if (!thumb)
                {
                    SendContact(touch, 1, start + Vector2.up * 40, UnityEngine.InputSystem.TouchPhase.Moved);
                    yield return null;
                }
                Assert.That(autoScroll.IsDragging, Is.True);
                InputSystem.RemoveDevice(touch);
                yield return null;
                Assert.That(autoScroll.IsDragging, Is.False);
                float before = scroll.content.anchoredPosition.y;
                autoScroll.Advance(3f);
                Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(before));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator CreditsAutoScrollsWithUnscaledTimeSupportsManualControlClampsAtEndAndCleansUp()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            float previousTimeScale = Time.timeScale;
            Action restoreSize = SetRenderSize(new Vector2Int(800, 600));
            Keyboard keyboard = Keyboard.current;
            Gamepad pad = Gamepad.current;

            try
            {
                yield return WaitForRenderSize(new Vector2Int(800, 600));
                if (keyboard == null || keyboard.native)
                {
                    keyboard = CreateTestDevice<Keyboard>();
                }

                if (pad == null || pad.native)
                {
                    pad = CreateTestDevice<Gamepad>();
                }

                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                yield return Wait(() => menu.IsOpen && View().Title == "标题", "title menu ready");

                yield return Activate(ButtonFor("制作群"), "pad");
                Assert.That(View().Title, Is.EqualTo("制作群"));

                ScrollRect scroll = View().Scrolls.Single(candidate => candidate.name == "Credits");
                var scrollbar = scroll.verticalScrollbar;
                NativeMenuAutoScroll autoScroll = scroll.GetComponent<NativeMenuAutoScroll>();
                Assert.That(autoScroll, Is.Not.Null);
                Assert.That(autoScroll.Speed, Is.EqualTo(MainMenu.NativeCreditsScrollSpeed).Within(0.01f));
                Assert.That(autoScroll.HasReachedEnd, Is.False);
                Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height + 100f));
                Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(0f).Within(5f));
                Assert.That(scroll.verticalNormalizedPosition, Is.GreaterThan(0.95f));

                Image creditsImage = scroll.content.GetComponentsInChildren<Image>()
                    .Single(image => image.sprite != null && image.name == "zzq");
                Assert.That(creditsImage.rectTransform.rect.size, Is.EqualTo(new Vector2(366, 1024)));
                Assert.That(scroll.viewport.rect.height, Is.EqualTo(482));
                Assert.That(View().Content.GetComponent<NativeMenuTitleClouds>(), Is.Not.Null);

                Time.timeScale = 0f;
                float startY = scroll.content.anchoredPosition.y;
                float startRealtime = Time.realtimeSinceStartup;
                int waitedFrames = 0;
                while (waitedFrames < 8 || Time.realtimeSinceStartup - startRealtime < 0.8f)
                {
                    waitedFrames++;
                    yield return null;
                }

                float afterAutoY = scroll.content.anchoredPosition.y;
                Assert.That(afterAutoY, Is.GreaterThan(startY + 5f),
                    "Credits must auto-scroll upward using unscaled time even when Time.timeScale is 0.");
                Assert.That(scroll.verticalNormalizedPosition, Is.LessThan(0.99f));

                autoScroll.Advance(4f);
                yield return null;
                float midScrollY = scroll.content.anchoredPosition.y;
                Assert.That(midScrollY, Is.GreaterThan(afterAutoY + 60f));
                Assert.That(midScrollY, Is.LessThan(autoScroll.MaxScroll));
                Color32[] scrollingFrame = CapturePixels(View(), "Credits-scrolling");
                Assert.That(scrollingFrame.Distinct().Count(), Is.GreaterThan(16),
                    "Credits scrolling capture must contain real rendered artwork.");

                // 1. Mouse wheel scroll pauses auto-scroll without fighting or snapping back.
                float beforeWheelY = scroll.content.anchoredPosition.y;
                ExecuteEvents.Execute(
                    scroll.gameObject,
                    new PointerEventData(EventSystem.current) { scrollDelta = new Vector2(0f, 2f) },
                    ExecuteEvents.scrollHandler);
                yield return null;
                float afterWheelY = scroll.content.anchoredPosition.y;
                Assert.That(afterWheelY, Is.LessThan(beforeWheelY - 10f),
                    "Mouse wheel up must move credits back toward the top.");
                Assert.That(autoScroll.IsPausedByManualInput, Is.True);
                for (int frame = 0; frame < 4; frame++)
                {
                    yield return null;
                }

                Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(afterWheelY).Within(0.5f),
                    "Auto-scroll must not fight or pull back after mouse wheel input.");

                // 2. Viewport drag pauses auto-scroll while held and after release.
                Canvas canvas = View().Viewport.GetComponentInParent<Canvas>();
                Camera uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                    ? canvas.worldCamera
                    : null;
                Vector2 dragStart = RectTransformUtility.WorldToScreenPoint(
                    uiCamera,
                    scroll.viewport.TransformPoint(scroll.viewport.rect.center));
                var dragEvent = new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                    position = dragStart,
                };
                ExecuteEvents.Execute(scroll.gameObject, dragEvent, ExecuteEvents.initializePotentialDrag);
                ExecuteEvents.Execute(scroll.gameObject, dragEvent, ExecuteEvents.beginDragHandler);
                dragEvent.position = dragStart + new Vector2(0f, 80f);
                dragEvent.delta = new Vector2(0f, 80f);
                ExecuteEvents.Execute(scroll.gameObject, dragEvent, ExecuteEvents.dragHandler);
                Assert.That(autoScroll.IsDragging, Is.True);
                float draggedY = scroll.content.anchoredPosition.y;
                Assert.That(draggedY, Is.GreaterThan(afterWheelY + 20f));
                for (int frame = 0; frame < 3; frame++)
                {
                    yield return null;
                }

                Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(draggedY).Within(0.5f),
                    "Auto-scroll must stay yielded while pointer drag is held.");
                ExecuteEvents.Execute(scroll.gameObject, dragEvent, ExecuteEvents.endDragHandler);
                scroll.StopMovement();
                yield return null;
                float releasedY = scroll.content.anchoredPosition.y;
                Assert.That(autoScroll.IsDragging, Is.False);
                Assert.That(autoScroll.IsPausedByManualInput, Is.True);
                for (int frame = 0; frame < 3; frame++)
                {
                    yield return null;
                }

                Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(releasedY).Within(0.5f));

                // 3. Keyboard PageDown / PageUp remain functional and pause auto-scroll.
                float beforePageDownY = scroll.content.anchoredPosition.y;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.PageDown));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                float afterPageDownY = scroll.content.anchoredPosition.y;
                Assert.That(afterPageDownY, Is.GreaterThan(beforePageDownY + 50f));
                Assert.That(autoScroll.IsPausedByManualInput, Is.True);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.PageUp));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                float afterPageUpY = scroll.content.anchoredPosition.y;
                Assert.That(afterPageUpY, Is.LessThan(afterPageDownY - 50f));
                Assert.That(autoScroll.IsPausedByManualInput, Is.True);

                // 4. Gamepad right stick remains functional and pauses auto-scroll.
                float beforeStickY = scroll.content.anchoredPosition.y;
                InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = Vector2.down });
                float stickRealtime = Time.realtimeSinceStartup;
                int stickFrames = 0;
                while (stickFrames < 4 || Time.realtimeSinceStartup - stickRealtime < 0.15f)
                {
                    stickFrames++;
                    yield return null;
                }

                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                float afterStickY = scroll.content.anchoredPosition.y;
                Assert.That(afterStickY, Is.GreaterThan(beforeStickY + 5f));
                Assert.That(autoScroll.IsPausedByManualInput, Is.True);

                // 5. End boundary clamps cleanly with full tail visible and no overshoot.
                autoScroll.Advance(120f);
                yield return null;
                float endY = scroll.content.anchoredPosition.y;
                Assert.That(endY, Is.EqualTo(autoScroll.MaxScroll).Within(0.5f));
                Assert.That(scroll.verticalNormalizedPosition, Is.EqualTo(0f).Within(0.01f));
                Assert.That(autoScroll.HasReachedEnd, Is.True);

                float imageTopInContent = -creditsImage.rectTransform.anchoredPosition.y;
                float imageBottomInContent = imageTopInContent + creditsImage.rectTransform.rect.height;
                float visibleBottomInContent = endY + scroll.viewport.rect.height;
                Assert.That(imageBottomInContent, Is.LessThanOrEqualTo(visibleBottomInContent + 0.5f),
                    "The complete tail of zzq.tga must remain visible inside the viewport at the end.");

                for (int frame = 0; frame < 5; frame++)
                {
                    yield return null;
                }

                Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(autoScroll.MaxScroll).Within(0.5f),
                    "Auto-scroll must clamp at the end without overshooting.");

                // 6. Returning to title destroys old components; reopening resets cleanly to top.
                yield return Activate(ButtonFor("返回"), "mouse");
                yield return null;
                Assert.That(View().Title, Is.EqualTo("标题"));
                Assert.That(autoScroll == null, Is.True);
                Assert.That(scroll == null, Is.True);
                Assert.That(scrollbar == null, Is.True);
                Assert.That(Object.FindObjectsByType<NativeMenuAutoScroll>(
                    FindObjectsInactive.Include), Is.Empty);

                yield return Activate(ButtonFor("制作群"), "pad");
                Assert.That(View().Title, Is.EqualTo("制作群"));
                ScrollRect reopenedScroll = View().Scrolls.Single(candidate => candidate.name == "Credits");
                NativeMenuAutoScroll reopenedAutoScroll = reopenedScroll.GetComponent<NativeMenuAutoScroll>();
                Assert.That(reopenedAutoScroll, Is.Not.Null);
                Assert.That(reopenedAutoScroll.HasReachedEnd, Is.False);
                Assert.That(reopenedScroll.content.anchoredPosition.y, Is.LessThan(15f),
                    "Reopening credits must reset to the top start position.");

                float reopenStartY = reopenedScroll.content.anchoredPosition.y;
                float reopenRealtime = Time.realtimeSinceStartup;
                int reopenFrames = 0;
                while (reopenFrames < 6 || Time.realtimeSinceStartup - reopenRealtime < 0.5f)
                {
                    reopenFrames++;
                    yield return null;
                }

                Assert.That(reopenedScroll.content.anchoredPosition.y, Is.GreaterThan(reopenStartY + 3f),
                    "Reopened credits must resume auto-scrolling from the top.");

                // 7. Hiding the menu destroys active credits scroll components with zero leaks.
                menu.HideMenu();
                yield return null;
                Assert.That(View().IsVisible, Is.False);
                Assert.That(reopenedAutoScroll == null, Is.True);
                Assert.That(Object.FindObjectsByType<NativeMenuAutoScroll>(
                    FindObjectsInactive.Include), Is.Empty);
            }
            finally
            {
                Time.timeScale = previousTimeScale;
                if (keyboard != null && keyboard.added)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                }

                if (pad != null && pad.added)
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                }

                menu.HideMenu();
                restoreSize();
            }
        }
    }
}
#endif
