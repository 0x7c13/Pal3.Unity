// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using Core.Utilities;
    using Engine.Core.Abstraction;
    using NUnit.Framework;
    using Rendering.Water;
    using ProxyVariant = Rendering.Water.WaterReflectionRenderer.ProxyVariant;
    using Settings;
    using UnityEditor;
    using UnityEngine;

    public sealed class LightweightWaterTests
    {
        [TestCase(RuntimePlatform.IPhonePlayer, 30)]
        [TestCase(RuntimePlatform.Android, 30)]
        [TestCase(RuntimePlatform.OSXPlayer, 60)]
        [TestCase(RuntimePlatform.OSXEditor, 60)]
        [TestCase(RuntimePlatform.WindowsPlayer, 60)]
        [TestCase(RuntimePlatform.LinuxPlayer, 60)]
        public void MirrorRefreshFollowsPlatformLimitAndSlowerFrames(RuntimePlatform platform, int limit)
        {
            using var settings = new GameSettings(new InMemoryKeyValueStore(), "", "", platform);
            Assert.That(settings.WaterReflectionRateLimit, Is.EqualTo(limit));
            foreach (int fps in new[] { 20, 24, 30, 45, 59, 60, 80, 90, 120, 144 })
            {
                var cadence = new WaterReflectionCadence();
                int draws = 0;
                for (int frame = 0; frame < fps; frame++)
                {
                    if (!cadence.TrySkip(1f / fps, limit, true))
                        draws++;
                }
                Assert.That(draws, Is.EqualTo(Math.Min(fps, limit)), $"Game at {fps} FPS");
            }
        }

        [TestCase(120, 30, .0001f)]
        [TestCase(120, 60, .0005f)]
        [TestCase(60, 30, .001f)]
        [TestCase(30, 30, .0008f)]
        [TestCase(60, 60, .0005f)]
        [TestCase(30, 30, .0024f)]
        public void MirrorRefreshKeepsEvenIntervalsAcrossSmallTimingVariations(int fps, int limit, float jitter)
        {
            var cadence = new WaterReflectionCadence();
            int period = fps / limit;
            for (int frame = 0; frame < 10 * fps; frame++)
            {
                float dt = 1f / fps + (frame / period % 2 == 0 ? -jitter : jitter);
                Assert.That(cadence.TrySkip(dt, limit, true), Is.EqualTo((frame + 1) % period != 0), $"Frame {frame}");
            }
        }

        [TestCase(1f / 60f, 1f / 30f, 90)]
        [TestCase(1f / 60f, 1f / 20f, 120)]
        [TestCase(.03f, .036666667f, 120)]
        public void MirrorRefreshRetainsProgressWhenFrameTimesStraddleTheLimit(float fast, float slow, int expected)
        {
            var cadence = new WaterReflectionCadence();
            int draws = 0;
            for (int frame = 0; frame < 120; frame++)
            {
                if (!cadence.TrySkip(frame % 2 == 0 ? fast : slow, 30, true))
                    draws++;
            }

            // At most the first fast frame can fall before the initial deadline.
            Assert.That(draws, Is.InRange(expected - 1, expected));
        }

        [TestCase(30, 1f / 60f, 4f / 60f)]
        [TestCase(30, 1f / 60f, 5f / 60f)]
        [TestCase(60, 1f / 120f, 4f / 120f)]
        public void MirrorRefreshFollowsRepeatedSlowFrames(int limit, float fast, float slow)
        {
            var cadence = new WaterReflectionCadence();
            Assert.That(cadence.TrySkip(slow, limit, true), Is.False);
            Assert.That(cadence.TrySkip(fast, limit, true), Is.True);
            for (int i = 0; i < 30; i++)
            {
                Assert.That(cadence.TrySkip(slow, limit, true), Is.False);
                Assert.That(cadence.TrySkip(fast, limit, true), Is.False);
            }

            cadence.TrySkip(fast, limit, false);
            Assert.That(cadence.TrySkip(slow, limit, true), Is.False);
            Assert.That(cadence.TrySkip(fast, limit, true), Is.True);
        }

        [TestCase(30)]
        [TestCase(60)]
        public void MirrorRefreshFollowsStallsSeparatedByOneMirrorPeriod(int limit)
        {
            var cadence = new WaterReflectionCadence();
            float fast = .5f / limit;
            float slow = 2f / limit;
            for (int i = 0; i < 10; i++)
            {
                Assert.That(cadence.TrySkip(slow, limit, true), Is.False);
                Assert.That(cadence.TrySkip(fast, limit, true), Is.EqualTo(i == 0));
                Assert.That(cadence.TrySkip(fast, limit, true), Is.False);
            }

            Assert.That(cadence.TrySkip(fast, limit, true), Is.True);
            Assert.That(cadence.TrySkip(slow, limit, true), Is.False);
            Assert.That(cadence.TrySkip(fast, limit, true), Is.True);
        }

        [TestCase(30, 3)]
        [TestCase(30, 4)]
        [TestCase(60, 3)]
        [TestCase(60, 4)]
        public void MirrorRefreshTracksRepeatedStallsAtAverageLimit(int limit, int shortFrames)
        {
            var cadence = new WaterReflectionCadence();
            float fast = .5f / limit;
            float slow = (shortFrames + 2) * fast;
            // Each cycle averages exactly one mirror period per displayed frame.
            for (int cycle = 0; cycle < 10; cycle++)
            {
                Assert.That(cadence.TrySkip(slow, limit, true), Is.False);
                for (int i = 0; i < shortFrames; i++)
                {
                    bool skip = cadence.TrySkip(fast, limit, true);
                    if (cycle > 0)
                        Assert.That(skip, Is.False, $"Cycle {cycle}, short frame {i}");
                }
            }

            // Once the hitch pattern ends, resume normal spacing immediately.
            Assert.That(cadence.TrySkip(fast, limit, true), Is.True);
            Assert.That(cadence.TrySkip(fast, limit, true), Is.False);
        }

        [TestCase(30)]
        [TestCase(60)]
        public void MirrorRefreshLimitsCatchUpAfterLongFrames(int limit)
        {
            var cadence = new WaterReflectionCadence();
            Assert.That(cadence.TrySkip(.3f, limit, true), Is.False);
            Assert.That(cadence.TrySkip(.3f, limit, true), Is.False);

            int draws = 0;
            for (int i = 0; i < 12; i++)
            {
                if (!cadence.TrySkip(.25f / limit, limit, true))
                    draws++;
            }

            // Three normal updates plus at most two recovered periods.
            Assert.That(draws, Is.InRange(3, 5));
        }

        [Test]
        public void MirrorRefreshDiscardsProgressAfterAStall()
        {
            var cadence = new WaterReflectionCadence();
            for (int i = 0; i < 3; i++)
                Assert.That(cadence.TrySkip(1f / 120f, 30, true), Is.True);

            Assert.That(cadence.TrySkip(.1f, 30, true), Is.False);
            Assert.That(cadence.TrySkip(1f / 120f, 30, true), Is.True);
        }

        [Test]
        public void MirrorRefreshKeepsFractionalTimeAndDiscardsOldPlaneProgress()
        {
            var cadence = new WaterReflectionCadence();
            int draws = 0;
            for (int frame = 0; frame < 100; frame++)
            {
                if (!cadence.TrySkip(frame % 2 == 0 ? .008f : .012f, 30, true))
                    draws++;
            }
            Assert.That(draws, Is.EqualTo(30));
            Assert.That(cadence.TrySkip(1f / 60f, 30, true), Is.True);
            Assert.That(cadence.TrySkip(1f / 60f, 30, false), Is.False);
            Assert.That(cadence.TrySkip(1f / 60f, 30, true), Is.True);
            Assert.That(cadence.TrySkip(1f / 20f, 30, true), Is.False);
        }

        private sealed class FakeTexture2D : ITexture2D
        {
            private readonly Func<int, int, (float r, float g, float b, float a)> _sampler;

            public object NativeObject => null;

            public bool IsNativeObjectDisposed
            {
                get; set;
            }

            public int Width
            {
                get;
            }

            public int Height
            {
                get;
            }

            public FakeTexture2D(int width, int height, Func<int, int, (float r, float g, float b, float a)> sampler)
            {
                Width = width;
                Height = height;
                _sampler = sampler;
            }

            public void SetWrapMode(Engine.Core.Abstraction.WrapMode wrapMode)
            {
            }

            public (float r, float g, float b, float a) GetPixel(int x, int y) => _sampler(x, y);

            public ISprite CreateSprite(float x, float y, float width, float height, float pivotX, float pivotY) => null;

            public void Destroy()
            {
                IsNativeObjectDisposed = true;
            }
        }

        private static WaterCameraSnapshot BuildCamera(Vector3 position, Vector3 lookTarget, float aspect = 16f / 9f, float fov = 45f)
        {
            Quaternion rotation = Quaternion.LookRotation((lookTarget - position).normalized, Vector3.up);
            Matrix4x4 view = Matrix4x4.TRS(position, rotation, Vector3.one).inverse;
            // Unity camera view space looks along -Z.
            view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * view;
            Matrix4x4 projection = Matrix4x4.Perspective(fov, aspect, 0.1f, 200f);
            Matrix4x4 vp = projection * view;
            Plane[] planes = GeometryUtility.CalculateFrustumPlanes(vp);
            return new WaterCameraSnapshot(position, rotation, vp, planes, aspect, fov);
        }

        [Test]
        public void WaterLookRespectsLocationTimeAndSeparatePools()
        {
#if PAL3
            var garden = WaterSceneStyle.Resolve(("q05", "q05"), Color.white, false, false);
            var forest = WaterSceneStyle.Resolve(("m10", "3"), Color.white, false, false);
            var ocean = WaterSceneStyle.Resolve(("m05", "2"), Color.white, false, false);
            var sea = ocean.ForSurface(Color.cyan, 60000f);
            Assert.That(sea.Kind, Is.EqualTo(WaterSceneStyle.Body.Sea));
            Assert.That(sea.Waves.w, Is.GreaterThan(1f));
            Assert.That(sea.Bow, Is.EqualTo(Vector4.zero));

            var ship = WaterSceneStyle.Resolve(("Q17", "Q17"), Color.white, false, false)
                .ForSurface(Color.cyan, 60000f, opaque: true);
            Assert.That(ship.Kind, Is.EqualTo(WaterSceneStyle.Body.Sea));
            Assert.That(ship.Bow, Is.EqualTo(new Vector4(23f, -0.58f, 1f, 0f)));
            Assert.That(ship.Waves.w, Is.GreaterThan(sea.Waves.w));
#elif PAL3A
            var garden = WaterSceneStyle.Resolve(("q01", "q01"), Color.white, false, false);
            var forest = WaterSceneStyle.Resolve(("m03", "1"), Color.white, false, false);
#endif
            var inner = garden.ForSurface(WaterMaterialStyle.DefaultPalette, 1315f);
            var outer = garden.ForSurface(WaterMaterialStyle.DefaultPalette, 25275f);
            var brook = forest.ForSurface(Color.cyan, 18905f);
            Assert.That(inner.Kind, Is.EqualTo(WaterSceneStyle.Body.Pond));
            Assert.That(outer.Kind, Is.EqualTo(WaterSceneStyle.Body.River));
            Assert.That(brook.Kind, Is.EqualTo(WaterSceneStyle.Body.Stream));
            Assert.That(inner.Water, Is.Not.EqualTo(outer.Water));
            Assert.That(inner.Water.g, Is.GreaterThan(inner.Water.b));
            Assert.That(inner.Water.b, Is.GreaterThan(inner.Water.r));
            Assert.That(brook.Water.g, Is.GreaterThan(brook.Water.b));
            Assert.That(inner.Sky.b, Is.GreaterThan(inner.Water.b + 0.2f));
            Assert.That(inner.Effects.y, Is.GreaterThan(0.75f));
            Assert.That(inner.Waves.y, Is.LessThan(outer.Waves.y));
            Assert.That(inner.Waves.z, Is.LessThan(outer.Waves.z));
            Assert.That(brook.Effects.x, Is.GreaterThan(inner.Effects.x));

            var day = WaterSceneStyle.Resolve(("q01", "b"), Color.white, false, false).ForSurface(Color.cyan, 25000f);
            var night = WaterSceneStyle.Resolve(("q01", "b"), Color.white, true, false).ForSurface(Color.cyan, 25000f);
            Assert.That(night.Water.grayscale, Is.LessThan(day.Water.grayscale));
            Assert.That(night.Waves.y, Is.LessThan(day.Waves.y));
            Assert.That(night.Effects.y, Is.LessThan(day.Effects.y));
        }

#if PAL3
        [TestCase("M04", "1")]
        [TestCase("m04", "2")]
        [TestCase("M05", "1")]
        [TestCase("m05", "2")]
        [TestCase("m05", "3")]
        public void SailingChannelsHideAbruptBedEdges(string city, string room)
        {
            var style = WaterSceneStyle.Resolve((city, room), Color.white, false, false);
            var look = style.ForSurface(Color.cyan, 25000f);
            Assert.That(look.Sailing, Is.True);
            Assert.That(look.Opaque, Is.True);
            Assert.That(look.Water.g > look.Water.b, Is.EqualTo(city.ToLowerInvariant() == "m04"));
            Assert.That(style.ForSurface(Color.red, 32f).Water, Is.EqualTo(look.Water));
        }
#endif

        [TestCase("m03")]
        [TestCase("q17")]
        [TestCase("m01")]
#if PAL3A
        [TestCase("m04")]
        [TestCase("m05")]
#endif
        public void OrdinaryWaterKeepsItsBottomVisible(string city)
        {
            var style = WaterSceneStyle.Resolve((city, city == "q17" ? city : "1"), Color.white, false, false);
            Assert.That(style.ForSurface(Color.cyan, 25000f).Sailing, Is.False);
        }

#if PAL3
        [TestCase("1", 96469f)]
        [TestCase("2", 45449f)]
        [TestCase("3", 24039f)]
        public void PilitangChannelsStayDeepBlueUnderWarmLight(string room, float area)
        {
            var torch = new Color32(255, 202, 149, 255);
            var style = WaterSceneStyle.Resolve(("M09", room), torch, false, true);
            var look = style.ForSurface(WaterMaterialStyle.DefaultPalette, area);

            Assert.That(look.Water.g, Is.LessThan(0.2f));
            Assert.That(look.Water.b, Is.GreaterThan(look.Water.g + 0.25f));
            Assert.That(look.Sky.b, Is.GreaterThan(look.Sky.g + 0.2f));
            Assert.That(look.Sky.grayscale, Is.LessThan(0.3f));
        }

#endif
        [TestCase(true, WaterQuality.RealtimeReflection)]
        [TestCase(false, WaterQuality.Off)]
        public void WaterQualityMigratesLegacyPreferenceAndRemembersSurfaceOnly(bool legacy, WaterQuality expected)
        {
            var store = new InMemoryKeyValueStore();
            store.Set("ToonWaterReflection", legacy);
            using (var settings = new GameSettings(store, "", "", RuntimePlatform.OSXEditor))
            {
                settings.InitOrLoadSettings();
                Assert.That(settings.ToonWaterQuality, Is.EqualTo(expected));
                settings.ToonWaterQuality = WaterQuality.Enhanced;
                settings.SaveSettings();
            }

            using var reloaded = new GameSettings(store, "", "", RuntimePlatform.OSXEditor);
            reloaded.InitOrLoadSettings();
            Assert.That(reloaded.ToonWaterQuality, Is.EqualTo(WaterQuality.Enhanced));
            Assert.That(reloaded.ToonWaterReflection, Is.False);
            reloaded.ResetSettings();
            Assert.That(reloaded.ToonWaterQuality, Is.EqualTo(WaterQuality.RealtimeReflection));
        }

        [Test]
        public void ExplicitWaterOffOverridesLegacyOnAfterReload()
        {
            var store = new InMemoryKeyValueStore();
            store.Set("ToonWaterReflection", true);
            store.Set("ToonWaterQuality", (WaterQuality)99);
            using (var settings = new GameSettings(store, "", "", RuntimePlatform.OSXEditor))
            {
                settings.InitOrLoadSettings();
                Assert.That(settings.ToonWaterQuality, Is.EqualTo(WaterQuality.RealtimeReflection));
                settings.ToonWaterQuality = WaterQuality.Off;
                settings.SaveSettings();
            }

            using var reloaded = new GameSettings(store, "", "", RuntimePlatform.OSXEditor);
            reloaded.InitOrLoadSettings();
            Assert.That(reloaded.ToonWaterQuality, Is.EqualTo(WaterQuality.Off));
        }

        [Test]
        public void ToonWaterReflectionDefaultsOnAndKeepsOptOutUntilReset()
        {
            var store = new InMemoryKeyValueStore();
            using (var settings = new GameSettings(store, "", "", RuntimePlatform.OSXEditor))
            {
                settings.InitOrLoadSettings();
                Assert.That(settings.ToonWaterReflection, Is.True);
                settings.ToonWaterReflection = false;
                settings.SaveSettings();
            }

            using var reloaded = new GameSettings(store, "", "", RuntimePlatform.OSXEditor);
            reloaded.InitOrLoadSettings();
            Assert.That(reloaded.ToonWaterReflection, Is.False);
            reloaded.ResetSettings();
            Assert.That(reloaded.ToonWaterReflection, Is.True);
        }

        [Test]
        public void WaterShadersLoadAndCompileWithoutErrors()
        {
            Shader reflection = Resources.Load<Shader>(WaterMaterialStyle.ReflectionShaderResourceName);
            Shader proxy = Resources.Load<Shader>(WaterMaterialStyle.ProxyShaderResourceName);
            Shader waterfall = Resources.Load<Shader>("Pal3Waterfall");

            Assert.That(reflection, Is.Not.Null, "Pal3ToonWaterReflection shader must be loadable from Resources.");
            Assert.That(proxy, Is.Not.Null, "Pal3WaterReflectionProxy shader must be loadable from Resources.");
            Assert.That(waterfall, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(waterfall), Is.False, "Pal3Waterfall must compile without errors.");
            Assert.That(ShaderUtil.ShaderHasError(reflection), Is.False, "Pal3ToonWaterReflection must compile without errors.");
            Assert.That(ShaderUtil.ShaderHasError(proxy), Is.False, "Pal3WaterReflectionProxy must compile without errors.");
        }

        [Test]
        public void GeometryAnalyzerAcceptsHorizontalQuadAndRejectsVerticalWaterfall()
        {
            var flatPositions = new List<Vector3>
            {
                new(0f, 3.5f, 0f),
                new(0f, 3.5f, 10f),
                new(10f, 3.5f, 10f),
                new(10f, 3.5f, 0f),
            };
            var triangles = new List<int> { 0, 1, 2, 0, 2, 3 };

            Assert.That(WaterSurfaceCandidate.TryAnalyzeHorizontalGeometry(flatPositions, triangles, out WaterGeometryAnalysis flat), Is.True);
            Assert.That(flat.IsHorizontal, Is.True);
            Assert.That(flat.LocalCentroid.y, Is.EqualTo(3.5f).Within(1e-4f));
            Assert.That(flat.HorizontalArea, Is.EqualTo(100f).Within(1e-3f));

            var waterfallPositions = new List<Vector3>
            {
                new(0f, 0f, 0f),
                new(0f, 10f, 0f),
                new(4f, 10f, 0f),
                new(4f, 0f, 0f),
            };
            Assert.That(WaterSurfaceCandidate.TryAnalyzeHorizontalGeometry(waterfallPositions, triangles, out WaterGeometryAnalysis waterfall), Is.False);
            Assert.That(waterfall.IsHorizontal, Is.False);
        }

        [Test]
        public void CpuPaletteSamplerComputesMeanAndFallsBackSafelyOnException()
        {
            var texture = new FakeTexture2D(16, 16, (x, y) => x < 8 ? (0.2f, 0.4f, 0.6f, 0.5f) : (0.4f, 0.8f, 0.2f, 0.5f));
            Color sampled = WaterMaterialStyle.SamplePaletteCpu(texture);
            Assert.That(sampled.r, Is.EqualTo(0.3f).Within(0.02f));
            Assert.That(sampled.g, Is.EqualTo(0.6f).Within(0.02f));
            Assert.That(sampled.b, Is.EqualTo(0.4f).Within(0.02f));
            Assert.That(sampled.a, Is.EqualTo(1f));

            var unreadable = new FakeTexture2D(16, 16, (_, _) => throw new InvalidOperationException("Not readable"));
            Assert.That(WaterMaterialStyle.SamplePaletteCpu(unreadable), Is.EqualTo(WaterMaterialStyle.DefaultPalette));
            Assert.That(WaterMaterialStyle.SamplePaletteCpu(null), Is.EqualTo(WaterMaterialStyle.DefaultPalette));
        }

        [Test]
        public void PlaneSelectionUsesTheRenderedEyeBeforeTheCameraTransformIsUpdated()
        {
            var owner = new GameObject("Scripted water view");
            try
            {
                var camera = owner.AddComponent<UnityEngine.Camera>();
                camera.enabled = false;
                var eye = new Vector3(0f, 18f, -25f);
                var rotation = Quaternion.LookRotation(new Vector3(0f, 5f, 5f) - eye);
                owner.transform.SetPositionAndRotation(eye, rotation);
                camera.worldToCameraMatrix = camera.worldToCameraMatrix;
                owner.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

                var snapshot = WaterCameraSnapshot.Capture(camera, new Plane[6]);
                Assert.That(Vector3.Distance(snapshot.Position, eye), Is.LessThan(.001f));
                Assert.That(Quaternion.Angle(snapshot.Rotation, rotation), Is.LessThan(.05f));
                var pool = new WaterCandidateSnapshot(1, 5f, new Bounds(new Vector3(0f, 5f, 5f), new Vector3(14f, .05f, 14f)), 196f, true);
                var selection = new WaterPlaneSelector().Select(new[] { pool }, snapshot, .016f, forceImmediate: true);
                Assert.That(selection.HasActivePlane, Is.True);
                Assert.That(owner.transform.position, Is.EqualTo(Vector3.zero));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void PlaneSelectorGroupsByHeightChoosesLargestVisibleAreaAndIsolatesOtherLayers()
        {
            var selector = new WaterPlaneSelector();
            WaterCameraSnapshot camera = BuildCamera(new Vector3(0f, 18f, -25f), new Vector3(0f, 5f, 10f));

            var lowerA = new WaterCandidateSnapshot(1, 5.0f, new Bounds(new Vector3(-6f, 5.0f, 5f), new Vector3(14f, 0.05f, 14f)), 196f, true);
            var lowerB = new WaterCandidateSnapshot(2, 5.1f, new Bounds(new Vector3(6f, 5.1f, 5f), new Vector3(14f, 0.05f, 14f)), 196f, true);
            var upperSmall = new WaterCandidateSnapshot(3, 10.5f, new Bounds(new Vector3(0f, 10.5f, 16f), new Vector3(4f, 0.05f, 4f)), 16f, true);
            var candidates = new[] { lowerA, lowerB, upperSmall };

            WaterPlaneSelection selection = selector.Select(candidates, camera, 0.016f, forceImmediate: true);
            Assert.That(selection.HasActivePlane, Is.True);
            Assert.That(selection.TotalGroupCount, Is.EqualTo(2));
            Assert.That(selection.ActivePlaneY, Is.EqualTo(5.05f).Within(0.05f));
            Assert.That(selection.ActiveWeight, Is.EqualTo(1f));

            // Both meshes in the lower group receive reflection; upper layer strictly gets zero.
            Assert.That(WaterPlaneSelector.GetCandidateWeight(lowerA, selection, selection.ActivePlaneY, true), Is.EqualTo(1f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(lowerB, selection, selection.ActivePlaneY, true), Is.EqualTo(1f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(upperSmall, selection, selection.ActivePlaneY, true), Is.EqualTo(0f));

            // Even a candidate in the active group must get zero if the rendered reflection plane Y is stale.
            Assert.That(WaterPlaneSelector.GetCandidateWeight(lowerA, selection, renderedPlaneY: 10.5f, true), Is.EqualTo(0f));
        }

        [Test]
        public void PlaneSelectorHandlesLargeWaterPlaneCrossingNearPlaneAtNarrowFov()
        {
            var selector = new WaterPlaneSelector();
            // Matches PAL3/PAL3A narrow-FOV camera looking down at a large 80m x 80m water surface
            // whose near corners lie behind the camera and far corners lie above the top frustum plane.
            WaterCameraSnapshot camera = BuildCamera(
                new Vector3(-94.38f, 12.39f, 112.29f),
                new Vector3(-94.38f, -1.38f, 92.63f),
                aspect: 16f / 9f,
                fov: 18f);

            var largePlane = new WaterCandidateSnapshot(
                1,
                -1.38f,
                new Bounds(new Vector3(-94.38f, -1.38f, 92.63f), new Vector3(83.5f, 0f, 79.5f)),
                6600f,
                isStatic: false);

            WaterPlaneSelection selection = selector.Select(new[] { largePlane }, camera, 0.016f, forceImmediate: true);
            Assert.That(selection.HasActivePlane, Is.True);
            Assert.That(selection.ActivePlaneY, Is.EqualTo(-1.38f).Within(0.01f));
            Assert.That(WaterPlaneSelector.EstimateScreenArea(largePlane.WorldBounds, camera.ViewProjection), Is.GreaterThan(0.9f));
        }

        [Test]
        public void PlaneSelectorAppliesHysteresisAndFadesOutBeforeSwitchingPlanes()
        {
            var selector = new WaterPlaneSelector();
            WaterCameraSnapshot lookAtA = BuildCamera(new Vector3(-12f, 12f, -15f), new Vector3(-10f, 2f, 0f));
            WaterCameraSnapshot lookAtB = BuildCamera(new Vector3(12f, 16f, -15f), new Vector3(10f, 8f, 0f));

            var planeA = new WaterCandidateSnapshot(10, 2.0f, new Bounds(new Vector3(-10f, 2.0f, 0f), new Vector3(16f, 0.05f, 16f)), 256f, true);
            var planeB = new WaterCandidateSnapshot(20, 8.0f, new Bounds(new Vector3(10f, 8.0f, 0f), new Vector3(16f, 0.05f, 16f)), 256f, true);
            var candidates = new[] { planeA, planeB };

            WaterPlaneSelection initial = selector.Select(candidates, lookAtA, 0.016f, forceImmediate: true);
            Assert.That(initial.ActivePlaneY, Is.EqualTo(2.0f).Within(0.01f));

            // Brief frame looking at B (below SwitchHoldSeconds) must not switch yet.
            WaterPlaneSelection held = selector.Select(candidates, lookAtB, 0.10f);
            Assert.That(held.ActivePlaneY, Is.EqualTo(2.0f).Within(0.01f));
            Assert.That(held.PlaneSwitched, Is.False);

            // Once hold duration passes, A fades out first before switching to B.
            bool switched = false;
            float previousWeight = held.ActiveWeight;
            bool observedFadeOut = false;
            for (int step = 0; step < 30 && !switched; step++)
            {
                WaterPlaneSelection next = selector.Select(candidates, lookAtB, 0.05f);
                if (!next.PlaneSwitched && next.ActiveWeight < previousWeight)
                {
                    observedFadeOut = true;
                }

                previousWeight = next.ActiveWeight;
                switched = next.PlaneSwitched;
                if (switched)
                {
                    Assert.That(next.ActivePlaneY, Is.EqualTo(8.0f).Within(0.01f));
                    Assert.That(next.ActiveWeight, Is.EqualTo(0f).Within(0.001f));
                }
            }

            Assert.That(observedFadeOut, Is.True, "Old plane must fade down before switching to new plane.");
            Assert.That(switched, Is.True, "Selector must eventually switch to dominant plane B.");

            // Subsequent frames fade B smoothly up to 1.
            WaterPlaneSelection fadedIn = selector.Select(candidates, lookAtB, 0.5f);
            Assert.That(fadedIn.ActivePlaneY, Is.EqualTo(8.0f).Within(0.01f));
            Assert.That(fadedIn.ActiveWeight, Is.EqualTo(1f).Within(0.001f));
        }

        [Test]
        public void PlaneSelectorTracksElevatingPlaneAndRecoversOnDisappearance()
        {
            var selector = new WaterPlaneSelector();
            WaterCameraSnapshot camera = BuildCamera(new Vector3(0f, 16f, -18f), new Vector3(0f, 6f, 0f));

            var moving = new WaterCandidateSnapshot(1, 7.5f, new Bounds(new Vector3(0f, 7.5f, 0f), new Vector3(12f, 0.05f, 12f)), 144f, false);
            var fallback = new WaterCandidateSnapshot(2, 5.0f, new Bounds(new Vector3(0f, 5.0f, 12f), new Vector3(6f, 0.05f, 6f)), 36f, true);

            WaterPlaneSelection start = selector.Select(new[] { moving, fallback }, camera, 0.016f, forceImmediate: true);
            Assert.That(start.ActivePlaneY, Is.EqualTo(7.5f).Within(0.01f));

            // Water drains downward step by step; selector tracks its changing Y without losing lock.
            for (int i = 1; i <= 10; i++)
            {
                float y = 7.5f - i * 0.15f;
                var drained = new WaterCandidateSnapshot(1, y, new Bounds(new Vector3(0f, y, 0f), new Vector3(12f, 0.05f, 12f)), 144f, false);
                WaterPlaneSelection step = selector.Select(new[] { drained, fallback }, camera, 0.05f);
                Assert.That(step.ActivePlaneY, Is.EqualTo(y).Within(0.01f));
            }

            // Moving plane deactivates and disappears; selector immediately switches to fallback plane.
            WaterPlaneSelection afterDeactivate = selector.Select(new[] { fallback }, camera, 0.05f);
            Assert.That(afterDeactivate.HasActivePlane, Is.True);
            Assert.That(afterDeactivate.PlaneSwitched, Is.True);
            Assert.That(afterDeactivate.ActivePlaneY, Is.EqualTo(5.0f).Within(0.01f));
        }

        private static GameObject CreateTestWaterQuad(string name, Vector3 center, float size, Material material, out Mesh mesh)
        {
            float half = size * 0.5f;
            mesh = new Mesh
            {
                name = name + " Mesh",
                vertices = new[]
                {
                    new Vector3(-half, 0f, -half),
                    new Vector3(-half, 0f, half),
                    new Vector3(half, 0f, half),
                    new Vector3(half, 0f, -half),
                },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject(name);
            go.transform.position = center;
            MeshFilter filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return go;
        }

        [TestCase("Pal3/ToonCutout", false)]
        [TestCase("Pal3/ToonTransparent", false)]
        [TestCase("Pal3/ToonOpaque", true)]
        public void MirrorPreservesAlphaForGeometryQueueMaterials(string shader, bool opaque)
        {
            var source = new Material(Shader.Find(shader)) { renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry };
            try
            {
                Assert.That(WaterReflectionRenderer.IsOpaqueSurface(source), Is.EqualTo(opaque));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
            }
        }

        [Test]
        public void StoppingAfterTurnKeepsWakeOrientation()
        {
            var wake = new WaterWake();
            wake.Advance(Vector3.zero, Vector2.right * 6f, .3f);
            wake.Advance(Vector3.zero, Vector2.up * 6f, .1f);
            wake.Advance(Vector3.zero, Vector2.zero, .05f);
            Assert.That(wake.Motion.x, Is.Positive);
            Assert.That(wake.Frame.z, Is.Zero);
            Assert.That(wake.Frame.w, Is.EqualTo(1f));
        }

        private static Color ReadMirrorPixel(WaterReflectionRenderer mirror, Texture2D pixel)
        {
            mirror.BindGlobals(0);
            var target = (RenderTexture)Shader.GetGlobalTexture("_Pal3WaterReflectionTex");
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target;
                pixel.ReadPixels(new Rect(target.width / 2, target.height / 2, 1, 1), 0, 0);
                return pixel.GetPixel(0, 0);
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void MirrorCompositesActorFadeOverTheExistingBackground(bool wall, bool secondActor)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.Ignore("Reading reflection pixels requires a graphics device.");
            }

            using var mirror = new WaterReflectionRenderer();
            using var style = new WaterMaterialStyle();
            var root = new GameObject("Mirror fade test");
            var material = new Material(Shader.Find("Pal3/ToonCutout"));
            var bank = new Material(Shader.Find("Pal3/ToonOpaque"));
            var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
            try
            {
                var camera = root.AddComponent<Camera>();
                camera.aspect = 1f;
                camera.transform.SetPositionAndRotation(new Vector3(0, 4, -10), Quaternion.LookRotation(new Vector3(0, -5, 10)));
                var prop = GameObject.CreatePrimitive(PrimitiveType.Cube);
                prop.transform.SetParent(root.transform);
                prop.transform.position = Vector3.up;
                prop.GetComponent<MeshRenderer>().sharedMaterial = material;
                var parent = new GameObject("Inactive scene");
                parent.transform.SetParent(root.transform);
                parent.SetActive(false);
                var scene = parent.AddComponent<Scene.GameScene>();
                scene.GetAllActorGameEntities().Add(1, new Engine.Core.Implementation.GameEntity(prop));
                material.SetFloat("_IsCharacter", 1f);
                material.SetTexture("_MainTex", Texture2D.whiteTexture);
                Color background = Color.clear;
                if (wall)
                {
                    var behind = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    behind.transform.SetParent(root.transform);
                    behind.transform.position = new Vector3(0, 2, 2);
                    behind.transform.localScale = new Vector3(4, 3, 1);
                    behind.GetComponent<MeshRenderer>().sharedMaterial = bank;
                    bank.SetTexture("_MainTex", Texture2D.whiteTexture);
                    background = Color.red;
                    if (secondActor)
                    {
                        // Register the distant actor last to exercise back-to-front ordering.
                        scene.GetAllActorGameEntities().Add(2, new Engine.Core.Implementation.GameEntity(behind));
                        bank.SetFloat("_IsCharacter", 1f);
                        background = new Color(.5f, 0, 0, .5f);
                    }

                    bank.SetColor("_TintColor", new Color(1, 0, 0, background.a));
                }

                void CheckPixel(float opacity)
                {
                    int renders = mirror.RenderCount;
                    Assert.IsTrue(mirror.Render(camera, root.transform, scene, style, 0, null));
                    Assert.AreEqual(renders + 1, mirror.RenderCount);
                    Color actual = ReadMirrorPixel(mirror, pixel);
                    Color expected = Color.Lerp(background, Color.white, opacity);
                    Assert.That(actual.r, Is.EqualTo(expected.r).Within(.01f));
                    Assert.That(actual.g, Is.EqualTo(expected.g).Within(.01f));
                    Assert.That(actual.b, Is.EqualTo(expected.b).Within(.01f));
                    Assert.That(actual.a, Is.EqualTo(expected.a).Within(.01f));
                }

                foreach (float opacity in new[] { 1f, .5f, .06f, .05f, .01f, .002f, 0f, .25f })
                {
                    material.SetColor("_TintColor", new Color(1, 1, 1, opacity));
                    CheckPixel(opacity);
                    int draws = opacity == 0f ? 0 : opacity == 1f ? 1 : 2;
                    Assert.AreEqual(draws + (secondActor ? 2 : 0), mirror.LastCharacterDrawCount);
                }

                pixel.SetPixel(0, 0, Color.clear);
                pixel.Apply();
                material.SetTexture("_MainTex", pixel);
                CheckPixel(0f);
                scene.GetAllActorGameEntities().Clear();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(bank);
                UnityEngine.Object.DestroyImmediate(pixel);
            }
        }

        [Test]
        public void MirrorAppliesVertexColorAndAlphaOnlyToOptedInRenderersSharingAMaterial()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.Ignore("Reading reflection pixels requires a graphics device.");
            }

            using var mirror = new WaterReflectionRenderer();
            using var style = new WaterMaterialStyle();
            var root = new GameObject("Vertex color mirror test");
            var material = new Material(Shader.Find("Pal3/ToonCutout"));
            var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
            Mesh mesh = null;
            try
            {
                var camera = root.AddComponent<Camera>();
                camera.aspect = 1f;
                camera.transform.SetPositionAndRotation(new Vector3(0, 4, -10), Quaternion.LookRotation(new Vector3(0, -5, 10)));
                var colored = GameObject.CreatePrimitive(PrimitiveType.Cube);
                colored.transform.SetParent(root.transform);
                colored.transform.position = Vector3.up;
                var filter = colored.GetComponent<MeshFilter>();
                mesh = UnityEngine.Object.Instantiate(filter.sharedMesh);
                filter.sharedMesh = mesh;
                var colors = new Color32[mesh.vertexCount];
                Array.Fill(colors, new Color32(255, 0, 0, 255));
                mesh.colors32 = colors;
                material.SetTexture("_MainTex", Texture2D.whiteTexture);
                var renderer = colored.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                var plain = UnityEngine.Object.Instantiate(colored, root.transform);
                var properties = new MaterialPropertyBlock();
                properties.SetFloat("_GbVertexColor", 1f);
                renderer.SetPropertyBlock(properties);

                Color Sample(bool showColor)
                {
                    colored.SetActive(showColor);
                    plain.SetActive(!showColor);
                    Assert.IsTrue(mirror.Render(camera, root.transform, null, style, 0, null));
                    Assert.AreEqual(1, mirror.LastProxyDrawCount);
                    return ReadMirrorPixel(mirror, pixel);
                }

                Color red = Sample(true);
                Assert.That(red.r, Is.GreaterThan(.9f));
                Assert.That(red.g + red.b, Is.LessThan(.1f));
                Color white = Sample(false);
                Assert.That(Mathf.Min(white.r, white.g, white.b), Is.GreaterThan(.9f));
                Assert.AreEqual(2, mirror.CachedSceneMaterialCount);

                // Replace the texture on the same source without invalidating either proxy.
                int culls = mirror.StaticCullCount;
                pixel.SetPixel(0, 0, Color.blue);
                pixel.Apply();
                material.SetTexture("_MainTex", pixel);
                Color blue = Sample(false);
                Assert.That(blue.b, Is.GreaterThan(.9f));
                Assert.That(blue.r + blue.g, Is.LessThan(.1f));
                Assert.That(Sample(true).r, Is.LessThan(.1f));
                material.SetTexture("_MainTex", Texture2D.whiteTexture);
                Assert.That(Sample(true).r, Is.GreaterThan(.9f));
                Assert.That(mirror.StaticCullCount, Is.EqualTo(culls));
                Assert.AreEqual(2, mirror.CachedSceneMaterialCount);

                Array.Fill(colors, new Color32(255, 0, 0, 0));
                mesh.colors32 = colors;
                Assert.That(Sample(true).a, Is.LessThan(.01f));
                Assert.That(Sample(false).a, Is.GreaterThan(.9f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(pixel);
            }
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void ProxyWarmupSubmitsEachMeshVariantOnceAcrossScenes(bool plainActive, bool coloredActive)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.Ignore("Warming the reflection pass requires a graphics device.");
            }

            using var mirror = new WaterReflectionRenderer();
            using var style = new WaterMaterialStyle();
            var root = new GameObject("Water proxy warmup");
            var material = new Material(Shader.Find("Pal3/ToonCutout"));
            Mesh mesh = null;
            try
            {
                var camera = root.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 4, -10), Quaternion.LookRotation(new Vector3(0, -5, 10)));
                var colored = GameObject.CreatePrimitive(PrimitiveType.Cube);
                colored.isStatic = true;
                colored.transform.SetParent(root.transform);
                colored.transform.position = Vector3.up;
                var filter = colored.GetComponent<MeshFilter>();
                mesh = UnityEngine.Object.Instantiate(filter.sharedMesh);
                filter.sharedMesh = mesh;
                var colors = new Color32[mesh.vertexCount];
                Array.Fill(colors, new Color32(255, 0, 0, 255));
                mesh.colors32 = colors;
                colored.GetComponent<MeshRenderer>().sharedMaterial = material;
                var plain = UnityEngine.Object.Instantiate(colored, root.transform);
                var properties = new MaterialPropertyBlock();
                properties.SetFloat("_GbVertexColor", 1f);
                colored.GetComponent<MeshRenderer>().SetPropertyBlock(properties);

                void Prepare(ProxyVariant expected)
                {
                    // The first frame rebuilds the proxy scene, the second caches its draws.
                    mirror.Render(camera, root.transform, null, style, 0, null, prepareOnly: true);
                    mirror.Render(camera, root.transform, null, style, 0, null, prepareOnly: true);
                    Assert.That(mirror.PrepareProxyPass(), Is.EqualTo(expected));
                    Assert.That(mirror.PrepareProxyPass(), Is.EqualTo(ProxyVariant.None));
                    Assert.That(mirror.RenderCount, Is.Zero);
                }

                plain.SetActive(plainActive);
                colored.SetActive(coloredActive);
                ProxyVariant first = (plainActive ? ProxyVariant.Plain : ProxyVariant.None) |
                    (coloredActive ? ProxyVariant.VertexColor : ProxyVariant.None);
                Prepare(first);

                mirror.ReleaseProxyCache();
                plain.SetActive(true);
                colored.SetActive(true);
                Prepare((ProxyVariant.Plain | ProxyVariant.VertexColor) & ~first);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        [TestCase(30)]
        [TestCase(60)]
        public void BattleMirrorLimitsMovingViewsAndRefreshesAfterCuts(int limit)
        {
            using var mirror = new WaterReflectionRenderer();
            using var style = new WaterMaterialStyle();
            var root = new GameObject("Battle arena");
            var camera = root.AddComponent<Camera>();
            try
            {
                int frame = 0;
                void Draw(int expected, float level = 0)
                {
                    Assert.IsTrue(mirror.RenderBattle(camera, root.transform, style, level, frame++ / 120d, limit));
                    Assert.AreEqual(expected, mirror.RenderCount);
                }

                camera.transform.position = new Vector3(0, 4, -10);
                Draw(1);
                for (int i = 1; i <= 12; i++)
                {
                    camera.transform.position += Vector3.right * .1f;
                    int expected = 1 + i * limit / 120;
                    Draw(expected);
                    Assert.IsTrue(mirror.RenderBattle(camera, root.transform, style, 0f, (frame - 1) / 120d, limit));
                    Assert.AreEqual(expected, mirror.RenderCount);
                }

                int count = mirror.RenderCount;
                for (int i = 0; i < 8; i++)
                    Draw(count);

                camera.transform.position += Vector3.right;
                Draw(++count);
                camera.transform.position += Vector3.right;
                Draw(count);
                mirror.InvalidateBattleMirror();
                frame--;
                Draw(++count);
                Draw(++count, 1f);
                mirror.MarkProxySceneDirty();
                Draw(++count, 1f);
                var properties = new MaterialPropertyBlock();
                mirror.BindMirror(properties);
                ((RenderTexture)properties.GetTexture("_Pal3WaterReflectionTex")).Release();
                Draw(++count, 1f);
                frame += 12;
                camera.transform.position += Vector3.right;
                Draw(++count, 1f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void StaticBattleMirrorReusesOnlyValidImagesForTheSameView()
        {
            using var mirror = new WaterReflectionRenderer();
            using var style = new WaterMaterialStyle();
            var root = new GameObject("Battle arena");
            var camera = new GameObject("Battle camera").AddComponent<Camera>();
            try
            {
                camera.transform.position = new Vector3(0, 4, -10);
                void Draw(int expected, float level = 0)
                {
                    Assert.IsTrue(mirror.Render(camera, root.transform, null, style, level, null, staticBattle: true));
                    Assert.AreEqual(expected, mirror.RenderCount);
                }

                Draw(1);
                Draw(1);
                camera.transform.position += Vector3.right;
                Draw(2);
                camera.fieldOfView += 5f;
                Draw(3);
                Draw(4, 1f);
                Draw(4, 1f);
                var properties = new MaterialPropertyBlock();
                mirror.BindMirror(properties);
                ((RenderTexture)properties.GetTexture("_Pal3WaterReflectionTex")).Release();
                Draw(5, 1f);
                mirror.MarkProxySceneDirty();
                Draw(6, 1f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void UnbatchedFadeInPreparesAtMostSixtyFourSectionsEvenWhenMaterialsAreShared()
        {
            using var mirror = new WaterReflectionRenderer();
            using var style = new WaterMaterialStyle();
            var root = new GameObject("Static bank");
            var shared = new Material(Shader.Find("Pal3/ToonOpaque"));
            var last = new Material(shared);
            try
            {
                var camera = root.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 4, -10), Quaternion.LookRotation(new Vector3(0, -4, 10)));
                // Empty material slots must not consume the budget of drawable sections.
                for (int i = -64; i < 65; i++)
                {
                    var section = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    section.transform.SetParent(root.transform, false);
                    section.transform.position = Vector3.up;
                    section.isStatic = true;
                    section.GetComponent<MeshRenderer>().sharedMaterial = i < 0 ? null : i < 64 ? shared : last;
                }

                // A rebuild consumes the preparation frame. The next zero-weight
                // view has no cutout batches and can still prime the first 64.
                Assert.IsFalse(mirror.Render(camera, root.transform, null, style, 0, null, prepareOnly: true));
                Assert.AreEqual(0, mirror.CachedSceneMaterialCount);
                Assert.IsFalse(mirror.Render(camera, root.transform, null, style, 0, null, prepareOnly: true));
                Assert.AreEqual(1, mirror.CachedSceneMaterialCount);
                Assert.AreEqual(0, mirror.LastProxyDrawCount);
                Assert.IsTrue(mirror.Render(camera, root.transform, null, style, 0, null));
                Assert.AreEqual(2, mirror.CachedSceneMaterialCount);
                Assert.AreEqual(65, mirror.LastProxyDrawCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(shared);
                UnityEngine.Object.DestroyImmediate(last);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AnimatedPropCanGrowIntoTheMirrorWithoutRebuildingTheScene(bool incremental)
        {
            using var mirror = new WaterReflectionRenderer();
            using var style = new WaterMaterialStyle();
            var root = new GameObject("Animated bank");
            var material = new Material(Shader.Find("Pal3/ToonOpaque"));
            Mesh mesh = null;
            try
            {
                var camera = root.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 4, -10), Quaternion.LookRotation(new Vector3(0, -4, 10)));
                if (incremental)
                    Assert.IsTrue(mirror.Render(camera, root.transform, null, style, 0, null));

                var prop = GameObject.CreatePrimitive(PrimitiveType.Cube);
                prop.transform.SetParent(root.transform, false);
                prop.transform.position = Vector3.up;
                prop.GetComponent<MeshRenderer>().sharedMaterial = material;
                var filter = prop.GetComponent<MeshFilter>();
                mesh = UnityEngine.Object.Instantiate(filter.sharedMesh);
                filter.sharedMesh = mesh;
                var vertices = mesh.vertices;

                // CVD animation changes vertices in place while the camera stays still.
                void CheckPose(float scale, int expected)
                {
                    mesh.vertices = Array.ConvertAll(vertices, vertex => vertex * scale);
                    mesh.RecalculateBounds();
                    Assert.IsTrue(mirror.Render(camera, root.transform, null, style, 0, null));
                    Assert.AreEqual(expected, mirror.LastProxyDrawCount);
                }

                mesh.vertices = Array.ConvertAll(vertices, vertex => vertex * .02f);
                mesh.RecalculateBounds();
                if (incremental)
                    mirror.UpdateProp(root.transform, prop.transform, true);
                CheckPose(.02f, 0);
                int culls = mirror.StaticCullCount;
                CheckPose(1f, 1);
                CheckPose(.02f, 0);
                CheckPose(1f, 1);
                Assert.AreEqual(culls, mirror.StaticCullCount);
                mirror.UpdateProp(root.transform, prop.transform, false);
                CheckPose(1f, 0);
                Assert.AreEqual(0, mirror.CachedSceneMaterialCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void MirrorIncludesPropsReactivatedAfterTheInitialScan()
        {
            using var mirror = new WaterReflectionRenderer();
            using var style = new WaterMaterialStyle();
            var root = new GameObject("Mirror test");
            var material = new Material(Shader.Find("Pal3/ToonOpaque"));
            try
            {
                var camera = root.AddComponent<Camera>();
                camera.transform.SetPositionAndRotation(new Vector3(0, 4, -10), Quaternion.LookRotation(new Vector3(0, -4, 10)));
                var model = root.AddComponent<Rendering.Renderer.PolyModelRenderer>();
                var prop = GameObject.CreatePrimitive(PrimitiveType.Cube);
                prop.transform.SetParent(root.transform, false);
                prop.transform.position = Vector3.up;
                var renderer = prop.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                prop.SetActive(false);
                var sceneRoot = new GameObject("Inactive scene");
                sceneRoot.transform.SetParent(root.transform);
                sceneRoot.SetActive(false);
                var scene = sceneRoot.AddComponent<Scene.GameScene>();
                var layer = root.AddComponent<Scene.Details.SceneDetailLayer>();
                typeof(Scene.GameScene).GetProperty(nameof(scene.DetailLayer)).SetValue(scene, layer);
                void CheckDraws(int count)
                {
                    Assert.IsTrue(mirror.Render(camera, root.transform, scene, style, 0, null));
                    Assert.AreEqual(count, mirror.LastProxyDrawCount);
                }
                CheckDraws(0);
                Assert.AreEqual(0, mirror.CachedSceneMaterialCount);
                prop.transform.position = new Vector3(0, 1, -100);
                prop.SetActive(true);
                CheckDraws(0);
                Assert.AreEqual(0, mirror.CachedSceneMaterialCount);
                prop.transform.position = Vector3.up;
                model.SetOpacity(0f);
                CheckDraws(0);
                model.SetOpacity(1f);
                CheckDraws(1);
                model.SetOpacity(0f);
                CheckDraws(0);
                model.SetOpacity(1f);
                Assert.AreEqual(1, mirror.CachedSceneMaterialCount);
                renderer.forceRenderingOff = true;
                layer.SetReflectionSource(renderer, true);
                CheckDraws(0);
                layer.SetReflectionSource(renderer, false);
                Assert.IsTrue(renderer.forceRenderingOff);
                renderer.forceRenderingOff = false;
                layer.SetReflectionSource(renderer, true);
                Assert.IsTrue(renderer.forceRenderingOff);
                CheckDraws(1);
                renderer.enabled = false;
                CheckDraws(0);
                renderer.enabled = true;
                prop.SetActive(false);
                CheckDraws(0);
                prop.SetActive(true);
                layer.SetReflectionSource(renderer, false);
                Assert.IsFalse(renderer.forceRenderingOff);
                CheckDraws(1);
                Assert.AreEqual(1, mirror.CachedSceneMaterialCount);
                // Newly spawned props can share a material with an existing mesh.
                // Removing one must neither free its neighbour's proxy nor leak a draw.
                var second = UnityEngine.Object.Instantiate(prop, root.transform);
                for (int i = 0; i < 3; i++)
                {
                    mirror.UpdateProp(root.transform, second.transform, true);
                    CheckDraws(2);
                    Assert.AreEqual(1, mirror.CachedSceneMaterialCount);
                    mirror.UpdateProp(root.transform, second.transform, false);
                    CheckDraws(1);
                    Assert.AreEqual(1, mirror.CachedSceneMaterialCount);
                }
                UnityEngine.Object.DestroyImmediate(second);
                mirror.UpdateProp(root.transform, prop.transform, false);
                CheckDraws(0);
                Assert.AreEqual(0, mirror.CachedSceneMaterialCount);
                mirror.ReleaseProxyCache();
                Assert.AreEqual(0, mirror.CachedSceneMaterialCount);
                CheckDraws(1);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void ControllerReusesMirrorsAndRefreshesWhenWaterHeightChanges()
        {
            var store = new InMemoryKeyValueStore();
            using var settings = new GameSettings(store, "", "", RuntimePlatform.IPhonePlayer);
            settings.InitOrLoadSettings();
            settings.ToonRendering = true;
            settings.ToonWaterReflection = true;

            var registry = new WaterSurfaceRegistry();
            var camObj = new GameObject("TestRealtimeWaterCamera");
            Material originalMat = new(Shader.Find("Hidden/InternalErrorShader"));
            GameObject waterObj = null;
            Mesh waterMesh = null;
            try
            {
                Camera cam = camObj.AddComponent<Camera>();
                cam.fieldOfView = 45f;
                cam.aspect = 16f / 9f;
                Vector3 pos = new(0f, 12f, -14f);
                Quaternion rot = Quaternion.LookRotation((new Vector3(0f, 5f, 0f) - pos).normalized, Vector3.up);
                cam.transform.SetPositionAndRotation(pos, rot);

                WaterReflectionController controller = camObj.AddComponent<WaterReflectionController>();
                controller.Bind(settings, registry);
                Assert.That(controller.IsFeatureEnabled, Is.True);

                waterObj = CreateTestWaterQuad("RealtimeWaterQuad", new Vector3(0f, 5f, 0f), 16f, originalMat, out waterMesh);
                MeshRenderer renderer = waterObj.GetComponent<MeshRenderer>();
                var candidate = new WaterSurfaceCandidate(
                    renderer,
                    originalMat,
                    null,
                    new WaterGeometryAnalysis(true, Vector3.zero, 256f, 1f),
                    isStatic: false);
                registry.Register(candidate);

                float t = 1f;
                controller.ResetCounters();

                // Frame 0: initial realtime reflection render.
                controller.RefreshNow(explicitTime: t, explicitDeltaTime: 1f / 60f, forceImmediateSelection: true);
                Assert.That(controller.RenderCount, Is.EqualTo(1));
                Assert.That(controller.Renderer.HasReflectionTexture, Is.True);
                Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(5f).Within(1e-3f));

                // Five stationary frames after the initial draw, with waves advancing on reused frames.
                for (int i = 1; i <= 5; i++)
                {
                    t += 1f / 60f;
                    controller.RefreshNow(explicitTime: t, explicitDeltaTime: 1f / 60f);
                }

                Assert.That(controller.RenderCount, Is.EqualTo(3));
                Assert.That(Shader.GetGlobalFloat("_Pal3WaterTime"), Is.EqualTo(t));

                Assert.That(controller.Renderer.StaticCullCount, Is.EqualTo(1));

                // Slow motion continues at 30 Hz.
                for (int i = 1; i <= 5; i++)
                {
                    t += 1f / 60f;
                    Quaternion slowRot = Quaternion.Euler(rot.eulerAngles.x, rot.eulerAngles.y + i * 0.2f, 0f);
                    cam.transform.SetPositionAndRotation(pos + new Vector3(i * 0.05f, 0f, 0f), slowRot);
                    controller.RefreshNow(explicitTime: t, explicitDeltaTime: 1f / 60f);
                }

                Assert.That(controller.RenderCount, Is.EqualTo(6));

                // Camera motion must not bypass the mobile rate limit.
                for (int i = 1; i <= 5; i++)
                {
                    t += 1f / 60f;
                    Vector3 fastPos = new(i * 1.5f, 12f, -14f);
                    Quaternion fastRot = Quaternion.LookRotation((new Vector3(0f, 5f, 0f) - fastPos).normalized, Vector3.up);
                    cam.transform.SetPositionAndRotation(fastPos, fastRot);
                    controller.RefreshNow(explicitTime: t, explicitDeltaTime: 1f / 60f);
                }

                Assert.That(controller.RenderCount, Is.EqualTo(8));

                // 5 water elevation change frames while camera is still: every frame renders at the new height.
                cam.transform.SetPositionAndRotation(pos, rot);
                for (int i = 1; i <= 5; i++)
                {
                    t += 1f / 60f;
                    float y = 5f + i * 0.12f;
                    waterObj.transform.position = new Vector3(0f, y, 0f);
                    controller.RefreshNow(explicitTime: t, explicitDeltaTime: 1f / 60f);
                    Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(y).Within(1e-3f));
                }

                Assert.That(controller.RenderCount, Is.EqualTo(13), "Water height changes must render every frame.");

                Assert.That(controller.Renderer.StaticCullCount, Is.EqualTo(11), "Camera motion and water height must invalidate visibility.");
                controller.NotifySceneGeometryChanged();
                controller.RefreshNow(explicitTime: t, explicitDeltaTime: 1f / 60f);
                Assert.That(controller.Renderer.StaticCullCount, Is.EqualTo(12), "Rebuilt proxies must be culled again.");

                // Small height changes on a ramp must not force a redraw on every frame.
                int beforeRamp = controller.RenderCount;
                for (int i = 1; i <= 12; i++)
                {
                    float y = 5.6f + i * .001f;
                    waterObj.transform.position = new Vector3(0f, y, 0f);
                    controller.RefreshNow(explicitDeltaTime: 1f / 120f);
                    Assert.That(controller.RenderCount, Is.EqualTo(beforeRamp + i / 4));
                    Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(y).Within(.004f));
                }

                int beforeSurface = controller.RenderCount;
                var surface = renderer.sharedMaterial;
                settings.ToonWaterQuality = WaterQuality.Enhanced;
                Assert.That(renderer.sharedMaterial, Is.SameAs(surface));
                Assert.That(surface.GetFloat("_ReflectionWeight"), Is.Zero);
                Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);
                Assert.That(controller.LastSelection.NeedsRefraction, Is.True);
                Assert.That(controller.LastSelection.HasActivePlane, Is.False);
                controller.RefreshNow(explicitTime: 8f, explicitDeltaTime: 1f / 120f, forceImmediateSelection: true);
                Assert.That(controller.RenderCount, Is.EqualTo(beforeSurface));
                Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);
                Assert.That(controller.LastSelection.HasActivePlane, Is.False);
                Assert.That(controller.LastSelection.NeedsRefraction, Is.True);
                Assert.That(renderer.sharedMaterial.shader.name, Is.EqualTo(WaterMaterialStyle.ReflectionShaderName));
                Assert.That(renderer.sharedMaterial.GetFloat("_ReflectionWeight"), Is.Zero);
                Assert.That(Shader.GetGlobalFloat("_Pal3WaterTime"), Is.EqualTo(8f));
                settings.ToonWaterQuality = WaterQuality.RealtimeReflection;
                controller.RefreshNow(forceImmediateSelection: true);
                Assert.That(controller.RenderCount, Is.EqualTo(beforeSurface + 1));

                // Look away from water: must NOT render while no primary water plane is visible.
                int countBeforeOffscreen = controller.RenderCount;
                int skippedBeforeOffscreen = controller.SkippedRenderCount;
                cam.transform.SetPositionAndRotation(pos, Quaternion.Euler(-75f, 180f, 0f));
                for (int i = 1; i <= 3; i++)
                {
                    t += 1f / 60f;
                    controller.RefreshNow(explicitTime: t, explicitDeltaTime: 1f / 60f);
                    Assert.That(controller.LastSelection.HasActivePlane, Is.False);
                }

                Assert.That(controller.RenderCount, Is.EqualTo(countBeforeOffscreen), "Off-screen water must not trigger reflection draws.");
                Assert.That(controller.SkippedRenderCount, Is.EqualTo(skippedBeforeOffscreen + 3));
                controller.HandleLowMemory();
                Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);

                // A cut from dry land to water must not be mistaken for scene entry.
                cam.transform.SetPositionAndRotation(pos, rot);
                controller.NotifyCameraCut();
                controller.RefreshNow(explicitDeltaTime: 1f / 120f);
                Assert.That(controller.RenderCount, Is.EqualTo(countBeforeOffscreen + 1));
                Assert.That(candidate.AppliedWeight, Is.EqualTo(1f));
                int beforeHide = controller.RenderCount;

                renderer.forceRenderingOff = true;
                controller.RefreshNow(forceImmediateSelection: true);
                Assert.That(controller.ActiveCandidateCount, Is.Zero);
                Assert.That(renderer.sharedMaterial, Is.SameAs(originalMat));
                Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);

                renderer.forceRenderingOff = false;
                cam.cullingMask = 0;
                controller.RefreshNow(forceImmediateSelection: true);
                Assert.That(controller.RenderCount, Is.EqualTo(beforeHide));
                cam.cullingMask = ~0;
                controller.RefreshNow(forceImmediateSelection: true);
                Assert.That(controller.RenderCount, Is.EqualTo(beforeHide + 1));

                // Re-enter without forcing an immediate reflection. Prepare the new view at
                // zero weight and use the same cull for the first visible reflection.
                controller.NotifySceneChanged();
                controller.NotifyCameraCut();
                int beforeFade = controller.RenderCount;
                int beforeCull = controller.Renderer.StaticCullCount;
                controller.RefreshNow(explicitDeltaTime: 1f / 60f);
                Assert.That(controller.LastSelection.HasActivePlane, Is.True);
                Assert.That(controller.LastSelection.ActiveWeight, Is.Zero);
                Assert.That(controller.Renderer.StaticCullCount, Is.EqualTo(beforeCull + 1));
                Assert.That(controller.RenderCount, Is.EqualTo(beforeFade));
                Assert.That(controller.Renderer.LastProxyDrawCount, Is.Zero);

                controller.RefreshNow(explicitDeltaTime: 1f / 60f);
                Assert.That(controller.LastSelection.ActiveWeight, Is.Positive);
                Assert.That(controller.RenderCount, Is.EqualTo(beforeFade + 1));
                Assert.That(controller.Renderer.StaticCullCount, Is.EqualTo(beforeCull + 1));
                Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(waterObj.transform.position.y).Within(1e-3f));

                controller.Detach();
                Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);
            }
            finally
            {
                if (waterObj != null)
                {
                    UnityEngine.Object.DestroyImmediate(waterObj);
                }

                if (waterMesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(waterMesh);
                }

                if (camObj != null)
                {
                    UnityEngine.Object.DestroyImmediate(camObj);
                }

                if (originalMat != null)
                {
                    UnityEngine.Object.DestroyImmediate(originalMat);
                }
            }
        }

        [Test]
        public void PlaneSelectorPrefersHigherCentralStreamOverBuriedMapWideLowerPlane()
        {
            var selector = new WaterPlaneSelector();
            Vector3 pivot = new(-24f, 4.924f, -12f);
            Quaternion rot = Quaternion.Euler(29f, 168f, 0f);
            Vector3 camPos = pivot - rot * Vector3.forward * 22f;
            WaterCameraSnapshot camera = BuildCamera(camPos, pivot, aspect: 16f / 9f, fov: 45f);

            var buriedLower = new WaterCandidateSnapshot(
                1,
                -0.825f,
                new Bounds(new Vector3(0f, -0.825f, 0f), new Vector3(140f, 0.05f, 140f)),
                19600f,
                isStatic: true);
            var centralStream = new WaterCandidateSnapshot(
                2,
                4.924f,
                new Bounds(new Vector3(-24f, 4.924f, -12f), new Vector3(22f, 0.05f, 22f)),
                180f,
                isStatic: true);

            WaterPlaneSelection selection = selector.Select(new[] { buriedLower, centralStream }, camera, 0.016f, forceImmediate: true);
            Assert.That(selection.HasActivePlane, Is.True);
            Assert.That(selection.ActivePlaneY, Is.EqualTo(4.924f).Within(0.02f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(centralStream, selection, selection.ActivePlaneY, true), Is.EqualTo(1f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(buriedLower, selection, selection.ActivePlaneY, true), Is.EqualTo(0f));
        }

        [Test]
        public void PlaneSelectorPrefersCentralDrainingPoolOverSaturatedLowerAndFarUpperLayers()
        {
            var selector = new WaterPlaneSelector();
            Vector3 pivot = new(0f, 7.545f, 0f);
            Quaternion rot = Quaternion.Euler(34f, 146f, 0f);
            Vector3 camPos = pivot - rot * Vector3.forward * 30f;
            WaterCameraSnapshot camera = BuildCamera(camPos, pivot, aspect: 16f / 9f, fov: 45f);

            var lowerMapWide = new WaterCandidateSnapshot(
                1,
                5.167f,
                new Bounds(new Vector3(0f, 5.167f, 0f), new Vector3(140f, 0.05f, 140f)),
                19600f,
                isStatic: true);
            var upperCornerPool = new WaterCandidateSnapshot(
                2,
                10.569f,
                new Bounds(pivot + rot * Vector3.forward * 20f + rot * Vector3.left * 14f + new Vector3(0f, 3.024f, 0f), new Vector3(6f, 0.05f, 6f)),
                36f,
                isStatic: true);
            var centralMoat = new WaterCandidateSnapshot(
                3,
                7.545f,
                new Bounds(new Vector3(0f, 7.545f, 0f), new Vector3(18f, 0.05f, 18f)),
                260f,
                isStatic: false);

            WaterPlaneSelection initial = selector.Select(new[] { lowerMapWide, upperCornerPool, centralMoat }, camera, 0.016f, forceImmediate: true);
            Assert.That(initial.HasActivePlane, Is.True);
            Assert.That(initial.ActivePlaneY, Is.EqualTo(7.545f).Within(0.02f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(centralMoat, initial, initial.ActivePlaneY, true), Is.EqualTo(1f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(lowerMapWide, initial, initial.ActivePlaneY, true), Is.EqualTo(0f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(upperCornerPool, initial, initial.ActivePlaneY, true), Is.EqualTo(0f));

            // Draining moat tracks smoothly; stale rendered reflection height must explicitly degrade to 0.
            var midMoat = new WaterCandidateSnapshot(3, 6.316f, new Bounds(new Vector3(0f, 6.316f, 0f), new Vector3(18f, 0.05f, 18f)), 260f, isStatic: false);
            WaterPlaneSelection mid = selector.Select(new[] { lowerMapWide, upperCornerPool, midMoat }, camera, 0.05f);
            Assert.That(mid.ActivePlaneY, Is.EqualTo(6.316f).Within(0.02f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(midMoat, mid, renderedPlaneY: 6.316f, true), Is.EqualTo(1f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(midMoat, mid, renderedPlaneY: 5.167f, true), Is.EqualTo(0f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(lowerMapWide, mid, renderedPlaneY: 6.316f, true), Is.EqualTo(0f));

            // Once central moat deactivates, selector switches cleanly to lower river instead of small far upper pool.
            WaterPlaneSelection afterDeactivate = selector.Select(new[] { lowerMapWide, upperCornerPool }, camera, 0.05f);
            Assert.That(afterDeactivate.HasActivePlane, Is.True);
            Assert.That(afterDeactivate.PlaneSwitched, Is.True);
            Assert.That(afterDeactivate.ActivePlaneY, Is.EqualTo(5.167f).Within(0.02f));
        }

        [Test]
        public void PlaneSelectorKeepsDominantLowerLakeOverSmallHigherPuddle()
        {
            var selector = new WaterPlaneSelector();
            WaterCameraSnapshot camera = BuildCamera(new Vector3(0f, 20f, -24f), new Vector3(0f, 0f, 0f), aspect: 16f / 9f, fov: 45f);

            var largeLowerLake = new WaterCandidateSnapshot(
                1,
                0f,
                new Bounds(new Vector3(0f, 0f, 0f), new Vector3(70f, 0.05f, 70f)),
                4900f,
                isStatic: true);
            var tinyUpperPuddle = new WaterCandidateSnapshot(
                2,
                4f,
                new Bounds(new Vector3(0f, 4f, -4f), new Vector3(3f, 0.05f, 3f)),
                9f,
                isStatic: true);

            WaterPlaneSelection selection = selector.Select(new[] { largeLowerLake, tinyUpperPuddle }, camera, 0.016f, forceImmediate: true);
            Assert.That(selection.HasActivePlane, Is.True);
            Assert.That(selection.ActivePlaneY, Is.EqualTo(0f).Within(0.02f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(largeLowerLake, selection, selection.ActivePlaneY, true), Is.EqualTo(1f));
            Assert.That(WaterPlaneSelector.GetCandidateWeight(tinyUpperPuddle, selection, selection.ActivePlaneY, true), Is.EqualTo(0f));
        }

        [Test]
        public void ControllerRendersImmediatelyAtNewHeightWhenStationaryPlaneSwitches()
        {
            var store = new InMemoryKeyValueStore();
            using var settings = new GameSettings(store, "", "", RuntimePlatform.OSXEditor);
            settings.InitOrLoadSettings();
            settings.ToonRendering = true;
            settings.ToonWaterReflection = true;

            var registry = new WaterSurfaceRegistry();
            var camObj = new GameObject("TestPlaneSwitchCamera");
            Material originalMat = new(Shader.Find("Hidden/InternalErrorShader"));
            GameObject upperObj = null;
            GameObject lowerObj = null;
            Mesh upperMesh = null;
            Mesh lowerMesh = null;
            try
            {
                Camera cam = camObj.AddComponent<Camera>();
                cam.fieldOfView = 45f;
                cam.aspect = 16f / 9f;
                Vector3 pos = new(0f, 18f, -20f);
                Quaternion rot = Quaternion.LookRotation((new Vector3(0f, 6.3f, 0f) - pos).normalized, Vector3.up);
                cam.transform.SetPositionAndRotation(pos, rot);

                WaterReflectionController controller = camObj.AddComponent<WaterReflectionController>();
                controller.Bind(settings, registry);

                upperObj = CreateTestWaterQuad("UpperMoat", new Vector3(0f, 6.3f, 0f), 18f, originalMat, out upperMesh);
                lowerObj = CreateTestWaterQuad("LowerRiver", new Vector3(0f, 3.0f, 0f), 40f, originalMat, out lowerMesh);

                var upper = new WaterSurfaceCandidate(
                    upperObj.GetComponent<MeshRenderer>(),
                    originalMat,
                    null,
                    new WaterGeometryAnalysis(true, Vector3.zero, 324f, 1f),
                    isStatic: false);
                var lower = new WaterSurfaceCandidate(
                    lowerObj.GetComponent<MeshRenderer>(),
                    originalMat,
                    null,
                    new WaterGeometryAnalysis(true, Vector3.zero, 1600f, 1f),
                    isStatic: true);
                registry.Register(lower);
                registry.Register(upper);

                controller.ResetCounters();
                controller.RefreshNow(explicitTime: 1f, explicitDeltaTime: 1f / 60f, forceImmediateSelection: true);
                Assert.That(controller.RenderCount, Is.EqualTo(1));
                Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(6.3f).Within(0.05f));
                Assert.That(upper.AppliedWeight, Is.EqualTo(1f));
                Assert.That(lower.AppliedWeight, Is.EqualTo(0f));

                // Upper plane deactivates while camera stays completely stationary: must immediately render at lower height.
                upperObj.SetActive(false);
                controller.RefreshNow(explicitTime: 1.05f, explicitDeltaTime: 0.05f);
                Assert.That(controller.RenderCount, Is.EqualTo(2));
                Assert.That(controller.LastSelection.HasActivePlane, Is.True);
                Assert.That(controller.LastSelection.PlaneSwitched, Is.True);
                Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(3.0f).Within(0.05f));

                // A hard cut must select the upper pool immediately even though the
                // lower pool remains visible and would normally resist a switch.
                upperObj.SetActive(true);
                controller.NotifyCameraCut();
                controller.RefreshNow(explicitDeltaTime: 1f / 120f);
                Assert.That(controller.RenderCount, Is.EqualTo(3));
                Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(6.3f).Within(0.05f));
                Assert.That(upper.AppliedWeight, Is.EqualTo(1f));
                Assert.That(lower.AppliedWeight, Is.Zero);
                controller.RefreshNow(explicitDeltaTime: 1f / 120f);
                Assert.That(controller.RenderCount, Is.EqualTo(3));

                // A cut before the initial fade finishes must discard the old pool
                // even when its mirror has only been prepared, never drawn.
                upperObj.SetActive(false);
                controller.NotifySceneChanged();
                controller.RefreshNow(explicitDeltaTime: 1f / 120f);
                Assert.That(controller.LastSelection.ActivePlaneY, Is.EqualTo(3f).Within(.01f));
                Assert.That(controller.LastSelection.ActiveWeight, Is.Zero);
                Assert.That(controller.RenderCount, Is.EqualTo(3));
                upperObj.SetActive(true);
                controller.NotifyCameraCut();
                controller.RefreshNow(explicitDeltaTime: 1f / 120f);
                Assert.That(controller.RenderCount, Is.EqualTo(4));
                Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(6.3f).Within(.01f));
                Assert.That(upper.AppliedWeight, Is.EqualTo(1f));
                Assert.That(lower.AppliedWeight, Is.Zero);

                upperObj.SetActive(false);
                lowerObj.SetActive(false);
                controller.RefreshNow(explicitDeltaTime: 1f / 120f);
                Assert.That(controller.IsActive, Is.False);
                lowerObj.SetActive(true);
                controller.NotifyCameraCut();
                controller.RefreshNow(explicitDeltaTime: 1f / 120f);
                Assert.That(controller.RenderCount, Is.EqualTo(5));
                Assert.That(lower.AppliedWeight, Is.EqualTo(1f));

                // When the cut itself still sees no water, a later reveal should fade in.
                lowerObj.SetActive(false);
                controller.RefreshNow(explicitDeltaTime: 1f / 120f);
                controller.NotifyCameraCut();
                controller.RefreshNow(explicitDeltaTime: 1f / 120f);
                lowerObj.SetActive(true);
                controller.RefreshNow(explicitDeltaTime: 1f / 120f);
                Assert.That(controller.LastSelection.HasActivePlane, Is.True);
                Assert.That(controller.LastSelection.ActiveWeight, Is.Zero);
                Assert.That(controller.RenderCount, Is.EqualTo(5));

                controller.Detach();
            }
            finally
            {
                if (upperObj != null)
                {
                    UnityEngine.Object.DestroyImmediate(upperObj);
                }

                if (lowerObj != null)
                {
                    UnityEngine.Object.DestroyImmediate(lowerObj);
                }

                if (upperMesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(upperMesh);
                }

                if (lowerMesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(lowerMesh);
                }

                if (camObj != null)
                {
                    UnityEngine.Object.DestroyImmediate(camObj);
                }

                if (originalMat != null)
                {
                    UnityEngine.Object.DestroyImmediate(originalMat);
                }
            }
        }

        [Test]
        public void ControllerStaysDisabledWhenSettingOffAndPrunesDestroyedCandidatesCleanly()
        {
            var store = new InMemoryKeyValueStore();
            using var settings = new GameSettings(store, "", "", RuntimePlatform.OSXEditor);
            settings.InitOrLoadSettings();
            settings.ToonRendering = true;
            settings.ToonWaterReflection = false;

            var registry = new WaterSurfaceRegistry();
            var camObj = new GameObject("TestWaterCamera");
            var waterObj = new GameObject("TestWaterMesh");
            Material originalMat = new(Shader.Find("Hidden/InternalErrorShader"));
            try
            {
                Camera cam = camObj.AddComponent<Camera>();
                WaterReflectionController controller = camObj.AddComponent<WaterReflectionController>();
                controller.Bind(settings, registry);

                Assert.That(controller.enabled, Is.False, "Controller must stay disabled when ToonWaterReflection is off.");
                Assert.That(controller.IsActive, Is.False);
                Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);

                MeshRenderer renderer = waterObj.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = originalMat;
                var candidate = new WaterSurfaceCandidate(
                    renderer,
                    originalMat,
                    null,
                    new WaterGeometryAnalysis(true, Vector3.zero, 25f, 1f),
                    isStatic: true);
                registry.Register(candidate);
                Assert.That(registry.Count, Is.EqualTo(1));

                // Toggle setting ON wakes component; toggle OFF disables and releases cleanly.
                settings.ToonWaterReflection = true;
                Assert.That(controller.enabled, Is.True);
                settings.ToonWaterReflection = false;
                Assert.That(controller.enabled, Is.False);
                Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);

                // Destroying renderer unexpectedly must prune without throwing.
                UnityEngine.Object.DestroyImmediate(waterObj);
                waterObj = null;
                Assert.DoesNotThrow(() => registry.PruneDestroyed());
                Assert.That(registry.Count, Is.EqualTo(0));

                Assert.DoesNotThrow(() => controller.Detach());
            }
            finally
            {
                if (waterObj != null)
                {
                    UnityEngine.Object.DestroyImmediate(waterObj);
                }

                if (camObj != null)
                {
                    UnityEngine.Object.DestroyImmediate(camObj);
                }

                if (originalMat != null)
                {
                    UnityEngine.Object.DestroyImmediate(originalMat);
                }
            }
        }
    }
}
