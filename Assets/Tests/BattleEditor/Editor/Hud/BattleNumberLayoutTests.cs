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
        public void MissDriftsFromLowerLeftToUpperRightThroughoutItsLifetime()
        {
            var anchor = new Vector2(400, 300);
            Rect path = BattlePreview.MissPath(anchor, 0, 1);
            Vector2 previous = BattlePreview.MissBounds(path, 0, 1).center;
            Vector2 start = previous;
            Assert.That(start.x, Is.LessThan(anchor.x));
            Assert.That(start.y - anchor.y, Is.InRange(10f, 16f));
            for (int tick = 1; tick <= 50; tick++)
            {
                Rect glyph = BattlePreview.MissBounds(path, tick / 50f, 1);
                Assert.That(glyph.xMax, Is.LessThanOrEqualTo(path.xMax + .001f));
                Assert.That(glyph.yMin, Is.GreaterThanOrEqualTo(path.yMin - .001f));
                Vector2 next = glyph.center;
                Assert.That(next.x, Is.GreaterThan(previous.x));
                Assert.That(next.y, Is.LessThan(previous.y));
                previous = next;
            }
            Assert.That(previous.x, Is.GreaterThan(anchor.x));
            Assert.That(previous.x - start.x, Is.LessThan(30f));
            Assert.That(start.y - previous.y, Is.LessThan(24f));
        }

        [TestCase(1f, 300f)]
        [TestCase(1.5f, 300f)]
        [TestCase(1.8f, 411.59256f)] // Fractional screen projection at 1920 x 1080.
        [TestCase(1.8f, 160f)]
        [TestCase(1.8f, 10f, true)]
        public void RepeatedMissesSharePartOfTheLetterHeight(float scale, float y, bool below = false)
        {
            var anchor = new Vector2(400, y);
            var safe = new Rect(0, 0, 800 * scale, 600 * scale);
            var path = BattlePreview.MissPath(anchor, 0, scale);
            var placed = new List<BattlePreview.NumberGroup>();
            Rect previous = default;
            for (int i = 0; i < 3; i++)
            {
                Rect row = BattlePreview.PlaceNumber(path, anchor, safe, scale, placed, i, miss: true);
                Rect glyph = BattlePreview.MissBounds(row, 0, scale);
                if (i > 0)
                {
                    float spacing = below ? glyph.y - previous.y : previous.y - glyph.y;
                    Assert.That(spacing, Is.InRange(glyph.height * .45f, glyph.height * .8f));
                    Assert.That(previous.Overlaps(glyph), Is.True);
                }
                placed.Add(new BattlePreview.NumberGroup { Anchor = anchor, Bounds = row, Miss = true });
                previous = glyph;
            }
        }

        [Test]
        public void NearbyDamageCannotSwitchMissRowsMidFlight()
        {
            var safe = new Rect(0, 0, 800, 600);
            var anchor = new Vector2(400, 300);
            Rect path = BattlePreview.MissPath(anchor, 0, 1);
            var placed = new List<BattlePreview.NumberGroup>();
            Rect Place(float age)
            {
                placed.Clear();
                Vector2 target = anchor - Vector2.up * 40;
                var hit = new Rect(0, 0, 84, 24) { center = target - Vector2.up * BattlePreview.DamageLift(age) };
                var group = new BattlePreview.NumberGroup { Anchor = target, Bounds = hit };
                group.IncludeHit(hit.size, BattlePreview.LaunchOffset(age), false);
                group.Place(safe, 1, placed, 0);
                placed.Add(group);
                return BattlePreview.PlaceNumber(path, anchor, safe, 1, placed, 1, miss: true);
            }
            Assert.That(Place(.14f), Is.EqualTo(Place(.12f)));
        }

        [Test]
        public void DamageStrikesQuicklySettlesThenAcceleratesAsItFades()
        {
            float Lift(float age) => BattlePreview.DamageLift(age) - BattlePreview.LaunchOffset(age);

            Assert.That(Lift(0), Is.EqualTo(38));
            Assert.That(Lift(.1f) - Lift(0), Is.GreaterThan(15));
            Assert.That(Lift(.4f) - Lift(.3f), Is.LessThan(2));
            Assert.That(Lift(1.9f) - Lift(1.8f), Is.GreaterThan(4));
            Assert.That(BattlePreview.LaunchOffset(.25f), Is.Zero);
            Assert.That(BattlePreview.ImpactScale(0), Is.GreaterThan(1));
            Assert.That(BattlePreview.ImpactScale(.12f), Is.LessThan(1));
            Assert.That(BattlePreview.ImpactScale(.24f), Is.EqualTo(1).Within(.001f));
        }

        [Test]
        public void FirePoisonDoesNotCoverEquipmentRecoveryAtRoundStart()
        {
            // ProcessRounds publishes fire poison first, then the jade pendant's
            // recovery. The newer green brush number gets placed first.
            var safe = new Rect(0, 0, 800, 600);
            var anchor = new Vector2(400, 300);
            var placed = new List<BattlePreview.NumberGroup>();
            Rect Place()
            {
                var hit = new Rect(0, 0, 64, 21 * BattlePreview.ImpactScale(0)) { center = anchor - Vector2.up * BattlePreview.DamageLift(0) };
                var group = new BattlePreview.NumberGroup { Anchor = anchor, Bounds = hit };
                float launch = BattlePreview.LaunchOffset(0);
                group.IncludeHit(hit.size, launch, false);
                group.Place(safe, 1, placed, placed.Count);
                placed.Add(group);
                hit.center = group.HitCenter(default, launch);
                return hit;
            }
            Rect recovery = Place();
            Rect poison = Place();
            Assert.That(poison.yMax, Is.LessThanOrEqualTo(recovery.yMin - 3 + .001f));
        }

        [Test]
        public void ANewHitKeepsTheOlderCriticalInBoundsWithoutRelaunchingIt()
        {
            var front = new Rect(200, 250, 60, 24);
            var group = new BattlePreview.NumberGroup { Bounds = front };
            float launch = BattlePreview.LaunchOffset(0);
            group.IncludeHit(front.size, launch, true);
            group.IncludeHit(new Vector2(80, 31), 0, true);
            group.Place(new Rect(0, 0, 800, 600), 1, new List<BattlePreview.NumberGroup>(), 0);
            Assert.That(group.HitCenter(default, 0).y, Is.EqualTo(front.center.y).Within(.001f));
            Assert.That(group.HitCenter(default, launch).y, Is.EqualTo(front.center.y + launch).Within(.001f));
            Assert.That(group.HitCenter((1, 1), launch).y + 15.5f, Is.EqualTo(group.Bounds.yMax).Within(.001f));
            Assert.That(group.HitCenter((-1, -1), 0).y - 15.5f, Is.EqualTo(group.Bounds.yMin).Within(.001f));
        }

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
            Rect group = BattlePreview.ComboBounds(front, true);
            Assert.That(group.height, Is.LessThan(front.height * 3));
            Assert.That(group.width, Is.LessThan(front.width * 2));
            Assert.That(BattlePreview.ComboBounds(front, false), Is.EqualTo(front));
            Assert.That(BattlePreview.ComboCenter(front, default), Is.EqualTo(front.center));
            foreach (int x in new[] { -1, 1 })
            {
                foreach (int y in new[] { -1, 1 })
                {
                    Rect hit = front;
                    hit.center = BattlePreview.ComboCenter(group, (x, y));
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
