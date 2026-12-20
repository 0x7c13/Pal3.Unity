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
            var store = new InMemoryKeyValueStore();
            store.Set(nameof(GameSettings.ToonRendering), true);
            using var settings = new GameSettings(store, "", "", Application.platform);
            settings.InitOrLoadSettings();
            settings.BloomEnabled = false;
            PostProcessManager manager = null;
#if PAL3
            Effect.Runtime.EffectResources snowResources = null;
#endif
            try
            {
#if PAL3
                snowResources = SnowParticlesPlayTests.OpenResources();
                manager = new PostProcessManager(profile, camera, settings, () => snowResources.Texture("effect\\snow.tga"));
#elif PAL3A
                manager = new PostProcessManager(profile, camera, settings);
#endif
                foreach (float advance in new[] { 0f, 15.5786276f, 120f, 3600f })
                {
                    clock.PauseRequested = () => false;
                    clock.Tick(advance);
                    clock.PauseRequested = () => true;
                    manager.Execute(new EffectShowSnowCommand(0));
                    yield return null;
                    Color32[] plain = Read(target);
                    manager.Execute(new EffectShowSnowCommand(1));
#if PAL3
                    // Empty P pools need actual enabled/unpaused emission. The
                    // complete clock memento above restores these controlled ticks.
                    clock.PauseRequested = () => false;
                    for (int frame = 0; frame < 60; frame++)
                    {
                        clock.Tick(1f / 60f);
                        yield return null;
                    }
                    clock.PauseRequested = () => true;
                    Assert.That(camera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().ParticleSnow.AliveCount, Is.GreaterThan(100));
                    yield return null;
#elif PAL3A
                    yield return null;
#endif
                    Color32[] snow = Read(target, "snow-" + (int)clock.TimeSinceStartup);
                    AssertSnowCoverage(plain, snow, target.width, clock.TimeSinceStartup);
#if PAL3A
                    AssertSnowEdgesAreSmooth(snow, target.width);
#endif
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
#if PAL3
                    Assert.That(camera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().ParticleSnow.AliveCount, Is.GreaterThan(100),
                        "Ordinary off/on preserves already-emitted particles at every target ratio.");
#endif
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
                    Assert.That(camera.allowHDR, Is.False);
                    Assert.That(manager.RequiresPostProcessing, Is.False);
                    settings.BloomEnabled = true;
                    manager.Execute(new Command.Extensions.SettingChangedNotification(nameof(GameSettings.BloomEnabled)));
                    yield return null;
                    Assert.That(camera.allowHDR, Is.True);
                    Color32[] withBloom = Read(target, "bloom");
                    Assert.That(withBloom.Where((pixel, i) => pixel.r != withoutBloom[i].r || pixel.g != withoutBloom[i].g || pixel.b != withoutBloom[i].b).Count(),
                        Is.GreaterThan(100), "Bloom setting changes rendered pixels");

                    // A pending switch to original graphics must survive a live bloom refresh.
                    settings.ToonRendering = false;
                    settings.SaveSettings();
                    manager.Execute(new Command.Extensions.SettingChangedNotification(nameof(GameSettings.ToonRendering)));
                    manager.Execute(new Command.Extensions.SettingChangedNotification(nameof(GameSettings.BloomEnabled)));
                    yield return null;
                    Assert.That(camera.allowHDR, Is.True);
                    Assert.That(manager.RequiresPostProcessing, Is.True);
                    Assert.That(Read(target), Is.EqualTo(withBloom), "The mode change takes effect on the next launch.");

                    using var restarted = new GameSettings(store, "", "", Application.platform);
                    restarted.InitOrLoadSettings();
                    Assert.That(restarted.ToonRendering, Is.False);
                    Assert.That(restarted.BloomEnabled, Is.True);
                    manager.Dispose();
                    manager = null;
                    using var restartedManager = new PostProcessManager(profile, camera, restarted, () => Texture2D.whiteTexture);
                    restarted.ToonRendering = true;
                    restartedManager.Execute(new Command.Extensions.SettingChangedNotification(nameof(GameSettings.ToonRendering)));
                    restartedManager.Execute(new Command.Extensions.SettingChangedNotification(nameof(GameSettings.BloomEnabled)));
                    yield return null;
                    Assert.That(camera.allowHDR, Is.False);
                    Assert.That(restartedManager.RequiresPostProcessing, Is.False);
                    Assert.That(Read(target), Is.EqualTo(withoutBloom), "An original-mode session keeps bloom off until restart.");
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
#if PAL3
                snowResources?.Dispose();
#endif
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

        // A normal frame is required: UnityTest Update resumes before the
        // snow owner's LateUpdate DrawMesh submission. State transitions need
        // separate frames so an old queued additive draw is not the negative.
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
                TraceNativeSnowCapture(camera, name, "before-normal-frame");
                yield return null;
                TraceNativeSnowCapture(camera, name, "after-first-normal-frame");
                yield return null;
                TraceNativeSnowCapture(camera, name, "before-readback");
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

        // Passive diagnostics for a real production submission. No Render,
        // Advance, matrix/mesh/material setters or synthetic pixels are used.
        private static void TraceNativeSnowCapture(Camera camera, string name, string phase)
        {
#if PAL3
            var owner = camera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>();
            var snow = owner != null ? owner.ParticleSnow : null;
            string Vector(Vector3 point) => point.ToString("R");
            object FieldValue(string field) => snow != null ? snow.GetType().GetField(field,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(snow) : null;
            var mesh = FieldValue("_mesh") as Mesh;
            var material = FieldValue("_material") as Material;
            var texture = FieldValue("_texture") as Texture2D;
            float[] life = FieldValue("_life") as float[] ?? Array.Empty<float>();
            Vector3[] positions = FieldValue("_positions") as Vector3[] ?? Array.Empty<Vector3>();
            var projections = Enumerable.Range(0, Math.Min(life.Length, positions.Length)).Where(index => life[index] > 0).Select(index =>
            {
                Vector3 gb = positions[index];
                Vector3 local = new(gb.x / 20, gb.y / 20, -gb.z / 20);
                Vector3 world = camera.transform.TransformPoint(local);
                Vector3 viewport = camera.WorldToViewportPoint(world);
                bool inDepth = viewport.z >= camera.nearClipPlane && viewport.z <= camera.farClipPlane;
                return new
                {
                    index,
                    gb = Vector(gb),
                    local = Vector(local),
                    world = Vector(world),
                    viewport = Vector(viewport),
                    inDepth,
                    inView = inDepth && viewport.x >= 0 && viewport.x <= 1 && viewport.y >= 0 && viewport.y <= 1
                };
            }).ToArray();
            var cameraData = camera.GetComponent<UniversalAdditionalCameraData>();
            var record = new
            {
                name,
                phase,
                frame = Time.frameCount,
                camera = new
                {
                    camera.name,
                    camera.enabled,
                    camera.isActiveAndEnabled,
                    camera.orthographic,
                    near = camera.nearClipPlane,
                    far = camera.farClipPlane,
                    fov = camera.fieldOfView,
                    camera.aspect,
                    mask = camera.cullingMask,
                    layer = camera.gameObject.layer,
                    target = camera.targetTexture != null ? camera.targetTexture.name : null,
                    camera.pixelWidth,
                    camera.pixelHeight,
                    camera.allowHDR,
                    camera.allowMSAA,
                    position = Vector(camera.transform.position),
                    rotation = Vector(camera.transform.eulerAngles),
                    localToWorld = camera.transform.localToWorldMatrix.ToString("R"),
                    cameraToWorld = camera.cameraToWorldMatrix.ToString("R"),
                    worldToCamera = camera.worldToCameraMatrix.ToString("R"),
                    projection = camera.projectionMatrix.ToString("R"),
                    culling = camera.cullingMatrix.ToString("R"),
                    renderType = cameraData != null ? cameraData.renderType.ToString() : null,
                },
                owner = owner == null ? null : new
                {
                    owner.Snow,
                    owner.enabled,
                    owner.isActiveAndEnabled,
                    binding = ReferenceEquals(owner.ParticleSnow, snow)
                },
                renderer = snow == null ? null : new
                {
                    snow.AliveCount,
                    snow.enabled,
                    snow.isActiveAndEnabled,
                    cameraMatches = ReferenceEquals(FieldValue("_camera"), camera),
                    ownerMatches = ReferenceEquals(FieldValue("_owner"), owner),
                    lastSubmittedFrame = FieldValue("_lastSubmittedFrame"),
                    lastSimulatedFrame = FieldValue("_lastSimulatedFrame"),
                    lastSimulationTime = FieldValue("_lastSimulationTime"),
                    emission = FieldValue("_emission"),
                    disposed = FieldValue("_disposed")
                },
                geometry = mesh == null ? null : new
                {
                    mesh.vertexCount,
                    mesh.subMeshCount,
                    indices = mesh.subMeshCount > 0 ? mesh.GetIndexCount(0) : 0,
                    boundsCenter = Vector(mesh.bounds.center),
                    boundsSize = Vector(mesh.bounds.size),
                    firstVertices = mesh.vertices.Take(8).Select(Vector).ToArray(),
                    firstIndices = mesh.subMeshCount > 0 ? mesh.GetIndices(0).Take(12).ToArray() : Array.Empty<int>()
                },
                shader = material != null && material.shader != null ? material.shader.name : null,
                shaderSupported = material != null && material.shader != null && material.shader.isSupported,
                materialQueue = material != null ? material.renderQueue : -1,
                texture = texture == null ? null : new
                {
                    texture.name,
                    texture.width,
                    texture.height,
                    texture.isReadable,
                    materialMatches = material != null && ReferenceEquals(material.mainTexture, texture)
                },
                simulatedAlive = projections.Length,
                depthEligible = projections.Count(item => item.inDepth),
                centerInViewport = projections.Count(item => item.inView),
                projectedSamples = projections.Take(3).ToArray(),
                visibleSamples = projections.Where(item => item.inView).Take(5).ToArray(),
                clockPaused = GameTimeProvider.Instance.IsPaused,
                gameTime = GameTimeProvider.Instance.TimeSinceStartup,
                graphics = SystemInfo.graphicsDeviceType.ToString(),
            };
            Debug.Log("SNOW_CAPTURE_DIAGNOSTIC " + Newtonsoft.Json.JsonConvert.SerializeObject(record));
#endif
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
