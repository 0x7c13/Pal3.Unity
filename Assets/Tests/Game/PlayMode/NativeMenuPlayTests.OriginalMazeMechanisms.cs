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

    public sealed partial class NativeMenuPlayTests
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
