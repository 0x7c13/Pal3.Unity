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
    using System.Threading;
    using System.Threading.Tasks;
    using Engine.Logging;
    using UnityEngine;
    using UnityEngine.Experimental.Rendering;
    using UnityEngine.Rendering;
    using Rendering;
    using Object = UnityEngine.Object;
    using Camera = UnityEngine.Camera;

    internal static class SaveScreenshot
    {
        // Keep the square on-disk layout shared with the original menus.
        internal const int Size = 192;
        private const int PreviewLongEdge = 2560;
        private const int PreviewJpegQuality = 75;
        private const int ThumbnailJpegQuality = 90;
        internal const int MaximumPreviewBytes = 12 * 1024 * 1024;
        internal const int MaximumBytes = 128 * 1024;
        private const int MaximumDimension = 512;

        private static bool IsGraphicsError(Exception error) =>
            error is UnityException or InvalidOperationException or ArgumentException or NotSupportedException;

        internal static bool IsValid(byte[] data) => IsValid(data, false);

        private static bool IsValid(byte[] data, bool display)
        {
            if (data == null)
                return true; // Earlier v2 saves have no screenshot.
            if (data.Length < 12 || data.Length > (display ? MaximumPreviewBytes : MaximumBytes) || data[0] != 0xFF || data[1] != 0xD8 ||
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
                    int limit = display ? Math.Min(PreviewLongEdge, SystemInfo.maxTextureSize) : MaximumDimension;
                    return width > 0 && height > 0 && width <= limit && height <= limit;
                }
                offset += length;
            }
            return false;
        }

        internal static byte[] CaptureScene(Camera camera) => Capture(camera, Size, Size);

#if PAL3A
        internal const int MaximumTaskPictureBytes = 32 * 1024;

        internal static byte[] CaptureTaskPicture(Camera camera, bool remember = true) =>
            Capture(camera, 320, 240, budget: MaximumTaskPictureBytes, taskPreview: remember);

        private static async Task<byte[]> FinishTaskPreview(PendingImage pending)
        {
            while (!pending.Finish(false))
                await Task.Yield();
            return pending.Bytes;
        }
#endif

        // Bound the render target itself, before readback and JPEG encoding.
        private static Vector2Int PreviewSize()
        {
            int width = Screen.width;
            int height = Screen.height;
            int limit = Math.Min(PreviewLongEdge, SystemInfo.maxTextureSize);
            int longest = Mathf.Max(width, height);
            if (longest <= limit)
                return new Vector2Int(width, height);
            float scale = (float)limit / longest;
            return new Vector2Int(Mathf.Max(1, Mathf.RoundToInt(width * scale)),
                Mathf.Max(1, Mathf.RoundToInt(height * scale)));
        }

        internal static RenderTexture CurrentView(Camera camera, int downsample = 1)
        {
            if (camera == null || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return null;
            RenderTexture target = null;
            try
            {
                var size = PreviewSize();
                target = new RenderTexture(Mathf.Max(1, size.x / downsample), Mathf.Max(1, size.y / downsample), 24, RenderTextureFormat.ARGB32);
                WorldSnapshotRenderer.Capture(camera, target);
                return target;
            }
            catch (Exception error) when (IsGraphicsError(error))
            {
                Object.Destroy(target);
                EngineLogger.LogWarning($"Unable to capture current view: {error.Message}");
                return null;
            }
        }

        internal static void CaptureSave(Camera camera, GameSaveSnapshot snapshot, RenderTexture currentView)
        {
            Capture(camera, Size, Size, snapshot: snapshot, currentView: currentView);
        }

        internal sealed class AutoSavePreview
        {
            private readonly PendingImage _small = new(false);
            private readonly PendingImage _large = new(true);

            internal AutoSavePreview(Camera camera)
            {
                Capture(camera, Size, Size, this);
            }

            internal bool TryBegin(RenderTexture thumbnail) => _small.TryBegin(thumbnail);

            internal void CaptureBoth(ref RenderTexture thumbnail, ref RenderTexture scene)
            {
                _small.Capture(ref thumbnail);
                _large.Capture(ref scene);
            }

            internal bool Finish(GameSaveSnapshot snapshot, bool wait)
            {
                if (!_small.Finish(wait) || !_large.Finish(wait))
                    return false;
                snapshot.Screenshot = _small.Bytes;
                snapshot.FullPreview = _large.Bytes;
                return true;
            }

            internal static byte[] EncodeWithFallback(Func<byte[]> readback, Func<byte[]> readPixels, bool display = false)
            {
                return TryEncode(readback) ?? TryEncode(readPixels);

                byte[] TryEncode(Func<byte[]> encode)
                {
                    try
                    {
                        var bytes = encode();
                        return IsValid(bytes, display) ? bytes : null;
                    }
                    catch (Exception error) when (IsGraphicsError(error))
                    {
                        EngineLogger.LogWarning($"Unable to encode automatic save screenshot: {error.Message}");
                        return null;
                    }
                }
            }
        }

        private sealed class PendingImage
        {
            private readonly bool _display;
            private RenderTexture _thumbnail;
            private AsyncGPUReadbackRequest _request;
            private Task<byte[]> _encoding;

            internal byte[] Bytes
            {
                get; private set;
            }

            internal PendingImage(bool display) => _display = display;

            internal void Capture(ref RenderTexture image)
            {
                if (TryBegin(image))
                    image = null;
                else
                    Bytes = ReadThumbnail(image, _display);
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
                catch (Exception error) when (IsGraphicsError(error))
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
                    if (_display && !request.hasError)
                    {
                        // The readback expires after this callback. Only owned pixels and
                        // plain values may cross to the encoder, never the request or RT.
                        var pixels = request.GetData<byte>().ToArray();
                        var format = _thumbnail.graphicsFormat;
                        uint width = (uint)_thumbnail.width;
                        uint height = (uint)_thumbnail.height;
                        _encoding = Task.Run(() => ImageConversion.EncodeArrayToJPG(pixels, format, width, height, 0, PreviewJpegQuality));
                    }
                    else
                        Bytes = AutoSavePreview.EncodeWithFallback(() => EncodeReadback(request), () => ReadThumbnail(_thumbnail, _display), _display);
                }
                catch (Exception error) when (IsGraphicsError(error))
                {
                    // The embedded thumbnail is independent. Avoid a second full-size readback here.
                    EngineLogger.LogWarning($"Unable to read automatic save preview: {error.Message}");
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
                    _thumbnail.graphicsFormat, (uint)_thumbnail.width, (uint)_thumbnail.height, 0, ThumbnailJpegQuality);
                return jpeg.ToArray();
            }

            internal bool Finish(bool wait)
            {
                if (_thumbnail != null)
                {
                    if (!wait)
                        return false;
                    try
                    {
                        _request.WaitForCompletion();
                        Complete(_request);
                    }
                    catch (Exception error) when (IsGraphicsError(error))
                    {
                        // A pending callback still owns the temporary target. Saving
                        // progress must not depend on a successful GPU flush.
                        EngineLogger.LogWarning($"Unable to finish automatic save screenshot: {error.Message}");
                    }
                }

                if (_encoding != null)
                {
                    if (!wait && !_encoding.IsCompleted)
                        return false;
                    try
                    {
                        var data = _encoding.GetAwaiter().GetResult();
                        if (IsValid(data, true))
                            Bytes = data;
                    }
                    catch (Exception error) when (IsGraphicsError(error))
                    {
                        EngineLogger.LogWarning($"Unable to encode automatic save preview: {error.Message}");
                    }
                    _encoding = null;
                }
                return true;
            }
        }

        internal static Rect CenterCrop(Texture source, float width, float height)
        {
            float ratio = width * source.height / (height * source.width);
            var scale = new Vector2(Mathf.Min(1, ratio), Mathf.Min(1, 1 / ratio));
            return new Rect((Vector2.one - scale) * .5f, scale);
        }

        private static byte[] ReadThumbnail(RenderTexture thumbnail, bool display = false, int budget = MaximumBytes)
        {
            // Binding a lost target would allocate a new, empty image.
            if (!thumbnail.IsCreated())
                return null;
            RenderTexture previous = RenderTexture.active;
            Texture2D image = null;
            try
            {
                RenderTexture.active = thumbnail;
                image = new Texture2D(thumbnail.width, thumbnail.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, thumbnail.width, thumbnail.height), 0, 0);
                byte[] bytes = image.EncodeToJPG(display || budget < MaximumBytes ? PreviewJpegQuality : ThumbnailJpegQuality);
                if (!display && bytes.Length > budget)
                    bytes = image.EncodeToJPG(45);
                return IsValid(bytes, display) ? bytes : null;
            }
            finally
            {
                RenderTexture.active = previous;
                if (image != null)
                    Destroy(image);
            }
        }

        private static byte[] Capture(Camera camera, int width, int height, AutoSavePreview pending = null,
            GameSaveSnapshot snapshot = null, RenderTexture currentView = null, int budget = MaximumBytes, bool taskPreview = false)
        {
            if (camera == null || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return null;
            RenderTexture previous = RenderTexture.active;
            RenderTexture scene = null, thumbnail = null;
            try
            {
                // Render only the world camera: overlay menus and the HUD never enter the save.
                // The paused browser lends its world image for this synchronous capture only.
                scene = currentView;
                if (scene == null)
                {
                    var size = pending != null || snapshot != null || taskPreview ? PreviewSize() :
                        new Vector2Int(Mathf.Clamp(Mathf.RoundToInt(height * camera.aspect), 16, height * 4), height);
                    scene = RenderTexture.GetTemporary(size.x, size.y, 24, RenderTextureFormat.ARGB32);
                    WorldSnapshotRenderer.Capture(camera, scene);
                }
                thumbnail = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
                // Center crop without stretching the world into the square thumbnail.
                var crop = CenterCrop(scene, width, height);
                Graphics.Blit(scene, thumbnail, crop.size, crop.position);
                if (pending != null)
                {
                    pending.CaptureBoth(ref thumbnail, ref scene);
                    return null;
                }
                byte[] small = ReadThumbnail(thumbnail, budget: budget);
                if (snapshot != null)
                {
                    snapshot.Screenshot = small;
                    snapshot.FullPreview = ReadThumbnail(scene, true);
                }
#if PAL3A
                // Only the small, portable JPEG counts against the save file limit. The large image
                // uses the same render, async readback and JPEG quality as the auto-save preview.
                if (taskPreview && small is { Length: <= MaximumTaskPictureBytes })
                {
                    var preview = new PendingImage(true);
                    try
                    {
                        preview.Capture(ref scene);
                        _ = SaveSlotStore.StoreTaskPreview(small, FinishTaskPreview(preview));
                    }
                    catch (Exception error) when (IsGraphicsError(error))
                    {
                        EngineLogger.LogWarning($"Unable to capture task preview: {error.Message}");
                    }
                }
#endif
                return small;
            }
            catch (Exception exception) when (IsGraphicsError(exception))
            {
                // A missing graphics capability must never prevent saving game progress.
                EngineLogger.LogWarning($"Unable to capture save screenshot: {exception.Message}");
                return null;
            }
            finally
            {
                RenderTexture.active = previous;
                if (scene != null && scene != currentView)
                    RenderTexture.ReleaseTemporary(scene);
                if (thumbnail != null)
                    RenderTexture.ReleaseTemporary(thumbnail);
            }
        }

        internal static Texture2D Decode(byte[] data) => Decode(data, false);

        internal static Texture2D Decode(byte[] data, bool display)
        {
            if (data == null || !IsValid(data, display))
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
            out SelectedOriginalArchive[] archives, CancellationToken token = default)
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
                if (IsArchiveName(name))
                {
                    if (archiveEntries.Count >= OriginalSaveFolder.MaximumArchives)
                        return false;
                    archiveEntries.Add((path, name));
                }
                else if (IsPictureName(name))
                    pictureEntries.Add((path, name));
                else
                    return false;
            }
            if (archiveEntries.Count == 0 || pictureEntries.Count > archiveEntries.Count)
                return false;
            // Resolve both native and renamed sidecars without parsing every archive for each picture.
            var byStem = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            void Index(string name, int index)
            {
                string stem = Path.GetFileNameWithoutExtension(name);
                if (!byStem.TryGetValue(stem, out var indices))
                    byStem.Add(stem, indices = new List<int>(1));
                indices.Add(index);
            }

            if (pictureEntries.Count > 0)
            {
                for (int i = 0; i < archiveEntries.Count; i++)
                {
                    string name = archiveEntries[i].Name;
                    Index(name, i);
                    if (OriginalSidecarName(name) is { } native)
                        Index(native, i);
                }
            }

            var matchedPictures = new string[archiveEntries.Count];
            foreach ((string picPath, string picName) in pictureEntries)
            {
                token.ThrowIfCancellationRequested();
                if (!byStem.TryGetValue(Path.GetFileNameWithoutExtension(picName), out var candidates))
                    return false;
                int targetIndex = candidates[0];
                if (candidates.Count > 1)
                {
                    string directory = TryGetParentDirectory(picPath);
                    targetIndex = -1;
                    foreach (int index in candidates)
                    {
                        if (directory == null || directory != TryGetParentDirectory(archiveEntries[index].Path))
                            continue;
                        if (targetIndex >= 0)
                            return false;
                        targetIndex = index;
                    }
                }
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

        internal static bool IsArchiveName(string name) =>
            name.EndsWith(".arc", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".save", StringComparison.OrdinalIgnoreCase);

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
