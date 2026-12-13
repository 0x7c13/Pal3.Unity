// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering
{
    using System;
    using System.Runtime.CompilerServices;

    using Vector2 = UnityEngine.Vector2;
    using Vector3 = UnityEngine.Vector3;

    public sealed class MeshDataBuffer
    {
        public Vector3[] VertexBuffer;
        public Vector3[] NormalBuffer;
        public Vector2[] UvBuffer;
        public int[] TriangleBuffer;

        public MeshDataBuffer()
        {
        }

        public MeshDataBuffer(
            int vertexBufferSize,
            int normalBufferSize,
            int uvBufferSize,
            int triangleBufferSize)
        {
            AllocateOrResizeBuffers(vertexBufferSize,
                normalBufferSize,
                uvBufferSize,
                triangleBufferSize);
        }

        public void AllocateOrResizeBuffers(
            int vertexBufferSize,
            int normalBufferSize,
            int uvBufferSize,
            int triangleBufferSize)
        {
            if (vertexBufferSize < 0) throw new ArgumentOutOfRangeException(nameof(vertexBufferSize));
            if (normalBufferSize < 0) throw new ArgumentOutOfRangeException(nameof(normalBufferSize));
            if (uvBufferSize < 0) throw new ArgumentOutOfRangeException(nameof(uvBufferSize));
            if (triangleBufferSize < 0) throw new ArgumentOutOfRangeException(nameof(triangleBufferSize));

            VertexBuffer = AllocateOrResize(VertexBuffer, vertexBufferSize);
            NormalBuffer = AllocateOrResize(NormalBuffer, normalBufferSize);
            UvBuffer = AllocateOrResize(UvBuffer, uvBufferSize);
            TriangleBuffer = AllocateOrResize(TriangleBuffer, triangleBufferSize);
        }

        // Keep lighting continuous where UVs split the same original vertex.
        public void RebuildNormalsBySourceVertex(int[] sourceIndices, Vector3[] normals)
        {
            Array.Clear(normals, 0, normals.Length);
            int[] triangles = TriangleBuffer;
            Vector3[] vertices = VertexBuffer;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i];
                int b = triangles[i + 1];
                int c = triangles[i + 2];
                ref Vector3 origin = ref vertices[a];
                ref Vector3 second = ref vertices[b];
                ref Vector3 third = ref vertices[c];
                float bx = second.x - origin.x;
                float by = second.y - origin.y;
                float bz = second.z - origin.z;
                float cx = third.x - origin.x;
                float cy = third.y - origin.y;
                float cz = third.z - origin.z;
                Vector3 normal = new(by * cz - bz * cy, bz * cx - bx * cz, bx * cy - by * cx);
                Accumulate(ref normals[sourceIndices[a]], normal);
                Accumulate(ref normals[sourceIndices[b]], normal);
                Accumulate(ref normals[sourceIndices[c]], normal);
            }

            for (int i = 0; i < normals.Length; i++)
            {
                normals[i] = NormalizeFaceNormal(normals[i]);
            }

            // NormalizeFaceNormal produces either a unit vector or exact zero. A missing
            // direction needs the first valid incident face, even at a split UV seam.
            bool restored = false;
            for (int i = 0; i < sourceIndices.Length; i++)
            {
                int source = sourceIndices[i];
                ref Vector3 normal = ref normals[source];
                if (!restored && normal.x == 0f && normal.y == 0f && normal.z == 0f)
                {
                    RestoreCancelledNormals(sourceIndices, normals);
                    restored = true;
                }
                NormalBuffer[i] = normal;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Accumulate(ref Vector3 sum, Vector3 face)
        {
            sum.x += face.x;
            sum.y += face.y;
            sum.z += face.z;
        }

        private void RestoreCancelledNormals(int[] sourceIndices, Vector3[] normals)
        {
            for (int i = 0; i < TriangleBuffer.Length; i += 3)
            {
                int a = TriangleBuffer[i];
                int b = TriangleBuffer[i + 1];
                int c = TriangleBuffer[i + 2];
                int first = sourceIndices[a];
                int second = sourceIndices[b];
                int third = sourceIndices[c];
                bool firstMissing = normals[first] == Vector3.zero;
                bool secondMissing = normals[second] == Vector3.zero;
                bool thirdMissing = normals[third] == Vector3.zero;
                if (!firstMissing && !secondMissing && !thirdMissing) continue;

                Vector3 normal = NormalizeFaceNormal(Vector3.Cross(VertexBuffer[b] - VertexBuffer[a],
                    VertexBuffer[c] - VertexBuffer[a]));
                if (firstMissing) normals[first] = normal;
                if (secondMissing) normals[second] = normal;
                if (thirdMissing) normals[third] = normal;
            }
        }

        private static Vector3 NormalizeFaceNormal(Vector3 normal)
        {
            float length = normal.magnitude;
            return length > 1e-12f ? normal / length : Vector3.zero;
        }

        private static T[] AllocateOrResize<T>(T[] buffer, int size)
        {
            if (buffer == null)
            {
                return new T[size];
            }
            else if (buffer.Length != size)
            {
                Array.Resize(ref buffer, size);
            }
            return buffer;
        }
    }
}