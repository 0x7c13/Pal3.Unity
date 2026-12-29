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
    using Data;
    using Engine.Services;
    using GameSystems.Team;
    using global::Pal3.ResourceBrowser;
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
    using UnityEngine.InputSystem.UI;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly List<string> _menuExceptions = new();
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
            // The menu cases share a persistent game. Its animated room must not
            // keep rendering into subsequent preview or local clock tests.
            if (!_startedWithoutHost || !Application.companyName.StartsWith("Pal3 Native Menus QA", StringComparison.Ordinal))
                return;

            DestroyGameHost();
        }

        private static void DestroyGameHost()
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
            // Every menu test restores both, including tests outside CG/type17.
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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ScriptTraceStartsDisabledAndRespondsToConsole()
        {
            yield return BootAndEnter();
            try
            {
                Assert.That(PalScriptRunner.TraceCommands, Is.False);
                IngameDebugConsole.DebugLogConsole.ExecuteCommand("Script.Trace true");
                Assert.That(PalScriptRunner.TraceCommands, Is.True);
                IngameDebugConsole.DebugLogConsole.ExecuteCommand("Script.Trace false");
                Assert.That(PalScriptRunner.TraceCommands, Is.False);
            }
            finally
            {
                PalScriptRunner.TraceCommands = false;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CollectionOpensBeforeAcquiringTheJusticeBook()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<Settings.GameSettings>();
            var crafting = Get<GameSystems.Special.CraftingManager>();
            void SetOverride(bool enabled) => Assert.That(settings.TrySaveGlobalSettings(
                settings.IsTurnBasedCombatEnabled, settings.GameSpeed, settings.AllowMazeSaving, enabled, out _), Is.True);
#if PAL3A
            Pal3.Instance.Execute(new GameSwitchRenderingStateCommand(17));
            yield return null;
            var borrowed = Field(menu, "_party");
            Assert.That(Field(borrowed, "_entries"), Is.Not.Null);
            Assert.That(Field(borrowed, "_hall"), Is.EqualTo(0));
            Call(borrowed, "Back");
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(crafting.JusticeBookEnabled, Is.False);
#endif
            menu.ShowMenu();
            try
            {
                Call(menu, "ShowSpecialPage", MenuSection.Catalogue);
                yield return null;
                var screen = Field(menu, "_party");
                var cards = (UnityEngine.UIElements.VisualElement[])Field(screen, "_cards");
                Assert.That(cards[0].enabledInHierarchy, Is.False);
                Assert.That(Field(screen, "_hall"), Is.EqualTo(1));
                Call(screen, "StepSection", -1);
                Assert.That(Field(screen, "_hall"), Is.EqualTo(2));
                Call(screen, "StepSection", 1);
                Assert.That(Field(screen, "_hall"), Is.EqualTo(1));
                Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Confirm, 0);
                Assert.That(Field(screen, "_entries"), Is.Null);
                Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Confirm, null);
                Assert.That(Field(screen, "_entries"), Is.Not.Null);

                SetOverride(true);
                Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(0));
                Assert.That(crafting.Capture().JusticeBookEnabled, Is.False);
                Call(menu, "ShowSpecialPage", MenuSection.Catalogue);
                yield return null;
                Assert.That(Field(Field(menu, "_party"), "_hall"), Is.EqualTo(0));
                SetOverride(false);
                Assert.That(crafting.JusticeBookEnabled, Is.False);

                SetOverride(true);
                Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(1));
                SetOverride(false);
                Call(menu, "ShowSpecialPage", MenuSection.Catalogue);
                yield return null;
                screen = Field(menu, "_party");
                Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Confirm, null);
                Assert.That(Field(screen, "_hall"), Is.EqualTo(0));
                Assert.That(Field(screen, "_entries"), Is.Not.Null);
            }
            finally
            {
                menu.HideMenu();
                SetOverride(false);
                Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(0));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ToolkitPagesRenderAtFourResolutions()
        {
            yield return BootAndEnter();
#if PAL3A
            UnlockCrafting();
#endif
            Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(1));
            Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var pages = new (string Name, string Owner, Action Open)[]
            {
                ("Status", "_party", () => menu.ShowPartyStatus()),
                ("Inventory", "_party", () => menu.ShowInventory()),
                ("Equipment", "_party", () => menu.ShowEquipment((PlayerActorId)0)),
                ("Skills", "_party", () => menu.ShowSpells((PlayerActorId)0)),
                ("Formation", "_party", () => menu.ShowFormation((PlayerActorId)0)),
                ("System", "_saves", () => Call(menu, "ShowSystem")),
                ("Settings", "_options", () => Call(menu, "ShowSettings")),
                ("Catalogue", "_party", () => Call(menu, "ShowSpecialPage", MenuSection.Catalogue)),
                ("Crafting", "_party", () => Call(menu, "ShowSpecialPage", MenuSection.Crafting)),
                ("Hotel", "_party", () => menu.ShowHotel("客栈", 200, "", "住宿", () => { }, () => { }, () => menu.ShowPartyStatus())),
#if PAL3
                ("Sword", "_party", () => Call(menu, "ShowSpecialPage", MenuSection.Sword)),
                ("Investment", "_party", () => menu.ShowPawnshopInvest(0, 0, 100000, 10000, 100000, _ => { }, () => menu.ShowPartyStatus())),
                ("PawnshopPolicy", "_party", () => menu.ShowPawnshopSettings(new[] { "综合", "装备", "药品" }, 0,
                    1, 1, 1, _ => { }, _ => { }, _ => { }, _ => { }, () => menu.ShowPartyStatus())),
#elif PAL3A
                ("Tasks", "_party", () => Call(Get<GameSystems.Special.CraftingManager>(), "ShowTasks", (Action)(() => { }))),
#endif
            };
            var originalSize = new Vector2Int(Screen.width, Screen.height);
            foreach (var size in new[] { new Vector2Int(1440, 1080), new Vector2Int(1280, 720), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
            {
                Action restoreSize = SetRenderSize(size);
                try
                {
                    yield return null;
                    yield return null;
                    Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size));

                    foreach (var (page, owner, open) in pages)
                    {
                        open();
                        yield return null;
                        yield return null;
                        var screen = (MonoBehaviour)Field(menu, owner);
                        Assert.That(screen.isActiveAndEnabled, Is.True, page);
                        var root = screen.GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement;
                        Assert.That(root.worldBound.width, Is.Positive, page);
                        Assert.That(root.worldBound.height, Is.Positive, page);
                        Assert.That(root.panel, Is.Not.Null, page);
                    }
                }
                finally
                {
                    restoreSize();
                }
                // The next resize must capture the restored size, not the last test viewport.
                yield return null;
                yield return null;
                Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(originalSize));
            }
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ScriptSystemMenuReplacesAnOpenPartyMenuAndCanClose()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var states = Get<GameStateManager>();
            menu.ShowMenu();
            Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));

            Pal3.Instance.Execute(new UIShowSystemMenuCommand());
            Assert.That(menu.IsOpen, Is.True);
            Assert.That(menu.IsServiceMenuOpen, Is.True);
            Assert.That(saves.SystemMenuAllowsSave, Is.True);

            menu.CloseServiceMenu();
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(saves.SystemMenuAllowsSave, Is.False);
            Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }
#endif

        private static IEnumerator DragMenuRow(Touchscreen touch, Vector2 origin, Vector2 end)
        {
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 5, phase = UnityEngine.InputSystem.TouchPhase.Began, position = origin });
            yield return null;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 5, phase = UnityEngine.InputSystem.TouchPhase.Moved, position = Vector2.Lerp(origin, end, .3f) });
            yield return null;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 5, phase = UnityEngine.InputSystem.TouchPhase.Moved, position = end });
            yield return null;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 5, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = end });
            yield return null;
            yield return null;
        }

        private static IEnumerator CancelMenuTap(Touchscreen touch, Vector2 point)
        {
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 17, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
            yield return null;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 17, phase = UnityEngine.InputSystem.TouchPhase.Canceled, position = point });
            yield return null;
            yield return null;
        }

        private static IEnumerator BlockAndRestoreDuringTap(Touchscreen touch, Vector2 point)
        {
            var menu = Get<MainMenu>();
            var interactive = menu.GetType().GetField("_menuInteractive", Members);
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 17, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
            yield return null;
            interactive.SetValue(menu, false);
            yield return null;
            interactive.SetValue(menu, true);
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 17, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
            yield return null;
            yield return null;
        }

        private static IEnumerator MoveTouchAndReturn(Touchscreen touch, Vector2 point, float distance, float holdSeconds = 0)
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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OnlyThirteenCompletedTapsOnCreditsSignatureOpenSaveEditor()
        {
            yield return NaturalOpeningBootToTitle();
            var menu = Get<MainMenu>();
            var title = (UI.Title.TitlePresenter)Field(menu, "_title");
            if (title.Intro)
                yield return NaturalOpeningKey(Key.Enter);
            yield return Wait(() => (bool)Field(Field(menu, "_titleScreen"), "_choicesVisible"), "title choices");
            yield return new WaitForSecondsRealtime(.7f);
            var touch = CreateTestDevice<Touchscreen>();
            yield return null;
            var home = Field(menu, "_titleScreen");
            Vector2 point = SignaturePoint(home);
            for (int i = 0; i < 13; i++)
                yield return ActivatePoint(point, "touch");
            Assert.That(Field(menu, "_titleScreen"), Is.SameAs(home));

            yield return ClickTitleRow(UI.Title.TitleAction.Collection);
            yield return ClickTitleRow(UI.Title.TitleAction.Credits);
            var credits = (UI.Title.CreditsScreen)Field(menu, "_credits");
            yield return Wait(() => ((UI.Title.TitleLogo)Field(credits, "_logo")).Signature.worldBound.width > 0, "credits signature");
            point = SignaturePoint(credits);
            var gesture = Field(credits, "_editor");
            yield return MoveTouchAndReturn(touch, point, 50);
            yield return BlockAndRestoreDuringTap(touch, point);
            yield return CancelMenuTap(touch, point);
            Assert.That(Field(gesture, "_taps"), Is.Zero);
            for (int i = 0; i < 12; i++)
                yield return ActivatePoint(point, "touch");
            Assert.That(Field(menu, "_credits"), Is.SameAs(credits));
            Assert.That(Field(gesture, "_taps"), Is.EqualTo(12));
            yield return ActivatePoint(point, "touch");
            Assert.That(Field(menu, "_credits"), Is.Null);
            Assert.That(((UI.Toolkit.LibraryScreen)Field(menu, "_library")).CurrentPage.Title, Is.EqualTo("逆天改命"));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ClosingWorldMapAndStartingTravelRestoreCutsceneInputWhileScriptsArePending()
        {
            yield return BootAndEnter();
            var map = Get<GameSystems.WorldMap.WorldMapManager>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
#if PAL3
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
            InputAction move = EventSystem.current.GetComponent<InputSystemUIInputModule>().move.action;
            int[] rightStick = GetRightStickBindings(move);
            Assert.That(rightStick, Has.Length.EqualTo(4));
            string[] originalPaths = rightStick.Select(index => move.bindings[index].effectivePath).ToArray();
#endif
            int region = GameSystems.WorldMap.WorldMapDefinition.Regions.First(entry => entry.Texture != null).Id;
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(region, 2));
            Assert.That(map.TryOpenForPlayer(), Is.True);
            Assert.That(GameTimeProvider.Instance.IsPaused, Is.True);
            try
            {
#if PAL3
                Assert.That(rightStick.Select(index => move.bindings[index].effectivePath), Is.All.Empty);
                Assert.That(move.bindings.Any(binding => binding.effectivePath == "<Gamepad>/leftStick/up"), Is.True);
#endif
                var pad = Gamepad.current ?? CreateTestDevice<Gamepad>();
                EventSystem.current.SetSelectedGameObject(null);
                Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(pad));
                var view = (UI.Field.WorldMapView)Field(map, "_view");
                view.FocusRegion(region, true);
                Assert.That(Field(view, "_focus"), Is.EqualTo(region));
                Call(map, "SelectRegion", region);
                Assert.That(view.HasDialog, Is.True);
                Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(Keyboard.current));
                Assert.That(view.HasDialog, Is.True);
                Assert.That(((UI.Field.WorldMapView)Field(map, "_view")).DismissDialog(), Is.True);

                Assert.That(scripts.AddScript((uint)(100 + region), true), Is.True);
                Call(map, "CloseForPlayer");
#if PAL3
                Assert.That(rightStick.Select(index => move.bindings[index].effectivePath), Is.EqualTo(originalPaths));
#endif
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene), "Pending scripts must recover their input map");
                Assert.That(map.IsVisible(), Is.False);
                scripts.Execute(new ResetGameStateCommand());
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(map.TryOpenForPlayer(), Is.True);
                Call(map, "Arrive", region);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                Assert.That(scripts.GetNumberOfRunningScripts(), Is.GreaterThan(0));
                Assert.That(map.IsVisible(), Is.False);
            }
            finally
            {
                scripts.Execute(new ResetGameStateCommand());
                map.CloseScriptView();
                states.TryGoToState(GameState.Gameplay);
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SwordOverviewShowsOwnedCrystalAndOnlyPurifiedBands()
        {
            yield return BootAndEnter();
            Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            try
            {
                var model = new UI.Party.SwordMenu
                {
                    FacesKnown = true,
                    HasSword = true,
                    SkillName = "残影剑",
                    LongjingshiCount = 1,
                    PurifiedFaces = 0x3fd
                };
                menu.ShowSwordMenu(() => model, menu.HideMenu);
                yield return null;
                ResourceModelPreview SwordAndCrystal()
                {
                    var screen = Field(menu, "_party");
                    Assert.That(Field(screen, "_crystalModel"), Is.Not.Null);
                    return (ResourceModelPreview)Field(screen, "_bladeModel");
                }

                var preview = SwordAndCrystal();
                const string folder = @"basedata.cpk\ui\GameMainUI\Sword\Data\";
                // Inspect the actual blade material. Looking up the atlas by name can load an unused texture.
                static Texture2D Blade(ResourceModelPreview model) =>
                    (Texture2D)model.Root.GetComponentInChildren<MeshRenderer>(true).sharedMaterial.mainTexture;

                var blade = Blade(preview);
                var textures = (System.Collections.IDictionary)Field(preview, "_textures");
                Assert.That(textures.Contains(folder + "J131Dst.tga"), Is.False,
                    "The marking sheet is only a pixel source and must not remain as a GPU texture.");
                var marks = preview.GetTexture(folder + "J131Dst.tga");
                var water = marks.GetPixels(0, 0, 110, 35);
                Assert.That(blade.GetPixels(326, 102, 110, 35), Is.EqualTo(water));
                Assert.That(blade.GetPixels(69, 102, 110, 35), Is.Not.EqualTo(water));
                Assert.That(blade.GetPixels(69, 213, 110, 24), Is.EqualTo(marks.GetPixels(0, 111, 110, 24)));
                model.LongjingshiCount = 0;
                model.PurifiedFaces = 0;
                menu.ShowSwordMenu(() => model, menu.HideMenu);
                yield return null;
                var original = SwordAndCrystal();
                Assert.That(Blade(original).GetPixels(326, 102, 110, 35), Is.Not.EqualTo(water));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SwordOverviewKeepsOriginalOrthographicSizeDuringRotation()
        {
            yield return BootAndEnter();
            Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
            var menu = Get<MainMenu>();
            var size = new Vector2Int(2360, 1640);
            Action restoreSize = SetRenderSize(size);
            try
            {
                yield return WaitForRenderSize(size);
                menu.ShowMenu();
                menu.ShowSwordMenu(() => new UI.Party.SwordMenu
                {
                    FacesKnown = true,
                    HasSword = true,
                    SkillName = "残影剑",
                    LongjingshiCount = 1
                }, menu.HideMenu);
                yield return null;
                var screen = Field(menu, "_party");
                var preview = (ResourceModelPreview)Field(screen, "_bladeModel");
                var bounds = (Bounds)Field(screen, "_bladeBounds");
                var render = screen.GetType().GetMethod("Render", BindingFlags.Static | BindingFlags.NonPublic);
                int height = (int)Field(screen, "_height");
                int width = height / 3;
                foreach (float yaw in new[] { 0f, 90f, 180f })
                {
                    var texture = (RenderTexture)render.Invoke(null, new object[] { preview, bounds, width, height, yaw });
                    Assert.That(texture.width, Is.EqualTo(width));
                    Assert.That(texture.height, Is.EqualTo(height));
                    var top = preview.ProjectReference(bounds.center + Vector3.up * bounds.extents.y, width, height);
                    var bottom = preview.ProjectReference(bounds.center - Vector3.up * bounds.extents.y, width, height);
                    Assert.That(Mathf.Abs(top.y - bottom.y), Is.EqualTo(height / 1.05f).Within(1));
                }
            }
            finally
            {
                menu.HideMenu();
                restoreSize();
            }
        }

#elif PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ToggleSwitchRestoresItsPersistedAnimationPoseAfterAnEvenToggleCount()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var states = Get<SceneStateManager>();
            var scene = resources.GetGameResourceFile<Core.DataReader.Scn.ScnFile>(FileConstants.GetScnFileVirtualPath("m11", "4"));
            var info = scene.ObjectInfos.First(entry => entry.Id == 9);
            Assert.That(info.Type, Is.EqualTo(SceneObjectType.ToggleSwitch));
            info.SwitchState = 0;
            states.Execute(new SceneSaveGlobalObjectAnimationCompletedCommand(scene.SceneInfo.CityName, scene.SceneInfo.SceneName, info.Id, true));
            var toggle = new Scene.SceneObjects.ToggleSwitchObject(info, scene.SceneInfo);
            try
            {
                toggle.Activate(resources, Core.Primitives.Color.White);
                var renderer = (Rendering.Renderer.CvdModelRenderer)Call(toggle, "GetCvdModelRenderer");
                Assert.That(renderer.GetDefaultAnimationDuration(), Is.GreaterThan(0));
                Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(renderer.GetDefaultAnimationDuration()).Within(.001f));
            }
            finally
            {
                toggle.Deactivate();
                states.Execute(new ResetGameStateCommand());
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalWeatherTransitionsAndSaveLoadPreserveWeatherState()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var progressAndFiles = new WeatherCheckpointIsolation();
            using var world = new LegacyCheckpointWorldScope();
            using var clockIsolation = new ScreenEffectClockIsolation();
            var effects = Get<Effect.PostProcessing.PostProcessManager>();
            var scripts = Get<ScriptManager>();
#if PAL3
            Pal3.Instance.Execute(new SceneLoadCommand("q15", "q15"));
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Snow Ridge setup");
            Assert.That(effects.IsSnowActive, Is.True, "The town has snowfall even without a script trigger");
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 236, 23));
            yield return null;
            ScreenEffectsPlayTests.CaptureCamera(UnityEngine.Camera.main, "snow-ridge-town");
            Assert.That(scripts.AddScript(2051), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "original Snow Ridge to Icewind Valley transition");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m22", "1"), Is.True);
            Assert.That(effects.IsSnowActive, Is.True, "Icewind Valley retains its own weather after script 2051");
            var pCamera = UnityEngine.Camera.main;
            var nativeSnow = pCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().ParticleSnow;
            Assert.That(nativeSnow, Is.Not.Null);
            yield return Wait(() => nativeSnow.AliveCount > 100, "Icewind has an active snow field");
            Func<bool> pause = GameTimeProvider.Instance.PauseRequested;
            try
            {
                GameTimeProvider.Instance.PauseRequested = () => true;
                Color32[] snowPixels = null, clearPixels = null;
                yield return ScreenEffectsPlayTests.CaptureCameraAfterFrames(pCamera, "icewind-valley-native-snow", pixels => snowPixels = pixels);
                Pal3.Instance.Execute(new EffectShowSnowCommand(0));
                Assert.That(effects.IsSnowActive, Is.True);
                pCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow = false;
                yield return ScreenEffectsPlayTests.CaptureCameraAfterFrames(pCamera, "icewind-valley-clear", pixels => clearPixels = pixels);
                Assert.That(snowPixels.Where((pixel, i) => pixel.r > clearPixels[i].r + 10).Count(), Is.GreaterThan(100),
                    "The snow field must affect a normal Icewind Valley render.");
            }
            finally
            {
                GameTimeProvider.Instance.PauseRequested = pause;
            }
            Pal3.Instance.Execute(new SceneLoadCommand("m22", "4"));
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Icewind Valley setup");
            Assert.That(scripts.AddScript(105), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Icewind Valley entrance");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m22", "5"), Is.True);
            Assert.That(effects.IsSnowActive, Is.True, "The outdoor entrance stays snowy despite the legacy off command.");
            Assert.That(scripts.AddScript(106), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "return to Icewind Valley west");
            Assert.That(effects.IsSnowActive, Is.True);
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "b"));
#elif PAL3A
            Pal3.Instance.Execute(new SceneLoadCommand("q02", "hs"));
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "snowy Mount Shu setup");
            var camera = UnityEngine.Camera.main;
            Assert.That(camera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow, Is.True);
            yield return null;
            var snowPixels = ScreenEffectsPlayTests.CaptureCamera(camera, "mount-shu-snow");
            Pal3.Instance.Execute(new EffectShowSnowCommand(0));
            Assert.That(effects.IsSnowActive, Is.True);
            camera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow = false;
            var clearPixels = ScreenEffectsPlayTests.CaptureCamera(camera, "mount-shu-clear");
            Assert.That(snowPixels.Where((pixel, i) => pixel.r > clearPixels[i].r + 10).Count(), Is.GreaterThan(100));
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "n04"));
#endif
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "clear-weather setup");
            var activeCamera = UnityEngine.Camera.main;
            Assert.That(activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow, Is.False);
            Pal3.Instance.Execute(new EffectShowSnowCommand(1));
            Pal3.Instance.Execute(new SceneEnableRainCommand(1));
            Pal3.Instance.Execute(new EffectSetScreenEffectCommand(1));
            var saves = Get<SaveManager>();
            var layer = Get<SceneManager>().GetCurrentScene().GetTilemap().GetLayer(0);
            int spawn = Array.FindIndex(layer.Tiles, tile => tile.IsWalkable());
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, spawn % layer.Width, spawn / layer.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Assert.That(saves.SaveGameStateToSlot(3), Is.True);
            Assert.That(saves.TryLoadSlot(3, saves.GetSlotCardData(3).Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "restore weather from the actual save slot");
            Assert.That(effects.IsRainActive, Is.True);
            Assert.That(effects.IsSnowActive, Is.False);
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.EqualTo(1));
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(effects.IsRainActive, Is.False);
            Assert.That(activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow, Is.False);
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.EqualTo(-1));
            Assert.That(activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().ParticleSnow.AliveCount, Is.Zero);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ScreenFadesAndShakeRespondToTheirScriptCommands()
        {
            yield return BootAndEnter();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            var curtain = (UnityEngine.UIElements.VisualElement)Field(camera, "_curtainImage");
            foreach (bool white in new[] { false, true })
            {
                if (white)
                    Pal3.Instance.Execute(new CameraFadeOutWhiteCommand());
                else
                    Pal3.Instance.Execute(new CameraFadeOutCommand());
                yield return Wait(() => curtain.style.backgroundColor.value.a > .99f, "fade out");
                Assert.That(curtain.style.backgroundColor.value.r, Is.EqualTo(white ? 1f : 0f));
                if (white)
                    Pal3.Instance.Execute(new CameraFadeInWhiteCommand());
                else
                    Pal3.Instance.Execute(new CameraFadeInCommand());
                yield return Wait(() => curtain.style.backgroundColor.value.a < .01f, "fade in");
            }
            Vector3 before = camera.GetCameraTransform().Position;
            Pal3.Instance.Execute(new CameraShakeEffectCommand(.2f, 20f));
            bool moved = false;
            float deadline = Time.realtimeSinceStartup + .5f;
            while (Time.realtimeSinceStartup < deadline)
            {
                moved |= (camera.GetCameraTransform().Position - before).sqrMagnitude > .00001f;
                yield return null;
            }
            Assert.That(moved, Is.True, "Shake command changes the camera position during its duration");
            Assert.That(Field(camera, "_cameraPositionBeforeShake"), Is.Null, "Shake completes without retaining a displacement");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LongDialogueChoicesScrollToGamepadFocusAndAcceptTouch()
        {
            yield return BootAndEnter();
            var pad = Gamepad.current ?? CreateTestDevice<Gamepad>();
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
            object[] choices = Enumerable.Range(0, 10).Select(index => (object)$"选项 {index + 1}：继续前往目的地，途中留意同伴和任务线索。这条长选项需要自动换行。").ToArray();
            Pal3.Instance.Execute(new DialogueAddSelectionsCommand(choices));
            yield return null;
            yield return null;
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var view = Field(dialogue, "_view");
            Assert.That((float)Field(view, "_content"), Is.GreaterThan((float)Field(view, "_height")));
            for (int index = 1; index < choices.Length; index++)
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadDown));
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
            }
            Assert.That((int)Field(view, "_focus"), Is.EqualTo(9));
            Assert.That((float)Field(view, "_offset"), Is.GreaterThan(0));
            yield return TapDialogueChoice(dialogue, 9);
            Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.EqualTo(9));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TimedDialogueKeepsItsWarningColorAndResetClearsTimer()
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("请及时选择。"));
            yield return Wait(() => DialogueTimerVisible(dialogue), "visible timer");
            var bar = DialogueElement(dialogue, "_remaining");
            var initial = bar.style.backgroundColor.value;
            dialogue.Update(3.2f);
            dialogue.Present();
            Assert.That(bar.style.backgroundColor.value, Is.Not.EqualTo(initial));
            Assert.That(DialogueElement(dialogue, "_seconds").style.color.value, Is.EqualTo(bar.style.backgroundColor.value));
            dialogue.Execute(new ResetGameStateCommand());
            Assert.That(DialogueTimerVisible(dialogue), Is.False);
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
                nameof(ExplicitBattleMusicRestoresSceneAfterReplacingScriptAndRespectsLaterOverrides),
                nameof(World3DAnd2DLoopSfxMuteAcrossCombatGameOverAndVideoPreserveUserMute),
                nameof(VideoMusicRealMovieRestartsSceneAndScriptSourcesAndPreservesLease),
                nameof(VideoMusicNewCueNoneAndResetSupersedeTheOldMovieSnapshot),
                nameof(VideoReentrancyOldExitCannotRetireTheSecondMovieOrConsumeItsMusicSnapshot),
#if PAL3
                nameof(SceneCompletionMiniGameAudioReleasesLoopsAndPreservesNewMusicCommands),
                nameof(PcmFiniteSoundReusesExpiredSilentSlotButKeepsPausedDspVoice),
                nameof(EncampAudioFiveRealRecoveriesShareOneDecodeAndStealOnlyTheOldestOfFourSlots),
                nameof(EncampAudioCanceledLoadsAndStaleLoopLeasesCannotRetireTheReplacementOwner),
#elif PAL3A
                nameof(PcmStopInvalidatesColdLoopAndAllowsImmediateWarmReplay),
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

        private static void AssertQaAudioMuted()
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

        private static void MuteQaVideoPlayback()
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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LeaderSwitchAfterResetIgnoresInputUntilTheNextScene()
        {
            yield return BootAndEnter();
            var gameplay = Get<GamePlay.PlayerGamePlayManager>();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null);
            Assert.DoesNotThrow(() => gameplay.Execute(new SwitchPlayerActorRequest()));
            Assert.DoesNotThrow(() => gameplay.Execute(new PlayerInteractionRequest()));
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null);
        }

        private static IEnumerator BootAndEnter()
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

        private static IEnumerator ActivatePoint(Vector2 point, string input)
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

        private static int[] GetRightStickBindings(InputAction move) => Enumerable.Range(0, move.bindings.Count)
            .Where(index => move.bindings[index].effectivePath?.StartsWith("<Gamepad>/rightStick/", StringComparison.OrdinalIgnoreCase) == true)
            .ToArray();

        private static float DialogueOpacity(object dialogue) =>
            (float)dialogue.GetType().GetProperty("Opacity", Members).GetValue(dialogue);

        private static string DialogueSpeaker(object dialogue) =>
            ((UnityEngine.UIElements.Label)Field(Field(dialogue, "_view"), "_name")).text;

        private static UnityEngine.UIElements.Label DialogueBody(object dialogue) =>
            (UnityEngine.UIElements.Label)Field(Field(dialogue, "_view"), "_body");

        private static IList DialogueRows(object dialogue) => (IList)Field(Field(dialogue, "_view"), "_buttons");

        private static IEnumerator TapDialogueChoice(object dialogue, int index)
        {
            var band = (UnityEngine.UIElements.VisualElement)Field(DialogueRows(dialogue)[index], "Band");
            yield return Wait(() => band.worldBound.width > 0, "choice layout");
            var hud = (UI.Field.FieldHud)Field(Field(dialogue, "_view"), "_hud");
            yield return ActivatePoint(hud.ScreenPoint(band.worldBound.center), "touch");
        }

        private static object Field(object target, string name) => target.GetType().GetField(name, Members).GetValue(target);

        private static object Call(object target, string name, params object[] args)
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

        private static T Get<T>() => ServiceLocator.Instance.Get<T>();

        private static IEnumerator Wait(Func<bool> predicate, string message)
        {
            float deadline = Time.realtimeSinceStartup + 45;
            while (!predicate() && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(predicate(), Is.True, message);
        }

        private static Action SetRenderSize(Vector2Int size)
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

        private static UnityEngine.UIElements.VisualElement NewStoryRow() => TitleRow(UI.Title.TitleAction.NewGame);

        private static UnityEngine.UIElements.VisualElement TitleRow(UI.Title.TitleAction action)
        {
            var title = Field(Get<UI.MainMenu>(), "_titleScreen");
            return (UnityEngine.UIElements.VisualElement)((IDictionary)Field(title, "_rows"))[action];
        }

        private static IEnumerator ClickNewStory() => ClickTitleRow(UI.Title.TitleAction.NewGame);

        private static IEnumerator ClickTitleRow(UI.Title.TitleAction action)
        {
            yield return Wait(() => TitleRow(action)?.worldBound.width > 0, action + " title row");
            var row = TitleRow(action);
            var point = row.worldBound.center * (Screen.height / row.panel.visualTree.worldBound.height);
            yield return ActivatePoint(new Vector2(point.x, Screen.height - point.y), "mouse");
        }

        private static void Capture(string name)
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
