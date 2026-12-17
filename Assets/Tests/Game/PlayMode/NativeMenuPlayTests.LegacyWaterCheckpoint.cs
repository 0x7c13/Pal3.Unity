// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Dev;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Inventory;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class LegacyWaterPolicyScope : IDisposable
        {
            private readonly SceneStateManager _state = Get<SceneStateManager>();
            private readonly LegacySaveCompatibility _before;
            private readonly bool _keepEntry;

            internal LegacyWaterPolicyScope()
            {
                _before = _state.Compatibility;
                _keepEntry = (bool)Field(Get<SaveManager>(), "_keepSceneEntryObjectChanges");
            }

            public void Dispose()
            {
                _state.RestoreCompatibility(_before);
                // Test cleanup only: a real old-slot load must not leak its
                // checkpoint-reapplication policy to another fixture.
                typeof(SaveManager).GetField("_keepSceneEntryObjectChanges", Members)
                    .SetValue(Get<SaveManager>(), _keepEntry);
            }
        }

        private static bool LegacyWaterReady() => NaturalOpeningCanControl() &&
            !Get<SaveManager>().IsRestoring && Get<ScriptManager>().GetNumberOfRunningScripts() == 0;

        private static bool LegacyWaterValidate(GameSaveSnapshot snapshot) =>
            (bool)Call(Get<SaveManager>(), "ValidateSnapshot", snapshot);

        private static GameSaveSnapshot LegacyWaterCapture() =>
            (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");

        private static IEnumerator LegacyWaterLoadOldSlot()
        {
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            GameSaveSnapshot old = LegacyWaterCapture();
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneObjects().Any(item => (int)item.ObjectInfo.Type == 53), Is.False);
            // Controlled old-remake checkpoint, not a recovered historical
            // file or original ARC. Empty World represents no old overrides
            // and explicitly removes every newly typed child, including17.
            old.World.Clear();
            old.NativeArchiveQueries = null;
            old.NativeWater53Count = null;
            old.NativeThreePhaseCycle = null;
            old.NativeType17Semantics = null;
            old.KeepSceneEntryObjectChanges = null;
            old.Compatibility = null;
            Assert.That(LegacyWaterValidate(old), Is.True);
            Assert.That(slots.Write(99, old, LegacyWaterValidate), Is.True);
            Assert.That(slots.Read(99, LegacyWaterValidate).Snapshot.NativeWater53Count, Is.Null);
            bool approved = false;
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                () => approved = true, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => LegacyWaterReady(), "production old-v2 non-water slot restore");
            Assert.That(approved, Is.True);
            var state = Get<SceneStateManager>();
            Assert.That(state.UseLegacyWaterCheckpoint, Is.True);
            Assert.That(state.NativeWater53.Value, Is.Null);
            Assert.That(state.NativeArchiveQueries.Capture().MissingScenesKnownAbsent, Is.False);
            Assert.That(state.NativeArchiveQueries.Lookup("y01", "1", 107).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
        }

        // The only teleports are declared component-fixture waypoints on the
        // actual NAV. Walking, entrance dispatch, mechanism and saving point
        // still use the normal input/coordinator owners. This is not a full
        // natural traversal of M17 or an alternate movement implementation.
        private static void LegacyWaterWaypoint(GameScene scene, Vector2Int tile, int layer)
        {
            Assert.That(scene.GetTilemap().TryGetTile(tile, layer, out var nav) && nav.IsWalkable() &&
                nav.DistanceToNearestObstacle > 1, Is.True, "A controlled waypoint must be legal actual NAV.");
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            Physics.SyncTransforms();
        }

        private static void LegacyWaterSuppressUnrelatedCombat(GameScene scene)
        {
            foreach (var actor in scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc))
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
        }

        private static IEnumerator LegacyWaterPortal(int objectId, uint script, string destination,
            NaturalOpeningEvents events)
        {
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            SceneObject portal = scene.GetSceneObject(objectId);
            Assert.That(portal.ObjectInfo.ScriptId, Is.EqualTo(script));
            var rect = portal.ObjectInfo.TileMapTriggerRect;
            Assert.That(rect.IsEmpty, Is.False);
            int layer = portal.ObjectInfo.LayerIndex;
            var map = scene.GetTilemap();
            var goals = (from x in Enumerable.Range(rect.Left, rect.Right - rect.Left + 1)
                         from y in Enumerable.Range(rect.Top, rect.Bottom - rect.Top + 1)
                         let tile = new Vector2Int(x, y)
                         where map.TryGetTile(tile, layer, out var nav) && nav.IsWalkable()
                         select tile).ToArray();
            var starts = (from x in Enumerable.Range(Math.Max(0, rect.Left - 5), rect.Right - Math.Max(0, rect.Left - 5) + 6)
                          from y in Enumerable.Range(Math.Max(0, rect.Top - 5), rect.Bottom - Math.Max(0, rect.Top - 5) + 6)
                          let tile = new Vector2Int(x, y)
                          where !rect.IsPointInsideRect(x, y) && map.TryGetTile(tile, layer, out var nav) &&
                              nav.IsWalkable() && nav.DistanceToNearestObstacle > 1 &&
                              !scene.GetSceneObjects().Any(item => item.IsActivated && item.ObjectInfo.Type == SceneObjectType.AutoTrigger &&
                                  !item.ObjectInfo.TileMapTriggerRect.IsEmpty && item.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(x, y))
                          orderby Vector2.Distance(tile, new Vector2((rect.Left + rect.Right) / 2f, (rect.Top + rect.Bottom) / 2f))
                          select tile).ToArray();
            Vector2Int? start = starts.Select(tile => (Vector2Int?)tile).FirstOrDefault(candidate => goals.Any(goal =>
                map.FindPathToTilePositionThreadSafe(candidate.Value, goal, layer, scene.GetAllActiveActorBlockingTilePositions(layer, new[] { 0 }), requireReachable: true).Length > 0));
            Assert.That(start.HasValue, Is.True, "The actual portal needs a reachable outside waypoint.");
            LegacyWaterWaypoint(scene, start.Value, layer);
            int oldScenes = events.Scenes.Count;
            yield return new WaitForSecondsRealtime(1.1f);
            yield return Pal3ANaturalObject(objectId, script, () => Pal3ANaturalSceneIs("m17", destination), events);
            yield return Wait(() => LegacyWaterReady() && Pal3ANaturalSceneIs("m17", destination), "real M17 portal completes");
            Assert.That(events.Scenes.Count, Is.GreaterThan(oldScenes), "The real SCE entrance must dispatch SceneLoad.");
            LegacyWaterSuppressUnrelatedCombat(Get<SceneManager>().GetCurrentScene());
        }

        private static Vector2Int LegacyWaterNearObject(GameScene scene, SceneObject target)
        {
            var map = scene.GetTilemap();
            int layer = target.ObjectInfo.LayerIndex;
            Vector3 center = target.GetRendererBounds().center;
            Vector2Int origin = map.GetTilePosition(center, layer);
            var options = (from dx in Enumerable.Range(-10, 21)
                           from dy in Enumerable.Range(-10, 21)
                           let tile = origin + new Vector2Int(dx, dy)
                           let position = map.GetWorldPosition(tile, layer)
                           let distance = Vector3.ProjectOnPlane(position - center, Vector3.up).magnitude
                           where distance >= 1.5f && distance <= 2.5f &&
                               map.TryGetTile(tile, layer, out var nav) && nav.IsWalkable() && nav.DistanceToNearestObstacle > 1
                           orderby distance descending
                           select tile).ToArray();
            Assert.That(options, Is.Not.Empty);
            LegacyWaterWaypoint(scene, options[0], layer);
            var player = scene.GetActorGameEntity(0);
            player.Transform.Forward = Vector3.ProjectOnPlane(center - player.Transform.Position, Vector3.up).normalized;
            Physics.SyncTransforms();
            return options[0];
        }

        private static WaterSurfaceObject LegacyWaterCurrent(GameScene scene)
        {
            var water = scene.GetSceneObject(3) as WaterSurfaceObject;
            Assert.That(water, Is.Not.Null);
            Assert.That(water.UsesLegacyWaterCheckpoint, Is.True);
            Assert.That(water.UsesNativeWater, Is.False);
            Assert.That(Get<SceneStateManager>().NativeWater53.Value, Is.Null);
            return water;
        }

        [UnityTest, Category("LocalGameData"), Timeout(420000)]
        public IEnumerator LegacyWaterCheckpointOldSlotUsesRealPortalsAndSavingPoint()
        {
            using var errors = new WaterSlotsErrors();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var process = new NativeWaterProcessScope();
            using var policy = new LegacyWaterPolicyScope();
            using var progress = new NativeWaterProcessProgressScope();
            using var world = new NativeChestAllocationWorldScope();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            using var events = new NaturalOpeningEvents();
            var saves = Get<SaveManager>();
            saves.IsAutoSaveEnabled = false; // Protect every non-QA slot from fixture portal autosaves.
            yield return LegacyWaterLoadOldSlot();
            ObjectMovementLoad("m17", "1"); // Explicit controlled starting room, not a natural chapter route.
            yield return LegacyWaterPortal(3, 1001, "2", events);
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            WaterSurfaceObject water = LegacyWaterCurrent(scene);
            Assert.That(water.IsActivated, Is.True);
            float rawY = water.ObjectInfo.GameBoxPosition.Y;
            float startY = water.GetGameEntity().Transform.Position.y;
            var source = scene.GetSceneObject(4);
            Assert.That((int)source.ObjectInfo.Type, Is.EqualTo(27));
            Assert.That(source.ObjectInfo.LinkedObjectId, Is.EqualTo(3));
            Assert.That(source.ObjectInfo.ScriptId, Is.EqualTo(1301));
            Assert.That(source.IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(5).IsActivated, Is.False);
            foreach (int floor in new[] { 6, 25, 7, 24 })
                Assert.That(scene.GetSceneObject(floor).IsActivated, Is.True);
            Assert.That(source.ObjectInfo.CanOnlyBeTriggeredOnce, Is.EqualTo(1));
            Assert.That((int)source.ObjectInfo.ElementType, Is.EqualTo(4), "The actual M17/2 source is an earth special-use mechanism.");
            LegacyWaterNearObject(scene, source);
            // This real special-use flag enables the existing role/element
            // skill attempt. Failure is an ordinary retry, not permission to
            // clear Info or manufacture a successful RNG result.
            float attemptsDeadline = Time.realtimeSinceStartup + 180f;
            int attempts = 0;
            while (Field(water, "_legacyOwner") == null)
            {
                Assert.That(attempts++, Is.LessThan(32), "Normal Space attempts never opened the real mechanism.");
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(attemptsDeadline));
                Assert.That(LegacyWaterReady(), Is.True);
                Assert.That(source.IsActivated, Is.True);
                Assert.That(source.ObjectInfo.SwitchState, Is.Zero);
                Assert.That(source.ObjectInfo.Times, Is.EqualTo(byte.MaxValue));
                yield return NaturalOpeningKey(Key.Space);
                yield return Wait(() => Field(water, "_legacyOwner") != null || LegacyWaterReady(),
                    "real special-use attempt either links water or finishes its failure action");
                if (Field(water, "_legacyOwner") != null)
                    break;
                Assert.That(water.IsActivated, Is.True);
                Assert.That(water.GetGameEntity().Transform.Position.y, Is.EqualTo(startY));
                Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(rawY));
                Assert.That(Get<SceneStateManager>().NativeWater53.Value, Is.Null);
            }
            double began = GameTimeProvider.Instance.TimeSinceStartup;
            float deadline = Time.realtimeSinceStartup + 20f;
            bool sampledCurve = false;
            while (water.IsActivated)
            {
                double elapsed = GameTimeProvider.Instance.TimeSinceStartup - began;
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(rawY), "Old v2 does not publish animated transform height to Info.");
                Assert.That(Get<SceneStateManager>().NativeWater53.Value, Is.Null);
                if (!sampledCurve && elapsed >= 1.4 && elapsed <= 1.7)
                {
                    float fraction = (startY - water.GetGameEntity().Transform.Position.y) / 4f;
                    Assert.That(fraction, Is.InRange(.62f, .87f), "At about half-time Sine is near .707; linear descent is near .5.");
                    sampledCurve = true;
                }
                yield return null;
            }
            Assert.That(sampledCurve, Is.True, "Observe an actual intermediate frame, not a private Tick or changed duration.");
            Assert.That(GameTimeProvider.Instance.TimeSinceStartup - began, Is.GreaterThanOrEqualTo(2.7d));
            Assert.That(water.RetainedRuntimePose.HasValue, Is.True);
            Assert.That(water.RetainedRuntimePose.Value.Position.y, Is.EqualTo(startY - 4f).Within(.00001f));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(rawY));
            yield return Wait(() => LegacyWaterReady(), "real1301 camera/waits and interaction both retire");
            Assert.That(source.IsActivated, Is.False);
            Assert.That(scene.GetSceneObject(5).IsActivated, Is.True);
            foreach (int floor in new[] { 6, 25, 7, 24 })
                Assert.That(scene.GetSceneObject(floor).IsActivated, Is.False,
                    "These actual1301 activation effects prove the real own-script ran, beyond just linked water motion.");

            var pair = PositionForSavingPoint(scene, 3f, 4f, (point, _) => point.ObjectInfo.Id is 20 or 21);
            Assert.That((int)pair.Point.ObjectInfo.Type, Is.EqualTo(42));
            Assert.That(saves.NativeSystemSaveEnabled, Is.False, "No saving-point service is open before Space interaction.");
            Assert.That(saves.CanSave(), Is.True, "The maze saving option allows ordinary saving.");
            yield return NaturalOpeningKey(Key.Space);
            yield return Wait(() => Get<MainMenu>().IsOpen && !Get<PlayerGamePlayManager>().IsApproachingSavingPoint,
                "actual type42 input opens its saving service");
            Assert.That(saves.NativeSystemSaveEnabled, Is.True);
            Assert.That(saves.CanSave(), Is.True);
            JToken durable = Pal3ANaturalDurableState(LegacyWaterCapture());
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True, "Re-saving a completed legacy water checkpoint must stay legal.");
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(rawY));
            Assert.That(water.RetainedRuntimePose.Value.Position.y, Is.EqualTo(startY - 4f).Within(.00001f));
            Assert.That(Get<SceneStateManager>().NativeWater53.Value, Is.Null);
            var slots = (SaveSlotStore)Field(saves, "_slots");
            GameSaveSnapshot saved = slots.Read(99, LegacyWaterValidate).Snapshot;
            Assert.That(slots.ReadBackup(99, LegacyWaterValidate).NativeWater53Count, Is.Null);
            Assert.That(saved.NativeWater53Count, Is.Null);
            Assert.That(saved.Compatibility.Value.HasFlag(LegacySaveCompatibility.WaterCheckpoint), Is.True);
            Assert.That(saved.World.Where(item => item.City.Equals("m17", StringComparison.OrdinalIgnoreCase) && item.Scene == "2" && item.Id == 3)
                .Single().State.IsActivated, Is.False);
            Assert.That(saved.World.All(item => item.State.NativeWaterRecord == null), Is.True);
            var row = saved.NativeArchiveQueries.Scenes.Single(item => item.City.Equals("m17", StringComparison.OrdinalIgnoreCase) && item.Room == "2");
            var waterRow = row.Records.Single(item => item.Id == 3);
            Assert.That(waterRow.Type, Is.EqualTo(53));
            Assert.That(waterRow.ObjectInfo.HasValue, Is.True);
            Assert.That(waterRow.RuntimeRecord, Is.Null);
            Assert.That(waterRow.SubState, Is.Null);
            Assert.That(row.Records.Any(item => item.Id == 4), Is.True, "Legacy water must not discard other actual room query facts.");
            Assert.That(saved.NativeArchiveQueries.MissingScenesKnownAbsent, Is.False);
            Assert.That(Get<SceneStateManager>().NativeArchiveQueries.Lookup("y01", "1", 107).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            var card = saves.GetSlotCardData(99);
            Get<InventoryManager>().Execute(new InventoryAddMoneyCommand(saved.Money == int.MaxValue ? -1 : 1));
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => Get<MainMenu>().IsOpen && (bool)Field(Get<MainMenu>(), "_isInInitView"), "actual title before old-policy reload");
            Assert.That(saves.TryLoadSlot(99, card.Revision, Get<MainMenu>().HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => LegacyWaterReady() && Pal3ANaturalSceneIs("m17", "2"), "production saving-point checkpoint load");
            Assert.That(JToken.DeepEquals(durable, Pal3ANaturalDurableState(LegacyWaterCapture())), Is.True);
            Assert.That(LegacyWaterCurrent(Get<SceneManager>().GetCurrentScene()).IsActivated, Is.False);
            yield return LegacyWaterPortal(1, 1002, "1", events);
            yield return LegacyWaterPortal(3, 1001, "2", events);
            Assert.That(LegacyWaterCurrent(Get<SceneManager>().GetCurrentScene()).IsActivated, Is.False);
            Assert.That(Get<SceneStateManager>().NativeArchiveQueries.Capture().MissingScenesKnownAbsent, Is.False);
            Assert.That(Get<SceneStateManager>().NativeArchiveQueries.Lookup("y01", "1", 107).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LegacyWaterCheckpointResetCancelsPreparationAndMotionWithoutHidingTheNewOwner()
        {
            using var errors = new WaterSlotsErrors();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var process = new NativeWaterProcessScope();
            using var policy = new LegacyWaterPolicyScope();
            using var progress = new NativeWaterProcessProgressScope();
            using var world = new NativeChestAllocationWorldScope();
            using var files = new SceneStorageSlotScope();
            Get<SaveManager>().IsAutoSaveEnabled = false;
            yield return LegacyWaterLoadOldSlot();
            foreach (bool moving in new[] { false, true })
            {
                GameScene scene = ObjectMovementLoad("m17", "2");
                WaterSurfaceObject old = LegacyWaterCurrent(scene);
                float rawY = old.ObjectInfo.GameBoxPosition.Y;
                float start = old.GetGameEntity().Transform.Position.y;
                // Public124 is a controlled command entry, separate from the
                // normal mechanism/key/link chain exercised by the first case.
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
                if (moving)
                {
                    yield return Wait(() => old.IsActivated && old.GetGameEntity().Transform.Position.y < start - .25f,
                        "legacy coroutine actually moved before Reset");
                    Assert.That(old.GetGameEntity().Transform.Position.y, Is.GreaterThan(start - 4f));
                }
                Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(Field(old, "_legacyOwner"), Is.Null, "Real scene disposal cancels the old legacy token.");
                GameScene freshScene = ObjectMovementLoad("m17", "2");
                WaterSurfaceObject fresh = LegacyWaterCurrent(freshScene);
                Assert.That(fresh, Is.Not.SameAs(old));
                Assert.That(fresh.IsActivated, Is.True);
                Vector3 freshPose = fresh.GetGameEntity().Transform.Position;
                yield return new WaitForSecondsRealtime(3.6f);
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(freshScene));
                Assert.That(fresh.IsActivated, Is.True, "A retired coroutine cannot hide the replacement allocation after its old three-second deadline.");
                Assert.That(fresh.GetGameEntity().Transform.Position, Is.EqualTo(freshPose));
                Assert.That(fresh.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(rawY));
                Assert.That(Field(fresh, "_legacyOwner"), Is.Null);
                Assert.That(Get<SceneStateManager>().NativeWater53.Value, Is.Null);
                Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride("m17", "2", 3, out var state) &&
                    state.IsActivated == false, Is.False, "Old completion must not publish hidden state into the new scene.");
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LegacyWaterCheckpointTypedRawStillRequiresItsCounterAndRejectsWithoutChangingProgress()
        {
            using var errors = new WaterSlotsErrors();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var process = new NativeWaterProcessScope();
            using var policy = new LegacyWaterPolicyScope();
            using var progress = new NativeWaterProcessProgressScope();
            using var world = new NativeChestAllocationWorldScope();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            saves.IsAutoSaveEnabled = false;
            var states = Get<SceneStateManager>();
            states.RestoreCompatibility(LegacySaveCompatibility.None);
            states.NativeWater53.Restore(3);
            GameScene scene = ObjectMovementLoad("m17", "2");
            var slots = (SaveSlotStore)Field(saves, "_slots");
            GameSaveSnapshot typed = LegacyWaterCapture();
            NativeSceneObjectRecord child = WaterSlotsSavedChild(typed).Copy();
            Assert.That(typed.NativeWater53Count, Is.EqualTo(3));
            Assert.That(LegacyWaterValidate(typed), Is.True);
            Assert.That(slots.Write(99, typed, LegacyWaterValidate), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => LegacyWaterReady(), "typed known-counter positive production load");
            scene = Get<SceneManager>().GetCurrentScene();
            var water = (WaterSurfaceObject)scene.GetSceneObject(3);
            Assert.That(water.UsesNativeWater && !water.UsesLegacyWaterCheckpoint, Is.True);
            Assert.That(states.NativeWater53.Value, Is.EqualTo(3));
            JToken durable = Pal3ANaturalDurableState(LegacyWaterCapture());
            foreach (bool ledgerOnly in new[] { false, true })
            {
                WaterSlotsClear99(slots); // No valid backup may conceal the rejected primary.
                GameSaveSnapshot broken = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(typed));
                broken.NativeWater53Count = null;
                broken.Compatibility = LegacySaveCompatibility.WaterCheckpoint | LegacySaveCompatibility.SceneQueryCheckpoint |
                    LegacySaveCompatibility.GhostAuthoredInitial;
                broken.NativeArchiveQueries = null;
                if (ledgerOnly)
                {
                    foreach (SavedSceneObject item in broken.World)
                        item.State.NativeWaterRecord = null;
                    broken.NativeArchiveQueries = new NativeArchiveQuerySnapshot
                    {
                        MissingScenesKnownAbsent = false,
                        Scenes = new()
                        {
                            new NativeArchiveQueryScene
                            {
                                City = "m17", Room = "2",
                                Records = new()
                                {
                                    new NativeArchiveQueryRecord
                                    {
                                        Id = child.Info.Id, Type = 53, Switch = child.Info.SwitchState,
                                        SubState = null, RuntimeRecord = child.Copy(),
                                    },
                                },
                            },
                        },
                    };
                    Assert.That(broken.NativeArchiveQueries.IsValid(), Is.True);
                }
                Assert.That(LegacyWaterValidate(broken), Is.False, "Old capability permission cannot qualify new typed raw water without its counter.");
                // Deliberately corrupt capability combination, encoded through
                // the real integrity/JSON Store, NOT accepted as a legal save.
                Assert.That(slots.Write(99, broken, _ => true), Is.True);
                byte[] bytes = File.ReadAllBytes(slots.GetSlotPath(99));
                var revision = slots.ReadPreview(99, _ => true).Revision;
                bool approved = false;
                Assert.That(saves.TryLoadSlot(99, revision, () => approved = true, out changed), Is.False);
                Assert.That(changed, Is.False);
                Assert.That(approved || saves.IsRestoring, Is.False);
                Assert.That(File.ReadAllBytes(slots.GetSlotPath(99)), Is.EqualTo(bytes));
                Assert.That(slots.ReadPreview(99, _ => true).Revision.Matches(revision), Is.True);
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                Assert.That(scene.GetSceneObject(3), Is.SameAs(water));
                Assert.That(states.NativeWater53.Value, Is.EqualTo(3));
                Assert.That(JToken.DeepEquals(durable, Pal3ANaturalDurableState(LegacyWaterCapture())), Is.True);
                yield return null;
            }
            AssertQaAudioMuted();
        }
    }
}
#endif
