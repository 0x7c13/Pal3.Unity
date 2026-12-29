// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Battle
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Linq;
    using Audio;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Core.DataReader.Txt;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Logging;
    using Game.Actor;
    using Game.Actor.Controllers;
    using Game.Scene;
    using GamePlay;
    using Script;
    using Script.Waiter;
    using Settings;
    using State;

    using BattleModel = global::Pal3.Battle;
    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    /// <summary>
    /// Receive events and gather context to start a combat.
    /// </summary>
    public sealed class BattleCoordinator : IDisposable,
        ICommandExecutor<BattleActorCollideWithPlayerActorNotification>,
        ICommandExecutor<CombatEnterNormalFightCommand>,
        ICommandExecutor<CombatEnterBossFightCommand>,
#if PAL3A
        ICommandExecutor<CombatEnterBossFightUsingMusicCommand>,
        ICommandExecutor<CombatPrepareNanGongHuangTransformCommand>,
        ICommandExecutor<CombatPrepareWangPengXuTransformCommand>,
        ICommandExecutor<NanGongHuangEnableCombatAbilitiesCommand>,
        ICommandExecutor<WangPengXuEnableCombatTransformCommand>,
        ICommandExecutor<CombatPreserveDamageForLiaoRiCommand>,
#endif
        ICommandExecutor<CombatSetUnbeatableCommand>,
        ICommandExecutor<CombatSetMaxRoundCommand>,
        ICommandExecutor<CombatSetNoGameOverWhenLoseCommand>,
        ICommandExecutor<ScenePostLoadingNotification>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private const string COMBAT_SCN_FILE_NAME = "combatScn.txt";

#if PAL3A
        public Core.Contract.Pal3ACombatScriptState ScriptState { get; } = new();

#endif
        private readonly GameSettings _gameSettings;
        private readonly BattleManager _battleManager;
        private readonly PlayerActorManager _playerActorManager;
        private readonly AudioManager _audioManager;
        private readonly SceneManager _sceneManager;
        private readonly GameStateManager _gameStateManager;
        private readonly ScriptManager _scriptManager;
        private readonly Func<bool> _isMainMenuOpen;

        private readonly CombatScnFile _battleScnFile;
        private readonly BattleContextBuilder _battleContextBuilder = new();
        private BattleContext _activeBattle;
        private GameState _returnState;
        private readonly Guid _sceneResumeLocker = Guid.NewGuid();
        private bool _resumeAfterSceneLoad;
        private GameScene _failedEncounterScene;
        private readonly Dictionary<int, Vector3> _failedEncounterActors = new();

        public BattleCoordinator(GameResourceProvider resourceProvider,
            GameSettings gameSettings,
            BattleManager combatManager,
            PlayerActorManager playerActorManager,
            AudioManager audioManager,
            SceneManager sceneManager,
            GameStateManager gameStateManager,
            ScriptManager scriptManager,
            Func<bool> isMainMenuOpen)
        {
            Requires.IsNotNull(resourceProvider, nameof(resourceProvider));
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));
            _battleManager = Requires.IsNotNull(combatManager, nameof(combatManager));
            _playerActorManager = Requires.IsNotNull(playerActorManager, nameof(playerActorManager));
            _audioManager = Requires.IsNotNull(audioManager, nameof(audioManager));
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _scriptManager = Requires.IsNotNull(scriptManager, nameof(scriptManager));
            _isMainMenuOpen = Requires.IsNotNull(isMainMenuOpen, nameof(isMainMenuOpen));

            _battleScnFile = resourceProvider.GetGameResourceFile<CombatScnFile>(
                FileConstants.DataScriptFolderVirtualPath + COMBAT_SCN_FILE_NAME);

            _battleManager.OnBattleFinished += OnBattleFinished;
            _sceneManager.SceneLoadFinished += FinishSceneResume;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            ClearFailedEncounters();
            _battleManager.OnBattleFinished -= OnBattleFinished;
            _sceneManager.SceneLoadFinished -= FinishSceneResume;
            ClearSceneResume();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        internal bool HasActiveBattle => _activeBattle != null;

        internal bool IsWaitingForDestinationScene => _resumeAfterSceneLoad;

        internal bool EncountersEnabled => _gameSettings.IsTurnBasedCombatEnabled;

#if PAL3A
        // Only the UI owner that was the native Ghost frame requests this
        // handoff, after a successful Combat transition. Other UI battle
        // sources retain their own return state.
        internal Action CaptureNativeGhostBattleReturn(Action restoreWorldScriptSource)
        {
            BattleContext context = _activeBattle;
            if (context == null || _returnState != GameState.UI ||
                _gameStateManager.GetCurrentState() != GameState.Combat)
                return null;
            return () =>
            {
                if (ReferenceEquals(_activeBattle, context) && _returnState == GameState.UI)
                {
                    restoreWorldScriptSource?.Invoke();
                    _returnState = GameState.Gameplay;
                }
            };
        }
#endif

        private bool CanStartBattle()
        {
            if (_activeBattle != null || _resumeAfterSceneLoad)
                return false;

            if (!_isMainMenuOpen())
                return true;

            Pal3.Instance.Execute(new UIDisplayNoteCommand("请先关闭菜单再进入战斗"));
            return false;
        }

        private void StartBattle(bool retainScriptMusic = false)
        {
            BattleContext context = _battleContextBuilder.Build();
            _battleContextBuilder.ResetContext();
            if (!EncountersEnabled)
            {
#if PAL3A
                ScriptState.BeginBattle(Array.IndexOf(context.EnemyIds, 722u) >= 0);
#endif
                _battleManager.Progress.SkipEncounter(context.IsUnbeatable);
                DeactivateEncounter(context);
                return;
            }

#if PAL3A
            int flags = ScriptState.Flags;
            int lostHp = ScriptState.LostHp;
            int lostMp = ScriptState.LostMp;
#endif
            _returnState = _gameStateManager.GetCurrentState();
            _activeBattle = context;
            try
            {
                GameScene scene = _sceneManager.GetCurrentScene() ??
                    throw new InvalidOperationException("An encounter needs an active game scene.");
                context.PlayerActorId = _playerActorManager.GetPlayerActorId();
                context.BattleSceneName = GetBattleSceneName(scene);
                if (_battleScnFile.CombatSceneElementTypeInfo.TryGetValue(context.BattleSceneName, out ElementType element))
                    context.BattleSceneElementType = element;

                bool replacesScriptMusic = !string.IsNullOrWhiteSpace(context.BattleMusicName);
                if (string.IsNullOrWhiteSpace(context.BattleMusicName) &&
                    (!retainScriptMusic || string.IsNullOrEmpty(_audioManager.GetCurrentScriptMusic())) &&
                    MusicConstants.CombatMusicInfo.TryGetValue(scene.GetSceneInfo().CityName, out string music))
                    context.BattleMusicName = music;

#if PAL3A
                context.NanGongHuangAbilitiesEnabled = ScriptState.NanGongHuangAbilitiesEnabled;
                context.WangPengXuTransformEnabled = ScriptState.WangPengXuTransformEnabled;
                context.PreserveLiaoRiLosses = ScriptState.PreserveLosses;
                var options = ScriptState.BeginBattle(Array.IndexOf(context.EnemyIds, 722u) >= 0);
                context.NanGongHuangStartsTransformed = options.wolf;
                context.WangPengXuStartsTransformed = options.pengXu;
                context.LiaoRiHpBonus = context.PreserveLiaoRiLosses ? lostHp : 0;
                context.LiaoRiMpBonus = context.PreserveLiaoRiLosses ? lostMp : 0;
#endif
                _battleManager.EnterBattle(context, replacesScriptMusic);
                context.ScriptWaiter = new WaitUntilCanceled();
                Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(context.ScriptWaiter, interruptsGroup: true));
                if (!_gameStateManager.TryGoToState(GameState.Combat))
                    throw new InvalidOperationException("Cannot enter the combat state.");
#if PAL3A
                _battleManager.ActivateTitleProgress(context);
#endif
                // A failed transition cancels the encounter before play begins.
                _battleManager.Progress.RecordBattleEntry();
            }
            catch (Exception exception)
            {
#if PAL3A
                ScriptState.Restore(flags, lostHp, lostMp);
#endif
                RememberFailedEncounter(context);
                CancelActiveBattle(restoreOverworld: !context.IsScriptTriggeredBattle);
                if (context.IsScriptTriggeredBattle)
                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                else if (_gameStateManager.GetCurrentState() == GameState.Combat)
                    ResumeGame();
                EngineLogger.LogException(exception);
                Pal3.Instance.Execute(new UIDisplayNoteCommand("无法进入战斗"));
            }
        }

        private void OnBattleFinished(BattleContext context, BattleModel.BattleResult result)
        {
            if (!ReferenceEquals(context, _activeBattle))
                return;

            try
            {
                if (result.Status == BattleModel.BattleSessionStatus.Completed)
                {
                    _battleManager.SettleProgress();
#if PAL3A
                    const int preserveLosses = 16;
                    int flags = ScriptState.Flags & ~preserveLosses;
                    if (result.Pal3A.PreserveLiaoRiLosses)
                        flags |= preserveLosses;
                    ScriptState.Restore(flags, result.Pal3A.HpLoss, result.Pal3A.MpLoss);
#endif
                }
            }
            finally
            {
                if (result.Status == BattleModel.BattleSessionStatus.Faulted)
                    RememberFailedEncounter(context);
                bool returnToTitle = result.GameOver ||
                    result.Status == BattleModel.BattleSessionStatus.Faulted && context.IsScriptTriggeredBattle;
                CancelActiveBattle(restoreOverworld: !returnToTitle);
                if (returnToTitle)
                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                else
                {
                    if (result.Status == BattleModel.BattleSessionStatus.Completed)
                        DeactivateEncounter(context);
                    ResumeGame();
                }
                if (result.Status == BattleModel.BattleSessionStatus.Faulted)
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("战斗无法继续"));
            }
        }

        private void RememberFailedEncounter(BattleContext context)
        {
            if (context.IsScriptTriggeredBattle || context.MazeActorId is not int actor)
                return;
            GameScene scene = _sceneManager.GetCurrentScene();
            IGameEntity player = scene?.GetActorGameEntity(_playerActorManager.GetPlayerActorId());
            if (player == null)
                return;
            if (!ReferenceEquals(scene, _failedEncounterScene))
                ClearFailedEncounters();
            _failedEncounterScene = scene;
            _failedEncounterActors[actor] = player.Transform.Position;
        }

        private void ClearFailedEncounters()
        {
            _failedEncounterActors.Clear();
            _failedEncounterScene = null;
        }

        internal void UpdateEncounterRecovery()
        {
            if (_failedEncounterActors.Count == 0)
                return;
            GameScene scene = _sceneManager.GetCurrentScene();
            if (scene == null || !ReferenceEquals(scene, _failedEncounterScene))
            {
                ClearFailedEncounters();
                return;
            }
            if (_gameStateManager.GetCurrentState() != GameState.Gameplay)
                return;
            IGameEntity player = scene.GetActorGameEntity(_playerActorManager.GetPlayerActorId());
            var playerCollider = player?.GetComponent<ActorActionController>()?.GetCollider();
            if (playerCollider == null)
                return;
            float retryDistance = 2f * ActorConstants.RoleRadius.ToUnityDistance();
            foreach ((int actor, Vector3 failedPosition) in _failedEncounterActors.ToArray())
            {
                var enemyCollider = scene.GetActorGameEntity(actor)?.GetComponent<ActorActionController>()?.GetCollider();
                if (enemyCollider == null || scene.GetActor(actor)?.IsActive != true)
                {
                    _failedEncounterActors.Remove(actor);
                    continue;
                }
                // A monster returning home and chasing again must not rearm a
                // failed encounter while the player is still standing in place.
                if ((player.Transform.Position - failedPosition).sqrMagnitude < retryDistance * retryDistance)
                    continue;
                // Switching dynamic bodies back on publishes another collision entry.
                // Require collision separation before this monster can retry its failed battle.
                var bounds = enemyCollider.bounds;
                bounds.Expand(0.4f);
                if (!bounds.Intersects(playerCollider.bounds))
                    _failedEncounterActors.Remove(actor);
            }
        }

        private void CancelActiveBattle(bool restoreOverworld = true, bool cancelScript = false)
        {
            BattleContext context = _activeBattle;
            if (context == null)
                return;
            _activeBattle = null;
            try
            {
                _battleManager.ExitBattle(restoreOverworld);
            }
            finally
            {
                if (context.ScriptWaiter is { } waiter)
                {
                    waiter.CancelWait();
                    if (cancelScript)
                        _scriptManager.CancelScriptsWaitingFor(waiter);
                }
            }
        }

        private void ResumeGame()
        {
            if (!_gameStateManager.TryGoToState(_returnState))
                _gameStateManager.TryGoToState(GameState.Cutscene);
        }

        private static void DeactivateEncounter(BattleContext context)
        {
            if (context.MazeActorId is int actor)
                Pal3.Instance.Execute(new ActorActivateCommand(actor, 0));
        }

        private string GetBattleSceneName(GameScene currentScene)
        {
            ScnSceneInfo sceneInfo = currentScene.GetSceneInfo();

            if (!_battleScnFile.CombatSceneMapInfo.TryGetValue($"{sceneInfo.CityName}_{sceneInfo.SceneName}",
                    out Dictionary<FloorType, string> combatSceneFloorKindToMapInfo))
            {
                throw new DataException($"Combat scene not found for {sceneInfo.CityName}_{sceneInfo.SceneName}!");
            }

            FloorType floorType = FloorType.Default;

            int actorId = _playerActorManager.GetPlayerActorId();
            IGameEntity playerActorEntity = currentScene.GetActorGameEntity(actorId);
            ActorMovementController playerActorMovementController = playerActorEntity.GetComponent<ActorMovementController>();
            Vector2Int playerActorTilePosition = playerActorMovementController.GetTilePosition();
            int playerActorLayerIndex = playerActorMovementController.GetCurrentLayerIndex();

            Tilemap tileMap = currentScene.GetTilemap();
            if (tileMap.TryGetTile(playerActorTilePosition, playerActorLayerIndex, out NavTile tile))
            {
                floorType = tile.FloorType;
            }

            if (!combatSceneFloorKindToMapInfo.TryGetValue(floorType, out var combatSceneName))
            {
                combatSceneName = combatSceneFloorKindToMapInfo[FloorType.Default];
            }

#if PAL3
            combatSceneName = combatSceneName.ToUpper();
#endif

            return combatSceneName;
        }

        public void Execute(CombatEnterNormalFightCommand command)
        {
            if (!CanStartBattle())
                return;

            uint[] availableIds = new[] { command.Monster1Id, command.Monster2Id, command.Monster3Id }
                .Where(id => id != 0).ToArray();
            uint[] monsterIds = new uint[6];
            int count = availableIds.Length == 0 ? 0 : (int)Math.Clamp((long)command.NumberOfMonster, 1, monsterIds.Length);
            for (int slot = 0; slot < count; slot++)
                monsterIds[slot] = availableIds[RandomGenerator.Range(0, availableIds.Length)];

            _battleContextBuilder
                .WithEnemyIds(
                    monsterIds[0],
                    monsterIds[1],
                    monsterIds[2],
                    monsterIds[3],
                    monsterIds[4],
                    monsterIds[5])
                .WithIsScriptTriggeredBattle(_battleContextBuilder.CurrentContext.MazeActorId == null);

            RandomizeEnemySlots(_battleContextBuilder.CurrentContext, RandomGenerator.Range);
            StartBattle();
        }

        internal static void RandomizeEnemySlots(BattleContext context, Func<int, int, int> range)
        {
            if (context.IsScriptTriggeredBattle || context.IsUnbeatable)
                return;

            // RandSetEnemyPos swaps all six slots, including empty ones. Capture
            // the result before creating the battle so a replay keeps its layout.
            uint[] slots = context.EnemyIds;
            for (int i = 0; i < 100; i++)
            {
                int first = range(0, slots.Length);
                int second = range(0, slots.Length);
                (slots[first], slots[second]) = (slots[second], slots[first]);
            }
        }

        public void Execute(CombatEnterBossFightCommand command)
        {
            if (!CanStartBattle())
                return;

            _battleContextBuilder
                .WithEnemyIds(
                    command.Monster1Id,
                    command.Monster2Id,
                    command.Monster3Id,
                    command.Monster4Id,
                    command.Monster5Id,
                    command.Monster6Id)
                .WithIsScriptTriggeredBattle(true);
            StartBattle(retainScriptMusic: true);
        }

#if PAL3A
        public void Execute(CombatEnterBossFightUsingMusicCommand command)
        {
            if (!CanStartBattle())
                return;

            _battleContextBuilder
                .WithEnemyIds(
                    command.Monster1Id,
                    command.Monster2Id,
                    command.Monster3Id,
                    command.Monster4Id,
                    command.Monster5Id,
                    command.Monster6Id)
                .WithIsScriptTriggeredBattle(true)
                .WithBattleMusicName(command.CombatMusicName);
            StartBattle(retainScriptMusic: true);
        }

        public void Execute(CombatPrepareNanGongHuangTransformCommand command) => ScriptState.NextNanGongHuangTransform = true;

        public void Execute(CombatPrepareWangPengXuTransformCommand command) => ScriptState.NextWangPengXuTransform = true;

        public void Execute(NanGongHuangEnableCombatAbilitiesCommand command) => ScriptState.NanGongHuangAbilitiesEnabled = command.Enable > 0;

        public void Execute(WangPengXuEnableCombatTransformCommand command) => ScriptState.WangPengXuTransformEnabled = command.Enabled > 0;

        public void Execute(CombatPreserveDamageForLiaoRiCommand command) => ScriptState.PreserveLosses = true;

#endif

        public void Execute(CombatSetUnbeatableCommand command)
        {
            _battleContextBuilder.WithUnbeatable(true);
        }

        public void Execute(CombatSetMaxRoundCommand command)
        {
            _battleContextBuilder.WithMaxRound(command.MaxRound);
        }

        public void Execute(CombatSetNoGameOverWhenLoseCommand command)
        {
            _battleContextBuilder.WithNoGameOverWhenLose(true);
        }

        public void Execute(ScenePostLoadingNotification command)
        {
            ScnSceneInfo scene = command.NewSceneInfo;
            if (EncountersEnabled && scene.SceneType == SceneType.Maze &&
                _battleScnFile.CombatSceneMapInfo.TryGetValue($"{scene.CityName}_{scene.SceneName}", out var floors))
            {
                var monsters = _sceneManager.GetCurrentScene()?.GetAllActors().Values
                    .Where(actor => actor.IsActive && actor.Info.Type == ActorType.CombatNpc)
                    .SelectMany(actor => actor.Info.MonsterIds ?? Array.Empty<uint>())
                    .Where(id => id > 0 && id <= int.MaxValue)
                    .Select(id => (int)id)
                    .Distinct()
                    .Take(12);
                _battleManager.PrepareEnvironments(floors.OrderBy(pair => pair.Key).Select(pair => pair.Value), monsters);
            }
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            _battleManager.ClearEnvironments();
            ClearFailedEncounters();
            if (_activeBattle == null)
                return;
            CancelActiveBattle(restoreOverworld: false, cancelScript: true);
            if (!_sceneManager.IsDisposing)
            {
                // Gameplay can trigger a checkpoint immediately. Wait until the outgoing scene is gone
                // and the destination scene has finished notifying its listeners.
                _resumeAfterSceneLoad = true;
                _gameStateManager.AddGamePlayStateLocker(_sceneResumeLocker);
                _gameStateManager.TryGoToState(GameState.Cutscene);
            }
        }

        private void FinishSceneResume(bool loaded)
        {
            if (!_resumeAfterSceneLoad)
                return;

            ClearSceneResume();
            if (!loaded || _gameStateManager.GetCurrentState() != GameState.Cutscene || _isMainMenuOpen())
                return;

            // The normal post-load input request was blocked until every listener finished.
            if (_playerActorManager.IsPlayerInputEnabled())
                _gameStateManager.TryGoToState(GameState.Gameplay);
            else if (_returnState != GameState.Gameplay)
                ResumeGame();
        }

        private void ClearSceneResume()
        {
            _resumeAfterSceneLoad = false;
            _gameStateManager.RemoveGamePlayStateLocker(_sceneResumeLocker);
        }

        public void Execute(ResetGameStateCommand command)
        {
            ClearFailedEncounters();
#if PAL3A
            _battleManager.InvalidateTitleProgress();
#endif
            ClearSceneResume();
            CancelActiveBattle();
            _battleContextBuilder.ResetContext();
            _battleManager.Progress.Restore(null);
            _battleManager.ClearMenuMemory();
#if PAL3A
            ScriptState.Reset();
#endif
        }

        public void Execute(BattleActorCollideWithPlayerActorNotification command)
        {
#if PAL3
            // The hidden field actor still has a collider. Only the boat may initiate contact.
            if (Engine.Services.ServiceLocator.GetExisting<MiniGames.SailingMiniGame>()?.IsRunning == true)
                return;
#endif
            StartContactEncounter(command.CombatActorId, command.PlayerActorId, sailing: false);
        }

#if PAL3
        internal void StartSailingEncounter(int enemyId) => StartContactEncounter(enemyId, 0, sailing: true);
#endif

        private void StartContactEncounter(int enemyId, int playerId, bool sailing)
        {
            if (_activeBattle != null || _gameStateManager.GetCurrentState() != GameState.Gameplay)
                return;

            GameScene scene = _sceneManager.GetCurrentScene();
            GameActor actor = scene?.GetActor(enemyId);
            if (actor?.Info.Type != ActorType.CombatNpc || !actor.IsActive || playerId != _playerActorManager.GetPlayerActorId() ||
                ReferenceEquals(scene, _failedEncounterScene) && _failedEncounterActors.ContainsKey(enemyId))
                return;

            _battleContextBuilder.ResetContext();
            // Boat encounters always use a normal opening, regardless of the proxy's facing.
            if (!sailing)
            {
                ITransform player = scene.GetActorGameEntity(playerId).Transform;
                ITransform enemy = scene.GetActorGameEntity(enemyId).Transform;
                Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
                _battleContextBuilder.WithMeetType(CalculateMeetType(player, enemy));
            }
            _battleContextBuilder.CurrentContext.MazeActorId = enemyId;
            uint monsterCount = _battleManager.Progress.GetContactEncounterCount(actor.Info.NumberOfMonsters);
            Execute(new CombatEnterNormalFightCommand(monsterCount,
                actor.Info.MonsterIds[0], actor.Info.MonsterIds[1], actor.Info.MonsterIds[2]));
        }

        private static MeetType CalculateMeetType(ITransform playerTransform, ITransform enemyTransform)
        {
            Vector3 towardEnemy = enemyTransform.Position - playerTransform.Position;
            towardEnemy.y = 0f;

            float radius = ActorConstants.RoleRadius.ToUnityDistance();
            if (towardEnemy.sqrMagnitude < radius * radius)
                return MeetType.RunningIntoEachOther;

            bool playerSeesEnemy = Vector3.Dot(playerTransform.Forward, towardEnemy) > 0f;
            bool enemySeesPlayer = Vector3.Dot(enemyTransform.Forward, -towardEnemy) > 0f;
            if (playerSeesEnemy == enemySeesPlayer)
                return MeetType.RunningIntoEachOther;

            return playerSeesEnemy ? MeetType.PlayerChasingEnemy : MeetType.EnemyChasingPlayer;
        }
    }
}
