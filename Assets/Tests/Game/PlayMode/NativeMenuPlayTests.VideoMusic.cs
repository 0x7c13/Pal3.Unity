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
    using System.Runtime.CompilerServices;
    using System.Threading;
    using Audio;
    using Command;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Data;
    using NUnit.Framework;
    using Scene;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(360000)]
        public IEnumerator VideoMusicRealMovieRestartsSceneAndScriptSourcesAndPreservesLease()
        {
            yield return BootAndEnter();
            using var errors = new VideoLifecycleErrors();
            using var video = new VideoLifecycleHostScope();
            AudioManager audio = Get<AudioManager>();
            AudioSource output = (AudioSource)Field(audio, "_musicPlayer");
            string sceneCue = VideoMusicSceneCue();
            string scriptCue = VideoMusicDifferentCue(sceneCue);

            // Establish a script source first so public134 really switches to the scene source.
            Pal3.Instance.Execute(new PlayScriptMusicCommand(scriptCue, 0));
            yield return VideoMusicWaitForBinding(audio, output, scriptCue);
            Pal3.Instance.Execute(new StopScriptMusicCommand());
            yield return VideoMusicWaitForBinding(audio, output, sceneCue);
            Assert.That(audio.GetCurrentScriptMusic(), Is.Empty);
            Assert.That((int)Field(audio, "_currentMusicLoopCount"), Is.EqualTo(-1));
            AudioClip sceneClip = output.clip;
            CancellationTokenSource sceneOwner = VideoMusicOwner(audio);
            CancellationToken sceneToken = sceneOwner.Token;
            yield return VideoMusicPlayActualFrame(video);
            Assert.That(VideoMusicOwner(audio), Is.SameAs(sceneOwner));
            Assert.That(sceneToken.IsCancellationRequested, Is.False);
            output.clip = null; // Controlled output-buffer release; never create a synthetic clip.
            yield return VideoMusicSkipToGameplay(video);
            yield return VideoMusicWaitForBinding(audio, output, sceneCue);
            Assert.That(output.clip, Is.SameAs(sceneClip), "The real cached scene MP3 must be bound again after Stop.");
            VideoMusicAssertIntent(audio, sceneOwner, sceneCue, string.Empty, -1);

            Pal3.Instance.Execute(new PlayScriptMusicCommand(scriptCue, 0));
            yield return VideoMusicWaitForBinding(audio, output, scriptCue);
            AudioClip scriptClip = output.clip;
            CancellationTokenSource scriptOwner = VideoMusicOwner(audio);
            CancellationToken scriptToken = scriptOwner.Token;
            yield return VideoMusicPlayActualFrame(video);
            output.clip = null;
            yield return VideoMusicSkipToGameplay(video);
            yield return VideoMusicWaitForBinding(audio, output, scriptCue);
            Assert.That(output.clip, Is.SameAs(scriptClip), "Rebind the actual script MP3, not merely unmute a stopped output.");
            Assert.That(scriptToken.IsCancellationRequested, Is.False);
            VideoMusicAssertIntent(audio, scriptOwner, scriptCue, scriptCue, -1);

            // Finite playback uses PlayOneShot, so this leg proves loop intent/snapshot, not two audible plays.
            Pal3.Instance.Execute(new PlayScriptMusicCommand(scriptCue, 2));
            CancellationTokenSource finiteOwner = VideoMusicOwner(audio);
            CancellationToken finiteToken = finiteOwner.Token;
            VideoMusicAssertIntent(audio, finiteOwner, scriptCue, scriptCue, 2);
            yield return VideoMusicPlayActualFrame(video);
            object finiteSnapshot = Field(audio, "_videoMusicRestore");
            Assert.That(finiteSnapshot, Is.Not.Null);
            Assert.That((int)Field(finiteSnapshot, "Loops"), Is.EqualTo(2));
            Assert.That(Field(finiteSnapshot, "Owner"), Is.SameAs(finiteOwner));
            yield return VideoMusicSkipToGameplay(video);
            Assert.That(finiteToken.IsCancellationRequested, Is.False);
            VideoMusicAssertIntent(audio, finiteOwner, scriptCue, scriptCue, 2);

            // The existing lease's parent policy is infinite; do not change its finite-loop semantics here.
            Pal3.Instance.Execute(new PlayScriptMusicCommand(scriptCue, 0));
            yield return VideoMusicWaitForBinding(audio, output, scriptCue);
            using (IDisposable lease = audio.BeginMiniGameMusic(sceneCue))
            {
                yield return VideoMusicWaitForBinding(audio, output, sceneCue);
                CancellationTokenSource leaseOwner = VideoMusicOwner(audio);
                CancellationToken leaseToken = leaseOwner.Token;
                AudioClip leaseClip = output.clip;
                yield return VideoMusicPlayActualFrame(video);
                output.clip = null;
                yield return VideoMusicSkipToGameplay(video);
                yield return VideoMusicWaitForBinding(audio, output, sceneCue);
                Assert.That(output.clip, Is.SameAs(leaseClip));
                Assert.That(leaseToken.IsCancellationRequested, Is.False);
                VideoMusicAssertIntent(audio, leaseOwner, sceneCue, scriptCue, -1);
                lease.Dispose();
                yield return VideoMusicWaitForBinding(audio, output, scriptCue);
                Assert.That(VideoMusicOwner(audio), Is.Not.SameAs(leaseOwner));
                Assert.That(leaseToken.IsCancellationRequested, Is.True);
                Assert.That(audio.GetCurrentScriptMusic(), Is.EqualTo(scriptCue));
                Assert.That((int)Field(audio, "_currentMusicLoopCount"), Is.EqualTo(-1));
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(360000)]
        public IEnumerator VideoMusicNewCueNoneAndResetSupersedeTheOldMovieSnapshot()
        {
            foreach (string lastWriter in new[] { "cue", "none", "reset" })
            {
                yield return BootAndEnter();
                using var errors = new VideoLifecycleErrors();
                using var video = new VideoLifecycleHostScope();
                AudioManager audio = Get<AudioManager>();
                AudioSource output = (AudioSource)Field(audio, "_musicPlayer");
                string oldCue = AudioConstants.ThemeMusicName;
                string newCue = VideoMusicDifferentCue(oldCue);
                Pal3.Instance.Execute(new PlayScriptMusicCommand(oldCue, 0));
                yield return VideoMusicWaitForBinding(audio, output, oldCue);
                CancellationTokenSource oldOwner = VideoMusicOwner(audio);
                CancellationToken oldToken = oldOwner.Token;
                yield return VideoMusicPlayActualFrame(video);
                Assert.That(VideoMusicOwner(audio), Is.SameAs(oldOwner));
                AudioClip expectedClip = null;
                if (lastWriter == "cue")
                {
                    Pal3.Instance.Execute(new PlayScriptMusicCommand(newCue, 0));
                    yield return VideoMusicWaitForBinding(audio, output, newCue);
                    expectedClip = output.clip;
                }
                else
                {
                    // Leave an empty real output buffer so a stale restart would visibly rebind the old resource.
                    output.clip = null;
                    if (lastWriter == "none")
                        Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.StopMusicName, 0));
                    else
                        Pal3.Instance.Execute(new ResetGameStateCommand());
                }

                CancellationTokenSource lastOwner = VideoMusicOwner(audio);
                Assert.That(lastOwner, Is.Not.SameAs(oldOwner));
                Assert.That(oldToken.IsCancellationRequested, Is.True);
                if (lastWriter == "reset")
                {
                    yield return VideoLifecycleObserveClosed(video);
                    Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null);
                }
                else
                {
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.VideoPlaying));
                    yield return VideoMusicSkipToGameplay(video);
                }

                string expectedMusic = lastWriter == "cue" ? newCue : string.Empty;
                string expectedScript = lastWriter == "cue" ? newCue :
                    lastWriter == "none" ? AudioConstants.StopMusicName : string.Empty;
                float until = Time.realtimeSinceStartup + 1f;
                int frames = 0;
                do
                {
                    yield return null;
                    frames++;
                    Assert.That(VideoMusicOwner(audio), Is.SameAs(lastOwner), lastWriter);
                    Assert.That((string)Field(audio, "_currentMusicClipName"), Is.EqualTo(expectedMusic), lastWriter);
                    Assert.That(audio.GetCurrentScriptMusic(), Is.EqualTo(expectedScript), lastWriter);
                    Assert.That(output.clip, Is.SameAs(expectedClip), "A retired movie must not restore its prior clip: " + lastWriter);
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.Not.EqualTo(GameState.VideoPlaying));
                }
                while (frames < 3 || Time.realtimeSinceStartup < until);
                if (lastWriter == "cue")
                    Assert.That(expectedClip, Is.SameAs(VideoMusicCachedClip(newCue)));
                AssertQaAudioMuted();
            }
        }

        private static CancellationTokenSource VideoMusicOwner(AudioManager audio) =>
            (CancellationTokenSource)Field(audio, "_musicCts");

        private static void VideoMusicAssertIntent(AudioManager audio, CancellationTokenSource owner,
            string music, string script, int loops)
        {
            Assert.That(VideoMusicOwner(audio), Is.SameAs(owner));
            Assert.That((string)Field(audio, "_currentMusicClipName"), Is.EqualTo(music));
            Assert.That(audio.GetCurrentScriptMusic(), Is.EqualTo(script));
            Assert.That((int)Field(audio, "_currentMusicLoopCount"), Is.EqualTo(loops));
        }

        private static IEnumerator VideoMusicWaitForBinding(AudioManager audio, AudioSource output, string cue)
        {
            Assert.That(Get<GameResourceProvider>().FileExists(FileConstants.GetMusicFileVirtualPath(cue)), Is.True,
                "Use the installed variant's actual MP3 resource: " + cue);
            yield return VideoMusicObserveBindingWait(audio, output, cue,
                () => string.Equals((string)Field(audio, "_currentMusicClipName"), cue,
                    StringComparison.OrdinalIgnoreCase) && VideoMusicCachedClip(cue) != null &&
                    ReferenceEquals(output.clip, VideoMusicCachedClip(cue)), "actual music resource binds to the output: " + cue);
            Assert.That(output.clip.samples, Is.GreaterThan(0));
            Assert.That(output.clip.channels, Is.GreaterThan(0));
            Debug.Log("Video music real resource binding: " + cue + ", samples=" + output.clip.samples +
                ", channels=" + output.clip.channels + "; game-only muted, no audible playback claim.");
        }

        private static IEnumerator VideoMusicObserveBindingWait(AudioManager audio, AudioSource output, string cue,
            Func<bool> predicate, string message)
        {
            // Decorate the original 45-second Wait; do not add predicate calls or change its assertions.
            IEnumerator wait = Wait(predicate, message);
            float started = Time.realtimeSinceStartup;
            float nextObservation = started + 1f;
            string previous = VideoMusicBindingSnapshot(audio, output, cue);
            Debug.Log("[VideoMusicBindingDiagnostic] phase=immediate cue=" + cue + " " + previous);
            bool completed = false;
            try
            {
                while (wait.MoveNext())
                {
                    yield return wait.Current;
                    if (Time.realtimeSinceStartup < nextObservation)
                        continue;
                    string current = VideoMusicBindingSnapshot(audio, output, cue);
                    if (!string.Equals(current, previous, StringComparison.Ordinal))
                    {
                        Debug.Log("[VideoMusicBindingDiagnostic] phase=changed elapsed=" +
                            (Time.realtimeSinceStartup - started).ToString("F3") + " cue=" + cue + " " + current);
                        previous = current;
                    }
                    nextObservation = Time.realtimeSinceStartup + 1f;
                }
                completed = true;
            }
            finally
            {
                (wait as IDisposable)?.Dispose();
                string phase = completed ? "completed" : Time.realtimeSinceStartup - started >= 45f ? "timeout-or-failure" : "interrupted-or-failure";
                Debug.Log("[VideoMusicBindingDiagnostic] phase=" + phase + " elapsed=" +
                    (Time.realtimeSinceStartup - started).ToString("F3") + " cue=" + cue + " " +
                    VideoMusicBindingSnapshot(audio, output, cue));
            }
        }

        private static string VideoMusicBindingSnapshot(AudioManager audio, AudioSource output, string cue)
        {
            try
            {
                GameResourceProvider resources = Get<GameResourceProvider>();
                string path = resources.GetMusicFilePathInCacheFolder(FileConstants.GetMusicFileVirtualPath(cue));
                string key = path.ToLowerInvariant();
                var cache = (Dictionary<string, AudioClip>)Field(resources, "_audioClipCache");
                bool present = cache.TryGetValue(key, out AudioClip cached);
                AudioClip bound = null;
                string boundRead = "ok";
                try
                {
                    // Capture each native output getter once; compare these same locals below.
                    bound = output.clip;
                }
                catch (Exception error)
                {
                    boundRead = VideoMusicDiagnosticError(error);
                }
                var owner = (CancellationTokenSource)Field(audio, "_musicCts");
                var scenes = Get<SceneManager>();
                var scene = scenes.GetCurrentScene();
                var address = scenes.CurrentSceneAddress;
                string[] similarKeys = cache.Keys.Where(candidate => string.Equals(candidate, key, StringComparison.OrdinalIgnoreCase) ||
                    candidate.Replace('\\', '/').EndsWith("/" + cue + ".mp3", StringComparison.OrdinalIgnoreCase)).ToArray();
                return "currentName=" + Field(audio, "_currentMusicClipName") +
                    " script=" + audio.GetCurrentScriptMusic() +
                    " loops=" + Field(audio, "_currentMusicLoopCount") +
                    " revision=" + Field(audio, "_musicPlaybackRevision") +
                    " cts=" + VideoMusicDiagnosticIdentity(owner) +
                    " canceled=" + VideoMusicDiagnosticRead(() => owner.IsCancellationRequested) +
                    " retainedBattleOwner=" + ReferenceEquals(Field(audio, "_retainedBattleMusic"), owner) +
                    " state=" + Get<GameStateManager>().GetCurrentState() +
                    " scene=" + address + "/" + VideoMusicDiagnosticIdentity(scene) +
                    " cachePath=" + path + " exactKey=" + key + " keyPresent=" + present +
                    " fileExists=" + File.Exists(path) +
                    " fileBytes=" + VideoMusicDiagnosticRead(() => new FileInfo(path).Length) +
                    " matchingKeys=[" + string.Join(";", similarKeys) + "]" +
                    " cached={" + VideoMusicClipDiagnostic(cached) + "}" +
                    " outputClipRead=" + boundRead +
                    " outputClip={" + (boundRead == "ok" ? VideoMusicClipDiagnostic(bound) : "unavailable") + "}" +
                    " refEqual=" + (boundRead == "ok" ? ReferenceEquals(cached, bound).ToString() : "unavailable") +
                    " unityEqual=" + (boundRead == "ok" ? VideoMusicDiagnosticRead(() => cached == bound) : "unavailable") +
                    " outputEnabled=" + VideoMusicDiagnosticRead(() => output.enabled) +
                    " outputActive=" + VideoMusicDiagnosticRead(() => output.gameObject.activeInHierarchy) +
                    " outputMute=" + VideoMusicDiagnosticRead(() => output.mute) +
                    " outputVolume=" + VideoMusicDiagnosticRead(() => output.volume) +
                    " outputLoop=" + VideoMusicDiagnosticRead(() => output.loop) +
                    " nativeDisabled=" + VideoMusicDiagnosticRead(() =>
                        typeof(AudioSettings).GetProperty("unityAudioDisabled", System.Reflection.BindingFlags.Static |
                            System.Reflection.BindingFlags.NonPublic)?.GetValue(null) ?? "missing-property") +
                    " listenerPaused=" + VideoMusicDiagnosticRead(() => AudioListener.pause) +
                    " listenerVolumeReadback=" + VideoMusicDiagnosticRead(() => AudioListener.volume);
            }
            catch (Exception error)
            {
                return "snapshotUnavailable=" + VideoMusicDiagnosticError(error);
            }
        }

        private static string VideoMusicClipDiagnostic(AudioClip clip)
        {
            bool managedNull = ReferenceEquals(clip, null);
            string info = "clrNull=" + managedNull + " unityNull=" + VideoMusicDiagnosticRead(() => clip == null) +
                " managedIdentity=" + VideoMusicDiagnosticIdentity(clip);
            if (managedNull)
                return info;
            return info + " entityId=" + VideoMusicDiagnosticRead(() => clip.GetEntityId()) +
                " samples=" + VideoMusicDiagnosticRead(() => clip.samples) +
                " channels=" + VideoMusicDiagnosticRead(() => clip.channels) +
                " frequency=" + VideoMusicDiagnosticRead(() => clip.frequency) +
                " loadState=" + VideoMusicDiagnosticRead(() => clip.loadState);
        }

        private static string VideoMusicDiagnosticIdentity(object value) => ReferenceEquals(value, null)
            ? "CLR-null" : value.GetType().Name + "#" + RuntimeHelpers.GetHashCode(value);

        private static string VideoMusicDiagnosticRead(Func<object> read)
        {
            try
            {
                return read()?.ToString() ?? "CLR-null";
            }
            catch (Exception error)
            {
                return VideoMusicDiagnosticError(error);
            }
        }

        private static string VideoMusicDiagnosticError(Exception error) =>
            "<read-failed type=" + error.GetType().FullName + " message=" + error.Message.Replace('\r', ' ').Replace('\n', ' ') + ">";

        private static AudioClip VideoMusicCachedClip(string cue)
        {
            GameResourceProvider resources = Get<GameResourceProvider>();
            string path = resources.GetMusicFilePathInCacheFolder(FileConstants.GetMusicFileVirtualPath(cue));
            var cache = (Dictionary<string, AudioClip>)Field(resources, "_audioClipCache");
            return cache.GetValueOrDefault(path.ToLowerInvariant());
        }

        private static string VideoMusicSceneCue()
        {
            var address = Get<SceneManager>().CurrentSceneAddress;
            string key = (address.Item1 + "_" + address.Item2).ToLowerInvariant();
            string cue = MusicConstants.SceneMusicInfo.TryGetValue(key, out string room)
                ? room : MusicConstants.SceneMusicInfo.GetValueOrDefault(address.Item1.ToLowerInvariant());
            Assert.That(cue, Is.Not.Null.And.Not.Empty);
            Assert.That(cue, Is.Not.EqualTo(AudioConstants.StopMusicName).IgnoreCase);
            return cue;
        }

        private static string VideoMusicDifferentCue(string excluded)
        {
            GameResourceProvider resources = Get<GameResourceProvider>();
            string cue = new[] { AudioConstants.ThemeMusicName }.Concat(MusicConstants.SceneMusicInfo.Values)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(name => !string.IsNullOrEmpty(name) &&
                    !string.Equals(name, excluded, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(name, AudioConstants.StopMusicName, StringComparison.OrdinalIgnoreCase) &&
                    !MusicConstants.CombatMusicInfo.Values.Contains(name, StringComparer.OrdinalIgnoreCase) &&
                    resources.FileExists(FileConstants.GetMusicFileVirtualPath(name)));
            Assert.That(cue, Is.Not.Null.And.Not.Empty, "The actual variant needs a distinct installed non-combat MP3.");
            return cue;
        }

        private static IEnumerator VideoMusicPlayActualFrame(VideoLifecycleHostScope video)
        {
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Pal3.Instance.Execute(new PlayVideoCommand(video.InstalledName));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.VideoPlaying));
            using var frames = new VideoLifecyclePlayerEvents(video.Current);
            yield return Wait(() => frames.Frames > 0 && frames.HadTexture,
                "the installed silent WebM actually decodes before the music ownership transition");
            Assert.That(frames.Errors, Is.Empty);
            Assert.That(video.Canvas.enabled, Is.True);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.VideoPlaying));
            AssertQaAudioMuted();
        }

        private static IEnumerator VideoMusicSkipToGameplay(VideoLifecycleHostScope video)
        {
            yield return NaturalOpeningKey(Key.Escape);
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay && !video.Canvas.enabled,
                "real Escape retires the movie and returns its gameplay owner");
        }
    }
}
