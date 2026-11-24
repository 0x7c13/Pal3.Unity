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
    using Core.Utilities;
    using Effect.PostProcessing;
    using Engine.Services;
    using NUnit.Framework;
    using Settings;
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
            using var settings = new GameSettings(new InMemoryKeyValueStore());
            settings.BloomEnabled = false;
            using var manager = new PostProcessManager(profile, camera, settings);
            try
            {
                foreach (float advance in new[] { 0f, 15.5786276f, 120f, 3600f })
                {
                    clock.PauseRequested = () => false;
                    clock.Tick(advance);
                    clock.PauseRequested = () => true;
                    manager.Execute(new EffectShowSnowCommand(0));
                    yield return null;
                    Color32[] plain = Read(target);
                    manager.Execute(new EffectShowSnowCommand(1));
                    yield return null;
                    Color32[] snow = Read(target, "snow-" + (int)clock.TimeSinceStartup);
                    AssertSnowCoverage(plain, snow, target.width, clock.TimeSinceStartup);
                    AssertSnowEdgesAreSmooth(snow, target.width);
                }
                foreach (var size in new[] { new Vector2Int(1600, 720), new Vector2Int(720, 1280), new Vector2Int(800, 600) })
                {
                    target.Release();
                    target.width = size.x;
                    target.height = size.y;
                    target.Create();
                    manager.Execute(new EffectShowSnowCommand(0));
                    yield return null;
                    Color32[] plain = Read(target);
                    manager.Execute(new EffectShowSnowCommand(1));
                    yield return null;
                    AssertSnowCoverage(plain, Read(target, $"snow-{size.x}x{size.y}"), target.width, clock.TimeSinceStartup);
                }
                manager.Execute(new EffectShowSnowCommand(0));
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
                    material.SetColor("_BaseColor", Color.white * 5);
                    yield return null;
                    Color32[] withoutBloom = Read(target);
                    settings.BloomEnabled = true;
                    manager.Execute(new Command.Extensions.SettingChangedNotification(nameof(GameSettings.BloomEnabled)));
                    yield return null;
                    Assert.That(camera.allowHDR, Is.True);
                    Color32[] withBloom = Read(target, "bloom");
                    Assert.That(withBloom.Where((pixel, i) => pixel.r != withoutBloom[i].r || pixel.g != withoutBloom[i].g || pixel.b != withoutBloom[i].b).Count(),
                        Is.GreaterThan(100), "Bloom setting changes rendered pixels");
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

        private static Color32[] Read(RenderTexture target, string name = null)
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
