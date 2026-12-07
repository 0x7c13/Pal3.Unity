// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Security.Cryptography;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Sce;
    using GamePlay;
    using GameSystems.MiniGames;
    using GameSystems.Team;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Script.Waiter;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class EncampM06WorldScope : IDisposable
        {
            private readonly SaveManager _saves = Get<SaveManager>();
            private readonly GameSaveSnapshot _snapshot;
            private readonly bool _autoSave;
            private readonly bool _input;

            internal EncampM06WorldScope()
            {
                // Cleanup memento only; this is not a save/load coverage leg.
                _snapshot = (GameSaveSnapshot)Call(_saves, "CaptureSnapshot");
                _autoSave = _saves.IsAutoSaveEnabled;
                _input = Get<PlayerActorManager>().IsPlayerInputEnabled();
                _saves.IsAutoSaveEnabled = false;
            }

            public void Dispose()
            {
                try
                {
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                }
                finally
                {
                    try
                    {
                        Call(_saves, "RestoreProgressState", _snapshot);
                        var state = Get<SceneStateManager>();
                        state.RestoreOverrides(_snapshot.World);
                        state.RestoreMonsters(_snapshot.Monsters);
                        state.NativeArchiveQueries.Restore(_snapshot.NativeArchiveQueries);
                        state.RestoreNativeType17Semantics(_snapshot.NativeType17Semantics);
                        state.RestoreCompatibility(_snapshot.Compatibility ?? LegacySaveCompatibility.None);
                        Pal3.Instance.Execute(new EffectShowSnowCommand(_snapshot.SnowActive ? 1 : 0));
                        Get<PlayerActorManager>().Execute(new ActorEnablePlayerControlCommand(_snapshot.Player));
                        Get<PlayerActorManager>().Execute(new PlayerEnableInputCommand(_input ? 1 : 0));
                    }
                    finally { _saves.IsAutoSaveEnabled = _autoSave; }
                }
            }
        }

        private sealed class EncampM06Observer : IDisposable,
            ICommandExecutor<ScriptRunnerChangeExecutionModeCommand>,
            ICommandExecutor<MiniGameStartEncampCommand>,
            ICommandExecutor<ScriptFinishedRunningNotification>
        {
            internal PalScriptRunner Runner;
            internal readonly List<string> Commands = new();
            internal int Starts, Finished, Canceled;

            internal EncampM06Observer() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            private bool FromOriginal119(ICommand command)
            {
                PalScriptRunner caller = Get<ScriptManager>().GetCommandCallRoot(command);
                if (caller?.ScriptId != 119 || caller.ScriptType != PalScriptType.Scene)
                    return false;
                if (Runner == null)
                    Runner = caller;
                Assert.That(caller, Is.SameAs(Runner));
                return true;
            }

            public void Execute(ScriptRunnerChangeExecutionModeCommand command)
            {
                if (FromOriginal119(command))
                    Commands.Add("mode:" + command.Mode);
            }

            public void Execute(MiniGameStartEncampCommand command)
            {
                if (!FromOriginal119(command))
                    return;
                Starts++;
                Commands.Add("camp:" + command.Flag);
            }

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (Runner == null || !command.Matches(Runner))
                    return;
                if (command.IsCanceled)
                    Canceled++;
                else
                    Finished++;
                Commands.Add(command.IsCanceled ? "canceled" : "finished");
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private static void EncampM06AssertOriginalScript(SceFile file)
        {
            byte[] expected =
            {
                2, 0, 0, 0, 2, 0, 0, 0,
                106, 0, 0, 0, 0, 0, 0, 0,
                2, 0, 0, 0, 1, 0, 0, 0,
            };
            Assert.That(file.ScriptBlocks.ContainsKey(119), Is.True);
            byte[] actual = file.ScriptBlocks[119].ScriptData;
            CollectionAssert.AreEqual(expected, actual, "Complete fresh original119: mode2@0,106(0)@8,mode1@16; no appended marker.");
            using var hash = SHA256.Create();
            Assert.That(BitConverter.ToString(hash.ComputeHash(actual)).Replace("-", "").ToLowerInvariant(),
                Is.EqualTo("407eca63f31486e975afc28bae3300bd8a314093dd9d35ee4970a9a044845467"));
        }

        private static void EncampM06PlaceLegalPlayer(GameScene scene, InvestigationTriggerObject flag)
        {
            var player = scene.GetActorGameEntity(0);
            var action = player.GetComponent<ActorActionController>();
            Vector3 offset = action.GetRendererBounds().center - player.Transform.Position;
            var map = scene.GetTilemap();
            var layer = map.GetLayer(0);
            Bounds flagBounds = flag.GetRendererBounds();
            var candidates = Enumerable.Range(0, layer.Tiles.Length)
                .Where(index => layer.Tiles[index].DistanceToNearestObstacle > 1)
                .Select(index => new Vector2Int(index % layer.Width, index / layer.Width))
                .Where(tile => !scene.GetAllSceneObjects().Values.Any(item => item.IsActivated &&
                    item.ObjectInfo.LayerIndex == 0 && !item.ObjectInfo.TileMapTriggerRect.IsEmpty &&
                    item.ObjectInfo.TriggerType == 1 &&
                    item.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(tile.x, tile.y)))
                .Select(tile => new
                {
                    Tile = tile,
                    Distance = Vector3.Distance(flagBounds.ClosestPoint(map.GetWorldPosition(tile, 0) + offset),
                        map.GetWorldPosition(tile, 0) + offset),
                })
                .Where(candidate => candidate.Distance < 3.5f)
                .OrderBy(candidate => candidate.Distance).ToArray();
            Assert.That(candidates, Is.Not.Empty, "A legal same-layer controlled position in the current4-unit investigation policy is required.");
            Vector2Int selected = candidates[0].Tile;
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, selected.x, selected.y));
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(0));
            float distance = Vector3.Distance(action.GetRendererBounds().center,
                flag.GetRendererBounds().ClosestPoint(action.GetRendererBounds().center));
            Assert.That(flag.IsDirectlyInteractable(distance), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator EncampM06Original119InvestigationReturnsControlOnlyAfterItsRealStatisticsExit()
        {
            yield return BootAndEnter();
            LogAssert.ignoreFailingMessages = false;
            using var world = new EncampM06WorldScope();
            using var scope = new EncampNativeScope();
            var scripts = Get<ScriptManager>();
            var host = Get<MiniGameHost>();
            var progress = Get<PlayerProgressManager>();
            scope.SetOnlyMember(0); // Controlled injured real party, not a native story checkpoint.
            Pal3.Instance.Execute(new SceneLoadCommand("m06", "1"));
            yield return Wait(() => Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().Is("m06", "1") == true &&
                scripts.GetNumberOfRunningScripts() == 0, "the original M06 entry script finishes normally without clearing it");
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            var flag = scene.GetSceneObject(8) as InvestigationTriggerObject;
            Assert.That(flag, Is.Not.Null);
            Assert.That(flag.IsActivated, Is.True);
            Assert.That(flag.ObjectInfo.Type, Is.EqualTo(SceneObjectType.InvestigationTrigger));
            Assert.That(flag.ObjectInfo.Name.ToLowerInvariant(), Is.EqualTo("wz07.pol"));
            Assert.That(flag.ObjectInfo.TriggerType, Is.EqualTo(2));
            Assert.That(flag.ObjectInfo.Times, Is.EqualTo(255));
            Assert.That(flag.ObjectInfo.ScriptId, Is.EqualTo(119u));
            Assert.That(flag.ObjectInfo.LayerIndex, Is.Zero);
            var file = (SceFile)Field(scripts, "_currentSceFile");
            EncampM06AssertOriginalScript(file);
            uint[] originalKeys = file.ScriptBlocks.Keys.OrderBy(identity => identity).ToArray();
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            EncampM06PlaceLegalPlayer(scene, flag);
            yield return null;
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            int[] maximum = progress.GetMaximumAttributes(0);
            Assert.That(maximum.Take(3).All(value => value > 1), Is.True);
            CollectionAssert.AreEqual(new[] { 1, 1, 1 }, progress.GetCurrentAttributes(0).Take(3));
            int baselineLocks = EncampNativeLockers().Count;
            scope.Events.Clear();
            Func<bool> suspension = scripts.SuspendUpdates;
            using var observer = new EncampM06Observer();
            var gameplay = Get<PlayerGamePlayManager>();
            // Invoke the ACTUAL owner wrapper/SceneObject path. Selection,
            // facing and walking are explicitly outside this component test.
            var interaction = (IEnumerator)Call(gameplay, "InteractWithSceneObjectAsync", flag, true);
            Call(gameplay, "StartInteraction", interaction);
            yield return Wait(() => host.Current is { IsReady: true }, "real SCN id8 enters original119 and106(0)");
            MiniGameScreen screen = host.Current;
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            Assert.That(observer.Runner, Is.Not.Null);
            Assert.That(observer.Starts, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { "mode:2", "camp:0" }, observer.Commands);
            Assert.That(Field(Get<EncampMiniGame>(), "_lastFlag"), Is.EqualTo(0));
            Assert.That(scripts.SuspendUpdates, Is.SameAs(suspension));
            var waiter = (IScriptRunnerWaiter)Field(host, "_waiter");
            Assert.That(observer.Runner.IsWaitingFor(waiter), Is.True);
            Assert.That(EncampNativeLockers().Count, Is.EqualTo(baselineLocks + 2), "Investigation wrapper plus minigame owner.");
            yield return EncampNativeReachWheel(screen, scope);
            EncampRoundState state = EncampNativeSession(screen).State;
            yield return EncampNativeFrame(screen, 1);
            for (int callback = 0; callback < 36; callback++)
                yield return EncampNativeFrame(screen);
            Assert.That(state.PointerAngle, Is.EqualTo(174));
            screen.Primary();
            yield return EncampNativeFrame(screen);
            Assert.That(state.PointerAngle, Is.EqualTo(169));
            yield return EncampNativeFrame(screen, 2);
            Assert.That(state.Phase, Is.EqualTo(EncampPhase.Result));
            Assert.That(state.SettlementCount, Is.EqualTo(1));
            CollectionAssert.AreEqual(maximum.Take(3), progress.GetCurrentAttributes(0).Take(3));
            Assert.That(observer.Finished + observer.Canceled, Is.Zero);
            Assert.That(observer.Runner.IsWaitingFor(waiter), Is.True);
            scope.Milliseconds += 601;
            yield return EncampNativeFrame(screen);
            Assert.That(state.DialogAdmitted, Is.True);
            var result = EncampNativeButton(screen, "Confirm encampment result");
            Button.ButtonClickedEvent stale = result.onClick;
            EncampNativePress(result);
            yield return EncampNativeFrame(screen);
            Assert.That(state.Phase, Is.EqualTo(EncampPhase.Statistics));
            Assert.That(observer.Finished, Is.Zero);
            for (int callback = 0; callback < 40 && !state.CanExitStatistics; callback++)
                yield return EncampNativeFrame(screen, 1f / 8);
            Assert.That(state.CanExitStatistics, Is.True);
            Assert.That(observer.Runner.IsWaitingFor(waiter), Is.True);
            Assert.That(observer.Commands.Count, Is.EqualTo(2));
            EncampNativePress(EncampNativeButton(screen, "Stop or continue encampment"));
            yield return null;
            screen.Advance(0, default);
            yield return Wait(() => observer.Finished == 1 && scripts.GetNumberOfRunningScripts() == 0 &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay && EncampNativeLockers().Count == baselineLocks,
                "original mode1 finishes, then the real investigation owner returns gameplay/control");
            Assert.That(observer.Starts, Is.EqualTo(1));
            Assert.That(observer.Canceled, Is.Zero);
            CollectionAssert.AreEqual(new[] { "mode:2", "camp:0", "mode:1", "finished" }, observer.Commands);
            Assert.That(waiter.ShouldWait(), Is.False);
            Assert.That(host.Current, Is.Null);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.True);
            Assert.That(flag.ObjectInfo.Times, Is.EqualTo(255));
            Assert.That(state.SettlementCount, Is.EqualTo(1));
            EncampM06AssertOriginalScript(file);
            CollectionAssert.AreEqual(originalKeys, file.ScriptBlocks.Keys.OrderBy(identity => identity));
            int events = scope.Events.Count;
            stale.Invoke();
            screen.Primary();
            screen.Advance(10, new MiniGameInput { Primary = true });
            Assert.That(observer.Finished, Is.EqualTo(1));
            Assert.That(observer.Starts, Is.EqualTo(1));
            Assert.That(scope.Events.Count, Is.EqualTo(events));
            CollectionAssert.AreEqual(maximum.Take(3), progress.GetCurrentAttributes(0).Take(3));
            Assert.That(scope.Events.Count(value => value == "loop.begin:wa033"), Is.EqualTo(1));
            Assert.That(scope.Events.Count(value => value == "loop.end:wa033"), Is.EqualTo(1));
            Assert.That(scope.Events.Count(value => value == "sound:wd003"), Is.EqualTo(1));
            Assert.That(scope.Events.Count(value => value == "sound:wd001"), Is.EqualTo(5));
            Debug.Log("Original M06/1 id8 investigation complete: SCE119 SHA407eca63f31486e975afc28bae3300bd8a314093dd9d35ee4970a9a044845467; " +
                string.Join(",", observer.Commands) + "; starts=" + observer.Starts + "; normalFinished=" + observer.Finished +
                "; settlement=" + state.SettlementCount + "; gameplay=" + Get<GameStateManager>().GetCurrentState());
        }
    }
}
#endif
