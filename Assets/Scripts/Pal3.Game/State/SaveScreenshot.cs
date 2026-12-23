// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using Engine.Logging;
    using UnityEngine;
    using UnityEngine.Experimental.Rendering;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using Object = UnityEngine.Object;
    using Camera = UnityEngine.Camera;

    internal static class SaveScreenshot
    {
        internal const int Size = 192;
        internal const int MaximumBytes = 128 * 1024;
        private const int MaximumDimension = 512;

        internal static bool IsValid(byte[] data)
        {
            if (data == null)
                return true; // Earlier v2 saves have no screenshot.
            if (data.Length is < 12 or > MaximumBytes || data[0] != 0xFF || data[1] != 0xD8 ||
                data[^2] != 0xFF || data[^1] != 0xD9)
                return false;
            int offset = 2;
            while (offset + 3 < data.Length)
            {
                if (data[offset++] != 0xFF)
                    return false;
                while (offset < data.Length && data[offset] == 0xFF)
                    offset++;
                if (offset + 2 >= data.Length)
                    return false;
                int marker = data[offset++];
                if (marker is 0xDA or 0xD9)
                    return false;
                int length = (data[offset] << 8) | data[offset + 1];
                if (length < 2 || length > data.Length - offset - 2)
                    return false;
                if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
                {
                    if (length < 8)
                        return false;
                    int height = (data[offset + 3] << 8) | data[offset + 4];
                    int width = (data[offset + 5] << 8) | data[offset + 6];
                    return width is > 0 and <= MaximumDimension && height is > 0 and <= MaximumDimension;
                }
                offset += length;
            }
            return false;
        }

        internal static byte[] CaptureScene(Camera camera) => Capture(camera, Size, Size, false);

#if PAL3A
        internal static byte[] CaptureTaskPicture(Camera camera) => Capture(camera, 160, 120, true);
#endif

        // Retain just the square preview until Metal has copied its pixels. A
        // manual read, pause or exit can still finish this exact frame immediately.
        internal sealed class AutoSavePreview
        {
            private RenderTexture _thumbnail;
            private AsyncGPUReadbackRequest _request;
            private byte[] _bytes;

            internal AutoSavePreview(Camera camera)
            {
                _bytes = Capture(camera, Size, Size, false, this) ?? _bytes;
            }

            internal bool TryBegin(RenderTexture thumbnail)
            {
                if (!SystemInfo.supportsAsyncGPUReadback ||
                    !SystemInfo.IsFormatSupported(thumbnail.graphicsFormat, GraphicsFormatUsage.ReadPixels))
                    return false;

                _thumbnail = thumbnail;
                try
                {
                    _request = AsyncGPUReadback.Request(thumbnail, 0, Complete);
                    return true;
                }
                catch (Exception error) when (error is UnityException or InvalidOperationException or ArgumentException or NotSupportedException)
                {
                    _thumbnail = null;
                    return false;
                }
            }

            private void Complete(AsyncGPUReadbackRequest request)
            {
                if (_thumbnail == null)
                    return;
                try
                {
                    _bytes = EncodeWithFallback(() => EncodeReadback(request), () => ReadThumbnail(_thumbnail));
                }
                finally
                {
                    RenderTexture.ReleaseTemporary(_thumbnail);
                    _thumbnail = null;
                }
            }

            private byte[] EncodeReadback(AsyncGPUReadbackRequest request)
            {
                if (request.hasError)
                    return null;

                using var jpeg = ImageConversion.EncodeNativeArrayToJPG(request.GetData<byte>(),
                    _thumbnail.graphicsFormat, Size, Size, 0, 90);
                return jpeg.ToArray();
            }

            // IsValid(null) is allowed for old saves, but a missing preview
            // here should retry from the same frame before the texture is released.
            internal static byte[] EncodeWithFallback(Func<byte[]> readback, Func<byte[]> readPixels)
            {
                return TryEncode(readback) ?? TryEncode(readPixels);
            }

            private static byte[] TryEncode(Func<byte[]> encode)
            {
                try
                {
                    byte[] bytes = encode();
                    return IsValid(bytes) ? bytes : null;
                }
                catch (Exception error) when (error is UnityException or InvalidOperationException or ArgumentException or NotSupportedException)
                {
                    EngineLogger.LogWarning($"Unable to encode automatic save screenshot: {error.Message}");
                    return null;
                }
            }

            internal bool Finish(GameSaveSnapshot snapshot, bool wait)
            {
                if (_thumbnail != null)
                {
                    if (!wait)
                        return false;
                    _request.WaitForCompletion();
                    Complete(_request);
                }

                snapshot.Screenshot = _bytes;
                return true;
            }
        }

        private static byte[] ReadThumbnail(RenderTexture thumbnail)
        {
            RenderTexture previous = RenderTexture.active;
            Texture2D image = null;
            try
            {
                RenderTexture.active = thumbnail;
                image = new Texture2D(thumbnail.width, thumbnail.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, thumbnail.width, thumbnail.height), 0, 0);
                byte[] bytes = image.EncodeToJPG(90);
                return IsValid(bytes) ? bytes : null;
            }
            finally
            {
                RenderTexture.active = previous;
                if (image != null)
                    Object.Destroy(image);
            }
        }

        private static byte[] Capture(Camera camera, int width, int height, bool centerCrop, AutoSavePreview pending = null)
        {
            if (camera == null || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return null;
            RenderTexture previous = RenderTexture.active;
            RenderTexture scene = null, thumbnail = null;
            try
            {
                // Render only the world camera: overlay menus and the HUD never enter the save.
                int sceneWidth = Mathf.Clamp(Mathf.RoundToInt(height * camera.aspect), 16, height * 4);
                scene = RenderTexture.GetTemporary(sceneWidth, height, 24, RenderTextureFormat.ARGB32);
                thumbnail = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
                if (GraphicsSettings.currentRenderPipeline != null)
                    RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = scene });
                else
                {
                    RenderTexture target = camera.targetTexture;
                    try
                    {
                        camera.targetTexture = scene;
                        camera.Render();
                    }
                    finally
                    {
                        camera.targetTexture = target;
                    }
                }
                // Preserve the native square save preview. Task frames use an undistorted 4:3 crop.
                if (centerCrop)
                {
                    float ratio = (float)width / sceneWidth;
                    var scale = new Vector2(Mathf.Min(1, ratio), Mathf.Min(1, 1 / ratio));
                    Graphics.Blit(scene, thumbnail, scale, (Vector2.one - scale) * .5f);
                }
                else
                    Graphics.Blit(scene, thumbnail);
                if (pending != null && pending.TryBegin(thumbnail))
                {
                    thumbnail = null;
                    return null;
                }
                return ReadThumbnail(thumbnail);
            }
            catch (Exception exception) when (exception is UnityException or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                // A missing graphics capability must never prevent saving game progress.
                EngineLogger.LogWarning($"Unable to capture save screenshot: {exception.Message}");
                return null;
            }
            finally
            {
                RenderTexture.active = previous;
                if (scene != null)
                    RenderTexture.ReleaseTemporary(scene);
                if (thumbnail != null)
                    RenderTexture.ReleaseTemporary(thumbnail);
            }
        }

        internal static Texture2D Decode(byte[] data)
        {
            if (data == null || !IsValid(data))
                return null;
            var image = new Texture2D(2, 2, TextureFormat.RGB24, false) { hideFlags = HideFlags.DontSave };
            try
            {
                if (ImageConversion.LoadImage(image, data, markNonReadable: true))
                    return image;
            }
            catch (UnityException)
            {
                // A corrupt optional preview does not break the save menu.
            }
            Destroy(image);
            return null;
        }

        internal static void Destroy(Texture2D image)
        {
            if (Application.isPlaying)
                Object.Destroy(image);
            else
                Object.DestroyImmediate(image);
        }

        internal static string OriginalSidecarName(string archiveName)
        {
            string stem = Path.GetFileNameWithoutExtension(archiveName);
            int prefixLength = stem != null && stem.StartsWith("pal3a", StringComparison.OrdinalIgnoreCase) ? 5 : 3;
            if (stem == null || !stem.StartsWith("pal", StringComparison.OrdinalIgnoreCase) ||
                !int.TryParse(stem[prefixLength..], NumberStyles.None, CultureInfo.InvariantCulture, out int slot) || slot is < 0 or > 999)
                return null;
            // Both native titles use Save/PAL3_%04d.JPG.
            return $"PAL3_{slot:0000}.JPG";
        }

        internal readonly struct SelectedOriginalArchive
        {
            internal readonly string ArchivePath;
            internal readonly string ScreenshotPath;

            internal SelectedOriginalArchive(string archivePath, string screenshotPath)
            {
                ArchivePath = archivePath;
                ScreenshotPath = screenshotPath;
            }
        }

        internal static bool MatchesOriginalArchive(string archiveName, string pictureName)
        {
            if (string.IsNullOrEmpty(archiveName) || string.IsNullOrEmpty(pictureName) || !IsPictureName(pictureName))
                return false;
            string stem = Path.GetFileNameWithoutExtension(pictureName);
            string native = OriginalSidecarName(archiveName);
            return native != null && string.Equals(stem, Path.GetFileNameWithoutExtension(native), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(stem, Path.GetFileNameWithoutExtension(archiveName), StringComparison.OrdinalIgnoreCase);
        }

        internal static bool SelectOriginalDocuments(string[] paths, Func<string, string> filename,
            out string archive, out string picture)
        {
            archive = picture = null;
            if (paths == null || paths.Length is < 1 or > 2 ||
                !SelectOriginalDocumentBatch(paths, filename, out SelectedOriginalArchive[] selected) ||
                selected.Length != 1)
                return false;
            archive = selected[0].ArchivePath;
            picture = selected[0].ScreenshotPath;
            return true;
        }

        internal static bool SelectOriginalDocumentBatch(string[] paths, Func<string, string> filename,
            out SelectedOriginalArchive[] archives)
        {
            archives = null;
            if (paths == null || paths.Length == 0 || filename == null)
                return false;
            var archiveEntries = new List<(string Path, string Name)>();
            var pictureEntries = new List<(string Path, string Name)>();
            foreach (string path in paths)
            {
                if (string.IsNullOrEmpty(path))
                    return false;
                string name = filename(path);
                if (string.IsNullOrEmpty(name))
                    return false;
                string extension = Path.GetExtension(name);
                if (string.Equals(extension, ".arc", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".save", StringComparison.OrdinalIgnoreCase))
                    archiveEntries.Add((path, name));
                else if (IsPictureName(name))
                    pictureEntries.Add((path, name));
                else
                    return false;
            }
            if (archiveEntries.Count == 0)
                return false;
            var matchedPictures = new string[archiveEntries.Count];
            foreach ((string picPath, string picName) in pictureEntries)
            {
                int matchedIndex = -1;
                int matchCount = 0;
                int sameDirIndex = -1;
                int sameDirCount = 0;
                string picDirectory = TryGetParentDirectory(picPath);
                for (int index = 0; index < archiveEntries.Count; index++)
                {
                    if (!MatchesOriginalArchive(archiveEntries[index].Name, picName))
                        continue;
                    matchedIndex = index;
                    matchCount++;
                    if (picDirectory != null && string.Equals(picDirectory,
                        TryGetParentDirectory(archiveEntries[index].Path), StringComparison.Ordinal))
                    {
                        sameDirIndex = index;
                        sameDirCount++;
                    }
                }
                int targetIndex = matchCount == 1 ? matchedIndex : (sameDirCount == 1 ? sameDirIndex : -1);
                if (targetIndex < 0 || matchedPictures[targetIndex] != null)
                    return false;
                matchedPictures[targetIndex] = picPath;
            }
            archives = new SelectedOriginalArchive[archiveEntries.Count];
            for (int index = 0; index < archiveEntries.Count; index++)
                archives[index] = new SelectedOriginalArchive(archiveEntries[index].Path, matchedPictures[index]);
            return true;
        }

        private static string TryGetParentDirectory(string path)
        {
            try
            {
                return Path.GetDirectoryName(Path.GetFullPath(path));
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;
            }
        }

        private static bool IsPictureName(string name)
        {
            string extension = Path.GetExtension(name);
            return string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase);
        }

        internal static byte[] ReadOptional(Func<byte[]> read)
        {
            try
            {
                byte[] bytes = read();
                return IsValid(bytes) ? bytes : null;
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or AndroidJavaException)
            {
                // An unreadable optional preview must not discard the archive's progress.
                return null;
            }
        }

        internal static byte[] ReadFile(string path)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length > MaximumBytes)
                    return null;
                using var reader = new BinaryReader(stream);
                byte[] bytes = reader.ReadBytes((int)stream.Length);
                return IsValid(bytes) ? bytes : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }

        internal static byte[] ReadOriginalSidecar(string archivePath)
        {
            try
            {
                string directory = Path.GetDirectoryName(Path.GetFullPath(archivePath));
                string native = OriginalSidecarName(archivePath);
                string renamed = Path.GetFileNameWithoutExtension(archivePath);
                string[] files = Directory.GetFiles(directory).Where(IsPictureName).ToArray();
                string path = files.FirstOrDefault(file => native != null &&
                    string.Equals(Path.GetFileNameWithoutExtension(file), Path.GetFileNameWithoutExtension(native), StringComparison.OrdinalIgnoreCase)) ??
                    files.FirstOrDefault(file => string.Equals(Path.GetFileNameWithoutExtension(file), renamed, StringComparison.OrdinalIgnoreCase));
                if (path == null)
                    return null;
                return ReadFile(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        }
    }
}
