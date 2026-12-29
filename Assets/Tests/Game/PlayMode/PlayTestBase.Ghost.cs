// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Camera;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using Engine.Core.Abstraction;
    using Engine.Renderer;
    using GamePlay;
    using GameSystems.Dialogue;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using GameSystems.Special;
    using GameSystems.Team;
    using Input;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Settings;
    using State;
#if PAL3A
    using GameSystems.Task;
#endif
    using System;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using global::Pal3.Game.MiniGames;

    public abstract partial class PlayTestBase
    {
#if PAL3A
        private protected static AiActor GhostAiStateOf(object ghost) => (AiActor)Field(ghost, "Ai");
#endif

#if PAL3A
        private protected static GhostHuntRound GhostAiFrameRound(MiniGameScreen screen) =>
            ((IEnumerable)Field(screen, "_owned")).OfType<GhostHuntRound>().Single();

        private protected static IEnumerable<PalScriptRunner> GhostAiFrameRunners(ScriptManager manager) =>
            ((IEnumerable<PalScriptRunner>)Field(manager, "_pendingScripts"))
                .Concat((IEnumerable<PalScriptRunner>)Field(manager, "_runningScripts"));

        private protected sealed class GhostAiFrameWorldScope : IDisposable
        {
            public void Dispose()
            {
                try
                {
                    Get<MiniGameHost>().Current?.Dispose();
                }
                finally
                {
                    Call(Get<ScriptManager>(), "ClearScripts");
                    Get<DialogueManager>().Execute(new ResetGameStateCommand());
                    SceneStorageLoad("q09", "b"); // real source/scene cleanup, not a fake PostLoading notification
                }
            }
        }

        private protected sealed class GhostAiFrameGlobals : IDisposable
        {
            internal readonly IUserVariableStore<ushort, int> Store = Get<IUserVariableStore<ushort, int>>();
            private readonly Dictionary<ushort, int> _before;

            internal GhostAiFrameGlobals() => _before = Store.ToDictionary(pair => pair.Key, pair => pair.Value);

            public void Dispose() => ((UserVariableManager)Store).RestoreGlobals(_before); // includes previously absent keys
        }

        private protected sealed class GhostAiFrameContinueMouse : IDisposable
        {
            private readonly Mouse _previous = Mouse.current;
            private readonly Mouse _owned = CreateTestDevice<Mouse>();

            internal IEnumerator ContinueDialogue()
            {
                // Cutscene.Continue is genuinely bound to Mouse leftButton.
                // Outside Board avoids leaking a Primary/placement into fresh UI.
                InputSystem.QueueStateEvent(_owned, new MouseState { position = new Vector2(-100, -100) }.WithButton(MouseButton.Left));
                yield return null;
                InputSystem.QueueStateEvent(_owned, new MouseState { position = new Vector2(-100, -100) });
                yield return null;
            }

            public void Dispose()
            {
                InputSystem.RemoveDevice(_owned);
                _previous?.MakeCurrent();
            }
        }

        private protected static IEnumerator GhostAiFrameAssertActualOrbitInput(CameraManager camera)
        {
            using var keyboard = new GhostAiFrameOrbitKeyboard();
            yield return null; // real InputSystem resolves this newly added device
            var actions = (PlayerInputActions)Field(camera, "_inputActions");
            Assert.That(actions.Gameplay.enabled, Is.True);
            Assert.That((bool)Field(camera, "_cameraFollowPlayer"), Is.True);
            Assert.That((bool)Field(camera, "_freeToRotate"), Is.True, "Actual returned city scene admits ordinary camera orbit.");
            var transform = (ITransform)Field(camera, "_cameraTransform");
            foreach (InputAction action in new[] { actions.Gameplay.RotateCameraClockwise, actions.Gameplay.RotateCameraCounterClockwise })
            {
                var control = action.controls.OfType<UnityEngine.InputSystem.Controls.KeyControl>()
                    .FirstOrDefault(key => ReferenceEquals(key.device, keyboard.Device));
                Assert.That(control, Is.Not.Null, "Actual orbit action must resolve a real keyboard effectivePath, no synthetic action callback.");
                Vector3 beforeOffset = (Vector3)Field(camera, "_cameraOffset");
                Quaternion beforeRotation = transform.Rotation;
                bool sawAction = false;
                int frames = 0;
                float until = Time.realtimeSinceStartup + .2f;
                while (frames < 4 || Time.realtimeSinceStartup < until)
                {
                    keyboard.Hold(control.keyCode);
                    yield return null; // normal world Update/LateUpdate, never a private camera motion call
                    sawAction |= action.inProgress;
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                    frames++;
                }
                keyboard.Release();
                yield return null;
                Vector3 afterOffset = (Vector3)Field(camera, "_cameraOffset");
                Assert.That(sawAction, Is.True, $"Real held {control.path} must enter {action.name}.inProgress.");
                Assert.That(Vector3.Angle(beforeOffset, afterOffset), Is.GreaterThan(.01f),
                    $"Actual held {control.path} must rotate the orbit offset after Ghost close; nonnull scripted focus would mask this user input.");
                Assert.That(Quaternion.Angle(beforeRotation, transform.Rotation), Is.GreaterThan(.01f),
                    "The installed world camera Transform must visibly change orientation too; reading only the binding fields is insufficient.");
                Debug.Log($"[GhostFrameReturnOrbit] action={action.name} effectiveControl={control.path} frames={frames} before={beforeOffset:R} after={afterOffset:R}");
            }
        }

        private sealed class GhostAiFrameOrbitKeyboard : IDisposable
        {
            private readonly Keyboard _previous = Keyboard.current;
            internal readonly Keyboard Device = CreateTestDevice<Keyboard>();

            internal void Hold(Key key) => InputSystem.QueueStateEvent(Device, new KeyboardState(key));

            internal void Release() => InputSystem.QueueStateEvent(Device, new KeyboardState());

            public void Dispose()
            {
                InputSystem.RemoveDevice(Device);
                _previous?.MakeCurrent();
            }
        }

        private protected sealed class GhostAiFrameProbe : IDisposable,
            ICommandExecutor<MiniGameStartGhostHuntingCommand>, ICommandExecutor<ScriptFinishedRunningNotification>
        {
            private readonly uint _source;
            internal PalScriptRunner EntryRunner;
            internal int NormalFinished;

            internal GhostAiFrameProbe(uint source)
            {
                _source = source;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(MiniGameStartGhostHuntingCommand command)
            {
                PalScriptRunner runner = Get<ScriptManager>().ExecutingScript;
                if (runner?.ScriptId == _source)
                    EntryRunner = runner;
            }

            public void Execute(ScriptFinishedRunningNotification notification)
            {
                if (!notification.IsCanceled && EntryRunner != null && ReferenceEquals(notification.Runner, EntryRunner))
                    NormalFinished++;
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }
#endif

#if PAL3A
        private protected sealed class GhostEntryProcessIsolation : IDisposable
        {
            private readonly NativePlayerEntryPose[] _before = NativeMainActorPoseState.Process.CaptureForIsolation();

            public void Dispose() => NativeMainActorPoseState.Process.RestoreForIsolation(_before);
        }
#endif

#if PAL3A
        private protected sealed class GhostSpecialExceptionIsolation : IDisposable
        {
            private readonly List<string> _errors = new List<string>();
            private readonly Application.LogCallback _callback;

            internal GhostSpecialExceptionIsolation()
            {
                _callback = (message, stack, type) =>
                {
                    if (type == LogType.Exception)
                        _errors.Add(message + "\n" + stack);
                };
                Application.logMessageReceived += _callback;
            }

            public void Dispose()
            {
                Application.logMessageReceived -= _callback;
                Assert.That(_errors, Is.Empty, "Global LogAssert.ignoreFailingMessages must not hide a late disposed-player callback exception.");
            }
        }

        private protected sealed class GhostSpecialEncounterIsolation : IDisposable
        {
            private readonly GameSettings _settings = Get<GameSettings>();
            private readonly bool _before;

            internal GhostSpecialEncounterIsolation()
            {
                _before = _settings.IsTurnBasedCombatEnabled;
                _settings.IsTurnBasedCombatEnabled = false; // isolate unrelated overworld encounter transitions only
            }

            public void Dispose() => _settings.IsTurnBasedCombatEnabled = _before;
        }

        private protected sealed class GhostSpecialClimbGeometry
        {
            internal ClimbableObject Object;
            internal Vector3 LowerStanding, UpperStanding;
            internal Vector2Int LowerTile, UpperTile;
            internal int LowerLayer, UpperLayer;
        }

        private protected static GhostSpecialClimbGeometry GhostSpecialFindClimb(GameScene scene)
        {
            var map = scene.GetTilemap();
            foreach (ClimbableObject ladder in scene.GetAllSceneObjects().Values.OfType<ClimbableObject>())
            {
                if (!ladder.IsActivated || ladder.ObjectInfo.ScriptId != 0)
                    continue;
                int[] args = ladder.ObjectInfo.Parameters;
                int lowerLayer = 0, upperLayer = args[4] == 1 ? 1 : 0;
                if (upperLayer >= map.GetLayerCount())
                    continue;
                var from = new Vector2Int(args[0], args[1]);
                var to = new Vector2Int(args[2], args[3]);
                if (!map.TryGetTile(from, lowerLayer, out var first) || !first.IsWalkable() ||
                    !map.TryGetTile(to, upperLayer, out var second) || !second.IsWalkable())
                    continue;
                Vector3 a = map.GetWorldPosition(from, lowerLayer), b = map.GetWorldPosition(to, upperLayer);
                // The production object binds lowerLayer0/upperLayer1. Do not
                // silently reverse that contract for a reversed cross-layer fixture.
                if (lowerLayer != upperLayer && a.y > b.y)
                    continue;
                float height = Math.Abs(a.y - b.y);
                var mesh = ladder.GetGameEntity().GetComponentInChildren<StaticMeshRenderer>();
                if (height < 1f || height > 8f || mesh == null || mesh.GetRendererBounds().max.y / 2f < 1f || mesh.GetRendererBounds().max.y / 2f > 8f)
                    continue;
                return new GhostSpecialClimbGeometry
                {
                    Object = ladder,
                    LowerStanding = a.y <= b.y ? a : b,
                    UpperStanding = a.y <= b.y ? b : a,
                    LowerTile = a.y <= b.y ? from : to,
                    UpperTile = a.y <= b.y ? to : from,
                    LowerLayer = lowerLayer,
                    UpperLayer = upperLayer,
                };
            }
            Assert.Fail("Actual m03/1 active15/no-script/NAV/POL must supply a bounded real vertical fixture; do not invent ladder params or models.");
            return null;
        }

        private protected sealed class GhostSpecialClimbScript : IDisposable, ICommandExecutor<ScriptFinishedRunningNotification>
        {
            private const uint Id = 60074;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            private readonly SceFile _file;
            private readonly PalScriptRunner _runner;

            internal GhostSpecialClimbScript(int objectId, bool up)
            {
                _file = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_scripts.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(_file.ScriptBlocks.ContainsKey(Id), Is.False);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                writer.Write((ushort)74);
                writer.Write((ushort)0);
                writer.Write(up ? 1 : 0);
                writer.Write(objectId); // constructor order reversed on wire
                _file.ScriptBlocks.Add(Id, new SceScriptBlock
                {
                    Id = Id,
                    Description = "Controlled actual74/waiter special-writer regression, not an authored scene block",
                    ScriptData = stream.ToArray(),
                    UserVariables = Array.Empty<SceUserVarInfo>(),
                });
                Assert.That(_scripts.AddScript(Id), Is.True);
                _runner = ((IEnumerable<PalScriptRunner>)Field(_scripts, "_pendingScripts"))
                    .Single(runner => runner.ScriptId == Id);
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            internal int NormalFinishedCount
            {
                get; private set;
            }

            public void Execute(ScriptFinishedRunningNotification notification)
            {
                if (notification.ScriptId == Id && !notification.IsCanceled && ReferenceEquals(notification.Runner, _runner))
                    NormalFinishedCount++;
            }

            internal bool Complete => _scripts.GetNumberOfRunningScripts() == 0;

            internal void Poll()
            {
                Func<bool> suspended = _scripts.SuspendUpdates;
                try
                {
                    _scripts.SuspendUpdates = () => false;
                    _scripts.Update(0f);
                }
                finally
                {
                    _scripts.SuspendUpdates = suspended;
                }
            }

            public void Dispose()
            {
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                try
                {
                    Call(_scripts, "ClearScripts");
                }
                finally
                {
                    _file.ScriptBlocks.Remove(Id);
                }
            }
        }
#endif

#if PAL3A
        private protected sealed class GhostFrameDomainFormationScope : IDisposable
        {
            private readonly TeamManager _team = Get<TeamManager>();
            private readonly Dictionary<int, int> _before;

            internal GhostFrameDomainFormationScope() => _before = _team.GetActorsInTeam()
                .ToDictionary(actor => (int)actor, actor => (int)_team.GetFormationPosition(actor));

            public void Dispose() => _team.RestoreFormation(_before);
        }
#endif

#if PAL3A
        private protected static void GhostFrameCaptureOnlyExpectedFailure(Action run, Func<Exception, bool> expected)
        {
            try
            {
                run();
            }
            catch (Exception error)
            {
                Exception[] leaves = GhostFrameFailureLeaves(error).ToArray();
                if (leaves.Length == 1 && expected(leaves[0]))
                    return;
                throw; // never swallow an assertion, second cleanup failure or unrelated product error
            }
            Assert.Fail("Expected the actual formal Host fault to propagate synchronously.");
        }

        private static IEnumerable<Exception> GhostFrameFailureLeaves(Exception error)
        {
            if (error is AggregateException aggregate)
            {
                foreach (Exception child in aggregate.InnerExceptions)
                    foreach (Exception leaf in GhostFrameFailureLeaves(child))
                        yield return leaf;
            }
            else if (error is TargetInvocationException { InnerException: { } inner })
            {
                foreach (Exception leaf in GhostFrameFailureLeaves(inner))
                    yield return leaf;
            }
            else
                yield return error;
        }

        private protected sealed class GhostFramePostLoadFailure : IDisposable, ICommandExecutor<ScenePostLoadingNotification>
        {
            private readonly string _city, _room;
            private bool _armed = true;
            internal readonly Exception Failure = new IOException("Controlled one-shot Ghost normal-close initialization subscriber failure");
            internal int Count;
            internal GameScene SceneAtFailure;
            internal PalScriptRunner SceneScript;
            internal uint SceneScriptId;
            internal bool HadClosedHost, HadInvalidatedLease, HadActualScene;

            internal GhostFramePostLoadFailure(string city, string room)
            {
                _city = city;
                _room = room;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(ScenePostLoadingNotification command)
            {
                if (!_armed || !command.NewSceneInfo.Is(_city, _room))
                    return;
                _armed = false; // recovery/reload is allowed; this owner throws at most once
                Count++;
                SceneAtFailure = Get<SceneManager>().GetCurrentScene();
                HadActualScene = SceneAtFailure != null && SceneAtFailure.GetSceneInfo().Is(_city, _room);
                SceneScript = command.SceneScript;
                SceneScriptId = command.SceneScriptId;
                HadClosedHost = Get<MiniGameHost>().Current == null;
                HadInvalidatedLease = Field(Pal3.Instance, "_ghostNativeFrameScreen") == null &&
                    Field(Pal3.Instance, "_ghostNativeFrameScene") == null;
                throw Failure; // real public subscriber fault; not an IO-file-read or natural story claim
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }
#endif

#if PAL3A
        private protected static void GhostMechanicsSet(object target, string name, object value)
        {
            // Controlled teleports use the production native position setter,
            // so logical, wanted, render and the model cannot disagree.
            if (target is GhostHuntRound round && name == "_position" && !(bool)Field(round, "_editing"))
            {
                Call(round, "SetPlayerNativePosition", value);
                return;
            }
            if (name == "Position" && target.GetType().GetField("Pose", Members)?.FieldType == typeof(GhostHuntActorPose))
            {
                Call(target, "SetNativePosition", value);
                return;
            }
            target.GetType().GetField(name, Members).SetValue(target, value);
        }

        private protected static IList GhostMechanicsList(GhostHuntRound round, string name) => (IList)Field(round, name);

        private protected static GhostHuntGeometry.OwnerGrid GhostMechanicsOwners(GhostHuntRound round) =>
            (GhostHuntGeometry.OwnerGrid)Field(round, "_owners");

        private protected static Vector3 GhostMechanicsFreePoint(GhostHuntRound round, Vector3? awayFrom = null)
        {
            var map = (Tilemap)Field(round, "_map");
            var owners = GhostMechanicsOwners(round);
            var walls = (IReadOnlyList<GhostHuntGeometry.Wall>)Field(round, "_walls");
            return ((IEnumerable<Vector2Int>)Field(round, "_free"))
                .Select(tile => map.GetWorldPosition(tile, 0))
                .Where(point => map.IsTilePositionInsideTileMap(map.GetTilePosition(point, 0), 0) &&
                    owners.GetOwner(point) == byte.MaxValue && !GhostHuntGeometry.TryHitWalls(walls, point, point, out _) &&
                    (bool)Call(round, "PlacementAllowed", point))
                .OrderByDescending(point => awayFrom.HasValue ? (point - awayFrom.Value).sqrMagnitude : 0)
                .First();
        }

        private protected static void GhostMechanicsPark(GhostHuntRound round, Vector3 awayFrom)
        {
            Assert.That((bool)Field(round, "_editing"), Is.False,
                "Park requires the actual Start-created actor bank, never editing placeholders.");
            Assert.That(GhostMechanicsList(round, "_ghosts").Count,
                Is.EqualTo(7 + 2 * (int)Field(round, "_level")));
            Vector3 parking = GhostMechanicsFreePoint(round, awayFrom);
            // Controlled stopped actors isolate the original object callbacks;
            // these vectors do not claim naturally played AI/five-tier victory.
            foreach (object ghost in GhostMechanicsList(round, "_ghosts"))
            {
                GhostAiStateOf(ghost).Recovery.FixedStopped = true;
                GhostMechanicsPose(ghost, parking);
            }
            GhostMechanicsSet(round, "_position", parking);
            GhostMechanicsSet(round, "_bossHp", 5000);
            GhostMechanicsSet(round, "_hp", 5000);
            GhostMechanicsSet(round, "_lastHit", -10f);
        }

        // Controlled UI/world seam for existing component tests. This calls
        // the REAL Start button listener, then parks the newly created actors
        // synchronously BEFORE the first Screen.Advance. It is not natural AI
        // admission or a physical button/device test. Caller yields a fresh
        // Unity frame first; the formal MiniGameDriver is disabled by OpenTitleGhost.
        private protected static void GhostFixtureStartAndPark(GhostHuntRound round, Vector3 awayFrom)
        {
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            var start = (UnityEngine.UIElements.VisualElement)Field(round, "_start");
            Assert.That(start.visible && start.enabledInHierarchy, Is.True);
            Call(round, "Next");
            Assert.That((bool)Field(round, "_editing"), Is.False);
            IList actors = GhostMechanicsList(round, "_ghosts");
            Assert.That(actors.Count, Is.EqualTo(7 + 2 * (int)Field(round, "_level")));
            Assert.That(actors.Cast<object>().Count(ghost => (int)Field(ghost, "Type") == 0), Is.EqualTo(1));
            Assert.That((int)Field(actors[0], "Type"), Is.Zero);
            Assert.That(actors.Cast<object>().Skip(1).All(ghost => (int)Field(ghost, "Type") is >= 1 and <= 3), Is.True);
            GhostMechanicsPark(round, awayFrom);
        }

        private protected static void GhostMechanicsPose(object ghost, Vector3 position)
        {
            GhostMechanicsSet(ghost, "Position", position);
        }

        private protected static Vector3 GhostMechanicsFixedPoint(GhostHuntRound round, object fixedTrap)
        {
            var map = (Tilemap)Field(round, "_map");
            byte allocation = checked((byte)GhostMechanicsList(round, "_fixed").IndexOf(fixedTrap));
            var layer = map.GetLayer(0);
            for (int tileY = 0; tileY < layer.Height; tileY++)
                for (int tileX = 0; tileX < layer.Width; tileX++)
                {
                    var tile = new Vector2Int(tileX, tileY);
                    Vector3 point = map.GetWorldPosition(tile, 0);
                    if (map.TryGetTile(tile, 0, out var info) && info.IsWalkable() &&
                        GhostMechanicsOwners(round).GetOwner(point) == allocation)
                        return point;
                }
            Assert.Fail("The selected real fixed mechanism must own a walkable NAV contact cell.");
            return default;
        }
#endif

#if PAL3A
        private protected sealed class GhostRecoveryRandomScope : IDisposable
        {
            private readonly uint _state = NativeType17Random.State;
            private readonly uint _battleState = NativeBattleRandom.State;
            private readonly uint _battleCalls = NativeBattleRandom.CallCount;

            public void Dispose()
            {
                NativeType17Random.Restore(_state);
                NativeBattleRandom.Restore(_battleState, _battleCalls);
            }
        }
#endif

#if PAL3A
        private protected sealed class TitleGhostScope : IDisposable
        {
            private readonly Action _restore;

            internal TitleGhostScope()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                var titles = Get<TitleAchievementManager>();
                var game = Get<GhostHuntingMiniGame>();
                var tasks = Get<TaskManager>();
                var inventory = Get<InventoryManager>();
                var settings = Get<GameSettings>();
                var host = Get<MiniGameHost>();
                var titleState = titles.Capture();
                var ghostState = game.Capture();
                string[] opened = tasks.GetOpenedTaskIds();
                string[] completed = tasks.GetCompletedTaskIds();
                int money = inventory.GetTotalMoney();
                var items = inventory.GetAllItems().ToDictionary(item => item.Key, item => item.Value);
                int startingLevel = host.Runtime.Context.Options.GhostStartingLevel;
                const string key = "Progress.PAL3A.GhostHunt.LEVEL";
                bool existed = settings.SettingsStore.TryGet(key, out int previousLevel);
                settings.SettingsStore.DeleteKey(key);
                settings.SettingsStore.Commit();
                settings.MusicVolume = settings.SfxVolume = 0f;
                AudioListener.pause = true;
                AudioListener.volume = 0f;
                titles.Restore(new TitleAchievementProgress());
                game.Restore(null, taskCompleted: false);
                host.Runtime.Context.Options.GhostStartingLevel = -1;
                inventory.RestoreInventory(100000, items);
                tasks.RestoreTasks(new[] { "041" }, Array.Empty<string>());
                _restore = () =>
                {
                    host.Current?.Dispose();
                    titles.Restore(titleState);
                    game.Restore(ghostState, taskCompleted: false);
                    tasks.RestoreTasks(opened, completed);
                    inventory.RestoreInventory(money, items);
                    host.Runtime.Context.Options.GhostStartingLevel = startingLevel;
                    if (existed)
                        settings.SettingsStore.Set(key, previousLevel);
                    else
                        settings.SettingsStore.DeleteKey(key);
                    settings.SettingsStore.Commit();
                    settings.MusicVolume = settings.SfxVolume = 0f;
                    AudioListener.pause = true;
                    AudioListener.volume = 0f;
                };
            }

            public void Dispose() => _restore();
        }

        private protected static GhostHuntRound OpenTitleGhost(int? controlledLevel = null)
        {
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            Pal3.Instance.Execute(new MiniGameStartGhostHuntingCommand());
            MiniGameScreen screen = Get<MiniGameHost>().Current;
            Assert.That(screen, Is.Not.Null, "Use the formal command, host, original resources and economy.");
            Assert.That(screen.IsManual, Is.False);
            // Replace only polling/clock delivery. Each subsequent Advance is
            // on a fresh Unity frame, preserving the production frame latch.
            ((GameObject)Field(screen, "_owner")).GetComponent<MiniGameDriver>().enabled = false;
            var round = ((IEnumerable)Field(screen, "_owned")).OfType<GhostHuntRound>().Single();
            if (controlledLevel.HasValue)
                Call(round, "Begin", controlledLevel.Value);
            return round;
        }

        private protected static MiniGameScreen GhostScreen(GhostHuntRound round) => (MiniGameScreen)Field(round, "_screen");

        private protected static IEnumerator TitleGhostFrame(GhostHuntRound round, float seconds = 0f, MiniGameInput input = default)
        {
            yield return null;
            MiniGameScreen screen = GhostScreen(round);
            Assert.That(screen.IsOpen, Is.True);
            screen.Advance(seconds, input);
        }

        private protected static IEnumerator ReadyTitleGhost(GhostHuntRound round)
        {
            yield return TitleGhostFrame(round);
            yield return TitleGhostFrame(round);
            Assert.That(GhostScreen(round).IsReady, Is.True);
        }

        private protected static IEnumerator ArmTitleGhostChoice(GhostHuntRound round)
        {
            // The first modal update starts the native wall clock. After
            // >600 ms, one update only arms; selection needs a later input frame.
            yield return TitleGhostFrame(round);
            yield return new WaitForSecondsRealtime(.62f);
            yield return TitleGhostFrame(round);
        }
#endif
    }
}
