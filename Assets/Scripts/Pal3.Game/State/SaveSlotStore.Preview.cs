// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.IO;
#if PAL3A
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
#endif

    internal sealed partial class SaveSlotStore
    {
        // Optional, local display image, keyed by the checksum of the exact payload shown in the list.
        // Missing, stale or interrupted sidecars just leave the embedded thumbnail in use.
        internal byte[] ReadDisplayPreview(int slot, bool backup, string checksum) =>
            ReadDisplayPreview(GetSlotPath(slot) + (backup ? ".bak.preview" : ".preview"), checksum);

#if PAL3A
        // A journal travels with its small pictures. All slots on this device share the optional large images.
        private static readonly Dictionary<string, Task<byte[]>> PendingTaskPictures = new();

        private static string TaskPreviewFolder => Path.Combine(UnityEngine.Application.temporaryCachePath, "TaskPictures");

        internal static Task<byte[]> ReadTaskPreview(byte[] thumbnail)
        {
            string key = GetHash(thumbnail);
            if (PendingTaskPictures.TryGetValue(key, out var pending))
                return pending;
            string path = Path.Combine(TaskPreviewFolder, key + ".preview");
            return Task.Run(() => ReadDisplayPreview(path, key));
        }

        internal static async Task StoreTaskPreview(byte[] thumbnail, Task<byte[]> encoding)
        {
            string key = GetHash(thumbnail);
            PendingTaskPictures[key] = encoding;
            try
            {
                byte[] image = await encoding;
                if (image == null)
                    return;
                string folder = TaskPreviewFolder;
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(folder);
                    UpdateDisplayPreview(Path.Combine(folder, key), key, image, false);
                    // Different slots and backups can share a picture. Evict only by cache size.
                    long remaining = 256L * 1024 * 1024;
                    foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.preview").OrderByDescending(f => f.LastWriteTimeUtc))
                    {
                        remaining -= file.Length;
                        if (remaining < 0)
                            file.Delete();
                    }
                });
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Engine.Logging.EngineLogger.LogWarning($"Unable to cache task preview: {error.Message}");
            }
            finally
            {
                if (PendingTaskPictures.TryGetValue(key, out var pending) && pending == encoding)
                    PendingTaskPictures.Remove(key);
            }
        }
#endif

        private static byte[] ReadDisplayPreview(string path, string checksum)
        {
            if (checksum == null)
                return null;
            try
            {
                if (!File.Exists(path))
                    return null;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                long length = stream.Length - HashLength;
                if (length <= 0 || length > SaveScreenshot.MaximumPreviewBytes)
                    return null;
                using var reader = new BinaryReader(stream);
                if (System.Text.Encoding.ASCII.GetString(reader.ReadBytes(HashLength)) != checksum)
                    return null;
                byte[] image = reader.ReadBytes((int)length);
                return image.Length == length ? image : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static void UpdateDisplayPreview(string path, string checksum, byte[] image, bool rotate)
        {
            string primary = path + ".preview";
            string backup = path + ".bak.preview";
            try
            {
                if (rotate && File.Exists(primary))
                {
                    if (File.Exists(backup))
                        File.Replace(primary, backup, null);
                    else
                        File.Move(primary, backup);
                }
                else if (rotate || checksum == null)
                    File.Delete(backup);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Engine.Logging.EngineLogger.LogWarning($"Unable to rotate save preview: {error.Message}");
            }

            try
            {
                if (image == null)
                    File.Delete(primary);
                else
                    Publish(primary, Utf8.GetBytes(checksum), image);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // The game save has already committed. Preview failure must not retry that write.
                Engine.Logging.EngineLogger.LogWarning($"Unable to update save preview: {error.Message}");
            }
        }
    }
}
