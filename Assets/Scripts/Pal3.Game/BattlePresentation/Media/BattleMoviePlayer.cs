// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Buffers;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Core.DataReader.Bink;
    using Core.DataReader.Cpk;
    using Game.Effect.Runtime;
    using ResourceBrowser;
    using UnityEngine;
    using UnityEngine.Rendering;
    using Object = UnityEngine.Object;

    // The battle clock drives the same incremental decoder used for story movies.
    public sealed class BattleMoviePlayer : IDisposable
    {
        private sealed class Preparation
        {
            public Func<Stream> Open;
            public string ArchivePath;
            public CpkArchive Archive;
            public double Duration;
            public string Error;
            public bool Missing;
            public bool RetryOnNextRequest;
        }

        private sealed class Movie : IEffectMovie
        {
            private readonly BattleMoviePlayer _owner;
            private readonly Task<Preparation> _preparation;
            private BinkMediaPlayer _decoder;
            private float[] _audioBlock;
            private int _pendingAudioSamples;
            private int _decodedAudioFrames;
            private bool _disposed, _audioPlaying, _audioPaused, _audioUnavailable;
            private AudioClip _audio;
            public Texture2D Texture;
            public double Elapsed;

            public Movie(BattleMoviePlayer owner, string name, Task<Preparation> preparation)
            {
                _owner = owner;
                Name = name;
                _preparation = preparation;
            }

            private void OpenDecoder(Func<Stream> open)
            {
                Stream stream = open();
                try
                {
                    _decoder = new BinkMediaPlayer(stream, AppendAudio);
                }
                catch
                {
                    stream.Dispose();
                    throw;
                }
            }

            private void CreatePlaybackResources()
            {
                BinkVideoInfo info = _decoder.Info;
                Texture = new Texture2D(info.Width, info.Height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
                if (!_decoder.HasAudio)
                    return;

                // Both editor preview and runtime transport need sample-accurate seeks.
                // Fill only this playback's short clip as packets arrive with the video.
                int rate = _decoder.OutputSampleRate;
                try
                {
                    _audio = AudioClip.Create(Name, checked((int)Math.Ceiling(Duration * rate)), 2, rate, false);
                    if (_audio == null)
                        throw new InvalidOperationException("Cannot create Bink audio clip.");
                    _audio.hideFlags = HideFlags.DontSave;
                    _audioBlock = ArrayPool<float>.Shared.Rent(32768);
                }
                catch (Exception error) when (IsAudioFailure(error))
                {
                    ReportUnavailableAudio(error);
                }
            }

            private double Duration => _decoder.Info.FrameCount * _decoder.FrameDurationSeconds;

            public bool Waiting => !_disposed && _decoder == null && !_preparation.IsCompleted;

            private static bool AtEnd(double time, double duration) => time + 1e-9 >= duration;

            public bool Finished => _disposed || _decoder != null && AtEnd(Elapsed, Duration);

            public bool HasFrame => _decoder?.CurrentFrameIndex > 0;

            public string Name
            {
                get;
            }

            public void Advance(double seconds)
            {
                if (_disposed || Waiting)
                    return;
                bool opening = _decoder == null;
                if (opening)
                {
                    Preparation result = CompletedPreparation(_preparation);
                    // A catch-up step can skip the whole movie. The header is enough
                    // to finish it without reopening the archive or allocating a decoder.
                    if (result.Open == null || AtEnd(seconds, result.Duration))
                    {
                        _owner.ReportFailure(Name, result);
                        Dispose();
                        return;
                    }
                    OpenDecoder(result.Open);
                }
                Elapsed = Math.Min(Duration, Elapsed + Math.Max(0, seconds));
                if (Finished)
                    return;

                if (opening)
                    CreatePlaybackResources();
                PresentFrame();
                // Start frame zero at sample zero. A larger first step seeks directly to its target.
                UpdateAudio(opening && _decoder.CurrentFrameIndex == 1 && _owner.AudioPlaybackEnabled);
            }

            private void PresentFrame()
            {
                BinkVideoInfo info = _decoder.Info;
                // The demuxer cursor points at the next packet. Avoid rounding exact tick boundaries down.
                int frame = Math.Min(info.FrameCount - 1, (int)Math.Floor(Elapsed * info.FpsNumerator / info.FpsDenominator + 1e-9));
                if (_decoder.CurrentFrameIndex > frame)
                    return;

                // Intermediate frames are references. Only upload the one visible at this tick.
                while (_decoder.CurrentFrameIndex <= frame)
                {
                    if (!_decoder.DecodeNextFrame())
                        throw new EndOfStreamException("Incomplete battle movie.");
                }
                FlushAudio();
                _decoder.Video.CopyRgba32(Texture.GetPixelData<byte>(0).AsSpan());
                Texture.Apply(false, false);
            }

            private void AppendAudio(ReadOnlySpan<float> samples)
            {
                // Coalesce small packets on catch-up steps without queuing them for an audio thread.
                while (!samples.IsEmpty && _audioBlock != null)
                {
                    int count = Math.Min(samples.Length, _audioBlock.Length - _pendingAudioSamples);
                    samples.Slice(0, count).CopyTo(_audioBlock.AsSpan(_pendingAudioSamples));
                    _pendingAudioSamples += count;
                    samples = samples.Slice(count);
                    if (_pendingAudioSamples == _audioBlock.Length)
                        FlushAudio();
                }
            }

            private void FlushAudio()
            {
                if (_pendingAudioSamples == 0)
                    return;

                int offset = _decodedAudioFrames;
                int frames = _pendingAudioSamples / 2;
                _pendingAudioSamples = 0;
                _decodedAudioFrames += frames;
                try
                {
                    // Headless runs can have zero-length clips.
                    if (offset >= _audio.samples || (Application.isBatchMode && _owner._audioTransport == null))
                        return;

                    // Bink's final packet may extend past the picture. SetData would wrap to sample zero.
                    int count = Math.Min(frames, _audio.samples - offset);
                    if (!_audio.SetData(_audioBlock.AsSpan(0, count * 2), offset))
                        throw new InvalidOperationException("Cannot write Bink audio samples.");
                }
                catch (Exception error) when (IsAudioFailure(error))
                {
                    ReportUnavailableAudio(error);
                }
            }

            public void UpdateAudio(bool startAtZero = false)
            {
                if (_audio == null || _audioUnavailable)
                    return;
                if (_owner.Muted || Finished)
                {
                    StopAudio();
                    return;
                }
                try
                {
                    UpdateTransport(startAtZero ? 0 : Elapsed);
                }
                catch (Exception error) when (IsAudioFailure(error))
                {
                    ReportUnavailableAudio(error);
                }
            }

            private void UpdateTransport(double time)
            {
                if (_owner._audioTransport != null)
                {
                    // A backend can acquire a voice before reporting a failure.
                    _audioPlaying = _owner.AudioPlaybackEnabled;
                    _audioPaused = !_audioPlaying;
                    _owner._audioTransport.SynchronizeMovie(this, _audio, time, _audioPlaying);
                    return;
                }
                if (!_owner.AudioPlaybackEnabled)
                {
                    if (_audioPlaying && !_audioPaused)
                    {
                        BattleAudioPreviewDevice.Pause(this);
                        _audioPaused = true;
                    }
                    return;
                }
                int sample = Math.Max(0, Math.Min(_audio.samples - 1, (int)(time * _audio.frequency)));
                if (!_audioPlaying || !BattleAudioPreviewDevice.Owns(this))
                    _audioPlaying = BattleAudioPreviewDevice.Play(this, _audio, sample, exclusive: true);
                else if (_audioPaused)
                    BattleAudioPreviewDevice.Resume(this, _audio, sample);
                else
                {
                    int actual = BattleAudioPreviewDevice.Position(this);
                    if (actual >= 0 && Math.Abs(actual - sample) > _audio.frequency / 10)
                        BattleAudioPreviewDevice.Seek(this, _audio, sample);
                }
                _audioPaused = false;
            }

            private void StopAudio()
            {
                if (!_audioPlaying && !_audioPaused)
                    return;
                _audioPlaying = false;
                _audioPaused = false;
                try
                {
                    if (_owner._audioTransport != null)
                        _owner._audioTransport.StopMovie(this);
                    else
                        BattleAudioPreviewDevice.Stop(this);
                }
                catch (Exception error) when (IsAudioFailure(error))
                {
                    ReportUnavailableAudio(error);
                }
            }

            private static bool IsAudioFailure(Exception error) =>
                BattleAudioPreviewDevice.IsUnavailable(error) || error is UnityException or InvalidOperationException or ArgumentException;

            private void ReportUnavailableAudio(Exception error)
            {
                if (_audioUnavailable)
                    return;
                _audioUnavailable = true;
                StopAudio();
                ReleaseAudio();
                _owner.Diagnostics.Add($"战斗影片 {Name} 继续静音播放：{error.GetBaseException().Message}");
            }

            public void Dispose()
            {
                if (_disposed)
                    return;
                _disposed = true;
                StopAudio();
                ReleaseAudio();
                _decoder?.Dispose();
                _decoder = null;
                if (Texture != null)
                {
                    if (_owner._frameMaterial != null && _owner._frameMaterial.mainTexture == Texture)
                    {
                        _owner._frameMaterial.mainTexture = null;
                        if (_owner._overlay != null)
                            _owner._overlay.enabled = false;
                    }
                    Object.DestroyImmediate(Texture);
                }
            }

            private void ReleaseAudio()
            {
                if (_audioBlock != null)
                {
                    ArrayPool<float>.Shared.Return(_audioBlock);
                    _audioBlock = null;
                    _pendingAudioSamples = 0;
                }
                if (_audio != null)
                {
                    Object.DestroyImmediate(_audio);
                    _audio = null;
                }
            }
        }

        private readonly string _dataRoot;
        private readonly int _codepage;
        private readonly CancellationTokenSource _shutdown = new();
        private readonly IBattleMovieAudioTransport _audioTransport;
        private readonly string _workspace;
        private readonly ResourceModelPreview _preview;
        private readonly Dictionary<string, Task<Preparation>> _prepared = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, CpkArchive> _archives = new(1, 2);
        private readonly Dictionary<string, (string Error, int PreloadIndex)> _reportedFailures = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _firstPlayBlocked = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _deferFirstFailure = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Movie> _movies = new();
        private readonly Vector3[] _screenVertices = new Vector3[8];
        private Material _frameMaterial;
        private Material _backdrop;
        private Mesh _screen;
        private MeshRenderer _overlay;
        private Vector2 _frameScale;
        private bool _muted, _audioPlaybackEnabled = true, _disposed;
        private bool _hasPendingPreloads;

        public bool Muted
        {
            get => _muted;
            set
            {
                _muted = value;
                foreach (Movie movie in _movies)
                    movie.UpdateAudio();
            }
        }

        public bool AudioPlaybackEnabled
        {
            get => _audioPlaybackEnabled;
            set
            {
                _audioPlaybackEnabled = value;
                foreach (Movie movie in _movies)
                    movie.UpdateAudio();
            }
        }

        public readonly List<string> MissingMovies = new();
        public readonly List<string> Diagnostics = new();

        public bool HasDecodedFrame => _movies.Exists(movie => !movie.Finished && movie.HasFrame);

        public Texture CurrentTexture => _movies.FindLast(movie => !movie.Finished)?.Texture;

        public bool BlocksBattleTime => _movies.Exists(movie => !movie.Finished);

        public bool IsPreparingPlayback => _movies.Exists(movie => movie.Waiting);

        public BattleMoviePlayer(BattleData data, ResourceModelPreview preview, IBattleMovieAudioTransport audio = null)
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data));
            _dataRoot = data.Resources.FileSystem.GetRootPath();
            _codepage = data.Resources.Codepage;
            _audioTransport = audio;
            _preview = preview ?? throw new ArgumentNullException(nameof(preview));
            string current = _dataRoot;
            while (current != null && !Directory.Exists(Path.Combine(current, "workspace")))
                current = Directory.GetParent(current)?.FullName;
            _workspace = current == null ? null : Path.Combine(current, "workspace");
        }

        public void Preload(string original)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(BattleMoviePlayer));
            if (_prepared.TryGetValue(original, out var task) &&
                (!task.IsCompletedSuccessfully || !task.Result.RetryOnNextRequest))
                return;
            string configured = Environment.GetEnvironmentVariable("PAL3_BATTLE_MOVIE_ROOT");
            CancellationToken cancellation = _shutdown.Token;
            _firstPlayBlocked.Remove(original);
            _prepared[original] = Task.Run(() => Prepare(original, configured, cancellation), cancellation);
            _hasPendingPreloads = true;
        }

        internal void ReusePreparedMovies(BattleMoviePlayer previous)
        {
            foreach (var (name, task) in previous._prepared)
            {
                if (!task.IsCompletedSuccessfully)
                    continue;

                Preparation source = task.Result;
                if (source.Open == null)
                {
                    // Replay cannot wait for a new archive search. Preserve the first modal
                    // boundary only for a permanent failure actually encountered in Play.
                    if (source.RetryOnNextRequest || !previous._firstPlayBlocked.TryGetValue(name, out bool blocked))
                        continue;
                    if (_prepared.TryAdd(name, task) && blocked)
                        _deferFirstFailure.Add(name);
                    continue;
                }

                // Keep only the indexes backing successful lookups.
                if (_prepared.TryAdd(name, task) && source.Archive != null)
                    _archives.TryAdd(source.ArchivePath, source.Archive);
            }
        }

        public IEffectMovie Play(string original)
        {
            Preload(original);
            Task<Preparation> preparation = _prepared[original];
            var movie = new Movie(this, original, preparation);
            bool failed = preparation.IsCompleted && (!preparation.IsCompletedSuccessfully || preparation.Result.Open == null);
            bool blocked = !failed || _deferFirstFailure.Remove(original);
            _firstPlayBlocked.TryAdd(original, blocked);
            if (!blocked)
            {
                ReportFailure(original, CompletedPreparation(preparation));
                movie.Dispose();
                return movie;
            }
            _movies.Add(movie);
            return movie;
        }

        private static bool IsMediaFailure(Exception error) =>
            error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException or UnityException;

        private Preparation Prepare(string original, string configured, CancellationToken cancellation)
        {
            try
            {
                Preparation source = FindSource(original, configured, cancellation);
                if (source == null)
                    return new Preparation { Missing = true, Error = "未找到影片文件。" };

                // A replay opens its own cursor. Preloading never retains a stream or decoded frames.
                cancellation.ThrowIfCancellationRequested();
                using Stream stream = source.Open();
                using var header = new BinkDemuxer(stream, leaveOpen: true);
                source.Duration = header.Info.FrameCount * header.Info.FrameDurationSeconds;
                return source;
            }
            catch (Exception exception) when (IsMediaFailure(exception))
            {
                // A temporary read failure during preload must not poison every later cast.
                return new Preparation { Error = exception.Message, RetryOnNextRequest = exception is IOException };
            }
        }

        private static Preparation CompletedPreparation(Task<Preparation> task)
        {
            if (task.IsCompletedSuccessfully)
                return task.GetAwaiter().GetResult();
            if (task.IsCanceled)
                return new Preparation { Error = "影片准备已取消。" };
            return new Preparation { Error = task.Exception.GetBaseException().Message };
        }

        private void ReportFailure(string name, Preparation result, bool preload = false)
        {
            if (result.Error == null)
                return;

            // Advance can observe the failed preload before Play requests the
            // same movie. Promote that entry once without duplicating it.
            if (_reportedFailures.TryGetValue(name, out var previous) && previous.Error == result.Error)
            {
                if (!preload && previous.PreloadIndex >= 0)
                {
                    Diagnostics[previous.PreloadIndex] = $"已跳过战斗影片 {name}：{result.Error}";
                    _reportedFailures[name] = (result.Error, -1);
                }
                return;
            }

            _reportedFailures[name] = (result.Error, preload ? Diagnostics.Count : -1);
            if (result.Missing)
                MissingMovies.Add(name);
            Diagnostics.Add(preload
                ? $"战斗影片 {name} 预读失败：{result.Error}"
                : $"已跳过战斗影片 {name}：{result.Error}");
        }

        private Preparation FindSource(string original, string configured, CancellationToken cancellation)
        {
            var roots = new List<string> { _dataRoot };
            if (!string.IsNullOrEmpty(configured))
                roots.Add(configured);
            if (_workspace != null)
                roots.Add(Path.Combine(Directory.GetParent(_workspace).FullName, BattleData.Variant + " Installation"));
            foreach (string root in roots.Distinct())
            {
                cancellation.ThrowIfCancellationRequested();
                string loose = Path.Combine(root, original.Replace('\\', Path.DirectorySeparatorChar));
                if (File.Exists(loose))
                    return new Preparation { Open = () => File.OpenRead(loose) };
                string movieDirectory = Path.Combine(root, "movie");
                if (!Directory.Exists(movieDirectory))
                    continue;
                foreach (string name in new[] { "movie.cpk", "movie_end.cpk" })
                {
                    cancellation.ThrowIfCancellationRequested();
                    string[] archives = Directory.EnumerateFiles(movieDirectory)
                        .Where(file => Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                    if (archives.Length == 0)
                        continue;
                    if (archives.Length > 1)
                        throw new InvalidDataException($"Multiple archives match {name} in {movieDirectory}.");
                    CpkArchive archive = GetArchive(archives[0], cancellation);
                    if (archive.FileExists(original, out uint entry))
                        return new Preparation
                        {
                            Open = () => archive.OpenRead(entry),
                            ArchivePath = archives[0],
                            Archive = archive
                        };
                }
            }
            return null;
        }

        private CpkArchive GetArchive(string path, CancellationToken cancellation)
        {
            // Concurrent preloads share only the index. Every playback opens its own stream.
            lock (_archives)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!_archives.TryGetValue(path, out CpkArchive archive))
                {
                    var hash = new Crc32Hash();
                    hash.Init();
                    archive = new CpkArchive(path, hash, _codepage);
                    archive.Init();
                    archive = _archives.GetOrAdd(path, archive);
                }
                return archive;
            }
        }

        public void Advance(double unscaledSeconds)
        {
            if (!double.IsFinite(unscaledSeconds))
                throw new ArgumentOutOfRangeException(nameof(unscaledSeconds));

            if (_hasPendingPreloads)
            {
                _hasPendingPreloads = false;
                foreach (var (name, preparation) in _prepared)
                {
                    if (!preparation.IsCompleted)
                        _hasPendingPreloads = true;
                    else
                        ReportFailure(name, CompletedPreparation(preparation), preload: true);
                }
            }

            double elapsed = unscaledSeconds == (double)(float)Battle.BattleSession.StepSeconds ? Battle.BattleSession.StepSeconds : unscaledSeconds;
            try
            {
                foreach (Movie movie in _movies)
                {
                    try
                    {
                        movie.Advance(elapsed);
                    }
                    catch (Exception exception)
                    {
                        movie.Dispose();
                        if (!IsMediaFailure(exception))
                            throw;
                        // Only this stream failed. A later cast can reopen the prepared source.
                        ReportFailure(movie.Name, new Preparation { Error = exception.Message });
                    }
                }
            }
            finally
            {
                for (int index = _movies.Count - 1; index >= 0; index--)
                    if (_movies[index].Finished)
                    {
                        _movies[index].Dispose();
                        _movies.RemoveAt(index);
                    }
            }
        }

        public bool Skip()
        {
            Movie movie = _movies.FindLast(item => !item.Finished);
            if (movie == null)
                return false;
            movie.Dispose();
            _movies.Remove(movie);
            return true;
        }

        public void Render(Camera camera)
        {
            Movie movie = _movies.FindLast(item => !item.Finished);
            if (movie?.Texture == null)
            {
                if (_overlay != null)
                    _overlay.enabled = false;
                return;
            }
            if (_overlay == null)
                CreateOverlay(camera);

            _overlay.enabled = true;
            _frameMaterial.mainTexture = movie.Texture;
            float distance = camera.nearClipPlane + 0.001f;
            float height = camera.orthographic ? camera.orthographicSize : distance * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            _overlay.transform.localPosition = new Vector3(0, 0, distance);
            _overlay.transform.localScale = new Vector3(height * camera.aspect, height, 1);

            float aspect = movie.Texture.width / (float)movie.Texture.height;
            var scale = new Vector2(Mathf.Min(1, aspect / camera.aspect), Mathf.Min(1, camera.aspect / aspect));
            if (!_frameScale.Equals(scale))
            {
                _frameScale = scale;
                SetQuad(4, scale.x, scale.y);
                _screen.vertices = _screenVertices;
            }
        }

        private void CreateOverlay(Camera camera)
        {
            _frameMaterial = new Material(Shader.Find("Pal3/Effect")) { hideFlags = HideFlags.DontSave, renderQueue = 5000 };
            _frameMaterial.SetInt("_SrcBlend", (int)BlendMode.One);
            _frameMaterial.SetInt("_DstBlend", (int)BlendMode.Zero);
            _frameMaterial.SetInt("_ZTest", (int)CompareFunction.Always);
            _frameMaterial.SetInt("_Cull", (int)CullMode.Off);
            _backdrop = new Material(_frameMaterial)
            {
                hideFlags = HideFlags.DontSave,
                renderQueue = 4999,
                mainTexture = Texture2D.blackTexture
            };

            SetQuad(0, 1, 1);
            _screen = new Mesh { hideFlags = HideFlags.DontSave, vertices = _screenVertices };
            var uv = new[] { new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 0) };
            _screen.uv = uv.Concat(uv).ToArray();
            _screen.colors = Enumerable.Repeat(Color.white, _screenVertices.Length).ToArray();
            _screen.subMeshCount = 2;
            _screen.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            _screen.SetTriangles(new[] { 4, 5, 6, 4, 6, 7 }, 1);

            GameObject surface = _preview.CreateObject("Battle movie overlay");
            // Parent to the preview camera so the overlay follows its pose and stays out of stage framing.
            surface.transform.SetParent(camera.transform, false);
            surface.layer = _preview.Root.layer;
            surface.AddComponent<MeshFilter>().sharedMesh = _screen;
            _overlay = surface.AddComponent<MeshRenderer>();
            // URP compares renderer sorting order before material queue.
            _overlay.sortingOrder = short.MaxValue;
            _overlay.shadowCastingMode = ShadowCastingMode.Off;
            _overlay.receiveShadows = false;
            _overlay.sharedMaterials = new[] { _backdrop, _frameMaterial };
        }

        private void SetQuad(int offset, float halfWidth, float halfHeight)
        {
            _screenVertices[offset] = new Vector3(-halfWidth, -halfHeight, 0);
            _screenVertices[offset + 1] = new Vector3(halfWidth, -halfHeight, 0);
            _screenVertices[offset + 2] = new Vector3(halfWidth, halfHeight, 0);
            _screenVertices[offset + 3] = new Vector3(-halfWidth, halfHeight, 0);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _shutdown.Cancel();
            // A pending archive lookup may finish after the preview closes.
            _ = Task.WhenAll(_prepared.Values).ContinueWith(done =>
            {
                _ = done.Exception;
                _archives.Clear();
                _shutdown.Dispose();
            }, TaskScheduler.Default);
            foreach (Movie movie in _movies)
                movie.Dispose();
            _movies.Clear();
            _prepared.Clear();
            if (_overlay != null)
                Object.DestroyImmediate(_overlay.gameObject);
            if (_frameMaterial != null)
                Object.DestroyImmediate(_frameMaterial);
            if (_backdrop != null)
                Object.DestroyImmediate(_backdrop);
            if (_screen != null)
                Object.DestroyImmediate(_screen);
        }
    }
}
