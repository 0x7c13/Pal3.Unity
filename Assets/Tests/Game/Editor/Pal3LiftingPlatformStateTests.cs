// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Reflection;
    using System.Linq;
    using Engine.Services;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;

    public sealed class Pal3LiftingPlatformStateTests
    {
        private delegate SceneObjectStateOverride ReadOriginalObject(ReadOnlySpan<byte> data,
            ScnObjectInfo info, ScnSceneInfo scene, GameResourceProvider resources, int activeCycle);

        [Test]
        public void ReturningToTheLowerEndpointKeepsPassabilityAcrossSaveAndRestore()
        {
            var scene = new ScnSceneInfo { CityName = "M01", SceneName = "1" };
            ScnObjectInfo authored = Platform();
            var platform = new LiftingPlatformObject(authored, scene);
            Assert.That(platform.RuntimeNonBlocking, Is.False);
            string json;
            using (var state = new SceneStateManager())
            {
                using var registration = new StateRegistration(state);
                // Controlled endpoint transitions invoke the same production
                // commit used after movement. This does not simulate animation.
                MethodInfo endpoint = typeof(LiftingPlatformObject).GetMethod("MarkNonBlocking",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(endpoint, Is.Not.Null);
                var updatedInfo = platform.ObjectInfo;
                updatedInfo.SwitchState = 1;
                platform.ObjectInfo = updatedInfo;
                endpoint.Invoke(platform, null);
                var updatedInfo2 = platform.ObjectInfo;
                updatedInfo2.SwitchState = 0;
                platform.ObjectInfo = updatedInfo2;
                endpoint.Invoke(platform, null);
                Assert.That(platform.RuntimeNonBlocking, Is.True);
                Assert.That(state.TryGetSceneObjectStateOverride("m01", "1", 3, out var saved), Is.True);
                saved.SwitchState = 0;
                json = JsonConvert.SerializeObject(new[]
                {
                    new SavedSceneObject { City = "m01", Scene = "1", Id = 3, State = saved }
                });
            }
            using (var restored = new SceneStateManager())
            {
                restored.RestoreOverrides(JsonConvert.DeserializeObject<SavedSceneObject[]>(json));
                Assert.That(restored.TryGetSceneObjectStateOverride("M01", "1", 3, out var saved), Is.True);
                var result = new LiftingPlatformObject(saved.ApplyOverrides(authored), scene);
                typeof(SceneBase).GetMethod("RestoreMechanismState", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { result, authored, saved });
                Assert.That(result.ObjectInfo.SwitchState, Is.Zero);
                Assert.That(result.RuntimeNonBlocking, Is.True,
                    "The visual switch returning to zero must not erase the reached-endpoint latch.");
            }
        }

        [Test]
        public void OlderRemakeSavesWithoutTheLatchKeepTheAuthoredFallback()
        {
            var old = JsonConvert.DeserializeObject<SceneObjectStateOverride>("{\"SwitchState\":0}");
            Assert.That(old.LiftingPlatformNonBlocking, Is.Null);
            var scene = new ScnSceneInfo { CityName = "m01", SceneName = "1" };
            ScnObjectInfo info = Platform();
            var blocked = new LiftingPlatformObject(old.ApplyOverrides(info), scene);
            typeof(SceneBase).GetMethod("RestoreMechanismState", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { blocked, info, old });
            Assert.That(blocked.RuntimeNonBlocking, Is.False);
            info.Parameters[3] = 1;
            var walkable = new LiftingPlatformObject(old.ApplyOverrides(info), scene);
            Assert.That(walkable.RuntimeNonBlocking, Is.True);
        }

        [Test]
        public void OlderRaisedPlatformSaveRestoresLayerOnlyForCrossLayerLifts()
        {
            var saved = JsonConvert.DeserializeObject<SceneObjectStateOverride>("{\"SwitchState\":1}");
            var scene = new ScnSceneInfo { CityName = "m17", SceneName = "7" };
            ScnObjectInfo info = Platform();
            info.Parameters[1] = 1;
            var raised = new LiftingPlatformObject(saved.ApplyOverrides(info), scene);
            Assert.That(raised.ObjectInfo.LayerIndex, Is.EqualTo(1));
            Assert.That(raised.NativeMapLayer, Is.EqualTo(1));
            Assert.That(raised.ObjectInfo.GameBoxPosition, Is.EqualTo(info.GameBoxPosition));

            info.Parameters[1] = 0;
            var sameLayer = new LiftingPlatformObject(saved.ApplyOverrides(info), scene);
            Assert.That(sameLayer.ObjectInfo.LayerIndex, Is.EqualTo(info.LayerIndex));
        }

        [TestCase(0)]
        [TestCase(2)]
        public void UnmappedOriginalObjectBytesDoNotInventTheStickyLatch(int mechanismState)
        {
            ScnObjectInfo info = Platform();
            var bytes = new byte[0x290];
            Array.Fill(bytes, (byte)0xFF, 0x170, 0x118);
            bytes[0] = info.Id;
            bytes[1] = 1;
            bytes[2] = 255;
            bytes[0x48] = (byte)SceneObjectType.LiftingPlatform;
            bytes[0x4A] = 255;
            bytes[^8] = (byte)mechanismState;
            var read = (ReadOriginalObject)typeof(OriginalSaveImporter)
                .GetMethod("ReadObject", BindingFlags.Static | BindingFlags.NonPublic)
                .CreateDelegate(typeof(ReadOriginalObject));
            SceneObjectStateOverride imported = read(bytes, info, default, null, -1);
            // The filled range includes bScriptActivated, a mapped DWORD.
            // Its high bits must survive without turning into a passability latch.
            Assert.That(imported.ScriptActivated, Is.EqualTo(uint.MaxValue));
            Assert.That(imported.LiftingPlatformNonBlocking, Is.Null,
                "Unknown archived mechanism bytes are not a proven native cango field.");
            Array.Clear(bytes, 0x194, sizeof(uint));
            imported = read(bytes, info, default, null, -1);
            if (mechanismState == 0)
                Assert.That(imported, Is.Null, "An unchanged original object needs no override record.");
            else
                Assert.That(imported.SwitchState, Is.EqualTo(1),
                    "The previously proven raised-state import remains independent of the new remake latch.");
        }

        private sealed class StateRegistration : IDisposable
        {
            private readonly SceneStateManager _previous;

            internal StateRegistration(SceneStateManager state)
            {
                _previous = ServiceLocator.Instance.GetAllRegisteredServices().OfType<SceneStateManager>().FirstOrDefault();
                if (_previous != null)
                    ServiceLocator.Instance.Unregister<SceneStateManager>();
                ServiceLocator.Instance.Register(state);
            }

            public void Dispose()
            {
                ServiceLocator.Instance.Unregister<SceneStateManager>();
                if (_previous != null)
                    ServiceLocator.Instance.Register(_previous);
            }
        }

        private static ScnObjectInfo Platform() => new()
        {
            Id = 3,
            Type = SceneObjectType.LiftingPlatform,
            Name = "test.pol",
            InitActive = 1,
            Times = 255,
            Parameters = new int[6]
        };
    }
}
#endif
