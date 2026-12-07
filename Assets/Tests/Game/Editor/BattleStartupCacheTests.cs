// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Threading;
    using BattleEditor;
    using GameSystems.Battle;
    using NUnit.Framework;

    public sealed class BattleStartupCacheTests
    {
        private static string DataRoot()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            if (!Directory.Exists(root))
                Assert.Ignore("Original local data unavailable.");
            return root;
        }

        [Test, Category("LocalGameData")]
        public void PreparedDataTransfersOnceAndOutlivesItsStartupOwner()
        {
            string root = DataRoot();
            long before = GC.GetTotalMemory(true);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using var cache = new BattleStartupCache(root, 936, CancellationToken.None);
            Assert.That(cache.Completion.Wait(TimeSpan.FromSeconds(30)), Is.True);
            watch.Stop();
            using BattleData data = cache.TakeData();
            long retained = GC.GetTotalMemory(true) - before;
            TestContext.WriteLine($"startup={watch.Elapsed.TotalMilliseconds:F2}ms metadata={data.PreparedAnimationCount} managedDelta={retained}B");
            Assert.That(data.PreparedAnimationCount, Is.GreaterThan(0));
            var definitions = data.CommonDefinitions;
            Assert.That(definitions.Skills.Count, Is.GreaterThan(0));
            Assert.That(data.CommonDefinitions, Is.SameAs(definitions));
            Assert.That(data.EffectLinkers, Is.SameAs(data.EffectLinkers));
            cache.Dispose();
            Assert.That(data.EffectDefinitions.EffectDefinitions.Length, Is.GreaterThan(0));
            Assert.Throws<ObjectDisposedException>(() => cache.TakeData());
        }

        [Test, Category("LocalGameData")]
        public void RetiredStartupDisposesDataReturnedByAnInFlightWorker()
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            BattleData prepared = null;
            string root = DataRoot();
            using var cache = new BattleStartupCache(_ =>
            {
                prepared = new BattleData(root, 936);
                entered.Set();
                release.Wait();
                return prepared;
            }, CancellationToken.None);
            try
            {
                Assert.That(entered.Wait(TimeSpan.FromSeconds(30)), Is.True);
                cache.Dispose();
            }
            finally
            {
                release.Set();
            }
            Assert.Catch<OperationCanceledException>(() => cache.Completion.GetAwaiter().GetResult());
            Assert.Throws<ObjectDisposedException>(() => _ = prepared.EffectDefinitions);
        }

        [Test]
        public void WorkerFailureIsReportedAndCannotPublishPartialData()
        {
            using var cache = new BattleStartupCache(_ => throw new InvalidDataException("invalid startup table"), CancellationToken.None);
            Assert.Throws<InvalidDataException>(() => cache.Completion.GetAwaiter().GetResult());
            Assert.Throws<InvalidDataException>(() => cache.TakeData());
        }
    }
}
