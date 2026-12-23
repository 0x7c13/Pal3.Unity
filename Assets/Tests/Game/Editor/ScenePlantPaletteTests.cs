// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Core.DataReader.Scn;
    using NUnit.Framework;
    using Scene.Details;
    using UnityEngine;
    using Model = Scene.Details.ScenePackModels.Model;

    public sealed class ScenePlantPaletteTests
    {
        private static ScenePlantPalette Find(string model, string city = "q02") =>
            ScenePlantPalette.Find(new ScnSceneInfo { CityName = city, Model = model });

        [Test]
        public void LeavesOrdinaryDaysNightsAndOtherCitiesAlone()
        {
            foreach (string model in new[] { "q", "x", "h", "z", "qy", "xy", "hy", "y", "yh", "yl", "ys", "yt", "yty", "qtyy", "qn01y" })
            {
                Assert.IsNull(Find(model), model);
            }
            Assert.IsNull(Find("qh", "q04"));
        }

#if PAL3
        [Test]
        public void BinhuaNeverUsesShushanColors()
        {
            Assert.IsNull(Find("q02"));
            Assert.IsNull(Find("qh"));
        }
#elif PAL3A
        [TestCase("qh hh xh zh")]
        [TestCase("ql hl xl zl")]
        [TestCase("qs hs xs zs")]
        [TestCase("qt ht xt zt qty hty xty")]
        public void EachStageMatchesAcrossMaps(string maps)
        {
            var grass = new Model { IsBladePatch = true, Colors = new[] { new Color32(77, 135, 52, 69) } };
            var models = maps.Split(' ');
            var expected = Find(models[0]).Apply("Sward0", grass).Colors[0];
            Assert.Greater(expected.r, expected.g);
            foreach (string model in models)
            {
                var palette = Find(model.ToUpperInvariant(), "Q02");
                Assert.AreEqual(expected, palette.Apply("Sward0", grass).Colors[0], model);
            }
        }

        [Test]
        public void RecolorsOnceWithoutChangingTheSharedKitOrWindWeights()
        {
            var palette = Find("ql");
            var petal = new Color32(108, 97, 207, 146);
            var source = new Model { IsBloom = true, Colors = new[] { petal } };
            var flower = palette.Apply("Bloom0", source);
            Assert.AreSame(flower, palette.Apply("Bloom0", source));
            Assert.AreEqual(petal, source.Colors[0]);
            Assert.AreEqual(petal.a, flower.Colors[0].a);
            Assert.Greater(flower.Colors[0].r, flower.Colors[0].b);
            Assert.AreNotEqual(flower.Colors[0], Find("qs").Apply("Bloom0", source).Colors[0]);
            var herb = new Model { IsHerb = true, Colors = new[] { petal } };
            Assert.AreEqual(flower.Colors[0], palette.Apply("Aster0", herb).Colors[0]);
            foreach (string name in new[] { "Shrub2", "Fern1", "Runner0", "Fringe2" })
            {
                var foliage = new Model { Colors = new[] { petal } };
                Assert.AreNotSame(foliage, palette.Apply(name, foliage));
            }
            foreach (string name in new[] { "Cap1", "Dry0", "Outcrop0" })
            {
                var other = new Model();
                Assert.AreSame(other, palette.Apply(name, other));
            }
        }

        [Test]
        public void TreeRecipeKeepsBranchTypeAndAtlasLimits()
        {
            byte[] recipe = { 1, 0, 194, 93, 135, 58, 255, 231, 167, 0, 0, 0 };
            Find("xh").TintLeaves(recipe);
            Assert.Greater(recipe[3], recipe[4]);
            Assert.Less(recipe[7], 231);
            CollectionAssert.AreEqual(new byte[] { 1, 0, 194 }, recipe[..3]);
            CollectionAssert.AreEqual(new byte[] { 0, 0, 0 }, recipe[9..]);
        }
#endif
    }
}
