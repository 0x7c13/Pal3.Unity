// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Renderer
{
    using System;
    using Core.DataReader.Cvd;

    internal readonly struct NativeCvdNodeSample
    {
        internal readonly float MeshTime;
        internal readonly float CachedTransformTime;

        internal NativeCvdNodeSample(float meshTime, float cachedTransformTime)
        {
            MeshTime = meshTime;
            CachedTransformTime = cachedTransformTime;
        }
    }

    /// <summary>
    /// PAL3 gbGeomNode/MyMdl state. PAL3A uses the same-source engine contract;
    /// the distributed PAL3A game binary does not include that engine's body.
    /// This runtime state is not part of the original archive.
    /// </summary>
    internal sealed class NativeCvdPlaybackState
    {
        private sealed class NodeClock
        {
            internal readonly float MaximumTime;
            internal double Time;
            internal float CachedTransformTime;
            internal float Scale = 1f;
            internal int LoopCount;
            internal int LoopPast;
            private readonly bool[] _messages = new bool[8];
            private int _head;
            private int _tail;

            internal NodeClock(float maximumTime)
            {
                if (maximumTime < 0f || float.IsNaN(maximumTime) || float.IsInfinity(maximumTime))
                    throw new ArgumentOutOfRangeException(nameof(maximumTime));
                MaximumTime = maximumTime;
            }

            internal bool Push(bool over)
            {
                int next = (_tail + 1) % _messages.Length;
                if (next == _head)
                    return false;
                _messages[_tail] = over;
                _tail = next;
                return true;
            }

            internal bool Pop(out bool over)
            {
                over = false;
                if (_head == _tail)
                    return false;
                over = _messages[_head];
                _head = (_head + 1) % _messages.Length;
                return true;
            }

            internal void Update(double engineDelta)
            {
                float delta = (float)(engineDelta * Scale);
                if (float.IsNaN(delta) || float.IsInfinity(delta))
                    throw new ArgumentOutOfRangeException(nameof(engineDelta));
                if (MaximumTime > 0f && Mod((float)Time, MaximumTime) + delta >= MaximumTime)
                    Push(true);
                Time += delta;
                if (MaximumTime > 0f)
                {
                    while (Time >= MaximumTime)
                    {
                        LoopPast = unchecked(LoopPast + 1);
                        Time -= MaximumTime;
                    }
                    if (LoopCount > 0 && LoopPast >= LoopCount)
                        Time = MaximumTime;
                }
                // Reset does not change this cache. Even a zero-delta Update does.
                CachedTransformTime = (float)Time;
            }

            internal NativeCvdNodeSample Sample()
            {
                float time = (float)Time;
                float meshTime = MaximumTime > 0f ? Math.Max(0f, Mod(time, MaximumTime)) : Math.Max(0f, time);
                return new NativeCvdNodeSample(meshTime, CachedTransformTime);
            }
        }

        private readonly NodeClock[] _clocks;
        private readonly NativeCvdNodeSample[] _samples;
        private readonly CvdFile _file;

        internal CvdNativeTiming Timing
        {
            get;
        }

        internal double RootTime => _clocks[0].Time;

        internal float TimeScale => _clocks[0].Scale;

        internal int LoopPast => _clocks[0].LoopPast;

        internal NativeCvdPlaybackState(CvdFile file)
        {
            _file = file ?? throw new ArgumentNullException(nameof(file));
            Timing = new CvdNativeTiming(file);
            _clocks = new NodeClock[Timing.Nodes.Count + 1];
            _clocks[0] = new NodeClock(Timing.RootMaximumTime);
            for (int i = 0; i < Timing.Nodes.Count; i++)
                _clocks[i + 1] = new NodeClock(Timing.Nodes[i].MaximumTime);
            _samples = new NativeCvdNodeSample[Timing.Nodes.Count];
        }

        // Algorithm fixtures describe real node periods, not a substitute renderer.
        internal NativeCvdPlaybackState(params float[] nodeMaximumTimes)
        {
            if (nodeMaximumTimes == null)
                throw new ArgumentNullException(nameof(nodeMaximumTimes));
            float maximum = 0f;
            foreach (float time in nodeMaximumTimes)
                maximum = Math.Max(maximum, time);
            _clocks = new NodeClock[nodeMaximumTimes.Length + 1];
            _clocks[0] = new NodeClock(maximum);
            for (int i = 0; i < nodeMaximumTimes.Length; i++)
                _clocks[i + 1] = new NodeClock(nodeMaximumTimes[i]);
            _samples = new NativeCvdNodeSample[nodeMaximumTimes.Length];
        }

        internal void SetTimeScale(float scale)
        {
            if (float.IsNaN(scale) || float.IsInfinity(scale))
                throw new ArgumentOutOfRangeException(nameof(scale));
            foreach (NodeClock clock in _clocks)
                clock.Scale = scale;
        }

        internal void Reset(float nativeTime)
        {
            if (float.IsNaN(nativeTime) || float.IsInfinity(nativeTime))
                throw new ArgumentOutOfRangeException(nameof(nativeTime));
            foreach (NodeClock clock in _clocks)
            {
                clock.Time = nativeTime < 0f ? Math.Max(0f, clock.MaximumTime * .99f) : nativeTime;
                clock.LoopPast = 0;
            }
        }

        internal void Update(double engineDelta)
        {
            if (double.IsNaN(engineDelta) || double.IsInfinity(engineDelta) || engineDelta < 0d)
                throw new ArgumentOutOfRangeException(nameof(engineDelta));
            // The synthetic root updates first, then every file node in preorder.
            foreach (NodeClock clock in _clocks)
                clock.Update(engineDelta);
        }

        internal bool ConsumeIsOver()
        {
            while (_clocks[0].Pop(out bool over))
            {
                if (over)
                    return true;
            }
            return LoopPast >= 1;
        }

        internal void SetAnimationLoop(int count)
        {
            foreach (NodeClock clock in _clocks)
            {
                clock.LoopCount = count;
                clock.LoopPast = 0;
            }
        }

        internal NativeCvdNodeSample GetNodeSample(int index)
        {
            return _clocks[index + 1].Sample();
        }

        internal bool PushRootMessage(bool over)
        {
            return _clocks[0].Push(over);
        }

        internal void Synchronize(CvdModelRenderer renderer)
        {
            if (renderer == null)
                throw new ArgumentNullException(nameof(renderer));
            if (_file == null)
                throw new InvalidOperationException("A descriptor-only clock has no CVD model to render.");
            for (int i = 0; i < _samples.Length; i++)
                _samples[i] = GetNodeSample(i);
            renderer.SetNativePlaybackSamples(_file, Timing, _samples, (float)RootTime);
        }

        private static float Mod(float time, float maximum)
        {
            return time - (int)(time / maximum) * maximum;
        }
    }
}
