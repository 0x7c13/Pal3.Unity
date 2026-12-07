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
    using TMPro;
    using UnityEngine;
    using UnityEngine.Rendering;

    public sealed partial class InformationManager
    {
        private sealed class NativeChestSpeech
        {
            internal readonly NativeChestSpeechState State = new();
            internal GameScene Scene;
            internal GameObject Root;
            internal CanvasGroup Group;
            internal TextMeshProUGUI Text;
            internal int LastFrame = -1;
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
            var root = new GameObject("NativeChestSpeech", typeof(RectTransform), typeof(CanvasGroup));
            root.layer = _noteCanvasGroup.gameObject.layer;
            var rect = (RectTransform)root.transform;
            rect.SetParent(_noteCanvasGroup.transform.parent, false);
            rect.anchorMin = rect.anchorMax = Vector2.one * .5f;
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(206f, 73f);
            TextMeshProUGUI textView = Object.Instantiate(_noteText, rect, false);
            textView.rectTransform.anchorMin = textView.rectTransform.anchorMax = new Vector2(0f, 1f);
            textView.rectTransform.pivot = new Vector2(0f, 1f);
            textView.rectTransform.anchoredPosition3D = Vector3.zero;
            textView.rectTransform.localScale = Vector3.one;
            textView.rectTransform.localRotation = Quaternion.identity;
            textView.enabled = true;
            textView.raycastTarget = false;
            textView.gameObject.SetActive(true);
            var speech = new NativeChestSpeech
            {
                Scene = scene,
                Root = root,
                Group = root.GetComponent<CanvasGroup>(),
                Text = textView,
            };
            speech.Group.alpha = 1f;
            speech.Group.interactable = false;
            speech.Group.blocksRaycasts = false;
            speech.Text.text = text;
            speech.Text.color = new Color32(255, 255, 50, 255);
            speech.Text.alignment = TextAlignmentOptions.TopLeft;
            speech.Text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 206f);
            speech.Text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 73f);
            _nativeChestSpeech.Add(speech);
        }

        private void UpdateNativeChestSpeech(float delta)
        {
            for (int i = _nativeChestSpeech.Count - 1; i >= 0; i--)
            {
                NativeChestSpeech speech = _nativeChestSpeech[i];
                if (!speech.State.Active || !ReferenceEquals(ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene(), speech.Scene))
                {
                    Object.Destroy(speech.Root);
                    _nativeChestSpeech.RemoveAt(i);
                }
                else
                    speech.State.Update(delta);
            }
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
                speech.Group.alpha = speech.State.Alpha / 255f;
                Vector3 point = camera.WorldToScreenPoint(actor.Transform.Position + Vector3.up * 4f);
                speech.Root.transform.position = point;
            }
        }

        private void ClearNativeChestSpeech()
        {
            foreach (NativeChestSpeech speech in _nativeChestSpeech)
                Object.Destroy(speech.Root);
            _nativeChestSpeech.Clear();
        }

        private void DisposeNativeChestSpeech()
        {
            ClearNativeChestSpeech();
            if (!_nativeChestSpeechSubscribed)
                return;
            UnityEngine.Camera.onPreCull -= RenderNativeChestSpeech;
            RenderPipelineManager.beginCameraRendering -= RenderNativeChestSpeech;
            _nativeChestSpeechSubscribed = false;
        }
    }
}
#endif
