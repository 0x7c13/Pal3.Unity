// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using NUnit.Framework;
    using Scene.Details;
    using UnityEngine;

    public sealed class ScenePlantTrailTests
    {
        [Test]
        public void ShortRelocationStartsFresh()
        {
            var trail = new ScenePlantTrail();
            trail.Advance(Vector3.zero, .01f);
            trail.Advance(Vector3.right * 2, .01f, relocated: true);
            Assert.That(trail.Middle, Is.EqualTo(trail.Foot));
            Assert.That(trail.Tail, Is.EqualTo(trail.Foot));
        }

        [Test]
        public void ReversingBetweenSamplesRetainsTheTurn()
        {
            var trail = new ScenePlantTrail();
            trail.Advance(Vector3.zero, 0);
            trail.Advance(Vector3.right, .1f);
            trail.Advance(Vector3.zero, .1f);
            Assert.That(trail.Middle.x, Is.GreaterThan(.4f));
        }

        [TestCase(0f, 1f, .35f)]
        [TestCase(.45f, -1f, .6f)]
        [TestCase(2f, 1f, 3.25f)]
        [TestCase(1.2f, -1f, 7.77f)]
        [TestCase(2f, -1f, 31f)]
        public void CombinedMeshesKeepWindAndHeight(float wind, float mode, float height)
        {
            float value = ScenePlantTrail.EncodeMotion(wind, mode, height);
            Assert.That(Mathf.Sign(value), Is.EqualTo(mode));
            float magnitude = Mathf.Abs(value);
            Assert.That((Mathf.Floor(magnitude) - 4) / 512, Is.EqualTo(wind).Within(.001f));
            Assert.That((magnitude - Mathf.Floor(magnitude)) * 32, Is.EqualTo(height).Within(.002f));
            Assert.That(ScenePlantTrail.EncodeMotion(wind, 0, height), Is.EqualTo(wind));
        }

        [Test]
        public void WrappedCellsKeepAllWalkersAndClearTheirHeads()
        {
            var grid = new PlantTrailGrid();
            grid.Clear();
            for (int i = 0; i < 64; i++)
            {
                var trail = new ScenePlantTrail();
                trail.Advance(new Vector3(64 * i - 2, 0, -2), .01f);
                grid.Add(trail);
            }
            int index = (int)grid.Data[63].w;
            for (int i = 63; i >= 0; i--)
            {
                Assert.That(grid.Data[index].x, Is.EqualTo(64 * i - 2));
                index = (int)grid.Data[index].w;
            }
            Assert.That(index, Is.Zero);
            grid.Clear();
            Assert.That(grid.Data[63].w, Is.Zero);
        }

        [Test]
        public void InvalidPositionsCannotEnterTheGridOrShader()
        {
            Assert.IsTrue(ScenePlantTrail.IsValidPosition(Vector3.zero));
            Assert.IsFalse(ScenePlantTrail.IsValidPosition(new Vector3(float.NaN, 0, 0)));
            Assert.IsFalse(ScenePlantTrail.IsValidPosition(new Vector3(0, float.PositiveInfinity, 0)));
            Assert.IsFalse(ScenePlantTrail.IsValidPosition(new Vector3(0, 0, -1e10f)));
        }

        [Test]
        public void LongTrailsVisitEachWrappedCellOnlyOnce()
        {
            var trail = new ScenePlantTrail();
            for (int i = 0; i <= 80; i++)
            {
                trail.Advance(new Vector3(2 * i + 2, 0, 2), .005f);
            }
            var grid = new PlantTrailGrid();
            grid.Clear();
            grid.Add(trail);
            Assert.That(grid.Count, Is.EqualTo(64 + 16 * 3));
        }

        [Test]
        public void PausingPreservesHistoryAndAStallCatchesUp()
        {
            var trail = new ScenePlantTrail();
            trail.Advance(Vector3.zero, 0);
            trail.Advance(Vector3.right, .1f);
            Assert.That(trail.Advance(Vector3.right, 0), Is.False);
            trail.Advance(Vector3.right * 2, .3f);
            Assert.That(trail.Middle.x, Is.EqualTo(4f / 3f).Within(.001f));
            trail.Advance(Vector3.zero, -1f);
            Assert.That(trail.Tail, Is.EqualTo(Vector3.zero));
            trail.Advance(Vector3.right, float.NaN);
            Assert.That(trail.Tail, Is.EqualTo(Vector3.right));
        }

        [TestCase(24)]
        [TestCase(60)]
        [TestCase(120)]
        public void TrailUsesTimeInsteadOfFrames(int fps)
        {
            var trail = new ScenePlantTrail();
            for (int i = 0; i <= fps; i++)
            {
                trail.Advance(Vector3.right * (10f * i / fps), 1f / fps);
            }
            Assert.That(trail.Middle.x, Is.EqualTo(8).Within(.001f));
            Assert.That(trail.Tail.x, Is.EqualTo(6).Within(.001f));
            for (int i = 0; i < fps; i++)
            {
                trail.Advance(trail.Foot, 1f / fps);
            }
            Assert.That(trail.Tail, Is.EqualTo(trail.Foot));
            Assert.That(trail.Advance(trail.Foot, 1f / fps), Is.False);
        }

        [Test]
        public void TurnsRetainTheCornerAndWarpsClearHistory()
        {
            var trail = new ScenePlantTrail();
            trail.Advance(Vector3.zero, 0);
            trail.Advance(Vector3.right * .5f, .1f);
            trail.Advance(Vector3.right, .1f);
            trail.Advance(Vector3.right + Vector3.forward * .5f, .1f);
            trail.Advance(Vector3.right + Vector3.forward, .1f);
            Assert.That(trail.Middle, Is.EqualTo(Vector3.right));
            Assert.That(trail.Tail, Is.EqualTo(Vector3.zero));
            trail.Advance(Vector3.up * 4, .01f);
            Assert.That(trail.Middle, Is.EqualTo(trail.Foot));
            Assert.That(trail.Tail, Is.EqualTo(trail.Foot));
        }
    }
}
