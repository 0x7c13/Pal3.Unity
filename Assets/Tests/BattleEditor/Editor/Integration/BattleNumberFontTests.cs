// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using NUnit.Framework;
    using UnityEngine;

    public sealed class BattleNumberFontTests
    {
        [Test]
        public void RemakeAtlasCoversDamageMissAndBothLocalizationsWithoutGameData()
        {
            var atlas = Resources.Load<Texture2D>(BattleNumberAtlas.Path);
            Assert.That(atlas, Is.Not.Null);
            Assert.That(BattleNumberAtlas.Miss.xMax, Is.LessThanOrEqualTo(BattleNumberAtlas.Feather.xMin));
            Assert.That(BattleNumberAtlas.Feather.xMax, Is.LessThanOrEqualTo(BattleNumberAtlas.Glyph('蛊', 0).xMin));
            foreach (char c in "0123456789-蛊蠱文钱錢")
            {
                Assert.That(BattleGui.GameFont.HasCharacter(c), Is.True, "Missing menu glyph " + c);
                RectInt cell = BattleNumberAtlas.Glyph(c, 0);
                Assert.That(cell.x, Is.GreaterThanOrEqualTo(0));
                Assert.That(cell.xMax, Is.LessThanOrEqualTo(atlas.width));
                Assert.That(cell.yMax, Is.LessThanOrEqualTo(atlas.height));
            }
        }
    }
}
