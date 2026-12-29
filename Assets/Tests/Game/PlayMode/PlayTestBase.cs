// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Services;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Settings;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;

    // Each fixture owns its game host. Input devices and random streams are restored per test.
    public abstract partial class PlayTestBase
    {
        private protected const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private protected readonly List<string> _menuExceptions = new();
        private uint _crtBeforeTest;
        private uint _battleRandomBeforeTest;
        private uint _battleRandomCallsBeforeTest;

        private bool _startedWithoutHost;

        [OneTimeSetUp]
        public void RecordGameHostOwnership()
        {
            _startedWithoutHost = UnityEngine.Object.FindAnyObjectByType<Pal3>(FindObjectsInactive.Include) == null &&
                UnityEngine.Object.FindAnyObjectByType<ServiceLocator>(FindObjectsInactive.Include) == null;
        }

        [OneTimeTearDown]
        public void ReleaseGameHost()
        {
            // Cases in a fixture share a persistent game. Its animated room must not
            // keep rendering into subsequent preview or local clock tests.
            if (!_startedWithoutHost || !Application.companyName.StartsWith("Pal3 Native Menus QA", StringComparison.Ordinal))
                return;

            DestroyGameHost();
        }

        private protected static void DestroyGameHost()
        {
            var host = UnityEngine.Object.FindAnyObjectByType<Pal3>(FindObjectsInactive.Include);
            var locator = UnityEngine.Object.FindAnyObjectByType<ServiceLocator>(FindObjectsInactive.Include);
            if (host != null)
                UnityEngine.Object.Destroy(host.gameObject);
            if (locator != null && (host == null || locator.gameObject != host.gameObject))
                UnityEngine.Object.Destroy(locator.gameObject);
        }

        [SetUp]
        public void CollectMenuExceptions()
        {
            InitializeQaAudioProfile();
            _crtBeforeTest = NativeType17Random.State;
            _battleRandomBeforeTest = NativeBattleRandom.State;
            _battleRandomCallsBeforeTest = NativeBattleRandom.CallCount;
            _menuExceptions.Clear();
            Application.logMessageReceived += RecordException;
        }

        [TearDown]
        public void AssertNoMenuExceptions()
        {
            Application.logMessageReceived -= RecordException;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            // Battle entry and original world callbacks mutate process streams.
            // Every test restores both, including tests outside CG/type17.
            NativeType17Random.Restore(_crtBeforeTest);
            NativeBattleRandom.Restore(_battleRandomBeforeTest, _battleRandomCallsBeforeTest);
            Assert.That(_menuExceptions, Is.Empty);
        }

        private void RecordException(string message, string stack, LogType type)
        {
            if (type is LogType.Exception or LogType.Error &&
                (stack.Contains("Pal3.Game.UI.") || stack.Contains("UiAtlas") ||
                    stack.Contains("InputManagerStateMonitors")))
                _menuExceptions.Add(message + "\n" + stack);
        }

        private protected static IEnumerator CancelMenuTap(Touchscreen touch, Vector2 point)
        {
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 17, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
            yield return null;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 17, phase = UnityEngine.InputSystem.TouchPhase.Canceled, position = point });
            yield return null;
            yield return null;
        }

        private protected static IEnumerator MoveTouchAndReturn(Touchscreen touch, Vector2 point, float distance, float holdSeconds = 0)
        {
            void Send(UnityEngine.InputSystem.TouchPhase phase, float offset) =>
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 17, phase = phase, position = point + Vector2.right * offset });
            Send(UnityEngine.InputSystem.TouchPhase.Began, 0);
            yield return null;
            Send(UnityEngine.InputSystem.TouchPhase.Moved, distance);
            yield return null;
            if (holdSeconds > 0)
                yield return new WaitForSecondsRealtime(holdSeconds);
            Send(UnityEngine.InputSystem.TouchPhase.Moved, 0);
            yield return null;
            Send(UnityEngine.InputSystem.TouchPhase.Ended, 0);
            yield return null;
            yield return null;
        }

        private const string MutedMusicProfile = "music-binding-muted-v1";
        private const string MutedMusicCompany = "Pal3 Native Menus QA Video Music Binding 20261130 v5 game-only";

        private static bool UsesMutedMusicBindingProfile()
        {
            string profile = Environment.GetEnvironmentVariable("PAL3_QA_AUDIO_PROFILE");
            if (string.IsNullOrEmpty(profile))
                return false;
            Assert.That(profile, Is.EqualTo(MutedMusicProfile), "Unknown audio profiles must fail closed.");
            Assert.That(Application.companyName, Is.EqualTo(MutedMusicCompany));
            Assert.That(new[]
            {
                nameof(MediaPlayTests.ExplicitBattleMusicRestoresSceneAfterReplacingScriptAndRespectsLaterOverrides),
                nameof(MediaPlayTests.World3DAnd2DLoopSfxMuteAcrossCombatGameOverAndVideoPreserveUserMute),
                nameof(MediaPlayTests.VideoMusicRealMovieRestartsSceneAndScriptSourcesAndPreservesLease),
                nameof(MediaPlayTests.VideoMusicNewCueNoneAndResetSupersedeTheOldMovieSnapshot),
                nameof(MediaPlayTests.VideoReentrancyOldExitCannotRetireTheSecondMovieOrConsumeItsMusicSnapshot),
#if PAL3
                nameof(ScenePlayTests.SceneCompletionMiniGameAudioReleasesLoopsAndPreservesNewMusicCommands),
                nameof(MediaPlayTests.PcmFiniteSoundReusesExpiredSilentSlotButKeepsPausedDspVoice),
                nameof(MediaPlayTests.EncampAudioFiveRealRecoveriesShareOneDecodeAndStealOnlyTheOldestOfFourSlots),
                nameof(MediaPlayTests.EncampAudioCanceledLoadsAndStaleLoopLeasesCannotRetireTheReplacementOwner),
#elif PAL3A
                nameof(MediaPlayTests.PcmStopInvalidatesColdLoopAndAllowsImmediateWarmReplay),
#endif
            }.Contains(TestContext.CurrentContext.Test.MethodName), Is.True,
                "Native audio initialization is restricted to the named silent resource-binding tests.");
            return true;
        }

        private static void InitializeQaAudioProfile()
        {
            if (!UsesMutedMusicBindingProfile())
                return;
            // The QA-only editor bootstrap establishes these before Game loads.
            // Read first: a drifting live mixer must not be hidden by this guard.
            Assert.That(AudioListener.pause, Is.True);
            Assert.That(AudioListener.volume, Is.Zero);
            Assert.That(PlayerPrefs.GetFloat(nameof(GameSettings.MusicVolume), -1f), Is.Zero);
            Assert.That(PlayerPrefs.GetFloat(nameof(GameSettings.SfxVolume), -1f), Is.Zero);
            AssertQaAudioMuted();
        }

        private static void AssertMutedMusicBindingOutputs()
        {
            foreach (AudioSource source in Resources.FindObjectsOfTypeAll<AudioSource>())
            {
                Assert.That(source.ignoreListenerPause, Is.False, source.name);
                Assert.That(source.ignoreListenerVolume, Is.False, source.name);
            }
            foreach (var video in Resources.FindObjectsOfTypeAll<UnityEngine.Video.VideoPlayer>())
                Assert.That(video.audioOutputMode, Is.EqualTo(UnityEngine.Video.VideoAudioOutputMode.None), video.name);
            var locator = UnityEngine.Object.FindAnyObjectByType<ServiceLocator>();
            if (locator == null)
                return;
            var services = locator.GetAllRegisteredServices().ToArray();
            var settings = services.OfType<GameSettings>().FirstOrDefault();
            if (settings != null)
            {
                Assert.That(settings.MusicVolume, Is.Zero);
                Assert.That(settings.SfxVolume, Is.Zero);
            }
            var audio = services.OfType<Audio.AudioManager>().FirstOrDefault();
            if (audio != null)
            {
                Assert.That((float)Field(audio, "_musicVolume"), Is.Zero);
                Assert.That((float)Field(audio, "_sfxVolume"), Is.Zero);
                Assert.That(((AudioSource)Field(audio, "_musicPlayer")).volume, Is.Zero);
            }
        }

        private static bool _recordedQaAudioState;

        internal static void AssertQaAudioMuted()
        {
            Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
            bool bindingProfile = UsesMutedMusicBindingProfile();
            if (!bindingProfile)
            {
                AudioListener.pause = true;
                AudioListener.volume = 0f;
            }
            var nativeDisabled = typeof(AudioSettings).GetProperty("unityAudioDisabled",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(nativeDisabled, Is.Not.Null, "The installed Unity version must expose its native audio-disabled state.");
            bool disabled = (bool)nativeDisabled.GetValue(null);
            if (!_recordedQaAudioState)
            {
                Debug.Log($"QA audio guard: nativeDisabled={disabled}, paused={AudioListener.pause}, requestedVolume=0, immediateReadback={AudioListener.volume}.");
                _recordedQaAudioState = true;
            }
            if (bindingProfile)
            {
                Assert.That(disabled, Is.False, "The dedicated silent binding profile must create real native clips.");
                Assert.That(AudioListener.volume, Is.Zero, "A live mixer must report actual zero gain.");
                AssertMutedMusicBindingOutputs();
            }
            else
            {
                Assert.That(disabled, Is.True, "Ordinary QA requires the native Unity audio engine to be disabled.");
            }
            Assert.That(AudioListener.pause, Is.True);
        }

        private protected static void MuteQaVideoPlayback()
        {
            foreach (var video in UnityEngine.Resources.FindObjectsOfTypeAll<UnityEngine.Video.VideoPlayer>())
                video.audioOutputMode = UnityEngine.Video.VideoAudioOutputMode.None;
            // Bink has its own audio path. A disabled mixer has no output sample rate.
            Get<Video.VideoManager>().AudioPlaybackEnabled = UsesMutedMusicBindingProfile();
        }

        private static IEnumerator LoadGameThroughNotices()
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene("Game");
            yield return null;
            yield return Wait(() => GameObject.Find("Startup Notice") != null, "startup notice");
            var root = GameObject.Find("Startup Notice").GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement;
            var notice = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(root, "Notice Text");
            Assert.That(notice.text, Does.Contain("本项目").And.Contain("252315306").And.Contain("https://github.com/0x7c13/Pal3.Unity"));
            yield return NaturalOpeningKey(Key.Space);
            Assert.That(notice.text, Does.StartWith("抵制不良游戏").And.EndWith("享受健康生活。"));
            yield return NaturalOpeningKey(Key.Space);
            Assert.That(notice.panel == null, Is.True);
        }

        private protected static IEnumerator BootAndEnter()
        {
            Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"), "Run only in the isolated QA project");
            if (UsesMutedMusicBindingProfile())
                AssertQaAudioMuted();
            LogAssert.ignoreFailingMessages = true;
            Time.timeScale = 1;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            if (Keyboard.current == null || Keyboard.current.native)
                CreateTestDevice<Keyboard>();
            PlayerPrefs.SetString("GameDataFolderPath", Environment.GetEnvironmentVariable(Constants.GameConstants.AppName + "_TEST_DATA_ROOT"));
            if (UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?.GetAllRegisteredServices().OfType<SceneManager>().FirstOrDefault() == null)
            {
                yield return LoadGameThroughNotices();
                yield return Wait(() => UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?.GetAllRegisteredServices()
                    .OfType<MainMenu>().FirstOrDefault()?.IsOpen == true, "title setup");
            }
            MuteQaVideoPlayback();
            typeof(EventSystem).GetMethod("OnApplicationFocus", Members)?.Invoke(EventSystem.current, new object[] { true });
            // Verify the native engine state after boot, independently of a
            // listener-volume readback from an engine with no active mixer.
            AssertQaAudioMuted();
            Get<GameSettings>().MusicVolume = 0f;
            Get<GameSettings>().SfxVolume = 0f;
            var menu = Get<MainMenu>();
            menu.HideMenu();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            for (int actor = 0; actor < 4; actor++)
                Get<TeamManager>().AddActor((PlayerActorId)actor);
#if PAL3
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, 100000);
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "b"));
#elif PAL3A
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, 40100);
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "n04"));
#endif
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "scene scripts");
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            var layer = Get<SceneManager>().GetCurrentScene().GetTilemap().GetLayer(0);
            int spawn = Array.FindIndex(layer.Tiles, tile => tile.IsWalkable());
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, spawn % layer.Width, spawn / layer.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(fadeIn: true, out _);
            yield return null;
            AssertQaAudioMuted();
        }

        private protected static IEnumerator ActivatePoint(Vector2 point, string input)
        {
            if (input == "touch")
            {
                var touch = Touchscreen.current;
                if (touch == null || touch.native)
                {
                    touch = CreateTestDevice<Touchscreen>();
                    // Device changes recheck existing pointer bindings before the first touch press.
                    yield return null;
                }
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
                yield return null;
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
            }
            else
            {
                var mouse = Mouse.current;
                if (mouse == null || mouse.native)
                    mouse = CreateTestDevice<Mouse>();
                // A preceding touch can retire the mouse pointer. Send an actual
                // move before pressing, even when its stored position matches.
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point + Vector2.one * 2f });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            }
            yield return null;
            yield return null;
        }

        private protected static int[] GetRightStickBindings(InputAction move) => Enumerable.Range(0, move.bindings.Count)
            .Where(index => move.bindings[index].effectivePath?.StartsWith("<Gamepad>/rightStick/", StringComparison.OrdinalIgnoreCase) == true)
            .ToArray();

        private protected static float DialogueOpacity(object dialogue) =>
            (float)dialogue.GetType().GetProperty("Opacity", Members).GetValue(dialogue);

        private protected static string DialogueSpeaker(object dialogue) =>
            ((UnityEngine.UIElements.Label)Field(Field(dialogue, "_view"), "_name")).text;

        private protected static UnityEngine.UIElements.Label DialogueBody(object dialogue) =>
            (UnityEngine.UIElements.Label)Field(Field(dialogue, "_view"), "_body");

        private protected static IList DialogueRows(object dialogue) => (IList)Field(Field(dialogue, "_view"), "_buttons");

        private protected static IEnumerator TapDialogueChoice(object dialogue, int index)
        {
            var band = (UnityEngine.UIElements.VisualElement)Field(DialogueRows(dialogue)[index], "Band");
            yield return Wait(() => band.worldBound.width > 0, "choice layout");
            var hud = (UI.Field.FieldHud)Field(Field(dialogue, "_view"), "_hud");
            yield return ActivatePoint(hud.ScreenPoint(band.worldBound.center), "touch");
        }

        private protected static object Field(object target, string name) => target.GetType().GetField(name, Members).GetValue(target);

        private protected static object Call(object target, string name, params object[] args)
        {
            try
            {
                return target.GetType().GetMethods(Members)
                    .Single(method => method.Name == name && method.GetParameters().Length == args.Length &&
                        method.GetParameters().Select((parameter, index) => args[index] == null ||
                            parameter.ParameterType.IsInstanceOfType(args[index])).All(matches => matches)).Invoke(target, args);
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }

        private protected static T Get<T>() => ServiceLocator.Instance.Get<T>();

        private protected static IEnumerator Wait(Func<bool> predicate, string message)
        {
            float deadline = Time.realtimeSinceStartup + 45;
            while (!predicate() && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(predicate(), Is.True, message);
        }

        private protected static Action SetRenderSize(Vector2Int size)
        {
#if UNITY_EDITOR
            var assembly = typeof(UnityEditor.Editor).Assembly;
            if (Application.isBatchMode)
            {
                // The batch runner has no GameView window. Unity 6000.6 exposes
                // its native size setter on GUIView; an undisplayed instance
                // supplies the native handle without opening an editor window.
                var previousSize = new Vector2(Screen.width, Screen.height);
                var batchView = ScriptableObject.CreateInstance(assembly.GetType("UnityEditor.GUIView"));
                batchView.hideFlags = HideFlags.HideAndDontSave;
                MethodInfo setSize = batchView.GetType().GetMethod(
                    "SetMainPlayModeViewSize", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("UnityEditor.GUIView.SetMainPlayModeViewSize");
                MethodInfo setDisplay = batchView.GetType().GetMethod(
                    "SetDisplayViewSize", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("UnityEditor.GUIView.SetDisplayViewSize");
                try
                {
                    setSize.Invoke(batchView, new object[] { new Vector2(size.x, size.y) });
                    setDisplay.Invoke(batchView, new object[] { 0, new Vector2(size.x, size.y) });
                }
                catch
                {
                    UnityEngine.Object.DestroyImmediate(batchView);
                    throw;
                }
                return () =>
                {
                    try
                    {
                        setSize.Invoke(batchView, new object[] { previousSize });
                        setDisplay.Invoke(batchView, new object[] { 0, previousSize });
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(batchView);
                    }
                };
            }
            Type viewType = assembly.GetType("UnityEditor.GameView");
            var view = Resources.FindObjectsOfTypeAll(viewType).OfType<UnityEditor.EditorWindow>().FirstOrDefault()
                ?? throw new InvalidOperationException("Render QA requires an existing Game view and never opens an editor window.");
            PropertyInfo selected = viewType.GetProperty("selectedSizeIndex", Members);
            object previous = selected.GetValue(view);
            Type sizes = assembly.GetType("UnityEditor.GameViewSizes");
            object singleton = sizes.GetProperty("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.FlattenHierarchy).GetValue(null);
            // Game view presets belong to the active build target (for example iOS), not always Standalone.
            object groupType = sizes.GetProperty("currentGroupType", Members).GetValue(singleton);
            object group = sizes.GetMethod("GetGroup").Invoke(singleton, new[] { groupType });
            int custom = (int)Call(group, "GetCustomCount");
            previous = (int)previous < (int)Call(group, "GetBuiltinCount") + custom ? previous : 0;
            int index = (int)Call(group, "GetBuiltinCount") + custom;
            object entry = Activator.CreateInstance(assembly.GetType("UnityEditor.GameViewSize"),
                new[] { Enum.Parse(assembly.GetType("UnityEditor.GameViewSizeType"), "FixedResolution"), (object)size.x, size.y, "Native menu QA" });
            Call(group, "AddCustomSize", entry);
            selected.SetValue(view, index);
            view.Repaint();
            return () =>
            {
                selected.SetValue(view, previous);
                Call(group, "RemoveCustomSize", index);
            };
#else
            var previous = new Vector2Int(Screen.width, Screen.height);
            Screen.SetResolution(size.x, size.y, FullScreenMode.Windowed);
            return () => Screen.SetResolution(previous.x, previous.y, FullScreenMode.Windowed);
#endif
        }

        private protected static UnityEngine.UIElements.VisualElement NewStoryRow() => TitleRow(UI.Title.TitleAction.NewGame);

        private static UnityEngine.UIElements.VisualElement TitleRow(UI.Title.TitleAction action)
        {
            var title = Field(Get<UI.MainMenu>(), "_titleScreen");
            return (UnityEngine.UIElements.VisualElement)((IDictionary)Field(title, "_rows"))[action];
        }

        private protected static IEnumerator ClickNewStory() => ClickTitleRow(UI.Title.TitleAction.NewGame);

        private protected static IEnumerator ClickTitleRow(UI.Title.TitleAction action)
        {
            yield return Wait(() => TitleRow(action)?.worldBound.width > 0, action + " title row");
            var row = TitleRow(action);
            var point = row.worldBound.center * (Screen.height / row.panel.visualTree.worldBound.height);
            yield return ActivatePoint(new Vector2(point.x, Screen.height - point.y), "mouse");
        }

        private protected static void Capture(string name)
        {
            string output = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (string.IsNullOrEmpty(output))
                return;
            Directory.CreateDirectory(output);
            var cameraObject = new GameObject("Menu QA camera");
            var fallbackCamera = cameraObject.AddComponent<Camera>();
            Camera sceneCamera = Camera.main;
            Camera camera = sceneCamera != null && sceneCamera.enabled ? sceneCamera : fallbackCamera;
            int previousMask = camera.cullingMask;
            var target = new RenderTexture(Screen.width, Screen.height, 24);
            RenderTexture active = RenderTexture.active;
            try
            {
                fallbackCamera.enabled = false;
                fallbackCamera.cameraType = CameraType.Game;
                if (camera == fallbackCamera)
                {
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = Color.black;
                    camera.cullingMask = 1 << 30;
                }
                UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                    new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target });
                RenderTexture.active = target;
                var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
                try
                {
                    image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    File.WriteAllBytes(Path.Combine(output, Constants.GameConstants.AppName + "-" + name + ".png"), image.EncodeToPNG());
                }
                finally
                {
                    UnityEngine.Object.Destroy(image);
                }
            }
            finally
            {
                RenderTexture.active = active;
                camera.cullingMask = previousMask;
                UnityEngine.Object.Destroy(cameraObject);
                target.Release();
                UnityEngine.Object.Destroy(target);
                Canvas.ForceUpdateCanvases();
            }
        }
    }
}
