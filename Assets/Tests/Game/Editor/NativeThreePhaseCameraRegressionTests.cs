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
        public void BridgeCameraSelectorPicksMinimumNativeYAcrossPositiveNegativeMixedAndAllEnumerationOrders()
        {
            var datasets = new (GameBoxVector3[] Centers, GameBoxVector3 ExpectedMin)[]
            {
                (
                    new[]
                    {
                        new GameBoxVector3(10f, 120f, 30f),
                        new GameBoxVector3(40f, 45f, 60f),
                        new GameBoxVector3(70f, 300f, 90f),
                    },
                    new GameBoxVector3(40f, 45f, 60f)
                ),
                (
                    new[]
                    {
                        new GameBoxVector3(-20f, -10f, 15f),
                        new GameBoxVector3(80f, -250f, -35f),
                        new GameBoxVector3(12f, -80f, 44f),
                    },
                    new GameBoxVector3(80f, -250f, -35f)
                ),
                (
                    new[]
                    {
                        new GameBoxVector3(5f, 50f, -10f),
                        new GameBoxVector3(15f, 0f, 25f),
                        new GameBoxVector3(-30f, -40f, 60f),
                    },
                    new GameBoxVector3(-30f, -40f, 60f)
                ),
            };

            int[][] permutations =
            {
                new[] { 0, 1, 2 },
                new[] { 0, 2, 1 },
                new[] { 1, 0, 2 },
                new[] { 1, 2, 0 },
                new[] { 2, 0, 1 },
                new[] { 2, 1, 0 },
            };

            foreach ((GameBoxVector3[] centers, GameBoxVector3 expectedMin) in datasets)
            {
                NativeMinimapObjectMap.NativeObb[] boxes = centers
                    .Select(center => new NativeMinimapObjectMap.NativeObb(
                        new Vector3(40f, 20f, 40f),
                        Matrix4x4.Translate(new Vector3(center.X, center.Y, center.Z))))
                    .ToArray();

                foreach (NativeMinimapObjectMap.NativeObb box in boxes)
                    Assert.That(box.Transform.m31, Is.Zero, "Affine translation Matrix4x4 has m31 == 0 while Y is m13.");

                Vector3 expectedUnity = expectedMin.ToUnityPosition();
                foreach (int[] perm in permutations)
                {
                    NativeMinimapObjectMap.NativeObb[] ordered = perm.Select(index => boxes[index]).ToArray();
                    Vector3 selected = ThreePhaseSwitchObject.SelectNativeBridgeCameraTarget(ordered);
                    Assert.That(Vector3.Distance(selected, expectedUnity), Is.LessThan(1e-5f),
                        $"Permutation [{string.Join(",", perm)}] selected {selected} instead of {expectedUnity}.");
                }
            }
        }

        [Test]
        [Category("LocalGameData")]
        public void ActualPal3aM13PolBridgesSelectTheSameMinimumYCameraTargetRegardlessOfEnumerationOrder()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                using var scnReader = new SafeBinaryReader(files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("m13", "1")));
                ScnFile scn = new ScnFileReader().Read(scnReader, 936);

                int groupsTested = 0;
                foreach (IGrouping<byte, ScnObjectInfo> group in scn.ObjectInfos
                    .Where(info => info.Type == SceneObjectType.ThreePhaseBridge)
                    .GroupBy(info => info.LinkedObjectGroupId)
                    .Where(grouping => grouping.Count() >= 2))
                {
                    var boxes = new List<NativeMinimapObjectMap.NativeObb>();
                    foreach (ScnObjectInfo info in group)
                    {
                        var bridge = new ThreePhaseBridgeObject(info, scn.SceneInfo);
                        using var modelReader = new SafeBinaryReader(files.ReadAllBytes(bridge.ModelFileVirtualPath));
                        NativeMinimapObjectMap.NativeObb? raw = NativeMinimapObjectMap.FromPol(new PolFileReader().Read(modelReader, 936));
                        Assert.That(raw.HasValue, Is.True);
                        Assert.That(raw.Value.Transform.m31, Is.Zero);
                        boxes.Add(raw.Value);
                    }

                    NativeMinimapObjectMap.NativeObb expectedBox = boxes.OrderBy(box => box.Transform.m13).First();
                    Vector3 expected = new GameBoxVector3(
                        expectedBox.Transform.m03,
                        expectedBox.Transform.m13,
                        expectedBox.Transform.m23).ToUnityPosition();

                    Vector3 forward = ThreePhaseSwitchObject.SelectNativeBridgeCameraTarget(boxes);
                    Vector3 reversed = ThreePhaseSwitchObject.SelectNativeBridgeCameraTarget(boxes.AsEnumerable().Reverse());
                    Vector3 descendingY = ThreePhaseSwitchObject.SelectNativeBridgeCameraTarget(
                        boxes.OrderByDescending(box => box.Transform.m13));

                    Assert.That(Vector3.Distance(forward, expected), Is.LessThan(1e-5f));
                    Assert.That(Vector3.Distance(reversed, expected), Is.LessThan(1e-5f));
                    Assert.That(Vector3.Distance(descendingY, expected), Is.LessThan(1e-5f));
                    groupsTested++;
                }

                Assert.That(groupsTested, Is.GreaterThan(0));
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
