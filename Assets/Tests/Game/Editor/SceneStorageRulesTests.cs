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
        [TestCase(SceneType.OutDoor, true, true)]
        [TestCase(SceneType.InDoor, true, true)]
        [TestCase(SceneType.Maze, false, true)]
        [TestCase((SceneType)99, false, false)]
        public void OrdinarySavingOnlyRelaxesMazeRestriction(SceneType type, bool normal, bool withModifier)
        {
            Assert.That(SceneStorageRules.AllowsOrdinarySave(type, false), Is.EqualTo(normal));
            Assert.That(SceneStorageRules.AllowsOrdinarySave(type, true), Is.EqualTo(withModifier));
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
