// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Mv3
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using Primitives;
    using Utilities;

    public sealed class Mv3FileReader : IFileReader<Mv3File>
    {
        private readonly bool _includeNativeNormals;

        public Mv3FileReader() : this(false)
        {
        }

        public Mv3FileReader(bool includeNativeNormals)
        {
            _includeNativeNormals = includeNativeNormals;
        }

        public Mv3File Read(IBinaryReader reader, int codepage) => Read(reader, codepage, metadataOnly: false);

        /// <summary>
        /// Takes ownership of the file bytes. Use KeyFrames[i].Positions for playback.
        /// The ordinary reader still expands GameBoxVertices and source index buffers for tools.
        /// </summary>
        public Mv3File ReadForPlayback(byte[] data, int codepage, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
#if ENABLE_IL2CPP || UNITY_EDITOR
            using var reader = new UnsafeBinaryReader(data);
#else
            using var reader = new SafeBinaryReader(data);
#endif
            return Read(reader, codepage, metadataOnly: false, BitConverter.IsLittleEndian ? data : null, cancellation);
        }

        internal Mv3File Read(IBinaryReader reader, int codepage, bool metadataOnly, byte[] playback = null,
            CancellationToken cancellation = default)
        {
            char[] header = reader.ReadChars(4);
            string headerStr = new string(header[..^1]);

            if (headerStr != "MV3")
            {
                throw new InvalidDataException("Invalid MV3(.mv3) file: header != MV3");
            }

            int version = reader.ReadInt32();
            if (version != 100)
            {
                throw new InvalidDataException("Invalid MV3(.mv3) file: version != 100");
            }

            uint duration = reader.ReadUInt32();
            int numberOfMaterials = reader.ReadInt32();
            int numberOfTagNodes = reader.ReadInt32();
            int numberOfMeshes = reader.ReadInt32();
            int numberOfAnimationEvents = reader.ReadInt32();

            if (numberOfMeshes == 0 || numberOfMaterials == 0)
            {
                throw new InvalidDataException("Invalid MV3(.mv3) file: missing mesh or material info");
            }

            ValidateCount(reader, numberOfAnimationEvents, 20, "animation event");
            Mv3AnimationEvent[] animationEvents = new Mv3AnimationEvent[numberOfAnimationEvents];
            for (int i = 0; i < numberOfAnimationEvents; i++)
            {
                animationEvents[i] = ReadAnimationEvent(reader, codepage);
            }

            ValidateCount(reader, numberOfTagNodes, 72, "tag node");
            Mv3TagNode[] tagNodes = new Mv3TagNode[numberOfTagNodes];
            for (int i = 0; i < numberOfTagNodes; i++)
            {
                tagNodes[i] = ReadTagNode(reader, codepage, cancellation);
            }

            ValidateCount(reader, numberOfMaterials, 84, "material");
            GameBoxMaterial[] materials = new GameBoxMaterial[numberOfMaterials];
            for (int i = 0; i < numberOfMaterials; i++)
            {
                materials[i] = ReadMaterial(reader, codepage);
            }

            ValidateCount(reader, numberOfMeshes, 104, "mesh");
            var meshes = new List<Mv3Mesh>();
            for (int i = 0; i < numberOfMeshes; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                meshes.AddRange(ReadMesh(reader, codepage, metadataOnly, playback, cancellation));
            }

            return new Mv3File(duration,
                animationEvents,
                tagNodes,
                meshes.ToArray(),
                materials);
        }

        private IEnumerable<Mv3Mesh> ReadMesh(IBinaryReader reader, int codepage, bool metadataOnly, byte[] playback,
            CancellationToken cancellation)
        {
            string name = reader.ReadString(64, codepage);
            int numberOfVertices = reader.ReadInt32();
            ValidateCount(reader, numberOfVertices, 1, "vertex");

            GameBoxVector3 gameBoxBoundsMin = reader.ReadGameBoxVector3();
            GameBoxVector3 gameBoxBoundsMax = reader.ReadGameBoxVector3();

            int numberOfFrames = reader.ReadInt32();
            ValidateCount(reader, numberOfFrames, 4 + 8L * numberOfVertices, "vertex frame");
            Mv3VertFrame[] frames = metadataOnly ? Array.Empty<Mv3VertFrame>() : new Mv3VertFrame[numberOfFrames];
            if (metadataOnly)
                reader.Seek(numberOfFrames * (4 + 8L * numberOfVertices), SeekOrigin.Current);
            for (int i = 0; i < frames.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                uint gameBoxTick = reader.ReadUInt32();
                if (playback != null)
                {
                    int size = checked(8 * numberOfVertices);
                    frames[i] = new Mv3VertFrame
                    {
                        GameBoxTick = gameBoxTick,
                        PackedVertices = playback.AsMemory(checked((int)reader.Position), size)
                    };
                    reader.Seek(size, SeekOrigin.Current);
                    continue;
                }
                Mv3Vert[] vertices = new Mv3Vert[numberOfVertices];
                for (int j = 0; j < numberOfVertices; j++)
                {
                    vertices[j] = new Mv3Vert()
                    {
                        X = reader.ReadInt16(),
                        Y = reader.ReadInt16(),
                        Z = reader.ReadInt16(),
                        N = reader.ReadUInt16()
                    };
                }
                frames[i] = new Mv3VertFrame()
                {
                    GameBoxTick = gameBoxTick,
                    Vertices = vertices
                };
            }

            int numberOfTexCoords = reader.ReadInt32();
            ValidateCount(reader, numberOfTexCoords, 8, "texture coordinate");
            GameBoxVector2[] texCoords = numberOfTexCoords == 0 ?
                new GameBoxVector2[] { new(0f, 0f) } :
                reader.ReadGameBoxVector2s(numberOfTexCoords);

            int numberOfAttributes = reader.ReadInt32();
            ValidateCount(reader, numberOfAttributes, 12, "mesh attribute");
            if (numberOfFrames == 0 && numberOfAttributes > 0)
                throw new InvalidDataException("Invalid MV3 mesh: attributes require at least one vertex frame.");
            Mv3Attribute[] attributes = new Mv3Attribute[numberOfAttributes];
            for (int i = 0; i < numberOfAttributes; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                int materialId = reader.ReadInt32();
                int numberOfTriangles = reader.ReadInt32();

                ValidateCount(reader, numberOfTriangles, 12, "triangle");
                bool expand = !metadataOnly && playback == null;
                Mv3IndexBuffer[] triangles = expand ? new Mv3IndexBuffer[numberOfTriangles] : Array.Empty<Mv3IndexBuffer>();
                ReadOnlyMemory<byte> packedFaces = playback == null ? default :
                    playback.AsMemory(checked((int)reader.Position), checked(12 * numberOfTriangles));
                for (int j = 0; j < numberOfTriangles; j++)
                {
                    ushort[] positions = ReadTriangleIndices(reader, numberOfVertices, "vertex", retain: expand);
                    ushort[] coordinates = ReadTriangleIndices(reader, texCoords.Length, "texture coordinate", retain: expand);
                    if (expand)
                        triangles[j] = new Mv3IndexBuffer { TriangleIndex = positions, TexCoordIndex = coordinates };
                }

                int numberOfCommands = reader.ReadInt32();
                ValidateCount(reader, numberOfCommands, 4, "command");
                int[] commands = new int[numberOfCommands];
                for (int j = 0; j < numberOfCommands; j++)
                {
                    commands[j] = reader.ReadInt32();
                }

                attributes[i] = new Mv3Attribute()
                {
                    MaterialId = materialId,
                    IndexBuffers = triangles,
                    PackedFaces = packedFaces,
                    Commands = commands,
                };
            }

            if (metadataOnly)
            {
                // Preserve one bound per emitted material group, without expanding
                // keyframes, merging vertices or regenerating render normals.
                for (int i = 0; i < attributes.Length; i++)
                    yield return new Mv3Mesh { Name = name, GameBoxBoundsMin = gameBoxBoundsMin, GameBoxBoundsMax = gameBoxBoundsMax };
                yield break;
            }

            if (attributes.Length == 0)
                yield break;
            int[] vertexRepresentatives = GetVertexRepresentatives(frames, numberOfVertices, cancellation);
            ushort[][] nativeNormals = _includeNativeNormals ? Mv3NativeNormals.Calculate(frames, attributes, cancellation) : null;
            for (int i = 0; i < attributes.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                yield return GetMv3Mesh(attributes.Length == 1 ? name : name + " / " + i, gameBoxBoundsMin,
                    gameBoxBoundsMax, new[] { attributes[i] }, frames, texCoords, nativeNormals, vertexRepresentatives, cancellation);
            }
        }

        private static void ValidateCount(IBinaryReader reader, int count, long recordBytes, string field)
        {
            if (count < 0 || count > (reader.Length - reader.Position) / recordBytes)
                throw new InvalidDataException($"Invalid MV3 {field} count {count} for the remaining file data.");
        }

        private static ushort[] ReadTriangleIndices(IBinaryReader reader, int count, string field, bool retain)
        {
            ushort[] indices = retain ? new ushort[3] : null;
            for (int corner = 0; corner < 3; corner++)
            {
                ushort index = reader.ReadUInt16();
                if (index >= count)
                    throw new InvalidDataException($"Invalid MV3 triangle {field} index {index} with {count} entries.");
                if (retain)
                    indices[corner] = index;
            }
            return indices;
        }

        private static Mv3Mesh GetMv3Mesh(string name,
            GameBoxVector3 gameBoxBoundsMin,
            GameBoxVector3 gameBoxBoundsMax,
            Mv3Attribute[] attributes,
            Mv3VertFrame[] vertFrames,
            GameBoxVector2[] texCoords,
            ushort[][] nativeNormals,
            int[] vertexRepresentatives,
            CancellationToken cancellation)
        {
            Mv3Attribute faces = attributes[0];
            int[] triangles = new int[faces.FaceCount * 3];
            int positionCount = vertFrames[0].Source.Length;
            // Start with source indices. Once normals are resolved each corner is
            // read exactly once before being replaced with its render index.
            for (int i = 0; i < faces.FaceCount; i++)
            {
                ReadOnlySpan<ushort> corners = faces.Triangle(i);
                triangles[i * 3] = corners[0];
                triangles[i * 3 + 1] = corners[1];
                triangles[i * 3 + 2] = corners[2];
            }

            var (normalCorners, normalCount) = CoreUtility.GetNormalIndices(triangles, positionCount, vertexRepresentatives);
            int capacity = Math.Min(positionCount, triangles.Length);
            var renderVertexByCorner = new Dictionary<(int normalIndex, ushort uv, ushort source), int>(capacity);

            // Share render vertices across matching corners while keeping UV seams and back faces distinct.
            int corner = 0;
            for (int face = 0; face < faces.FaceCount; face++)
            {
                ReadOnlySpan<ushort> coordinates = faces.TextureTriangle(face);
                for (int j = 0; j < 3; j++)
                {
                    var key = (normalCorners[corner], coordinates[j], (ushort)triangles[corner]);
                    if (!renderVertexByCorner.TryGetValue(key, out int renderVertex))
                    {
                        renderVertex = renderVertexByCorner.Count;
                        renderVertexByCorner.Add(key, renderVertex);
                    }
                    triangles[corner++] = renderVertex;
                }
            }

            // The corner map already records first-seen order and all vertex attributes.
            int vertexCount = renderVertexByCorner.Count;
            var normalIndices = new int[vertexCount];
            var positionIndices = new int[vertexCount];
            var uvs = new GameBoxVector2[vertexCount];
            foreach (var pair in renderVertexByCorner)
            {
                normalIndices[pair.Value] = pair.Key.normalIndex;
                positionIndices[pair.Value] = pair.Key.source;
                uvs[pair.Value] = texCoords[pair.Key.uv];
            }

            int[] remap = vertFrames[0].Vertices == null ? positionIndices : null;
            Mv3AnimationKeyFrame[] animationKeyFrames = new Mv3AnimationKeyFrame[vertFrames.Length];
            for (int i = 0; i < animationKeyFrames.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                Mv3VertFrame frame = vertFrames[i];
                GameBoxVector3[] vertices = null;
                if (remap == null)
                {
                    vertices = new GameBoxVector3[vertexCount];
                    for (int j = 0; j < vertices.Length; j++)
                    {
                        Mv3Vert vertex = frame.Vertices[positionIndices[j]];
                        vertices[j] = new GameBoxVector3(vertex.X, vertex.Y, vertex.Z);
                    }
                }
                ushort[] packedNormals = null;
                if (nativeNormals != null)
                {
                    packedNormals = new ushort[vertexCount];
                    for (int j = 0; j < packedNormals.Length; j++)
                        packedNormals[j] = nativeNormals[i][positionIndices[j]];
                }

                animationKeyFrames[i] = new Mv3AnimationKeyFrame
                {
                    GameBoxTick = frame.GameBoxTick,
                    GameBoxVertices = vertices,
                    PackedVertices = frame.PackedVertices,
                    PositionIndices = remap,
                    NativeNormals = packedNormals,
                };
            }

            return new Mv3Mesh
            {
                Name = name,
                GameBoxBoundsMin = gameBoxBoundsMin,
                GameBoxBoundsMax = gameBoxBoundsMax,
                Attributes = attributes,
                GameBoxTriangles = triangles,
                NormalIndices = normalIndices,
                NormalCount = normalCount,
                Uvs = uvs,
                KeyFrames = animationKeyFrames,
            };
        }

        private static int[] GetVertexRepresentatives(Mv3VertFrame[] frames, int vertexCount, CancellationToken cancellation)
        {
            var verticesByTrajectory = new Dictionary<int, int>(vertexCount, new VertexTrajectoryComparer(frames, vertexCount, cancellation));
            var vertexRepresentatives = new int[vertexCount];
            for (int vertex = 0; vertex < vertexCount; vertex++)
            {
                if ((vertex & 255) == 0)
                    cancellation.ThrowIfCancellationRequested();
                vertexRepresentatives[vertex] = verticesByTrajectory.TryAdd(vertex, vertex)
                    ? vertex
                    : verticesByTrajectory[vertex];
            }
            return verticesByTrajectory.Count < vertexCount ? vertexRepresentatives : null;
        }

        private sealed class VertexTrajectoryComparer : IEqualityComparer<int>
        {
            private readonly Mv3VertFrame[] _frames;

            private readonly int[] _hashes;

            public VertexTrajectoryComparer(Mv3VertFrame[] frames, int vertexCount, CancellationToken cancellation)
            {
                _frames = frames;
                _hashes = new int[vertexCount];
                // Read each packed frame once in vertex order. Hash matches still require exact XYZ equality.
                foreach (Mv3VertFrame frame in frames)
                {
                    cancellation.ThrowIfCancellationRequested();
                    ReadOnlySpan<Mv3Vert> vertices = frame.Source;
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        Mv3Vert v = vertices[i];
                        int xy = (ushort)v.X | (v.Y << 16);
                        _hashes[i] = unchecked((_hashes[i] * 16777619 ^ xy) * 16777619 ^ v.Z);
                    }
                }
            }

            public bool Equals(int a, int b)
            {
                foreach (Mv3VertFrame frame in _frames)
                {
                    ReadOnlySpan<Mv3Vert> vertices = frame.Source;
                    Mv3Vert first = vertices[a];
                    Mv3Vert second = vertices[b];
                    if (first.X != second.X || first.Y != second.Y || first.Z != second.Z)
                        return false;
                }
                return true;
            }

            public int GetHashCode(int index) => _hashes[index];
        }

        private static Mv3TagNode ReadTagNode(IBinaryReader reader, int codepage, CancellationToken cancellation)
        {
            string nodeName = reader.ReadString(64, codepage);
            float flipScale = reader.ReadSingle();
            int numberOfFrames = reader.ReadInt32();

            ValidateCount(reader, numberOfFrames, 56, "tag frame");
            Mv3TagFrame[] tagFrames = new Mv3TagFrame[numberOfFrames];
            for (int i = 0; i < numberOfFrames; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                tagFrames[i] = ReadTagFrame(reader);
            }

            return new Mv3TagNode()
            {
                Name = nodeName,
                TagFrames = tagFrames,
                FlipScale = flipScale
            };
        }

        private static Mv3TagFrame ReadTagFrame(IBinaryReader reader)
        {
            uint gameBoxTick = reader.ReadUInt32();
            GameBoxVector3 gameBoxPosition = reader.ReadGameBoxVector3();

            GameBoxQuaternion gameBoxRotation = new()
            {
                X = reader.ReadSingle(),
                Y = reader.ReadSingle(),
                Z = reader.ReadSingle(),
                W = reader.ReadSingle(),
            };

            float[][] scale =
            {
                new [] {reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()},
                new [] {reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()},
                new [] {reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()},
            };

            return new Mv3TagFrame()
            {
                GameBoxTick = gameBoxTick,
                GameBoxPosition = gameBoxPosition,
                GameBoxRotation = gameBoxRotation,
                Scale = scale,
            };
        }

        private static Mv3AnimationEvent ReadAnimationEvent(IBinaryReader reader, int codepage)
        {
            return new Mv3AnimationEvent()
            {
                GameBoxTick = reader.ReadUInt32(),
                Name = reader.ReadString(16, codepage),
            };
        }

        private static GameBoxMaterial ReadMaterial(IBinaryReader reader, int codepage)
        {
            GameBoxMaterial material = new()
            {
                Diffuse = reader.ReadColor(),
                Ambient = reader.ReadColor(),
                Specular = reader.ReadColor(),
                Emissive = reader.ReadColor(),
                SpecularPower = reader.ReadSingle()
            };

            List<string> textureNames = new();
            for (int i = 0; i < 4; i++)
            {
                string textureName;
                int length = reader.ReadInt32();
                ValidateCount(reader, length, 1, "texture name byte");

                if (length == 0)
                {
                    if (i > 0)
                        continue;
                    textureName = string.Empty; // Use default white texture
                }
                else
                {
                    textureName = reader.ReadString(length, codepage);
                }

                textureNames.Add(textureName);
            }

            material.TextureFileNames = textureNames.ToArray();

            return material;
        }
    }
}
