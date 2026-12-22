// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using Core.Command.SceCommands;
    using Effect.PostProcessing;
    using Engine.Services;
    using NUnit.Framework;
    using UnityEngine;
    using Camera = UnityEngine.Camera;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.TestTools;

    public sealed class ScreenEffectsPlayTests
    {
        [UnityTest]
        public IEnumerator WeatherAndPostEffectsRenderAcrossLongRunningSessions()
        {
            using var clockIsolation = new ScreenEffectClockIsolation(requireNoGameHost: true);
            ScreenEffectClockIsolation.AssertQaMuted();
            var root = new GameObject("Screen effect regression camera");
            var camera = root.AddComponent<Camera>();
            camera.transform.position = Vector3.one * 10000;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.nearClipPlane = .1f;
            camera.farClipPlane = 20;
            camera.fieldOfView = 60;
            var target = new RenderTexture(800, 600, 24);
            camera.targetTexture = target;
            var clock = GameTimeProvider.Instance;
            Func<bool> pause = clock.PauseRequested;
            var profile = UnityEngine.Object.Instantiate(Resources.Load<VolumeProfile>("PostProcessing/Post-processing Profile"));
            PostProcessManager manager = null;
            try
            {
                manager = new PostProcessManager(profile, camera);
                manager.Execute(new Command.Extensions.ScenePostLoadingNotification(SnowParticlesPlayTests.Outdoor, 0));
                var owner = camera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>();
                Assert.That(profile.TryGet<Bloom>(out _), Is.False);
                Assert.That(camera.allowHDR, Is.False);
                Assert.That(camera.GetUniversalAdditionalCameraData().renderPostProcessing, Is.False);
                foreach (float advance in new[] { 0f, 15.5786276f, 120f, 3600f })
                {
                    clock.PauseRequested = () => false;
                    clock.Tick(advance);
                    clock.PauseRequested = () => true;
                    owner.Snow = false;
                    yield return null;
                    Color32[] plain = Read(target);
                    owner.Snow = true;
                    yield return null;
                    Color32[] snow = Read(target, "snow-" + (int)clock.TimeSinceStartup);
                    AssertSnowCoverage(plain, snow, target.width, clock.TimeSinceStartup);
                    AssertSnowEdgesAreSmooth(snow, target.width);
                    yield return null;
                    Assert.That(Read(target), Is.EqualTo(snow), "Pause freezes snowfall.");
                    var origin = camera.transform.position;
                    camera.transform.position = origin + Vector3.right;
                    yield return null;
                    Assert.That(Read(target).Where((p, i) => Math.Abs(p.r - snow[i].r) > 10).Count(), Is.GreaterThan(100));
                    camera.transform.position = origin;
                    camera.transform.rotation = Quaternion.Euler(0, 90, 0);
                    yield return null;
                    AssertSnowCoverage(plain, Read(target), target.width, clock.TimeSinceStartup);
                    camera.transform.rotation = Quaternion.identity;
                    yield return null;
                    Assert.That(Read(target), Is.EqualTo(snow), "Returning to the paused view must recover the same field.");
                }
                foreach (var size in new[] { new Vector2Int(1600, 720), new Vector2Int(720, 1280), new Vector2Int(800, 600) })
                {
                    target.Release();
                    target.width = size.x;
                    target.height = size.y;
                    target.Create();
                    owner.Snow = false;
                    yield return null;
                    Color32[] plain = Read(target);
                    owner.Snow = true;
                    yield return null;
                    AssertSnowCoverage(plain, Read(target, $"snow-{size.x}x{size.y}"), target.width, clock.TimeSinceStartup);
                }
                owner.Snow = false;
                float previousCaptureDelta = Time.captureDeltaTime;
                try
                {
                    foreach (int rate in new[] { 30, 120, 1000 })
                    {
                        Time.captureDeltaTime = 1f / rate;
                        manager.Execute(new SceneEnableRainCommand(1));
                        clock.PauseRequested = () => false;
                        for (int i = 0; i < rate / 4; i++)
                            yield return null;
                        clock.PauseRequested = () => true;
                        yield return null;
                        Color32[] rain = Read(target, "rain-" + rate);
                        Assert.That(rain.Count(pixel => pixel.r > 10), Is.GreaterThan(25), $"Rain must remain visible at {rate} FPS");
                        yield return null;
                        Assert.That(Read(target), Is.EqualTo(rain), "Pause freezes rain geometry");
                        manager.Execute(new SceneEnableRainCommand(0));
                        yield return null;
                        Assert.That(Read(target).Count(pixel => pixel.r > 10), Is.Zero, "Disabling weather must clear the frame");
                        manager.Execute(new SceneEnableRainCommand(1));
                        yield return null;
                        Assert.That(Read(target).Count(pixel => pixel.r > 10), Is.Zero, "Re-enabling rain while paused clears old streaks");
                        manager.Execute(new SceneEnableRainCommand(0));
                    }
                }
                finally
                {
                    Time.captureDeltaTime = previousCaptureDelta;
                }
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.transform.SetParent(camera.transform, false);
                quad.transform.localPosition = Vector3.forward * 8;
                quad.transform.localScale = new Vector3(30, 30, 1);
                var texture = new Texture2D(16, 16);
                var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                try
                {
                    texture.filterMode = FilterMode.Point;
                    texture.SetPixels(Enumerable.Range(0, 256).Select(i => (i + i / 16) % 2 == 0 ? Color.cyan : Color.red).ToArray());
                    texture.Apply();
                    material.SetTexture("_BaseMap", texture);
                    quad.GetComponent<MeshRenderer>().sharedMaterial = material;
                    // A solid surface closer than the nearest flake must hide the entire field.
                    quad.transform.localPosition = Vector3.forward;
                    yield return null;
                    Color32[] occluder = Read(target);
                    owner.Snow = true;
                    yield return null;
                    Assert.That(owner.ParticleSnow.LastSubmittedFrame, Is.GreaterThanOrEqualTo(Time.frameCount - 1));
                    Assert.That(Read(target), Is.EqualTo(occluder));
                    owner.Snow = false;
                    quad.transform.localPosition = Vector3.forward * 8;
                    manager.Execute(new EffectSetScreenEffectCommand(-1));
                    yield return null;
                    Color32[] neutral = Read(target);
                    foreach (int mode in new[] { 0, 1 })
                    {
                        manager.Execute(new EffectSetScreenEffectCommand(mode));
                        yield return null;
                        Color32[] applied = Read(target, "screen-effect-" + mode);
                        Assert.That(applied.Where((pixel, i) => pixel.r != neutral[i].r || pixel.g != neutral[i].g || pixel.b != neutral[i].b).Count(),
                            Is.GreaterThan(100), "Screen effect must change actual rendered pixels");
                        Assert.That(manager.GetCurrentAppliedEffectMode(), Is.EqualTo(mode));
                    }
                    manager.Execute(new EffectSetScreenEffectCommand(-1));
                    yield return null;
                    Assert.That(Read(target), Is.EqualTo(neutral), "Clearing screen effects restores the neutral render");
                    Assert.That(camera.allowHDR, Is.False);
                    Assert.That(manager.RequiresPostProcessing, Is.False);
                }
                finally
                {
                    UnityEngine.Object.Destroy(quad);
                    UnityEngine.Object.Destroy(texture);
                    UnityEngine.Object.Destroy(material);
                }
            }
            finally
            {
                manager?.Dispose();
                clock.PauseRequested = pause;
                camera.targetTexture = null;
                UnityEngine.Object.Destroy(root);
                UnityEngine.Object.Destroy(target);
                UnityEngine.Object.Destroy(profile);
            }
        }

        internal static Color32[] CaptureCamera(Camera camera, string name)
        {
            var target = new RenderTexture(800, 600, 24);
            try
            {
                RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
                return Read(target, name);
            }
            finally
            {
                UnityEngine.Object.Destroy(target);
            }
        }

        internal static IEnumerator CaptureCameraAfterFrames(Camera camera, string name, Action<Color32[]> captured)
        {
            var previous = camera.targetTexture;
            bool wasEnabled = camera.enabled;
            var target = new RenderTexture(800, 600, 24);
            try
            {
                target.Create();
                camera.targetTexture = target;
                camera.enabled = true;
                yield return null;
                yield return null;
                Color32[] pixels = Read(target, name);
                Debug.Log($"SNOW_CAPTURE_PIXELS name={name} frame={Time.frameCount} size={target.width}x{target.height} brightRgt10={pixels.Count(pixel => pixel.r > 10)} maxR={pixels.Max(pixel => pixel.r)}");
                captured(pixels);
            }
            finally
            {
                camera.targetTexture = previous;
                camera.enabled = wasEnabled;
                UnityEngine.Object.Destroy(target);
            }
        }

        private static void AssertSnowCoverage(Color32[] plain, Color32[] snow, int width, double time)
        {
            int left = 0, right = 0;
            for (int i = 0; i < snow.Length; i++)
            {
                if (snow[i].r <= plain[i].r + 10)
                    continue;
                if (i % width < width / 2)
                    left++;
                else
                    right++;
            }
            Debug.Log($"WEATHER_PIXEL_PROBE time={time} width={width} left={left} right={right}");
            Assert.That(left, Is.GreaterThan(25), "Snow remains visible in the left half after prolonged play");
            Assert.That(right, Is.GreaterThan(25), "Snow remains visible in the right half after prolonged play");
        }

        private static void AssertSnowEdgesAreSmooth(Color32[] pixels, int width)
        {
            int height = pixels.Length / width;
            int maximumColumnEdges = 0, maximumRowEdges = 0;
            for (int x = 1; x < width; x++)
            {
                int edges = 0;
                for (int y = 0; y < height; y++)
                    if (Math.Abs(pixels[y * width + x].r - pixels[y * width + x - 1].r) > 15)
                        edges++;
                maximumColumnEdges = Math.Max(maximumColumnEdges, edges);
            }
            for (int y = 1; y < height; y++)
            {
                int edges = 0;
                for (int x = 0; x < width; x++)
                    if (Math.Abs(pixels[y * width + x].r - pixels[(y - 1) * width + x].r) > 15)
                        edges++;
                maximumRowEdges = Math.Max(maximumRowEdges, edges);
            }
            Debug.Log($"SNOW_EDGE_PROBE columns={maximumColumnEdges} rows={maximumRowEdges}");
            // Smooth flake edges at 800x600 stay below this bound; the broken negative-coordinate
            // hash produces long straight cuts (110 column edges / 181 row edges in the captures).
            Assert.That(maximumColumnEdges, Is.LessThan(100), "Snowflakes must not be clipped along lattice columns");
            Assert.That(maximumRowEdges, Is.LessThan(100), "Snowflakes must not be clipped along lattice rows");
        }

        internal static Color32[] Read(RenderTexture target, string name = null)
        {
            RenderTexture previous = RenderTexture.active;
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                pixels.Apply();
                string folder = Environment.GetEnvironmentVariable("PAL3_SCREEN_EFFECT_CAPTURES");
                if (name != null && !string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                    File.WriteAllBytes(Path.Combine(folder, Constants.GameConstants.AppName + "-" + name + ".png"), pixels.EncodeToPNG());
                }
                return pixels.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(pixels);
            }
        }
    }
}
