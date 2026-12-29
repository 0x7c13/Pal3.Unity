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
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using UI;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Script.Waiter;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MechanismPlayTests : PlayTestBase
    {
        // Actual installed M17 block1301: real27/85, three1.5s SCE1 waits,
        // camera188/189 and input restoration; no scene redirect or fake wait.
        private const string NativeWaterEntry1301Bytes = "GwAAAAAAAAACAAAAAgAAAFUAAAAAAAAABAAAAFUAAAABAAAABQAAAAIAAAABAAAAAQAAAAAAwD8CAAAAAgAAAFUAAAAAAAAABgAAAFUAAAAAAAAAGQAAAAIAAAABAAAAvAAAAAAAAAB7NB9EAAAAAKSgDsQBAAAAAADAPwIAAAACAAAAVQAAAAAAAAAHAAAAVQAAAAAAAAAYAAAAAgAAAAEAAAC8AAAAAAAAAHs0UkQAAAAAj4I+wwEAAAAAAMA/vQAAAAEAAAAbAAAAAQAAAA==";

        private sealed class NativeWaterEntryRestoreCancellation : IDisposable
        {
            private readonly SaveManager _saves;

            internal NativeWaterEntryRestoreCancellation(SaveManager saves) => _saves = saves;

            public void Dispose()
            {
                // Only a failing/aborted test can leave the restore pending.
                // Cancel its real generation before outer scopes restore the
                // process counter/world; never privately finish an old load.
                if (_saves.IsRestoring)
                    _saves.Execute(new ResetGameStateCommand());
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterRealSlotEntryMotionCompletesDuringInitializationAndFinishRestoreRetainsItsNewCounter()
        {
            // Observe Boot and all cleanup errors, without an allowlist.
            using var errors = new NativeWaterUnexpectedErrors();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var process = new NativeWaterProcessScope();
            using var globals = new GhostAiFrameGlobals();
            using var world = new NativeChestAllocationWorldScope();
            using var files = new SceneStorageSlotScope();
            WaterSurfaceObject original = NativeWaterFixture(out GameScene originalScene);
            NativeSceneCounterState counter = Get<SceneStateManager>().NativeWater53;
            SaveManager saves = Get<SaveManager>();
            using var cancelPendingRestore = new NativeWaterEntryRestoreCancellation(saves);
            ScriptManager scripts = Get<ScriptManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            bool Validate(GameSaveSnapshot value) => (bool)Call(saves, "ValidateSnapshot", value);

            // Controlled finite full checkpoint child. This is NOT an authored
            // zero-distance water or an original ARC. The real model/NAV/Info
            // allocation is retained; both raw and compatibility parameter
            // arrays are cloned before changing only speed/distance to zero.
            counter.Restore(3);
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(snapshot.KeepSceneEntryObjectChanges, Is.True);
            NativeSceneObjectRecord child = WaterSlotsSavedChild(snapshot);
            var info = NativeObjectInfo.Copy(child.Info);
            info.RawParameters[0] = 0f;
            info.RawParameters[1] = 0f;
            info.Parameters[0] = 0;
            info.Parameters[1] = 0;
            child.Info = info;
            child.InteractionState = 0;
            Assert.That(original.ObjectInfo.GetParameterValue(0), Is.EqualTo(-4f), "Editing the copied checkpoint must not mutate the live resource/runtime arrays.");
            Assert.That(original.ObjectInfo.GetParameterValue(1), Is.EqualTo(20f));
            Assert.That(snapshot.NativeWater53Count, Is.EqualTo(3));
            Assert.That(Validate(snapshot), Is.True);
            Assert.That(slots.Write(99, snapshot, Validate), Is.True);
            Assert.That(WaterSlotsSavedChild(slots.Read(99, Validate).Snapshot).Info.RawParameters[1], Is.Zero);
            float savedY = child.Info.GameBoxPosition.Y;

            counter.Restore(7);
            int preCalls = 0, postCalls = 0, validatedCalls = 0;
            int? beforeCreate = null, afterTypedLoad = null;
            int postFrame = -1;
            GameScene loadedScene = null;
            WaterSurfaceObject loadedWater = null;
            PalScriptRunner entry = null;
            using var probe = new WaterSlotsLoadProbe();
            probe.BeforeCreate = () =>
            {
                preCalls++;
                beforeCreate = counter.Value;
                Assert.That(saves.IsRestoring, Is.True);
            };
            probe.AfterTypedLoad = actual =>
            {
                postCalls++;
                Assert.That(postCalls, Is.EqualTo(1), "The target post-load injection is one-shot, not a recovery/redirect loop.");
                loadedScene = actual;
                loadedWater = (WaterSurfaceObject)actual.GetSceneObject(3);
                postFrame = Time.frameCount;
                afterTypedLoad = counter.Value;
                Assert.That(saves.IsRestoring, Is.True);
                Assert.That(loadedWater.UsesNativeWater, Is.True);
                Assert.That(loadedWater.ObjectInfo.GetParameterValue(0), Is.Zero);
                Assert.That(loadedWater.ObjectInfo.GetParameterValue(1), Is.Zero);
                Assert.That(loadedWater.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(savedY));
                Assert.That(loadedWater.NativeInteractionState, Is.Zero);
                Assert.That(loadedWater.HasNativeWaterMotion, Is.False);

                // Real public command dispatch from the actual post-load
                // observer. Admission itself must not complete the motion.
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
                Assert.That(loadedWater.NativeInteractionState, Is.EqualTo(1));
                Assert.That(loadedWater.HasNativeWaterMotion, Is.True);
                Assert.That(counter.Value, Is.EqualTo(3));
                var sce = (SceFile)Field(scripts, "_currentSceFile");
                Assert.That(sce.ScriptBlocks.ContainsKey(1301), Is.True);
                Assert.That(sce.ScriptBlocks[1301].ScriptData, Is.EqualTo(Convert.FromBase64String(NativeWaterEntry1301Bytes)),
                    "Run the real unmodified installed initialization script, including its real wait commands.");
                Pal3.Instance.Execute(new ScriptExecuteCommand(1301));
                entry = ((IEnumerable<PalScriptRunner>)Field(scripts, "_pendingScripts")).Single(runner => runner.ScriptId == 1301);
                Assert.That(scripts.IsRunnerActive(entry), Is.True);
            };

            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                () => validatedCalls++, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            Assert.That(saves.IsRestoring, Is.True, "The real pending1301 forces SaveManager into its initialization-wait coroutine.");
            Assert.That(Field(saves, "_sceneInitializationFailed"), Is.Not.Null);
            Assert.That(validatedCalls, Is.EqualTo(1));
            Assert.That(preCalls, Is.EqualTo(1));
            Assert.That(postCalls, Is.EqualTo(1));
            Assert.That(beforeCreate, Is.EqualTo(3), "Actual preScene replaces live7 with the saved3 exactly before Create.");
            Assert.That(afterTypedLoad, Is.EqualTo(3));
            Assert.That(counter.Value, Is.EqualTo(3));
            Assert.That(loadedScene, Is.Not.SameAs(originalScene));
            Assert.That(loadedWater, Is.Not.SameAs(original));

            // No manual scene tick, private motion call, fake waiter or
            // FinishRestore call: actual Pal3.Update advances the new action.
            yield return Wait(() => counter.Value == 4 && !loadedWater.HasNativeWaterMotion,
                "The first actual water action callback completes while real1301 still initializes the scene");
            int completionFrame = Time.frameCount;
            Assert.That(saves.IsRestoring, Is.True, "Observe the increment BEFORE FinishRestore can overwrite it.");
            Assert.That(scripts.IsRunnerActive(entry) && !entry.IsCompleted, Is.True);
            Assert.That(((IEnumerable)Field(entry, "_waiters")).OfType<WaitUntilTime>().Any(), Is.True,
                "The active runner owns a real SCE1 time waiter, not a test-supplied suspension.");
            Assert.That(loadedWater.NativeInteractionState, Is.Zero);
            Assert.That(counter.Value, Is.EqualTo(4));
            Assert.That(loadedWater.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(savedY));
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(loadedScene));
            Assert.That(loadedWater.GetGameEntity().IsNullOrDisposed(), Is.False);

            yield return Wait(() => !saves.IsRestoring, "Actual1301 retires and the public slot load finishes scene initialization");
            Assert.That(Time.frameCount, Is.GreaterThan(postFrame), "Initialization really crossed a rendered/game frame.");
            Assert.That(Time.frameCount, Is.GreaterThanOrEqualTo(completionFrame));
            Assert.That(scripts.IsRunnerActive(entry), Is.False);
            Assert.That(entry.IsCompleted, Is.True);
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(Field(saves, "_sceneInitializationFailed"), Is.Null);
            Assert.That(counter.Value, Is.EqualTo(4), "FinishRestore/progress reapplication must not reinstall the header3 over the entry action's4.");
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(loadedScene));
            Assert.That(loadedScene.GetSceneInfo().Is("m17", "2"), Is.True);
            Assert.That(loadedScene.GetSceneObject(3), Is.SameAs(loadedWater));
            Assert.That(loadedWater.HasNativeWaterMotion, Is.False);
            Assert.That(loadedWater.NativeInteractionState, Is.Zero);
            Assert.That(loadedWater.GetGameEntity().IsNullOrDisposed(), Is.False);
            Assert.That(loadedWater.GetPolyModelRenderer(), Is.Not.Null);
            Assert.That(loadedWater.GetGameEntity().Transform.Position.y, Is.EqualTo(savedY / 20f).Within(.00001f));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(snapshot.NativeWater53Count, Is.EqualTo(3));
            Assert.That(slots.Read(99, Validate).Snapshot.NativeWater53Count, Is.EqualTo(3),
                "The expected4 came from runtime completion; neither a changed header nor a slot rewrite supplied it.");
            AssertQaAudioMuted();
        }
    }
}
#endif
