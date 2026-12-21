// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Linq;
    using Audio;
    using Camera;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.Utilities;
    using Effect.PostProcessing;
    using Engine.Logging;
    using Engine.Services;
    using GamePlay;
    using GameSystems.WorldMap;
    using GameSystems.Favor;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Scene;
    using Script;

    #if PAL3A
    using GameSystems.Task;
    #endif

    public sealed partial class SaveManager : IDisposable,
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<GameSwitchToMainMenuCommand>,
        ICommandExecutor<ResetGameStateCommand>
    {
        public const int AutoSaveSlotIndex = 0;
        public bool IsAutoSaveEnabled { get; set; } = false;

        internal const int AutoSaveIntervalMinutes = 5;

        private readonly SceneManager _sceneManager;
        private readonly Data.GameResourceProvider _resources;
        private readonly GameStateManager _gameStateManager;
        private readonly SaveSlotStore _slots;
        private readonly PlayerActorManager _playerActorManager;
        private readonly TeamManager _teamManager;
        private readonly InventoryManager _inventoryManager;
        private readonly PlayerProgressManager _playerProgress;
        private readonly SceneStateManager _sceneStateManager;
        private readonly WorldMapManager _worldMapManager;
        private readonly UserVariableManager _userVariableStore;
        private readonly ScriptManager _scriptManager;
        private readonly FavorManager _favorManager;
        #if PAL3A
        private readonly TaskManager _taskManager;
        #endif
        private readonly CameraManager _cameraManager;
        private readonly AudioManager _audioManager;
        private readonly PostProcessManager _postProcessManager;

        private double _lastAutoSaveTime;

        public SaveManager(SceneManager sceneManager,
            Data.GameResourceProvider resources,
            GameStateManager gameStateManager,
            PlayerActorManager playerActorManager,
            TeamManager teamManager,
            InventoryManager inventoryManager,
            PlayerProgressManager playerProgress,
            SceneStateManager sceneStateManager,
            WorldMapManager worldMapManager,
            UserVariableManager userVariableStore,
            ScriptManager scriptManager,
            FavorManager favorManager,
            #if PAL3A
            TaskManager taskManager,
            #endif
            CameraManager cameraManager,
            AudioManager audioManager,
            PostProcessManager postProcessManager)
        {
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _resources = Requires.IsNotNull(resources, nameof(resources));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _slots = new SaveSlotStore(System.IO.Path.Combine(UnityEngine.Application.persistentDataPath, "Saves"));
            // Relaunching the game should not exhaust the history with near-identical saves.
            var elapsed = DateTime.UtcNow - SaveSlotStore.AutoSaveSlots.Max(_slots.AutoSaveFileTime);
            _lastAutoSaveTime = GameTimeProvider.Instance.RealTimeSinceStartup - Math.Max(0, elapsed.TotalSeconds);
            _playerActorManager = Requires.IsNotNull(playerActorManager, nameof(playerActorManager));
            _teamManager = Requires.IsNotNull(teamManager, nameof(teamManager));
            _inventoryManager = Requires.IsNotNull(inventoryManager, nameof(inventoryManager));
            _playerProgress = Requires.IsNotNull(playerProgress, nameof(playerProgress));
            _sceneStateManager = Requires.IsNotNull(sceneStateManager, nameof(sceneStateManager));
            _worldMapManager = Requires.IsNotNull(worldMapManager, nameof(worldMapManager));
            _userVariableStore = Requires.IsNotNull(userVariableStore, nameof(userVariableStore));
            _scriptManager = Requires.IsNotNull(scriptManager, nameof(scriptManager));
            _favorManager = Requires.IsNotNull(favorManager, nameof(favorManager));
            #if PAL3A
            _taskManager = Requires.IsNotNull(taskManager, nameof(taskManager));
            #endif
            _cameraManager = Requires.IsNotNull(cameraManager, nameof(cameraManager));
            _audioManager = Requires.IsNotNull(audioManager, nameof(audioManager));
            _postProcessManager = Requires.IsNotNull(postProcessManager, nameof(postProcessManager));
#if PAL3A
            _slots.CompletionValidator = record => IsValidInheritance(record.Inheritance);
            _slots.CompletionSnapshotValidator = ValidateCompletionSource;
            _slots.ResolveOriginalTasks = _taskManager.ResolveOriginalTasks;
#endif

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            FlushAutoSave();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Execute(GameStateChangedNotification command)
        {
            if (!IsAutoSaveEnabled) return;

            // Auto save game state in auto-save slot when entering gameplay state
            // and no script is running
            if (command.NewState == GameState.Gameplay &&
                _scriptManager.GetNumberOfRunningScripts() == 0 &&
                _playerActorManager.IsPlayerInputEnabled() &&
                _playerActorManager.IsPlayerActorControlEnabled() &&
                GameTimeProvider.Instance.RealTimeSinceStartup - _lastAutoSaveTime >= AutoSaveIntervalMinutes * 60)
            {
                TryAutoSave();
            }
        }

        public void Execute(GameSwitchToMainMenuCommand command)
        {
            FlushAutoSave();
            IsAutoSaveEnabled = false;
            _playTime.Reset();
        }
    }
}
