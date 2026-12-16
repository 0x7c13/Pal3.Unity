// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System.Collections.Generic;
    using Battle.Presentation;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class BattleNumberLayoutTests
    {
        [Test]
        public void NearTheTopAnOlderHitKeepsItsRowAsTheNewerHitRises()
        {
            var safe = new Rect(0, 0, 800, 600);
            var anchor = new Vector2(210, 112);
            var other = new Vector2(151, 103);
            var placed = new List<BattlePreview.NumberGroup>();
            Rect last = default;
            for (int rise = 0; rise <= 65; rise++)
            {
                placed.Clear();
                var incoming = new Rect(170, 67 - rise, 80, 34);
                Rect first = BattlePreview.PlaceNumber(incoming, anchor, safe, 1, placed, placed.Count);
                placed.Add(new BattlePreview.NumberGroup { Anchor = anchor, Bounds = first });
                Rect adjacent = BattlePreview.PlaceNumber(new Rect(111, 58 - rise, 80, 34), other, safe, 1, placed, placed.Count);
                Assert.That(adjacent.xMax, Is.LessThan(first.xMin));
                placed.Add(new BattlePreview.NumberGroup { Anchor = other, Bounds = adjacent });
                Rect older = BattlePreview.PlaceNumber(incoming, anchor, safe, 1, placed, placed.Count);
                Assert.That(older.yMin, Is.GreaterThan(first.yMax));
                Assert.That(older.Overlaps(adjacent), Is.False);
                if (rise > 0)
                    Assert.That(Vector2.Distance(older.center, last.center), Is.LessThanOrEqualTo(1));
                last = older;
            }
        }

        [Test]
        public void ComboOverlapsInAllDirectionsWithinOneFixedArea()
        {
            var front = new Rect(120, 280, 54, 25);
            Rect group = BattlePreview.ComboBounds(front, 7);
            Assert.That(group.height, Is.LessThan(front.height * 3));
            Assert.That(group.width, Is.LessThan(front.width * 2));
            Assert.That(BattlePreview.ComboBounds(front, 2), Is.EqualTo(group));
            Assert.That(BattlePreview.ComboBounds(front, 30), Is.EqualTo(group));
            Assert.That(BattlePreview.ComboCenter(front, 1, (1, 1)), Is.EqualTo(front.center));
            foreach (int x in new[] { -1, 1 })
            {
                foreach (int y in new[] { -1, 1 })
                {
                    Rect hit = front;
                    hit.center = BattlePreview.ComboCenter(group, 7, (x, y));
                    Assert.That((hit.center.x - front.center.x) * x, Is.Positive);
                    Assert.That((hit.center.y - front.center.y) * y, Is.Positive);
                    Assert.That(hit.Overlaps(front), Is.True);
                    Assert.That(hit.xMin, Is.GreaterThanOrEqualTo(group.xMin));
                    Assert.That(hit.yMin, Is.GreaterThanOrEqualTo(group.yMin));
                    Assert.That(hit.xMax, Is.LessThanOrEqualTo(group.xMax));
                    Assert.That(hit.yMax, Is.LessThanOrEqualTo(group.yMax));
                }
            }
        }

        [TestCase(0, true)]
        [TestCase(0, false)]
        [TestCase(1, false)]
        [TestCase(2, false)]
        [TestCase(10, false)]
        [TestCase(16, false)]
        public void EnhancedCaptionsRiseFromTheirInitialStackPosition(int resource, bool miss)
        {
            var entry = new Battle.BattleEvent();
            void Set(string name, object value) => typeof(Battle.BattleEvent).GetProperty(name).SetValue(entry, value);
            Set(nameof(entry.Kind), Battle.BattleEventKind.NumberShown);
            Set(nameof(entry.Target), "target");
            Set(nameof(entry.NumberIsMiss), miss);
            Set(nameof(entry.NumberIsRecovery), resource == 0 && !miss);
            Set(nameof(entry.Resource), resource);
            Set(nameof(entry.DurationSeconds), 1f);
            var projection = new BattleNumberProjection();
            var events = new[] { entry };
            projection.Synchronize(events, 0);
            float start = BattlePreview.CaptionOffset(projection.Sample()[0]).y;
            Assert.That(start, Is.EqualTo(miss ? -48 : -42));
            projection.Synchronize(events, 25);
            Assert.That(BattlePreview.CaptionOffset(projection.Sample()[0]).y, Is.EqualTo(start - (miss ? 16 : 15)));
        }

        [TestCase(2100, 900)]
        [TestCase(800, 600)]
        [TestCase(1200, 600)]
        [TestCase(800, 800)]
        public void NumberPlacementUsesTheWorldProjectionAndUniformSafeAreaScale(int width, int height)
        {
            var viewport = new BattleHudViewport(new Rect(43, 27, width, height), new Vector4(31, 17, 29, 23));
            var point = new Vector2(43 + width * .4f, 27 + height * .3f);
            var frame = new BattleNumberFrame("-123", default, -16, 10, 0x3232ff, 255);
            Rect bounds = BattlePreview.NumberBounds(frame, point, viewport);
            Assert.That(bounds.x, Is.EqualTo(point.x - 16 * viewport.Scale));
            Assert.That(bounds.y, Is.EqualTo(point.y - 10 * viewport.Scale));
            Assert.That(bounds.width, Is.EqualTo(40 * viewport.Scale));
            Assert.That(bounds.height, Is.EqualTo(20 * viewport.Scale));
            Assert.That(viewport.SafeRect.Contains(bounds.min), Is.True);
            Assert.That(viewport.SafeRect.Contains(bounds.max), Is.True);
        }
    }
}
