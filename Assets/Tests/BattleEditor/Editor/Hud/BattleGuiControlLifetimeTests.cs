// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.ExceptionServices;
    using Battle;
    using Battle.Presentation;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;
    using Object = UnityEngine.Object;

    [Category("LocalGameData")]
    [Category("OffscreenGraphics")]
    public sealed class BattleGuiControlLifetimeTests
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Vector2 CanvasSize = new(980, 760);
        private static readonly Rect HudArea = new(30, 40, 800, 600);

        private BattleEditorSession _session;

        // Mirrors OffscreenGui with real IMGUIContainer passes, except MouseUp
        // never masks a leaked hotControl when a control vanishes before release.
        private sealed class PersistentGuiHarness : IDisposable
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

            public PersistentGuiHarness(Action draw)
            {
                _owner = ScriptableObject.CreateInstance<Owner>();
                _panel = (IDisposable)CreatePanel.Invoke(null, new object[]
                {
                    _owner,
                });
                _tree = (VisualElement)VisualTree.GetValue(_panel);
                _draw = () =>
                {
                    GUI.skin = EditorGUIUtility.GetBuiltinSkin(EditorSkin.Inspector);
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
                        bool previousEditing = EditorGUIUtility.editingTextField;
                        int previousKeyboardControl = GUIUtility.keyboardControl;
                        int previousHotControl = GUIUtility.hotControl;
                        try
                        {
                            EditorGUIUtility.editingTextField = _editingTextField;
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
                            _editingTextField = EditorGUIUtility.editingTextField;
                            _keyboardControl = GUIUtility.keyboardControl;
                            _hotControl = GUIUtility.hotControl;
                            EditorGUIUtility.editingTextField = previousEditing;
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

        private sealed class ModalEffectStub : IBattleEffectDirector, IBattleModalEffects
        {
            public bool BlocksBattleTime
            {
                get; set;
            }

            public void Advance(long frame, float scaledSeconds, float unscaledSeconds)
            {
            }

            public bool SkipModalPresentation()
            {
                if (!BlocksBattleTime)
                    return false;
                BlocksBattleTime = false;
                return true;
            }

            public long Start(BattleEffectRequest request) => 1;

            public bool IsRunning(long handle) => false;

            public void Stop(long handle) => BlocksBattleTime = false;
        }

        [SetUp]
        public void SetUp()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT") ??
                Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", BattleData.Variant));
            Assert.That(Directory.Exists(root), Is.True);
            _session = new BattleEditorSession();
            _session.Load(root, 936);
            BattleScenario scenario = CreateScrollableScenario(_session);
            _session.StartBattle(scenario);
            _session.Preview.Audio.Muted = _session.Preview.Effects.Muted = true;
        }

        [TearDown]
        public void TearDown()
        {
            _session?.Dispose();
            _session = null;
        }

        private static BattleScenario CreateScrollableScenario(BattleEditorSession editor)
        {
            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush,
                Music = "NONE",
            };
            BattleParticipant ally = editor.Data.CreateTestParticipant(101, BattleSide.Ally, BattleSlot.Water);
            scenario.Participants.Add(ally);
            int enemy = editor.Data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(editor.Data, id));
            scenario.Participants.Add(editor.Data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            scenario.Items = editor.Data.Database.GameItemInfos.Values
                .Where(item => (int)item.Type == 1)
                .Take(20)
                .Select(item => new BattleItem
                {
                    Id = checked((int)item.Id),
                    Count = 1,
                })
                .ToList();
            Assert.That(scenario.Items.Count, Is.GreaterThan(8));
            return scenario;
        }

        private static T Field<T>(object target, string name) =>
            (T)target.GetType().GetField(name, Members).GetValue(target);

        [TestCase("page")]
        [TestCase("category")]
        [TestCase("defeat")]
        [TestCase("modal")]
        [TestCase("disabled")]
        [TestCase("focus")]
        [TestCase("release")]
        public void NativeScrollbarHotControlReleasesWhenControlDisappearsAndRecoversInput(string reason)
        {
            var modalEffects = new ModalEffectStub();
            BattleSession battle = _session.Battle;
            if (reason == "modal")
            {
                BattleScenario scenario = CreateScrollableScenario(_session);
                BattleSetup setup = _session.Data.Capture(scenario, forBattle: true);
                BattleDefinitions definitions = BattleDefinitionCompiler.Build(_session.Data, setup);
                var animations = new BattleAnimationCatalog(_session.Data, setup, definitions);
                battle = new BattleSession(setup, animations, definitions: definitions, effects: modalEffects);
                battle.SetAutomatic(BattleSide.Ally, false);
                battle.SetAutomatic(BattleSide.Enemy, false);
                for (int step = 0; step < 300 && battle.WaitingActor == null; step++)
                    battle.Step();
                Assert.That(battle.WaitingActor, Is.Not.Null);
            }

            var hud = new BattleHudView(simulateTouchWithMouse: false);
            bool guiEnabled = true;
            bool drawHud = true;
            using var gui = new PersistentGuiHarness(() =>
            {
                if (!drawHud || battle == null)
                    return;
                using (new EditorGUI.DisabledScope(!guiEnabled))
                {
                    hud.Draw(battle, _session.Data, _session.Preview, HudArea, null, null);
                }

                hud.CompleteGuiInput(Event.current, HudArea);
            });

            try
            {
                hud.Presenter.Synchronize(battle);
                hud.Presenter.Open(BattleHudPage.Items);
                gui.Paint(CanvasSize);
                Assert.That(Field<float>(hud, "_touchScrollLimit"), Is.GreaterThan(0f));

                Rect list = Field<Rect>(hud, "_touchPanel");
                Vector2 scrollbarPoint = new(list.xMax - 1f, list.center.y);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = scrollbarPoint,
                }, CanvasSize);

                int scrollbarId = gui.HotControl;
                Assert.That(scrollbarId, Is.Not.Zero, "Native GUI.VerticalSlider must claim hotControl on MouseDown.");
                Assert.That(Field<int>(hud, "_guiCapturedControl"), Is.Zero, "Custom pointer capture must remain separate from native scrollbar ownership.");
                Assert.That(Field<int>(hud, "_nativeScrollbarControl"), Is.EqualTo(scrollbarId));
                gui.RunOutsidePass(() => Assert.That(hud.CanReceiveTouch, Is.False));

                gui.SendEvent(new Event
                {
                    type = EventType.MouseDrag,
                    button = 0,
                    mousePosition = scrollbarPoint + new Vector2(0f, 36f),
                }, CanvasSize);
                Assert.That(gui.HotControl, Is.EqualTo(scrollbarId));
                Assert.That(Field<Vector2>(hud, "_listScroll").y, Is.GreaterThan(0f));

                switch (reason)
                {
                    case "page":
                        gui.RunOutsidePass(() => hud.Presenter.Open(BattleHudPage.Commands));
                        break;
                    case "category":
                        gui.RunOutsidePass(() => hud.Presenter.SetCategory(1));
                        break;
                    case "defeat":
                        DefeatAllAllies(battle);
                        break;
                    case "modal":
                        modalEffects.BlocksBattleTime = true;
                        Assert.That(battle.IsModalPresentation, Is.True);
                        break;
                    case "disabled":
                        guiEnabled = false;
                        break;
                    case "focus":
                        gui.RunOutsidePass(() => hud.SetInputFocus(false));
                        break;
                    case "release":
                        gui.RunOutsidePass(() => hud.Release());
                        drawHud = false;
                        break;
                }

                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = scrollbarPoint + new Vector2(0f, 36f),
                }, CanvasSize);

                Assert.That(gui.HotControl, Is.Zero, $"Owned native scrollbar hotControl must be cleared when disappearing due to '{reason}'.");
                gui.RunOutsidePass(() =>
                {
                    Assert.That(hud.CanReceiveTouch, Is.True);
                    Assert.That(hud.CanChangeInteractionProfile, Is.True);
                });

                // Verify input recovers either in the resumed HUD or in a fresh battle session.
                if (reason is "defeat" or "release")
                {
                    _session.StartBattle(CreateScrollableScenario(_session));
                    _session.Preview.Audio.Muted = _session.Preview.Effects.Muted = true;
                    battle = _session.Battle;
                    hud = new BattleHudView(simulateTouchWithMouse: false);
                    drawHud = true;
                }
                else
                {
                    modalEffects.BlocksBattleTime = false;
                    guiEnabled = true;
                    gui.RunOutsidePass(() => hud.SetInputFocus(true));
                    hud.Presenter.Open(BattleHudPage.Commands);
                }

                gui.Paint(CanvasSize);
                hud.Presenter.Open(BattleHudPage.Items);
                gui.Paint(CanvasSize);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Escape,
                }, CanvasSize);
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands),
                    "Keyboard HUD input must recover after owned native scrollbar release.");
            }
            finally
            {
                gui.RunOutsidePass(() => hud.Release());
            }

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void NativeScrollbarOwnershipNeverClearsForeignSameWindowOrCrossWindowHotControl()
        {
            BattleSession battle = _session.Battle;
            var hud = new BattleHudView(simulateTouchWithMouse: false);
            bool drawHud = true;
            Rect foreignButton = new(860, 60, 100, 36);
            using var owner = new PersistentGuiHarness(() =>
            {
                if (drawHud)
                    hud.Draw(battle, _session.Data, _session.Preview, HudArea, null, null);
                GUI.Button(foreignButton, "Foreign");
            });

            using var otherWindow = new PersistentGuiHarness(() =>
            {
                GUI.Button(foreignButton, "OtherWindow");
            });

            try
            {
                // 1. Same-window foreign GUI.Button holds hotControl: HUD cancel/focus/release must not clear it.
                hud.Presenter.Synchronize(battle);
                hud.Presenter.Open(BattleHudPage.Items);
                owner.Paint(CanvasSize);
                owner.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = foreignButton.center,
                }, CanvasSize);
                int sameWindowForeign = owner.HotControl;
                Assert.That(sameWindowForeign, Is.Not.Zero);

                owner.RunOutsidePass(() =>
                {
                    Assert.That(hud.OwnsAnyGuiHotControl, Is.False);
                    Assert.That(hud.CanReceiveTouch, Is.False);
                    hud.CancelInput();
                    hud.SetInputFocus(false);
                    hud.SetInputFocus(true);
                });
                Assert.That(owner.HotControl, Is.EqualTo(sameWindowForeign),
                    "BattleHudView must never clear an unrelated GUI control's hotControl.");

                drawHud = false;
                owner.RunOutsidePass(() => hud.Release());
                Assert.That(owner.HotControl, Is.EqualTo(sameWindowForeign),
                    "BattleHudView.Release must never clear an unrelated GUI control's hotControl.");

                // Release the foreign button normally.
                owner.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = foreignButton.center,
                }, CanvasSize);
                Assert.That(owner.HotControl, Is.Zero);

                // 2. Cross-window focus loss: owner holds native scrollbar while another window holds foreign hotControl.
                drawHud = true;
                hud.SetInputFocus(true);
                hud.Presenter.Synchronize(battle);
                hud.Presenter.Open(BattleHudPage.Items);
                owner.Paint(CanvasSize);
                Rect list = Field<Rect>(hud, "_touchPanel");
                Vector2 scrollbarPoint = new(list.xMax - 1f, list.center.y);
                owner.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = scrollbarPoint,
                }, CanvasSize);
                int ownedScrollbar = owner.HotControl;
                Assert.That(ownedScrollbar, Is.Not.Zero);

                otherWindow.Paint(CanvasSize);
                otherWindow.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = foreignButton.center,
                }, CanvasSize);
                int otherForeign = otherWindow.HotControl;
                Assert.That(otherForeign, Is.Not.Zero);

                otherWindow.RunOutsidePass(() => hud.SetInputFocus(false));
                Assert.That(otherWindow.HotControl, Is.EqualTo(otherForeign),
                    "Losing focus while another window holds hotControl must leave the foreign window untouched.");

                owner.Paint(CanvasSize);
                Assert.That(owner.HotControl, Is.Zero,
                    "The owner window's next GUI pass must flush and release its own previously owned scrollbar hotControl.");
                Assert.That(otherWindow.HotControl, Is.EqualTo(otherForeign));

                otherWindow.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = foreignButton.center,
                }, CanvasSize);
                Assert.That(otherWindow.HotControl, Is.Zero);
            }
            finally
            {
                owner.RunOutsidePass(() => hud.Release());
            }

            LogAssert.NoUnexpectedReceived();
        }

        private static void DefeatAllAllies(BattleSession session)
        {
            var rawActors = (IEnumerable)typeof(BattleSession).GetField("_actors", Members).GetValue(session);
            foreach (object rawActor in rawActors)
            {
                var initial = (BattleParticipant)rawActor.GetType().GetField("Initial").GetValue(rawActor);
                if (initial.Side == BattleSide.Ally)
                {
                    rawActor.GetType().GetField("Hp").SetValue(rawActor, 0);
                    rawActor.GetType().GetField("Alive").SetValue(rawActor, false);
                    rawActor.GetType().GetField("ModelAlive").SetValue(rawActor, false);
                }
            }

            for (int step = 0; step < 300 && session.Status == BattleSessionStatus.Running; step++)
                session.Step();

            Assert.That(session.Status, Is.EqualTo(BattleSessionStatus.Completed));
        }
    }
}
