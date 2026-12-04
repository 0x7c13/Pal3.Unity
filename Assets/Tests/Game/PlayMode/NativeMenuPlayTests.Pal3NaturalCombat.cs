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
    using GameSystems.MiniGames;
    using GameSystems.Team;
    using MiniGames;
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
        public IEnumerator Pal3NaturalMainlineWinsMazeCombatAndRestoresItsRealSettlement()
        {
            yield return NaturalRouteFocusGameView();
            yield return RunFirstChapterAndSecondSave(Pal3NaturalMainlineFromMorning);
        }

        private IEnumerator Pal3NaturalMainlineFromMorning()
        {
            using var events = new NaturalOpeningEvents();
            var inventory = Get<InventoryManager>();
            var manager = Get<BattleManager>();
            Assert.That(NaturalRouteReady(10201, "q01", "yn09"), Is.True);
            Assert.That(Get<GameSettings>().IsTurnBasedCombatEnabled, Is.True);
            int jars = inventory.GetQuantity(6306);
            yield return NaturalRouteObject(1901, () => NaturalRouteReady(10202, "q01", "yn09"), events);
            Assert.That(inventory.GetQuantity(6306), Is.EqualTo(jars + 1));
            yield return NaturalRouteObject(104, () => NaturalRouteReady(10202, "q01", "y"), events);
            yield return NaturalRouteObject(119, () => NaturalRouteReady(10202, "q01", "yn02"), events);
            yield return NaturalRouteNpc(11, 1003, () => NaturalRouteReady(10301, "q05", "n04", 1), events);
            Assert.That(Get<GameSettings>().Progress.IsMiniGameUnlocked(TitleMiniGame.Appraisal), Is.True);
            NaturalOpeningAssertVideoClosed();
            yield return NaturalOpeningMoveWithKeyboard();
            NaturalRouteTrace("snow-seen-controllable", events);
            yield return NaturalRouteObject(1002, () => NaturalRouteReady(10400, "q01", "yn02"), events);
            yield return NaturalRouteObject(120, () => NaturalRouteReady(10400, "q01", "y"), events);
            yield return NaturalRouteObject(129, () => NaturalRouteReady(10400, "q01", "yn01"), events);
            yield return NaturalRouteObject(186, () => NaturalRouteReady(10401, "q01", "yn01"), events);
            yield return NaturalRouteObject(186, () => NaturalRouteReady(10401, "q01", "b"), events);
            yield return NaturalRouteObject(287, () => NaturalRouteReady(10401, "q01", "x"), events);
            yield return NaturalRouteObject(1005, () => NaturalRouteReady(10402, "q01", "x"), events);
            var progress = Get<PlayerProgressManager>();
            int swords = inventory.GetQuantity(6601);
            Assert.That(progress.CanEquip(0, EquipmentSlot.Weapon, 6601), Is.True);
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.Zero);
            yield return NaturalRouteObject(1006, () => NaturalRouteReady(10600, "q01", "x"), events);
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(6601), "The original script reward automatically equips Jing-tian's wooden sword.");
            Assert.That(inventory.GetQuantity(6601), Is.EqualTo(swords), "The equipped reward must not also create a spare copy in the bag.");
            var checkpointActor = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(0);
            Vector3 checkpointMovementSpot = checkpointActor.Transform.Position;
            int checkpointMovementLayer = checkpointActor.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            yield return NaturalRouteCheckpoint("before-first-maze", events, checkpointMovementSpot, checkpointMovementLayer);
            yield return NaturalRouteObject(2001, () => NaturalRouteReady(10600, "m01", "1"), events);

            BattleContext actualContext = null;
            BattleModel.BattleResult actualResult = null;
            void Finished(BattleContext context, BattleModel.BattleResult result)
            {
                actualContext = context;
                actualResult = result;
            }
            manager.OnBattleFinished += Finished;
            try
            {
                int experience = Get<PlayerProgressManager>().GetExperience(0);
                yield return NaturalRouteEnterMazeEncounter(events);
                yield return NaturalRouteWinCombat("first", events);
                Assert.That(actualContext, Is.Not.Null);
                Assert.That(actualContext.IsScriptTriggeredBattle, Is.False);
                Assert.That(actualContext.MazeActorId, Is.Not.Null);
                Assert.That(actualResult.Winner, Is.EqualTo(BattleModel.BattleSide.Ally));
                Assert.That(actualResult.Escaped || actualResult.GameOver, Is.False);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(actualResult.MoneyAfter));
                Assert.That(Get<PlayerProgressManager>().GetExperience(0), Is.GreaterThan(experience));
                NaturalRouteWrite("first-battle-result.json", JsonConvert.SerializeObject(new
                {
                    actualContext,
                    actualResult
                }, Formatting.Indented));
                yield return NaturalRouteObject(2002, () => NaturalRouteReady(10600, "q01", "x"), events);
                yield return NaturalRouteCheckpoint("after-first-maze-victory", events, checkpointMovementSpot, checkpointMovementLayer);
                actualContext = null;
                actualResult = null;
                yield return NaturalRouteObject(2001, () => NaturalRouteReady(10600, "m01", "1"), events);
                yield return NaturalRouteEnterMazeEncounter(events);
                yield return NaturalRouteWinCombat("second", events);
                Assert.That(actualContext?.IsScriptTriggeredBattle, Is.False);
                Assert.That(actualContext.MazeActorId, Is.Not.Null);
                Assert.That(actualResult.Winner, Is.EqualTo(BattleModel.BattleSide.Ally));
                Assert.That(actualResult.Escaped || actualResult.GameOver, Is.False);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(actualResult.MoneyAfter));
                NaturalRouteWrite("second-battle-result.json", JsonConvert.SerializeObject(new
                {
                    actualContext,
                    actualResult
                }, Formatting.Indented));
                yield return NaturalRouteObject(2002, () => NaturalRouteReady(10600, "q01", "x"), events);
                yield return NaturalRouteCheckpoint("after-second-maze-victory", events, checkpointMovementSpot, checkpointMovementLayer);
            }
            finally
            {
                manager.OnBattleFinished -= Finished;
            }
            NaturalRouteTrace("natural-maze-combat-route-complete", events);
            AssertQaAudioMuted();
        }

        private static bool NaturalRouteReady(int story, string city, string room, int player = 0) =>
            Get<IUserVariableStore<ushort, int>>().Get(ScriptConstants.MainStoryVariableId) == story &&
            NaturalRouteSceneIs(city, room) &&
            Get<PlayerActorManager>().GetPlayerActorId() == player && NaturalOpeningCanControl() &&
            Get<ScriptManager>().GetNumberOfRunningScripts() == 0;

        private static bool NaturalRouteSceneIs(string city, string room)
        {
            var address = Get<SceneManager>().CurrentSceneAddress;
            return string.Equals(address.City, city, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(address.Scene, room, StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerator NaturalRouteFocusGameView()
        {
#if UNITY_EDITOR
            Assert.That(Application.isBatchMode, Is.False, "Formal battle input needs a real focused QA Game view.");
            Type gameViewType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
            Assert.That(gameViewType, Is.Not.Null);
            UnityEditor.EditorWindow view = UnityEditor.EditorWindow.GetWindow(gameViewType);
            view.Show();
            view.Focus();
#endif
            yield return null;
            yield return Wait(() => Application.isFocused, "Actual QA Game view focus; never bypass the production battle focus predicate.");
            Debug.Log("Natural route actual Game view focus: " + Application.isFocused);
        }

        private static IEnumerator NaturalRouteObject(uint script, Func<bool> completed, NaturalOpeningEvents events)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            SceneObject target = scene.GetSceneObjects().Single(item => item.IsActivated && item.ObjectInfo.ScriptId == script);
            var rectangle = target.ObjectInfo.TileMapTriggerRect;
            NaturalRouteTrace("approach-object-" + target.ObjectInfo.Id + "-script-" + script, events);
            if (rectangle.IsEmpty)
            {
                yield return NaturalRouteWalk(() => target.GetRendererBounds().center, 1.8f, null, target.ObjectInfo.LayerIndex, null, events, target);
                if (!completed() && !NaturalRouteScriptIsRunning(script) && NaturalOpeningCanControl())
                {
                    var currentScene = Get<SceneManager>().GetCurrentScene();
                    var playerEntity = currentScene?.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
                    if (playerEntity != null && ReferenceEquals(currentScene, scene) && target.IsActivated)
                    {
                        var playerAction = playerEntity.GetComponent<ActorActionController>();
                        Vector3 actorCenter = playerAction != null ? playerAction.GetRendererBounds().center : playerEntity.Transform.Position;
                        yield return NaturalRouteFaceActor(target.GetRendererBounds().ClosestPoint(actorCenter));
                    }
                }
                yield return NaturalRouteInteractUnlessStarted(script, completed, events);
            }
            else
            {
                var center = new Vector2Int((rectangle.Left + rectangle.Right) / 2, (rectangle.Top + rectangle.Bottom) / 2);
                yield return NaturalRouteWalk(() => scene.GetTilemap().GetWorldPosition(center, target.ObjectInfo.LayerIndex),
                    0f, rectangle, target.ObjectInfo.LayerIndex, null, events);
            }
            yield return NaturalRouteAdvance(completed, events);
        }

        private static IEnumerator NaturalRouteNpc(int id, uint script, Func<bool> completed, NaturalOpeningEvents events)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetActor(id).GetScriptId(), Is.EqualTo(script));
            var actor = scene.GetActorGameEntity(id);
            Assert.That(actor.GetComponent<ActorController>().IsActive, Is.True);
            for (int attempt = 0; attempt < 6 && !completed() && !NaturalRouteScriptIsRunning(script); attempt++)
            {
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                yield return NaturalRouteWalk(() => actor.Transform.Position, 1.6f, null,
                    actor.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), id, events);
                if (completed() || NaturalRouteScriptIsRunning(script))
                    break;
                yield return NaturalRouteFaceActor(actor.Transform.Position);
                Assert.That(NaturalOpeningCanControl(), Is.True,
                    "Ordinary approach lost control before the intended NPC script started.");
                yield return NaturalOpeningKey(Key.Space);
                NaturalRouteTrace("npc-" + id + "-interaction-attempt-" + (attempt + 1), events);
            }
            Assert.That(completed() || NaturalRouteScriptIsRunning(script), Is.True,
                "Normal facing and Space retries must start the actual target script; do not idle waiting for a script that never ran.");
            yield return NaturalRouteAdvance(completed, events);
        }

        private static bool NaturalRouteScriptIsRunning(uint script)
        {
            var scripts = Get<ScriptManager>();
            return new[] { "_runningScripts", "_pendingScripts" }
                .SelectMany(field => ((IEnumerable)Field(scripts, field)).Cast<PalScriptRunner>())
                .Any(runner => runner.ScriptId == script && runner.ScriptType == PalScriptType.Scene && !runner.IsCompleted);
        }

        private static IEnumerator NaturalRouteInteractUnlessStarted(uint script, Func<bool> completed, NaturalOpeningEvents events)
        {
            if (completed() || NaturalRouteScriptIsRunning(script))
            {
                NaturalRouteTrace("pointer-started-target-script-" + script, events);
                yield break;
            }
            Assert.That(NaturalOpeningCanControl(), Is.True,
                "Pointer navigation lost control without starting the intended script or reaching its destination.");
            yield return NaturalOpeningKey(Key.Space);
        }

        private static Gamepad NaturalRouteVirtualGamepad()
        {
            Gamepad pad = Gamepad.current;
            if (pad is { native: false, added: true, enabled: true })
                return pad;
            return InputSystem.devices.OfType<Gamepad>().FirstOrDefault(device => !device.native && device.added && device.enabled)
                ?? InputSystem.AddDevice<Gamepad>();
        }

        private static Vector2 NaturalRouteComputeStick(Vector3 worldDirection, MovementMode mode, float walkTarget)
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

        private static IEnumerator NaturalRouteFaceActor(Vector3 target)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            var address = Get<SceneManager>().CurrentSceneAddress;
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            var player = scene.GetActorGameEntity(playerId);
            var movement = player.GetComponent<ActorMovementController>();
            Gamepad pad = NaturalRouteVirtualGamepad();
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
                        $"Real Walk-stick input did not face NPC: pos={player.Transform.Position}, tile={movement.GetTilePosition()}, target={target}, angle={Vector3.Angle(facing, direction):F1}, collision={movement.IsDuringCollision()}.");
                    Vector2 stick = NaturalRouteComputeStick(direction, MovementMode.Walk, .25f);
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

        private static IEnumerator NaturalRouteWalk(Func<Vector3> target, float range, Core.Primitives.GameBoxRect? rectangle,
            int layer, int? targetActor, NaturalOpeningEvents events, SceneObject targetObject = null)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            var address = Get<SceneManager>().CurrentSceneAddress;
            int player = Get<PlayerActorManager>().GetPlayerActorId();
            var entity = scene.GetActorGameEntity(player);
            var movement = entity.GetComponent<ActorMovementController>();
            var action = entity.GetComponent<ActorActionController>();
            var actor = scene.GetActor(player);
            Tilemap map = scene.GetTilemap();
            Gamepad pad = NaturalRouteVirtualGamepad();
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

            static float TargetDist(Vector3 fromPos, Vector3 desiredPos, Bounds? targetBounds) =>
                targetBounds is { } bounds ? Horizontal(fromPos, bounds.ClosestPoint(fromPos)) : Horizontal(fromPos, desiredPos);

            bool TileInteractable(Vector3 tileWorld, Bounds? targetBounds, float centerYOffset)
            {
                if (targetObject == null || !targetBounds.HasValue)
                    return true;
                Vector3 tileActorCenter = new Vector3(tileWorld.x, tileWorld.y + centerYOffset, tileWorld.z);
                return targetObject.IsActivated &&
                    targetObject.IsDirectlyInteractable(Vector3.Distance(tileActorCenter, targetBounds.Value.ClosestPoint(tileActorCenter)));
            }

            static float SegDist(Vector3 p, Vector3 a, Vector3 b)
            {
                Vector2 ab = new Vector2(b.x - a.x, b.z - a.z);
                float t = ab.sqrMagnitude < 1e-8f ? 0f : Mathf.Clamp01(Vector2.Dot(new Vector2(p.x - a.x, p.z - a.z), ab) / ab.sqrMagnitude);
                return Vector2.Distance(new Vector2(p.x, p.z), new Vector2(a.x, a.z) + (ab * t));
            }

            float Remaining(Vector3 pos, Vector3 desiredPos, Bounds? targetBounds)
            {
                if (path == null || pathIndex >= path.Length)
                    return rectangle.HasValue && path != null ? 0f : TargetDist(pos, desiredPos, targetBounds);
                Vector3 cur = map.GetWorldPosition(path[pathIndex], layer);
                float total = Horizontal(pos, cur);
                for (int i = pathIndex; i < path.Length - 1; i++)
                {
                    Vector3 next = map.GetWorldPosition(path[i + 1], layer);
                    total += Horizontal(cur, next);
                    cur = next;
                }
                return rectangle.HasValue ? total : total + TargetDist(cur, desiredPos, targetBounds);
            }

            string Diag(Vector3 pos, Vector2Int fromTile, int actualLayer, Vector3 desiredPos, Vector2Int realGoal, float rem, float stuckSec, string stuckReason,
                float surfDist, float interactDist, bool interactable) =>
                $"room={address}, actor={player}, from={fromTile}, goal={realGoal}, plannedGoal={plannedGoal}, target={desiredPos}, range={range}, layer={layer}/{actualLayer}, focused={Application.isFocused}, path={pathIndex}/{path?.Length ?? 0}, stick={queuedStick}, pad={(pad is { added: true } ? pad.leftStick.ReadValue().ToString() : "none")}, mode={mode}, speed={moveSpeed:F2}, disp={frameDisp:F3}, dirProg={dirProgress:F3}, dist={Horizontal(pos, desiredPos):F2}{(targetObject != null ? $", surfDist={surfDist:F2}, interactDist={interactDist:F2}, interactable={interactable}" : string.Empty)}, rem={rem:F2}(best={bestRemaining:F2},plan={planBestRemaining:F2},vis={visitedTiles.Count}), col={movement.IsDuringCollision()}, act={action?.GetCurrentAction()}, replans={replans}({lastReplanReason}), stuck={stuckSec:F1}s({stuckReason}).";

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
                    Bounds? targetBounds = targetObject?.GetRendererBounds();
                    Vector3 desired = targetBounds is { } activeBounds ? activeBounds.center : target();
                    Vector2Int goal = map.GetTilePosition(desired, layer);
                    Vector3 surfacePoint = targetBounds is { } surfaceBounds ? surfaceBounds.ClosestPoint(pos) : desired;
                    float dist = Horizontal(pos, surfacePoint);
                    Vector3 actorCenter = action != null ? action.GetRendererBounds().center : pos;
                    float interactDist = targetBounds is { } interactBounds
                        ? Vector3.Distance(actorCenter, interactBounds.ClosestPoint(actorCenter))
                        : dist;
                    bool objectInteractable = targetObject == null ||
                        (actualLayer == layer && targetObject.IsActivated && targetObject.IsDirectlyInteractable(interactDist));
                    if (hasPrev)
                    {
                        Vector3 d = Vector3.ProjectOnPlane(pos - prevPos, Vector3.up);
                        frameDisp = d.magnitude;
                        dirProgress = lastDir.sqrMagnitude > 1e-6f ? Vector3.Dot(d, lastDir) : 0f;
                    }
                    if (rectangle.HasValue ? rectangle.Value.IsPointInsideRect(from.x, from.y) : dist <= range && objectInteractable)
                    {
                        exitReason = "arrived";
                        break;
                    }
                    float walkSpeed = actor.GetMovementSpeed(MovementMode.Walk);
                    float runSpeed = actor.GetMovementSpeed(MovementMode.Run);
                    Assert.That(float.IsFinite(walkSpeed) && walkSpeed > 0f && float.IsFinite(runSpeed) && runSpeed > 0f, Is.True);
                    if (now >= deadline)
                        Assert.Fail("Input-driven route timed out; inspect actual NAV/actor/camera evidence before changing product movement. " +
                            Diag(pos, from, actualLayer, desired, goal, Remaining(pos, desired, targetBounds), now - lastProgress, "deadline", dist, interactDist, objectInteractable));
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
                            bestWpDist = Horizontal(pos, pathIndex < path.Length ? map.GetWorldPosition(path[pathIndex], layer) : surfacePoint);
                            lastWpProgress = now;
                        }
                    }
                    string replanReason = path == null ? "initial"
                        : actorChanged ? "actor-changed"
                        : actualLayer != prevLayer && actualLayer == layer ? "layer-changed"
                        : !rectangle.HasValue && Horizontal(desired, plannedTarget) > Mathf.Max(.35f, range * .5f) && now - lastTargetReplan >= .2f ? "target-moved"
                        : Horizontal(pos, pathIndex < path.Length ? map.GetWorldPosition(path[pathIndex], layer) : surfacePoint) > bestWpDist + 1.2f && now - lastReplan >= .75f ? "off-path"
                        : now - lastWpProgress >= 1.2f && now - lastReplan >= .75f ? "stalled"
                        : null;
                    if (replanReason != null)
                    {
                        var obstacles = scene.GetAllActiveActorBlockingTilePositions(layer, new[] { player, targetActor ?? -1 });
                        Vector2Int[] nextPath = null;
                        Vector2Int chosenGoal = goal;
                        float centerYOffset = actorCenter.y - pos.y;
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
                            (from == goal || TargetDist(map.GetWorldPosition(from, layer), desired, targetBounds) <= range) &&
                            TileInteractable(map.GetWorldPosition(from, layer), targetBounds, centerYOffset))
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
                                    Vector3 tileWorld = map.GetWorldPosition(tile, layer);
                                    float cDist = TargetDist(tileWorld, desired, targetBounds);
                                    if ((tile == goal || cDist <= Mathf.Max(range, .65f)) &&
                                        TileInteractable(tileWorld, targetBounds, centerYOffset))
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
                            Diag(pos, from, actualLayer, desired, goal, dist, now - lastProgress, "unreachable", dist, interactDist, objectInteractable));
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
                        bestWpDist = Horizontal(pos, path.Length > 0 ? map.GetWorldPosition(path[0], layer) : surfacePoint);
                        lastWpProgress = now;
                        float newRemaining = Remaining(pos, desired, targetBounds);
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
                            Debug.Log($"Natural route plan ({replanReason}, #{replans}): room={address}, from={from}, goal={goal}, plannedGoal={plannedGoal}, pathLen={path.Length}, dist={Horizontal(pos, desired):F2}m{(targetObject != null ? $", surfDist={dist:F2}m, interactDist={interactDist:F2}m" : string.Empty)}.");
                    }
                    Vector3 steerTarget = pathIndex < path.Length ? map.GetWorldPosition(path[pathIndex], layer) : surfacePoint;
                    if (Horizontal(pos, steerTarget) < bestWpDist - .15f)
                    {
                        bestWpDist = Horizontal(pos, steerTarget);
                        lastWpProgress = now;
                    }
                    if (visitedTiles.Add(from))
                        visitedNewTile = true;
                    float remaining = Remaining(pos, desired, targetBounds);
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
                        Assert.Fail("Natural route stopped after bounded no-progress ceiling. " +
                            Diag(pos, from, actualLayer, desired, goal, remaining, stuckSec, reason, dist, interactDist, objectInteractable));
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
                    Vector2 stick = steer.sqrMagnitude >= 1e-6f ? NaturalRouteComputeStick(steer, mode, .35f) : Vector2.zero;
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
                        NaturalRouteTrace("route-walking", events);
                        Debug.Log("Natural route input: " + Diag(pos, from, actualLayer, desired, goal, remaining, stuckSec, "none", dist, interactDist, objectInteractable));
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
                Debug.Log($"Natural route exit ({exitReason}): room={address}, frames={frames}, replans={replans}({lastReplanReason}), mode={mode}, speed={moveSpeed:F2}.");
            yield return null;
        }

        private static IEnumerator NaturalRouteSteerTowards(Vector3 target, float maxDuration = .12f)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            var address = Get<SceneManager>().CurrentSceneAddress;
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            var entity = scene.GetActorGameEntity(playerId);
            var actor = scene.GetActor(playerId);
            float walkSpeed = actor.GetMovementSpeed(MovementMode.Walk), runSpeed = actor.GetMovementSpeed(MovementMode.Run);
            Assert.That(float.IsFinite(walkSpeed) && walkSpeed > 0f && float.IsFinite(runSpeed) && runSpeed > 0f, Is.True);
            Vector3 initial = Vector3.ProjectOnPlane(target - entity.Transform.Position, Vector3.up);
            if (initial.sqrMagnitude < 1e-6f)
                yield break;
            MovementMode mode = initial.magnitude <= Mathf.Max(.45f, runSpeed * .12f) ? MovementMode.Walk : MovementMode.Run;
            float speed = mode == MovementMode.Run ? runSpeed : walkSpeed;
            Vector3 initialDir = initial.normalized;
            Gamepad pad = NaturalRouteVirtualGamepad();
            float until = Time.realtimeSinceStartup + Mathf.Min(Mathf.Max(0f, maxDuration), Mathf.Max(.02f, initial.magnitude / speed));
            bool stickHeld = false;
            try
            {
                while (Get<SceneManager>().CurrentSceneAddress == address &&
                    ReferenceEquals(Get<SceneManager>().GetCurrentScene(), scene) && NaturalOpeningCanControl())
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
                    Vector2 stick = NaturalRouteComputeStick(rem, mode, .35f);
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

        private static IEnumerator NaturalRouteMouseTap(Vector2 point)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || mouse.native)
                mouse = InputSystem.AddDevice<Mouse>();
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            yield return null;
        }

        private static IEnumerator NaturalRouteAdvance(Func<bool> completed, NaturalOpeningEvents events)
        {
            float deadline = Time.realtimeSinceStartup + 600f;
            float nextTrace = 0f;
            var dialogue = Get<DialogueManager>();
            var caption = Get<CaptionRenderer>();
            var scripts = Get<ScriptManager>();
            Func<bool> suspendOwner = scripts.SuspendUpdates;
            Assert.That(suspendOwner, Is.Not.Null);
            while (!completed())
            {
                Assert.That(Time.timeScale, Is.EqualTo(1f));
                Assert.That(scripts.SuspendUpdates, Is.SameAs(suspendOwner), "Use the unchanged production pause policy.");
                var activeMiniGame = Get<MiniGameHost>().Current;
                if (activeMiniGame != null)
                {
                    Assert.That(activeMiniGame.IsOpen, Is.True);
                    Assert.That(activeMiniGame.IsManual, Is.False, "Drive the real UI and normal host clock.");
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.UI));
                }
                Assert.That(scripts.SuspendUpdates.Invoke(), Is.EqualTo(activeMiniGame != null),
                    "Only the actual open mini-game may pause this natural event; do not inject or suppress script suspension.");
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Natural mainline event timed out; retain exact script/waiter/UI diagnostics.");
                if (Time.realtimeSinceStartup >= nextTrace)
                {
                    NaturalRouteTrace("mainline-advancing", events);
                    nextTrace = Time.realtimeSinceStartup + 5f;
                }
                if (activeMiniGame is { IsReady: true } mini)
                {
                    // Native image targets/select/Yes; always choose left, never inspect the correct side.
                    // The natural route keeps its real production driver and clock enabled.
                    yield return AppraisalNativeNaturalMouseStep(mini);
                }
                else if (Get<GameStateManager>().GetCurrentState() == GameState.VideoPlaying)
                    yield return NaturalOpeningKey(Key.Escape);
                else if (((Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas")).enabled)
                {
                    var choices = (List<GameObject>)Field(dialogue, "_selectionButtons");
                    Button choice = choices.Select(item => item.GetComponentInChildren<Button>())
                        .FirstOrDefault(item => item != null && item.isActiveAndEnabled && item.interactable);
                    if (choice != null)
                    {
                        // Newly enabled choice graphics acquire their raycast depth during normal canvas rendering.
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
            NaturalRouteTrace("mainline-event-complete", events);
            yield return null;
        }

        private static IEnumerator NaturalRouteCheckpoint(string label, NaturalOpeningEvents events, Vector3 movementSpot, int movementLayer)
        {
            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            yield return NaturalOpeningKey(Key.Escape);
            yield return Wait(() => menu.IsOpen, "natural combat route checkpoint menu");
            Assert.That((bool)Field(menu, "_isInInitView"), Is.False);
            Assert.That(saves.CanSave(), Is.True, "Return through the real maze exit; do not grant save permission inside the maze.");
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            JToken expected = NaturalRouteDurableState(snapshot);
            int slot = Enumerable.Range(1, 97).First(index => !saves.SaveSlotExists(index));
            Assert.That(saves.SaveGameStateToSlot(slot), Is.True);
            NaturalRouteWrite(label + "-checkpoint.json", JsonConvert.SerializeObject(snapshot, Formatting.Indented));
            NaturalRouteWriteBytes(label + "-world.jpg", saves.GetSlotCardData(slot).Screenshot);
            Get<InventoryManager>().Execute(new InventoryAddMoneyCommand(snapshot.Money == int.MaxValue ? -1 : 1));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.Not.EqualTo(snapshot.Money));
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen && (bool)Field(menu, "_isInInitView"), "natural route real title");
            Assert.That(View().Title, Is.EqualTo("标题"));
            Assert.That(ButtonFor("新的故事").isActiveAndEnabled, Is.True);
            Assert.That(saves.TryLoadSlot(slot, saves.GetSlotCardData(slot).Revision, menu.HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring && NaturalOpeningCanControl() && Get<ScriptManager>().GetNumberOfRunningScripts() == 0,
                "natural route checkpoint restore");
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo((snapshot.City, snapshot.Scene)));
            Assert.That(JToken.DeepEquals(expected, NaturalRouteDurableState((GameSaveSnapshot)Call(saves, "CaptureSnapshot"))), Is.True,
                "Actual equipment, HP/MP overrides, growth, skills, inventory, money, formation and battle state must survive the real load.");
            // Maze exits restore beside their return trigger; walk to the actual earlier open spot before testing free movement.
            yield return NaturalRouteWalk(() => movementSpot, .3f, null, movementLayer, null, events);
            Assert.That(NaturalRouteReady(10600, "q01", "x"), Is.True);
            var actor = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(0);
            Assert.That(actor.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.EqualTo(movementLayer));
            Assert.That(Vector3.ProjectOnPlane(actor.Transform.Position - movementSpot, Vector3.up).magnitude, Is.LessThanOrEqualTo(.3f));
            yield return NaturalOpeningMoveWithKeyboard();
            NaturalRouteTrace(label + "-restored", events);
        }

        private static JToken NaturalRouteDurableState(GameSaveSnapshot snapshot) => JToken.FromObject(new
        {
            Story = snapshot.Variables[ScriptConstants.MainStoryVariableId],
            snapshot.Money,
            snapshot.Items,
            snapshot.Formation,
            snapshot.Battle,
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

        private static IEnumerator NaturalRouteEnterMazeEncounter(NaturalOpeningEvents events)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(NaturalRouteSceneIs("m01", "1"), Is.True);
            Vector3 player = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId()).Transform.Position;
            int layer = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId()).GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            int enemy = scene.GetAllActors().Where(item => item.Value.Info.Type == ActorType.CombatNpc &&
                    scene.GetActorGameEntity(item.Key)?.GetComponent<ActorController>().IsActive == true &&
                    scene.GetActorGameEntity(item.Key).GetComponent<ActorMovementController>().GetCurrentLayerIndex() == layer)
                .OrderBy(item => Vector3.Distance(player, scene.GetActorGameEntity(item.Key).Transform.Position)).First().Key;
            var entity = scene.GetActorGameEntity(enemy);
            yield return NaturalRouteWalk(() => entity.Transform.Position, .1f, null,
                entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), enemy, events);
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Combat && Get<BattleManager>().Session != null,
                "normal world enemy collision enters formal combat");
            var context = (BattleContext)Field(Get<BattleManager>(), "_context");
            Assert.That(context.IsScriptTriggeredBattle, Is.False);
            Assert.That(context.MazeActorId, Is.Not.Null);
            var source = scene.GetActor(context.MazeActorId.Value).Info;
            uint[] actual = context.EnemyIds.Where(id => id != 0).ToArray();
            Assert.That(actual.Length, Is.EqualTo(Math.Clamp((int)source.NumberOfMonsters, 1, 6)));
            Assert.That(actual.All(id => source.MonsterIds.Contains(id)), Is.True,
                "Normal encounters sample their authored species pool; they do not copy the first N slots.");
            NaturalRouteTrace("ordinary-contact-entered-combat", events);
        }

        private static IEnumerator NaturalRouteWinCombat(string label, NaturalOpeningEvents events)
        {
            var manager = Get<BattleManager>();
            var session = manager.Session;
            float deadline = Time.realtimeSinceStartup + 600f;
            float nextTrace = 0f;
            bool captured = false;
            Gamepad pad = Gamepad.current;
            if (pad == null || pad.native)
                pad = InputSystem.AddDevice<Gamepad>();
            yield return NaturalRouteFocusGameView();
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
            try
            {
                while (manager.Session != null || !NaturalOpeningCanControl())
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Real combat/input/settlement did not complete; do not force victory or manually tick it.");
                    Assert.That(Time.timeScale, Is.EqualTo(1f));
                    Assert.That(manager.ShowingGameOver, Is.False, "This natural encounter was actually lost; preserve the result.");
                    if (Time.realtimeSinceStartup >= nextTrace)
                    {
                        Debug.Log($"Natural combat {label}: focused={Application.isFocused}, status={manager.Session?.Status}, waiting={manager.Session?.WaitingActor}, inputs={session.RecordedInputCount}, result={manager.Results != null}.");
                        nextTrace = Time.realtimeSinceStartup + 5f;
                    }
                    if (!captured && manager.Session != null)
                    {
                        var preview = (BattlePreview)Field(manager, "_view");
                        if (Field(preview.View, "_presented") is RenderTexture texture)
                        {
                            NaturalRouteCapturePresentedBattle(label, texture);
                            captured = true;
                        }
                    }
                    if (!Application.isFocused)
                    {
                        yield return NaturalRouteFocusGameView();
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
                Assert.That(captured, Is.True);
                Assert.That(session.RecordedInputCount, Is.Positive);
                Assert.That(session.Inputs.Any(input => input.Kind == BattleModel.BattleInputKind.Command && !input.FromTestAi &&
                    session.Actors.Any(actor => actor.Id == input.Actor && actor.Side == BattleModel.BattleSide.Ally)), Is.True,
                    "The actual HUD must accept a manual combat command; AI inputs alone do not prove player input works.");
                NaturalRouteWrite(label + "-battle-inputs.json", JsonConvert.SerializeObject(session.Inputs, Formatting.Indented));
            }
            finally
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
            }
            NaturalRouteTrace(label + "-ordinary-combat-settled", events);
        }

        private static void NaturalRouteCapturePresentedBattle(string label, RenderTexture texture)
        {
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = texture;
                image.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                image.Apply();
                Assert.That(image.GetPixels32().Select(color => (color.r, color.g, color.b)).Distinct().Take(65).Count(), Is.GreaterThan(64),
                    "Read the real LateUpdate-prepared world image without forcing a Render call to hide an integration failure.");
                NaturalRouteWriteBytes(label + "-actual-battle-world.png", image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(image);
            }
        }

        private static void NaturalRouteTrace(string stage, NaturalOpeningEvents events)
        {
            NaturalOpeningTrace("natural-combat-" + stage, events);
            var scene = Get<SceneManager>().GetCurrentScene();
            int actor = Get<PlayerActorManager>().GetPlayerActorId();
            Debug.Log("Natural combat route state: " + JsonConvert.SerializeObject(new
            {
                stage,
                actor,
                position = scene?.GetActorGameEntity(actor)?.Transform.Position.ToString(),
                items = Get<InventoryManager>().GetAllItems().ToArray(),
                money = Get<InventoryManager>().GetTotalMoney(),
                progression = Get<PlayerProgressManager>().CaptureProgress()
            }));
        }

        private static void NaturalRouteWrite(string name, string value) =>
            NaturalRouteWriteBytes(name, System.Text.Encoding.UTF8.GetBytes(value));

        private static void NaturalRouteWriteBytes(string name, byte[] bytes)
        {
            string directory = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
            if (string.IsNullOrEmpty(directory))
                return;
            Assert.That(bytes, Is.Not.Null.And.Not.Empty);
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, "PAL3-natural-combat-" + name), bytes);
        }
    }
}
#endif
