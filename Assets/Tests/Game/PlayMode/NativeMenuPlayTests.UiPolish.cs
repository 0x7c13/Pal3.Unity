// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using UI;
    using GameSystems.Inventory;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {

        [TestCase(AttributeImpactType.Absolute, 12, "精+12")]
        [TestCase(AttributeImpactType.Percentage, -10, "精-10%")]
        [TestCase(AttributeImpactType.IncreaseMax, 8, "精上限+8")]
        [TestCase(AttributeImpactType.RecoverToMax, 0, "精全满")]
        public void HealingTargetImpactUnits(AttributeImpactType type, int value, string expected)
        {
            var impact = new AttributeImpact { Type = type, Value = (short)value };
            Assert.That(ItemDetails.FormatImpact("精", impact), Is.EqualTo(expected));
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator HealingTargetServiceDetailsPreservePercentageUnits()
        {
            yield return BootAndEnter();
            Assert.That(Get<InventoryManager>().TryGetItemInfo(6208, out var elixir), Is.True);
            Assert.That(ItemDetails.ForService(elixir).Stats, Does.Contain("神+100%"));
        }
#endif

        private static IEnumerator WaitForRenderSize(Vector2Int size)
        {
            for (int frame = 0; frame < 12; frame++)
            {
                if (Screen.width == size.x && Screen.height == size.y)
                {
                    yield return null;
                    yield break;
                }

                yield return null;
            }

            Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size),
                "GameView must settle to the exact requested native render size before capture.");
        }

    }
}
