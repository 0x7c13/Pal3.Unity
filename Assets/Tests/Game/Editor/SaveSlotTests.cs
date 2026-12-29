// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using State;
#if PAL3A
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.DataReader.Scn;
    using Core.DataReader.Txt;
    using Core.Primitives;
    using GameSystems.Task;
    using TMPro;
    using UnityEngine;
#endif

    public sealed class SaveSlotTests
    {
        private string _root;

        [SetUp]
        public void SetUp() => _root = Path.Combine(Path.GetTempPath(), $"pal3-save-test-{Guid.NewGuid():N}");

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

#if PAL3
        [TestCase(6, GameSaveSnapshot.CurrentVersion)]
        [TestCase(7, GameSaveSnapshot.CatalogueVersion)]
        [TestCase(8, GameSaveSnapshot.CatalogueVersion)]
        public void EditedMedicineRecipesProtectOnlyExtendedSaves(int count, int version)
        {
            var save = new GameSaveSnapshot { City = "m01", Scene = "2", Special = new GameSystems.Special.SpecialGameplayState() };
            save.Special.Compose[0] = GameSystems.Special.CraftingRules.MedicineIds.Take(count).ToDictionary(id => id, _ => 1);
            Assert.That(JObject.FromObject(save)["Version"].Value<int>(), Is.EqualTo(version));
        }
#endif

        [Test]
        public void LocalWanderCenterOptsIntoNewerSlotProtectionOnlyWhenNeeded()
        {
            var store = new SaveSlotStore(_root);
            var save = new GameSaveSnapshot { City = "m01", Scene = "1" };
            save.Actors[1] = new SavedSceneActor();
            Assert.That(save.Version, Is.EqualTo(GameSaveSnapshot.CurrentVersion));
            save.Actors[1].MonsterReturningHome = true;
            Assert.That(save.Version, Is.EqualTo(GameSaveSnapshot.MonsterReturnVersion));
            var center = new Core.Primitives.GameBoxVector3(150f, 2f, 40f);
            save.Actors[2] = new SavedSceneActor { GameBoxWanderCenter = center };
            Assert.That(save.Version, Is.EqualTo(GameSaveSnapshot.WanderCenterVersion));
            store.Write(1, save, value => GameSaveSnapshot.SupportsVersion(value.Version));
            var restored = store.Read(1, value => GameSaveSnapshot.SupportsVersion(value.Version)).Snapshot;
            Assert.That(restored.Actors[2].GameBoxWanderCenter, Is.EqualTo(center));
            Assert.That(store.Read(1, value => value.Version <= GameSaveSnapshot.MonsterReturnVersion).Snapshot, Is.Null);
            save.Actors[2].GameBoxWanderCenter = null;
            Assert.That(save.Version, Is.EqualTo(GameSaveSnapshot.MonsterReturnVersion));
        }

        [Test]
        public void SharedSaveRoundTripsThroughSelectionAndBatchWithoutOverwritingExistingSlots()
        {
            var source = new SaveSlotStore(Path.Combine(_root, "source"));
            source.Write(7, new GameSaveSnapshot { City = "m01", Scene = "2", Money = 321 }, IsCurrentVariant);
            string shared = Path.Combine(_root, "shared.SAVE");
            File.Copy(source.GetSlotPath(7), shared);
            var selection = OriginalDocumentSession.ReadSelection(OriginalDocumentKind.Save, new[] { shared });
            Assert.That(selection.Error, Is.Null);
            var snapshot = SaveSlotStore.ReadImportedSnapshot(selection.Data, IsCurrentVariant);
            Assert.That(snapshot.Money, Is.EqualTo(321));
            var target = new SaveSlotStore(Path.Combine(_root, "target"));
            target.Write(1, new GameSaveSnapshot { City = "m01", Scene = "2", Money = 999 }, IsCurrentVariant);
            var result = target.ImportOriginalBatch(new[] { snapshot }, IsCurrentVariant);
            Assert.That(result.Imported, Is.EqualTo(1));
            Assert.That(target.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(999));
            Assert.That(target.Read(2, IsCurrentVariant).Snapshot.Money, Is.EqualTo(321));
            Assert.That(target.ImportOriginalBatch(new[] { snapshot }, IsCurrentVariant).Duplicates, Is.EqualTo(1));
            Assert.That(OriginalSaveFolder.Read(_root).Length, Is.EqualTo(4));
        }

#if PAL3A
        [TestCase(11)]
        [TestCase(SaveManager.CompletionSaveSlotIndex)]
        public void LateGameSceneHistoryFitsBothOrdinaryAndCompletionSlots(int slot)
        {
            var store = new SaveSlotStore(_root);
            var history = new NativeArchiveQuerySnapshot();
            var snapshot = new GameSaveSnapshot
            {
                City = "m19",
                Scene = "4",
                CompletionSave = slot == SaveManager.CompletionSaveSlotIndex,
                NativeArchiveQueries = history,
            };

            // Live play retains the full object info for each visited room, including unused waypoints.
            for (int room = 0; room < 300; room++)
            {
                var scene = new NativeArchiveQueryScene { City = "m19", Room = room.ToString() };
                history.Scenes.Add(scene);
                for (byte id = 0; id < 12; id++)
                {
                    var info = new ScnObjectInfo
                    {
                        Id = id,
                        Name = "object.pol",
                        FailedMessage = string.Empty,
                        DependentSceneName = string.Empty,
                        SfxName = string.Empty,
                        Parameters = new int[6],
                        RawParameters = new float[6],
                        Reserved = new uint[44],
                        Path = new ScnPath { GameBoxWaypoints = new GameBoxVector3[16] },
                    };
                    scene.Records.Add(new NativeArchiveQueryRecord { Id = id, ObjectInfo = info });
                }
            }

            bool Valid(GameSaveSnapshot save) => IsCurrentVariant(save) && save.NativeArchiveQueries.IsValid();
            Assert.That(store.Write(slot, snapshot, Valid), Is.True);
            var restored = new SaveSlotStore(_root).Read(slot, Valid).Snapshot;
            Assert.That(restored.CompletionSave, Is.EqualTo(snapshot.CompletionSave));
            Assert.That(restored.NativeArchiveQueries.Scenes.Count, Is.EqualTo(300));
            Assert.That(restored.NativeArchiveQueries.Scenes.Sum(scene => scene.Records.Count), Is.EqualTo(3600));
            Assert.That(restored.NativeArchiveQueries.Scenes.Last().Records.Last().ObjectInfo.Value.Id, Is.EqualTo(11));
        }

        [Test]
        public void SharedCompletionSaveUsesProtectedSlot98ForBothSnapshotAndOriginalRecord()
        {
            var source = new SaveSlotStore(Path.Combine(_root, "source"));
            source.Write(98, new GameSaveSnapshot { City = "q01", Scene = "q01", CompletionSave = true, Money = 500 }, IsCurrentVariant);
            var target = new SaveSlotStore(Path.Combine(_root, "target"))
            {
                CompletionSnapshotValidator = save => IsCurrentVariant(save) && save.CompletionSave,
            };
            var record = target.ReadImportedCompletion(File.ReadAllBytes(source.GetSlotPath(98)));
            Assert.That(record.Inheritance.Money, Is.EqualTo(500));
            var result = target.ImportOriginalBatch(Array.Empty<GameSaveSnapshot>(), IsCurrentVariant, new[] { record });
            Assert.That(result.ImportedCompletion, Is.True);
            byte[] published = File.ReadAllBytes(target.GetSlotPath(98));
            Assert.That(target.ReadImportedCompletion(published).Inheritance.Money, Is.EqualTo(500));
            Assert.That(target.ImportOriginalBatch(Array.Empty<GameSaveSnapshot>(), IsCurrentVariant, new[] { record }).Duplicates, Is.EqualTo(1));
            record.Inheritance.Money++;
            Assert.That(target.ImportOriginalBatch(Array.Empty<GameSaveSnapshot>(), IsCurrentVariant, new[] { record }).Error, Is.Not.Null);
            Assert.That(File.ReadAllBytes(target.GetSlotPath(98)), Is.EqualTo(published));
            Assert.That(target.GetVisibleSlotPath(1), Is.Null);
            var own = new SaveSlotStore(Path.Combine(_root, "own"));
            own.Write(98, new GameSaveSnapshot { City = "q01", Scene = "q01", CompletionSave = true, Money = 500 }, IsCurrentVariant);
            byte[] ownBytes = File.ReadAllBytes(own.GetSlotPath(98));
            record.Inheritance.Money = 500;
            Assert.That(own.ImportOriginalBatch(Array.Empty<GameSaveSnapshot>(), IsCurrentVariant, new[] { record }).Duplicates, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(own.GetSlotPath(98)), Is.EqualTo(ownBytes));
        }
#endif

        [Test]
        public void SharedSaveRejectsCorruptionForeignGameFutureVersionAndInvalidState()
        {
            var source = new SaveSlotStore(_root);
            source.Write(1, new GameSaveSnapshot { City = "m01", Scene = "2", Money = 1 }, IsCurrentVariant);
            byte[] bytes = File.ReadAllBytes(source.GetSlotPath(1));
            Assert.That(SaveSlotStore.ReadImportedSnapshot(bytes, _ => false), Is.Null);
            bytes[^1] ^= 1;
            Assert.That(SaveSlotStore.ReadImportedSnapshot(bytes, IsCurrentVariant), Is.Null);
            foreach (string payload in new[]
            {
                "{\"Version\":" + (GameSaveSnapshot.LatestSupportedVersion + 1) + "}",
                "{\"Version\":" + GameSaveSnapshot.CurrentVersion + ",\"Game\":\"FOREIGN\"}",
            })
            {
                using var sha = SHA256.Create();
                string hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", string.Empty);
                Assert.That(SaveSlotStore.ReadImportedSnapshot(Encoding.UTF8.GetBytes("PAL3SAVE " + hash + "\n" + payload), IsCurrentVariant), Is.Null);
            }
        }

        [Test]
        public void NewProcessCanReadStructuredStateAndRecoverLastGoodBackup()
        {
            var store = new SaveSlotStore(_root);
            var first = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            first.Items.Add(6201, 3);
            first.Actors.Add(0, new SavedSceneActor { Active = true, Layer = 1, X = 0.3f, Y = 2f, Z = -9.2f });
            first.World.Add(new SavedSceneObject
            {
                City = "m01",
                Scene = "1",
                Id = 5,
                State = new SceneObjectStateOverride { IsActivated = false, TimesCount = 0 }
            });
            first.Monsters.Add(new SavedSceneMonster { City = "m01", Scene = "1", Id = 29, Active = false });
#if PAL3
            first.SnowActive = true;
            first.WaterMagicActive = true;
#endif
            store.Write(1, first, IsCurrentVariant);

            var reopened = new SaveSlotStore(_root);
            var (restored, recoveredBackup) = reopened.Read(1, IsCurrentVariant);
            Assert.That(recoveredBackup, Is.False);
            Assert.That(restored.Items[6201], Is.EqualTo(3));
            Assert.That(restored.Actors[0].X, Is.EqualTo(0.3f));
            Assert.That(restored.World[0].State.IsActivated, Is.False);
            Assert.That(restored.Monsters.Count, Is.EqualTo(1));
            Assert.That(restored.Monsters[0].Scene, Is.EqualTo("1"));
            Assert.That(restored.Monsters[0].Id, Is.EqualTo(29));
            Assert.That(restored.Monsters[0].Active, Is.False);
#if PAL3
            Assert.That(restored.SnowActive, Is.True);
            Assert.That(restored.WaterMagicActive, Is.True);

            // Check the actual PAL3 file, including the serialized object override.
            var json = JObject.Parse(File.ReadAllText(store.GetSlotPath(1)).Split('\n', 2)[1]);
            Assert.That(json.Property("NativeThreePhaseCycle"), Is.Null);
            Assert.That(json.Property("NativeWater53Count"), Is.Null);
            var state = (JObject)json["World"][0]["State"];
            Assert.That(state.Property("NativeChestRecord"), Is.Null);
            Assert.That(state.Property("NativeThreePhaseRecord"), Is.Null);
            Assert.That(state.Property("RoadInteractionState"), Is.Null);
            Assert.That(state.Property("RoadNonBlocking"), Is.Null);
#endif

            first.Money = 25;
            reopened.Write(1, first, IsCurrentVariant);
            File.WriteAllText(store.GetSlotPath(1), "interrupted");
            var recovered = reopened.Read(1, IsCurrentVariant);
            Assert.That(recovered.Snapshot.Money, Is.EqualTo(17));
            Assert.That(recovered.RecoveredBackup, Is.True);

            first.Money = 41;
            reopened.Write(1, first, IsCurrentVariant);
            Assert.That(reopened.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(41));
            File.WriteAllText(store.GetSlotPath(1), "damaged");
            Assert.That(reopened.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(17));
        }

        [Test]
        public void OutOfRangeIntegerInChecksummedPrimaryFallsBackToBackup()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Money = 25;
            store.Write(1, snapshot, IsCurrentVariant);

            string path = store.GetSlotPath(1);
            var primary = JObject.Parse(File.ReadAllText(path).Split('\n', 2)[1]);
            primary["Money"] = new JRaw("9999999999999999999999999");
            string damaged = primary.ToString();
            using var sha256 = SHA256.Create();
            string digest = BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(damaged))).Replace("-", string.Empty);
            File.WriteAllText(path, $"PAL3SAVE {digest}\n{damaged}");

            var (restored, recoveredBackup) = store.Read(1, IsCurrentVariant);
            Assert.That(recoveredBackup, Is.True);
            Assert.That(restored.Money, Is.EqualTo(17));
        }

        [TestCase(0)]
        [TestCase(4097)]
        [TestCase(16 * 1024 * 1024)]
        public void StreamingReadAcceptsDataUpToTheLimit(int length)
        {
            int consumed = 0;
            byte[] data = SaveSlotStore.ReadBounded((block, count) =>
            {
                int available = Math.Min(length - consumed, Math.Min(8192, count));
                Array.Fill(block, (byte)0x3A, 0, available);
                consumed += available;
                return available;
            });

            Assert.That(data.Length, Is.EqualTo(length));
            Assert.That(consumed, Is.EqualTo(length));
            if (length > 0)
                Assert.That(data[^1], Is.EqualTo(0x3A));
        }

        [Test]
        public void StreamingReadStopsOnTheFirstByteBeyondTheLimit()
        {
            const int limit = 16 * 1024 * 1024;
            int requested = 0;
            Assert.Throws<InvalidDataException>(() => SaveSlotStore.ReadBounded((_, count) =>
            {
                requested += count;
                return count;
            }));

            Assert.That(requested, Is.EqualTo(limit + 1));
        }

        [Test]
        public void FailedSceneRestoreKeepsGoodBackupAfterReopeningStore()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Money = 25;
            store.Write(1, snapshot, IsCurrentVariant);

            Assert.That(store.Read(1, IsCurrentVariant, out string failedChecksum).Snapshot.Money, Is.EqualTo(25));
            store.MarkPrimaryRestoreFailed(1, failedChecksum);

            var reopened = new SaveSlotStore(_root);
            snapshot.Money = 41;
            reopened.Write(1, snapshot, IsCurrentVariant);
            Assert.That(reopened.ReadBackup(1, IsCurrentVariant).Money, Is.EqualTo(17));

            snapshot.Money = 72;
            reopened.Write(1, snapshot, IsCurrentVariant);
            Assert.That(reopened.ReadBackup(1, IsCurrentVariant).Money, Is.EqualTo(41));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void MissingDurableMarkerStillProtectsBackupForTheOpenStore(bool markerWriteBlocked)
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Money = 25;
            store.Write(1, snapshot, IsCurrentVariant);
            store.Read(1, IsCurrentVariant, out string failedChecksum);

            string primaryPath = store.GetSlotPath(1);
            if (markerWriteBlocked)
            {
                string markerPath = primaryPath + ".restore-failed";
                Directory.CreateDirectory(markerPath);
                store.MarkPrimaryRestoreFailed(1, failedChecksum);
                Directory.Delete(markerPath);
            }
            else
            {
                string movedPath = primaryPath + ".away";
                File.Move(primaryPath, movedPath);
                store.MarkPrimaryRestoreFailed(1, failedChecksum);
                File.Move(movedPath, primaryPath);
            }

            snapshot.Money = 41;
            store.Write(1, snapshot, IsCurrentVariant);
            Assert.That(store.ReadBackup(1, IsCurrentVariant).Money, Is.EqualTo(17));
        }

        [Test]
        public void SlotFileBelongsToTheGameAndTamperingIsDetectedBeforeValidation()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2" };
            store.Write(1, snapshot, IsCurrentVariant);
            string path = store.GetSlotPath(1);
            Assert.That(Path.GetDirectoryName(path), Is.EqualTo(Path.Combine(_root, GameSaveSnapshot.CurrentGame)));
            File.WriteAllText(path, File.ReadAllText(path).Replace("m01", "m99"));
            Assert.That(store.Read(1, _ => throw new AssertionException("Corrupt slot reached validation.")).Snapshot, Is.Null);
        }

        [Test]
        public void FailedPublishKeepsThePreviousSlotAndRemovesTheTemporaryFile()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Money = 25;
            Directory.CreateDirectory(store.GetSlotPath(1) + ".bak");
            Assert.Catch<IOException>(() => store.Write(1, snapshot, IsCurrentVariant));

            Assert.That(store.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(17));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(store.GetSlotPath(1)), "*.tmp"), Is.Empty);
        }

        [Test]
        public void InvalidNewSnapshotNeverReplacesTheExistingSave()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Version++;
            Assert.Throws<InvalidDataException>(() => store.Write(1, snapshot, IsCurrentVariant));

            Assert.That(store.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(17));
            Assert.That(File.Exists(store.GetSlotPath(1) + ".bak"), Is.False);
        }

        [Test]
        public void CompetingWritersCannotReplaceTheSameSlot()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            string path = store.GetSlotPath(1);
            using var writer = new FileStream(path + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            snapshot.Money = 42;
            var otherStore = new SaveSlotStore(_root);
            Assert.Catch<IOException>(() => otherStore.Write(1, snapshot, IsCurrentVariant));
            Assert.That(otherStore.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(17));
        }

        [Test]
        public void ADelayedOriginalSaveImportCannotOverwriteAnAlreadyPublishedSlot()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Money = 42;
            Assert.That(store.Write(1, snapshot, IsCurrentVariant, replaceExisting: false), Is.False);

            Assert.That(store.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(17));
            Assert.That(File.Exists(store.GetSlotPath(1) + ".bak"), Is.False);
        }

        [TestCase("")]
        [TestCase(".bak")]
        public void EmptySlotPublicationRejectsDirectoriesAtEitherPath(string suffix)
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            string path = store.GetSlotPath(1);
            Directory.CreateDirectory(path + suffix);
            Assert.That(store.FreeManualSlots().First(), Is.EqualTo(2));
            Assert.That(store.Write(1, snapshot, IsCurrentVariant, replaceExisting: false), Is.False);
            Assert.That(store.PublishEditorCopy(1, snapshot), Is.False);
            Assert.That(Directory.Exists(path + suffix), Is.True);
            Assert.That(File.Exists(path), Is.False);
        }

        [Test]
        public void EmptySlotPublicationRejectsABackupDirectoryCreatedDuringTheWrite()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            string path = store.GetSlotPath(1);
            Assert.Catch<IOException>(() => store.Write(1, snapshot, IsCurrentVariant, replaceExisting: false,
                onPrimaryOpened: () => Directory.CreateDirectory(path + ".bak")));
            Assert.That(Directory.Exists(path + ".bak"), Is.True);
            Assert.That(File.Exists(path), Is.False);
        }

        [TestCase("")]
        [TestCase(".bak")]
        public void EmptySlotPublicationPreservesFilesCreatedDuringTheWrite(string suffix)
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            string path = store.GetSlotPath(1);
            Assert.Catch<IOException>(() => store.Write(1, snapshot, IsCurrentVariant, replaceExisting: false,
                onPrimaryOpened: () => File.WriteAllText(path + suffix, "other save")));
            Assert.That(File.ReadAllText(path + suffix), Is.EqualTo("other save"));
            Assert.That(File.Exists(path), Is.EqualTo(suffix.Length == 0));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp"), Is.Empty);
        }

        [Test]
        public void OverwriteConfirmationMatchesPrimaryAndBackupContents()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            var empty = store.ReadPreview(1, IsCurrentVariant);
            Assert.That(empty.Revision.Occupied, Is.False);
            Assert.That(store.Write(1, snapshot, IsCurrentVariant, expectedRevision: empty.Revision), Is.True);

            var displayed = store.ReadPreview(1, IsCurrentVariant);
            snapshot.Money = 42;
            Assert.That(store.Write(1, snapshot, IsCurrentVariant, expectedRevision: displayed.Revision), Is.True);
            snapshot.Money = 60;
            Assert.That(store.Write(1, snapshot, IsCurrentVariant, expectedRevision: displayed.Revision), Is.False);
            Assert.That(store.Read(1, IsCurrentVariant).Snapshot.Money, Is.EqualTo(42));
            Assert.That(store.ReadBackup(1, IsCurrentVariant).Money, Is.EqualTo(17));

            string path = store.GetSlotPath(1);
            var sameContents = store.ReadPreview(1, IsCurrentVariant);
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(1));
            Assert.That(store.Write(1, snapshot, IsCurrentVariant, expectedRevision: sameContents.Revision), Is.False);

            File.WriteAllBytes(path, new byte[] { 0xff, 0xfe });
            var backup = store.ReadPreview(1, IsCurrentVariant);
            Assert.That(backup.RecoveredBackup, Is.True);
            Assert.That(backup.Snapshot.Money, Is.EqualTo(17));

            File.WriteAllBytes(path + ".bak", new byte[] { 0xff, 0xfe });
            Assert.That(store.Write(1, snapshot, IsCurrentVariant, expectedRevision: backup.Revision), Is.False);
            var damaged = store.ReadPreview(1, IsCurrentVariant);
            Assert.That(damaged.Revision.Occupied, Is.True);
            Assert.That(damaged.Snapshot, Is.Null);
            Assert.That(store.Write(1, snapshot, IsCurrentVariant, expectedRevision: damaged.Revision), Is.True);

            using (var oversized = File.Open(path + ".bak", FileMode.Create))
            {
                oversized.SetLength(17 * 1024 * 1024);
            }

            var unverifiable = store.ReadPreview(1, IsCurrentVariant);
            Assert.That(unverifiable.Revision.Occupied, Is.True);
            Assert.That(unverifiable.Revision.CanVerify, Is.False);
            Assert.That(unverifiable.Snapshot.Money, Is.EqualTo(60));
            Assert.That(store.Write(1, snapshot, IsCurrentVariant, expectedRevision: unverifiable.Revision), Is.False);
        }

        [Test]
        public void LoadConfirmationReadsOnlyTheApprovedPrimaryAndBackup()
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            snapshot.Money = 42;
            store.Write(1, snapshot, IsCurrentVariant);

            var displayed = store.ReadPreview(1, IsCurrentVariant);
            var approved = store.ReadForLoad(1, IsCurrentVariant, displayed.Revision);
            Assert.That(approved.SlotChanged, Is.False);
            Assert.That(approved.Snapshot.Money, Is.EqualTo(42));
            Assert.That(approved.RecoveredBackup, Is.False);

            snapshot.Money = 60;
            new SaveSlotStore(_root).Write(1, snapshot, IsCurrentVariant);
            var changed = store.ReadForLoad(1, IsCurrentVariant, displayed.Revision);
            Assert.That(changed.SlotChanged, Is.True);
            Assert.That(changed.Snapshot, Is.Null);
            Assert.That(approved.ReadBackup().Money, Is.EqualTo(17));

            string path = store.GetSlotPath(1);
            File.WriteAllText(path, "damaged");
            var backup = store.ReadPreview(1, IsCurrentVariant);
            Assert.That(backup.RecoveredBackup, Is.True);
            var approvedBackup = store.ReadForLoad(1, IsCurrentVariant, backup.Revision);
            Assert.That(approvedBackup.RecoveredBackup, Is.True);
            Assert.That(approvedBackup.Snapshot.Money, Is.EqualTo(42));

            File.SetLastWriteTimeUtc(path + ".bak", File.GetLastWriteTimeUtc(path + ".bak").AddMinutes(1));
            Assert.That(store.ReadForLoad(1, IsCurrentVariant, backup.Revision).SlotChanged, Is.True);
        }

        [Test]
        public void DevelopmentTextFilesDoNotOccupySaveSlots()
        {
            var store = new SaveSlotStore(_root);
            Directory.CreateDirectory(_root);
            File.WriteAllText(Path.Combine(_root, "slot_1_v2.txt"), "ResetGameState");

            Assert.That(store.GetVisibleSlotPath(1), Is.Null);
            Assert.That(store.Read(1, IsCurrentVariant).Snapshot, Is.Null);
        }

        [TestCase(false, 0, false)]
        [TestCase(true, 0, false)]
        [TestCase(false, 32, false)]
        [TestCase(true, 32, false)]
        [TestCase(true, 32, true)]
        public void SavingCannotShadowOrOverwriteNewerFormat(bool futureBackup, int depth, bool missingPrimary)
        {
            var store = new SaveSlotStore(_root);
            var snapshot = new GameSaveSnapshot { City = "m01", Scene = "2", Money = 17 };
            store.Write(1, snapshot, IsCurrentVariant);
            string primary = store.GetSlotPath(1);
            string existing = File.ReadAllText(primary);
            string unknownData = new string('[', depth) + "true" + new string(']', depth);
            string payload = $"{{\"AddedInNewerVersion\":{unknownData},\"Version\":{GameSaveSnapshot.LatestSupportedVersion + 1}}}";
            using var sha256 = SHA256.Create();
            string digest = BitConverter.ToString(sha256.ComputeHash(Encoding.UTF8.GetBytes(payload))).Replace("-", string.Empty);
            string future = $"PAL3SAVE {digest}\n{payload}";
            string futurePath = futureBackup ? primary + ".bak" : primary;
            File.WriteAllText(futurePath, future);
            if (missingPrimary)
                File.Delete(primary);

            snapshot.Money = 42;
            Assert.Throws<InvalidDataException>(() => store.Write(1, snapshot, IsCurrentVariant));
            Assert.That(File.ReadAllText(futurePath), Is.EqualTo(future));
            if (missingPrimary)
                Assert.That(File.Exists(primary), Is.False);
            else
                Assert.That(File.ReadAllText(primary), Is.EqualTo(futureBackup ? existing : future));
        }

        [Test]
        public void OriginalArchiveHeaderRejectsTruncationAndTheOtherGameBeforeResourceLookup()
        {
#if PAL3
            const int foreignPointerTable = 0xA0, foreignHeader = 0xE0, foreignLocale = 0x1E4;
#elif PAL3A
            const int foreignPointerTable = 0x98, foreignHeader = 0xDC, foreignLocale = 0x1D0;
#endif
            byte[] foreign = new byte[foreignHeader + foreignLocale];
            Encoding.ASCII.GetBytes("PAL\0").CopyTo(foreign, 0);
            foreign[4] = 1;
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(foreign.AsSpan(foreignPointerTable), foreignHeader);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(foreign.AsSpan(foreignPointerTable + 4), foreign.Length);
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(foreign, null, null));
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(new byte[15], null, null));
        }

#if PAL3A
        [Test]
        public void OriginalPlaneFogOnlyOmitsExactDefaults()
        {
            var data = new byte[0x34];
            data[0] = 2;
            BitConverter.GetBytes(100f).CopyTo(data, 0x1C);
            BitConverter.GetBytes(1f).CopyTo(data, 0x28);
            var horizontal = OriginalSaveImporter.ReadFog(data);
            Assert.That(horizontal.PlaneNormal, Is.Null);
            Assert.That(horizontal.End, Is.Zero);

            BitConverter.GetBytes(0f).CopyTo(data, 0x28);
            BitConverter.GetBytes(0.000001f).CopyTo(data, 0x24);
            var small = OriginalSaveImporter.ReadFog(data);
            Assert.That(small.PlaneNormal.Value.X, Is.EqualTo(0.000001f));
            Assert.That(small.PlaneNormal.Value.Y, Is.Zero);
        }

        [TestCase(0)]
        [TestCase(2)]
        public void OriginalFogPreservesKnownFalloffWhileDistanceFogIsInactive(int mode)
        {
            var data = new byte[0x34];
            data[0] = (byte)mode;
            foreach (int falloff in new[] { 1, 2 })
            {
                BitConverter.GetBytes(falloff).CopyTo(data, 0x14);
                Assert.That(OriginalSaveImporter.ReadFog(data).NativeFalloff, Is.EqualTo(falloff));
            }
            // Unrecognized bytes in an inactive field must not force another import.
            BitConverter.GetBytes(-1).CopyTo(data, 0x14);
            Assert.That(OriginalSaveImporter.ReadFog(data).NativeFalloff, Is.Zero);
        }

        [Test]
        public void OriginalFogValidatesOnlyParametersUsedByItsMode()
        {
            var data = new byte[0x34];
            BitConverter.GetBytes(float.NaN).CopyTo(data, 0x24);
            BitConverter.GetBytes(float.NaN).CopyTo(data, 0x30);
            Assert.That(OriginalSaveImporter.ReadFog(data).IsValid(), Is.True);
            data[0] = 1;
            BitConverter.GetBytes(1.0000001f).CopyTo(data, 16);
            Assert.That(OriginalSaveImporter.ReadFog(data).Alpha, Is.EqualTo(255f));
            Assert.That(OriginalSaveImporter.ReadFog(data).IsValid(), Is.True);
            data[0] = 2;
            Assert.That(OriginalSaveImporter.ReadFog(data).IsValid(), Is.False);
            BitConverter.GetBytes(10f).CopyTo(data, 0x30);
            Assert.That(OriginalSaveImporter.ReadFog(data).IsValid(), Is.False);
            BitConverter.GetBytes(0f).CopyTo(data, 0x24);
            BitConverter.GetBytes(float.NaN).CopyTo(data, 0x18);
            Assert.That(OriginalSaveImporter.ReadFog(data).IsValid(), Is.True);
        }

        [Test]
        public void TaskPicturesOptIntoNewerSlotProtectionOnlyWhenPresent()
        {
            var store = new SaveSlotStore(_root);
            var save = new GameSaveSnapshot { City = "q01", Scene = "n04", TaskOrder = new[] { "023" } };
            store.Write(1, save, IsCurrentVariant);
            Assert.That(store.Read(1, IsCurrentVariant).Snapshot.Version, Is.EqualTo(2));
            save.TaskPictures = new()
            {
                ["023"] = new byte[] { 1, 2, 3 }
            };
            Assert.That(save.Version, Is.EqualTo(GameSaveSnapshot.TaskPictureVersion));
            store.Write(2, save, value => GameSaveSnapshot.SupportsVersion(value.Version));
            var reread = store.Read(2, value => GameSaveSnapshot.SupportsVersion(value.Version)).Snapshot;
            Assert.That(reread.Version, Is.EqualTo(GameSaveSnapshot.TaskPictureVersion));
            Assert.That(reread.TaskPictures["023"], Is.EqualTo(save.TaskPictures["023"]));
            Assert.That(store.Read(2, IsCurrentVariant).Snapshot, Is.Null);
        }

        [Test]
        public void OriginalTasksUseDefinitionRowsAndOnlyUpgradeKnownArcImports()
        {
            var definitions = new TaskDefinitionFile(new[]
            {
                new Task { Id = "001", Type = "1" }, new Task { Id = "071", Type = "0" },
            });
            var data = new byte[4 + 0x8C];
            data[0] = 1;
            data[8] = 1;
            var save = new GameSaveSnapshot();
            OriginalSaveImporter.ReadTasks(data, save, definitions);
            Assert.That(save.OpenedTasks, Is.EqualTo(new[] { "071" }));
            data[4] = 1;
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadTasks(data, save, definitions));
            data[8] = 2;
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadTasks(data, save, definitions));

            using var manager = new TaskManager(definitions);
            var legacy = new GameSaveSnapshot
            {
                OriginalArchiveSha256 = new string('a', 64),
                OpenedTasks = new[] { "001" },
                CompletedTasks = new[] { "000" },
                TaskOrder = new[] { "001", "000" },
                CompletedTaskSlots = new[] { "000" },
            };
            var upgraded = manager.ResolveOriginalTasks(legacy);
            Assert.That(upgraded.OpenedTasks, Is.EqualTo(new[] { "071" }));
            Assert.That(upgraded.CompletedTasks, Is.EqualTo(new[] { "001" }));
            Assert.That(upgraded.TaskOrder, Is.EqualTo(new[] { "071", "001" }));
            Assert.That(upgraded.CompletedTaskSlots, Is.EqualTo(new[] { "001" }));
            Assert.That(legacy.CompletedTaskSlots, Is.EqualTo(new[] { "000" }));
            Assert.That(legacy.OpenedTasks, Is.EqualTo(new[] { "001" }));
            legacy.OriginalImportRevision = OriginalSaveImporter.TaskIndexFixRevision;
            Assert.That(manager.ResolveOriginalTasks(legacy), Is.SameAs(legacy));
            legacy.OriginalImportRevision = 0;
            legacy.OriginalArchiveSha256 = null;
            Assert.That(manager.ResolveOriginalTasks(legacy), Is.SameAs(legacy));
        }

        [Test]
        public void OriginalTaskTailPreservesInvalidSeekAndDefaultsOnlyInvalidScales()
        {
            const int tail = 4 + 0x8C;
            var data = new byte[tail + 24];
            data[0] = 1;
            data[tail] = 7;
            float[] scales = { 1f, -1f, 0.3f, float.NaN, 0f };
            var save = new GameSaveSnapshot();
            for (int i = 0; i < scales.Length; i++)
            {
                save.Actors.Add(i, new SavedSceneActor());
                BitConverter.GetBytes(scales[i]).CopyTo(data, tail + 4 + i * 4);
            }
            var definitions = new TaskDefinitionFile(new[] { new Task { Id = "094", Type = "0" } });
            OriginalSaveImporter.ReadTasks(data, save, definitions);
            Assert.That(save.NativeTaskSeek, Is.EqualTo(7));
            Assert.That(save.SelectedTaskId, Is.Null);
            for (int i = 0; i < scales.Length; i++)
                Assert.That(save.Actors[i].Scale, Is.EqualTo(i == 2 ? 0.3f : 1f));
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadTasks(data[..^1], save, definitions));
        }

        [TestCase(-1)]
        [TestCase(7)]
        public void EditingTaskCompletionKeepsUnmappedNativeSeek(int seek)
        {
            // PAL3A archives can have an open main task with SEEK still at -1.
            var definitions = new TaskDefinitionFile(new[] { new Task { Id = "094", Type = "0" } });
            var save = new GameSaveSnapshot
            {
                OpenedTasks = new[] { "094" },
                TaskOrder = new[] { "094" },
                NativeTaskSeek = seek,
            };

            TaskManager.EditTask(save, definitions, "094", 2);
            Assert.That(save.CompletedTaskSlots, Is.EqualTo(new[] { "094" }));
            Assert.That(save.SelectedTaskId, Is.Null);
            Assert.That(save.NativeTaskSeek, Is.EqualTo(seek));

            TaskManager.EditTask(save, definitions, "094", 1);
            Assert.That(save.OpenedTasks, Is.EqualTo(new[] { "094" }));
            Assert.That(save.NativeTaskSeek, Is.EqualTo(seek));
        }

        [Test]
        public void LegacyOpenStageCannotHideCompletedTerminalStage()
        {
            var definitions = new TaskDefinitionFile(new[]
            {
                new Task { Id = "023", Type = "8" },
                new Task { Id = "024", Type = "8", IsLastOne = "1" },
            });
            using var manager = new TaskManager(definitions);
            manager.Execute(new TaskOpenCommand("023"));
            manager.Execute(new TaskOpenCommand("024"));
            manager.Execute(new TaskCompleteCommand("024"));
            var opened = manager.GetOpenedTaskIds();
            var completed = manager.GetCompletedTaskIds();
            Assert.That(opened, Is.EqualTo(new[] { "023" }));
            manager.RestoreTasks(opened, completed);
            Assert.That(manager.GetTaskOrder(), Is.EqualTo(new[] { "024" }));
            Assert.That(manager.GetCompletedTaskSlots(), Is.EqualTo(new[] { "024" }));
            Assert.That(manager.GetOpenedTaskIds(), Is.EqualTo(opened));
            Assert.That(manager.GetCompletedTaskIds(), Is.EqualTo(completed));

            manager.RestoreTasks(opened, completed, order: opened, completedSlots: Array.Empty<string>());
            Assert.That(manager.GetTaskOrder(), Is.EqualTo(opened));
            Assert.That(manager.GetCompletedTaskSlots(), Is.Empty);
        }

        [Test]
        public void LegacyIntermediateCompletionDoesNotFinishTheNextStage()
        {
            var definitions = new TaskDefinitionFile(new[]
            {
                new Task { Id = "023", Type = "8" },
                new Task { Id = "024", Type = "8", IsLastOne = "1" },
            });
            using var manager = new TaskManager(definitions);
            manager.RestoreTasks(Array.Empty<string>(), new[] { "023" });
            Assert.That(manager.IsCompleted("023"), Is.False);
            manager.Execute(new TaskOpenCommand("024"));
            Assert.That(manager.IsCompleted("024"), Is.False);
            manager.Execute(new TaskCompleteCommand("024"));
            Assert.That(manager.IsCompleted("024"), Is.True);
            manager.RestoreTasks(Array.Empty<string>(), new[] { "023" }, order: new[] { "023" });
            Assert.That(manager.IsCompleted("023"), Is.True, "Explicit native slot flags are authoritative.");
        }

        [Test]
        public void TaskStagesReplaceInPlaceAndKeepTheirOwnCompletionAndSelection()
        {
            var definitions = new TaskDefinitionFile(new[]
            {
                new Task { Id = "101", Type = "0" }, new Task { Id = "104", Type = "0" },
                new Task { Id = "025", Type = "9" }, new Task { Id = "023", Type = "8" },
                new Task { Id = "024", Type = "8", IsLastOne = "1" },
            });
            using var manager = new TaskManager(definitions);
            manager.Execute(new TaskOpenCommand("025"));
            manager.Execute(new TaskOpenCommand("023"));
            manager.SelectTask("023");
            manager.Execute(new TaskOpenCommand("101"));
            Assert.That(manager.NativeTaskSeek, Is.EqualTo(2));
            manager.Execute(new TaskOpenCommand("104"));
            manager.Execute(new TaskCompleteCommand("101"));
            manager.Execute(new TaskCompleteCommand("023"));
            manager.Execute(new TaskOpenCommand("024"));
            Assert.That(manager.IsCompleted("024"), Is.False);
            Assert.That(manager.IsCompleted("104"), Is.False);
            manager.Execute(new TaskCompleteCommand("024"));
            var save = new GameSaveSnapshot
            {
                OpenedTasks = manager.GetOpenedTaskIds(),
                CompletedTasks = manager.GetCompletedTaskIds(),
                TaskOrder = manager.GetTaskOrder(),
                CompletedTaskSlots = manager.GetCompletedTaskSlots(),
                SelectedTaskId = manager.SelectedTaskId,
                NativeTaskSeek = manager.NativeTaskSeek,
            };
            Assert.That(save.TaskOrder, Is.EqualTo(new[] { "104", "025", "024" }));
            Assert.That(save.SelectedTaskId, Is.EqualTo("024"));
            Assert.That(save.CompletedTasks, Does.Contain("101"));
            Assert.That(save.CompletedTaskSlots, Is.EqualTo(new[] { "024" }));
            TaskManager.EditTask(save, definitions, "025", 0);
            Assert.That(save.NativeTaskSeek, Is.EqualTo(1));
            manager.RestoreTasks(save.OpenedTasks, save.CompletedTasks, save.SelectedTaskId,
                save.NativeTaskSeek, save.TaskOrder, save.CompletedTaskSlots);
            Assert.That(manager.GetTaskOrder(), Is.EqualTo(new[] { "104", "024" }));
            Assert.That(manager.IsCompleted("024"), Is.True);
            Assert.That(manager.GetSelectedIndex(manager.GetMenuTasks()), Is.EqualTo(1));
            TaskManager.EditTask(save, definitions, "101", 1);
            Assert.That(save.OpenedTasks, Is.EqualTo(new[] { "101" }));
            Assert.That(save.TaskOrder, Is.EqualTo(new[] { "101", "024" }));

            TaskManager.EditTask(save, definitions, "024", 0);
            Assert.That(save.SelectedTaskId, Is.Null);
            Assert.That(save.NativeTaskSeek, Is.Null);
        }

        [Test]
        public void TaskSelectionSurvivesFilteringAndChangesOnlyOnSelection()
        {
            using var manager = new TaskManager(new TaskDefinitionFile(new[]
            {
                new Task { Id = "092" }, new Task { Id = "024" }, new Task { Id = "022" },
            }));
            string[] opened = { "092", "missing", "024", "022" };
            manager.RestoreTasks(opened, new[] { "010" }, "024", 3, new[] { "092", "missing", "024", "022", "010" });
            Assert.That(manager.GetSelectedIndex(manager.GetOpenedTasks()), Is.EqualTo(1));
            Assert.That(manager.NativeTaskSeek, Is.EqualTo(3));
            manager.SelectTask("022");
            Assert.That(manager.SelectedTaskId, Is.EqualTo("022"));
            Assert.That(manager.NativeTaskSeek, Is.EqualTo(3));
            manager.Execute(new TaskCompleteCommand("022"));
            Assert.That(manager.GetSelectedIndex(manager.GetOpenedTasks()), Is.Zero);
            var menu = manager.GetMenuTasks();
            Assert.That(menu[manager.GetSelectedIndex(menu)].Id, Is.EqualTo("022"));
            Assert.That(manager.IsCompleted("022"), Is.True);
            manager.RestoreTasks(opened, Array.Empty<string>());
            Assert.That(manager.SelectedTaskId, Is.Null);
            Assert.That(manager.GetSelectedIndex(manager.GetOpenedTasks()), Is.Zero);
        }

        [Test]
        public void DisposingServicesUnregistersTheTaskManager()
        {
            var hud = new GameObject("Disposed task HUD");
            try
            {
                hud.SetActive(false);
                var manager = new TaskManager(new TaskDefinitionFile(Array.Empty<Task>()));
                var registry = Command.CommandExecutorRegistry<Core.Command.ICommand>.Instance;
                Assert.That(registry.GetRegisteredExecutors<TaskOpenCommand>(), Has.Member(manager));
                IDisposable service = manager;
                service.Dispose();
                Assert.That(registry.GetRegisteredExecutors<TaskOpenCommand>(), Has.No.Member(manager));
            }
            finally { UnityEngine.Object.DestroyImmediate(hud); }
        }

        [Test]
        public void MainTaskObjectiveProgressSurvivesStructuredSave()
        {
            var hud = new GameObject("Test objective HUD");
            TaskManager tasks = null;
            try
            {
                hud.SetActive(false);
                var text = hud.AddComponent<TextMeshProUGUI>();
                var definitions = new TaskDefinitionFile(new[]
                {
                    new Task { Id = "first", Type = "0", Description = "First objective" },
                    new Task { Id = "second", Type = "0", Description = "Second objective" },
                    new Task { Id = "side", Type = "1", Description = "Side objective" },
                });

                tasks = new TaskManager(definitions);
                tasks.Execute(new TaskOpenCommand("first"));
                tasks.Execute(new TaskOpenCommand("second"));
                tasks.Execute(new TaskOpenCommand("side"));
                tasks.Execute(new TaskOpenCommand("unknown"));
                Assert.That(tasks.GetTaskDescriptions(), Does.Contain("Second objective"));
                tasks.Execute(new TaskCompleteCommand("side"));
                Assert.That(tasks.GetTaskDescriptions(), Does.Contain("Second objective"));
                tasks.Execute(new TaskOpenCommand("first"));
                Assert.That(tasks.GetTaskDescriptions(), Does.Contain("First objective"));

                var snapshot = new GameSaveSnapshot
                {
                    City = "test",
                    Scene = "test",
                    OpenedTasks = tasks.GetOpenedTaskIds(),
                    CompletedTasks = tasks.GetCompletedTaskIds(),
                };
                var store = new SaveSlotStore(_root);
                store.Write(1, snapshot, IsCurrentVariant);

                tasks.Execute(new ResetGameStateCommand());
                Assert.That(tasks.GetTaskDescriptions(), Is.Empty);
                Assert.That(tasks.GetOpenedTaskIds(), Is.Empty);
                Assert.That(tasks.GetCompletedTaskIds(), Is.Empty);
                var restored = new SaveSlotStore(_root).Read(1, IsCurrentVariant).Snapshot;
                Assert.That(restored.OpenedTasks, Is.EqualTo(new[] { "second", "unknown", "first" }));

                tasks.RestoreTasks(restored.OpenedTasks, restored.CompletedTasks);
                Assert.That(tasks.GetTaskDescriptions(), Does.Contain("First objective"));
                Assert.That(tasks.GetCompletedTaskIds(), Is.EqualTo(new[] { "side" }));
                tasks.Execute(new TaskCompleteCommand("first"));
                Assert.That(tasks.GetTaskDescriptions(), Does.Contain("Second objective"));
                tasks.Execute(new TaskCompleteCommand("second"));
                Assert.That(tasks.GetTaskDescriptions(), Is.Empty);
                Assert.That(tasks.GetOpenedTaskIds(), Is.EqualTo(new[] { "unknown" }));
            }
            finally
            {
                tasks?.Dispose();
                UnityEngine.Object.DestroyImmediate(hud);
            }
        }
#endif

        private static bool IsCurrentVariant(GameSaveSnapshot snapshot) =>
            snapshot.Game == GameSaveSnapshot.CurrentGame && snapshot.Version == GameSaveSnapshot.CurrentVersion;
    }
}
