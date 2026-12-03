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
        private readonly Guid _loadLocker = Guid.NewGuid();
        private readonly PlayTimeTracker _playTime = new();
        private int _loadGeneration;
        private bool _isRestoring;
        private Action<Exception> _sceneInitializationFailed;

        internal bool IsRestoring => _isRestoring;

        internal double PlayTimeSeconds => _playTime.TotalSeconds;

        internal void TickPlayTime(float deltaTime, bool isActivePlay)
        {
            _playTime.Tick(deltaTime, isActivePlay);
        }

        public bool SaveSlotExists(int slotIndex) => _slots.GetVisibleSlotPath(slotIndex) != null;

        public DateTime GetSaveSlotLastWriteTime(int slotIndex) =>
            File.GetLastWriteTime(_slots.GetVisibleSlotPath(slotIndex) ?? _slots.GetSlotPath(slotIndex));

        internal readonly struct SavedPartyMemberPreview
        {
            internal readonly int ActorId;
            internal readonly int Level;

            internal SavedPartyMemberPreview(int actorId, int level)
            {
                ActorId = actorId;
                Level = level;
            }
        }

        internal readonly struct SaveSlotCardData
        {
            internal readonly int Slot;
            internal readonly SaveSlotStore.SlotRevision Revision;
            internal readonly bool Readable;
            internal readonly bool RecoveredBackup;
            internal readonly string Location;
            internal readonly int Money;
            internal readonly DateTime Modified;
            internal readonly int LeaderActorId;
            internal readonly int? LeaderLevel;
            internal readonly SavedPartyMemberPreview[] Party;

            internal SaveSlotCardData(
                int slot,
                SaveSlotStore.SlotRevision revision,
                bool readable,
                bool recoveredBackup,
                string location,
                int money,
                DateTime modified,
                int leaderActorId,
                int? leaderLevel,
                SavedPartyMemberPreview[] party)
            {
                Slot = slot;
                Revision = revision;
                Readable = readable;
                RecoveredBackup = recoveredBackup;
                Location = location;
                Money = money;
                Modified = modified;
                LeaderActorId = leaderActorId;
                LeaderLevel = leaderLevel;
                Party = party ?? Array.Empty<SavedPartyMemberPreview>();
            }
        }

        internal (SaveSlotStore.SlotRevision Revision, (string Location, int? Level, DateTime Modified, bool Backup)? Preview)
            GetSlotPreview(int slot)
        {
            SaveSlotCardData card = GetSlotCardData(slot);
            if (!card.Readable)
                return (card.Revision, null);

            return (card.Revision, (card.Location, card.LeaderLevel, card.Modified, card.RecoveredBackup));
        }

        internal SaveSlotCardData GetSlotCardData(int slot)
        {
            var (revision, snapshot, modified, backup) = _slots.ReadPreview(slot, ValidateSnapshot);
            return BuildSlotCardData(slot, revision, snapshot, modified, backup,
                actorId => _playerProgress.CreateInitialProgress(actorId).Level);
        }

        internal static SaveSlotCardData BuildSlotCardData(
            int slot,
            SaveSlotStore.SlotRevision revision,
            GameSaveSnapshot snapshot,
            DateTime modified,
            bool recoveredBackup,
            Func<int, int> defaultLevelResolver)
        {
            if (snapshot == null)
            {
                return new SaveSlotCardData(slot, revision, readable: false, recoveredBackup: false,
                    location: null, money: 0, modified: default, leaderActorId: -1, leaderLevel: null,
                    party: Array.Empty<SavedPartyMemberPreview>());
            }

            string location = SceneConstants.SceneCpkNameInfos.FirstOrDefault(scene =>
                string.Equals(scene.cpkName, snapshot.City + ".cpk", StringComparison.OrdinalIgnoreCase)).sceneName
                ?? $"{snapshot.City}/{snapshot.Scene}";

            int? leaderLevel = ResolveSavedActorLevel(snapshot, snapshot.Player, defaultLevelResolver);

            var members = new List<SavedPartyMemberPreview>(5);
            if (snapshot.Formation != null)
            {
                foreach (int actorId in snapshot.Formation.Keys
                    .Where(id => ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)id))
                    .OrderBy(id => id))
                {
                    if (members.Count >= 5)
                        break;

                    int level = ResolveSavedActorLevel(snapshot, actorId, defaultLevelResolver) ?? 1;
                    members.Add(new SavedPartyMemberPreview(actorId, level));
                }
            }

            if (members.Count == 0 && ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)snapshot.Player))
            {
                members.Add(new SavedPartyMemberPreview(snapshot.Player, leaderLevel ?? 1));
            }

            return new SaveSlotCardData(
                slot,
                revision,
                readable: true,
                recoveredBackup: recoveredBackup,
                location: location,
                money: snapshot.Money,
                modified: modified,
                leaderActorId: snapshot.Player,
                leaderLevel: leaderLevel,
                party: members.ToArray());
        }

        private static int? ResolveSavedActorLevel(
            GameSaveSnapshot snapshot,
            int actorId,
            Func<int, int> defaultLevelResolver)
        {
            if (snapshot.Progress != null && snapshot.Progress.TryGetValue(actorId, out var progress))
                return progress.Level;

            if (defaultLevelResolver != null &&
                ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)actorId))
                return defaultLevelResolver(actorId);

            return null;
        }

        internal bool NativeSystemSaveEnabled
        {
            get; set;
        }

        internal bool IsTitleReplayActive
        {
            get; set;
        }

        // The native PAL3 PgUp route can enter Save even when the m02
        // interior button is disabled. Keep that page permission separate
        // from SeekToSaveLoad, which also permits scripted UI entry.
        internal bool NativeSaveShortcutEnabled
        {
            get; set;
        }

        internal bool CanSave()
        {
            if (NativeSystemSaveEnabled && !_isRestoring && _sceneManager.GetCurrentScene() != null &&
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
            if (!_isRestoring)
                IsAutoSaveEnabled = true;
        }

        public bool SaveGameStateToSlot(int slotIndex) => SaveGameStateToSlot(slotIndex, null, out _);

        internal bool SaveGameStateToSlot(int slotIndex, SaveSlotStore.SlotRevision expectedRevision, out bool slotChanged)
        {
            slotChanged = false;
            if (!CanSave())
                return false;

            try
            {
                GameSaveSnapshot snapshot = CaptureSnapshot();
                return WriteSlotSnapshot(_slots, slotIndex, snapshot, ValidateSnapshot, expectedRevision, out slotChanged);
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
            out bool slotChanged)
        {
            bool allowOverwriteCorrupt = slotIndex == AutoSaveSlotIndex && expectedRevision == null;
            bool saved = slots.Write(
                slotIndex,
                snapshot,
                validate,
                expectedRevision: expectedRevision,
                allowOverwriteCorrupt: allowOverwriteCorrupt);
            slotChanged = !saved;
            return saved;
        }

        internal bool TryDeleteSlot(int slotIndex, SaveSlotStore.SlotRevision expectedRevision,
            out SaveSlotStore.DeleteOutcome outcome)
        {
            outcome = SaveSlotStore.DeleteOutcome.NotOccupied;
            if (_isRestoring || expectedRevision == null)
                return false;

            try
            {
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
            slotChanged = false;
            if (_isRestoring)
                return false;

            var (snapshot, recoveredBackup, primaryChecksum, readBackup, changed) =
                _slots.ReadForLoad(slotIndex, ValidateSnapshot, expectedRevision);
            slotChanged = changed;
            if (snapshot == null)
                return false;

            RestoreWithRecovery(snapshot, onValidated, recoveredBackup ? ReportBackupRecovered : null,
                readBackup == null ? null : ReadBackupAfterFailure, recoverOnRedirect: recoveredBackup);
            return true;

            GameSaveSnapshot ReadBackupAfterFailure()
            {
                _slots.MarkPrimaryRestoreFailed(slotIndex, primaryChecksum);
                return readBackup();
            }
        }

        internal bool HasFreeManualSlot() => Enumerable.Range(1, SaveSlotStore.ManualSlotCount)
            .Any(slot => !SaveSlotExists(slot));

        internal bool TryImportOriginalSave(string path, Action onValidated) =>
            TryRestoreOriginalSave(() => SaveSlotStore.ReadBounded(path), onValidated);

        private bool TryRestoreOriginalSave(Func<byte[]> read, Action onValidated)
        {
            if (_isRestoring || !HasFreeManualSlot())
                return false;

            GameSaveSnapshot snapshot;
            try
            {
                snapshot = OriginalSaveImporter.Read(read(), _resources, _playerProgress);
                if (!ValidateSnapshot(snapshot))
                    return false;
            }
            catch (Exception exception) when (IsSaveException(exception) || exception is KeyNotFoundException or AndroidJavaException)
            {
                EngineLogger.LogWarning($"Unable to import original save: {exception.Message}");
                return false;
            }

            RestoreWithRecovery(snapshot, onValidated, () => PublishOriginalImport(snapshot), recoverOnRedirect: true);
            return true;
        }

#if !UNITY_EDITOR && UNITY_ANDROID
        internal IEnumerator ImportOriginalSafSave(string path, Func<bool> ownsMenu, Action onValidated, Action onRejected)
        {
            if (_isRestoring || !HasFreeManualSlot())
            {
                onRejected();
                yield break;
            }

            AndroidJavaObject resolver = null;
            try
            {
                // Resolve the app's context on the Unity thread before handing work to JNI.
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                resolver = activity?.Call<AndroidJavaObject>("getContentResolver");
            }
            catch (AndroidJavaException exception)
            {
                EngineLogger.LogWarning($"Unable to access Android documents: {exception.Message}");
            }

            if (resolver == null)
            {
                onRejected();
                yield break;
            }

            int generation = _loadGeneration;
            var read = System.Threading.Tasks.Task.Run<(byte[] Data, Exception Error)>(() =>
            {
                try
                {
                    return (ReadOriginalSafSave(resolver, path), null);
                }
                catch (Exception exception)
                {
                    return (null, exception);
                }
            });
            yield return new WaitUntil(() => read.IsCompleted || generation != _loadGeneration || !ownsMenu());

            if (generation != _loadGeneration || !ownsMenu())
                yield break;

            (byte[] data, Exception error) = read.Result;
            if (error != null)
                EngineLogger.LogWarning($"Unable to read original save: {error.GetBaseException().Message}");

            if (data == null || !TryRestoreOriginalSave(() => data, onValidated))
                onRejected();
        }

        private static byte[] ReadOriginalSafSave(AndroidJavaObject resolver, string path)
        {
            bool attached = AndroidJNI.AttachCurrentThread() == 0;
            try
            {
                using var ownedResolver = resolver;
                if (!attached)
                    throw new IOException("Unable to attach the Android save reader.");

                using var uriClass = new AndroidJavaClass("android.net.Uri");
                using var uri = uriClass.CallStatic<AndroidJavaObject>("parse", path);
                using var input = ownedResolver.Call<AndroidJavaObject>("openInputStream", uri);
                if (input == null)
                    throw new IOException("Unable to open the selected Android document.");

                IntPtr javaBuffer = IntPtr.Zero;
                try
                {
                    IntPtr readMethod = AndroidJNI.GetMethodID(input.GetRawClass(), "read", "([BII)I");
                    CheckSafReadException();
                    javaBuffer = AndroidJNI.NewSByteArray(SaveSlotStore.ReadBufferSize);
                    CheckSafReadException();

                    // Pass a Java-owned byte array so InputStream.read can write into it.
                    var arguments = new jvalue[3];
                    arguments[0].l = javaBuffer;
                    return SaveSlotStore.ReadBounded((buffer, count) =>
                    {
                        arguments[2].i = count;
                        int read = AndroidJNI.CallIntMethod(input.GetRawObject(), readMethod, arguments);
                        CheckSafReadException();
                        if (read <= 0)
                            return 0;

                        var chunk = AndroidJNI.FromSByteArray(javaBuffer);
                        CheckSafReadException();
                        Buffer.BlockCopy(chunk, 0, buffer, 0, read);
                        return read;
                    });
                }
                finally
                {
                    if (javaBuffer != IntPtr.Zero)
                        AndroidJNI.DeleteLocalRef(javaBuffer);
                    input.Call("close");
                }
            }
            finally
            {
                if (attached)
                    AndroidJNI.DetachCurrentThread();
            }
        }

        private static void CheckSafReadException()
        {
            IntPtr exception = AndroidJNI.ExceptionOccurred();
            if (exception == IntPtr.Zero)
                return;

            AndroidJNI.ExceptionClear();
            AndroidJNI.DeleteLocalRef(exception);
            throw new IOException("Unable to read the selected Android document.");
        }
#endif

        private void PublishOriginalImport(GameSaveSnapshot snapshot)
        {
            for (int slot = 1; slot <= SaveSlotStore.ManualSlotCount; slot++)
            {
                if (SaveSlotExists(slot))
                    continue;

                try
                {
                    if (_slots.Write(slot, snapshot, ValidateSnapshot, replaceExisting: false))
                    {
                        Pal3.Instance.Execute(new UIDisplayNoteCommand($"原版存档已导入存档位 {slot}"));
                        return;
                    }
                }
                catch (Exception exception) when (IsSaveException(exception))
                {
                    EngineLogger.LogWarning($"Unable to publish original save to slot {slot}: {exception.Message}");
                }
            }

            Pal3.Instance.Execute(new UIDisplayNoteCommand("原版进度已载入，无法写入手动存档"));
        }

        private GameSaveSnapshot CaptureSnapshot()
        {
            GameScene scene = _sceneManager.GetCurrentScene();
            (string city, string room) = _sceneManager.CurrentSceneAddress;
            var result = new GameSaveSnapshot
            {
                // Some archive entries have a different name in their embedded SCN header.
                City = city.ToLowerInvariant(),
                Scene = room.ToLowerInvariant(),
                Player = _playerActorManager.GetPlayerActorId(),
                Formation = _teamManager.GetActorsInTeam().ToDictionary(
                    id => (int)id, id => (int)_teamManager.GetFormationPosition(id)),
                Progress = _playerProgress.CaptureProgress(),
                Money = _inventoryManager.GetTotalMoney(),
                PlayTimeSeconds = _playTime.TotalSeconds,
                Battle = ServiceLocator.Instance.Get<BattleManager>().Progress.Capture(),
                Special = ServiceLocator.Instance.Get<GameSystems.Special.CraftingManager>().Capture(),
                Items = _inventoryManager.GetAllItems().ToDictionary(item => item.Key, item => item.Value),
                Favor = new Dictionary<int, int>(_favorManager.GetAllActorFavorInfo()),
                Variables = _userVariableStore
                    .Where(entry => (entry.Key & ScriptConstants.GlobalVariableFlag) != 0)
                    .ToDictionary(entry => entry.Key, entry => entry.Value),
                MapRegions = new Dictionary<int, int>(_worldMapManager.GetRegionEnablementInfo()),
                World = _sceneStateManager.GetSceneObjectStateOverrides().Select(entry => new SavedSceneObject
                {
                    City = entry.Key.cityName,
                    Scene = entry.Key.sceneName,
                    Id = entry.Key.objectId,
                    State = entry.Value.Copy(),
                }).ToList(),
                Monsters = _sceneStateManager.CaptureMonsters().ToList(),
                ScriptMusic = _audioManager.GetCurrentScriptMusic(),
                ScreenEffect = _postProcessManager.GetCurrentAppliedEffectMode(),
                RainActive = _postProcessManager.IsRainActive,
#if PAL3
                Pawnshop = ServiceLocator.Instance.Get<GameSystems.Special.PawnshopManager>().Capture(),
                Challenge = ServiceLocator.Instance.Get<GameSystems.Special.SceneChallengeManager>().Capture(),
                SnowActive = _postProcessManager.IsSnowActive,
                WaterMagicActive = _sceneManager.IsWaterMagicActive,
#endif
            };

            Vector3 rotation = _cameraManager.GetCameraTransform().EulerAngles;
#if PAL3A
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

            foreach ((int id, IGameEntity entity) in scene.GetAllActorGameEntities())
            {
                GameActor actor = scene.GetActor(id);
                bool active = entity.GetComponent<ActorController>().IsActive;
                var state = new SavedSceneActor { Active = active };
                if (active && (id == result.Player ||
                    actor.Info.InitBehaviour is ActorBehaviourType.None or ActorBehaviourType.Hold))
                {
                    CapturePose(entity, state);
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
            if (result.PetFollowing == false && result.Actors[(int)PlayerActorId.HuaYing].Active == true)
                CapturePose(huaYing, result.Actors[(int)PlayerActorId.HuaYing]);
#elif PAL3A
            result.LegacyFlowerToggled = ServiceLocator.Instance.Get<Pal3ALegacyCommandExecutor>().FlowerToggled;
            result.LegacyActorMode = scene.GetActorGameEntity((int)PlayerActorId.LeiYuanGe)
                .GetComponent<LongKuiController>().GetCurrentMode();
            var pet = scene.GetActorGameEntity((int)PlayerActorId.TaoZi);
            result.PetMode = pet.GetComponent<HuaYingController>().GetCurrentMode();
            result.PetFollowing = pet.GetComponent<HuaYingController>().IsFollowingTarget;
            if (result.PetFollowing == false && result.Actors[(int)PlayerActorId.TaoZi].Active == true)
                CapturePose(pet, result.Actors[(int)PlayerActorId.TaoZi]);
            result.GhostHunt = ServiceLocator.Instance.Get<GameSystems.MiniGames.GhostHuntingMiniGame>().Capture();
            result.OpenedTasks = _taskManager.GetOpenedTaskIds();
            result.CompletedTasks = _taskManager.GetCompletedTaskIds();
            var combat = ServiceLocator.Instance.Get<BattleCoordinator>().ScriptState;
            result.CombatFlags = combat.Flags;
            result.LostHp = combat.LostHp;
            result.LostMp = combat.LostMp;
#endif
            return result;
        }

        private static void CapturePose(IGameEntity entity, SavedSceneActor state)
        {
            var movement = entity.GetComponent<ActorMovementController>();
            Vector3 position = movement.GetWorldPosition();
            state.Layer = movement.GetCurrentLayerIndex();
            state.X = position.x;
            state.Y = position.y;
            state.Z = position.z;
            state.Facing = entity.Transform.EulerAngles.y;
        }

        private bool ValidateSnapshot(GameSaveSnapshot save)
        {
            if (save == null || save.Version != GameSaveSnapshot.CurrentVersion ||
                (save.Battle != null && !save.Battle.IsValid()) ||
                (save.Special != null && !save.Special.IsValid()) ||
#if PAL3A
                (save.GhostHunt != null && !save.GhostHunt.IsValid()) ||
#endif
                save.Game != GameSaveSnapshot.CurrentGame || !IsResourceName(save.City) || !IsResourceName(save.Scene) ||
                !Enum.IsDefined(typeof(PlayerActorId), save.Player) || save.Money < 0 ||
                !PlayTimeTracker.IsValid(save.PlayTimeSeconds) ||
                !save.Actors.TryGetValue(save.Player, out SavedSceneActor leader) ||
                leader is not { Active: true, Layer: not null, X: not null, Y: not null, Z: not null, Facing: not null } ||
                save.Formation.Count > ActorConstants.MainActorCombatActorIdMap.Count ||
                save.Formation.Values.Distinct().Count() != save.Formation.Count ||
                save.Formation.Any(entry => entry.Value is < 0 or > 5 ||
                    !ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)entry.Key)) ||
                save.Progress.Any(entry => !_playerProgress.IsValidProgress(entry.Key, entry.Value)) ||
                save.Variables.Keys.Any(id => (id & ScriptConstants.GlobalVariableFlag) == 0) ||
                save.Items.Any(entry => entry.Key <= 0 || entry.Value <= 0 ||
                    !_inventoryManager.TryGetItemInfo(entry.Key, out _)) ||
                save.Favor.Keys.Any(actor => !_favorManager.GetAllActorFavorInfo().ContainsKey(actor)) ||
                save.MapRegions.Any(region => region.Key < 0 || region.Key >= WorldMapConstants.WorldMapRegions.Length ||
                    region.Value is < 0 or > 2) ||
                save.Camera.TransformOption is < 0 or > 3 ||
                !Finite(save.Camera.X) || !Finite(save.Camera.Y) || !Finite(save.Camera.Z) ||
                !Finite(save.Camera.Distance) || save.Camera.Distance is <= 0f ||
                !Finite(save.Camera.FieldOfView) || save.Camera.FieldOfView is <= 0f or >= 180f ||
                save.ScreenEffect is < -1 or > 1 ||
                (!string.IsNullOrEmpty(save.ScriptMusic) && !IsResourceName(save.ScriptMusic)))
                return false;

#if PAL3
            if ((save.Challenge != null && !save.Challenge.IsValid()) ||
                (save.Pawnshop != null && (!save.Pawnshop.IsValid() ||
                save.Pawnshop.Stock.Values.SelectMany(stock => stock).Any(id => !_inventoryManager.TryGetItemInfo(id, out _)))) ||
                save.LongKuiMode is < 0 or > 1 || save.HuaYingMode is < 0 or > 2)
                return false;
#elif PAL3A
            if (save.LegacyActorMode is < 0 or > 1 || save.PetMode is < 0 or > 2 || save.CombatFlags is < 0 or > 31 || save.LostHp < 0 || save.LostMp < 0 ||
                !Finite(save.Camera.DirectionX) || !Finite(save.Camera.DirectionZ) ||
                (save.Camera.Legacy != null && !save.Camera.Legacy.IsValid()) ||
                save.Camera.DirectionX.HasValue != save.Camera.DirectionZ.HasValue ||
                (save.Camera.DirectionX is { } x && save.Camera.DirectionZ is { } z &&
                    MathF.Abs(x) + MathF.Abs(z) <= 0.000001f) ||
                !AreTaskIdsValid(save.OpenedTasks) || !AreTaskIdsValid(save.CompletedTasks))
                return false;
#endif

            try
            {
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
                if (save.Actors.Any(item => !actorIds.Contains(item.Key) || item.Value == null ||
                    !IsValidActor(item.Key, item.Value, navigation.Layers.Length)))
                    return false;

                var map = new Tilemap(navigation);
                if (!map.TryGetTile(new Vector3(leader.X.Value, leader.Y.Value, leader.Z.Value), leader.Layer.Value, out _))
                    return false;

                return ValidateWorld(save.World) && ValidateMonsters(save.Monsters);
            }
            catch (Exception exception) when (IsSaveException(exception) || exception is KeyNotFoundException)
            {
                EngineLogger.LogWarning($"Invalid saved scene: {exception.Message}");
                return false;
            }
        }

        private bool ValidateWorld(List<SavedSceneObject> world)
        {
            var ids = new HashSet<(string, string, int)>();
            foreach (SavedSceneObject item in world)
            {
                if (item == null || !IsResourceName(item.City) || !IsResourceName(item.Scene) ||
                    !ids.Add((item.City.ToLowerInvariant(), item.Scene.ToLowerInvariant(), item.Id)) ||
                    item.State == null || !Finite(item.State.GameBoxYRotation) ||
                    (item.State.GameBoxPosition is { } position &&
                        (!Finite(position.X) || !Finite(position.Y) || !Finite(position.Z))))
                    return false;

                ScnFile scene = _resources.GetGameResourceFile<ScnFile>(
                    FileConstants.GetScnFileVirtualPath(item.City, item.Scene));
                int objectIndex = Array.FindIndex(scene.ObjectInfos, info => info.Id == item.Id);
                if (objectIndex < 0 || !ValidateObjectState(scene, scene.ObjectInfos[objectIndex], item.State))
                    return false;
            }
            return true;
        }

        private bool ValidateMonsters(List<SavedSceneMonster> monsters)
        {
            if (monsters == null)
                return false;

            var ids = new HashSet<(string, string, int)>();
            foreach (SavedSceneMonster item in monsters)
            {
                if (item == null || !IsResourceName(item.City) || !IsResourceName(item.Scene) ||
                    !ids.Add((item.City.ToLowerInvariant(), item.Scene.ToLowerInvariant(), item.Id)))
                    return false;

                ScnFile scene = _resources.GetGameResourceFile<ScnFile>(
                    FileConstants.GetScnFileVirtualPath(item.City, item.Scene));
                if (!Array.Exists(scene.NpcInfos, npc => npc.Id == item.Id &&
                        npc.Type == ActorType.CombatNpc && npc.MonsterCanRespawn == 0))
                    return false;
            }
            return true;
        }

        private bool ValidateObjectState(ScnFile scene, ScnObjectInfo info, SceneObjectStateOverride state)
        {
            if (state.LayerIndex is { } layer)
            {
                NavFile nav = _resources.GetGameResourceFile<NavFile>(
                    FileConstants.GetNavFileVirtualPath(scene.SceneInfo.CityName, scene.SceneInfo.Model));
                if (layer >= nav.Layers.Length)
                    return false;
            }

#if PAL3
            if (state.StoryAnimationStarted.HasValue &&
                (info.Type != SceneObjectType.StaticOrAnimated || info.Parameters[1] == 0 ||
                    !info.Name.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase)))
                return false;

            return state.BidirectionalPushableObjectState is not { } direction ||
                (direction is >= -1 and <= 1 && info.Type == SceneObjectType.Pushable && info.Parameters[0] == 2);
#elif PAL3A
            bool nativeRoad = state.HasNativeRoadState;
            if (nativeRoad && (info.Type != SceneObjectType.RoadElevatorOrBlocker ||
                !state.HasCompleteNativeRoadState || state.ScriptMovementRecordEligible == false ||
                state.InteractionAnimationCompleted == true &&
                !info.Name.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase)))
                return false;
            if (state.ScriptMovementSpecialState is { } specialState &&
                !((info.Type == SceneObjectType.LiftingPlatform && specialState <= 3) ||
                  (info.Type == SceneObjectType.RoadElevatorOrBlocker && nativeRoad) ||
                  (state.HasNativeThreePhaseState &&
                   info.Type is SceneObjectType.ThreePhaseBridge or SceneObjectType.ThreePhaseSwitch)))
                return false;
            bool statefulDoor = info.Type == SceneObjectType.Door && info.GetParameterValue(1) != 0f;
            if ((state.DoorInteractionCount.HasValue || state.DoorInteractionState.HasValue ||
                 state.DoorSubState.HasValue || state.DoorNonBlocking.HasValue) && !statefulDoor)
                return false;
            if (!Finite(state.GameBoxXRotation) || !Finite(state.GameBoxZRotation) ||
                state.InteractionAnimationCompleted.HasValue && !statefulDoor && !nativeRoad &&
                (info.Type is not (SceneObjectType.ElementSwitch or SceneObjectType.ToggleSwitch) ||
                 !info.Name.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase)))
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

        private static bool IsValidActor(int id, SavedSceneActor actor, int layerCount) =>
#if PAL3A
            (!actor.WolfForm || (id == (int)PlayerActorId.NanGongHuang && actor.Active == true)) &&
#endif
            !(actor.Layer is { } layer && (layer < 0 || layer >= layerCount)) &&
            actor.X.HasValue == actor.Z.HasValue &&
            Finite(actor.X) && Finite(actor.Y) && Finite(actor.Z) && Finite(actor.Facing);

#if PAL3A
        private static bool AreTaskIdsValid(string[] tasks) =>
            tasks.All(id => !string.IsNullOrWhiteSpace(id) && id.Length <= 64) &&
            tasks.Distinct(StringComparer.Ordinal).Count() == tasks.Length;
#endif

        private static bool IsResourceName(string name) =>
            name is { Length: > 0 and <= 64 } && name.All(character =>
                character is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_' or '-');

        private static bool Finite(float? value) =>
            !value.HasValue || (!float.IsNaN(value.Value) && !float.IsInfinity(value.Value));

        private static bool IsSaveException(Exception exception) =>
            exception is IOException or InvalidDataException or UnauthorizedAccessException or
                JsonException or ArgumentException or FormatException or OverflowException;

        private void RestoreWithRecovery(GameSaveSnapshot snapshot, Action onValidated, Action onRestored,
            Func<GameSaveSnapshot> readBackup = null, bool recoverOnRedirect = false)
        {
            GameSaveSnapshot previous = null;
            if (CanSave())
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

            onValidated();
            Restore(snapshot, onRestored, () =>
            {
                if (readBackup?.Invoke() is { } backup)
                    Restore(backup, ReportBackupRecovered, RecoverPrevious, RecoverPrevious);
                else
                    RecoverPrevious();
            }, recoverOnRedirect ? RecoverPrevious : null);

            void RecoverPrevious()
            {
                if (previous != null)
                {
                    Restore(previous, () => Pal3.Instance.Execute(new UIDisplayNoteCommand("读取失败，已恢复读取前的进度")),
                        ReturnToTitleAfterLoadFailure, ReturnToTitleAfterLoadFailure);
                }
                else
                {
                    ReturnToTitleAfterLoadFailure();
                }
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
            _isRestoring = true;
            int generation = _loadGeneration;
            _gameStateManager.TryGoToState(GameState.Cutscene);
            _gameStateManager.AddGamePlayStateLocker(_loadLocker);

            try
            {
                RestoreProgressState(snapshot);
                _sceneStateManager.RestoreOverrides(snapshot.World);
                _sceneStateManager.RestoreMonsters(snapshot.Monsters);
                if (!string.IsNullOrEmpty(snapshot.ScriptMusic))
                    Pal3.Instance.Execute(new PlayScriptMusicCommand(snapshot.ScriptMusic, 0));
                Pal3.Instance.Execute(new EffectSetScreenEffectCommand(snapshot.ScreenEffect));
                Pal3.Instance.Execute(new CameraSetInitialStateOnNextSceneLoadCommand(
                    snapshot.Camera.X, snapshot.Camera.Y, snapshot.Camera.Z, snapshot.Camera.TransformOption));

#if PAL3
                _sceneManager.Execute(new EffectShowWaterMagicCommand(snapshot.WaterMagicActive ? 1 : 0));
#endif
                GameScene scene = _sceneManager.LoadScene(snapshot.City, snapshot.Scene);
                if (_scriptManager.GetNumberOfRunningScripts() == 0)
                    FinishRestore(snapshot, scene, generation, onRestored, onSceneRedirected);
                else
                {
                    _sceneInitializationFailed = exception => HandleRestoreFailure(generation, exception, onFailed);
                    Pal3.Instance.StartCoroutine(WaitForSceneInitialization(snapshot, scene, generation, onRestored, onFailed, onSceneRedirected));
                }
            }
            catch (Exception exception)
            {
                HandleRestoreFailure(generation, exception, onFailed);
            }
        }

        private void RestoreProgressState(GameSaveSnapshot snapshot)
        {
            _playTime.Restore(snapshot.PlayTimeSeconds);
            _userVariableStore.RestoreGlobals(snapshot.Variables);
            _teamManager.RestoreFormation(snapshot.Formation);
            _playerProgress.RestoreProgress(snapshot.Progress);
            _inventoryManager.RestoreInventory(snapshot.Money, snapshot.Items);
            ServiceLocator.Instance.Get<BattleManager>().Progress.Restore(snapshot.Battle, recalculateAttributes: false);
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
            ServiceLocator.Instance.Get<GameSystems.Special.CraftingManager>().Restore(special);
            _favorManager.RestoreFavor(snapshot.Favor);
            _postProcessManager.Execute(new SceneEnableRainCommand(snapshot.RainActive ? 1 : 0));
            _worldMapManager.RestoreRegionEnablement(snapshot.MapRegions);
#if PAL3
            ServiceLocator.Instance.Get<GameSystems.Special.PawnshopManager>().Restore(snapshot.Pawnshop);
            ServiceLocator.Instance.Get<GameSystems.Special.SceneChallengeManager>().Restore(snapshot.Challenge);
#endif

#if PAL3A
            ServiceLocator.Instance.Get<Pal3ALegacyCommandExecutor>().FlowerToggled = snapshot.LegacyFlowerToggled;
            _taskManager.RestoreTasks(snapshot.OpenedTasks, snapshot.CompletedTasks);
            ServiceLocator.Instance.Get<GameSystems.MiniGames.GhostHuntingMiniGame>().Restore(
                snapshot.GhostHunt, snapshot.CompletedTasks.Contains("041"));
            ServiceLocator.Instance.Get<BattleCoordinator>().ScriptState.Restore(
                snapshot.CombatFlags, snapshot.LostHp, snapshot.LostMp);
#endif
        }

        private IEnumerator WaitForSceneInitialization(GameSaveSnapshot snapshot, GameScene scene,
            int generation, Action onRestored, Action onFailed, Action onSceneRedirected)
        {
            while (generation == _loadGeneration && _scriptManager.GetNumberOfRunningScripts() != 0)
                yield return null;

            try
            {
                FinishRestore(snapshot, scene, generation, onRestored, onSceneRedirected);
            }
            catch (Exception exception)
            {
                HandleRestoreFailure(generation, exception, onFailed);
            }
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

        private void FinishRestore(GameSaveSnapshot snapshot, GameScene scene, int generation, Action onRestored, Action onSceneRedirected)
        {
            if (generation != _loadGeneration)
                return;

            try
            {
                if (!ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                {
                    EndRestore(generation);
                    if (onSceneRedirected != null)
                    {
                        onSceneRedirected();
                        return;
                    }

                    if (_sceneManager.GetCurrentScene() != null)
                    {
                        if (_gameStateManager.GetCurrentState() == GameState.Cutscene)
                        {
                            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(_playerActorManager.GetPlayerActorId()));
                            Pal3.Instance.Execute(new CameraFadeInCommand());
                            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                        }
                        IsAutoSaveEnabled = true;
                    }
                    return;
                }

                // Entry scripts reconstruct map-local behavior. The checkpoint owns progression.
                RestoreProgressState(snapshot);
                RestoreWorldState(snapshot, scene);
                _sceneStateManager.RestoreMonsters(snapshot.Monsters);
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(snapshot.Player));
#if PAL3
                Pal3.Instance.Execute(new LongKuiSwitchModeCommand(snapshot.LongKuiMode));
                Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(snapshot.HuaYingMode));
#elif PAL3A
                Pal3.Instance.Execute(new LongKuiSwitchModeCommand(snapshot.LegacyActorMode));
                Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(snapshot.PetMode));
#endif
                foreach ((int actor, SavedSceneActor state) in snapshot.Actors)
                    RestoreActor(scene, actor, state);
                if (snapshot.PetFollowing is { } following)
                    scene.GetActorGameEntity(5).GetComponent<HuaYingController>().RestoreFollowing(following);
                RestorePresentation(snapshot, scene);
                Pal3.Instance.Execute(new CameraFadeInCommand());
            }
            finally
            {
                EndRestore(generation);
            }

            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            IsAutoSaveEnabled = true;
            onRestored?.Invoke();
        }

        private void RestorePresentation(GameSaveSnapshot snapshot, GameScene scene)
        {
            string currentMusic = _audioManager.GetCurrentScriptMusic();
            if (!string.Equals(currentMusic ?? string.Empty, snapshot.ScriptMusic ?? string.Empty,
                StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(snapshot.ScriptMusic))
                    Pal3.Instance.Execute(new StopScriptMusicCommand());
                else
                    Pal3.Instance.Execute(new PlayScriptMusicCommand(snapshot.ScriptMusic, 0));
            }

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
            _postProcessManager.Execute(new EffectShowSnowCommand(snapshot.SnowActive ? 1 : 0));
            _sceneManager.Execute(new EffectShowWaterMagicCommand(snapshot.WaterMagicActive ? 1 : 0));
#elif PAL3A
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
        }

        private void RestoreWorldState(GameSaveSnapshot snapshot, GameScene scene)
        {
            // Map entry scripts can change persistent objects as part of an ordinary arrival.
            // Apply the checkpoint again and rebuild only the objects whose overrides drifted.
            ScnSceneInfo info = scene.GetSceneInfo();
            var saved = snapshot.World
                .Where(item => info.Is(item.City, item.Scene))
                .ToDictionary(item => item.Id, item => item.State);
            var live = _sceneStateManager.GetSceneObjectStateOverrides()
                .Where(item => info.Is(item.Key.cityName, item.Key.sceneName))
                .ToDictionary(item => item.Key.objectId, item => item.Value);
            _sceneStateManager.RestoreOverrides(snapshot.World);
            foreach (int id in saved.Keys.Union(live.Keys))
            {
                if (saved.GetValueOrDefault(id) != live.GetValueOrDefault(id))
                    scene.RestoreObjectState(id);
            }
        }

        private static void RestoreActor(GameScene scene, int id, SavedSceneActor state)
        {
            IGameEntity entity = scene.GetActorGameEntity(id);
            if (state.Layer.HasValue || state.X.HasValue || state.Y.HasValue)
            {
                var movement = entity.GetComponent<ActorMovementController>();
                movement.CancelMovement();
                if (state.Layer is { } layer)
                    movement.SetNavLayer(layer);

                Vector3 position = entity.Transform.Position;
                entity.Transform.Position = new Vector3(state.X ?? position.x, state.Y ?? position.y,
                    state.Z ?? position.z);
            }

            // Activating a patrol starts its authored route from the restored position.
            if (state.Active is { } active)
                Pal3.Instance.Execute(new ActorActivateCommand(id, active ? 1 : 0));
            if (state.Facing is { } facing)
                entity.Transform.Rotation = Quaternion.Euler(0f, facing, 0f);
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

            _isRestoring = false;
            _sceneInitializationFailed = null;
            _gameStateManager.RemoveGamePlayStateLocker(_loadLocker);
        }

        public void Execute(ResetGameStateCommand command)
        {
            EndRestore(_loadGeneration);
            _loadGeneration++;
            IsAutoSaveEnabled = false;
            _playTime.Reset();
        }
    }
}
