// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.UI
{
    using System.Collections.Generic;
    using Camera;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using Scene;
    using UnityEngine;
    using UnityEngine.Rendering;

    public sealed partial class InformationManager
    {
        private sealed class NativeChestSpeech
        {
            internal readonly NativeChestSpeechState State = new();
            internal GameScene Scene;
            internal int LastFrame = -1;
            internal UnityEngine.UIElements.Label Caption;

        }

        private readonly List<NativeChestSpeech> _nativeChestSpeech = new();
        private bool _nativeChestSpeechSubscribed;

        internal int NativeChestSpeechCount => _nativeChestSpeech.Count;

        internal void ShowNativeChestSpeech(GameScene scene, string text)
        {
            if (!_nativeChestSpeechSubscribed)
            {
                UnityEngine.Camera.onPreCull += RenderNativeChestSpeech;
                RenderPipelineManager.beginCameraRendering += RenderNativeChestSpeech;
                _nativeChestSpeechSubscribed = true;
            }
            _nativeChestSpeech.Add(new NativeChestSpeech { Scene = scene, Caption = _hud.ChestSpeech(text) });
        }

        private void UpdateNativeChestSpeech(float delta)
        {
            for (int i = _nativeChestSpeech.Count - 1; i >= 0; i--)
            {
                NativeChestSpeech speech = _nativeChestSpeech[i];
                if (!speech.State.Active || !ReferenceEquals(ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene(), speech.Scene))
                {
                    speech.Caption.RemoveFromHierarchy();
                    _nativeChestSpeech.RemoveAt(i);
                }
                else
                    speech.State.Update(delta);
            }
            if (_nativeChestSpeechSubscribed && _nativeChestSpeech.Count == 0)
                ClearNativeChestSpeech();
        }

        private void RenderNativeChestSpeech(ScriptableRenderContext context, UnityEngine.Camera camera) => RenderNativeChestSpeech(camera);

        private void RenderNativeChestSpeech(UnityEngine.Camera camera)
        {
            if (camera == null || camera != ServiceLocator.Instance.Get<CameraManager>().NativeChestProjectionCamera)
                return;
            foreach (NativeChestSpeech speech in _nativeChestSpeech)
            {
                if (speech.LastFrame == Time.frameCount)
                    continue;
                speech.LastFrame = Time.frameCount;
                int role = ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId();
                var actor = speech.Scene.GetActorGameEntity(role);
                if (actor.IsNullOrDisposed())
                    continue;
                speech.State.Render();
                float alpha = speech.State.Alpha / 255f;
                Vector3 point = camera.WorldToScreenPoint(actor.Transform.Position + Vector3.up * 4f);
                _hud.PlaceSpeech(speech.Caption, point, alpha);
            }
        }

        private void ClearNativeChestSpeech()
        {
            foreach (NativeChestSpeech speech in _nativeChestSpeech)
                speech.Caption.RemoveFromHierarchy();
            _nativeChestSpeech.Clear();
            if (!_nativeChestSpeechSubscribed)
                return;
            UnityEngine.Camera.onPreCull -= RenderNativeChestSpeech;
            RenderPipelineManager.beginCameraRendering -= RenderNativeChestSpeech;
            _nativeChestSpeechSubscribed = false;
        }
    }
}
#endif
