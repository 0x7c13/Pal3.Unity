// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Text;
    using Command.Extensions;
    using Core.Contract.Constants;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using Data;
    using Engine.Extensions;
    using GameSystems.Team;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class WaterOriginalArcFiles : IDisposable
        {
            internal readonly string DirectoryPath;

            internal WaterOriginalArcFiles()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                string artifacts = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                Assert.That(artifacts, Is.Not.Null.And.Not.Empty, "The isolated runner owns the artifact root.");
                DirectoryPath = Path.Combine(artifacts, "controlled-water-arc-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(DirectoryPath);
            }

            public void Dispose()
            {
                if (Directory.Exists(DirectoryPath))
                    Directory.Delete(DirectoryPath, recursive: true);
            }
        }

        private sealed class WaterOriginalProgressScope : IDisposable
        {
            private readonly SaveManager _saves = Get<SaveManager>();
            private readonly GameSaveSnapshot _before;

            internal WaterOriginalProgressScope() => _before = (GameSaveSnapshot)Call(_saves, "CaptureSnapshot");

            public void Dispose()
            {
                // Full original import changes progression, unlike the slot
                // tests which restore their own current snapshot. Stop old
                // restore/script ownership before restoring that progression.
                _saves.Execute(new ResetGameStateCommand());
                Get<ScriptManager>().Execute(new ResetGameStateCommand());
                Call(_saves, "RestoreProgressState", _before);
            }
        }

        private static void WaterOriginalInt(byte[] bytes, int offset, int value) =>
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);

        private static void WaterOriginalFloat(byte[] bytes, int offset, float value) =>
            WaterOriginalInt(bytes, offset, BitConverter.SingleToInt32Bits(value));

        private static void WaterOriginalName(byte[] bytes, int offset, string value) =>
            Buffer.BlockCopy(Encoding.ASCII.GetBytes(value), 0, bytes, offset, value.Length);

        private static byte[] WaterOriginalRawInfo(GameResourceProvider resources, out ScnFile scene)
        {
            string path = FileConstants.GetScnFileVirtualPath("m17", "2");
            byte[] scn = ((ICpkFileSystem)Field(resources, "_fileSystem")).ReadAllBytes(path);
            Assert.That(ArchiveImportSha256(scn), Is.EqualTo("c8bfccd9bbfe779240218445768d4d45aee376b36c192f7239ae6ffb745337e9"));
            scene = resources.GetGameResourceFile<ScnFile>(path);
            int ordinal = Array.FindIndex(scene.ObjectInfos, info => info.Id == 3);
            Assert.That(ordinal, Is.EqualTo(2));
            byte[] infoBytes = scn.Skip(BitConverter.ToInt32(scn, 14) + ordinal * 0x25C).Take(0x25C).ToArray();
            Assert.That(ArchiveImportSha256(infoBytes), Is.EqualTo("d69334cc5145c9eb2f143099f399481cc344d5dac59c4ac10cb32af4c5a99af6"));
            Assert.That(infoBytes[0], Is.EqualTo(3));
            Assert.That(infoBytes[0x48], Is.EqualTo(53));
            Assert.That(scene.ObjectInfos[ordinal].Name, Is.EqualTo("_c.pol"));
            Assert.That(scene.ObjectInfos[ordinal].RawParameters.Take(2), Is.EqualTo(new[] { -4f, 20f }));
            return infoBytes;
        }

        private static byte[] WaterOriginalControlledRecord(byte[] authoredInfo)
        {
            byte[] record = new byte[0x28C];
            Buffer.BlockCopy(authoredInfo, 0, record, 0, authoredInfo.Length);
            WaterOriginalFloat(record, 0x2C, 123.25f); // controlled saved InfoY, distinct from authored Y
            WaterOriginalInt(record, 0x25C, unchecked((int)0x89ABCDEF));
            WaterOriginalInt(record, 0x260, 1); // saved busy, never an imported action queue
            record[0x264] = 0x7F;
            WaterOriginalInt(record, 0x268, unchecked((int)0xDEADBEEF)); // opaque old geometry pointer slot
            float[] fields = { 1.25f, -2.5f, 3.75f, -.5f, .75f, -1f };
            for (int index = 0; index < fields.Length; index++)
                WaterOriginalFloat(record, 0x26C + index * 4, fields[index]);
            record[0x284] = 37;
            record[0x285] = 52;
            record[0x286] = 0xAA;
            record[0x287] = 0x55;
            WaterOriginalFloat(record, 0x288, 12.5f);
            return record;
        }

        private static void WaterOriginalPose(byte[] data, int offset, GameBoxVector3 position, bool active)
        {
            data[offset] = active ? (byte)1 : (byte)0;
            WaterOriginalFloat(data, offset + 4, position.X);
            WaterOriginalFloat(data, offset + 8, position.Y);
            WaterOriginalFloat(data, offset + 12, position.Z);
            data[offset + 0x10] = 0;
        }

        private static byte[] WaterOriginalFullArc(ScnFile scn, byte[] waterRecord,
            GameBoxVector3 safePosition, PlayerProgressManager progress, int counter)
        {
            // Fully controlled PAL3A archive framing, not an alleged original
            // user's file. Actual SCN supplies object bytes and NPC row count;
            // only actor0 is active and all NPCs are parked by saved poses.
            byte[] locale = new byte[0x1E4];
            WaterOriginalName(locale, 0, "m17");
            WaterOriginalName(locale, 32, "2");
            WaterOriginalFloat(locale, 0x84, 60f);
            WaterOriginalFloat(locale, 0x90, 600f);
            for (int actor = 0; actor < 5; actor++)
                WaterOriginalPose(locale, 0xA0 + actor * 0x1C, safePosition, actor == 0);
            locale[0x12C] = 0;

            byte[] players = new byte[0x1F91 + 12 + 56 + 4];
            for (int actor = 0; actor < 5; actor++)
            {
                int offset = 0x38 + actor * 0x5F4;
                WaterOriginalInt(players, offset + 0x278, 1);
                int[] attributes = progress.GetBaseAttributes(actor, 1);
                for (int attribute = 0; attribute < attributes.Length; attribute++)
                    WaterOriginalInt(players, offset + 0x27C + attribute * 4, attributes[attribute]);
                for (int vital = 0; vital < 3; vital++)
                    WaterOriginalInt(players, offset + 0x3CC + vital * 4, Math.Max(1, attributes[vital]));
                for (int skill = 0; skill < 9; skill++)
                    WaterOriginalInt(players, offset + 0x40C + skill * 4, 0xFFFF);
                for (int spell = 0; spell < 54; spell++)
                    WaterOriginalInt(players, offset + 0x43C + spell * 4, 0xFFFF);
                players[offset + 0x5F2] = 1;
            }
            players[0x38 + 5 * 0x5F4] = 1;
            byte[] globals = new byte[4 + 26 * 0x18];
            WaterOriginalInt(globals, 0, 26);
            for (int index = 0; index < 26; index++)
            {
                globals[4 + index * 0x18] = 1;
                globals[4 + index * 0x18 + 2] = 4;
            }
            byte[] history = ArchiveImportHistory(("m17", "2", new[] { waterRecord }));
            byte[] misc = new byte[0x3FE];
            WaterOriginalInt(misc, 0x368, counter);
            WaterOriginalInt(misc, 0x36C, -1);
            byte[] npcs = new byte[4 + scn.NpcInfos.Length * 0x1C];
            WaterOriginalInt(npcs, 0, scn.NpcInfos.Length);
            for (int npc = 0; npc < scn.NpcInfos.Length; npc++)
                WaterOriginalPose(npcs, 4 + npc * 0x1C, safePosition, active: false);

            const int localeOffset = 0xE0;
            const int playersOffset = localeOffset + 0x1E4;
            int globalsOffset = playersOffset + players.Length;
            int scenesOffset = globalsOffset + globals.Length;
            int soundOffset = scenesOffset + history.Length;
            int pastOffset = soundOffset + 1;
            int miscOffset = pastOffset + 4; // empty visited-scene table
            int npcOffset = miscOffset + misc.Length;
            byte[] bytes = new byte[npcOffset + npcs.Length];
            WaterOriginalName(bytes, 0, "PAL");
            bytes[4] = 1;
            int[] offsets = { localeOffset, playersOffset, globalsOffset, scenesOffset, soundOffset, miscOffset, 0, 0, pastOffset, npcOffset };
            for (int index = 0; index < offsets.Length; index++)
                WaterOriginalInt(bytes, 0xA0 + index * 4, offsets[index]);
            Buffer.BlockCopy(locale, 0, bytes, localeOffset, locale.Length);
            Buffer.BlockCopy(players, 0, bytes, playersOffset, players.Length);
            Buffer.BlockCopy(globals, 0, bytes, globalsOffset, globals.Length);
            Buffer.BlockCopy(history, 0, bytes, scenesOffset, history.Length);
            Buffer.BlockCopy(misc, 0, bytes, miscOffset, misc.Length);
            Buffer.BlockCopy(npcs, 0, bytes, npcOffset, npcs.Length);
            return bytes;
        }

        private static void WaterOriginalAssertPayload(NativeSceneObjectRecord actual, byte[] record,
            ScnObjectInfo expectedInfo, float expectedY)
        {
            Assert.That(actual, Is.Not.Null);
            Assert.That(actual.Info.Id, Is.EqualTo(3));
            Assert.That((int)actual.Info.Type, Is.EqualTo(53));
            Assert.That(actual.Info.Name, Is.EqualTo("_c.pol"));
            Assert.That(actual.Info.GameBoxPosition.Y, Is.EqualTo(expectedY));
            Assert.That(actual.Info.RawParameters.Take(2), Is.EqualTo(new[] { -4f, 20f }));
            ScnObjectInfo adjusted = NativeObjectInfo.Copy(expectedInfo);
            adjusted.GameBoxPosition.Y = expectedY;
            Assert.That(JToken.DeepEquals(JToken.FromObject(actual.Info), JToken.FromObject(adjusted)), Is.True,
                "All decoded Info values survive; Y is the only expected native OnLoad projection.");
            Assert.That(actual.InteractionCount, Is.EqualTo(unchecked((int)0x89ABCDEF)));
            Assert.That(actual.InteractionState, Is.EqualTo(1));
            Assert.That(actual.AnimationCompleted, Is.EqualTo((byte)0x7F));
            Assert.That(actual.SubObject, Is.EqualTo(record.Skip(0x268).Take(36).ToArray()));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterOriginalFullReaderPreviewAndFormalSlotRestoreKeepRawCounterInfoExtraAndSub()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new WaterSlotsErrors();
            using var process = new NativeWaterProcessScope();
            using var world = new NativeChestAllocationWorldScope();
            using var files = new SceneStorageSlotScope();
            using var arcs = new WaterOriginalArcFiles();
            Get<SceneStateManager>().NativeWater53.Restore(0);
            GameScene initialScene = ObjectMovementLoad("m17", "2");
            using var progression = new WaterOriginalProgressScope();
            GameResourceProvider resources = Get<GameResourceProvider>();
            byte[] authored = WaterOriginalRawInfo(resources, out ScnFile scn);
            byte[] record = WaterOriginalControlledRecord(authored);
            ScnObjectInfo expectedInfo = resources.DecodeNativeObjectInfo(record);
            Assert.That(expectedInfo.GameBoxPosition.Y, Is.EqualTo(123.25f));
            GameBoxVector3 safePosition = initialScene.GetActorGameEntity(0).Transform.Position.ToGameBoxPosition();
            var counter = Get<SceneStateManager>().NativeWater53;
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            bool Validate(GameSaveSnapshot value) => (bool)Call(saves, "ValidateSnapshot", value);

            // Invalid type53 data must fail the complete reader even when
            // its history scene has no installed SCN and no World projection.
            byte[] malformedRecord = (byte[])record.Clone();
            WaterOriginalFloat(malformedRecord, 0x2C, float.NaN);
            byte[] malformedArc = WaterOriginalFullArc(scn, malformedRecord, safePosition, Get<PlayerProgressManager>(), -17);
            int historyOffset = BinaryPrimitives.ReadInt32LittleEndian(malformedArc.AsSpan(0xAC));
            Array.Clear(malformedArc, historyOffset + 4, 32);
            WaterOriginalName(malformedArc, historyOffset + 4, "missing_qa_water");
            counter.Restore(9);
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(malformedArc, resources, Get<PlayerProgressManager>()));
            Assert.That(counter.Value, Is.EqualTo(9));
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(initialScene));

            foreach (int rawCounter in new[] { -17, int.MinValue })
            {
                counter.Restore(9);
                GameScene beforeScene = Get<SceneManager>().GetCurrentScene();
                float beforeY = ((WaterSurfaceObject)beforeScene.GetSceneObject(3)).ObjectInfo.GameBoxPosition.Y;
                byte[] archive = WaterOriginalFullArc(scn, record, safePosition, Get<PlayerProgressManager>(), rawCounter);
                string path = Path.Combine(arcs.DirectoryPath, "controlled-" + unchecked((uint)rawCounter).ToString("x8") + ".arc");
                File.WriteAllBytes(path, archive);
                GameSaveSnapshot imported = OriginalSaveImporter.Read(File.ReadAllBytes(path), resources, Get<PlayerProgressManager>());
                Assert.That(imported.NativeWater53Count, Is.EqualTo(rawCounter));
                Assert.That(imported.NativeThreePhaseCycle, Is.EqualTo(-1));
                Assert.That(counter.Value, Is.EqualTo(9), "Full reader preview cannot publish misc368 to the live process.");
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(beforeScene));
                Assert.That(((WaterSurfaceObject)beforeScene.GetSceneObject(3)).ObjectInfo.GameBoxPosition.Y, Is.EqualTo(beforeY));
                NativeSceneObjectRecord child = WaterSlotsSavedChild(imported);
                WaterOriginalAssertPayload(child, record, expectedInfo, 123.25f);
                NativeArchiveQueryRecord row = imported.NativeArchiveQueries.Scenes.Single(scene =>
                    scene.City == "m17" && scene.Room == "2").Records.Single();
                Assert.That(row.Id, Is.EqualTo(3));
                Assert.That(row.Type, Is.EqualTo(53));
                Assert.That(row.SubState, Is.Null, "Type53 has no163 chest-Sub projection.");
                Assert.That(row.ObjectInfo, Is.Null, "RuntimeRecord is the sole full Info/extra/Sub authority.");
                WaterOriginalAssertPayload(row.RuntimeRecord, record, expectedInfo, 123.25f);
                Assert.That(row.RuntimeRecord, Is.Not.SameAs(child));
                Assert.That(row.RuntimeRecord.SubObject, Is.Not.SameAs(child.SubObject));
                Assert.That(row.RuntimeRecord.Info.RawParameters, Is.Not.SameAs(child.Info.RawParameters));
                Assert.That(Validate(imported), Is.True);
                Assert.That(slots.Write(99, imported, Validate), Is.True);

                counter.Restore(7);
                using var probe = new WaterSlotsLoadProbe();
                int preCalls = 0, postCalls = 0;
                int? observedPre = null, observedPost = null;
                float? observedY = null;
                probe.BeforeCreate = () =>
                {
                    preCalls++;
                    observedPre = counter.Value;
                };
                probe.AfterTypedLoad = loaded =>
                {
                    postCalls++;
                    observedPost = counter.Value;
                    observedY = ((WaterSurfaceObject)loaded.GetSceneObject(3)).ObjectInfo.GameBoxPosition.Y;
                };
                bool validated = false;
                Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                    () => validated = true, out bool changed), Is.True);
                Assert.That(changed, Is.False);
                yield return Wait(() => !saves.IsRestoring, "Actual full original import restores through the real slot preScene path");
                Assert.That(validated, Is.True);
                Assert.That(preCalls, Is.EqualTo(1));
                Assert.That(postCalls, Is.EqualTo(1));
                Assert.That(observedPre, Is.EqualTo(rawCounter));
                Assert.That(observedPost, Is.EqualTo(rawCounter));
                float projected = (float)(123.25d - (double)rawCounter * 20d);
                Assert.That(observedY, Is.EqualTo(projected));
                GameScene loadedScene = Get<SceneManager>().GetCurrentScene();
                var water = WaterSlotsCurrent(loadedScene);
                WaterOriginalAssertPayload(water.CaptureNativeWaterRecord(), record, expectedInfo, projected);
                Assert.That(water.HasNativeWaterMotion, Is.False);
                loadedScene.TickScriptObjectMovements(100f, 0d);
                Assert.That(counter.Value, Is.EqualTo(rawCounter));
                Assert.That(water.HasNativeWaterMotion, Is.False);
                Assert.That(water.NativeInteractionState, Is.EqualTo(1));
                Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(projected));
                Assert.That(water.GetGameEntity().IsNullOrDisposed(), Is.False,
                    "Archived opaque geometry bytes cannot replace the real current POL entity.");

                // Controlled v2 checkpoint re-save, not a claim that the maze
                // allows an ordinary manual menu save or an original ARC writer.
                GameSaveSnapshot resaved = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That(resaved.NativeWater53Count, Is.EqualTo(rawCounter));
                WaterOriginalAssertPayload(WaterSlotsSavedChild(resaved), record, expectedInfo, projected);
                Assert.That(slots.Write(99, resaved, Validate), Is.True);
                GameSaveSnapshot reread = slots.Read(99, Validate).Snapshot;
                Assert.That(reread.NativeWater53Count, Is.EqualTo(rawCounter));
                WaterOriginalAssertPayload(WaterSlotsSavedChild(reread), record, expectedInfo, projected);
                Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(projected));
                AssertQaAudioMuted();
            }
        }
    }
}
#endif
