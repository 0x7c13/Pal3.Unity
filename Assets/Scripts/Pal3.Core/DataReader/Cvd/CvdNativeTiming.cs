// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Cvd
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// PAL3 engine timing, separate from the legacy reader's normalized arrays.
    /// PAL3A's missing engine implementation is treated as a same-source assumption.
    /// Every file node is a direct child of the native synthetic root, in preorder.
    /// </summary>
    public sealed class CvdNativeTiming
    {
        public sealed class Node
        {
            public CvdGeometryNode Geometry
            {
                get;
            }

            public CvdGeometryNode SamplingGeometry
            {
                get;
            }

            public float MaximumTime
            {
                get;
            }

            public float[] VertexTimes
            {
                get;
            }

            public float[][] MaterialTimes
            {
                get;
            }

            public float PositionStart
            {
                get;
            }

            public float RotationStart
            {
                get;
            }

            public float ScaleStart
            {
                get;
            }

            internal Node(CvdGeometryNode geometry)
            {
                Geometry = geometry;
                VertexTimes = Array.Empty<float>();
                MaterialTimes = Array.Empty<float[]>();
                if (!geometry.IsGeometryNode)
                    return;

                PositionStart = First(geometry.PositionKeyInfos);
                RotationStart = First(geometry.RotationKeyInfos);
                ScaleStart = First(geometry.ScaleKeyInfos);
                float maximum = Math.Max(Last(geometry.PositionKeyInfos) - PositionStart,
                    Math.Max(Last(geometry.RotationKeyInfos) - RotationStart,
                        Last(geometry.ScaleKeyInfos) - ScaleStart));
                VertexTimes = MeshTimes(geometry.Mesh.RawAnimationTimeKeys, geometry.Mesh.AnimationTimeKeys);
                maximum = Math.Max(maximum, Maximum(VertexTimes));
                CvdMeshSection[] sections = geometry.Mesh.MeshSections ?? Array.Empty<CvdMeshSection>();
                MaterialTimes = new float[sections.Length][];
                for (int i = 0; i < sections.Length; i++)
                {
                    MaterialTimes[i] = MeshTimes(sections[i].RawAnimationTimeKeys, sections[i].AnimationTimeKeys);
                    maximum = Math.Max(maximum, Maximum(MaterialTimes[i]));
                }
                CvdGeometryNode sampling = geometry;
                sampling.PositionKeyInfos = Array.ConvertAll(geometry.PositionKeyInfos, key => new CvdAnimationPositionKeyFrame
                {
                    KeyType = key.KeyType,
                    Time = key.Time - PositionStart,
                    GameBoxPosition = key.GameBoxPosition
                });
                sampling.RotationKeyInfos = Array.ConvertAll(geometry.RotationKeyInfos, key => new CvdAnimationRotationKeyFrame
                {
                    KeyType = key.KeyType,
                    Time = key.Time - RotationStart,
                    GameBoxRotation = key.GameBoxRotation
                });
                sampling.ScaleKeyInfos = Array.ConvertAll(geometry.ScaleKeyInfos, key => new CvdAnimationScaleKeyFrame
                {
                    KeyType = key.KeyType,
                    Time = key.Time - ScaleStart,
                    GameBoxScale = key.GameBoxScale,
                    GameBoxRotation = key.GameBoxRotation
                });
                sampling.Mesh.AnimationTimeKeys = VertexTimes;
                SamplingGeometry = sampling;
                MaximumTime = Math.Max(0f, maximum);
                if (float.IsNaN(MaximumTime) || float.IsInfinity(MaximumTime))
                    throw new ArgumentException("CVD native maximum time must be finite.", nameof(geometry));
            }
        }

        public IReadOnlyList<Node> Nodes
        {
            get;
        }

        public float RootMaximumTime
        {
            get;
        }

        public CvdNativeTiming(CvdFile file)
        {
            if (file == null)
                throw new ArgumentNullException(nameof(file));
            var nodes = new List<Node>();
            foreach (CvdGeometryNode root in file.RootNodes)
                Add(root);
            Nodes = nodes.AsReadOnly();
            float maximum = 0f;
            foreach (Node node in nodes)
                maximum = Math.Max(maximum, node.MaximumTime);
            RootMaximumTime = maximum;

            void Add(CvdGeometryNode geometry)
            {
                nodes.Add(new Node(geometry));
                foreach (CvdGeometryNode child in geometry.Children ?? Array.Empty<CvdGeometryNode>())
                    Add(child);
            }
        }

        private static float First(CvdAnimationKeyFrame[] keys)
        {
            return keys?.Length > 0 ? keys[0].Time : 0f;
        }

        private static float Last(CvdAnimationKeyFrame[] keys)
        {
            return keys?.Length > 0 ? keys[^1].Time : 0f;
        }

        private static float Maximum(float[] keys)
        {
            float maximum = 0f;
            foreach (float time in keys)
                maximum = Math.Max(maximum, time);
            return maximum;
        }

        private static float[] MeshTimes(float[] raw, float[] legacy)
        {
            // gbIpolMesh subtracts the already overwritten first entry for i>0.
            // Programmatically authored files without raw metadata retain their
            // supplied legacy times; resource reads always supply raw metadata.
            float[] times = (float[])(raw ?? legacy ?? Array.Empty<float>()).Clone();
            if (raw != null && times.Length > 0)
                times[0] = 0f;
            return times;
        }
    }
}
