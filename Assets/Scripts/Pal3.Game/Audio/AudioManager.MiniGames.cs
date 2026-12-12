// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Audio
{
    using System;
    using System.Threading;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Data;

    public sealed partial class AudioManager
    {
        private sealed class AudioLease : IDisposable
        {
            private Action _release;

            internal AudioLease(Action release) => _release = release;

            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }

        internal IDisposable BeginMiniGameSound(string name)
        {
#if PAL3
            Native2DRequest request = RequestNative2DSound(name, 0);
            return new AudioLease(() => CancelNative2DSoundRequest(request));
#elif PAL3A
            string source = "MiniGameSound_" + Guid.NewGuid().ToString("N");
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_sceneAudioCts.Token);
            _playingSfxSourceNames.Add(source);
            Pal3.Instance.StartCoroutine(AttachSfxToGameEntityAndPlaySfxAsync(_cameraEntity,
                _resourceProvider.GetSfxFilePath(name), source, -1, _sfxVolume, cancellationToken: cancellation.Token));
            return new AudioLease(() =>
            {
                cancellation.Cancel();
                cancellation.Dispose();
                _playingSfxSourceNames.Remove(source);
                Execute(new StopSfxPlayingAtGameEntityRequest(_cameraEntity, source, disposeSource: true));
            });
#endif
        }

        internal IDisposable BeginTradeMusic()
        {
#if PAL3
            // Both DealUI::Create and HockShop use MSC_PI23 until the service closes.
            const string cue = "PI23";
#elif PAL3A
            // PAL3A Deal UI creation (0x461dce) plays Music\P52.mp3.
            const string cue = "P52";
#endif
            return _resourceProvider.FileExists(FileConstants.GetMusicFileVirtualPath(cue))
                ? BeginTemporaryMusic(cue, _currentMusicLoopCount)
                : null;
        }

        internal IDisposable BeginMiniGameMusic(string name) => BeginTemporaryMusic(name, -1);

        private IDisposable BeginTemporaryMusic(string name, int restoreLoops)
        {
            string previousScript = _currentScriptMusic;
            CancellationToken token = BeginMusicPlayback(name);
            CancellationTokenSource owner = _musicCts;
            if (string.IsNullOrEmpty(name) || name == AudioConstants.StopMusicName)
                _musicPlayer.Stop();
            else
            {
                string path = FileConstants.GetMusicFileVirtualPath(name);
                Pal3.Instance.StartCoroutine(PlayMusicAsync(path,
                    _resourceProvider.GetMusicFilePathInCacheFolder(path), -1, token, _musicPlaybackRevision));
            }
            return new AudioLease(() =>
            {
                // Scene loads, reset and subsequent music commands supersede this lease.
                if (!ReferenceEquals(owner, _musicCts) || token.IsCancellationRequested)
                    return;
                BeginMusicPlayback(string.Empty);
                _musicPlayer.Stop();
                if (!string.IsNullOrEmpty(previousScript))
                    Execute(new PlayScriptMusicCommand(previousScript, restoreLoops));
                else
                    ResumeSceneMusic();
            });
        }
    }
}
