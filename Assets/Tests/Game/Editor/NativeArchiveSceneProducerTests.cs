// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Gdb;
    using Core.Utilities;
    using Data;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using Rendering.Material;
    using Settings;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;

    public sealed class NativeArchiveSceneProducerTests
    {
        [Test]
        [Category("LocalGameData")]
        public void ActualDuplicateIdsKeepEveryAllocationAndQueryTheFirstLiveOwner()
        {
            ScnFile file = ReadScene("q02", "h");
            Assert.That(file.ObjectInfos.Count(item => item.Id == 0), Is.EqualTo(4));
            using var fixture = new Fixture(file);
            SceneObject[] owners = file.ObjectInfos.Select(fixture.AddFromFactory).ToArray();
            SceneObject[] duplicates = owners.Where(item => item.ObjectInfo.Id == 0).ToArray();
            for (int index = 0; index < duplicates.Length; index++)
            {
                var updatedInfo = duplicates[index].ObjectInfo;
                updatedInfo.SwitchState = (byte)(0xa1 + index);
                duplicates[index].ObjectInfo = updatedInfo;
            }

            Assert.That(fixture.Scene.GetSceneObjects().ToArray(), Is.EqualTo(owners));
            Assert.That(fixture.Scene.GetSceneObject(0), Is.SameAs(duplicates[0]));
            Assert.That(fixture.Scene.GetScriptSwitchState("H\0ignored", 0), Is.EqualTo(0xa1));
            Assert.That(fixture.Scene.GetScriptSwitchState("h", 65536), Is.EqualTo(0xa1));
            Assert.That(fixture.Scene.GetScriptSwitchState("h", -1), Is.Zero);
            NativeArchiveQueryScene captured = fixture.Scene.CaptureNativeArchiveQueryScene();
            Assert.That(captured.Records.Where(item => item.Id == 0).Select(item => item.Switch),
                Is.EqualTo(new byte[] { 0xa1, 0xa2, 0xa3, 0xa4 }));
            var updatedInfo2 = duplicates[0].ObjectInfo;
            updatedInfo2.SwitchState = 0;
            duplicates[0].ObjectInfo = updatedInfo2;
            Assert.That(captured.Records.First(item => item.Id == 0).Switch, Is.EqualTo(0xa1));
        }

        [Test]
        [Category("LocalGameData")]
        public void ActualQ02FullAllocationInitializationKeepsOneKeyedRestoreAndOneMovementTick()
        {
            ScnFile file = ReadScene("q02", "h");
            ScnObjectInfo[] authored = file.ObjectInfos.Where(item => item.Id == 0).ToArray();
            Assert.That(authored.Length, Is.EqualTo(4));
            Assert.That(authored.All(item => item.InitActive == 0 && item.ScriptMoved == 0 && string.IsNullOrEmpty(item.Name)), Is.True);
            using var resources = new ActualResources();
            SceneObjectStateOverride saved;
            using (var fixture = new Fixture(file, resources.Provider))
            {
                fixture.InitializeAllAllocations();
                Assert.That(fixture.Scene.GetSceneObjects().Count(), Is.EqualTo(file.ObjectInfos.Length));
                fixture.InitializeOnlyDuplicateDisplays();
                SceneObject[] duplicates = fixture.Scene.GetSceneObjects().Where(item => item.ObjectInfo.Id == 0).ToArray();
                Assert.That(duplicates.All(item => !item.IsActivated), Is.True);
                fixture.Scene.Execute(new SceneActivateObjectCommand(0, 1));
                Assert.That(duplicates[0].IsActivated, Is.True);
                Assert.That(duplicates.Skip(1).All(item => !item.IsActivated), Is.True);
                GameBoxVector3 start = duplicates[0].ObjectInfo.GameBoxPosition;
                fixture.Scene.Execute(new SceneMoveObjectCommand(0, 80f, 0f, 0f, 1f));
                fixture.Scene.TickScriptObjectMovements(.5f, 0d);
                Assert.That(duplicates[0].ObjectInfo.GameBoxPosition.X, Is.EqualTo(start.X + 40f).Within(.001f),
                    "The half-duration callback must not consume four duplicate-ID rows' worth of time.");
                Assert.That(duplicates[0].HasPendingScriptMovement, Is.True);
                AssertAuthoredDuplicates(duplicates, authored);
                fixture.Scene.TickScriptObjectMovements(.5f, 0d);
                Assert.That(duplicates[0].ObjectInfo.GameBoxPosition.X, Is.EqualTo(start.X + 80f).Within(.001f));
                Assert.That(duplicates[0].HasPendingScriptMovement, Is.False);
                saved = fixture.States.GetSceneObjectStateOverrides()[("q02", "h", 0)].Copy();
            }

            using (var restored = new Fixture(file, resources.Provider))
            {
                restored.States.GetSceneObjectStateOverrides()[("q02", "h", 0)] = saved;
                restored.InitializeAllAllocations();
                SceneObject[] duplicates = restored.Scene.GetSceneObjects().Where(item => item.ObjectInfo.Id == 0).ToArray();
                Assert.That(duplicates[0].UsesNativeScriptMovementRestore, Is.True);
                Assert.That(duplicates.Skip(1).All(item => !item.UsesNativeScriptMovementRestore), Is.True);
                restored.InitializeOnlyDuplicateDisplays();
                restored.ApplyAllRecords();
                Assert.That(duplicates[0].ObjectInfo.ScriptMoved, Is.EqualTo(1u));
                Assert.That(duplicates[0].IsActivated, Is.True);
                Assert.That(duplicates[0].ObjectInfo.GameBoxPosition.X, Is.EqualTo(saved.GameBoxPosition.Value.X));
                AssertAuthoredDuplicates(duplicates, authored);
                var rows = restored.Scene.CaptureNativeArchiveQueryScene().Records.Where(item => item.Id == 0).ToArray();
                Assert.That(rows.Length, Is.EqualTo(4), "All four empty-name type0 allocations were already eligible.");
                Assert.That(rows[0].ObjectInfo.Value.ScriptMoved, Is.EqualTo(1u));
                Assert.That(rows.Skip(1).All(item => item.ObjectInfo.Value.ScriptMoved == 0 && item.ObjectInfo.Value.InitActive == 0), Is.True);
            }
        }

        [Test]
        [Category("LocalGameData")]
        public void DuplicateDisplayLifecycleUsesReferencesAndIdCommandsStillAddressOnlyTheFirst()
        {
            ScnFile actual = ReadScene("q02", "h");
            ScnObjectInfo[] controlled = actual.ObjectInfos.Where(item => item.Id == 0).Select(item =>
            {
                ScnObjectInfo copy = NativeObjectInfo.Copy(item);
                copy.InitActive = 1;
                return copy;
            }).ToArray();
            Assert.That(controlled.Length, Is.EqualTo(4));
            using var resources = new ActualResources();
            using var fixture = new Fixture(new ScnFile(actual.SceneInfo, Array.Empty<ScnNpcInfo>(), controlled), resources.Provider);
            fixture.InitializeAllAllocations();
            fixture.InitializeDisplays();
            SceneObject[] owners = fixture.Scene.GetSceneObjects().ToArray();
            Assert.That(owners.All(item => item.IsActivated && item.GetGameEntity() != null), Is.True);
            Assert.That(owners.Select(item => item.GetGameEntity()).Distinct().Count(), Is.EqualTo(4));
            fixture.Scene.DeactivateSceneObject(0);
            Assert.That(owners[0].IsActivated, Is.False);
            Assert.That(owners.Skip(1).All(item => item.IsActivated), Is.True);
            Assert.That(fixture.Scene.GetAllActivatedSceneObjects().Contains(0), Is.False,
                "The compatibility ID index describes the script-addressable first allocation.");
            fixture.Scene.ActivateSceneObject(0);
            Assert.That(owners.All(item => item.IsActivated), Is.True);
            fixture.DisableScene();
            Assert.That(owners.All(item => !item.IsActivated && item.GetGameEntity() == null), Is.True);
            Assert.That(owners.All(item => !fixture.Scene.ContainsNativeAllocation(item)), Is.True);
            Assert.That(fixture.Scene.ContainsNativeAllocation(null), Is.False);
            Assert.That(fixture.Scene.GetSceneObjects(), Is.Empty);
            Assert.That(fixture.Scene.GetAllSceneObjects(), Is.Empty);
        }

        private static void AssertAuthoredDuplicates(SceneObject[] owners, ScnObjectInfo[] authored)
        {
            for (int index = 1; index < owners.Length; index++)
            {
                Assert.That(owners[index].ObjectInfo.ScriptMoved, Is.EqualTo(authored[index].ScriptMoved));
                Assert.That(owners[index].ObjectInfo.ScriptActivated, Is.EqualTo(authored[index].ScriptActivated));
                Assert.That(owners[index].ObjectInfo.InitActive, Is.EqualTo(authored[index].InitActive));
                Assert.That(owners[index].ObjectInfo.GameBoxPosition, Is.EqualTo(authored[index].GameBoxPosition));
                Assert.That(owners[index].IsActivated, Is.False);
                Assert.That(owners[index].HasPendingScriptMovement, Is.False);
            }
        }

        [Test]
        public void ReplacingOneReferencePreservesOtherDuplicateOwnersAndAllocationOrder()
        {
            ScnObjectInfo[] infos = { Info(5, 1), Info(5, 2), Info(6, 3) };
            using var fixture = new Fixture(File(infos));
            SceneObject[] owners = infos.Select(fixture.AddFromFactory).ToArray();
            var replacement = new NativeGenericSceneObject(Info(9, 0x33), fixture.Info);
            Assert.That(fixture.Scene.ContainsNativeAllocation(owners[1]), Is.True);
            Assert.That(fixture.Scene.ContainsNativeAllocation(replacement), Is.False);
            Assert.That(fixture.Replace(owners[1], replacement), Is.True);
            Assert.That(fixture.Scene.ContainsNativeAllocation(owners[1]), Is.False);
            Assert.That(fixture.Scene.ContainsNativeAllocation(replacement), Is.True);
            Assert.That(fixture.Scene.ContainsNativeAllocation(owners[0]), Is.True);
            Assert.That(fixture.Scene.GetSceneObject(5), Is.SameAs(owners[0]));
            Assert.That(fixture.Scene.GetSceneObject(9), Is.SameAs(replacement));
            Assert.That(fixture.Scene.GetSceneObjects().ToArray(), Is.EqualTo(new[] { owners[0], replacement, owners[2] }));
            Assert.That(fixture.Replace(owners[1], replacement), Is.False);
            NativeArchiveQueryScene captured = fixture.Scene.CaptureNativeArchiveQueryScene();
            Assert.That(captured.Records.Select(item => item.Id), Is.EqualTo(new byte[] { 5, 9, 6 }));
            Assert.That(captured.Records.Select(item => item.Switch), Is.EqualTo(new byte[] { 1, 0x33, 3 }));
        }

        [Test]
        [Category("LocalGameData")]
        public void ActualGenericAllocationsRetainInfoAndReceiveTheRealScriptWriters()
        {
            ScnFile file = ReadScene("q01", "1");
            ScnObjectInfo[] unknown = file.ObjectInfos.Where(item => (int)item.Type is 45 or 46).ToArray();
            Assert.That(unknown.Length, Is.EqualTo(2));
            using var fixture = new Fixture(file);
            SceneObject[] owners = unknown.Select(fixture.AddFromFactory).ToArray();
            Assert.That(owners.All(item => item != null), Is.True);
            SceneObject first = owners[0];
            var updatedInfo = first.ObjectInfo;
            updatedInfo.SwitchState = 0xa7;
            first.ObjectInfo = updatedInfo;
            fixture.Scene.Execute(new SceneActivateObjectCommand(first.ObjectInfo.Id + 65536, 0));
            Assert.That(first.ObjectInfo.InitActive, Is.Zero);
            Assert.That(first.ObjectInfo.ScriptActivated, Is.EqualTo(1u));
            Assert.That(first.ObjectInfo.SwitchState, Is.EqualTo(0xa7));
            fixture.Scene.Execute(new SceneMoveObjectCommand(first.ObjectInfo.Id, 20f, 0f, 0f, 1f));
            Assert.That(first.ObjectInfo.ScriptMoved, Is.EqualTo(1u));
            Assert.That(first.HasPendingScriptMovement, Is.True);
            NativeArchiveQueryScene captured = fixture.Scene.CaptureNativeArchiveQueryScene();
            Assert.That(captured.Records.Select(item => item.Type), Is.EqualTo(new byte[] { 45, 46 }));
            Assert.That(captured.Records[0].Switch, Is.EqualTo(0xa7));
            Assert.That(captured.Records[0].ObjectInfo.Value.InitActive, Is.Zero);
            Assert.That(captured.Records[0].ObjectInfo.Value.ScriptMoved, Is.EqualTo(1u));
            float previous = captured.Records[0].ObjectInfo.Value.GetParameterValue(0);
            var updatedInfo2 = first.ObjectInfo;
            updatedInfo2.RawParameters[0] += .25f;
            first.ObjectInfo = updatedInfo2;
            Assert.That(captured.Records[0].ObjectInfo.Value.GetParameterValue(0), Is.EqualTo(previous));
            Assert.That(first.HasPendingScriptMovement, Is.True, "Sampling cannot consume an action.");
        }

        [TestCase(26)]
        [TestCase(41)]
        [Category("LocalGameData")]
        public void ChestSamplingReadsTheCanonicalRawByteWithoutAdvancingIt(int type)
        {
            ScnFile file = ReadScene("m04", "1");
            ScnObjectInfo[] actual = file.ObjectInfos.Where(item => (int)item.Type == type).ToArray();
            Assert.That(actual.Length, Is.GreaterThan(0));
            using var fixture = new Fixture(file);
            SceneObject owner = fixture.AddFromFactory(actual[0]);
            Assert.That(owner.TryCaptureNativeChestSubState(out byte fresh), Is.True);
            Assert.That(fresh, Is.Zero);
            owner.ScriptMovementSpecialState = 255;
            fixture.States.GetSceneObjectStateOverrides()[(file.SceneInfo.CityName.ToLowerInvariant(),
                            file.SceneInfo.SceneName.ToLowerInvariant(), owner.ObjectInfo.Id)] = new SceneObjectStateOverride { ChestState = 2 };
            NativeArchiveQueryScene first = fixture.Scene.CaptureNativeArchiveQueryScene();
            NativeArchiveQueryScene second = fixture.Scene.CaptureNativeArchiveQueryScene();
            Assert.That(first.Records.Single().SubState, Is.EqualTo((byte)255));
            Assert.That(second.Records.Single().SubState, Is.EqualTo((byte)255));
            Assert.That(owner.TryCaptureNativeChestSubState(out byte after), Is.True);
            Assert.That(after, Is.EqualTo((byte)255));
        }

        [Test]
        [Category("LocalGameData")]
        public void LegacyChestPublishesItsCheckpointWithoutInventingNativeSub()
        {
            ScnFile file = ReadScene("m04", "1");
            using var fixture = new Fixture(file);
            SceneObject owner = fixture.AddFromFactory(file.ObjectInfos.First(item => (int)item.Type == 26));
            var checkpoint = new SceneObjectStateOverride { ChestState = 3 };
            fixture.States.GetSceneObjectStateOverrides()[(file.SceneInfo.CityName.ToLowerInvariant(),
                            file.SceneInfo.SceneName.ToLowerInvariant(), owner.ObjectInfo.Id)] = checkpoint;
            owner.ConfigureNativeChest(checkpoint);
            Assert.That(owner.TryCaptureNativeChestSubState(out _), Is.False);
            NativeArchiveQueryRecord row = fixture.Scene.CaptureNativeArchiveQueryScene().Records.Single();
            Assert.That(row.LegacyChestCheckpoint, Is.True);
            Assert.That(row.LegacyChestState, Is.EqualTo((byte)3));
            Assert.That(row.SubState, Is.Null);
            Assert.That(row.RuntimeRecord, Is.Null);
            Assert.That(row.ObjectInfo.HasValue, Is.True);
            Assert.That(row.IsValid(), Is.True);
            fixture.States.NativeArchiveQueries.Publish(file.SceneInfo.CityName, file.SceneInfo.SceneName, new[] { row });
            Assert.Throws<NotSupportedException>(() => NativeArchiveQueryValues.TryReadChest(fixture.States.NativeArchiveQueries,
                file.SceneInfo.CityName, file.SceneInfo.SceneName, owner.ObjectInfo.Id, out _));
            Assert.That(fixture.Scene.TryGetScriptChestState(file.SceneInfo.SceneName, owner.ObjectInfo.Id, out byte result), Is.True);
            Assert.That(result, Is.EqualTo((byte)3), "The published checkpoint is not a forged native Sub byte.");
            checkpoint.ChestState = 0;
            Assert.That(fixture.Scene.TryGetScriptChestState(file.SceneInfo.SceneName, owner.ObjectInfo.Id, out result), Is.True);
            Assert.That(result, Is.EqualTo((byte)3), "Published queries must not follow later live override changes.");
            Assert.That(fixture.Scene.GetScriptSwitchState(file.SceneInfo.SceneName, owner.ObjectInfo.Id),
                Is.EqualTo(owner.ObjectInfo.SwitchState), "Unknown Sub does not prevent the live switch query.");
        }

        private static ScnObjectInfo Info(byte id, byte state) => new()
        {
            Id = id,
            Type = SceneObjectType.General,
            Name = "object.pol",
            SwitchState = state,
            Parameters = new int[6],
            RawParameters = new float[] { 0f, .25f, 0f, 0f, 0f, 0f },
            FailedMessage = string.Empty,
            DependentSceneName = string.Empty,
            SfxName = string.Empty,
            Reserved = new uint[44],
            Path = new ScnPath { GameBoxWaypoints = new GameBoxVector3[16] },
        };

        private static ScnFile File(ScnObjectInfo[] infos) => new(new ScnSceneInfo
        {
            CityName = "q02",
            SceneName = "h",
            Model = "q02_h",
        }, Array.Empty<ScnNpcInfo>(), infos);

        private static ScnFile ReadScene(string city, string room)
        {
            string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT");
            Assert.That(root, Is.Not.Null.And.Not.Empty, "Set the actual PAL3A_TEST_DATA_ROOT; no fake or ignored resource fixture.");
            var crc = new Crc32Hash();
            crc.Init();
            var fileSystem = new CpkFileSystem(root, crc, 936);
            try
            {
                fileSystem.Mount("scene/SCN.CPK", 936);
                using var reader = new SafeBinaryReader(fileSystem.ReadAllBytes(FileConstants.GetScnFileVirtualPath(city, room)));
                return new ScnFileReader().Read(reader, 936);
            }
            finally
            {
                fileSystem.DisposeAllInMemoryArchives();
            }
        }

        private sealed class ActualResources : IDisposable
        {
            private readonly CpkFileSystem _files;
            private readonly GameSettings _settings;
            private readonly GameMaterialManager _materials;
            private readonly bool _registeredReader;
            private readonly int _sleepTimeout = Screen.sleepTimeout;

            internal readonly GameResourceProvider Provider;

            internal ActualResources()
            {
                string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT");
                Assert.That(root, Is.Not.Null.And.Not.Empty);
                var crc = new Crc32Hash();
                crc.Init();
                _files = new CpkFileSystem(root, crc, 936);
                try
                {
                    _files.Mount("basedata/basedata.cpk", 936);
                    _registeredReader = !ServiceLocator.Instance.GetAllRegisteredServices().Any(item => item is IFileReader<GdbFile>);
                    if (_registeredReader)
                        ServiceLocator.Instance.Register<IFileReader<GdbFile>>(new GdbFileReader());
                    _settings = new GameSettings(new InMemoryKeyValueStore());
                    _materials = new GameMaterialManager(new UnityMaterialFactory(), false);
                    Provider = new GameResourceProvider(_files, new TextureLoaderFactory(), new UnityTextureFactory(), _materials, _settings);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                Provider?.Dispose();
                _materials?.Dispose();
                _settings?.Dispose();
                if (_registeredReader)
                    ServiceLocator.Instance.Unregister<IFileReader<GdbFile>>();
                _files.DisposeAllInMemoryArchives();
                Screen.sleepTimeout = _sleepTimeout;
            }
        }

        private sealed class Fixture : IDisposable
        {
            private readonly GameObject _gameObject;
            private readonly SceneObjectFactory _factory;
            private readonly bool _fog = RenderSettings.fog;
            private readonly float _fogReduction = Shader.GetGlobalFloat("_Pal3FogReduction");

            internal GameScene Scene
            {
                get;
            }

            internal SceneStateManager States
            {
                get;
            }

            internal ScnSceneInfo Info
            {
                get;
            }

            internal Fixture(ScnFile file, GameResourceProvider resources = null)
            {
                Info = file.SceneInfo;
                _gameObject = new GameObject("Native archive pure scene sample fixture");
                _gameObject.SetActive(false);
                Scene = _gameObject.AddComponent<GameScene>();
                States = new SceneStateManager();
                _factory = new SceneObjectFactory();
                _factory.Init();
                typeof(SceneBase).GetField("ScnFile", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, file);
                typeof(SceneBase).GetField("_sceneObjectFactory", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, _factory);
                typeof(SceneBase).GetField("_sceneStateManager", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, States);
                typeof(SceneBase).GetField("_sceneObjectIdsToNotLoadFromSaveState", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, new HashSet<int>());
                typeof(SceneBase).GetField("_resourceProvider", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, resources);
                typeof(GameScene).GetField("_resourceProvider", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, resources);
                typeof(GameScene).GetField("_sceneObjectIdsToNotLoadFromSaveState", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, new HashSet<int>());
                typeof(GameScene).GetField("_sceneStateManager", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Scene, States);
            }

            internal void InitializeAllAllocations() =>
                typeof(SceneBase).GetMethod("InitSceneObjectData", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(Scene, null);

            internal void InitializeOnlyDuplicateDisplays()
            {
                // Full SCN allocation/restore initialization is retained. This
                // display fixture suppresses unrelated real models explicitly.
                foreach (SceneObject owner in Scene.GetSceneObjects().Where(item => item.ObjectInfo.Id != 0))
                {
                    var updatedInfo = owner.ObjectInfo;
                    updatedInfo.InitActive = 0;
                    owner.ObjectInfo = updatedInfo;
                }
                InitializeDisplays();
            }

            internal void InitializeDisplays() =>
                typeof(GameScene).GetMethod("InitSceneObjects", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(Scene, null);

            internal void ApplyAllRecords() =>
                typeof(GameScene).GetMethod("ApplyNativeObjectRecords", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(Scene, new object[] { null });

            internal void DisableScene() =>
                typeof(GameScene).GetMethod("OnDisableGameEntity", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(Scene, null);

            internal SceneObject AddFromFactory(ScnObjectInfo info)
            {
                var owner = (SceneObject)typeof(SceneBase).GetMethod("CreateSceneObjectAllocation", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(Scene, new object[] { info });
                Assert.That(owner, Is.Not.Null);
                if ((int)info.Type is 26 or 41)
                    owner.ConfigureNativeChest(null);
                typeof(SceneBase).GetMethod("RegisterSceneObjectAllocation", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(Scene, new object[] { owner });
                return owner;
            }

            internal bool Replace(SceneObject previous, SceneObject replacement) =>
                (bool)typeof(SceneBase).GetMethod("ReplaceSceneObjectAllocation", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(Scene, new object[] { previous, replacement });

            public void Dispose()
            {
                foreach (SceneObject owner in Scene.GetSceneObjects())
                {
                    owner.Deactivate();
                    owner.DisposeScriptMovement();
                }
                States.Dispose();
                UnityEngine.Object.DestroyImmediate(_gameObject);
                RenderSettings.fog = _fog;
                Shader.SetGlobalFloat("_Pal3FogReduction", _fogReduction);
            }
        }
    }
}
#endif
