// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Core.Contract.Enums;
    using NUnit.Framework;
    using State;

    public sealed class SceneStorageRulesTests
    {
        [TestCase(SceneType.OutDoor, "t01", true)]
        [TestCase(SceneType.InDoor, "t01", true)]
        [TestCase(SceneType.Maze, "m01", true)]
        [TestCase(SceneType.Maze, "t01", true)]
        [TestCase(SceneType.Maze, "m02", true)]
        [TestCase(SceneType.Maze, "m04", true)]
        [TestCase(SceneType.InDoor, "m020", true)]
        [TestCase(SceneType.OutDoor, "m04", true)]
        [TestCase((SceneType)99, "t01", false)]
        public void OrdinarySaveAllowsAllValidGameplaySceneTypesIncludingMazes(SceneType type, string city, bool allowed)
        {
            Assert.That(SceneStorageRules.AllowsOrdinarySave(type, city), Is.EqualTo(allowed));
        }

        [TestCase(SceneType.OutDoor)]
        [TestCase(SceneType.InDoor)]
        [TestCase(SceneType.Maze)]
        public void M02ScenesAllowOrdinarySavingAcrossAllSceneTypes(SceneType type)
        {
#if PAL3
            Assert.That(SceneStorageRules.AllowsOrdinarySave(type, "M02"), Is.True);
#elif PAL3A
            Assert.That(SceneStorageRules.AllowsOrdinarySave(type, "M02"), Is.True);
#endif
        }

        [TestCase("m04")]
        [TestCase("M05")]
        public void ShipMazeUserLoadRestrictionIsSpecificToPal3(string city)
        {
#if PAL3
            Assert.That(SceneStorageRules.AllowsUserLoad(city), Is.False);
#elif PAL3A
            Assert.That(SceneStorageRules.AllowsUserLoad(city), Is.True);
#endif
        }

        [TestCase(null)]
        [TestCase("m040")]
        [TestCase("m02")]
        [TestCase("t01")]
        public void TitleAndOtherCitiesDoNotAcquireTheShipMazeLoadBan(string city)
        {
            Assert.That(SceneStorageRules.AllowsUserLoad(city), Is.True);
        }
    }
}
