// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.ExceptionServices;
    using System.Security.Cryptography;
    using System.Text;
    using BattleEditor;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using Scene;
    using Script;
    using Settings;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;
    using Model = global::Pal3.Battle;
    using Object = UnityEngine.Object;

    public abstract partial class PlayTestBase
    {
#if UNITY_EDITOR
        // Detached IMGUI runner for PlayMode tests that preserves GUIUtility.hotControl
        // across events without masking leaked captures on MouseUp.
        private protected sealed class RuntimePersistentGuiHarness : IDisposable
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

        private protected uint PrepareRuntimeBattleField(GameStateManager states)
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

        private protected static void MuteRuntimeBattleAudio(BattleManager manager)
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

        private protected static void DefeatAllBattleAllies(Model.BattleSession session)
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

        private protected static void WriteBattlePlayerMemoryEnvelope(string path, JObject payload)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(payload.ToString(Formatting.Indented));
            using var sha = SHA256.Create();
            string hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty);
            File.WriteAllText(path, "PAL3SAVE " + hash + "\n" + Encoding.UTF8.GetString(bytes), new UTF8Encoding(false));
        }

#if PAL3A
        private protected sealed class TitleBattleScope : IDisposable
        {
            private readonly Action _restore;

            internal TitleBattleScope()
            {
                var titles = Get<TitleAchievementManager>();
                var inventory = Get<InventoryManager>();
                var actors = Get<PlayerProgressManager>();
                var manager = Get<BattleManager>();
                var settings = Get<GameSettings>();
                var titleState = titles.Capture();
                var actorState = actors.CaptureProgress();
                var battleState = manager.Progress.Capture();
                var items = inventory.GetAllItems().ToDictionary(item => item.Key, item => item.Value);
                int money = inventory.GetTotalMoney();
                bool enabled = settings.IsTurnBasedCombatEnabled;
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                settings.IsTurnBasedCombatEnabled = true;
                _restore = () =>
                {
                    Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                    manager.ExitBattle();
                    Call(Get<ScriptManager>(), "ClearScripts");
                    Get<MainMenu>().HideMenu();
                    actors.RestoreProgress(actorState);
                    manager.Progress.Restore(battleState);
                    inventory.RestoreInventory(money, items);
                    titles.Restore(titleState);
                    settings.IsTurnBasedCombatEnabled = enabled;
                    settings.MusicVolume = 0f;
                    settings.SfxVolume = 0f;
                    Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                    // Ordinary QA stays muted after restoring the test's product settings.
                    AudioListener.pause = true;
                    AudioListener.volume = 0f;
                };
            }

            public void Dispose() => _restore();
        }

        private protected static uint PrepareTitleBattleScene()
        {
            GameScene scene = Get<SceneManager>().LoadScene("m01", "1");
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
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            // Use an installed enemy with enough health to observe an earned
            // title before ending the encounter. No database records are edited.
            var enemy = Get<GameResourceProvider>().GetCombatActorInfos().Values
                .Where(info => info.Type != CombatActorType.MainActor && !string.IsNullOrEmpty(info.ModelId) &&
                    info.NormalAttackModeId != 0 && info.AttributeValues[ActorAttributeType.Hp] >= 5000)
                .OrderBy(info => info.AttributeValues[ActorAttributeType.Hp]).ThenBy(info => info.Id).First();
            Debug.Log($"Title battle QA uses installed actor {enemy.Id}, HP {enemy.AttributeValues[ActorAttributeType.Hp]}.");
            return enemy.Id;
        }

        private protected static Model.BattleSession EnterTitleBattle(uint enemy)
        {
            Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
            var manager = Get<BattleManager>();
            Assert.That(Get<BattleCoordinator>().HasActiveBattle, Is.True);
            Assert.That(manager.Session, Is.Not.Null, "The real coordinator must install a battle session.");
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Combat));
            var preview = (BattlePreview)Field(manager, "_view");
            preview.Audio.PlaybackEnabled = false;
            preview.Effects.AudioPlaybackEnabled = false;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            manager.Session.SetAutomatic(Model.BattleSide.Enemy, false);
            manager.Session.SetAutomatic(Model.BattleSide.Ally, false);
            return manager.Session;
        }

        private protected static void SubmitTitleBattleAction(Model.BattleSession session)
        {
            string waiting = session.WaitingActor;
            if (waiting == null)
                return;
            var command = waiting == "party:0"
                ? new Model.BattleCommand(waiting, Model.BattleAction.Attack, "enemy:0")
                : new Model.BattleCommand(waiting, Model.BattleAction.Defend);
            if (session.CanSubmit(command) == null)
                Assert.That(session.Submit(command), Is.True);
        }

        private protected static void WeakenTitleBattleEnemy(Model.BattleSession session)
        {
            // Controlled encounter fixture: retain the installed actor/model,
            // but lower its live HP and defence so the real attack can end it.
            var liveActors = (IDictionary)Field(session, "_byId");
            object target = liveActors["enemy:0"];
            target.GetType().GetField("Hp", Members).SetValue(target, 1);
            ((int[])Field(target, "Attributes"))[(int)ActorAttributeType.Defense] = 0;
        }
#endif
    }
}
