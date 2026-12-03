// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;

    public sealed class SceneObjectFactoryRegistrationTests
    {
        [TestCase(SceneObjectType.SavingPoint, typeof(SavingPointObject), "+")]
        [TestCase(SceneObjectType.Door, typeof(DoorObject), "door.pol")]
        public void FactoryCreatesExistingCommonRegistrations(SceneObjectType type, Type expected, string name)
        {
            var factory = new SceneObjectFactory();
            factory.Init();
            factory.Init();
            SceneObject result = factory.Create(Info(type, name), Scene());
            Assert.That(result, Is.Not.Null);
            Assert.That(result.GetType(), Is.EqualTo(expected));
        }

#if PAL3A
        [TestCase(SceneObjectType.ThreePhaseBridge, typeof(ThreePhaseBridgeObject), "_e1.pol")]
        [TestCase(SceneObjectType.ThreePhaseSwitch, typeof(ThreePhaseSwitchObject), "_a2.pol")]
        public void FactoryCreatesRegisteredThreePhaseDescendantsAcrossTheirAbstractBase(
            SceneObjectType type, Type expected, string name)
        {
            var factory = new SceneObjectFactory();
            factory.Init();
            SceneObject result = factory.Create(Info(type, name), Scene());
            Assert.That(result, Is.Not.Null, "The actual registration and reflection constructor path must include concrete indirect descendants.");
            Assert.That(result.GetType(), Is.EqualTo(expected));
            Assert.That(result, Is.InstanceOf<NativeThreePhaseObject>());
        }
#endif

        private static ScnSceneInfo Scene() => new()
        {
            CityName = "m13",
            SceneName = "3",
            Model = "3",
            SceneType = SceneType.Maze,
        };

        private static ScnObjectInfo Info(SceneObjectType type, string name) => new()
        {
            Id = 10,
            Type = type,
            Name = name,
            InitActive = 1,
            Times = 255,
            Parameters = new int[6],
#if PAL3A
            RawParameters = new float[6],
#endif
        };
    }
}
