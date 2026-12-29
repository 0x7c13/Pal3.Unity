// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Scn;
    using Data;
    using Effect;
    using Engine.Core.Abstraction;
    using Engine.Services;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Rendering.Material;
    using Scene;
    using Scene.SceneObjects;
    using Settings;
    using UnityEngine;
    using UnityEngine.Experimental.Rendering;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.TestTools;
    using Camera = UnityEngine.Camera;
    using Object = UnityEngine.Object;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
        private sealed class WorldFireSample
        {
            internal readonly string City, Room, Format, ModelTexture;
            internal readonly int Id;
            internal readonly uint Subtype;
            internal readonly float Width, Height;
            internal readonly Vector3 AnchorGB;

            internal WorldFireSample(string city, string room, int id, uint subtype,
                float width, float height, Vector3 anchorGB, string format, string modelTexture)
            {
                City = city;
                Room = room;
                Id = id;
                Subtype = subtype;
                Width = width;
                Height = height;
                AnchorGB = anchorGB;
                Format = format;
                ModelTexture = modelTexture;
            }
        }

        // These are installed SCN row literals, not data selected by the new
        // profile. Visits below are controlled scene loads, not plot coverage.
        private static WorldFireSample[] WorldFireSamples() => new[]
        {
#if PAL3
            new WorldFireSample("m02", "2", 9, 0, 40, 50, Vector3.zero, @"Fire1\torch{0:00}.tga", null),
            new WorldFireSample("m06", "4", 9, 1, 12, 14, Vector3.zero, @"Fire2\{0:00}.tga", null),
            new WorldFireSample("q01", "bn03a", 2, 2, 12, 20, new Vector3(0, 30, 0), @"Candle\{0:000}.tga", @"Candle\lazhu .tga"),
            new WorldFireSample("q01", "bn05", 2, 3, 70, 80, Vector3.zero, @"Fire4\{0:00}.tga", null),
            new WorldFireSample("q01", "yn09a", 16, 4, 8, 8, new Vector3(-3.4f, 10, -3.4f), @"Candle\{0:000}.tga", @"Lamp\youdeng.tga"),
#elif PAL3A
            new WorldFireSample("q04", "NN03y", 5, 0, 70, 80, Vector3.zero, @"Fire4\{0:00}.tga", null),
            new WorldFireSample("m02", "1", 53, 1, 40, 70, Vector3.zero, @"Fire1\torch{0:00}.tga", null),
            new WorldFireSample("q02", "qn02y", 3, 2, 8, 8, new Vector3(-3.4f, 10, -3.4f), @"Fire2\{0:00}.tga", @"Lamp\youdeng.tga"),
            new WorldFireSample("q02", "qn01y", 3, 3, 12, 20, new Vector3(0, 30, 0), @"Candle\{0:000}.tga", @"Candle\lazhu .tga"),
            new WorldFireSample("q02", "qn05y", 4, 4, 8, 8, new Vector3(0, 1, 0), @"Fire2\{0:00}.tga", null),
            new WorldFireSample("m05", "1", 39, 5, 12, 20, new Vector3(0, 1, 0), @"Candle\{0:000}.tga", null),
#endif
        };

        private static WorldFireSample WorldFireCandle() => WorldFireSamples().Single(sample => sample.ModelTexture == @"Candle\lazhu .tga");

        private static (GameScene Scene, SceneObject Owner, NativeWorldFireRenderer Renderer) WorldFireLoad(WorldFireSample sample)
        {
            GameScene scene = ObjectMovementLoad(sample.City, sample.Room);
            ScnObjectInfo authored = ObjectMovementAuthored(scene, sample.Id);
            Assert.That(authored.InitActive, Is.EqualTo(1));
#if PAL3
            Assert.That(authored.Name, Is.EqualTo("+3"));
            Assert.That(authored.EffectModelType, Is.EqualTo(sample.Subtype));
#elif PAL3A
            Assert.That(authored.Name, Is.EqualTo("+"));
            Assert.That(authored.EffectModelType, Is.EqualTo(3));
            Assert.That(authored.RawParameters[5], Is.EqualTo((float)sample.Subtype));
#endif
            SceneObject owner = scene.GetSceneObject(sample.Id);
            Assert.That(owner, Is.Not.Null);
            if (!owner.IsActivated)
                scene.Execute(new SceneActivateObjectCommand(sample.Id, 1));
            var root = (GameObject)owner.GetGameEntity().NativeObject;
            FireEffect effect = root.GetComponent<FireEffect>();
            Assert.That(effect, Is.Not.Null, "The real scene factory/activation must create the effect.");
            Assert.That((uint)effect.FireEffectType, Is.EqualTo(sample.Subtype));
            var renderer = ((GameObject)effect.EffectGameEntity.NativeObject).GetComponent<NativeWorldFireRenderer>();
            Assert.That(renderer, Is.Not.Null);
            Vector3 anchor = sample.AnchorGB;
            Assert.That(Vector3.Distance(renderer.transform.localPosition,
                new Vector3(-anchor.x / 20, anchor.y / 20, anchor.z / 20)), Is.LessThan(1e-6f));
            Assert.That(renderer.transform.localScale, Is.EqualTo(Vector3.one));
            return (scene, owner, renderer);
        }

        private static MeshRenderer WorldFireLayer(NativeWorldFireRenderer renderer, string name) =>
            renderer.GetComponentsInChildren<MeshRenderer>(true).Single(layer => layer.name == name);

        private static MeshRenderer WorldFireFlame(NativeWorldFireRenderer renderer) => WorldFireLayer(renderer, "Native world flame");

        private static MeshRenderer WorldFireFlare(NativeWorldFireRenderer renderer) => WorldFireLayer(renderer, "Native world Flare4");

        private static Texture2D WorldFireTexture(NativeWorldFireRenderer renderer) => (Texture2D)WorldFireFlame(renderer).sharedMaterial.mainTexture;

        private static NativeWorldFireClock WorldFireClock(NativeWorldFireRenderer renderer) => (NativeWorldFireClock)Field(renderer, "_clock");

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldFireActualSceneRowsLoadAllNativeFamiliesAndModelMaterials()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new LegacyCheckpointWorldScope();
            using var paused = new Native17PausedWorld();
            using var logs = new WorldFireLogs();
            var resources = Get<GameResourceProvider>();
            foreach (WorldFireSample sample in WorldFireSamples())
            {
                var fixture = WorldFireLoad(sample);
                MeshRenderer flame = WorldFireFlame(fixture.Renderer);
                Assert.That(flame.sharedMaterial.shader.name, Is.EqualTo("Pal3/WorldFire"));
                Mesh mesh = flame.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(mesh.vertices.Select(vertex => vertex.x).Max() - mesh.vertices.Select(vertex => vertex.x).Min(),
                    Is.EqualTo(sample.Width / 20).Within(1e-6f));
                Assert.That(mesh.vertices.Select(vertex => vertex.y).Max(), Is.EqualTo(sample.Height / 20).Within(1e-6f));
                Assert.That(mesh.triangles, Is.EqualTo(new[] { 0, 1, 3, 3, 1, 2 }));
                string expectedFormat = @"basedata.cpk\EffectScn\" + sample.Format;
                var originals = resources.GetEffectTextures(Core.Contract.Enums.GraphicsEffectType.Fire, expectedFormat);
                Assert.That(originals.Length, Is.EqualTo(16));
                Assert.That(WorldFireClock(fixture.Renderer).Frame, Is.Zero);
                for (int index = 0; index < 16; index++)
                {
                    Texture2D clone = WorldFireTexture(fixture.Renderer);
                    var original = (Texture2D)originals[index].texture.NativeObject;
                    Assert.That(clone, Is.Not.SameAs(original), "Active render resources are leased private clones.");
                    Assert.That(clone.GetPixels32(), Is.EqualTo(original.GetPixels32()),
                        $"Actual sequence pixel identity: {sample.City}/{sample.Room} subtype{sample.Subtype} frame{index + 1}.");
                    if (index < 15)
                        fixture.Renderer.Advance(1f / 8);
                }
#if PAL3
                bool hasFlare = sample.Subtype is 0 or 2 or 4;
#elif PAL3A
                bool hasFlare = sample.Subtype != 0;
#endif
                Assert.That(fixture.Renderer.GetComponentsInChildren<MeshRenderer>(true).Length, Is.EqualTo(hasFlare ? 2 : 1));
                if (hasFlare)
                {
                    var originalFlare = (Texture2D)resources.CreateTextureResourceProvider(@"basedata.cpk\effect\", usage: TextureUsage.Sprite)
                        .GetTexture("Flare4.bmp").NativeObject;
                    var cloneFlare = (Texture2D)WorldFireFlare(fixture.Renderer).sharedMaterial.mainTexture;
                    Assert.That(new Vector2Int(cloneFlare.width, cloneFlare.height), Is.EqualTo(new Vector2Int(128, 128)));
                    Assert.That(cloneFlare.GetPixels32(), Is.EqualTo(originalFlare.GetPixels32()));
                    Assert.That(cloneFlare, Is.Not.SameAs(originalFlare));
                    bool warm = sample.Subtype >= 2 && resources.GetMaterialManager().UsesToonRendering;
                    Assert.That(WorldFireFlare(fixture.Renderer).sharedMaterial.GetFloat("_WarmFlare"), Is.EqualTo(warm ? 1f : 0f));
                    Assert.That(flame.sharedMaterial.GetFloat("_WarmFlare"), Is.Zero);
                }
                if (sample.ModelTexture != null)
                {
                    string modelTexture = sample.ModelTexture;
                    int slash = modelTexture.LastIndexOf('\\');
                    var textures = resources.CreateTextureResourceProvider(@"basedata.cpk\EffectScn\" + modelTexture[..(slash + 1)]);
                    var expected = (Texture2D)textures.GetTexture(modelTexture[(slash + 1)..]).NativeObject;
                    var root = (GameObject)fixture.Owner.GetGameEntity().NativeObject;
                    Assert.That(root.GetComponentsInChildren<MeshRenderer>(true).Where(item => !item.transform.IsChildOf(fixture.Renderer.transform))
                        .SelectMany(item => item.sharedMaterials).Where(material => material != null)
                        .SelectMany(material => material.GetTexturePropertyNames().Select(material.GetTexture))
                        .Any(texture => ReferenceEquals(texture, expected)), Is.True,
                        "The real POL material must include its actual youdeng or space-bearing lazhu texture.");
                }
                yield return null;
                AssertQaAudioMuted();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldFireShadowsResumeAfterToggleNewLightAndBattleReturn()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            if (!settings.EnhancedGraphicsActive)
                Assert.Ignore("Fire shadows require a session started with enhanced graphics.");

            using var slots = new SceneStorageSlotScope();
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new LegacyCheckpointWorldScope();
            var scenes = Get<SceneManager>();
            var sample = WorldFireCandle();
            var (scene, owner, renderer) = WorldFireLoad(sample);
            var camera = Camera.main;
            Vector3 position = camera.transform.position;
            var previous = (settings.ToonRealtimeShadows, settings.ToonFireLighting, settings.ToonFireShadows,
                settings.ToonFireShadowBudget, settings.ToonShadowStrength, settings.ToonFireIntensityScale, settings.ToonFireRangeScale);
            try
            {
                settings.ToonRealtimeShadows = true;
                settings.ToonFireLighting = true;
                settings.ToonFireShadows = true;
                settings.ToonFireShadowBudget = 1;
                settings.ToonShadowStrength = 1f;
                settings.ToonFireIntensityScale = 1f;
                settings.ToonFireRangeScale = 1f;

                // Keep the candle alone in a fixed shot. Run selection before the follow camera moves.
                foreach (var item in scene.GetSceneObjects().Where(item => item.IsActivated &&
                    item.GraphicsEffectType == Core.Contract.Enums.GraphicsEffectType.Fire && item != owner).ToArray())
                    scene.DeactivateSceneObject(item.ObjectInfo.Id);
                var light = renderer.GetComponentInChildren<Light>();
                Assert.That(light, Is.Not.Null);
                camera.transform.position = light.transform.position - camera.transform.forward * 5f;
                Call(scene, "LateUpdate");
                Assert.That(light.shadows, Is.EqualTo(LightShadows.Soft));
                settings.ToonFireLighting = false;
                Call(scene, "LateUpdate");
                Assert.That(light.intensity, Is.Zero);
                Assert.That(light.shadows, Is.EqualTo(LightShadows.None));
                scenes.SuspendOverworldForBattle(scene);
                try
                {
                    Assert.That(light.enabled, Is.False);
                }
                finally
                {
                    scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                }
                Call(scene, "LateUpdate");
                Assert.That(light.intensity, Is.Zero, "Resuming must preserve disabled fire lighting.");
                Assert.That(light.shadows, Is.EqualTo(LightShadows.None));

                settings.ToonFireLighting = true;
                Call(scene, "LateUpdate");
                Assert.That(light.intensity, Is.GreaterThan(0f));
                Assert.That(light.shadows, Is.EqualTo(LightShadows.Soft));

                settings.ToonFireShadows = false;
                Call(scene, "LateUpdate");
                Assert.That(light.shadows, Is.EqualTo(LightShadows.None));
                Assert.That((float)Field(scene, "_nextFireUpdate"), Is.EqualTo(float.PositiveInfinity));
                settings.ToonFireShadows = true;
                Call(scene, "LateUpdate");
                Assert.That(light.shadows, Is.EqualTo(LightShadows.Soft), "Re-enabling fire shadows must wake selection.");

                using (new Native17PausedWorld())
                {
                    scene.DeactivateSceneObject(sample.Id);
                    Call(scene, "LateUpdate");
                    Assert.That((float)Field(scene, "_nextFireUpdate"), Is.Zero, "Selection waits for the world to resume.");
                }

                Call(scene, "LateUpdate");
                Assert.That((float)Field(scene, "_nextFireUpdate"), Is.EqualTo(float.PositiveInfinity),
                    "The scene must enter the no-lights sleep path before the new candle is added.");
                scene.ActivateSceneObject(sample.Id);
                var replacement = ((GameObject)owner.GetGameEntity().NativeObject).GetComponentInChildren<Light>();
                Assert.That(replacement, Is.Not.Null.And.Not.SameAs(light));
                Call(scene, "LateUpdate");
                Assert.That(replacement.shadows, Is.EqualTo(LightShadows.Soft), "The first new fire must wake an empty scene.");

                scenes.SuspendOverworldForBattle(scene);
                try
                {
                    Assert.That(replacement.enabled, Is.False);
                    Assert.That(replacement.shadows, Is.EqualTo(LightShadows.None));
                }
                finally
                {
                    scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                }
                Call(scene, "LateUpdate");
                Assert.That(replacement.isActiveAndEnabled, Is.True);
                Assert.That(replacement.shadows, Is.EqualTo(LightShadows.Soft), "Returning from battle must restore the world light.");
            }
            finally
            {
                camera.transform.position = position;
                (settings.ToonRealtimeShadows, settings.ToonFireLighting, settings.ToonFireShadows,
                    settings.ToonFireShadowBudget, settings.ToonShadowStrength, settings.ToonFireIntensityScale, settings.ToonFireRangeScale) = previous;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldFireSmallLightsKeepWarmHalosInToonMode()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new LegacyCheckpointWorldScope();
            using var paused = new Native17PausedWorld();
            using var logs = new WorldFireLogs();
            bool toon = Get<GameResourceProvider>().GetMaterialManager().UsesToonRendering;
            var samples = WorldFireSamples().Where(s => s.Subtype >= 2 && s.ModelTexture != null).ToList();
#if PAL3A
            samples.Add(new WorldFireSample("q02", "qn07y", 4, 2, 8, 8, new Vector3(-3.4f, 10, -3.4f), @"Fire2\{0:00}.tga", @"Lamp\youdeng.tga"));
            samples.Add(new WorldFireSample("q02", "qn08y", 6, 5, 12, 20, new Vector3(0, 1, 0), @"Candle\{0:000}.tga", null));
            samples.Add(new WorldFireSample("q02", "qn11y", 2, 5, 12, 20, new Vector3(0, 1, 0), @"Candle\{0:000}.tga", null));
#endif
            foreach (var sample in samples)
            {
                var fixture = WorldFireLoad(sample);
                using var gpu = new WorldFireGpu(fixture.Renderer);
                gpu.Camera.backgroundColor = Color.black;
                WorldFireFlame(fixture.Renderer).enabled = false;
                NativeType17Random.Seed(0x1234);
                Color32[] pixels = gpu.Capture(new Vector2Int(320, 240), "halo-" + sample.Room);
                int red = pixels.Sum(pixel => pixel.r);
                int blue = pixels.Sum(pixel => pixel.b);
                Assert.That(Math.Max(red, blue), Is.GreaterThan(1000), sample.Room);
                // Flare4 has R/B around 2.3 in both archives. The toon tint raises it above 14.
                Assert.That(red, Is.GreaterThan(blue), sample.Room);
                Assert.That(red > 4 * blue, Is.EqualTo(toon), $"{sample.Room} halo R={red}, B={blue}");
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldFireActualUrpRetainsPartialAlphaAndCameraPlaneAcrossViews()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new LegacyCheckpointWorldScope();
            using var paused = new Native17PausedWorld();
            using var logs = new WorldFireLogs();
            var fixture = WorldFireLoad(WorldFireCandle());
            using var gpu = new WorldFireGpu(fixture.Renderer);
            MeshRenderer flame = WorldFireFlame(fixture.Renderer);
            MeshRenderer flare = WorldFireFlare(fixture.Renderer);
            Texture2D texture = WorldFireTexture(fixture.Renderer);
            Assert.That(texture.mipmapCount, Is.EqualTo(1), "The CPU composition oracle qualifies the actual Sprite base-only sampling path.");
            Assert.That(texture.GetPixels32().Any(pixel => pixel.a > 40 && pixel.a < 215), Is.True,
                "This must be actual partial-alpha Candle content, not an opaque/synthetic replacement.");
            foreach (Vector2Int size in new[] { new Vector2Int(320, 240), new Vector2Int(426, 240), new Vector2Int(240, 426) })
            {
                foreach (Quaternion rotation in new[] { Quaternion.identity, Quaternion.Euler(27, 36, 31) })
                {
                    gpu.Aim(gpu.Camera, rotation);
                    flare.enabled = false;
                    flame.enabled = false;
                    Color32[] background = gpu.Capture(size, "background");
                    flame.enabled = true;
                    Color32[] actual = gpu.Capture(size, "flame");
                    WorldFireAssertAlphaAndPlane(gpu.Camera, fixture.Renderer.transform.position, texture, background, actual, size);
                    flare.enabled = true;
                    NativeType17Random.Seed(0x1234);
                    Color32[] both = gpu.Capture(size, "flame-and-flare");
                    Assert.That(both.Where((pixel, index) => pixel.r != actual[index].r || pixel.g != actual[index].g || pixel.b != actual[index].b).Count(),
                        Is.GreaterThan(30), "The real Flare4 must contribute separately from the actual flame.");
                }
            }
            using var second = new WorldFireGpu(fixture.Renderer);
            second.Aim(second.Camera, Quaternion.Euler(-21, -48, 19));
            flare.enabled = false;
            flame.enabled = false;
            var secondBackground = second.Capture(new Vector2Int(320, 240), "second-background");
            flame.enabled = true;
            var secondActual = second.Capture(new Vector2Int(320, 240), "second-flame");
            WorldFireAssertAlphaAndPlane(second.Camera, fixture.Renderer.transform.position, texture,
                secondBackground, secondActual, new Vector2Int(320, 240));
            var snapshot = second.Capture(new Vector2Int(320, 240), "world-snapshot", worldSnapshot: true);
            WorldFireAssertAlphaAndPlane(second.Camera, fixture.Renderer.transform.position, texture,
                secondBackground, snapshot, new Vector2Int(320, 240));
            Assert.That(WorldFireClock(fixture.Renderer).Frame, Is.Zero, "Repeated actual render requests cannot age the pool.");
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldFireActualCameraAdmissionOwnsTheGlobalFlareDraws()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new LegacyCheckpointWorldScope();
            using var paused = new Native17PausedWorld();
            using var logs = new WorldFireLogs();
            var fixture = WorldFireLoad(WorldFireCandle());
            using var gpu = new WorldFireGpu(fixture.Renderer);
            MeshRenderer flare = WorldFireFlare(fixture.Renderer);
            NativeType17Random.Seed(0x1234);
            uint expected = 0x1234;
            fixture.Renderer.Advance(.25f);
            Assert.That(NativeType17Random.State, Is.EqualTo(expected), "Simulation alone consumes no render CRT.");
            gpu.Capture(new Vector2Int(320, 240), "rng-visible");
            expected = unchecked(expected * 214013u + 2531011u);
            Assert.That(NativeType17Random.State, Is.EqualTo(expected));
            float gray = (200 + ((expected >> 16) & 0x7fff) % 55) / 255f;
            Assert.That(flare.sharedMaterial.GetColor("_Tint"), Is.EqualTo(new Color(gray, gray, gray, 1)));
            gpu.Capture(new Vector2Int(320, 240), "rng-second-submission");
            expected = unchecked(expected * 214013u + 2531011u);
            Assert.That(NativeType17Random.State, Is.EqualTo(expected), "Two actual camera submissions in one Unity frame count twice.");
            flare.forceRenderingOff = true;
            gpu.Capture(new Vector2Int(320, 240), "rng-force-off");
            Assert.That(NativeType17Random.State, Is.EqualTo(expected));
            flare.forceRenderingOff = false;
            flare.enabled = false;
            gpu.Capture(new Vector2Int(320, 240), "rng-disabled-layer");
            Assert.That(NativeType17Random.State, Is.EqualTo(expected));
            flare.enabled = true;
            gpu.Camera.cullingMask = 0;
            gpu.Capture(new Vector2Int(320, 240), "rng-mask-out");
            Assert.That(NativeType17Random.State, Is.EqualTo(expected));
            gpu.Camera.cullingMask = 1 << 31;
            gpu.Camera.transform.rotation = Quaternion.Euler(0, 180, 0);
            gpu.Capture(new Vector2Int(320, 240), "rng-frustum-out");
            Assert.That(NativeType17Random.State, Is.EqualTo(expected));
            gpu.Aim(gpu.Camera, Quaternion.identity);
            gpu.Camera.cameraType = CameraType.Preview;
            Color32[] preview = gpu.Capture(new Vector2Int(320, 240), "rng-preview");
            Assert.That(NativeType17Random.State, Is.EqualTo(expected));
            Assert.That(preview.Distinct().Count(), Is.EqualTo(1), "Non-Game camera draws no world fire.");
            gpu.Camera.cameraType = CameraType.Game;
            using (var second = new WorldFireGpu(fixture.Renderer))
            {
                second.Capture(new Vector2Int(320, 240), "rng-other-game-camera");
                expected = unchecked(expected * 214013u + 2531011u);
                Assert.That(NativeType17Random.State, Is.EqualTo(expected));
            }
            fixture.Scene.Execute(new SceneActivateObjectCommand(fixture.Owner.ObjectInfo.Id, 0));
            gpu.Capture(new Vector2Int(320, 240), "rng-real-hidden");
            Assert.That(NativeType17Random.State, Is.EqualTo(expected), "Real visibility teardown unregisters the old owner.");
            yield return null;
            Assert.That(fixture.Renderer == null, Is.True);
#if PAL3
            WorldFireSample noFlareSample = WorldFireSamples().Single(sample => sample.Subtype == 1);
#elif PAL3A
            WorldFireSample noFlareSample = WorldFireSamples().Single(sample => sample.Subtype == 0);
#endif
            var noFlare = WorldFireLoad(noFlareSample);
            using var noFlareGpu = new WorldFireGpu(noFlare.Renderer);
            Assert.That(noFlare.Renderer.GetComponentsInChildren<MeshRenderer>(true).Length, Is.EqualTo(1));
            uint beforeNoFlare = NativeType17Random.State;
            Assert.That(noFlareGpu.Capture(new Vector2Int(320, 240), "rng-visible-no-flare").Distinct().Count(), Is.GreaterThan(1));
            Assert.That(NativeType17Random.State, Is.EqualTo(beforeNoFlare), "A visibly rendered flame-only native type consumes no flare CRT.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldFireTextureLeasesSurviveTrimAndRetireAfterRealActivationAndLateDecodeFailure()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new LegacyCheckpointWorldScope();
            using var paused = new Native17PausedWorld();
            using var logs = new WorldFireLogs();
            var fixture = WorldFireLoad(WorldFireCandle());
            using var gpu = new WorldFireGpu(fixture.Renderer);
            var resources = Get<GameResourceProvider>();
            var roots = new List<GameObject>();
            NativeWorldFireRenderer peer = null;
            try
            {
                Assert.That(fixture.Scene.GetSceneObjects().Count(item => item.IsActivated && item.GraphicsEffectType == Core.Contract.Enums.GraphicsEffectType.Fire), Is.EqualTo(1),
                    "The chosen real SCN contains one fire owner, so final release is not hidden by another Candle lease.");
                Texture2D shared = WorldFireTexture(fixture.Renderer);
                Material firstMaterial = WorldFireFlame(fixture.Renderer).sharedMaterial;
                peer = WorldFireOwnedComponent(resources, WorldFireCandle().Subtype, roots);
                Assert.That(WorldFireTexture(peer), Is.SameAs(shared));
                Assert.That(WorldFireFlame(peer).sharedMaterial, Is.Not.SameAs(firstMaterial));
                peer.Advance(.25f);
                Assert.That(WorldFireClock(peer).Frame, Is.EqualTo(1));
                Assert.That(WorldFireClock(fixture.Renderer).Frame, Is.Zero);
                using (var otherProvider = new WorldFireFailingResources(resources, fail: false))
                {
                    var other = WorldFireOwnedComponent(otherProvider.Provider, WorldFireCandle().Subtype, roots);
                    Texture2D otherTexture = WorldFireTexture(other);
                    Assert.That(WorldFireFlare(other).sharedMaterial.GetFloat("_WarmFlare"), Is.Zero, "Original rendering retains Flare4.");
                    Assert.That(otherTexture, Is.Not.SameAs(shared), "Same path across different real provider identities must not share owned clones.");
                    Assert.That(otherTexture.GetPixels32(), Is.EqualTo(shared.GetPixels32()));
                    other.Dispose();
                }
                peer.Dispose();
                yield return null;
                Assert.That(shared != null && firstMaterial != null, Is.True, "A peer release cannot destroy the current owner's clones/material.");
                var originals = resources.GetEffectTextures(Core.Contract.Enums.GraphicsEffectType.Fire,
                    @"basedata.cpk\EffectScn\Candle\{0:000}.tga");
                var borrowed = (Texture2D)originals[0].texture.NativeObject;
                ((ITextureCache)Field(resources, "_textureCache")).DisposeAll();
                yield return null;
                Assert.That(borrowed == null, Is.True, "Actual provider cache disposal must have occurred.");
                Assert.That(shared != null, Is.True);
                Assert.That(gpu.Capture(new Vector2Int(320, 240), "after-real-cache-trim").Distinct().Count(), Is.GreaterThan(1));
                fixture.Scene.Execute(new SceneActivateObjectCommand(fixture.Owner.ObjectInfo.Id, 0));
                yield return null;
                Assert.That(shared == null && firstMaterial == null, Is.True, "The last owner releases its private clones/material.");
                fixture.Scene.Execute(new SceneActivateObjectCommand(fixture.Owner.ObjectInfo.Id, 1));
                var newRoot = (GameObject)fixture.Owner.GetGameEntity().NativeObject;
                var replacement = newRoot.GetComponentInChildren<NativeWorldFireRenderer>(true);
                Assert.That(replacement, Is.Not.Null);
                Assert.That(replacement, Is.Not.SameAs(fixture.Renderer));
                Texture2D newTexture = WorldFireTexture(replacement);
                Assert.That(newTexture != null, Is.True);
                Assert.That(WorldFireClock(replacement).Frame, Is.Zero);
                using var reboundGpu = new WorldFireGpu(replacement);
                Assert.That(reboundGpu.Capture(new Vector2Int(320, 240), "real-reactivation").Distinct().Count(), Is.GreaterThan(1));
                int registered = WorldFireRegisteredCount();
                using (var failure = new WorldFireFailingResources(resources))
                {
                    var root = new GameObject("Controlled late-frame load failure");
                    roots.Add(root);
                    var broken = root.AddComponent<NativeWorldFireRenderer>();
                    IOException error = Assert.Throws<IOException>(() => broken.Init(failure.Provider,
                        NativeWorldFireProfile.From(WorldFireCandle().Subtype)));
                    Assert.That(error.Message, Is.EqualTo(WorldFireFailingResources.Fault));
                    Assert.That(failure.SuccessfulDecodes, Is.GreaterThanOrEqualTo(15));
                    Assert.That(WorldFireRegisteredCount(), Is.EqualTo(registered));
                    Assert.That(root.GetComponentsInChildren<MeshRenderer>(true), Is.Empty);
                    broken.Dispose();
                }
                yield return null;
                Assert.That(WorldFireTexture(replacement), Is.SameAs(newTexture), "Failed unrelated owner must not retire the replacement.");
                Assert.That(reboundGpu.Capture(new Vector2Int(320, 240), "after-late-frame-fault").Distinct().Count(), Is.GreaterThan(1));
            }
            finally
            {
                peer?.Dispose();
                foreach (GameObject root in roots)
                    if (root != null)
                        Object.Destroy(root);
            }
        }

        private static NativeWorldFireRenderer WorldFireOwnedComponent(GameResourceProvider resources, uint subtype, List<GameObject> roots)
        {
            var root = new GameObject("Controlled real-resource world fire lease peer");
            roots.Add(root);
            var renderer = root.AddComponent<NativeWorldFireRenderer>();
            renderer.Init(resources, NativeWorldFireProfile.From(subtype));
            return renderer;
        }

        private static int WorldFireRegisteredCount()
        {
            Type submissions = typeof(NativeWorldFireRenderer).GetNestedType("CameraSubmissions", BindingFlags.NonPublic);
            return ((IList)submissions.GetField("Owners", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null)).Count;
        }

        private static void WorldFireAssertAlphaAndPlane(Camera camera, Vector3 anchor, Texture2D texture,
            Color32[] background, Color32[] actual, Vector2Int size)
        {
            // Independent original Candle rectangle is12x20GB, not the values
            // returned by NativeWorldFireProfile or the shader's mesh vertices.
            Vector3 projected = camera.WorldToViewportPoint(anchor);
            Assert.That(projected.z, Is.GreaterThan(camera.nearClipPlane));
            float pixelsPerUnit = size.y / (2 * camera.orthographicSize);
            float left = projected.x * size.x - .3f * pixelsPerUnit;
            float bottom = projected.y * size.y;
            float width = .6f * pixelsPerUnit;
            float height = pixelsPerUnit;
            int changed = 0;
            int alphaSamples = 0;
            Color[] source = texture.GetPixels();
            bool srgb = GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat);
            for (int y = 0; y < size.y; y++)
            {
                for (int x = 0; x < size.x; x++)
                {
                    int index = y * size.x + x;
                    Color baseColor = background[index];
                    Color color = actual[index];
                    if (Mathf.Max(Mathf.Abs(color.r - baseColor.r), Mathf.Abs(color.g - baseColor.g), Mathf.Abs(color.b - baseColor.b)) > .01f)
                    {
                        changed++;
                        Assert.That(x + .5f, Is.InRange(left - 2, left + width + 2));
                        Assert.That(y + .5f, Is.InRange(bottom - 2, bottom + height + 2),
                            "Pitch/roll must keep the original rectangle in actual camera XY, not world yaw.");
                    }
                    float u = (x + .5f - left) / width;
                    float v = (y + .5f - bottom) / height;
                    if (u < .1f || u > .9f || v < .1f || v > .9f || (x + y) % 3 != 0)
                        continue;
                    Color sample = WorldFireBilinearLinear(source, texture.width, texture.height, u, v, srgb);
                    if (sample.a < .25f || sample.a > .75f || Mathf.Max(sample.r, sample.g, sample.b) < .2f)
                        continue;
                    // Read the rendered nonblack baseline, then independently
                    // predict SrcAlpha/One. Six byte levels cover source decode,
                    // half shader quantization and raster sampling, not a blend
                    // mode change (which removes baseline*alpha or ignoresalpha).
                    Color expected = baseColor + sample * sample.a;
                    if (Mathf.Max(expected.r, expected.g, expected.b) > .95f)
                        continue;
                    string context = $"pixel({x},{y}) uv({u:R},{v:R}) source={sample} actual={color} expected={expected} anchor={anchor} viewport={projected}";
                    Assert.That(Mathf.Abs(color.r - expected.r), Is.LessThan(.025f), "Red " + context);
                    Assert.That(Mathf.Abs(color.g - expected.g), Is.LessThan(.025f), "Green " + context);
                    Assert.That(Mathf.Abs(color.b - expected.b), Is.LessThan(.025f), "Blue " + context);
                    alphaSamples++;
                }
            }
            Assert.That(changed, Is.GreaterThan(30), "Real URP output must contain the actual textured flame.");
            Assert.That(alphaSamples, Is.GreaterThan(12), "Do not silently omit the independent partial-alpha composition oracle.");
        }

        private static Color WorldFireBilinearLinear(Color[] pixels, int width, int height, float u, float v, bool srgb)
        {
            float x = u * width - .5f;
            float y = v * height - .5f;
            int x0 = Mathf.FloorToInt(x);
            int y0 = Mathf.FloorToInt(y);
            Color Read(int px, int py)
            {
                Color value = pixels[Mathf.Clamp(py, 0, height - 1) * width + Mathf.Clamp(px, 0, width - 1)];
                return srgb ? value.linear : value;
            }
            return Color.Lerp(Color.Lerp(Read(x0, y0), Read(x0 + 1, y0), x - x0),
                Color.Lerp(Read(x0, y0 + 1), Read(x0 + 1, y0 + 1), x - x0), y - y0);
        }

        private sealed class WorldFireGpu : IDisposable
        {
            private readonly NativeWorldFireRenderer _owner;
            private readonly Vector3 _position;
            private readonly Quaternion _rotation;
            private readonly (GameObject Root, int Layer)[] _layers;
            private readonly (MeshRenderer Renderer, bool Enabled, bool ForceOff)[] _renderers;
            private readonly (Camera Camera, bool Enabled)[] _cameras;
            internal readonly Camera Camera;

            internal WorldFireGpu(NativeWorldFireRenderer owner)
            {
                _owner = owner;
                _position = owner.transform.position;
                _rotation = owner.transform.rotation;
                _layers = owner.GetComponentsInChildren<Transform>(true).Select(item => (item.gameObject, item.gameObject.layer)).ToArray();
                _renderers = owner.GetComponentsInChildren<MeshRenderer>(true)
                    .Select(item => (item, item.enabled, item.forceRenderingOff)).ToArray();
                _cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include)
                    .Select(camera => (camera, camera.enabled)).ToArray();
                try
                {
                    foreach (var camera in _cameras)
                        camera.Camera.enabled = false;
                    foreach (var layer in _layers)
                        layer.Root.layer = 31;
                    // The isolated layer and disabled peer cameras suffice.
                    // Keep the actual scene pose; a large artificial translation
                    // adds cancellation to independent CPU/GPU projections.
                    var cameraRoot = new GameObject("Controlled actual URP world-fire camera");
                    Camera = cameraRoot.AddComponent<Camera>();
                    Camera.enabled = false;
                    Camera.cameraType = CameraType.Game;
                    Camera.orthographic = true;
                    Camera.orthographicSize = 1.2f;
                    Camera.clearFlags = CameraClearFlags.SolidColor;
                    Camera.backgroundColor = new Color(.2f, .28f, .36f, 1);
                    Camera.allowHDR = false;
                    Camera.allowMSAA = false;
                    Camera.nearClipPlane = .1f;
                    Camera.farClipPlane = 30;
                    Camera.cullingMask = 1 << 31;
                    Camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                    Aim(Camera, Quaternion.identity);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal void Aim(Camera camera, Quaternion rotation)
            {
                camera.transform.SetPositionAndRotation(_owner.transform.position + rotation * new Vector3(0, .5f, -6), rotation);
            }

            internal Color32[] Capture(Vector2Int size, string label, bool worldSnapshot = false)
            {
                AssertQaAudioMuted();
                var target = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                var reader = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false, true);
                RenderTexture previous = RenderTexture.active;
                RenderTexture previousTarget = Camera.targetTexture;
                var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
                float previousScale = pipeline.renderScale;
                try
                {
                    // The reference samples one source position per output pixel. A second
                    // filtering pass from gameplay upscaling would change that footprint.
                    pipeline.renderScale = 1f;
                    target.Create();
                    Camera.targetTexture = target;
                    Camera.aspect = (float)size.x / size.y;
                    if (worldSnapshot)
                        Rendering.WorldSnapshotRenderer.Capture(Camera, target);
                    else
                        RenderPipeline.SubmitRenderRequest(Camera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
                    RenderTexture.active = target;
                    reader.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                    reader.Apply();
#if PAL3
                    const string variant = "PAL3";
#elif PAL3A
                    const string variant = "PAL3A";
#endif
                    if (PlayModeTestArtifacts.TryGetOptionalDirectory(out string directory, "world-fire", variant))
                    {
                        string stem = Path.Combine(directory, $"{label}-{size.x}x{size.y}-{Guid.NewGuid():N}");
                        File.WriteAllBytes(stem + ".png", reader.EncodeToPNG());
                        MeshRenderer flame = _owner != null ? _owner.GetComponentsInChildren<MeshRenderer>(true)
                            .SingleOrDefault(item => item.name == "Native world flame") : null;
                        MeshRenderer flare = _owner != null ? _owner.GetComponentsInChildren<MeshRenderer>(true)
                            .SingleOrDefault(item => item.name == "Native world Flare4") : null;
                        Vector3 cameraPosition = Camera.transform.position;
                        Quaternion cameraRotation = Camera.transform.rotation;
                        Vector3 ownerWorld = _owner != null ? _owner.transform.position : Vector3.zero;
                        Vector3 ownerLocal = _owner != null ? _owner.transform.localPosition : Vector3.zero;
                        Matrix4x4 view = Camera.worldToCameraMatrix;
                        File.WriteAllText(stem + ".json", JsonConvert.SerializeObject(new
                        {
                            label,
                            variant,
                            width = size.x,
                            height = size.y,
                            cameraType = Camera.cameraType.ToString(),
                            cameraPosition = new[] { cameraPosition.x, cameraPosition.y, cameraPosition.z },
                            cameraRotationXYZW = new[] { cameraRotation.x, cameraRotation.y, cameraRotation.z, cameraRotation.w },
                            worldToCameraColumnMajor = Enumerable.Range(0, 16).Select(index => view[index]).ToArray(),
                            ownerPresent = _owner != null,
                            ownerWorldAnchor = new[] { ownerWorld.x, ownerWorld.y, ownerWorld.z },
                            ownerLocalAnchor = new[] { ownerLocal.x, ownerLocal.y, ownerLocal.z },
                            clockFrame = _owner != null ? WorldFireClock(_owner).Frame : -1,
                            flameEnabled = flame != null && flame.enabled,
                            flareEnabled = flare != null && flare.enabled,
                            flareForcedOff = flare != null && flare.forceRenderingOff,
                            cameraMask = Camera.cullingMask,
                            linearTarget = true,
                            controlledRenderRequest = true,
                            normalOverlayOrHardwareCapture = false,
                        }, Formatting.Indented));
                    }
                    return reader.GetPixels32();
                }
                finally
                {
                    pipeline.renderScale = previousScale;
                    RenderTexture.active = previous;
                    Camera.targetTexture = previousTarget;
                    // Keep the explicitly rendered aspect for the caller's
                    // independent WorldToViewportPoint projection, not Screen.
                    Camera.aspect = (float)size.x / size.y;
                    Object.Destroy(reader);
                    target.Release();
                    Object.Destroy(target);
                }
            }

            public void Dispose()
            {
                if (_owner != null)
                    _owner.transform.SetPositionAndRotation(_position, _rotation);
                foreach (var layer in _layers)
                    if (layer.Root != null)
                        layer.Root.layer = layer.Layer;
                foreach (var item in _renderers)
                    if (item.Renderer != null)
                    {
                        item.Renderer.enabled = item.Enabled;
                        item.Renderer.forceRenderingOff = item.ForceOff;
                    }
                if (Camera != null)
                    Object.Destroy(Camera.gameObject);
                foreach (var item in _cameras)
                    if (item.Camera != null)
                        item.Camera.enabled = item.Enabled;
            }
        }

        private sealed class WorldFireLogs : IDisposable
        {
            private readonly List<string> _unexpected = new();

            internal WorldFireLogs() => Application.logMessageReceived += Observe;

            private void Observe(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception or LogType.Assert ||
                    message.Contains("Exception:", StringComparison.Ordinal) || message.Contains("Texture not found:", StringComparison.Ordinal))
                    _unexpected.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Observe;
                Assert.That(_unexpected, Is.Empty, "Controlled file fault is asserted as the exact thrown exception, never swallowed or logged as success.");
            }
        }

        private sealed class WorldFireFailingResources : IDisposable, ITextureLoaderFactory
        {
            internal const string Fault = "Controlled world-fire actual frame16 decode failure";
            private readonly ITextureLoaderFactory _actual;
            private readonly bool _fail;
            internal readonly GameResourceProvider Provider;
            internal int SuccessfulDecodes;

            internal WorldFireFailingResources(GameResourceProvider original, bool fail = true)
            {
                _fail = fail;
                _actual = (ITextureLoaderFactory)Field(original, "_textureLoaderFactory");
                var materials = new GameMaterialManager(new Engine.Core.Implementation.UnityMaterialFactory(), false);
                try
                {
                    Provider = new GameResourceProvider((Core.FileSystem.ICpkFileSystem)Field(original, "_fileSystem"),
                        this, (ITextureFactory)Field(original, "_textureFactory"), materials, Get<GameSettings>());
                    Provider.UseTextureCache(new TextureCache());
                }
                catch
                {
                    materials.Dispose();
                    throw;
                }
            }

            public ITextureLoader GetTextureLoader(string extension) => new FailingLoader(this, _actual.GetTextureLoader(extension));

            private sealed class FailingLoader : ITextureLoader
            {
                private readonly WorldFireFailingResources _owner;
                private readonly ITextureLoader _actual;

                internal FailingLoader(WorldFireFailingResources owner, ITextureLoader actual)
                {
                    _owner = owner;
                    _actual = actual;
                }

                public ITextureDataSource Load(byte[] data, out bool hasAlphaChannel)
                {
                    if (_owner._fail && _owner.SuccessfulDecodes == 15)
                        throw new IOException(Fault);
                    ITextureDataSource decoded = _actual.Load(data, out hasAlphaChannel);
                    _owner.SuccessfulDecodes++;
                    return decoded;
                }
            }

            public void Dispose() => Provider?.Dispose();
        }
    }
}
