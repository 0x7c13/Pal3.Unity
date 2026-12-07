// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System;
    using System.IO;
    using Data;
    using Engine.Extensions;
    using global::Pal3.ResourceBrowser;
    using UnityEngine;
    using UnityEngine.UI;

    // The model lives in a private render scene, never in the exploration camera.
    internal sealed class NativeMenuModelPreview : MonoBehaviour
    {
        // Front-facing slight 3/4 view: MV3 actors face +Z in Unity, so yaw 180 looks straight at them.
        internal const float DefaultPreviewYaw = 160f;
        internal const float DefaultPreviewPitch = 12f;

        // Matches JusticeBookUI.cpp SetRotX(-9.8f) orthographic front camera on pgup.cvd.
        private const float JusticeBookTiltXDegrees = 9.8f;
        private const float JusticeBookFitMargin = 1.02f;

        private ResourceModelPreview _preview;
        private RawImage _image;
        private Vector2Int _lastSize;
        private float _time;
        private float _rotationSpeed;
        private float _baseYaw;
        private float _pitch;
        private bool _freezeAtEnd;
        private bool _book;
        private bool _nativeTitle;

        internal static bool TryCreate(
            GameResourceProvider resources,
            NativeMenuArt art,
            string path,
            RectTransform host,
            float rotationSpeed = 24,
            bool freezeAtEnd = false,
            string textureOverride = null,
            bool book = false,
            bool nativeTitle = false)
        {
            if (resources == null || art == null || string.IsNullOrWhiteSpace(path) || host == null)
            {
                return false;
            }

            var component = host.gameObject.AddComponent<NativeMenuModelPreview>();
            bool createdImage = false;
            try
            {
                ResourceCatalog catalog = art.Models;
                ResourceEntry entry = catalog?.Find(path);
                if (entry == null)
                {
                    component.CleanupFailedCreation(destroyImage: false);
                    return false;
                }

                object decoded = ResourceFormats.Read(entry, catalog.Read(entry), resources.Codepage);
                string resolvedTextureOverride = ResolveTextureOverride(catalog, entry.Path, textureOverride);

                component._preview = new ResourceModelPreview(catalog, false);
                component._preview.Load(entry, decoded, resolvedTextureOverride);
                component._rotationSpeed = book || nativeTitle ? 0f : rotationSpeed;
                component._freezeAtEnd = freezeAtEnd || book || nativeTitle;
                component._book = book;
                component._nativeTitle = nativeTitle;
                component._baseYaw = DefaultPreviewYaw;
                component._pitch = DefaultPreviewPitch;

                if (component._freezeAtEnd && component._preview.Duration > 0f)
                {
                    component._preview.Sample(component._preview.Duration);
                }

                component._image = host.gameObject.GetComponent<RawImage>();
                if (component._image == null)
                {
                    component._image = host.gameObject.AddComponent<RawImage>();
                    createdImage = true;
                }

                component._image.raycastTarget = false;

                Vector2Int targetSize = component.ComputeTargetSize();
                if (nativeTitle)
                {
                    component.ConfigureNativeTitleProjection();
                }
                else if (book)
                {
                    component._preview.FrameOrthographicFront(JusticeBookTiltXDegrees, JusticeBookFitMargin);
                }
                else
                {
                    float aspect = targetSize.x / (float)Mathf.Max(1, targetSize.y);
                    component._preview.FramePerspective(component._baseYaw, component._pitch, aspect);
                }

                component._preview.Rendering += ClearPreviewCameraBackground;
                component._preview.HideFromRuntimeCameras();
                component.Render(targetSize);
                return true;
            }
            catch (Exception exception) when (IsMissingOrUnsupportedResource(exception))
            {
                component.CleanupFailedCreation(createdImage);
                return false;
            }
            catch
            {
                component.CleanupFailedCreation(createdImage);
                throw;
            }
        }

        private static bool IsMissingOrUnsupportedResource(Exception exception)
        {
            return exception is IOException or InvalidDataException or NotSupportedException;
        }

        internal static string ResolveTextureOverride(ResourceCatalog catalog, string modelPath, string textureOverride)
        {
            if (string.IsNullOrWhiteSpace(textureOverride))
            {
                return null;
            }

            string normalized = textureOverride.Replace('/', '\\');
            string directory = ResourceModelPreview.DirectoryOf(modelPath);
            string candidate = normalized.Contains('\\')
                ? normalized
                : ResourceModelPreview.CombinePath(directory, normalized);
            string dds = Path.ChangeExtension(candidate, ".dds");
            if (catalog.Find(dds) != null || catalog.Find(candidate) != null)
            {
                return normalized.Contains('\\') ? ResourceModelPreview.FileName(normalized) : normalized;
            }

            return null;
        }

        private static void ClearPreviewCameraBackground(Camera camera)
        {
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
        }

        private void LateUpdate()
        {
            if (_preview == null || _image == null)
            {
                return;
            }

            Vector2Int targetSize = ComputeTargetSize();
            bool hasAnimation = !_freezeAtEnd && _preview.Duration > 0f;
            bool hasRotation = !_book && Mathf.Abs(_rotationSpeed) > float.Epsilon;
            if (!hasAnimation && !hasRotation)
            {
                if (_image.texture != null && _lastSize == targetSize)
                {
                    return;
                }

                Render(targetSize);
                return;
            }

            _time += Time.unscaledDeltaTime;
            if (hasRotation)
            {
                _preview.SetOrbit(_baseYaw + _time * _rotationSpeed, _pitch);
            }

            if (hasAnimation)
            {
                _preview.Sample(Mathf.Repeat(_time, _preview.Duration));
            }

            Render(targetSize);
        }

        private Vector2Int ComputeTargetSize()
        {
            RectTransform rect = _image.rectTransform;
            float rawWidth = Mathf.Abs(rect.rect.width * rect.lossyScale.x);
            float rawHeight = Mathf.Abs(rect.rect.height * rect.lossyScale.y);
            if (rawWidth < 1f || rawHeight < 1f)
            {
                rawWidth = Mathf.Max(64f, Mathf.Abs(rect.sizeDelta.x));
                rawHeight = Mathf.Max(64f, Mathf.Abs(rect.sizeDelta.y));
            }

            float maxEdge = _nativeTitle ? SystemInfo.maxTextureSize : _book ? 1024f : 512f;
            float maxCurrent = Mathf.Max(rawWidth, rawHeight);
            if (maxCurrent > maxEdge)
            {
                float scale = maxEdge / maxCurrent;
                rawWidth *= scale;
                rawHeight *= scale;
            }
            else if (maxCurrent < 64f)
            {
                float scale = 64f / Mathf.Max(1f, maxCurrent);
                rawWidth *= scale;
                rawHeight *= scale;
            }

            int width = Mathf.Clamp(Mathf.RoundToInt(rawWidth), 32, (int)maxEdge);
            int height = Mathf.Clamp(Mathf.RoundToInt(rawHeight), 32, (int)maxEdge);
            return new Vector2Int(width, height);
        }

        private void ConfigureNativeTitleProjection()
        {
            // Use the original 800x600/S80 client as the reference, then let
            // the existing menu viewport fit the complete image to its safe area.
            // Mixing physical-client dx/dy with that fit clips widescreen titles.
            const float halfWidth = 80f / 20f;
            float x = 2f * 33 / NativeMenuView.LogicalWidth - 1f;
            float y = 1f - 2f * 103 / NativeMenuView.LogicalHeight;
            var center = new Vector3(halfWidth * x, -halfWidth * y, 0);
            _preview.SetFixedOrthographicCamera(center + new Vector3(0, 0, 80), center, Vector3.up,
                halfWidth * NativeMenuView.LogicalHeight / NativeMenuView.LogicalWidth,
                NativeMenuView.LogicalWidth / NativeMenuView.LogicalHeight, 2.5f, 300f);
        }

        private void Render(Vector2Int size)
        {
            _lastSize = size;
            _image.texture = _preview.RenderIsolated(size.x, size.y);
        }

        // A page is deactivated immediately; release its isolated camera before deferred Destroy.
        private void OnDisable()
        {
            Release();
        }

        private void OnDestroy()
        {
            Release();
        }

        private void CleanupFailedCreation(bool destroyImage)
        {
            enabled = false;
            RawImage image = _image;
            Release();
            if (destroyImage && image != null)
            {
                image.enabled = false;
                image.texture = null;
                image.Destroy();
            }

            _image = null;
            this.Destroy();
        }

        private void Release()
        {
            if (_image != null)
            {
                _image.texture = null;
            }

            _preview?.Dispose();
            _preview = null;
            _lastSize = default;
        }
    }
}
