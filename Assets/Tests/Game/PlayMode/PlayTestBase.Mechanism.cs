// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Camera;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UI;
    using UnityEngine;
    using global::Pal3.Game.MiniGames;
    using Vector3 = UnityEngine.Vector3;

    public abstract partial class PlayTestBase
    {
#if PAL3A

        private protected static void NativeRandomAssertCustom(uint state, uint calls, string boundary)
        {
            Assert.That(NativeBattleRandom.State, Is.EqualTo(state), boundary);
            Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(calls), boundary);
        }
#endif

#if PAL3A
        private protected static NativeThreePhaseProcessState ThreePhaseProcess => Get<SceneStateManager>().NativeThreePhase;

        private protected sealed class ThreePhaseColdProcessScope : IDisposable
        {
            private readonly NativeThreePhaseProcessState.Memento _previous = ThreePhaseProcess.CaptureMemento();

            internal ThreePhaseColdProcessScope()
            {
                // Test isolation only. Product Reset deliberately retains slot,
                // shared callback flags and cached distance across stories.
                ThreePhaseProcess.RestoreMemento(new NativeThreePhaseProcessState().CaptureMemento());
            }

            public void Dispose()
            {
                var scene = Get<SceneManager>().GetCurrentScene();
                if (scene != null)
                {
                    foreach (var source in scene.GetAllSceneObjects().Values.OfType<ThreePhaseSwitchObject>())
                        source.CancelNativeThreePhaseActions();
                    scene.SetNativeMechanismPlayerControl(true);
                }
                Get<MainMenu>().HideMenu();
                var camera = Get<CameraManager>();
                camera.ReturnToPlayer();
                ThreePhaseProcess.RestoreMemento(_previous);
            }
        }

        private protected static GameScene ThreePhaseLoad(string room)
        {
            Get<MainMenu>().HideMenu();
            GameScene scene = Get<SceneManager>().LoadScene("m13", room);
            ThreePhaseAssertRealAllocations(scene, room);
            return NativeRoadPrepareScene(scene);
        }

        private protected static void ThreePhaseAssertRealAllocations(GameScene scene, string room)
        {
            int[] bridges = room switch
            {
                "1" => Enumerable.Range(8, 14).ToArray(),
                "2" => Enumerable.Range(8, 12).ToArray(),
                "3" => new[] { 12, 13 },
                "4" => new[] { 13, 14 },
                _ => throw new ArgumentOutOfRangeException(nameof(room)),
            };
            int[] switches = room switch
            {
                "1" => new[] { 23, 24, 27, 28 },
                "2" => new[] { 24, 25, 26, 27 },
                "3" => new[] { 10 },
                "4" => new[] { 12 },
                _ => throw new ArgumentOutOfRangeException(nameof(room)),
            };
            CollectionAssert.AreEqual(bridges, scene.GetAllSceneObjects().Values.OfType<ThreePhaseBridgeObject>()
                .Select(item => item.ObjectInfo.Id).OrderBy(id => id).ToArray(), "Every actual54 allocation must be constructed.");
            CollectionAssert.AreEqual(switches, scene.GetAllSceneObjects().Values.OfType<ThreePhaseSwitchObject>()
                .Select(item => item.ObjectInfo.Id).OrderBy(id => id).ToArray(), "Every actual55 allocation must be constructed.");
        }

        private protected static IEnumerator ThreePhaseSettleEntry()
        {
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "real m13 entry finishes");
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            AssertQaAudioMuted();
        }

        private protected static ThreePhaseSwitchObject ThreePhaseSource(GameScene scene, int id) =>
            (ThreePhaseSwitchObject)scene.GetSceneObject(id);

        private protected static void ThreePhasePositionPlayer(GameScene scene, ThreePhaseSwitchObject source)
        {
            int id = Get<PlayerActorManager>().GetPlayerActorId();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(id, source.ObjectInfo.LayerIndex));
            scene.GetActorGameEntity(id).Transform.Position = source.ObjectInfo.GameBoxPosition.ToUnityPosition() +
                new Vector3(.1f, .1f, .1f);
            scene.GetActorGameEntity(id).Transform.Forward =
                (source.ObjectInfo.GameBoxPosition.ToUnityPosition() - scene.GetActorGameEntity(id).Transform.Position).normalized;
            Physics.SyncTransforms();
        }

        private protected static void ThreePhaseTouch(GameScene scene, ThreePhaseSwitchObject source)
        {
            ThreePhasePositionPlayer(scene, source);
            // The production player coordinator supplies touch1. The selected
            // target and initial player position are controlled explicitly.
            IEnumerator routine = (IEnumerator)Call(Get<PlayerGamePlayManager>(), "InteractWithSceneObjectAsync", source, true);
            IEnumerator driver = PlayerGamePlayManager.RunInteractionAsync(routine, () => false);
            try
            {
                Assert.That(driver.MoveNext(), Is.False);
            }
            finally { (driver as IDisposable)?.Dispose(); }
            Assert.That(source.HasNativeThreePhaseActions, Is.True);
            Assert.That(source.NativeInteractionState, Is.EqualTo(1));
        }

        private protected static IEnumerator ThreePhaseFinish(ThreePhaseSwitchObject source)
        {
            yield return Wait(() => !source.HasNativeThreePhaseActions, "native55 check,2.6 rotation,2 bridge and enable");
            Assert.That(source.NativeInteractionState, Is.Zero);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            AssertQaAudioMuted();
        }
#endif

        // These component vectors use the installed real SCN/NAV/models and
        // production command/coordinator/driver. ObjectMovementLoad explicitly
        // clears unrelated entry scripts; this helper is not a story route.
        private protected static (GameScene Scene, StaticOrAnimatedObject Object) Native17Load(bool story = false)
        {
#if PAL3
            GameScene scene = story ? ObjectMovementLoad("m08", "3") : ObjectMovementLoad("q04", "n01");
            int id = story ? 18 : 3;
#elif PAL3A
            GameScene scene = story ? ObjectMovementLoad("q11", "q11") : ObjectMovementLoad("q09", "b");
            int id = story ? 4 : 26;
#endif
            var target = scene.GetSceneObject(id) as StaticOrAnimatedObject;
            Assert.That(target, Is.Not.Null);
            Assert.That(target.UsesNativeType17, Is.True);
            if (!target.IsActivated)
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
            Assert.That(target.GetCvdModelRenderer(), Is.Not.Null);
            Assert.That(target.NativeType17Playback, Is.Not.Null);
            AssertQaAudioMuted();
            return (scene, target);
        }

        private protected sealed class Native17ProcessScope : IDisposable
        {
            private readonly uint _state = NativeType17Random.State;
            private readonly uint _battleState = NativeBattleRandom.State;
            private readonly uint _battleCalls = NativeBattleRandom.CallCount;

            public void Dispose()
            {
                NativeType17Random.Restore(_state);
                NativeBattleRandom.Restore(_battleState, _battleCalls);
            }
        }

        private protected sealed class Native17PausedWorld : IDisposable
        {
            private readonly Func<bool> _pause = GameTimeProvider.Instance.PauseRequested;

            internal Native17PausedWorld() => GameTimeProvider.Instance.PauseRequested = () => true;

            public void Dispose() => GameTimeProvider.Instance.PauseRequested = _pause;
        }

        private protected static void Native17Save99()
        {
            Get<MainMenu>().HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            AssertQaAudioMuted();
        }

        private protected sealed class ScenePostLoadProbe : IDisposable, ICommandExecutor<ScenePostLoadingNotification>
        {
            internal Action<ScenePostLoadingNotification> Callback;

            internal ScenePostLoadProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(ScenePostLoadingNotification command) => Callback?.Invoke(command);

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

#if PAL3A
        private protected sealed class NativeWaterProcessScope : IDisposable
        {
            private readonly NativeSceneCounterState _process = Get<SceneStateManager>().NativeWater53;
            private readonly int? _before;

            internal NativeWaterProcessScope() => _before = _process.CaptureMemento();

            public void Dispose() => _process.RestoreMemento(_before);
        }

        private protected sealed class NativeWaterUnexpectedErrors : IDisposable
        {
            private readonly List<string> _errors = new();

            internal NativeWaterUnexpectedErrors() => Application.logMessageReceived += Record;

            private void Record(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception)
                    _errors.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Record;
                Assert.That(_errors, Is.Empty, "Native water action and cleanup must not log unexpected errors.");
            }
        }

        private protected static WaterSurfaceObject NativeWaterFixture(out GameScene scene)
        {
            Get<SceneStateManager>().NativeWater53.Restore(0);
            scene = ObjectMovementLoad("m17", "2");
            var water = scene.GetSceneObject(3) as WaterSurfaceObject;
            Assert.That(water, Is.Not.Null);
            Assert.That(water.UsesNativeWater && water.IsActivated, Is.True,
                $"Native fixture precondition: native={water.UsesNativeWater}, active={water.IsActivated}, " +
                $"legacy={water.UsesLegacyWaterCheckpoint}, authoredActive={water.ObjectInfo.InitActive}, " +
                $"policy={Get<SceneStateManager>().Compatibility}, count={Get<SceneStateManager>().NativeWater53.Value}.");
            Assert.That(water.ObjectInfo.RawParameters[0], Is.EqualTo(-4f));
            Assert.That(water.ObjectInfo.RawParameters[1], Is.EqualTo(20f));
            Assert.That(water.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(-7.7989654541015625f));
            Assert.That(water.GetGameEntity().IsNullOrDisposed(), Is.False);
            Assert.That((int)scene.GetSceneObject(4).ObjectInfo.Type, Is.EqualTo(27));
            Assert.That(scene.GetSceneObject(4).ObjectInfo.LinkedObjectId, Is.EqualTo(3));
            AssertQaAudioMuted();
            return water;
        }

        private protected static void NativeWaterDispatchRealLink(GameScene scene)
        {
            SceneObject source = scene.GetSceneObject(4);
            var context = new InteractionContext
            {
                CorrelationId = Guid.NewGuid(),
                InitObjectId = source.ObjectInfo.Id,
                CurrentScene = scene,
                PlayerActorGameEntity = scene.GetActorGameEntity(Get<GamePlay.PlayerActorManager>().GetPlayerActorId()),
                StartedByPlayer = true,
            };
            IEnumerator dispatch = source.ActivateOrInteractWithObjectIfAnyAsync(context, source.ObjectInfo.LinkedObjectId);
            Assert.That(dispatch.MoveNext(), Is.False,
                "The real linked dispatcher enqueues native touch2 without waiting for the water motion.");
        }
#endif

#if PAL3A
        private protected sealed class NativeWaterProcessProgressScope : IDisposable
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
#endif

#if PAL3A
        private protected sealed class WaterSlotsErrors : IDisposable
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

        private protected static NativeSceneObjectRecord WaterSlotsSavedChild(GameSaveSnapshot snapshot)
        {
            var records = snapshot.World.Where(item => item.Id == 3 &&
                item.City.Equals("m17", StringComparison.OrdinalIgnoreCase) && item.Scene == "2").ToArray();
            Assert.That(records, Has.Length.EqualTo(1));
            Assert.That(records[0].State.NativeWaterRecord, Is.Not.Null);
            return records[0].State.NativeWaterRecord;
        }

        private protected static void WaterSlotsClear99(SaveSlotStore store)
        {
            Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
            string primary = store.GetSlotPath(99);
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(primary)))
                if (Path.GetFileName(file).StartsWith(Path.GetFileName(primary), StringComparison.Ordinal))
                    File.Delete(file);
        }
#endif
    }
}
