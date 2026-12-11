// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using Core.Utilities;
    using Dev;
    using NUnit.Framework;

    public sealed class GithubReleaseVersionCacheTests
    {
        private static readonly DateTime StartUtc = new(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc);

        [Test]
        public void ReusesVersionUntilExactly24HoursAfterTheLastAttempt()
        {
            var store = new InMemoryKeyValueStore();

            Assert.That(Check(store, StartUtc, "v0.84", expectedFetch: true), Is.EqualTo("v0.84"));
            Assert.That(Check(store, StartUtc.AddDays(1).AddTicks(-1), "v0.85", expectedFetch: false), Is.EqualTo("v0.84"));
            Assert.That(Check(store, StartUtc.AddDays(1), "v0.85", expectedFetch: true), Is.EqualTo("v0.85"));
            Assert.That(Check(store, StartUtc.AddDays(1).AddMinutes(1), "v0.86", expectedFetch: false), Is.EqualTo("v0.85"));
        }

        [TestCase(null)]
        [TestCase("invalid-tag")]
        public void FailedRefreshKeepsTheLastGoodVersionAndStartsANewInterval(string failedResult)
        {
            var store = new InMemoryKeyValueStore();
            Check(store, StartUtc, "v0.84", expectedFetch: true);

            Assert.That(Check(store, StartUtc.AddDays(1), failedResult, expectedFetch: true), Is.EqualTo("v0.84"));
            Assert.That(Check(store, StartUtc.AddDays(1).AddMinutes(1), "v0.85", expectedFetch: false), Is.EqualTo("v0.84"));
            Assert.That(Check(store, StartUtc.AddDays(2), "v0.85", expectedFetch: true), Is.EqualTo("v0.85"));
        }

        [Test]
        public void InterruptedFirstCheckStillReservesTheInterval()
        {
            var store = new InMemoryKeyValueStore();
            IEnumerator pending = GithubReleaseVersionFetcher.GetCachedReleaseVersionAsync(
                store, "release", StartUtc, complete => Fetch(complete, "v0.84"), _ => { });

            Assert.That(pending.MoveNext(), Is.True);
            Assert.That(Check(store, StartUtc.AddMinutes(1), "v0.84", expectedFetch: false), Is.Null);
            Assert.That(Check(store, StartUtc.AddDays(1), "v0.84", expectedFetch: true), Is.EqualTo("v0.84"));
        }

        [Test]
        public void CorrectedClockStartsANewIntervalAndKeepsTheCachedVersion()
        {
            var store = new InMemoryKeyValueStore();
            Check(store, StartUtc.AddMonths(1), "v0.84", expectedFetch: true);

            Assert.That(Check(store, StartUtc, "v0.85", expectedFetch: false), Is.EqualTo("v0.84"));
            Assert.That(Check(store, StartUtc.AddDays(1).AddTicks(-1), "v0.85", expectedFetch: false), Is.EqualTo("v0.84"));
            Assert.That(Check(store, StartUtc.AddDays(1), "v0.85", expectedFetch: true), Is.EqualTo("v0.85"));
        }

        private static string Check(InMemoryKeyValueStore store, DateTime nowUtc, string fetchedVersion, bool expectedFetch)
        {
            string result = null;
            int callbacks = 0;
            IEnumerator check = GithubReleaseVersionFetcher.GetCachedReleaseVersionAsync(
                store, "release", nowUtc, complete => Fetch(complete, fetchedVersion),
                version =>
                {
                    callbacks++;
                    result = version;
                });

            Assert.That(check.MoveNext(), Is.EqualTo(expectedFetch));
            if (expectedFetch)
            {
                Assert.That(((IEnumerator)check.Current).MoveNext(), Is.False);
                Assert.That(check.MoveNext(), Is.False);
            }

            Assert.That(callbacks, Is.EqualTo(1));
            return result;
        }

        private static IEnumerator Fetch(Action<string> complete, string version)
        {
            if (version != null)
                complete(version);

            yield break;
        }
    }
}
