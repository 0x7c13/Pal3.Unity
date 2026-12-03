// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using Command.Extensions;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using State;

    // Controlled persistence/API inputs; these are not scene/engine tests.
    public sealed class NativeWaterRecordTests
    {
        private static NativeSceneObjectRecord Record() => new()
        {
            Info = new ScnObjectInfo
            {
                Id = 3,
                Type = (SceneObjectType)53,
                InitActive = 255,
                Times = 255,
                Name = "_c.pol",
                FailedMessage = "",
                DependentSceneName = "",
                SfxName = "wg021",
                Parameters = new[] { -4, 20, 0, 0, 0, 0 },
                RawParameters = new[] { -4f, 20f, 0f, 0f, 0f, 0f },
                Reserved = new uint[44],
                Path = new ScnPath { GameBoxWaypoints = new GameBoxVector3[16] },
            },
            InteractionCount = int.MinValue,
            AnimationCompleted = 255,
            SubObject = new byte[36],
        };

        [Test]
        public void EqualClonesHaveEqualHashesAndIndependentInfoAndSubArrays()
        {
            var empty = new NativeSceneObjectRecord();
            var otherEmpty = new NativeSceneObjectRecord();
            Assert.That(empty.Equals(otherEmpty), Is.True);
            Assert.That(empty.GetHashCode(), Is.EqualTo(otherEmpty.GetHashCode()));
            NativeSceneObjectRecord original = Record();
            Assert.That(original.IsValid(), Is.True);
            NativeSceneObjectRecord copy = original.Copy();
            Assert.That(copy, Is.EqualTo(original));
            Assert.That(copy.GetHashCode(), Is.EqualTo(original.GetHashCode()));
            var values = new Dictionary<NativeSceneObjectRecord, int> { [original] = 7 };
            Assert.That(values[copy], Is.EqualTo(7));
            copy.Info.RawParameters[2] = -0f;
            Assert.That(copy, Is.EqualTo(original));
            Assert.That(copy.GetHashCode(), Is.EqualTo(original.GetHashCode()));
            NativeSceneObjectRecord tiny = original.Copy();
            tiny.Info.RawParameters[2] = float.Epsilon;
            Assert.That(tiny.Equals(original), Is.False, "A nonzero raw Single is not zero merely because it is tiny.");
            copy.SubObject[0x1F] = 255;
            Assert.That(copy, Is.Not.EqualTo(original));
            Assert.That(original.SubObject[0x1F], Is.Zero);
            copy = original.Copy();
            copy.Info.RawParameters[0] = -0.25f;
            Assert.That(copy, Is.Not.EqualTo(original));
            Assert.That(original.Info.RawParameters[0], Is.EqualTo(-4f));
        }

        [Test]
        public void CommonAndScalarWritesKeepTheLiveFullChildCoherentWithoutPublishingIt()
        {
            using var state = new SceneStateManager();
            var scene = new ScnSceneInfo { CityName = "m17", SceneName = "2" };
            state.SetNativeWaterState(scene, 3, Record());
            state.SetScriptObjectMovement(scene, 3, 1, new GameBoxVector3(1, 2, 3), recordEligible: true);
            Assert.That(state.TryGetSceneObjectStateOverride("m17", "2", 3, out var saved), Is.True);
            Assert.That(saved.NativeWaterRecord.Info.ScriptMoved, Is.EqualTo(1));
            Assert.That(saved.NativeWaterRecord.Info.GameBoxPosition, Is.EqualTo(saved.GameBoxPosition.Value));
            Assert.That(saved.NativeWaterRecord.Info.InitActive, Is.EqualTo(255),
                "A truthy raw active byte is not normalized by an unrelated position write.");
            state.Execute(new SceneSaveGlobalObjectActivationStateCommand("m17", "2", 3, false));
            state.Execute(new SceneSaveGlobalObjectTimesCountCommand("m17", "2", 3, 1));
            Assert.That(saved.NativeWaterRecord.Info.InitActive, Is.Zero);
            Assert.That(saved.NativeWaterRecord.Info.Times, Is.EqualTo(1));
            Assert.That(saved.NativeWaterRecord.Info.GameBoxPosition, Is.EqualTo(new GameBoxVector3(1, 2, 3)));
            Assert.That(state.NativeArchiveQueries.Lookup("m17", "2", 3).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
        }

        [Test]
        public void InvalidCallbackDeltaCannotWritePositionOrConsumeFirstCallbackInitialization()
        {
            foreach (float delta in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f, float.MaxValue })
            {
                var motion = new NativeWaterMotion(4f, 1f);
                GameBoxVector3 position = GameBoxVector3.Zero;
                Assert.Throws<ArgumentOutOfRangeException>(() => motion.Advance(ref position, delta));
                Assert.That(position, Is.EqualTo(GameBoxVector3.Zero));
                // A separate valid writer changed Info before the first valid
                // callback. A rejected tick cannot retain the former origin.
                position.Y = 100f;
                Assert.That(motion.Advance(ref position, 0.25f), Is.True);
                Assert.That(position.Y, Is.EqualTo(101f));
            }
        }
    }
}
#endif
