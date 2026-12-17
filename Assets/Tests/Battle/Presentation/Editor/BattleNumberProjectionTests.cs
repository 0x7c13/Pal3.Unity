// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using Battle.Presentation;
    using NUnit.Framework;

    public sealed class BattleNumberProjectionTests
    {
        // Both released ShowDamage/ShowMiss callbacks, with a stub camera
        // projecting the captured world anchor to (400,300), produce these
        // vectors. See Battle-Stage41-Feedback/Numbers/native-number-vectors.json.
        [TestCase(-123, 0, 2f, false, false, 0, 10, 255, 0x3232ff)]
        [TestCase(-123, 0, 2f, false, false, 25, -5, 191, 0x3232ff)]
        [TestCase(-123, 0, 2f, false, false, 50, -20, 128, 0x3232ff)]
        [TestCase(0, 0, 2.5f, false, true, 25, -5, 204, 0x00ff00)]
        [TestCase(0, 0, 2.5f, false, true, 50, -20, 153, 0x00ff00)]
        [TestCase(-10, 1, 2.5f, false, false, 25, -5, 204, 0xfbe0a2)]
        [TestCase(20, 2, 2.5f, false, false, 25, -5, 204, 0xfaa8d5)]
        [TestCase(0, 0, 1f, true, false, 0, 16, 255, 0x32ffff)]
        [TestCase(0, 0, 1f, true, false, 25, 0, 128, 0x32ffff)]
        [TestCase(0, 0, 1f, true, false, 50, -16, 0, 0x32ffff)]
        [TestCase(-1, 16, 3.5f, false, false, 25, -5, 219, 0x32ffff)]
        public void MatchesReleasedNativeVectors(int value, int resource, float duration, bool miss, bool recovery,
            int tick, int baselineOffset, int alpha, int color)
        {
            var projection = new BattleNumberProjection();
            projection.Synchronize(new[] { Number(value, resource, duration, miss, recovery, offset: 9) }, tick);
            BattleNumberFrame frame = projection.Sample().Single();
            Assert.That(frame.OffsetX, Is.EqualTo(resource == 16 ? -23 : -7));
            Assert.That(frame.OffsetY, Is.EqualTo(baselineOffset));
            Assert.That(frame.Alpha, Is.EqualTo(alpha));
            Assert.That(frame.Color, Is.EqualTo((uint)color));
        }

        [Test]
        public void CriticalStyleAppliesOnlyToItsOwnHitInACombo()
        {
            var projection = new BattleNumberProjection();
            projection.Synchronize(new[] { Number(-123, critical: true), Number(-124) }, 1);
            var frames = projection.Sample();
            Assert.That(frames.Single(frame => frame.Text == "-123").Critical, Is.True);
            Assert.That(frames.Single(frame => frame.Text == "-124").Critical, Is.False);
        }

        private static BattleEvent Number(int value = -123, int resource = 0, float duration = 2,
            bool miss = false, bool recovery = false, long tick = 0, float start = 0, int offset = 31, bool critical = false)
        {
            var entry = new BattleEvent();
            void Set(string name, object value) => typeof(BattleEvent).GetProperty(name).SetValue(entry, value);
            Set(nameof(BattleEvent.Kind), BattleEventKind.NumberShown);
            Set(nameof(BattleEvent.Target), "target");
            Set(nameof(BattleEvent.RequestedDelta), value);
            Set(nameof(BattleEvent.Resource), resource);
            Set(nameof(BattleEvent.DurationSeconds), duration);
            Set(nameof(BattleEvent.NumberIsMiss), miss);
            Set(nameof(BattleEvent.NumberIsRecovery), recovery);
            Set(nameof(BattleEvent.Critical), critical);
            Set(nameof(BattleEvent.NumberActivationTick), tick);
            Set(nameof(BattleEvent.NumberStartedTime), start);
            Set(nameof(BattleEvent.NumberOffset), offset);
            Set(nameof(BattleEvent.NumberPosition), new BattleMovementPoint(120, 50, -30));
            return entry;
        }

        [Test]
        public void NativeDamageKeepsItsSignAndAnchorAndRisesThirtyPixelsPerSecond()
        {
            var projection = new BattleNumberProjection();
            BattleEvent entry = Number();
            projection.Synchronize(new[] { entry }, 25);
            BattleNumberFrame frame = projection.Sample().Single();
            Assert.That(frame.Text, Is.EqualTo("-123"));
            Assert.That(frame.Color, Is.EqualTo(0x3232ff));
            Assert.That(frame.Position.X, Is.EqualTo(120));
            Assert.That(frame.Position.Y, Is.EqualTo(50));
            Assert.That(frame.OffsetX, Is.EqualTo(15));
            Assert.That(frame.OffsetY, Is.EqualTo(-5));
            Assert.That(frame.Alpha, Is.EqualTo(191));
            projection.Synchronize(new[] { entry }, 25);
            Assert.That(projection.Sample().Single().OffsetY, Is.EqualTo(frame.OffsetY), "A frozen simulation clock must freeze text.");
            projection.Synchronize(new[] { entry }, 101);
            Assert.That(projection.Sample(), Is.Empty);
        }

        [TestCase(0, 0, true, 0x00ff00)]
        [TestCase(0, 15, true, 0x00ff00)]
        [TestCase(1, -10, false, 0xfbe0a2)]
        [TestCase(2, 20, false, 0xfaa8d5)]
        public void ResourceNumbersUseTheReleasedColorsIncludingCappedHealing(int resource, int value, bool recovery, int color)
        {
            var projection = new BattleNumberProjection();
            projection.Synchronize(new[] { Number(value, resource, 2.5f, recovery: recovery) }, 50);
            BattleNumberFrame frame = projection.Sample().Single();
            Assert.That(frame.Text, Is.EqualTo(value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(frame.Color, Is.EqualTo((uint)color));
            Assert.That(frame.Alpha, Is.EqualTo(153));
        }

        [Test]
        public void NativeMissUsesItsOwnOneSecondThirtyTwoPixelRiseAndCyanColor()
        {
            var projection = new BattleNumberProjection();
            projection.Synchronize(new[] { Number(0, duration: 1, miss: true) }, 25);
            BattleNumberFrame frame = projection.Sample().Single();
            Assert.That(frame.Text, Is.EqualTo("MISS"));
            Assert.That(frame.Color, Is.EqualTo(0x32ffff));
            Assert.That(frame.OffsetY, Is.Zero);
            Assert.That(frame.Alpha, Is.EqualTo(128));
        }

        [Test]
        public void GuCostKeepsTheCostCaptionAndWiderNativeOffset()
        {
            var projection = new BattleNumberProjection("蠱");
            projection.Synchronize(new[] { Number(-1, 16, 3.5f) }, 0);
            BattleNumberFrame frame = projection.Sample().Single();
            Assert.That(frame.Text, Is.EqualTo("蠱 -1"));
            Assert.That(frame.OffsetX, Is.EqualTo(-1));
            Assert.That(frame.Color, Is.EqualTo(0x32ffff));
        }

        [TestCase("文钱")]
        [TestCase("文錢")]
        public void MoneyCostKeepsItsSignUnitAndNativeOffsetAndFadesOverThreeSeconds(string unit)
        {
            var projection = new BattleNumberProjection(moneyUnit: unit);
            var events = new[] { Number(-101, 10, 3f) };
            projection.Synchronize(events, 75);
            BattleNumberFrame frame = projection.Sample().Single();
            Assert.That(frame.Text, Is.EqualTo("-101" + unit));
            Assert.That(frame.Color, Is.EqualTo(0x32ffff));
            Assert.That(frame.OffsetX, Is.EqualTo(-1));
            Assert.That(frame.OffsetY, Is.EqualTo(-35));
            Assert.That(frame.Alpha, Is.EqualTo(128));
            projection.Synchronize(events, 151);
            Assert.That(projection.Sample(), Is.Empty);
        }

        [Test]
        public void ScatterIsStableForRepeatedValuesAcrossRepaintsAndBatchedReplay()
        {
            var events = Enumerable.Range(0, 7).Select(_ => Number()).ToList();
            var projection = new BattleNumberProjection();
            projection.Synchronize(events.Take(3).ToArray(), 0);
            var first = projection.Sample().Select(f => f.Scatter).ToArray();
            projection.Synchronize(events, 1);
            var offsets = projection.Sample().Select(f => f.Scatter).ToArray();
            Assert.That(offsets.Take(3), Is.EqualTo(first));
            Assert.That(offsets.Select(p => p.X).Distinct().Count(), Is.EqualTo(7));
            Assert.That(offsets.Select(p => p.Y).Distinct().Count(), Is.EqualTo(7));
            Assert.That(offsets.All(p => Math.Abs(p.X) <= 1 && Math.Abs(p.Y) <= 1), Is.True);
            Assert.That(offsets.Last(), Is.Not.EqualTo((0f, 0f)));
            projection.Synchronize(events, 4);
            Assert.That(projection.Sample().Select(f => f.Scatter), Is.EqualTo(offsets));
            projection.Clear();
            projection.Synchronize(events, 4);
            Assert.That(projection.Sample().Select(f => f.Scatter), Is.EqualTo(offsets));
        }

        [Test]
        public void LastHitKeepsItsOffsetUntilExpiryAndAnIndependentHitIsCentered()
        {
            var projection = new BattleNumberProjection();
            var events = new List<BattleEvent> { Number() };
            projection.Synchronize(events, 0);
            Assert.That(projection.Sample().Single().Scatter, Is.EqualTo((0f, 0f)));

            events.Add(Number(tick: 50, start: 1));
            projection.Synchronize(events, 50);
            var offset = projection.Sample().Last().Scatter;
            Assert.That(offset, Is.Not.EqualTo((0f, 0f)));
            projection.Synchronize(events, 101);
            Assert.That(projection.Sample().Single().Scatter, Is.EqualTo(offset));
            projection.Clear();
            projection.Synchronize(events, 101);
            Assert.That(projection.Sample().Single().Scatter, Is.EqualTo(offset));

            events.Add(Number(tick: 160, start: 3.2f));
            projection.Synchronize(events, 160);
            Assert.That(projection.Sample().Single().Scatter, Is.EqualTo((0f, 0f)));
        }

        [Test]
        public void FullyTransparentFinalFrameDoesNotTurnANewHitIntoACombo()
        {
            var projection = new BattleNumberProjection();
            projection.Synchronize(new[] { Number(), Number(tick: 100, start: 2) }, 100);
            var frames = projection.Sample();
            Assert.That(frames, Has.Count.EqualTo(2));
            Assert.That(frames[0].Alpha, Is.Zero);
            Assert.That(frames[1].Scatter, Is.EqualTo((0f, 0f)));
        }

        [Test]
        public void ExpiredMissesCannotChangeScatterWhenReplayingInOneBatch()
        {
            var events = new List<BattleEvent> { Number() };
            for (int i = 0; i < 12; i++)
                events.Add(Number(duration: 1, miss: true));
            var live = new BattleNumberProjection();
            live.Synchronize(events, 0);
            live.Synchronize(events, 51);
            Assert.That(live.Sample(), Has.Count.EqualTo(1));

            events.Add(Number(tick: 52, start: 1.04f));
            live.Synchronize(events, 52);
            var replay = new BattleNumberProjection();
            replay.Synchronize(events, 52);
            Assert.That(replay.Sample().Select(frame => frame.Scatter),
                Is.EqualTo(live.Sample().Select(frame => frame.Scatter)));
        }

        [Test]
        public void SimultaneousNumbersStackAndBatchedSteppingPreservesTheirOrder()
        {
            var events = new List<BattleEvent> { Number(), Number(), Number(tick: 10, start: .2f) };
            var projection = new BattleNumberProjection();
            projection.Synchronize(events, 10);
            BattleNumberFrame[] frames = projection.Sample().ToArray();
            Assert.That(frames.Select(frame => frame.OffsetY), Is.EqualTo(new[] { 4, 14, 24 }));
            // Exceeding the cap in one pass resets to 160 before the next pass;
            // it does not cap each number registered within that same pass.
            events = Enumerable.Range(0, 20).Select(_ => Number()).Append(Number(tick: 1)).ToList();
            projection = new BattleNumberProjection();
            projection.Synchronize(events, 1);
            Assert.That(projection.Sample().Last().OffsetY, Is.EqualTo(169));
        }

        [Test]
        public void RepaintAndRewindUseSimulationAgeWithoutKeepingExpiredLabels()
        {
            var projection = new BattleNumberProjection();
            var samples = new List<BattleNumberFrame>();
            var events = new[] { Number(tick: 10, start: .2f) };
            projection.Synchronize(events, 15);
            projection.SampleInto(samples);
            var first = samples.Single();
            Assert.That(first.AgeSeconds, Is.EqualTo(.1f).Within(.001f));
            projection.SampleInto(samples);
            Span<char> text = stackalloc char[16];
            int written = samples.Single().WriteText(text);
            Assert.That(text.Slice(0, written).ToString(), Is.EqualTo(first.Text));
            projection.Synchronize(events, 120);
            projection.SampleInto(samples);
            Assert.That(samples, Is.Empty);
            projection.Synchronize(events, 10);
            projection.SampleInto(samples);
            Assert.That(samples.Single().AgeSeconds, Is.EqualTo(0f).Within(.001f));
        }

        [Test]
        public void MissDoesNotConsumeTheNumericVerticalStack()
        {
            var projection = new BattleNumberProjection();
            projection.Synchronize(new[] { Number(), Number(miss: true), Number() }, 0);
            Assert.That(projection.Sample().Select(frame => frame.OffsetY), Is.EqualTo(new[] { 10, 16, 20 }));
        }

        [TestCase(int.MinValue, 10, "-2147483648文錢")]
        [TestCase(-40, 16, "蠱 -40")]
        [TestCase(int.MaxValue, 1, "2147483647")]
        public void BufferedCaptionsMatchThePublicSnapshot(int value, int resource, string expected)
        {
            var projection = new BattleNumberProjection("蠱", "文錢");
            projection.Synchronize(new[] { Number(value, resource) }, 0);
            var frame = projection.Sample().Single();
            Span<char> buffer = stackalloc char[16];
            int written = frame.WriteText(buffer);
            Assert.That(buffer.Slice(0, written).ToString(), Is.EqualTo(expected));
            Assert.That(frame.Text, Is.EqualTo(expected));
        }

        [Test]
        public void NativeTftUsesContinuousLowBitFirstGlyphBitsAndHalfWidthAscii()
        {
            byte[] bytes = FontBytes();
            int start = 20 + '0' * 50;
            foreach (int pixel in new[] { 0, 19, 20, 399 })
                bytes[start + pixel / 8] |= (byte)(1 << (pixel % 8));
            byte[] alpha = new BattleNumberFont(bytes).GlyphAlpha('0');
            var prepared = BattleNumberFont.ReadGlyphs(bytes, "0蛊");
            Assert.That(prepared['0'], Is.EqualTo(alpha));
            Assert.That(prepared.ContainsKey('蛊'), Is.False);
            Assert.Throws<InvalidDataException>(() => BattleNumberFont.ReadGlyphs(bytes[..^1], "0"));
            Assert.That(alpha.Select((value, index) => (value, index)).Where(pair => pair.value != 0).Select(pair => pair.index),
                Is.EqualTo(new[] { 0, 19, 20, 399 }));
            Assert.That(BattleNumberFont.Advance('0'), Is.EqualTo(10));
            Assert.That(BattleNumberFont.Advance('M'), Is.EqualTo(10));
            Assert.That(BattleNumberFont.Advance('蛊'), Is.EqualTo(20));
            Assert.Throws<InvalidDataException>(() => new BattleNumberFont(bytes[..^1]));
            bytes[8] = 16;
            Assert.Throws<InvalidDataException>(() => new BattleNumberFont(bytes));
        }

        private static byte[] FontBytes()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(0u);
            writer.Write(1u);
            writer.Write(20u);
            writer.Write(1u);
            writer.Write(128);
            writer.Write(new byte[128 * 50]);
            return stream.ToArray();
        }
    }
}
