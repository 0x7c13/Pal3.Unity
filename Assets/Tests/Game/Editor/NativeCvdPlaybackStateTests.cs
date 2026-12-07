// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using Camera;
    using Core.DataReader;
    using Core.DataReader.Cvd;
    using Core.Primitives;
    using NUnit.Framework;
    using Rendering.Renderer;

    public sealed class NativeCvdPlaybackStateTests
    {
        [Test]
        public void ShortChildrenWrapIndependentlyAndTheirMessagesDoNotCompleteTheRoot()
        {
            var state = new NativeCvdPlaybackState(4f, 1f, 0f, 2f);
            state.Update(1.25d);
            Assert.That(state.RootTime, Is.EqualTo(1.25d));
            Assert.That(state.GetNodeSample(0).MeshTime, Is.EqualTo(1.25f));
            Assert.That(state.GetNodeSample(1).MeshTime, Is.EqualTo(.25f));
            Assert.That(state.GetNodeSample(2).MeshTime, Is.EqualTo(1.25f));
            Assert.That(state.ConsumeIsOver(), Is.False);
            state.Update(2.75d);
            Assert.That(state.LoopPast, Is.EqualTo(1));
            Assert.That(state.ConsumeIsOver(), Is.True);
        }

        [Test]
        public void MultipleLoopsProduceOneMessageWhileResetRetainsPendingMessages()
        {
            var state = new NativeCvdPlaybackState(1f);
            state.Update(3.25d);
            Assert.That(state.LoopPast, Is.EqualTo(3));
            Assert.That(state.RootTime, Is.EqualTo(.25d));
            state.Reset(0f);
            Assert.That(state.ConsumeIsOver(), Is.True);
            Assert.That(state.ConsumeIsOver(), Is.False, "One callback crossing three loops pushes only one message.");
        }

        [Test]
        public void SevenSlotQueueRejectsNewMessagesRatherThanOverwritingOldOnes()
        {
            var state = new NativeCvdPlaybackState(1f);
            for (int i = 0; i < 7; i++)
                Assert.That(state.PushRootMessage(false), Is.True);
            Assert.That(state.PushRootMessage(true), Is.False);
            state.Update(1d);
            state.Reset(0f);
            Assert.That(state.ConsumeIsOver(), Is.False, "The over event was refused by the full native ring.");
            Assert.That(state.PushRootMessage(false), Is.True);
            Assert.That(state.PushRootMessage(true), Is.True);
            Assert.That(state.PushRootMessage(true), Is.True);
            state.Reset(0f);
            Assert.That(state.ConsumeIsOver(), Is.True);
            Assert.That(state.ConsumeIsOver(), Is.True, "Consuming the first over leaves later messages queued.");
            Assert.That(state.ConsumeIsOver(), Is.False);
        }

        [Test]
        public void RootLoopPastStillReportsCompletionAfterItsMessageWasConsumed()
        {
            var state = new NativeCvdPlaybackState(1f);
            state.Update(1.125d);
            Assert.That(state.ConsumeIsOver(), Is.True);
            Assert.That(state.ConsumeIsOver(), Is.True);
            state.SetAnimationLoop(0);
            Assert.That(state.ConsumeIsOver(), Is.False, "SetAnimationLoop clears loopPast without resetting the time.");
            Assert.That(state.RootTime, Is.EqualTo(.125d));
        }

        [Test]
        public void ScaleAndLoopChangesDoNotResetLogicalTimeOrClearPendingMessages()
        {
            var state = new NativeCvdPlaybackState(1f);
            state.Update(1.125d);
            state.SetTimeScale(2f);
            state.SetAnimationLoop(2);
            Assert.That(state.RootTime, Is.EqualTo(.125d));
            Assert.That(state.TimeScale, Is.EqualTo(2f));
            Assert.That(state.LoopPast, Is.Zero);
            Assert.That(state.ConsumeIsOver(), Is.True, "The message remains even though loopPast was cleared.");
            state.Update(.125d);
            Assert.That(state.RootTime, Is.EqualTo(.375d));
        }

        [Test]
        public void ResetChangesMeshTimeImmediatelyButCachesTheTransformUntilAnotherUpdate()
        {
            var state = new NativeCvdPlaybackState(2f);
            state.Update(1.25d);
            state.Reset(0f);
            state.SetTimeScale(0f);
            Assert.That(state.GetNodeSample(0).MeshTime, Is.Zero);
            Assert.That(state.GetNodeSample(0).CachedTransformTime, Is.EqualTo(1.25f));
            state.Update(0d);
            Assert.That(state.GetNodeSample(0).CachedTransformTime, Is.Zero);
        }

        [Test]
        public void HoldLastUsesEachNodePeriodAndAnExplicitUpdateRecachesEvenAtZeroScale()
        {
            var state = new NativeCvdPlaybackState(4f, 1f, 0f);
            state.Update(.5d);
            state.SetTimeScale(0f);
            state.Reset(-1f);
            Assert.That(state.RootTime, Is.EqualTo((double)(4f * .99f)));
            Assert.That(state.GetNodeSample(1).MeshTime, Is.EqualTo(.99f));
            Assert.That(state.GetNodeSample(1).CachedTransformTime, Is.EqualTo(.5f));
            state.Update(.3d);
            Assert.That(state.GetNodeSample(0).CachedTransformTime, Is.EqualTo(4f * .99f));
            Assert.That(state.GetNodeSample(1).CachedTransformTime, Is.EqualTo(.99f));
            Assert.That(state.GetNodeSample(2).CachedTransformTime, Is.Zero);
            Assert.That(state.ConsumeIsOver(), Is.False);
        }

        [Test]
        public void DeltaIsRoundedToFloatBeforeDoubleAccumulationAndRepeatedUpdatesConsumeItAgain()
        {
            var state = new NativeCvdPlaybackState(10000f);
            double expected = 0d;
            for (int i = 0; i < 1000; i++)
            {
                expected += (float).1d;
                state.Update(.1d);
            }
            Assert.That(state.RootTime, Is.EqualTo(expected));
            Assert.That(state.RootTime, Is.Not.EqualTo(100d));
            state.Update(.125d);
            state.Update(.125d);
            Assert.That(state.RootTime, Is.EqualTo(expected + .25d));
        }

        [Test]
        public void FiniteLoopClampRetainsLastTransformButRenderMeshWrapsToZero()
        {
            var state = new NativeCvdPlaybackState(1f);
            state.SetAnimationLoop(1);
            state.Update(1.25d);
            Assert.That(state.RootTime, Is.EqualTo(1d));
            Assert.That(state.GetNodeSample(0).CachedTransformTime, Is.EqualTo(1f));
            Assert.That(state.GetNodeSample(0).MeshTime, Is.Zero);
            state.Update(0d);
            Assert.That(state.LoopPast, Is.EqualTo(2), "A clamped node still runs the native while loop on its next Update.");
        }

        [Test]
        public void ZeroDurationFreshBoundsUpdateDoesNotInventCompletion()
        {
            var state = new NativeCvdPlaybackState(0f, 0f);
            state.SetTimeScale(0f);
            state.Reset(0f);
            state.Update(.1d);
            state.Reset(0f);
            state.SetTimeScale(1f);
            state.Update(.125d);
            Assert.That(state.RootTime, Is.EqualTo(.125d));
            Assert.That(state.ConsumeIsOver(), Is.False);
        }

        [Test]
        public void NativeTimingFlattensFileNodesWithoutInheritingFileParentPeriods()
        {
            CvdGeometryNode child = Geometry(1f);
            CvdGeometryNode root = Geometry(4f);
            root.Children = new[] { child, new CvdGeometryNode { Children = new[] { Geometry(2f) } } };
            var file = new CvdFile(4f, new[] { root });
            var timing = new CvdNativeTiming(file);
            Assert.That(timing.Nodes.Count, Is.EqualTo(4));
            Assert.That(timing.Nodes[0].MaximumTime, Is.EqualTo(4f));
            Assert.That(timing.Nodes[1].MaximumTime, Is.EqualTo(1f));
            Assert.That(timing.Nodes[2].MaximumTime, Is.Zero);
            Assert.That(timing.Nodes[3].MaximumTime, Is.EqualTo(2f));
            var state = new NativeCvdPlaybackState(file);
            state.Update(1.25d);
            Assert.That(state.GetNodeSample(1).MeshTime, Is.EqualTo(.25f));
        }

        [Test]
        public void ActualReaderPreservesRawTimingsAndTheSeparateNativeNormalizationContracts()
        {
            using var reader = new SafeBinaryReader(CvdsFixture());
            CvdFile file = new CvdFileReader().Read(reader, 936);
            CvdGeometryNode node = file.RootNodes[0];
            Assert.That(reader.Position, Is.EqualTo(reader.Length));
            Assert.That(file.AnimationDuration, Is.EqualTo(22f));
            CollectionAssert.AreEqual(new[] { 0f, 2f }, node.Mesh.AnimationTimeKeys);
            CollectionAssert.AreEqual(new[] { 10f, 12f }, node.Mesh.RawAnimationTimeKeys);
            CollectionAssert.AreEqual(new[] { 0f, 10f }, node.Mesh.MeshSections[0].AnimationTimeKeys);
            CollectionAssert.AreEqual(new[] { 40f, 50f }, node.Mesh.MeshSections[0].RawAnimationTimeKeys);
            var timing = new CvdNativeTiming(file);
            CollectionAssert.AreEqual(new[] { 0f, 12f }, timing.Nodes[0].VertexTimes);
            CollectionAssert.AreEqual(new[] { 0f, 50f }, timing.Nodes[0].MaterialTimes[0]);
            Assert.That(timing.RootMaximumTime, Is.EqualTo(50f));
            Assert.That(timing.Nodes[0].SamplingGeometry.PositionKeyInfos[0].Time, Is.Zero);
            Assert.That(timing.Nodes[0].SamplingGeometry.PositionKeyInfos[1].Time, Is.EqualTo(4f));
            Assert.That(node.PositionKeyInfos[0].Time, Is.EqualTo(5f), "The old renderer still receives original transform keys.");
            Assert.That(file.AnimationDuration, Is.EqualTo(22f));
        }

        [Test]
        public void RenderClockStartsWithoutAnIntervalAndDeduplicatesTheSameUnityFrame()
        {
            var clock = new NativeCvdRenderClock();
            Assert.That(clock.Delta, Is.Zero);
            Assert.That(clock.RenderFrameCount, Is.Zero);
            Assert.That(clock.Record(100d, 10), Is.True);
            Assert.That(clock.Delta, Is.EqualTo((double).1f), "The native absolute first render is measured from initial time zero.");
            Assert.That(clock.Record(100.25d, 10), Is.False);
            Assert.That(clock.Record(100.125d, 11), Is.True);
            Assert.That(clock.Delta, Is.EqualTo(.125d));
            Assert.That(clock.RenderFrameCount, Is.EqualTo(2));
        }

        [TestCase(.499d, .499d)]
        [TestCase(.5d, (double).1f)]
        [TestCase(2d, (double).1f)]
        public void RenderClockUsesTheNativeHalfSecondClamp(double interval, double expected)
        {
            var clock = new NativeCvdRenderClock();
            clock.Record(0d, 0);
            clock.Record(interval, 1);
            Assert.That(clock.Delta, Is.EqualTo(expected));
        }

        internal static CvdGeometryNode Geometry(float duration)
        {
            return new CvdGeometryNode
            {
                IsGeometryNode = true,
                Scale = 1f,
                Children = Array.Empty<CvdGeometryNode>(),
                PositionKeyInfos = new[] { new CvdAnimationPositionKeyFrame { KeyType = CvdAnimationKeyType.Linear, Time = 0f }, new CvdAnimationPositionKeyFrame { KeyType = CvdAnimationKeyType.Linear, Time = duration } },
                RotationKeyInfos = new[] { new CvdAnimationRotationKeyFrame { KeyType = CvdAnimationKeyType.Linear, GameBoxRotation = new GameBoxQuaternion(0f, 0f, 0f, 1f) } },
                ScaleKeyInfos = new[] { new CvdAnimationScaleKeyFrame { KeyType = CvdAnimationKeyType.Linear, GameBoxScale = new GameBoxVector3(1f, 1f, 1f), GameBoxRotation = new GameBoxQuaternion(0f, 0f, 0f, 1f) } },
                Mesh = new CvdMesh { AnimationTimeKeys = new[] { 0f, duration }, MeshSections = Array.Empty<CvdMeshSection>() }
            };
        }

        private static byte[] CvdsFixture()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(new[] { (byte)'c', (byte)'v', (byte)'d', (byte)'s' });
            writer.Write(1);
            writer.Write((byte)1);
            Keys(Math.Max(Marshal.SizeOf<CvdTcbVector3Key>(), Math.Max(Marshal.SizeOf<CvdBezierVector3Key>(), Marshal.SizeOf<CvdLinearVector3Key>())), 5f, 9f);
            Keys(Math.Max(Marshal.SizeOf<CvdTcbRotationKey>(), Math.Max(Marshal.SizeOf<CvdBezierRotationKey>(), Marshal.SizeOf<CvdLinearRotationKey>())), 11f, 14f);
            Keys(Math.Max(Marshal.SizeOf<CvdTcbScaleKey>(), Math.Max(Marshal.SizeOf<CvdBezierScaleKey>(), Marshal.SizeOf<CvdLinearScaleKey>())), 20f, 22f);
            writer.Write(1f);
            writer.Write(2);
            writer.Write(0);
            writer.Write(10f);
            writer.Write(12f);
            writer.Write(1);
            writer.Write((byte)0);
            writer.Write(new byte[16]);
            writer.Write(0f);
            writer.Write(new byte[64]);
            writer.Write(0);
            writer.Write(2);
            writer.Write(40f);
            writer.Write(50f);
            writer.Write(new byte[2 * 17 * sizeof(float)]);
            writer.Write(new byte[16 * sizeof(float)]);
            writer.Write(0);
            return stream.ToArray();

            void Keys(int size, float first, float last)
            {
                writer.Write(2);
                writer.Write((byte)CvdAnimationKeyType.Linear);
                foreach (float time in new[] { first, last })
                {
                    byte[] bytes = new byte[size];
                    Array.Copy(BitConverter.GetBytes(time), bytes, sizeof(float));
                    writer.Write(bytes);
                }
            }
        }
    }
}
