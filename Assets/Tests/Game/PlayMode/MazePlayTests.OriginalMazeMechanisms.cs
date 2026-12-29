// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections;
    using System.Linq;
    using System.Reflection;
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MazePlayTests : PlayTestBase
    {
        private static SceneObjectStateOverride ImportMazeObject(GameScene scene, ScnObjectInfo info,
            GameBoxVector3 position, byte mechanismState = 0, byte boxState = 0, byte? switchState = null)
        {
            var record = new byte[0x290];
            record[0] = info.Id;
            record[1] = info.InitActive;
            record[2] = info.Times;
            record[3] = switchState ?? info.SwitchState;
            record[0x48] = (byte)info.Type;
            record[0x4A] = info.LayerIndex;
            record[0x288] = mechanismState;
            record[0x289] = boxState;
            void Single(int offset, float value) => BinaryPrimitives.WriteInt32LittleEndian(
                record.AsSpan(offset), BitConverter.SingleToInt32Bits(value));
            Single(0x28, position.X);
            Single(0x2c, position.Y);
            Single(0x30, position.Z);
            Single(0x34, info.GameBoxYRotation);
            var reader = (ObjectMovementOriginalRecordReader)typeof(OriginalSaveImporter)
                .GetMethod("ReadObject", BindingFlags.Static | BindingFlags.NonPublic)
                .CreateDelegate(typeof(ObjectMovementOriginalRecordReader));
            return reader(record, info, scene.GetSceneInfo(), Get<GameResourceProvider>(), -1);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsPenglaiIncensePushLoadsLowerMazeAfterRestore()
        {
            yield return BootAndEnter();
            // Walking onto trigger 6 also loads M06/3, but script 117 lands at (196,196).
            yield return VerifyScriptedPushAfterRestore("m06", "2", 9, 500, new Vector2Int(176, 171),
                "m06", "3", 0, new Vector2Int(216, 197));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsDeyangPushLoadsThunderHallAfterRestore()
        {
            yield return BootAndEnter();
            yield return VerifyScriptedPushAfterRestore("q06", "q06", 67, 2019, new Vector2Int(157, 163),
                "m09", "1", 1, new Vector2Int(18, 222));
        }

        private static IEnumerator VerifyScriptedPushAfterRestore(string city, string room, int id, int script,
            Vector2Int approach, string destinationCity, string destinationRoom, int layer, Vector2Int landing)
        {
            using var slots = new SceneStorageSlotScope();
            var scene = LoadMazeWithoutCombatNpcs(city, room);
            var scenes = Get<SceneManager>();
            var players = Get<GamePlay.PlayerActorManager>();
            bool HasControl() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay &&
                players.IsPlayerInputEnabled() && players.IsPlayerActorControlEnabled();

            Vector3 CheckSource()
            {
                Assert.That(scene.GetSceneInfo().Is(city, room), Is.True);
                Assert.That(scene.GetActor(0).IsActive, Is.True);
                var box = scene.GetSceneObject(id);
                Assert.That(box, Is.TypeOf<PushableObject>());
                Assert.That(box.IsActivated, Is.True);
                Assert.That(box.ObjectInfo.ScriptId, Is.EqualTo(script));
                Assert.That(box.ObjectInfo.Times, Is.EqualTo(255));
                Assert.That(PushableObject.CanRestorePosition(box.ObjectInfo, scene.GetSceneInfo()), Is.False);
                return box.GetGameEntity().Transform.Position;
            }

            void CheckDestination()
            {
                var current = scenes.GetCurrentScene();
                Assert.That(current.GetSceneInfo().Is(destinationCity, destinationRoom), Is.True);
                Assert.That(current.GetActor(0).IsActive, Is.True);
                var actor = current.GetActorGameEntity(0).GetComponent<ActorMovementController>();
                Assert.That(actor.GetCurrentLayerIndex(), Is.EqualTo(layer));
                Assert.That(actor.GetTilePosition(), Is.EqualTo(landing));
                Assert.That(HasControl(), Is.True);
            }

            Vector3 start = CheckSource();
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, approach.x, approach.y));
            Physics.SyncTransforms();
            Native17Save99();
            yield return ObjectMovementRestore99();
            scene = scenes.GetCurrentScene();
            Assert.That(Vector3.Distance(CheckSource(), start), Is.LessThan(.01f));
            var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Assert.That(movement.GetTilePosition(), Is.EqualTo(approach));
            Assert.That(HasControl(), Is.True);

            // Walk into the object through physics. Only a successful push runs its SCE.
            var entity = scene.GetSceneObject(id).GetGameEntity();
            Physics.SyncTransforms();
            movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
            {
                [0] = (start, false),
            }, false);
            yield return Wait(() => ReferenceEquals(scene, scenes.GetCurrentScene()) &&
                Vector3.Distance(entity.Transform.Position, start) > .1f, $"push {city}/{room} #{id}");
            yield return Wait(() => scenes.GetCurrentScene() is { } current &&
                current.GetSceneInfo().Is(destinationCity, destinationRoom) && HasControl(), $"finish script {script}");
            CheckDestination();
            Native17Save99();
            yield return ObjectMovementRestore99();
            CheckDestination();

            scene = LoadMazeWithoutCombatNpcs(city, room);
            Assert.That(Vector3.Distance(CheckSource(), start), Is.LessThan(.01f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator OriginalMazeMechanismsEveryLinkedBoxReversesAfterSlotReload()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var saves = Get<SaveManager>();
            foreach (var (room, id) in new[] { ("1", 5), ("2", 4), ("3", 4), ("4", 5), ("6", 4) })
            {
                var scene = LoadMazeWithoutCombatNpcs("m21", room);
                var box = scene.GetSceneObject(id);
                var origin = box.GetGameEntity().Transform.Position;
                var size = box.GetPolyModelRenderer().GetMeshBounds().size;
                var step = box.GetGameEntity().Transform.Forward * ((size.x + size.z) * .5f);
                var doors = box.ObjectInfo.Parameters;
                void CheckPose(int side)
                {
                    Assert.That(Vector3.Distance(scene.GetSceneObject(id).GetGameEntity().Transform.Position, origin + step * side),
                        Is.LessThan(.01f), $"M21/{room} box at {side}");
                    Assert.That(scene.GetSceneObject(doors[1]).ObjectInfo.SwitchState, Is.EqualTo(side == -1 ? 1 : 0));
                    Assert.That(scene.GetSceneObject(doors[2]).ObjectInfo.SwitchState, Is.EqualTo(side == 1 ? 1 : 0));
                }

                CheckPose(0);
                Assert.That(saves.SaveGameStateToSlot(99), Is.True);
                foreach (int direction in new[] { 1, -1 })
                {
                    foreach (int side in new[] { direction, 0 })
                    {
                        box = scene.GetSceneObject(id);
                        var player = scene.GetActorGameEntity(0);
                        var delta = step * (side == 0 ? -direction : direction);
                        player.Transform.Position = box.GetGameEntity().Transform.Position - delta * .8f;
                        Physics.SyncTransforms();
                        Call(box, "OnPlayerActorEntered", null, player);
                        Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                        Assert.That(saves.SaveGameStateToSlot(99), Is.False, "Do not overwrite the last complete pose");
                        yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, $"M21/{room} push");
                        CheckPose(side);
                        Assert.That(saves.SaveGameStateToSlot(99), Is.True);
                        yield return ObjectMovementRestore99();
                        scene = Get<SceneManager>().GetCurrentScene();
                        CheckPose(side);
                        if (side != 0)
                        {
                            box = scene.GetSceneObject(id);
                            Assert.That((bool)Call(box, "CanPushTo", box.GetGameEntity().Transform.Forward * side,
                                step.magnitude), Is.False, "Do not push past an endpoint");
                        }
                    }
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SwordTombWesternPileResetsOnReentryAndAllowsWeaponPickup()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m24", "5");
            var player = scene.GetActorGameEntity(0);
            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            const int weapon = 82119;
            int quantity = inventory.GetQuantity(weapon);
            var starts = Enumerable.Range(21, 9).ToDictionary(id => id, id => scene.GetSceneObject(id).GetGameEntity().Transform.Position);
            var cornerBox = scene.GetSceneObject(24);
            Vector3 extent = cornerBox.GetPolyModelRenderer().GetMeshBounds().size;
            float stride = (extent.x + extent.z) * .5f;
            var destination = starts[24] + Vector3.forward * stride;
            Assert.That(scene.GetTilemap().TryGetTile(destination, 0, out var ground) && ground.HasGround(), Is.True);
            Assert.That((bool)Call(cornerBox, "CanPushTo", Vector3.forward, stride), Is.False,
                "The centre has ground but a corner hangs outside the aisle.");

            foreach (int id in new[] { 25, 22 })
            {
                var box = scene.GetSceneObject(id);
                var size = box.GetPolyModelRenderer().GetMeshBounds().size;
                float step = (size.x + size.z) * .5f;
                player.Transform.Position = starts[id] - Vector3.right * (.8f * step);
                Physics.SyncTransforms();
                Call(box, "OnPlayerActorEntered", null, player);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene), $"push {id}");
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, $"push {id}");
                Assert.That(Vector3.Distance(box.GetGameEntity().Transform.Position, starts[id] + Vector3.right * step), Is.LessThan(.01f));
            }

            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            player = scene.GetActorGameEntity(0);
            foreach (int id in new[] { 25, 22 })
                Assert.That(Vector3.Distance(scene.GetSceneObject(id).GetGameEntity().Transform.Position, starts[id]), Is.GreaterThan(1f));

            IEnumerator Walk(int x, int y)
            {
                var movement = player.GetComponent<ActorMovementController>();
                var destination = new Vector2Int(x, y);
                Vector3 goal = scene.GetTilemap().GetWorldPosition(destination, 0);
                for (int i = 0; i < 100 && Vector3.Distance(movement.GetWorldPosition(), goal) > .01f; i++)
                {
                    movement.MoveTowards(goal, MovementMode.Walk, false, .125f, 1f);
                    Physics.SyncTransforms();
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(movement.GetTilePosition(), Is.EqualTo(destination));
            }

            // Back out of the pile into the main passage, then change rooms.
            yield return Walk(24, 8);
            yield return Walk(24, 14);
            yield return Walk(32, 14);
            LoadMazeWithoutCombatNpcs("m24", "6");
            scene = LoadMazeWithoutCombatNpcs("m24", "5");
            player = scene.GetActorGameEntity(0);
            foreach (var pair in starts)
                Assert.That(Vector3.Distance(scene.GetSceneObject(pair.Key).GetGameEntity().Transform.Position, pair.Value),
                    Is.LessThan(.01f), $"box {pair.Key}");

            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 32, 14));
            yield return Walk(23, 14);
            yield return Walk(23, 8);

            IEnumerator Push(int id, Vector3 direction)
            {
                var box = scene.GetSceneObject(id);
                var movement = player.GetComponent<ActorMovementController>();
                var start = box.GetGameEntity().Transform.Position;
                var size = box.GetPolyModelRenderer().GetMeshBounds().size;
                float step = (size.x + size.z) * .5f;
                var game = Get<GameStateManager>();
                for (int i = 0; i < 32 && game.GetCurrentState() == GameState.Gameplay; i++)
                {
                    movement.MoveTowards(start, MovementMode.Walk, false, .125f, 1f);
                    Physics.SyncTransforms();
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(game.GetCurrentState(), Is.EqualTo(GameState.Cutscene), $"approach {id} from {movement.GetTilePosition()}");
                yield return Wait(() => game.GetCurrentState() == GameState.Gameplay, $"push {id}");
                Assert.That(Vector3.Distance(box.GetGameEntity().Transform.Position, start + direction * step), Is.LessThan(.01f), $"box {id}");
            }

            yield return Push(22, Vector3.right);
            yield return Push(25, Vector3.forward);
            yield return Walk(13, 12);
            yield return Push(22, Vector3.back);
            yield return Push(23, Vector3.right);
            yield return Walk(8, 4);
            yield return Walk(4, 4);
            var pickup = scene.GetSceneObject(32);
            Assert.That(pickup.ObjectInfo.Parameters[0], Is.EqualTo(weapon));
            Assert.That(pickup.IsDirectlyInteractable(Vector3.Distance(player.Transform.Position, pickup.GetGameEntity().Transform.Position)), Is.True);
            yield return pickup.InteractAsync(new InteractionContext
            {
                StartedByPlayer = true,
                CurrentScene = scene,
                PlayerActorGameEntity = player,
                InitObjectId = 32
            });
            Assert.That(inventory.GetQuantity(weapon), Is.EqualTo(quantity + 1));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OriginalMazeMechanismsRoomBoxesKeepPlayerClearAcrossTwoSlotLoads()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var saves = Get<SaveManager>();
            // Both piles in each half of the lower Sword Tomb, and both movable
            // boxes in the short route from the cabin entrance to the rear door.
            foreach (var (city, room, id, direction) in new[]
            {
                ("m02", "3", 11, Vector3.left), ("m02", "3", 10, Vector3.right),
                ("m24", "5", 17, Vector3.forward), ("m24", "5", 25, Vector3.right),
                ("m24", "6", 4, Vector3.forward), ("m24", "6", 19, Vector3.forward),
            })
            {
                string label = $"{city}/{room} #{id}";
                var scene = LoadMazeWithoutCombatNpcs(city, room);
                var box = scene.GetSceneObject(id);
                var player = scene.GetActorGameEntity(0);
                var start = box.GetGameEntity().Transform.Position;
                var size = box.GetPolyModelRenderer().GetMeshBounds().size;
                float step = (size.x + size.z) * .5f;
                player.Transform.Position = start - direction * (.8f * step);
                Physics.SyncTransforms();
                Assert.That(saves.SaveGameStateToSlot(99), Is.True, label);
                Call(box, "OnPlayerActorEntered", null, player);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene), label);
                yield return Wait(() => Vector3.Distance(box.GetGameEntity().Transform.Position, start) > .1f, label);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False, label);
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, label);
                var moved = start + direction * step;
                Assert.That(Vector3.Distance(box.GetGameEntity().Transform.Position, moved), Is.LessThan(.01f), label);
                // The player now occupies space that was solid before the push.
                var position = player.Transform.Position;
                Assert.That(Vector3.Distance(position, start), Is.LessThan(1f), label);
                for (int pass = 0; pass < 2; pass++)
                {
                    Assert.That(saves.SaveGameStateToSlot(99), Is.True, label);
                    yield return ObjectMovementRestore99();
                    scene = Get<SceneManager>().GetCurrentScene();
                    player = scene.GetActorGameEntity(0);
                    yield return new WaitForFixedUpdate();
                    yield return new WaitForFixedUpdate();
                    Assert.That(Vector3.Distance(scene.GetSceneObject(id).GetGameEntity().Transform.Position, moved),
                        Is.LessThan(.01f), label);
                    Assert.That(Vector3.Distance(player.Transform.Position, position), Is.LessThan(.15f), label);
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay), label);
                    Assert.That(saves.CanSave(), Is.True, label);
                }

                scene = LoadMazeWithoutCombatNpcs(city, room);
                Assert.That(Vector3.Distance(scene.GetSceneObject(id).GetGameEntity().Transform.Position, start),
                    Is.LessThan(.01f), $"Re-entering {label} must reset the puzzle");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsUpperTombBoxesRemainUsableAfterReload()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            foreach (int id in new[] { 11, 12 })
                Assert.That(scene.GetSceneObject(id).ObjectInfo.Times, Is.Zero);
            foreach (var (id, direction) in new[]
            {
                (13, Vector3.left), (13, Vector3.left), (29, Vector3.right),
                (16, Vector3.forward), (15, Vector3.forward),
            })
            {
                var box = scene.GetSceneObject(id);
                var start = box.GetGameEntity().Transform.Position;
                var player = scene.GetActorGameEntity(0);
                var size = box.GetPolyModelRenderer().GetMeshBounds().size;
                float step = (size.x + size.z) * .5f;
                player.Transform.Position = start - direction * (step * .8f);
                Physics.SyncTransforms();
                Call(box, "OnPlayerActorEntered", null, player);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene), $"Push #{id}");
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, $"Push #{id}");
                Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
                yield return ObjectMovementRestore99();
                scene = Get<SceneManager>().GetCurrentScene();
                Assert.That(Vector3.Distance(scene.GetSceneObject(id).GetGameEntity().Transform.Position,
                    start + direction * step), Is.LessThan(.01f), $"Restore #{id}");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator UpperTombSingleBoxNeedsBothPushes()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            var bank = new Vector2Int(149, 153);
            var landing = new Vector2Int(149, 168);
            yield return CheckPlatformCrossing(scene, bank, landing, false);
            yield return PushTombBox(scene, 13, Vector3.left);
            // After one push the corner of the box is close to the outermost
            // walkable strip. Extending every box unconditionally opens it.
            yield return CheckPlatformCrossing(scene, new Vector2Int(146, 153), new Vector2Int(146, 168),
                false, offset: Vector3.right * .24f);
            yield return CheckPlatformCrossing(scene, new Vector2Int(146, 153), new Vector2Int(146, 168),
                false, offset: Vector3.right * .24f, stride: ActorMovementController.MaxGroundStep);
            yield return CheckPlatformCrossing(scene, landing, bank, false, tap: true);

            // Restoring a partially solved puzzle must not grant the bank extension.
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            yield return CheckPlatformCrossing(scene, new Vector2Int(146, 153), new Vector2Int(146, 168),
                false, offset: Vector3.right * .24f, stride: ActorMovementController.MaxGroundStep);
            yield return PushTombBox(scene, 13, Vector3.left);
            yield return CheckCompletedTombCrossing(scene, bank, landing);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator UpperTombDoubleBoxNeedsBothSpans()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            var bank = new Vector2Int(115, 178);
            var landing = new Vector2Int(132, 178);
            yield return CheckPlatformCrossing(scene, bank, landing, false, tap: true);
            yield return PushTombBox(scene, 29, Vector3.right);
            yield return PushTombBox(scene, 16, Vector3.forward);
            yield return CheckPlatformCrossing(scene, bank, landing, false);
            yield return CheckPlatformCrossing(scene, new Vector2Int(132, 179), new Vector2Int(115, 179),
                false, stride: ActorMovementController.MaxGroundStep);
            yield return PushTombBox(scene, 15, Vector3.forward);
            yield return CheckCompletedTombCrossing(scene, bank, landing);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator UpperTombFarBoxAloneCannotBridgeTheGap()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            yield return PushTombBox(scene, 15, Vector3.forward);
            yield return CheckPlatformCrossing(scene, new Vector2Int(115, 179), new Vector2Int(132, 179), false);
            yield return CheckPlatformCrossing(scene, new Vector2Int(132, 178), new Vector2Int(115, 178), false, tap: true);

            // The two fixed boxes at the other end need no push.
            yield return CheckPlatformCrossing(scene, new Vector2Int(47, 6), new Vector2Int(61, 6), true);
            yield return CheckPlatformCrossing(scene, new Vector2Int(61, 6), new Vector2Int(47, 6), true, tap: true);
        }

        private static IEnumerator PushTombBox(GameScene scene, int id, Vector3 direction)
        {
            var box = scene.GetSceneObject(id);
            var start = box.GetGameEntity().Transform.Position;
            var player = scene.GetActorGameEntity(0);
            player.Transform.Position = start - direction * 2f;
            Physics.SyncTransforms();
            Call(box, "OnPlayerActorEntered", null, player);
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, $"Push #{id}");
            Assert.That(Vector3.Distance(box.GetGameEntity().Transform.Position, start + direction * 2.5f),
                Is.LessThan(.01f), $"Push #{id}");
        }

        private static IEnumerator CheckCompletedTombCrossing(GameScene scene, Vector2Int bank, Vector2Int landing)
        {
            yield return CheckPlatformCrossing(scene, bank, landing, true);
            yield return CheckPlatformCrossing(scene, landing, bank, true, tap: true);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            yield return CheckPlatformCrossing(scene, bank, landing, true, tap: true);
            yield return CheckPlatformCrossing(scene, landing, bank, true);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsOldCheckpointInsideAResetBoxDoesNotPushOnLoad()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            foreach (var (city, room, id) in new[] { ("m02", "3", 4), ("m24", "5", 6), ("m24", "6", 4) })
            {
                var scene = LoadMazeWithoutCombatNpcs(city, room);
                var start = scene.GetSceneObject(id).GetGameEntity().Transform.Position;
                scene.GetActorGameEntity(0).Transform.Position = start;
                var saves = Get<SaveManager>();
                var legacy = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                // Visiting the previous maze adds v6 history that a v2 checkpoint never contained.
                legacy.Minimap.MazeHistory.Clear();
                Assert.That(legacy.RoomBoxPositions, Is.Empty);
                Assert.That(legacy.Version, Is.EqualTo(GameSaveSnapshot.RoomBoxVersion));
                legacy.Version = GameSaveSnapshot.CurrentVersion;
                Assert.That(legacy.Version, Is.EqualTo(GameSaveSnapshot.RoomBoxVersion));
                legacy.Version = GameSaveSnapshot.RoomBoxVersion;
                legacy.RoomBoxPositions = null;
                Assert.That((bool)Call(saves, "ValidateSnapshot", legacy), Is.False);
                legacy.Version = GameSaveSnapshot.CurrentVersion;
                Assert.That(legacy.Version, Is.EqualTo(GameSaveSnapshot.CurrentVersion));
                var slots = (SaveSlotStore)Field(saves, "_slots");
                Assert.That(slots.Write(99, legacy, save => (bool)Call(saves, "ValidateSnapshot", save)), Is.True);
                yield return ObjectMovementRestore99();
                scene = Get<SceneManager>().GetCurrentScene();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                var player = scene.GetActorGameEntity(0);
                Assert.That(Vector3.Distance(player.Transform.Position, start), Is.InRange(1.5f, 5f), $"{city}/{room}");
                Assert.That(player.GetComponent<ActorMovementController>().IsDuringCollision(), Is.False, $"{city}/{room}");
                Assert.That(scene.GetSceneObject(id).GetGameEntity().Transform.Position, Is.EqualTo(start));
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsLegacyBoxChecksFacingCapsule()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            Get<GameSystems.Team.TeamManager>().AddActor(PlayerActorId.ZiXuan);
            const int actor = (int)PlayerActorId.ZiXuan;
            // Zi Xuan's idle capsule sits about 0.058 units behind her origin.
            // The last two cases straddle the combined physics contact margin.
            foreach (var (facing, distance, touches) in new[]
            {
                (180f, 1.72f, false), (0f, 1.77f, true),
                (0f, 1.818f, true), (0f, 1.83f, false),
            })
            {
                var scene = LoadMazeWithoutCombatNpcs("m24", "6");
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(actor));
                var start = scene.GetSceneObject(4).GetGameEntity().Transform.Position;
                var player = scene.GetActorGameEntity(actor);
                var position = start + Vector3.forward * distance;
                player.Transform.Position = position;
                player.Transform.Rotation = Quaternion.Euler(0f, facing, 0f);
                var saves = Get<SaveManager>();
                var legacy = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                legacy.RoomBoxPositions = null;
                legacy.Version = 2;
                var slots = (SaveSlotStore)Field(saves, "_slots");
                Assert.That(slots.Write(99, legacy, save => (bool)Call(saves, "ValidateSnapshot", save)), Is.True);
                yield return ObjectMovementRestore99();
                scene = Get<SceneManager>().GetCurrentScene();
                player = scene.GetActorGameEntity(actor);
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(scene.GetSceneObject(4).GetGameEntity().Transform.Position, Is.EqualTo(start));
                float drift = Vector3.ProjectOnPlane(player.Transform.Position - position, Vector3.up).magnitude;
                if (touches)
                    Assert.That(drift, Is.InRange(.01f, .1f));
                else
                    Assert.That(drift, Is.LessThan(.01f));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsSaveOnLastStepBeforeBoxContact()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m24", "6");
            var start = scene.GetSceneObject(4).GetGameEntity().Transform.Position;
            var player = scene.GetActorGameEntity(0);
            player.Transform.Position = start + Vector3.forward * 1.885f;
            player.Transform.Rotation = Quaternion.Euler(0f, 180f, 0f);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            var movement = player.GetComponent<ActorMovementController>();
            Assert.That(movement.MoveTowards(start, MovementMode.Walk, false, .125f, Mathf.PI),
                Is.EqualTo(MovementResult.InProgress));
            var position = player.Transform.Position;
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            Assert.That(ObjectMovementRead99().RoomBoxPositions, Is.Empty);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            player = scene.GetActorGameEntity(0);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(scene.GetSceneObject(4).GetGameEntity().Transform.Position, Is.EqualTo(start));
            Assert.That(Vector3.Distance(player.Transform.Position, position), Is.LessThan(.15f));
            Assert.That(Get<SaveManager>().CanSave(), Is.True);

            movement = player.GetComponent<ActorMovementController>();
            Assert.That(movement.IsDuringCollision(), Is.False);
            movement.MoveTowards(start, MovementMode.Walk, false, .125f, Mathf.PI);
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Cutscene, "Resume push");
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "Finish push");
            Assert.That(scene.GetSceneObject(4).GetGameEntity().Transform.Position.z, Is.LessThan(start.z - 2f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RecoveryRespectsMovedBoxOutsideItsOriginalTrigger()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m24", "6");
            var box = scene.GetSceneObject(4).GetGameEntity();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var start = player.Transform.Position;
            box.Transform.Position = start;
            Assert.That(movement.RecoverStuckPlayer(scene), Is.EqualTo("已移至最近的可通行位置。"));
            Assert.That(player.Transform.Position, Is.Not.EqualTo(start));
            var capsule = player.GetComponent<ActorActionController>().GetCollider();
            var solid = box.GetComponentsInChildren<BoxCollider>().First(c => c.enabled && !c.isTrigger);
            Physics.SyncTransforms();
            Assert.That(Physics.ComputePenetration(capsule, capsule.transform.position, capsule.transform.rotation,
                solid, solid.transform.position, solid.transform.rotation, out _, out _), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsUnmovedBoxDoesNotDisplaceNearbyPlayer()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m24", "6");
            var box = scene.GetSceneObject(4);
            var player = scene.GetActorGameEntity(0);
            var start = box.GetGameEntity().Transform.Position;
            var position = start + Vector3.left * 1.78f;
            player.Transform.Position = position;
            // At this distance Jing Tian's off-center capsule clears the box
            // facing -Z, but makes contact facing +Z.
            player.Transform.Rotation = Quaternion.Euler(0f, 180f, 0f);
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            var slot = ObjectMovementRead99();
            Assert.That(slot.RoomBoxPositions, Is.Empty);
            Assert.That(slot.Version, Is.GreaterThan(2), "A v2 client must protect the slot from overwrite.");
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var preview = slots.ReadListPreview(99, null);
            Assert.That(preview.Backup, Is.False);
            Assert.That(preview.Entry.Version, Is.EqualTo(slot.Version));
            var map = scene.GetTilemap();
            int layer = box.ObjectInfo.LayerIndex;
            var nav = map.GetLayer(layer);
            foreach (byte clearance in new byte[] { 1, 0 })
            {
                int index = Array.FindIndex(nav.Tiles, tile => tile.DistanceToNearestObstacle == clearance &&
                    !tile.IsObstacle && tile.FloorType != FloorType.Jumpable);
                Assert.That(index, Is.GreaterThanOrEqualTo(0));
                var cell = new Vector2Int(index % nav.Width, index / nav.Width);
                var center = map.GetWorldPosition(cell, layer).ToGameBoxPosition();
                slot.RoomBoxPositions[4] = new GameBoxVector3(center.X, box.ObjectInfo.GameBoxPosition.Y, center.Z);
                Assert.That((bool)Call(saves, "ValidateSnapshot", slot), Is.EqualTo(clearance == 1));
            }
            slot.RoomBoxPositions[4] = new GameBoxVector3(float.NaN, 0, 0);
            Assert.That((bool)Call(saves, "ValidateSnapshot", slot), Is.False);
            slot.RoomBoxPositions.Clear();
            slot.RoomBoxPositions.Add(999, position.ToGameBoxPosition());
            Assert.That((bool)Call(saves, "ValidateSnapshot", slot), Is.False);
            yield return ObjectMovementRestore99();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            scene = Get<SceneManager>().GetCurrentScene();
            player = scene.GetActorGameEntity(0);
            Assert.That(Vector3.ProjectOnPlane(player.Transform.Position - position, Vector3.up).magnitude, Is.LessThan(.01f));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(scene.GetSceneObject(4).GetGameEntity().Transform.Position, Is.EqualTo(start));

            player.Transform.Rotation = Quaternion.identity;
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            scene = Get<SceneManager>().GetCurrentScene();
            player = scene.GetActorGameEntity(0);
            Assert.That(position.x - player.Transform.Position.x, Is.InRange(.02f, .04f));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(scene.GetSceneObject(4).GetGameEntity().Transform.Position, Is.EqualTo(start));

            LoadMazeWithoutCombatNpcs("m24", "3");
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            var ordinary = ObjectMovementRead99();
            Assert.That(ordinary.RoomBoxPositions, Is.Null);
            Assert.That(ordinary.Minimap.MazeHistory.ContainsKey("m24/6"), Is.True);
            Assert.That(ordinary.Version, Is.EqualTo(GameSaveSnapshot.CatalogueVersion));
            Assert.That(slots.ReadListPreview(99, null).Entry.Version, Is.EqualTo(ordinary.Version));

            // Without exploration history, the room without movable boxes still saves as v2.
            ordinary.Minimap.MazeHistory.Clear();
            Get<GameSystems.Minimap.MinimapManager>().Restore(ordinary.Minimap);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            Assert.That(ObjectMovementRead99().Version, Is.EqualTo(GameSaveSnapshot.CurrentVersion));
            Assert.That(slots.ReadListPreview(99, null).Entry.Version, Is.EqualTo(GameSaveSnapshot.CurrentVersion));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsApplyNativeReloadRules()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            var box = ObjectMovementAuthored(scene, 13);
            Assert.That(box.Type, Is.EqualTo(SceneObjectType.Pushable));
            var moved = box.GameBoxPosition;
            moved.X += 50f;
            Assert.That(ImportMazeObject(scene, box, moved).GameBoxPosition, Is.EqualTo(moved));
            box.ScriptId = 2019;
            Assert.That(ImportMazeObject(scene, box, moved), Is.Null);
            box.ScriptId = 0;
            box.Parameters = (int[])box.Parameters.Clone();
            box.Parameters[0] = 0;
            Assert.That(ImportMazeObject(scene, box, moved), Is.Null);
            box.Parameters[0] = 1;
            var resources = Get<GameResourceProvider>();
            ScnFile ReadScene(string city, string room) => resources.GetGameResourceFile<ScnFile>(
                Core.Contract.Constants.FileConstants.GetScnFileVirtualPath(city, room));
            Assert.That(PushableObject.CanRestorePosition(box, ReadScene("m02", "3").SceneInfo), Is.False);

            var file = ReadScene("q17", "n02");
            var info = file.ObjectInfos.Single(o => o.Id == 5);
            Assert.That(info.Type, Is.EqualTo(SceneObjectType.Switch));
            info.Parameters = (int[])info.Parameters.Clone();
            void CheckPose(byte times, byte on, int door, bool atEnd)
            {
                info.Times = times;
                info.SwitchState = on;
                info.Parameters[0] = door;
                var toggle = new SwitchObject(info, file.SceneInfo);
                try
                {
                    toggle.Activate(resources, Core.Primitives.Color.White);
                    var renderer = toggle.GetCvdModelRenderer();
                    float duration = renderer.GetDefaultAnimationDuration();
                    Assert.That(duration, Is.GreaterThan(0f));
                    Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(atEnd ? duration : 0f).Within(.001f));
                    Assert.That(toggle.ObjectInfo.SwitchState, Is.EqualTo(on));
                }
                finally
                {
                    toggle.Deactivate();
                }
            }
            CheckPose(255, 1, 0, false);
            CheckPose(255, 1, 1, true);
            CheckPose(255, 0, 1, false);
            CheckPose(0, 0, 0, true);
            info.Parameters[2] = 2;
            Assert.That(ImportMazeObject(scene, info, moved, switchState: 1), Is.Null);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsCanceledPushDoesNotConsumeDirection()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m21", "1");
            var box = scene.GetSceneObject(5);
            var transform = box.GetGameEntity().Transform;
            var origin = transform.Position;
            var player = scene.GetActorGameEntity(0);
            var manager = Get<SceneStateManager>();

            // Interrupt the sideways step that lines the actor up with the box.
            var size = box.GetPolyModelRenderer().GetMeshBounds().size;
            var holding = origin - transform.Forward * ((size.x + size.z) * .4f);
            player.Transform.Position = holding + transform.Right * .8f;
            Call(box, "OnPlayerActorEntered", null, player);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "cancel push");
            manager.TryGetSceneObjectStateOverride("m21", "1", 5, out var canceled);
            Assert.That(canceled?.BidirectionalPushableObjectState ?? 0, Is.Zero);
            Assert.That(transform.Position, Is.EqualTo(origin));
            Assert.That(scene.GetSceneObject(4).ObjectInfo.SwitchState, Is.Zero);

            player.Transform.Position = holding;
            Call(box, "OnPlayerActorEntered", null, player);
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "retry push");
            Assert.That(manager.TryGetSceneObjectStateOverride("m21", "1", 5, out var pushed), Is.True);
            Assert.That(pushed.BidirectionalPushableObjectState, Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(4).ObjectInfo.SwitchState, Is.EqualTo(1));
            Assert.That(Vector3.Distance(transform.Position, origin), Is.GreaterThan(2f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsLeavingDuringPushKeepsBoxAndDoorTogether()
        {
            yield return BootAndEnter();
            LogAssert.ignoreFailingMessages = false;
            foreach (bool duringDoor in new[] { true, false })
            {
                var scene = LoadMazeWithoutCombatNpcs("m21", "1");
                var box = scene.GetSceneObject(5);
                var door = scene.GetSceneObject(4);
                var transform = box.GetGameEntity().Transform;
                var origin = transform.Position;
                var closed = door.GetGameEntity().Transform.Position;
                var player = scene.GetActorGameEntity(0);
                var size = box.GetPolyModelRenderer().GetMeshBounds().size;
                player.Transform.Position = origin - transform.Forward * ((size.x + size.z) * .4f);
                Call(box, "OnPlayerActorEntered", null, player);
                if (duringDoor)
                    yield return Wait(() => door.GetGameEntity().Transform.Position.y < closed.y - .1f, "door lowering");
                else
                    yield return Wait(() => Vector3.Distance(transform.Position, origin) > .1f, "box moving");

                LoadMazeMechanismScene("m21", "2");
                yield return null;
                yield return null;
                yield return null;
                var manager = Get<SceneStateManager>();
                manager.TryGetSceneObjectStateOverride("m21", "1", 5, out var savedBox);
                manager.TryGetSceneObjectStateOverride("m21", "1", 4, out var savedDoor);
                Assert.That(savedBox?.BidirectionalPushableObjectState ?? 0, Is.Zero);
                Assert.That(savedDoor?.SwitchState ?? 0, Is.Zero);
                var returned = LoadMazeWithoutCombatNpcs("m21", "1");
                Assert.That(returned.GetSceneObject(5).GetGameEntity().Transform.Position, Is.EqualTo(origin));
                Assert.That(returned.GetSceneObject(4).GetGameEntity().Transform.Position, Is.EqualTo(closed));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsOpenDoorClearsPassageAfterImportAndReopening()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m21", "1");
            var authored = ObjectMovementAuthored(scene, 3);
            var open = ImportMazeObject(scene, authored, authored.GameBoxPosition, mechanismState: 3, switchState: 1);
            var travel = scene.GetSceneObject(3).GetPolyModelRenderer().GetMeshBounds().size.y + .5f;
            float expectedY = authored.GameBoxPosition.ToUnityPosition().y - travel;
            Assert.That(open.GameBoxPosition.Value.ToUnityPosition().y, Is.EqualTo(expectedY).Within(.001f));
            LoadMazeMechanismScene("m21", "2");
            Get<SceneStateManager>().RestoreOverrides(new[]
            {
                new SavedSceneObject { City = "m21", Scene = "1", Id = 3, State = open },
            });
            scene = LoadMazeWithoutCombatNpcs("m21", "1");
            var door = scene.GetSceneObject(3);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var context = new InteractionContext { CurrentScene = scene, PlayerActorGameEntity = player, InitObjectId = 3 };

            IEnumerator WalkTo(int y)
            {
                var destination = new Vector2Int(185, y);
                var goal = scene.GetTilemap().GetWorldPosition(destination, 0);
                for (int step = 0; step < 70 && movement.GetTilePosition() != destination; step++)
                {
                    goal.y = movement.GetWorldPosition().y;
                    movement.MoveTowards(goal, MovementMode.Walk, false, .125f, 1f);
                    Physics.SyncTransforms();
                    yield return new WaitForFixedUpdate();
                }
            }

            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 185, 63));
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            Assert.That(door.ObjectInfo.SwitchState, Is.EqualTo(1));
            yield return WalkTo(53);
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(185, 53)));

            yield return door.InteractAsync(context);
            Assert.That(door.ObjectInfo.SwitchState, Is.Zero);
            Assert.That(door.GetGameEntity().Transform.Position.y,
                Is.EqualTo(authored.GameBoxPosition.ToUnityPosition().y).Within(.001f));
            yield return WalkTo(63);
            Assert.That(movement.GetTilePosition().y, Is.LessThan(58), "closed door blocks the return path");

            yield return door.InteractAsync(context);
            yield return WalkTo(63);
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(185, 63)));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsLegacyDoorOffsetsAreRecognizedOnlyAtBothEndpoints()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m21", "1");
            var authored = ObjectMovementAuthored(scene, 3);
            float height = scene.GetSceneObject(3).GetPolyModelRenderer().GetMeshBounds().size.y;
            float closedY = authored.GameBoxPosition.ToUnityPosition().y;
            foreach (var (open, offset, expected) in new[]
            {
                (true, -height, -height - .5f),
                (false, .5f, 0f),
                (true, -height - .5f, -height - .5f),
                (true, -height + .2f, -height + .2f),
            })
            {
                var position = authored.GameBoxPosition;
                position.Y += offset * UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
                var state = new SceneObjectStateOverride { SwitchState = (byte)(open ? 1 : 0), GameBoxPosition = position };
                Get<SceneStateManager>().RestoreOverrides(new[]
                {
                    new SavedSceneObject { City = "m21", Scene = "1", Id = 3, State = state },
                });
                scene.RestoreObjectState(3);
                yield return new WaitForFixedUpdate();
                Assert.That(scene.GetSceneObject(3).GetGameEntity().Transform.Position.y,
                    Is.EqualTo(closedY + expected).Within(.001f));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsLegacyBoxRequiresMatchingOffsetDirectionAndDoors()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m21", "4");
            var authored = ObjectMovementAuthored(scene, 5);
            var box = scene.GetSceneObject(5);
            var size = box.GetPolyModelRenderer().GetMeshBounds().size;
            var step = box.GetGameEntity().Transform.Forward * ((size.x + size.z) / 2f);
            var manager = Get<SceneStateManager>();
            foreach (var (offset, stored, openDoor, repair) in new[]
            {
                (50f, -1, 2, true),
                (-50f, 1, 1, true),
                (50.2f, -1, 2, false),
                (50f, 1, 2, false),
                (50f, -1, 1, false),
            })
            {
                var position = authored.GameBoxPosition;
                position.Z += offset;
                var state = new SceneObjectStateOverride { GameBoxPosition = position, BidirectionalPushableObjectState = stored };
                manager.RestoreOverrides(new[]
                {
                    new SavedSceneObject { City = "m21", Scene = "4", Id = 5, State = state },
                    new SavedSceneObject
                    {
                        City = "m21", Scene = "4", Id = authored.Parameters[openDoor],
                        State = new SceneObjectStateOverride { SwitchState = 1 },
                    },
                });
                scene.RestoreObjectState(5);
                yield return new WaitForFixedUpdate();
                var expected = repair ? authored.GameBoxPosition.ToUnityPosition() - step * stored : position.ToUnityPosition();
                Assert.That(manager.TryGetSceneObjectStateOverride("m21", "4", 5, out var live), Is.True);
                Assert.That(live.BidirectionalPushableObjectState, Is.EqualTo(repair ? -stored : stored));
                Assert.That(Vector3.Distance(live.GameBoxPosition.Value.ToUnityPosition(), expected), Is.LessThan(.001f));
                Assert.That(Vector3.Distance(scene.GetSceneObject(5).GetGameEntity().Transform.Position, expected), Is.LessThan(.001f));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsLegacyPlateDoesNotMoveTheBridgeAgain()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            var authored = ObjectMovementAuthored(scene, 8);
            var manager = Get<SceneStateManager>();
            foreach (var (dx, dy, normalize) in new[] { (0f, 0f, false), (0f, -6.8f, false), (.2f, -7f, false), (0f, -7f, true) })
            {
                var position = authored.GameBoxPosition;
                position.X += dx;
                position.Y += dy;
                manager.RestoreOverrides(new[]
                {
                    new SavedSceneObject
                    {
                        City = "m24", Scene = "3", Id = 8,
                        State = new SceneObjectStateOverride { GameBoxPosition = position },
                    },
                });
                scene.RestoreObjectState(8);
                yield return new WaitForFixedUpdate();
                var plate = scene.GetSceneObject(8);
                Assert.That(plate.ObjectInfo.Times, Is.EqualTo(normalize ? 0 : authored.Times));
                Assert.That(manager.TryGetSceneObjectStateOverride("m24", "3", 8, out var live), Is.True);
                Assert.That(live.TimesCount ?? authored.Times, Is.EqualTo(plate.ObjectInfo.Times));
                var expected = normalize ? authored.GameBoxPosition : position;
                Assert.That(live.GameBoxPosition.Value, Is.EqualTo(expected));
                Assert.That(plate.GetGameEntity().Transform.Position.y,
                    Is.EqualTo(expected.ToUnityPosition().y - (normalize ? .35f : 0f)).Within(.001f));
            }

            var first = scene.GetSceneObject(17).GetGameEntity().Transform;
            var second = scene.GetSceneObject(10).GetGameEntity().Transform;
            var before = (first.Position, second.Position);
            yield return StandOnMazePlatform(scene, 8);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That((first.Position, second.Position), Is.EqualTo(before));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OriginalMazeMechanismsImportAtPlayablePositions()
        {
            yield return BootAndEnter();
            foreach (var (room, id) in new[] { ("1", 5), ("2", 4), ("3", 4), ("4", 5), ("6", 4) })
            {
                var scene = LoadMazeWithoutCombatNpcs("m21", room);
                var box = scene.GetSceneObject(id);
                var authored = ObjectMovementAuthored(scene, id);
                var size = box.GetPolyModelRenderer().GetMeshBounds().size;
                var step = box.GetGameEntity().Transform.Forward * ((size.x + size.z) / 2f);
                foreach (var (side, direction) in new[] { (0, 0), (1, -1), (2, 1) })
                {
                    var position = authored.GameBoxPosition;
                    position.Z += direction * 50f;
                    var saved = ImportMazeObject(scene, authored, position, boxState: (byte)side);
                    Assert.That(saved.BidirectionalPushableObjectState, Is.EqualTo(direction));
                    var center = saved.ApplyOverrides(authored).GameBoxPosition.ToUnityPosition() - step * direction;
                    Assert.That(Vector3.Distance(center, authored.GameBoxPosition.ToUnityPosition()), Is.LessThan(.001f),
                        $"Reversing the push in M21/{room} must return the box to the authored center.");
                }
            }

            var sword = LoadMazeWithoutCombatNpcs("m24", "3");
            var plate = ObjectMovementAuthored(sword, 8);
            Assert.That(ImportMazeObject(sword, plate, plate.GameBoxPosition), Is.Null);
            var depressed = plate.GameBoxPosition;
            depressed.Y -= 7f;
            var spent = ImportMazeObject(sword, plate, depressed, mechanismState: 3);
            Assert.That(spent.TimesCount, Is.Zero);
            var once = ObjectMovementAuthored(sword, 6);
            var lowered = once.GameBoxPosition;
            lowered.Y -= 7f;
            Assert.That(ImportMazeObject(sword, once, lowered, mechanismState: 3).TimesCount, Is.Zero);

            LoadMazeMechanismScene("m24", "1");
            Get<SceneStateManager>().RestoreOverrides(new[]
            {
                new SavedSceneObject { City = "m24", Scene = "3", Id = 8, State = spent },
            });
            sword = LoadMazeWithoutCombatNpcs("m24", "3");
            var restored = sword.GetSceneObject(8).GetGameEntity().Transform;
            Assert.That(restored.Position.y, Is.EqualTo(plate.GameBoxPosition.ToUnityPosition().y - .35f).Within(.001f));
            var first = sword.GetSceneObject(17).GetGameEntity().Transform;
            var second = sword.GetSceneObject(10).GetGameEntity().Transform;
            var firstPosition = first.Position;
            var secondPosition = second.Position;
            yield return StandOnMazePlatform(sword, 8);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(first.Position, Is.EqualTo(firstPosition));
            Assert.That(second.Position, Is.EqualTo(secondPosition));
        }
    }
}
#endif
