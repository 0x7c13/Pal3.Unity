// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Services;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;

    public abstract partial class PlayTestBase
    {
#if PAL3A
        private protected sealed class LegacyWaterPolicyScope : IDisposable
        {
            private readonly SceneStateManager _state = Get<SceneStateManager>();
            private readonly LegacySaveCompatibility _before;
            private readonly bool _keepEntry;

            internal LegacyWaterPolicyScope()
            {
                _before = _state.Compatibility;
                _keepEntry = (bool)Field(Get<SaveManager>(), "_keepSceneEntryObjectChanges");
            }

            public void Dispose()
            {
                _state.RestoreCompatibility(_before);
                // Test cleanup only: a real old-slot load must not leak its
                // checkpoint-reapplication policy to another fixture.
                typeof(SaveManager).GetField("_keepSceneEntryObjectChanges", Members)
                    .SetValue(Get<SaveManager>(), _keepEntry);
            }
        }

        private protected static void LegacyWaterSuppressUnrelatedCombat(GameScene scene)
        {
            foreach (var actor in scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc))
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
        }
#endif

        private protected static IEnumerator NaturalOpeningBootToTitle()
        {
            Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
            LogAssert.ignoreFailingMessages = true;
            Time.timeScale = 1;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            if (Keyboard.current == null || Keyboard.current.native)
                CreateTestDevice<Keyboard>();
            PlayerPrefs.SetString("GameDataFolderPath", Environment.GetEnvironmentVariable(GameSaveSnapshot.CurrentGame + "_TEST_DATA_ROOT"));
            // A previous PlayMode case may already own the persistent game services.
            // Re-enter the title through the game so live actors are released before a new story.
            var existing = UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?.GetAllRegisteredServices()
                .OfType<MainMenu>().FirstOrDefault();
            if (existing == null)
                yield return LoadGameThroughNotices();
            else
                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            yield return Wait(() => UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?.GetAllRegisteredServices()
                .OfType<MainMenu>().FirstOrDefault()?.IsOpen == true, "natural boot to title");
            MuteQaVideoPlayback();
            typeof(EventSystem).GetMethod("OnApplicationFocus", Members)?.Invoke(EventSystem.current, new object[] { true });
            Get<GameSettings>().MusicVolume = 0f;
            Get<GameSettings>().SfxVolume = 0f;
            AssertQaAudioMuted();

            // A reused title session may still be in the collection submenu.
            var menu = Get<MainMenu>();
            var title = (UI.Title.TitlePresenter)Field(menu, "_title");
            if (title.Intro)
                yield return NaturalOpeningKey(Key.Enter);
            else if (title.Collection)
                yield return NaturalOpeningKey(Key.Escape);
            yield return Wait(() => !title.Collection && (bool)Field(Field(menu, "_titleScreen"), "_choicesVisible"), "main title choices");
        }

        private protected static bool NaturalOpeningCanControl() =>
            Get<GameStateManager>().GetCurrentState() == GameState.Gameplay && !Get<MainMenu>().IsOpen &&
            Get<PlayerActorManager>().IsPlayerInputEnabled() && Get<PlayerActorManager>().IsPlayerActorControlEnabled();

        private protected static Keyboard NaturalOpeningKeyboard()
        {
            return InputSystem.devices.OfType<Keyboard>().FirstOrDefault(device => !device.native && device.added && device.enabled)
                ?? CreateTestDevice<Keyboard>();
        }

        private protected static IEnumerator NaturalOpeningInputUpdate()
        {
            bool updated = false;
            void AfterUpdate()
            {
                if (InputState.currentUpdateType is InputUpdateType.Dynamic or InputUpdateType.Fixed)
                    updated = true;
            }
            InputSystem.onAfterUpdate += AfterUpdate;
            float deadline = Time.realtimeSinceStartup + 3f;
            try
            {
                while (!updated)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "The normal runtime input update must process the queued device state.");
                    yield return null;
                }
            }
            finally
            {
                InputSystem.onAfterUpdate -= AfterUpdate;
            }
        }

        private protected static IEnumerator NaturalOpeningKey(Key key)
        {
            Keyboard keyboard = NaturalOpeningKeyboard();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return NaturalOpeningInputUpdate();
            try
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                yield return NaturalOpeningInputUpdate();
            }
            finally
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            }
            yield return NaturalOpeningInputUpdate();
            yield return new WaitForSecondsRealtime(.08f);
        }
    }
}
