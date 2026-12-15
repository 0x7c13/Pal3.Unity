// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Data;
    using Dev;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Dialogue;
    using GameSystems.Inventory;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using UnityEngine.Video;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class NaturalOpeningEvents : IDisposable,
            ICommandExecutor<PlayVideoCommand>,
            ICommandExecutor<DialogueRenderTextCommand>,
            ICommandExecutor<SceneLoadCommand>
        {
            internal readonly List<string> Movies = new();
            internal readonly List<string> Scenes = new();
            internal int Dialogues;

            internal NaturalOpeningEvents() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(PlayVideoCommand command) => Movies.Add(command.Name.ToLowerInvariant());

            public void Execute(DialogueRenderTextCommand command) => Dialogues++;

            public void Execute(SceneLoadCommand command) => Scenes.Add(command.SceneCityName + "/" + command.SceneName);

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        [UnityTest, Category("LocalGameData"), Timeout(900000)]
        public IEnumerator NaturalOpeningReachesPlayerControlMovesAndRestoresItsFirstSave()
        {
            yield return RunNaturalOpeningAndFirstSave();
        }

        private IEnumerator RunNaturalOpeningAndFirstSave(Func<IEnumerator> continuation = null)
        {
            yield return NaturalOpeningBootToTitle();
            using var unlocks = new UnlockPreferences();
#if PAL3A
            using var completion = new CompletionSaveScope();
#endif
            using var events = new NaturalOpeningEvents();
            var menu = Get<MainMenu>();
            var scripts = Get<ScriptManager>();
            Assert.That(scripts.SuspendUpdates?.Invoke() == true, Is.False);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null, "The real title must precede any game scene.");
            yield return Activate(ButtonFor("新的故事"), "mouse");
            NaturalOpeningTrace("title-new-game", events);

#if PAL3
            const int openingStory = 10200;
            const string openingRoom = "yn09a";
            const string openingMovie = "pal3op";
#elif PAL3A
            const int openingStory = 10101;
            const string openingRoom = "q01";
            const string openingMovie = "pal3a";
#endif
            var story = Get<IUserVariableStore<ushort, int>>();
            var states = Get<GameStateManager>();
            var actors = Get<PlayerActorManager>();
            var dialogue = Get<DialogueManager>();
            float deadline = Time.realtimeSinceStartup + 420f;
            float nextTrace = Time.realtimeSinceStartup;
            while (!NaturalOpeningCanControl() || story.Get(ScriptConstants.MainStoryVariableId) != openingStory)
            {
                if (Time.realtimeSinceStartup >= nextTrace)
                {
                    NaturalOpeningTrace("advancing-opening", events);
                    nextTrace = Time.realtimeSinceStartup + 5f;
                }
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Natural opening deadline; see the recorded runner/waiter diagnostics.");
                if (states.GetCurrentState() == GameState.VideoPlaying)
                    yield return NaturalOpeningKey(Key.Escape);
                else if (((Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas")).enabled)
                {
                    var choices = (List<GameObject>)Field(dialogue, "_selectionButtons");
                    Button choice = choices.Select(item => item.GetComponentInChildren<Button>())
                        .FirstOrDefault(button => button != null && button.isActiveAndEnabled && button.interactable);
                    if (choice != null)
                        yield return Activate(choice, "mouse");
                    else
                        yield return null;
                }
                else if (states.GetCurrentState() == GameState.Cutscene &&
                    ((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha > .9f)
                    yield return NaturalOpeningKey(Key.Space);
                else
                    yield return null;
            }
            yield return null;
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(("q01", openingRoom)));
            Assert.That(actors.GetPlayerActorId(), Is.Zero);
            Assert.That(events.Movies, Does.Contain(openingMovie));
            Assert.That(events.Dialogues, Is.Positive);
            Assert.That(events.Scenes, Does.Contain("q01/" + openingRoom));
            Assert.That(scripts.SuspendUpdates?.Invoke() == true, Is.False);
            NaturalOpeningTrace("first-free-control", events);
            NaturalOpeningAssertVideoClosed();
            yield return NaturalOpeningMoveWithKeyboard();

            yield return NaturalOpeningKey(Key.Escape);
            yield return Wait(() => menu.IsOpen, "natural gameplay menu input");
            Assert.That((bool)Field(menu, "_isInInitView"), Is.False);
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.True, "The first free scene must permit an ordinary save without overriding its rules.");
            int slot = Enumerable.Range(1, 97).First(index => !saves.SaveSlotExists(index));
            var savedScene = Get<SceneManager>().CurrentSceneAddress;
            int savedStory = story.Get(ScriptConstants.MainStoryVariableId);
            int savedMoney = Get<InventoryManager>().GetTotalMoney();
            var team = Get<GameSystems.Team.TeamManager>();
            var absent = team.CaptureInactiveFormation();
            Assert.That(absent, Is.Not.Null);
            Assert.That(absent.Count + team.GetActorsInTeam().Count(), Is.EqualTo(5));
            Assert.That(saves.SaveGameStateToSlot(slot), Is.True);
            NaturalOpeningAssertScreenshot(saves.GetSlotCardData(slot).Screenshot);
            int movieCount = events.Movies.Count;
            Get<InventoryManager>().Execute(new InventoryAddMoneyCommand(savedMoney == int.MaxValue ? -1 : 1));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.Not.EqualTo(savedMoney));
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen && (bool)Field(menu, "_isInInitView"), "return to real title");
            Assert.That(View().Title, Is.EqualTo("标题"));
            Assert.That(ButtonFor("新的故事").isActiveAndEnabled, Is.True);
            NaturalOpeningTrace("title-before-first-save-load", events);
            Assert.That(saves.TryLoadSlot(slot, saves.GetSlotCardData(slot).Revision, menu.HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring && NaturalOpeningCanControl(), "first natural save reload and input");
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(savedScene));
            Assert.That(story.Get(ScriptConstants.MainStoryVariableId), Is.EqualTo(savedStory));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(savedMoney));
            Assert.That(team.CaptureInactiveFormation(), Is.EquivalentTo(absent));
            Assert.That(events.Movies.Count, Is.EqualTo(movieCount), "Loading the first save must not replay the opening.");
            NaturalOpeningAssertVideoClosed();
            yield return NaturalOpeningMoveWithKeyboard();
            NaturalOpeningTrace("first-save-restored-and-controllable", events);
            AssertQaAudioMuted();
            if (continuation != null)
                yield return continuation();
        }

        private static IEnumerator NaturalOpeningBootToTitle()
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
                InputSystem.AddDevice<Keyboard>();
            PlayerPrefs.SetString("GameDataFolderPath", Environment.GetEnvironmentVariable(GameSaveSnapshot.CurrentGame + "_TEST_DATA_ROOT"));
            // A previous PlayMode case may already own the persistent game services.
            // Re-enter the title through the game so live actors are released before a new story.
            var existing = UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?.GetAllRegisteredServices()
                .OfType<MainMenu>().FirstOrDefault();
            if (existing == null)
                UnityEngine.SceneManagement.SceneManager.LoadScene("Game");
            else
                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            yield return Wait(() => UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?.GetAllRegisteredServices()
                .OfType<MainMenu>().FirstOrDefault()?.IsOpen == true, "natural boot to title");
            foreach (VideoPlayer video in UnityEngine.Resources.FindObjectsOfTypeAll<VideoPlayer>())
                video.audioOutputMode = VideoAudioOutputMode.None;
            typeof(EventSystem).GetMethod("OnApplicationFocus", Members)?.Invoke(EventSystem.current, new object[] { true });
            Get<GameSettings>().MusicVolume = 0f;
            Get<GameSettings>().SfxVolume = 0f;
            AssertQaAudioMuted();
        }

        private static bool NaturalOpeningCanControl() =>
            Get<GameStateManager>().GetCurrentState() == GameState.Gameplay && !Get<MainMenu>().IsOpen &&
            Get<PlayerActorManager>().IsPlayerInputEnabled() && Get<PlayerActorManager>().IsPlayerActorControlEnabled();

        private static Keyboard NaturalOpeningKeyboard()
        {
            return InputSystem.devices.OfType<Keyboard>().FirstOrDefault(device => !device.native && device.added && device.enabled)
                ?? InputSystem.AddDevice<Keyboard>();
        }

        private static IEnumerator NaturalOpeningInputUpdate()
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

        private static IEnumerator NaturalOpeningKey(Key key)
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

        private static IEnumerator NaturalOpeningMoveWithKeyboard()
        {
            var actor = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
            yield return Wait(() => !actor.GetComponent<ActorMovementController>().IsMovementInProgress(), "scripted movement settles before keyboard input");
            Keyboard keyboard = NaturalOpeningKeyboard();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return NaturalOpeningInputUpdate();
            Vector3 start = actor.Transform.Position;
            foreach (Key key in new[] { Key.UpArrow, Key.RightArrow, Key.DownArrow, Key.LeftArrow })
            {
                try
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                    yield return NaturalOpeningInputUpdate();
                    float until = Time.realtimeSinceStartup + .25f;
                    while (Time.realtimeSinceStartup < until)
                        yield return null;
                    var actions = Get<global::Pal3.Game.Input.PlayerInputActions>();
                    Debug.Log("Natural opening held movement input: " + JsonConvert.SerializeObject(new
                    {
                        key,
                        keyboard.deviceId,
                        keyboard.native,
                        keyboard.enabled,
                        pressed = keyboard[key].isPressed,
                        currentDevice = Keyboard.current?.deviceId,
                        focus = Application.isFocused,
                        actionEnabled = actions.Gameplay.Movement.enabled,
                        movement = actions.Gameplay.Movement.ReadValue<Vector2>().ToString(),
                        state = Get<GameStateManager>().GetCurrentState().ToString(),
                        controllable = NaturalOpeningCanControl(),
                        position = actor.Transform.Position.ToString(),
                        deltaTime = Time.deltaTime
                    }));
                }
                finally
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                }
                yield return NaturalOpeningInputUpdate();
                if (Vector3.Distance(actor.Transform.Position, start) > .01f)
                    break;
            }
            Assert.That(Vector3.Distance(actor.Transform.Position, start), Is.GreaterThan(.01f), "Normal keyboard input must move the actual player.");
            Vector3 stoppedPosition = actor.Transform.Position;
            float observeUntil = Time.realtimeSinceStartup + .2f;
            int observedFrames = 0;
            do
            {
                yield return null;
                observedFrames++;
                Assert.That(Vector3.Distance(actor.Transform.Position, stoppedPosition), Is.LessThanOrEqualTo(.001f),
                    "The player must stay still after releasing keyboard movement.");
            }
            while (observedFrames < 3 || Time.realtimeSinceStartup < observeUntil);
            Assert.That(actor.GetComponent<ActorActionController>().GetCurrentAction(),
                Is.EqualTo(ActorConstants.ActionToNameMap[ActorActionType.Stand]).IgnoreCase);
            Assert.That(actor.GetComponent<ActorMovementController>().IsMovementInProgress(), Is.False);
            Debug.Log($"Natural opening keyboard release: observed {observedFrames} frames; position stable and actor standing.");
        }

        private static void NaturalOpeningAssertScreenshot(byte[] bytes)
        {
            Assert.That(bytes, Is.Not.Null);
            var image = new Texture2D(2, 2, TextureFormat.RGB24, false);
            try
            {
                Assert.That(ImageConversion.LoadImage(image, bytes), Is.True);
                Assert.That(image.GetPixels32().Select(color => (color.r, color.g, color.b)).Distinct().Count(), Is.GreaterThan(8),
                    "The actual first scene camera must render a varied world, rather than a black or flat image.");
                string directory = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                    File.WriteAllBytes(Path.Combine(directory, GameSaveSnapshot.CurrentGame + "-natural-opening-world.jpg"), bytes);
                }
            }
            finally
            {
                UnityEngine.Object.Destroy(image);
            }
        }

        private static void NaturalOpeningAssertVideoClosed()
        {
            var video = Get<global::Pal3.Game.Video.VideoManager>();
            Assert.That(((Canvas)Field(video, "_videoPlayerUI")).enabled, Is.False, "A skipped opening must not cover the playable world.");
            Assert.That(((VideoPlayer)Field(video, "_videoPlayer")).isPlaying, Is.False);
        }

        private static void NaturalOpeningTrace(string stage, NaturalOpeningEvents events)
        {
            var scripts = Get<ScriptManager>();
            var runners = ((IEnumerable)Field(scripts, "_runningScripts")).Cast<PalScriptRunner>().Select(script => NaturalOpeningRunner(script, 0));
            var pending = ((IEnumerable)Field(scripts, "_pendingScripts")).Cast<PalScriptRunner>().Select(script => NaturalOpeningRunner(script, 0));
            Camera camera = Camera.main;
            string json = JsonConvert.SerializeObject(new
            {
                stage,
                seconds = Time.realtimeSinceStartup,
                timeScale = Time.timeScale,
                scene = Get<SceneManager>().CurrentSceneAddress.ToString(),
                state = Get<GameStateManager>().GetCurrentState().ToString(),
                story = Get<IUserVariableStore<ushort, int>>().Get(ScriptConstants.MainStoryVariableId),
                input = Get<PlayerActorManager>().IsPlayerInputEnabled(),
                control = Get<PlayerActorManager>().IsPlayerActorControlEnabled(),
                videoCanvas = ((Canvas)Field(Get<global::Pal3.Game.Video.VideoManager>(), "_videoPlayerUI")).enabled,
                camera = camera == null ? null : new
                {
                    camera.enabled,
                    mask = camera.cullingMask,
                    position = camera.transform.position.ToString()
                },
                events.Dialogues,
                movies = events.Movies.ToArray(),
                runners = runners.Concat(pending).ToArray(),
            });
            Debug.Log("Natural opening trace: " + json);
            string directory = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
            if (string.IsNullOrEmpty(directory))
                return;
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, GameSaveSnapshot.CurrentGame + "-natural-opening.jsonl"), json + Environment.NewLine);
        }

        private static object NaturalOpeningRunner(PalScriptRunner script, int depth) => new
        {
            script.ScriptId,
            script.ScriptDescription,
            script.IsCompleted,
            position = script.IsCompleted ? -1 : ((IBinaryReader)Field(script, "_scriptDataReader")).Position,
            waiters = ((IEnumerable)Field(script, "_waiters")).Cast<object>().Select(waiter => waiter.GetType().Name).ToArray(),
            called = depth < 4 && Field(script, "_calledScript") is PalScriptRunner child ? NaturalOpeningRunner(child, depth + 1) : null,
        };
    }
}
