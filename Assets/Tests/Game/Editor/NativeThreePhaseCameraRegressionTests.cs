// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Camera;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using Engine.Extensions;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using UnityEngine;

    public sealed class NativeThreePhaseCameraRegressionTests
    {
        private const float SpringConst = 4.6f;
        private const float SnapThreshold = .05f / 20f;

        [TestCase(10f)]
        [TestCase(1.5f)]
        [TestCase(1f)]
        [TestCase(0.5f)]
        [TestCase(0.1f)]
        [TestCase(0.01f)]
        public void ThreePhaseSpringConvergesMonotonicallyToTargetInFiniteStepsAcrossFarNearAndSubMeterDistances(
            float startMeters)
        {
            const float dt = 1f / 60f;
            var target = new Vector3(1.25f, -0.5f, 4.75f);
            Vector3 direction = new Vector3(3f, -2f, 6f).normalized;
            Vector3 current = target + direction * startMeters;

            Vector3 first = CameraManager.StepNativeThreePhaseSpring(current, target, dt);
            float firstDistance = Vector3.Distance(first, target);
            Assert.That(firstDistance, Is.LessThan(startMeters),
                "Spring must strictly approach target without 1 m stall or sub-meter repulsion.");

            float expectedFirstStep = SpringConst * startMeters * dt;
            if (startMeters - expectedFirstStep > SnapThreshold)
            {
                Vector3 expectedFirst = current - direction * expectedFirstStep;
                Assert.That(Vector3.Distance(first, expectedFirst), Is.LessThan(1e-5f),
                    "First step must match exact inward Hooke kinematics along -oldDirection.normalized.");
            }

            Vector3 position = current;
            float previousDistance = startMeters;
            int steps = 0;
            while (previousDistance > 0f && steps < 200)
            {
                Vector3 next = CameraManager.StepNativeThreePhaseSpring(position, target, dt);
                float nextDistance = Vector3.Distance(next, target);
                Assert.That(nextDistance, Is.LessThan(previousDistance),
                    $"Step {steps} did not monotonically approach target.");
                position = next;
                previousDistance = nextDistance;
                steps++;
            }

            Assert.That(position, Is.EqualTo(target), "Spring must arrive at exact target in finite steps.");
            Assert.That(steps, Is.LessThan(200));
            Assert.That(CameraManager.StepNativeThreePhaseSpring(position, target, dt), Is.EqualTo(target));
        }

        [Test]
        public void ThreePhaseSpringMatchesTwentyGameBoxUnitsPerMeterScalingAndSnapGuards()
        {
            const float dt = 1f / 60f;
            Vector3 start = new GameBoxVector3(200f, -40f, 120f).ToUnityPosition();
            Vector3 target = new GameBoxVector3(100f, 0f, 60f).ToUnityPosition();
            Vector3 delta = start - target;

            Vector3 stepped = CameraManager.StepNativeThreePhaseSpring(start, target, dt);
            Vector3 expected = start - delta * (SpringConst * dt);
            Assert.That(Vector3.Distance(stepped, expected), Is.LessThan(1e-5f));
            Assert.That(Vector3.Distance(stepped, target), Is.EqualTo(delta.magnitude * (1f - SpringConst * dt)).Within(1e-5f));

            Vector3 insideDeadzone = target + new Vector3(0.04f / 20f, 0f, 0f);
            Assert.That(CameraManager.StepNativeThreePhaseSpring(insideDeadzone, target, dt), Is.EqualTo(target));

            Assert.That(CameraManager.StepNativeThreePhaseSpring(start, target, 0.5f), Is.EqualTo(target),
                "Large frame deltaTime must snap to target rather than overshoot.");

            Assert.That(CameraManager.StepNativeThreePhaseSpring(start, target, 0f), Is.EqualTo(start));
            Assert.That(CameraManager.StepNativeThreePhaseSpring(start, target, -dt), Is.EqualTo(start));
            Assert.That(CameraManager.StepNativeThreePhaseSpring(start, target, float.NaN), Is.EqualTo(start));
        }

        [Test]
        public void BridgeCameraUsesSceneOrderAndUpdatesTheThresholdFromNativeYw()
        {
            static NativeMinimapObjectMap.NativeObb Box(float y, float yw = 0f)
            {
                var matrix = Matrix4x4.Translate(new Vector3(40f, y, 60f));
                matrix.m31 = yw;
                return new NativeMinimapObjectMap.NativeObb(Vector3.one, matrix);
            }

            static Vector3 Select(params NativeMinimapObjectMap.NativeObb[] boxes) =>
                ThreePhaseSwitchObject.SelectNativeBridgeCameraTarget(boxes);

            var deck = new GameBoxVector3(40f, 1800f, 60f).ToUnityPosition();
            var side = new GameBoxVector3(40f, 900f, 60f).ToUnityPosition();
            Assert.That(Select(), Is.EqualTo(Vector3.zero));
            Assert.That(Select(Box(100000f)), Is.EqualTo(Vector3.zero));
            Assert.That(Select(Box(1800f), Box(900f), Box(0f)), Is.EqualTo(deck));
            Assert.That(Select(Box(900f), Box(1800f)), Is.EqualTo(side));
            Assert.That(Select(Box(1800f, 900f), Box(900f)), Is.EqualTo(deck));
            Assert.That(Select(Box(1800f, 901f), Box(900f)), Is.EqualTo(side));
            Assert.That(Select(Box(1800f), Box(-40f), Box(-10f)),
                Is.EqualTo(new GameBoxVector3(40f, -10f, 60f).ToUnityPosition()));
        }

        [TestCase("1", 2, 8)]
        [TestCase("2", 3, 8)]
        [TestCase("3", 4, 12)]
        [TestCase("4", 5, 13)]
        [Category("LocalGameData")]
        public void ActualPal3aM13CameraShowsTheBridgeOnThePlayableFace(string room, int group, int expectedId)
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                using var scnReader = new SafeBinaryReader(files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("m13", room)));
                ScnFile scn = new ScnFileReader().Read(scnReader, 936);
                var boxes = new List<NativeMinimapObjectMap.NativeObb>();
                Vector3? expected = null;
                foreach (ScnObjectInfo info in scn.ObjectInfos.Where(info =>
                    info.Type == SceneObjectType.ThreePhaseBridge && info.LinkedObjectGroupId == group))
                {
                    var bridge = new ThreePhaseBridgeObject(info, scn.SceneInfo);
                    using var modelReader = new SafeBinaryReader(files.ReadAllBytes(bridge.ModelFileVirtualPath));
                    var raw = NativeMinimapObjectMap.FromPol(new PolFileReader().Read(modelReader, 936));
                    Assert.That(raw.HasValue, Is.True);
                    boxes.Add(raw.Value);
                    if (info.Id == expectedId)
                    {
                        var matrix = raw.Value.Transform;
                        expected = new GameBoxVector3(matrix.m03, matrix.m13, matrix.m23).ToUnityPosition();
                    }
                }

                Assert.That(expected.HasValue, Is.True);
                Assert.That(boxes.Count, Is.GreaterThan(1));
                Assert.That(ThreePhaseSwitchObject.SelectNativeBridgeCameraTarget(boxes), Is.EqualTo(expected.Value));
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        private static CpkFileSystem OpenFiles()
        {
            string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/PAL3A");
            if (!Directory.Exists(root))
                Assert.Ignore("Original PAL3A data is required.");
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount("basedata/basedata.cpk", 936);
            foreach (string path in Directory.EnumerateFiles(Path.Combine(root, "scene"))
                .Where(path => path.EndsWith(".cpk", StringComparison.OrdinalIgnoreCase)))
                files.Mount(Path.GetRelativePath(root, path), 936);
            return files;
        }
    }
}
#endif
