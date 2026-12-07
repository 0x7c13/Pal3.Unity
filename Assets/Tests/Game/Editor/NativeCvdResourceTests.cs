// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using NUnit.Framework;
    using Rendering.Renderer;

    [Category("LocalGameData")]
    public sealed class NativeCvdResourceTests
    {
        [Test]
        public void EveryAuthoredType17CvdHasAnIndependentNativeClockForEveryFileNode()
        {
#if PAL3
            const string variant = "PAL3";
            const int expectedObjects = 191;
            const int expectedPaths = 79;
            const int expectedRandom = 140;
#elif PAL3A
            const string variant = "PAL3A";
            const int expectedObjects = 46;
            const int expectedPaths = 13;
            const int expectedRandom = 8;
#endif
            string root = Environment.GetEnvironmentVariable(variant + "_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/" + variant);
            if (!Directory.Exists(root))
                Assert.Ignore("Original " + variant + " data is required.");
            var crc = new Crc32Hash();
            crc.Init();
            var files = new CpkFileSystem(root, crc, 936);
            files.Mount("basedata/basedata.cpk", 936);
            foreach (string archive in Directory.EnumerateFiles(Path.Combine(root, "scene")).Where(path => path.EndsWith(".cpk", StringComparison.OrdinalIgnoreCase)))
                files.Mount(Path.GetRelativePath(root, archive), 936);
            try
            {
                var models = new Dictionary<string, CvdFile>(StringComparer.OrdinalIgnoreCase);
                int objects = 0;
                int random = 0;
                foreach (string path in files.Search(".scn").Where(path => path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase)))
                {
                    using var scnReader = new SafeBinaryReader(files.ReadAllBytes(path));
                    ScnFile scn = new ScnFileReader().Read(scnReader, 936);
                    foreach (ScnObjectInfo info in scn.ObjectInfos.Where(info => info.Type == SceneObjectType.StaticOrAnimated &&
                        info.Name.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase)))
                    {
                        string modelPath = info.Name.StartsWith("_", StringComparison.Ordinal)
                            ? FileConstants.GetGameObjectModelFileVirtualPath(scn.SceneInfo, info.Name)
                            : FileConstants.GetGameObjectModelFileVirtualPath(info.Name);
                        if (!models.TryGetValue(modelPath, out CvdFile model))
                        {
                            Assert.That(files.FileExists(modelPath), Is.True, modelPath);
                            byte[] bytes = files.ReadAllBytes(modelPath);
                            using var reader = new SafeBinaryReader(bytes);
                            model = new CvdFileReader().Read(reader, 936);
                            Assert.That(reader.Position, Is.EqualTo(reader.Length), modelPath);
                            models.Add(modelPath, model);
                            var state = new NativeCvdPlaybackState(model);
                            Assert.That(state.Timing.Nodes.Count, Is.EqualTo(CountNodes(model.RootNodes)), modelPath);
                            Assert.That(state.Timing.RootMaximumTime, Is.GreaterThan(0f), modelPath);
                            Assert.That(state.Timing.RootMaximumTime, Is.EqualTo(model.AnimationDuration),
                                "These real assets have no nonzero transform start or longer material track: " + modelPath);
                            state.SetTimeScale(0f);
                            state.Reset(0f);
                            state.Update(.1d);
                            Assert.That(state.ConsumeIsOver(), Is.False, modelPath);
                            state.SetTimeScale(1f);
                            state.Update((double)state.Timing.RootMaximumTime * 1.25d);
                            Assert.That(state.ConsumeIsOver(), Is.True, modelPath);
                            state.Reset(-1f);
                            for (int node = 0; node < state.Timing.Nodes.Count; node++)
                            {
                                float maximum = state.Timing.Nodes[node].MaximumTime;
                                Assert.That(float.IsNaN(maximum) || float.IsInfinity(maximum), Is.False, modelPath);
                                Assert.That(state.GetNodeSample(node).MeshTime, Is.EqualTo(maximum * .99f), modelPath);
                                CvdGeometryNode source = state.Timing.Nodes[node].Geometry;
                                if (source.IsGeometryNode)
                                {
                                    Assert.That(source.Mesh.RawAnimationTimeKeys.Length, Is.EqualTo(source.Mesh.AnimationTimeKeys.Length));
                                    Assert.That(source.Mesh.MeshSections.All(section => section.RawAnimationTimeKeys != null), Is.True);
                                }
                            }
                            TestContext.Progress.WriteLine($"Native type17 model: {variant}; {modelPath}; nodes={state.Timing.Nodes.Count}; root={state.Timing.RootMaximumTime}");
                        }
                        objects++;
                        if (info.GetParameterValue(1) == 0f)
                            random++;
                    }
                }
                Assert.That(objects, Is.EqualTo(expectedObjects));
                Assert.That(random, Is.EqualTo(expectedRandom));
                Assert.That(models.Count, Is.EqualTo(expectedPaths));
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        private static int CountNodes(CvdGeometryNode[] nodes)
        {
            return nodes.Sum(node => 1 + CountNodes(node.Children));
        }
    }
}
