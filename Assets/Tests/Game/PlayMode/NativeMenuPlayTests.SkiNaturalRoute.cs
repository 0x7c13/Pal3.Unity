// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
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
    using Core.DataReader;
    using Core.DataReader.Scn;
    using Data;
    using Dev;
    using GamePlay;
    using GameSystems.Caption;
    using GameSystems.Dialogue;
    using GameSystems.MiniGames;
    using MiniGames;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects.Common;
    using Script;
    using Script.Waiter;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        // Legal chapter fixture, not a claim of naturally reaching M22 from a
        // fresh story. No options/course/result/obstacle state is changed.
        [UnityTest, Category("LocalGameData"), Timeout(1200000)]
        public IEnumerator SkiNaturalM22TriggerCompletesTheActualCourseAndReturnsThroughItsOriginalScripts()
        {
            yield return BootAndEnter();
            yield return NaturalRouteFocusGameView();
            using var slots = new SceneStorageSlotScope();
            using var preferences = new UnlockPreferences();
            using var errors = new SkiNaturalUnexpectedErrors();
            using var world = new SkiNaturalWorldScope();
            using var devices = new AppraisalNativeDevices();
            using var events = new NaturalOpeningEvents();
            using var actual = new SkiNaturalEvents();
            var host = Get<MiniGameHost>();
            var scripts = Get<ScriptManager>();
            Func<bool> suspend = scripts.SuspendUpdates;
            Assert.That(suspend, Is.Not.Null);
            string options = JsonConvert.SerializeObject(host.Runtime.Context.Options);
            Assert.That(host.Runtime.Context.Options.SkiSeconds, Is.EqualTo(59));
            Assert.That(host.Runtime.Context.Options.SkiSpeedScale, Is.EqualTo(1));
            Assert.That(host.Runtime.Context.Options.SkiBallSpeedScale, Is.EqualTo(1));
            Assert.That(host.Runtime.Context.Options.SkiBallDelay, Is.EqualTo(.3f));

            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, 130200);
            Pal3.Instance.Execute(new SceneLoadCommand("m22", "1"));
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "authored M22/1 initialization");
            var scene = Get<SceneManager>().GetCurrentScene();
            CollectionAssert.AreEquivalent(new[] { 0, 1, 2, 3 }, Get<GameSystems.Team.TeamManager>().GetActorsInTeam().Select(id => (int)id));
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 58, 26));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            var trigger = scene.GetSceneObject(3);
            Assert.That(trigger.IsActivated, Is.True);
            Assert.That(trigger.ObjectInfo.ScriptId, Is.EqualTo(1001));
            Assert.That(trigger.ObjectInfo.LayerIndex, Is.Zero);
            Assert.That(trigger.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(58, 26), Is.False);
            var map = scene.GetTilemap();
            for (int x = 54; x <= 58; x++)
                Assert.That(map.TryGetTile(new Vector2Int(x, 26), 0, out var tile) && tile.IsWalkable(), Is.True);
            Assert.That(NaturalOpeningCanControl(), Is.True);
            var blockers = scene.GetAllActiveActorBlockingTilePositions(0, new[] { 0 });
            Assert.That(map.FindPathToTilePositionThreadSafe(new Vector2Int(58, 26), new Vector2Int(54, 26),
                0, blockers, requireReachable: true), Is.Not.Empty, "Actual NAV plus current actor blockers must admit this input fixture.");
            NaturalRouteTrace("ski-natural-legal-chapter-start-58-26", events);
            yield return FirstChapterWalkWithKeyboard(map.GetWorldPosition(new Vector2Int(54, 26), 0), .1f, events);
            yield return SkiNaturalAdvance(() => host.Current != null, events, suspend);
            MiniGameScreen screen = host.Current;
            yield return Wait(() => screen.IsReady, "real 107 Ski screen readiness");
            Assert.That(screen.IsManual, Is.False);
            Assert.That(screen.Canvas.GetComponent<MiniGameDriver>().enabled, Is.True);
            Assert.That(actual.StartCommands, Is.EqualTo(1));
            Assert.That(actual.Owner?.ScriptId, Is.EqualTo(1001));
            Assert.That(actual.Waiter, Is.Not.Null);
            Assert.That(actual.Owner.IsWaitingFor(actual.Waiter), Is.True);
            Assert.That(actual.CallbackDialogues, Is.Zero, "1003 cannot run while its real Ski owner still waits.");
            Assert.That(Get<IUserVariableStore<ushort, int>>().Get(ScriptConstants.MainStoryVariableId), Is.EqualTo(130400));
            SkiSession session = SkiNativeSession(screen);
            yield return Wait(() => session.State.CanAcceptModal, "native instruction fresh-press gate");
            yield return NaturalOpeningKey(Key.Space);
            yield return Wait(() => session.State.Mode == SkiRoundMode.Running, "normal instruction acknowledgement");
            yield return SkiNaturalCapture(screen, "course-entry");
            yield return SkiNaturalRunCourse(screen, devices.Mouse, actual, options);
            Assert.That(session.State.Mode, Is.EqualTo(SkiRoundMode.Result));
            Assert.That(session.State.Success, Is.True, "Callback 1003 runs on failure too; only the actual result proves this success leg.");
            var route = (SkiRoute)Field(session, "_route");
            float finalDistance = (float)Field(session, "_distance");
            Assert.That(finalDistance, Is.EqualTo(route.Length).Within(.001f));
            Assert.That((float)Field(session, "_speed"), Is.Zero);
            var skier = (MiniGameModelStage.Character)Field(session, "_skier");
            Assert.That(Vector3.Distance(skier.Root.transform.position, route.Points[^1]), Is.LessThan(.01f));
            Assert.That(actual.Owner.IsWaitingFor(actual.Waiter), Is.True);
            Assert.That(actual.CallbackDialogues, Is.Zero);
            yield return SkiNaturalCapture(screen, "actual-course-result");
            SkiNaturalWrite("result.json", new
            {
                session.State.Success,
                session.State.Score,
                collected = session.State.Collected.ToArray(),
                finalDistance,
                route.Length,
                actualPosition = new[] { skier.Root.transform.position.x, skier.Root.transform.position.y, skier.Root.transform.position.z },
                authoredEnd = new[] { route.Points[^1].x, route.Points[^1].y, route.Points[^1].z },
                actual.StartCommands,
                actual.InputFrames,
                actual.JumpPresses,
                actual.AccelerationPresses,
            });
            yield return Wait(() => session.State.CanAcceptModal, "native result acknowledgement gate");
            yield return NaturalOpeningKey(Key.Space);
            yield return SkiNaturalAdvance(() => NaturalRouteReady(130600, "m22", "3"), events, suspend);
            Assert.That(host.Current, Is.Null);
            Assert.That(actual.StartCommands, Is.EqualTo(1));
            Assert.That(actual.StoryValues, Does.Contain(130500));
            Assert.That(actual.StoryValues, Does.Contain(130501));
            Assert.That(actual.StoryValues, Does.Contain(130600));
            Assert.That(actual.SceneLoads, Does.Contain("m22/2"));
            Assert.That(actual.SceneLoads, Does.Contain("m22/3"));
            Assert.That(actual.Movies, Does.Contain("13d"));
            Assert.That(actual.BridgeAttempts, Is.EqualTo(1));
            Assert.That(actual.BridgeCompletions, Is.EqualTo(1));
            foreach (uint id in new uint[] { 1001, 1003, 1004, 1005 })
            {
                Assert.That(actual.Runners.ContainsKey(id), Is.True, "Original route runner " + id + " was not observed.");
                Assert.That(actual.Finished.GetValueOrDefault(id), Is.EqualTo(1), "Actual runner must finish once, never canceled: " + id);
            }
            Assert.That(actual.Waiter.ShouldWait(), Is.False);
            Assert.That(JsonConvert.SerializeObject(host.Runtime.Context.Options), Is.EqualTo(options));
            NaturalOpeningAssertVideoClosed();
            yield return NaturalOpeningMoveWithKeyboard();
            NaturalRouteTrace("ski-natural-original-return-room3-story130600", events);
            SkiNaturalWrite("return.json", new
            {
                scene = Get<SceneManager>().CurrentSceneAddress,
                story = Get<IUserVariableStore<ushort, int>>().Get(ScriptConstants.MainStoryVariableId),
                actual.SceneLoads,
                actual.StoryValues,
                actual.Finished,
                actual.Movies,
                actual.BridgeAttempts,
                actual.BridgeCompletions,
                dialogues = events.Dialogues,
                semantics = "Legal chapter setup; real producer, complete automatic course and original return; controlled input policy; no full-story/hardware claim",
            });
            AssertQaAudioMuted();
        }

        private static IEnumerator SkiNaturalRunCourse(MiniGameScreen screen, Mouse mouse, SkiNaturalEvents actual, string options)
        {
            SkiSession session = SkiNativeSession(screen);
            var route = (SkiRoute)Field(session, "_route");
            var rocks = (GameObject[])Field(session, "_obstacles");
            float[] obstacleDistances = rocks.Select(rock =>
            {
                int index = Array.FindIndex(route.Points, point => Vector3.Distance(point, rock.transform.position) < .001f);
                Assert.That(index, Is.GreaterThanOrEqualTo(0));
                return route.Distances[index];
            }).ToArray();
            Vector2 pointer = RectTransformUtility.WorldToScreenPoint(null, screen.Root.TransformPoint(new Vector3(-200, 100)));
            float deadline = Time.realtimeSinceStartup + 180;
            float nextTrace = 0;
            bool lastJump = false;
            int frame = 0;
            float previousDistance = (float)Field(session, "_distance");
            try
            {
                while (session.State.Mode != SkiRoundMode.Result)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Natural Ski did not reach its actual result. Preserve motion traces rather than forcing Finish.");
                    Assert.That(screen.IsOpen && screen.Canvas.GetComponent<MiniGameDriver>().enabled, Is.True);
                    Assert.That(screen.IsManual, Is.False);
                    Assert.That(Time.timeScale, Is.EqualTo(1));
                    float distance = (float)Field(session, "_distance");
                    float speed = (float)Field(session, "_speed");
                    Assert.That(distance, Is.GreaterThanOrEqualTo(previousDistance - .001f));
                    previousDistance = distance;
                    string motion = Field(session, "_motion").ToString();
                    float nextObstacle = obstacleDistances.Where(value => value >= distance).DefaultIfEmpty(float.PositiveInfinity).Min();
                    // Read-only local input policy. It chooses when to press, not
                    // the jump physics, positions, hitboxes, or success decision.
                    bool jump = session.State.Mode == SkiRoundMode.Running && motion == "Sliding" &&
                        nextObstacle - distance <= speed * .25f + 5;
                    bool accelerate = session.State.Mode == SkiRoundMode.Running && distance >= route.Length / 2 && (frame++ & 1) == 0;
                    MouseState input = new()
                    {
                        position = pointer
                    };
                    if (jump)
                        input = input.WithButton(MouseButton.Right);
                    if (accelerate)
                        input = input.WithButton(MouseButton.Left);
                    InputSystem.QueueStateEvent(mouse, input);
                    actual.InputFrames++;
                    if (jump && !lastJump)
                        actual.JumpPresses++;
                    if (accelerate)
                        actual.AccelerationPresses++;
                    lastJump = jump;
                    if (Time.realtimeSinceStartup >= nextTrace)
                    {
                        SkiNaturalWrite("course-" + actual.InputFrames.ToString("D6") + ".json", new
                        {
                            distance,
                            speed,
                            motion,
                            nextObstacle,
                            jump,
                            accelerate,
                            session.State.Seconds,
                            session.State.WarningVisible,
                            session.State.BallReleased,
                            mode = session.State.Mode.ToString(),
                        });
                        nextTrace = Time.realtimeSinceStartup + 3;
                    }
                    yield return null;
                }
            }
            finally
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer });
            }
            Assert.That(actual.InputFrames, Is.GreaterThan(20));
            Assert.That(actual.JumpPresses, Is.Positive);
            Assert.That(actual.AccelerationPresses, Is.Positive);
            Assert.That(JsonConvert.SerializeObject(screen.Context.Options), Is.EqualTo(options));
            yield return null;
        }

        private static IEnumerator SkiNaturalAdvance(Func<bool> completed, NaturalOpeningEvents events, Func<bool> suspend)
        {
            float deadline = Time.realtimeSinceStartup + 600;
            float traceAt = 0;
            var dialogue = Get<DialogueManager>();
            var caption = Get<CaptionRenderer>();
            while (!completed())
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Original Ski caller/return did not reach the declared endpoint.");
                Assert.That(Get<ScriptManager>().SuspendUpdates, Is.SameAs(suspend));
                Assert.That(Time.timeScale, Is.EqualTo(1));
                Assert.That(Get<MiniGameHost>().Current, Is.Null, "Never route a Ski screen into the Appraisal natural helper.");
                if (Time.realtimeSinceStartup >= traceAt)
                {
                    NaturalRouteTrace("ski-natural-original-script-advance", events);
                    traceAt = Time.realtimeSinceStartup + 5;
                }
                if (Get<GameStateManager>().GetCurrentState() == GameState.VideoPlaying)
                    yield return NaturalOpeningKey(Key.Escape);
                else if (((Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas")).enabled)
                {
                    var buttons = (List<GameObject>)Field(dialogue, "_selectionButtons");
                    Button choice = buttons.Select(item => item.GetComponentInChildren<Button>())
                        .FirstOrDefault(item => item != null && item.isActiveAndEnabled && item.interactable);
                    if (choice != null)
                    {
                        yield return new WaitForEndOfFrame();
                        yield return null;
                        yield return Activate(choice, "mouse");
                    }
                    else
                        yield return null;
                }
                else if (Get<GameStateManager>().GetCurrentState() == GameState.Cutscene &&
                    (((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha > .9f || Field(caption, "_page") is GameObject))
                    yield return NaturalOpeningKey(Key.Space);
                else
                    yield return null;
            }
            yield return null;
        }

        private sealed class SkiNaturalEvents : IDisposable,
            ICommandExecutor<MiniGameStartSkiCommand>, ICommandExecutor<ScriptRunnerAddWaiterRequest>,
            ICommandExecutor<DialogueRenderTextCommand>, ICommandExecutor<ScriptVarSetValueCommand>,
            ICommandExecutor<SceneLoadCommand>, ICommandExecutor<PlayVideoCommand>,
            ICommandExecutor<ActorPathToCommand>, ICommandExecutor<ActorLookAtActorCommand>,
            ICommandExecutor<ScriptFinishedRunningNotification>
        {
            internal readonly Dictionary<uint, PalScriptRunner> Runners = new();
            internal readonly Dictionary<uint, int> Finished = new();
            internal readonly List<int> StoryValues = new();
            internal readonly List<string> SceneLoads = new();
            internal readonly List<string> Movies = new();
            internal PalScriptRunner Owner;
            internal IScriptRunnerWaiter Waiter;
            internal int StartCommands, CallbackDialogues, InputFrames, JumpPresses, AccelerationPresses;
            internal int BridgeAttempts, BridgeCompletions;
            private GameScene _bridgeScene;
            private int _bridgePlayer;
            private Vector3 _bridgeTarget;
            private float _bridgeRawGround, _bridgeNativeGround, _bridgeStandingGround;

            internal SkiNaturalEvents() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            private PalScriptRunner Observe()
            {
                PalScriptRunner runner = Get<ScriptManager>().ExecutingScript;
                if (runner != null && runner.ScriptType == PalScriptType.Scene && runner.ScriptId is 1001 or 1003 or 1004 or 1005)
                    Runners.TryAdd(runner.ScriptId, runner);
                return runner;
            }

            public void Execute(MiniGameStartSkiCommand command)
            {
                Owner = Observe();
                Assert.That(command.EndGameScriptId, Is.EqualTo(1003));
                Assert.That(Owner?.ScriptId, Is.EqualTo(1001));
                StartCommands++;
            }

            public void Execute(ScriptRunnerAddWaiterRequest command)
            {
                PalScriptRunner runner = Observe();
                if (runner?.ScriptId == 1001 &&
                    ReferenceEquals(command.Waiter, Field(Get<MiniGameHost>(), "_waiter")))
                    Waiter = command.Waiter;
            }

            public void Execute(DialogueRenderTextCommand command)
            {
                if (Observe()?.ScriptId == 1003)
                    CallbackDialogues++;
            }

            public void Execute(ScriptVarSetValueCommand command)
            {
                Observe();
                if (command.Variable == ScriptConstants.MainStoryVariableId)
                    StoryValues.Add(command.Value);
            }

            public void Execute(SceneLoadCommand command)
            {
                Observe();
                SceneLoads.Add((command.SceneCityName + "/" + command.SceneName).ToLowerInvariant());
            }

            public void Execute(PlayVideoCommand command)
            {
                Observe();
                Movies.Add(command.Name.ToLowerInvariant());
            }

            public void Execute(ActorPathToCommand command)
            {
                PalScriptRunner runner = Observe();
                int player = Get<PlayerActorManager>().GetPlayerActorId();
                if (runner?.ScriptId != 1003 || runner.ScriptType != PalScriptType.Scene ||
                    command.ActorId != player || command.TileXPosition != 38 || command.TileYPosition != 4)
                    return;
                Assert.That(((IBinaryReader)Field(runner, "_scriptDataReader")).Position, Is.EqualTo(662),
                    "This is the original 1003@642 path command, not a replacement command.");
                Assert.That(BridgeAttempts, Is.Zero);
                Assert.That(NaturalRouteSceneIs("m22", "2"), Is.True);
                GameScene scene = Get<SceneManager>().GetCurrentScene();
                var bridge = scene.GetSceneObject(2);
                Assert.That(bridge, Is.Not.Null);
                Assert.That((int)bridge.ObjectInfo.Type, Is.EqualTo(34));
                Assert.That(bridge.IsActivated, Is.True, "Original 1503 must have activated the real sword bridge.");
                Assert.That(bridge.ObjectInfo.LayerIndex, Is.Zero);
                ScnObjectInfo[] authored = Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(
                    FileConstants.GetScnFileVirtualPath(scene.GetSceneInfo().CityName, scene.GetSceneInfo().SceneName)).ObjectInfos;
                int ordinal = Array.FindIndex(authored, info => info.Id == 2);
                Assert.That(ordinal, Is.EqualTo(1));
                var ownership = SavingPointOwnershipMap(scene);
                Assert.That(ownership, Is.Not.Null);
                Assert.That(ownership.GetOwner(0, 38, 4), Is.EqualTo(ordinal),
                    "GetOwner returns the SCN allocation ordinal, not object ID2.");
                var nativeOwner = SavingPointOwnerSnapshot(ownership, ordinal);
                Assert.That(nativeOwner.Info.Id, Is.EqualTo(2));
                Assert.That((int)nativeOwner.Info.Type, Is.EqualTo(34));
                Assert.That(nativeOwner.Active && nativeOwner.NonBlocking, Is.True,
                    "The live type34 Create/activation cango is distinct from its raw SCN byte.");
                Assert.That(ownership.CanGoTile(0, 38, 4), Is.True);
                var map = scene.GetTilemap();
                Assert.That(map.TryGetTile(new Vector2Int(38, 4), 0, out var raw), Is.True);
                Assert.That(raw.DistanceToNearestObstacle, Is.Zero);
                Assert.That(raw.IsWalkable(), Is.False, "The assertion must not pass by changing the actual NAV.");
                _bridgeTarget = map.GetWorldPosition(new Vector2Int(38, 4), 0);
                _bridgeRawGround = _bridgeTarget.y;
                Assert.That(ownership.TryGetHeight(0, 38, 4, out float groundGb), Is.True);
                _bridgeNativeGround = groundGb / 20;
                var platform = bridge.GetGameEntity().GetComponent<StandingPlatformController>();
                Assert.That(platform, Is.Not.Null);
                _bridgeStandingGround = platform.GetPlatformHeight(_bridgeTarget);
                Assert.That(float.IsFinite(_bridgeRawGround) && float.IsFinite(_bridgeNativeGround) &&
                    float.IsFinite(_bridgeStandingGround), Is.True);
                _bridgeScene = scene;
                _bridgePlayer = player;
                BridgeAttempts++;
                SkiNaturalWrite("bridge-attempt.json", new
                {
                    script = runner.ScriptId,
                    originalCommandOffset = 642,
                    nextCommandOffset = ((IBinaryReader)Field(runner, "_scriptDataReader")).Position,
                    player,
                    targetTile = new[] { 38, 4 },
                    ownerOrdinal = ordinal,
                    ownerScnId = nativeOwner.Info.Id,
                    ownerType = (int)nativeOwner.Info.Type,
                    nativeOwner.Active,
                    nativeCango = nativeOwner.NonBlocking,
                    liveRawInfoCangoByte = bridge.ObjectInfo.IsNonBlocking,
                    rawDistance = raw.DistanceToNearestObstacle,
                    rawFloorType = (int)raw.FloorType,
                    rawGameBoxGroundY = raw.GameBoxYPosition,
                    rawUnityGround = new[] { _bridgeTarget.x, _bridgeTarget.y, _bridgeTarget.z },
                    nativeOwnerGroundUnity = _bridgeNativeGround,
                    standingPlatformGroundUnity = _bridgeStandingGround,
                });
            }

            public void Execute(ActorLookAtActorCommand command)
            {
                PalScriptRunner runner = Observe();
                if (runner?.ScriptId != 1003 || runner.ScriptType != PalScriptType.Scene || BridgeAttempts == 0 ||
                    command.ActorId != _bridgePlayer || command.LookAtActorId != 1)
                    return;
                Assert.That(((IBinaryReader)Field(runner, "_scriptDataReader")).Position, Is.EqualTo(726),
                    "Original 1003@714 is after its mode1 path/wait barrier.");
                Assert.That(BridgeAttempts, Is.EqualTo(1));
                Assert.That(BridgeCompletions, Is.Zero);
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(_bridgeScene));
                Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(_bridgePlayer));
                var entity = _bridgeScene.GetActorGameEntity(_bridgePlayer);
                var movement = entity.GetComponent<ActorMovementController>();
                Vector3 position = entity.Transform.Position;
                Assert.That(float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z), Is.True);
                Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
                Assert.That(Vector2.Distance(new Vector2(position.x, position.z),
                    new Vector2(_bridgeTarget.x, _bridgeTarget.z)), Is.LessThanOrEqualTo(.1f),
                    "A completed waiter or nearest fallback alone does not prove arrival on the authored bridge tile.");
                Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(38, 4)));
                Assert.That(movement.IsMovementInProgress(), Is.False);
                // Current StandingPlatform is deliberately retained. Observe a
                // narrow useful height envelope, not native-engine exact Y.
                Assert.That(Mathf.Abs(position.y - _bridgeRawGround), Is.LessThanOrEqualTo(.1f));
                Assert.That(Mathf.Abs(position.y - _bridgeStandingGround), Is.LessThanOrEqualTo(.1f));
                BridgeCompletions++;
                SkiNaturalWrite("bridge-completion.json", new
                {
                    script = runner.ScriptId,
                    originalCommandOffset = 714,
                    nextCommandOffset = ((IBinaryReader)Field(runner, "_scriptDataReader")).Position,
                    player = _bridgePlayer,
                    tile = new[] { movement.GetTilePosition().x, movement.GetTilePosition().y },
                    actualPosition = new[] { position.x, position.y, position.z },
                    authoredTargetRawGround = new[] { _bridgeTarget.x, _bridgeTarget.y, _bridgeTarget.z },
                    nativeOwnerGroundUnity = _bridgeNativeGround,
                    standingPlatformGroundUnity = _bridgeStandingGround,
                    BridgeAttempts,
                    BridgeCompletions,
                    semantics = "Actual player XZ after original waiter barrier; finite existing-platform height, not exact native Y",
                });
            }

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (Runners.TryGetValue(command.ScriptId, out PalScriptRunner runner) && command.Matches(runner))
                {
                    Assert.That(command.IsCanceled, Is.False);
                    Finished[command.ScriptId] = Finished.GetValueOrDefault(command.ScriptId) + 1;
                }
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class SkiNaturalWorldScope : IDisposable
        {
            private readonly SaveManager _saves = Get<SaveManager>();
            private readonly GameSaveSnapshot _snapshot;
            private readonly MiniGameHost _host = Get<MiniGameHost>();
            private readonly Action<string> _sound;
            private readonly global::Pal3.MiniGames.MiniGameRandom _random;
            private readonly int _callback;
            private readonly bool _inputEnabled;
            private readonly List<string> _sounds = new();

            internal SkiNaturalWorldScope()
            {
                // Memento only, not a save/load leg or a forced CanSave grant.
                _snapshot = (GameSaveSnapshot)Call(_saves, "CaptureSnapshot");
                _sound = _host.Runtime.Context.PlaySound;
                _random = _host.Runtime.Random;
                _host.Runtime.Context.PlaySound = _sounds.Add;
                _callback = (int)Field(Get<SkiMiniGame>(), "_lastCallback");
                _inputEnabled = Get<PlayerActorManager>().IsPlayerInputEnabled();
            }

            public void Dispose()
            {
                try
                {
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                }
                finally
                {
                    // The original runtime scene is retired, not falsely
                    // claimed to have been naturally returned to after failure.
                    try
                    {
                        Call(_saves, "RestoreProgressState", _snapshot);
                        var state = Get<SceneStateManager>();
                        state.RestoreOverrides(_snapshot.World);
                        state.RestoreMonsters(_snapshot.Monsters);
                        state.NativeArchiveQueries.Restore(_snapshot.NativeArchiveQueries);
                        state.RestoreNativeType17Semantics(_snapshot.NativeType17Semantics);
                        state.RestoreCompatibility(_snapshot.Compatibility ?? LegacySaveCompatibility.None);
                        Pal3.Instance.Execute(new EffectShowSnowCommand(_snapshot.SnowActive ? 1 : 0));
                        Get<PlayerActorManager>().Execute(new ActorEnablePlayerControlCommand(_snapshot.Player));
                        Get<PlayerActorManager>().Execute(new PlayerEnableInputCommand(_inputEnabled ? 1 : 0));
                    }
                    finally
                    {
                        _host.Runtime.Context.PlaySound = _sound;
                        _host.Runtime.Random = _random;
                        typeof(SkiMiniGame).GetField("_lastCallback", Members).SetValue(Get<SkiMiniGame>(), _callback);
                        Assert.That(_host.Runtime.Context.PlaySound, Is.SameAs(_sound));
                    }
                }
            }
        }

        private sealed class SkiNaturalUnexpectedErrors : IDisposable
        {
            private readonly List<string> _errors = new();

            internal SkiNaturalUnexpectedErrors() => Application.logMessageReceived += Record;

            private void Record(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception)
                    _errors.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Record;
                Assert.That(_errors, Is.Empty, "No expected-error wildcard in the normal Ski/return route.");
            }
        }

        private static IEnumerator SkiNaturalCapture(MiniGameScreen screen, string label)
        {
            yield return new WaitForEndOfFrame();
            var stage = (MiniGameModelStage)Field(SkiNativeSession(screen), "_stage");
            var image = (RawImage)Field(stage, "_image");
            Assert.That(image.texture, Is.InstanceOf<RenderTexture>());
            var target = (RenderTexture)image.texture;
            RenderTexture previous = RenderTexture.active;
            var copy = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                copy.Apply();
                Assert.That(copy.GetPixels32().Select(pixel => (pixel.r, pixel.g, pixel.b)).Distinct().Count(), Is.GreaterThan(16));
                if (TryGetSkiNaturalArtifact(label + ".png", out string path))
                {
                    File.WriteAllBytes(path, copy.EncodeToPNG());
                }
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(copy);
            }
        }

        private static bool TryGetSkiNaturalArtifact(string name, out string path)
        {
            if (!PlayModeTestArtifacts.TryGetOptionalRoot(out string directory))
            {
                path = null;
                return false;
            }

            path = Path.Combine(directory, "PAL3-natural-ski-" + name);
            return true;
        }

        private static void SkiNaturalWrite(string name, object value)
        {
            if (TryGetSkiNaturalArtifact(name, out string path))
            {
                File.WriteAllText(path, JsonConvert.SerializeObject(value, Formatting.Indented));
            }
        }
    }
}
#endif
