// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Linq;
    using Core.Contract.Constants;
    using GameSystems.WorldMap;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class WorldMapTests
    {
        [Test]
        public void NativeMapRegionsKeepScriptIndicesAndCurrentCityLookup()
        {
            Assert.That(WorldMapDefinition.Regions.Select(region => region.Id),
                Is.EqualTo(Enumerable.Range(0, WorldMapConstants.WorldMapRegions.Length)));
            foreach (WorldMapRegion region in WorldMapDefinition.Regions)
                Assert.That(WorldMapDefinition.FindCity(region.City.ToLowerInvariant()), Is.EqualTo(region.Id));
            Assert.That(WorldMapDefinition.FindCity("unknown"), Is.EqualTo(-1));
#if PAL3
            Assert.That(WorldMapDefinition.Regions[36].Bounds, Is.EqualTo(new Rect(771, 298, 188, 120)));
            Assert.That(WorldMapDefinition.MapSize, Is.EqualTo(new Vector2(1536, 1024)));
#elif PAL3A
            Assert.That(WorldMapDefinition.Regions[0].Bounds, Is.EqualTo(new Rect(292, 394, 70, 55)));
            Assert.That(WorldMapDefinition.Regions[3].Texture, Is.Null, "Native discarded portal art is absent from the released data");
            Assert.That(WorldMapDefinition.MapSize, Is.EqualTo(new Vector2(800, 600)));
#endif
        }

        [Test]
        public void FlightAdvancesBothAxesAtNativeSpeedAndClampsEachIndependently()
        {
            var flight = new WorldMapFlight();
            flight.Place(0);
            Vector2 start = flight.Position;
#if PAL3
            const int target = 1;
            Assert.That(start, Is.EqualTo(new Vector2(180, 509)));
#elif PAL3A
            const int target = 14;
            Assert.That(start, Is.EqualTo(new Vector2(295, 390)));
#endif
            flight.Begin(target);
            Assert.That(flight.Direction, Is.EqualTo("RD"));
            Assert.That(flight.Step(.5f), Is.False);
            Vector2 delta = flight.Position - start;
            Assert.That(delta, Is.EqualTo(new Vector2(60, 60)), "Diagonal travel uses native axis speeds, not normalized vector speed");
            Assert.That(flight.Step(100), Is.True);
            Vector2 expected = WorldMapDefinition.Regions[target].Point;
#if PAL3A
            expected -= Vector2.one * 32;
#endif
            Assert.That(flight.Position, Is.EqualTo(expected));
            Assert.That(flight.Direction, Is.EqualTo("RU"));
        }

        [Test]
        public void ClosingFlightDiscardsDestinationAndCannotFinishLater()
        {
            var flight = new WorldMapFlight();
            flight.Place(0);
            flight.Begin(1);
            flight.Step(.1f);
            Vector2 position = flight.Position;
            flight.Cancel();
            Assert.That(flight.IsFlying, Is.False);
            Assert.That(flight.Step(100), Is.False);
            Assert.That(flight.Position, Is.EqualTo(position));
            flight.Place(-1);
            Assert.That(flight.Position, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void RevealingAnOffscreenDestinationKeepsMapWithinNativeEdges()
        {
            foreach (WorldMapRegion region in WorldMapDefinition.Regions)
            {
                Vector2 offset = WorldMapDefinition.Reveal(Vector2.zero, region.Bounds);
                Assert.That(offset.x, Is.InRange(0, WorldMapDefinition.MapSize.x - 800));
                Assert.That(offset.y, Is.InRange(0, WorldMapDefinition.MapSize.y - 600));
                Rect visible = new Rect(offset, WorldMapDefinition.ViewSize);
                // The original magic-space sprite extends one pixel past the map's bottom edge.
                Assert.That(visible.Contains(region.Point), Is.True);
            }
        }

        [Test]
        public void ControllerNavigationSkipsHiddenRegionsAndUsesMapDirections()
        {
            foreach (WorldMapRegion origin in WorldMapDefinition.Regions)
                foreach (Vector2 direction in new[] { Vector2.left, Vector2.right, Vector2.up, Vector2.down })
                {
                    int neighbor = WorldMapDefinition.Neighbor(origin.Id, direction,
                        id => id % 2 == 0 && WorldMapDefinition.Regions[id].Texture != null);
                    if (neighbor < 0)
                        continue;
                    Assert.That(neighbor % 2, Is.Zero);
                    Assert.That(Vector2.Dot(WorldMapDefinition.Regions[neighbor].Point - origin.Point, direction), Is.GreaterThan(0));
                }
        }
    }
}
