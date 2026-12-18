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
    using Core.Contract.Enums;
    using Core.DataReader.Sce;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Renderer;
    using Engine.Services;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    // WORKSPACE ONLY. PAL3 uses actual M02/1 Jump and M03/1 ladder resources and c04/c05/c052
    // action mapping; never references PAL3A's rawY owner or Ghost helpers.
    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator EntrySpecialPal3ActualJumpCompletesAndOldCrouchOrFlightCannotMoveAReboundActor()
        {
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var isolation = new Pal3SpecialIsolation();
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            try
            {
                foreach (string phase in new[] { "normal", "reset-crouch", "reset-flight", "native204-flight", "native204-same-flight" })
                {
                    GameScene scene = SceneStorageLoad("m02", "1");
                    var data = Pal3SpecialJumpVector(scene);
                    var gameplay = Get<PlayerGamePlayManager>();
                    var sourceActor = Field(gameplay, "_playerActor");
                    var entity = scene.GetActorGameEntity(0);
                    var action = entity.GetComponent<ActorActionController>();
                    var movement = entity.GetComponent<ActorMovementController>();
                    GameScene sourceScene = scene;
                    bool sameRoleStop = phase == "native204-same-flight";
                    Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, data.Tile.x, data.Tile.y));
                    Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, data.Degrees / 45));
                    yield return Wait(() => (bool)Call(gameplay, "IsPlayerActorInsideJumpableArea"), "PAL3 actual44 trigger cache");
                    clock.PauseRequested = () => true;
                    Vector3 start = entity.Transform.Position;
                    Pal3.Instance.Execute(new PlayerInteractionRequest());
                    Assert.That(action.GetCurrentAction(), Is.EqualTo(ActorConstants.ActionToNameMap[ActorActionType.Jump]));
                    Assert.That(action.GetCurrentAction(), Is.EqualTo("c04"), "Actual PAL3 mapping, not A c05.");
                    Assert.That(action.CurrentActionTimeScale, Is.EqualTo(4f));
                    yield return null;
                    Assert.That(entity.Transform.Position, Is.EqualTo(start));
                    if (phase != "reset-crouch")
                    {
                        clock.PauseRequested = previousPause;
                        yield return Wait(() => entity.Transform.Position.y > start.y + .1f, "actual PAL3 flight body");
                    }
                    if (phase == "normal")
                    {
                        yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "PAL3 normal jump landing completes");
                        Assert.That(action.CurrentActionTimeScale, Is.EqualTo(1f));
                        Assert.That(Vector2.Distance(new Vector2(start.x, start.z),
                            new Vector2(entity.Transform.Position.x, entity.Transform.Position.z)), Is.GreaterThan(1f));
                        continue;
                    }
                    clock.PauseRequested = () => true;
                    using var physics = new Pal3SpecialPhysicsIsolation(); // real44 and flight admission already ran with normal physics
                    if (phase.StartsWith("reset", StringComparison.Ordinal))
                    {
                        Pal3.Instance.Execute(new ResetGameStateCommand());
                        scene = SceneStorageLoad("q01", "b");
                    }
                    Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(sameRoleStop ? 0 : 1));
                    IGameEntity replacement = scene.GetActorGameEntity(sameRoleStop ? 0 : 1);
                    if (sameRoleStop)
                    {
                        Assert.That(ReferenceEquals(Get<SceneManager>().GetCurrentScene(), sourceScene), Is.True);
                        Assert.That(ReferenceEquals(replacement, entity), Is.True);
                        Assert.That(ReferenceEquals(Field(gameplay, "_playerActor"), sourceActor), Is.True);
                        Assert.That(ReferenceEquals(Field(gameplay, "_playerActorGameEntity"), entity), Is.True);
                        Assert.That(ReferenceEquals(Field(gameplay, "_playerActorActionController"), action), Is.True);
                        Assert.That(ReferenceEquals(Field(gameplay, "_playerActorMovementController"), movement), Is.True);
                    }
                    Vector3 replacementPosition = replacement.Transform.Position;
                    Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                    clock.PauseRequested = previousPause;
                    yield return new WaitForSecondsRealtime(3.1f); // beyond the entire0.7+1.1+0.7 old tail
                    Assert.That(replacement.Transform.Position, Is.EqualTo(replacementPosition), phase + ": expected " + Pal3SpecialVectorBits(replacementPosition) + "; actual " + Pal3SpecialVectorBits(replacement.Transform.Position));
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene), phase + ": no late old Jump returns a newer flow to Gameplay");
                    Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                }
            }
            finally
            {
                clock.PauseRequested = previousPause;
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator EntrySpecialPal3ActualLadderAndSeventyFourCompleteButCanceledVerticalCannotTouchTheNextOwner()
        {
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var isolation = new Pal3SpecialIsolation();
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            try
            {
                GameScene scene = SceneStorageLoad("m03", "1");
                var data = Pal3SpecialClimbVector(scene);
                var entity = scene.GetActorGameEntity(0);
                var action = entity.GetComponent<ActorActionController>();
                foreach (bool up in new[] { true, false })
                {
                    Pal3SpecialPlace(data, up);
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(data.Object.ObjectInfo.Id)); // actual normal object entry
                    string expected = ActorConstants.ActionToNameMap[up ? ActorActionType.Climb : ActorActionType.ClimbDown];
                    yield return Wait(() => action.GetCurrentAction() == expected, "PAL3 installed c05/c052 vertical body");
                    float y = entity.Transform.Position.y;
                    yield return null;
                    Assert.That(up ? entity.Transform.Position.y > y : entity.Transform.Position.y < y, Is.True);
                    yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "PAL3 normal ladder standing completion");
                    Assert.That(entity.Transform.Position, Is.EqualTo(up ? data.UpperStanding : data.LowerStanding));
                }
                // Actual74 script-only success also exercises its real waiter.
                Pal3SpecialPlace(data, true);
                Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                using (var script = new Pal3SpecialClimbScript(data.Object.ObjectInfo.Id))
                {
                    script.Poll();
                    yield return Wait(() => action.GetCurrentAction() == "c05", "PAL3 actual74 climb action");
                    yield return Wait(() => script.Complete, "PAL3 actual74 successful onFinished releases waiter");
                }
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                foreach (string cancellation in new[] { "reset", "native204", "native204-same" })
                {
                    bool reset = cancellation == "reset";
                    bool sameRoleStop = cancellation == "native204-same";
                    scene = SceneStorageLoad("m03", "1");
                    data = Pal3SpecialClimbVector(scene);
                    Pal3SpecialPlace(data, true);
                    entity = scene.GetActorGameEntity(0);
                    action = entity.GetComponent<ActorActionController>();
                    var movement = entity.GetComponent<ActorMovementController>();
                    var gameplay = Get<PlayerGamePlayManager>();
                    var sourceActor = Field(gameplay, "_playerActor");
                    GameScene sourceScene = scene;
                    Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                    using var script = new Pal3SpecialClimbScript(data.Object.ObjectInfo.Id);
                    script.Poll();
                    yield return Wait(() => action.GetCurrentAction() == "c05", "PAL3 real74 enters its installed climb action");
                    Assert.That(script.Complete, Is.False, "An action name retained after completion is not an admitted cancellation vector.");
                    float verticalStartY = entity.Transform.Position.y;
                    yield return Wait(() => !script.Complete && entity.Transform.Position.y > verticalStartY + .001f,
                        "PAL3 actual74 must visibly advance vertical while its own waiter is still pending");
                    Assert.That(script.Complete, Is.False, "Cancel the real live74 coroutine, not a completed action retaining c05.");
                    clock.PauseRequested = () => true;
                    using var physics = new Pal3SpecialPhysicsIsolation(); // preserve exact callback-write oracle without unrelated solver separation
                    if (reset)
                    {
                        Pal3.Instance.Execute(new ResetGameStateCommand());
                        scene = SceneStorageLoad("q01", "b");
                    }
                    Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(sameRoleStop ? 0 : 1));
                    IGameEntity replacement = scene.GetActorGameEntity(sameRoleStop ? 0 : 1);
                    if (sameRoleStop)
                    {
                        Assert.That(ReferenceEquals(Get<SceneManager>().GetCurrentScene(), sourceScene), Is.True);
                        Assert.That(ReferenceEquals(replacement, entity), Is.True);
                        Assert.That(ReferenceEquals(Field(gameplay, "_playerActor"), sourceActor), Is.True);
                        Assert.That(ReferenceEquals(Field(gameplay, "_playerActorGameEntity"), entity), Is.True);
                        Assert.That(ReferenceEquals(Field(gameplay, "_playerActorActionController"), action), Is.True);
                        Assert.That(ReferenceEquals(Field(gameplay, "_playerActorMovementController"), movement), Is.True);
                    }
                    Vector3 position = replacement.Transform.Position;
                    Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                    clock.PauseRequested = previousPause;
                    yield return new WaitForSecondsRealtime(.3f);
                    if (!reset)
                    {
                        yield return Wait(() => script.Complete, "PAL3 actual74 finally releases the old waiter before test cleanup");
                        Assert.That(script.NormalFinishedCount, Is.EqualTo(1), "Observe the actual non-canceled74 ScriptFinished notification, not an old climb callback changing state.");
                    }
                    Assert.That(replacement.Transform.Position, Is.EqualTo(position), cancellation + ": expected " + Pal3SpecialVectorBits(position) + "; actual " + Pal3SpecialVectorBits(replacement.Transform.Position));
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(reset ? GameState.Cutscene : GameState.Gameplay),
                        "Native204 releases this old74 waiter, whose normal ScriptFinished legitimately enters Gameplay; Reset canceled/cleared it.");
                    Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                }
            }
            finally
            {
                clock.PauseRequested = previousPause;
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
            AssertQaAudioMuted();
        }

        private sealed class Pal3SpecialPhysicsIsolation : IDisposable
        {
            private readonly SimulationMode _previous = Physics.simulationMode;

            internal Pal3SpecialPhysicsIsolation() => Physics.simulationMode = SimulationMode.Script;

            public void Dispose() => Physics.simulationMode = _previous;
        }

        private static string Pal3SpecialVectorBits(Vector3 value) =>
            $"({value.x:R}/0x{BitConverter.ToInt32(BitConverter.GetBytes(value.x), 0):X8}, {value.y:R}/0x{BitConverter.ToInt32(BitConverter.GetBytes(value.y), 0):X8}, {value.z:R}/0x{BitConverter.ToInt32(BitConverter.GetBytes(value.z), 0):X8})";

        private sealed class Pal3SpecialIsolation : IDisposable
        {
            private readonly GameSettings _settings = Get<GameSettings>();
            private readonly bool _combat;
            private readonly List<string> _exceptions = new List<string>();
            private readonly Application.LogCallback _callback;

            internal Pal3SpecialIsolation()
            {
                _combat = _settings.IsTurnBasedCombatEnabled;
                _settings.IsTurnBasedCombatEnabled = false;
                _callback = (message, stack, type) =>
                {
                    if (type == LogType.Exception)
                        _exceptions.Add(message + "\n" + stack);
                };
                Application.logMessageReceived += _callback;
            }

            public void Dispose()
            {
                Application.logMessageReceived -= _callback;
                _settings.IsTurnBasedCombatEnabled = _combat;
                Assert.That(_exceptions, Is.Empty, "Do not hide disposed-old-owner exceptions behind the base failing-log opt-out.");
            }
        }

        private static (Vector2Int Tile, int Degrees) Pal3SpecialJumpVector(GameScene scene)
        {
            var map = scene.GetTilemap();
            var layer = map.GetLayer(0);
            Vector3[] directions = { Vector3.forward, Vector3.left, Vector3.back, Vector3.right };
            for (int index = 0; index < layer.Tiles.Length; index++)
            {
                Vector2Int tile = new Vector2Int(index % layer.Width, index / layer.Width);
                if (!layer.Tiles[index].IsWalkable() || !scene.IsPositionInsideJumpableArea(0, tile))
                    continue;
                Vector3 start = map.GetWorldPosition(tile, 0);
                for (int direction = 0; direction < directions.Length; direction++)
                    for (float distance = 2f; distance <= 7f; distance += .2f)
                    {
                        Vector3 end = start + directions[direction] * distance;
                        Vector2Int target = map.GetTilePosition(end, 0);
                        if (map.TryGetTile(target, 0, out var info) && info.IsWalkable() &&
                            Math.Abs(info.GameBoxYPosition / 20f - start.y) < 3f && scene.IsPositionInsideJumpableArea(0, target))
                            return (tile, direction * 90);
                    }
            }
            Assert.Fail("PAL3 actual M02/1 active44/NAV lacks a moving Jump vector; do not use A scene data or fake a region.");
            return default;
        }

        private sealed class Pal3SpecialClimbGeometry
        {
            internal ClimbableObject Object;
            internal Vector3 LowerStanding, UpperStanding;
            internal Vector2Int LowerTile, UpperTile;
            internal int LowerLayer, UpperLayer;
        }

        private static Pal3SpecialClimbGeometry Pal3SpecialClimbVector(GameScene scene)
        {
            var map = scene.GetTilemap();
            Pal3SpecialClimbGeometry selected = null;
            foreach (ClimbableObject ladder in scene.GetAllSceneObjects().Values.OfType<ClimbableObject>())
            {
                int[] p = ladder.ObjectInfo.Parameters;
                int lower = 0, upper = p[4] == 1 ? 1 : 0;
                var from = new Vector2Int(p[0], p[1]);
                var to = new Vector2Int(p[2], p[3]);
                bool firstValid = map.TryGetTile(from, lower, out var aTile);
                bool secondValid = upper < map.GetLayerCount() && map.TryGetTile(to, upper, out _);
                float secondRawY = float.NaN;
                bool secondWalkable = false;
                if (secondValid)
                {
                    map.TryGetTile(to, upper, out var secondTile);
                    secondRawY = secondTile.GameBoxYPosition;
                    secondWalkable = secondTile.IsWalkable();
                }
                var mesh = ladder.IsActivated ? ladder.GetGameEntity().GetComponentInChildren<StaticMeshRenderer>() : null;
                float scriptHeight = mesh == null ? float.NaN : mesh.GetRendererBounds().max.y / 2f;
                TestContext.WriteLine($"[PAL3SpecialLadder] id={ladder.ObjectInfo.Id} active={ladder.IsActivated} script={ladder.ObjectInfo.ScriptId} params={string.Join(",", p)} layer={lower}/{upper} endpointsValid={firstValid}/{secondValid} firstYGB={(firstValid ? aTile.GameBoxYPosition : float.NaN):R} secondYGB={secondRawY:R} walkable={(firstValid && aTile.IsWalkable())}/{secondWalkable} mesh={(mesh == null ? "missing" : mesh.GetRendererBounds().ToString("R"))} scriptHeight={scriptHeight:R}");
                if (!ladder.IsActivated || ladder.ObjectInfo.ScriptId != 0 || !firstValid || !secondValid || !aTile.IsWalkable())
                    continue;
                map.TryGetTile(to, upper, out var bTile);
                if (!bTile.IsWalkable())
                    continue;
                Vector3 a = map.GetWorldPosition(from, lower), b = map.GetWorldPosition(to, upper);
                if (lower != upper && a.y > b.y)
                    continue;
                // Current74 consumes this exact live world-bounds expression.
                // Require only finite positive height, then prove real motion + pending waiter at cancellation.
                if (Math.Abs(a.y - b.y) < 1f || Math.Abs(a.y - b.y) > 12f ||
                    !(scriptHeight > 0f) || float.IsInfinity(scriptHeight) || float.IsNaN(scriptHeight))
                    continue;
                if (selected == null)
                {
                    selected = new Pal3SpecialClimbGeometry
                    {
                        Object = ladder,
                        LowerStanding = a.y <= b.y ? a : b,
                        UpperStanding = a.y <= b.y ? b : a,
                        LowerTile = a.y <= b.y ? from : to,
                        UpperTile = a.y <= b.y ? to : from,
                        LowerLayer = lower,
                        UpperLayer = upper,
                    };
                }
            }
            if (selected != null)
                return selected;
            Assert.Fail("PAL3 actual M03/1 active15/NAV/finite positive current74 mesh height lacks a real ladder fixture; no guessed A parameters.");
            return null;
        }

        private static void Pal3SpecialPlace(Pal3SpecialClimbGeometry data, bool up)
        {
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, up ? data.LowerLayer : data.UpperLayer));
            Vector2Int tile = up ? data.LowerTile : data.UpperTile;
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
        }

        private sealed class Pal3SpecialClimbScript : IDisposable, ICommandExecutor<ScriptFinishedRunningNotification>
        {
            private const uint Id = 60074;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            private readonly SceFile _file;
            private readonly PalScriptRunner _runner;

            internal Pal3SpecialClimbScript(int objectId)
            {
                _file = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_scripts.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(_file.ScriptBlocks.ContainsKey(Id), Is.False);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                writer.Write((ushort)74);
                writer.Write((ushort)0);
                writer.Write(1); // actual script-only up
                writer.Write(objectId);
                _file.ScriptBlocks.Add(Id, new SceScriptBlock
                {
                    Id = Id,
                    Description = "Controlled PAL3 actual74/waiter regression",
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
                Func<bool> previous = _scripts.SuspendUpdates;
                try
                {
                    _scripts.SuspendUpdates = () => false;
                    _scripts.Update(0f);
                }
                finally
                {
                    _scripts.SuspendUpdates = previous;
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
    }
}
#endif
