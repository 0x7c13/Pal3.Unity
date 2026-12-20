// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Threading;
    using System.Threading.Tasks;
    using Battle;
    using Battle.Presentation;
    using Core.DataReader.Bink;
    using Game.Effect.Runtime;
    using Game.Rendering.Native;
    using NUnit.Framework;
    using Pal3.Tests.EditorSupport;
    using ResourceBrowser;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    [Category("LocalGameData")]
    public sealed class BattleMovieAudioTests
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private BattleData _data;
        private ResourceModelPreview _preview;
        private BattleMoviePlayer _movies;
        private object _movie;
        private string _directory;

        private static Type Device => typeof(BattleAudioPreview).Assembly.GetType("Pal3.BattleEditor.BattleAudioPreviewDevice", true);

        private static object Call(string name, params object[] arguments) => Device.GetMethod(name, Static).Invoke(null, arguments);

        [SetUp]
        public void SetUp()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            if (root == null)
                Assert.Ignore("The editor transport tests require local game resources.");
            _data = new BattleData(root, 936);
            _preview = new ResourceModelPreview(_data.Resources, false);
            _movies = new BattleMoviePlayer(_data, _preview) { AudioPlaybackEnabled = false };
            // A named, silent transport fixture exercises the actual editor
            // audio device in both variants without substituting absent A media.
            _directory = Path.Combine(Environment.GetEnvironmentVariable("PAL3_BATTLE_REPORT_DIR") ?? Application.temporaryCachePath, "AudioTransport-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _movie = AddMovie(_movies);
        }

        private static byte[] SilentMovieBytes(int frames, bool truncate = false)
        {
            // Silent BIK packets with no picture changes exercise the real decoder and clock.
            using var data = new MemoryStream();
            using var writer = new BinaryWriter(data);
            int start = 56 + frames * 4;
            writer.Write(System.Text.Encoding.ASCII.GetBytes("BIKi"));
            foreach (int field in new[] { start + frames * 4 - 8, frames, 4, frames, 16, 12, 30, 1, 0, 1, 4096 })
                writer.Write(field);
            writer.Write((ushort)48000);
            writer.Write((ushort)0x6000);
            writer.Write(0);
            for (int frame = 0; frame < frames; frame++)
                writer.Write(start + frame * 4);
            writer.Write(new byte[(truncate ? frames - 1 : frames) * 4]);
            return data.ToArray();
        }

        internal static IEffectMovie AddMovie(BattleMoviePlayer player, int frames = 300, bool truncate = false)
        {
            const string name = "fixture.bik";
            byte[] bytes = SilentMovieBytes(frames, truncate);
            Type type = typeof(BattleMoviePlayer).GetNestedType("Preparation", BindingFlags.NonPublic);
            object result = Activator.CreateInstance(type, true);
            type.GetField("Open", Members).SetValue(result, (Func<Stream>)(() => new MemoryStream(bytes, writable: false)));
            type.GetField("Duration", Members).SetValue(result, frames / 30d);
            var prepared = (IDictionary)typeof(BattleMoviePlayer).GetField("_prepared", Members).GetValue(player);
            prepared[name] = typeof(Task).GetMethod(nameof(Task.FromResult)).MakeGenericMethod(type).Invoke(null, new[] { result });
            IEffectMovie movie = player.Play(name);
            player.Advance(0);
            PaintMovie(player, Color.red);
            return movie;
        }

        internal static void PaintMovie(BattleMoviePlayer player, Color color)
        {
            var texture = (Texture2D)player.CurrentTexture;
            texture.SetPixels(Enumerable.Repeat(color, texture.width * texture.height).ToArray());
            texture.Apply();
        }

        [TearDown]
        public void TearDown()
        {
            _movies?.Dispose();
            _preview?.Dispose();
            _data?.Dispose();
            if (_directory != null)
                Directory.Delete(_directory, true);
        }

        [Test]
        public void ModalMovieCoversSortedBattleGeometryUntilSkipped()
        {
            _preview.SetCamera(new Vector3(0, 0, -5), Vector3.zero, 40);
            var geometry = _preview.CreateObject("Battle geometry behind modal video");
            var quad = new Mesh
            {
                vertices = new[] { new Vector3(-2, -2, 0), new Vector3(2, -2, 0), new Vector3(2, 2, 0), new Vector3(-2, 2, 0) },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up },
                colors = new[] { Color.green, Color.green, Color.green, Color.green },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            var material = new Material(Shader.Find("Pal3/Effect")) { renderQueue = 3003 };
            material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
            geometry.AddComponent<MeshFilter>().sharedMesh = quad;
            var renderer = geometry.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = GameBoxBattleRenderOrder.DirectEffects;
            _preview.Rendering += camera => geometry.transform.SetPositionAndRotation(
                camera.transform.position + camera.transform.forward, camera.transform.rotation);

            var image = new Texture2D(420, 180);
            RenderTexture previous = RenderTexture.active;
            try
            {
                void ReadFrame()
                {
                    RenderTexture.active = _preview.Render(420, 180);
                    image.ReadPixels(new Rect(0, 0, 420, 180), 0, 0);
                    image.Apply();
                }

                ReadFrame();
                Assert.That(image.GetPixel(20, 90).g, Is.EqualTo(1f).Within(.03), "The geometry fills the bar area.");
                _preview.Rendering += _movies.Render;
                ReadFrame();
                Color bar = image.GetPixel(20, 90), video = image.GetPixel(210, 90);
                Assert.That(bar.g, Is.Zero.Within(.03), $"Black bar at 20,90: {bar}");
                Assert.That(video.r, Is.EqualTo(1f).Within(.03), $"Red frame at 210,90: {video}");
                Assert.That(video.g, Is.Zero.Within(.03), $"Red frame at 210,90: {video}");

                Assert.That(_movies.Skip(), Is.True);
                var overlay = (MeshRenderer)typeof(BattleMoviePlayer).GetField("_overlay", Members).GetValue(_movies);
                Assert.That(overlay.enabled, Is.False, "Skip must hide the movie before the next render.");
                ReadFrame();
                Assert.That(image.GetPixel(20, 90).g, Is.EqualTo(1f).Within(.03), "The stage returns after skipping.");
                Assert.That(image.GetPixel(210, 90).g, Is.EqualTo(1f).Within(.03));
                _preview.Frame();
                _preview.GetCamera(out _, out Vector3 target, out _);
                Assert.That(Vector3.Distance(target, renderer.bounds.center), Is.LessThan(.001f),
                    "The movie overlay must stay outside the stage's framing bounds.");
            }
            finally
            {
                _preview.Rendering -= _movies.Render;
                RenderTexture.active = previous;
                Object.DestroyImmediate(image);
                Object.DestroyImmediate(geometry);
                Object.DestroyImmediate(quad);
                Object.DestroyImmediate(material);
            }
        }

        [TestCase(320, 240)]
        [TestCase(420, 180)]
        [TestCase(300, 150)]
        [TestCase(240, 240)]
        public void MovieKeepsItsAspectAndFillsTheUnusedCanvasWithBlack(int width, int height)
        {
            _preview.Rendering += _movies.Render;
            RenderTexture target = _preview.Render(width, height);
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(width, height);
            try
            {
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                int frameWidth = Mathf.Min(width, height * 4 / 3);
                int frameHeight = Mathf.Min(height, width * 3 / 4);
                int x = (width - frameWidth) / 2;
                int y = (height - frameHeight) / 2;

                void AssertPixel(int sampleX, int sampleY, bool visible)
                {
                    Color color = image.GetPixel(sampleX, sampleY);
                    Assert.That(color.r, Is.EqualTo(visible ? 1f : 0f).Within(.03), $"Red at {sampleX},{sampleY}");
                    Assert.That(color.g, Is.Zero.Within(.03));
                    Assert.That(color.b, Is.Zero.Within(.03));
                }

                AssertPixel(x + 2, height / 2, true);
                AssertPixel(width / 2, y + 2, true);
                if (x > 0)
                {
                    AssertPixel(x - 2, height / 2, false);
                    AssertPixel(width - x + 2, height / 2, false);
                }
                if (y > 0)
                {
                    AssertPixel(width / 2, y - 2, false);
                    AssertPixel(width / 2, height - y + 2, false);
                }
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(image);
            }
        }

        private static void RequireAudioPreviewApi()
        {
            if (!(bool)Device.GetProperty("IsAvailable", Static).GetValue(null))
                Assert.Ignore("This editor does not expose Unity's audio preview controls.");
        }

        private static IEnumerator RequireRunningAudioClock()
        {
            RequireAudioPreviewApi();
            var owner = new object();
            AudioClip silent = AudioClip.Create("audio clock probe", 48000, 1, 48000, false);
            try
            {
                Assert.That(Call("Play", owner, silent, 0, false), Is.True);
                int first = (int)Call("Position", owner);
                int now = first;
                double timeout = EditorApplication.timeSinceStartup + .5;
                while (now <= Math.Max(0, first) && EditorApplication.timeSinceStartup < timeout)
                {
                    yield return null;
                    now = (int)Call("Position", owner);
                }
                if (now <= Math.Max(0, first))
                    Assert.Ignore("The editor audio preview backend has no advancing sample clock.");
            }
            finally
            {
                Call("Stop", owner);
                Object.DestroyImmediate(silent);
            }
        }

        [UnityTest]
        public IEnumerator PauseFreezesTheRealAudioTransportAndResumeSeeksToTheVideoClock()
        {
            yield return RequireRunningAudioClock();
            _movies.AudioPlaybackEnabled = true;
            _movies.Advance(.8);
            _movies.AudioPlaybackEnabled = false;
            Assert.That((bool)_movie.GetType().GetField("_audioPaused", Members).GetValue(_movie), Is.True);
            int start = (int)Call("Position", _movie);
            Assert.That(start, Is.GreaterThanOrEqualTo(0));
            double until = EditorApplication.timeSinceStartup + .15;
            while (EditorApplication.timeSinceStartup < until)
                yield return null;
            int paused = (int)Call("Position", _movie);
            Assert.That(Math.Abs(paused - start), Is.LessThanOrEqualTo(2048), "The real preview transport must stop advancing when the editor pauses.");
            _movies.Advance(.4); // Silent single-step/inspection may move video.
            _movies.AudioPlaybackEnabled = true;
            Assert.That((bool)_movie.GetType().GetField("_audioPaused", Members).GetValue(_movie), Is.False);
            yield return null;
            int resumed = (int)Call("Position", _movie);
            Assert.That(resumed, Is.InRange((int)(1.1 * 48000), (int)(1.4 * 48000)), "Resume must seek to the current video sample rather than restarting or retaining the old sample.");
        }

        [Test]
        public void MovieOwnsOneTransportAndFormerSoundOwnersCannotStopIt()
        {
            RequireAudioPreviewApi();
            AudioClip clip = AudioClip.Create("silent ownership probe", 48000, 1, 48000, false);
            var soundOwner = new object();
            try
            {
                Assert.That(Call("Play", soundOwner, clip, 0, false), Is.True);
                _movies.AudioPlaybackEnabled = true;
                Assert.That(Call("Owns", _movie), Is.True);
                Call("Stop", soundOwner);
                Assert.That(Call("Owns", _movie), Is.True);
                Assert.That(Call("Play", soundOwner, clip, 0, false), Is.False, "A pending SFX decode cannot replace a modal movie soundtrack.");
                _movies.Muted = true;
                Assert.That(Call("Owns", _movie), Is.False, "Muting must release audio immediately without requiring a simulation step.");
                Assert.That(Call("Play", soundOwner, clip, 0, false), Is.True);
                _movies.Dispose();
                Assert.That(Call("Owns", soundOwner), Is.True, "Disposing a former movie owner must preserve the new sound owner.");
            }
            finally
            {
                Call("Stop", soundOwner);
                Object.DestroyImmediate(clip);
            }
        }

        [TestCase(PlayModeStateChange.ExitingEditMode)]
        [TestCase(PlayModeStateChange.ExitingPlayMode)]
        public void ModeTransitionReleasesAnAbandonedPreviewLease(PlayModeStateChange change)
        {
            var abandoned = new object();
            Device.GetField("_owner", Static).SetValue(null, abandoned);
            Device.GetField("_exclusive", Static).SetValue(null, true);
            try
            {
                Call("OnPlayModeStateChanged", change);
                Assert.That(Call("Owns", abandoned), Is.False);
                Assert.That(Device.GetField("_exclusive", Static).GetValue(null), Is.False);
            }
            finally
            {
                Call("Reset");
            }
        }

        private sealed class UnsupportedMovieAudio : IBattleMovieAudioTransport
        {
            private readonly Exception _error;

            public int Attempts
            {
                get; private set;
            }

            public int Stops
            {
                get; private set;
            }

            public UnsupportedMovieAudio(Exception error) => _error = error;

            public void SynchronizeMovie(object owner, AudioClip clip, double elapsed, bool playing)
            {
                if (playing)
                {
                    Attempts++;
                    throw _error;
                }
            }

            public void StopMovie(object owner)
            {
                Stops++;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnavailableAudioBackendLeavesTheVideoRunningAndReportsOnce(bool reflectionFailure)
        {
            Exception unsupported = new NotSupportedException("Audio backend unavailable");
            if (reflectionFailure)
                unsupported = new TargetInvocationException(new TypeInitializationException("AudioUtil", unsupported));
            var transport = new UnsupportedMovieAudio(unsupported);
            using var player = new BattleMoviePlayer(_data, _preview, transport) { AudioPlaybackEnabled = false };
            object movie = AddMovie(player);

            player.AudioPlaybackEnabled = true;
            player.Advance(.5);
            Assert.That((double)movie.GetType().GetField("Elapsed", Members).GetValue(movie), Is.EqualTo(.5));
            Assert.That(player.BlocksBattleTime, Is.True);
            Assert.That(player.HasDecodedFrame, Is.True);
            Assert.That(transport.Attempts, Is.EqualTo(1));
            Assert.That(player.Diagnostics.Single(), Does.Contain("fixture.bik").And.Contain("Audio backend unavailable"));

            player.Advance(10);
            Assert.That(player.BlocksBattleTime, Is.False);
        }

        [Test]
        public void ConcurrentPreloadsShareAnIndexAndCanReplayAfterThePreviousPlayerCloses()
        {
            using var previous = new BattleMoviePlayer(_data, _preview);
            const string first = @"2DEFFECT\t102.bik";
            const string second = @"2DEFFECT\t103.bik";
            const string missing = @"2DEFFECT\missing.bik";
            previous.Preload(first);
            previous.Preload(second);
            PrepareMovie(previous, first);
            PrepareMovie(previous, second);
            var archives = (IDictionary)typeof(BattleMoviePlayer).GetField("_archives", Members).GetValue(previous);
            Assert.That(archives.Count, Is.EqualTo(1), "Both original movies are in movie.cpk.");
            object index = archives.Values.Cast<object>().Single();
            PrepareMovie(previous, missing);

            using var player = new BattleMoviePlayer(_data, _preview) { Muted = true };
            player.ReusePreparedMovies(previous);
            previous.Dispose();
            var prepared = (IDictionary)typeof(BattleMoviePlayer).GetField("_prepared", Members).GetValue(player);
            Assert.That(prepared.Keys, Is.EquivalentTo(new[] { first, second }));
            PrepareMovie(player, @"2DEFFECT\t104.bik");
            var reused = (IDictionary)typeof(BattleMoviePlayer).GetField("_archives", Members).GetValue(player);
            Assert.That(reused.Values.Cast<object>().Single(), Is.SameAs(index));
            using var replay = player.Play(second);
            player.Advance(0);
            Assert.That(player.HasDecodedFrame, Is.True);
            Assert.That(player.Diagnostics, Is.Empty);
        }

        [Test]
        public void MovieSkipsExpiredFirstStepAndDrainsAudioAfterDeviceFailure()
        {
            var transport = new UnsupportedMovieAudio(new NotSupportedException("Audio backend unavailable"));
            using var player = new BattleMoviePlayer(_data, _preview, transport);
            const string name = @"2DEFFECT\t102.bik";
            PrepareMovie(player, name);
            using var expired = player.Play(name);
            player.Advance(10);
            Assert.That(expired.Finished, Is.True);
            Assert.That(expired.GetType().GetField("_decoder", Members).GetValue(expired), Is.Null);
            Assert.That(expired.GetType().GetField("Texture", Members).GetValue(expired), Is.Null);
            Assert.That(expired.GetType().GetField("_audio", Members).GetValue(expired), Is.Null);
            Assert.That(transport.Attempts, Is.Zero);
            Assert.That(player.Diagnostics, Is.Empty);

            using var replay = player.Play(name);
            player.Advance(.02);
            Assert.That(transport.Attempts, Is.EqualTo(1));
            Assert.That(replay.GetType().GetField("_audio", Members).GetValue(replay), Is.Null);
            Assert.That(replay.GetType().GetField("_audioBlock", Members).GetValue(replay), Is.Null);
            var decoder = (BinkMediaPlayer)replay.GetType().GetField("_decoder", Members).GetValue(replay);
            double lastFrame = (decoder.Info.FrameCount - 1) * decoder.FrameDurationSeconds;
            player.Advance(lastFrame - .02);
            Assert.That(decoder.BufferedAudioSamples, Is.Zero);
            Assert.That(decoder.DroppedAudioFrames, Is.Zero);
            Assert.That(player.HasDecodedFrame, Is.True);
            Assert.That(player.Diagnostics.Single(), Does.Contain("Audio backend unavailable"));
            Assert.That(transport.Stops, Is.EqualTo(1), "Release the failed transport once, even if playback never started.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MissingConfiguredRootStillSearchesInstallationAndReportsAbsentMovies(bool installed)
        {
            const string option = "PAL3_BATTLE_MOVIE_ROOT";
            string saved = Environment.GetEnvironmentVariable(option);
            string name = Guid.NewGuid().ToString("N") + ".bik";
            try
            {
                Environment.SetEnvironmentVariable(option, Path.Combine(_directory, "missing-override"));
                typeof(BattleMoviePlayer).GetField("_workspace", Members).SetValue(_movies, Path.Combine(_directory, "workspace"));
                if (installed)
                {
                    string install = Directory.CreateDirectory(Path.Combine(_directory, BattleData.Variant + " Installation")).FullName;
                    // The invalid Bink header identifies the file that was found without invoking a decoder.
                    File.WriteAllBytes(Path.Combine(install, name), new byte[44]);
                }
                PrepareMovie(_movies, name);
                _movies.Advance(0);
                Assert.That(_movies.MissingMovies.Contains(name), Is.EqualTo(!installed));
                Assert.That(_movies.Diagnostics.Single(), Does.Contain(installed ? "Not a valid Bink 1 stream" : "未找到影片文件"));
            }
            finally
            {
                Environment.SetEnvironmentVariable(option, saved);
            }
        }

        [Test]
        public void SkippingPendingPlaybackReleasesTheBattleAndDisposalCancelsPreparation()
        {
            using var player = new BattleMoviePlayer(_data, _preview);
            const string name = "pending.bik";
            Type result = typeof(BattleMoviePlayer).GetNestedType("Preparation", BindingFlags.NonPublic);
            Type sourceType = typeof(TaskCompletionSource<>).MakeGenericType(result);
            object source = Activator.CreateInstance(sourceType);
            var pending = (Task)sourceType.GetProperty("Task").GetValue(source);
            var prepared = (IDictionary)typeof(BattleMoviePlayer).GetField("_prepared", Members).GetValue(player);
            prepared.Add(name, pending);
            var shutdown = (CancellationTokenSource)typeof(BattleMoviePlayer).GetField("_shutdown", Members).GetValue(player);
            CancellationToken token = shutdown.Token;
            using var cancel = token.Register(() => sourceType.GetMethod("SetCanceled", Type.EmptyTypes).Invoke(source, null));
            using var movie = player.Play(name);
            Assert.That(player.IsPreparingPlayback, Is.True);
            Assert.That(player.BlocksBattleTime, Is.True);
            Assert.That(player.Skip(), Is.True);
            Assert.That(player.IsPreparingPlayback, Is.False);
            Assert.That(player.BlocksBattleTime, Is.False);
            Assert.That(pending.IsCompleted, Is.False, "A replay may still use this lookup.");
            player.Dispose();
            Assert.That(pending.IsCanceled, Is.True);
            Assert.That(prepared, Is.Empty);
        }

        [Test]
        public void InvalidClockStepCannotStallPlayback()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _movies.Advance(double.NaN));
            _movies.Advance(11);
            Assert.That(_movies.BlocksBattleTime, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FailedPreparationEndsTheMovieAndReportsOnlyOnce(bool canceled)
        {
            const string name = "preparation-failed.bik";
            Type result = typeof(BattleMoviePlayer).GetNestedType("Preparation", BindingFlags.NonPublic);
            MethodInfo factory = typeof(Task).GetMethods().Single(method =>
                method.Name == (canceled ? nameof(Task.FromCanceled) : nameof(Task.FromException)) && method.IsGenericMethod);
            object reason = canceled ? new CancellationToken(true) : new InvalidOperationException("test movie preparation fault");
            object prepared = factory.MakeGenericMethod(result).Invoke(null, new[] { reason });
            using var player = new BattleMoviePlayer(_data, _preview);
            var cache = (IDictionary)typeof(BattleMoviePlayer).GetField("_prepared", Members).GetValue(player);
            cache.Add(name, prepared);

            using var first = player.Play(name);
            Assert.That(player.BlocksBattleTime, Is.False, "A known failure must not suspend the effect step.");
            player.Advance(.02);
            Assert.That(first.Finished, Is.True);
            using var second = player.Play(name);
            player.Advance(.02);
            Assert.That(second.Finished, Is.True);
            Assert.That(player.BlocksBattleTime, Is.False);
            Assert.That(player.Diagnostics.Single(), Does.Contain(name).And.Contain(canceled ? "已取消" : "test movie preparation fault"));
        }

        private static void PrepareMovie(BattleMoviePlayer player, string name)
        {
            player.Preload(name);
            var pending = (IDictionary)typeof(BattleMoviePlayer).GetField("_prepared", Members).GetValue(player);
            Assert.That(((Task)pending[name]).Wait(TimeSpan.FromSeconds(30)), Is.True, "The fixture's movie preparation did not finish.");
        }

#if PAL3
        [TestCase(2, 8)]
#elif PAL3A
        [TestCase(1, 6)]
#endif
        public void OriginalMoviesStreamOneFrameAtATimeAndReopenAfterSkipping(int first, int last)
        {
            var transport = new UnsupportedMovieAudio(new NotSupportedException());
            using var player = new BattleMoviePlayer(_data, _preview, transport) { AudioPlaybackEnabled = false };
            int checkedClips = 0;
            for (int id = first; id <= last; id++)
            {
                string name = $@"2DEFFECT\t10{id}.bik";
                PrepareMovie(player, name);
                using var initial = player.Play(name);
                player.Advance(0);
                Assert.That(player.Diagnostics, Is.Empty, name);
                FieldInfo decoder = initial.GetType().GetField("_decoder", Members);
                var firstPass = (BinkMediaPlayer)decoder.GetValue(initial);
                Assert.That(firstPass.CurrentFrameIndex, Is.EqualTo(1));
                Assert.That(player.Skip(), Is.True);
                Assert.That(decoder.GetValue(initial), Is.Null);
                using var replay = player.Play(name);
                player.Advance(0);
                var current = (BinkMediaPlayer)decoder.GetValue(replay);
                Assert.That(current, Is.Not.SameAs(firstPass));
                Assert.That(current.CurrentFrameIndex, Is.EqualTo(1));
                Assert.That(player.CurrentTexture.width, Is.EqualTo(800));
                Assert.That(player.CurrentTexture.height, Is.EqualTo(600));
                FieldInfo offset = replay.GetType().GetField("_decodedAudioFrames", Members);
                Assert.That((int)offset.GetValue(replay), Is.InRange(32000, 40000));
                var clip = (AudioClip)replay.GetType().GetField("_audio", Members).GetValue(replay);
                var prefix = new float[4096];
                if (clip.samples > 0)
                    Assert.That(clip.GetData(prefix, 0), Is.True);

                for (int tick = 0; tick < 10; tick++)
                    player.Advance(.02);
                Assert.That(current.CurrentFrameIndex, Is.EqualTo(7), "At 0.2 s the seventh frame of a 30 fps movie is visible.");
                double duration = current.FrameDurationSeconds * current.Info.FrameCount;
                player.Advance(duration - .21);
                Assert.That(current.CurrentFrameIndex, Is.EqualTo(current.Info.FrameCount));
                int expected = (int)Math.Round(duration * current.OutputSampleRate);
                Assert.That((int)offset.GetValue(replay), Is.InRange(expected - 1, expected + 4096));
                float[] catchUpSamples = null;
                if (clip.samples > 0)
                {
                    catchUpSamples = new float[clip.samples * clip.channels];
                    Assert.That(clip.GetData(catchUpSamples, 0), Is.True);
                    Assert.That(catchUpSamples.Any(sample => Math.Abs(sample) > .001f), Is.True, name);
                    Assert.That(catchUpSamples.Take(prefix.Length), Is.EqualTo(prefix), "The last audio packet must not wrap over the start.");
                    checkedClips++;
                }
                Assert.That(current.DroppedAudioFrames, Is.Zero);
                player.Advance(.02);
                Assert.That(player.BlocksBattleTime, Is.False);
                Assert.That(player.Diagnostics, Is.Empty, name);

                // A long seek batches packets across several uploads. Compare the full clip
                // against playback that flushes the pending samples after each video frame.
                if (id == first && catchUpSamples != null)
                {
                    using var stepped = player.Play(name);
                    player.Advance(0);
                    var steppedDecoder = (BinkMediaPlayer)decoder.GetValue(stepped);
                    for (int frame = 1; frame < steppedDecoder.Info.FrameCount; frame++)
                        player.Advance(steppedDecoder.FrameDurationSeconds);
                    var steppedClip = (AudioClip)stepped.GetType().GetField("_audio", Members).GetValue(stepped);
                    var steppedSamples = new float[steppedClip.samples * steppedClip.channels];
                    Assert.That(steppedClip.GetData(steppedSamples, 0), Is.True);
                    Assert.That(steppedSamples.AsSpan().SequenceEqual(catchUpSamples), Is.True, name);
                    Assert.That(player.Skip(), Is.True);
                }
            }

            if (checkedClips == 0)
                Assert.Ignore("No audio samples available. Run with the muted audio backend to verify writes and wraparound.");
            Assert.That(checkedClips, Is.EqualTo(last - first + 1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReplayPreservesTheFirstModalBoundaryForAMissingMovie(bool pending)
        {
            const string name = @"2DEFFECT\missing.bik";
            using var original = new BattleMoviePlayer(_data, _preview);
            if (!pending)
                PrepareMovie(original, name);

            // Hold the archive lock to keep a new lookup pending independently of disk speed.
            object ArchiveLock(BattleMoviePlayer player) => typeof(BattleMoviePlayer).GetField("_archives", Members).GetValue(player);

            lock (ArchiveLock(original))
            {
                original.Play(name);
                Assert.That(original.BlocksBattleTime, Is.EqualTo(pending));
            }
            PrepareMovie(original, name);
            original.Advance(0);
            Assert.That(original.BlocksBattleTime, Is.False);

            using var replay = new BattleMoviePlayer(_data, _preview);
            replay.ReusePreparedMovies(original);
            original.Dispose();
            lock (ArchiveLock(replay))
            {
                replay.Preload(name);
                using var first = replay.Play(name);
                Assert.That(replay.IsPreparingPlayback, Is.False);
                Assert.That(replay.BlocksBattleTime, Is.EqualTo(pending));
                replay.Advance(0);
                Assert.That(first.Finished, Is.True);
                using var repeated = replay.Play(name);
                Assert.That(repeated.Finished, Is.True);
                Assert.That(replay.MissingMovies, Is.EquivalentTo(new[] { name }));
            }
        }

        [Test]
        public void FailedPreloadReportsActualSkipOnlyWhenPlaybackIsRequested()
        {
            string name = Guid.NewGuid().ToString("N") + ".bik";
            using var player = new BattleMoviePlayer(_data, _preview);
            PrepareMovie(player, name);
            player.Advance(0);
            Assert.That(player.Diagnostics.Single(), Does.Contain("预读失败").And.Not.Contain("已跳过"));

            using var movie = player.Play(name);
            Assert.That(movie.Finished, Is.True);
            player.Advance(0);
            using var repeated = player.Play(name);
            Assert.That(player.Diagnostics.Single(), Does.Contain("已跳过").And.Contain(name));
            Assert.That(player.MissingMovies, Is.EquivalentTo(new[] { name }));
        }

        [Test]
        public void MissingMovieAfterIncompletePreloadReportsBothFailures()
        {
            const string option = "PAL3_BATTLE_MOVIE_ROOT";
            string saved = Environment.GetEnvironmentVariable(option);
            string name = Guid.NewGuid().ToString("N") + ".bik";
            string path = Path.Combine(_directory, name);
            using var player = new BattleMoviePlayer(_data, _preview);
            try
            {
                Environment.SetEnvironmentVariable(option, _directory);
                File.WriteAllBytes(path, Array.Empty<byte>());
                PrepareMovie(player, name);
                player.Advance(0);
                File.Delete(path);
                PrepareMovie(player, name);
                using var movie = player.Play(name);
                player.Advance(0);
                Assert.That(player.MissingMovies, Is.EquivalentTo(new[] { name }));
                Assert.That(player.Diagnostics.Count, Is.EqualTo(2));
                Assert.That(player.Diagnostics[0], Does.Not.Contain("已跳过"));
                Assert.That(movie.Finished, Is.True);
            }
            finally
            {
                Environment.SetEnvironmentVariable(option, saved);
            }
        }

        [Test]
        public void IncompletePreloadCanRecoverOnTheNextRequest()
        {
            const string option = "PAL3_BATTLE_MOVIE_ROOT";
            string saved = Environment.GetEnvironmentVariable(option);
            string name = Guid.NewGuid().ToString("N") + ".bik";
            string path = Path.Combine(_directory, name);
            using var player = new BattleMoviePlayer(_data, _preview) { Muted = true };
            try
            {
                Environment.SetEnvironmentVariable(option, _directory);
                File.WriteAllBytes(path, Array.Empty<byte>());
                PrepareMovie(player, name);
                player.Advance(0);
                Assert.That(player.Diagnostics.Single(), Does.Contain(name));

                File.WriteAllBytes(path, SilentMovieBytes(30));
                PrepareMovie(player, name);
                using var movie = player.Play(name);
                player.Advance(0);
                Assert.That(player.HasDecodedFrame, Is.True);
                Assert.That(player.Diagnostics.Count, Is.EqualTo(1));
            }
            finally
            {
                Environment.SetEnvironmentVariable(option, saved);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PreparedMovieSkipsExpiredReadsAndCanReopenAfterAnIoFailure(bool expired)
        {
            const string option = "PAL3_BATTLE_MOVIE_ROOT";
            string saved = Environment.GetEnvironmentVariable(option);
            string name = Guid.NewGuid().ToString("N") + ".bik";
            string path = Path.Combine(_directory, name);
            byte[] bytes = SilentMovieBytes(30);
            using var player = new BattleMoviePlayer(_data, _preview) { Muted = true };
            try
            {
                File.WriteAllBytes(path, bytes);
                Environment.SetEnvironmentVariable(option, _directory);
                PrepareMovie(player, name);
            }
            finally
            {
                Environment.SetEnvironmentVariable(option, saved);
            }

            File.Delete(path);
            using var first = player.Play(name);
            player.Advance(expired ? 1 : 0);
            Assert.That(first.Finished, Is.True);
            Assert.That(player.Diagnostics.Count, Is.EqualTo(expired ? 0 : 1));

            File.WriteAllBytes(path, bytes);
            using var replay = player.Play(name);
            player.Advance(0);
            Assert.That(player.HasDecodedFrame, Is.True);
            Assert.That(player.Diagnostics.Count, Is.EqualTo(expired ? 0 : 1));
        }

        [Test]
        public void TruncatedLastPacketReleasesTheMovieAndReportsOnce()
        {
            using var player = new BattleMoviePlayer(_data, _preview) { Muted = true };
            using var movie = AddMovie(player, 30, truncate: true);
            Texture first = player.CurrentTexture;
            Assert.That(player.HasDecodedFrame, Is.True);
            player.Advance(.99);
            Assert.That(movie.Finished, Is.True);
            Assert.That(first == null, Is.True);
            Assert.That(player.BlocksBattleTime, Is.False);
            player.Advance(0);
            Assert.That(player.Diagnostics.Single(), Does.Contain("fixture.bik"));
        }

        [Test]
        public void CompletingAMovieReleasesItsFrameAudioAndOwnerEntry()
        {
            Texture texture = _movies.CurrentTexture;
            _movies.Advance(11);
            Assert.That(_movies.BlocksBattleTime, Is.False);
            Assert.That(_movies.CurrentTexture, Is.Null);
            Assert.That(texture == null, Is.True);
            Assert.That(((IList)typeof(BattleMoviePlayer).GetField("_movies", Members).GetValue(_movies)).Count, Is.Zero);
        }

        [Test]
        public void SkippingAMovieReleasesItsTextureAndAudioImmediately()
        {
            RequireAudioPreviewApi();
            _movies.AudioPlaybackEnabled = true;
            Assert.That(Call("Owns", _movie), Is.True);
            Texture texture = _movies.CurrentTexture;
            Assert.That(_movies.Skip(), Is.True);
            Assert.That(_movies.Skip(), Is.False);
            Assert.That(_movies.BlocksBattleTime, Is.False);
            Assert.That(_movies.CurrentTexture, Is.Null);
            Assert.That(texture == null, Is.True);
            Assert.That(Call("Owns", _movie), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EscapeInTheWorkbenchSkipsTheMovieAndReleasesThePausedBattleFrame(bool originalMovie)
        {
            var window = ScriptableObject.CreateInstance<BattleEditorWindow>();
            try
            {
                window.position = new Rect(0, 0, 1000, 720);
                Type windowType = typeof(BattleEditorWindow);
                var session = (BattleEditorSession)windowType.GetField("_session", Members).GetValue(window);
                windowType.GetMethod("ConnectData", Members).Invoke(window, new object[] { _data.Resources.Root, 936 });
                var draft = (BattleScenarioAsset)windowType.GetField("_draft", Members).GetValue(window);
                draft.Scenario = Scenario(session.Data);
                windowType.GetMethod("UpdateDirty", Members).Invoke(window, null);
                windowType.GetMethod("StartBattle", Members).Invoke(window, null);
                Assert.That(session.Battle, Is.Not.Null);
                session.IsPlaying = false;

                var player = (BattleMoviePlayer)typeof(BattleEffectDirector).GetField("_movies", Members).GetValue(session.Preview.Effects);
                if (originalMovie)
                {
                    const string name = @"2DEFFECT\t102.bik";
                    PrepareMovie(player, name);
                    player.Play(name);
                }
                else
                    AddMovie(player);
                Assert.That(player.Diagnostics, Is.Empty);
                session.StepBattle();
                Assert.That(session.Battle.IsModalPresentation, Is.True);
                Assert.That(session.Preview.Trail.Suspended, Is.True);
                Assert.That(session.Battle.SimulationTick, Is.Zero);
                var draw = (Action)windowType.GetMethod("DrawWindow", Members).CreateDelegate(typeof(Action), window);
                using var gui = new OffscreenGui(draw);
                gui.Paint(window.position.size);
                if (gui.RenderTarget != null)
                {
                    Color32[] moviePixels = ReadCanvasPixels(gui.RenderTarget);
                    windowType.GetField("_debugBattle", Members).SetValue(window, true);
                    gui.Paint(window.position.size);
                    Assert.That(ReadCanvasPixels(gui.RenderTarget).SequenceEqual(moviePixels), Is.True,
                        "Debug actor labels must stay behind the modal movie.");
                }

                foreach (var tab in new[]
                {
                    new Event { type = EventType.KeyDown, keyCode = KeyCode.Tab, character = '\t' },
                    new Event { type = EventType.KeyDown, character = '\t' }
                })
                {
                    gui.SendEvent(tab, window.position.size);
                    Assert.That(tab.type, Is.EqualTo(EventType.Used));
                }
                gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.F }, window.position.size);
                Assert.That(session.Battle.IsModalPresentation, Is.True);
                gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape }, window.position.size);
                Assert.That(session.Battle.IsModalPresentation, Is.False);
                Assert.That(session.Preview.Trail.Suspended, Is.False);
                Assert.That(session.Battle.Inputs.Count(input => input.Kind == BattleInputKind.ModalPresentationSkip), Is.EqualTo(1));
                session.StepBattle();
                Assert.That(session.Battle.SimulationTick, Is.EqualTo(1));
            }
            finally
            {
                window.DiscardChanges();
                Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void ReplayWithADifferentMovieTimelinePreservesTheLiveBattleAndPlayback()
        {
            using var session = new BattleEditorSession();
            StartBattle(session);
            BattleSession original = session.Battle;
            BattlePreview preview = session.Preview;
            var player = (BattleMoviePlayer)typeof(BattleEffectDirector).GetField("_movies", Members).GetValue(preview.Effects);
            AddMovie(player);
            session.StepBattle();
            session.IsPlaying = true;
            Assert.That(original.IsModalPresentation, Is.True);
            Assert.That(original.SimulationTick, Is.Zero);

            var error = Assert.Throws<InvalidOperationException>(session.ReplayBattle);
            Assert.That(error.Message, Does.Contain("battle movies"));
            Assert.That(session.Battle, Is.SameAs(original));
            Assert.That(session.Preview, Is.SameAs(preview));
            Assert.That(session.IsPlaying, Is.True);
            Assert.That(original.IsModalPresentation, Is.True);
        }

        [Test]
        public void EditorPlaybackInspectionSpeedAndReplayHaveExplicitAudioBoundaries()
        {
            using var session = new BattleEditorSession();
            StartBattle(session);
            Assert.That(session.Preview.Effects.AudioPlaybackEnabled, Is.False);
            Assert.That(session.Preview.Audio.PlaybackEnabled, Is.False);
            session.IsPlaying = true;
            Assert.That(session.Preview.Effects.AudioPlaybackEnabled, Is.True);
            session.Speed = 2;
            Assert.That(session.Preview.Effects.AudioPlaybackEnabled, Is.False);
            session.Speed = 1;
            Assert.That(session.Preview.Effects.AudioPlaybackEnabled, Is.True);
            session.StepBattle();
            Assert.That(session.IsPlaying, Is.False);
            Assert.That(session.Preview.Effects.AudioPlaybackEnabled, Is.False);
            session.IsPlaying = true;
            session.AdvanceTo(BattleEventKind.Hit, 1);
            Assert.That(session.Preview.Effects.AudioPlaybackEnabled, Is.False);
            session.ReplayBattle();
            Assert.That(session.Preview.Effects.AudioPlaybackEnabled, Is.False);
            Assert.That(session.Preview.Audio.PlaybackEnabled, Is.False);
        }

        private static Color32[] ReadCanvasPixels(RenderTexture target)
        {
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(image);
            }
        }

        [TestCase(KeyCode.Return)]
        [TestCase(KeyCode.Escape)]
        public void HeldKeyboardActionsDoNotConsumeTwoHudPages(KeyCode key)
        {
            var window = ScriptableObject.CreateInstance<BattleEditorWindow>();
            try
            {
                window.position = new Rect(0, 0, 1000, 720);
                var session = (BattleEditorSession)typeof(BattleEditorWindow).GetField("_session", Members).GetValue(window);
                var hud = (BattleHudView)typeof(BattleEditorWindow).GetField("_hud", Members).GetValue(window);
                typeof(BattleEditorWindow).GetMethod("ConnectData", Members).Invoke(window, new object[] { _data.Resources.Root, 936 });
                var draft = (BattleScenarioAsset)typeof(BattleEditorWindow).GetField("_draft", Members).GetValue(window);
                draft.Scenario = Scenario(session.Data);
                draft.Scenario.Participants[0] = session.Data.CreateTestParticipant(101, BattleSide.Ally, BattleSlot.Water);
                typeof(BattleEditorWindow).GetMethod("UpdateDirty", Members).Invoke(window, null);
                typeof(BattleEditorWindow).GetMethod("StartBattle", Members).Invoke(window, null);
                string ally = draft.Scenario.Participants[0].InstanceId;
                string enemy = draft.Scenario.Participants[1].InstanceId;
                for (int step = 0; step < 5000 && session.Battle.WaitingActor != ally; step++)
                {
                    if (session.Battle.WaitingActor is { } waiting)
                        session.Battle.Submit(waiting, BattleAction.Defend);
                    session.StepBattle();
                }
                Assert.That(session.Battle.WaitingActor, Is.EqualTo(ally));
                var draw = (Action)typeof(BattleEditorWindow).GetMethod("DrawWindow", Members).CreateDelegate(typeof(Action), window);
                using var gui = new OffscreenGui(draw);
                gui.Paint(window.position.size);
                if (key == KeyCode.Escape)
                {
                    hud.Presenter.Open(BattleHudPage.Skills);
                    int skill = session.Battle.Definitions.Skills.Values
                        .First(ability => !ability.IsMagic && ability.Range == BattleTargetRange.OpponentSingle &&
                            session.Battle.CanSubmit(new BattleCommand(ally, BattleAction.Skill, enemy, ability.Id)) == null).Id;
                    Assert.That(hud.Presenter.ChooseAbility(skill), Is.True);
                    gui.Paint(window.position.size);
                }
                int inputs = session.Battle.RecordedInputCount;
                BattleHudPage expected = key == KeyCode.Return ? BattleHudPage.Targets : BattleHudPage.Skills;
                gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = key }, window.position.size);
                Assert.That(hud.Presenter.Page, Is.EqualTo(expected));
                gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = key }, window.position.size);
                Assert.That(hud.Presenter.Page, Is.EqualTo(expected));
                Assert.That(session.Battle.RecordedInputCount, Is.EqualTo(inputs));
                gui.SendEvent(new Event { type = EventType.KeyUp, keyCode = key }, window.position.size);
                gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = key }, window.position.size);
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattleHudPage.Commands));
                Assert.That(session.Battle.RecordedInputCount, Is.EqualTo(inputs + (key == KeyCode.Return ? 1 : 0)));
            }
            finally
            {
                window.DiscardChanges();
                Object.DestroyImmediate(window);
            }
        }

        private void StartBattle(BattleEditorSession session)
        {
            session.Load(_data.Resources.Root, 936);
            session.StartBattle(Scenario(session.Data));
        }

        private static BattleScenario Scenario(BattleData data)
        {
            var scenario = new BattleScenario { Variant = BattleData.Variant, Scene = data.Scenes.First(), DataFingerprint = data.Fingerprint };
            scenario.Participants.Add(data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water));
            int enemy = data.Database.CombatActorInfos.Keys.First(id => BattleAnimationCatalog.IsBasicEnemy(data, id));
            scenario.Participants.Add(data.CreateParticipant(enemy, BattleSide.Enemy, BattleSlot.Water));
            foreach (BattleParticipant actor in scenario.Participants)
                actor.Skills.Clear();
            return scenario;
        }
    }
}
