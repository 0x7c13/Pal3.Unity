// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Actor.Controllers;
    using Audio;
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Dev;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Caption;
    using GameSystems.Dialogue;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using GameSystems.Task;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    using BattleModel = global::Pal3.Battle;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(5400000)]
        public IEnumerator Pal3ANaturalMainlineWinsItsFirstScriptedBattleAndRestoresProgress()
        {
            yield return Pal3ANaturalFocusGameView();
            yield return RunFirstChapterAndSecondSave(Pal3ANaturalFromTangJiaBao);
        }

        private IEnumerator Pal3ANaturalFromTangJiaBao()
        {
            using var events = new NaturalOpeningEvents();
            var inventory = Get<InventoryManager>();
            var manager = Get<BattleManager>();
            var team = Get<TeamManager>();
            Assert.That(Pal3ANaturalReady(10102, "q01", "q01"), Is.True);
            Assert.That(Get<GameSettings>().IsTurnBasedCombatEnabled, Is.True,
                "Opcode195 can otherwise skip the actual encounter and still advance the story.");
            Pal3ANaturalAssertTask("072");
            int peaches = inventory.GetQuantity(6639);
            yield return Pal3ANaturalObject(30, 2004, () => Pal3ANaturalReady(10200, "q01", "q01"), events);
            Assert.That(inventory.GetQuantity(6639), Is.EqualTo(peaches + 1));
            Pal3ANaturalAssertTask("073", "072");
            yield return Pal3ANaturalObject(1, 1001, () => Pal3ANaturalReady(10200, "q01", "n01"), events);
            yield return Pal3ANaturalInnCounterFront(events);
            // The hotel manager is behind the counter: reachable floor is about 4.33 units away, within his real 6-unit talk range.
            yield return Pal3ANaturalNpc(11, 4002, () => Pal3ANaturalReady(10300, "q01", "n01"), events, approachRange: 4.6f);
            Pal3ANaturalAssertTask("074", "073");
            yield return Pal3ANaturalObject(1, 1002, () => Pal3ANaturalReady(10300, "q01", "q01"), events);
            yield return Pal3ANaturalTrigger(2005, new[] { 44, 45 },
                () => Pal3ANaturalReady(10400, "q01", "q01"), events);
            Assert.That(inventory.GetQuantity(6639), Is.EqualTo(peaches));
            Pal3ANaturalAssertTask("075", "074");
            yield return Pal3ANaturalTrigger(2006, new[] { 138, 139, 141, 142, 148, 149, 151, 152, 158 },
                () => Pal3ANaturalReady(10500, "q01", "q01"), events);
            Pal3ANaturalAssertTask("076", "075");
            yield return Pal3ANaturalObject(61, 2016, () => Pal3ANaturalReady(10501, "q01", "q01"), events);
            Pal3ANaturalAssertWenHui();
            Assert.That(team.IsActorInTeam((PlayerActorId)1), Is.False,
                "Wen-hui is currently an active talk target; the first battle temporarily adds her later.");
            yield return Pal3ANaturalCheckpoint("before-first-boss", 10501, events);
            // Native6001 repositions role1, then the remake slot may restore its saved pose.
            // Use the actual active actor and dynamic script, never hardcode either pose as the restored endpoint.
            Pal3ANaturalAssertWenHui();

            BattleContext actualContext = null;
            BattleModel.BattleResult actualResult = null;
            int completions = 0;
            void Finished(BattleContext context, BattleModel.BattleResult result)
            {
                actualContext = context;
                actualResult = result;
                completions++;
            }
            manager.OnBattleFinished += Finished;
            try
            {
                int experience = Get<PlayerProgressManager>().GetExperience(0);
                yield return Pal3ANaturalNpc(1, 2008,
                    () => Pal3ANaturalReady(10700, "q01", "q01"), events, allowBattle: true);
                Assert.That(completions, Is.EqualTo(1), "The real first boss must complete exactly once.");
                Assert.That(actualContext, Is.Not.Null);
                Pal3ANaturalAssertBattleContext(actualContext);
                Assert.That(actualResult, Is.Not.Null);
                Assert.That(actualResult.Winner, Is.EqualTo(BattleModel.BattleSide.Ally));
                Assert.That(actualResult.Escaped || actualResult.GameOver, Is.False);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(actualResult.MoneyAfter));
                Assert.That(Get<PlayerProgressManager>().GetExperience(0), Is.GreaterThan(experience));
                Assert.That(actualResult.PreSettlementActors.Any(actor => actor.Id == "party:1" &&
                    actor.Side == BattleModel.BattleSide.Ally), Is.True, "Wen-hui actually participated in the formal battle.");
                Assert.That(team.IsActorInTeam((PlayerActorId)1), Is.False,
                    "Original2008 removes the temporary member after the victory; permanent joining is later.");
                Pal3ANaturalAssertWenHui();
                Pal3ANaturalAssertTask("201", "076");
                Assert.That(((AudioSource)Field(Get<AudioManager>(), "_musicPlayer")).mute, Is.False);
                Assert.That(Field(Get<AudioManager>(), "_retainedBattleMusic"), Is.Null);
                Assert.That(manager.Session, Is.Null);
                Assert.That(Field(manager, "_context"), Is.Null);
                Assert.That(Field(manager, "_overworld"), Is.Null);
                Pal3ANaturalWrite("first-battle-result.json", JsonConvert.SerializeObject(new
                {
                    context = Pal3ANaturalContextEvidence(actualContext),
                    actualResult,
                    completions
                }, Formatting.Indented));
                yield return Pal3ANaturalCheckpoint("after-first-boss", 10700, events);
                Assert.That(completions, Is.EqualTo(1), "Restoring the settled checkpoint must not replay2008's battle.");
                Assert.That(manager.Session, Is.Null);
                Assert.That(team.IsActorInTeam((PlayerActorId)1), Is.False);
                Pal3ANaturalAssertWenHui();
                Pal3ANaturalAssertTask("201", "076");
            }
            finally
            {
                manager.OnBattleFinished -= Finished;
            }
            NaturalOpeningAssertVideoClosed();
            Pal3ANaturalTrace("first-scripted-battle-route-complete", events);
            AssertQaAudioMuted();
        }

        private static void Pal3ANaturalAssertTask(string opened, string completed = null)
        {
            Assert.That(Get<TaskManager>().GetOpenedTaskIds(), Does.Contain(opened));
            if (completed != null)
            {
                Assert.That(Get<TaskManager>().GetOpenedTaskIds(), Does.Not.Contain(completed));
                Assert.That(Get<TaskManager>().GetCompletedTaskIds(), Does.Contain(completed));
            }
        }

        private static IEnumerator Pal3ANaturalInnCounterFront(NaturalOpeningEvents events)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(Pal3ANaturalReady(10200, "q01", "n01"), Is.True);
            // The original NAV has a clear route along row14 to the front of the counter.
            // Turn toward the manager while there is still room to walk, rather than turning against the counter edge.
            Vector3 front = scene.GetTilemap().GetWorldPosition(new Vector2Int(22, 14), 0);
            yield return Pal3ANaturalWalk(() => front, .3f, null, 0, 11, events);
            Assert.That(Pal3ANaturalReady(10200, "q01", "n01"), Is.True);
            var actor = scene.GetActorGameEntity(0);
            Assert.That(actor.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.Zero);
            Assert.That(Vector3.ProjectOnPlane(actor.Transform.Position - front, Vector3.up).magnitude, Is.LessThanOrEqualTo(.3f));
        }

        private static void Pal3ANaturalAssertWenHui()
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetActor(1).GetScriptId(), Is.EqualTo(2008));
            Assert.That(scene.GetActorGameEntity(1).GetComponent<ActorController>().IsActive, Is.True);
        }

        private static bool Pal3ANaturalReady(int story, string city, string room) =>
            Get<IUserVariableStore<ushort, int>>().Get(ScriptConstants.MainStoryVariableId) == story &&
            Pal3ANaturalSceneIs(city, room) && Get<PlayerActorManager>().GetPlayerActorId() == 0 &&
            NaturalOpeningCanControl() && Get<ScriptManager>().GetNumberOfRunningScripts() == 0;

        private static bool Pal3ANaturalSceneIs(string city, string room)
        {
            var address = Get<SceneManager>().CurrentSceneAddress;
            return string.Equals(address.City, city, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(address.Scene, room, StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerator Pal3ANaturalObject(int id, uint script, Func<bool> completed, NaturalOpeningEvents events)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            SceneObject target = scene.GetSceneObject(id);
            Assert.That(target.IsActivated, Is.True);
            Assert.That(target.ObjectInfo.ScriptId, Is.EqualTo(script));
            var rectangle = target.ObjectInfo.TileMapTriggerRect;
            Pal3ANaturalTrace("approach-object-" + id + "-script-" + script, events);
            for (int attempt = 0; attempt < 12 && !completed() && !Pal3ANaturalScriptIsRunning(script); attempt++)
            {
                if (rectangle.IsEmpty)
                {
                    yield return Pal3ANaturalWalk(() => target.GetRendererBounds().center, 1.8f, null,
                        target.ObjectInfo.LayerIndex, null, events);
                    yield return Pal3ANaturalResumeApproach(script, completed, events);
                    if (completed() || Pal3ANaturalScriptIsRunning(script))
                        break;
                    yield return Pal3ANaturalFaceActor(target.GetRendererBounds().center);
                    yield return Pal3ANaturalResumeApproach(script, completed, events);
                    if (completed() || Pal3ANaturalScriptIsRunning(script))
                        break;
                    Assert.That(NaturalOpeningCanControl(), Is.True);
                    yield return NaturalOpeningKey(Key.Space);
                }
                else
                {
                    var center = new Vector2Int((rectangle.Left + rectangle.Right) / 2, (rectangle.Top + rectangle.Bottom) / 2);
                    yield return Pal3ANaturalWalk(() => scene.GetTilemap().GetWorldPosition(center, target.ObjectInfo.LayerIndex),
                        0f, rectangle, target.ObjectInfo.LayerIndex, null, events);
                }
                yield return Pal3ANaturalResumeApproach(script, completed, events);
                Pal3ANaturalTrace("object-" + id + "-approach-attempt-" + (attempt + 1), events);
            }
            Assert.That(completed() || Pal3ANaturalScriptIsRunning(script), Is.True,
                "Normal input must start this actual object script, rather than waiting for an unstarted event.");
            yield return Pal3ANaturalAdvance(completed, events);
            if (!ReferenceEquals(Get<SceneManager>().GetCurrentScene(), scene))
            {
                // Production scene entry suppresses trigger reentry for one second.
                yield return new WaitForSecondsRealtime(1.1f);
                Assert.That(completed(), Is.True);
            }
        }

        private static IEnumerator Pal3ANaturalTrigger(uint script, int[] ids, Func<bool> completed, NaturalOpeningEvents events)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            var actor = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
            var movement = actor.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            var obstacles = scene.GetAllActiveActorBlockingTilePositions(movement.GetCurrentLayerIndex(),
                new[] { Get<PlayerActorManager>().GetPlayerActorId() });
            var reachable = new List<(SceneObject Target, int Steps)>();
            foreach (SceneObject target in scene.GetSceneObjects().Where(item => item.IsActivated &&
                item.ObjectInfo.ScriptId == script && ids.Contains((int)item.ObjectInfo.Id)))
            {
                var area = target.ObjectInfo.TileMapTriggerRect;
                Assert.That(area.IsEmpty, Is.False);
                if (target.ObjectInfo.LayerIndex != movement.GetCurrentLayerIndex())
                    continue;
                for (int tileX = area.Left; tileX <= area.Right; tileX++)
                    for (int tileY = area.Top; tileY <= area.Bottom; tileY++)
                    {
                        var goal = new Vector2Int(tileX, tileY);
                        if (!map.TryGetTile(goal, target.ObjectInfo.LayerIndex, out var tile) || !tile.IsWalkable() || obstacles.Contains(goal))
                            continue;
                        Vector2Int[] path = map.FindPathToTilePositionThreadSafe(movement.GetTilePosition(), goal,
                            target.ObjectInfo.LayerIndex, obstacles, requireReachable: true);
                        if (path.Length > 0)
                            reachable.Add((target, path.Length));
                    }
            }
            Assert.That(reachable, Is.Not.Empty, "Choose an actual reachable trigger; do not assume a unique2006 allocation.");
            SceneObject chosen = reachable.OrderBy(item => item.Steps).First().Target;
            yield return Pal3ANaturalObject(chosen.ObjectInfo.Id, script, completed, events);
        }

        private static IEnumerator Pal3ANaturalNpc(int id, uint script, Func<bool> completed, NaturalOpeningEvents events,
            bool allowBattle = false, float approachRange = 1.6f)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetActor(id).GetScriptId(), Is.EqualTo(script));
            var actor = scene.GetActorGameEntity(id);
            Assert.That(actor.GetComponent<ActorController>().IsActive, Is.True);
            for (int attempt = 0; attempt < 6 && !completed() && !Pal3ANaturalScriptIsRunning(script); attempt++)
            {
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                yield return Pal3ANaturalWalk(() => actor.Transform.Position, approachRange, null,
                    actor.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), id, events);
                yield return Pal3ANaturalResumeApproach(script, completed, events);
                if (completed() || Pal3ANaturalScriptIsRunning(script))
                    break;
                yield return Pal3ANaturalFaceActor(actor.Transform.Position);
                yield return Pal3ANaturalResumeApproach(script, completed, events);
                if (completed() || Pal3ANaturalScriptIsRunning(script))
                    break;
                Assert.That(NaturalOpeningCanControl(), Is.True);
                yield return NaturalOpeningKey(Key.Space);
                yield return Pal3ANaturalResumeApproach(script, completed, events);
                Pal3ANaturalTrace("actor-" + id + "-script-" + script + "-attempt-" + (attempt + 1), events);
            }
            Assert.That(completed() || Pal3ANaturalScriptIsRunning(script), Is.True,
                "Actual facing and Space must start the selected live actor's script.");
            yield return Pal3ANaturalAdvance(completed, events, allowBattle);
        }

        private static IEnumerator Pal3ANaturalResumeApproach(uint script, Func<bool> completed, NaturalOpeningEvents events)
        {
            if (completed() || Pal3ANaturalScriptIsRunning(script))
                yield break;
            // A legitimate unrelated auto event may take control along a walking route.
            // Let its actual runner finish, then continue walking; never wait for an unstarted target event.
            if (!NaturalOpeningCanControl() || Get<ScriptManager>().GetNumberOfRunningScripts() != 0)
                yield return Pal3ANaturalAdvance(() => completed() || Pal3ANaturalScriptIsRunning(script) ||
                    NaturalOpeningCanControl() && Get<ScriptManager>().GetNumberOfRunningScripts() == 0, events);
        }

        private static IEnumerator Pal3ANaturalFocusGameView()
        {
            if (Gamepad.current is { native: false } pad)
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
            }
#if UNITY_EDITOR
            Assert.That(Application.isBatchMode, Is.False, "Formal battle input needs a real focused QA Game view.");
            Type gameViewType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
            Assert.That(gameViewType, Is.Not.Null);
            UnityEditor.EditorWindow view = UnityEditor.EditorWindow.GetWindow(gameViewType);
            float deadline = Time.realtimeSinceStartup + 45f;
            float nextAttempt = 0f;
            int stableFrames = 0;
            while (stableFrames < 2 && Time.realtimeSinceStartup < deadline)
            {
                if ((!Application.isFocused || UnityEditor.EditorWindow.focusedWindow != view) &&
                    Time.realtimeSinceStartup >= nextAttempt)
                {
                    Debug.Log($"Natural A QA Game view focus requested. focused={Application.isFocused}, window={UnityEditor.EditorWindow.focusedWindow?.GetType().FullName ?? "none"}.");
                    view.Show();
                    view.Focus();
                    nextAttempt = Time.realtimeSinceStartup + .5f;
                }
                yield return null;
                stableFrames = Application.isFocused && UnityEditor.EditorWindow.focusedWindow == view ? stableFrames + 1 : 0;
            }
            Assert.That(stableFrames == 2 && Application.isFocused && UnityEditor.EditorWindow.focusedWindow == view, Is.True,
                "Actual QA Game view focus; never bypass the production battle focus predicate.");
#else
            yield return Wait(() => Application.isFocused, "Actual QA Game view focus; never bypass the production battle focus predicate.");
#endif
            Debug.Log("Natural route actual Game view focus: " + Application.isFocused);
        }

        private static bool Pal3ANaturalScriptIsRunning(uint script)
        {
            var scripts = Get<ScriptManager>();
            return new[] { "_runningScripts", "_pendingScripts" }
                .SelectMany(field => ((IEnumerable)Field(scripts, field)).Cast<PalScriptRunner>())
                .Any(runner => runner.ScriptId == script && runner.ScriptType == PalScriptType.Scene && !runner.IsCompleted);
        }

        private static Gamepad Pal3ANaturalVirtualGamepad()
        {
            Gamepad pad = Gamepad.current;
            if (pad is { native: false, added: true, enabled: true })
                return pad;
            return InputSystem.devices.OfType<Gamepad>().FirstOrDefault(device => !device.native && device.added && device.enabled)
                ?? CreateTestDevice<Gamepad>();
        }

        private static Vector2 Pal3ANaturalComputeStick(Vector3 worldDirection, MovementMode mode, float walkTarget)
        {
            Vector3 horizontal = Vector3.ProjectOnPlane(worldDirection, Vector3.up);
            if (!float.IsFinite(horizontal.x) || !float.IsFinite(horizontal.z) || horizontal.sqrMagnitude < 1e-8f)
                return Vector2.zero;
            var camera = Get<global::Pal3.Game.Camera.CameraManager>().GetCameraTransform();
            Vector3 right = Vector3.ProjectOnPlane(camera.Right, Vector3.up);
            Vector3 forward = Vector3.ProjectOnPlane(camera.Forward, Vector3.up);
            Assert.That(right.magnitude, Is.GreaterThan(.01f));
            Assert.That(forward.magnitude, Is.GreaterThan(.01f));
            float det = (right.x * forward.z) - (right.z * forward.x);
            Vector2 dir = Mathf.Abs(det) > 1e-4f
                ? new Vector2(((horizontal.x * forward.z) - (horizontal.z * forward.x)) / det, ((right.x * horizontal.z) - (right.z * horizontal.x)) / det)
                : new Vector2(Vector3.Dot(horizontal, right.normalized) / right.magnitude, Vector3.Dot(horizontal, forward.normalized) / forward.magnitude);
            if (!float.IsFinite(dir.x) || !float.IsFinite(dir.y) || dir.sqrMagnitude < 1e-8f)
                return Vector2.zero;
            if (mode == MovementMode.Run)
                return dir.normalized;
            static float Deadzone(float value, float min, float max) =>
                value < min ? 0f : value > max ? 1f : (value - min) / (max - min);
            float min = float.IsFinite(InputSystem.settings.defaultDeadzoneMin) ? Mathf.Clamp(InputSystem.settings.defaultDeadzoneMin, 0f, .45f) : .125f;
            float max = float.IsFinite(InputSystem.settings.defaultDeadzoneMax) ? Mathf.Clamp(InputSystem.settings.defaultDeadzoneMax, min + .25f, 1f) : .925f;
            float controlMag = min + (Mathf.Clamp(walkTarget, .1f, .55f) * (max - min));
            float raw = min + (controlMag * (max - min));
            float actionMag = Deadzone(Deadzone(raw, min, max), min, max);
            Assert.That(actionMag, Is.GreaterThan(.01f).And.LessThan(.7f),
                "Walk stick must clear both control and binding StickDeadzone while staying in Walk mode.");
            return dir.normalized * raw;
        }

        private static IEnumerator Pal3ANaturalFaceActor(Vector3 target)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            var address = Get<SceneManager>().CurrentSceneAddress;
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            var player = scene.GetActorGameEntity(playerId);
            var movement = player.GetComponent<ActorMovementController>();
            Gamepad pad = Pal3ANaturalVirtualGamepad();
            float deadline = Time.realtimeSinceStartup + 2f;
            bool stickHeld = false, released = false;
            try
            {
                while (Get<SceneManager>().CurrentSceneAddress == address &&
                    ReferenceEquals(Get<SceneManager>().GetCurrentScene(), scene) && NaturalOpeningCanControl())
                {
                    int currentId = Get<PlayerActorManager>().GetPlayerActorId();
                    if (currentId != playerId)
                    {
                        playerId = currentId;
                        player = scene.GetActorGameEntity(playerId);
                        if (player == null)
                            break;
                        movement = player.GetComponent<ActorMovementController>();
                    }
                    if (player == null || movement == null)
                        break;
                    Vector3 direction = Vector3.ProjectOnPlane(target - player.Transform.Position, Vector3.up);
                    Vector3 facing = Vector3.ProjectOnPlane(movement.Transform.Forward, Vector3.up);
                    if (direction.sqrMagnitude < .0001f || Vector3.Angle(facing, direction) <= 8f)
                        break;
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline),
                        $"Real Walk-stick input did not face target: pos={player.Transform.Position}, tile={movement.GetTilePosition()}, target={target}, angle={Vector3.Angle(facing, direction):F1}, collision={movement.IsDuringCollision()}.");
                    Vector2 stick = Pal3ANaturalComputeStick(direction, MovementMode.Walk, .25f);
                    if (stick.sqrMagnitude > 0f)
                    {
                        InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = stick });
                        stickHeld = true;
                    }
                    else if (stickHeld)
                    {
                        InputSystem.QueueStateEvent(pad, new GamepadState());
                        stickHeld = false;
                    }
                    yield return null;
                }
            }
            finally
            {
                if (stickHeld && pad is { added: true })
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    stickHeld = false;
                    released = true;
                }
            }
            if (released)
                yield return null;
        }

        private static IEnumerator Pal3ANaturalWalk(Func<Vector3> target, float range, Core.Primitives.GameBoxRect? rectangle,
            int layer, int? targetActor, NaturalOpeningEvents events)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            var address = Get<SceneManager>().CurrentSceneAddress;
            int player = Get<PlayerActorManager>().GetPlayerActorId();
            var entity = scene.GetActorGameEntity(player);
            var movement = entity.GetComponent<ActorMovementController>();
            var action = entity.GetComponent<ActorActionController>();
            var actor = scene.GetActor(player);
            Tilemap map = scene.GetTilemap();
            Gamepad pad = Pal3ANaturalVirtualGamepad();
            float start = Time.realtimeSinceStartup, deadline = start + 120f, nextTrace = 0f;
            float lastReplan = -10f, lastTargetReplan = -10f, lastWpProgress = start, lastProgress = start;
            Vector2Int[] path = null;
            int pathIndex = 0, replans = 0, frames = 0, stuckFrames = 0, layerTransitions = 0, prevLayer = movement.GetCurrentLayerIndex();
            Vector2Int plannedGoal = default;
            Vector3 plannedTarget = default, progressTarget = target(), prevPos = entity.Transform.Position, lastDir = Vector3.zero;
            bool hasPrev = false, stickHeld = false, modeSet = false, visitedNewTile = false;
            var visitedTiles = new HashSet<Vector2Int>();
            MovementMode mode = MovementMode.Run;
            float moveSpeed = 0f, bestWpDist = float.PositiveInfinity, bestRemaining = float.PositiveInfinity;
            float planBestRemaining = float.PositiveInfinity, bestFinal = float.PositiveInfinity;
            float frameDisp = 0f, dirProgress = 0f;
            Vector2 queuedStick = Vector2.zero;
            string lastReplanReason = "none", exitReason = "control-or-scene-ended";

            static float Horizontal(Vector3 a, Vector3 b) => Vector3.ProjectOnPlane(a - b, Vector3.up).magnitude;

            static float SegDist(Vector3 p, Vector3 a, Vector3 b)
            {
                Vector2 ab = new Vector2(b.x - a.x, b.z - a.z);
                float t = ab.sqrMagnitude < 1e-8f ? 0f : Mathf.Clamp01(Vector2.Dot(new Vector2(p.x - a.x, p.z - a.z), ab) / ab.sqrMagnitude);
                return Vector2.Distance(new Vector2(p.x, p.z), new Vector2(a.x, a.z) + (ab * t));
            }

            float Remaining(Vector3 pos, Vector3 desiredPos)
            {
                if (path == null || pathIndex >= path.Length)
                    return rectangle.HasValue && path != null ? 0f : Horizontal(pos, desiredPos);
                Vector3 cur = map.GetWorldPosition(path[pathIndex], layer);
                float total = Horizontal(pos, cur);
                for (int i = pathIndex; i < path.Length - 1; i++)
                {
                    Vector3 next = map.GetWorldPosition(path[i + 1], layer);
                    total += Horizontal(cur, next);
                    cur = next;
                }
                return rectangle.HasValue ? total : total + Horizontal(cur, desiredPos);
            }

            string Diag(Vector3 pos, Vector2Int fromTile, int actualLayer, Vector3 desiredPos, Vector2Int realGoal, float rem, float stuckSec, string stuckReason) =>
                $"room={address}, actor={player}, from={fromTile}, goal={realGoal}, plannedGoal={plannedGoal}, target={desiredPos}, range={range}, layer={layer}/{actualLayer}, focused={Application.isFocused}, path={pathIndex}/{path?.Length ?? 0}, stick={queuedStick}, pad={(pad is { added: true } ? pad.leftStick.ReadValue().ToString() : "none")}, mode={mode}, speed={moveSpeed:F2}, disp={frameDisp:F3}, dirProg={dirProgress:F3}, dist={Horizontal(pos, desiredPos):F2}, rem={rem:F2}(best={bestRemaining:F2},plan={planBestRemaining:F2},vis={visitedTiles.Count}), col={movement.IsDuringCollision()}, act={action?.GetCurrentAction()}, replans={replans}({lastReplanReason}), stuck={stuckSec:F1}s({stuckReason}).";

            try
            {
                while (Get<SceneManager>().CurrentSceneAddress == address &&
                    ReferenceEquals(Get<SceneManager>().GetCurrentScene(), scene) && NaturalOpeningCanControl())
                {
                    float now = Time.realtimeSinceStartup;
                    int currentPlayer = Get<PlayerActorManager>().GetPlayerActorId();
                    bool actorChanged = currentPlayer != player;
                    if (actorChanged)
                    {
                        player = currentPlayer;
                        entity = scene.GetActorGameEntity(player);
                        if (entity == null)
                            break;
                        movement = entity.GetComponent<ActorMovementController>();
                        action = entity.GetComponent<ActorActionController>();
                        actor = scene.GetActor(player);
                        hasPrev = false;
                    }
                    if (entity == null || movement == null || actor == null)
                        break;
                    Vector3 pos = entity.Transform.Position;
                    Vector2Int from = movement.GetTilePosition();
                    int actualLayer = movement.GetCurrentLayerIndex();
                    Vector3 desired = target();
                    Vector2Int goal = map.GetTilePosition(desired, layer);
                    float dist = Horizontal(pos, desired);
                    if (hasPrev)
                    {
                        Vector3 d = Vector3.ProjectOnPlane(pos - prevPos, Vector3.up);
                        frameDisp = d.magnitude;
                        dirProgress = lastDir.sqrMagnitude > 1e-6f ? Vector3.Dot(d, lastDir) : 0f;
                    }
                    if (rectangle.HasValue ? rectangle.Value.IsPointInsideRect(from.x, from.y) : dist <= range)
                    {
                        exitReason = "arrived";
                        break;
                    }
                    float walkSpeed = actor.GetMovementSpeed(MovementMode.Walk);
                    float runSpeed = actor.GetMovementSpeed(MovementMode.Run);
                    Assert.That(float.IsFinite(walkSpeed) && walkSpeed > 0f && float.IsFinite(runSpeed) && runSpeed > 0f, Is.True);
                    if (now >= deadline)
                        Assert.Fail("Input-driven route timed out; inspect actual NAV/actor/camera evidence before changing product movement. " +
                            Diag(pos, from, actualLayer, desired, goal, Remaining(pos, desired), now - lastProgress, "deadline"));
                    if (path != null)
                    {
                        const float waypointReach = .22f;
                        int maxAdvance = rectangle.HasValue ? path.Length - 1 : path.Length;
                        while (pathIndex < maxAdvance)
                        {
                            Vector3 wp = map.GetWorldPosition(path[pathIndex], layer);
                            if (Horizontal(pos, wp) > waypointReach && !(hasPrev && SegDist(wp, prevPos, pos) <= waypointReach))
                                break;
                            pathIndex++;
                            bestWpDist = Horizontal(pos, pathIndex < path.Length ? map.GetWorldPosition(path[pathIndex], layer) : desired);
                            lastWpProgress = now;
                        }
                    }
                    string replanReason = path == null ? "initial"
                        : actorChanged ? "actor-changed"
                        : actualLayer != prevLayer && actualLayer == layer ? "layer-changed"
                        : !rectangle.HasValue && Horizontal(desired, plannedTarget) > Mathf.Max(.35f, range * .5f) && now - lastTargetReplan >= .2f ? "target-moved"
                        : Horizontal(pos, pathIndex < path.Length ? map.GetWorldPosition(path[pathIndex], layer) : desired) > bestWpDist + 1.2f && now - lastReplan >= .75f ? "off-path"
                        : now - lastWpProgress >= 1.2f && now - lastReplan >= .75f ? "stalled"
                        : null;
                    if (replanReason != null)
                    {
                        var obstacles = scene.GetAllActiveActorBlockingTilePositions(layer, new[] { player, targetActor ?? -1 });
                        Vector2Int[] nextPath = null;
                        Vector2Int chosenGoal = goal;
                        if (rectangle is { } area)
                        {
                            var candidates = new List<Vector2Int>();
                            for (int x = area.Left; x <= area.Right; x++)
                                for (int y = area.Top; y <= area.Bottom; y++)
                                    if (map.TryGetTile(new Vector2Int(x, y), layer, out var nav) && nav.IsWalkable() && !obstacles.Contains(new Vector2Int(x, y)))
                                        candidates.Add(new Vector2Int(x, y));
                            foreach (Vector2Int c in candidates.OrderBy(t => Vector2Int.Distance(from, t)))
                            {
                                Vector2Int[] proposed = map.FindPathToTilePositionThreadSafe(from, c, layer, obstacles, requireReachable: true);
                                if (proposed.Length > 0)
                                {
                                    nextPath = proposed;
                                    chosenGoal = c;
                                    break;
                                }
                            }
                        }
                        else if (map.TryGetTile(from, layer, out var fromNav) && fromNav.IsWalkable() && !obstacles.Contains(from) &&
                            (from == goal || Horizontal(map.GetWorldPosition(from, layer), desired) <= range))
                        {
                            nextPath = Array.Empty<Vector2Int>();
                            chosenGoal = from;
                        }
                        else
                        {
                            int radius = Mathf.Max(1, Mathf.CeilToInt((range + .6f) / .6f));
                            var candidates = new List<(Vector2Int Tile, float Dist)>();
                            for (int x = goal.x - radius; x <= goal.x + radius; x++)
                                for (int y = goal.y - radius; y <= goal.y + radius; y++)
                                {
                                    var tile = new Vector2Int(x, y);
                                    if (!map.TryGetTile(tile, layer, out var nav) || !nav.IsWalkable() || obstacles.Contains(tile))
                                        continue;
                                    float cDist = Horizontal(map.GetWorldPosition(tile, layer), desired);
                                    if (tile == goal || cDist <= Mathf.Max(range, .65f))
                                        candidates.Add((tile, cDist));
                                }
                            foreach (var c in candidates
                                .OrderBy(item => item.Tile == goal && range <= .65f ? 0 : item.Dist <= range ? 1 : 2)
                                .ThenBy(item => range <= .65f ? item.Dist : Vector2Int.Distance(from, item.Tile))
                                .ThenBy(item => item.Dist))
                            {
                                if (c.Tile == from)
                                {
                                    nextPath = Array.Empty<Vector2Int>();
                                    chosenGoal = from;
                                    break;
                                }
                                Vector2Int[] proposed = map.FindPathToTilePositionThreadSafe(from, c.Tile, layer, obstacles, requireReachable: true);
                                if (proposed.Length > 0)
                                {
                                    nextPath = proposed;
                                    chosenGoal = c.Tile;
                                    break;
                                }
                            }
                        }
                        Assert.That(nextPath, Is.Not.Null, "No reachable input waypoint; distinguish a fixture target from a blocked gameplay route. " +
                            Diag(pos, from, actualLayer, desired, goal, dist, now - lastProgress, "unreachable"));
                        bool initial = path == null;
                        path = nextPath;
                        pathIndex = 0;
                        plannedGoal = chosenGoal;
                        plannedTarget = desired;
                        replans++;
                        lastReplanReason = replanReason;
                        lastReplan = now;
                        if (replanReason == "target-moved")
                            lastTargetReplan = now;
                        if (replanReason == "layer-changed")
                            layerTransitions++;
                        bestWpDist = Horizontal(pos, path.Length > 0 ? map.GetWorldPosition(path[0], layer) : desired);
                        lastWpProgress = now;
                        float newRemaining = Remaining(pos, desired);
                        planBestRemaining = newRemaining;
                        visitedNewTile = false;
                        if (initial || replanReason == "actor-changed" || (replanReason == "layer-changed" && layerTransitions <= 4))
                        {
                            bestRemaining = newRemaining;
                            bestFinal = rectangle.HasValue ? newRemaining : dist;
                            lastProgress = now;
                            progressTarget = desired;
                            stuckFrames = 0;
                            visitedTiles.Clear();
                        }
                        visitedTiles.Add(from);
                        if (replans <= 6)
                            Debug.Log($"Natural A route plan ({replanReason}, #{replans}): room={address}, from={from}, goal={goal}, plannedGoal={plannedGoal}, pathLen={path.Length}, dist={dist:F2}m.");
                    }
                    Vector3 steerTarget = pathIndex < path.Length ? map.GetWorldPosition(path[pathIndex], layer) : desired;
                    if (Horizontal(pos, steerTarget) < bestWpDist - .15f)
                    {
                        bestWpDist = Horizontal(pos, steerTarget);
                        lastWpProgress = now;
                    }
                    if (visitedTiles.Add(from))
                        visitedNewTile = true;
                    float remaining = Remaining(pos, desired);
                    float finalDist = rectangle.HasValue ? remaining : dist;
                    if (!rectangle.HasValue && Horizontal(desired, progressTarget) >= .5f)
                    {
                        bestRemaining = remaining;
                        planBestRemaining = remaining;
                        bestFinal = finalDist;
                        lastProgress = now;
                        progressTarget = desired;
                        stuckFrames = 0;
                        visitedTiles.Clear();
                        visitedTiles.Add(from);
                        visitedNewTile = false;
                    }
                    else if (remaining < bestRemaining - .25f || finalDist < bestFinal - .2f ||
                        (visitedNewTile && remaining < planBestRemaining - .25f))
                    {
                        bestRemaining = Mathf.Min(bestRemaining, remaining);
                        planBestRemaining = Mathf.Min(planBestRemaining, remaining);
                        bestFinal = Mathf.Min(bestFinal, finalDist);
                        lastProgress = now;
                        stuckFrames = 0;
                        visitedNewTile = false;
                    }
                    else
                        stuckFrames++;
                    float stuckSec = now - lastProgress;
                    if (stuckSec >= 8f && stuckFrames >= 20)
                    {
                        string reason = movement.IsDuringCollision() ? "blocked-collision"
                            : string.Equals(action?.GetCurrentAction(), ActorConstants.ActionToNameMap[ActorActionType.Stand], StringComparison.OrdinalIgnoreCase) ? "blocked-standing"
                            : "no-progress";
                        Assert.Fail("Natural A route stopped after bounded no-progress ceiling. " +
                            Diag(pos, from, actualLayer, desired, goal, remaining, stuckSec, reason));
                    }
                    float enterWalk = Mathf.Max(.45f, runSpeed * .12f);
                    float decel = rectangle.HasValue ? remaining : Mathf.Max(0f, remaining - range);
                    if (!modeSet)
                    {
                        mode = decel <= enterWalk ? MovementMode.Walk : MovementMode.Run;
                        modeSet = true;
                    }
                    else if (mode == MovementMode.Run && decel <= enterWalk)
                        mode = MovementMode.Walk;
                    else if (mode == MovementMode.Walk && decel >= enterWalk + .6f)
                        mode = MovementMode.Run;
                    moveSpeed = mode == MovementMode.Run ? runSpeed : walkSpeed;
                    Vector3 steer = Vector3.ProjectOnPlane(steerTarget - pos, Vector3.up);
                    if (steer.sqrMagnitude < 1e-6f && !rectangle.HasValue)
                        steer = Vector3.ProjectOnPlane(desired - pos, Vector3.up);
                    Vector2 stick = steer.sqrMagnitude >= 1e-6f ? Pal3ANaturalComputeStick(steer, mode, .35f) : Vector2.zero;
                    if (stick.sqrMagnitude > 0f)
                    {
                        InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = stick });
                        queuedStick = stick;
                        lastDir = steer.normalized;
                        stickHeld = true;
                    }
                    else if (stickHeld)
                    {
                        InputSystem.QueueStateEvent(pad, new GamepadState());
                        queuedStick = Vector2.zero;
                        lastDir = Vector3.zero;
                        stickHeld = false;
                    }
                    if (now >= nextTrace)
                    {
                        Pal3ANaturalTrace("route-walking", events);
                        Debug.Log("Natural route input: " + Diag(pos, from, actualLayer, desired, goal, remaining, stuckSec, "none"));
                        nextTrace = now + 5f;
                    }
                    prevPos = pos;
                    prevLayer = actualLayer;
                    hasPrev = true;
                    frames++;
                    yield return null;
                }
            }
            finally
            {
                if (stickHeld && pad is { added: true })
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    stickHeld = false;
                }
            }
            if (frames > 0)
                Debug.Log($"Natural A route exit ({exitReason}): room={address}, frames={frames}, replans={replans}({lastReplanReason}), mode={mode}, speed={moveSpeed:F2}.");
            yield return null;
        }

        private static IEnumerator Pal3ANaturalSteerTowards(Vector3 target, float maxDuration = .12f, Func<bool> completed = null)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            var address = Get<SceneManager>().CurrentSceneAddress;
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            var entity = scene.GetActorGameEntity(playerId);
            var actor = scene.GetActor(playerId);
            float walkSpeed = actor.GetMovementSpeed(MovementMode.Walk), runSpeed = actor.GetMovementSpeed(MovementMode.Run);
            Assert.That(float.IsFinite(walkSpeed) && walkSpeed > 0f && float.IsFinite(runSpeed) && runSpeed > 0f, Is.True);
            Vector3 initial = Vector3.ProjectOnPlane(target - entity.Transform.Position, Vector3.up);
            if (initial.sqrMagnitude < 1e-6f || completed?.Invoke() == true)
                yield break;
            MovementMode mode = initial.magnitude <= Mathf.Max(.45f, runSpeed * .12f) ? MovementMode.Walk : MovementMode.Run;
            float speed = mode == MovementMode.Run ? runSpeed : walkSpeed;
            Vector3 initialDir = initial.normalized;
            Gamepad pad = Pal3ANaturalVirtualGamepad();
            float until = Time.realtimeSinceStartup + Mathf.Min(Mathf.Max(0f, maxDuration), Mathf.Max(.02f, initial.magnitude / speed));
            bool stickHeld = false;
            try
            {
                while (Get<SceneManager>().CurrentSceneAddress == address &&
                    ReferenceEquals(Get<SceneManager>().GetCurrentScene(), scene) &&
                    NaturalOpeningCanControl() && completed?.Invoke() != true)
                {
                    int currentId = Get<PlayerActorManager>().GetPlayerActorId();
                    if (currentId != playerId)
                    {
                        playerId = currentId;
                        entity = scene.GetActorGameEntity(playerId);
                    }
                    if (entity == null)
                        break;
                    Vector3 rem = Vector3.ProjectOnPlane(target - entity.Transform.Position, Vector3.up);
                    if (rem.magnitude <= .05f || Vector3.Dot(rem, initialDir) <= 0f)
                        break;
                    Vector2 stick = Pal3ANaturalComputeStick(rem, mode, .35f);
                    if (stick.sqrMagnitude > 0f)
                    {
                        InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = stick });
                        stickHeld = true;
                    }
                    else if (stickHeld)
                    {
                        InputSystem.QueueStateEvent(pad, new GamepadState());
                        stickHeld = false;
                    }
                    yield return null;
                    if (Time.realtimeSinceStartup >= until)
                        break;
                }
            }
            finally
            {
                if (stickHeld && pad is { added: true })
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    stickHeld = false;
                }
            }
            yield return null;
        }

        private static IEnumerator Pal3ANaturalAdvance(Func<bool> completed, NaturalOpeningEvents events, bool allowBattle = false)
        {
            float deadline = Time.realtimeSinceStartup + 900f;
            float nextTrace = 0f;
            var dialogue = Get<DialogueManager>();
            var caption = Get<CaptionRenderer>();
            var scripts = Get<ScriptManager>();
            Func<bool> suspendOwner = scripts.SuspendUpdates;
            Assert.That(suspendOwner, Is.Not.Null);
            while (!completed())
            {
                Assert.That(Time.timeScale, Is.EqualTo(1f));
                Assert.That(scripts.SuspendUpdates, Is.SameAs(suspendOwner),
                    "Keep the real pause delegate: Combat, destination loading and game-time pause remain production-owned.");
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Natural A mainline timed out; preserve real runner/waiter diagnostics.");
                if (Time.realtimeSinceStartup >= nextTrace)
                {
                    Pal3ANaturalTrace("mainline-advancing", events);
                    nextTrace = Time.realtimeSinceStartup + 5f;
                }
                GameState state = Get<GameStateManager>().GetCurrentState();
                if (state == GameState.Combat)
                {
                    Assert.That(allowBattle, Is.True, "An earlier route interaction unexpectedly entered battle.");
                    yield return Wait(() => Get<BattleManager>().Session != null, "actual195 creates its formal battle session");
                    yield return Pal3ANaturalWinCombat(events);
                    // The original2008 runner still owns its post-battle Cutscene; continue advancing it here.
                }
                else if (state == GameState.VideoPlaying)
                    yield return NaturalOpeningKey(Key.Escape);
                else if (((Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas")).enabled)
                {
                    var choices = (List<GameObject>)Field(dialogue, "_selectionButtons");
                    Button choice = choices.Select(item => item.GetComponentInChildren<Button>())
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
                else if (state == GameState.Cutscene &&
                    (((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha > .9f || Field(caption, "_page") is GameObject))
                    yield return NaturalOpeningKey(Key.Space);
                else
                    yield return null;
            }
            Pal3ANaturalTrace("mainline-event-complete", events);
            yield return null;
        }

        private static IEnumerator Pal3ANaturalCheckpoint(string label, int story, NaturalOpeningEvents events)
        {
            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            var scene = Get<SceneManager>().GetCurrentScene();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Vector3 movementSpot = player.Transform.Position;
            int movementLayer = movement.GetCurrentLayerIndex();
            Vector2Int stopTile = movement.GetTilePosition();
            Assert.That(Pal3ANaturalReady(story, "q01", "q01"), Is.True);
            Assert.That(scene.GetSceneObjects().Where(item => item.IsActivated &&
                item.ObjectInfo.Type == SceneObjectType.AutoTrigger && item.ObjectInfo.LayerIndex == movementLayer &&
                !item.ObjectInfo.TileMapTriggerRect.IsEmpty).Any(item =>
                    item.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(stopTile.x, stopTile.y)), Is.False,
                "The original script's final position must be outside an entrance trigger before testing a stable stop.");
            yield return NaturalOpeningKey(Key.Escape);
            yield return Wait(() => menu.IsOpen, "A natural route gameplay checkpoint menu");
            Assert.That((bool)Field(menu, "_isInInitView"), Is.False);
            Assert.That(saves.CanSave(), Is.True, "Use ordinary town save admission after the actual story runner has retired.");
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            JToken expected = Pal3ANaturalDurableState(snapshot);
            int slot = Enumerable.Range(1, 97).First(index => !saves.SaveSlotExists(index));
            Assert.That(saves.SaveGameStateToSlot(slot), Is.True);
            var card = saves.GetSlotCardData(slot);
            Pal3ANaturalAssertJpeg(card.Screenshot, label);
            Pal3ANaturalWrite(label + "-checkpoint.json", JsonConvert.SerializeObject(snapshot, Formatting.Indented));
            Pal3ANaturalWrite(label + "-durable.json", expected.ToString(Formatting.Indented));
            Get<InventoryManager>().Execute(new InventoryAddMoneyCommand(snapshot.Money == int.MaxValue ? -1 : 1));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.Not.EqualTo(snapshot.Money));
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen && (bool)Field(menu, "_isInInitView"), "A natural route real title");
            Assert.That(View().Title, Is.EqualTo("标题"));
            Assert.That(ButtonFor("新的故事").isActiveAndEnabled, Is.True);
            int dialogueCount = events.Dialogues;
            int movieCount = events.Movies.Count;
            Assert.That(saves.TryLoadSlot(slot, card.Revision, menu.HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring && Pal3ANaturalReady(story, "q01", "q01"),
                "A natural route production revision-checked checkpoint restore");
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo((snapshot.City, snapshot.Scene)));
            Assert.That(JToken.DeepEquals(expected, Pal3ANaturalDurableState((GameSaveSnapshot)Call(saves, "CaptureSnapshot"))), Is.True,
                "Compare durable state before moving anywhere; actor initializer placement is deliberately excluded.");
            Assert.That(events.Dialogues, Is.EqualTo(dialogueCount));
            Assert.That(events.Movies.Count, Is.EqualTo(movieCount));
            Assert.That(Get<BattleManager>().Session, Is.Null);
            // Read-only remembered location, reached with real gamepad input after the durable comparison.
            yield return Pal3ANaturalWalk(() => movementSpot, .3f, null, movementLayer, null, events);
            Assert.That(Pal3ANaturalReady(story, "q01", "q01"), Is.True);
            var restored = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(0);
            Assert.That(restored.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.EqualTo(movementLayer));
            Assert.That(Vector3.ProjectOnPlane(restored.Transform.Position - movementSpot, Vector3.up).magnitude, Is.LessThanOrEqualTo(.3f));
            yield return NaturalOpeningMoveWithKeyboard();
            Assert.That(events.Dialogues, Is.EqualTo(dialogueCount), "Checkpoint reload and free movement must not replay the completed event.");
            Assert.That(events.Movies.Count, Is.EqualTo(movieCount));
            Pal3ANaturalTrace(label + "-restored", events);
        }

        private static JToken Pal3ANaturalDurableState(GameSaveSnapshot snapshot) => JToken.FromObject(new
        {
            Story = snapshot.Variables[ScriptConstants.MainStoryVariableId],
            snapshot.Money,
            snapshot.Items,
            snapshot.Formation,
            snapshot.Battle,
            snapshot.OpenedTasks,
            CompletedTasks = snapshot.CompletedTasks.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
            snapshot.CombatFlags,
            snapshot.LostHp,
            snapshot.LostMp,
            Progress = snapshot.Progress.ToDictionary(item => item.Key, item => new
            {
                item.Value.Level,
                item.Value.Experience,
                item.Value.Equipment,
                item.Value.AttributeOverrides,
                item.Value.SkillUses,
                item.Value.BattleSkills,
                item.Value.BaseAttributeAdjustments,
                item.Value.FieldPoison,
                item.Value.StorySwordAttributes
            })
        });

        private static void Pal3ANaturalAssertBattleContext(BattleContext context)
        {
            Assert.That(context.IsScriptTriggeredBattle, Is.True);
            Assert.That(context.MazeActorId, Is.Null);
            Assert.That(context.EnemyIds.Where(id => id != 0).ToArray(), Is.EqualTo(new uint[] { 701 }));
            Assert.That(context.BattleMusicName, Is.EqualTo("P30").IgnoreCase);
            Assert.That(context.BattleSceneName, Is.EqualTo("q01").IgnoreCase);
        }

        private static object Pal3ANaturalContextEvidence(BattleContext context) => new
        {
            context.IsScriptTriggeredBattle,
            context.MazeActorId,
            context.PlayerActorId,
            context.EnemyIds,
            context.BattleMusicName,
            context.BattleSceneName
        };

        private static IEnumerator Pal3ANaturalWinCombat(NaturalOpeningEvents events)
        {
            var manager = Get<BattleManager>();
            var session = manager.Session;
            var context = (BattleContext)Field(manager, "_context");
            Pal3ANaturalAssertBattleContext(context);
            Assert.That(Get<TeamManager>().IsActorInTeam((PlayerActorId)1), Is.True);
            Assert.That(session.Actors.Any(actor => actor.Id == "party:1" && actor.Side == BattleModel.BattleSide.Ally), Is.True);
            Assert.That(((AudioSource)Field(Get<AudioManager>(), "_musicPlayer")).mute, Is.True,
                "P30 is the separate real battle track; this observes the muted lifecycle without playing audio.");
            float deadline = Time.realtimeSinceStartup + 900f;
            float nextTrace = 0f;
            bool entranceCaptured = false;
            bool readyCaptured = false;
            Gamepad pad = Gamepad.current;
            if (pad == null || pad.native)
                pad = CreateTestDevice<Gamepad>();
            yield return Pal3ANaturalFocusGameView();
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
            try
            {
                // Session completion releases the embedded script waiter. The outer driver owns its following dialogues.
                while (manager.Session != null)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Real boss/input/settlement did not complete; never force a result or manually tick.");
                    Assert.That(Time.timeScale, Is.EqualTo(1f));
                    Assert.That(manager.ShowingGameOver, Is.False, "The natural boss was actually lost; retain the failed result.");
                    if (Time.realtimeSinceStartup >= nextTrace)
                    {
                        Debug.Log($"Natural A combat: focused={Application.isFocused}, status={manager.Session.Status}, waiting={manager.Session.WaitingActor}, inputs={session.RecordedInputCount}, result={manager.Results != null}.");
                        nextTrace = Time.realtimeSinceStartup + 5f;
                    }
                    var preview = (BattlePreview)Field(manager, "_view");
                    if (!entranceCaptured && Field(preview.View, "_presented") is RenderTexture entrance)
                    {
                        Pal3ANaturalCaptureBattle("entrance", entrance, session, context);
                        entranceCaptured = true;
                    }
                    if (!readyCaptured && session.WaitingActor != null)
                    {
                        yield return new WaitForEndOfFrame();
                        yield return null;
                        if (manager.Session == session && session.WaitingActor != null &&
                            Field(preview.View, "_presented") is RenderTexture ready)
                        {
                            Pal3ANaturalCaptureBattle("first-command-ready", ready, session, context);
                            readyCaptured = true;
                        }
                    }
                    if (!Application.isFocused)
                    {
                        yield return Pal3ANaturalFocusGameView();
                        InputSystem.QueueStateEvent(pad, new GamepadState());
                        yield return null;
                    }
                    InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.West));
                    yield return null;
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                    InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                    yield return null;
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                    yield return new WaitForSecondsRealtime(.12f);
                }
                Assert.That(entranceCaptured && readyCaptured, Is.True,
                    "Capture real LateUpdate-prepared entrance and first ready images; pixels alone do not establish complete character visibility.");
                Assert.That(session.Inputs.Any(input => input.Kind == BattleModel.BattleInputKind.Command && !input.FromTestAi &&
                    session.Actors.Any(actor => actor.Id == input.Actor && actor.Side == BattleModel.BattleSide.Ally)), Is.True,
                    "The real HUD must accept at least one manual ally command.");
                Pal3ANaturalWrite("first-battle-inputs.json", JsonConvert.SerializeObject(session.Inputs, Formatting.Indented));
            }
            finally
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
            }
            Pal3ANaturalTrace("scripted-combat-settled-awaiting2008-tail", events);
        }

        private static void Pal3ANaturalCaptureBattle(string label, RenderTexture texture,
            BattleModel.BattleSession session, BattleContext context)
        {
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = texture;
                image.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                image.Apply();
                int colors = image.GetPixels32().Select(color => (color.r, color.g, color.b)).Distinct().Take(65).Count();
                Assert.That(colors, Is.GreaterThan(64), "Read the actual prepared texture; do not render a substitute camera.");
                Pal3ANaturalWriteBytes(label + "-actual-battle-world.png", image.EncodeToPNG());
                Pal3ANaturalWrite(label + "-battle-stage.json", JsonConvert.SerializeObject(new
                {
                    label,
                    context = Pal3ANaturalContextEvidence(context),
                    session.Status,
                    session.WaitingActor,
                    session.Actors,
                    texture.width,
                    texture.height,
                    atLeastColors = colors,
                    time = Time.realtimeSinceStartup,
                    visualInspectionPending = true
                }, Formatting.Indented));
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(image);
            }
        }

        private static void Pal3ANaturalAssertJpeg(byte[] bytes, string label)
        {
            Assert.That(bytes, Is.Not.Null.And.Not.Empty);
            var image = new Texture2D(2, 2, TextureFormat.RGB24, false);
            try
            {
                Assert.That(ImageConversion.LoadImage(image, bytes), Is.True);
                Assert.That(image.width, Is.EqualTo(SaveScreenshot.Size));
                Assert.That(image.height, Is.EqualTo(SaveScreenshot.Size));
                Assert.That(image.GetPixels32().Select(color => (color.r, color.g, color.b)).Distinct().Take(65).Count(), Is.GreaterThan(64));
                Pal3ANaturalWriteBytes(label + "-world.jpg", bytes);
            }
            finally
            {
                UnityEngine.Object.Destroy(image);
            }
        }

        private static void Pal3ANaturalTrace(string stage, NaturalOpeningEvents events)
        {
            NaturalOpeningTrace("natural-a-combat-" + stage, events);
            var scene = Get<SceneManager>().GetCurrentScene();
            int actor = Get<PlayerActorManager>().GetPlayerActorId();
            Debug.Log("Natural A combat route state: " + JsonConvert.SerializeObject(new
            {
                stage,
                actor,
                position = scene?.GetActorGameEntity(actor)?.Transform.Position.ToString(),
                items = Get<InventoryManager>().GetAllItems().ToArray(),
                money = Get<InventoryManager>().GetTotalMoney(),
                progression = Get<PlayerProgressManager>().CaptureProgress()
            }));
        }

        private static void Pal3ANaturalWrite(string name, string value) =>
            Pal3ANaturalWriteBytes(name, System.Text.Encoding.UTF8.GetBytes(value));

        private static void Pal3ANaturalWriteBytes(string name, byte[] bytes)
        {
            string directory = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
            if (string.IsNullOrEmpty(directory))
                return;
            Assert.That(bytes, Is.Not.Null.And.Not.Empty);
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, "PAL3A-natural-combat-" + name), bytes);
        }
    }
}
#endif
