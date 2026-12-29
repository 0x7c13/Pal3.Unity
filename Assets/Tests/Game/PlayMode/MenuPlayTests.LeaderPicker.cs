// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using UI;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using TouchPhase = UnityEngine.InputSystem.TouchPhase;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator CanceledFieldPortraitDoesNotOpenMenu()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                var controls = Get<UI.TouchControlUIManager>();
                controls.Update();
                var portrait = ((UI.FieldControlView)Field(controls, "_view")).MenuButton;
                Canvas.ForceUpdateCanvases();
                int holds = 0;
                void CountHold() => holds++;
                portrait.Held += CountHold;
                try
                {
                    yield return MoveTouchAndReturn(touch, portrait.Bounds.center, 18, holdSeconds: .6f);
                    Assert.That(holds, Is.Zero);
                    Assert.That(menu.IsOpen, Is.False, "A swipe within the portrait is not a menu tap.");
                }
                finally
                {
                    portrait.Held -= CountHold;
                }
                yield return CancelMenuTap(touch, portrait.Bounds.center);
                Assert.That(menu.IsOpen, Is.False);
                yield return ActivatePoint(portrait.Bounds.center, "touch");
                Assert.That(menu.IsOpen, Is.True);
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CancelingTheRightHalfTapDoesNotRequestAnInteraction()
        {
            yield return BootAndEnter();
            var touch = CreateTestDevice<Touchscreen>();
            var area = ((UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view")).InteractionArea;
            int requests = 0;
            void Count() => requests++;
            area.Clicked += Count;
            try
            {
                yield return CancelMenuTap(touch, new Vector2(Screen.width * .2f, Screen.height * .4f));
                Vector2 point = new(Screen.width * .75f, Screen.height * .4f);
                Assert.That(area.isActiveAndEnabled, Is.True);
                yield return CancelMenuTap(touch, point);
                Assert.That(requests, Is.Zero);
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 18, phase = TouchPhase.Began, position = point });
                yield return null;
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 18, phase = TouchPhase.Ended, position = point });
                yield return null;
                Assert.That(requests, Is.EqualTo(1));
            }
            finally
            {
                area.Clicked -= Count;
            }
        }
    }
}
