// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Core.DataReader.Scn;
    using NUnit.Framework;
    using Rendering.Toon;
    using UnityEngine;

    public sealed class ToonSceneLightingTests
    {
#if PAL3
        [TestCase("M01", "1", 52f, -106f, 0xE4FBFF, 1.04f)]
        [TestCase("q01", "B", 32f, 47f, 0xFFCB94, 1.21f)]
        [TestCase("q01", "ba", 33f, 56f, 0xCAC8FF, 1.14f)]
        [TestCase("Q01", "YN01A", 78f, 45f, 0xFFC586, 1.45f)]
        [TestCase("q07", "q07a", 35f, 67f, 0xE58972, 0.95f)]
#elif PAL3A
        [TestCase("M01", "1", 32f, 12f, 0xFFF3DA, 1.03f)]
        [TestCase("q02", "H", 35f, 137f, 0xFFE0B1, 1.06f)]
        [TestCase("q02", "hy", 34f, 122f, 0x9CBFFF, 1.06f)]
        [TestCase("m15", "1", 39f, 127f, 0x8BABED, 1.19f)]
#endif
        public void LoadedAddressSelectsVariantAndLightingEvenWithSharedHeader(
            string city, string scene, float pitch, float yaw, int rgb, float intensity)
        {
            var header = new ScnSceneInfo { CityName = "q01", SceneName = "b" };
            var light = ToonSceneLighting.Resolve((city, scene), header, night: true, indoors: false);
            Assert.That(Quaternion.Angle(light.Rotation, Quaternion.Euler(pitch, yaw, 0)), Is.LessThan(0.1f));
            Assert.That(light.Color.R, Is.EqualTo((rgb >> 16) / 255f));
            Assert.That(light.Color.G, Is.EqualTo(((rgb >> 8) & 255) / 255f));
            Assert.That(light.Color.B, Is.EqualTo((rgb & 255) / 255f));
            Assert.That(light.Color.A, Is.EqualTo(1f));
            Assert.That(light.Intensity, Is.EqualTo(intensity));
        }

        [TestCase("m22", "1")]
        [TestCase("t01", "t01")]
        public void UnconfiguredAddressKeepsDefaultDaylight(string city, string scene)
        {
            var info = new ScnSceneInfo { CityName = city, SceneName = scene };
            var light = ToonSceneLighting.Resolve((city, scene), info, night: false, indoors: false);
            Assert.That(light.Rotation, Is.EqualTo(Quaternion.Euler(58f, -30f, 0f)));
            Assert.That(light.Color, Is.EqualTo(new Core.Primitives.Color(1f, 0.94f, 0.86f)));
            Assert.That(light.Intensity, Is.EqualTo(1f));
        }

        [Test]
        public void UnconfiguredNightInteriorPreservesExistingLighting()
        {
            var info = new ScnSceneInfo { CityName = "q01", SceneName = "n04" };
            var light = ToonSceneLighting.Resolve(("q01", "n04"), info, night: true, indoors: true);
            Assert.That(light.Rotation, Is.EqualTo(Quaternion.Euler(112f, -20f, 0f)));
            Assert.That(light.Color, Is.EqualTo(new Core.Primitives.Color(0.68f, 0.77f, 1f)));
            Assert.That(light.Intensity, Is.EqualTo(0.7f));
        }

#if PAL3
        [Test]
        public void UnconfiguredDungeonRoomKeepsItsOriginalTint()
        {
            var info = new ScnSceneInfo { CityName = "q02", SceneName = "n14" };
            var light = ToonSceneLighting.Resolve(("q02", "n14"), info, night: false, indoors: true);
            Assert.That(light.Color.R, Is.EqualTo(75f / 255f));
            Assert.That(light.Intensity, Is.EqualTo(0.8f));
        }
#endif
    }
}
