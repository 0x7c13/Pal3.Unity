// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Text;
    using Core.Command;
    using Core.Contract.Constants;
    using Core.DataReader;
    using Core.DataReader.Scn;
    using Data;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeArchiveWorldParsedQueriesSeparateLiveWordIdsAndPublishedChestPresence()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var globals = new GhostAiFrameGlobals();
            using var history = new NativeQueryHistoryScope();
            using var cleanup = new GhostAiFrameWorldScope();
            GameScene world = SceneStorageLoad("q09", "b");
            var updatedInfo = world.GetSceneObject(51).ObjectInfo;
            updatedInfo.SwitchState = 37;
            world.GetSceneObject(51).ObjectInfo = updatedInfo; // controlled live byte, not an original3012 writer
            NativeArchiveQueryLedger ledger = Get<SceneStateManager>().NativeArchiveQueries;
            ledger.Publish("q09", "b", new[]
            {
                new NativeArchiveQueryRecord { Id = 51, Type = 0, Switch = 7 },
                new NativeArchiveQueryRecord { Id = 40, Type = 41, Switch = 83, SubState = 0 },
                new NativeArchiveQueryRecord { Id = 41, Type = 0, Switch = 99 },
            });
            ledger.Publish("q09", "a", new[] { new NativeArchiveQueryRecord { Id = 51, Type = 0, Switch = 83 } });
            const ushort marker = 0x8fa0;
            ExecuteNativeArchiveQuery(126, "B", 65536 + 51, marker);
            Assert.That(globals.Store.Get(marker), Is.EqualTo(37));
            ExecuteNativeArchiveQuery(126, "a", 51, marker);
            Assert.That(globals.Store.Get(marker), Is.EqualTo(83));
            ExecuteNativeArchiveQuery(126, "a", 65536 + 51, marker);
            Assert.That(globals.Store.Get(marker), Is.Zero);
            globals.Store.Set(marker, 717);
            ExecuteNativeArchiveQuery(163, "b", 40, marker);
            Assert.That(globals.Store.Get(marker), Is.Zero, "Published Sub0 overrides the sentinel, independently of switch83.");
            foreach (var query in new[] { ("b", 41), ("b", 999), ("", 40), ("b", 65536 + 40) })
            {
                globals.Store.Set(marker, 717);
                ExecuteNativeArchiveQuery(163, query.Item1, query.Item2, marker);
                Assert.That(globals.Store.Get(marker), Is.EqualTo(717));
            }
            Assert.That(ledger.Lookup("q09", "b", 51).Record.Switch, Is.EqualTo(7), "Live query cannot publish its new byte.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeArchiveSnapshotOnlyCopiesWhileTheActualManualSavePublishesAndReadsBackItsCurrentScene()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            using var history = new NativeQueryHistoryScope();
            using var cleanup = new GhostAiFrameWorldScope();
            GameScene world = SceneStorageLoad("q09", "b");
            NativeArchiveQueryLedger ledger = Get<SceneStateManager>().NativeArchiveQueries;
            ledger.Publish("q09", "b", new[] { new NativeArchiveQueryRecord { Id = 51, Type = 0, Switch = 7 } });
            var updatedInfo = world.GetSceneObject(51).ObjectInfo;
            updatedInfo.SwitchState = 37;
            world.GetSceneObject(51).ObjectInfo = updatedInfo;
            var saves = Get<SaveManager>();
            var checkpoint = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(checkpoint.NativeArchiveQueries.Scenes.First(scene => scene.City == "q09" && scene.Room == "b").Records[0].Switch,
                Is.EqualTo(7));
            Assert.That(ledger.Lookup("q09", "b", 51).Record.Switch, Is.EqualTo(7), "Recovery capture is not SaveScene.");
            Assert.That(saves.CanSave(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True, "Use actual admission/capture/primary-open, not a static payload writer.");
            Assert.That(ledger.Lookup("q09", "b", 51).Record.Switch, Is.EqualTo(37));
            var slots = (SaveSlotStore)Field(saves, "_slots");
            GameSaveSnapshot onDisk = slots.Read(99, snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)).Snapshot;
            Assert.That(onDisk, Is.Not.Null);
            var read = new NativeArchiveQueryLedger();
            read.Restore(onDisk.NativeArchiveQueries);
            Assert.That(read.Lookup("q09", "b", 51).Record.Switch, Is.EqualTo(37));
            Assert.That(read.Lookup("q09", "b", 51).Record.ObjectInfo.Value.SwitchState, Is.EqualTo(37));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeArchiveFormalGhostEntryReplaysFullInfoAndNormalClosePublishesY01BeforeReloadingTheWorld()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var history = new NativeQueryHistoryScope();
            using var cleanup = new GhostAiFrameWorldScope();
            GameScene world = SceneStorageLoad("q09", "b");
            var updatedInfo = world.GetSceneObject(51).ObjectInfo;
            updatedInfo.SwitchState = 37;
            world.GetSceneObject(51).ObjectInfo = updatedInfo;
            NativeArchiveQueryLedger ledger = Get<SceneStateManager>().NativeArchiveQueries;
            ScnFile original = Get<GameResourceProvider>().GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath("y01", "1"));
            ScnObjectInfo fixedInfo = NativeObjectInfo.Copy(original.ObjectInfos.Single(info => info.Id == 140));
            Assert.That((int)fixedInfo.Type, Is.EqualTo(57));
            fixedInfo.SwitchState = 79;
            fixedInfo.GameBoxYRotation += 45f;
            ledger.Publish("y01", "1", new[] { new NativeArchiveQueryRecord
            {
                Id = fixedInfo.Id, Type = (byte)fixedInfo.Type, Switch = fixedInfo.SwitchState, ObjectInfo = fixedInfo,
            } });
            ledger.Publish("q09", "b", new[] { new NativeArchiveQueryRecord { Id = 51, Type = 0, Switch = 7 } });
            ledger.Publish("y01", "b", new[] { new NativeArchiveQueryRecord { Id = 51, Type = 0, Switch = 83 } });
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
            Assert.That(ledger.Lookup("q09", "b", 51).Record.Switch, Is.EqualTo(37), "Entry publishes world before virtual scene creation.");
            var actualFixed = (ScnObjectInfo)Field(GhostMechanicsList(round, "_fixed")[0], "Info");
            Assert.That(actualFixed.SwitchState, Is.EqualTo(79));
            Assert.That(actualFixed.GameBoxYRotation, Is.EqualTo(fixedInfo.GameBoxYRotation));
            const ushort marker = 0x8fa1;
            ExecuteNativeArchiveQuery(126, "1", 65536 + 140, marker);
            Assert.That(globals.Store.Get(marker), Is.EqualTo(79));
            ExecuteNativeArchiveQuery(126, "b", 51, marker);
            Assert.That(globals.Store.Get(marker), Is.EqualTo(83), "Use virtual city y01, not hidden q09.");
            var updatedInfo2 = world.GetSceneObject(51).ObjectInfo;
            updatedInfo2.SwitchState = 99;
            world.GetSceneObject(51).ObjectInfo = updatedInfo2;
            GhostScreen(round).Close();
            yield return Wait(() => Get<MiniGameHost>().Current == null, "normal Ghost archive publication/return");
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Not.SameAs(world));
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q09", "b"), Is.True);
            Assert.That(ledger.Lookup("q09", "b", 51).Record.Switch, Is.EqualTo(37), "Normal return cannot resample frozen q09.");
            NativeArchiveQueryRecord savedFixed = ledger.Lookup("y01", "1", 140).Record;
            Assert.That(savedFixed.Switch, Is.EqualTo(79));
            Assert.That(savedFixed.ObjectInfo.Value.GameBoxYRotation, Is.EqualTo(fixedInfo.GameBoxYRotation));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeArchiveVirtualFrameCannotWriteAHiddenWorldSnapshotEvenWithForcedSavePermission()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var files = new SceneStorageSlotScope();
            using var history = new NativeQueryHistoryScope();
            using var cleanup = new GhostAiFrameWorldScope();
            SceneStorageLoad("q09", "b");
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.True);
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            bool previous = saves.NativeSystemSaveEnabled;
            try
            {
                saves.NativeSystemSaveEnabled = true;
                Assert.That(saves.CanSave(), Is.False);
                Assert.That(saves.CanSaveCompletion, Is.False);
                Assert.That(saves.SaveGameStateToSlot(99), Is.False);
                Assert.That(saves.SaveSlotExists(99), Is.False);
                Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(round)));
                Assert.That(GhostScreen(round).IsOpen, Is.True);
            }
            finally
            {
                saves.NativeSystemSaveEnabled = previous;
            }
            AssertQaAudioMuted();
        }

        private static void ExecuteNativeArchiveQuery(ushort opcode, string room, int objectId, ushort variable)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
            {
                writer.Write(opcode);
                writer.Write((ushort)4);
                writer.Write(variable);
                writer.Write(objectId);
                byte[] text = Encoding.ASCII.GetBytes(room);
                writer.Write((ushort)text.Length);
                writer.Write(text);
            }
            using var reader = new SafeBinaryReader(stream.ToArray());
            var command = Get<ISceCommandParser>().ParseNextCommand(reader, 936, out ushort decoded);
            Assert.That(decoded, Is.EqualTo(opcode));
            Pal3.Instance.Execute(command);
        }

        private sealed class NativeQueryHistoryScope : IDisposable
        {
            private readonly NativeArchiveQueryLedger _ledger = Get<SceneStateManager>().NativeArchiveQueries;
            private readonly NativeArchiveQuerySnapshot _before;

            internal NativeQueryHistoryScope()
            {
                _before = _ledger.Capture();
                _ledger.Reset();
            }

            public void Dispose() => _ledger.Restore(_before);
        }
    }
}
#endif
