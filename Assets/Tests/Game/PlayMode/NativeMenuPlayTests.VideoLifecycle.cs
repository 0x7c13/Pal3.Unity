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
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using Data;
    using Input;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Script.Waiter;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.Video;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;
    using Video;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
        // Only the named native URL-error prefix and the real error callback's exact message explain media errors.
        // Managed exceptions and assertion logs are never expected.
        // Boot's general LogAssert setting is not the error oracle for these cases.
        private sealed class VideoLifecycleErrors : IDisposable
        {
            private readonly List<(LogType Type, string Text)> _logs = new();
            private readonly List<string> _urls = new();
            private readonly List<VideoLifecyclePlayerEvents> _players = new();

            internal VideoLifecycleErrors() => Application.logMessageReceived += Record;

            internal void ExpectUrl(string url) => _urls.Add(url);

            internal void ExpectPlayer(VideoLifecyclePlayerEvents events) => _players.Add(events);

            private void Record(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception or LogType.Assert)
                    _logs.Add((type, message + "\n" + stack));
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Record;
                var unexpected = _logs.Where(entry => entry.Type is LogType.Exception or LogType.Assert ||
                    (!_urls.Any(url => entry.Text.StartsWith("VideoPlayer cannot play url : " + url, StringComparison.Ordinal) ||
                        entry.Text.StartsWith("VideoPlayer cannot play url: " + url, StringComparison.Ordinal)) &&
                    !_players.Any(player => player.Errors.Any(error => !string.IsNullOrEmpty(error) &&
                        entry.Text.Contains(error, StringComparison.Ordinal)))))
                    .Select(entry => entry.Type + ": " + entry.Text).ToArray();
                Assert.That(unexpected, Is.Empty, "Only this case's controlled media failure is expected; unrelated errors fail.");
            }
        }

        private sealed class VideoLifecyclePlayerEvents : IDisposable
        {
            private readonly bool _sendFrames;
            internal readonly VideoPlayer Player;
            internal readonly List<string> Errors = new();
            internal int Prepared;
            internal int Frames;
            internal bool HadTexture;

            internal VideoLifecyclePlayerEvents(VideoPlayer player)
            {
                Assert.That(player, Is.Not.Null);
                Player = player;
                Assert.That(player.audioOutputMode, Is.EqualTo(VideoAudioOutputMode.None));
                _sendFrames = player.sendFrameReadyEvents;
                player.sendFrameReadyEvents = true;
                player.prepareCompleted += OnPrepared;
                player.frameReady += OnFrame;
                player.errorReceived += OnError;
            }

            private void OnPrepared(VideoPlayer player) => Prepared++;

            private void OnFrame(VideoPlayer player, long frame)
            {
                Frames++;
                HadTexture |= player != null && player.texture != null && player.texture.width > 0 && player.texture.height > 0;
            }

            private void OnError(VideoPlayer player, string message) => Errors.Add(message);

            public void Dispose()
            {
                if (Player == null)
                    return;
                Player.prepareCompleted -= OnPrepared;
                Player.frameReady -= OnFrame;
                Player.errorReceived -= OnError;
                Player.sendFrameReadyEvents = _sendFrames;
            }
        }

        private sealed class VideoLifecycleHostScope : IDisposable
        {
            internal readonly VideoManager Manager = Get<VideoManager>();
            internal readonly string InstalledPath;
            internal readonly string InstalledName;
            private readonly Func<string, string> _resolver;
            private readonly float _timeout;
            private readonly Dictionary<string, (bool Present, int Value)> _progress = new();

            internal VideoLifecycleHostScope()
            {
#if PAL3
                InstalledName = "pal3op";
#elif PAL3A
                InstalledName = "pal3a";
#endif
                InstalledPath = Get<GameResourceProvider>().GetVideoFilePath(InstalledName);
                Assert.That(Path.GetExtension(InstalledPath), Is.EqualTo(".webm").IgnoreCase);
                Assert.That(new FileInfo(InstalledPath).Length, Is.GreaterThan(1024));
                _resolver = Manager.VideoPathResolver;
                _timeout = Manager.PreparationTimeoutSeconds;
                var progress = Get<GameSettings>().Progress;
                foreach (string name in new[] { InstalledName, "QA_VIDEO_FIRST", "QA_VIDEO_SECOND", "QA_VIDEO_BAD", "QA_VIDEO_WAIT" })
                {
                    string key = (string)Field(progress, "_prefix") + (string)Call(progress, "MovieKey", name);
                    if (_progress.ContainsKey(key))
                        continue;
                    _progress.Add(key, (PlayerPrefs.HasKey(key), PlayerPrefs.GetInt(key)));
                    PlayerPrefs.DeleteKey(key);
                }
                Manager.VideoPathResolver = _ => InstalledPath;
            }

            internal VideoPlayer Current => (VideoPlayer)Field(Manager, "_videoPlayer");
            internal Canvas Canvas => (Canvas)Field(Manager, "_videoPlayerUI");

            public void Dispose()
            {
                // A normal Reset is the cleanup path being tested, never private StopVideoInternal.
                try
                {
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                }
                finally
                {
                    Manager.VideoPathResolver = _resolver;
                    Manager.PreparationTimeoutSeconds = _timeout;
                    foreach (var pair in _progress)
                    {
                        if (pair.Value.Present)
                            PlayerPrefs.SetInt(pair.Key, pair.Value.Value);
                        else
                            PlayerPrefs.DeleteKey(pair.Key);
                    }
                    PlayerPrefs.Save();
                }
            }
        }

        private sealed class VideoLifecycleScript : IDisposable,
            ICommandExecutor<ScriptRunnerAddWaiterRequest>, ICommandExecutor<ScriptVarSetValueCommand>,
            ICommandExecutor<ScriptFinishedRunningNotification>
        {
            private const uint Id = 60013;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            private readonly SceFile _file;
            internal readonly PalScriptRunner Runner;
            internal IScriptRunnerWaiter Waiter;
            internal bool Marker;
            internal int Finished;

            internal VideoLifecycleScript(string movie)
            {
                _file = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_file, Is.Not.Null);
                Assert.That(_file.ScriptBlocks.ContainsKey(Id), Is.False);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                byte[] name = Encoding.ASCII.GetBytes(movie);
                writer.Write((ushort)115);
                writer.Write((ushort)0);
                writer.Write((ushort)name.Length);
                writer.Write(name);
                writer.Write((ushort)13);
                writer.Write((ushort)1);
                writer.Write(915);
                writer.Write((ushort)0);
                _file.ScriptBlocks.Add(Id, new SceScriptBlock
                {
                    Id = Id,
                    Description = "Controlled video 115 then local marker through real script runner",
                    ScriptData = stream.ToArray(),
                    UserVariables = new[] { new SceUserVarInfo { Type = 1, InitData = new byte[4] } },
                });
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
                Pal3.Instance.Execute(new GameStateChangeRequest(GameState.Cutscene));
                bool started = _scripts.TryAddScript(Id, false, out PalScriptRunner runner);
                if (!started)
                {
                    CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                    _file.ScriptBlocks.Remove(Id);
                }
                Assert.That(started, Is.True);
                Runner = runner;
            }

            private bool IsExecuting() => ReferenceEquals(Field(_scripts, "_executingScript"), Runner);

            public void Execute(ScriptRunnerAddWaiterRequest command)
            {
                if (IsExecuting())
                    Waiter = command.Waiter;
            }

            public void Execute(ScriptVarSetValueCommand command)
            {
                if (IsExecuting() && command.Variable == 0 && command.Value == 915)
                    Marker = true;
            }

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (command.Matches(Runner))
                    Finished++;
            }

            public void Dispose()
            {
                try
                {
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                }
                finally
                {
                    CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                    _file.ScriptBlocks.Remove(Id);
                }
            }
        }

        // Actual HTTP media transport, not a fake VideoPlayer/Prepare backend.
        // Range requests are supported; every response waits for explicit release.
        private sealed class VideoLifecycleServer : IDisposable
        {
            private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
            private readonly string _file;
            private readonly Thread _accept;
            private readonly List<TcpClient> _clients = new();
            private readonly List<Task> _workers = new();
            private readonly List<Exception> _faults = new();
            private readonly ManualResetEventSlim _release = new(false);
            private volatile bool _disposed;
            internal readonly ManualResetEventSlim Received = new(false);
            internal readonly string Url;

            internal VideoLifecycleServer(string file)
            {
                _file = file;
                _listener.Start();
                Url = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port + "/qa-video-delayed.webm";
                _accept = new Thread(Accept) { IsBackground = true };
                _accept.Start();
            }

            internal void Release() => _release.Set();

            private void Accept()
            {
                try
                {
                    while (!_disposed)
                    {
                        TcpClient client = _listener.AcceptTcpClient();
                        lock (_clients)
                        {
                            if (_disposed)
                            {
                                client.Dispose();
                                break;
                            }
                            _clients.Add(client);
                            _workers.Add(Task.Run(() => Serve(client)));
                        }
                    }
                }
                catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
                {
                    if (!_disposed)
                        lock (_faults)
                            _faults.Add(exception);
                }
            }

            private void Serve(TcpClient client)
            {
                try
                {
                    using (client)
                    using (NetworkStream output = client.GetStream())
                    using (var reader = new StreamReader(output, Encoding.ASCII, false, 1024, leaveOpen: true))
                    {
                        output.ReadTimeout = 5000;
                        output.WriteTimeout = 5000;
                        string request = reader.ReadLine();
                        if (string.IsNullOrEmpty(request))
                            return;
                        string range = null;
                        for (int count = 0; count < 64; count++)
                        {
                            string header = reader.ReadLine();
                            if (string.IsNullOrEmpty(header))
                                break;
                            if (header.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase))
                                range = header.Substring("Range: bytes=".Length);
                        }
                        Received.Set();
                        while (!_release.Wait(50))
                            if (_disposed)
                                return;
                        if (_disposed)
                            return;
                        using var media = File.OpenRead(_file);
                        long start = 0;
                        long end = media.Length - 1;
                        if (range != null)
                        {
                            string[] bounds = range.Split('-');
                            if (string.IsNullOrEmpty(bounds[0]))
                            {
                                long suffix = long.Parse(bounds[1]);
                                start = Math.Max(0, media.Length - suffix);
                            }
                            else
                            {
                                start = long.Parse(bounds[0]);
                                if (bounds.Length > 1 && !string.IsNullOrEmpty(bounds[1]))
                                    end = Math.Min(end, long.Parse(bounds[1]));
                            }
                        }
                        if (start < 0 || start > end || end >= media.Length)
                            throw new InvalidDataException("Unexpected media range: " + range);
                        string status = range == null ? "200 OK" : "206 Partial Content";
                        string headers = "HTTP/1.1 " + status + "\r\nContent-Type: video/webm\r\nAccept-Ranges: bytes\r\n" +
                            "Content-Length: " + (end - start + 1) + "\r\n" +
                            (range == null ? "" : "Content-Range: bytes " + start + "-" + end + "/" + media.Length + "\r\n") +
                            "Connection: close\r\n\r\n";
                        byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
                        output.Write(headerBytes, 0, headerBytes.Length);
                        if (request.StartsWith("HEAD ", StringComparison.Ordinal))
                            return;
                        media.Position = start;
                        byte[] buffer = new byte[16384];
                        long remaining = end - start + 1;
                        while (remaining > 0 && !_disposed)
                        {
                            int count = media.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                            if (count == 0)
                                throw new EndOfStreamException();
                            output.Write(buffer, 0, count);
                            remaining -= count;
                        }
                    }
                }
                // Stop/dispose may close a real request while a media response is in flight.
                catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
                {
                }
                catch (Exception exception)
                {
                    lock (_faults)
                        _faults.Add(exception);
                }
            }

            public void Dispose()
            {
                _disposed = true;
                _release.Set();
                _listener.Stop();
                lock (_clients)
                    foreach (TcpClient client in _clients)
                        client.Dispose();
                Assert.That(_accept.Join(1000), Is.True, "Release the local HTTP listener.");
                Task[] workers;
                lock (_clients)
                    workers = _workers.ToArray();
                Assert.That(Task.WaitAll(workers, 2000), Is.True, "Release all controlled media requests.");
                lock (_faults)
                    Assert.That(_faults, Is.Empty, "Local media fixture must not conceal transport/parser errors.");
                Received.Dispose();
                _release.Dispose();
            }
        }

        private sealed class VideoLifecycleDispatchFault : IDisposable,
            ICommandExecutor<GameStateChangedNotification>, ICommandExecutor<ScriptRunnerAddWaiterRequest>
        {
            private readonly string _phase;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            internal PalScriptRunner Runner;
            internal IScriptRunnerWaiter CapturedWaiter;
            internal int Throws;

            internal VideoLifecycleDispatchFault(string phase)
            {
                _phase = phase;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            private bool ShouldThrow(string phase) => Throws == 0 && _phase == phase && Runner != null &&
                ReferenceEquals(Field(_scripts, "_executingScript"), Runner);

            public void Execute(GameStateChangedNotification command)
            {
                if (command.NewState == GameState.VideoPlaying && ShouldThrow("admission"))
                    ThrowOnce();
            }

            public void Execute(ScriptRunnerAddWaiterRequest command)
            {
                if (!ShouldThrow("waiter"))
                    return;
                CapturedWaiter = command.Waiter;
                ThrowOnce();
            }

            private void ThrowOnce()
            {
                Throws++;
                // Remain registered during dispatch; removing a subscriber here would mutate enumeration.
                throw new InvalidOperationException("Controlled video lifecycle " + _phase + " subscriber failure");
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class VideoLifecycleNaturalEnd : IDisposable,
            ICommandExecutor<ScriptFinishedRunningNotification>
        {
            private readonly VideoPlayer _player;
            private readonly PalScriptRunner _caller;
            internal int Loops;
            internal int Seeks;
            internal int Finishes;
            internal bool? Canceled;

            internal VideoLifecycleNaturalEnd(VideoPlayer player, PalScriptRunner caller)
            {
                _player = player;
                _caller = caller;
                player.loopPointReached += OnLoop;
                player.seekCompleted += OnSeek;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            // The product callback can destroy this same player earlier in the invocation list.
            // Observe real native events without reading properties from the retiring source.
            private void OnLoop(VideoPlayer player) => Loops++;

            private void OnSeek(VideoPlayer player) => Seeks++;

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (!command.Matches(_caller))
                    return;
                Finishes++;
                Canceled = command.IsCanceled;
            }

            public void Dispose()
            {
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                if (_player == null)
                    return;
                _player.loopPointReached -= OnLoop;
                _player.seekCompleted -= OnSeek;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator VideoLifecycleRealWebmReleasesItsScriptWaiterAndKeepsViewingUnlock()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var scope = new VideoLifecycleHostScope();
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.False);
            using var script = new VideoLifecycleScript(scope.InstalledName);
            yield return Wait(() => script.Waiter != null, "real command 115 installs its actual runner waiter");
            Assert.That(script.Marker, Is.False);
            Assert.That(script.Runner.IsWaitingFor(script.Waiter), Is.True);
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.True,
                "Viewing is published at command entry, before media completion.");
            using var events = new VideoLifecyclePlayerEvents(scope.Current);
            yield return Wait(() => events.Frames > 0 && events.HadTexture && events.Player.isPlaying,
                "the installed WebM actually decodes a frame; isPrepared alone is insufficient");
            Assert.That(events.Player.isPrepared, Is.True);
            Debug.Log($"Video lifecycle actual decode: movie={scope.InstalledName}, player={events.Player.GetEntityId()}, " +
                $"preparedCallbacks={events.Prepared}, frames={events.Frames}, texture={events.HadTexture}, audio={events.Player.audioOutputMode}.");
            Assert.That(events.Errors, Is.Empty);
            Assert.That(scope.Canvas.enabled, Is.True);
            yield return NaturalOpeningKey(Key.Escape);
            yield return Wait(() => script.Marker && script.Finished == 1 && script.Runner.IsCompleted,
                "normal Skip releases the video waiter and the actual script executes its following command");
            Assert.That(script.Waiter.ShouldWait(), Is.False);
            Assert.That(scope.Canvas.enabled, Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator VideoLifecyclePreparingSkipCannotReviveOverTheSecondPlayback()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var scope = new VideoLifecycleHostScope();
            using var server = new VideoLifecycleServer(scope.InstalledPath);
            errors.ExpectUrl(server.Url);
            scope.Manager.VideoPathResolver = name => name == "QA_VIDEO_FIRST" ? server.Url : scope.InstalledPath;
            Pal3.Instance.Execute(new PlayVideoCommand("QA_VIDEO_FIRST"));
            VideoPlayer first = scope.Current;
            var firstId = first.GetEntityId();
            yield return Wait(() => server.Received.IsSet, "the real decoder requests the deliberately delayed media");
            Assert.That(first.isPrepared, Is.False);
            Assert.That(first.isPlaying, Is.False);
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked("QA_VIDEO_FIRST"), Is.True);
            yield return NaturalOpeningKey(Key.Escape);
            Assert.That(scope.Canvas.enabled, Is.False);
            Assert.That(first == null, Is.True, "The skipped preparation's native player is actually destroyed.");
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Pal3.Instance.Execute(new PlayVideoCommand("QA_VIDEO_SECOND"));
            using var second = new VideoLifecyclePlayerEvents(scope.Current);
            Assert.That(second.Player.GetEntityId(), Is.Not.EqualTo(firstId));
            server.Release();
            yield return Wait(() => second.Frames > 0 && second.HadTexture && second.Player.isPlaying,
                "a second native player decodes the real WebM after the preparing first owner was skipped");
            Assert.That(scope.Current, Is.SameAs(second.Player));
            Assert.That(second.Player.url, Is.EqualTo(scope.InstalledPath));
            Debug.Log($"Video lifecycle replacement native IDs: first={firstId}, second={second.Player.GetEntityId()}, " +
                $"secondFrames={second.Frames}, preparedCallbacks={second.Prepared}.");
            Assert.That(second.Errors, Is.Empty);
            yield return NaturalOpeningKey(Key.Escape);
            yield return VideoLifecycleObserveClosed(scope);
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked("QA_VIDEO_SECOND"), Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator VideoLifecycleActualMediaErrorTimeoutAndResetRetirePreparation()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var scope = new VideoLifecycleHostScope();
            string root = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
            if (string.IsNullOrEmpty(root))
                root = "/Users/0x7c13/Projects/Pal3.Remake/workspace/Implementation/CompletionGoal-20261126/Completion/GhostMechanics/VideoLifecycle-v1/artifacts";
            string directory = Path.Combine(root, "video-lifecycle-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string invalid = Path.Combine(directory, "qa-video-invalid.webm");
            File.WriteAllText(invalid, "Controlled invalid WebM: deliberately absent EBML header.");
            try
            {
                using (var corrupt = new VideoLifecycleServer(invalid))
                {
                    errors.ExpectUrl(corrupt.Url);
                    scope.Manager.VideoPathResolver = _ => corrupt.Url;
                    Pal3.Instance.Execute(new PlayVideoCommand("QA_VIDEO_BAD"));
                    using var failed = new VideoLifecyclePlayerEvents(scope.Current);
                    var failureWaiter = (IScriptRunnerWaiter)Field(scope.Manager, "_videoPlayingWaiter");
                    errors.ExpectPlayer(failed);
                    yield return Wait(() => corrupt.Received.IsSet, "the real decoder requests the controlled invalid WebM");
                    Assert.That(failed.Player.isPrepared, Is.False);
                    corrupt.Release();
                    yield return Wait(() => failed.Errors.Count > 0, "actual VideoPlayer.errorReceived from invalid media bytes");
                    yield return Wait(() => Get<GameStateManager>().GetCurrentState() != GameState.VideoPlaying,
                        "real preparation error automatically releases video state");
                    Assert.That(failed.Frames, Is.Zero);
                    Assert.That(failureWaiter.ShouldWait(), Is.False);
                    Assert.That(scope.Canvas.enabled, Is.False);
                    Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked("QA_VIDEO_BAD"), Is.True);
                }
                using (var timed = new VideoLifecycleServer(scope.InstalledPath))
                {
                    errors.ExpectUrl(timed.Url);
                    scope.Manager.VideoPathResolver = _ => timed.Url;
                    scope.Manager.PreparationTimeoutSeconds = 2f;
                    float began = Time.realtimeSinceStartup;
                    Pal3.Instance.Execute(new PlayVideoCommand("QA_VIDEO_WAIT"));
                    var timeoutWaiter = (IScriptRunnerWaiter)Field(scope.Manager, "_videoPlayingWaiter");
                    yield return Wait(() => timed.Received.IsSet || Get<GameStateManager>().GetCurrentState() != GameState.VideoPlaying,
                        "the timed preparation reaches the real loopback server");
                    Assert.That(timed.Received.IsSet, Is.True, "The timeout leg must exercise a real outstanding media request.");
                    yield return Wait(() => Get<GameStateManager>().GetCurrentState() != GameState.VideoPlaying,
                        "real unprepared URL retires at the configured preparation timeout");
                    Assert.That(Time.realtimeSinceStartup - began, Is.GreaterThanOrEqualTo(2f));
                    Assert.That(timeoutWaiter.ShouldWait(), Is.False);
                    Assert.That(scope.Canvas.enabled, Is.False);
                    timed.Release();
                    yield return VideoLifecycleObserveClosed(scope);
                }
                using (var reset = new VideoLifecycleServer(scope.InstalledPath))
                {
                    errors.ExpectUrl(reset.Url);
                    scope.Manager.VideoPathResolver = _ => reset.Url;
                    scope.Manager.PreparationTimeoutSeconds = 30f;
                    Pal3.Instance.Execute(new PlayVideoCommand("QA_VIDEO_WAIT"));
                    yield return Wait(() => reset.Received.IsSet, "Reset targets a real outstanding prepare request");
                    VideoPlayer resetPlayer = scope.Current;
                    Assert.That(resetPlayer.isPrepared, Is.False);
                    var resetWaiter = (IScriptRunnerWaiter)Field(scope.Manager, "_videoPlayingWaiter");
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                    Assert.That(resetWaiter.ShouldWait(), Is.False);
                    reset.Release();
                    yield return VideoLifecycleObserveClosed(scope);
                    Assert.That(resetPlayer == null, Is.True);
                    Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null);
                    Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked("QA_VIDEO_WAIT"), Is.True);
                }
                AssertQaAudioMuted();
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator VideoLifecycleDisposedComponentCannotResumeItsOutstandingNativePrepare()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var host = new VideoLifecycleHostScope();
            using var server = new VideoLifecycleServer(host.InstalledPath);
            errors.ExpectUrl(server.Url);
            var sourceRoot = new GameObject("Controlled video lifecycle template", typeof(RectTransform), typeof(VideoPlayer));
            var canvasRoot = new GameObject("Controlled video lifecycle canvas", typeof(RectTransform), typeof(Canvas));
            var template = sourceRoot.GetComponent<VideoPlayer>();
            template.playOnAwake = false;
            template.renderMode = VideoRenderMode.RenderTexture;
            template.audioOutputMode = VideoAudioOutputMode.None;
            var texture = new RenderTexture(16, 16, 0);
            template.targetTexture = texture;
            var canvas = canvasRoot.GetComponent<Canvas>();
            int entered = 0;
            var manager = new VideoManager(Get<GameResourceProvider>(), Get<GameStateManager>(), Get<PlayerInputActions>(),
                canvas, template, _ => entered++);
            try
            {
                manager.VideoPathResolver = _ => server.Url;
                // The second component is registered only for its real lifecycle. Dispatch directly to it,
                // never send a public 115 through both managers and claim a formal story test.
                manager.Execute(new PlayVideoCommand("QA_VIDEO_WAIT"));
                var waiter = (IScriptRunnerWaiter)Field(manager, "_videoPlayingWaiter");
                yield return Wait(() => server.Received.IsSet, "the independent real component has begun native preparation");
                VideoPlayer disposedPlayer = (VideoPlayer)Field(manager, "_videoPlayer");
                Assert.That(disposedPlayer.isPrepared, Is.False);
                Assert.That(waiter.ShouldWait(), Is.True);
                manager.Dispose();
                Assert.That(waiter.ShouldWait(), Is.False);
                Assert.That(canvas.enabled, Is.False);
                // Dispose is teardown, not a normal video exit. Install a replacement state explicitly;
                // the retired media owner must not later restore its saved Gameplay state over it.
                Pal3.Instance.Execute(new GameStateChangeRequest(GameState.UI));
                server.Release();
                manager.Execute(new PlayVideoCommand("QA_VIDEO_WAIT"));
                float until = Time.realtimeSinceStartup + 1;
                do
                {
                    yield return null;
                    Assert.That(canvas.enabled, Is.False);
                    Assert.That(template.isPlaying, Is.False);
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.UI));
                    Assert.That(entered, Is.EqualTo(1), "Disposed owner ignores new commands and late native work.");
                }
                while (Time.realtimeSinceStartup < until);
                Assert.That(disposedPlayer == null, Is.True, "Dispose releases the real native session object.");
                AssertQaAudioMuted();
            }
            finally
            {
                manager.Dispose();
                texture.Release();
                Object.Destroy(texture);
                Object.Destroy(sourceRoot);
                Object.Destroy(canvasRoot);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator VideoLifecycleAdmissionAndWaiterDispatchFailuresReleaseTheCapturedSession()
        {
            foreach (string phase in new[] { "admission", "waiter" })
            {
                yield return BootAndEnter();
                using var errors = new VideoLifecycleErrors();
                using var scope = new VideoLifecycleHostScope();
                int lookups = 0;
                scope.Manager.VideoPathResolver = _ =>
                {
                    lookups++;
                    return scope.InstalledPath;
                };
                using var fault = new VideoLifecycleDispatchFault(phase);
                using var script = new VideoLifecycleScript(scope.InstalledName);
                fault.Runner = script.Runner;
                yield return Wait(() => script.Marker && script.Finished == 1 && script.Runner.IsCompleted,
                    "the real 115 caller continues after its one-shot " + phase + " subscriber failure");
                Assert.That(fault.Throws, Is.EqualTo(1));
                Assert.That(Field(scope.Manager, "_playback"), Is.Null,
                    "A throwing state/waiter subscriber must not strand the captured video session.");
                Assert.That(scope.Canvas.enabled, Is.False);
                Assert.That(scope.Current.isPlaying, Is.False);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.False,
                    "Both dispatch failures precede the native onPlay viewing publication.");
                Assert.That(lookups, Is.Zero, "No media lookup occurs after a failed admission dispatch.");
                if (phase == "waiter")
                {
                    Assert.That(fault.CapturedWaiter, Is.Not.Null);
                    Assert.That(fault.CapturedWaiter.ShouldWait(), Is.False,
                        "Cancel the actual token even when subscriber ordering prevents another observer seeing it.");
                }
                if (script.Waiter != null)
                    Assert.That(script.Waiter.ShouldWait(), Is.False);

                // The original runner is finished. Reuse the formal manager through a normal command,
                // without adding another temporary script block or directly manipulating playback state.
                Pal3.Instance.Execute(new PlayVideoCommand(scope.InstalledName));
                Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.True);
                Assert.That(lookups, Is.EqualTo(1));
                using var recovered = new VideoLifecyclePlayerEvents(scope.Current);
                yield return Wait(() => recovered.Frames > 0 && recovered.HadTexture && recovered.Player.isPlaying,
                    "the same manager really decodes installed media after " + phase + " failure cleanup");
                Assert.That(recovered.Errors, Is.Empty);
                Assert.That(fault.Throws, Is.EqualTo(1));
                yield return NaturalOpeningKey(Key.Escape);
                yield return VideoLifecycleObserveClosed(scope);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                AssertQaAudioMuted();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator VideoLifecycleRealNativeLoopPointReleasesItsOwnScriptAndViewingState()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var scope = new VideoLifecycleHostScope();
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.False);
            using var script = new VideoLifecycleScript(scope.InstalledName);
            yield return Wait(() => script.Waiter != null, "real 115 installs the natural-end caller's waiter");
            VideoPlayer player = scope.Current;
            using var frames = new VideoLifecyclePlayerEvents(player);
            using var natural = new VideoLifecycleNaturalEnd(player, script.Runner);
            yield return Wait(() => frames.Frames > 0 && frames.HadTexture && player.isPlaying,
                "natural-end fixture must decode a real installed WebM frame before the controlled seek");
            Assert.That(player.isPrepared, Is.True);
            Assert.That(scope.Canvas.enabled, Is.True);
            Assert.That(script.Runner.IsWaitingFor(script.Waiter), Is.True);
            Assert.That(script.Marker, Is.False);
            Assert.That(natural.Loops, Is.Zero);
            Assert.That(natural.Finishes, Is.Zero);
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.True);
            double length = player.length;
            bool canSeek = player.canSetTime;
            Debug.Log($"Video lifecycle natural-end metadata: movie={scope.InstalledName}, player={player.GetEntityId()}, " +
                $"length={length:R}, canSetTime={canSeek}, decodedFrames={frames.Frames}.");
            Assert.That(double.IsNaN(length) || double.IsInfinity(length), Is.False);
            Assert.That(length, Is.GreaterThan(0));
            Assert.That(canSeek, Is.True,
                "This controlled-near-end vector requires real seek support; do not Skip or substitute a fake completion.");
            // This is controlled near-tail playback, not a claim to have watched the entire movie.
            // A prior keyframe may be used by the decoder, so native loopPointReached is the end oracle.
            player.time = Math.Max(0d, length - .3d);
            yield return Wait(() => natural.Loops > 0 && script.Marker && natural.Finishes > 0 && script.Runner.IsCompleted,
                "the real native loop-point callback releases its own waiter and normal script tail");
            Assert.That(natural.Loops, Is.EqualTo(1));
            Assert.That(natural.Finishes, Is.EqualTo(1));
            Assert.That(natural.Canceled, Is.False, "Natural end must finish the original caller normally.");
            Assert.That(script.Finished, Is.EqualTo(1));
            Assert.That(script.Waiter.ShouldWait(), Is.False);
            Assert.That(frames.Errors, Is.Empty);
            Assert.That(Field(scope.Manager, "_playback"), Is.Null);
            Assert.That(scope.Canvas.enabled, Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            yield return Wait(() => player == null, "natural completion destroys its independent native player");
            Assert.That(Get<GameSettings>().Progress.IsMovieUnlocked(scope.InstalledName), Is.True);
            yield return VideoLifecycleObserveClosed(scope);
            Assert.That(natural.Loops, Is.EqualTo(1));
            Assert.That(natural.Finishes, Is.EqualTo(1));
            Assert.That(script.Finished, Is.EqualTo(1));
            Debug.Log($"Video lifecycle actual natural-end receipt: loopPoints={natural.Loops}, seekCompleted={natural.Seeks}, " +
                $"callerFinished={natural.Finishes}, canceled={natural.Canceled}; no Escape or synthetic event.");
            AssertQaAudioMuted();
        }

        private static IEnumerator VideoLifecycleObserveClosed(VideoLifecycleHostScope scope)
        {
            float until = Time.realtimeSinceStartup + 1;
            int frames = 0;
            do
            {
                yield return null;
                frames++;
                Assert.That(scope.Canvas.enabled, Is.False);
                Assert.That(scope.Current.isPlaying, Is.False);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.Not.EqualTo(GameState.VideoPlaying));
            }
            while (frames < 3 || Time.realtimeSinceStartup < until);
        }
    }
}
