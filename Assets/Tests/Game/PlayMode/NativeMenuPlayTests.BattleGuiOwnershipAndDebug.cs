// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.ExceptionServices;
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using global::Pal3.ResourceBrowser;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using UnityEngine.UIElements;
    using BattlePresentation = global::Pal3.Battle.Presentation;
    using Model = global::Pal3.Battle;
    using Object = UnityEngine.Object;
    using UiImage = UnityEngine.UI.Image;

    public sealed partial class NativeMenuPlayTests
    {
#if UNITY_EDITOR
        // Detached IMGUI runner for PlayMode tests that preserves GUIUtility.hotControl
        // across events without masking leaked captures on MouseUp.
        private sealed class RuntimePersistentGuiHarness : IDisposable
        {
            private sealed class Owner : ScriptableObject
            {
            }

            private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            private const BindingFlags StaticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

            private static readonly Type PanelType = typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.Panel", true);
            private static readonly MethodInfo CreatePanel = PanelType.GetMethod("CreateEditorPanel", StaticFlags, null, new[]
            {
                typeof(ScriptableObject),
            }, null);

            private static readonly PropertyInfo VisualTree = PanelType.GetProperty("visualTree", InstanceFlags);
            private static readonly MethodInfo DoOnGui = typeof(IMGUIContainer).GetMethod("DoOnGUI", InstanceFlags, null, new[]
            {
                typeof(Event),
                typeof(Matrix4x4),
                typeof(Rect),
                typeof(bool),
                typeof(Rect),
                typeof(Action),
                typeof(bool),
            }, null);

            private readonly ScriptableObject _owner;
            private readonly IDisposable _panel;
            private readonly VisualElement _tree;
            private readonly IMGUIContainer _container;
            private readonly Action _draw;
            private RenderTexture _renderTarget;
            private Event _input;
            private bool _editingTextField;
            private bool _disposed;
            private int _keyboardControl;
            private int _hotControl;

            public int HotControl => _hotControl;

            public RenderTexture RenderTarget => _renderTarget;

            public RuntimePersistentGuiHarness(Action draw)
            {
                _owner = ScriptableObject.CreateInstance<Owner>();
                _panel = (IDisposable)CreatePanel.Invoke(null, new object[]
                {
                    _owner,
                });
                _tree = (VisualElement)VisualTree.GetValue(_panel);
                _draw = () =>
                {
                    GUI.skin = UnityEditor.EditorGUIUtility.GetBuiltinSkin(UnityEditor.EditorSkin.Game);
                    Event.current.mousePosition = _input.mousePosition;
                    Event.current.delta = _input.delta;
                    Event.current.button = _input.button;
                    Event.current.keyCode = _input.keyCode;
                    draw();
                };
                _container = new IMGUIContainer(_draw)
                {
                    contextType = ContextType.Editor,
                    cullingEnabled = false,
                };
                _tree.Add(_container);
            }

            public void Paint(Vector2 size)
            {
                Run(new Event
                {
                    type = EventType.Layout,
                }, size);
                Run(new Event
                {
                    type = EventType.Repaint,
                }, size);
            }

            public void SendEvent(Event input, Vector2 size)
            {
                if (input.type is not (EventType.Layout or EventType.Repaint))
                {
                    Run(new Event
                    {
                        type = EventType.Layout,
                        mousePosition = input.mousePosition,
                    }, size);
                }

                Run(input, size);
            }

            public void RunOutsidePass(Action action)
            {
                int previousHotControl = GUIUtility.hotControl;
                try
                {
                    GUIUtility.hotControl = _hotControl;
                    action();
                }
                finally
                {
                    _hotControl = GUIUtility.hotControl;
                    GUIUtility.hotControl = previousHotControl;
                }
            }

            private static bool IsPointer(Event input) => input.isMouse || input.type == EventType.ScrollWheel;

            private void Run(Event input, Vector2 size)
            {
                _tree.style.width = _container.style.width = size.x;
                _tree.style.height = _container.style.height = size.y;
                bool graphics = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
                if (graphics)
                    EnsureTarget(size);
                var layout = new Rect(Vector2.zero, size);
                Event previousEvent = Event.current;
                RenderTexture previousTarget = graphics ? RenderTexture.active : null;
                Application.logMessageReceived += AllowCursorRectWithoutWindow;
                try
                {
                    _input = new Event(input);
                    Event.current = input;
                    if (graphics)
                    {
                        RenderTexture.active = _renderTarget;
                        GL.PushMatrix();
                    }

                    try
                    {
                        if (graphics)
                        {
                            GL.Viewport(layout);
                            GL.LoadPixelMatrix(0, size.x, size.y, 0);
                            if (input.type == EventType.Repaint)
                                GL.Clear(true, true, Color.black);
                        }

                        Vector2 offset = IsPointer(_input) ? -_input.mousePosition : Vector2.zero;
                        bool previousEditing = UnityEditor.EditorGUIUtility.editingTextField;
                        int previousKeyboardControl = GUIUtility.keyboardControl;
                        int previousHotControl = GUIUtility.hotControl;
                        try
                        {
                            UnityEditor.EditorGUIUtility.editingTextField = _editingTextField;
                            GUIUtility.keyboardControl = _keyboardControl;
                            GUIUtility.hotControl = _hotControl;
                            DoOnGui.Invoke(_container, new object[]
                            {
                                input,
                                Matrix4x4.Translate(offset),
                                new Rect(offset, size),
                                false,
                                layout,
                                _draw,
                                true,
                            });
                        }
                        finally
                        {
                            _editingTextField = UnityEditor.EditorGUIUtility.editingTextField;
                            _keyboardControl = GUIUtility.keyboardControl;
                            _hotControl = GUIUtility.hotControl;
                            UnityEditor.EditorGUIUtility.editingTextField = previousEditing;
                            GUIUtility.keyboardControl = previousKeyboardControl;
                            GUIUtility.hotControl = previousHotControl;
                        }
                    }
                    finally
                    {
                        if (graphics)
                            GL.PopMatrix();
                    }
                }
                catch (TargetInvocationException exception) when (exception.InnerException is ExitGUIException)
                {
                }
                catch (TargetInvocationException exception) when (exception.InnerException != null)
                {
                    ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                }
                finally
                {
                    Application.logMessageReceived -= AllowCursorRectWithoutWindow;
                    Event.current = previousEvent;
                    if (graphics)
                        RenderTexture.active = previousTarget;
                }
            }

            private void EnsureTarget(Vector2 size)
            {
                int width = Mathf.Max(1, Mathf.CeilToInt(size.x));
                int height = Mathf.Max(1, Mathf.CeilToInt(size.y));
                if (_renderTarget != null && _renderTarget.width == width && _renderTarget.height == height)
                    return;
                ReleaseTarget();
                _renderTarget = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
                _renderTarget.Create();
            }

            private static void AllowCursorRectWithoutWindow(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Error && message == "EditorGUIUtility.AddCursorRect called outside an editor OnGUI")
                    LogAssert.Expect(type, message);
            }

            private void ReleaseTarget()
            {
                if (_renderTarget == null)
                    return;
                _renderTarget.Release();
                Object.DestroyImmediate(_renderTarget);
                _renderTarget = null;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;
                _container.RemoveFromHierarchy();
                _container.Dispose();
                _panel.Dispose();
                Object.DestroyImmediate(_owner);
                ReleaseTarget();
            }
        }
#endif

        private uint PrepareRuntimeBattleField(GameStateManager states)
        {
#if PAL3
            GameScene scene = Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            GameScene scene = Get<SceneManager>().LoadScene("m01", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            var nav = scene.GetTilemap().GetLayer(0);
            int tile = Array.FindIndex(nav.Tiles, item => item.IsWalkable());
            Assert.That(tile, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile % nav.Width, tile / nav.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<MainMenu>().HideMenu();
            Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

            return Get<GameResourceProvider>().GetCombatActorInfos().Values
                .Where(info => info.Type != CombatActorType.MainActor &&
                    !string.IsNullOrEmpty(info.ModelId) &&
                    info.NormalAttackModeId != 0)
                .OrderBy(info => info.Id)
                .First().Id;
        }

        private static void MuteRuntimeBattleAudio(BattleManager manager)
        {
            var preview = (BattlePreview)Field(manager, "_view");
            if (preview != null)
            {
                preview.Audio.PlaybackEnabled = false;
                preview.Effects.AudioPlaybackEnabled = false;
            }

            AudioListener.pause = true;
            AudioListener.volume = 0f;
        }

        private static void DefeatAllBattleAllies(Model.BattleSession session)
        {
            var rawActors = (IEnumerable)Field(session, "_actors");
            foreach (object rawActor in rawActors)
            {
                var initial = (Model.BattleParticipant)rawActor.GetType().GetField("Initial").GetValue(rawActor);
                if (initial.Side == Model.BattleSide.Ally)
                {
                    rawActor.GetType().GetField("Hp").SetValue(rawActor, 0);
                    rawActor.GetType().GetField("Alive").SetValue(rawActor, false);
                    rawActor.GetType().GetField("ModelAlive").SetValue(rawActor, false);
                }
            }

            for (int step = 0; step < 300 && session.Status == Model.BattleSessionStatus.Running; step++)
                session.Step();

            Assert.That(session.Status, Is.EqualTo(Model.BattleSessionStatus.Completed));
        }

        private static Rect GetAutomaticToggleRect() =>
            (Rect)typeof(BattleGameOverlay)
                .GetMethod("AutomaticToggleRect", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, null);

        private static Type GetDebugLogManagerType()
        {
            Type type = Type.GetType("IngameDebugConsole.DebugLogManager, IngameDebugConsole.Runtime", throwOnError: false);
            Assert.That(type, Is.Not.Null, "IngameDebugConsole.DebugLogManager type must be loaded.");
            return type;
        }

        private static MonoBehaviour GetDebugLogManager()
        {
            Type type = GetDebugLogManagerType();
            var instance = (MonoBehaviour)type
                .GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)
                .GetValue(null);
            Assert.That(instance, Is.Not.Null, "IngameDebugConsole DebugLogManager.Instance must exist in runtime scene.");
            return instance;
        }

        private static bool IsDebugLogWindowVisible(MonoBehaviour debugConsole) =>
            (bool)GetDebugLogManagerType()
                .GetProperty("IsLogWindowVisible", BindingFlags.Instance | BindingFlags.Public)
                .GetValue(debugConsole);

        private static CanvasGroup GetDebugLogWindowCanvasGroup(MonoBehaviour debugConsole) =>
            (CanvasGroup)GetDebugLogManagerType()
                .GetField("logWindowCanvasGroup", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(debugConsole);

        private static void ShowDebugLogWindow(MonoBehaviour debugConsole) =>
            GetDebugLogManagerType()
                .GetMethod("ShowLogWindow", BindingFlags.Instance | BindingFlags.Public)
                .Invoke(debugConsole, null);

        private static void HideDebugLogWindow(MonoBehaviour debugConsole) =>
            GetDebugLogManagerType()
                .GetMethod("HideLogWindow", BindingFlags.Instance | BindingFlags.Public)
                .Invoke(debugConsole, null);

        private static void AssertDebugPresentationBelowConsole(
            BattleGameOverlay overlay,
            MonoBehaviour debugConsole,
            Texture expectedTexture,
            Rect expectedRect, Rect? expectedUv = null)
        {
            Canvas consoleCanvas = debugConsole.GetComponent<Canvas>();
            CanvasGroup consoleGroup = GetDebugLogWindowCanvasGroup(debugConsole);
            Assert.That(consoleCanvas, Is.Not.Null, "IngameDebugConsole must render through a UGUI Canvas.");
            Assert.That(consoleCanvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(consoleCanvas.sortingOrder, Is.EqualTo(1001));
            Assert.That(IsDebugLogWindowVisible(debugConsole), Is.True);
            Assert.That(consoleGroup, Is.Not.Null);
            Assert.That(consoleGroup.alpha, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(consoleGroup.blocksRaycasts, Is.True);

            Canvas debugCanvas = overlay.DebugPresentationCanvas;
            UiImage debugBackdrop = overlay.DebugPresentationBackdrop;
            RawImage debugImage = overlay.DebugPresentationImage;
            Assert.That(debugCanvas, Is.Not.Null, "Paused battle debug presentation must own a ScreenSpaceOverlay Canvas.");
            Assert.That(debugCanvas.gameObject.activeInHierarchy, Is.True);
            Assert.That(debugCanvas.enabled, Is.True);
            Assert.That(debugCanvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(debugCanvas.sortingOrder, Is.LessThan(consoleCanvas.sortingOrder),
                "Battle debug presentation Canvas must sort strictly below IngameDebugConsole.");
            Assert.That(debugCanvas.GetComponent<GraphicRaycaster>(), Is.Null,
                "Battle debug presentation Canvas must not intercept console raycasts.");

            Assert.That(debugBackdrop, Is.Not.Null);
            Assert.That(debugBackdrop.color, Is.EqualTo(Color.black));
            Assert.That(debugBackdrop.raycastTarget, Is.False);
            Assert.That(debugBackdrop.rectTransform.anchorMin, Is.EqualTo(Vector2.zero));
            Assert.That(debugBackdrop.rectTransform.anchorMax, Is.EqualTo(Vector2.one));

            Assert.That(debugImage, Is.Not.Null);
            Assert.That(debugImage.raycastTarget, Is.False);
            Assert.That(debugImage.uvRect, Is.EqualTo(expectedUv ?? new Rect(0, 0, 1, 1)));
            Assert.That(debugImage.transform.GetSiblingIndex(), Is.GreaterThan(debugBackdrop.transform.GetSiblingIndex()));
            Assert.That(debugImage.texture, Is.SameAs(expectedTexture));
            Assert.That(debugImage.enabled, Is.EqualTo(expectedTexture != null));

            (Vector2 expectedMin, Vector2 expectedMax) = BattleGameOverlay.ViewportAnchors(expectedRect, Screen.width, Screen.height);
            Assert.That(debugImage.rectTransform.anchorMin.x, Is.EqualTo(expectedMin.x).Within(1e-4f));
            Assert.That(debugImage.rectTransform.anchorMin.y, Is.EqualTo(expectedMin.y).Within(1e-4f));
            Assert.That(debugImage.rectTransform.anchorMax.x, Is.EqualTo(expectedMax.x).Within(1e-4f));
            Assert.That(debugImage.rectTransform.anchorMax.y, Is.EqualTo(expectedMax.y).Within(1e-4f));
        }

        private static void AssertDebugPresentationHidden(BattleGameOverlay overlay)
        {
            if (overlay.DebugPresentationCanvas != null)
            {
                Assert.That(overlay.DebugPresentationCanvas.enabled, Is.False,
                    "Battle debug presentation Canvas must disable when normal battle presentation resumes.");
                Assert.That(overlay.DebugPresentationCanvas.gameObject.activeInHierarchy, Is.False);
            }

            if (overlay.DebugPresentationImage != null)
            {
                Assert.That(overlay.DebugPresentationImage.enabled, Is.False);
                Assert.That(overlay.DebugPresentationImage.texture, Is.Null,
                    "Hidden debug presentation must release its reference to the prepared battle RenderTexture.");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RuntimeBattleReusesMetalCameraWithoutKeepingThePreviewSceneActive()
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Metal)
                Assert.Ignore("MetalFX requires the Metal backend.");
            yield return CheckBattleCameraReuse(UpscalingMethod.MetalFXSpatial);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RuntimeBattleReusesStpCameraAndResetsEachEncounter()
        {
            yield return CheckBattleCameraReuse(UpscalingMethod.STP);
        }

        private IEnumerator CheckBattleCameraReuse(UpscalingMethod method)
        {

            yield return BootAndEnter();
            using var roomCache = new RoomCacheScope();
            var manager = Get<BattleManager>();
            var states = Get<GameStateManager>();
            var coordinator = Get<BattleCoordinator>();
            var original = manager.Progress.Capture();
            var settings = Get<GameSettings>();
            var rendering = Get<RenderingSettingsManager>();
            var upscaling = rendering.Upscaling;
            IUpscalerContext WorldSpatial() => ((UpscalingController.MetalFXContexts)Field(upscaling, "_worldMetalFX")).Spatial;
            IUpscalerContext BattleSpatial() => ((UpscalingController.MetalFXContexts)Field(upscaling, "_battleMetalFX")).Spatial;

            var previousMethod = settings.Upscaling;
            var previousQuality = settings.UpscalingQuality;
            bool combat = settings.IsTurnBasedCombatEnabled;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var worldCamera = UnityEngine.Camera.main;
            var previousTarget = worldCamera.targetTexture;
            var target = new RenderTexture(800, 600, 24);
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
                uint enemy = PrepareRuntimeBattleField(states);
                worldCamera.targetTexture = target;
                settings.UpscalingQuality = UpscalingQuality.Quality;
                settings.Upscaling = method;
                yield return null;
                yield return null;
                Assert.That(upscaling.IsReady, Is.True);
                if (!string.IsNullOrEmpty(upscaling.UnavailableReason(method)))
                    Assert.Ignore(upscaling.UnavailableReason(method));
                Assert.That(upscaling.EffectiveMethod, Is.EqualTo(method));
                bool spatial = method == UpscalingMethod.MetalFXSpatial;
                worldCamera.Render();
                IUpscalerContext previousContext = null;
                UnityEngine.Camera previous = null;
                for (int encounter = 0; encounter < 2; encounter++)
                {
                    Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                    MuteRuntimeBattleAudio(manager);
                    var preview = (BattlePreview)Field(manager, "_view");
                    var camera = (UnityEngine.Camera)Field(preview.View, "_camera");
                    var scene = preview.View.Root.scene;
                    Assert.That(camera.gameObject.scene, Is.EqualTo(scene));
                    Assert.That(camera.gameObject.activeInHierarchy, Is.True);
                    if (encounter > 0)
                        Assert.That(camera, Is.SameAs(previous));
                    previous = camera;
                    bool reset = false;
                    void ObserveReset(ScriptableRenderContext context, UnityEngine.Camera source)
                    {
                        if (source == camera)
                            reset = source.GetUniversalAdditionalCameraData().resetHistory;
                    }
                    RenderPipelineManager.beginCameraRendering += ObserveReset;
                    try
                    {
                        preview.View.Render(800, 600);
                    }
                    finally
                    {
                        RenderPipelineManager.beginCameraRendering -= ObserveReset;
                    }
                    Assert.That(reset, Is.True, "Each encounter must discard the previous battle image.");
                    if (!spatial)
                    {
                        var current = (IUpscalerContext)Field(upscaling, "_reportedContext");
                        Assert.That(current, Is.Not.Null);
                        Assert.That(camera.GetUniversalAdditionalCameraData().history.GetHistoryForRead<TaaHistory>(), Is.Not.Null);
                        if (encounter > 0)
                            Assert.That(current, Is.SameAs(previousContext));
                        previousContext = current;
                    }
                    else
                    {
                        yield return null;
                        var world = WorldSpatial();
                        Assert.That(world, Is.Not.Null);
                        int lastWorldFrame = world.lastUsedFrame;
                        yield return null;
                        Assert.That(world.lastUsedFrame, Is.GreaterThan(lastWorldFrame));
                    }
                    Call(coordinator, "CancelActiveBattle", true, true);
                    states.TryGoToState(GameState.Gameplay);
                    yield return null;
                    Assert.That(camera != null, Is.True);
                    Assert.That(camera.gameObject.activeSelf, Is.False);
                    Assert.That(camera.enabled, Is.False);
                    Assert.That(camera.targetTexture, Is.Null);
                    Assert.That(camera.gameObject.scene, Is.Not.EqualTo(scene));
                    Assert.That(camera.gameObject.scene.isLoaded, Is.True);
                    Assert.That(camera.GetUniversalAdditionalCameraData().history.GetHistoryForRead<TaaHistory>(), Is.Null);
                    if (spatial)
                    {
                        var battle = BattleSpatial();
                        Assert.That(battle, Is.Not.Null);
                        int lastBattleFrame = battle.lastUsedFrame;
                        yield return null;
                        Assert.That(battle.lastUsedFrame, Is.GreaterThan(lastBattleFrame));

                        int trimmedFrame = battle.lastUsedFrame;
                        if (encounter == 0)
                            Call(Pal3.Instance, "OnLowMemory");
                        else
                        {
                            // Simulate a window-only resize and detect a refresh even within this frame.
                            var display = Display.main;
                            typeof(RenderingSettingsManager).GetField("_displaySize", Members).SetValue(rendering,
                                (display.systemWidth, display.systemHeight, Screen.width + 1, Screen.height));
                            trimmedFrame = Time.frameCount - 1;
                            battle.lastUsedFrame = trimmedFrame;
                            rendering.Update(0f);
                        }
                        Assert.That(WorldSpatial(), Is.Null);
                        Assert.That(BattleSpatial(), Is.Null);
                        worldCamera.Render();
                        Assert.That(WorldSpatial(), Is.Not.Null);
                        Assert.That(BattleSpatial(), Is.Null);
                        yield return null;
                        Assert.That(battle.lastUsedFrame, Is.EqualTo(trimmedFrame));
                    }
                }
                settings.Upscaling = UpscalingMethod.Basic;
                yield return null;
                Assert.That(WorldSpatial(), Is.Null);
                Assert.That(BattleSpatial(), Is.Null);
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, true);
                manager.ExitBattle();
                manager.Progress.Restore(original);
                worldCamera.targetTexture = previousTarget;
                target.Release();
                Object.Destroy(target);
                settings.IsTurnBasedCombatEnabled = combat;
                settings.IsAutomaticCombatEnabled = automatic;
                settings.Upscaling = previousMethod;
                settings.UpscalingQuality = previousQuality;
                Get<MainMenu>().HideMenu();
                states.TryGoToState(GameState.Gameplay);
            }
        }

#if UNITY_EDITOR
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleRepeatAfterFormationWaitsForReturningAlly()
        {
            yield return BootAndEnter();
            var manager = Get<BattleManager>();
            var states = Get<GameStateManager>();
            var settings = Get<GameSettings>();
            bool combat = settings.IsTurnBasedCombatEnabled;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var original = manager.Progress.Capture();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
                uint enemy = PrepareRuntimeBattleField(states);
                var saved = manager.Progress.Capture();
                saved.AiProfiles.Clear();
                manager.Progress.Restore(saved);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                var session = manager.Session;
                var overlay = (BattleGameOverlay)Field(manager, "_overlay");

                // Both allies start with full gauges in a successful ambush.
                var allies = session.Actors.Where(actor => actor.Side == Model.BattleSide.Ally).ToArray();
                var live = (IDictionary)Field(session, "_byId");
                SetFormationTestControllerReady(session, live, allies[0].Id);
                object second = live[allies[1].Id];
                second.GetType().GetField("Gauge", Members).SetValue(second, Model.BattleSession.FullGauge);
                second.GetType().GetField("Ready", Members).SetValue(second, true);
                Call(overlay, "LateUpdate");
                var hud = (BattleHudView)Field(overlay, "_hud");
                Assert.That(hud.Presenter.BeginFormation(), Is.True);
                Assert.That(hud.Presenter.MoveFormation(allies[0].Id, allies[1].Slot), Is.True);
                Assert.That(hud.Presenter.CommitFormation(), Is.True);

                // Closing immediately spends the first ally's turn while the second is still moving.
                Assert.That(session.PendingInputActor, Is.EqualTo(allies[1].Id));
                Assert.That(session.WaitingActor, Is.Null);
                Call(overlay, "OnGamepad", new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Repeat));
                manager.Update(0f);
                Assert.That(session.Inputs.Any(i => i.Kind == Model.BattleInputKind.AiRepeat), Is.False);
                for (int tick = 0; tick < 300 && session.WaitingActor == null; tick++)
                {
                    session.Step();
                }
                Assert.That(session.WaitingActor, Is.EqualTo(allies[1].Id));
                manager.Update(0f);
                Assert.That(session.Inputs.Single(i => i.Kind == Model.BattleInputKind.AiRepeat).Actor, Is.EqualTo(allies[1].Id));
            }
            finally
            {
                Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                manager.ExitBattle();
                manager.Progress.Restore(original);
                settings.IsTurnBasedCombatEnabled = combat;
                settings.IsAutomaticCombatEnabled = automatic;
                Get<MainMenu>().HideMenu();
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleRepeatDuringGaugeWaitRunsOnceForTheNextManualAlly() =>
            CheckQueuedRepeatDuringHurt(KeyCode.None);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleRepeatDuringGaugeWaitYieldsToManualTargetSelection() =>
            CheckQueuedRepeatDuringHurt(KeyCode.Return);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleRepeatDuringGaugeWaitYieldsToCommandCycling() =>
            CheckQueuedRepeatDuringHurt(KeyCode.Tab);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleRepeatPressedDuringHurtWaitsForTheSameAlly() =>
            CheckQueuedRepeatDuringHurt(KeyCode.None, RepeatGesture.DuringHurt);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleRepeatPressedDuringHurtYieldsToManualTargetSelection() =>
            CheckQueuedRepeatDuringHurt(KeyCode.Return, RepeatGesture.DuringHurt);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleRepeatDuringHurtYieldsToStickTurnWithoutRecentering() =>
            CheckQueuedRepeatDuringHurt(KeyCode.None, RepeatGesture.TurnStick);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleRepeatDuringHurtRetiresEarlierMousePress() =>
            CheckQueuedRepeatDuringHurt(KeyCode.None, RepeatGesture.MouseThenKeyboard);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleRepeatDuringHurtRetiresEarlierTouchPress() =>
            CheckQueuedRepeatDuringHurt(KeyCode.None, RepeatGesture.TouchThenGamepad);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleRepeatPressedDuringHurtReplacesTargetSelection() =>
            CheckQueuedRepeatDuringHurt(KeyCode.None, RepeatGesture.FromTargets);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleRepeatRetiresDragFromItemDescription() =>
            CheckQueuedRepeatDuringHurt(KeyCode.None, RepeatGesture.FromItems);

        private enum RepeatGesture
        {
            FromItems,
            FromTargets,
            BeforeHurt,
            DuringHurt,
            TurnStick,
            MouseThenKeyboard,
            TouchThenGamepad
        }

        private IEnumerator CheckQueuedRepeatDuringHurt(KeyCode manualKey, RepeatGesture gesture = RepeatGesture.BeforeHurt)
        {
            yield return BootAndEnter();
            var manager = Get<BattleManager>();
            var states = Get<GameStateManager>();
            var settings = Get<GameSettings>();
            bool combat = settings.IsTurnBasedCombatEnabled;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var original = manager.Progress.Capture();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
                uint enemy = PrepareRuntimeBattleField(states);
                var saved = manager.Progress.Capture();
                saved.AiProfiles.Clear();
                saved.AiProfiles[0] = 47;
                manager.Progress.Restore(saved);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var session = manager.Session;
                Call(overlay, "LateUpdate");
                using var gui = new RuntimePersistentGuiHarness(() => Call(overlay, "OnGUI"));
                Vector2 size = new(Screen.width, Screen.height);
                gui.Paint(size);
                Assert.That(session.WaitingActor, Is.Null);
                Assert.That(session.HasAutomaticAlly, Is.True);
                Assert.That(session.AreActiveAlliesAutomatic, Is.False);
                void PressRepeat()
                {
                    gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.R }, size);
                    gui.SendEvent(new Event { type = EventType.KeyUp, keyCode = KeyCode.R }, size);
                }

                if (gesture == RepeatGesture.BeforeHurt)
                {
                    if (manualKey == KeyCode.None)
                    {
                        // The presenter has no controller during gauge wait.
                        // Each cancel device must still be able to retract R.
                        var keyboard = CreateTestDevice<UnityEngine.InputSystem.Keyboard>();
                        try
                        {
                            gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.R }, size);
                            Assert.That(manager.HasQueuedRepeat, Is.True);
                            gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape }, size);
                            Assert.That(manager.HasQueuedRepeat, Is.False);
                        }
                        finally
                        {
                            // No R key-up arrives when the keyboard disconnects.
                            UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);
                        }
                        PressRepeat();
                        Assert.That(manager.HasQueuedRepeat, Is.True);
                        gui.SendEvent(new Event { type = EventType.MouseDown, button = 1, mousePosition = size * .5f }, size);
                        gui.SendEvent(new Event { type = EventType.MouseUp, button = 1, mousePosition = size * .5f }, size);
                        Assert.That(manager.HasQueuedRepeat, Is.False);
                        Call(overlay, "OnGamepad", new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Repeat));
                        Assert.That(manager.HasQueuedRepeat, Is.True);
                        Call(overlay, "OnGamepad", new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel));
                        Assert.That(manager.HasQueuedRepeat, Is.False);
                    }
                    PressRepeat();
                }
                Assert.That(session.Inputs.Any(i => i.Kind == Model.BattleInputKind.AiRepeat), Is.False);
                string NextController()
                {
                    for (int i = 0; i < 5000 && session.WaitingActor == null && session.Status == Model.BattleSessionStatus.Running; i++)
                    {
                        session.Step();
                    }
                    Assert.That(session.WaitingActor, Is.Not.Null.And.Not.EqualTo("party:0"));
                    return session.WaitingActor;
                }

                string first = NextController();
                // An enemy hit can start in the same tick that gives control to this ally.
                object hurt = ((IDictionary)Field(session, "_byId"))[first];
                Call(session, "PushBodyBlock", hurt, false);
                hurt.GetType().GetField("HurtUntil").SetValue(hurt, checked((int)session.SimulationTick + 8));
                Assert.That(session.CanRequestAiRepeat(first), Is.False);
                manager.Update(0f);
                Assert.That(session.Inputs.Any(i => i.Kind == Model.BattleInputKind.AiRepeat), Is.False);
                var hud = (BattleHudView)Field(overlay, "_hud");
                Call(overlay, "LateUpdate");
                gui.Paint(size);
                hud.SetInputFocus(true);
                Assert.That(hud.Presenter.SetFocus("attack"), Is.True);
                Assert.That(session.WaitingActor, Is.EqualTo(first));
                if (gesture == RepeatGesture.TurnStick)
                {
                    var pad = new BattleEditorGamepadState();
                    double now = 0;
                    void Move(BattleEditorGamepadSnapshot snapshot)
                    {
                        pad.Sample(snapshot, true);
                        now += .02;
                        pad.Advance(now, true, intent => Call(overlay, "OnGamepad", intent));
                    }

                    Move(new BattleEditorGamepadSnapshot(stickY: 1));
                    Move(new BattleEditorGamepadSnapshot(stickY: 1, buttons: BattleEditorGamepadButtons.Repeat));
                    Assert.That(manager.HasQueuedRepeat, Is.True);
                    Move(new BattleEditorGamepadSnapshot(stickY: 1));
                    Move(new BattleEditorGamepadSnapshot(stickX: 1));
                    Move(new BattleEditorGamepadSnapshot());
                    Assert.That(hud.Presenter.FocusedId, Is.EqualTo("defend"));
                }
                else if (gesture is RepeatGesture.MouseThenKeyboard or RepeatGesture.TouchThenGamepad)
                {
                    bool touch = gesture == RepeatGesture.TouchThenGamepad;
                    var viewport = (BattleHudViewport)Field(hud, "_viewport");
                    var controls = (List<(string Id, Rect Rect)>)Field(hud, "_hitControls");
                    Vector2 point = viewport.ToViewport(controls.First(c => c.Id == "attack").Rect.center);
                    int pointer = touch ? 1 : 0;
                    hud.SendPointer(BattlePresentation.BattleHudIntentKind.PointerDown, pointer, point, touch);
                    Assert.That(hud.Presenter.CapturedPointerId, Is.EqualTo(pointer));
                    if (touch)
                        Call(overlay, "OnGamepad", new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Repeat));
                    else
                        PressRepeat();
                    hud.SendPointer(BattlePresentation.BattleHudIntentKind.PointerUp, pointer, point, touch);
                    Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Commands));
                }
                else if (gesture is RepeatGesture.FromTargets or RepeatGesture.FromItems)
                {
                    bool items = gesture == RepeatGesture.FromItems;
                    if (items)
                        Assert.That(hud.Presenter.SetFocus("items"), Is.True);
                    gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Return }, size);
                    Assert.That(hud.Presenter.Page, Is.EqualTo(items ? BattlePresentation.BattleHudPage.Items : BattlePresentation.BattleHudPage.Targets));
                    gui.Paint(size);
                    Vector2 start = items
                        ? Rect.NormalizedToPoint((Rect)Call(hud, "AbilityMenuViewport"), new Vector2(.5f, .9f))
                        : size * .5f;
                    gui.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = start }, size);
                    Assert.That(gui.HotControl, Is.Not.Zero);
                    Assert.That(hud.Presenter.CapturedPointerId, Is.EqualTo(items ? (int?)null : 0));
                    PressRepeat();
                    Assert.That(manager.HasQueuedRepeat, Is.True);
                    Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Commands));

                    // A drag started on the previous page must not change the new command.
                    gui.Paint(size);
                    var viewport = (BattleHudViewport)Field(hud, "_viewport");
                    var controls = (List<(string Id, Rect Rect)>)Field(hud, "_hitControls");
                    Vector2 defend = viewport.ToViewport(controls.First(c => c.Id == "defend").Rect.center);
                    gui.SendEvent(new Event { type = EventType.MouseDrag, button = 0, mousePosition = defend, delta = defend - start }, size);
                    gui.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = defend }, size);
                    Assert.That(hud.Presenter.FocusedId, Is.EqualTo("attack"));
                }
                else if (gesture == RepeatGesture.DuringHurt)
                    PressRepeat();
                Assert.That(session.Inputs.Any(i => i.Kind == Model.BattleInputKind.AiRepeat), Is.False);
                bool manualChoice = manualKey != KeyCode.None || gesture == RepeatGesture.TurnStick;
                if (!manualChoice)
                {
                    // Neither holding nor releasing the stick is a new choice.
                    hud.SendGamepadIntent(new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Navigate,
                        BattlePresentation.BattleHudDirection.Down, isRepeat: true));
                    hud.SendGamepadIntent(new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Point,
                        BattlePresentation.BattleHudDirection.Neutral));
                }
                else if (manualKey != KeyCode.None)
                {
                    gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = manualKey }, size);
                    if (manualKey == KeyCode.Return)
                        Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Targets));
                    else
                        Assert.That(hud.Presenter.FocusedId, Is.Not.EqualTo("attack"));
                }
                for (int tick = 0; tick < 100 && !session.CanRequestAiRepeat(first); tick++)
                {
                    session.Step();
                }
                Assert.That(session.CanRequestAiRepeat(first), Is.True);
                manager.Update(0f);
                if (manualChoice)
                {
                    string selection = hud.Presenter.FocusedId;
                    gui.Paint(size);
                    Assert.That(session.WaitingActor, Is.EqualTo(first));
                    Assert.That(hud.Presenter.FocusedId, Is.EqualTo(selection));
                    Assert.That(session.Inputs.Any(i => i.Kind == Model.BattleInputKind.AiRepeat), Is.False);
                    yield break;
                }
                Assert.That(session.Inputs.Single(i => i.Kind == Model.BattleInputKind.AiRepeat).Actor, Is.EqualTo(first));
                Assert.That(session.WaitingActor, Is.Null);
                for (int press = 0; press < 2; press++)
                {
                    Call(overlay, "OnGamepad", new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Repeat));
                }
                string second = NextController();
                manager.Update(0f);
                Assert.That(session.Inputs.Where(i => i.Kind == Model.BattleInputKind.AiRepeat).Select(i => i.Actor),
                    Is.EqualTo(new[] { first, second }));
                string third = NextController();
                manager.Update(0f);
                Assert.That(session.WaitingActor, Is.EqualTo(third));
            }
            finally
            {
                Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                manager.ExitBattle();
                manager.Progress.Restore(original);
                settings.IsTurnBasedCombatEnabled = combat;
                settings.IsAutomaticCombatEnabled = automatic;
                Get<MainMenu>().HideMenu();
                states.TryGoToState(GameState.Gameplay);
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GlobalAutomaticBattleAttacksWithOnlyItemPermissionAndNoItems()
        {
            yield return BootAndEnter();
            var manager = Get<BattleManager>();
            var states = Get<GameStateManager>();
            var settings = Get<GameSettings>();
            bool combat = settings.IsTurnBasedCombatEnabled;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var original = manager.Progress.Capture();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = true;
                uint enemy = PrepareRuntimeBattleField(states);
                var saved = manager.Progress.Capture();
                // F5 followed by F can leave the manual actor with only the item bit.
                foreach (PlayerActorId actor in Get<GameSystems.Team.TeamManager>().GetActorsInTeam())
                {
                    saved.AiProfiles[(int)actor] = 8;
                }
                manager.Progress.Restore(saved);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                var session = manager.Session;
                Assert.That(session.Inventory, Is.Empty);
                foreach (var actor in session.Actors.Where(actor => actor.Side == Model.BattleSide.Ally))
                {
                    Assert.That(session.GetAiProfile(actor.Id), Is.EqualTo(41));
                }

                bool AllyActed() => session.Events.Any(e => e.Kind == Model.BattleEventKind.Command &&
                    e.Source.StartsWith("party:", StringComparison.Ordinal));

                for (int tick = 0; tick < 2000 && !AllyActed() && session.Status == Model.BattleSessionStatus.Running; tick++)
                {
                    session.Step();
                }
                Assert.That(AllyActed(), Is.True);
                manager.Progress.StoreAiProfiles(session, globalAutomaticBattle: true);
                Assert.That(manager.Progress.Capture().AiProfiles, Is.EquivalentTo(saved.AiProfiles));
                Call(Field(manager, "_overlay"), "OnGamepad", new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Transport));
                Assert.That(settings.IsAutomaticCombatEnabled, Is.False);
                Assert.That(session.GetAiProfile("party:0"), Is.EqualTo(8));
            }
            finally
            {
                Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                manager.ExitBattle();
                manager.Progress.Restore(original);
                settings.IsTurnBasedCombatEnabled = combat;
                settings.IsAutomaticCombatEnabled = automatic;
                Get<MainMenu>().HideMenu();
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MixedBattleAiSupportsExplicitStopWhileManualCommandsStayAvailable()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Requires Unity Editor detached IMGUI harness.");
            yield break;
#else
            yield return BootAndEnter();
            var manager = Get<BattleManager>();
            var states = Get<GameStateManager>();
            var settings = Get<GameSettings>();
            bool combat = settings.IsTurnBasedCombatEnabled;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var original = manager.Progress.Capture();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
                uint enemy = PrepareRuntimeBattleField(states);
                var saved = manager.Progress.Capture();
                saved.AiProfiles.Clear();
                saved.AiProfiles[0] = 47;
                saved.AiProfiles[1] = 47;
                saved.AiProfiles[2] = 16;
                saved.AiProfiles[4] = 63;
                manager.Progress.Restore(saved);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                Call(overlay, "LateUpdate");
                var session = manager.Session;
                Assert.That(session.HasAutomaticAlly, Is.True);
                Assert.That(session.AreActiveAlliesAutomatic, Is.False);
                using var gui = new RuntimePersistentGuiHarness(() => Call(overlay, "OnGUI"));
                Vector2 size = new(Screen.width, Screen.height);
                gui.Paint(size);
                gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape }, size);
                Call(overlay, "OnGamepad", new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel));
                Assert.That(session.HasAutomaticAlly, Is.True);

                for (int tick = 0; tick < 5000 && session.PendingInputActor == null; tick++)
                {
                    session.Step();
                }
                string controller = session.PendingInputActor;
                Assert.That(controller, Is.Not.Null);
                var presenter = ((BattleHudView)Field(overlay, "_hud")).Presenter;
                presenter.Synchronize(session);
                presenter.Open(BattlePresentation.BattleHudPage.Items);
                gui.Paint(size);
                Vector2 point = GetAutomaticToggleRect().center;
                gui.SendEvent(new Event { type = EventType.MouseDown, button = 1, mousePosition = point }, size);
                Assert.That(presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Commands));
                gui.SendEvent(new Event { type = EventType.MouseDown, button = 1, mousePosition = point }, size);
                gui.SendEvent(new Event { type = EventType.MouseUp, button = 1, mousePosition = point }, size);
                Assert.That(session.HasAutomaticAlly, Is.True);
                presenter.Open(BattlePresentation.BattleHudPage.Items);
                gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.F5 }, size);
                Assert.That(presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Items));
                Assert.That(session.HasAutomaticAlly, Is.False);
                Assert.That(session.PendingInputActor, Is.EqualTo(controller));
                var cleared = manager.Progress.Capture();
                Assert.That(cleared.AiProfiles[0], Is.EqualTo(15));
                Assert.That(cleared.AiProfiles[1], Is.EqualTo(15));
                Assert.That(cleared.AiProfiles[2], Is.EqualTo(16));
                Assert.That(cleared.AiProfiles[4], Is.EqualTo(63));

                manager.Progress.Restore(saved);
                manager.Progress.ApplyAiProfiles(session);
                Call(overlay, "OnGamepad", new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Transport));
                Assert.That(session.HasAutomaticAlly, Is.False);
                Assert.That(session.PendingInputActor, Is.EqualTo(controller));
                Assert.That(presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Items));
                Assert.That(manager.Progress.Capture().AiProfiles, Is.EquivalentTo(cleared.AiProfiles));

                manager.Progress.Restore(saved);
                manager.Progress.ApplyAiProfiles(session);
                Assert.That(session.HasAutomaticAlly, Is.True);
                gui.Paint(size);
                gui.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = point }, size);
                gui.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = point }, size);
                Assert.That(session.HasAutomaticAlly, Is.False);
                Assert.That(session.PendingInputActor, Is.EqualTo(controller));
                Assert.That(gui.HotControl, Is.Zero);

                manager.Progress.Restore(saved);
                manager.SetAutomaticBattle(true);
                manager.Progress.StoreAiProfiles(session, globalAutomaticBattle: true);
                Assert.That(manager.Progress.Capture().AiProfiles, Is.EquivalentTo(saved.AiProfiles));

                settings.IsAutomaticCombatEnabled = false;
                Assert.That(session.GetAiProfile("party:0"), Is.EqualTo(47));
                Assert.That(session.GetAiProfile("party:2"), Is.EqualTo(16));
                Assert.That(session.AreActiveAlliesAutomatic, Is.False);
                manager.Progress.StoreAiProfiles(session, globalAutomaticBattle: false);
                Assert.That(manager.Progress.Capture().AiProfiles[0], Is.EqualTo(47));

                manager.SetAutomaticBattle(true);
                manager.SetAutomaticBattle(false);
                manager.Progress.StoreAiProfiles(session, globalAutomaticBattle: false);
                var after = manager.Progress.Capture();
                Assert.That(after.AiProfiles[0], Is.EqualTo(15));
                Assert.That(after.AiProfiles[2], Is.EqualTo(16), "Temporary global permissions must not leak into the next battle.");
                Assert.That(after.AiProfiles[3], Is.Zero);
                Assert.That(after.AiProfiles[4], Is.EqualTo(63));

                // A manual ally can attack before Start stops the other party members.
                presenter.Back();
                // Enabling global AI released the original controller. Use whoever can act now.
                for (int tick = 0; tick < 5000 && session.WaitingActor == null; tick++)
                {
                    session.Step();
                }
                controller = session.WaitingActor;
                Assert.That(controller, Is.Not.Null);
                session.SetAiProfile(controller, 1);
                session.SetAiProfile(controller == "party:0" ? "party:1" : "party:0", 33);
                // A moving target can reject the attack after the shortcut is processed.
                int nextInput = session.RecordedInputCount;
                session.RequestAiNormal(controller);
                Assert.That(session.RecordedInputCount, Is.GreaterThan(nextInput));
                Assert.That(session.Inputs[nextInput].Kind, Is.EqualTo(Model.BattleInputKind.AiNormal));
                Assert.That(session.GetAiProfile(controller), Is.Zero);
                Call(overlay, "OnGamepad", new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Transport));
                Assert.That(session.HasAutomaticAlly, Is.False);
                Assert.That(session.GetAiProfile(controller), Is.Zero);
                Assert.That(session.GetConfiguredAiProfile(controller), Is.EqualTo(1));
                manager.SetAutomaticBattle(true);
                Assert.That(session.GetAiProfile(controller), Is.EqualTo(33));
            }
            finally
            {
                Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                manager.ExitBattle();
                manager.Progress.Restore(original);
                settings.IsTurnBasedCombatEnabled = combat;
                settings.IsAutomaticCombatEnabled = automatic;
                Get<MainMenu>().HideMenu();
                states.TryGoToState(GameState.Gameplay);
            }
#endif
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RuntimeBattleAutoToggleHotControlReleasesOnCancelDebugExitAndPreservesForeign()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Requires Unity Editor detached IMGUI harness.");
            yield break;
#else
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            settings.MusicVolume = 0f;
            settings.SfxVolume = 0f;
            settings.IsTurnBasedCombatEnabled = true;
            settings.IsAutomaticCombatEnabled = false;
            try
            {
                uint enemyId = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(manager.Session, Is.Not.Null);
                MuteRuntimeBattleAudio(manager);

                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var hud = (BattleHudView)Field(overlay, "_hud");
                Assert.That(overlay, Is.Not.Null);
                Call(overlay, "LateUpdate");

                Vector2 screenSize = new(Screen.width, Screen.height);
                Rect foreignButton = new(Mathf.Max(0f, Screen.width - 110f), 8f, 100f, 32f);
                bool drawForeignButton = false;
                BattleGameOverlay activeOverlay = overlay;
                using var gui = new RuntimePersistentGuiHarness(() =>
                {
                    if (drawForeignButton)
                        GUI.Button(foreignButton, "Foreign");
                    if (activeOverlay != null && activeOverlay.enabled)
                        Call(activeOverlay, "OnGUI");
                });

                // (a) Holding mouse on the native auto-battle button then pressing Escape must release hotControl.
                manager.SetAutomaticBattle(true);
                Assert.That(manager.AutomaticBattleEnabled, Is.True);
                Assert.That(manager.Session.PendingInputActor, Is.Null);
                Rect toggleRect = GetAutomaticToggleRect();
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                int buttonHotControl = gui.HotControl;
                Assert.That(buttonHotControl, Is.Not.Zero, "Native GUI.Button must claim hotControl on MouseDown.");
                Assert.That((int)Field(overlay, "_automaticToggleHotControl"), Is.EqualTo(buttonHotControl));
                gui.RunOutsidePass(() =>
                {
                    Assert.That(overlay.OwnsAnyGuiHotControl, Is.True);
                    Assert.That(hud.CanReceiveTouch, Is.False);
                });

                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Escape,
                }, screenSize);
                Assert.That(manager.AutomaticBattleEnabled, Is.False);
                Assert.That(gui.HotControl, Is.Zero, "Cancelling automatic battle via Escape while holding the button must release hotControl.");
                Assert.That((int)Field(overlay, "_automaticToggleHotControl"), Is.Zero);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Zero);
                gui.RunOutsidePass(() => Assert.That(hud.CanReceiveTouch, Is.True));

                // (b) Holding mouse on the auto-battle button then right-clicking must also release hotControl.
                manager.SetAutomaticBattle(true);
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Not.Zero);

                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 1,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(manager.AutomaticBattleEnabled, Is.False);
                Assert.That(gui.HotControl, Is.Zero, "Cancelling automatic battle via right-click while holding the button must release hotControl.");
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Zero);

                // (c) Opening debug console while holding the auto-battle button must release hotControl.
                manager.SetAutomaticBattle(true);
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Not.Zero);

                states.EnterDebugState();
                gui.RunOutsidePass(() => Call(overlay, "Update"));
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Zero, "Entering debug state while holding the auto-battle button must release hotControl.");
                states.LeaveDebugState();
                yield return null;

                // (d) Focus loss while holding the auto-battle button must release hotControl.
                manager.SetAutomaticBattle(true);
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Not.Zero);

                gui.RunOutsidePass(() => Call(overlay, "OnApplicationFocus", false));
                Assert.That(gui.HotControl, Is.Zero, "Losing application focus while holding the auto-battle button must release hotControl.");
                gui.RunOutsidePass(() => Call(overlay, "OnApplicationFocus", true));

                // (e) Exiting battle while holding the auto-battle button must release hotControl and allow a new battle's input.
                manager.SetAutomaticBattle(true);
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Not.Zero);

                gui.RunOutsidePass(() => Call(coordinator, "CancelActiveBattle", true, false));
                Assert.That(gui.HotControl, Is.Zero, "Exiting battle while holding the auto-battle button must release hotControl.");
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Zero);
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                // Enter a fresh second battle and verify automatic toggle and HUD input recover.
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                MuteRuntimeBattleAudio(manager);
                activeOverlay = (BattleGameOverlay)Field(manager, "_overlay");
                hud = (BattleHudView)Field(activeOverlay, "_hud");
                Call(activeOverlay, "LateUpdate");
                gui.RunOutsidePass(() => Assert.That(hud.CanReceiveTouch, Is.True));

                manager.SetAutomaticBattle(true);
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Not.Zero);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(manager.AutomaticBattleEnabled, Is.False, "Fresh battle auto-battle toggle click must succeed.");
                Assert.That(gui.HotControl, Is.Zero);

                // (f) Foreign hotControl must remain untouched across overlay passes, debug entry, focus loss, and battle exit.
                manager.SetAutomaticBattle(true);
                drawForeignButton = true;
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = foreignButton.center,
                }, screenSize);
                int foreignHotControl = gui.HotControl;
                Assert.That(foreignHotControl, Is.Not.Zero);

                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Escape,
                }, screenSize);
                Assert.That(manager.AutomaticBattleEnabled, Is.True, "Foreign hotControl must prevent battle overlay from stealing Escape.");
                Assert.That(gui.HotControl, Is.EqualTo(foreignHotControl));

                states.EnterDebugState();
                gui.RunOutsidePass(() => Call(activeOverlay, "Update"));
                gui.RunOutsidePass(() => Call(activeOverlay, "OnApplicationFocus", false));
                gui.RunOutsidePass(() => Call(coordinator, "CancelActiveBattle", true, false));
                Assert.That(gui.HotControl, Is.EqualTo(foreignHotControl),
                    "Battle overlay debug, focus loss, and exit must never clear an unrelated foreign hotControl.");
                states.LeaveDebugState();

                activeOverlay = null;
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = foreignButton.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Zero);
            }
            finally
            {
                if (states.IsDebugging)
                    states.LeaveDebugState();
                Call(coordinator, "CancelActiveBattle", true, false);
                manager.ExitBattle();
                Call(Get<ScriptManager>(), "ClearScripts");
                Get<MainMenu>().HideMenu();
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.IsAutomaticCombatEnabled = previousAuto;
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                states.TryGoToState(GameState.Gameplay);
                AudioListener.pause = true;
                AudioListener.volume = 0f;
            }

            AssertQaAudioMuted();
#endif
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RuntimeBattleScrollbarHotControlReleasesAcrossDisappearanceAndRecoversInNewBattle()
        {
#if !UNITY_EDITOR
            Assert.Ignore("Requires Unity Editor detached IMGUI harness.");
            yield break;
#else
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            var inventory = Get<InventoryManager>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            settings.MusicVolume = 0f;
            settings.SfxVolume = 0f;
            settings.IsTurnBasedCombatEnabled = true;
            settings.IsAutomaticCombatEnabled = false;
            var addedItems = new List<int>();
            try
            {
                foreach (var info in Get<GameResourceProvider>().GetGameItemInfos().Values
                    .Where(item => (int)item.Type == 1)
                    .Take(20))
                {
                    int itemId = checked((int)info.Id);
                    if (inventory.TryAdd(itemId, 1))
                        addedItems.Add(itemId);
                }

                Assert.That(addedItems.Count, Is.GreaterThan(8));

                uint enemyId = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                MuteRuntimeBattleAudio(manager);

                Model.BattleSession session = manager.Session;
                session.SetAutomatic(Model.BattleSide.Ally, false);
                session.SetAutomatic(Model.BattleSide.Enemy, false);
                for (int step = 0; step < 600 && session.WaitingActor == null; step++)
                    session.Step();
                Assert.That(session.WaitingActor, Is.Not.Null);

                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var hud = (BattleHudView)Field(overlay, "_hud");
                Call(overlay, "LateUpdate");

                Vector2 screenSize = new(Screen.width, Screen.height);
                BattleGameOverlay activeOverlay = overlay;
                using var gui = new RuntimePersistentGuiHarness(() =>
                {
                    if (activeOverlay != null && activeOverlay.enabled)
                        Call(activeOverlay, "OnGUI");
                });

                // Prime _hadHudInput once, then ensure focus for batchmode runs where Application.isFocused is false.
                gui.Paint(screenSize);
                if (!Application.isFocused)
                    hud.SetInputFocus(true);

                hud.Presenter.Synchronize(session);
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Items);
                gui.Paint(screenSize);
                Assert.That((float)Field(hud, "_touchScrollLimit"), Is.GreaterThan(0f));

                Rect listRect = (Rect)Field(hud, "_touchPanel");
                Vector2 scrollbarPoint = new(listRect.xMax - 1f, listRect.center.y);

                // (a) Grab native GUI.VerticalSlider, drag, then switch page before MouseUp.
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = scrollbarPoint,
                }, screenSize);
                int scrollbarId = gui.HotControl;
                Assert.That(scrollbarId, Is.Not.Zero, "Runtime BattleGameOverlay must allow GUI.VerticalSlider to claim hotControl.");
                Assert.That((int)Field(hud, "_guiCapturedControl"), Is.Zero);
                Assert.That((int)Field(hud, "_nativeScrollbarControl"), Is.EqualTo(scrollbarId));

                gui.SendEvent(new Event
                {
                    type = EventType.MouseDrag,
                    button = 0,
                    mousePosition = scrollbarPoint + new Vector2(0f, 32f),
                }, screenSize);
                Assert.That(gui.HotControl, Is.EqualTo(scrollbarId));
                Assert.That(((Vector2)Field(hud, "_listScroll")).y, Is.GreaterThan(0f));

                gui.RunOutsidePass(() => hud.Presenter.Open(BattlePresentation.BattleHudPage.Commands));
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = scrollbarPoint + new Vector2(0f, 32f),
                }, screenSize);
                Assert.That(gui.HotControl, Is.Zero, "Switching away from Items while dragging scrollbar must release hotControl.");
                gui.RunOutsidePass(() => Assert.That(hud.CanReceiveTouch, Is.True));

                // (b) Grab scrollbar again, then enter debug state before MouseUp.
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Items);
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = scrollbarPoint,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Not.Zero);

                states.EnterDebugState();
                gui.RunOutsidePass(() => Call(overlay, "Update"));
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = scrollbarPoint,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Zero, "Entering debug state while dragging scrollbar must release hotControl.");
                states.LeaveDebugState();
                yield return null;

                gui.Paint(screenSize);
                if (!Application.isFocused)
                    hud.SetInputFocus(true);

                // (c) Grab scrollbar again, then defeat all allies so the list disappears mid-drag.
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Items);
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = scrollbarPoint,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Not.Zero);

                DefeatAllBattleAllies(session);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = scrollbarPoint,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Zero, "Defeat while dragging native scrollbar must release hotControl.");

                // (d) Exit battle and enter a fresh battle; HUD input must recover completely.
                gui.RunOutsidePass(() => Call(coordinator, "CancelActiveBattle", true, false));
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                MuteRuntimeBattleAudio(manager);
                session = manager.Session;
                session.SetAutomatic(Model.BattleSide.Ally, false);
                session.SetAutomatic(Model.BattleSide.Enemy, false);
                for (int step = 0; step < 600 && session.WaitingActor == null; step++)
                    session.Step();
                Assert.That(session.WaitingActor, Is.Not.Null);

                activeOverlay = (BattleGameOverlay)Field(manager, "_overlay");
                hud = (BattleHudView)Field(activeOverlay, "_hud");
                Call(activeOverlay, "LateUpdate");
                gui.Paint(screenSize);
                if (!Application.isFocused)
                    hud.SetInputFocus(true);

                Assert.That(gui.HotControl, Is.Zero);
                gui.RunOutsidePass(() => Assert.That(hud.CanReceiveTouch, Is.True));
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Items);
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Escape,
                }, screenSize);
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Commands),
                    "Fresh battle keyboard HUD input must recover after prior scrollbar disappearance.");
            }
            finally
            {
                if (states.IsDebugging)
                    states.LeaveDebugState();
                Call(coordinator, "CancelActiveBattle", true, false);
                manager.ExitBattle();
                foreach (int itemId in addedItems)
                    inventory.TryTake(itemId, 1);
                Call(Get<ScriptManager>(), "ClearScripts");
                Get<MainMenu>().HideMenu();
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.IsAutomaticCombatEnabled = previousAuto;
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                states.TryGoToState(GameState.Gameplay);
                AudioListener.pause = true;
                AudioListener.volume = 0f;
            }

            AssertQaAudioMuted();
#endif
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RuntimeBattleDebugPreservesPresentationPausesSimulationAndBlocksInputUntilClosed()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            MonoBehaviour debugConsole = GetDebugLogManager();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            settings.MusicVolume = 0f;
            settings.SfxVolume = 0f;
            settings.IsTurnBasedCombatEnabled = true;
            settings.IsAutomaticCombatEnabled = false;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            try
            {
                uint enemyId = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(manager.Session, Is.Not.Null);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Combat));

                var preview = (BattlePreview)Field(manager, "_view");
                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var hud = (BattleHudView)Field(overlay, "_hud");
                Model.BattleSession session = manager.Session;
                session.SetAutomatic(Model.BattleSide.Ally, false);
                session.SetAutomatic(Model.BattleSide.Enemy, true);
                for (int step = 0; step < 600 && session.WaitingActor == null; step++)
                    session.Step();
                Assert.That(session.WaitingActor, Is.Not.Null);

                // Baseline: normal active battle advances ticks, keeps game-only mute via
                // AudioListener/settings while PlaybackEnabled stays true, prepares frames,
                // paints IMGUI HUD, and keeps the debug UGUI presentation Canvas hidden.
                Assert.That(manager.CanPresent, Is.True);
                Assert.That(manager.CanAcceptInput, Is.True);
                Assert.That(preview.Audio.PlaybackEnabled, Is.True);
                Assert.That(preview.Effects.AudioPlaybackEnabled, Is.True);
                long baselineTick = session.Tick;
                manager.Update(1f / 30f);
                Assert.That(session.Tick, Is.GreaterThan(baselineTick));
                Call(overlay, "LateUpdate");
                Assert.That(Field(preview.View, "_presented"), Is.Not.Null);
                AssertDebugPresentationHidden(overlay);

                FieldInfo presentedField = typeof(ResourceModelPreview).GetField("_presented", Members);
                PropertyInfo lastViewportProperty = typeof(BattleHudView).GetProperty("LastViewport", Members);
                MethodInfo onGamepadMethod = typeof(BattleGameOverlay).GetMethod("OnGamepad", Members);

#if UNITY_EDITOR
                Vector2 screenSize = new(Screen.width, Screen.height);
                using var gui = new RuntimePersistentGuiHarness(() =>
                {
                    if (overlay != null && overlay.enabled)
                        Call(overlay, "OnGUI");
                });

                lastViewportProperty.SetValue(hud, default(Rect));
                gui.Paint(screenSize);
                Assert.That(hud.LastViewport, Is.EqualTo(BattleGameOverlay.CurrentViewport()),
                    "Normal active battle must paint its full IMGUI HUD.");
#endif

                // 1. Active combat debug via actual IngameDebugConsole ShowLogWindow/HideLogWindow:
                //    UGUI presentation stays visible strictly below console (sortingOrder < 1001),
                //    IMGUI painting is skipped, simulation/audio pause, and inputs are blocked.
                ShowDebugLogWindow(debugConsole);
                Assert.That(IsDebugLogWindowVisible(debugConsole), Is.True);
                Assert.That(states.IsDebugging, Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Combat));
                Assert.That(manager.CanPresent, Is.True, "Battle presentation must remain visible while debugging.");
                Assert.That(manager.CanAcceptInput, Is.False, "Battle input must be blocked while debugging.");

                presentedField.SetValue(preview.View, null);
                Call(overlay, "LateUpdate");
                var preparedDuringCombat = presentedField.GetValue(preview.View) as RenderTexture;
                Assert.That(preparedDuringCombat, Is.Not.Null,
                    "BattleGameOverlay.LateUpdate must keep preparing battle frames during debug instead of rendering black.");
                AssertDebugPresentationBelowConsole(overlay, debugConsole, preparedDuringCombat, BattleGameOverlay.CurrentViewport());

                var actorsBeforeDebug = session.Actors.Select(actor => (
                    actor.Id,
                    actor.Hp,
                    actor.Mp,
                    actor.Sp,
                    actor.Gauge,
                    actor.CastGauge,
                    actor.Alive)).ToArray();
                long tickBeforeDebug = session.Tick;
                long simTickBeforeDebug = session.SimulationTick;
                int inputsBeforeDebug = session.RecordedInputCount;
                BattlePresentation.BattleHudPage pageBeforeDebug = hud.Presenter.Page;
                bool autoBeforeDebug = manager.AutomaticBattleEnabled;

                for (int frame = 0; frame < 60; frame++)
                    manager.Update(1f / 30f);
                yield return null;
                yield return null;

                Assert.That(manager.IsDebugPaused, Is.True);
                Assert.That(preview.Audio.PlaybackEnabled, Is.False,
                    "Battle audio PlaybackEnabled must pause while IngameDebugConsole is open.");
                Assert.That(preview.Effects.AudioPlaybackEnabled, Is.False,
                    "Battle effects AudioPlaybackEnabled must pause while IngameDebugConsole is open.");
                Assert.That(session.Tick, Is.EqualTo(tickBeforeDebug), "Battle session tick must not advance while debugging.");
                Assert.That(session.SimulationTick, Is.EqualTo(simTickBeforeDebug), "Battle simulation tick must not advance while debugging.");
                Assert.That(session.RecordedInputCount, Is.EqualTo(inputsBeforeDebug));
                Assert.That(session.Status, Is.EqualTo(Model.BattleSessionStatus.Running));
                var actorsDuringDebug = session.Actors.Select(actor => (
                    actor.Id,
                    actor.Hp,
                    actor.Mp,
                    actor.Sp,
                    actor.Gauge,
                    actor.CastGauge,
                    actor.Alive)).ToArray();
                Assert.That(actorsDuringDebug, Is.EqualTo(actorsBeforeDebug),
                    "Actor HP, MP, SP, ATB gauge, and alive status must not change while debugging.");
                AssertDebugPresentationBelowConsole(overlay, debugConsole,
                    (Texture)presentedField.GetValue(preview.View), BattleGameOverlay.CurrentViewport());

                // Callbacks and controls must accept no input while debugging.
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm),
                });
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel),
                });
                Assert.That(session.RecordedInputCount, Is.EqualTo(inputsBeforeDebug));
                Assert.That(hud.Presenter.Page, Is.EqualTo(pageBeforeDebug));
                Assert.That(manager.AutomaticBattleEnabled, Is.EqualTo(autoBeforeDebug));
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown,
                    BattleGameOverlay.CurrentViewport().center), Is.False);

#if UNITY_EDITOR
                lastViewportProperty.SetValue(hud, default(Rect));
                gui.Paint(screenSize);
                Assert.That(hud.LastViewport, Is.EqualTo(default(Rect)),
                    "BattleGameOverlay.OnGUI must skip IMGUI painting while IngameDebugConsole is open so it cannot cover the console.");

                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Return,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Escape,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = BattleGameOverlay.CurrentViewport().center,
                }, screenSize);
                Assert.That(session.RecordedInputCount, Is.EqualTo(inputsBeforeDebug));
                Assert.That(hud.Presenter.Page, Is.EqualTo(pageBeforeDebug));
#endif

                // Closing IngameDebugConsole resumes simulation, restores PlaybackEnabled (true->false->true),
                // hides debug UGUI Canvas, and restores full IMGUI HUD painting and fresh input.
                HideDebugLogWindow(debugConsole);
                Assert.That(IsDebugLogWindowVisible(debugConsole), Is.False);
                Assert.That(states.IsDebugging, Is.False);
                Assert.That(manager.CanAcceptInput, Is.True);
                for (int frame = 0; frame < 5; frame++)
                    manager.Update(1f / 30f);
                yield return null;
                Assert.That(manager.IsDebugPaused, Is.False);
                Assert.That(preview.Audio.PlaybackEnabled, Is.True,
                    "Battle audio PlaybackEnabled must restore to true after closing debug console.");
                Assert.That(preview.Effects.AudioPlaybackEnabled, Is.True,
                    "Battle effects AudioPlaybackEnabled must restore to true after closing debug console.");
                Assert.That(session.Tick, Is.GreaterThan(tickBeforeDebug),
                    "Battle simulation must resume advancing after leaving debug state.");
                AssertDebugPresentationHidden(overlay);

#if UNITY_EDITOR
                lastViewportProperty.SetValue(hud, default(Rect));
                gui.Paint(screenSize);
                Assert.That(hud.LastViewport, Is.EqualTo(BattleGameOverlay.CurrentViewport()),
                    "Closing IngameDebugConsole must restore normal full IMGUI battle HUD painting.");
#endif

                hud.Presenter.Synchronize(session);
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Items);
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel),
                });
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Commands),
                    "Fresh battle input must recover after closing the debug console.");

                // 2. Result presentation debug + pre-muted audio (false->false->false):
                //    UGUI battle frame stays visible below console, result ticks pause, skip inputs blocked,
                //    and pre-muted audio flags remain false after closing debug console.
                DefeatAllBattleAllies(session);
                manager.Update(1f / 30f);
                Assert.That(manager.Results, Is.Not.Null);
                Assert.That(manager.Results.Completed, Is.False);

                preview.Audio.PlaybackEnabled = false;
                preview.Effects.AudioPlaybackEnabled = false;

                ShowDebugLogWindow(debugConsole);
                long resultTickBeforeDebug = manager.Results.Tick;
                int resultIndexBeforeDebug = manager.Results.Index;
                for (int frame = 0; frame < 30; frame++)
                    manager.Update(1f / 30f);
                yield return null;
                yield return null;
                Assert.That(manager.Results.Tick, Is.EqualTo(resultTickBeforeDebug),
                    "Result presentation tick must pause while debugging.");
                Assert.That(manager.Results.Index, Is.EqualTo(resultIndexBeforeDebug));
                Assert.That(preview.Audio.PlaybackEnabled, Is.False);
                Assert.That(preview.Effects.AudioPlaybackEnabled, Is.False);

                presentedField.SetValue(preview.View, null);
                Call(overlay, "LateUpdate");
                var preparedDuringResult = presentedField.GetValue(preview.View) as RenderTexture;
                Assert.That(preparedDuringResult, Is.Not.Null,
                    "Result presentation frame must remain prepared while debugging.");
                AssertDebugPresentationBelowConsole(overlay, debugConsole, preparedDuringResult, BattleGameOverlay.CurrentViewport());

                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm),
                });
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown,
                    BattleGameOverlay.CurrentViewport().center), Is.False);
#if UNITY_EDITOR
                lastViewportProperty.SetValue(hud, default(Rect));
                gui.Paint(screenSize);
                Assert.That(hud.LastViewport, Is.EqualTo(default(Rect)),
                    "BattleGameOverlay.OnGUI must skip IMGUI painting during result debug.");
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = BattleGameOverlay.CurrentViewport().center,
                }, screenSize);
#endif
                Assert.That(manager.Results.Index, Is.EqualTo(resultIndexBeforeDebug));
                Assert.That(manager.ShowingGameOver, Is.False);

                HideDebugLogWindow(debugConsole);
                manager.Update(1f / 30f);
                yield return null;
                Assert.That(manager.Results.Tick, Is.GreaterThan(resultTickBeforeDebug),
                    "Result presentation must resume after closing debug console.");
                Assert.That(preview.Audio.PlaybackEnabled, Is.False,
                    "Pre-muted battle audio PlaybackEnabled must remain false after closing debug console.");
                Assert.That(preview.Effects.AudioPlaybackEnabled, Is.False,
                    "Pre-muted battle effects AudioPlaybackEnabled must remain false after closing debug console.");
                AssertDebugPresentationHidden(overlay);

                // 3. GameOver debug: screen stays rendered below console, confirmation blocked until debug closes,
                //    and Audio.PlaybackEnabled stays false after closing while Effects.AudioPlaybackEnabled restores.
                preview.Audio.PlaybackEnabled = true;
                preview.Effects.AudioPlaybackEnabled = true;
                for (int frame = 0; frame < 600 && !manager.ShowingGameOver; frame++)
                {
                    manager.Update(1f / 30f);
                    if (manager.Results is { Completed: false })
                        manager.SkipResultStep();
                }

                manager.Update(1f / 30f);
                Assert.That(manager.ShowingGameOver, Is.True);
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.False);
                Assert.That(preview.Audio.PlaybackEnabled, Is.False);
                Assert.That(preview.Effects.AudioPlaybackEnabled, Is.True);

                ShowDebugLogWindow(debugConsole);
                presentedField.SetValue(preview.View, null);
                Call(overlay, "LateUpdate");
                Assert.That(presentedField.GetValue(preview.View), Is.Not.Null,
                    "GameOver frame preparation must remain active while debugging.");

                var battleData = (BattleData)Field(manager, "_data");
                const string gameOverImagePath = "basedata.cpk\\ui\\GameOver\\di.tga";
                Rect currentViewport = BattleGameOverlay.CurrentViewport();
                Texture expectedGameOverTexture = null;
                Rect expectedGameOverRect = currentViewport;
                if (battleData.Resources.Find(gameOverImagePath) != null)
                {
                    expectedGameOverTexture = preview.View.GetTexture(gameOverImagePath);
                    float height = currentViewport.height * .8f;
                    float width = height * 256f / 600f;
                    expectedGameOverRect = new Rect(currentViewport.center.x - width / 2f, currentViewport.center.y - height / 2f, width, height);
                }

                AssertDebugPresentationBelowConsole(overlay, debugConsole, expectedGameOverTexture, expectedGameOverRect,
                    new Rect(0, 0, 1, 600f / 1024));

                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm),
                });
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown,
                    BattleGameOverlay.CurrentViewport().center), Is.False);
#if UNITY_EDITOR
                lastViewportProperty.SetValue(hud, default(Rect));
                gui.Paint(screenSize);
                Assert.That(hud.LastViewport, Is.EqualTo(default(Rect)));
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = BattleGameOverlay.CurrentViewport().center,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Return,
                }, screenSize);
#endif
                for (int frame = 0; frame < 10; frame++)
                    manager.Update(1f / 30f);
                yield return null;
                yield return null;
                Assert.That(preview.Audio.PlaybackEnabled, Is.False);
                Assert.That(preview.Effects.AudioPlaybackEnabled, Is.False);
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.False,
                    "GameOver confirmation must remain blocked while debugging.");
                Assert.That(manager.Session, Is.Not.Null);

                HideDebugLogWindow(debugConsole);
                manager.Update(1f / 30f);
                yield return null;
                Assert.That(preview.Audio.PlaybackEnabled, Is.False,
                    "GameOver battle audio PlaybackEnabled must remain false after closing debug console.");
                Assert.That(preview.Effects.AudioPlaybackEnabled, Is.True,
                    "Pre-debug battle effects AudioPlaybackEnabled must restore after closing debug console.");
                AssertDebugPresentationHidden(overlay);
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown,
                    BattleGameOverlay.CurrentViewport().center), Is.True);
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.True,
                    "Fresh GameOver confirmation input must recover after closing debug console.");

                // 4. Portrait pillarbox anchor mapping and battle-exit Release cleanup.
                Rect portraitViewport = BattleGameOverlay.FitViewport(new Rect(0, 0, 600, 1000));
                (Vector2 portraitMin, Vector2 portraitMax) = BattleGameOverlay.ViewportAnchors(portraitViewport, 600f, 1000f);
                Assert.That(portraitMin.x, Is.EqualTo(0f).Within(1e-4f));
                Assert.That(portraitMin.y, Is.EqualTo(0.2f).Within(1e-4f));
                Assert.That(portraitMax.x, Is.EqualTo(1f).Within(1e-4f));
                Assert.That(portraitMax.y, Is.EqualTo(0.8f).Within(1e-4f));

                ShowDebugLogWindow(debugConsole);
                yield return null;
                yield return null;
                GameObject debugCanvasObject = overlay.DebugPresentationCanvas.gameObject;
                RawImage capturedDebugImage = overlay.DebugPresentationImage;
                Assert.That(debugCanvasObject.activeSelf, Is.True);

                Call(coordinator, "CancelActiveBattle", true, false);
                Assert.That(capturedDebugImage.texture, Is.Null,
                    "Battle exit must clear the debug RawImage texture before disposing preview resources.");
                Assert.That(debugCanvasObject.activeSelf, Is.False,
                    "Battle exit must deactivate the debug presentation Canvas immediately.");
                Assert.That(overlay.DebugPresentationCanvas, Is.Null);
                Assert.That(overlay.DebugPresentationImage, Is.Null);

                HideDebugLogWindow(debugConsole);
                yield return null;
                Assert.That(debugCanvasObject == null, Is.True,
                    "Battle exit must destroy the debug presentation Canvas GameObject.");
            }
            finally
            {
                if (debugConsole != null && IsDebugLogWindowVisible(debugConsole))
                    HideDebugLogWindow(debugConsole);
                else if (states.IsDebugging)
                    states.LeaveDebugState();
                Call(coordinator, "CancelActiveBattle", true, false);
                manager.ExitBattle();
                Call(Get<ScriptManager>(), "ClearScripts");
                Get<MainMenu>().HideMenu();
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.IsAutomaticCombatEnabled = previousAuto;
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                states.TryGoToState(GameState.Gameplay);
                AudioListener.pause = true;
                AudioListener.volume = 0f;
            }

            AssertQaAudioMuted();
        }
    }
}
