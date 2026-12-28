// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Actor;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Sce;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using GameSystems.Battle;
    using Newtonsoft.Json;
    using Scene;
    using Script;
    using UnityEngine;

    public sealed partial class SaveManager
    {
        private const int PetActorId = 5;

        private readonly Guid _loadLocker = Guid.NewGuid();
        private readonly PlayTimeTracker _playTime = new();
        private float[] _savedAudioLevels;
#if PAL3A
        private byte[] _nativeStarData;
        private int[] _nativePal3Favor;
        private int? _nativeSwordAttackBonus;
#endif
        private int _loadGeneration;
        private bool _isRestoring;
        // A legacy world keeps its checkpoint semantics when saved again;
        // converting its position-only overrides requires an explicit migration.
        private bool _keepSceneEntryObjectChanges = true;
        private Action<Exception> _sceneInitializationFailed;
        private object _legacyObjectOwnership;
        private GameScene _legacyObjectOwnershipScene;

        internal bool IsRestoring => _isRestoring;

        internal double PlayTimeSeconds => _playTime.TotalSeconds;

        internal void TickPlayTime(float deltaTime, bool isActivePlay)
        {
            FinishAutoSave(wait: false);
            _playTime.Tick(deltaTime, isActivePlay);
        }

        private SaveSlotStore SlotsForRead(int slot)
        {
            if (SaveSlotStore.IsAutoSaveSlot(slot))
                FlushAutoSave();
            return _slots;
        }

        public bool SaveSlotExists(int slotIndex) => SlotsForRead(slotIndex).GetVisibleSlotPath(slotIndex) != null;

#if PAL3A
        // Snapshot once on the main thread. List workers only read the item IDs.
        private HashSet<int> _listItemIds;

        private HashSet<int> ListItemIds => _listItemIds ??= new HashSet<int>(_resources.GetGameItemInfos().Keys);
#endif

        // TickPlayTime keeps the main-thread validation budget even while the menu is open.
        // Cancelling a page stops only its readers, never the pending save.
        private async Task WaitForAutoSaveAsync(CancellationToken cancellation)
        {
            while (_autoSave != null && !cancellation.IsCancellationRequested)
                await Awaitable.NextFrameAsync();

            cancellation.ThrowIfCancellationRequested();
        }

        internal async Task<(int Slot, SaveSlotStore.ListPreview? Preview)> MostRecentSlotAsync(
            CancellationToken cancellation)
        {
            await WaitForAutoSaveAsync(cancellation);
#if PAL3A
            var itemIds = ListItemIds;
#elif PAL3
            HashSet<int> itemIds = null;
#endif
            var cards = (SaveSlotCardData[])_listCards.Clone();
            return await Task.Run(() => _slots.MostRecentLoadableSlot(itemIds, cancellation, cards), cancellation)
                .ConfigureAwait(false);
        }

        public DateTime GetSaveSlotLastWriteTime(int slotIndex) =>
            File.GetLastWriteTime(SlotsForRead(slotIndex).GetVisibleSlotPath(slotIndex) ?? _slots.GetSlotPath(slotIndex));

        internal SaveSlotCardData GetSlotCardData(int slot) => _listCards[slot] = ReadValidatedCard(slot);

        private SaveSlotCardData ReadValidatedCard(int slot)
        {
            if (SaveSlotStore.IsAutoSaveSlot(slot))
                FlushAutoSave();
#if PAL3A
            if (slot == CompletionSaveSlotIndex)
            {
                var completed = _slots.ReadCompletionPreview(save => ValidateSnapshot(save) || ValidateCompletionSource(save));
                if (completed.Original != null)
                    return BuildCompletionCard(slot, completed.Revision, completed.Modified, completed.RecoveredBackup,
                        SaveSlotStore.CompletionRecordKind.Original, completed.Original.Inheritance.Money);
                if (completed.Snapshot?.CompletionSave == true && !ValidateSnapshot(completed.Snapshot))
                    return BuildCompletionCard(slot, completed.Revision, completed.Modified, completed.RecoveredBackup,
                        SaveSlotStore.CompletionRecordKind.InheritanceOnly, completed.Snapshot.Money);
                return BuildSlotCardData(slot, completed.Revision, completed.Snapshot, completed.Modified,
                    completed.RecoveredBackup, actorId => _playerProgress.CreateInitialProgress(actorId).Level);
            }
#endif
            var (revision, snapshot, modified, backup) = _slots.ReadPreview(slot, ValidateSnapshot);
            return BuildSlotCardData(slot, revision, snapshot, modified, backup,
                actorId => _playerProgress.CreateInitialProgress(actorId).Level);
        }

        private readonly SaveSlotCardData[] _listCards = new SaveSlotCardData[SaveSlotStore.ManualSlotCount + SaveSlotStore.AutoSaveSlots.Length];

        private readonly SemaphoreSlim _listReaders = new(3);

        internal async Task<SaveSlotStore.ListPreview> ReadListCardAsync(int slot, CancellationToken cancellation, bool inheritanceOnly)
        {
            if (SaveSlotStore.IsAutoSaveSlot(slot))
                await WaitForAutoSaveAsync(cancellation);
            var cached = _listCards[slot];
            HashSet<int> itemIds = null;
#if PAL3A
            if (slot == CompletionSaveSlotIndex)
                itemIds = ListItemIds;
#endif
            await _listReaders.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                return await Task.Run(() => _slots.ReadListPreview(slot, cached.Revision, itemIds, inheritanceOnly,
                    primaryRejected: !cached.Readable || cached.RecoveredBackup), cancellation).ConfigureAwait(false);
            }
            finally
            {
                _listReaders.Release();
            }
        }

        internal Task<byte[]> ReadDisplayPreviewAsync(SaveSlotCardData card, CancellationToken token) =>
            Task.Run(() => _slots.ReadDisplayPreview(card.Slot, card.RecoveredBackup, card.PreviewKey), token);

        internal SaveSlotCardData ResolveListCard(int slot, SaveSlotStore.ListPreview preview, bool inheritanceOnly)
        {
            if (inheritanceOnly || preview.Revision.ResumeBackup)
                return CreateListCard(slot, preview);

            SaveSlotCardData cached = _listCards[slot];
            if (preview.Revision.Matches(cached.Revision))
                return cached;

            return _listCards[slot] = CreateListCard(slot, preview);
        }

        internal bool SystemMenuAllowsSave
        {
            get; set;
        }

        internal bool IsTitleReplayActive
        {
            get; set;
        }

        internal bool CanSave()
        {
            if (!CanCaptureSnapshot())
                return false;
            var scene = _sceneManager.GetCurrentScene().GetSceneInfo();
            return SystemMenuAllowsSave && _gameStateManager.GetCurrentState() == GameState.UI ||
                SceneStorageRules.AllowsOrdinarySave(scene.SceneType, ServiceLocator.GetExisting<Settings.GameSettings>()?.AllowMazeSaving == true);
        }

        internal bool CanLoadFromCurrentLocation => SceneStorageRules.AllowsUserLoad(
            _sceneManager.GetCurrentScene()?.GetSceneInfo().CityName);

        // Recovery checkpoints are in-memory snapshots, not user saves. A
        // restricted save location must not remove failed-load rollback.
        private bool CanCaptureSnapshot()
        {
            // A virtual scene cannot be captured as the retained overworld's
            // location/actors/camera. Its complete snapshot adapter is separate
            // from the archive-query sampler and is not installed here yet.
            if (IsTitleReplayActive ||
                _sceneManager.NativeArchiveQuerySceneProvider != null ||
                _sceneManager.IsLoadingScene ||
                _sceneManager.IsOverworldSuspendedForBattle)
                return false;
            if (SystemMenuAllowsSave && !_isRestoring && _sceneManager.GetCurrentScene() != null &&
                _gameStateManager.GetCurrentState() == GameState.UI)
                return true;
            return !_isRestoring &&
                _gameStateManager.GetCurrentState() is GameState.Gameplay or GameState.UI &&
                _sceneManager.GetCurrentScene() != null &&
                _scriptManager.GetNumberOfRunningScripts() == 0 &&
                _playerActorManager.IsPlayerInputEnabled() &&
                _playerActorManager.IsPlayerActorControlEnabled();
        }

        internal void EnableAutoSaveAfterSceneLoad()
        {
            if (!_isRestoring && !IsTitleReplayActive)
                IsAutoSaveEnabled = true;
        }

        public bool SaveGameStateToSlot(int slotIndex) => SaveGameStateToSlot(slotIndex, null, out _);

        internal bool SaveGameStateToSlot(int slotIndex, SaveSlotStore.SlotRevision expectedRevision, out bool slotChanged, RenderTexture currentView = null)
        {
            slotChanged = false;
            if (!IsManualSaveSlot(slotIndex) || !CanSave())
                return false;
            bool saved = CaptureAndWriteSlot(slotIndex, expectedRevision, out slotChanged, currentView);
            // A projected primary may fail full validation. Refresh the actual recovery source.
            if (slotChanged)
                GetSlotCardData(slotIndex);
            return saved;
        }

        private SaveSlotStore.AutoSaveWrite _autoSave;
        private NativeArchiveQueryLedger.PreparedPublication _autoPublication;
        private double _autoSaveStarted;

        private bool TryAutoSave()
        {
            if (_autoSave != null || _gameStateManager.GetCurrentState() != GameState.Gameplay || !CanCaptureSnapshot())
                return false;

            try
            {
                GameSaveSnapshot snapshot = CaptureSlotState(out var publication);
                var preview = new SaveScreenshot.AutoSavePreview(Pal3.WorldCamera);

                _autoSaveStarted = GameTimeProvider.Instance.RealTimeSinceStartup;
                _autoSave = new SaveSlotStore.AutoSaveWrite(_slots, snapshot, SaveSlotStore.AutoSaveSlots, preview.Finish);
                _autoPublication = publication;
                _sceneStateManager.NativeArchiveQueries.FinishPendingSave = FlushAutoSave;
                return true;
            }
            catch (Exception exception) when (IsSaveException(exception))
            {
                EngineLogger.LogWarning($"Unable to prepare automatic save: {exception.Message}");
                return false;
            }
        }

        internal void FlushAutoSave() => FinishAutoSave(wait: true);

        internal void FinishAutoSave(bool wait)
        {
            if (_autoSave == null)
                return;

            try
            {
                if (!_autoSave.Finish(ValidateSnapshotBatches, wait))
                    return;

                _lastAutoSaveTime = _autoSaveStarted;
                EngineLogger.Log($"Game state auto-saved to slot {_autoSave.Slot}");
            }
            catch (Exception exception)
            {
                // A failed worker must not break gameplay or consume the cooldown.
                EngineLogger.LogWarning($"Unable to save automatic slot: {exception.Message}");
            }

            // Opening the primary publishes native history even if a later
            // write fails. Keep that side effect and all Unity state on main.
            var write = _autoSave;
            var publication = _autoPublication;
            _autoSave = null;
            _autoPublication = null;
            _sceneStateManager.NativeArchiveQueries.FinishPendingSave = null;
            if (write.PrimaryOpened)
                publication?.Commit();
        }

        private bool CaptureAndWriteSlot(int slotIndex, SaveSlotStore.SlotRevision expectedRevision, out bool slotChanged, RenderTexture currentView)
        {
            slotChanged = false;
            try
            {
                GameSaveSnapshot snapshot = CaptureSlotSnapshot(out var publication, currentView);
                return WriteSlotSnapshot(_slots, slotIndex, snapshot, ValidateSnapshot, expectedRevision, out slotChanged,
                    onPrimaryOpened: publication == null ? null : publication.Commit);
            }
            catch (Exception exception) when (IsSaveException(exception))
            {
                EngineLogger.LogWarning($"Unable to save slot {slotIndex}: {exception.Message}");
                return false;
            }
        }

        internal static bool WriteSlotSnapshot(
            SaveSlotStore slots,
            int slotIndex,
            GameSaveSnapshot snapshot,
            Func<GameSaveSnapshot, bool> validate,
            SaveSlotStore.SlotRevision expectedRevision,
            out bool slotChanged,
            Action onPrimaryOpened = null)
        {
            bool allowOverwriteCorrupt = slotIndex == AutoSaveSlotIndex && expectedRevision == null;
            bool saved = slots.Write(
                slotIndex,
                snapshot,
                validate,
                expectedRevision: expectedRevision,
                allowOverwriteCorrupt: allowOverwriteCorrupt,
                onPrimaryOpened: onPrimaryOpened);
            slotChanged = !saved;
            return saved;
        }

        private GameSaveSnapshot CaptureSlotSnapshot(out NativeArchiveQueryLedger.PreparedPublication publication, RenderTexture currentView = null)
        {
            GameSaveSnapshot snapshot = CaptureSlotState(out publication);
            SaveScreenshot.CaptureSave(Pal3.WorldCamera, snapshot, currentView);
            return snapshot;
        }

        private GameSaveSnapshot CaptureSlotState(out NativeArchiveQueryLedger.PreparedPublication publication)
        {
            // Finish any earlier publication before sampling the current room.
            // Only copy the history that will actually be written.
            FlushAutoSave();
            GameSaveSnapshot snapshot = CaptureSnapshotCore();
            publication = _sceneManager.PrepareNativeArchiveQueryPublication();
            snapshot.NativeArchiveQueries = publication?.Capture() ?? _sceneStateManager.NativeArchiveQueries.Capture();
            return snapshot;
        }

        internal bool TryDeleteSlot(int slotIndex, SaveSlotStore.SlotRevision expectedRevision,
            out SaveSlotStore.DeleteOutcome outcome)
        {
            outcome = SaveSlotStore.DeleteOutcome.NotOccupied;
            if (SaveSlotStore.IsAutoSaveSlot(slotIndex) || _isRestoring || expectedRevision == null)
                return false;

            try
            {
#if PAL3A
                if (slotIndex == CompletionSaveSlotIndex && GetSlotCardData(slotIndex).CompletionSave)
                {
                    outcome = SaveSlotStore.DeleteOutcome.ProtectedCompletion;
                    return false;
                }
#endif
                outcome = _slots.Delete(slotIndex, ValidateSnapshot, expectedRevision);
                return outcome == SaveSlotStore.DeleteOutcome.Deleted;
            }
            catch (Exception exception) when (IsSaveException(exception))
            {
                EngineLogger.LogWarning($"Unable to delete slot {slotIndex}: {exception.Message}");
                outcome = SaveSlotStore.DeleteOutcome.Unverifiable;
                return false;
            }
        }

        internal bool TryLoadSlot(int slotIndex, SaveSlotStore.SlotRevision expectedRevision, Action onValidated,
            out bool slotChanged)
        {
            FlushAutoSave();
            slotChanged = false;
            if (_isRestoring || expectedRevision == null || !CanLoadFromCurrentLocation)
                return false;
#if PAL3A
            if (slotIndex == CompletionSaveSlotIndex)
            {
                var completion = GetSlotCardData(slotIndex);
                if (completion.CompletionSave)
                {
                    slotChanged = !expectedRevision.Matches(completion.Revision);
                    return false;
                }
            }
#endif

            var (snapshot, recoveredBackup, primaryChecksum, readBackup, changed) =
                _slots.ReadForLoad(slotIndex, ValidateSnapshot, expectedRevision);
            slotChanged = changed;
            if (changed)
                GetSlotCardData(slotIndex);
            if (snapshot == null)
                return false;
#if PAL3A
            if (snapshot.CompletionSave)
                return false;
#endif

            RestoreWithRecovery(snapshot, onValidated, OnRestored,
                readBackup == null ? null : ReadBackupAfterFailure, recoverOnRedirect: recoveredBackup,
                onRecoveryFailed: () => _slots.RecordRestoreFailure(slotIndex, expectedRevision, backupFailed: true));
            return true;

            void OnRestored()
            {
                if (recoveredBackup)
                {
                    _slots.RecordRestoreFailure(slotIndex, expectedRevision, backupFailed: false);
                    ReportBackupRecovered();
                }
                else
                {
                    _slots.ClearRestoreFailure(slotIndex);
                }
            }

            GameSaveSnapshot ReadBackupAfterFailure()
            {
                _slots.RecordRestoreFailure(slotIndex, expectedRevision, backupFailed: false);
                _slots.MarkPrimaryRestoreFailed(slotIndex, primaryChecksum);
                GameSaveSnapshot backup = readBackup();
#if PAL3A
                if (backup?.CompletionSave == true)
                    return null;
#endif
                return backup;
            }
        }

        internal int FirstFreeManualSlot() => _slots.FreeManualSlots().FirstOrDefault();

        internal static bool IsManualSaveSlot(int slot)
        {
            if (slot is < 1 or > SaveSlotStore.ManualSlotCount)
                return false;
#if PAL3A
            return slot != CompletionSaveSlotIndex;
#elif PAL3
            return true;
#endif
        }

        internal int OriginalImportGeneration => _loadGeneration;

        internal bool TryImportOriginalDocumentBytes(byte[] data, byte[] screenshot, int generation, Action onValidated,
            string archiveName = null) =>
            generation == _loadGeneration && TryRestoreOriginalSave(archiveName, () => data, onValidated,
                () => SaveScreenshot.IsValid(screenshot) ? screenshot : null);

        internal bool TryImportOriginalSave(string path, Action onValidated, string screenshotPath = null) =>
            TryRestoreOriginalSave(Path.GetFileName(path), () => SaveSlotStore.ReadBounded(path), onValidated,
                () => screenshotPath == null ? SaveScreenshot.ReadOriginalSidecar(path) : SaveScreenshot.ReadFile(screenshotPath));

        private bool TryRestoreOriginalSave(string archiveName, Func<byte[]> read, Action onValidated, Func<byte[]> readScreenshot)
        {
            if (_isRestoring || !CanLoadFromCurrentLocation)
                return false;

            GameSaveSnapshot snapshot;
            try
            {
                byte[] data = read();
#if PAL3A
                // The native completion ARC can also decode as a playable scene.
                // Use the same slot name as folder import before attempting a full restore.
                var completion = IsOriginalCompletionArchive(archiveName, data)
                    ? ParseOriginalCompletion(data) : _slots.ReadImportedCompletion(data);
                if (completion != null)
                {
                    var result = _slots.ImportOriginalBatch(Array.Empty<GameSaveSnapshot>(), ValidateSnapshot, new[] { completion });
                    PublishCompletionImport(result);
                    Pal3.Instance.Execute(new UIDisplayNoteCommand(result.Message));
                    return true;
                }
#endif
                snapshot = ReadImportSnapshot(data);
                snapshot.Screenshot = readScreenshot?.Invoke() ?? snapshot.Screenshot;
                if (!ValidateSnapshot(snapshot))
                    return false;
            }
            catch (Exception exception) when (IsSaveException(exception) || exception is KeyNotFoundException or AndroidJavaException)
            {
                EngineLogger.LogWarning($"Unable to import original save: {exception.Message}");
                return false;
            }

            if (_slots.ContainsOriginal(snapshot, ValidateSnapshot))
            {
#if PAL3
                // Retry the title unlocks without loading or rewriting the matching slot.
                ServiceLocator.Instance.Get<Settings.GameSettings>().Progress.MergeMiniGames(snapshot.TitleMiniGames);
#endif
                Pal3.Instance.Execute(new UIDisplayNoteCommand("此存档已导入，已跳过重复存档。"));
                return true;
            }
            if (FirstFreeManualSlot() == 0)
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand("存档槽不足：需要 1 个空闲槽位，当前只有 0 个。"));
                return true;
            }
            RestoreWithRecovery(snapshot, onValidated, () => PublishOriginalImport(snapshot), recoverOnRedirect: true);
            return true;
        }

        private GameSaveSnapshot ReadImportSnapshot(byte[] data)
        {
            if (OriginalSaveImporter.HasArchiveSignature(data))
                return OriginalSaveImporter.Read(data, _resources, _playerProgress);
            GameSaveSnapshot snapshot = SaveSlotStore.ReadImportedSnapshot(data, ValidateSnapshot);
            if (snapshot == null)
                throw new InvalidDataException("存档损坏、作品不匹配或版本不兼容。");
            return DetachOriginalArchive(snapshot);
        }

        private GameSaveSnapshot DetachOriginalArchive(GameSaveSnapshot snapshot)
        {
            // An edited or shared copy must not be mistaken for its source ARC.
            // Resolve old task row indices while the import revision is still available.
#if PAL3A
            snapshot = _taskManager.ResolveOriginalTasks(snapshot);
#endif
            snapshot.OriginalArchiveSha256 = null;
            snapshot.OriginalImportRevision = 0;
            return snapshot;
        }

        private void PublishOriginalImport(GameSaveSnapshot snapshot)
        {
#if PAL3
            ServiceLocator.Instance.Get<Settings.GameSettings>().Progress.MergeMiniGames(snapshot.TitleMiniGames);
#endif
            foreach (int slot in _slots.FreeManualSlots())
            {
                try
                {
                    if (_slots.Write(slot, snapshot, ValidateSnapshot, replaceExisting: false))
                    {
                        Pal3.Instance.Execute(new UIDisplayNoteCommand($"存档已导入存档位 {slot}"));
                        return;
                    }
                }
                catch (Exception exception) when (IsSaveException(exception))
                {
                    EngineLogger.LogWarning($"Unable to publish original save to slot {slot}: {exception.Message}");
                }
            }

            Pal3.Instance.Execute(new UIDisplayNoteCommand("存档进度已载入，无法写入手动存档"));
        }

        private GameSaveSnapshot CaptureSnapshot()
        {
            // A rollback snapshot preserves the last published history as-is.
            GameSaveSnapshot snapshot = CaptureSnapshotCore();
            snapshot.NativeArchiveQueries = _sceneStateManager.NativeArchiveQueries.Capture();
            return snapshot;
        }

        private GameSaveSnapshot CaptureSnapshotCore()
        {
            GameScene scene = _sceneManager.GetCurrentScene();
            scene?.CaptureNativeType17States();
#if PAL3A
            scene?.CaptureNativeChestStates();
            scene?.CaptureNativeWaterStates();
            // Cutscene exit can capture a snapshot before this frame's LateUpdate.
            if (scene != null)
                _taskManager.CapturePendingPictures(Pal3.WorldCamera);
#endif
            (string city, string room) = _sceneManager.CurrentSceneAddress;
            var result = new GameSaveSnapshot
            {
                // Some archive entries have a different name in their embedded SCN header.
                City = city.ToLowerInvariant(),
                Scene = room.ToLowerInvariant(),
                KeepSceneEntryObjectChanges = _keepSceneEntryObjectChanges,
                NativeType17Semantics = _sceneStateManager.NativeType17Semantics,
                Compatibility = _sceneStateManager.Compatibility,
                Player = _playerActorManager.GetPlayerActorId(),
                Formation = _teamManager.GetActorsInTeam().ToDictionary(
                    id => (int)id, id => (int)_teamManager.GetFormationPosition(id)),
                InactiveFormation = _teamManager.CaptureInactiveFormation(),
                Progress = _playerProgress.CaptureProgress(),
                Money = _inventoryManager.GetTotalMoney(),
                PlayTimeSeconds = _playTime.TotalSeconds,
                Battle = ServiceLocator.Instance.Get<BattleManager>().Progress.Capture(),
                Special = ServiceLocator.Instance.Get<GameSystems.Special.CraftingManager>().Capture(),
                Minimap = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().Capture(),
                Items = _inventoryManager.GetItemsInBagOrder().ToDictionary(item => item.Key, item => item.Value),
                Favor = new Dictionary<int, int>(_favorManager.GetAllActorFavorInfo()),
                Variables = _userVariableStore
                    .Where(entry => (entry.Key & ScriptConstants.GlobalVariableFlag) != 0)
                    .ToDictionary(entry => entry.Key, entry => entry.Value),
                MapRegions = new Dictionary<int, int>(_worldMapManager.GetRegionEnablementInfo()),
                World = _sceneStateManager.GetSceneObjectStateOverrides()
                    .Where(entry => entry.Value.ScriptMovementRecordEligible != false).Select(entry => new SavedSceneObject
                    {
                        City = entry.Key.cityName,
                        Scene = entry.Key.sceneName,
                        Id = entry.Key.objectId,
                        State = entry.Value.Copy(),
                    }).ToList(),
                Monsters = _sceneStateManager.CaptureMonsters().ToList(),
                ScriptMusic = _audioManager.CheckpointScriptMusic,
                ScriptMusicLoop = _audioManager.CheckpointScriptMusicLoop,
                AudioLevels = (float[])_savedAudioLevels?.Clone() ?? _audioManager.CaptureAudioLevels(),
                ScreenEffect = _postProcessManager.GetCurrentAppliedEffectMode(),
                RainActive = _postProcessManager.IsRainActive,
#if PAL3A
                SnowActive = _postProcessManager.IsSnowActive,
                WaterMagicActive = _sceneManager.IsWaterMagicActive,
                Fog = scene.CaptureFog(),
                NativeSceneData = _sceneStateManager.EarthOrb.Capture(),
                NativeStarData = (byte[])_nativeStarData?.Clone(),
                NativePal3Favor = (int[])_nativePal3Favor?.Clone(),
                NativeSwordAttackBonus = _nativeSwordAttackBonus,
                NativeProtectionTarget = _teamManager.ProtectionTarget,
                NativeTaskSeek = _taskManager.NativeTaskSeek,
                SelectedTaskId = _taskManager.SelectedTaskId,
                TaskOrder = _taskManager.GetTaskOrder(),
                TaskPictures = _taskManager.GetTaskPictures(),
                CompletedTaskSlots = _taskManager.GetCompletedTaskSlots(),
#endif
#if PAL3
                RoomBoxPositions = Scene.SceneObjects.PushableObject.CaptureRoomPositions(scene),
                NativeDivineTreeFlowersOpen = _sceneStateManager.NativeDivineTreeFlowersOpen,
                TitleMiniGames = ServiceLocator.Instance.Get<Settings.GameSettings>().Progress.StoryMiniGameUnlockMask,
                Pawnshop = ServiceLocator.Instance.Get<GameSystems.Special.PawnshopManager>().Capture(),
                Challenge = ServiceLocator.Instance.Get<GameSystems.Special.SceneChallengeManager>().Capture(),
                SnowActive = _postProcessManager.IsSnowActive,
                WaterMagicActive = _sceneManager.IsWaterMagicActive,
#endif
            };

            Vector3 rotation = _cameraManager.GetCameraTransform().EulerAngles;
#if PAL3A
            result.NativeThreePhaseCycle = _sceneStateManager.NativeThreePhase.CaptureCycle();
            result.NativeWater53Count = _sceneStateManager.NativeWater53.Capture();
            _cameraManager.CaptureLegacyCamera(result.Camera);
            if (_cameraManager.HorizontalDirectionConstraint is { } direction)
            {
                rotation = _cameraManager.GetUnconstrainedCameraEulerAngles();
                result.Camera.DirectionX = direction.x;
                result.Camera.DirectionZ = direction.z;
            }
#endif
            result.Camera.X = rotation.x;
            result.Camera.Y = rotation.y;
            result.Camera.Z = rotation.z;
            result.Camera.TransformOption = _cameraManager.GetCurrentAppliedDefaultTransformOption();
            float cameraDistance = _cameraManager.GetCheckpointDistance();
            result.Camera.Distance = cameraDistance > 0f ? cameraDistance : null;
            result.Camera.FieldOfView = _cameraManager.GetFieldOfView();
            result.Camera.GameBoxLookAt = _cameraManager.CaptureCheckpointFocus();

            foreach ((int id, IGameEntity entity) in scene.GetAllActorGameEntities())
            {
                GameActor actor = scene.GetActor(id);
                bool active = entity.GetComponent<ActorController>().IsActive;
                var state = new SavedSceneActor { Active = active };
                bool mainActor = actor.Info.Type == ActorType.MainActor &&
                    ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)id);
                if (mainActor)
                {
                    float scale = _sceneStateManager.GetMainActorScale(id).Target;
                    if (scale != 1f || HasLegacySmallForm(result, id))
                        state.Scale = scale;
                }
                // Native SetArcInfo restores non-HOLD poses even for temporarily inactive NPCs.
                // Actor 5 has a saved flying pose in both games, independent of visibility and follow mode.
                bool nativePose = mainActor || id == PetActorId || (actor.Info.Type != ActorType.MainActor &&
                    actor.Info.InitBehaviour != ActorBehaviourType.Hold);
                if (id == result.Player || nativePose ||
                    (active && actor.Info.InitBehaviour is ActorBehaviourType.None or ActorBehaviourType.Hold))
                {
                    var movement = entity.GetComponent<ActorMovementController>();
                    CapturePose(actor, movement, state);
                    // Unplaced actors may have a sentinel layer. Retain their position and heading.
                    if (id != result.Player && (state.Layer < 0 || state.Layer >= scene.GetTilemap().GetLayerCount()))
                        state.Layer = null;
                    if (id == PetActorId && id != result.Player)
                        state.Layer = movement.ArchivedPetLayer ?? state.Layer;
                }
                if (actor.IsScriptIdChanged())
                    state.Script = unchecked((int)actor.GetScriptId());
#if PAL3A
                if (actor.IsNoTurnChanged)
                    state.NoTurn = actor.NoTurn;
                state.WolfForm = id == (int)PlayerActorId.NanGongHuang && active &&
                    actor.Name == ActorConstants.NanGongHuangWolfModeActorName;
#endif
                result.Actors.Add(id, state);
            }

#if PAL3
            result.LongKuiMode = scene.GetActorGameEntity((int)PlayerActorId.LongKui)
                .GetComponent<LongKuiController>().GetCurrentMode();
            IGameEntity huaYing = scene.GetActorGameEntity((int)PlayerActorId.HuaYing);
            result.HuaYingMode = huaYing.GetComponent<HuaYingController>().GetCurrentMode();
            result.PetFollowing = huaYing.GetComponent<HuaYingController>().IsFollowingTarget;
#elif PAL3A
            result.LegacyFlowerToggled = ServiceLocator.Instance.Get<Pal3ALegacyCommandExecutor>().FlowerToggled;
            result.LegacyActorMode = scene.GetActorGameEntity((int)PlayerActorId.LeiYuanGe)
                .GetComponent<LongKuiController>().GetCurrentMode();
            var pet = scene.GetActorGameEntity((int)PlayerActorId.TaoZi);
            result.PetMode = pet.GetComponent<HuaYingController>().GetCurrentMode();
            result.PetFollowing = pet.GetComponent<HuaYingController>().IsFollowingTarget;
            result.GhostHunt = ServiceLocator.Instance.Get<GameSystems.MiniGames.GhostHuntingMiniGame>().Capture();
            result.Titles = ServiceLocator.Instance.Get<GameSystems.Special.TitleAchievementManager>().Capture();
            result.OpenedTasks = _taskManager.GetOpenedTaskIds();
            result.CompletedTasks = _taskManager.GetCompletedTaskIds();
            var combat = ServiceLocator.Instance.Get<BattleCoordinator>().ScriptState;
            result.CombatFlags = combat.Flags;
            result.LostHp = combat.LostHp;
            result.LostMp = combat.LostMp;
#endif
            return result;
        }

        private static void CapturePose(GameActor actor, ActorMovementController movement, SavedSceneActor state)
        {
            Vector3 position = movement.GetWorldPosition();
            int layer = movement.GetCurrentLayerIndex();
            state.Layer = layer;
            state.MonsterReturnPortal = movement.MonsterReturnPortal;
            state.X = position.x;
            state.Y = position.y;
            state.Z = position.z;
            state.Facing = movement.Transform.EulerAngles.y;
#if PAL3A
            float? nativeYaw = GamePlay.NativeMainActorPoseState.Process.Read(actor.Id).NativeYawDegrees;
            if (nativeYaw.HasValue && Quaternion.Angle(movement.Transform.Rotation,
                    Quaternion.Euler(0f, -nativeYaw.Value, 0f)) <= .001f)
                state.Facing = -nativeYaw.Value; // Same facing contract, preserves unwrapped raw degree.
#endif
            if (state.Active != true || !actor.CanReturnFromPursuit || state.MonsterReturnPortal.HasValue ||
                movement.HasScriptedMovement || movement.IsMovementInProgress())
                return;

            var gameplay = ServiceLocator.Instance.Get<GamePlay.PlayerGamePlayManager>();
            state.MonsterReturningHome = movement.IsOnSpawnLayer && gameplay.ShouldSaveMonsterReturn(actor.Id);
            if (!state.MonsterReturningHome && actor.CanWander &&
                gameplay.GetWanderCenter(actor.Id, position, layer) is Vector3 center &&
                (center.x != position.x || center.z != position.z))
                state.GameBoxWanderCenter = center.ToGameBoxPosition();
        }

        private bool ValidateSnapshot(GameSaveSnapshot save) => ValidateSnapshotBatches(save).All(valid => valid);

        // Reading SCN/NAV files stays on the resource thread. A late save can
        // span hundreds of rooms. Yield between batches for imports and auto saves,
        // while synchronous readers can drain the same iterator without waiting.
        private IEnumerable<bool> ValidateSnapshotBatches(GameSaveSnapshot save)
        {
            using var entries = ValidateSceneEntries(save).GetEnumerator();
            var budget = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                bool valid;
                try
                {
                    if (!entries.MoveNext())
                        yield break;
                    valid = entries.Current;
                }
                catch (Exception exception) when (IsSaveException(exception) || exception is KeyNotFoundException)
                {
                    EngineLogger.LogWarning($"Invalid saved scene: {exception.Message}");
                    valid = false;
                }

                if (!valid)
                {
                    yield return false;
                    yield break;
                }
                if (budget.ElapsedMilliseconds < 4)
                    continue;
                yield return true;
                budget.Restart();
            }
        }

        private async Task<bool> ValidateImportSnapshotAsync(GameSaveSnapshot save, Func<bool> canImport)
        {
            foreach (bool valid in ValidateSnapshotBatches(save))
            {
                if (!valid)
                    return false;
                await Task.Yield();
                if (!canImport())
                    return false;
            }
            return true;
        }

        internal static bool IsValidFormation(Dictionary<int, int> formation)
        {
            int occupied = 0;
            foreach (var pair in formation)
            {
                if (pair.Value is < 0 or > 5 ||
                    !ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)pair.Key))
                    return false;

                int slot = 1 << pair.Value;
                if ((occupied & slot) != 0)
                    return false;
                occupied |= slot;
            }
            return true;
        }

        private bool ValidateSnapshotState(GameSaveSnapshot save)
        {
            if (save == null || !GameSaveSnapshot.SupportsVersion(save.Version) ||
                save.NativeType17Semantics == false ||
                save.NativeType17Semantics == true && save.KeepSceneEntryObjectChanges != true ||
                (save.Battle != null && !save.Battle.IsValid()) ||
                (save.Special != null && !save.Special.IsValid()) ||
                (save.Minimap != null && !save.Minimap.IsValid()) ||
                !SaveScreenshot.IsValid(save.Screenshot) ||
#if PAL3A
                (save.NativeSceneData != null && save.NativeSceneData.Length != NativeEarthOrbState.FullSize &&
                    save.NativeSceneData.Length != NativeEarthOrbState.ShortSize) ||
                (save.NativeStarData != null && save.NativeStarData.Length != OriginalSaveImporter.StarDataSize) ||
                (save.NativePal3Favor != null && save.NativePal3Favor.Length != GameSystems.Favor.FavorManager.SlotCount) ||
                save.NativeSwordAttackBonus is < OriginalSaveImporter.DefaultSwordAttackBonus ||
                (save.Fog != null && !save.Fog.IsValid()) ||
                (save.GhostHunt != null && !save.GhostHunt.IsValid()) ||
                (save.Titles != null && !save.Titles.IsValid()) ||
#endif
                save.Game != GameSaveSnapshot.CurrentGame || !IsResourceName(save.City) || !IsResourceName(save.Scene) ||
                !Enum.IsDefined(typeof(PlayerActorId), save.Player) || save.Money < 0 ||
                !PlayTimeTracker.IsValid(save.PlayTimeSeconds) ||
                (save.AudioLevels != null && (save.AudioLevels.Length != 3 ||
                    save.AudioLevels.Any(level => !(level is >= 0f and <= 1f)))) ||
                (save.InactiveFormation != null && save.InactiveFormation.Any(entry =>
                    entry.Value is < 0 or > 5 || save.Formation.ContainsKey(entry.Key) ||
                    !ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)entry.Key))) ||
                !save.Actors.TryGetValue(save.Player, out SavedSceneActor leader) ||
                leader is not { Active: true, Layer: not null, X: not null, Y: not null, Z: not null, Facing: not null } ||
                !IsValidFormation(save.Formation) ||
                save.Progress.Any(entry => !_playerProgress.IsValidProgress(entry.Key, entry.Value)) ||
                save.Variables.Keys.Any(id => (id & ScriptConstants.GlobalVariableFlag) == 0) ||
                save.Items.Any(entry => entry.Key <= 0 || entry.Value <= 0 ||
                    !_inventoryManager.TryGetItemInfo(entry.Key, out _)) ||
                save.Favor.Keys.Any(actor => !_favorManager.GetAllActorFavorInfo().ContainsKey(actor)) ||
                save.MapRegions.Any(region => region.Key < 0 || region.Key >= WorldMapConstants.WorldMapRegions.Length ||
                    region.Value is < 0 or > 2) ||
                save.Camera.TransformOption is < 0 or > 3 ||
                !Finite(save.Camera.X) || !Finite(save.Camera.Y) || !Finite(save.Camera.Z) ||
                (save.Camera.GameBoxLookAt is { } focus && (!Finite(focus.X) || !Finite(focus.Y) || !Finite(focus.Z))) ||
                !Finite(save.Camera.Distance) || save.Camera.Distance is <= 0f ||
                !Finite(save.Camera.FieldOfView) || save.Camera.FieldOfView is <= 0f or >= 180f ||
                save.ScreenEffect is < -1 or > 1 ||
                save.ScriptMusicLoop < -1 ||
                (string.IsNullOrEmpty(save.ScriptMusic) ? save.ScriptMusicLoop != 0 : !IsResourceName(save.ScriptMusic)))
                return false;

            if (save.NativeArchiveQueries != null && !save.NativeArchiveQueries.IsValid())
                return false;
            if (!LegacySaveCompatibilityPolicy.TrySelect(save, out _))
                return false;

#if PAL3
            if (save.TitleMiniGames is < 0 or > 7 || (save.Challenge != null && !save.Challenge.IsValid()) ||
                (save.Pawnshop != null && (!save.Pawnshop.IsValid() ||
                save.Pawnshop.Stock.Values.SelectMany(stock => stock).Any(id => !_inventoryManager.TryGetItemInfo(id, out _)))) ||
                save.LongKuiMode is < 0 or > 1 || save.HuaYingMode is < 0 or > 2)
                return false;
#elif PAL3A
            if (save.World == null || !save.NativeWater53Count.HasValue &&
                (save.World.Any(item => item?.State?.NativeWaterRecord != null) ||
                 save.NativeArchiveQueries?.Scenes.Any(scene => scene.Records.Any(record => record.Type == 53 && record.RuntimeRecord != null)) == true))
                return false;
            if (!ValidateNativeThreePhaseWorldPolicy(save) ||
                save.LegacyActorMode is < 0 or > 1 || save.PetMode is < 0 or > 2 || save.CombatFlags is < 0 or > 31 || save.LostHp < 0 || save.LostMp < 0 ||
                !Finite(save.Camera.DirectionX) || !Finite(save.Camera.DirectionZ) ||
                (save.Camera.Legacy != null && !save.Camera.Legacy.IsValid()) ||
                save.Camera.DirectionX.HasValue != save.Camera.DirectionZ.HasValue ||
                (save.Camera.DirectionX is { } x && save.Camera.DirectionZ is { } z &&
                    MathF.Abs(x) + MathF.Abs(z) <= 0.000001f) ||
                (save.TaskOrder != null && !AreTaskIdsValid(save.TaskOrder)) ||
                (save.CompletedTaskSlots != null && (!AreTaskIdsValid(save.CompletedTaskSlots) ||
                    save.TaskOrder == null || save.CompletedTaskSlots.Except(save.TaskOrder).Any())) ||
                (save.SelectedTaskId is { } selected && (string.IsNullOrWhiteSpace(selected) || selected.Length > 64)) ||
                !AreTaskIdsValid(save.OpenedTasks) || !AreTaskIdsValid(save.CompletedTasks))
                return false;
#endif

            ScnFile scene = _resources.GetGameResourceFile<ScnFile>(
                FileConstants.GetScnFileVirtualPath(save.City, save.Scene));
            NavFile navigation = _resources.GetGameResourceFile<NavFile>(
                FileConstants.GetNavFileVirtualPath(scene.SceneInfo.CityName, scene.SceneInfo.Model));
            _resources.GetGameResourceFile<SceFile>(FileConstants.GetSceneSceFileVirtualPath(save.City));

            var actorIds = new HashSet<int>(scene.NpcInfos.Select(npc => (int)npc.Id));
            actorIds.UnionWith(Enum.GetValues(typeof(PlayerActorId)).Cast<PlayerActorId>().Select(id => (int)id));
#if PAL3A
            actorIds.UnionWith(Enum.GetValues(typeof(FengYaSongActorId)).Cast<FengYaSongActorId>().Select(id => (int)id));
#endif
            var map = new Tilemap(navigation);
            if (save.Actors.Any(item => !actorIds.Contains(item.Key) || item.Value == null ||
                !IsValidActor(item.Key, item.Value, navigation.Layers.Length, save.Player) ||
                !IsValidMonsterMovement(item.Key, item.Value, scene.NpcInfos, map)))
                return false;
            if (!map.TryGetTile(new Vector3(leader.X.Value, leader.Y.Value, leader.Z.Value), leader.Layer.Value, out _))
                return false;

#if PAL3
            if (save.Version == GameSaveSnapshot.RoomBoxVersion && save.RoomBoxPositions == null)
                return false;
            if (save.RoomBoxPositions != null)
            {
                foreach (var (id, position) in save.RoomBoxPositions)
                {
                    if (!Finite(position.X) || !Finite(position.Y) || !Finite(position.Z) ||
                        !Array.Exists(scene.ObjectInfos, info => info.Id == id &&
                            Scene.SceneObjects.PushableObject.IsRoomBox(info) &&
                            MathF.Abs(position.Y - info.GameBoxPosition.Y) < .1f &&
                            // 0.90 allowed box centres on the first ring. The stricter actor
                            // clearance applies to new steps, not to previously saved box positions.
                            map.TryGetTile(position.ToUnityPosition(), info.LayerIndex, out var tile) && tile.HasGround()))
                        return false;
                }
            }
#endif
            return save.World != null && save.Monsters != null;
        }

        private IEnumerable<bool> ValidateSceneEntries(GameSaveSnapshot save)
        {
            yield return ValidateSnapshotState(save);
            bool nativeType17 = save.NativeType17Semantics == true;
            var ids = new HashSet<(string, string, int)>();
            foreach (SavedSceneObject item in save.World)
            {
                if (item == null || !IsResourceName(item.City) || !IsResourceName(item.Scene) ||
                    !ids.Add((item.City.ToLowerInvariant(), item.Scene.ToLowerInvariant(), item.Id)) ||
                    item.State == null || !Finite(item.State.GameBoxYRotation) ||
                    (item.State.GameBoxPosition is { } position &&
                        (!Finite(position.X) || !Finite(position.Y) || !Finite(position.Z))))
                {
                    yield return false;
                    yield break;
                }

                ScnFile scene = _resources.GetGameResourceFile<ScnFile>(
                    FileConstants.GetScnFileVirtualPath(item.City, item.Scene));
                int objectIndex = Array.FindIndex(scene.ObjectInfos, info => info.Id == item.Id);
                if (objectIndex < 0 ||
                    item.State.HasNativeType17State && !nativeType17 ||
                    nativeType17 && scene.ObjectInfos[objectIndex].Type == SceneObjectType.StaticOrAnimated &&
                        !item.State.HasNativeType17State ||
                    !ValidateObjectState(scene, scene.ObjectInfos[objectIndex], item.State))
                {
                    yield return false;
                    yield break;
                }
                yield return true;
            }

            ids.Clear();
            foreach (SavedSceneMonster item in save.Monsters)
            {
                if (item == null || !IsResourceName(item.City) || !IsResourceName(item.Scene) ||
                    !ids.Add((item.City.ToLowerInvariant(), item.Scene.ToLowerInvariant(), item.Id)))
                {
                    yield return false;
                    yield break;
                }

                ScnFile scene = _resources.GetGameResourceFile<ScnFile>(
                    FileConstants.GetScnFileVirtualPath(item.City, item.Scene));
                if (!Array.Exists(scene.NpcInfos, npc => npc.Id == item.Id &&
                        npc.Type == ActorType.CombatNpc && npc.MonsterCanRespawn == 0))
                {
                    yield return false;
                    yield break;
                }
                yield return true;
            }
        }

        private bool ValidateObjectState(ScnFile scene, ScnObjectInfo info, SceneObjectStateOverride state)
        {
            if (!Finite(state.GameBoxXRotation))
                return false;
            if (state.RewardCollected && info.Type != SceneObjectType.Collectable
#if PAL3
                && info.Type != SceneObjectType.Chest
#endif
                )
                return false;
            if (state.NativeCarrierAtEnd.HasValue &&
                (info.Type != SceneObjectType.MovableCarrier || info.GetParameterValue(0) == 1f))
                return false;
            if (state.HasNativeType17State &&
                (info.Type != SceneObjectType.StaticOrAnimated ||
                 state.NativeType17Record is not { } nativeType17 || !nativeType17.IsValid() ||
                 state.ScriptMovementRecordEligible != true || !state.ScriptActivated.HasValue ||
                 !state.ScriptMoved.HasValue || !state.IsActivated.HasValue ||
                 !state.GameBoxPosition.HasValue || !state.GameBoxXRotation.HasValue ||
                 !state.GameBoxYRotation.HasValue || !state.SwitchState.HasValue ||
                 !state.TimesCount.HasValue || !state.LayerIndex.HasValue ||
                 !SceneStateManager.IsNativeType17ArchiveEligible(state.ApplyOverrides(info))))
                return false;
#if PAL3
            if (state.HasNativeType17State && state.StoryAnimationStarted.HasValue)
                return false;
#elif PAL3A
            if (state.HasNativeType17State &&
                (!state.GameBoxZRotation.HasValue || !Finite(state.GameBoxZRotation) ||
                 state.ScriptMovementSpecialState.HasValue))
                return false;
#endif
            if (state.LiftingPlatformNonBlocking.HasValue && info.Type != SceneObjectType.LiftingPlatform)
                return false;

            if (state.LayerIndex is { } layer)
            {
                NavFile nav = _resources.GetGameResourceFile<NavFile>(
                    FileConstants.GetNavFileVirtualPath(scene.SceneInfo.CityName, scene.SceneInfo.Model));
                if (layer >= nav.Layers.Length)
                    return false;
            }

#if PAL3
            if (state.RareChestCompleted.HasValue && info.Type != SceneObjectType.RareChest)
                return false;
            if (state.RareChestFailures is { } failures && (info.Type != SceneObjectType.RareChest || failures is < 0 or > 3))
                return false;
            if (state.StoryAnimationStarted.HasValue &&
                (info.Type != SceneObjectType.StaticOrAnimated || info.Parameters[1] == 0 ||
                    !info.Name.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase)))
                return false;

            return state.BidirectionalPushableObjectState is not { } direction ||
                (direction is >= -1 and <= 1 && info.Type == SceneObjectType.Pushable && info.Parameters[0] == 2);
#elif PAL3A
            bool nativeThreePhase = state.HasNativeThreePhaseState;
            if (nativeThreePhase &&
                (info.Type is not (SceneObjectType.ThreePhaseBridge or SceneObjectType.ThreePhaseSwitch) ||
                 state.NativeThreePhaseRecord is not { } record || !record.IsValid() ||
                 state.ScriptMovementRecordEligible != true || !state.ScriptMovementSpecialState.HasValue ||
                 !state.GameBoxPosition.HasValue || !state.GameBoxXRotation.HasValue ||
                 !state.GameBoxYRotation.HasValue || !state.GameBoxZRotation.HasValue ||
                 !state.SwitchState.HasValue || !state.TimesCount.HasValue || !state.LayerIndex.HasValue ||
                 !state.ScriptMoved.HasValue ||
                 state.ThreePhaseSwitchPreviousState.HasValue || state.ThreePhaseSwitchCurrentState.HasValue ||
                 info.Type == SceneObjectType.ThreePhaseBridge &&
                     (!state.NativeThreePhaseStoredRect.HasValue || !state.ThreePhaseBridgeMotionOrigin.HasValue) ||
                 info.Type == SceneObjectType.ThreePhaseSwitch &&
                     (state.NativeThreePhaseStoredRect.HasValue || state.ThreePhaseBridgeMotionOrigin.HasValue)))
                return false;
            bool nativeRoad = state.HasNativeRoadState;
            if (nativeRoad && (info.Type != SceneObjectType.RoadElevatorOrBlocker ||
                !state.HasCompleteNativeRoadState || state.ScriptMovementRecordEligible == false ||
                state.InteractionAnimationCompleted == true &&
                !info.Name.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase)))
                return false;
            if (state.ScriptMovementSpecialState is { } specialState &&
                !(info.Type == SceneObjectType.Shakeable ||
                  (info.Type == SceneObjectType.LiftingPlatform && specialState <= 3) ||
                  (info.Type == SceneObjectType.RoadElevatorOrBlocker && nativeRoad) || nativeThreePhase))
                return false;
            bool statefulDoor = info.Type == SceneObjectType.Door && info.GetParameterValue(1) != 0f;
            if ((state.DoorInteractionCount.HasValue || state.DoorInteractionState.HasValue ||
                 state.DoorSubState.HasValue || state.DoorNonBlocking.HasValue) && !statefulDoor)
                return false;
            if (!Finite(state.GameBoxXRotation) || !Finite(state.GameBoxZRotation) ||
                (state.InteractionCount != 0 || state.InteractionState != 0) &&
                !SceneObjectStateOverride.HasInteractionCounter(info.Type) ||
                state.InteractionAnimationCompleted.HasValue && !statefulDoor && !nativeRoad &&
                !SceneObjectStateOverride.HasInteractionAnimation(info))
                return false;
            if (state.NativeWaterRecord is { } water &&
                (!water.IsValid() || (int)water.Info.Type != 53 || water.Info.Id != info.Id || water.Info.Type != info.Type ||
                 state.ScriptMovementRecordEligible != true || state.NativeChestRecord != null || state.NativeType17Record != null ||
                 state.NativeThreePhaseRecord != null || state.ScriptMovementSpecialState.HasValue ||
                 state.LayerIndex != water.Info.LayerIndex || state.ScriptMoved != water.Info.ScriptMoved ||
                 state.ScriptActivated != water.Info.ScriptActivated || state.SwitchState != water.Info.SwitchState ||
                 state.TimesCount != water.Info.Times || state.IsActivated != (water.Info.InitActive != 0) ||
                 state.GameBoxPosition != water.Info.GameBoxPosition ||
                 state.GameBoxXRotation != water.Info.GameBoxXRotation || state.GameBoxYRotation != water.Info.GameBoxYRotation ||
                 state.GameBoxZRotation != water.Info.GameBoxZRotation))
                return false;
            if (state.NativeChestRecord is { } chest &&
                (!chest.IsValid() || chest.Info.Id != info.Id || chest.Info.Type != info.Type ||
                 state.ScriptMovementRecordEligible != true || state.ScriptMovementSpecialState.HasValue ||
                 state.LayerIndex != chest.Info.LayerIndex || state.ScriptMoved != chest.Info.ScriptMoved ||
                 state.ScriptActivated != chest.Info.ScriptActivated || state.SwitchState != chest.Info.SwitchState ||
                 state.TimesCount != chest.Info.Times || state.IsActivated != (chest.Info.InitActive != 0) ||
                 state.GameBoxPosition != chest.Info.GameBoxPosition ||
                 state.GameBoxXRotation != chest.Info.GameBoxXRotation || state.GameBoxYRotation != chest.Info.GameBoxYRotation ||
                 state.GameBoxZRotation != chest.Info.GameBoxZRotation ||
                 state.ChestState != chest.SubState))
                return false;
            if (state.ChestState.HasValue && info.Type is not (SceneObjectType.Chest or SceneObjectType.RareChest))
                return false;

            if (state.RoadMechanismInteractionCount is { } count &&
                (info.Type != SceneObjectType.RoadElevatorOrBlocker || !nativeRoad && count < 0))
                return false;

            if (state.ThreePhaseBridgeMotionOrigin is { } origin &&
                (info.Type != SceneObjectType.ThreePhaseBridge ||
                    !Finite(origin.X) || !Finite(origin.Y) || !Finite(origin.Z)))
                return false;

            if (!state.ThreePhaseSwitchPreviousState.HasValue && !state.ThreePhaseSwitchCurrentState.HasValue)
                return true;

            return info.Type == SceneObjectType.ThreePhaseSwitch &&
                state.ThreePhaseSwitchPreviousState is >= -1 and <= 1 &&
                state.ThreePhaseSwitchCurrentState is >= -1 and <= 1;
#endif
        }

#if PAL3A
        private static bool ValidateNativeThreePhaseWorldPolicy(GameSaveSnapshot save)
        {
            if (save.NativeThreePhaseCycle is < -1 or > 3 || save.World == null ||
                save.NativeThreePhaseCycle.HasValue && save.KeepSceneEntryObjectChanges != true)
                return false;

            foreach (SavedSceneObject item in save.World)
            {
                if (item?.State is not { } state)
                    continue; // The ordinary world validator rejects missing rows.
                if (!save.NativeThreePhaseCycle.HasValue && state.HasNativeThreePhaseState)
                    return false;
                if (save.NativeThreePhaseCycle.HasValue && !state.HasNativeThreePhaseState &&
                    (state.ThreePhaseSwitchPreviousState.HasValue || state.ThreePhaseSwitchCurrentState.HasValue ||
                     state.ThreePhaseBridgeMotionOrigin.HasValue))
                    return false;
            }
            return true;
        }
#endif

        private bool IsValidMonsterMovement(int id, SavedSceneActor actor, ScnNpcInfo[] npcs, Tilemap map)
        {
            if (!actor.HasMonsterReturn && !actor.GameBoxWanderCenter.HasValue)
                return true;
            if (actor.Layer is not int layer || !actor.X.HasValue)
                return false;
            int index = Array.FindIndex(npcs, npc => npc.Id == id && npc.Type == ActorType.CombatNpc);
            if (index < 0)
                return false;
            if (actor.MonsterReturnPortal is int portal)
                return map.HasPortalPair(portal) && !actor.MonsterReturningHome && !actor.GameBoxWanderCenter.HasValue;
            if (actor.Active != true)
                return false;
            if (actor.GameBoxWanderCenter is not { } center)
                return true;

            var npc = npcs[index];
            if (actor.MonsterReturningHome || !Finite(center.X) || !Finite(center.Y) || !Finite(center.Z) ||
                npc.MonsterIds == null || !_resources.GetCombatActorInfos().TryGetValue(
                    (int)Array.Find(npc.MonsterIds, value => value != 0), out var monster))
                return false;
            var point = center.ToUnityPosition();
            float radius = GamePlay.PlayerGamePlayManager.MonsterWanderRadius(monster.MoveRangeLevel);
            // Only the horizontal patrol circle matters on a slope.
            point.y = 0f;
            return map.TryGetTile(point, layer, out _) &&
                Vector3.Distance(point, new Vector3(actor.X.Value, 0f, actor.Z.Value)) <= radius + .001f;
        }

        private static bool IsValidActor(int id, SavedSceneActor actor, int layerCount, int player) =>
#if PAL3A
            (!actor.WolfForm || (id == (int)PlayerActorId.NanGongHuang && actor.Active == true)) &&
#endif
            (!actor.Scale.HasValue || (Finite(actor.Scale) &&
                ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)id))) &&
            (actor.Layer is not { } layer || (layer >= 0 && layer < layerCount) ||
                (id == PetActorId && id != player && layer == 1 && layerCount == 1)) &&
            actor.X.HasValue == actor.Z.HasValue &&
            Finite(actor.X) && Finite(actor.Y) && Finite(actor.Z) && Finite(actor.Facing);

#if PAL3A
        private static bool AreTaskIdsValid(string[] tasks) =>
            tasks.All(id => !string.IsNullOrWhiteSpace(id) && id.Length <= 64) &&
            tasks.Distinct(StringComparer.Ordinal).Count() == tasks.Length;
#endif

        private static bool HasLegacySmallForm(GameSaveSnapshot snapshot, int actorId)
        {
#if PAL3
            return false;
#elif PAL3A
            return actorId == (int)PlayerActorId.WangPengXu &&
                snapshot.Variables.GetValueOrDefault(ScriptConstants.MainStoryVariableId) is 41300 or 41400;
#endif
        }

        internal static bool IsResourceName(string name) =>
            name is { Length: > 0 and <= 64 } && name.All(character =>
                character is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_' or '-');

        private static bool Finite(float? value) =>
            !value.HasValue || (!float.IsNaN(value.Value) && !float.IsInfinity(value.Value));

        private static bool IsSaveException(Exception exception) =>
            exception is IOException or InvalidDataException or UnauthorizedAccessException or
                JsonException or ArgumentException or FormatException or OverflowException;

        private void RestoreWithRecovery(GameSaveSnapshot snapshot, Action onValidated, Action onRestored,
            Func<GameSaveSnapshot> readBackup = null, bool recoverOnRedirect = false, Action onRecoveryFailed = null)
        {
            LegacySaveCompatibility compatibilityBefore = _sceneStateManager.Compatibility;
            bool? nativeType17Before = _sceneStateManager.NativeType17Semantics;
            var nativeArchiveBefore = _sceneStateManager.NativeArchiveQueries.Capture();
#if PAL3A
            var nativeThreePhaseBefore = _sceneStateManager.NativeThreePhase.CaptureMemento();
            int? nativeWater53Before = _sceneStateManager.NativeWater53.CaptureMemento();
            var titleProgressBefore = ServiceLocator.Instance.Get<GameSystems.Special.TitleAchievementManager>().Capture();
            var nativePosesBefore = GamePlay.NativeMainActorPoseState.Process.CaptureForIsolation();
#endif
            GameSaveSnapshot previous = null;
            if (CanCaptureSnapshot())
            {
                // Preserve the playable checkpoint before closing the in-game menu.
                try
                {
                    previous = CaptureSnapshot();
                    if (!ValidateSnapshot(previous))
                        previous = null;
                }
                catch (Exception exception) when (IsSaveException(exception))
                {
                    EngineLogger.LogWarning($"Unable to capture existing progress before loading: {exception.Message}");
                }
            }

            // Closing a service menu can synchronously resume Gameplay. Own
            // the load before that notification can autosave the old world.
            int handoffGeneration = _loadGeneration;
            _isRestoring = true;
            try
            {
                onValidated();
            }
            catch
            {
                if (_loadGeneration == handoffGeneration)
                    EndRestore(handoffGeneration);
                throw;
            }
            // A callback may explicitly reset or replace the pending load.
            // That newer generation owns all subsequent state and recovery.
            if (_loadGeneration != handoffGeneration)
                return;
            Restore(snapshot, onRestored, () =>
            {
                RestoreNativeProcessBeforeRecovery();
                if (readBackup?.Invoke() is { } backup)
                    Restore(backup, ReportBackupRecovered, RecoverPrevious, RecoverPrevious);
                else
                    RecoverPrevious();
            }, recoverOnRedirect ? RecoverPrevious : null);

            void RecoverPrevious()
            {
                onRecoveryFailed?.Invoke();
                RestoreNativeProcessBeforeRecovery();
                if (previous != null)
                {
                    Restore(previous, () =>
                        {
#if PAL3A
                            GamePlay.NativeMainActorPoseState.Process.RestoreForIsolation(nativePosesBefore);
#endif
                            Pal3.Instance.Execute(new UIDisplayNoteCommand("读取失败，已恢复读取前的进度"));
                        },
                        ReturnAfterFailure, ReturnAfterFailure);
                }
                else
                {
                    ReturnAfterFailure();
                }
            }

            void ReturnAfterFailure()
            {
                RestoreNativeProcessBeforeRecovery();
                ReturnToTitleAfterLoadFailure();
            }

            void RestoreNativeProcessBeforeRecovery()
            {
                _sceneStateManager.RestoreCompatibility(compatibilityBefore);
                _sceneStateManager.RestoreNativeType17Semantics(nativeType17Before);
#if PAL3A
                // Success commits implicitly, including the normal redirect
                // path which intentionally does not invoke onRestored.
                _sceneStateManager.NativeThreePhase.RestoreMemento(nativeThreePhaseBefore);
                _sceneStateManager.NativeWater53.RestoreMemento(nativeWater53Before);
                ServiceLocator.Instance.Get<GameSystems.Special.TitleAchievementManager>().Restore(titleProgressBefore);
                GamePlay.NativeMainActorPoseState.Process.RestoreForIsolation(nativePosesBefore);
#endif
                _sceneStateManager.NativeArchiveQueries.Restore(nativeArchiveBefore);
            }
        }

        private static void ReportBackupRecovered() =>
            Pal3.Instance.Execute(new UIDisplayNoteCommand("主存档读取失败，已恢复上一次有效存档"));

        private static void ReturnToTitleAfterLoadFailure()
        {
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            Pal3.Instance.Execute(new UIDisplayNoteCommand("存档场景加载失败"));
        }

        private void Restore(GameSaveSnapshot snapshot, Action onRestored, Action onFailed, Action onSceneRedirected = null)
        {
            Pal3.Instance.Execute(new ResetGameStateCommand());
            _keepSceneEntryObjectChanges = snapshot.KeepSceneEntryObjectChanges == true;
            _isRestoring = true;
            int generation = _loadGeneration;
            _gameStateManager.TryGoToState(GameState.Cutscene);
            _gameStateManager.AddGamePlayStateLocker(_loadLocker);

            bool completedSynchronously = false;
            try
            {
                // World policy is selected once, before scene creation. The
                // progress-only path also runs after entry and must not change it.
                if (!LegacySaveCompatibilityPolicy.TrySelect(snapshot, out LegacySaveCompatibility compatibility))
                    throw new InvalidDataException("Invalid save compatibility policy.");
                _sceneStateManager.RestoreCompatibility(compatibility);
                _sceneStateManager.RestoreNativeType17Semantics(snapshot.NativeType17Semantics);
#if PAL3A
                // Publish once before scene creation/postArchive. General
                // progression is also reapplied after entry initialization.
                _sceneStateManager.NativeThreePhase.RestoreCycle(snapshot.NativeThreePhaseCycle);
                // Entry can redirect to another room and skip RestorePresentation.
                // Publish only the shared enum here. The fog itself is room-local.
                _sceneStateManager.NativeFogFalloff = snapshot.Fog?.NativeFalloff ?? 0;
                // Full loads install misc368 once, before Create/OnLoad. Entry
                // actions may advance it; progress reapplication must not rewind it.
                _sceneStateManager.NativeWater53.Restore(snapshot.NativeWater53Count);
#endif
                // Install archive history once, before entry scripts. Later
                // progress/override reapplication must not undo new publications.
                _sceneStateManager.NativeArchiveQueries.Restore(snapshot.NativeArchiveQueries);
                foreach (PlayerActorId actor in ActorConstants.MainActorCombatActorIdMap.Keys)
                {
                    int id = (int)actor;
                    float? scale = snapshot.Actors.GetValueOrDefault(id)?.Scale;
                    if (scale.HasValue || HasLegacySmallForm(snapshot, id))
                        _sceneStateManager.RestoreMainActorScale(id, scale ?? 0.3f);
                }
                RestoreProgressState(snapshot);
                _sceneStateManager.RestoreOverrides(snapshot.World);
                _sceneStateManager.RestoreMonsters(snapshot.Monsters);
                RestoreCheckpointMusic(snapshot);
                Pal3.Instance.Execute(new EffectSetScreenEffectCommand(snapshot.ScreenEffect));
                Pal3.Instance.Execute(new CameraSetInitialStateOnNextSceneLoadCommand(
                    snapshot.Camera.X, snapshot.Camera.Y, snapshot.Camera.Z, snapshot.Camera.TransformOption));

#if PAL3
                _sceneManager.Execute(new EffectShowWaterMagicCommand(snapshot.WaterMagicActive ? 1 : 0));
#endif
#if PAL3A
                GameScene scene = _sceneManager.LoadScene(snapshot.City, snapshot.Scene, saveCurrentScene: false, restoreCheckpointObjects: true);
#elif PAL3
                GameScene scene = _sceneManager.LoadScene(snapshot.City, snapshot.Scene, saveCurrentScene: false,
                    restoreCheckpointObjects: _keepSceneEntryObjectChanges);
#endif
                if (snapshot.KeepSceneEntryObjectChanges != true)
                {
                    _legacyObjectOwnershipScene = scene;
                    _legacyObjectOwnership = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>()
                        .CaptureLegacyObjectOwnership(scene);
                }
                if (_scriptManager.GetNumberOfRunningScripts() == 0)
                    completedSynchronously = FinishRestore(snapshot, scene, generation, onSceneRedirected);
                else
                {
                    _sceneInitializationFailed = exception => HandleRestoreFailure(generation, exception, onFailed);
                    Pal3.Instance.StartCoroutine(WaitForSceneInitialization(snapshot, scene, generation, onRestored, onFailed, onSceneRedirected));
                }
            }
            catch (Exception exception)
            {
                HandleRestoreFailure(generation, exception, onFailed);
                return;
            }

            if (completedSynchronously)
                CompleteRestore(snapshot, onRestored);
        }

        private void RestoreProgressState(GameSaveSnapshot snapshot)
        {
            // Restore these before LoadScene. Creating the master flower or
            // entering an Earth Orb room can consume an override. FinishRestore
            // replays only the core progression so that consumption survives.
#if PAL3
            _sceneStateManager.NativeDivineTreeFlowersOpen = snapshot.NativeDivineTreeFlowersOpen;
#elif PAL3A
            _sceneStateManager.EarthOrb.Restore(snapshot.NativeSceneData);
#endif
            RestoreProgressStateCore(snapshot, restoreMinimap: true);
        }

        private void RestoreProgressStateCore(GameSaveSnapshot snapshot, bool restoreMinimap)
        {
            _playTime.Restore(snapshot.PlayTimeSeconds);
            if (restoreMinimap)
                ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().Restore(snapshot.Minimap);
            _userVariableStore.RestoreGlobals(snapshot.Variables);
#if PAL3A
            // Older builds gave item 6649 without running Q09 script 3014.
            // Entry 6007 exposes the pickup at stage 1, but 1021 requires
            // stage 2 AND the item. Never rewind later stages or infer a
            // pickup from visibility alone. Do not mutate the source slot.
            if (snapshot.Variables.TryGetValue(0x800F, out int pickupStage) && pickupStage == 1 &&
                snapshot.Items.GetValueOrDefault(6649) > 0 &&
                snapshot.World.Any(item => item.Id == 3 && item.City.Equals("q09", StringComparison.OrdinalIgnoreCase) &&
                    item.Scene.Equals("sn01c", StringComparison.OrdinalIgnoreCase) &&
                    item.State is { TimesCount: 0, RewardCollected: false }))
                _userVariableStore.Set(0x800F, 2);
#endif
            _teamManager.RestoreParty(snapshot.Formation, snapshot.InactiveFormation);
            _savedAudioLevels = (float[])snapshot.AudioLevels?.Clone();
#if PAL3A
            _nativeStarData = (byte[])snapshot.NativeStarData?.Clone();
            _nativePal3Favor = (int[])snapshot.NativePal3Favor?.Clone();
            _nativeSwordAttackBonus = snapshot.NativeSwordAttackBonus;
            _teamManager.ProtectionTarget = snapshot.NativeProtectionTarget;
#endif
            _playerProgress.RestoreProgress(snapshot.Progress);
            _inventoryManager.RestoreInventory(snapshot.Money, snapshot.Items);
            ServiceLocator.Instance.Get<BattleManager>().Progress.Restore(snapshot.Battle ?? new SavedBattleProgress(), recalculateAttributes: false);
            ServiceLocator.Instance.Get<GameSystems.Special.CraftingManager>().Restore(ResolveSpecialState(snapshot));
            _favorManager.RestoreFavor(snapshot.Favor);
            _postProcessManager.Execute(new SceneEnableRainCommand(snapshot.RainActive ? 1 : 0));
            _worldMapManager.RestoreRegionEnablement(snapshot.MapRegions);
#if PAL3
            ServiceLocator.Instance.Get<Settings.GameSettings>().Progress.RestoreStoryMiniGames(snapshot.TitleMiniGames);
            ServiceLocator.Instance.Get<GameSystems.Special.PawnshopManager>().Restore(snapshot.Pawnshop);
            ServiceLocator.Instance.Get<GameSystems.Special.SceneChallengeManager>().Restore(snapshot.Challenge);
#endif

#if PAL3A
            ServiceLocator.Instance.Get<GameSystems.Special.TitleAchievementManager>().Restore(snapshot.Titles);
            ServiceLocator.Instance.Get<Pal3ALegacyCommandExecutor>().FlowerToggled = snapshot.LegacyFlowerToggled;
            var tasks = _taskManager.ResolveOriginalTasks(snapshot);
            _taskManager.RestoreTasks(tasks.OpenedTasks, tasks.CompletedTasks,
                tasks.SelectedTaskId, tasks.NativeTaskSeek, tasks.TaskOrder, tasks.CompletedTaskSlots, tasks.TaskPictures);
            ServiceLocator.Instance.Get<GameSystems.MiniGames.GhostHuntingMiniGame>().Restore(
                snapshot.GhostHunt, tasks.CompletedTasks.Contains("041"));
            ServiceLocator.Instance.Get<BattleCoordinator>().ScriptState.Restore(
                snapshot.CombatFlags, snapshot.LostHp, snapshot.LostMp);
#endif
        }

        internal static GameSystems.Special.SpecialGameplayState ResolveSpecialState(GameSaveSnapshot snapshot)
        {
            GameSystems.Special.SpecialGameplayState special = snapshot.Special;
#if PAL3
            if (special == null)
            {
                // Earlier v2 checkpoints lack both flags. The original story unlocks purification
                // at 40100 and sword travel in Q11 script 1001 at 111000.
                int story = snapshot.Variables.GetValueOrDefault(ScriptConstants.MainStoryVariableId);
                special = new GameSystems.Special.SpecialGameplayState
                {
                    SwordPurifyingEnabled = story >= 40100,
                    SwordSkillEnabled = story >= 111000,
                    SwordFacesKnown = snapshot.Battle?.MagicSword?.PurificationCount is null or 0,
                };
            }
#endif
            return special;
        }

        private IEnumerator WaitForSceneInitialization(GameSaveSnapshot snapshot, GameScene scene,
            int generation, Action onRestored, Action onFailed, Action onSceneRedirected)
        {
            while (generation == _loadGeneration && _scriptManager.GetNumberOfRunningScripts() != 0)
                yield return null;

            bool completed;
            try
            {
                completed = FinishRestore(snapshot, scene, generation, onSceneRedirected);
            }
            catch (Exception exception)
            {
                HandleRestoreFailure(generation, exception, onFailed);
                yield break;
            }

            if (completed)
                CompleteRestore(snapshot, onRestored);
        }

        internal bool TryRecoverFromSceneInitializationFailure(Exception exception)
        {
            if (_sceneInitializationFailed == null)
                return false;

            _sceneInitializationFailed(exception);
            return true;
        }

        private void HandleRestoreFailure(int generation, Exception exception, Action onFailed)
        {
            if (generation != _loadGeneration)
                return;

            EndRestore(generation);
            EngineLogger.LogWarning($"Unable to restore saved scene: {exception}");
            onFailed();
        }

        private bool FinishRestore(GameSaveSnapshot snapshot, GameScene scene, int generation, Action onSceneRedirected)
        {
            if (generation != _loadGeneration)
                return false;

            try
            {
                // A post-load listener can synchronously redirect before LoadScene returns.
                // Its return value then already points at the destination scene.
                (string city, string room) = _sceneManager.CurrentSceneAddress;
                if (!ReferenceEquals(scene, _sceneManager.GetCurrentScene()) ||
                    !string.Equals(city, snapshot.City, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(room, snapshot.Scene, StringComparison.OrdinalIgnoreCase))
                {
                    EndRestore(generation);
                    if (onSceneRedirected != null)
                    {
                        onSceneRedirected();
                        return false;
                    }

                    if (_sceneManager.GetCurrentScene() != null)
                    {
#if PAL3
                        // A normal entry redirect commits the new story without CompleteRestore.
                        ServiceLocator.Instance.Get<Settings.GameSettings>().Progress.MergeMiniGames(snapshot.TitleMiniGames);
#endif
                        if (_gameStateManager.GetCurrentState() == GameState.Cutscene)
                        {
                            Pal3.Instance.Execute(ActorEnablePlayerControlCommand.ForBindingOnly(_playerActorManager.GetPlayerActorId()));
                            Pal3.Instance.Execute(new CameraFadeInCommand());
                            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                        }
                        IsAutoSaveEnabled = true;
                    }
                    return false;
                }

                // Entry scripts reconstruct map-local behavior. The checkpoint owns progression.
                RestoreProgressStateCore(snapshot, restoreMinimap: false);
                if (snapshot.KeepSceneEntryObjectChanges != true)
                    RestoreWorldState(snapshot, scene);
                _sceneStateManager.RestoreMonsters(snapshot.Monsters);
                Pal3.Instance.Execute(ActorEnablePlayerControlCommand.ForBindingOnly(snapshot.Player));
#if PAL3
                Pal3.Instance.Execute(new LongKuiSwitchModeCommand(snapshot.LongKuiMode));
                Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(snapshot.HuaYingMode));
#elif PAL3A
                Pal3.Instance.Execute(new LongKuiSwitchModeCommand(snapshot.LegacyActorMode));
                Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(snapshot.PetMode));
#endif
                foreach ((int actor, SavedSceneActor state) in snapshot.Actors)
                    RestoreActor(scene, actor, state);
#if PAL3
                Scene.SceneObjects.PushableObject.RestoreRoomPositions(scene, snapshot.Player, snapshot.RoomBoxPositions);
                if (scene.GetSceneInfo().Is("m17", "7"))
                {
                    UnityEngine.Physics.SyncTransforms();
                    foreach (var obj in scene.GetAllSceneObjects().Values)
                        if (obj is Scene.SceneObjects.LiftingPlatformObject lift)
                            lift.RestoreLegacyRiderLayer(scene, snapshot.Player);
                }
#elif PAL3A
                foreach (var obj in scene.GetAllSceneObjects().Values)
                {
                    if (obj is Scene.SceneObjects.LiftingPlatformObject lift)
                        lift.RestoreLegacyRiderLayer(scene, snapshot.Player);
                    else if (obj is Scene.SceneObjects.RoadElevatorOrBlockerObject { IsPanguDrop: true } drop)
                        drop.ClearDropLanding(scene);
                }
#endif
                if (snapshot.PetFollowing is { } following)
                    scene.GetActorGameEntity(PetActorId).GetComponent<HuaYingController>().RestoreFollowing(following);
                // Rebuild minimap fog only after world state, saved leader binding, and final actor positions are restored.
                ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().Restore(snapshot.Minimap);
                RestorePresentation(snapshot, scene);
                // Entry scripts run before the final progress copy and leader binding.
                _playerProgress.PrepareFieldAttributes(snapshot.Player);
                Pal3.Instance.Execute(new CameraFadeInCommand());
                return true;
            }
            finally
            {
                EndRestore(generation);
            }
        }

        private void CompleteRestore(GameSaveSnapshot snapshot, Action onRestored)
        {
#if PAL3
            ServiceLocator.Instance.Get<Settings.GameSettings>().Progress.MergeMiniGames(snapshot.TitleMiniGames);
#endif
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            IsAutoSaveEnabled = true;
            onRestored?.Invoke();
        }

        // Apply the same cue before scene creation and after entry scripts.
        private void RestoreCheckpointMusic(GameSaveSnapshot snapshot)
        {
            string cue = snapshot.ScriptMusic ?? string.Empty;
            int loop = snapshot.ScriptMusicLoop;
#if PAL3A
            if (Audio.AudioManager.IsStaleWindMusic(snapshot.City, snapshot.Scene, cue, loop))
                cue = string.Empty;
#endif
            if (!string.Equals(_audioManager.CheckpointScriptMusic ?? string.Empty, cue, StringComparison.OrdinalIgnoreCase) ||
                _audioManager.CheckpointScriptMusicLoop != loop)
                _audioManager.RestoreScriptMusic(cue, loop);
        }

        private void RestorePresentation(GameSaveSnapshot snapshot, GameScene scene)
        {
            RestoreCheckpointMusic(snapshot);

            if (_postProcessManager.GetCurrentAppliedEffectMode() != snapshot.ScreenEffect)
            {
                Pal3.Instance.Execute(new EffectSetScreenEffectCommand(-1));
                if (snapshot.ScreenEffect != -1)
                    Pal3.Instance.Execute(new EffectSetScreenEffectCommand(snapshot.ScreenEffect));
            }

            Vector3 rotation = new(snapshot.Camera.X, snapshot.Camera.Y, snapshot.Camera.Z);
            _cameraManager.RestoreCheckpointView(scene.GetActorGameEntity(snapshot.Player).Transform.Position,
                rotation, snapshot.Camera.TransformOption, snapshot.Camera.Distance, snapshot.Camera.FieldOfView);
#if PAL3
            _sceneManager.Execute(new EffectShowWaterMagicCommand(snapshot.WaterMagicActive ? 1 : 0));
#elif PAL3A
            if (snapshot.WaterMagicActive is { } waterMagic)
                _sceneManager.Execute(new EffectShowWaterMagicCommand(waterMagic ? 1 : 0));
            scene.RestoreFog(snapshot.Fog);
            if (snapshot.Camera.DirectionX is { } x && snapshot.Camera.DirectionZ is { } z)
            {
                GameBoxVector3 direction = new Vector3(x, 0f, z).ToGameBoxPosition();
                Pal3.Instance.Execute(new CameraSetHorizontalDirectionCommand(0, 0, direction.X, direction.Z));
            }
            else
            {
                Pal3.Instance.Execute(new CameraResetHorizontalDirectionCommand());
            }
            _cameraManager.RestoreLegacyCamera(snapshot.Camera);
#endif
            _cameraManager.RestoreCheckpointFocus(snapshot.Camera.GameBoxLookAt);
        }

        private void RestoreWorldState(GameSaveSnapshot snapshot, GameScene scene)
        {
            // Map entry scripts can change persistent objects as part of an ordinary arrival.
            // Apply the checkpoint again and rebuild only the objects whose overrides drifted.
            ScnSceneInfo info = scene.GetSceneInfo();
            var live = RoomOverrides();
            _sceneStateManager.RestoreOverrides(snapshot.World);
#if PAL3A
            // Older slots reapply the pre-entry World list here, undoing any
            // Earth Orb reset. Reconsume the saved rows against that same list
            // before comparing poses, leaving unrelated rooms pending.
            if (snapshot.NativeSceneData != null)
            {
                _sceneStateManager.EarthOrb.Restore(snapshot.NativeSceneData);
                _sceneStateManager.ApplyEarthOrbReset(info, scene.GetAuthoredNativeObjects());
            }
#endif
            var saved = RoomOverrides();

            Dictionary<int, SceneObjectStateOverride> RoomOverrides() =>
                _sceneStateManager.GetSceneObjectStateOverrides()
                    .Where(item => info.Is(item.Key.cityName, item.Key.sceneName))
                    .ToDictionary(item => item.Key.objectId, item => item.Value);

            int[] drift = saved.Keys.Union(live.Keys).Where(id => saved.GetValueOrDefault(id) != live.GetValueOrDefault(id)).ToArray();
            foreach (int id in drift)
#if PAL3A
                scene.RestoreObjectState(id, restoreCheckpointObjects: true);
#elif PAL3
                scene.RestoreObjectState(id);
#endif
            if (ReferenceEquals(scene, _legacyObjectOwnershipScene) && _legacyObjectOwnership is { } checkpoint)
            {
                _legacyObjectOwnership = null;
                _legacyObjectOwnershipScene = null;
                var ownership = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>();
                try
                {
                    ownership.RestoreLegacyObjectOwnership(scene, checkpoint, drift);
                }
                finally
                {
                    ownership.DiscardLegacyObjectOwnership(scene, checkpoint);
                }
            }
#if PAL3
            // Replaying a legacy checkpoint can replace the lift or its handle
            // after scene creation. Rebind the final pair and its map ownership.
            foreach (var obj in scene.GetAllSceneObjects().Values)
            {
                if (obj is Scene.SceneObjects.SwitchObject control &&
                    (drift.Contains(control.ObjectInfo.Id) || drift.Contains(control.ObjectInfo.LinkedObjectId)) &&
                    scene.GetSceneObject(control.ObjectInfo.LinkedObjectId) is Scene.SceneObjects.LiftingPlatformObject lift &&
                    lift.IsControlledBy(control))
                    lift.BindPlatformObjects(scene, ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>());
            }
#endif
        }

        private static void RestoreActor(GameScene scene, int id, SavedSceneActor state)
        {
#if PAL3
            // Old arrival animations hid companions after the entry script.
            // Keep the entry pose only when the scene still assigns the event.
            if (state.Active == false && (scene.IsGuchengAltarCompanion(id) ||
                state.Script == 1253 && scene.IsLongKuiAtDeyangWell(id) ||
                scene.IsAnxiEventCompanion(id) && state.Script == scene.GetActor(id).GetScriptId()))
                return;
#endif
            IGameEntity entity = scene.GetActorGameEntity(id);
            ActorMovementController patrol = null;
            if (state.Layer.HasValue || state.X.HasValue || state.Y.HasValue)
            {
                var movement = entity.GetComponent<ActorMovementController>();
                movement.CancelMovement();
                if (state.Layer is { } layer)
                {
                    if (id == PetActorId)
                        movement.RestorePetLayer(layer);
                    else
                        movement.SetNavLayer(layer);
                }

                Vector3 position = entity.Transform.Position;
                position = new Vector3(state.X ?? position.x, state.Y ?? position.y, state.Z ?? position.z);
                position = movement.RestoreSavedPosition(position);
                movement.RestoreMonsterReturnPortal(state.MonsterReturnPortal);
                entity.Transform.Position = position;
                // A recovery onto a bank or back to spawn invalidates the
                // saved heading as evidence of progress along the route.
                if (state.Active == true && state.Facing.HasValue && state.X == position.x && state.Z == position.z)
                    patrol = movement;
            }

            // Activating a patrol starts its authored route from the restored position.
            if (state.Active is { } active)
                Pal3.Instance.Execute(new ActorActivateCommand(id, active ? 1 : 0));
#if PAL3A
            if (state.Facing is { } facing)
            {
                entity.Transform.Rotation = Quaternion.Euler(0f, facing, 0f);
                // SetArc restores heading, but deliberately retains process Y.
                GamePlay.NativeMainActorPoseState.Process.SetNativeYaw(id, -facing, compatible: true);
            }
#elif PAL3
            if (state.Facing is { } facing)
                entity.Transform.Rotation = Quaternion.Euler(0f, facing, 0f);
#endif
            if (state.HasMonsterReturn && scene.GetActor(id).CanReturnFromPursuit &&
                entity.GetComponent<ActorMovementController>() is { } returning &&
                (returning.MonsterReturnPortal.HasValue || state.MonsterReturningHome && returning.IsOnSpawnLayer))
            {
                // Activation can restart an authored patrol before its owner
                // has reached home. Resume the interrupted return first.
                if (returning.IsFollowingAuthoredPatrol)
                    returning.CancelMovement();
                var animation = entity.GetComponent<ActorActionController>();
                animation.AdoptFieldMonsterWalkIfWalking();
                animation.StopFieldMonsterWalk();
                if (state.MonsterReturningHome)
                    ServiceLocator.Instance.Get<GamePlay.PlayerGamePlayManager>().RestoreMonsterReturn(id);
            }
            else if (state.GameBoxWanderCenter is { } center && scene.GetActor(id).CanWander &&
                patrol != null && patrol.GetCurrentLayerIndex() == state.Layer)
            {
                ServiceLocator.Instance.Get<GamePlay.PlayerGamePlayManager>().RestoreWanderCenter(
                    id, center.ToUnityPosition(), entity.Transform.Position, patrol.GetCurrentLayerIndex());
            }
            else
                patrol?.RestorePatrolProgress();

            if (state.Script is { } script)
                scene.GetActor(id).ChangeScriptId(unchecked((uint)script));
#if PAL3A
            if (state.NoTurn is { } noTurn)
                scene.GetActor(id).SetNoTurn(noTurn);
            if (state.WolfForm)
            {
                GameActor actor = scene.GetActor(id);
                actor.ChangeName(ActorConstants.NanGongHuangWolfModeActorName);
                entity.GetComponent<ActorActionController>().PerformAction(actor.GetIdleAction(), overwrite: true);
            }
#endif
        }

        private void EndRestore(int generation)
        {
            if (generation != _loadGeneration)
                return;

            if (_legacyObjectOwnership is { } checkpoint)
                ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>()
                    .DiscardLegacyObjectOwnership(_legacyObjectOwnershipScene, checkpoint);
            _legacyObjectOwnership = null;
            _legacyObjectOwnershipScene = null;
            _isRestoring = false;
            _sceneInitializationFailed = null;
            _gameStateManager.RemoveGamePlayStateLocker(_loadLocker);
        }

        public void Execute(ResetGameStateCommand command)
        {
            FlushAutoSave();
            EndRestore(_loadGeneration);
            _loadGeneration++;
            _keepSceneEntryObjectChanges = true;
            IsAutoSaveEnabled = false;
            _playTime.Reset();
            _savedAudioLevels = null;
#if PAL3
            ServiceLocator.GetExisting<Settings.GameSettings>()?.Progress.RestoreStoryMiniGames(null);
#elif PAL3A
            _nativeStarData = null;
            _nativePal3Favor = null;
            _nativeSwordAttackBonus = null;
#endif
        }
    }
}
