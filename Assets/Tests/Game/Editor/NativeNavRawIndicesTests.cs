// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Nav;
    using Core.FileSystem;
    using Core.Primitives;
    using Core.Utilities;
    using NUnit.Framework;

    [Category("LocalGameData")]
    public sealed class NativeNavRawIndicesTests
    {
#if PAL3
        private const string Variant = "PAL3";
#elif PAL3A
        private const string Variant = "PAL3A";
#endif

        [Test]
        public void EveryInstalledNavPreservesOriginalWordIndicesAndItsExistingDisplayFlip()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                string[] paths = NavPaths(files);
                Assert.That(paths, Is.Not.Empty);
                int layers = 0;
                int faces = 0;
                int flippedFaces = 0;
                foreach (string path in paths)
                {
                    byte[] bytes = files.ReadAllBytes(path);
                    OriginalLayer[] original = ReadOriginalFaces(bytes);
                    using var reader = new SafeBinaryReader(bytes);
                    NavFile actual = new NavFileReader().Read(reader, 936);
                    Assert.That(actual.MeshData.Length, Is.EqualTo(original.Length), path);
                    for (int layer = 0; layer < original.Length; layer++)
                    {
                        string context = $"{Variant}: {path}, layer {layer}";
                        OriginalLayer source = original[layer];
                        NavMeshData mesh = actual.MeshData[layer];
                        CollectionAssert.AreEqual(source.Vertices, mesh.GameBoxVertices, context);
                        CollectionAssert.AreEqual(source.Indices, mesh.NativeGameBoxTriangleIndices, context);
                        Assert.That(ReferenceEquals(mesh.NativeGameBoxTriangleIndices, mesh.GameBoxTriangles), Is.False, context);

                        // Preserve the existing display contract, including its
                        // normal utility. This is not a new collision-normal
                        // implementation or a second NavFileReader invocation.
                        int[] expectedDisplay = source.Indices.Select(index => (int)index).ToArray();
                        GameBoxVector3[] normals = CoreUtility.CalculateNormals(source.Vertices, expectedDisplay);
                        for (int i = 0; i < expectedDisplay.Length; i += 3)
                        {
                            int a = source.Indices[i];
                            int b = source.Indices[i + 1];
                            int c = source.Indices[i + 2];
                            if (normals[a].Y + normals[b].Y + normals[c].Y < 0)
                            {
                                expectedDisplay[i] = b;
                                expectedDisplay[i + 1] = a;
                                flippedFaces++;
                            }
                        }
                        CollectionAssert.AreEqual(expectedDisplay, mesh.GameBoxTriangles, context);
                        faces += source.Indices.Length / 3;
                        layers++;
                    }
                }
                Assert.That(faces, Is.GreaterThan(0));
                Assert.That(flippedFaces, Is.GreaterThan(0),
                    "Real downward faces must distinguish original words from display-only winding.");
                TestContext.Progress.WriteLine($"{Variant}: {paths.Length} NAV files, {layers} layers, {faces} faces, {flippedFaces} display flips.");
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [Test]
        public void MutatingEitherLocalReaderIndexArrayLeavesTheOtherRepresentationUntouched()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                foreach (string path in NavPaths(files))
                {
                    // This reader owns fresh arrays from bytes, not a cached
                    // GameResourceProvider NAV that another test may consume.
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    NavFile nav = new NavFileReader().Read(reader, 936);
                    foreach (NavMeshData mesh in nav.MeshData)
                    {
                        if (mesh.NativeGameBoxTriangleIndices.Length == 0)
                            continue;
                        ushort[] originalWords = (ushort[])mesh.NativeGameBoxTriangleIndices.Clone();
                        mesh.GameBoxTriangles[0] = -1234567;
                        CollectionAssert.AreEqual(originalWords, mesh.NativeGameBoxTriangleIndices, path);

                        int[] mutatedDisplay = (int[])mesh.GameBoxTriangles.Clone();
                        mesh.NativeGameBoxTriangleIndices[0] = (ushort)(originalWords[0] ^ 1);
                        Assert.That(mesh.NativeGameBoxTriangleIndices[0], Is.Not.EqualTo(originalWords[0]), path);
                        CollectionAssert.AreEqual(mutatedDisplay, mesh.GameBoxTriangles, path);
                        TestContext.Progress.WriteLine($"{Variant}: independent local index buffers in {path}.");
                        return;
                    }
                }
                Assert.Fail("No installed NAV contains a face for the local mutation check.");
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        private static OriginalLayer[] ReadOriginalFaces(byte[] bytes)
        {
            using var reader = new BinaryReader(new MemoryStream(bytes));
            CollectionAssert.AreEqual(new byte[] { (byte)'N', (byte)'A', (byte)'V' }, reader.ReadBytes(3));
            _ = reader.ReadByte();
            byte version = reader.ReadByte();
            Assert.That(version == 1 || version == 2, Is.True);
            byte layerCount = reader.ReadByte();
            _ = reader.ReadUInt32(); // Tile section offset is independent of faces.
            uint faceOffset = reader.ReadUInt32();
            Assert.That(faceOffset, Is.GreaterThanOrEqualTo(14u));
            Assert.That((long)faceOffset, Is.LessThanOrEqualTo(reader.BaseStream.Length));
            reader.BaseStream.Position = faceOffset;
            var layers = new OriginalLayer[layerCount];
            for (int layer = 0; layer < layers.Length; layer++)
            {
                ushort vertexCount = reader.ReadUInt16();
                ushort faceCount = reader.ReadUInt16();
                var vertices = new GameBoxVector3[vertexCount];
                for (int i = 0; i < vertices.Length; i++)
                    vertices[i] = new GameBoxVector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var indices = new ushort[faceCount * 3];
                for (int i = 0; i < indices.Length; i++)
                {
                    indices[i] = reader.ReadUInt16();
                    if (indices[i] >= vertexCount)
                        Assert.Fail($"Raw face index exceeds vertex count at layer {layer}, word {i}.");
                }
                layers[layer] = new OriginalLayer(vertices, indices);
            }
            return layers;
        }

        private static string[] NavPaths(CpkFileSystem files) => files.Search(".nav")
            .Where(path => path.EndsWith(".nav", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();

        private static CpkFileSystem OpenFiles()
        {
            string root = Environment.GetEnvironmentVariable(Variant + "_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/" + Variant);
            if (!Directory.Exists(root))
                Assert.Ignore("Original " + Variant + " data is required.");
            var crc = new Crc32Hash();
            crc.Init();
            var files = new CpkFileSystem(root, crc, 936);
            files.Mount("basedata/basedata.cpk", 936);
            foreach (string archive in Directory.EnumerateFiles(Path.Combine(root, "scene"))
                .Where(path => path.EndsWith(".cpk", StringComparison.OrdinalIgnoreCase)))
                files.Mount(Path.GetRelativePath(root, archive), 936);
            return files;
        }

        private readonly struct OriginalLayer
        {
            internal readonly GameBoxVector3[] Vertices;
            internal readonly ushort[] Indices;

            internal OriginalLayer(GameBoxVector3[] vertices, ushort[] indices)
            {
                Vertices = vertices;
                Indices = indices;
            }
        }
    }
}
