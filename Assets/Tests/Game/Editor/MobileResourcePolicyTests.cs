// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Scene;
    using Engine.Core.Implementation;
    using Engine.Services;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class MobileResourcePolicyTests
    {
        [TestCase("Q01", SceneType.OutDoor, SceneType.InDoor, "room", false)]
        [TestCase("q01", SceneType.InDoor, SceneType.OutDoor, "street", false)]
        [TestCase("q01", SceneType.InDoor, SceneType.InDoor, "room", false)]
        [TestCase("q01", SceneType.OutDoor, SceneType.OutDoor, "street", true)]
        [TestCase("q01", SceneType.Maze, SceneType.Maze, "SAME", false)]
        [TestCase("q01", SceneType.Maze, SceneType.Maze, "other", true)]
        [TestCase("q02", SceneType.InDoor, SceneType.InDoor, "same", true)]
        public void SceneCollectionAccountsForModelReuseAndCityChanges(
            string city, SceneType from, SceneType to, string model, bool full)
        {
            var previous = new ScnSceneInfo { CityName = "q01", SceneType = from, Model = "same" };
            var next = new ScnSceneInfo { CityName = city, SceneType = to, Model = model };
            Assert.That(SceneManager.RequiresFullCollection(previous, next), Is.EqualTo(full));
        }

        [Test]
        public void SceneCollectionIsExcludedOnlyFromTheCurrentUploadSample()
        {
            var policy = new MobileResourcePolicy(8192);
            policy.BeginLoad(0);
            policy.EndLoad(1000, 1);
            policy.ExcludeCollectionTime(.02);
            policy.Sample(1.16);
            Assert.That(policy.Observing, Is.True);
            policy.Sample(1.67);
            Assert.That(policy.BudgetBytes, Is.GreaterThan(0));
        }

        [Test]
        public void FastUploadsSmallLoadsAndInterruptedSamplesKeepOriginalBehavior()
        {
            var policy = new MobileResourcePolicy(8192);
            policy.BeginLoad(0);
            policy.EndLoad(1000, 1);
            policy.Sample(1.016);
            policy.Sample(1.033);
            policy.Sample(2);
            policy.BeginLoad(1000);
            policy.EndLoad(1001, 3);
            policy.Sample(4);
            policy.BeginLoad(1001);
            policy.EndLoad(1500, 5);
            policy.Cancel();
            policy.Sample(8);
            Assert.That(policy.BudgetBytes, Is.Zero);
            policy.BeginLoad(1500);
            policy.EndLoad(2100, 9);
            Assert.That(policy.Observing, Is.True);
            policy.OnLowMemory();
            Assert.That(policy.Observing, Is.False);
            Assert.That(policy.BudgetBytes, Is.Zero);
        }

        [TestCase(0, 0)]
        [TestCase(2048, 0)]
        [TestCase(4096, 42)]
        [TestCase(16384, 120)]
        public void SlowSecondFrameEnablesBoundedReuseUntilMemoryPressure(int ram, int budget)
        {
            var policy = new MobileResourcePolicy(ram);
            policy.BeginLoad(20);
            policy.EndLoad(900, 1);
            policy.Sample(1.02);
            policy.Sample(1.55);
            Assert.That(policy.BudgetBytes, Is.EqualTo(budget * 1024L * 1024));
            Assert.That(policy.TransitionBudgetBytes, Is.EqualTo(policy.BudgetBytes * 2));
            policy.OnLowMemory();
            Assert.That(policy.BudgetBytes, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DestroyedTextureCanBeReplacedWithoutEvictingItsReplacement(bool retired)
        {
            var cache = new TextureCache();
            try
            {
                var stale = new UnityTexture2D(new Texture2D(4, 4));
                cache.Add("world", stale, false);
                if (retired)
                    cache.RetireWhere(_ => true, 4096);

                Object.DestroyImmediate((Texture2D)stale.NativeObject);
                Assert.That(cache.TryGet("world", out _), Is.False);
                var replacement = new UnityTexture2D(new Texture2D(4, 4));
                cache.Add("world", replacement, false);
                cache.TrimUnused();
                Assert.That(cache.TryGet("world", out var current), Is.True);
                Assert.That(current.texture, Is.SameAs(replacement));
            }
            finally
            {
                cache.DisposeAll();
            }
        }

        [Test]
        public void RetirementNeverDestroysActiveOrReacquiredTextures()
        {
            var cache = new TextureCache();
            try
            {
                foreach (string key in new[] { "hud", "a", "b", "c" })
                    cache.Add(key, new UnityTexture2D(new Texture2D(4, 4)), false);
                cache.RetireWhere(key => key == "a", 4096);
                cache.RetireWhere(key => key == "b", 4096);
                Assert.That(cache.TryGet("B", out var active), Is.True);
                cache.RetireWhere(key => key == "c", 1200);
                Assert.That(cache.TryGet("a", out _), Is.False);
                cache.TrimUnused();
                Assert.That(cache.TryGet("c", out _), Is.False);
                Assert.That(cache.TryGet("hud", out _), Is.True);
                Assert.That(active.texture.IsNativeObjectDisposed, Is.False);
                cache.RetireWhere(key => key == "b", 4096);
                cache.DisposeWhere(key => key == "b");
                cache.TrimUnused();
                Assert.That(active.texture.IsNativeObjectDisposed, Is.True);
            }
            finally
            {
                cache.DisposeAll();
            }
        }

        [Test]
        public void ReturningSceneReclaimsItsTexturesBeforeTheBudgetShrinks()
        {
            var cache = new TextureCache();
            try
            {
                const long budget = 1200;
                cache.Add("street", new UnityTexture2D(new Texture2D(4, 4)), false);
                cache.RetireWhere(_ => true, budget);
                cache.Add("maze", new UnityTexture2D(new Texture2D(4, 4)), false);
                cache.RetireWhere(_ => true, 2 * budget);
                Assert.That(cache.TryGet("street", out var street), Is.True);
                cache.TrimUnused(budget);
                Assert.That(cache.TryGet("maze", out _), Is.True);
                Assert.That(street.texture.IsNativeObjectDisposed, Is.False);
            }
            finally
            {
                cache.DisposeAll();
            }
        }

        [Test]
        public void ModerateStallsMustRepeatOnConsecutiveLargeLoads()
        {
            var policy = new MobileResourcePolicy(8192);
            void Load(double interval)
            {
                policy.BeginLoad(0);
                policy.EndLoad(500, 1);
                policy.Sample(1 + interval);
                policy.Sample(1 + interval + .016);
            }

            Load(.2);
            Load(.016);
            Load(.2);
            Assert.That(policy.BudgetBytes, Is.Zero);
            Load(.2);
            Assert.That(policy.BudgetBytes, Is.Positive);
        }
    }
}
