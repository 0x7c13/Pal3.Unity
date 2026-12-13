// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Mv3
{
    using System;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;
    using Primitives;

    public struct Mv3AnimationEvent
    {
        public uint GameBoxTick;
        public string Name; // 16 chars max
    }

    public struct Mv3TagFrame
    {
        public uint GameBoxTick;
        public GameBoxVector3 GameBoxPosition;
        public GameBoxQuaternion GameBoxRotation;
        public float[][] Scale; // 3x3
    }

    public struct Mv3TagNode
    {
        public string Name; // 64 chars max
        public Mv3TagFrame[] TagFrames;
        public float FlipScale;
    }

    public struct Mv3IndexBuffer
    {
        public ushort[] TriangleIndex;  // 3
        public ushort[] TexCoordIndex;  // 3
    }

    public struct Mv3Attribute
    {
        public int MaterialId;
        public Mv3IndexBuffer[] IndexBuffers;
        public int[] Commands;
        internal ReadOnlyMemory<byte> PackedFaces;

        internal readonly ReadOnlySpan<ushort> PackedIndices => MemoryMarshal.Cast<byte, ushort>(PackedFaces.Span);

        internal readonly int FaceCount => PackedFaces.IsEmpty ? IndexBuffers.Length : PackedFaces.Length / 12;

        internal readonly ReadOnlySpan<ushort> Triangle(int face) => PackedFaces.IsEmpty
            ? IndexBuffers[face].TriangleIndex
            : PackedIndices.Slice(face * 6, 3);

        internal readonly ReadOnlySpan<ushort> TextureTriangle(int face) => PackedFaces.IsEmpty
            ? IndexBuffers[face].TexCoordIndex
            : PackedIndices.Slice(face * 6 + 3, 3);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct Mv3Vert
    {
        public short X;
        public short Y;
        public short Z;
        public ushort N;

        public readonly GameBoxVector3 Position => new(X, Y, Z);
    }

    public struct Mv3VertFrame
    {
        public uint GameBoxTick;
        public Mv3Vert[] Vertices;
        internal ReadOnlyMemory<byte> PackedVertices;

        internal readonly ReadOnlySpan<Mv3Vert> Source => Vertices != null
            ? Vertices : MemoryMarshal.Cast<byte, Mv3Vert>(PackedVertices.Span);
    }

    public struct Mv3Mesh
    {
        public string Name; // 64 chars max
        public GameBoxVector3 GameBoxBoundsMin;
        public GameBoxVector3 GameBoxBoundsMax;
        public Mv3Attribute[] Attributes;
        public int[] GameBoxTriangles;
        public int[] NormalIndices;
        public int NormalCount;
        public GameBoxVector2[] Uvs;
        public Mv3AnimationKeyFrame[] KeyFrames;
    }

    public struct Mv3AnimationKeyFrame
    {
        public uint GameBoxTick;
        public GameBoxVector3[] GameBoxVertices;
        public ushort[] NativeNormals;
        internal ReadOnlyMemory<byte> PackedVertices;
        internal int[] PositionIndices;

        // Playback keeps the original short positions, shared across materials and UV seams.
        public readonly Mv3Positions Positions => new(this);
    }

    public readonly ref struct Mv3Positions
    {
        private readonly GameBoxVector3[] _expanded;
        private readonly ReadOnlySpan<Mv3Vert> _packed;
        private readonly int[] _indices;

        internal Mv3Positions(Mv3AnimationKeyFrame frame)
        {
            _expanded = frame.GameBoxVertices;
            _packed = frame.PositionIndices == null ? default : MemoryMarshal.Cast<byte, Mv3Vert>(frame.PackedVertices.Span);
            _indices = frame.PositionIndices;
        }

        public ReadOnlySpan<Mv3Vert> Packed => _packed;

        public ReadOnlySpan<int> Indices => _indices;

        public int Length => _indices?.Length ?? _expanded.Length;

        public GameBoxVector3 this[int index]
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                if (_indices == null)
                    return _expanded[index];
                return _packed[_indices[index]].Position;
            }
        }
    }

    /// <summary>
    /// MV3 (.mv3) file model
    /// </summary>
    public sealed class Mv3File
    {
        public uint TotalGameBoxTicks
        {
            get;
        }

        public Mv3AnimationEvent[] AnimationEvents
        {
            get;
        }

        public Mv3TagNode[] TagNodes
        {
            get;
        }

        public Mv3Mesh[] Meshes
        {
            get;
        }

        public GameBoxMaterial[] Materials
        {
            get;
        }

        public Mv3File(uint totalGameBoxTicks,
            Mv3AnimationEvent[] animationEvents,
            Mv3TagNode[] tagNodes,
            Mv3Mesh[] meshes,
            GameBoxMaterial[] materials)
        {
            TotalGameBoxTicks = totalGameBoxTicks;
            AnimationEvents = animationEvents;
            TagNodes = tagNodes;
            Meshes = meshes;
            Materials = materials;
        }
    }
}
