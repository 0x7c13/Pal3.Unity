// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Game.Audio;
    using ResourceBrowser;
    using UnityEngine.SceneManagement;
    using UnityEngine;
    using Engine.DataLoader;
    using Object = UnityEngine.Object;

    // Hidden AudioSources in an owned preview scene work in EditMode. Every
    // body, movement, music and movie voice has its own pause/seek/stop handle;
    // no battle operation changes Unity's global preview transport or listener.
    public sealed class BattleAudioPreview : IDisposable, IBattleMovieAudioTransport
    {
        private sealed class Request
        {
            public string File;
            public double Start;
            public bool Loop;
            public float Gain = 1;
        }

        private sealed class Decode : IDisposable
        {
            public WaveClipLoader Wave;
            public StreamingMusic Music;

            public void Dispose()
            {
                Wave?.Dispose();
                Music?.Dispose();
            }
        }

        private sealed class Voice
        {
            public AudioSource Source;
            public Request Request;
            public double MovieTime;
            public bool MoviePlaying = true;
            public bool Started, Paused;
            public int? PendingSample;
        }

        private readonly Scene _scene;
        private readonly bool _ownsScene;
        private readonly GameObject _root;
        private readonly Dictionary<object, Voice> _voices = new();
        private const string MusicVoice = "music";
        private readonly ResourceCatalog _resources;
        private readonly Dictionary<string, string> _soundFiles = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _missingSounds = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AudioClip> _clips = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Decode> _pending = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<object, Request> _desired = new();
        private readonly List<object> _expiredVoices = new();

        private StreamingMusic _music;
        private double _time;
        private bool _disposed, _muted, _playbackEnabled = true;
        private float _musicGain = 1;
        private float _userMusicGain = 1;
        private float _sfxGain = 1;

        public bool PlaybackEnabled
        {
            get => _playbackEnabled;
            set
            {
                if (_playbackEnabled == value)
                    return;
                _playbackEnabled = value;
                UpdateTransport();
            }
        }

        public bool Muted
        {
            get => _muted;
            set
            {
                if (_muted == value)
                    return;
                _muted = value;
                UpdateTransport();
            }
        }

        public List<string> Diagnostics { get; } = new();

        public event Action<string> SoundPlayed;

        public BattleAudioPreview(ResourceCatalog resources, Scene scene = default, bool manualUpdate = false)
        {
            _resources = resources ?? throw new ArgumentNullException(nameof(resources));
            _ownsScene = !scene.IsValid();
            _scene = _ownsScene ? ResourcePreviewScene.Create("Battle audio") : scene;
            _root = new GameObject("Battle audio preview") { hideFlags = HideFlags.HideAndDontSave };
            SceneManager.MoveGameObjectToScene(_root, _scene);
            try
            {
                string directory = Path.Combine(resources.Root, "snd");
                if (Directory.Exists(directory))
                    foreach (string path in Directory.EnumerateFiles(directory).Where(path => Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase)))
                        _soundFiles.TryAdd(Path.GetFileName(path), path);
#if UNITY_EDITOR
                if (!manualUpdate)
                    UnityEditor.EditorApplication.update += Update;
#endif
            }
            catch
            {
                if (_ownsScene)
                    ResourcePreviewScene.Close(_scene);
                else
                    Object.DestroyImmediate(_root);
                throw;
            }
        }

        public void SetTime(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0)
                throw new ArgumentOutOfRangeException(nameof(seconds));
            _time = seconds;
            foreach (var pair in _desired)
            {
                if (!pair.Value.Loop && _clips.TryGetValue(pair.Value.File, out AudioClip clip) &&
                    _time - pair.Value.Start >= WaveClipLoader.GetDurationSeconds(clip))
                    _expiredVoices.Add(pair.Key);
            }
            foreach (object voice in _expiredVoices)
                RemoveVoice(voice);
            _expiredVoices.Clear();
            UpdateTransport();
        }

        // Native LoadSnd allocates another node when this sound is already
        // playing. Decode/cache ownership is shared; one-shot voices are not.
        public void Play(string sound) => RequestSound(new object(), sound, false);

        public void PlayMovement(string actor, string sound, bool loop) => RequestSound("movement:" + actor, sound, loop);

        public void StopMovement(string actor) => RemoveVoice("movement:" + actor);

        public void StopBodySounds()
        {
            foreach (object key in _desired.Keys.Where(key => !Equals(key, MusicVoice)).ToArray())
            {
                RemoveVoice(key);
            }
        }

        private static string Normalize(string sound)
        {
            if (string.IsNullOrWhiteSpace(sound))
                return "";
            return Path.GetFileName(sound.Replace('\\', '/')).ToLowerInvariant();
        }

        private void RequestSound(object voice, string sound, bool loop)
        {
            if (_disposed || string.IsNullOrWhiteSpace(sound))
                return;
            string name = Normalize(sound);
            string file = name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? name : name + ".wav";
            if (!_soundFiles.TryGetValue(file, out string path))
            {
                if (_missingSounds.Add(file))
                    Diagnostics.Add("Missing battle sound: " + file);
                return;
            }
            Queue(voice, file, path, loop);
        }

        public void SetMusic(string music)
        {
            StopMusic();
            if (_disposed || string.IsNullOrWhiteSpace(music) || music.Equals("NONE", StringComparison.OrdinalIgnoreCase))
                return;
            string name = Normalize(music);
            string file = name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ? name : name + ".mp3";
            string key = "music:" + file;
            Queue(MusicVoice, key, file, true);
        }

        private Stream OpenMusic(string file)
        {
            string directory = Path.Combine(_resources.Root, "music");
            string archive = null;
            foreach (string path in Directory.EnumerateFiles(directory))
            {
                string name = Path.GetFileName(path);
                if (name.Equals(file, StringComparison.OrdinalIgnoreCase))
                    return File.OpenRead(path);
                if (name.Equals("music.cpk", StringComparison.OrdinalIgnoreCase))
                    archive = path;
            }
            if (archive == null)
                throw new FileNotFoundException("Missing music.cpk");
            _resources.FileSystem.Mount(Path.GetRelativePath(_resources.Root, archive), _resources.Codepage);
            return _resources.FileSystem.OpenRead("music.cpk\\music\\" + file);
        }

        public void SetMusicGain(float gain)
        {
            if (!float.IsFinite(gain) || gain < 0 || gain > 1)
                throw new ArgumentOutOfRangeException(nameof(gain));
            _musicGain = gain;
            ApplyMusicGain();
        }

        internal void SetUserMusicGain(float gain)
        {
            _userMusicGain = gain;
            ApplyMusicGain();
        }

        private void ApplyMusicGain()
        {
            float gain = _musicGain * _userMusicGain;
            if (_desired.TryGetValue(MusicVoice, out Request request))
                request.Gain = gain;
            if (_voices.TryGetValue(MusicVoice, out Voice voice))
                voice.Source.volume = gain;
        }

        public void SetSfxGain(float gain)
        {
            if (!float.IsFinite(gain) || gain < 0 || gain > 1)
                throw new ArgumentOutOfRangeException(nameof(gain));
            _sfxGain = gain;
            foreach ((object key, Request request) in _desired)
            {
                if (!Equals(key, MusicVoice))
                    request.Gain = gain;
            }

            foreach ((object key, Voice voice) in _voices)
            {
                if (!Equals(key, MusicVoice))
                    voice.Source.volume = gain;
            }
        }

        public void StopMusic()
        {
            RemoveVoice(MusicVoice);
            foreach (string key in _pending.Keys.Where(key => key.StartsWith("music:", StringComparison.Ordinal)).ToArray())
                if (_pending.Remove(key, out Decode pending))
                    pending.Dispose();
            if (_music != null)
            {
                if (_music.Clip != null)
                    _clips.Remove(_music.Clip.name);
                _music.Dispose();
                _music = null;
            }
        }

        private void Queue(object voice, string file, string path, bool loop)
        {
            var desired = new Request { File = file, Start = _time, Loop = loop, Gain = Equals(voice, MusicVoice) ? _musicGain * _userMusicGain : _sfxGain };
            _desired[voice] = desired;
            if (_clips.TryGetValue(file, out AudioClip clip))
            {
                StartVoice(voice, desired, clip);
                return;
            }
            if (_pending.ContainsKey(file))
            {
                return;
            }
            var decode = new Decode();
            try
            {
                if (Equals(voice, MusicVoice))
                {
                    decode.Music = new StreamingMusic(() => OpenMusic(path));
                }
                else
                {
                    decode.Wave = new WaveClipLoader(() => File.OpenRead(path));
                }
                _pending.Add(file, decode);
            }
            catch (Exception error)
            {
                _desired.Remove(voice);
                decode.Dispose();
                Diagnostics.Add(file + ": " + error.Message);
            }
        }

        internal void Update()
        {
            if (_music?.Error != null)
            {
                Diagnostics.Add("Battle music: " + _music.Error.Message);
                StopMusic();
            }
            if (_voices.TryGetValue(MusicVoice, out Voice waiting) && waiting.PendingSample.HasValue)
                SynchronizeVoice(waiting);
            if (_pending.Count == 0)
                return;
            foreach (var pair in _pending.ToArray())
            {
                if (_disposed || !_pending.TryGetValue(pair.Key, out Decode current) || !ReferenceEquals(current, pair.Value))
                    continue;
                Decode decode = pair.Value;
                AudioClip clip = null;
                bool pending = false;
                try
                {
                    if (decode.Music != null)
                    {
                        if (!decode.Music.Ready)
                        {
                            pending = true;
                            continue;
                        }
                        clip = decode.Music.GetClip(pair.Key);
                        _music = decode.Music;
                        decode.Music = null;
                    }
                    else if (!decode.Wave.TryLoad(out clip))
                    {
                        pending = true;
                        continue;
                    }
                    _pending.Remove(pair.Key);
                    if (clip != null)
                        clip.name = pair.Key;
                    if (clip == null)
                        throw new InvalidDataException("The audio decoder returned no clip.");
                    clip.hideFlags = HideFlags.HideAndDontSave;
                    AudioClip pcm = clip;
                    clip = null;
                    _clips.Add(pair.Key, pcm);
                    foreach (var voice in _desired.Where(voice => voice.Value.File == pair.Key).ToArray())
                    {
                        // A started voice may synchronously stop/replace this
                        // battle through SoundPlayed. Honor its current owner.
                        if (!_desired.TryGetValue(voice.Key, out Request desired) || !ReferenceEquals(desired, voice.Value))
                            continue;
                        if (voice.Value.Loop || _time - voice.Value.Start < WaveClipLoader.GetDurationSeconds(pcm))
                            StartVoice(voice.Key, voice.Value, pcm);
                        else
                            RemoveVoice(voice.Key);
                    }
                }
                catch (Exception ex)
                {
                    if (_pending.TryGetValue(pair.Key, out Decode failed) && ReferenceEquals(failed, decode))
                        _pending.Remove(pair.Key);
                    Diagnostics.Add(pair.Key + ": " + ex.Message);
                    foreach (object key in _desired.Where(voice => voice.Value.File == pair.Key).Select(voice => voice.Key).ToArray())
                        RemoveVoice(key);
                }
                finally
                {
                    if (clip != null)
                        Object.DestroyImmediate(clip);
                    if (!pending)
                        decode.Dispose();
                }
            }
        }

        private void StartVoice(object voice, Request request, AudioClip clip, double movieTime = 0, bool moviePlaying = true)
        {
            RemoveVoiceSource(voice);
            var child = new GameObject("Battle voice: " + request.File) { hideFlags = HideFlags.HideAndDontSave };
            child.transform.SetParent(_root.transform, false);
            AudioSource source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
            source.clip = clip;
            source.loop = request.Loop;
            source.volume = request.Gain;
            // Keep the transport clock running for background regressions without audible output.
            source.mute = Application.isBatchMode;
            _voices.Add(voice, new Voice { Source = source, Request = request, MovieTime = movieTime, MoviePlaying = moviePlaying });
            SynchronizeVoice(_voices[voice]);
            if (request.File != "movie" && !Muted && PlaybackEnabled)
                SoundPlayed?.Invoke(request.File);
        }

        private void RemoveVoice(object voice)
        {
            _desired.Remove(voice);
            RemoveVoiceSource(voice);
        }

        private void RemoveVoiceSource(object voice)
        {
            if (!_voices.Remove(voice, out Voice entry) || entry.Source == null)
                return;
            entry.Source.Stop();
            Object.DestroyImmediate(entry.Source.gameObject);
        }

        public void SynchronizeMovie(object owner, AudioClip clip, double elapsed, bool playing)
        {
            if (_disposed)
                return;
            if (!_voices.TryGetValue(owner, out Voice voice))
            {
                var request = new Request { File = "movie", Start = _time - elapsed, Gain = _sfxGain };
                StartVoice(owner, request, clip, elapsed, playing);
                voice = _voices[owner];
            }
            voice.MovieTime = elapsed;
            voice.MoviePlaying = playing;
            SynchronizeVoice(voice);
        }

        public void StopMovie(object owner) => RemoveVoiceSource(owner);

        private void UpdateTransport()
        {
            if (_disposed)
                return;
            foreach (Voice voice in _voices.Values)
                SynchronizeVoice(voice);
        }

        private void SynchronizeVoice(Voice voice)
        {
            AudioSource source = voice.Source;
            if (source.clip == null || source.clip.samples <= 0 || source.clip.frequency <= 0)
            {
                source.Stop();
                voice.Started = voice.Paused = false;
                return;
            }
            bool movie = voice.Request.File == "movie";
            bool playing = PlaybackEnabled && !Muted && (!movie || voice.MoviePlaying);
            if (!playing)
            {
                voice.PendingSample = null;
                if (voice.Started && !voice.Paused)
                {
                    source.Pause();
                    voice.Paused = true;
                }
                return;
            }
            double elapsed = movie ? voice.MovieTime : Math.Max(0, _time - voice.Request.Start);
            double duration = source.clip.samples / (double)source.clip.frequency;
            if (!source.loop && elapsed >= duration)
            {
                source.Stop();
                voice.Started = voice.Paused = false;
                return;
            }
            int sample = (int)((elapsed % duration) * source.clip.frequency);
            // The logical battle clock also moves during silent stepping. A
            // resumed voice seeks to that clock instead of replaying old cues.
            bool synchronize = !voice.Started || voice.Paused || voice.PendingSample.HasValue;
            // Music and sound effects run on the audio clock. Input callbacks
            // can repeat a battle tick, and background editor updates may lag.
            // Keep running voices continuous; only movies track video drift.
            // Starting or resuming after silent inspection still seeks above.
            if (!synchronize && movie)
            {
                int distance = Math.Abs(source.timeSamples - sample);
                if (source.loop)
                    distance = Math.Min(distance, source.clip.samples - distance);
                synchronize = distance > source.clip.frequency / 10;
            }
            // A new clip already has its opening PCM queued. Avoid a redundant
            // native seek to zero, which can invalidate the prefetched audio.
            if (synchronize && (voice.Started || voice.PendingSample.HasValue || sample != 0))
            {
                sample = Math.Clamp(sample, 0, source.clip.samples - 1);
                if (!movie && _music != null && source.clip == _music.Clip)
                {
                    // Setting timeSamples can pull almost a second of PCM inline.
                    // Keep the voice paused until the worker has filled that range.
                    if (!voice.PendingSample.HasValue)
                    {
                        voice.PendingSample = sample;
                        _music.PrepareSeek(sample);
                    }
                    if (!_music.Ready || _music.Error != null)
                        return;
                    sample = voice.PendingSample.Value;
                    voice.PendingSample = null;
                }
                source.timeSamples = sample;
            }
            if (!voice.Started)
            {
                source.Play();
                voice.Started = true;
            }
            else if (voice.Paused)
            {
                source.UnPause();
                voice.Paused = false;
            }
        }

        public void Stop()
        {
            StopMusic();
            _desired.Clear();
            foreach (object voice in _voices.Keys.ToArray())
                RemoveVoiceSource(voice);
            Decode[] pending = _pending.Values.ToArray();
            _pending.Clear();
            foreach (Decode decode in pending)
                decode.Dispose();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= Update;
#endif
            try
            {
                Stop();
            }
            finally
            {
                foreach (AudioClip clip in _clips.Values)
                    Object.DestroyImmediate(clip);
                _clips.Clear();
                if (_scene.IsValid())
                {
                    if (_ownsScene)
                        ResourcePreviewScene.Close(_scene);
                    else
                        Object.DestroyImmediate(_root);
                }
            }
        }
    }
}
