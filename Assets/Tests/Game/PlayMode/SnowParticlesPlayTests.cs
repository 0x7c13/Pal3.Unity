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
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Effect.PostProcessing;
    using Engine.Services;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Rendering.ScreenEffects;
    using Scene.Details;
    using State;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.TestTools;
    using Camera = UnityEngine.Camera;

    // Cleanup restores the complete singleton clock, not merely its pause delegate.
    // Controlled tests advance the clock explicitly. The game uses Pal3.Update.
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

    public sealed class SnowParticlesPlayTests
    {
        internal static Core.DataReader.Scn.ScnSceneInfo Outdoor => new()
        {
#if PAL3
            CityName = "M22",
            SceneName = "1",
#elif PAL3A
            CityName = "Q02",
            SceneName = "hs",
#endif
        };

        [Test]
        public void UnusedSnowTextureDoesNotStartFootprintTracking()
        {
            var root = new GameObject("Unused snow surface");
            root.SetActive(false);
            try
            {
                var model = root.AddComponent<Rendering.Renderer.PolyModelRenderer>();
                var sources = new Dictionary<string, Engine.Core.Abstraction.ITexture2D>
                {
                    ["road"] = new Engine.Core.Implementation.UnityTexture2D(Texture2D.whiteTexture)
                };
                typeof(Rendering.Renderer.PolyModelRenderer).GetField("_textureCache", BindingFlags.NonPublic | BindingFlags.Instance)
                    .SetValue(model, sources);
                var layer = root.AddComponent<SceneDetailLayer>();
                var surfaces = root.AddComponent<SceneDetailTextures>();
                // No renderer uses this texture. Even a missing page should never be read.
                surfaces.PrepareSnow(layer, model, new SnowSurface { File = "Snow/Unused", Materials = new() { "road" } });
                Assert.That(layer.Snow, Is.Null);
            }
            finally
            {
                UnityEngine.Object.Destroy(root);
            }
        }

        [UnityTest]
        public IEnumerator NeverActivatedCameraReleasesSnowFromEveryMappedScene()
        {
            var root = new GameObject("Inactive snow camera");
            root.SetActive(false);
            var camera = root.AddComponent<Camera>();
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            try
            {
                using var manager = new PostProcessManager(profile, camera);
                var snow = root.GetComponent<Pal3ScreenEffects>().ParticleSnow;
                Mesh field = null;
                foreach (var key in SnowCatalog.Maps.Keys)
                {
                    var names = key.Split('/');
                    var scene = new Core.DataReader.Scn.ScnSceneInfo { CityName = names[0], SceneName = names[1] };
                    manager.Execute(new ScenePostLoadingNotification(scene, 0));
                    Assert.That(manager.IsSnowActive, Is.True, key);
                    Assert.That(snow.TryGetDrawData(camera, out var current, out _, out _), Is.False);
                    field ??= current;
                    Assert.That(current, Is.SameAs(field));
                    Assert.That(current.GetIndexCount(0), Is.EqualTo(6 * snow.AliveCount), key);
                    Assert.That(current.GetSubMesh(0).vertexCount, Is.EqualTo(4 * snow.AliveCount), key);
                }
                Assert.That(field.vertexCount, Is.EqualTo(4 * SnowCatalog.Weather.Max(entry => entry.Count)));
                Assert.That(snow.TryGetDrawData(camera, out var mesh, out var material, out _), Is.False);
                Assert.That(mesh != null && material != null, Is.True);
                manager.Dispose();
                yield return null;
                Assert.That(mesh == null && material == null, Is.True);
            }
            finally
            {
                UnityEngine.Object.Destroy(root);
                UnityEngine.Object.Destroy(profile);
            }
        }

        [UnityTest]
        public IEnumerator DestroyingInactiveCameraBeforeManagerReleasesSnow()
        {
            var root = new GameObject("Destroyed inactive snow camera");
            root.SetActive(false);
            var camera = root.AddComponent<Camera>();
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            try
            {
                using var manager = new PostProcessManager(profile, camera);
                manager.Execute(new ScenePostLoadingNotification(Outdoor, 0));
                var snow = root.GetComponent<Pal3ScreenEffects>().ParticleSnow;
                Assert.That(snow.TryGetDrawData(camera, out var mesh, out var material, out _), Is.False);
                Assert.That(mesh != null && material != null, Is.True);
                UnityEngine.Object.Destroy(root);
                yield return null;
                Assert.That(snow == null, Is.True);
                manager.Dispose();
                yield return null;
                Assert.That(mesh == null && material == null, Is.True);
            }
            finally
            {
                UnityEngine.Object.Destroy(root);
                UnityEngine.Object.Destroy(profile);
            }
        }

        [UnityTest]
        public IEnumerator SceneOwnsSnowAndReusesGeometryAcrossRoomChanges()
        {
            var root = new GameObject("Snow camera");
            var camera = root.AddComponent<Camera>();
            var other = new GameObject("Other camera").AddComponent<Camera>();
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            try
            {
                using var manager = new PostProcessManager(profile, camera);
                var owner = camera.GetComponent<Pal3ScreenEffects>();
                var snow = owner.ParticleSnow;
                manager.Execute(new EffectShowSnowCommand(1));
                Assert.That(manager.IsSnowActive, Is.False);
                manager.Execute(new ScenePostLoadingNotification(Outdoor, 0));
                manager.Execute(new EffectShowSnowCommand(0));
                Assert.That(manager.IsSnowActive, Is.True);
                Assert.That(snow.TryGetDrawData(camera, out var mesh, out var material, out _), Is.True);
                Assert.That(mesh.GetIndexCount(0), Is.EqualTo(6 * snow.AliveCount));
                Assert.That(mesh.GetIndices(0).Take(6), Is.EqualTo(new[] { 0, 1, 2, 2, 1, 3 }));
                Assert.That(mesh.uv.Take(4), Is.EqualTo(new[]
                {
                    new Vector2(-1, -1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(1, 1)
                }));
                var seeds = mesh.vertices;
                var colors = mesh.colors32;
                Assert.That(seeds[0], Is.EqualTo(seeds[3]));
                Assert.That(seeds[0], Is.Not.EqualTo(seeds[4]));
                Assert.That(colors[0], Is.EqualTo(colors[3]));
                Assert.That(colors[0], Is.Not.EqualTo(colors[4]));
                Assert.That(snow.TryGetDrawData(other, out _, out _, out _), Is.False);
                Assert.Throws<InvalidOperationException>(() => new PostProcessManager(profile, camera));
                manager.Execute(new GameStateChangedNotification(GameState.Gameplay, GameState.Combat));
                Assert.That(snow.IsDrawDataCurrent(camera, mesh, material), Is.False);
                manager.Execute(new GameStateChangedNotification(GameState.Combat, GameState.VideoPlaying));
                Assert.That(snow.IsDrawDataCurrent(camera, mesh, material), Is.False);
                manager.Execute(new GameStateChangedNotification(GameState.VideoPlaying, GameState.Gameplay));
                Assert.That(snow.IsDrawDataCurrent(camera, mesh, material), Is.True);
                var indoor = Outdoor;
                indoor.SceneType = Core.Contract.Enums.SceneType.InDoor;
                manager.Execute(new ScenePostLoadingNotification(indoor, 0));
                Assert.That(manager.IsSnowActive, Is.False);
                Assert.That(snow.IsDrawDataCurrent(camera, mesh, material), Is.False);
                manager.Execute(new ScenePostLoadingNotification(Outdoor, 0));
                Assert.That(snow.IsDrawDataCurrent(camera, mesh, material), Is.True);
                manager.Execute(new ResetGameStateCommand());
                Assert.That(snow.AliveCount, Is.Zero);
                Assert.That(snow.IsDrawDataCurrent(camera, mesh, material), Is.False);
                manager.Dispose();
                Assert.That(owner.ParticleSnow, Is.Null);
                yield return null;
                Assert.That(mesh == null && material == null, Is.True);
            }
            finally
            {
                UnityEngine.Object.Destroy(other.gameObject);
                UnityEngine.Object.Destroy(root);
                UnityEngine.Object.Destroy(profile);
            }
        }
    }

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
