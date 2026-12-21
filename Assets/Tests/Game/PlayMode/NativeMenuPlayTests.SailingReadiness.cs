// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Script;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingShortPressRestartsAfterReleaseBetweenTicksOrMenu()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            const float tick = 1f / 60;
            const float correction = .058f * 1.96f * .7f;
            float SideSpeed() => (float)Field(sailing, "_sideSpeed");
            try
            {
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                Call(scripts, "ClearScripts");
                sailing.Update(0f);
                var hud = (GameObject)Field(sailing, "_hud");
                var left = hud.GetComponentsInChildren<MiniGamePointer>().Single(pointer => pointer.name == "左舵");
                left.Pressed(Vector2.zero);
                for (int i = 0; i < 7; i++)
                    sailing.Update(tick);
                float held = SideSpeed();
                Assert.That(held, Is.EqualTo(6 * correction + .058f * 1.96f).Within(.00001f));

                left.Released();
                left.Pressed(Vector2.zero);
                sailing.Update(tick);
                Assert.That(SideSpeed() - held, Is.EqualTo(correction).Within(.00001f));

                for (int i = 0; i < 6; i++)
                    sailing.Update(tick);
                float drift = SideSpeed();
                Assert.That(states.TryGoToState(GameState.UI), Is.True);
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                left.Pressed(Vector2.zero);
                sailing.Update(tick);
                Assert.That(SideSpeed() - drift, Is.EqualTo(correction).Within(.00001f));

                left.Released();
                var right = hud.GetComponentsInChildren<MiniGamePointer>().Single(pointer => pointer.name == "右舵");
                foreach (var (callback, value) in new[] { ("OnApplicationPause", true), ("OnApplicationFocus", false) })
                {
                    right.Pressed(Vector2.zero);
                    for (int i = 0; i < 7; i++)
                        sailing.Update(tick);
                    float speed = SideSpeed();
                    Call(Pal3.Instance, callback, value);
                    Call(Pal3.Instance, callback, !value);
                    Assert.That((float)Field(sailing, "_heldTurn"), Is.Zero);
                    right.Pressed(Vector2.zero);
                    sailing.Update(tick);
                    Assert.That(speed - SideSpeed(), Is.EqualTo(correction).Within(.00001f));
                    right.Released();
                }
            }
            finally
            {
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingControlsWaitForReadinessAndHideAgainOnSegmentLoad()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
            try
            {
                // Enter through the production command while already in a cutscene:
                // no new Cutscene notification can hide a newly created HUD.
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                var hud = (GameObject)Field(sailing, "_hud");
                Button full = hud.GetComponentsInChildren<Button>(true).Single(button => button.name == "四挡");
                MiniGamePointer left = hud.GetComponentsInChildren<MiniGamePointer>(true)
                    .Single(pointer => pointer.name == "左舵");
                Assert.That(hud.activeSelf, Is.False);
                Assert.That(Field(sailing, "_ready"), Is.False);
                full.onClick.Invoke();
                left.Pressed(Vector2.zero);
                Assert.That(Field(sailing, "_gear"), Is.Null);
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(2.26f));
                Assert.That(Field(sailing, "_heldTurn"), Is.EqualTo(0f));

                // Complete only this controlled entry's script ownership, then
                // run the real readiness transition without moving the boat.
                Call(scripts, "ClearScripts");
                sailing.Update(0f);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(hud.activeSelf, Is.True);
                full.onClick.Invoke();
                left.Pressed(Vector2.zero);
                Assert.That(Field(sailing, "_gear"), Is.EqualTo(3));
                Assert.That(Field(sailing, "_heldTurn"), Is.EqualTo(-1f));
                Assert.That(states.TryGoToState(GameState.UI), Is.True);
                Assert.That(hud.activeSelf, Is.False);
                full.onClick.Invoke();
                left.Pressed(Vector2.zero);
                Assert.That(Field(sailing, "_heldTurn"), Is.EqualTo(0f));
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(hud.activeSelf, Is.True);

                Call(sailing, "LoadSegment", 1);
                Assert.That(hud.activeSelf, Is.False, "A new segment has its own readiness boundary even when the old state was Gameplay.");
                full.onClick.Invoke();
                left.Pressed(Vector2.zero);
                Assert.That(Field(sailing, "_gear"), Is.Null);
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(2.26f));
                Assert.That(Field(sailing, "_heldTurn"), Is.EqualTo(0f));
            }
            finally
            {
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingGearSeparatesUnshiftedNativeSpeedFromManualGears()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            Keyboard keyboard = Keyboard.current;
            bool addedKeyboard = keyboard == null || keyboard.native;
            if (addedKeyboard)
                keyboard = CreateTestDevice<Keyboard>();
            try
            {
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                Call(scripts, "ClearScripts");
                sailing.Update(0f);

                var hud = (GameObject)Field(sailing, "_hud");
                var route = (TextMeshProUGUI)Field(sailing, "_routeLabel");
                var health = (TextMeshProUGUI)Field(sailing, "_healthLabel");
                var speed = (TextMeshProUGUI)Field(sailing, "_speedLabel");
                var hint = (RectTransform)Field(sailing, "_gearHint");
                Button low = hud.GetComponentsInChildren<Button>(true).Single(button => button.name == "一挡");
                Button medium = hud.GetComponentsInChildren<Button>(true).Single(button => button.name == "二挡");
                Button high = hud.GetComponentsInChildren<Button>(true).Single(button => button.name == "三挡");
                Button full = hud.GetComponentsInChildren<Button>(true).Single(button => button.name == "四挡");

                Assert.That(route.text, Does.Contain("航段 1/5"));
                // Unshifted initial state keeps native 2.26 speed and original-speed label.
                Assert.That(Field(sailing, "_gear"), Is.Null);
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(2.26f));
                Assert.That(speed.text, Does.Contain("原速"));
                Assert.That(hint.gameObject.activeSelf, Is.True);
                Assert.That(sailing.CanOpenMenu, Is.True);

                // Relative Up from unshifted 2.26 must not reverse-slowdown to gear 2 (1.26).
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.UpArrow));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(Field(sailing, "_gear"), Is.Null);
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(2.26f));
                Assert.That(speed.text, Does.Contain("原速"));

                // Relative Down from unshifted 2.26 selects top manual gear 3 (1.6).
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.DownArrow));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(Field(sailing, "_gear"), Is.EqualTo(3));
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(1.6f));
                Assert.That(speed.text, Does.Contain("四挡"));

                // Reloading a segment resets back to unshifted 2.26, and clicking "二挡" directly applies 0.68.
                Call(sailing, "LoadSegment", 1);
                Call(scripts, "ClearScripts");
                sailing.Update(0f);
                Assert.That(Field(sailing, "_gear"), Is.Null);
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(2.26f));
                Assert.That(speed.text, Does.Contain("原速"));

                Assert.That(route.text, Does.Contain("航段 2/5"));
                medium.onClick.Invoke();
                sailing.Update(0f);
                Assert.That(Field(sailing, "_gear"), Is.EqualTo(1));
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(0.68f));
                Assert.That(speed.text, Is.EqualTo("二挡"));
                Assert.That(hint.gameObject.activeSelf, Is.False);

                low.onClick.Invoke();
                sailing.Update(0f);
                Assert.That(Field(sailing, "_gear"), Is.EqualTo(0));
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(0.28f));

                high.onClick.Invoke();
                sailing.Update(0f);
                Assert.That(Field(sailing, "_gear"), Is.EqualTo(2));
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(1.26f));

                full.onClick.Invoke();
                sailing.Update(0f);
                Assert.That(Field(sailing, "_gear"), Is.EqualTo(3));
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(1.6f));

                // Steer into the riverbank. Damage must update the HUD even without another gear change.
                var left = hud.GetComponentsInChildren<MiniGamePointer>().Single(pointer => pointer.name == "左舵");
                left.Pressed(Vector2.zero);
                for (int i = 0; i < 600 && sailing.ShipHealth == 1000; i++)
                    sailing.Update(1f / 60f);
                left.Released();
                Assert.That(sailing.ShipHealth, Is.LessThan(1000));
                Assert.That(health.text, Does.Contain($"船体 {sailing.ShipHealth}/1000"));
                Assert.That(speed.text, Does.Contain("四挡"));
            }
            finally
            {
                if (addedKeyboard && keyboard != null)
                    InputSystem.RemoveDevice(keyboard);
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                states.TryGoToState(GameState.Gameplay);
            }
        }
    }
}
#endif
