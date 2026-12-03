// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using Core.DataReader.Cvd;
    using Effect.Runtime;
    using Rendering.Renderer;
    using UnityEngine;

    internal sealed partial class MiniGameModelStage
    {
        private readonly Dictionary<int, EffectPlayer> _nativeEffects = new();
        private readonly List<int> _finishedEffects = new();
        private EffectResources _effectResources;
        private int _nextEffectHandle;
        private bool _effectRenderingAttached;

        // Handles never repeat within a stage. A retry can invalidate an old
        // action without making its handle refer to a new level's effect.
        internal int AddNativeEffect(int group, Vector3 position, uint seed, Action<string> sound = null)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MiniGameModelStage));
            _effectResources ??= new EffectResources(_catalog.FileSystem, _resources.Codepage);
            GameObject root = _preview.CreateObject($"Mini-game effect {group}");
            try
            {
                root.transform.position = position;
                var player = root.AddComponent<EffectPlayer>();
                player.AutoAdvance = false;
                player.Initialize(_effectResources, group, seed, sound: sound);
                if (player.Error != null)
                    throw new InvalidOperationException($"Mini-game effect {group}: {player.Error}");
                int handle = checked(++_nextEffectHandle);
                _nativeEffects.Add(handle, player);
                if (!_effectRenderingAttached)
                {
                    _preview.Rendering += RenderNativeEffects;
                    _effectRenderingAttached = true;
                }
                _preview.HideFromRuntimeCameras();
                return handle;
            }
            catch
            {
                _preview.ReleaseCompositeObject(root);
                throw;
            }
        }

        internal bool NativeEffectIsAlive(int handle)
        {
            if (_disposed || !_nativeEffects.TryGetValue(handle, out EffectPlayer player))
                return false;
            if (player.Error != null)
                throw new InvalidOperationException($"Mini-game effect handle {handle}: {player.Error}");
            return player.IsAlive;
        }

        internal void AdvanceNativeEffects(float delta)
        {
            if (_disposed)
                return;
            _finishedEffects.Clear();
            foreach (KeyValuePair<int, EffectPlayer> entry in _nativeEffects)
            {
                EffectPlayer player = entry.Value;
                player.AdvanceFrame(delta);
                if (player.Error != null)
                    throw new InvalidOperationException($"Mini-game effect: {player.Error}");
                if (!player.IsAlive)
                    _finishedEffects.Add(entry.Key);
            }
            foreach (int handle in _finishedEffects)
            {
                _preview.ReleaseCompositeObject(_nativeEffects[handle].gameObject);
                _nativeEffects.Remove(handle);
            }
            _preview.HideFromRuntimeCameras();
        }

        internal void ClearNativeEffects()
        {
            foreach (EffectPlayer player in _nativeEffects.Values)
                _preview.ReleaseCompositeObject(player.gameObject);
            _nativeEffects.Clear();
        }

        private void RenderNativeEffects(Camera camera)
        {
            foreach (EffectPlayer player in _nativeEffects.Values)
                player.Render(camera);
        }

        private void DisposeNativeEffects()
        {
            if (_effectRenderingAttached)
                _preview.Rendering -= RenderNativeEffects;
            ClearNativeEffects();
            _effectResources?.Dispose();
            _effectResources = null;
        }

        internal NativeCvd AddNativeCvd(string path)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MiniGameModelStage));
            CvdFile file = _resources.GetGameResourceFile<CvdFile>(path);
            GameObject root = _preview.CreateObject(path);
            try
            {
                CvdModelRenderer renderer = _preview.SetHierarchicalModel(root, path, file);
                var result = new NativeCvd(root, renderer, file);
                _preview.HideFromRuntimeCameras();
                return result;
            }
            catch
            {
                _preview.ReleaseCompositeObject(root);
                throw;
            }
        }

        // The owner advances each object after its action poll. IsOver is
        // consumed by a later poll, independently of drawing the preview.
        internal sealed class NativeCvd
        {
            private readonly CvdFile _file;
            private readonly CvdModelRenderer _renderer;
            private NativeCvdPlaybackState _playback;

            internal GameObject Root
            {
                get;
            }

            internal NativeCvd(GameObject root, CvdModelRenderer renderer, CvdFile file)
            {
                Root = root;
                _renderer = renderer;
                _file = file;
                _playback = new NativeCvdPlaybackState(file);
                _playback.SetTimeScale(0);
            }

            internal void Start()
            {
                // A new play clears the previous model's event ring as well as
                // resetting its clocks; no old IsOver may finish this action.
                _playback = new NativeCvdPlaybackState(_file);
                _playback.Reset(0);
                _playback.SetTimeScale(1);
            }

            internal bool ConsumeIsOver() => _playback.ConsumeIsOver();

            internal void Advance(float delta)
            {
                _playback.Update(delta);
                _playback.Synchronize(_renderer);
            }

            internal void StopAtRest()
            {
                _playback.Reset(-1);
                _playback.SetTimeScale(0);
                Advance(0);
            }
        }
    }
}
