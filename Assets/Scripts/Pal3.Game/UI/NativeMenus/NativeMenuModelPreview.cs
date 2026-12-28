// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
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
        private bool _ownsImage;
        private Vector2Int _lastSize;
        private float _time;
        private float _rotationSpeed;
        private float _baseYaw;
        private float _pitch;
        private bool _freezeAtEnd;
        private bool _book;
        private bool _nativeTitle;
        private bool _supersampleSword;
        private (Rect Viewport, float HalfWidth, float OriginY)? _swordProjection;

        internal static bool TryCreate(
            GameResourceProvider resources,
            NativeMenuArt art,
            string path,
            RectTransform host,
            float rotationSpeed = 24,
            bool freezeAtEnd = false,
            string textureOverride = null,
            bool book = false,
            bool nativeTitle = false,
            (Rect Viewport, float HalfWidth, float OriginY)? swordProjection = null, int? purifiedFaces = null)
        {
            if (resources == null || art == null || string.IsNullOrWhiteSpace(path) || host == null)
            {
                return false;
            }

            var component = host.gameObject.AddComponent<NativeMenuModelPreview>();
            return component.Initialize(resources, art, path, textureOverride, rotationSpeed, freezeAtEnd,
                book, nativeTitle, swordProjection, purifiedFaces);
        }

        internal static bool TryCreateItem(GameResourceProvider resources, NativeMenuArt art, string path,
            RectTransform host, string textureOverride)
        {
            if (resources == null || art == null || string.IsNullOrWhiteSpace(path) || host == null)
                return false;
            var component = host.gameObject.AddComponent<NativeMenuModelPreview>();
            return component.Initialize(resources, art, path, textureOverride, itemAttempt: 0);
        }

        private static readonly float[] RetryDelays = { .125f, .25f, .5f, 1f, 2f };

        internal static double RetryDelay(int attempt) =>
            attempt < RetryDelays.Length ? RetryDelays[attempt] : double.PositiveInfinity;

        private System.Collections.IEnumerator RetryItem(GameResourceProvider resources, NativeMenuArt art,
            string path, string textureOverride, int attempt)
        {
            yield return new WaitForSecondsRealtime(RetryDelays[attempt]);
            Initialize(resources, art, path, textureOverride, itemAttempt: attempt + 1);
        }

        private bool Initialize(GameResourceProvider resources, NativeMenuArt art, string path,
            string textureOverride, float rotationSpeed = 24, bool freezeAtEnd = false, bool book = false,
            bool nativeTitle = false, (Rect Viewport, float HalfWidth, float OriginY)? swordProjection = null,
            int? purifiedFaces = null, int itemAttempt = -1)
        {
            bool loadingModel = true;
            try
            {
                ResourceCatalog catalog = art.Models;
                ResourceEntry entry = catalog?.Find(path);
                if (entry == null)
                {
                    CleanupFailedCreation();
                    return false;
                }

                object decoded = ResourceFormats.Read(entry, catalog.Read(entry), resources.Codepage);
                string resolvedTextureOverride = ResolveTextureOverride(catalog, entry.Path, textureOverride);

                _preview = ResourceModelPreview.CreateUnscaledPreview(catalog);
                _preview.Load(entry, decoded, resolvedTextureOverride);
                loadingModel = false;
                // The crystal shares the sword projection but has no blade faces.
                if (swordProjection.HasValue && purifiedFaces is int faces)
                {
                    _supersampleSword = true;
                    if (faces != 0)
                        ApplySwordMarkings(_preview, faces);
                }

                _rotationSpeed = book || nativeTitle ? 0f : rotationSpeed;
                _freezeAtEnd = freezeAtEnd || book || nativeTitle;
                _book = book;
                _nativeTitle = nativeTitle;
                _swordProjection = swordProjection;
                _baseYaw = DefaultPreviewYaw;
                _pitch = DefaultPreviewPitch;

                if (_freezeAtEnd && _preview.Duration > 0f)
                {
                    _preview.Sample(_preview.Duration);
                }

                _image = gameObject.GetComponent<RawImage>();
                if (_image == null)
                {
                    _image = gameObject.AddComponent<RawImage>();
                    _ownsImage = true;
                }

                _image.raycastTarget = false;

                Vector2Int targetSize = ComputeTargetSize();
                if (nativeTitle)
                {
                    ConfigureNativeTitleProjection();
                }
                else if (book)
                {
                    _preview.FrameOrthographicFront(JusticeBookTiltXDegrees, JusticeBookFitMargin);
                }
                else if (!swordProjection.HasValue)
                {
                    float aspect = targetSize.x / (float)Mathf.Max(1, targetSize.y);
                    _preview.FrameInitialPerspective(_baseYaw, _pitch, aspect);
                }

                _preview.HideFromRuntimeCameras();
                Render(targetSize);
                return true;
            }
            catch (Exception error) when (itemAttempt >= 0 && isActiveAndEnabled && IsTransientFailure(error))
            {
                Release();
                if (_image != null)
                    _image.enabled = false;
                if (itemAttempt >= RetryDelays.Length)
                {
                    CleanupFailedCreation();
                    return false;
                }

                // The detail panel may keep the same selection indefinitely.
                // Retry on its own host so changing items cancels pending work.
                StartCoroutine(RetryItem(resources, art, path, textureOverride, itemAttempt));
                return true;
            }
            catch (Exception exception) when (IsMissingOrUnsupportedResource(exception) ||
                loadingModel && exception is ArgumentException ||
                _preview == null && exception is InvalidOperationException)
            {
                CleanupFailedCreation();
                return false;
            }
            catch
            {
                CleanupFailedCreation();
                throw;
            }
        }

        internal static bool IsTransientFailure(Exception error) =>
            error is UnityException or InvalidOperationException or UnauthorizedAccessException ||
            error is IOException and not (EndOfStreamException or FileNotFoundException or DirectoryNotFoundException);

        private static bool IsMissingOrUnsupportedResource(Exception exception)
        {
            return exception is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or
                FormatException or OverflowException;
        }

        private static void ApplySwordMarkings(ResourceModelPreview preview, int faces)
        {
            // SwordUI uses five bands on each side of the blade. Both TGA
            // sheets use bottom-up rows, as do Unity's texture pixel APIs.
            const string folder = @"basedata.cpk\ui\GameMainUI\Sword\Data\";
            Texture2D blade = preview.GetTexture(folder + "J131Src.tga");
            if (blade.width != 512 || blade.height != 256 || !blade.isReadable || blade.format != TextureFormat.RGBA32)
                return;

            const string sheetPath = folder + "J131Dst.tga";
            using var sheet = preview.ReadArchivedTga(sheetPath);
            ReadOnlySpan<Color32> source;
            if (sheet != null)
            {
                if (sheet.Width != 128 || sheet.Height != 256)
                    return;
                source = MemoryMarshal.Cast<byte, Color32>(sheet.GetMipData(0).AsSpan());
            }
            else
            {
                // Loose files and DDS overrides still use the model texture loader.
                var marks = preview.GetTexture(sheetPath);
                if (marks.width != 128 || marks.height != 256 || !marks.isReadable || marks.format != TextureFormat.RGBA32)
                    return;
                source = marks.GetPixelData<Color32>(0).AsSpan();
            }

            var destination = blade.GetPixelData<Color32>(0).AsSpan();
            ReadOnlySpan<int> offsets = stackalloc int[] { 0, 35, 60, 86, 111, 135 };
            for (int face = 0; face < 10; face++)
            {
                if ((faces & (1 << face)) == 0)
                    continue;

                int band = face / 2;
                int y = offsets[band];
                int height = offsets[band + 1] - y;
                int x = face % 2 == 0 ? 326 : 69;
                for (int row = y; row < y + height; row++)
                    source.Slice(row * 128, 110).CopyTo(destination.Slice((102 + row) * blade.width + x));
            }
            // The preview owns this texture. Other menus and saves stay untouched.
            blade.Apply(updateMipmaps: false);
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
                if (_lastSize == targetSize && _image.texture is RenderTexture target && target != null && target.IsCreated())
                {
                    return;
                }

                Render(targetSize);
                return;
            }

            _time += Time.unscaledDeltaTime;
            if (hasRotation && !_swordProjection.HasValue)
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
            if (_supersampleSword)
            {
                // Bilinear downsampling smooths the rotating edges without
                // changing the original orthographic framing or other previews.
                rawWidth *= 2f;
                rawHeight *= 2f;
                maxEdge = Mathf.Min(2048, SystemInfo.maxTextureSize);
            }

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
            void PlaceCamera() => _preview.SetFixedOrthographicCamera(center + new Vector3(0, 0, 80), center, Vector3.up,
                halfWidth * NativeMenuView.LogicalHeight / NativeMenuView.LogicalWidth,
                NativeMenuView.LogicalWidth / NativeMenuView.LogicalHeight, 2.5f, 300f);
            PlaceCamera();

            // Some title meshes extend to the left of the native origin. Retain
            // their scale and pose, and pan only enough to keep the whole badge visible.
            Vector2 minimum = new(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 maximum = new(float.NegativeInfinity, float.NegativeInfinity);
            foreach (Renderer renderer in _preview.Root.GetComponentsInChildren<Renderer>())
            {
                Bounds bounds = renderer.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 point = bounds.center + Vector3.Scale(bounds.extents,
                        new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                    Vector2 projected = _preview.ProjectReference(point, 800, 600);
                    minimum = Vector2.Min(minimum, projected);
                    maximum = Vector2.Max(maximum, projected);
                }
            }
            if (float.IsFinite(minimum.x) && float.IsFinite(minimum.y))
            {
                Vector2 offset = new(Mathf.Max(0, 4 - minimum.x), Mathf.Max(0, 4 - minimum.y));
                offset.x = Mathf.Min(offset.x, 796 - maximum.x);
                offset.y = Mathf.Min(offset.y, 596 - maximum.y);
                center += new Vector3(offset.x, offset.y, 0) * (2f * halfWidth / NativeMenuView.LogicalWidth);
                PlaceCamera();
            }
        }

        private void ConfigureSwordProjection(Rect viewport, float nativeHalfWidth, float nativeOriginY)
        {
            // UI3DCtrl scales both origin components by the half-width before the 4:3 projection.
            float halfWidth = nativeHalfWidth / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            float unitsPerPixel = 2 * halfWidth / NativeMenuView.LogicalWidth;
            float originY = NativeMenuView.LogicalHeight / 2 +
                (nativeOriginY - NativeMenuView.LogicalHeight / 2) * NativeMenuView.LogicalWidth / NativeMenuView.LogicalHeight;
            var center = new Vector3(0, (originY - viewport.center.y) * unitsPerPixel, 0);
            Vector3 offset = Quaternion.Euler(0, _time * _rotationSpeed, 0) * new Vector3(0, 0, 80);
            _preview.SetFixedOrthographicCamera(center + offset, center, Vector3.up,
                viewport.height * unitsPerPixel / 2, viewport.width / viewport.height, 2.5f, 300f);
        }

        private void Render(Vector2Int size)
        {
            if (_swordProjection is { } projection)
                ConfigureSwordProjection(projection.Viewport, projection.HalfWidth, projection.OriginY);
            _image.texture = _preview.RenderIsolated(size.x, size.y, Color.clear);
            _image.enabled = _image.texture != null;
            _lastSize = size;
        }

        // A page is deactivated immediately; release its isolated camera before deferred Destroy.
        private void OnDisable()
        {
            StopAllCoroutines();
            Release();
        }

        private void OnDestroy()
        {
            Release();
        }

        private void CleanupFailedCreation()
        {
            enabled = false;
            RawImage image = _image;
            Release();
            if (_ownsImage && image != null)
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
