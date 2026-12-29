// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using Audio;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MediaPlayTests : PlayTestBase
    {
#if PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FeedbackWindVeinCheckpointDoesNotRestartStaleMusic()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var audio = Get<AudioManager>();
            var saves = Get<State.SaveManager>();
            foreach (var (city, room, loop, expected) in new[] { ("m18", "1", 0, "P13"), ("m02", "2", 0, "P43"), ("m18", "1", 2, "P23") })
            {
                ObjectMovementLoad(city, room);
                Pal3.Instance.Execute(new PlayScriptMusicCommand("P23", loop));
                Assert.That(saves.SaveGameStateToSlot(99), Is.True, city);
                Assert.That(ObjectMovementRead99().ScriptMusic, Is.EqualTo("P23"));
                Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
                yield return Wait(() => !saves.IsRestoring, city);
                string script = loop == 0 ? string.Empty : "P23";
                Assert.That(audio.CheckpointScriptMusic, Is.EqualTo(script), city);
                Assert.That(audio.CheckpointScriptMusicLoop, Is.EqualTo(loop));
                VideoMusicAssertIntent(audio, VideoMusicOwner(audio), expected, script, loop == 0 ? -1 : loop);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FeedbackWindVeinReleasesLoopInPortalAndPanguButKeepsBossCue()
        {
            yield return BootAndEnter();
            var audio = Get<AudioManager>();
            ObjectMovementLoad("m17", "2");
            Pal3.Instance.Execute(new PlayScriptMusicCommand("P23", 0));
            CheckCue("P23", "P23");
            ObjectMovementLoad("m02", "2");
            CheckCue("P43", string.Empty);
            audio.RestoreScriptMusic("P23", 0);
            ObjectMovementLoad("m18", "1");
            CheckCue("P13", string.Empty);
            Pal3.Instance.Execute(new PlayScriptMusicCommand("P10", 0));
            ObjectMovementLoad("m18", "2");
            CheckCue("P10", "P10");

            void CheckCue(string cue, string script)
            {
                Assert.That(Get<Data.GameResourceProvider>().FileExists(FileConstants.GetMusicFileVirtualPath(cue)), Is.True);
                Assert.That(audio.CheckpointScriptMusic, Is.EqualTo(script));
                VideoMusicAssertIntent(audio, VideoMusicOwner(audio), cue, script, -1);
            }
            AssertQaAudioMuted();
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(360000)]
        public IEnumerator ExplicitBattleMusicRestoresSceneAfterReplacingScriptAndRespectsLaterOverrides()
        {
            yield return BootAndEnter();
            AudioManager audio = Get<AudioManager>();
            AudioSource output = (AudioSource)Field(audio, "_musicPlayer");
            string sceneCue = VideoMusicSceneCue();
            string scriptCue = VideoMusicDifferentCue(sceneCue);
            Pal3.Instance.Execute(new PlayScriptMusicCommand(scriptCue, 0));
            yield return VideoMusicWaitForBinding(audio, output, scriptCue);

            audio.BeginBattleMusic(hasSeparateTrack: true, replacesScriptMusic: true);
            Assert.That(audio.GetCurrentScriptMusic(), Is.Empty);
            Assert.That((bool)Field(audio, "_resumeSceneMusicAfterBattle"), Is.True);
            Assert.That(output.mute, Is.True);
            audio.EndBattleMusic(restoreOverworld: true);
            yield return VideoMusicWaitForBinding(audio, output, sceneCue);
            Assert.That(audio.GetCurrentScriptMusic(), Is.Empty);
            Assert.That(output.mute, Is.False);
            Assert.That((bool)Field(audio, "_resumeSceneMusicAfterBattle"), Is.False);

            Pal3.Instance.Execute(new PlayScriptMusicCommand(scriptCue, 0));
            yield return VideoMusicWaitForBinding(audio, output, scriptCue);
            audio.BeginBattleMusic(hasSeparateTrack: true, replacesScriptMusic: true);
            Pal3.Instance.Execute(new PlayScriptMusicCommand(scriptCue, 0));
            yield return VideoMusicWaitForBinding(audio, output, scriptCue);
            var laterOwner = VideoMusicOwner(audio);
            audio.EndBattleMusic(restoreOverworld: true);
            Assert.That(VideoMusicOwner(audio), Is.SameAs(laterOwner), "A later script cue must keep ownership on battle exit.");
            Assert.That(audio.GetCurrentScriptMusic(), Is.EqualTo(scriptCue));
            Assert.That(output.mute, Is.False);

            Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.StopMusicName, 0));
            var silenceOwner = VideoMusicOwner(audio);
            audio.BeginBattleMusic(hasSeparateTrack: true, replacesScriptMusic: true);
            Assert.That((bool)Field(audio, "_resumeSceneMusicAfterBattle"), Is.False);
            audio.EndBattleMusic(restoreOverworld: true);
            Assert.That(VideoMusicOwner(audio), Is.SameAs(silenceOwner));
            Assert.That(audio.GetCurrentScriptMusic(), Is.EqualTo(AudioConstants.StopMusicName));
            Assert.That((string)Field(audio, "_currentMusicClipName"), Is.Empty);
            Assert.That(output.mute, Is.False);

            Pal3.Instance.Execute(new StopScriptMusicCommand());
            yield return VideoMusicWaitForBinding(audio, output, sceneCue);
            AssertQaAudioMuted();
        }
    }
}
