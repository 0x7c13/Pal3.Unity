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
        private int _loadGeneration;
        private bool _isRestoring;
        private Action<Exception> _sceneInitializationFailed;

        public bool SaveSlotExists(int slotIndex) => _slots.GetVisibleSlotPath(slotIndex) != null;

        public DateTime GetSaveSlotLastWriteTime(int slotIndex) =>
            File.GetLastWriteTime(_slots.GetVisibleSlotPath(slotIndex) ?? _slots.GetSlotPath(slotIndex));

        internal (SaveSlotStore.SlotRevision Revision, (string Location, int? Level, DateTime Modified, bool Backup)? Preview)
            GetSlotPreview(int slot)
        {
            var (revision, snapshot, modified, backup) = _slots.ReadPreview(slot, ValidateSnapshot);
            if (snapshot == null)
                return (revision, null);

            string location = SceneConstants.SceneCpkNameInfos.FirstOrDefault(scene =>
                string.Equals(scene.cpkName, snapshot.City + ".cpk", StringComparison.OrdinalIgnoreCase)).sceneName
                ?? $"{snapshot.City}/{snapshot.Scene}";
            int? level = null;
            if (snapshot.Progress.TryGetValue(snapshot.Player, out var progress))
                level = progress.Level;
            else if (ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)snapshot.Player))
                level = _playerProgress.CreateInitialProgress(snapshot.Player).Level;
            return (revision, (location, level, modified, backup));
        }

        internal bool CanSave()
        {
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
                bool saved = _slots.Write(slotIndex, snapshot, ValidateSnapshot, expectedRevision: expectedRevision);
                slotChanged = !saved;
                return saved;
            }
            catch (Exception exception) when (IsSaveException(exception))
            {
                EngineLogger.LogWarning($"Unable to save slot {slotIndex}: {exception.Message}");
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
                Battle = ServiceLocator.Instance.Get<BattleManager>().Progress.Capture(),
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
#if PAL3
                SnowActive = _postProcessManager.IsSnowActive,
                WaterMagicActive = _sceneManager.IsWaterMagicActive,
#endif
            };

            Vector3 rotation = _cameraManager.GetCameraTransform().EulerAngles;
#if PAL3A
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
            if (result.HuaYingMode == 2 && result.Actors[(int)PlayerActorId.HuaYing].Active == true)
                CapturePose(huaYing, result.Actors[(int)PlayerActorId.HuaYing]);
#elif PAL3A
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
                save.Game != GameSaveSnapshot.CurrentGame || !IsResourceName(save.City) || !IsResourceName(save.Scene) ||
                !Enum.IsDefined(typeof(PlayerActorId), save.Player) || save.Money < 0 ||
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
            if (save.LongKuiMode is < 0 or > 1 || save.HuaYingMode is < 0 or > 2)
                return false;
#elif PAL3A
            if (save.CombatFlags is < 0 or > 31 || save.LostHp < 0 || save.LostMp < 0 ||
                !Finite(save.Camera.DirectionX) || !Finite(save.Camera.DirectionZ) ||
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
            if (state.ChestState.HasValue && info.Type is not (SceneObjectType.Chest or SceneObjectType.RareChest))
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
            _userVariableStore.RestoreGlobals(snapshot.Variables);
            _teamManager.RestoreFormation(snapshot.Formation);
            _playerProgress.RestoreProgress(snapshot.Progress);
            _inventoryManager.RestoreInventory(snapshot.Money, snapshot.Items);
            ServiceLocator.Instance.Get<BattleManager>().Progress.Restore(snapshot.Battle);
            _favorManager.RestoreFavor(snapshot.Favor);
            _worldMapManager.RestoreRegionEnablement(snapshot.MapRegions);

#if PAL3A
            _taskManager.RestoreTasks(snapshot.OpenedTasks, snapshot.CompletedTasks);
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
#endif
                foreach ((int actor, SavedSceneActor state) in snapshot.Actors)
                    RestoreActor(scene, actor, state);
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
        }
    }
}
