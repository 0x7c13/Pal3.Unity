// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using Core.Command.SceCommands;
    using GameSystems.Battle;
    using Input;
    using NUnit.Framework;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using BattleModel = global::Pal3.Battle;
    using RecordingGamepad = GamepadFeedbackTests.RecordingGamepad;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator FeedbackFollowsBoundActionsAcrossDevicesAndDisconnect()
        {
            yield return BootAndEnter();
            var input = Get<InputManager>();
            var feedback = (GamepadFeedback)Field(Pal3.Instance, "_gamepadFeedback");
            InputSystem.RegisterLayout<RecordingGamepad>();
            var active = InputSystem.AddDevice<RecordingGamepad>();
            var idle = InputSystem.AddDevice<RecordingGamepad>();
            try
            {
                InputSystem.Update();
                InputSystem.QueueStateEvent(active, new GamepadState { leftStick = Vector2.right });
                InputSystem.Update();
                InputSystem.QueueStateEvent(active, new GamepadState());
                InputSystem.QueueStateEvent(idle, new GamepadState().WithButton(GamepadButton.North));
                InputSystem.Update();
                InputSystem.QueueStateEvent(idle, new GamepadState());
                InputSystem.QueueStateEvent(active, new GamepadState { leftStick = Vector2.left });
                InputSystem.Update();
                Assert.That(input.GetLastActiveInputDevice(), Is.SameAs(active));
                feedback.Update(true, 1);
                feedback.Hit(false);
                Assert.That(active.Motors.magnitude, Is.Positive);
                Assert.That(idle.Motors, Is.EqualTo(Vector2.zero));

                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(Key.F11));
                InputSystem.Update();
                InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
                InputSystem.QueueStateEvent(active, new GamepadState { leftStick = Vector2.right });
                InputSystem.Update();
                feedback.Update(true, 2);
                feedback.Hit(false);
                Assert.That(active.Motors.magnitude, Is.Positive);

                input.RecordActiveDevice(idle);
                Assert.That(active.Motors, Is.EqualTo(Vector2.zero));
                feedback.Hit(true);
                Assert.That(idle.Motors.magnitude, Is.Positive);
                InputSystem.RemoveDevice(idle);
                Assert.That(input.GetLastActiveInputDevice(), Is.Null);
                Assert.That(idle.Motors, Is.EqualTo(Vector2.zero));
                feedback.Hit(true);
                Assert.That(active.Motors, Is.EqualTo(Vector2.zero));
            }
            finally
            {
                InputSystem.RemoveDevice(active);
                if (idle.added)
                {
                    InputSystem.RemoveDevice(idle);
                }
                InputSystem.RemoveLayout(nameof(RecordingGamepad));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator GamepadFeedbackFollowsStoryShakeAndConsumesBattleHitsOnce()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var manager = Get<BattleManager>();
            var coordinator = Get<BattleCoordinator>();
            var states = Get<GameStateManager>();
            var feedback = (GamepadFeedback)Field(Pal3.Instance, "_gamepadFeedback");
            bool previousBattles = settings.IsTurnBasedCombatEnabled;
            bool previousVibration = settings.GamepadVibration;
            InputSystem.RegisterLayout<RecordingGamepad>();
            RecordingGamepad pad = null;
            try
            {
                pad = InputSystem.AddDevice<RecordingGamepad>();
                settings.GamepadVibration = true;
                Get<InputManager>().RecordActiveDevice(pad);
                feedback.Update(true, 1);
                Pal3.Instance.Execute(new CameraShakeEffectCommand(.1f, 1f));
                Assert.That(pad.Motors.magnitude, Is.Positive);
                settings.GamepadVibration = false;
                Assert.That(pad.Motors, Is.EqualTo(Vector2.zero));

                settings.IsTurnBasedCombatEnabled = true;
                uint enemy = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                var session = manager.Session;
                session.SetAutomatic(BattleModel.BattleSide.Ally, true);
                session.SetAutomatic(BattleModel.BattleSide.Enemy, true);
                settings.GamepadVibration = true;
                Get<InputManager>().RecordActiveDevice(pad);
                feedback.Update(true, 2);
                for (int tick = 0; tick < 1500 && session.Status == BattleModel.BattleSessionStatus.Running; tick++)
                {
                    session.Step();
                    feedback.ProcessBattle(session);
                    if (pad.Motors.magnitude > 0)
                    {
                        break;
                    }
                }
                Assert.That(pad.Motors.magnitude, Is.Positive);
                feedback.Update(true, 3);
                feedback.ProcessBattle(session);
                Assert.That(pad.Motors, Is.EqualTo(Vector2.zero));
            }
            finally
            {
                if (pad != null && pad.added)
                {
                    InputSystem.RemoveDevice(pad);
                }
                InputSystem.RemoveLayout(nameof(RecordingGamepad));
                if (coordinator.HasActiveBattle)
                {
                    Call(coordinator, "CancelActiveBattle", true, false);
                }
                states.TryGoToState(GameState.Gameplay);
                settings.IsTurnBasedCombatEnabled = previousBattles;
                settings.GamepadVibration = previousVibration;
            }
        }
    }
}
