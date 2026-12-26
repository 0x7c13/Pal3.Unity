// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.IO;

    internal sealed partial class SaveSlotStore
    {
        // Optional, local display image, keyed by the checksum of the exact payload shown in the list.
        // Missing, stale or interrupted sidecars just leave the embedded thumbnail in use.
        internal byte[] ReadDisplayPreview(int slot, bool backup, string checksum)
        {
            if (checksum == null)
                return null;
            string path = GetSlotPath(slot) + (backup ? ".bak.preview" : ".preview");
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
