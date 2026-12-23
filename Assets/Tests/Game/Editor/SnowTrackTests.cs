// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.IO;
    using System.Linq;
    using Newtonsoft.Json.Linq;
    using Engine.Core.Implementation;
    using NUnit.Framework;
    using Scene.Details;
    using UnityEngine;

    public sealed class SnowTrackTests
    {
        [Test]
        public void HeldOpeningPoseKeepsFirstContactUntilMovement()
        {
            int previous = -1;
            for (int i = 0; i < 3; i++)
            {
                previous = SnowTracks.SampleTick(previous, 0, false);
            }
            Assert.That(SnowTracks.Crossing(previous, 0, 0, 500), Is.EqualTo(1));
            previous = SnowTracks.SampleTick(previous, 0, true);
            Assert.That(SnowTracks.Crossing(previous, 80, 0, 500), Is.Negative);
            Assert.That(SnowTracks.SampleTick(-1, 80, false), Is.EqualTo(80));
            Assert.That(SnowTracks.SampleTick(0, 0, false), Is.Zero);
        }

        [TestCase(-1, 0, 0, 1)]
        [TestCase(-1, 79, 0, .0125f)]
        [TestCase(90, 120, 100, .333333f)]
        [TestCase(90, 120, 90, -1)]
        [TestCase(90, 120, 120, 1)]
        [TestCase(480, 20, 0, .5f)]
        [TestCase(480, 20, 10, .75f)]
        [TestCase(480, 20, 400, -1)]
        [TestCase(20, 20, 20, -1)]
        public void SnowContactCrossesOnce(int previous, int current, int tick, float fraction)
        {
            Assert.That(SnowTracks.Crossing(previous, current, tick, 500), Is.EqualTo(fraction).Within(.00001f));
        }

        [Test]
        public void IdleNpcsRetainTheirBaselineWithoutCrowdingOutMovingActors()
        {
            var selected = new SnowTracks.Walker[2];
            int count = 0;
            SnowTracks.KeepNearest(selected, ref count, new SnowTracks.Walker { Id = 5, Distance = 1, Tick = 27 });
            SnowTracks.KeepNearest(selected, ref count, new SnowTracks.Walker { Id = 6, Distance = 2 });
            SnowTracks.KeepNearest(selected, ref count, new SnowTracks.Walker { Id = 7, Distance = 8, Walking = true });
            Assert.That(selected.Single(w => w.Id == 5).Tick, Is.EqualTo(27));
            SnowTracks.KeepNearest(selected, ref count, new SnowTracks.Walker { Id = 8, Distance = 12, Walking = true });
            SnowTracks.KeepNearest(selected, ref count, new SnowTracks.Walker { Id = 9, Distance = .1f });
            Assert.That(selected.Select(w => w.Id), Is.EquivalentTo(new[] { 7, 8 }));
        }

        [TestCase("null")]
        [TestCase("{}")]
        [TestCase("[]")]
        [TestCase("42")]
        [TestCase("'  '")]
        public void BadMaterialNamesAreReportedAsInvalidSnowData(string name)
        {
            var data = JObject.Parse("{'city/room':[2,2,[[0,0]],[" + name + "]]}");
            Assert.Throws<InvalidDataException>(() => SnowCatalog.DecodeMaps(data));
        }

        [Test]
        public void NinthNpcDoesNotEraseTheNearestWalkersPhase()
        {
            var entities = Enumerable.Range(0, 9).Select(_ => new GameEntity()).ToArray();
            try
            {
                var previous = new SnowTracks.Walker[8];
                for (int pass = 0; pass < 3; pass++)
                {
                    var selected = new SnowTracks.Walker[8];
                    int count = 0;
                    for (int i = 0; i < entities.Length; i++)
                    {
                        int j = pass == 2 ? 8 - i : i;
                        var walker = SnowTracks.FindNpc(previous, 10 + j, entities[j]);
                        walker.Distance = 9 - j;
                        SnowTracks.KeepNearest(selected, ref count, walker);
                    }
                    Assert.That(count, Is.EqualTo(8));
                    Assert.That(selected.Select(w => w.Id), Is.EquivalentTo(Enumerable.Range(11, 8)));
                    for (int i = 0; i < count; i++)
                    {
                        if (pass > 0)
                        {
                            Assert.That(selected[i].Tick, Is.EqualTo(90 + selected[i].Id));
                        }
                        selected[i].Tick = 90 + selected[i].Id;
                    }
                    previous = selected;
                }
            }
            finally
            {
                foreach (var entity in entities)
                {
                    Object.DestroyImmediate((GameObject)entity.NativeObject);
                }
            }
        }

        private static Vector3 TexelCentre => new(.5f / SnowTracks.PixelsPerUnit, 0, .5f / SnowTracks.PixelsPerUnit);

        [TestCase(-1)]
        [TestCase(1)]
        public void SnowPrintHasOneContinuousOval(int side)
        {
            // Centre on a texel and check that the mark fades outwards
            // without a second peak or a gap between the ends.
            var print = new SnowTracks.Footprint { Position = TexelCentre };
            SnowTracks.Rasterize(print, Vector2.up, side, .3f, .75f);
            var centre = print.Pixels.Take(print.Count).Where(p => p.X == 0).ToDictionary(p => (int)p.Y, p => p.Mask);
            Assert.That(centre[0], Is.EqualTo(255));
            foreach (int sign in new[] { -1, 1 })
            {
                int end = centre.Keys.Max(y => sign * y);
                Assert.That(end, Is.GreaterThanOrEqualTo(4));
                for (int y = 1; y <= end; y++)
                {
                    Assert.That(centre[sign * y], Is.LessThanOrEqualTo(centre[sign * (y - 1)]));
                }
            }
        }

        [Test]
        public void SoleContoursMirrorAcrossTheDirectionOfTravel()
        {
            var left = new SnowTracks.Footprint { Position = TexelCentre };
            var right = new SnowTracks.Footprint { Position = left.Position };
            SnowTracks.Rasterize(left, Vector2.up, -1, .3f, .75f);
            SnowTracks.Rasterize(right, Vector2.up, 1, .3f, .75f);
            var actual = left.Pixels.Take(left.Count).Select(p => ((int)p.X, p.Y, p.Mask)).ToArray();
            var other = right.Pixels.Take(right.Count).ToArray();
            Assert.That(actual, Is.EquivalentTo(other.Select(p => (-p.X, p.Y, p.Mask))));
            Assert.That(actual, Is.Not.EquivalentTo(other.Select(p => ((int)p.X, p.Y, p.Mask))));
        }

        [Test]
        public void RestampingRetainsVisibleDepthButCannotCopyAnotherFloor()
        {
            const uint previous = 255 | (40 << 8) | (85 << 16);
            Assert.That(SnowTracks.RestampedMask(previous, 80, 0), Is.EqualTo(127));
            Assert.That(SnowTracks.RestampedMask(previous, 160, 0), Is.EqualTo(160));
            Assert.That(SnowTracks.RestampedMask(previous, 80, 10), Is.EqualTo(80));
        }

        [Test]
        public void SnowContactsFollowTheSelectedModelAndClip()
        {
            var table = SnowCatalog.Contacts;
            Assert.That(table["201"]["z3"].Left.Sole.x, Is.Negative);
            Assert.That(table["201"]["z3"].Right.Sole.x, Is.Positive);
            Assert.That(table["101"]["c02"].Duration, Is.Not.EqualTo(table["101"]["c03"].Duration));
#if PAL3
            Assert.That(table["101"]["c03"].Left.Tick, Is.EqualTo(1645));
            Assert.That(table["105"]["c02"].Duration, Is.EqualTo(3201));
            Assert.That(table.ContainsKey("109"), Is.False);
#elif PAL3A
            Assert.That(table["101"]["c03"].Right.Tick, Is.EqualTo(1515));
            Assert.That(table["103"].ContainsKey("c03"), Is.False);
            Assert.That(table.ContainsKey("106"), Is.False);
#endif
        }

        [Test]
        public void SnowPagesMatchEditionAndCoverageSize()
        {
            var maps = SnowCatalog.Maps;
#if PAL3
            Assert.That(maps.Count, Is.EqualTo(8));
#elif PAL3A
            Assert.That(maps.Count, Is.EqualTo(6));
#endif
            Assert.That(SnowCatalog.Read("Snow/Powder", 256 * 256 * 2), Is.Not.Empty);
            Assert.That(maps.Count, Is.Positive);
            foreach (var (key, map) in maps)
            {
                StringAssert.StartsWith("Snow/" + Constants.GameConstants.AppName + "/", map.File);
                Assert.That(map.Materials, Is.Not.Empty);
                int size = map.Width * map.Height * 2;
                byte[] field = SnowCatalog.Read(map.File, size);
                Assert.That(field.Length, Is.EqualTo(size));
                int count = 0;
                for (int i = 0; i < field.Length; i += 2)
                {
                    if (field[i] > 0)
                    {
                        count++;
                        Assert.That(field[i + 1], Is.Positive);
                    }
                }
                Assert.That(count, Is.Positive, key);
            }
        }

        [Test]
        public void SnowDoesNotFollowUnrelatedTerrainOrSeasonVariants()
        {
            var pages = SnowCatalog.Maps;
#if PAL3
            Assert.That(pages.ContainsKey("m04/2"), Is.False);
            Assert.That(pages.ContainsKey("m05/3"), Is.False);
            Assert.That(pages.ContainsKey("m22/6"), Is.False);
            Assert.That(pages["m22/3"].Materials, Does.Not.Contain("13.tga"));
            Assert.That(pages["m22/4"].Materials, Does.Not.Contain("14.tga"));
            var terraces = pages["m08/1b"];
            Assert.That(terraces.Lower, Is.Not.EqualTo(terraces.Upper));
            Assert.That(pages["q15/q15"].Materials, Does.Contain("lu-2.tga"));
#elif PAL3A
            Assert.That(pages.ContainsKey("q02/q"), Is.False);
            Assert.That(pages.ContainsKey("q02/ys"), Is.False);
            Assert.That(pages.ContainsKey("m06/1"), Is.False);
            Assert.That(pages["q02/qs"].Materials, Does.Contain("lu.tga"));
            Assert.That(pages["q02/qs"].Materials, Does.Not.Contain("qiao.tga"));
            Assert.That(pages["m06/2"].Materials, Does.Not.Contain("m06_2_01.tga"));
#endif
        }
    }
}
