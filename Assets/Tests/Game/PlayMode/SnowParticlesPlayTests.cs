// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Security.Cryptography;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.DataReader.Cpk;
    using Core.FileSystem;
    using Core.Utilities;
    using Effect.PostProcessing;
    using Effect.Runtime;
    using Engine.Services;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Rendering.ScreenEffects;
    using State;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.TestTools;
    using Camera = UnityEngine.Camera;

    // Cleanup restores the complete singleton clock, not merely its pause delegate.
    // Controlled tests advance local snow explicitly; formal Host uses Pal3.Update.
    internal sealed class ScreenEffectClockIsolation : IDisposable
    {
        private readonly GameTimeProvider _clock = GameTimeProvider.Instance;
        private readonly Func<bool> _pause;
        private readonly double _time;
        private readonly float _delta;
        private readonly float _capture = Time.captureDeltaTime;
        private readonly float _scale = Time.timeScale;
        private readonly int _frameRate = Application.targetFrameRate;

        internal ScreenEffectClockIsolation(bool requireNoGameHost = false)
        {
            if (requireNoGameHost)
                Assert.That(UnityEngine.Object.FindAnyObjectByType<Pal3>(FindObjectsInactive.Include) == null, Is.True,
                    "Local clock tests require an empty TestRunner scene; never create a Singleton or tick/rewind a live game world's clock.");
            _pause = _clock.PauseRequested;
            _time = _clock.TimeSinceStartup;
            _delta = (float)typeof(GameTimeProvider).GetField("_deltaTime", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_clock);
        }

        internal static void AssertQaMuted()
        {
            Assert.That(Environment.GetEnvironmentVariable("PAL3_QA_AUDIO_PROFILE"), Is.Null.Or.Empty);
            typeof(NativeMenuPlayTests).GetMethod("AssertQaAudioMuted", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
        }

        public void Dispose()
        {
            _clock.PauseRequested = _pause;
            typeof(GameTimeProvider).GetField("<TimeSinceStartup>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_clock, _time);
            typeof(GameTimeProvider).GetField("_deltaTime", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_clock, _delta);
            Time.captureDeltaTime = _capture;
            Time.timeScale = _scale;
            Application.targetFrameRate = _frameRate;
        }
    }

#if PAL3
    [Category("LocalGameData")]
    public sealed class SnowParticlesPlayTests
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTest]
        public IEnumerator SnowEmptyBirthOldVelocityCapacityAndFiniteFrameRateDistributionsFollowTheOriginalPool()
        {
            using var clock = new ScreenEffectClockIsolation(requireNoGameHost: true);
            AssertMuted();
            uint crt = Scene.SceneObjects.NativeType17Random.State, battle = Scene.SceneObjects.NativeBattleRandom.State, battleCalls = Scene.SceneObjects.NativeBattleRandom.CallCount;
            GameTimeProvider.Instance.PauseRequested = () => true;
            using (var controlled = new SnowFixture(new CountingRandom(.5)))
            {
                Assert.That(controlled.Snow.AliveCount, Is.Zero);
                controlled.Snow.Advance(0);
                Assert.That(controlled.Snow.AliveCount, Is.Zero);
                // Binary-exact delta avoids a float-expression boundary at int(.01f*200).
                controlled.Snow.Advance(1f / 64f);
                Assert.That(controlled.Snow.AliveCount, Is.EqualTo(3));
                // gbRain.cpp CreateUnit: x=0,z=-75,y=20,life=2,vy=-8 at .5.
                // Newborns participate in this callback's OLD-velocity update.
                foreach (int index in new[] { 0, 1, 2 })
                {
                    Vector3 position = Data<Vector3[]>(controlled.Snow, "_positions")[index];
                    Assert.That(position.x, Is.Zero);
                    Assert.That(position.z, Is.EqualTo(-75));
                    Assert.That(position.y, Is.EqualTo(19.875f));
                    Assert.That(Data<float[]>(controlled.Snow, "_life")[index], Is.EqualTo(1.984375f));
                }
                Assert.That(((CountingRandom)controlled.Random).Calls, Is.EqualTo(15), "All three births consume five inputs; odd int(life*15) does not change wind.");
                Vector3 before = Data<Vector3[]>(controlled.Snow, "_positions")[0];
                Vector3 velocity = Data<Vector3[]>(controlled.Snow, "_velocity")[0];
                controlled.Snow.Advance(.02f);
                Assert.That(Data<Vector3[]>(controlled.Snow, "_positions")[0], Is.EqualTo(before + velocity * .02f));
            }
            using (var full = new SnowFixture(new CountingRandom(.99)))
            {
                full.Snow.Advance(.2f);
                full.Snow.Advance(.2f);
                Assert.That(Data<Vector3[]>(full.Snow, "_positions")[0].x, Is.EqualTo(49f).Within(.00001f),
                    "At life2.58, even trunc(life*15)=38 selects nonzero wind AFTER this displacement.");
                Assert.That(Data<Vector3[]>(full.Snow, "_velocity")[0].x, Is.EqualTo(1.96f).Within(.00001f));
                full.Snow.Advance(.2f);
                Assert.That(Data<Vector3[]>(full.Snow, "_positions")[0].x, Is.EqualTo(49.392f).Within(.00001f),
                    "The selected wind first changes the following callback's position.");
                for (int step = 3; step < 13; step++)
                    full.Snow.Advance(.2f);
                Assert.That(full.Snow.AliveCount, Is.EqualTo(500), "Controlled legal .99 inputs produce life2.98; no output state is assigned.");
                Assert.That(Data<float[]>(full.Snow, "_life").Length, Is.EqualTo(500));
                full.Snow.Advance(.2f);
                full.Snow.Advance(.2f);
                Assert.That(full.Snow.AliveCount, Is.EqualTo(460), "Birth-before-update cannot reuse the first forty deaths in their death callback.");
                full.Snow.Advance(.001f);
                Assert.That(full.Snow.AliveCount, Is.EqualTo(460), "Below one new birth: discarded full-pool demand must not be repaid after deaths.");
                Assert.That(Data<float>(full.Snow, "_emission"), Is.InRange(0f, .005f));
                full.Snow.Clear();
                Assert.That(full.Snow.AliveCount, Is.Zero);
                full.Snow.Advance(1000);
                Assert.That(full.Snow.AliveCount, Is.EqualTo(40), "The actual elapsed adapter clamps a single callback to .2 seconds.");
            }
            using (var slow = new SnowFixture(new System.Random(789)))
            using (var fast = new SnowFixture(new System.Random(789)))
            {
                for (int i = 0; i < 60; i++)
                    slow.Snow.Advance(1f / 30);
                for (int i = 0; i < 240; i++)
                    fast.Snow.Advance(1f / 120);
                foreach (var fixture in new[] { slow, fast })
                {
                    Assert.That(fixture.Snow.AliveCount, Is.InRange(300, 400));
                    Assert.That(Data<float>(fixture.Snow, "_emission"), Is.InRange(0f, .00501f));
                    Assert.That(Data<float[]>(fixture.Snow, "_life").Where(life => life > 0).All(life => life <= 3), Is.True);
                }
                Assert.That(Math.Abs(slow.Snow.AliveCount - fast.Snow.AliveCount), Is.LessThanOrEqualTo(40));
                Vector3 a = Mean(slow.Snow), b = Mean(fast.Snow);
                Assert.That(Math.Abs(a.x - b.x), Is.LessThan(8));
                Assert.That(Math.Abs(a.y - b.y), Is.LessThan(8));
                Assert.That(Math.Abs(a.z - b.z), Is.LessThan(8));
                Debug.Log($"SNOW_DISTRIBUTION seed=789 seconds=2 rate30_alive={slow.Snow.AliveCount} mean={a:R} rate120_alive={fast.Snow.AliveCount} mean={b:R}; differing wind callback counts are not bitwise-equal histories.");
            }
            Assert.That(Scene.SceneObjects.NativeType17Random.State, Is.EqualTo(crt));
            Assert.That(Scene.SceneObjects.NativeBattleRandom.State, Is.EqualTo(battle));
            Assert.That(Scene.SceneObjects.NativeBattleRandom.CallCount, Is.EqualTo(battleCalls));
            yield return null;
        }

        [UnityTest]
        public IEnumerator SnowActualDdsShapePerspectiveDepthAspectAndMovingCameraProduceActualPixels()
        {
            using var clock = new ScreenEffectClockIsolation(requireNoGameHost: true);
            AssertMuted();
            GameTimeProvider.Instance.PauseRequested = () => true;
            using var fixture = new SnowFixture(new System.Random(934));
            for (int i = 0; i < 5; i++)
                fixture.Snow.Advance(.2f);
            Assert.That(fixture.Snow.AliveCount, Is.EqualTo(200));
            Texture2D texture = fixture.Resources.Texture("effect\\snow.tga");
            Assert.That(texture.name.Replace('/', '\\').ToLowerInvariant(), Does.EndWith("effect\\snow.dds"));
            using (var sha = SHA256.Create())
                Assert.That(BitConverter.ToString(sha.ComputeHash(fixture.Resources.Bytes("effect\\snow.dds"))).Replace("-", "").ToLowerInvariant(),
                    Is.EqualTo("9740ce22847db953ea529382c5ce213c92a0175c58f09f786bd6d3cd10977700"));
            Assert.That((texture.width, texture.height), Is.EqualTo((64, 64)));
            Color32[] shape = texture.GetPixels32();
            Assert.That(shape.All(pixel => pixel.a == 255), Is.True);
            Assert.That(shape.Count(pixel => pixel.r != 0 || pixel.g != 0 || pixel.b != 0), Is.EqualTo(1326));
            int expandedColors = shape.Select(pixel => ((int)pixel.r << 16) | ((int)pixel.g << 8) | pixel.b).Distinct().Count();
            Debug.Log($"SNOW_TEXTURE_DECODE_OBSERVATION rawDdsSha=9740ce22847db953ea529382c5ce213c92a0175c58f09f786bd6d3cd10977700 rgbDistinct={expandedColors}; independent raw decoder observed210; DXT endpoint/interpolation rounding is not a distinct-color-count contract.");
            foreach (var size in new[] { new Vector2Int(800, 600), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
            {
                fixture.Resize(size.x, size.y);
                yield return TwoFrames();
                Color32[] snow = ScreenEffectsPlayTests.Read(fixture.Target, $"native-snow-shape-{size.x}x{size.y}");
                int nativeBright = snow.Count(pixel => pixel.r > 10);
                if (nativeBright == 0)
                    yield return ProbeSameMeshRenderer(fixture, $"native-snow-mesh-renderer-probe-{size.x}x{size.y}", nativeBright);
                // The separate diagnostic output is never substituted for the
                // original DrawMesh result: a visible probe cannot make this pass.
                Assert.That(nativeBright, Is.GreaterThan(25));
                fixture.Owner.Snow = false;
                yield return TwoFrames();
                Assert.That(ScreenEffectsPlayTests.Read(fixture.Target).Count(pixel => pixel.r > 10), Is.Zero, "No hidden fullscreen P noise may survive the particle owner.");
                fixture.Owner.Snow = true;
            }
            yield return TwoFrames();
            Mesh mesh = Data<Mesh>(fixture.Snow, "_mesh");
            Vector3[] vertices = mesh.vertices;
            Vector2[] uv = mesh.uv;
            Assert.That(mesh.GetIndexCount(0), Is.EqualTo((uint)(fixture.Snow.AliveCount * 6)));
            Assert.That(Vector3.Distance(vertices[0], vertices[1]), Is.EqualTo(.025f).Within(.000001f));
            Assert.That(uv.Take(4), Is.EqualTo(new[] { new Vector2(0, 1), Vector2.zero, Vector2.right, Vector2.one }));
            var life = Data<float[]>(fixture.Snow, "_life");
            var positions = Data<Vector3[]>(fixture.Snow, "_positions");
            var depths = Enumerable.Range(0, 500).Where(i => life[i] > 0).OrderBy(i => -positions[i].z).ToArray();
            int near = depths.First(), far = depths.Last();
            float nearWidth = ProjectedWidth(fixture.Camera, positions[near]);
            float farWidth = ProjectedWidth(fixture.Camera, positions[far]);
            Assert.That(nearWidth, Is.GreaterThan(farWidth));
            Assert.That(nearWidth / farWidth, Is.EqualTo(positions[far].z / positions[near].z).Within(.002f));
            var wall = GameObject.CreatePrimitive(PrimitiveType.Quad);
            wall.layer = fixture.Camera.gameObject.layer;
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            try
            {
                material.SetColor("_BaseColor", Color.black);
                material.SetFloat("_Cull", 0);
                wall.layer = fixture.Camera.gameObject.layer;
                wall.GetComponent<MeshRenderer>().sharedMaterial = material;
                wall.transform.SetParent(fixture.Camera.transform, false);
                wall.transform.localScale = Vector3.one * 30;
                wall.transform.localPosition = Vector3.forward;
                yield return TwoFrames();
                Assert.That(ScreenEffectsPlayTests.Read(fixture.Target).Count(pixel => pixel.r > 10), Is.Zero, "A real opaque near surface must occlude all snow; Always-depth would fail.");
                wall.transform.localPosition = Vector3.forward * 6;
                yield return TwoFrames();
                Color32[] behind = ScreenEffectsPlayTests.Read(fixture.Target, "native-snow-behind-depth");
                Assert.That(behind.Count(pixel => pixel.r > 10), Is.GreaterThan(25));
                fixture.Camera.transform.SetPositionAndRotation(new Vector3(10003, 10004, 10005), Quaternion.Euler(12, 43, 0));
                yield return TwoFrames();
                Color32[] moved = ScreenEffectsPlayTests.Read(fixture.Target, "native-snow-camera-moved");
                Assert.That(moved.Count(pixel => pixel.r > 10), Is.GreaterThan(25));
                // At world10000, float32 ULP .0009766 and local depth>=2.5
                // project below one pixel at 1280px/FOV60. A predeclared 2px
                // bilateral mask admits raster edge rounding, not a moved cloud.
                int brightBefore = behind.Count(pixel => pixel.r > 10), brightMoved = moved.Count(pixel => pixel.r > 10);
                Assert.That(brightMoved, Is.InRange((int)(brightBefore * .9f), (int)(brightBefore * 1.1f) + 1));
                Assert.That(MaskMisses(behind, moved, fixture.Target.width, fixture.Target.height),
                    Is.LessThanOrEqualTo(Math.Max(4, brightBefore / 100)));
                Assert.That(MaskMisses(moved, behind, fixture.Target.width, fixture.Target.height),
                    Is.LessThanOrEqualTo(Math.Max(4, brightMoved / 100)),
                    "The camera-local shape must stay within 2px both ways; world-fixed snow cannot follow a 3unit translation/43degree rotation.");

                // A child wall would no longer be depth6 under a custom view.
                // Remove that independent occlusion before taking a new baseline.
                wall.SetActive(false);
                yield return TwoFrames();
                Color32[] noWall = ScreenEffectsPlayTests.Read(fixture.Target, "native-snow-custom-view-baseline");
                int brightNoWall = noWall.Count(pixel => pixel.r > 10);
                Assert.That(brightNoWall, Is.GreaterThan(25));
                string frozenPool = Snapshot(fixture.Snow);
                Vector3[] frozenGeometry = mesh.vertices;
                Matrix4x4 originalView = fixture.Camera.worldToCameraMatrix;
                Matrix4x4 originalTransform = fixture.Camera.transform.localToWorldMatrix;
                Vector3 worldAnchor = fixture.Camera.transform.TransformPoint(Vector3.forward * 3);
                Vector3 originalAnchor = fixture.Camera.WorldToViewportPoint(worldAnchor);
                try
                {
                    // Bounded scene-world basis rotation changes the real view
                    // without touching transform or any born particle position.
                    fixture.Camera.worldToCameraMatrix = originalView * Matrix4x4.Rotate(Quaternion.Euler(0, 11, 0));
                    Assert.That(fixture.Camera.worldToCameraMatrix, Is.Not.EqualTo(originalView));
                    Assert.That(fixture.Camera.transform.localToWorldMatrix, Is.EqualTo(originalTransform));
                    Vector3 customAnchor = fixture.Camera.WorldToViewportPoint(worldAnchor);
                    Assert.That((customAnchor - originalAnchor).sqrMagnitude, Is.GreaterThan(.01f),
                        "The real camera API must consume the custom view; this is not an unchanged-transform no-op.");
                    yield return TwoFrames();
                    Color32[] custom = ScreenEffectsPlayTests.Read(fixture.Target, "native-snow-custom-view");
                    int brightCustom = custom.Count(pixel => pixel.r > 10);
                    Assert.That(brightCustom, Is.GreaterThan(25));
                    Assert.That(brightCustom, Is.InRange((int)(brightNoWall * .9f), (int)(brightNoWall * 1.1f) + 1));
                    Assert.That(MaskMisses(noWall, custom, fixture.Target.width, fixture.Target.height),
                        Is.LessThanOrEqualTo(Math.Max(4, brightNoWall / 100)));
                    Assert.That(MaskMisses(custom, noWall, fixture.Target.width, fixture.Target.height),
                        Is.LessThanOrEqualTo(Math.Max(4, brightCustom / 100)),
                        "Actual custom-view rendering must retain the frozen camera-local cloud with the existing bilateral2px edge tolerance.");
                    Assert.That(Snapshot(fixture.Snow), Is.EqualTo(frozenPool));
                    Assert.That(mesh.vertices, Is.EqualTo(frozenGeometry));
                    Assert.That(fixture.Camera.transform.localToWorldMatrix, Is.EqualTo(originalTransform));
                    Debug.Log($"SNOW_CUSTOM_VIEW frame={Time.frameCount} brightDefault={brightNoWall} brightCustom={brightCustom} anchorDefault={originalAnchor:R} anchorCustom={customAnchor:R} originalView={originalView.ToString("R")} customView={fixture.Camera.worldToCameraMatrix.ToString("R")}; transform and born pool unchanged.");
                }
                finally
                {
                    fixture.Camera.worldToCameraMatrix = originalView;
                }
            }
            finally
            {
                UnityEngine.Object.Destroy(wall);
                UnityEngine.Object.Destroy(material);
            }
        }

        [UnityTest]
        public IEnumerator SnowPauseOrdinaryOffResetSceneLeaveAndBorrowedOwnerDisposalHaveDistinctLifecycles()
        {
            using var clock = new ScreenEffectClockIsolation(requireNoGameHost: true);
            AssertMuted();
            GameTimeProvider.Instance.PauseRequested = () => true;
            using var fixture = new SnowFixture();
            var profile = UnityEngine.Object.Instantiate(Resources.Load<VolumeProfile>("PostProcessing/Post-processing Profile"));
            fixture.ReleaseDirectOwner();
            fixture.Owner.Snow = true;
            fixture.Owner.Distortion = false;
            fixture.Owner.enabled = false;
            PostProcessManager manager = null;
            try
            {
                manager = new PostProcessManager(profile, fixture.Camera, () => fixture.Resources.Texture("effect\\snow.tga"));
                SnowRenderer snow = fixture.Owner.ParticleSnow;
                manager.Execute(new EffectShowSnowCommand(1));
                yield return TwoFrames();
                Assert.That(snow.AliveCount, Is.Zero, "Paused first enable must not conceal an empty pool with noise or prefill.");
                Assert.That(ScreenEffectsPlayTests.Read(fixture.Target).Count(pixel => pixel.r > 10), Is.Zero);
                for (int i = 0; i < 5; i++)
                    snow.Advance(.2f);
                yield return TwoFrames();
                string frozen = Snapshot(snow);
                Color32[] pixels = ScreenEffectsPlayTests.Read(fixture.Target, "native-snow-paused");
                Assert.That(pixels.Count(pixel => pixel.r > 10), Is.GreaterThan(25));
                yield return TwoFrames();
                Assert.That(Snapshot(snow), Is.EqualTo(frozen));
                Assert.That(ScreenEffectsPlayTests.Read(fixture.Target), Is.EqualTo(pixels), "Pause still submits frozen snow every camera frame.");
                manager.Execute(new EffectShowSnowCommand(0));
                yield return TwoFrames();
                Assert.That(Snapshot(snow), Is.EqualTo(frozen), "Ordinary off preserves the original global group's pool.");
                Assert.That(ScreenEffectsPlayTests.Read(fixture.Target).Count(pixel => pixel.r > 10), Is.Zero);
                manager.Execute(new EffectShowSnowCommand(1));
                yield return TwoFrames();
                Assert.That(ScreenEffectsPlayTests.Read(fixture.Target), Is.EqualTo(pixels));
                GameTimeProvider.Instance.PauseRequested = () => false;
                GameTimeProvider.Instance.Tick(.02f);
                yield return TwoFrames();
                GameTimeProvider.Instance.PauseRequested = () => true;
                Assert.That(Snapshot(snow), Is.Not.EqualTo(frozen), "The production LateUpdate resumes, not just the explicitly stepped simulation.");
                int childCount = fixture.Camera.transform.childCount;
                var cameraData = fixture.Camera.GetUniversalAdditionalCameraData();
                var stack = cameraData.volumeStack;
                bool postProcessing = cameraData.renderPostProcessing;
                var updateMode = fixture.Camera.GetVolumeFrameworkUpdateMode();
                string beforeDuplicate = Snapshot(snow);
                bool hdr = fixture.Camera.allowHDR, enabled = fixture.Owner.enabled;
                Assert.Throws<InvalidOperationException>(() => new PostProcessManager(profile, fixture.Camera, () => fixture.Resources.Texture("effect\\snow.tga")));
                Assert.That(fixture.Camera.transform.childCount, Is.EqualTo(childCount));
                Assert.That(fixture.Owner.ParticleSnow, Is.SameAs(snow));
                Assert.That(cameraData.volumeStack, Is.SameAs(stack));
                Assert.That(cameraData.renderPostProcessing, Is.EqualTo(postProcessing));
                Assert.That(fixture.Camera.GetVolumeFrameworkUpdateMode(), Is.EqualTo(updateMode));
                Assert.That(Snapshot(snow), Is.EqualTo(beforeDuplicate));
                Assert.That(fixture.Owner.Snow, Is.True);
                Assert.That(fixture.Owner.Distortion, Is.False);
                Assert.That(fixture.Camera.allowHDR, Is.EqualTo(hdr));
                Assert.That(fixture.Owner.enabled, Is.EqualTo(enabled));
                string beforeLeave = Snapshot(snow);
                manager.Execute(new SceneLeavingCurrentSceneNotification());
                Assert.That(fixture.Owner.Snow, Is.False);
                Assert.That(Snapshot(snow), Is.EqualTo(beforeLeave), "SceneLeave disables output; Reset below is the explicit pool clear policy.");
                yield return TwoFrames();
                Assert.That(ScreenEffectsPlayTests.Read(fixture.Target).Count(pixel => pixel.r > 10), Is.Zero);
                manager.Execute(new EffectShowSnowCommand(1));
                manager.Execute(new ResetGameStateCommand());
                Assert.That(fixture.Owner.Snow, Is.False);
                Assert.That(snow.AliveCount, Is.Zero);
                yield return TwoFrames();
                Assert.That(ScreenEffectsPlayTests.Read(fixture.Target).Count(pixel => pixel.r > 10), Is.Zero);
                manager.Execute(new EffectShowSnowCommand(1));
                snow.Advance(.1f);
                snow.Render();
                Mesh ownedMesh = Data<Mesh>(snow, "_mesh");
                Material ownedMaterial = Data<Material>(snow, "_material");
                Texture2D borrowed = fixture.Resources.Texture("effect\\snow.tga");
                manager.Dispose();
                manager = null;
                Assert.That(fixture.Owner.ParticleSnow, Is.Null);
                Assert.That(fixture.Owner.Snow, Is.True);
                Assert.That(fixture.Owner.enabled, Is.False);
                snow.Render(); // detached/late owner cannot repaint its restored component
                yield return TwoFrames();
                Assert.That(ownedMesh == null, Is.True);
                Assert.That(ownedMaterial == null, Is.True);
                Assert.That(borrowed == null, Is.False, "Provider owns the texture, not the disposed snow owner.");
                Assert.That(ScreenEffectsPlayTests.Read(fixture.Target).Count(pixel => pixel.r > 10), Is.Zero);
            }
            finally
            {
                manager?.Dispose();
                UnityEngine.Object.Destroy(profile);
            }
        }

        [UnityTest]
        public IEnumerator SnowTwoCamerasRepeatedRenderingAndActualResourceTrimRetainIndependentVisibleOwners()
        {
            using var clock = new ScreenEffectClockIsolation(requireNoGameHost: true);
            AssertMuted();
            GameTimeProvider.Instance.PauseRequested = () => true;
            var observedRandom = new ObservedRandom(552);
            using var a = new SnowFixture(observedRandom);
            using var b = new SnowFixture(new System.Random(778));
            for (int i = 0; i < 5; i++)
                a.Snow.Advance(.2f);
            b.Owner.Snow = false;
            yield return TwoFrames();
            Color32[] once = ScreenEffectsPlayTests.Read(a.Target);
            Assert.That(once.Count(pixel => pixel.r > 10), Is.GreaterThan(25));
            Assert.That(ScreenEffectsPlayTests.Read(b.Target).Count(pixel => pixel.r > 10), Is.Zero, "Explicit camera submission cannot leak A's pool into B.");
            string snapshot = Snapshot(a.Snow);
            int randomCalls = observedRandom.Calls;
            a.Snow.Render();
            a.Snow.Render();
            // Read the immediately following Update: a second normal frame
            // would overwrite the frame that could contain duplicate draws.
            yield return null;
            Assert.That(Snapshot(a.Snow), Is.EqualTo(snapshot));
            Assert.That(observedRandom.Calls, Is.EqualTo(randomCalls), "Render cannot consume the simulation RNG.");
            Assert.That(ScreenEffectsPlayTests.Read(a.Target), Is.EqualTo(once), "No extra additive submission from repeated Render in one frame.");
            Texture2D retired = a.Resources.Texture("effect\\snow.tga");
            int fetches = a.TextureFetches;
            a.Resources.TrimUnusedRenderAssets(Array.Empty<GameObject>());
            yield return TwoFrames();
            Assert.That(retired == null, Is.True, "This uses the real cache trim/destruction, not an assigned null texture.");
            Assert.That(a.TextureFetches, Is.GreaterThan(fetches));
            Texture2D rebound = Data<Texture2D>(a.Snow, "_texture");
            Assert.That(rebound == null, Is.False);
            Assert.That(ReferenceEquals(retired, rebound), Is.False);
            Assert.That(Data<Material>(a.Snow, "_material").mainTexture, Is.SameAs(rebound));
            Assert.That(ScreenEffectsPlayTests.Read(a.Target, "native-snow-after-real-cache-trim"), Is.EqualTo(once));
            for (int i = 0; i < 5; i++)
                b.Snow.Advance(.2f);
            b.Owner.Snow = true;
            a.Owner.Snow = false;
            yield return TwoFrames();
            Assert.That(ScreenEffectsPlayTests.Read(a.Target).Count(pixel => pixel.r > 10), Is.Zero);
            Color32[] bPixels = ScreenEffectsPlayTests.Read(b.Target);
            Assert.That(bPixels.Count(pixel => pixel.r > 10), Is.GreaterThan(25));
            b.Owner.enabled = false;
            yield return TwoFrames();
            Assert.That(ScreenEffectsPlayTests.Read(b.Target).Count(pixel => pixel.r > 10), Is.Zero);
            b.Owner.enabled = true;
            yield return TwoFrames();
            Assert.That(ScreenEffectsPlayTests.Read(b.Target), Is.EqualTo(bPixels));
            a.Dispose();
            yield return TwoFrames();
            Assert.That(ScreenEffectsPlayTests.Read(b.Target), Is.EqualTo(bPixels), "Disposing one camera cannot retire another owner's mesh/material/texture.");
        }

        private static IEnumerator ProbeSameMeshRenderer(SnowFixture fixture, string name, int originalBright)
        {
            SnowRenderer snow = fixture.Snow;
            Mesh mesh = Data<Mesh>(snow, "_mesh");
            Material material = Data<Material>(snow, "_material");
            bool enabledBefore = snow.enabled;
            string stateBefore = Snapshot(snow);
            int startFrame = Time.frameCount;
            GameObject probe = null;
            Texture2D encoding = null;
            try
            {
                // Diagnostic only: the exact existing geometry/material are
                // borrowed by an ordinary renderer; no texture/shader/depth or
                // vertex/UV/index state is changed and no simulation advances.
                snow.enabled = false;
                probe = new GameObject("Diagnostic same native snow mesh");
                probe.layer = fixture.Camera.gameObject.layer;
                probe.transform.SetParent(fixture.Camera.transform, false);
                probe.transform.localPosition = Vector3.zero;
                probe.transform.localRotation = Quaternion.identity;
                probe.transform.localScale = Vector3.one;
                var filter = probe.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;
                var renderer = probe.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                yield return TwoFrames(); // drain any queued original draw and render the probe normally
                Color32[] pixels = ScreenEffectsPlayTests.Read(fixture.Target);
                string directory = Environment.GetEnvironmentVariable("PAL3_SCREEN_EFFECT_CAPTURES");
                if (string.IsNullOrWhiteSpace(directory))
                {
                    PlayModeTestArtifacts.TryGetOptionalDirectory(out directory, "snow-diagnostics");
                }
                else
                {
                    directory = Path.GetFullPath(directory);
                    Directory.CreateDirectory(directory);
                }

                string stem = null;
                if (!string.IsNullOrEmpty(directory))
                {
                    stem = Path.Combine(directory, Constants.GameConstants.AppName + "-" + name);
                    encoding = new Texture2D(fixture.Target.width, fixture.Target.height, TextureFormat.RGBA32, false);
                    encoding.SetPixels32(pixels); // encode only the ACTUAL RT readback; never feed pixels back into the scene
                    encoding.Apply();
                    File.WriteAllBytes(stem + ".png", encoding.EncodeToPNG());
                }

                var record = new
                {
                    diagnosticOnly = true,
                    originalAssertionUsesOriginalPixels = true,
                    name,
                    startFrame,
                    frame = Time.frameCount,
                    originalDrawMeshBrightPixels = originalBright,
                    meshRendererBrightPixels = pixels.Count(pixel => pixel.r > 10),
                    meshRendererMaxR = pixels.Max(pixel => pixel.r),
                    targetWidth = fixture.Target.width,
                    targetHeight = fixture.Target.height,
                    exactMeshReference = ReferenceEquals(filter.sharedMesh, mesh),
                    exactMaterialReference = ReferenceEquals(renderer.sharedMaterial, material),
                    sameCameraParent = ReferenceEquals(probe.transform.parent, fixture.Camera.transform),
                    snowComponentEnabledBefore = enabledBefore,
                    snowComponentEnabledDuring = snow.enabled,
                    ownerSnow = fixture.Owner.Snow,
                    ownerEnabled = fixture.Owner.enabled,
                    simulationUnchanged = Snapshot(snow) == stateBefore,
                    snow.AliveCount,
                    mesh.vertexCount,
                    indices = mesh.subMeshCount > 0 ? mesh.GetIndexCount(0) : 0,
                    bounds = mesh.bounds.ToString("R"),
                    shader = material.shader != null ? material.shader.name : null,
                    texture = material.mainTexture != null ? material.mainTexture.name : null,
                    layer = probe.layer,
                    cameraMask = fixture.Camera.cullingMask,
                    localToWorld = probe.transform.localToWorldMatrix.ToString("R"),
                    ownerCameraMatrix = fixture.Camera.transform.localToWorldMatrix.ToString("R"),
                    png = stem != null ? stem + ".png" : null,
                };
                if (stem != null)
                {
                    string json = JsonConvert.SerializeObject(record, Formatting.Indented);
                    File.WriteAllText(stem + ".json", json);
                }

                Debug.Log("SNOW_SAME_MESH_RENDERER_DIAGNOSTIC " + JsonConvert.SerializeObject(record));
            }
            finally
            {
                if (probe != null)
                {
                    probe.SetActive(false);
                    UnityEngine.Object.Destroy(probe); // borrowed mesh/material/texture remain owned by the snow/provider
                }
                if (encoding != null)
                    UnityEngine.Object.Destroy(encoding);
                if (snow != null)
                    snow.enabled = enabledBefore;
            }
        }

        internal static EffectResources OpenResources()
        {
            string path = Environment.GetEnvironmentVariable("PAL3_TEST_DATA_ROOT");
            Assert.That(path, Is.Not.Null.And.Not.Empty, "PAL3_TEST_DATA_ROOT is required; a missing real resource must fail, not Ignore.");
            Assert.That(Directory.Exists(path), Is.True);
            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(path, crc, 936);
            fs.Mount("basedata/basedata.cpk", 936);
            return new EffectResources(fs);
        }

        internal static IEnumerator TwoFrames()
        {
            yield return null;
            yield return null;
        }

        private static void AssertMuted()
        {
            ScreenEffectClockIsolation.AssertQaMuted();
        }

        private static T Data<T>(SnowRenderer snow, string name) => (T)typeof(SnowRenderer).GetField(name, Fields).GetValue(snow);

        private static Vector3 Mean(SnowRenderer snow)
        {
            var life = Data<float[]>(snow, "_life");
            var positions = Data<Vector3[]>(snow, "_positions");
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < life.Length; i++)
                if (life[i] > 0)
                    sum += positions[i];
            return sum / snow.AliveCount;
        }

        private static string Snapshot(SnowRenderer snow)
        {
            string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);
            string Vector(Vector3 value) => Number(value.x) + "," + Number(value.y) + "," + Number(value.z);
            return snow.AliveCount + ":" + Number(Data<float>(snow, "_emission")) + ":" +
                string.Join(";", Data<float[]>(snow, "_life").Select(Number)) + ":" +
                string.Join(";", Data<Vector3[]>(snow, "_positions").Select(Vector)) + ":" +
                string.Join(";", Data<Vector3[]>(snow, "_velocity").Select(Vector));
        }

        private static int MaskMisses(Color32[] source, Color32[] target, int width, int height)
        {
            int misses = 0;
            for (int index = 0; index < source.Length; index++)
            {
                if (source[index].r <= 10)
                    continue;
                int x = index % width, y = index / width;
                bool found = false;
                for (int dy = -2; dy <= 2 && !found; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int tx = x + dx, ty = y + dy;
                        if (tx >= 0 && tx < width && ty >= 0 && ty < height && target[ty * width + tx].r > 10)
                        {
                            found = true;
                            break;
                        }
                    }
                if (!found)
                    misses++;
            }
            return misses;
        }

        private static float ProjectedWidth(Camera camera, Vector3 gb)
        {
            Vector3 point = new(gb.x / 20, gb.y / 20, -gb.z / 20);
            Vector3 left = camera.WorldToViewportPoint(camera.transform.TransformPoint(point - Vector3.right * .0125f));
            Vector3 right = camera.WorldToViewportPoint(camera.transform.TransformPoint(point + Vector3.right * .0125f));
            return right.x - left.x;
        }

        private sealed class ObservedRandom : System.Random
        {
            internal int Calls;

            internal ObservedRandom(int seed) : base(seed)
            {
            }

            public override double NextDouble()
            {
                Calls++;
                return base.NextDouble();
            }
        }

        private sealed class CountingRandom : System.Random
        {
            private readonly double _value;
            internal int Calls;

            internal CountingRandom(double value) => _value = value;

            public override double NextDouble()
            {
                Calls++;
                return _value;
            }
        }

        private sealed class SnowFixture : IDisposable
        {
            internal readonly EffectResources Resources = OpenResources();
            internal readonly Camera Camera;
            internal readonly Pal3ScreenEffects Owner;
            internal readonly System.Random Random;
            internal SnowRenderer Snow;
            internal RenderTexture Target;
            internal int TextureFetches;
            private bool _disposed;

            internal SnowFixture(System.Random random = null)
            {
                var root = new GameObject("Controlled native snow camera");
                root.layer = 30; // isolate the controlled GPU camera from a loaded Game scene
                try
                {
                    Camera = root.AddComponent<Camera>();
                    Camera.transform.position = Vector3.one * 10000;
                    Camera.cullingMask = 1 << 30;
                    Camera.clearFlags = CameraClearFlags.SolidColor;
                    Camera.backgroundColor = Color.black;
                    Camera.nearClipPlane = .1f;
                    Camera.farClipPlane = 20;
                    Camera.fieldOfView = 60;
                    Owner = root.AddComponent<Pal3ScreenEffects>();
                    Owner.Snow = true;
                    Random = random ?? new System.Random(18);
                    Snow = root.AddComponent<SnowRenderer>();
                    Snow.Initialize(Camera, Owner, () =>
                    {
                        TextureFetches++;
                        return Resources.Texture("effect\\snow.tga");
                    }, Random);
                    Owner.ParticleSnow = Snow;
                    Resize(800, 600);
                }
                catch
                {
                    UnityEngine.Object.Destroy(root);
                    if (Target != null)
                        UnityEngine.Object.Destroy(Target);
                    Resources.Dispose();
                    throw;
                }
            }

            internal void Resize(int width, int height)
            {
                Camera.targetTexture = null;
                if (Target != null)
                    UnityEngine.Object.Destroy(Target);
                Target = new RenderTexture(width, height, 24);
                Target.Create();
                Camera.targetTexture = Target;
                Camera.aspect = (float)width / height;
            }

            internal void ReleaseDirectOwner()
            {
                Owner.ParticleSnow = null;
                UnityEngine.Object.DestroyImmediate(Snow);
                Snow = null;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;
                Owner.ParticleSnow = null;
                Camera.targetTexture = null;
                UnityEngine.Object.Destroy(Camera.gameObject);
                UnityEngine.Object.Destroy(Target);
                Resources.Dispose();
            }
        }
    }
#endif

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class WeatherCheckpointIsolation : IDisposable
        {
            private readonly SaveManager _saves = Get<SaveManager>();
            private readonly GameSaveSnapshot _before;
            private readonly Dictionary<string, (byte[] Bytes, DateTime ModifiedUtc)> _files;
            private readonly string _directory;

            internal WeatherCheckpointIsolation()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                _saves.FlushAutoSave();
                _before = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(Call(_saves, "CaptureSnapshot")));
                _directory = Path.GetDirectoryName(((SaveSlotStore)Field(_saves, "_slots")).GetSlotPath(3));
                Directory.CreateDirectory(_directory);
                _files = CheckpointFiles().ToDictionary(path => path, path => (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path)));
            }

            private IEnumerable<string> CheckpointFiles() => Directory.GetFiles(_directory).Where(path =>
                Path.GetFileName(path).StartsWith("slot_0.save", StringComparison.Ordinal) ||
                Path.GetFileName(path).StartsWith("auto_", StringComparison.Ordinal) ||
                Path.GetFileName(path).StartsWith("slot_3.save", StringComparison.Ordinal));

            public void Dispose()
            {
                try
                {
                    _saves.FlushAutoSave();
                    Call(_saves, "RestoreProgressState", _before); // cleanup only; never a restore success oracle
                }
                finally
                {
                    foreach (string file in CheckpointFiles())
                        File.Delete(file);
                    foreach (var file in _files)
                    {
                        File.WriteAllBytes(file.Key, file.Value.Bytes);
                        File.SetLastWriteTimeUtc(file.Key, file.Value.ModifiedUtc);
                    }
                }
            }
        }
    }
}
