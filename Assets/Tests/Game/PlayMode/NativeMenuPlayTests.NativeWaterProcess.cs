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
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Dev;
    using Engine.Extensions;
    using GameSystems.Inventory;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Settings;
    using State;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class NativeWaterProcessProgressScope : IDisposable
        {
            private readonly SaveManager _saves = Get<SaveManager>();
            private readonly GameSaveSnapshot _before;
            private readonly bool _autoSave;

            internal NativeWaterProcessProgressScope()
            {
                _before = (GameSaveSnapshot)Call(_saves, "CaptureSnapshot");
                _autoSave = _saves.IsAutoSaveEnabled;
            }

            public void Dispose()
            {
                // Cleanup only, after all runtime assertions: invalidate any
                // aborted restore generation before restoring global owners.
                if (_saves.IsRestoring)
                    _saves.Execute(new ResetGameStateCommand());
                Call(Get<ScriptManager>(), "ClearScripts");
                Call(_saves, "RestoreProgressState", _before);
                _saves.IsAutoSaveEnabled = _autoSave;
            }
        }

        private sealed class NativeWaterProcessTitleProbe : IDisposable, ICommandExecutor<GameSwitchToMainMenuCommand>
        {
            internal int Calls;

            internal NativeWaterProcessTitleProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(GameSwitchToMainMenuCommand command) => Calls++;

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private static void NativeWaterProcessAssertSameOwner(SceneStateManager states,
            NativeSceneCounterState counter, int? value)
        {
            Assert.That(Get<SceneStateManager>(), Is.SameAs(states));
            Assert.That(states.NativeWater53, Is.SameAs(counter));
            Assert.That(counter.Value, Is.EqualTo(value));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterUnknownProcessMementoPrecedesNullBackupAndSurvivesActualTitleFallback()
        {
            // Only the named missing-scene FileNotFound fault is expected;
            // every other Error/Exception is captured, including Boot/cleanup.
            using var errors = new WaterSlotsErrors(allowMissingScene: true);
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var process = new NativeWaterProcessScope();
            SceneStateManager states = Get<SceneStateManager>();
            LegacySaveCompatibility previousCompatibility = states.Compatibility;
            try
            {
                using var globals = new GhostAiFrameGlobals();
                using var world = new NativeChestAllocationWorldScope();
                using var progress = new NativeWaterProcessProgressScope();
                using var files = new SceneStorageSlotScope();
                SaveManager saves = Get<SaveManager>();
                NativeSceneCounterState counter = states.NativeWater53;
                Pal3.Instance.Execute(new ResetGameStateCommand());
                counter.Restore(null);
                states.RestoreCompatibility(LegacySaveCompatibility.WaterCheckpoint);
                GameScene legacyScene = ObjectMovementLoad("q01", "q01");
                Assert.That(legacyScene.GetSceneObjects().Any(item => (int)item.ObjectInfo.Type == 53), Is.False,
                    "Unknown is exercised in a real scene without a water Create/OnLoad consumer, not hidden by a synthetic model.");
                NativeWaterProcessAssertSameOwner(states, counter, null);
                Assert.That(states.Compatibility, Is.EqualTo(LegacySaveCompatibility.WaterCheckpoint));
                var candidate = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That(candidate.NativeWater53Count, Is.Null);
                Assert.That(candidate.Compatibility, Is.EqualTo(LegacySaveCompatibility.WaterCheckpoint));
                Assert.That(candidate.World.All(item => item.State.NativeWaterRecord == null), Is.True,
                    "Unknown candidate must not carry World.NativeWaterRecord entries.");
                Assert.That(candidate.NativeArchiveQueries?.Scenes.Any(scene =>
                    scene.Records.Any(record => record.Type == 53 && record.RuntimeRecord != null)) == true, Is.False,
                    "Unknown candidate must not carry NativeArchiveQueries type-53 RuntimeRecord entries.");
                Assert.That((bool)Call(saves, "ValidateSnapshot", candidate), Is.True,
                    "A legal legacy process without WaterRecords may retain Unknown.");
                candidate.NativeWater53Count = 3;
                candidate.Fog.NativeFalloff = 2;
                candidate.Compatibility = LegacySaveCompatibility.None;
                Assert.That((bool)Call(saves, "ValidateSnapshot", candidate), Is.True);
                // Inject only after validating the real q01 candidate. The missing
                // resource deliberately exercises recovery; it is not a legal slot.
                candidate.City = "missing_qa_scene";

                // The genuine title command disposes the world through actual
                // Reset. Thus no previous playable checkpoint can be captured.
                // No private CanCapture flag/delegate is replaced by this test.
                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null);
                Assert.That(Get<MainMenu>().IsInInitView && Get<MainMenu>().IsOpen, Is.True);
                Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(Get<SceneManager>().NativeArchiveQuerySceneProvider, Is.Null);
                Assert.That((bool)Call(saves, "CanCaptureSnapshot"), Is.False,
                    "Both real capture branches require a current scene; title has none, so previous must remain null.");
                NativeWaterProcessAssertSameOwner(states, counter, null);
                Assert.That(states.Compatibility, Is.EqualTo(LegacySaveCompatibility.WaterCheckpoint));

                using var title = new NativeWaterProcessTitleProbe();
                int validated = 0, restored = 0, backupCalls = 0;
                int? beforeBackup = 12345;
                GameSaveSnapshot NoBackupAfterRollback()
                {
                    backupCalls++;
                    beforeBackup = counter.Value;
                    Assert.That(beforeBackup, Is.Null,
                        "Observe restored Unknown before a backup/previous header could conceal a failed memento rollback.");
                    Assert.That(states.Compatibility, Is.EqualTo(LegacySaveCompatibility.WaterCheckpoint),
                        "Observe restored WaterCheckpoint compatibility alongside Unknown before backup.");
                    return null;
                }
                Call(saves, "RestoreWithRecovery", candidate, (Action)(() => validated++),
                    (Action)(() => restored++), (Func<GameSaveSnapshot>)NoBackupAfterRollback, false);
                yield return Wait(() => !saves.IsRestoring && Get<MainMenu>().IsInInitView && Get<MainMenu>().IsOpen,
                    "Real failed candidate with no previous/backup returns through the actual title service");
                // Returning to the title resets story state even when no playable
                // snapshot was available to replace the failed candidate.
                Assert.That(states.NativeFogFalloff, Is.Zero);
                Assert.That(title.Calls, Is.EqualTo(1), "Actual recovery sent GameSwitchToMainMenu after the controlled failure; pre-existing title visibility alone is insufficient.");
                Assert.That(validated, Is.EqualTo(1));
                Assert.That(restored, Is.Zero);
                Assert.That(backupCalls, Is.EqualTo(1));
                Assert.That(beforeBackup, Is.Null);
                Assert.That(errors.CounterAtExpectedFailure, Is.EqualTo(new int?[] { 3 }),
                    "The real resource failure was reached AFTER candidate3 was installed.");
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.UI));
                Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
                NativeWaterProcessAssertSameOwner(states, counter, null);
                Assert.That(states.Compatibility, Is.EqualTo(LegacySaveCompatibility.WaterCheckpoint));
                yield return null;
                yield return null;
                NativeWaterProcessAssertSameOwner(states, counter, null);
                Assert.That(states.Compatibility, Is.EqualTo(LegacySaveCompatibility.WaterCheckpoint));
                Assert.That(candidate.NativeWater53Count, Is.EqualTo(3));
                AssertQaAudioMuted();
            }
            finally
            {
                states.RestoreCompatibility(previousCompatibility);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeWaterSameProcessSurvivesActualResetTitleNewGameAndOriginalPartial98Inheritance()
        {
            using var errors = new NativeWaterUnexpectedErrors();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var process = new NativeWaterProcessScope();
            using var globals = new GhostAiFrameGlobals();
            using var world = new NativeChestAllocationWorldScope();
            using var progress = new NativeWaterProcessProgressScope();
            using var files = new SceneStorageSlotScope();
            // Existing scoped completion files/preferences and real script
            // suspension hold only the newly queued intro51, not the menu.
            using var inheritance = new InheritanceMenuScope(this);
            SceneStateManager states = Get<SceneStateManager>();
            NativeSceneCounterState counter = states.NativeWater53;
            SaveManager saves = Get<SaveManager>();
            MainMenu menu = Get<MainMenu>();
            counter.Restore(7); // the only write of7 in this whole sequence

            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null);
            NativeWaterProcessAssertSameOwner(states, counter, 7);
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            Assert.That(menu.IsInInitView && menu.IsOpen, Is.True);
            Assert.That(Get<GameSettings>().Progress.HasFinished, Is.False);
            NativeWaterProcessAssertSameOwner(states, counter, 7);
            yield return null;
            yield return Activate(ButtonFor("新的故事"), "mouse");
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
            Assert.That(((IEnumerable<PalScriptRunner>)Field(Get<ScriptManager>(), "_pendingScripts"))
                .Any(runner => runner.ScriptId == ScriptConstants.InitScriptId), Is.True,
                "The real title button performed BeginNativeNewGame/Reset/StartNewGame and queued actual intro51.");
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(200));
            Assert.That(Get<InventoryManager>().GetQuantity(6201), Is.EqualTo(3));
            NativeWaterProcessAssertSameOwner(states, counter, 7);

            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(menu.IsInInitView && menu.IsOpen, Is.True);
            NativeWaterProcessAssertSameOwner(states, counter, 7);

            // Complete partial98-required controlled bytes, NOT a claimed
            // full gameplay ARC. Add a valid int32 after the native partial
            // reader's stopping point: it must not become process state.
            byte[] bytes = NativeCompletionFixture();
            int misc = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0xB4, 4));
            Array.Resize(ref bytes, misc + 0x36C);
            const int ignoredCounter = -123456789;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(misc + 0x368, 4), ignoredCounter);
            Assert.That(BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(misc + 0x368, 4)), Is.EqualTo(ignoredCounter));
            OriginalCompletionRecord partial = saves.ParseOriginalCompletion(bytes);
            Assert.That(partial.Inheritance.Money, Is.EqualTo(43210));
            NativeWaterProcessAssertSameOwner(states, counter, 7);
            Assert.That(saves.ImportOriginalCompletion(partial, saves.GetSlotCardData(98).Revision), Is.True);
            Assert.That(saves.GetSlotCardData(98).CompletionSave, Is.True);
            NativeWaterProcessAssertSameOwner(states, counter, 7);

            yield return OpenInheritanceFilePage();
            Assert.That((int)Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(98));
            yield return Activate(View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98"), "touch");
            yield return Activate(ButtonFor("读取进度"), "pad");
            yield return ReadyInheritanceChoice();
            NativeWaterProcessAssertSameOwner(states, counter, 7);
            yield return Activate(ButtonFor("继承并开始"), "mouse");
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
            Assert.That(((IEnumerable<PalScriptRunner>)Field(Get<ScriptManager>(), "_pendingScripts"))
                .Any(runner => runner.ScriptId == ScriptConstants.InitScriptId), Is.True);
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(43210));
            Assert.That(Get<InventoryManager>().GetQuantity(82101), Is.EqualTo(2));
            Assert.That(Get<InventoryManager>().GetQuantity(6601), Is.EqualTo(1));
            Assert.That(Get<InventoryManager>().GetQuantity(6201), Is.Zero,
                "Actual partial inheritance/filtering ran; this is not merely closing the title page with the old state.");
            NativeWaterProcessAssertSameOwner(states, counter, 7);
            AssertQaAudioMuted();
        }
    }
}
#endif
