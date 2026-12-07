// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.Serialization;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using State;

    public sealed class NativeDoorRoadSaveValidationRegressionTests
    {
        private static bool ValidateObjectState(ScnFile scene, ScnObjectInfo info, SceneObjectStateOverride state)
        {
            var manager = (SaveManager)FormatterServices.GetUninitializedObject(typeof(SaveManager));
            MethodInfo validate = typeof(SaveManager).GetMethod("ValidateObjectState",
                BindingFlags.NonPublic | BindingFlags.Instance);
            return (bool)validate.Invoke(manager, new object[] { scene, info, state });
        }

#if PAL3
        [Test]
        public void Pal3PreservesExistingObjectValidationAndDoesNotExposePal3aDoorRoadWriters()
        {
            Assert.That(typeof(SceneStateManager).GetMethod("SetNativeDoorState",
                BindingFlags.NonPublic | BindingFlags.Instance), Is.Null);
            Assert.That(typeof(SceneStateManager).GetMethod("SetNativeRoadState",
                BindingFlags.NonPublic | BindingFlags.Instance), Is.Null);

            var scene = new ScnFile(new ScnSceneInfo { CityName = "q01", SceneName = "q01p" },
                Array.Empty<ScnNpcInfo>(), Array.Empty<ScnObjectInfo>());
            var cvdStatic = new ScnObjectInfo
            {
                Id = 1,
                Type = SceneObjectType.StaticOrAnimated,
                Name = "_a.cvd",
                Parameters = new[] { 0, 1, 0, 0, 0, 0 },
            };
            var polStatic = new ScnObjectInfo
            {
                Id = 2,
                Type = SceneObjectType.StaticOrAnimated,
                Name = "_a.pol",
                Parameters = new[] { 0, 1, 0, 0, 0, 0 },
            };
            var pushable = new ScnObjectInfo
            {
                Id = 3,
                Type = SceneObjectType.Pushable,
                Name = "_b.pol",
                Parameters = new[] { 2, 0, 0, 0, 0, 0 },
            };

            Assert.That(ValidateObjectState(scene, cvdStatic,
                new SceneObjectStateOverride { StoryAnimationStarted = true }), Is.True);
            Assert.That(ValidateObjectState(scene, polStatic,
                new SceneObjectStateOverride { StoryAnimationStarted = true }), Is.False);
            Assert.That(ValidateObjectState(scene, pushable,
                new SceneObjectStateOverride { BidirectionalPushableObjectState = -1 }), Is.True);
            Assert.That(ValidateObjectState(scene, pushable,
                new SceneObjectStateOverride { BidirectionalPushableObjectState = 2 }), Is.False);
        }
#elif PAL3A
        private static ScnFile EmptyScene(string city, string room) =>
            new(new ScnSceneInfo { CityName = city, SceneName = room },
                Array.Empty<ScnNpcInfo>(), Array.Empty<ScnObjectInfo>());

        private static ScnObjectInfo StatefulDoor(string name = "_B.CVD", bool stateful = true) => new()
        {
            Id = 9,
            Type = SceneObjectType.Door,
            Name = name,
            InitActive = 1,
            Times = 255,
            Parameters = new[] { 0, stateful ? 1 : 0, stateful ? 1 : 0, 0, 0, 0 },
            GameBoxPosition = new GameBoxVector3(1f, 2f, 3f),
        };

        private static ScnObjectInfo NativeRoad(string name = "_a.pol") => new()
        {
            Id = 4,
            Type = SceneObjectType.RoadElevatorOrBlocker,
            Name = name,
            InitActive = 1,
            Times = 255,
            IsNonBlocking = 1,
            Parameters = new[] { 20, 0, 50, 0, 1, 1 },
            GameBoxPosition = new GameBoxVector3(1f, 2f, 3f),
        };

        private static string CreateTempSlotRoot(string prefix) =>
            Path.Combine(Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS") ?? Path.GetTempPath(),
                prefix + "-" + Guid.NewGuid().ToString("N"));

        [TestCase("_B.CVD", true, true)]
        [TestCase("_B.CVD", false, false)]
        [TestCase("_a.pol", false, true)]
        public void ProducedNativeDoorStatePassesValidationAndRoundTripsThroughActualSaveSlotStore(
            string modelName, bool completed, bool nonBlocking)
        {
            string root = CreateTempSlotRoot("g07-door-slot");
            try
            {
                var sceneInfo = new ScnSceneInfo { CityName = "m19", SceneName = "2" };
                ScnFile scene = EmptyScene("m19", "2");
                ScnObjectInfo doorInfo = StatefulDoor(modelName, stateful: true);

                using var states = new SceneStateManager();
                states.SetNativeDoorState(sceneInfo, doorInfo.Id, count: 3, state: 2,
                    subState: 1, completed: completed, nonBlocking: nonBlocking);
                Assert.That(states.TryGetSceneObjectStateOverride("m19", "2", doorInfo.Id, out var produced), Is.True);
                Assert.That(ValidateObjectState(scene, doorInfo, produced), Is.True);

                var snapshot = new GameSaveSnapshot
                {
                    City = "m19",
                    Scene = "2",
                    World = new List<SavedSceneObject>
                    {
                        new() { City = "m19", Scene = "2", Id = doorInfo.Id, State = produced.Copy() },
                    },
                };

                bool ValidateSnapshot(GameSaveSnapshot save) =>
                    save.Version == GameSaveSnapshot.CurrentVersion &&
                    save.Game == GameSaveSnapshot.CurrentGame &&
                    save.World.Count == 1 &&
                    ValidateObjectState(scene, doorInfo, save.World[0].State);

                var store = new SaveSlotStore(root);
                Assert.That(store.Write(1, snapshot, ValidateSnapshot), Is.True);
                SceneObjectStateOverride loaded = store.Read(1, ValidateSnapshot).Snapshot.World[0].State;
                Assert.That(loaded.DoorInteractionCount, Is.EqualTo(3));
                Assert.That(loaded.DoorInteractionState, Is.EqualTo(2));
                Assert.That(loaded.DoorSubState, Is.EqualTo(1));
                Assert.That(loaded.InteractionAnimationCompleted, Is.EqualTo(completed));
                Assert.That(loaded.DoorNonBlocking, Is.EqualTo(nonBlocking));
                Assert.That(loaded.ScriptMovementRecordEligible, Is.True);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        [TestCase("_a.pol", false, true, 1)]
        [TestCase("_a.cvd", true, false, -1)]
        [TestCase("_a.cvd", false, true, int.MinValue)]
        public void ProducedNativeRoadStatePassesValidationAndRoundTripsThroughActualSaveSlotStore(
            string modelName, bool completed, bool nonBlocking, int count)
        {
            string root = CreateTempSlotRoot("g07-road-slot");
            try
            {
                var sceneInfo = new ScnSceneInfo { CityName = "m18", SceneName = "1" };
                ScnFile scene = EmptyScene("m18", "1");
                ScnObjectInfo roadInfo = NativeRoad(modelName);
                var movedPos = new GameBoxVector3(10f, 42.5f, -15f);

                using var states = new SceneStateManager();
                states.SetNativeRoadState(sceneInfo, roadInfo.Id, count: count, state: 1,
                    subState: 2, completed: completed, nonBlocking: nonBlocking, currentInfoPosition: movedPos);
                Assert.That(states.TryGetSceneObjectStateOverride("m18", "1", roadInfo.Id, out var produced), Is.True);
                Assert.That(produced.HasCompleteNativeRoadState, Is.True);
                Assert.That(ValidateObjectState(scene, roadInfo, produced), Is.True);

                var snapshot = new GameSaveSnapshot
                {
                    City = "m18",
                    Scene = "1",
                    World = new List<SavedSceneObject>
                    {
                        new() { City = "m18", Scene = "1", Id = roadInfo.Id, State = produced.Copy() },
                    },
                };

                bool ValidateSnapshot(GameSaveSnapshot save) =>
                    save.Version == GameSaveSnapshot.CurrentVersion &&
                    save.Game == GameSaveSnapshot.CurrentGame &&
                    save.World.Count == 1 &&
                    ValidateObjectState(scene, roadInfo, save.World[0].State);

                var store = new SaveSlotStore(root);
                Assert.That(store.Write(1, snapshot, ValidateSnapshot), Is.True);
                SceneObjectStateOverride loaded = store.Read(1, ValidateSnapshot).Snapshot.World[0].State;
                Assert.That(loaded.HasCompleteNativeRoadState, Is.True);
                Assert.That(loaded.RoadMechanismInteractionCount, Is.EqualTo(count));
                Assert.That(loaded.RoadInteractionState, Is.EqualTo(1));
                Assert.That(loaded.ScriptMovementSpecialState, Is.EqualTo(2));
                Assert.That(loaded.InteractionAnimationCompleted, Is.EqualTo(completed));
                Assert.That(loaded.RoadNonBlocking, Is.EqualTo(nonBlocking));
                Assert.That(loaded.GameBoxPosition, Is.EqualTo(movedPos));
                Assert.That(loaded.ScriptMovementRecordEligible, Is.True);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        [TestCase("RoadMechanismInteractionCount")]
        [TestCase("RoadInteractionState")]
        [TestCase("RoadNonBlocking")]
        [TestCase("InteractionAnimationCompleted")]
        [TestCase("ScriptMovementSpecialState")]
        public void PartialNativeRoadRecordsAreRejectedByValidatorAndPreserveExistingSlotAtomically(string missingField)
        {
            string root = CreateTempSlotRoot("g07-partial-road-slot");
            try
            {
                var sceneInfo = new ScnSceneInfo { CityName = "m18", SceneName = "1" };
                ScnFile scene = EmptyScene("m18", "1");
                ScnObjectInfo roadInfo = NativeRoad("_a.cvd");

                using var states = new SceneStateManager();
                states.SetNativeRoadState(sceneInfo, roadInfo.Id, count: 5, state: 0,
                    subState: 1, completed: false, nonBlocking: true,
                    currentInfoPosition: new GameBoxVector3(1f, 2f, 3f));
                Assert.That(states.TryGetSceneObjectStateOverride("m18", "1", roadInfo.Id, out var valid), Is.True);

                bool ValidateSnapshot(GameSaveSnapshot save) =>
                    save.Version == GameSaveSnapshot.CurrentVersion &&
                    save.Game == GameSaveSnapshot.CurrentGame &&
                    save.World.Count == 1 &&
                    ValidateObjectState(scene, roadInfo, save.World[0].State);

                var validSnapshot = new GameSaveSnapshot
                {
                    City = "m18",
                    Scene = "1",
                    World = new List<SavedSceneObject>
                    {
                        new() { City = "m18", Scene = "1", Id = roadInfo.Id, State = valid.Copy() },
                    },
                };

                var store = new SaveSlotStore(root);
                Assert.That(store.Write(1, validSnapshot, ValidateSnapshot), Is.True);

                JObject json = JObject.FromObject(valid);
                json.Remove(missingField);
                var partial = json.ToObject<SceneObjectStateOverride>();
                Assert.That(partial.HasNativeRoadState, Is.True);
                Assert.That(partial.HasCompleteNativeRoadState, Is.False);
                Assert.That(ValidateObjectState(scene, roadInfo, partial), Is.False);

                var invalidSnapshot = new GameSaveSnapshot
                {
                    City = "m18",
                    Scene = "1",
                    World = new List<SavedSceneObject>
                    {
                        new() { City = "m18", Scene = "1", Id = roadInfo.Id, State = partial },
                    },
                };

                Assert.Throws<InvalidDataException>(() => store.Write(1, invalidSnapshot, ValidateSnapshot));
                SceneObjectStateOverride preserved = store.Read(1, ValidateSnapshot).Snapshot.World[0].State;
                Assert.That(preserved.HasCompleteNativeRoadState, Is.True);
                Assert.That(preserved.RoadMechanismInteractionCount, Is.EqualTo(5));
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        [Test]
        public void InvalidDoorRoadSwitchAndSpecialStateBoundariesAreRejectedWhilePreservingValidContracts()
        {
            ScnFile scene = EmptyScene("m18", "1");
            var sceneInfo = new ScnSceneInfo { CityName = "m18", SceneName = "1" };

            using var states = new SceneStateManager();
            states.SetNativeRoadState(sceneInfo, 4, 1, 0, 1, completed: true, nonBlocking: true,
                currentInfoPosition: new GameBoxVector3(1f, 2f, 3f));
            Assert.That(states.TryGetSceneObjectStateOverride("m18", "1", 4, out var completedRoad), Is.True);

            Assert.That(ValidateObjectState(scene, NativeRoad("_a.pol"), completedRoad), Is.False,
                "POL road must reject InteractionAnimationCompleted == true.");
            Assert.That(ValidateObjectState(scene, NativeRoad("_a.cvd"), completedRoad), Is.True);

            SceneObjectStateOverride ineligibleRoad = completedRoad.Copy();
            ineligibleRoad.ScriptMovementRecordEligible = false;
            Assert.That(ValidateObjectState(scene, NativeRoad("_a.cvd"), ineligibleRoad), Is.False);

            Assert.That(ValidateObjectState(scene, NativeRoad("_a.cvd"),
                new SceneObjectStateOverride { InteractionAnimationCompleted = false }), Is.False);
            Assert.That(ValidateObjectState(scene, NativeRoad("_a.cvd"),
                new SceneObjectStateOverride { ScriptMovementSpecialState = 0 }), Is.False);
            Assert.That(ValidateObjectState(scene, NativeRoad("_a.cvd"),
                new SceneObjectStateOverride { RoadMechanismInteractionCount = -1 }), Is.False);
            Assert.That(ValidateObjectState(scene, NativeRoad("_a.cvd"),
                new SceneObjectStateOverride { RoadMechanismInteractionCount = 3 }), Is.True);

            states.SetNativeDoorState(sceneInfo, 9, 2, 0, 1, completed: true, nonBlocking: true);
            Assert.That(states.TryGetSceneObjectStateOverride("m18", "1", 9, out var producedDoor), Is.True);
            Assert.That(ValidateObjectState(scene, StatefulDoor("_B.CVD", stateful: true), producedDoor), Is.True);
            Assert.That(ValidateObjectState(scene, StatefulDoor("_B.CVD", stateful: false), producedDoor), Is.False);
            Assert.That(ValidateObjectState(scene, NativeRoad("_a.cvd"), producedDoor), Is.False);

            var toggleCvd = new ScnObjectInfo { Id = 12, Type = SceneObjectType.ToggleSwitch, Name = "sw.cvd" };
            var togglePol = new ScnObjectInfo { Id = 13, Type = SceneObjectType.ToggleSwitch, Name = "sw.pol" };
            Assert.That(ValidateObjectState(scene, toggleCvd,
                new SceneObjectStateOverride { InteractionAnimationCompleted = true }), Is.True);
            Assert.That(ValidateObjectState(scene, togglePol,
                new SceneObjectStateOverride { InteractionAnimationCompleted = true }), Is.False);
            Assert.That(ValidateObjectState(scene, toggleCvd, producedDoor), Is.False);
            Assert.That(ValidateObjectState(scene, toggleCvd, completedRoad), Is.False);

            var platform = new ScnObjectInfo { Id = 14, Type = SceneObjectType.LiftingPlatform, Name = "plat.pol" };
            Assert.That(ValidateObjectState(scene, platform,
                new SceneObjectStateOverride { ScriptMovementSpecialState = 3 }), Is.True);
            Assert.That(ValidateObjectState(scene, platform,
                new SceneObjectStateOverride { ScriptMovementSpecialState = 4 }), Is.False);

            var bridgeScene = new ScnFile(new ScnSceneInfo { CityName = "m18", SceneName = "1", Model = "1" },
                Array.Empty<ScnNpcInfo>(), Array.Empty<ScnObjectInfo>());
            var bridge = new ScnObjectInfo
            {
                Id = 15,
                Type = SceneObjectType.ThreePhaseBridge,
                Name = "br.pol",
                InitActive = 1,
                Times = 255,
                Parameters = new int[6],
                RawParameters = new float[6],
            };
            states.SetNativeThreePhaseState(bridgeScene.SceneInfo, 15, new NativeThreePhaseObjectRecord(), 1, bridge);
            Assert.That(states.TryGetSceneObjectStateOverride("m18", "1", 15, out var producedBridge), Is.True);
            var bridgeResources = (Data.GameResourceProvider)FormatterServices.GetUninitializedObject(typeof(Data.GameResourceProvider));
            typeof(Data.GameResourceProvider)
                .GetField("_gameResourceFileCache", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(bridgeResources, new Dictionary<Type, Dictionary<string, object>>
                {
                    [typeof(Core.DataReader.Nav.NavFile)] = new()
                    {
                        [FileConstants.GetNavFileVirtualPath("m18", "1").ToLower()] = new Core.DataReader.Nav.NavFile(
                            new[] { default(Core.DataReader.Nav.NavLayer) },
                            Array.Empty<Core.DataReader.Nav.NavMeshData>()),
                    },
                });
            var bridgeManager = (SaveManager)FormatterServices.GetUninitializedObject(typeof(SaveManager));
            typeof(SaveManager).GetField("_resources", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(bridgeManager, bridgeResources);
            MethodInfo validateBridge = typeof(SaveManager).GetMethod("ValidateObjectState",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That((bool)validateBridge.Invoke(bridgeManager, new object[] { bridgeScene, bridge, producedBridge }), Is.True);
            Assert.That(ValidateObjectState(scene, bridge,
                new SceneObjectStateOverride
                {
                    NativeThreePhaseRecord = new NativeThreePhaseObjectRecord(),
                    ScriptMovementSpecialState = 1,
                }), Is.False, "Incomplete native three-phase records must be rejected under G08 validation.");
        }

        [Test]
        [Category("LocalGameData")]
        public void RealPal3aAuthoredStatefulDoorAndPolCvdRoadsPassProducedStateValidationAndSlotRoundTrip()
        {
            CpkFileSystem files = OpenFiles();
            string root = CreateTempSlotRoot("g07-real-door-road-slot");
            try
            {
                (ScnFile Scene, ScnObjectInfo Info)? foundDoor = null;
                (ScnFile Scene, ScnObjectInfo Info)? foundPolRoad = null;
                (ScnFile Scene, ScnObjectInfo Info)? foundCvdRoad = null;

                foreach (string path in files.Search(".scn")
                    .Where(item => item.EndsWith(".scn", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
                {
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    ScnFile scn = new ScnFileReader().Read(reader, 936);
                    foreach (ScnObjectInfo info in scn.ObjectInfos)
                    {
                        if (!foundDoor.HasValue && info.Type == SceneObjectType.Door && info.GetParameterValue(1) != 0f)
                            foundDoor = (scn, info);
                        else if (!foundPolRoad.HasValue && info.Type == SceneObjectType.RoadElevatorOrBlocker &&
                            info.Name.EndsWith(".pol", StringComparison.OrdinalIgnoreCase))
                            foundPolRoad = (scn, info);
                        else if (!foundCvdRoad.HasValue && info.Type == SceneObjectType.RoadElevatorOrBlocker &&
                            info.Name.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase))
                            foundCvdRoad = (scn, info);
                    }

                    if (foundDoor.HasValue && foundPolRoad.HasValue && foundCvdRoad.HasValue)
                        break;
                }

                Assert.That(foundDoor.HasValue, Is.True, "Expected a real PAL3A stateful Door in SCN resources.");
                Assert.That(foundPolRoad.HasValue, Is.True, "Expected a real PAL3A .pol RoadElevatorOrBlocker in SCN resources.");
                Assert.That(foundCvdRoad.HasValue, Is.True, "Expected a real PAL3A .cvd RoadElevatorOrBlocker in SCN resources.");

                var door = foundDoor.Value;
                var polRoad = foundPolRoad.Value;
                var cvdRoad = foundCvdRoad.Value;

                using var states = new SceneStateManager();
                states.SetNativeDoorState(door.Scene.SceneInfo, door.Info.Id, 1, 0, 1, completed: true, nonBlocking: true);
                states.SetNativeRoadState(polRoad.Scene.SceneInfo, polRoad.Info.Id, 1, 0, 0, completed: false,
                    nonBlocking: true, currentInfoPosition: polRoad.Info.GameBoxPosition);
                states.SetNativeRoadState(cvdRoad.Scene.SceneInfo, cvdRoad.Info.Id, 2, 0, 1, completed: true,
                    nonBlocking: false, currentInfoPosition: cvdRoad.Info.GameBoxPosition);

                Assert.That(states.TryGetSceneObjectStateOverride(door.Scene.SceneInfo.CityName,
                    door.Scene.SceneInfo.SceneName, door.Info.Id, out var doorState), Is.True);
                Assert.That(states.TryGetSceneObjectStateOverride(polRoad.Scene.SceneInfo.CityName,
                    polRoad.Scene.SceneInfo.SceneName, polRoad.Info.Id, out var polRoadState), Is.True);
                Assert.That(states.TryGetSceneObjectStateOverride(cvdRoad.Scene.SceneInfo.CityName,
                    cvdRoad.Scene.SceneInfo.SceneName, cvdRoad.Info.Id, out var cvdRoadState), Is.True);

                var snapshot = new GameSaveSnapshot
                {
                    City = door.Scene.SceneInfo.CityName,
                    Scene = door.Scene.SceneInfo.SceneName,
                    World = new List<SavedSceneObject>
                    {
                        new()
                        {
                            City = door.Scene.SceneInfo.CityName,
                            Scene = door.Scene.SceneInfo.SceneName,
                            Id = door.Info.Id,
                            State = doorState.Copy(),
                        },
                        new()
                        {
                            City = polRoad.Scene.SceneInfo.CityName,
                            Scene = polRoad.Scene.SceneInfo.SceneName,
                            Id = polRoad.Info.Id,
                            State = polRoadState.Copy(),
                        },
                        new()
                        {
                            City = cvdRoad.Scene.SceneInfo.CityName,
                            Scene = cvdRoad.Scene.SceneInfo.SceneName,
                            Id = cvdRoad.Info.Id,
                            State = cvdRoadState.Copy(),
                        },
                    },
                };

                bool ValidateSnapshot(GameSaveSnapshot save) =>
                    save.Version == GameSaveSnapshot.CurrentVersion &&
                    save.Game == GameSaveSnapshot.CurrentGame &&
                    save.World.Count == 3 &&
                    ValidateObjectState(door.Scene, door.Info, save.World[0].State) &&
                    ValidateObjectState(polRoad.Scene, polRoad.Info, save.World[1].State) &&
                    ValidateObjectState(cvdRoad.Scene, cvdRoad.Info, save.World[2].State);

                var store = new SaveSlotStore(root);
                Assert.That(store.Write(1, snapshot, ValidateSnapshot), Is.True);
                GameSaveSnapshot loaded = store.Read(1, ValidateSnapshot).Snapshot;
                Assert.That(loaded.World[0].State.InteractionAnimationCompleted, Is.True);
                Assert.That(loaded.World[1].State.HasCompleteNativeRoadState, Is.True);
                Assert.That(loaded.World[1].State.InteractionAnimationCompleted, Is.False);
                Assert.That(loaded.World[2].State.HasCompleteNativeRoadState, Is.True);
                Assert.That(loaded.World[2].State.InteractionAnimationCompleted, Is.True);
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
        }

        private static CpkFileSystem OpenFiles()
        {
            string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/PAL3A");
            if (!Directory.Exists(root))
                Assert.Ignore("Original PAL3A data is required.");
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount("basedata/basedata.cpk", 936);
            foreach (string path in Directory.EnumerateFiles(Path.Combine(root, "scene"))
                .Where(path => path.EndsWith(".cpk", StringComparison.OrdinalIgnoreCase)))
                files.Mount(Path.GetRelativePath(root, path), 936);
            return files;
        }
#endif
    }
}
