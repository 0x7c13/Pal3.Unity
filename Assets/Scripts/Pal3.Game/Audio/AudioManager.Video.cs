// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Audio
{
    using System;
    using System.Threading;
    using Core.Contract.Constants;
    using Scene;
    using State;

    public sealed partial class AudioManager
    {
        private sealed class VideoMusicRestore
        {
            internal CancellationTokenSource Owner;
            internal GameScene Scene;
            internal string Music;
            internal string Script;
            internal int Loops;
            internal bool Restore;
        }

        private VideoMusicRestore _videoMusicRestore;
        private int _musicPlaybackRevision;
        private int _currentMusicLoopCount = -1;

        private void BeginVideoMusic(GameState previousState)
        {
            _videoMusicRestore = new VideoMusicRestore
            {
                Owner = _musicCts,
                Scene = _sceneManager.GetCurrentScene(),
                Music = _currentMusicClipName,
                Script = _currentScriptMusic,
                Loops = _currentMusicLoopCount,
                Restore = previousState is GameState.Gameplay or GameState.Cutscene,
            };
            // Stop pending/finite music work as well as the native source, but
            // preserve its logical token so a mini-game/battle music lease
            // remains able to restore its own parent after this interruption.
            _musicPlaybackRevision++;
            if (!_videoMusicRestore.Restore)
                ReleaseMusic();
        }

        private void DiscardVideoMusic()
        {
            if (ReferenceEquals(_videoMusicRestore?.Owner, _musicCts))
                ReleaseMusic();
            _videoMusicRestore = null;
        }

        private void EndVideoMusic(GameState newState)
        {
            VideoMusicRestore restore = _videoMusicRestore;
            if (restore == null || !restore.Restore ||
                newState is not (GameState.Gameplay or GameState.Cutscene) ||
                !ReferenceEquals(restore.Owner, _musicCts) || _musicCts.IsCancellationRequested ||
                !ReferenceEquals(restore.Scene, _sceneManager.GetCurrentScene()) ||
                !string.Equals(restore.Music, _currentMusicClipName, StringComparison.Ordinal) ||
                !string.Equals(restore.Script, _currentScriptMusic, StringComparison.Ordinal) ||
                string.IsNullOrEmpty(restore.Music) ||
                string.Equals(restore.Script, AudioConstants.StopMusicName, StringComparison.OrdinalIgnoreCase))
            {
                DiscardVideoMusic();
                return;
            }

            _videoMusicRestore = null;
            // Both originals restart the preserved source/loop, rather than
            // resuming an elapsed audio position. New music, reset, scene and
            // title-gallery owners supersede this restore instead.
            int revision = ++_musicPlaybackRevision;
            string path = FileConstants.GetMusicFileVirtualPath(restore.Music);
            Pal3.Instance.StartCoroutine(PlayMusicAsync(path, restore.Loops, _musicCts.Token, revision));
        }
    }
}
