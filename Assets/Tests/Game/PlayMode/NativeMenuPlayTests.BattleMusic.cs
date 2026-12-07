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

    public sealed partial class NativeMenuPlayTests
    {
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
