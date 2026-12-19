// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using State;

    public sealed class SnowStateSaveTests
    {
        [Test]
        public void ExplicitSnowBooleansUseVerifiedRawEnvelopesAndPal3StillRequiresItsBoolean()
        {
            using var files = new SnowFiles();
            foreach (bool enabled in new[] { false, true })
            {
                int slot = enabled ? 2 : 1;
                var save = Snapshot();
                save.SnowActive = enabled;
                Assert.That(files.Store.Write(slot, save, IsVariant), Is.True);
                JObject payload = ReadEnvelope(files.Store.GetSlotPath(slot));
                Assert.That(payload["Version"].Value<int>(), Is.EqualTo(2));
                Assert.That(payload["SnowActive"].Type, Is.EqualTo(JTokenType.Boolean));
                Assert.That(payload["SnowActive"].Value<bool>(), Is.EqualTo(enabled), "Explicit false must survive serialization.");
                var reopened = new SaveSlotStore(files.Root).Read(slot, IsVariant);
                Assert.That(reopened.RecoveredBackup, Is.False);
                Assert.That(reopened.Snapshot, Is.Not.Null);
                Assert.That(reopened.Snapshot.SnowActive, Is.EqualTo(enabled));
                Assert.That(reopened.Snapshot.Money, Is.EqualTo(731));
            }

            string original = File.ReadAllText(files.Store.GetSlotPath(1));
            var alteredPayload = ReadEnvelope(files.Store.GetSlotPath(1));
            alteredPayload["Money"] = 732;
            string altered = original[..(original.IndexOf('\n') + 1)] + alteredPayload.ToString(Formatting.None);
            File.WriteAllText(files.Store.GetSlotPath(3), altered, new UTF8Encoding(false));
            Assert.That(new SaveSlotStore(files.Root).Read(3, IsVariant).Snapshot, Is.Null,
                "A valid snow property cannot bypass a mismatched raw payload checksum.");
#if PAL3
            JObject missing = ReadEnvelope(files.Store.GetSlotPath(1));
            Assert.That(missing.Remove("SnowActive"), Is.True);
            WriteEnvelope(files.Store.GetSlotPath(4), missing);
            Assert.That(new SaveSlotStore(files.Root).Read(4, IsVariant).Snapshot, Is.Null);
            missing["SnowActive"] = JValue.CreateNull();
            WriteEnvelope(files.Store.GetSlotPath(5), missing);
            Assert.That(new SaveSlotStore(files.Root).Read(5, IsVariant).Snapshot, Is.Null,
                "PAL3's Required.Always bool must not acquire A's optional contract.");
#endif
        }

#if PAL3A
        [Test]
        public void OptionalASnowMissingNullFalseAndTrueRoundTripThroughTheRealSlotStore()
        {
            using var files = new SnowFiles();
            for (int shape = 0; shape < 4; shape++)
            {
                JObject payload = JObject.FromObject(Snapshot());
                payload.Remove("SnowActive");
                if (shape == 1)
                    payload["SnowActive"] = JValue.CreateNull();
                else if (shape >= 2)
                    payload["SnowActive"] = shape == 3;
                bool? expected = shape < 2 ? null : shape == 3;
                WriteEnvelope(files.Store.GetSlotPath(shape + 1), payload);
                ReadEnvelope(files.Store.GetSlotPath(shape + 1)); // verify the actual original bytes, not a typed reserialization
                var read = new SaveSlotStore(files.Root).Read(shape + 1, IsVariant);
                Assert.That(read.Snapshot, Is.Not.Null, "A schemaVersion2 missing/null field is unknown, not an invalid slot.");
                Assert.That(read.RecoveredBackup, Is.False);
                Assert.That(read.Snapshot.SnowActive, Is.EqualTo(expected));
                Assert.That(read.Snapshot.Money, Is.EqualTo(731));
                Assert.That(files.Store.Write(shape + 5, read.Snapshot, IsVariant), Is.True);
                JObject rewritten = ReadEnvelope(files.Store.GetSlotPath(shape + 5));
                if (expected.HasValue)
                {
                    Assert.That(rewritten["SnowActive"].Type, Is.EqualTo(JTokenType.Boolean));
                    Assert.That(rewritten["SnowActive"].Value<bool>(), Is.EqualTo(expected.Value));
                }
                else
                    Assert.That(rewritten.Property("SnowActive"), Is.Null, "Unknown is omitted, not rewritten as false.");
                Assert.That(new SaveSlotStore(files.Root).Read(shape + 5, IsVariant).Snapshot.SnowActive, Is.EqualTo(expected));
            }
        }

        [Test, Category("LocalGameData")]
        public void HistoricalA51daVersionTwoMissingSnowReadsItsOriginalChecksumAndResavesWithoutInventingWeather()
        {
            string data = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT");
            Assert.That(data, Is.Not.Null.And.Not.Empty);
            Assert.That(Directory.Exists(data), Is.True);
            string source = Path.GetFullPath(Path.Combine(data, "..", "..", "workspace", "Deployment",
                "ios-20261124.LLSh9g", "Readback", "PAL3A", "AllSaves", "PAL3A", "slot_1.save"));
            if (!File.Exists(source))
            {
                Assert.Ignore("Optional private historical device archive is absent: " + source);
            }

            using var files = new SnowFiles();
            byte[] bytes = File.ReadAllBytes(source);
            Assert.That(Hash(bytes), Is.EqualTo("51DA7D416260BB8B1EFE63D0320237C6CE42F54A9DC1CA9367E6B31030883FAD"));
            File.WriteAllBytes(files.Store.GetSlotPath(1), bytes);
            JObject before = ReadEnvelope(files.Store.GetSlotPath(1));
            Assert.That(before["Version"].Value<int>(), Is.EqualTo(2));
            Assert.That(before.Property("SnowActive"), Is.Null);
            var historical = new SaveSlotStore(files.Root).Read(1, IsVariant);
            Assert.That(historical.Snapshot, Is.Not.Null);
            Assert.That(historical.RecoveredBackup, Is.False);
            Assert.That(historical.Snapshot.SnowActive, Is.Null);
            Assert.That(historical.Snapshot.Money, Is.EqualTo(before["Money"].Value<int>()));
            Assert.That(historical.Snapshot.City, Is.EqualTo(before["City"].Value<string>()));
            Assert.That(historical.Snapshot.Scene, Is.EqualTo(before["Scene"].Value<string>()));
            Assert.That(files.Store.Write(2, historical.Snapshot, IsVariant), Is.True);
            JObject rewritten = ReadEnvelope(files.Store.GetSlotPath(2));
            Assert.That(rewritten.Property("SnowActive"), Is.Null);
            var reopened = new SaveSlotStore(files.Root).Read(2, IsVariant).Snapshot;
            Assert.That(JToken.DeepEquals(JObject.FromObject(reopened), JObject.FromObject(historical.Snapshot)), Is.True,
                "Typed state survives a real write/read; no claim of byte-identical reserialization or old-executable downgrade support.");
            Assert.That(File.ReadAllBytes(source), Is.EqualTo(bytes));
        }
#endif

        private static GameSaveSnapshot Snapshot() => new() { City = "q01", Scene = "b", Money = 731 };

        private static bool IsVariant(GameSaveSnapshot save) => save.Version == 2 && save.Game == GameSaveSnapshot.CurrentGame;

        private static string Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty);
        }

        private static JObject ReadEnvelope(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            const int headerLength = 9 + 64 + 1; // PAL3SAVE + space, hex SHA256, LF
            Assert.That(bytes.Length, Is.GreaterThan(headerLength));
            byte[] payload = new byte[bytes.Length - headerLength];
            Array.Copy(bytes, headerLength, payload, 0, payload.Length);
            Assert.That(Encoding.UTF8.GetString(bytes, 0, headerLength), Is.EqualTo("PAL3SAVE " + Hash(payload) + "\n"));
            return JObject.Parse(Encoding.UTF8.GetString(payload));
        }

        private static void WriteEnvelope(string path, JObject payload)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(payload.ToString(Formatting.Indented));
            File.WriteAllText(path, "PAL3SAVE " + Hash(bytes) + "\n" + Encoding.UTF8.GetString(bytes), new UTF8Encoding(false));
        }

        private sealed class SnowFiles : IDisposable
        {
            internal readonly string Root;
            internal readonly SaveSlotStore Store;

            internal SnowFiles()
            {
                Root = EditorTestArtifacts.CreateTempDirectory("SnowSave");
                Store = new SaveSlotStore(Root);
                Directory.CreateDirectory(Path.GetDirectoryName(Store.GetSlotPath(1)));
            }

            public void Dispose()
            {
                if (Directory.Exists(Root))
                    Directory.Delete(Root, recursive: true);
            }
        }
    }
}
