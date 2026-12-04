// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class WaterSlotsLoadProbe : IDisposable,
            ICommandExecutor<ScenePreLoadingNotification>, ICommandExecutor<ScenePostLoadingNotification>
        {
            internal Action BeforeCreate;
            internal Action<GameScene> AfterTypedLoad;

            internal WaterSlotsLoadProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(ScenePreLoadingNotification command)
            {
                if (command.NewSceneInfo.Is("m17", "2"))
                    BeforeCreate?.Invoke();
            }

            public void Execute(ScenePostLoadingNotification command)
            {
                if (command.NewSceneInfo.Is("m17", "2"))
                    AfterTypedLoad?.Invoke(Get<SceneManager>().GetCurrentScene());
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class WaterSlotsErrors : IDisposable
        {
            private readonly bool _allowMissingScene;
            private readonly List<string> _errors = new();
            internal readonly List<int?> CounterAtExpectedFailure = new();

            internal WaterSlotsErrors(bool allowMissingScene = false)
            {
                _allowMissingScene = allowMissingScene;
                Application.logMessageReceived += Record;
            }

            private void Record(string message, string stack, LogType type)
            {
                // The sole intentional fault is the existing named missing
                // scene, caught by real SaveManager.HandleRestoreFailure.
                if (_allowMissingScene && message.Contains("Unable to restore saved scene:") &&
                    message.Contains("FileNotFoundException:") && message.Contains("missing_qa_scene"))
                {
                    CounterAtExpectedFailure.Add(Get<SceneStateManager>().NativeWater53.Value);
                    return;
                }
                if (type is LogType.Error or LogType.Exception || message.Contains("Exception:"))
                    _errors.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Record;
                Assert.That(_errors, Is.Empty, "Only the explicitly named missing-scene fault is allowed.");
            }
        }

        private static WaterSurfaceObject WaterSlotsCurrent(GameScene scene)
        {
            Assert.That(scene.GetSceneInfo().Is("m17", "2"), Is.True);
            var water = scene.GetSceneObject(3) as WaterSurfaceObject;
            Assert.That(water, Is.Not.Null);
            Assert.That(water.UsesNativeWater && water.IsActivated, Is.True);
            Assert.That(water.ObjectInfo.RawParameters[0], Is.EqualTo(-4f));
            Assert.That(water.ObjectInfo.RawParameters[1], Is.EqualTo(20f));
            Assert.That(water.GetGameEntity().IsNullOrDisposed(), Is.False);
            return water;
        }

        private static NativeSceneObjectRecord WaterSlotsSavedChild(GameSaveSnapshot snapshot)
        {
            var records = snapshot.World.Where(item => item.Id == 3 &&
                item.City.Equals("m17", StringComparison.OrdinalIgnoreCase) && item.Scene == "2").ToArray();
            Assert.That(records, Has.Length.EqualTo(1));
            Assert.That(records[0].State.NativeWaterRecord, Is.Not.Null);
            return records[0].State.NativeWaterRecord;
        }

        private static void WaterSlotsClear99(SaveSlotStore store)
        {
            Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
            string primary = store.GetSlotPath(99);
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(primary)))
                if (Path.GetFileName(file).StartsWith(Path.GetFileName(primary), StringComparison.Ordinal))
                    File.Delete(file);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterSlotsTwiceSavedInfoStaysRawAndActualLoadInstallsCounterBeforeCreate()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new WaterSlotsErrors();
            using var process = new NativeWaterProcessScope();
            using var world = new NativeChestAllocationWorldScope();
            using var files = new SceneStorageSlotScope();
            WaterSurfaceObject water = NativeWaterFixture(out GameScene scene);
            var counter = Get<SceneStateManager>().NativeWater53;
            float authoredY = water.ObjectInfo.GameBoxPosition.Y;
            NativeWaterDispatchRealLink(scene);
            scene.TickScriptObjectMovements(6f, 0d);
            Assert.That(water.HasNativeWaterMotion, Is.False);
            Assert.That(water.NativeInteractionState, Is.Zero);
            Assert.That(counter.Value, Is.EqualTo(1));
            float savedY = water.ObjectInfo.GameBoxPosition.Y;
            Assert.That(savedY, Is.EqualTo(authoredY - 20f).Within(0.00001f));

            // Controlled valid v2 snapshot history, not an original ARC or a
            // claim that this maze admits ordinary manual menu saves.
            counter.Restore(3);
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            bool Validate(GameSaveSnapshot value) => (bool)Call(saves, "ValidateSnapshot", value);
            var first = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(first.KeepSceneEntryObjectChanges, Is.True);
            Assert.That(first.NativeWater53Count, Is.EqualTo(3));
            Assert.That(WaterSlotsSavedChild(first).Info.GameBoxPosition.Y, Is.EqualTo(savedY));
            Assert.That(slots.Write(99, first, Validate), Is.True);
            var second = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(second.NativeWater53Count, Is.EqualTo(3));
            Assert.That(slots.Write(99, second, Validate), Is.True);
            Assert.That(counter.Value, Is.EqualTo(3));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(savedY), "Saving twice cannot move or normalize live water.");
            Assert.That(WaterSlotsSavedChild(first).Info.GameBoxPosition.Y, Is.EqualTo(savedY));
            Assert.That(WaterSlotsSavedChild(second).Info.GameBoxPosition.Y, Is.EqualTo(savedY));
            GameSaveSnapshot primary = slots.Read(99, Validate).Snapshot;
            GameSaveSnapshot backup = slots.ReadBackup(99, Validate);
            Assert.That(primary.NativeWater53Count, Is.EqualTo(3));
            Assert.That(backup.NativeWater53Count, Is.EqualTo(3));
            Assert.That(WaterSlotsSavedChild(primary).Info.GameBoxPosition.Y, Is.EqualTo(savedY));
            Assert.That(WaterSlotsSavedChild(backup).Info.GameBoxPosition.Y, Is.EqualTo(savedY));

            counter.Restore(7);
            using var probe = new WaterSlotsLoadProbe();
            int preCount = 0, postCount = 0;
            int? beforeCreate = null, afterTyped = null;
            float? loadedY = null, renderedY = null;
            probe.BeforeCreate = () =>
            {
                preCount++;
                beforeCreate = counter.Value;
            };
            probe.AfterTypedLoad = loaded =>
            {
                postCount++;
                afterTyped = counter.Value;
                var actual = (WaterSurfaceObject)loaded.GetSceneObject(3);
                loadedY = actual.ObjectInfo.GameBoxPosition.Y;
                renderedY = actual.GetGameEntity().Transform.Position.y;
            };
            bool validated = false;
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                () => validated = true, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "Real slot99 water restore and entry completion");
            Assert.That(validated, Is.True);
            Assert.That(preCount, Is.EqualTo(1));
            Assert.That(postCount, Is.EqualTo(1));
            Assert.That(beforeCreate, Is.EqualTo(3), "The saved counter replaces live7 before actual scene construction.");
            Assert.That(afterTyped, Is.EqualTo(3));
            float expectedY = savedY - 60f;
            Assert.That(loadedY, Is.EqualTo(expectedY));
            Assert.That(renderedY, Is.EqualTo(expectedY / 20f).Within(0.00001f));
            water = WaterSlotsCurrent(Get<SceneManager>().GetCurrentScene());
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(expectedY));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.Not.EqualTo(authoredY - 60f), "Typed OnLoad projects savedInfo, not authoredInfo.");
            Assert.That(water.HasNativeWaterMotion, Is.False);
            Assert.That(counter.Value, Is.EqualTo(3));
            Assert.That(WaterSlotsSavedChild(slots.Read(99, Validate).Snapshot).Info.GameBoxPosition.Y, Is.EqualTo(savedY));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterSlotsFailedCandidateRollsBackProcessBeforeActualPreviousOrBackupRestore()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var errors = new WaterSlotsErrors(allowMissingScene: true);
            using var process = new NativeWaterProcessScope();
            using var world = new NativeChestAllocationWorldScope();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var counter = Get<SceneStateManager>().NativeWater53;
            bool Validate(GameSaveSnapshot value) => (bool)Call(saves, "ValidateSnapshot", value);

            foreach (bool useBackup in new[] { false, true })
            {
                WaterSlotsClear99(slots);
                counter.Restore(0);
                GameScene scene = ObjectMovementLoad("m17", "2");
                WaterSurfaceObject water = WaterSlotsCurrent(scene);
                float rawY = water.ObjectInfo.GameBoxPosition.Y;
                Assert.That(water.HasNativeWaterMotion, Is.False);
                counter.Restore(7);
                Assert.That((bool)Call(saves, "CanCaptureSnapshot"), Is.True);

                if (useBackup)
                {
                    counter.Restore(5);
                    var goodBackup = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                    Assert.That(goodBackup.NativeWater53Count, Is.EqualTo(5));
                    Assert.That(WaterSlotsSavedChild(goodBackup).Info.GameBoxPosition.Y, Is.EqualTo(rawY));
                    Assert.That(slots.Write(99, goodBackup, Validate), Is.True);
                    counter.Restore(7);
                }
                var candidate = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                candidate.NativeWater53Count = 3;
                Assert.That(Validate(candidate), Is.True);
                Assert.That(slots.Write(99, candidate, Validate), Is.True);
                var approvedRevision = saves.GetSlotCardData(99).Revision;
                var read = slots.ReadForLoad(99, Validate, approvedRevision);
                Assert.That(read.SlotChanged || read.RecoveredBackup, Is.False);
                Assert.That(read.Snapshot, Is.Not.Null);
                Assert.That(read.ReadBackup, Is.Not.Null);
                Assert.That(read.Snapshot.NativeWater53Count, Is.EqualTo(3));
                Assert.That(read.Snapshot.City, Is.EqualTo("m17").IgnoreCase);
                Assert.That(read.Snapshot.Scene, Is.EqualTo("2"));
                Assert.That(Validate(read.Snapshot), Is.True);
                // The file and its approved backup are legal. Only AFTER
                // validation/read approval do we inject the named resource
                // failure into the returned in-memory restore candidate.
                read.Snapshot.City = "missing_qa_scene";
                GameSaveSnapshot stillValidOnDisk = slots.Read(99, Validate).Snapshot;
                Assert.That(stillValidOnDisk, Is.Not.Null);
                Assert.That(stillValidOnDisk.City, Is.EqualTo("m17").IgnoreCase);
                Assert.That(stillValidOnDisk.Scene, Is.EqualTo("2"));
                Assert.That(stillValidOnDisk.NativeWater53Count, Is.EqualTo(3));
                Assert.That(saves.GetSlotCardData(99).Revision.Matches(approvedRevision), Is.True);

                using var probe = new WaterSlotsLoadProbe();
                int preloadCalls = 0, postloadCalls = 0, backupCallbacks = 0, validatedCalls = 0;
                int? counterBeforeRecoveryHeader = null, counterAtRecoveryCreate = null;
                float? recoveryY = null;
                bool candidateRestored = false;
                probe.BeforeCreate = () =>
                {
                    preloadCalls++;
                    counterAtRecoveryCreate = counter.Value;
                };
                probe.AfterTypedLoad = loaded =>
                {
                    postloadCalls++;
                    recoveryY = ((WaterSurfaceObject)loaded.GetSceneObject(3)).ObjectInfo.GameBoxPosition.Y;
                };
                GameSaveSnapshot ReadApprovedBackupAfterRollback()
                {
                    backupCallbacks++;
                    // This observation is before Restore(backup/previous) can
                    // reinstall another header and mask a missing rollback.
                    counterBeforeRecoveryHeader = counter.Value;
                    return read.ReadBackup();
                }
                int expectedFaultCount = errors.CounterAtExpectedFailure.Count + 1;
                Call(saves, "RestoreWithRecovery", read.Snapshot,
                    (Action)(() => validatedCalls++), (Action)(() => candidateRestored = true),
                    (Func<GameSaveSnapshot>)ReadApprovedBackupAfterRollback, false);
                yield return Wait(() => !saves.IsRestoring, "Named failed water candidate recovers its actual previous/backup scene");
                Assert.That(validatedCalls, Is.EqualTo(1));
                Assert.That(candidateRestored, Is.False);
                Assert.That(backupCallbacks, Is.EqualTo(1));
                Assert.That(errors.CounterAtExpectedFailure, Has.Count.EqualTo(expectedFaultCount));
                Assert.That(errors.CounterAtExpectedFailure.Last(), Is.EqualTo(3), "Candidate misc was installed before the real resource failure.");
                Assert.That(counterBeforeRecoveryHeader, Is.EqualTo(7), "Rollback precedes reading the approved backup or restoring the previous snapshot.");
                int expectedCounter = useBackup ? 5 : 7;
                Assert.That(preloadCalls, Is.EqualTo(1));
                Assert.That(postloadCalls, Is.EqualTo(1));
                Assert.That(counterAtRecoveryCreate, Is.EqualTo(expectedCounter));
                Assert.That(counter.Value, Is.EqualTo(expectedCounter));
                float expectedY = rawY - expectedCounter * 20f;
                Assert.That(recoveryY, Is.EqualTo(expectedY));
                water = WaterSlotsCurrent(Get<SceneManager>().GetCurrentScene());
                Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(expectedY));
                Assert.That(water.HasNativeWaterMotion, Is.False);
                Assert.That(water.NativeInteractionState, Is.Zero);
                AssertQaAudioMuted();
            }
        }
    }
}
#endif
