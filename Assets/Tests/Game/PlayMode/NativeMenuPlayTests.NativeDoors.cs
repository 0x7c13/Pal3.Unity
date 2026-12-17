// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Sce;
    using Core.DataReader.Scn;
    using Dev;
    using GamePlay;
    using NUnit.Framework;
    using Rendering.Renderer;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private delegate SceneObjectStateOverride NativeDoorOriginalReader(ReadOnlySpan<byte> data,
            ScnObjectInfo info, ScnSceneInfo scene, Data.GameResourceProvider resources, int activeCycle);

        private static readonly (int Door, string Room, int Switch)[] NativeDoorDependencies =
        {
            (9, "6m", 2), (10, "6i", 3), (11, "6b", 2), (14, "7", 2),
        };

        private const ushort NativeDoorMarker = 0xF7A1;

        private sealed class NativeDoorProbe : IDisposable,
            ICommandExecutor<PlaySfxCommand>, ICommandExecutor<SceneOpenDoorCommand>,
            ICommandExecutor<ScriptVarSetValueCommand>, ICommandExecutor<PlayerInteractWithObjectCommand>
        {
            internal int DoorSounds;
            internal int OpenFrame = -1;
            internal int TouchFrame = -1;
            internal readonly Dictionary<int, int> MarkerFrames = new();

            internal NativeDoorProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(PlaySfxCommand command)
            {
                if (command.SfxName.Equals("wd526", StringComparison.OrdinalIgnoreCase))
                    DoorSounds++;
            }

            public void Execute(SceneOpenDoorCommand command) => OpenFrame = Time.frameCount;

            public void Execute(PlayerInteractWithObjectCommand command) => TouchFrame = Time.frameCount;

            public void Execute(ScriptVarSetValueCommand command)
            {
                if (command.Variable == NativeDoorMarker)
                    MarkerFrames[command.Value] = Time.frameCount;
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class NativeDoorScriptScope : IDisposable
        {
            private const uint Id = 60001;
            private readonly ScriptManager _manager;
            private readonly SceFile _file;

            internal NativeDoorScriptScope(int objectId, bool group, ushort operation = 87)
            {
                _manager = Get<ScriptManager>();
                _file = (SceFile)Field(_manager, "_currentSceFile");
                Assert.That(_file.ScriptBlocks.ContainsKey(Id), Is.False);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                void Header(ushort command)
                {
                    writer.Write(command);
                    writer.Write((ushort)0);
                }
                void Mode(int mode)
                {
                    Header(2);
                    writer.Write(mode);
                }
                void Mark(int value)
                {
                    writer.Write((ushort)13);
                    writer.Write((ushort)1);
                    writer.Write(value);
                    writer.Write(NativeDoorMarker);
                }
                if (group)
                    Mode(2);
                Header(operation);
                writer.Write(objectId);
                if (group)
                {
                    Header(187);
                    writer.Write(objectId);
                    Mark(10);
                    Mode(1);
                }
                Mark(20);
                _file.ScriptBlocks.Add(Id, new SceScriptBlock
                {
                    Id = Id,
                    Description = "Controlled native door poll fixture",
                    ScriptData = stream.ToArray(),
                    UserVariables = Array.Empty<SceUserVarInfo>(),
                });
                Assert.That(_manager.AddScript(Id), Is.True);
            }

            public void Dispose()
            {
                Call(_manager, "ClearScripts");
                _file.ScriptBlocks.Remove(Id);
            }
        }

        private static GameScene NativeDoorLoad(string room = "2") => ObjectMovementLoad("m19", room);

        private static DoorObject NativeDoor(GameScene scene, int id) => (DoorObject)scene.GetSceneObject(id);

        private static IEnumerator NativeDoorRunPlayerInteraction(SceneObject mechanism)
        {
            var previous = UnityEngine.Random.state;
            IEnumerator routine = (IEnumerator)Call(Get<PlayerGamePlayManager>(), "InteractWithSceneObjectAsync", mechanism, true);
            IEnumerator driver = PlayerGamePlayManager.RunInteractionAsync(routine, () => false);
            try
            {
                UnityEngine.Random.State successState;
                int seed = 0;
                do
                {
                    UnityEngine.Random.InitState(seed++);
                    successState = UnityEngine.Random.state;
                }
                while (UnityEngine.Random.Range(0, 1024) >= 32);
                while (true)
                {
                    // A legal positive roll, not modified requirements/rates.
                    // The production stack performs the real check action and
                    // consumes its roll inside this single-threaded poll.
                    UnityEngine.Random.state = successState;
                    if (!driver.MoveNext())
                        break;
                    yield return driver.Current;
                }
            }
            finally
            {
                (driver as IDisposable)?.Dispose();
                UnityEngine.Random.state = previous;
            }
        }

        private static IEnumerator NativeDoorTraverseEntry(int id, uint scriptId, string destination)
        {
            GameScene source = Get<SceneManager>().GetCurrentScene();
            SceneObject entry = source.GetSceneObject(id);
            Assert.That(entry.IsActivated, Is.True);
            Assert.That(entry.ObjectInfo.ScriptId, Is.EqualTo(scriptId));
            // Controlled selection, with the production coordinator and exact
            // authored object script. No direct SceneLoad is issued here.
            yield return NativeDoorRunPlayerInteraction(entry);
            yield return Wait(() => Get<SceneManager>().GetCurrentScene() is { } current &&
                !ReferenceEquals(source, current) && current.GetSceneInfo().Is("m19", destination),
                $"authored portal {id}/{scriptId} reaches {destination}");
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0,
                "authored transfer script and destination entry finish");
            AssertQaAudioMuted();
        }

        private static int[][] NativeDoorOwners(GameScene scene)
        {
            var map = SavingPointOwnershipMap(scene);
            map.Refresh();
            return ((int[][])Field(map, "_owners")).Select(layer => (int[])layer.Clone()).ToArray();
        }

        private static void NativeDoorAssertOwners(GameScene scene, int[][] expected)
        {
            int[][] actual = NativeDoorOwners(scene);
            for (int layer = 0; layer < expected.Length; layer++)
                CollectionAssert.AreEqual(expected[layer], actual[layer], "Door cango/active changes do not repaint owners.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorActualSwitchInteractionsBindAllFourFreshDoorsInParallel()
        {
            yield return BootAndEnter();
            foreach (var dependency in NativeDoorDependencies)
            {
                GameScene room = NativeDoorLoad(dependency.Room);
                SceneObject mechanism = room.GetSceneObject(dependency.Switch);
                Assert.That(mechanism, Is.TypeOf<ToggleSwitchObject>());
                Assert.That((int)mechanism.ObjectInfo.ElementType, Is.EqualTo(4));
                Assert.That(mechanism.ObjectInfo.CanOnlyBeTriggeredOnce, Is.EqualTo(1));
                // Complete the production interaction coordinator and real
                // check/CVD actions with controlled target selection. This is
                // not a claim of physical Space input or a full maze route.
                yield return NativeDoorRunPlayerInteraction(mechanism);
                Assert.That(ObjectMovementSaved(room, dependency.Switch).SwitchState, Is.EqualTo(1));
                Assert.That(ObjectMovementSaved(room, dependency.Switch).InteractionAnimationCompleted, Is.True);
            }
            using var probe = new NativeDoorProbe();
            GameScene scene = NativeDoorLoad();
            DoorObject[] doors = NativeDoorDependencies.Select(value => NativeDoor(scene, value.Door)).ToArray();
            Assert.That(doors.All(door => door.HasNativeDoorAction), Is.True);
            Assert.That(doors.All(door => !door.NativeDoorCompleted && !door.RuntimeNonBlocking), Is.True);
            Assert.That(probe.DoorSounds, Is.Zero, "Fresh queues are enqueued before any action polling.");
            int[][] owners = NativeDoorOwners(scene);
            yield return Wait(() => probe.DoorSounds == 4, "four fresh door action starts");
            Assert.That(doors.All(door => door.HasNativeDoorAction), Is.True);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False);
            yield return Wait(() => doors.All(door => door.NativeDoorCompleted), "parallel native door completion");
            Assert.That(doors.All(door => !door.HasNativeDoorAction && door.RuntimeNonBlocking), Is.True);
            Assert.That(doors.All(door => door.ObjectInfo.SwitchState == 0 && door.ScriptMovementSpecialState == 1), Is.True);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            NativeDoorAssertOwners(scene, owners);
            scene = NativeDoorLoad();
            doors = NativeDoorDependencies.Select(value => NativeDoor(scene, value.Door)).ToArray();
            Assert.That(doors.All(door => door.NativeDoorCompleted && !door.HasNativeDoorAction), Is.True);
            yield return null;
            yield return null;
            Assert.That(probe.DoorSounds, Is.EqualTo(4), "Own completed records cancel every fresh replay before side effects.");
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            NativeDoorAssertOwners(scene, owners);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorAuthoredPortalScriptsReachAllSwitchesAndTheDependentDoorRoom()
        {
            yield return BootAndEnter();
            NativeDoorLoad("1");
            var routes = new[]
            {
                (Entry: 31, Script: 1029u, Room: "6m", Switch: 2, Exit: 1, ExitScript: 1030u),
                (Entry: 23, Script: 1021u, Room: "6i", Switch: 3, Exit: 1, ExitScript: 1022u),
                (Entry: 11, Script: 1007u, Room: "6b", Switch: 2, Exit: 1, ExitScript: 1008u),
                (Entry: 14, Script: 1003u, Room: "7", Switch: 2, Exit: 3, ExitScript: 1004u),
            };
            foreach (var route in routes)
            {
                yield return NativeDoorTraverseEntry(route.Entry, route.Script, route.Room);
                GameScene room = Get<SceneManager>().GetCurrentScene();
                SceneObject mechanism = room.GetSceneObject(route.Switch);
                Assert.That(mechanism, Is.TypeOf<ToggleSwitchObject>());
                Assert.That((int)mechanism.ObjectInfo.ElementType, Is.EqualTo(4));
                Assert.That(mechanism.ObjectInfo.CanOnlyBeTriggeredOnce, Is.EqualTo(1));
                yield return NativeDoorRunPlayerInteraction(mechanism);
                Assert.That(ObjectMovementSaved(room, route.Switch).SwitchState, Is.EqualTo(1));
                Assert.That(ObjectMovementSaved(room, route.Switch).InteractionAnimationCompleted, Is.True);
                yield return NativeDoorTraverseEntry(route.Exit, route.ExitScript, "1");
            }
            using var probe = new NativeDoorProbe();
            yield return NativeDoorTraverseEntry(15, 1035u, "5a");
            yield return NativeDoorTraverseEntry(2, 1051u, "2");
            GameScene target = Get<SceneManager>().GetCurrentScene();
            yield return Wait(() => NativeDoorDependencies.All(value => NativeDoor(target, value.Door).NativeDoorCompleted),
                "the actual entry path starts all four dependent gates");
            Assert.That(probe.DoorSounds, Is.EqualTo(4));
            Assert.That(NativeDoorDependencies.All(value => NativeDoor(target, value.Door).RuntimeNonBlocking), Is.True);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorOwnRecordCompletionCancelsFreshBeforeSoundAndDoesNotUseOwnSwitch()
        {
            yield return BootAndEnter();
            foreach (bool dependencyOpen in new[] { false, true })
                foreach (bool completed in new[] { false, true })
                {
                    Pal3.Instance.Execute(new Command.Extensions.ResetGameStateCommand());
                    if (dependencyOpen)
                        Pal3.Instance.Execute(new Command.Extensions.SceneSaveGlobalObjectSwitchStateCommand("m19", "6m", 2, 1));
                    var states = Get<SceneStateManager>();
                    states.SetNativeDoorState(new ScnSceneInfo { CityName = "m19", SceneName = "2" }, 9,
                        -123, 0, 17, completed, false);
                    Assert.That(states.TryGetSceneObjectStateOverride("m19", "2", 9, out var saved), Is.True);
                    saved.SwitchState = completed ? (byte)0 : (byte)1;
                    using var probe = new NativeDoorProbe();
                    GameScene scene = NativeDoorLoad();
                    DoorObject door = NativeDoor(scene, 9);
                    Assert.That(door.NativeDoorInteractionCount, Is.EqualTo(-123));
                    Assert.That(door.ScriptMovementSpecialState, Is.EqualTo(17));
                    Assert.That(door.NativeDoorCompleted, Is.EqualTo(completed));
                    Assert.That(door.RuntimeNonBlocking, Is.EqualTo(completed),
                        "Completed CVD OnLoad forces cango1 even if the actual record stored cango0.");
                    Assert.That(door.ObjectInfo.SwitchState, Is.EqualTo(completed ? 0 : 1));
                    Assert.That(door.HasNativeDoorAction, Is.EqualTo(dependencyOpen && !completed));
                    Assert.That(probe.DoorSounds, Is.Zero);
                    Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
                    if (completed)
                    {
                        yield return null;
                        yield return null;
                        Assert.That(probe.DoorSounds, Is.Zero);
                        Assert.That(door.HasNativeDoorAction, Is.False);
                        Assert.That(door.GetCvdModelRenderer().GetCurrentAnimationTime(),
                            Is.EqualTo(door.GetCvdModelRenderer().GetDefaultAnimationDuration() * .99f).Within(.001f));
                    }
                    else if (dependencyOpen)
                    {
                        yield return Wait(() => probe.DoorSounds == 1, "unfinished record keeps its fresh action");
                        Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False);
                    }
                    else
                    {
                        yield return null;
                        Assert.That(probe.DoorSounds, Is.Zero);
                        Assert.That(door.RuntimeNonBlocking, Is.False, "Explicit completed0 with ownSwitch1 stays closed.");
                    }
                }
            Pal3.Instance.Execute(new Command.Extensions.ResetGameStateCommand());
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorScript87UsesStatePollFramesAndKeepsSynchronousGroupCommands()
        {
            yield return BootAndEnter();
            foreach (bool group in new[] { false, true })
            {
                GameScene scene = NativeDoorLoad();
                DoorObject door = NativeDoor(scene, 12);
                byte ownSwitch = door.ObjectInfo.SwitchState;
                bool cango = door.RuntimeNonBlocking;
                using var probe = new NativeDoorProbe();
                using var script = new NativeDoorScriptScope(12, group);
                yield return Wait(() => probe.MarkerFrames.ContainsKey(20), "87 native poll continuation");
                Assert.That(probe.MarkerFrames[20] - probe.OpenFrame, Is.EqualTo(2),
                    "U0 starts87, U1 removes the native state query, U2 resumes decoding.");
                if (group)
                    Assert.That(probe.MarkerFrames[10], Is.EqualTo(probe.OpenFrame),
                        "87 does not interrupt the synchronous group containing187 and its marker.");
                Assert.That(door.ScriptMovementSpecialState, Is.EqualTo(2));
                Assert.That(door.NativeDoorCompleted, Is.False);
                Assert.That(door.RuntimeNonBlocking, Is.EqualTo(cango));
                Assert.That(door.ObjectInfo.SwitchState, Is.EqualTo(ownSwitch));
                Assert.That(door.HasNativeDoorAction, Is.False);
                Assert.That(probe.DoorSounds, Is.EqualTo(1));
                if (group)
                    Assert.That(door.NativeAnimationTime, Is.Zero, "187 in the same group resets only the model clock.");
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoor187PreservesPendingAndRunningActionsAndDoorControlIsLastWriter()
        {
            yield return BootAndEnter();
            GameScene scene = NativeDoorLoad();
            DoorObject first = NativeDoor(scene, 12);
            DoorObject second = NativeDoor(scene, 13);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(12));
            Pal3.Instance.Execute(new SceneCloseDoorCommand(12));
            Assert.That(first.HasNativeDoorAction, Is.True, "187 before the first poll does not cancel a pending action.");
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(13));
            yield return Wait(() => first.NativeAnimationTime > 0 && second.NativeAnimationTime > 0, "two active door models");
            Pal3.Instance.Execute(new SceneCloseDoorCommand(13));
            Assert.That(second.HasNativeDoorAction, Is.True);
            Assert.That(second.NativeAnimationTime, Is.Zero);
            yield return Wait(() => first.NativeDoorCompleted, "first door finishes while the second model is paused");
            Assert.That(second.NativeDoorCompleted, Is.False);
            Assert.That(second.HasNativeDoorAction, Is.True);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True,
                "Native door control is a shared last-writer channel, not a per-door reference count.");
            Pal3.Instance.Execute(new SceneOpenDoorCommand(13));
            yield return Wait(() => second.NativeDoorCompleted, "87 restarts the model without replacing its action");
            Assert.That(second.RuntimeNonBlocking, Is.True);
            Assert.That(second.ScriptMovementSpecialState, Is.EqualTo(2));
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorHiddenActionPollsButItsModelClockWaitsForVisibility()
        {
            yield return BootAndEnter();
            GameScene scene = NativeDoorLoad();
            DoorObject door = NativeDoor(scene, 12);
            using var probe = new NativeDoorProbe();
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(12));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(12, 0));
            yield return Wait(() => probe.DoorSounds == 1, "hidden action still executes its sound and control steps");
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False);
            yield return new WaitForSecondsRealtime(.3f);
            Assert.That(door.NativeAnimationTime, Is.Zero);
            Assert.That(door.HasNativeDoorAction, Is.True);
            Assert.That(door.NativeDoorCompleted, Is.False);
            Pal3.Instance.Execute(new SceneOpenDoorCommand(12));
            Assert.That(probe.DoorSounds, Is.EqualTo(2), "Hidden87 still starts the native model and sound.");
            Pal3.Instance.Execute(new SceneCloseDoorCommand(12));
            Assert.That(door.HasNativeDoorAction, Is.True);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(12, 1));
            Assert.That(door.NativeAnimationTime, Is.Zero);
            // The existing action has already initialized, so187 remains a
            // model pause until a later87 explicitly starts it again.
            yield return null;
            Assert.That(door.NativeDoorCompleted, Is.False);
            Pal3.Instance.Execute(new SceneOpenDoorCommand(12));
            yield return Wait(() => door.NativeDoorCompleted, "visible model resumes and the original action completes");
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorPolFlipsActiveAtEnqueueAndSavesWithoutChangingSwitchOrOwners()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            GameScene scene = ObjectMovementLoad("m10", "1");
            DoorObject door = NativeDoor(scene, 1);
            Assert.That(door.ModelType, Is.EqualTo(SceneObjectModelType.PolModel));
            int[][] owners = NativeDoorOwners(scene);
            uint scriptActivated = door.ObjectInfo.ScriptActivated;
            byte ownSwitch = door.ObjectInfo.SwitchState;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(1));
            Assert.That(door.IsActivated, Is.False, "Native POL active flips during enqueue, before its first action poll.");
            Assert.That(door.ObjectInfo.ScriptActivated, Is.EqualTo(scriptActivated), "The native active write is not opcode85.");
            Assert.That(door.ObjectInfo.SwitchState, Is.EqualTo(ownSwitch));
            yield return Wait(() => !door.HasNativeDoorAction, "hidden POL action executes its instant steps");
            Assert.That(door.NativeDoorCompleted, Is.False);
            NativeDoorAssertOwners(scene, owners);
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            var stored = ObjectMovementRead99().World.Single(row => row.City == "m10" && row.Scene == "1" && row.Id == 1).State;
            Assert.That(stored.IsActivated, Is.False);
            Assert.That(stored.InteractionAnimationCompleted, Is.False);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            door = NativeDoor(scene, 1);
            Assert.That(door.IsActivated, Is.False);
            Assert.That(door.ObjectInfo.SwitchState, Is.EqualTo(ownSwitch));
            Assert.That(door.NativeDoorCompleted, Is.False);
            NativeDoorAssertOwners(scene, owners);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorShaoyangWestGateBlocksPursuitUntilElementSwitchOpensIt()
        {
            yield return BootAndEnter();
            GameScene scene = ObjectMovementLoad("m04", "1");
            var map = scene.GetTilemap();
            var gate = NativeDoor(scene, 60);
            var mechanism = scene.GetSceneObject(67);
            Assert.That(mechanism.ObjectInfo.LinkedObjectId, Is.EqualTo(gate.ObjectInfo.Id));
            var player = scene.GetActorGameEntity(0);
            var gameplay = Get<PlayerGamePlayManager>();
            var start = new Vector2Int(66, 362);
            var end = new Vector2Int(58, 362);
            Vector3 inside = map.GetWorldPosition(start, 0);
            Vector3 outside = map.GetWorldPosition(end, 0);
            var route = new Queue<Vector3>();

            int Chase()
            {
                Pal3.Instance.Execute(new ActorActivateCommand(16, 1));
                var enemy = scene.GetActorGameEntity(16);
                player.Transform.Position = outside;
                enemy.Transform.Position = inside;
                Camera camera = Camera.main;
                camera.transform.position = inside + new Vector3(0, 15, 15);
                camera.transform.LookAt(inside);
                for (int i = 0; i < 30; i++)
                    Call(gameplay, "UpdateFieldMonsters", .05f);
                Assert.That(((IDictionary)Field(gameplay, "_pursuingMonsters")).Contains(16), Is.True);
                int x = map.GetTilePosition(enemy.Transform.Position, 0).x;
                Pal3.Instance.Execute(new ActorActivateCommand(16, 0));
                return x;
            }

            Assert.That(gate.IsActivated, Is.True);
            Assert.That(Chase(), Is.GreaterThan(61));
            Assert.That(map.HasClearSight(0, start, end, monster: true), Is.False);
            map.BuildMonsterRoute(0, inside, outside, route);
            Assert.That(route, Is.Empty);

            yield return NativeDoorRunPlayerInteraction(mechanism);
            Assert.That(gate.IsActivated, Is.False);
            Assert.That(map.HasClearSight(0, start, end, monster: true), Is.True);
            map.BuildMonsterRoute(0, inside, outside, route);
            Assert.That(route, Is.Not.Empty);
            Assert.That(Chase(), Is.LessThan(61));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorActualSingleMemberGroupRunsOnceWithoutTouchingUnrelatedDoors()
        {
            yield return BootAndEnter();
            GameScene scene = ObjectMovementLoad("m04", "1");
            DoorObject door = NativeDoor(scene, 56);
            Assert.That(door.ModelType, Is.EqualTo(SceneObjectModelType.PolModel));
            Assert.That(door.ObjectInfo.LinkedObjectGroupId, Is.EqualTo(1));
            Assert.That(scene.GetAllSceneObjects().Values.Where(value => value.ObjectInfo.LinkedObjectGroupId == 1)
                .Select(value => (int)value.ObjectInfo.Id), Is.EqualTo(new[] { 56 }),
                "The actual native group dispatch has precisely its self member in this SCN.");
            var others = new[] { 55, 58, 59, 60 }.Select(id => NativeDoor(scene, id)).ToArray();
            var initialOthers = others.Select(value => value.IsActivated).ToArray();
            Assert.That(others.All(value => value.ObjectInfo.LinkedObjectGroupId == 0), Is.True);
            bool active = door.IsActivated;
            byte ownSwitch = door.ObjectInfo.SwitchState;
            uint activatedByScript = door.ObjectInfo.ScriptActivated;
            int[][] owners = NativeDoorOwners(scene);
            yield return NativeDoorRunPlayerInteraction(door);
            Assert.That(door.IsActivated, Is.EqualTo(active),
                "The native group self call retains touch1; only later member dispatch rewrites touch2.");
            Assert.That(door.HasNativeDoorAction, Is.False);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(56));
            Assert.That(door.IsActivated, Is.EqualTo(!active), "The self dispatch flips POL active exactly once.");
            Assert.That(door.ObjectInfo.SwitchState, Is.EqualTo(ownSwitch));
            Assert.That(door.ObjectInfo.ScriptActivated, Is.EqualTo(activatedByScript));
            Assert.That(others.All(value => !value.HasNativeDoorAction), Is.True);
            yield return Wait(() => !door.HasNativeDoorAction, "single-member group instant POL action finishes");
            Assert.That(others.Select(value => value.IsActivated), Is.EqualTo(initialOthers));
            Assert.That(door.NativeDoorCompleted, Is.False);
            NativeDoorAssertOwners(scene, owners);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorSceneAndResetCleanupCannotPublishOldActionCompletion()
        {
            yield return BootAndEnter();
            GameScene scene = NativeDoorLoad();
            DoorObject old = NativeDoor(scene, 12);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(12));
            yield return Wait(() => old.NativeAnimationTime > 0, "door acquires control before scene replacement");
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False);
            NativeDoorLoad("6m");
            Assert.That(old.HasNativeDoorAction, Is.False);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            yield return new WaitForSecondsRealtime(.7f);
            Assert.That(old.NativeDoorCompleted, Is.False);
            scene = NativeDoorLoad();
            DoorObject reset = NativeDoor(scene, 13);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(13));
            yield return Wait(() => reset.NativeAnimationTime > 0, "door acquires control before reset");
            Pal3.Instance.Execute(new Command.Extensions.ResetGameStateCommand());
            Assert.That(reset.HasNativeDoorAction, Is.False);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            scene = NativeDoorLoad();
            yield return new WaitForSecondsRealtime(.7f);
            Assert.That(NativeDoor(scene, 13).NativeDoorCompleted, Is.False);
            Assert.That(NativeDoor(scene, 13).RuntimeNonBlocking, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorNonzeroStateClearsOldChainBeforeItsSubstateGuard()
        {
            yield return BootAndEnter();
            foreach (byte subState in new byte[] { 0, 2 })
            {
                GameScene scene = NativeDoorLoad();
                DoorObject door = NativeDoor(scene, 12);
                using var probe = new NativeDoorProbe();
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(12));
                yield return Wait(() => door.NativeAnimationTime > 0, "initial door action owns control");
                int sounds = probe.DoorSounds;
                byte times = door.ObjectInfo.Times;
                // Controlled raw-state injection exercises both legal native
                // branches; this does not claim the story writes154 here.
                door.RestoreNativeDoorState(new SceneObjectStateOverride
                {
                    DoorInteractionCount = int.MinValue + 3,
                    DoorInteractionState = 9,
                    DoorSubState = subState,
                    InteractionAnimationCompleted = false,
                    DoorNonBlocking = false,
                });
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(12));
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False,
                    "Clearing/replacing the old chain must not briefly release native control.");
                if (subState == 0)
                {
                    Assert.That(door.HasNativeDoorAction, Is.False, "The guard rejects only after the old chain is cleared.");
                    yield return Wait(() => door.NativeAnimationIsOver, "cleared chain's model can finish without its callbacks");
                    Assert.That(door.NativeDoorCompleted, Is.False);
                    Assert.That(door.NativeDoorInteractionState, Is.EqualTo(9));
                }
                else
                {
                    Assert.That(door.HasNativeDoorAction, Is.True);
                    yield return Wait(() => door.NativeDoorCompleted, "state2 accepts its animation-only action");
                    Assert.That(door.NativeDoorInteractionState, Is.Zero);
                    Assert.That(door.ScriptMovementSpecialState, Is.EqualTo(2));
                }
                Assert.That(door.NativeDoorInteractionCount, Is.EqualTo(int.MinValue + 3));
                Assert.That(door.RuntimeNonBlocking, Is.False);
                Assert.That(door.ObjectInfo.Times, Is.EqualTo(times));
                Assert.That(probe.DoorSounds, Is.EqualTo(sounds));
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False,
                    "The animation-only branch has no enable callback; scene cleanup owns recovery.");
                NativeDoorLoad("6m");
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorScript124ContinuesInTheSamePollWithoutAVisualCompletionWait()
        {
            yield return BootAndEnter();
            GameScene scene = NativeDoorLoad();
            DoorObject door = NativeDoor(scene, 12);
            using var probe = new NativeDoorProbe();
            using var script = new NativeDoorScriptScope(12, group: false, operation: 124);
            yield return Wait(() => probe.MarkerFrames.ContainsKey(20), "actual SCE marker after124");
            Assert.That(probe.MarkerFrames[20], Is.EqualTo(probe.TouchFrame),
                "124 registers no native script waiter and does not block the decoder.");
            Assert.That(door.HasNativeDoorAction, Is.True);
            Assert.That(door.NativeDoorCompleted, Is.False);
            yield return Wait(() => door.NativeDoorCompleted, "the separate scene action completes later");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorInactive124AndLinkedSwitchTouchDoNotActivateOrWaitForTheDoor()
        {
            yield return BootAndEnter();
            foreach (bool linked in new[] { false, true })
            {
                // Each leg starts a new native record. Reloading after the
                // preceding successful opening correctly preserves completed1;
                // native touch2 does not clear that marker when restarting.
                Pal3.Instance.Execute(new Command.Extensions.ResetGameStateCommand());
                GameScene scene = NativeDoorLoad();
                DoorObject door = NativeDoor(scene, 12);
                Assert.That(door.IsActivated, Is.True);
                Assert.That(door.NativeDoorCompleted, Is.False, $"Fresh baseline for linked={linked}.");
                Assert.That(door.RuntimeNonBlocking, Is.False);
                Assert.That(door.HasNativeDoorAction, Is.False);
                Pal3.Instance.Execute(new SceneActivateObjectCommand(12, 0));
                uint scriptActivated = door.ObjectInfo.ScriptActivated;
                int[][] owners = NativeDoorOwners(scene);
                if (linked)
                {
                    SceneObject mechanism = scene.GetSceneObject(30);
                    Assert.That(mechanism.ObjectInfo.LinkedObjectId, Is.EqualTo(12));
                    yield return NativeDoorRunPlayerInteraction(mechanism);
                    Assert.That(mechanism.ObjectInfo.SwitchState, Is.EqualTo(1));
                }
                else
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(12));
                Assert.That(door.IsActivated, Is.False, "Native touch2 does not issue opcode85.");
                Assert.That(door.ObjectInfo.ScriptActivated, Is.EqualTo(scriptActivated));
                Assert.That(door.HasNativeDoorAction, Is.True);
                Assert.That(door.NativeDoorCompleted, Is.False);
                Assert.That(door.NativeAnimationTime, Is.Zero, "The hidden model cannot advance even while its action polls.");
                NativeDoorAssertOwners(scene, owners);
                yield return null;
                Assert.That(door.NativeAnimationTime, Is.Zero);
                Pal3.Instance.Execute(new SceneActivateObjectCommand(12, 1));
                yield return Wait(() => door.NativeDoorCompleted, "show resumes the same linked/script action");
                Assert.That(door.RuntimeNonBlocking, Is.True);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorGenericCvd87AndDoorOnly187KeepTheirDifferentTypeContracts()
        {
            yield return BootAndEnter();
            GameScene scene = NativeDoorLoad();
            // Actual type41 has no type26 reward/skill FSM. It isolates the
            // shared CVD87 contract without assuming a rare chest stays in2.
            const int objectId = 25;
            SceneObject chest = scene.GetSceneObject(objectId);
            Assert.That(chest, Is.Not.TypeOf<DoorObject>());
            Assert.That((int)chest.ObjectInfo.Type, Is.EqualTo(41));
            Assert.That(chest.ObjectInfo.Name, Is.EqualTo("WZ01.CVD").IgnoreCase);
            Assert.That(chest.UsesNativeChest, Is.True);
            Assert.That(chest.ModelType, Is.EqualTo(SceneObjectModelType.CvdModel));
            if (!chest.IsActivated)
                Pal3.Instance.Execute(new SceneActivateObjectCommand(objectId, 1));
            Assert.That(chest.GetCvdModelRenderer().GetDefaultAnimationDuration(), Is.GreaterThan(.05f));
            byte ownSwitch = chest.ObjectInfo.SwitchState;
            byte cango = chest.ObjectInfo.IsNonBlocking;
            Pal3.Instance.Execute(new SceneOpenDoorCommand(objectId));
            FieldInfo playbackField = typeof(SceneObject).GetField("_nativeChestModel", Members);
            Assert.That(playbackField, Is.Not.Null);
            var playback = (NativeCvdPlaybackState)playbackField.GetValue(chest);
            Assert.That(playback, Is.Not.Null);
            Assert.That(playback.TimeScale, Is.EqualTo(2f));
            Assert.That(chest.ScriptMovementSpecialState, Is.EqualTo(2), "87 has no native Door type guard.");
            yield return Wait(() => playback.RootTime > .05d, "real non-Door CVD owner advances after87");
            double before = playback.RootTime;
            Assert.That(chest.GetCvdModelRenderer().GetCurrentAnimationTime(), Is.EqualTo((float)before).Within(.001f));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(objectId, 0));
            yield return null;
            Assert.That(playback.RootTime, Is.EqualTo(before));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(objectId, 1));
            Assert.That(playbackField.GetValue(chest), Is.SameAs(playback));
            Assert.That(chest.GetCvdModelRenderer().GetCurrentAnimationTime(), Is.EqualTo((float)before).Within(.001f),
                "The rebuilt renderer immediately receives the retained controlled pose.");
            Pal3.Instance.Execute(new SceneCloseDoorCommand(objectId));
            Assert.That(playback.RootTime, Is.EqualTo(before), "187 rejects the same CVD because it is not type14.");
            Assert.That(playback.TimeScale, Is.EqualTo(2f));
            Assert.That(chest.ScriptMovementSpecialState, Is.EqualTo(2));
            Assert.That(chest.ObjectInfo.SwitchState, Is.EqualTo(ownSwitch));
            Assert.That(chest.ObjectInfo.IsNonBlocking, Is.EqualTo(cango));
            yield return null;
            Assert.That(playback.RootTime, Is.GreaterThanOrEqualTo(before));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorMid87ActualSlotRestoresMetadataWithoutSavingAnAnimationClock()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            using var probe = new NativeDoorProbe();
            GameScene scene = NativeDoorLoad();
            DoorObject door = NativeDoor(scene, 12);
            Pal3.Instance.Execute(new SceneOpenDoorCommand(12));
            yield return Wait(() => door.NativeAnimationTime > .05f, "87 model progresses before manual save");
            Assert.That(door.NativeAnimationTime, Is.LessThan(door.GetCvdModelRenderer().GetDefaultAnimationDuration()));
            Assert.That(door.HasNativeDoorAction, Is.False);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            float paused = door.NativeAnimationTime;
            yield return new WaitForSecondsRealtime(.2f);
            Assert.That(door.NativeAnimationTime, Is.EqualTo(paused));
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            var saved = ObjectMovementRead99().World.Single(row => row.City == "m19" && row.Scene == "2" && row.Id == 12).State;
            Assert.That(saved.DoorSubState, Is.EqualTo(2));
            Assert.That(saved.InteractionAnimationCompleted, Is.False);
            Assert.That(saved.DoorNonBlocking, Is.False);
            int sounds = probe.DoorSounds;
            yield return ObjectMovementRestore99();
            door = NativeDoor(Get<SceneManager>().GetCurrentScene(), 12);
            Assert.That(door.ScriptMovementSpecialState, Is.EqualTo(2));
            Assert.That(door.NativeAnimationTime, Is.Zero);
            Assert.That(door.NativeDoorCompleted, Is.False);
            Assert.That(door.RuntimeNonBlocking, Is.False);
            yield return null;
            yield return null;
            Assert.That(door.NativeAnimationTime, Is.Zero);
            Assert.That(probe.DoorSounds, Is.EqualTo(sounds), "The native record has no87 replay or saved model clock.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorLegacySwitchOnlySlotKeepsItsExistingOpenAppearance()
        {
            yield return BootAndEnter();
            using var waterProcess = new NativeWaterProcessScope();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            NativeDoorLoad();
            var saves = Get<SaveManager>();
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            StripType17MetadataForLegacyFixture(snapshot);
            ProjectPreArchiveAndWaterLegacyFixture(snapshot);
            snapshot.KeepSceneEntryObjectChanges = null;
            snapshot.NativeThreePhaseCycle = null;
            var old = snapshot.World.Single(row => row.City == "m19" && row.Scene == "2" && row.Id == 9);
            old.State = new SceneObjectStateOverride { SwitchState = 1 };
            Assert.That(((SaveSlotStore)Field(saves, "_slots")).Write(99, snapshot,
                value => (bool)Call(saves, "ValidateSnapshot", value)), Is.True);
            yield return ObjectMovementRestore99();
            DoorObject door = NativeDoor(Get<SceneManager>().GetCurrentScene(), 9);
            Assert.That(door.RuntimeNonBlocking, Is.True);
            Assert.That(door.ObjectInfo.SwitchState, Is.EqualTo(1));
            Assert.That(door.HasNativeDoorAction, Is.False);
            Assert.That(door.GetCvdModelRenderer().GetCurrentAnimationTime(),
                Is.EqualTo(door.GetCvdModelRenderer().GetDefaultAnimationDuration()).Within(.001f),
                "Only the fields-null old-v2 compatibility path uses its previous full-end switch appearance.");
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            var rewritten = ObjectMovementRead99();
            Assert.That(rewritten.KeepSceneEntryObjectChanges, Is.False);
            Assert.That(rewritten.World.Single(row => row.City == "m19" && row.Scene == "2" && row.Id == 9)
                .State.DoorInteractionState, Is.Null, "A legacy door is not silently reinterpreted as a native record.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeDoorOriginalRecordRestoresIndependentFieldsBeforeAnyFreshCallbacks()
        {
            yield return BootAndEnter();
            GameScene scene = NativeDoorLoad();
            ScnObjectInfo authored = ObjectMovementAuthored(scene, 9);
            var bytes = new byte[0x28C];
            bytes[0] = authored.Id;
            bytes[1] = 1;
            bytes[2] = authored.Times;
            bytes[3] = 0;
            bytes[0x25] = 0;
            bytes[0x48] = (byte)authored.Type;
            bytes[0x4A] = authored.LayerIndex;
            void Single(int offset, float value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), BitConverter.SingleToInt32Bits(value));
            Single(0x28, authored.GameBoxPosition.X);
            Single(0x2C, authored.GameBoxPosition.Y);
            Single(0x30, authored.GameBoxPosition.Z);
            Single(0x34, authored.GameBoxYRotation);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x25C), int.MinValue + 7);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x260), -9);
            bytes[0x264] = 1;
            bytes[0x284] = 29;
            var reader = (NativeDoorOriginalReader)typeof(OriginalSaveImporter).GetMethod("ReadObject",
                BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(NativeDoorOriginalReader));
            var record = reader(bytes, authored, scene.GetSceneInfo(), Get<Data.GameResourceProvider>(), 0);
            Assert.That(record.ScriptMoved, Is.EqualTo(0u));
            Get<SceneStateManager>().RestoreOverrides(new[]
            {
                new SavedSceneObject { City = "m19", Scene = "2", Id = 9, State = record },
                new SavedSceneObject { City = "m19", Scene = "6m", Id = 2, State = new SceneObjectStateOverride { SwitchState = 1 } },
            });
            using var probe = new NativeDoorProbe();
            scene = NativeDoorLoad();
            DoorObject door = NativeDoor(scene, 9);
            Assert.That(door.NativeDoorInteractionCount, Is.EqualTo(int.MinValue + 7));
            Assert.That(door.NativeDoorInteractionState, Is.EqualTo(-9));
            Assert.That(door.ScriptMovementSpecialState, Is.EqualTo(29));
            Assert.That(door.NativeDoorCompleted, Is.True);
            Assert.That(door.RuntimeNonBlocking, Is.True);
            Assert.That(door.ObjectInfo.SwitchState, Is.Zero);
            Assert.That(door.HasNativeDoorAction, Is.False);
            yield return null;
            yield return null;
            Assert.That(probe.DoorSounds, Is.Zero);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            Assert.That(door.GetCvdModelRenderer().GetCurrentAnimationTime(),
                Is.EqualTo(door.GetCvdModelRenderer().GetDefaultAnimationDuration() * .99f).Within(.001f));
        }
    }
}
#endif
