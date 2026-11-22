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
    using System.Security.Cryptography;
    using System.Text;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;

    internal sealed class SaveSlotStore
    {
        internal const int ManualSlotCount = 5;
        internal const int ReadBufferSize = 64 * 1024;
        private const int MaximumFileBytes = 16 * 1024 * 1024;
        private const string HeaderPrefix = "PAL3SAVE ";
        private const int HashLength = 64;
        private static readonly UTF8Encoding Utf8 = new(false, true);

        private static readonly JsonSerializerSettings JsonSettings = new()
        {
            Culture = CultureInfo.InvariantCulture,
            MaxDepth = 24,
            MissingMemberHandling = MissingMemberHandling.Error,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
        };

        // POSIX record locks are process-wide and can be released by closing another handle.
        private static readonly object SlotLock = new();

        private readonly string _variantRoot;
        private readonly Dictionary<int, string> _unsavedRestoreFailures = new();

        internal SaveSlotStore(string root)
        {
            _variantRoot = Path.Combine(root, GameSaveSnapshot.CurrentGame);
        }

        internal string GetSlotPath(int slot)
        {
            if (slot is < 0 or > ManualSlotCount)
                throw new ArgumentOutOfRangeException(nameof(slot));

            return Path.Combine(_variantRoot, $"slot_{slot}.save");
        }

        internal string GetVisibleSlotPath(int slot)
        {
            lock (SlotLock)
            {
                string current = GetSlotPath(slot);
                if (File.Exists(current))
                    return current;
                if (File.Exists(current + ".bak"))
                    return current + ".bak";
                return null;
            }
        }

        internal (GameSaveSnapshot Snapshot, bool RecoveredBackup) Read(int slot, Func<GameSaveSnapshot, bool> validate) =>
            Read(slot, validate, out _);

        internal (GameSaveSnapshot Snapshot, bool RecoveredBackup) Read(int slot, Func<GameSaveSnapshot, bool> validate,
            out string primaryChecksum)
        {
            primaryChecksum = null;
            if (validate == null)
                throw new ArgumentNullException(nameof(validate));

            lock (SlotLock)
            {
                string path = GetSlotPath(slot);
                GameSaveSnapshot primary = ReadValidated(path, validate, out byte[] contents, out _);
                if (primary != null)
                {
                    primaryChecksum = GetFileChecksum(contents);
                    return (primary, false);
                }

                GameSaveSnapshot backup = ReadValidated(path + ".bak", validate, out _, out _);
                return (backup, backup != null);
            }
        }

        internal void MarkPrimaryRestoreFailed(int slot, string checksum)
        {
            lock (SlotLock)
            {
                _unsavedRestoreFailures[slot] = checksum;
                string path = GetSlotPath(slot);
                try
                {
                    using var writer = OpenWriterLock(path);
                    if (ReadVerifiedPayload(path).File is { } contents && GetFileChecksum(contents) == checksum)
                    {
                        Publish(path + ".restore-failed", Utf8.GetBytes(checksum), Array.Empty<byte>());
                        _unsavedRestoreFailures.Remove(slot);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Engine.Logging.EngineLogger.LogWarning($"Unable to record restore failure for slot {slot}: {exception.Message}");
                }
            }
        }

        internal GameSaveSnapshot ReadBackup(int slot, Func<GameSaveSnapshot, bool> validate)
        {
            lock (SlotLock)
                return ReadValidated(GetSlotPath(slot) + ".bak", validate, out _, out _);
        }

        internal bool Write(int slot, GameSaveSnapshot snapshot, Func<GameSaveSnapshot, bool> validate,
            bool replaceExisting = true)
        {
            if (validate == null)
                throw new ArgumentNullException(nameof(validate));
            if (snapshot == null || !validate(snapshot))
                throw new InvalidDataException("Cannot write an invalid save snapshot.");

            byte[] payload = Utf8.GetBytes(JsonConvert.SerializeObject(snapshot, Formatting.Indented, JsonSettings));
            byte[] header = Utf8.GetBytes(HeaderPrefix + GetHash(payload) + "\n");
            if (payload.Length + header.Length > MaximumFileBytes)
                throw new InvalidDataException("Save exceeds the file size limit.");

            lock (SlotLock)
            {
                string path = GetSlotPath(slot);
                Directory.CreateDirectory(_variantRoot);
                using var writer = OpenWriterLock(path);
                if (!replaceExisting && (File.Exists(path) || File.Exists(path + ".bak")))
                    return false;

                string backup = path + ".bak";
                GameSaveSnapshot primary = ReadValidated(path, validate, out byte[] previous, out bool newerPrimary);
                if (newerPrimary || HasNewerVersion(ReadVerifiedPayload(backup).Payload))
                    throw new InvalidDataException("Cannot replace a save written by a newer version.");

                // Keep the backup if the primary failed validation or scene restoration.
                if (primary != null && !ShouldPreserveBackup(slot, path, previous))
                    Publish(backup, previous, Array.Empty<byte>());

                Publish(path, header, payload);
                _unsavedRestoreFailures.Remove(slot);
                return true;
            }
        }

        private static FileStream OpenWriterLock(string path)
        {
            var writer = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try
            {
                // Unity's POSIX sharing flags coordinate handles only within one process.
                writer.Lock(0, 1);
                return writer;
            }
            catch
            {
                writer.Dispose();
                throw;
            }
        }

        private bool ShouldPreserveBackup(int slot, string path, byte[] primary)
        {
            if (_unsavedRestoreFailures.TryGetValue(slot, out string checksum) && GetFileChecksum(primary) == checksum)
                return true;

            try
            {
                using var stream = File.OpenRead(path + ".restore-failed");
                using var reader = new BinaryReader(stream);
                byte[] marker = reader.ReadBytes(HashLength + 1);
                return marker.Length == HashLength &&
                    marker.AsSpan().SequenceEqual(primary.AsSpan(HeaderPrefix.Length, HashLength));
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        private static string GetFileChecksum(byte[] bytes) => Utf8.GetString(bytes, HeaderPrefix.Length, HashLength);

        private static void Publish(string path, byte[] bytes, byte[] payload)
        {
            string temporaryPath = path + $".{Guid.NewGuid():N}.tmp";
            try
            {
                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Write(payload, 0, payload.Length);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(path))
                    File.Replace(temporaryPath, path, null);
                else
                    File.Move(temporaryPath, path);
            }
            finally
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Preserve the original publication error when cleanup fails.
                }
            }
        }

        internal static byte[] ReadBounded(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new BinaryReader(stream);
            long length = stream.Length;
            if (length > MaximumFileBytes)
                throw new InvalidDataException("Save exceeds the file size limit.");

            byte[] bytes = reader.ReadBytes((int)length);
            if (bytes.Length != length || stream.ReadByte() != -1)
                throw new InvalidDataException("Save size changed during read.");

            return bytes;
        }

        internal static byte[] ReadBounded(Func<byte[], int, int> read)
        {
            using var data = new MemoryStream();
            var buffer = new byte[ReadBufferSize];
            while (true)
            {
                int remaining = MaximumFileBytes - (int)data.Length;
                int count = read(buffer, Math.Min(buffer.Length, remaining + 1));
                if (count == 0)
                    return data.ToArray();
                if (count > remaining)
                    throw new InvalidDataException("Save exceeds the file size limit.");
                data.Write(buffer, 0, count);
            }
        }

        private static (string Payload, byte[] File) ReadVerifiedPayload(string path)
        {
            if (!File.Exists(path))
                return default;

            try
            {
                byte[] bytes = ReadBounded(path);
                int headerLength = HeaderPrefix.Length + HashLength + 1;
                if (bytes.Length <= headerLength)
                    return default;

                string header = Utf8.GetString(bytes, 0, headerLength);
                byte[] payload = bytes[headerLength..];
                if (!string.Equals(header, HeaderPrefix + GetHash(payload) + "\n", StringComparison.Ordinal))
                    return default;

                return (Utf8.GetString(payload), bytes);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
                DecoderFallbackException)
            {
                return default;
            }
        }

        private static bool HasNewerVersion(string payload)
        {
            if (payload == null)
                return false;

            // Probe only the envelope metadata before applying the current schema's depth limit.
            using var reader = new JsonTextReader(new StringReader(payload)) { MaxDepth = null, DateParseHandling = DateParseHandling.None };
            try
            {
                while (reader.Read())
                {
                    if (reader.Depth != 1 || reader.TokenType != JsonToken.PropertyName ||
                        !string.Equals((string)reader.Value, nameof(GameSaveSnapshot.Version), StringComparison.OrdinalIgnoreCase))
                        continue;

                    return reader.Read() && reader.TokenType == JsonToken.Integer &&
                        long.TryParse(Convert.ToString(reader.Value, CultureInfo.InvariantCulture),
                            NumberStyles.Integer, CultureInfo.InvariantCulture, out long version) &&
                        version > GameSaveSnapshot.CurrentVersion;
                }
            }
            catch (JsonException)
            {
                // A malformed payload with no readable version is not a newer save.
            }

            return false;
        }

        private static GameSaveSnapshot ReadValidated(string path, Func<GameSaveSnapshot, bool> validate,
            out byte[] file, out bool newerVersion)
        {
            (string payload, byte[] contents) = ReadVerifiedPayload(path);
            file = null;
            newerVersion = HasNewerVersion(payload);
            if (payload == null || newerVersion)
                return null;

            try
            {
                using var json = new JsonTextReader(new StringReader(payload))
                {
                    MaxDepth = JsonSettings.MaxDepth,
                    DateParseHandling = DateParseHandling.None,
                };
                var token = JObject.Load(json, new JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
                });
                if (json.Read())
                    return null;

                var snapshot = token.ToObject<GameSaveSnapshot>(JsonSerializer.Create(JsonSettings));
                if (!validate(snapshot))
                    return null;

                file = contents;
                return snapshot;
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
                JsonException or DecoderFallbackException or OverflowException)
            {
                return null;
            }
        }

        private static string GetHash(byte[] bytes)
        {
            using var sha256 = SHA256.Create();
            return BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", string.Empty);
        }
    }
}
