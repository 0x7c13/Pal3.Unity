// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Data;
    using Dev;
    using NUnit.Framework;
    using Settings;
    using State;
    using TMPro;
    using UI;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator TitleMouseHoverRetiresKeyboardSelection()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            int[] devices = InputSystem.devices.Select(device => device.deviceId).ToArray();
            try
            {
                menu.ShowMenu();
                Call(menu, "ShowNativeTitle");
                yield return null;
                Button first = ButtonFor("新的故事");
#if PAL3
                Button other = ButtonFor("把臂同游");
#elif PAL3A
                Button other = ButtonFor("游戏信息");
#endif
                var mouse = InputSystem.AddDevice<Mouse>();
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(-100, -100) });
                yield return null;
                // Change the actual active device too: a synthetic notification alone
                // leaves InputManager on this mouse and suppresses its next device-change event.
                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(Key.DownArrow));
                yield return null;
                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
                yield return null;
                View().Execute(new ActiveInputDeviceChangedNotification(Keyboard.current));
                EventSystem.current.SetSelectedGameObject(first.gameObject);
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(first.gameObject));
                Vector2 HoverPoint(Button target)
                {
                    var targetRect = (RectTransform)target.transform;
                    foreach (float x in new[] { .2f, .4f, .6f, .8f })
                        foreach (float y in new[] { .2f, .4f, .6f, .8f })
                        {
                            Vector2 candidate = RectTransformUtility.WorldToScreenPoint(null, targetRect.TransformPoint(
                                targetRect.rect.min + Vector2.Scale(targetRect.rect.size, new Vector2(x, y))));
                            var hits = new System.Collections.Generic.List<RaycastResult>();
                            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = candidate }, hits);
                            if (hits.Count > 0 && hits[0].gameObject == target.gameObject)
                                return candidate;
                        }
                    throw new InvalidOperationException("No hoverable point for " + target.name);
                }
                InputSystem.QueueStateEvent(mouse, new MouseState { position = HoverPoint(first) });
                yield return null;
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(first.gameObject),
                    "Moving onto the same selected control must preserve its preview owner.");
                Vector2 point = HoverPoint(other);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null);
                Image image = first.GetComponent<Image>();
                Assert.That(image.overrideSprite, Is.SameAs(image.sprite), "Previous keyboard-selected artwork must return to normal.");
                View().Execute(new ActiveInputDeviceChangedNotification(Keyboard.current));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(other.gameObject));
                View().HandleMouseHover(first.GetComponent<NativeMenuControl>(), new PointerEventData(EventSystem.current)
                {
                    pointerId = -1,
                    delta = Vector2.one,
                });
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(other.gameObject),
                    "A queued mouse move must preserve focus after a newer keyboard action.");
                Capture(View(), "Ui06-title-mouse-priority");
            }
            finally
            {
                menu.HideMenu();
                foreach (InputDevice device in InputSystem.devices.ToArray())
                    if (!device.native && !devices.Contains(device.deviceId))
                        InputSystem.RemoveDevice(device);
            }
        }
    }
}
