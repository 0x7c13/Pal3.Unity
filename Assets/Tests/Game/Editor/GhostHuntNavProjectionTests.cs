// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using Core.DataReader;
    using Core.DataReader.Nav;
    using Core.Primitives;
    using MiniGames;
    using NUnit.Framework;

    public sealed class GhostHuntNavProjectionTests
    {
        [Test]
        public void MissFallbackKeepsTheQuotientAndAxisArithmeticUntilItsFinalSingleSpill()
        {
            // Independent exact-rational evaluation of the original caller's
            // FP sequence gives44B57FFF. An intermediate Single gives44B58000.
            var eye = new GameBoxVector3(.6551008224487305f, 630.69091796875f, 0f);
            var sample = new GameBoxVector3(.8232242465019226f, 630.6178588867188f, 0f);
            GameBoxVector3 actual = GhostHuntNavProjection.FallbackTarget(eye, .75f, -.75f, (x, y) =>
            {
                Assert.That(x, Is.Zero);
                Assert.That(y, Is.Zero);
                return sample;
            });
            Assert.That(BitConverter.SingleToInt32Bits(actual.X), Is.EqualTo(unchecked((int)0x44b57fff)));
            Assert.That((int)(actual.X / 12f), Is.EqualTo(120),
                "Premature Single quotient/product produces X1452, crossing into tile121.");
        }

        [Test]
        public void ASlopedNavigationFaceReturnsItsActualHeightRatherThanTheZeroPlane()
        {
            var projection = Projection(new(-4, 0, -4), new(4, 4, -4), new(0, 2, 4));
            Assert.That(projection.TryHit(new(1, 10, 0), new(0, -1, 0), out var hit), Is.True);
            Position(hit.Position, new(1, 2.5f, 0));
        }

        [Test]
        public void TheNearestFaceWinsEvenWhenTheFarFaceWasStoredFirst()
        {
            var projection = Projection(new(-4, 0, -4), new(4, 0, -4), new(0, 0, 4),
                new(-4, 4, -4), new(4, 4, -4), new(0, 4, 4));
            Assert.That(projection.TryHit(new(0, 10, 0), new(0, -1, 0), out var hit), Is.True);
            Position(hit.Position, new(0, 4, 0));
            Assert.That(hit.SourceFaceIndex, Is.EqualTo(1));
            Assert.That(hit.Distance, Is.EqualTo(6));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BothWindingsIncludeTheSharedDiagonalBoundary(bool reverse)
        {
            NavMeshData data = Layer(new(0, 0, 0), new(2, 0, 0), new(0, 0, 2));
            if (reverse)
                data.NativeGameBoxTriangleIndices = new ushort[] { 1, 0, 2 };
            var projection = new GhostHuntNavProjection(data);
            Assert.That(projection.TryHit(new(1, 10, 1), new(0, -1, 0), out var hit), Is.True);
            Position(hit.Position, new(1, 0, 1));
        }

        [Test]
        public void SourceParallelBoxBranchAndTriangleAllowTheAxisRayHitBehindItsOrigin()
        {
            // This is P-source compatibility, not a standard positive-t ray.
            var projection = Projection(new(0, 0, 0), new(2, 0, 0), new(0, 0, 2));
            Assert.That(projection.TryHit(new(1, -10, 1), new(0, -1, 0), out var hit), Is.True);
            Position(hit.Position, new(1, 0, 1));
            Assert.That(hit.Distance, Is.EqualTo(10));
        }

        [Test]
        public void ANodeOwnFacePrecedesItsEarlierInputChildFaceWhenDistancesTie()
        {
            // The first tiny triangle descends; the later 200-wide triangle
            // remains in root (root width 224, half 112). Both hit at zero.
            var projection = Projection(new(-1, 0, -1), new(1, 0, -1), new(0, 0, 1),
                new(-100, 0, -100), new(100, 0, -100), new(0, 0, 100));
            Assert.That(projection.TryHit(new(0, 10, 0), new(0, -1, 0), out var hit), Is.True);
            Assert.That(hit.SourceFaceIndex, Is.EqualTo(1), "Flattening the original input order would choose face zero.");
        }

        [Test]
        public void RootChildZeroPrecedesOtherQuadrantsRegardlessOfInputFaceOrder()
        {
            // Four triangles share the origin vertex; their centers put them
            // into root children 2,3,1,0 in that input order.
            var projection = Projection(
                new(0, 0, 0), new(-2, 0, 0), new(-2, 0, 2),
                new(0, 0, 0), new(2, 0, 0), new(2, 0, 2),
                new(0, 0, 0), new(-2, 0, 0), new(-2, 0, -2),
                new(0, 0, 0), new(2, 0, 0), new(2, 0, -2));
            Assert.That(projection.TryHit(new(0, 10, 0), new(0, -1, 0), out var hit), Is.True);
            Assert.That(hit.SourceFaceIndex, Is.EqualTo(3));
        }

        [Test]
        public void SourceBuffersAreCopiedAndOnlyFaceLayerZeroIsQueried()
        {
            NavMeshData first = Layer(new(-4, 2, -4), new(4, 2, -4), new(0, 2, 4));
            NavMeshData second = Layer(new(-4, 4, -4), new(4, 4, -4), new(0, 4, 4));
            var nav = new NavFile(Array.Empty<NavLayer>(), new[] { first, second });
            var projection = new GhostHuntNavProjection(nav);
            first.GameBoxVertices[0] = new(800, 800, 800);
            first.NativeGameBoxTriangleIndices[0] = 2;
            Assert.That(projection.TryHit(new(0, 10, 0), new(0, -1, 0), out var hit), Is.True);
            Position(hit.Position, new(0, 2, 0));
        }

        [Test]
        public void MissingRawIndicesCannotSilentlyFallBackToDisplayWinding()
        {
            NavMeshData data = Layer(new(0, 0, 0), new(2, 0, 0), new(0, 0, 2));
            data.NativeGameBoxTriangleIndices = null;
            Assert.Throws<ArgumentException>(() => new GhostHuntNavProjection(data));
        }

        [Test]
        public void ReaderPreservesTheOriginalWordsWhileItsDisplayFaceFlipsUpward()
        {
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, System.Text.Encoding.ASCII, leaveOpen: true))
            {
                writer.Write(new byte[] { (byte)'N', (byte)'A', (byte)'V', 0 });
                writer.Write((byte)1);
                writer.Write((byte)1);
                writer.Write((uint)14);
                writer.Write((uint)54);
                foreach (float value in new[] { 2f, 0f, 2f, 0f, 0f, 0f })
                    writer.Write(value);
                writer.Write(1);
                writer.Write(1);
                writer.Write(0f);
                writer.Write((byte)7);
                writer.Write((byte)0);
                writer.Write((ushort)0);
                writer.Write((ushort)3);
                writer.Write((ushort)1);
                foreach (float value in new[] { 0f, 0f, 0f, 2f, 0f, 0f, 0f, 0f, 2f })
                    writer.Write(value);
                foreach (ushort index in new ushort[] { 0, 1, 2 })
                    writer.Write(index);
            }
            using var reader = new SafeBinaryReader(bytes.ToArray());
            NavMeshData data = new NavFileReader().Read(reader, 936).MeshData[0];
            CollectionAssert.AreEqual(new ushort[] { 0, 1, 2 }, data.NativeGameBoxTriangleIndices);
            CollectionAssert.AreEqual(new[] { 1, 0, 2 }, data.GameBoxTriangles);
        }

        [TestCase(.75f, -.75f, 0f, 0f)]
        [TestCase(1f, -1f, 1f, -1f)]
        [TestCase(1.75f, -2.75f, 1f, -2f)]
        public void MissFallbackReprojectsTruncatedNdcWithoutClamping(float x, float y, float expectedX, float expectedY)
        {
            int calls = 0;
            var projection = new GhostHuntNavProjection(Layer());
            GameBoxVector3 point = projection.ProjectTarget(new(0, 10, 0), new(0, 10, 0), new(0, -1, 0), x, y, (sx, sy) =>
            {
                calls++;
                Assert.That(sx, Is.EqualTo(expectedX));
                Assert.That(sy, Is.EqualTo(expectedY));
                return new(sx, 9, sy);
            });
            Assert.That(calls, Is.EqualTo(1));
            Position(point, new(expectedX * 10, 0, expectedY * 10));
        }

        [Test]
        public void MissFallbackKeepsTheOriginalLineIntersectionWithANegativeParameter()
        {
            GameBoxVector3 point = GhostHuntNavProjection.FallbackTarget(new(0, 10, 0), .5f, -.5f,
                (_, _) => new(2, 20, 4));
            Position(point, new(-2, 0, -4));
        }

        [TestCase(0f, false)]
        [TestCase(.00005f, false)]
        [TestCase(-.00005f, false)]
        [TestCase(.000050000006f, true)]
        public void MissFallbackUsesTheStrictParallelThreshold(float directionY, bool intersects)
        {
            GameBoxVector3 point = GhostHuntNavProjection.FallbackTarget(new(2, 0, 3), 0, 0,
                (_, _) => new(7, directionY, 11));
            Position(point, intersects ? new(2, 0, 3) : default);
        }

        [Test]
        public void SuccessfulNavHitDoesNotInvokeTheFallbackCameraProjection()
        {
            var projection = Projection(new(-4, 2, -4), new(4, 2, -4), new(0, 2, 4));
            GameBoxVector3 point = projection.ProjectTarget(new(0, 10, 0), new(0, 10, 0), new(0, -1, 0),
                .25f, -.25f, (_, _) => throw new InvalidOperationException("Fallback must not run on hit."));
            Position(point, new(0, 2, 0));
        }

        private static GhostHuntNavProjection Projection(params GameBoxVector3[] vertices) => new(Layer(vertices));

        private static NavMeshData Layer(params GameBoxVector3[] vertices)
        {
            var raw = new ushort[vertices.Length];
            for (int i = 0; i < raw.Length; i++)
                raw[i] = checked((ushort)i);
            return new NavMeshData
            {
                GameBoxVertices = vertices,
                NativeGameBoxTriangleIndices = raw,
                GameBoxTriangles = Array.Empty<int>()
            };
        }

        private static void Position(GameBoxVector3 actual, GameBoxVector3 expected)
        {
            Assert.That(actual.X, Is.EqualTo(expected.X).Within(.000001f));
            Assert.That(actual.Y, Is.EqualTo(expected.Y).Within(.000001f));
            Assert.That(actual.Z, Is.EqualTo(expected.Z).Within(.000001f));
        }
    }
}
#endif
