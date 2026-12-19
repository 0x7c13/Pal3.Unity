// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.Primitives;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.Minimap;
    using GameSystems.Team;
    using Rendering.Renderer;
    using Script;
    using Script.Waiter;
    using State;
    using UnityEngine;

    public abstract partial class SceneObject
    {
        private NativeChestObjectRecord _nativeChest;
        private bool _nativeChestEnabled;
        private byte? _nativeLegacyChestCompletion;
        private byte? _legacyChestCheckpointState;
        private bool _nativeChestDisposed;
        private GameScene _nativeChestScene;
        private GameResourceProvider _nativeChestResources;
        private NativeCvdPlaybackState _nativeChestModel;
        private NativeMinimapObjectMap.NativeObb? _nativeChestBounds;
        private bool _nativeChestOwnsModel;
        private readonly Guid _nativeChestControl = Guid.NewGuid();
        private ActorMovementController _nativeChestMovement;
        private IGameEntity _nativeChestPlayer;
        private WaitUntilCanceled _nativeChestSkillWait;
        private bool _nativeChestApproaching;
        private Vector3 _nativeChestTarget;
        private bool _nativeChestRewardQueued;
        private bool _nativeChestLevelQueued;
        private bool _nativeChestLevelNoteSent;
        private float _nativeChestLevelElapsed;
        private int _nativeChestLevelActor, _nativeChestNewLevel;
        private PlayerProgressManager.RareChestLevel _nativeChestPendingLevel;
        private Dictionary<string, string> _nativeChestLanguage;
        private GameBoxVector3? _nativeChestRestoreRenderTail;
        private CvdModelRenderer _nativeChestTextureRenderer;
        private object _nativeChest41Owner;

        internal bool UsesNativeChest => _nativeChestEnabled && !_nativeChestDisposed;

        internal bool UsesLegacyChestCheckpoint => !_nativeChestEnabled && !_nativeChestDisposed &&
            _nativeChest != null && ((int)ObjectInfo.Type is 26 or 41);

        internal byte? LegacyChestCheckpointState => _legacyChestCheckpointState;

        internal NativeChestObjectRecord NativeChestRecord
        {
            get
            {
                if (!UsesNativeChest)
                    return null;
                var info = NativeChestObjectRecord.CopyInfo(ObjectInfo);
                return _nativeChest with
                {
                    Info = info
                };
            }
        }

        internal bool HasNativeChestAction => UsesNativeChest &&
            (_nativeChestApproaching || _nativeChestRewardQueued || _nativeChestLevelQueued ||
             _nativeChestSkillWait?.ShouldWait() == true);

        internal NativeRareChestRules.Decision? NativeChestLastDecision
        {
            get; private set;
        }

        internal bool TryCaptureNativeChestSubState(out byte value)
        {
            value = UsesNativeChest ? _nativeChest.SubState : _nativeLegacyChestCompletion ?? (byte)0;
            return UsesNativeChest || _nativeLegacyChestCompletion.HasValue;
        }

        internal void ConfigureNativeChest(SceneObjectStateOverride saved)
        {
            if ((int)ObjectInfo.Type is not (26 or 41))
                return;
            // A legacy override is not a complete archived SubObj/model block.
            _nativeChestEnabled = saved == null || saved.NativeChestRecord != null;
            _legacyChestCheckpointState = !_nativeChestEnabled ? saved.ChestState : null;
            _nativeLegacyChestCompletion = !_nativeChestEnabled &&
                ((int)ObjectInfo.Type == 26 && saved.ChestState == 1 ||
                 (int)ObjectInfo.Type == 41 && saved.ChestState == 2) ? saved.ChestState : null;
            _nativeChest = new NativeChestObjectRecord
            {
                Info = NativeChestObjectRecord.CopyInfo(ObjectInfo),
            };
            NotifyNativeMapChanged();
        }

        internal void RememberLegacyChestCompletion(byte value)
        {
            if (!UsesNativeChest)
                _legacyChestCheckpointState = value;
            if (!UsesNativeChest && ((int)ObjectInfo.Type == 26 && value == 1 ||
                                    (int)ObjectInfo.Type == 41 && value == 2))
                _nativeLegacyChestCompletion = value;
        }

        internal bool CompleteNativeChestMapCreation()
        {
            // Original A OnCreateMap fills the footprint, then assigns cango0.
            // Its +3 early return bypasses both operations. This is a map-
            // creation hook, not a constructor, capture or display callback.
            if (!UsesNativeChest || ObjectInfo.Name == "+3")
                return false;
            var updatedInfo = ObjectInfo;
            updatedInfo.IsNonBlocking = 0;
            ObjectInfo = updatedInfo;
            return true;
        }

        internal void PrepareNativeChest(GameScene scene, GameResourceProvider resources)
        {
            if (!UsesNativeChest)
                return;
            _nativeChestScene = scene;
            _nativeChestResources = resources;
            if (_nativeChestModel == null && ModelType == SceneObjectModelType.CvdModel)
            {
                CvdFile file = resources.GetGameResourceFile<CvdFile>(ModelFileVirtualPath);
                _nativeChestModel = new NativeCvdPlaybackState(file);
                _nativeChestModel.Reset(0f);
                _nativeChestModel.SetTimeScale(0f);
                _nativeChestModel.Update(0d);
                _nativeChestModel.SetAnimationLoop(1);
                _nativeChestBounds = NativeMinimapObjectMap.FromCvd(file, resources.ReadNativeChestModelBytes(ModelFileVirtualPath));
                _nativeChestOwnsModel = (int)ObjectInfo.Type == 26;
            }
            SynchronizeNativeChestPose();
        }

        internal void SynchronizeNativeChestPose()
        {
            if (!UsesNativeChest || !IsActivated || GetGameEntity().IsNullOrDisposed())
                return;
            if (_nativeChestOwnsModel && GetCvdModelRenderer() is { } renderer)
                _nativeChestModel?.Synchronize(renderer);
            if (_nativeChest.SubBoxState == 3 && (int)ObjectInfo.Type == 26)
                ApplyNativeChestBrokenTexture();
        }

        internal void TickNativeChestModel(double engineDelta)
        {
            if (!UsesNativeChest || !IsActivated || !_nativeChestOwnsModel)
                return;
            _nativeChestModel?.Update(engineDelta);
            SynchronizeNativeChestPose();
        }

        internal bool ConsumeNativeChestAnimationIsOver() => _nativeChestModel?.ConsumeIsOver() == true;

        internal void StartNativeChestAnimation(bool reset)
        {
            _nativeChestOwnsModel = true;
            if (reset)
                _nativeChestModel?.Reset(0);
            _nativeChestModel?.SetTimeScale(2f);
            SynchronizeNativeChestPose();
        }

        internal void HoldNativeChestAnimation(bool updateTransform = true)
        {
            _nativeChestOwnsModel = true;
            _nativeChestModel?.Reset(-1f);
            _nativeChestModel?.SetTimeScale(0f);
            if (updateTransform)
                _nativeChestModel?.Update(0d);
            SynchronizeNativeChestPose();
        }

        internal void OpenNativeChestScriptAnimation()
        {
            StartNativeChestAnimation(reset: true);
            _nativeChest.SubState = 2;
            PersistNativeChestState();
            NativeChestSound(open: false);
        }

        internal void SetNativeChestSubState(byte state)
        {
            if (!UsesNativeChest)
                return;
            _nativeChest.SubState = state;
            PersistNativeChestState();
        }

        private bool NativeChestOwnerIsCurrent() => UsesNativeChest && _nativeChestScene != null &&
            _nativeChestScene.ContainsNativeAllocation(this) &&
            ReferenceEquals(ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene(), _nativeChestScene);

        internal void PersistNativeChestState()
        {
            if (!NativeChestOwnerIsCurrent())
                return;
            FlushPendingNativeChestReward();
            PersistNativeChestStateCore();
        }

        internal void CaptureNativeChestState()
        {
            if (!NativeChestOwnerIsCurrent())
                return;
            FlushPendingNativeChestReward();
            if ((int)ObjectInfo.Type == 26 && _nativeChest.SubState == 4)
            {
                _nativeChest.SubState = 1;
                HoldNativeChestAnimation();
            }
            PersistNativeChestStateCore();
        }

        private void PersistNativeChestStateCore()
        {
            // Runtime callbacks belong to each live allocation. The legacy
            // World override is still keyed by ID, so only its first owner
            // may publish there; the native ledger captures all allocations.
            if (!NativeChestOwnerIsCurrent() ||
                !ReferenceEquals(_nativeChestScene.GetSceneObject(ObjectInfo.Id), this))
                return;
            NativeChestObjectRecord record = NativeChestRecord;
            if (_nativeChest41Owner != null && record != null && record.InteractionState != 0)
                record = record with
                {
                    InteractionState = 0
                };
            ServiceLocator.Instance.Get<SceneStateManager>().SetNativeChestState(SceneInfo, ObjectInfo.Id,
                record, ObjectInfo);
        }

        private void FlushPendingNativeChestReward()
        {
            if (!_nativeChestRewardQueued)
                return;
            _nativeChestRewardQueued = false; // once before any externally observable dispatch
            AwardNativeRareChest();
        }

        internal bool PassesNativeChestSpaceRange(float distanceSquared)
        {
            float radiusSquared = _nativeChestBounds is { } box
                ? (box.Size.x * box.Size.x + box.Size.z * box.Size.z) / 1600f : 1f / 400f;
            float threshold = SceneInfo.SceneType == SceneType.InDoor ? 1600f : 10000f;
            return distanceSquared - radiusSquared < threshold / 400f;
        }

        internal bool TryFindNativeChestApproach(GameScene scene, IGameEntity player, out Vector3 target) =>
            TryFindNativeChestApproach(scene, player, out target, out _);

        private bool TryFindNativeChestApproach(GameScene scene, IGameEntity player, out Vector3 target, out GameBoxVector3 targetGB)
        {
            target = default;
            targetGB = default;
            if ((int)ObjectInfo.Type != 26 || !NativeChestOwnerIsCurrent() || !ReferenceEquals(scene, _nativeChestScene) ||
                ObjectInfo.Times == 0 || _nativeChest.SubState != 0 || _nativeChest.SubBoxState == 3 || _nativeChestApproaching ||
                player.IsNullOrDisposed() || !IsActivated || _nativeChestBounds is not { } box)
                return false;
            float halfX = box.Size.x * .5f;
            double angle = (double)ObjectInfo.GameBoxYRotation * .01745329238474369d;
            // PAL3A 5422E4 calls FCOS; 542394 calls FSIN. The chest's
            // local front is -X, unlike an actor's +Z forward direction.
            float negativeCos = (float)-Math.Cos(angle);
            double extent = (double)halfX + 48d;
            GameBoxVector3 center = ScriptMovementPosition.ToGameBoxPosition();
            // 428ADF spills X offset before adding centerX. Z remains in the
            // FPU through the final addition at428B12; do not spill it early.
            float offsetX = (float)(negativeCos * extent);
            targetGB = new GameBoxVector3(center.X + offsetX, center.Y,
                (float)(center.Z + Math.Sin(angle) * extent));
            target = targetGB.ToUnityPosition();
            if (Vector3.Distance(target, player.Transform.Position) >= 600f / 20f)
                return false;
            var movement = player.GetComponent<ActorMovementController>();
            if (movement.GetCurrentLayerIndex() != ObjectInfo.LayerIndex)
                return false;
            var owners = ServiceLocator.Instance.Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            if (owners == null)
                return false;
            int layer = ObjectInfo.LayerIndex;
            Tilemap tiles = scene.GetTilemap();
            Vector3 start = player.Transform.Position;
            Vector2Int from = tiles.GetTilePosition(start, layer);
            Vector2Int front = tiles.GetTilePosition(target, layer);
            bool CanApproach(int x, int y) =>
                tiles.TryGetTile(new Vector2Int(x, y), layer, out var step) &&
                owners.CanGoTile(layer, x, y, ObjectInfo.Id, step.DistanceToNearestObstacle);

            float height = owners.GetGroundHeight(layer, target);
            if (!float.IsFinite(height))
                return false;
            bool heightReachable = MathF.Abs(height - start.y) <= NativeChestHeightTolerance;
            bool frontClear = CanApproach(front.x, front.y);
            if (heightReachable && frontClear)
                return SavingPointInteractionRules.IsStraightLineClear(from, front, CanApproach);

            // M18-1 places the fire chest's front in the NAV clearance margin.
            // M18-3 slopes up immediately beside the water chest. Keep the
            // authored front when possible, otherwise walk to nearby ground.
            bool fireLedge = ObjectInfo.Id == 12 && SceneInfo.Is("m18", "1") &&
                tiles.TryGetTile(front, layer, out var margin) && margin.DistanceToNearestObstacle == 1;
            bool waterSlope = ObjectInfo.Id == 9 && SceneInfo.Is("m18", "3") && !heightReachable && frontClear;
            if (!fireLedge && !waterSlope)
                return false;

            float reach = (Math.Max(box.Size.x, box.Size.z) * .5f + 108f) / 20f;
            if (!TryFindPanguChestApproach(tiles, owners, start, target, height, reach, out var nearby))
                return false;
            target = nearby;
            targetGB = nearby.ToGameBoxPosition();
            return true;
        }

        private const float NativeChestHeightTolerance = 36f / 20f;

        private bool TryFindPanguChestApproach(Tilemap tiles, NativeMinimapObjectMap owners, Vector3 start,
            Vector3 target, float height, float reach, out Vector3 best)
        {
            const int radius = 3;
            int layer = ObjectInfo.LayerIndex;
            int id = ObjectInfo.Id;
            Vector2Int from = tiles.GetTilePosition(start, layer);
            Vector2Int front = tiles.GetTilePosition(target, layer);
            // Unlike the authored approach, a substitute must be reachable
            // without passing through the chest's own occupied tiles.
            Func<int, int, bool> canWalk = (x, y) =>
                tiles.TryGetTile(new Vector2Int(x, y), layer, out var tile) &&
                owners.CanGoTile(layer, x, y, id, tile.DistanceToNearestObstacle) &&
                owners.CanGoMovementTile(layer, x, y, tile.DistanceToNearestObstacle);

            best = default;
            float nearest = float.PositiveInfinity;
            for (int x = front.x - radius; x <= front.x + radius; x++)
            {
                for (int y = front.y - radius; y <= front.y + radius; y++)
                {
                    Vector2Int cell = new(x, y);
                    if ((cell - front).sqrMagnitude > radius * radius || !canWalk(x, y))
                        continue;
                    Vector3 candidate = tiles.GetWorldPosition(cell, layer);
                    candidate.y = owners.GetGroundHeight(layer, candidate);
                    float distance = (candidate - target).sqrMagnitude;
                    if (!float.IsFinite(distance) || distance >= nearest ||
                        MathF.Abs(candidate.y - start.y) > NativeChestHeightTolerance ||
                        MathF.Abs(candidate.y - height) > NativeChestHeightTolerance ||
                        (candidate - ScriptMovementPosition).sqrMagnitude > reach * reach ||
                        !SavingPointInteractionRules.IsStraightLineClear(from, cell, canWalk))
                        continue;
                    nearest = distance;
                    best = candidate;
                }
            }
            return float.IsFinite(nearest);
        }

        internal bool EnqueueNativeRareChestInteraction(InteractionContext context)
        {
            if (!context.StartedByPlayer || context.InitObjectId != ObjectInfo.Id ||
                !TryFindNativeChestApproach(context.CurrentScene, context.PlayerActorGameEntity, out var target, out var targetGB))
                return false;
            _nativeChestTarget = target;
            _nativeChest.SubPosition = targetGB;
            _nativeChest.SubTime = 0f;
            _nativeChestPlayer = context.PlayerActorGameEntity;
            _nativeChestMovement = _nativeChestPlayer.GetComponent<ActorMovementController>();
            _nativeChestMovement.BeginNativeMechanismApproach(this);
            ServiceLocator.Instance.Get<PlayerActorManager>().AddControlLocker(_nativeChestControl);
            _nativeChestApproaching = true;
            var scripts = ServiceLocator.Instance.Get<ScriptManager>();
            scripts.NativeInteractions.RegisterObject(this, scripts.NativeInteractions.SceneGeneration,
                item => !item.IsActivated || item._nativeChest.SubState is 0 or 1);
            ExecuteScriptIfAny();
            PersistNativeChestState();
            return true;
        }

        internal void TickNativeChestCommon(float delta)
        {
            if (!_nativeChestApproaching || !IsActivated || !NativeChestOwnerIsCurrent())
                return;

            // Keep the movement callbacks' closure off the idle path for every scene object.
            TickNativeChestApproach(delta);
        }

        private void TickNativeChestApproach(float delta)
        {
            if (_nativeChestPlayer.IsNullOrDisposed())
            {
                CancelNativeChestApproach();
                return;
            }
            var map = ServiceLocator.Instance.Get<MinimapManager>().GetNativeObjectOwnershipMap(_nativeChestScene);
            if (map == null)
            {
                CancelNativeChestApproach();
                return;
            }
            int layer = _nativeChestMovement.GetCurrentLayerIndex();
            bool badHeight = false;
            var result = _nativeChestMovement.TickNativeMechanismApproach(this, _nativeChestTarget, delta,
                point =>
                {
                    var tiles = _nativeChestScene.GetTilemap();
                    Vector2Int cell = tiles.GetTilePosition(point, layer);
                    return tiles.TryGetTile(cell, layer, out var tile) &&
                        map.CanGoMovementTile(layer, cell.x, cell.y, tile.DistanceToNearestObstacle);
                }, point =>
                {
                    float height = map.GetGroundHeight(layer, point) + 2f / 20f;
                    badHeight |= !float.IsFinite(height);
                    return height;
                });
            Vector3 targetRemainder = _nativeChestPlayer.Transform.Position - _nativeChestTarget;
            targetRemainder.y = 0f;
            if (result == ActorMovementController.NativeMechanismMoveResult.Moving && !badHeight &&
                targetRemainder.magnitude > 1f / 20f)
                return;
            _nativeChestMovement.EndNativeMechanismApproach(this);
            _nativeChestApproaching = false;
            int playerId = ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId();
            float? logicalY = NativeMainActorPoseState.Process.Read(playerId).LogicalYGB;
            Vector3 centerDelta = ScriptMovementPosition - _nativeChestPlayer.Transform.Position;
            // Exact native height can become unknown during ordinary layer changes.
            // Keep that proof unknown for native-frame admission, but use the
            // physical chest/player separation for this gameplay distance check.
            if (logicalY.HasValue)
                centerDelta.y = -logicalY.Value / 20f;
            float halfMax = _nativeChestBounds is { } box ? Math.Max(box.Size.x, box.Size.z) * .5f : 0f;
            if (badHeight || result == ActorMovementController.NativeMechanismMoveResult.Canceled ||
                centerDelta.magnitude * 20f - halfMax > 108f)
            {
                ReleaseNativeChestControl();
                ChestNote("outdist");
                return;
            }
            // This is the actual Common kind3 entry after movement/restriction.
            _nativeChest.SubState = 2;
            _nativeChest.SubTime = 0;
            PersistNativeChestState();
        }

        internal void TickNativeChestBody()
        {
            if (!NativeChestOwnerIsCurrent() || !IsActivated || (int)ObjectInfo.Type != 26)
                return;
            int role = ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId();
            var entity = _nativeChestScene.GetActorGameEntity(role);
            if (entity.IsNullOrDisposed())
                return;
            switch (_nativeChest.SubState)
            {
                case 2:
                    _nativeChest.SubState = 3;
                    _nativeChest.SubTime = 0;
                    var action = entity.GetComponent<ActorActionController>();
                    Pal3.Instance.Execute(new ActorStopActionAndStandCommand(role));
                    Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(ObjectInfo.Id));
                    _nativeChestSkillWait = new WaitUntilCanceled();
                    action.PerformAction(ActorActionType.Skill, overwrite: true, loopCount: 1, waiter: _nativeChestSkillWait);
                    PersistNativeChestState();
                    break;
                case 3:
                    if (entity.GetComponent<ActorActionController>().NativeActionIsWaiting)
                        return;
                    ReleaseNativeChestControl();
                    DecideNativeRareChest(role);
                    break;
                case 4:
                    if (!ConsumeNativeChestAnimationIsOver())
                        return;
                    HoldNativeChestAnimation();
                    _nativeChest.SubState = 1;
                    PersistNativeChestState();
                    break;
            }
        }

        private void DecideNativeRareChest(int role)
        {
            var decision = NativeRareChestRules.Decide((int)ObjectInfo.ElementType, role, NativeBattleRandom.Next);
            NativeChestLastDecision = decision;
            string outcome;
            if (decision.Result == NativeRareChestRules.Outcome.Open)
            {
                _nativeChest.SubState = 4;
                _nativeChest.SubBoxState = 1;
                StartNativeChestAnimation(reset: false);
                NativeChestSound(open: true);
                _nativeChestRewardQueued = true;
                outcome = "OPEN";
            }
            else
            {
                _nativeChest.SubState = 0;
                bool broken = decision.Result == NativeRareChestRules.Outcome.Destroy;
                _nativeChest.SubBoxState = broken ? (byte)3 : (byte)2;
                if (broken)
                    ApplyNativeChestBrokenTexture();
                NativeChestSound(open: false);
                ChestNote(broken ? "chest_failed" : "chest_notopen");
                outcome = broken ? "DEST" : "FAIL";
            }
            string[] roles = { "NGH", "WH", "WPX", "XX", "LYG" };
            ServiceLocator.Instance.Get<UI.InformationManager>().ShowNativeChestSpeech(_nativeChestScene,
                ChestText(roles[role] + "_" + outcome + "_TBOX" + decision.Variant.ToString(CultureInfo.InvariantCulture)));
            PersistNativeChestStateCore();
        }

        // SceneObj's action manager polls before the active/model/Common gate.
        internal void TickNativeChestActions(float delta)
        {
            if (!NativeChestOwnerIsCurrent())
                return;
            if (_nativeChest41Owner != null && !IsActivated)
            {
                CancelNativeChest41Interaction(persistIfCurrent: true);
                return;
            }
            if (_nativeChestRewardQueued)
            {
                FlushPendingNativeChestReward();
                return;
            }
            if (!_nativeChestLevelQueued)
                return;
            _nativeChestLevelElapsed += delta;
            if (!_nativeChestLevelNoteSent && _nativeChestLevelElapsed >= 3f)
            {
                _nativeChestLevelNoteSent = true;
                string[] roles = { "Jingtian", "Xuejian", "Longkui", "Zixuan", "Changqing" };
                ShowNativeChestReward(ChestText(roles[_nativeChestLevelActor]) + ChestText("Levelup") +
                    _nativeChestNewLevel.ToString(CultureInfo.InvariantCulture) + ChestText("Level"));
                // mode1 is immediately finished; it never waits for StatusText.
            }
            if (_nativeChestLevelElapsed >= 3.6f)
            {
                _nativeChestLevelQueued = false;
                var progress = ServiceLocator.Instance.Get<PlayerProgressManager>();
                var pending = _nativeChestPendingLevel;
                _nativeChestPendingLevel = null;
                foreach (int skill in progress.ApplyRareChestLevel(pending))
                    ShowNativeChestReward(ChestText(new[] { "Jingtian", "Xuejian", "Longkui", "Zixuan", "Changqing" }[_nativeChestLevelActor]) +
                        ChestText("Mastered") + progress.RareChestSkillName(skill));
            }
        }

        private void AwardNativeRareChest()
        {
            bool positive = false;
            var inventory = _nativeChestResources.GetGameItemInfos();
            var bag = ServiceLocator.Instance.Get<InventoryManager>();
            for (int index = 0; index < 6; index++)
            {
                float raw = ObjectInfo.GetParameterValue(index);
                if (!(raw > 0f))
                    continue;
                positive = true;
                int id = (int)raw;
                if (!inventory.TryGetValue(id, out var item))
                    continue;
                if (bag.TryAdd(id, 1))
                    ShowNativeChestReward(ChestText("getitem").Replace("%s", item.Name));
            }
            if (positive)
                PlaySfx("wa006");
            int role = ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId();
            var experience = ServiceLocator.Instance.Get<PlayerProgressManager>().AwardRareChestExperience(role);
            ShowNativeChestReward(ChestText("getexp").Replace("%d", experience.Gained.ToString(CultureInfo.InvariantCulture)));
            if (experience.Level <= experience.PreviousLevel)
                return;
            _nativeChestLevelActor = role;
            _nativeChestNewLevel = experience.Level;
            _nativeChestPendingLevel = experience.PendingLevel;
            _nativeChestLevelElapsed = 0f;
            _nativeChestLevelNoteSent = false;
            _nativeChestLevelQueued = true;
        }

        private string ChestText(string key)
        {
            if (_nativeChestLanguage == null)
            {
                _nativeChestLanguage = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string line in _nativeChestResources.ReadBaseDataText("datascript\\lang.txt").Split('\n'))
                {
                    int dollar = line.IndexOf('$'), end = line.LastIndexOf('&');
                    if (dollar < 0 || end < dollar)
                        continue;
                    _nativeChestLanguage[line[..dollar].Trim()] = line[(dollar + 1)..end];
                }
            }
            if (!_nativeChestLanguage.TryGetValue(key, out string value))
                throw new InvalidOperationException("Missing native chest text: " + key);
            return value;
        }

        private void ShowNativeChestReward(string text) => Pal3.Instance.Execute(new UIDisplayHeadMessageCommand(text));

        private void ChestNote(string key) => ShowNativeChestNote(ChestText(key));

        private void ShowNativeChestNote(string text) => Pal3.Instance.Execute(new UIDisplayNoteCommand(text));

        private void NativeChestSound(bool open) => PlaySfx(!string.IsNullOrEmpty(ObjectInfo.SfxName)
            ? ObjectInfo.SfxName : open ? "wg011" : "wa004");

        private void ApplyNativeChestBrokenTexture()
        {
            if (!IsActivated || GetCvdModelRenderer() is not { } renderer)
                return;
            if (ReferenceEquals(_nativeChestTextureRenderer, renderer))
                return;
            string name = ObjectInfo.Name;
            if (name.Length < 5 || name[^5] is < '1' or > '5')
                throw new InvalidOperationException("Native chest texture requires its authored model suffix.");
            string texture = "wz04" + name[^5] + ".tga";
            string virtualPath = FileConstants.GetGameObjectModelFileVirtualPath(texture);
            var textures = _nativeChestResources.CreateTextureResourceProvider(
                CoreUtility.GetDirectoryName(virtualPath, CpkConstants.DirectorySeparatorChar));
            renderer.ChangeNativeChestTexture(textures.GetTexture(texture));
            _nativeChestTextureRenderer = renderer;
        }

        private void CancelNativeChestApproach()
        {
            _nativeChestMovement?.EndNativeMechanismApproach(this);
            _nativeChestApproaching = false;
            ReleaseNativeChestControl();
        }

        private void ReleaseNativeChestControl() =>
            ServiceLocator.GetExisting<PlayerActorManager>()
                ?.RemoveControlLocker(_nativeChestControl);

        internal void CancelNativeChestActions()
        {
            CancelNativeChestApproach();
            CancelNativeChest41Interaction(persistIfCurrent: false);
            _nativeChestDisposed = true;
            NotifyNativeMapChanged();
            _nativeChestRewardQueued = false;
            _nativeChestLevelQueued = false;
            var pending = _nativeChestPendingLevel;
            _nativeChestPendingLevel = null;
            if (pending != null)
                ServiceLocator.GetExisting<PlayerProgressManager>()?.ApplyRareChestLevel(pending);
            _nativeChestSkillWait = null;
        }

        internal void BeginNativeChestRestore(NativeScriptObjectRestore restore)
        {
            if (restore.SavedState.NativeChestRecord is not { } child)
                return;
            _nativeChest = child.Copy();
            _nativeChestEnabled = true;
            ObjectInfo = NativeChestObjectRecord.CopyInfo(child.Info);
            SynchronizeNativeRuntimeRotation();
            _nativeChestRestoreRenderTail = ObjectInfo.ScriptMoved != 0 ? ObjectInfo.GameBoxPosition : null;
            if (_nativeChest.AnimationCompleted != 0)
                HoldNativeChestAnimation(updateTransform: false);
            if ((int)ObjectInfo.Type == 26 && _nativeChest.SubState is 1 or 4)
            {
                _nativeChest.SubState = 1;
                HoldNativeChestAnimation();
            }
            if ((int)ObjectInfo.Type == 26 && _nativeChest.SubState == 0 && _nativeChest.SubBoxState == 3)
                ApplyNativeChestBrokenTexture();
        }

        internal void CompleteNativeChestRestore(GameScene scene, MinimapManager ownership)
        {
            if (!UsesNativeChest)
                return;
            if ((int)ObjectInfo.Type == 26 && (_nativeChest.SubState == 1 ||
                    _nativeChest.SubState == 0 && _nativeChest.SubBoxState == 3))
                ownership?.WriteNativeChestFootprint(scene, ObjectInfo.Id, clear: false);
            if (_nativeChestRestoreRenderTail is { } finalPosition)
            {
                ownership?.BeginNativeObjectPoseUpdate(scene, ObjectInfo.Id);
                SetRuntimeMovementPosition(finalPosition.ToUnityPosition());
                ownership?.EndNativeObjectPoseUpdate(scene, ObjectInfo.Id);
            }
            _nativeChestRestoreRenderTail = null;
        }
    }
}
#endif
