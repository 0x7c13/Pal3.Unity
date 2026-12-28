// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Sce;
    using Core.DataReader.Scn;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using GameSystems.Battle.Scene;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using Script;
    using State;
    using UnityEngine;

    public sealed class SceneManager : IDisposable,
        ICommandExecutor<SceneLoadCommand>,
        ICommandExecutor<EffectShowWaterMagicCommand>,
        ICommandExecutor<SceneObjectDoNotLoadFromSaveStateCommand>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private readonly GameResourceProvider _resourceProvider;
        private readonly ISceneObjectFactory _sceneObjectFactory;
        private readonly SceneStateManager _sceneStateManager;
        private readonly ScriptManager _scriptManager;
        private readonly IGameEntity _cameraEntity;

        private IGameEntity _currentSceneRoot;
        private IGameEntity _currentBattleSceneRoot;

        private GameObject _retiringRoot;
        private bool _fullCollection;

        internal bool CollectionPending => _fullCollection || !ReferenceEquals(_retiringRoot, null);

        private GameScene _currentGameScene;
        private BattleScene _currentBattleScene;
        private UnityEngine.Camera _battleSuspendedCamera;
        private UnityEngine.Camera _menuSuspendedCamera;

        internal bool IsCameraSuspendedByMenu => _menuSuspendedCamera != null;

        internal void SetMenuCameraSuspended(bool covered)
        {
            if (covered == IsCameraSuspendedByMenu)
                return;

            if (covered)
            {
                if (_currentGameScene == null || IsOverworldSuspendedForBattle ||
                    _cameraEntity.GetComponent<UnityEngine.Camera>() is not { enabled: true } camera)
                    return;
                _menuSuspendedCamera = camera;
                camera.enabled = false;
            }
            else
            {
                _menuSuspendedCamera.enabled = true;
                _menuSuspendedCamera = null;
            }
        }

        internal bool IsOverworldSuspendedForBattle
        {
            get; private set;
        }

        internal bool IsLoadingScene
        {
            get; private set;
        }

        internal event Action<bool> OverworldBattleSuspensionChanged;

        private void SetOverworldSuspendedForBattle(bool suspended)
        {
            if (IsOverworldSuspendedForBattle == suspended)
            {
                return;
            }

            IsOverworldSuspendedForBattle = suspended;
            _currentGameScene?.SuspendDetails(suspended);
            OverworldBattleSuspensionChanged?.Invoke(suspended);
        }

        internal (string City, string Scene) CurrentSceneAddress
        {
            get; private set;
        }

        private readonly HashSet<int> _sceneObjectIdsToNotLoadFromSaveState = new();

        internal event Action<bool> SceneLoadFinished;

        internal bool IsWaterMagicActive
        {
            get; private set;
        }

        public SceneManager(GameResourceProvider resourceProvider,
            ISceneObjectFactory sceneObjectFactory,
            SceneStateManager sceneStateManager,
            ScriptManager scriptManager,
            IGameEntity cameraEntity)
        {
            _resourceProvider = Requires.IsNotNull(resourceProvider, nameof(resourceProvider));
            _sceneObjectFactory = Requires.IsNotNull(sceneObjectFactory, nameof(sceneObjectFactory));
            _sceneStateManager = Requires.IsNotNull(sceneStateManager, nameof(sceneStateManager));
            _scriptManager = Requires.IsNotNull(scriptManager, nameof(scriptManager));
            _cameraEntity = Requires.IsNotNull(cameraEntity, nameof(cameraEntity));
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        internal bool IsDisposing
        {
            get; private set;
        }

        public void Dispose()
        {
            IsDisposing = true;
            _retiringRoot = null;
            _fullCollection = false;
            DisposeCurrentScene();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public GameScene GetCurrentScene()
        {
            return _currentGameScene;
        }

        public BattleScene GetCurrentBattleScene()
        {
            return _currentBattleScene;
        }

        public IGameEntity GetSceneRootGameEntity()
        {
            if (_currentBattleSceneRoot != null)
            {
                return _currentBattleSceneRoot;
            }
            else if (_currentSceneRoot != null)
            {
                return _currentSceneRoot;
            }

            return null;
        }

        // A virtual native frame owns a different live scene from the hidden
        // overworld. The exact frame lease installs/removes this sampler.
        internal Func<NativeArchiveQueryScene> NativeArchiveQuerySceneProvider
        {
            get; set;
        }

        internal NativeArchiveQueryLedger.PreparedPublication PrepareNativeArchiveQueryPublication()
        {
            NativeArchiveQueryScene scene = NativeArchiveQuerySceneProvider != null
                ? NativeArchiveQuerySceneProvider() : _currentGameScene?.CaptureNativeArchiveQueryScene();
            if (scene == null)
                return null;
            return _sceneStateManager.NativeArchiveQueries.PreparePublication(scene.City, scene.Room, scene.Records);
        }

#if PAL3A
        internal ScnObjectInfo[] ReadNativeGhostSceneObjects(ScnFile scene)
        {
            try
            {
                NativeArchiveQuerySnapshot history = _sceneStateManager.NativeArchiveQueries.Capture();
                if ((_sceneStateManager.Compatibility & LegacySaveCompatibility.GhostAuthoredInitial) != 0)
                {
                    if (NativeGhostArchiveReplay.TryReadRetainedObjects(scene, history,
                        out ScnObjectInfo[] retained, out NativeGhostArchiveReplayFailure failure, _sceneObjectIdsToNotLoadFromSaveState))
                        return retained;
                    if (failure is NativeGhostArchiveReplayFailure.MissingHistory or NativeGhostArchiveReplayFailure.MissingObjectInfo or
                        NativeGhostArchiveReplayFailure.MissingPlatformState or NativeGhostArchiveReplayFailure.MissingDependencyHistory)
                        return NativeGhostArchiveReplay.ReadLegacyInitialObjects(scene);
                    throw new InvalidOperationException("An unclassified CG replay failure cannot select an old layout.");
                }
                return NativeGhostArchiveReplay.ReadRetainedObjects(scene, history, _sceneObjectIdsToNotLoadFromSaveState);
            }
            finally
            {
                _sceneObjectIdsToNotLoadFromSaveState.Clear();
            }
        }
#endif

        public GameScene LoadScene(string sceneCityName, string sceneName) =>
            LoadScene(sceneCityName, sceneName, saveCurrentScene: true);

        internal GameScene LoadScene(string sceneCityName, string sceneName, bool saveCurrentScene,
            bool restoreCheckpointObjects = false)
        {
            bool completed = false;
            bool previousLoading = IsLoadingScene;
            IsLoadingScene = true;
            try
            {
                GameScene scene = LoadSceneCore(sceneCityName, sceneName, saveCurrentScene, restoreCheckpointObjects);
                completed = scene != null;
                return scene;
            }
            finally
            {
                IsLoadingScene = previousLoading;
                _resourceProvider.FinishSceneUploads(completed);
                if (!completed || _currentGameScene.GetSceneInfo().SceneType != SceneType.InDoor)
                    _resourceProvider.RoomCache.Clear();
                SceneLoadFinished?.Invoke(completed);
            }
        }

        private GameScene LoadSceneCore(string sceneCityName, string sceneName, bool saveCurrentScene, bool restoreCheckpointObjects)
        {
            Stopwatch timer = Stopwatch.StartNew();

            ScnFile scnFile = _resourceProvider.GetGameResourceFile<ScnFile>(
                FileConstants.GetScnFileVirtualPath(sceneCityName, sceneName));
            using var model = _resourceProvider.PrepareSceneFile<PolFile>(SceneBase.GetModelPrefix(scnFile.SceneInfo) + ".pol");
            using var navigation = _resourceProvider.PrepareSceneFile<NavFile>(
                FileConstants.GetNavFileVirtualPath(scnFile.SceneInfo.CityName, scnFile.SceneInfo.Model));
            SceFile sceFile = _resourceProvider.GetGameResourceFile<SceFile>(
                FileConstants.GetSceneSceFileVirtualPath(sceneCityName));

            // Only an ordinary transition archives current native object state.
            // Reset and failed-candidate disposal deliberately discard it.
            _currentGameScene?.CaptureNativeType17States();
#if PAL3A
            _currentGameScene?.CaptureNativeChestStates();
            if (saveCurrentScene)
                _currentGameScene?.CaptureNativeWaterStates();
            else
                _currentGameScene?.DiscardNativeWaterCheckpoints();
#endif
            if (saveCurrentScene)
            {
                PrepareNativeArchiveQueryPublication()?.Commit();
                _sceneStateManager.ResetTransientTriggerUses(scnFile);
            }
            bool allowReuse = saveCurrentScene && !restoreCheckpointObjects && !IsOverworldSuspendedForBattle;
            var previous = saveCurrentScene ? _currentGameScene?.GetSceneInfo() : null;
            if (allowReuse && previous.HasValue && !previous.Value.IsCity(scnFile.SceneInfo.CityName) &&
                _resourceProvider.RoomCache.CanOverlapLoads && ServiceLocator.GetExisting<FileSystemCacheManager>() is { } cache)
            {
                cache.PreloadWhileLeaving(scnFile.SceneInfo, () => DisposeCurrentScene(scnFile.SceneInfo));
            }
            else
            {
                DisposeCurrentScene(allowReuse ? scnFile.SceneInfo : null);
            }
            Pal3.Instance.Execute(new ScenePreLoadingNotification(scnFile.SceneInfo, previous));

            EngineLogger.Log($"Loading scene: {JsonConvert.SerializeObject(scnFile.SceneInfo)}");

            CurrentSceneAddress = (sceneCityName, sceneName);
            _currentSceneRoot = GameEntityFactory.Create($"Scene_{sceneCityName}_{sceneName}",
                null, worldPositionStays: false);
            try
            {
#if PAL3
                // Creating the master switch synchronizes the native flower flag.
                var master = SceneStateManager.DivineTreeMaster;
                if (scnFile.SceneInfo.Is(master.City, master.Room))
                    _sceneStateManager.NativeDivineTreeFlowersOpen = null;

                // M15/C entry 1502 repositions both bridges from the D1 switch.
                // Match the exclusions in transitions 105, 109 and 112 so loading
                // a checkpoint cannot add that offset to an already moved bridge.
                if (restoreCheckpointObjects && scnFile.SceneInfo.Is("m15", "c"))
                {
                    _sceneObjectIdsToNotLoadFromSaveState.Add(10);
                    _sceneObjectIdsToNotLoadFromSaveState.Add(14);
                }
#endif
                _currentGameScene = _currentSceneRoot.AddComponent<GameScene>();
                _currentGameScene.Init(_resourceProvider,
                    _sceneObjectFactory,
                    _sceneStateManager,
                    _resourceProvider.GetMaterialManager().UsesToonRendering,
                    _cameraEntity,
                    _sceneObjectIdsToNotLoadFromSaveState,
                    ServiceLocator.Instance.Get<PlayerProgressManager>());
#if PAL3A
                _currentGameScene.RestoreCheckpointObjects = restoreCheckpointObjects;
                // Apply to the restored overrides before creating objects and their map footprints.
                _sceneStateManager.ApplyEarthOrbReset(scnFile.SceneInfo, scnFile.ObjectInfos);
#endif
                model?.Publish(_resourceProvider);
                navigation?.Publish(_resourceProvider);
                _currentGameScene.Load(scnFile, _currentSceneRoot, CurrentSceneAddress);
                _currentGameScene.SetWaterMagicActive(IsWaterMagicActive);
#if PAL3
                // M17/6 script 182 resets the tower puzzle. Retire the skipped
                // overrides once, before new interactions can save another stop.
                // The entrance from M17/8 keeps the existing puzzle state.
                if (saveCurrentScene && scnFile.SceneInfo.Is("m17", "7"))
                {
                    foreach (int id in _sceneObjectIdsToNotLoadFromSaveState)
                    {
                        if (id is >= 3 and <= 27)
                            _sceneStateManager.RemoveSceneObjectStateOverride(scnFile.SceneInfo, id);
                    }
                }
#endif
            }
            catch
            {
                // Scene listeners have not bound to this scene yet.
                _currentGameScene = null;
                DisposeCurrentScene();
                throw;
            }
            finally
            {
                _sceneObjectIdsToNotLoadFromSaveState.Clear();
            }

            // Add the entry script before notifying listeners that the scene is ready.
            _scriptManager.TryStartSceneScript(sceFile, $"_{sceneCityName}_{sceneName}",
                out PalScriptRunner sceneScript, $"{sceneCityName}.sce");
            uint sceneScriptId = sceneScript?.ScriptId ?? ScriptConstants.InvalidScriptId;

            try
            {
                Pal3.Instance.Execute(new ScenePostLoadingNotification(scnFile.SceneInfo, sceneScriptId, sceneScript));
            }
            catch
            {
                if (sceneScript != null)
                    _scriptManager.CancelPendingSceneScript(sceneScript);
                throw;
            }

            EngineLogger.Log($"Scene loaded in {timer.ElapsedMilliseconds} ms");

            return _currentGameScene;
        }

        public BattleScene LoadBattleScene(string combatSceneName)
        {
            Stopwatch timer = Stopwatch.StartNew();

            if (_currentBattleSceneRoot != null)
                UnloadBattleScene();

            try
            {
                HideCurrentScene();
                _currentBattleSceneRoot = GameEntityFactory.Create($"CombatScene_{combatSceneName}",
                    null, worldPositionStays: false);
                _currentBattleScene = _currentBattleSceneRoot.AddComponent<BattleScene>();
                _currentBattleScene.Init(_resourceProvider);
                _currentBattleScene.Load(_currentBattleSceneRoot,
                    combatSceneName,
                    _resourceProvider.GetMaterialManager().UsesToonRendering);
            }
            catch
            {
                UnloadBattleScene();
                throw;
            }

            EngineLogger.Log($"BattleScene loaded in {timer.ElapsedMilliseconds} ms");

            return _currentBattleScene;
        }

        public void UnloadBattleScene()
        {
            DisposeBattleScene();
            ShowCurrentScene();
        }

        private void DisposeBattleScene()
        {
            if (_currentBattleSceneRoot?.NativeObject is GameObject root && root != null)
            {
                root.SetActive(false);
                _currentBattleSceneRoot.Destroy();
            }

            _currentBattleSceneRoot = null;
            _currentBattleScene = null;
        }

        internal void SuspendOverworldForBattle(GameScene scene)
        {
            if (scene == null || !ReferenceEquals(_currentGameScene, scene))
                return;
            SetMenuCameraSuspended(false);
            if (_cameraEntity.GetComponent<UnityEngine.Camera>() is { enabled: true } camera)
            {
                _battleSuspendedCamera = camera;
                camera.enabled = false;
            }
            HideCurrentScene();
        }

        internal void ResumeOverworldAfterBattle(GameScene scene, bool restoreScene)
        {
            if (_battleSuspendedCamera != null)
                _battleSuspendedCamera.enabled = true;
            _battleSuspendedCamera = null;
            if (scene == null || !ReferenceEquals(_currentGameScene, scene))
                return;

            if (restoreScene)
                ShowCurrentScene();
            else
                scene.StopNavigationBee();
        }

        private readonly IList<Renderer> _temporarilyDisabledRenderers = new List<Renderer>();
        private readonly IList<GameObject> _temporarilyDisabledGameObjects = new List<GameObject>();

        private void HideCurrentScene()
        {
            SetOverworldSuspendedForBattle(true);
            _currentGameScene?.SetNavigationBeePaused(true);
            _currentGameScene?.SetLightingActive(false);
            _temporarilyDisabledRenderers.Clear();
            _temporarilyDisabledGameObjects.Clear();

            using var movementLease = UnityEngine.Pool.ListPool<ActorMovementController>.Get(out var movements);
            var root = (GameObject)_currentSceneRoot.NativeObject;
            root.GetComponentsInChildren(false, movements);
            foreach (ActorMovementController movementController in movements)
            {
                movementController.PauseMovement();
            }

            using var rendererLease = UnityEngine.Pool.ListPool<Renderer>.Get(out var renderers);
            root.GetComponentsInChildren(false, renderers);
            foreach (Renderer renderer in renderers)
            {
                if (renderer.enabled)
                {
                    renderer.enabled = false;
                    _temporarilyDisabledRenderers.Add(renderer);
                }
            }

            using var particleLease = UnityEngine.Pool.ListPool<ParticleSystem>.Get(out var particles);
            root.GetComponentsInChildren(false, particles);
            foreach (ParticleSystem particleSystem in particles)
            {
                GameObject particleGo = particleSystem.gameObject;
                if (particleGo.activeInHierarchy)
                {
                    particleGo.SetActive(false);
                    _temporarilyDisabledGameObjects.Add(particleGo);
                }
            }

        }

        private void ShowCurrentScene()
        {
            _currentGameScene?.SetLightingActive(true);

            foreach (GameObject disabledGo in _temporarilyDisabledGameObjects)
            {
                if (disabledGo != null)
                    disabledGo.SetActive(true);
            }

            foreach (Renderer renderer in _temporarilyDisabledRenderers)
            {
                if (renderer != null)
                    renderer.enabled = true;
            }

            using var movementLease = UnityEngine.Pool.ListPool<ActorMovementController>.Get(out var movements);
            var root = (GameObject)_currentSceneRoot.NativeObject;
            root.GetComponentsInChildren(false, movements);
            foreach (ActorMovementController movementController in movements)
            {
                movementController.ResumeMovement();
                movementController.GetComponent<ActorActionController>()?.RestoreFieldMonsterWalkAfterBattle(
                    movementController.IsMovementInProgress());
            }

            _currentGameScene?.SetNavigationBeePaused(false);
            SetOverworldSuspendedForBattle(false);
            _temporarilyDisabledRenderers.Clear();
            _temporarilyDisabledGameObjects.Clear();
        }

        internal static bool RequiresFullCollection(ScnSceneInfo previous, ScnSceneInfo next)
        {
            // Room transitions keep the outdoor model or its materials for a quick return.
            return !previous.IsCity(next.CityName) ||
                (previous.SceneType != SceneType.InDoor && next.SceneType != SceneType.InDoor &&
                    !string.Equals(previous.Model, next.Model, StringComparison.OrdinalIgnoreCase));
        }

        internal void RequestMemoryPressureCollection()
        {
            _fullCollection = true;
            _currentGameScene?.TrimHiddenDetails();
        }

        internal void CollectRetiredScene(bool covered)
        {
            // Unity's null comparison becomes true only after deferred Destroy has run.
            if (!CollectionPending || IsLoadingScene || _retiringRoot != null)
                return;

            bool collect = _fullCollection || covered;
            _retiringRoot = null;
            _fullCollection = false;
            if (collect)
                _resourceProvider.CollectManagedMemory();
        }

        private void DisposeCurrentScene(ScnSceneInfo? next = null)
        {
            SetMenuCameraSuspended(false);
            if (next == null)
                _resourceProvider.RoomCache.Clear();

            _temporarilyDisabledRenderers.Clear();
            _temporarilyDisabledGameObjects.Clear();

            bool fullCollection = next == null || _currentGameScene == null ||
                RequiresFullCollection(_currentGameScene.GetSceneInfo(), next.Value);
            if (_currentGameScene != null)
            {
                Pal3.Instance.Execute(new SceneLeavingCurrentSceneNotification());
                if (next is { } destination)
                    _currentGameScene.PrepareRoomTransition(destination);
                _currentGameScene = null;
            }

            DisposeBattleScene();

            if (_currentSceneRoot?.NativeObject is GameObject root && root != null)
            {
                // Unregister scene and actor command targets before loading another scene this frame.
                try
                {
                    root.SetActive(false);
                }
                finally
                {
                    _resourceProvider.RoomCache.EndUnload();
                }
                if (!IsDisposing)
                {
                    // Keep only the native lifetime guard, never the outgoing GameScene.
                    // Several scripted loads in one frame share one collection.
                    _retiringRoot = root;
                    _fullCollection |= fullCollection;
                }
                _currentSceneRoot.Destroy();
            }

            _currentSceneRoot = null;
            SetOverworldSuspendedForBattle(false);
            CurrentSceneAddress = default;
        }

        public void Execute(SceneLoadCommand command) => LoadScene(command.SceneCityName, command.SceneName);

        public void Execute(EffectShowWaterMagicCommand command)
        {
            IsWaterMagicActive = command.Active != 0;
            _currentGameScene?.SetWaterMagicActive(IsWaterMagicActive);
        }

        public void Execute(ResetGameStateCommand command)
        {
            IsWaterMagicActive = false;
            DisposeCurrentScene();
            _sceneObjectIdsToNotLoadFromSaveState.Clear();
        }

        public void Execute(SceneObjectDoNotLoadFromSaveStateCommand command)
        {
            _sceneObjectIdsToNotLoadFromSaveState.Add(command.ObjectId);
        }
    }
}
