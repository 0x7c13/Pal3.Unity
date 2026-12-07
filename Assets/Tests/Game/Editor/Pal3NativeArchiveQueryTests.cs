// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;

    public sealed class Pal3NativeArchiveQueryTests
    {
        [Test]
        public void SharedPal3SnapshotPreservesDuplicateHistoryAndNullSubWithoutInventingA163()
        {
            using var states = new SceneStateManager();
            var history = new NativeArchiveQuerySnapshot
            {
                MissingScenesKnownAbsent = false,
                Scenes = new List<NativeArchiveQueryScene>
                {
                    SavedScene("m04", "1", Row(0, 26, 0), Row(0, 41, 9)),
                    SavedScene("M04", "1", Row(1, 41, 7)),
                    SavedScene("m04", "empty"),
                },
            };
            Assert.That(history.IsValid(), Is.True, "P126 has no A163 required chest-Sub payload.");
            var save = new GameSaveSnapshot { City = "m04", Scene = "1", NativeArchiveQueries = history };
            var read = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(save));
            states.NativeArchiveQueries.Restore(read.NativeArchiveQueries);
            history.Scenes.Clear();
            CollectionAssert.AreEqual(new[] { "m04/1", "M04/1", "m04/empty" },
                states.NativeArchiveQueries.Capture().Scenes.Select(scene => scene.City + "/" + scene.Room));
            NativeArchiveQueryResult found = states.NativeArchiveQueries.Lookup("m04", "1", 0);
            Assert.That(found.Status, Is.EqualTo(NativeArchiveQueryStatus.Found));
            Assert.That(found.Record.Switch, Is.Zero);
            Assert.That(found.Record.SubState, Is.Null);
            Assert.That(states.NativeArchiveQueries.Lookup("m04", "1", 1).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
            Assert.That(states.NativeArchiveQueries.Lookup("m04", "empty", 0).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
            Assert.That(states.NativeArchiveQueries.Lookup("m04", "never", 0).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            states.NativeArchiveQueries.Restore(null);
            Assert.That(states.NativeArchiveQueries.Lookup("m04", "1", 0).Status, Is.EqualTo(NativeArchiveQueryStatus.Unknown));
            states.Execute(new Command.Extensions.ResetGameStateCommand());
            Assert.That(states.NativeArchiveQueries.Lookup("m04", "1", 0).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
        }

        [Test]
        public void ActualSceneQueryUsesFirstLiveLowWordAndArchiveOnlyForAnUnequalRoom()
        {
            using var fixture = new SceneData(Info(0, 26, 9), Info(0, 41, 31), Info(5, 25, 4));
            fixture.States.NativeArchiveQueries.Publish("m04", "other", new[] { Row(0, 26, 5) });
            fixture.States.RestoreOverrides(new[]
            {
                new SavedSceneObject
                {
                    City = "m04", Scene = "other", Id = 0,
                    State = new SceneObjectStateOverride { SwitchState = 8 },
                },
            });
            Assert.That(fixture.Scene.GetScriptSwitchState("1", 0), Is.EqualTo(9));
            Assert.That(fixture.Scene.GetScriptSwitchState("1", 65536), Is.EqualTo(9));
            Assert.That(fixture.Scene.GetScriptSwitchState("1", 256), Is.Zero);
            Assert.That(fixture.Scene.GetScriptSwitchState("other", 0), Is.EqualTo(5));
            Assert.That(fixture.Scene.GetScriptSwitchState("other", 65536), Is.Zero);
            fixture.States.NativeArchiveQueries.Reset();
            Assert.That(fixture.Scene.GetScriptSwitchState("other", 0), Is.Zero,
                "Known missing archive must not read the override8 or open an authored SCN.");
            fixture.States.NativeArchiveQueries.Restore(null);
            Assert.Throws<NotSupportedException>(() => fixture.Scene.GetScriptSwitchState("other", 0));
        }

        [Test]
        public void ActualSceneCaptureReadsCurrentFlagsAndPreservesDefaultDuplicateOrderWithoutPublishing()
        {
            using var fixture = new SceneData(Info(0, 26, 0), Info(0, 41, 7), Info(5, 25, 4));
            fixture.States.NativeArchiveQueries.Restore(null);
            SceneObject flagged = fixture.Scene.GetSceneObject(5);
            var updatedInfo = flagged.ObjectInfo;
            updatedInfo.ScriptActivated = 0x80000000u;
            flagged.ObjectInfo = updatedInfo;
            var updatedInfo2 = flagged.ObjectInfo;
            updatedInfo2.SwitchState = 11;
            flagged.ObjectInfo = updatedInfo2;
            NativeArchiveQueryScene captured = fixture.Scene.CaptureNativeArchiveQueryScene();
            CollectionAssert.AreEqual(new byte[] { 0, 0, 5 }, captured.Records.Select(record => record.Id));
            CollectionAssert.AreEqual(new byte[] { 0, 7, 11 }, captured.Records.Select(record => record.Switch));
            Assert.That(captured.Records.All(record => record.SubState == null), Is.True);
            Assert.That(fixture.States.NativeArchiveQueries.Lookup("m04", "1", 0).Status,
                Is.EqualTo(NativeArchiveQueryStatus.Unknown), "Sampling alone does not publish.");
            var updatedInfo3 = flagged.ObjectInfo;
            updatedInfo3.ScriptActivated = 0;
            flagged.ObjectInfo = updatedInfo3;
            Assert.That(fixture.Scene.CaptureNativeArchiveQueryScene().Records.Count, Is.EqualTo(2));
            fixture.States.NativeArchiveQueries.Publish(captured.City, captured.Room, captured.Records);
            Assert.That(fixture.States.NativeArchiveQueries.Lookup("m04", "1", 0).Record.Switch, Is.Zero);
        }

        private static ScnSceneInfo SceneInfo(string city = "m04", string room = "1") => new()
        {
            CityName = city,
            SceneName = room,
            Model = room,
        };

        private static ScnObjectInfo Info(byte id, int type, byte value) => new()
        {
            Id = id,
            Type = (SceneObjectType)type,
            Name = "g01.pol",
            SwitchState = value,
            InitActive = 0,
            Times = 0,
            Parameters = new int[6],
        };

        private static NativeArchiveQueryRecord Row(byte id, byte type, byte value) => new()
        {
            Id = id,
            Type = type,
            Switch = value,
            SubState = null,
        };

        private static NativeArchiveQueryScene SavedScene(string city, string room, params NativeArchiveQueryRecord[] records) => new()
        {
            City = city,
            Room = room,
            Records = new List<NativeArchiveQueryRecord>(records),
        };

        // Controlled unactivated component integration: actual factory and
        // SceneBase.InitSceneObjectData, no meshes/NAV/scene entry or gameplay.
        private sealed class SceneData : IDisposable
        {
            private readonly GameObject _host;

            internal readonly SceneStateManager States = new();
            internal readonly GameScene Scene;

            internal SceneData(params ScnObjectInfo[] infos)
            {
                _host = new GameObject("PAL3 query scene-data fixture");
                _host.SetActive(false);
                Scene = _host.AddComponent<GameScene>();
                try
                {
                    var factory = new SceneObjectFactory();
                    factory.Init();
                    Set(typeof(SceneBase), "ScnFile", new ScnFile(SceneInfo(), Array.Empty<ScnNpcInfo>(), infos));
                    Set(typeof(SceneBase), "_sceneObjectFactory", factory);
                    Set(typeof(SceneBase), "_sceneStateManager", States);
                    Set(typeof(SceneBase), "_sceneObjectIdsToNotLoadFromSaveState", new HashSet<int>());
                    Set(typeof(GameScene), "_sceneStateManager", States);
                    typeof(SceneBase).GetMethod("InitSceneObjectData", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(Scene, null);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            private void Set(Type declaringType, string name, object value) =>
                declaringType.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, value);

            public void Dispose()
            {
                UnityEngine.Object.DestroyImmediate(_host);
                States.Dispose();
            }
        }
    }
}
#endif
