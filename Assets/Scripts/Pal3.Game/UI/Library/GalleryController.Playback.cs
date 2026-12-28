// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Library
{
    using System;
    using System.Collections;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Engine.Core.Abstraction;
    using State;
    using UnityEngine;

    internal sealed partial class GalleryController
    {
        private bool _musicDirty;
        private string _playingTrack;
        private int _sessionId;

        internal bool VideoActive
        {
            get; private set;
        }

        private Coroutine _videoPlayback;
        private ITexture2D _activeCaption;
        private string _captionPath;

        private Texture GalleryCaption(string path)
        {
            if (_captionPath == path && _activeCaption?.NativeObject is Texture current && current != null)
                return current;
            DisposeGalleryCaptionTexture();
            try
            {
                _activeCaption = _resources.GetCaptionTexture(path);
                _captionPath = path;
                return _activeCaption?.NativeObject as Texture;
            }
            catch (Exception e)
            {
                Debug.LogWarning(e.Message);
                return null;
            }
        }

        internal void Cancel()
        {
            _sessionId++;
            VideoActive = false;

            Coroutine playback = _videoPlayback;
            _videoPlayback = null;
            if (playback != null && Pal3.Instance != null)
            {
                Pal3.Instance.StopCoroutine(playback);
            }

            DisposeGalleryCaptionTexture();
            _musicDirty = false;
            _playingTrack = null;
        }

        private void ExitGalleryToTitle()
        {
            RestoreGalleryTitleMusic();
            Cancel();

            PlayGallerySfx();
            _menu.ShowTitle();
        }

        private void RestoreGalleryTitleMusic()
        {
            if (!_musicDirty)
            {
                return;
            }

            _musicDirty = false;
            _playingTrack = null;

            if (_menu.IsInInitView && Pal3.Instance != null)
            {
                Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.ThemeMusicName, -1));
            }
        }

        private void RestoreGalleryMusicAfterVideo()
        {
            if (!_menu.IsInInitView || Pal3.Instance == null)
            {
                return;
            }

            if (_musicDirty)
            {
                if (!string.IsNullOrEmpty(_playingTrack))
                {
                    Pal3.Instance.Execute(new PlayScriptMusicCommand(_playingTrack, -1));
                }
            }
            else
            {
                Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.ThemeMusicName, -1));
            }
        }

        private void LaunchGalleryVideo(string movieKey, int focusSlotIndex)
        {
            if (VideoActive || !_gameSettings.Progress.IsMovieUnlocked(movieKey))
            {
                return;
            }

            if (Pal3.Instance == null || _gameStateManager == null || !_menu.HasMenuHost)
            {
                return;
            }

            // Verify video file exists before altering menu interactivity or game state.
            if (!TryVerifyGalleryVideoPath(movieKey))
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand(_menu.T("未找到过场动画文件，无法播放", "未找到過場動畫檔案，無法播放")));
                return;
            }

            PlayGallerySfx();
            int session = ++_sessionId;
            VideoActive = true;
            _videoPlayback = null;

            // Suspend interaction while preserving the title session for return after playback.
            _menu.SuspendForGalleryVideo();

            try
            {
                Pal3.Instance.Execute(new PlayVideoCommand(movieKey));
            }
            catch (Exception)
            {
                CompleteGalleryVideoSession(session, focusSlotIndex);
                throw;
            }

            if (session != _sessionId)
            {
                return;
            }

            if (_gameStateManager.GetCurrentState() != GameState.VideoPlaying)
            {
                CompleteGalleryVideoSession(session, focusSlotIndex);
                return;
            }

            try
            {
                Coroutine playback = Pal3.Instance.StartCoroutine(
                    WaitForGalleryVideoCompletionAsync(session, focusSlotIndex));
                if (session == _sessionId && VideoActive)
                {
                    _videoPlayback = playback;
                }
            }
            catch (Exception)
            {
                CompleteGalleryVideoSession(session, focusSlotIndex);
                throw;
            }
        }

        private IEnumerator WaitForGalleryVideoCompletionAsync(int session, int focusSlotIndex)
        {
            try
            {
                while (session == _sessionId &&
                       _gameStateManager != null &&
                       _gameStateManager.GetCurrentState() == GameState.VideoPlaying)
                {
                    yield return null;
                }
            }
            finally
            {
                CompleteGalleryVideoSession(session, focusSlotIndex);
            }
        }

        private void CompleteGalleryVideoSession(int session, int focusSlotIndex)
        {
            if (session != _sessionId || !VideoActive)
            {
                return;
            }

            VideoActive = false;
            _videoPlayback = null;

            if (_menu.IsInInitView && _menu.HasMenuHost)
            {
                _gameStateManager?.TryGoToState(GameState.UI);
                RestoreGalleryMusicAfterVideo();
                ShowTab(GalleryTab.Videos, focusSlotIndex);
            }
        }

        private void AuditionGalleryTrack(GalleryMusicEntry entry)
        {
            if (IsGalleryCombatTrackBlocked(entry))
            {
                return;
            }

            PlayGallerySfx();
            _musicDirty = true;
            _playingTrack = entry.Id;

            if (Pal3.Instance != null)
            {
                Pal3.Instance.Execute(new PlayScriptMusicCommand(entry.Id, -1));
            }

            ShowTab(GalleryTab.Music, _selectedMusic);
        }

        private void StopGalleryMusic()
        {
            PlayGallerySfx();
            _musicDirty = true;
            _playingTrack = null;

            if (Pal3.Instance != null)
            {
                Pal3.Instance.Execute(new PlayScriptMusicCommand(AudioConstants.StopMusicName, 1));
            }

            ShowTab(GalleryTab.Music, _selectedMusic);
        }

        private bool IsGalleryCombatTrackBlocked(GalleryMusicEntry entry)
        {
            return entry.IsCombatTrack && _gameSettings != null && !_gameSettings.IsTurnBasedCombatEnabled;
        }

        private void DisposeGalleryCaptionTexture()
        {
            if (_activeCaption != null)
            {
                ITexture2D texture = _activeCaption;
                _activeCaption = null;
                _captionPath = null;
                if (!texture.IsNativeObjectDisposed)
                {
                    texture.Destroy();
                }
            }
        }

        private static void PlayGallerySfx()
        {
            UiSound.Play(UiCue.Confirm);
        }
    }
}
