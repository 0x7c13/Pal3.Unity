// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Camera;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.Primitives;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Minimap;
    using Script.Waiter;
    using UnityEngine;

    public sealed partial class ThreePhaseSwitchObject
    {
        private readonly NativeThreePhaseActionTimeline _nativeActions = new();
        private readonly HashSet<NativeThreePhaseObject> _observedPoses = new();
        private readonly Guid _machineControl = Guid.NewGuid();
        private GameScene _nativeScene;
        private IGameEntity _nativePlayer;
        private ActorMovementController _nativeMovement;
        private WaitUntilCanceled _checkWaiter;
        private Vector3 _approachTarget;
        private bool _approachStarted;
        private bool _rotationStarted;
        private bool _bridgeStarted;
        private float _callbackDelta;
        private float _rawCallbackDelta;
        private float _stageElapsed;
        private float _rotationFrom;
        private int _actionPhase;
        private int _axis;
        private int _group;
        private float _distance;
        private float _sign;

        internal bool HasNativeThreePhaseActions => _nativeActions.HasPendingActions;
        internal bool NativeThreePhaseBlockedByHole => _nativeActions.IsBlockedByHole;
        internal float NativeActionTimeScale { get; set; } = 1f;
        internal float NativeThreePhaseClock => _nativeActions.Clock;

        private MinimapManager NativeMap => ServiceLocator.GetExisting<MinimapManager>();
        private PlayerActorManager NativePlayerManager => ServiceLocator.GetExisting<PlayerActorManager>();
        private CameraManager NativeCamera => ServiceLocator.GetExisting<CameraManager>();

        internal bool PassesNativeSpaceRange(float lastDistanceSquared)
        {
            float radiusSquared = 1f / 400f;
            if (TryGetNativeRawBox(out var box))
                radiusSquared = (box.Size.x * box.Size.x + box.Size.z * box.Size.z) / 1600f;
            float threshold = SceneInfo.SceneType == SceneType.InDoor ? 1600f : 10000f;
            return lastDistanceSquared - radiusSquared < threshold / 400f;
        }

        internal bool EnqueueNativeThreePhaseInteraction(InteractionContext context)
        {
            if (!IsNativeThreePhase || !context.StartedByPlayer || context.InitObjectId != ObjectInfo.Id ||
                ObjectInfo.Times == 0 || NativeInteractionState != 0)
                return false;
            var scene = ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene();
            if (scene?.GetSceneObject(ObjectInfo.Id) != this || NativeProcess == null ||
                context.PlayerActorGameEntity.IsNullOrDisposed() || !TryFindNativeApproach(scene, context.PlayerActorGameEntity, out Vector3 target))
                return false;
            CancelNativeThreePhaseActions();
            _nativeScene = scene;
            _nativePlayer = context.PlayerActorGameEntity;
            _nativeMovement = _nativePlayer.GetComponent<ActorMovementController>();
            _approachTarget = target;
            _actionPhase = NativePhase;
            _axis = (int)ObjectInfo.GetParameterValue(1);
            _group = (int)ObjectInfo.GetParameterValue(0);
            _distance = ObjectInfo.GetParameterValue(2);
            _sign = ObjectInfo.GetParameterValue(3);
            _nativeActions.Add(NativeThreePhaseActionTimeline.Kind.Approach, PollApproach);
            _nativeActions.Add(NativeThreePhaseActionTimeline.Kind.Check, PollCheck);
            _nativeActions.Add(NativeThreePhaseActionTimeline.Kind.Disable, () =>
            {
                NativePlayerManager?.RemoveControlLocker(_machineControl);
                scene.SetNativeMechanismPlayerControl(false, this);
                _nativePlayer.GetComponent<ActorActionController>().PerformAction(ActorActionType.Stand, true);
                return true;
            });
            _nativeActions.Add(NativeThreePhaseActionTimeline.Kind.Rotation, PollRotation);
            _nativeActions.Add(NativeThreePhaseActionTimeline.Kind.Bridge, PollBridge);
            _nativeActions.Add(NativeThreePhaseActionTimeline.Kind.Enable, () =>
            {
                scene.SetNativeMechanismPlayerControl(true);
                ReleasePoseObservation();
                return true;
            });
            NativeInteractionState = 1;
            PersistNativeThreePhaseState();
            return true;
        }

        internal bool TryFindNativeApproach(GameScene scene, IGameEntity player, out Vector3 target)
        {
            Vector3 role = player.Transform.Position;
            Vector3 center = ObjectInfo.GameBoxPosition.ToUnityPosition();
            target = role;
            if (Vector3.Distance(role, center) < 24f / 20f)
                return true;
            center.y = role.y;
            Vector3 direction = (role - center).normalized;
            float radius = 0f;
            if (TryGetNativeRawBox(out var box))
            {
                Quaternion rotation = new GameBoxVector3(ObjectInfo.GameBoxXRotation,
                    ObjectInfo.GameBoxYRotation, ObjectInfo.GameBoxZRotation).ToUnityQuaternion();
                Vector3 basisX = box.Transform.GetColumn(0), basisY = box.Transform.GetColumn(1), basisZ = box.Transform.GetColumn(2);
                basisX.x = -basisX.x;
                basisY.x = -basisY.x;
                basisZ.x = -basisZ.x;
                radius = (Mathf.Abs(Vector3.Dot(direction, rotation * basisX)) * box.Size.x +
                    Mathf.Abs(Vector3.Dot(direction, rotation * basisY)) * box.Size.y +
                    Mathf.Abs(Vector3.Dot(direction, rotation * basisZ)) * box.Size.z) / 40f;
            }
            target = center + direction * (radius + 24f / 20f);
            if (Vector3.Distance(role, target) >= 600f / 20f)
                return false;
            var map = NativeMap?.GetNativeObjectOwnershipMap(scene);
            if (map == null)
                return false;
            float height = map.GetGroundHeight(ObjectInfo.LayerIndex, target);
            if (!float.IsFinite(height) || MathF.Abs(height - role.y) > 36f / 20f)
                return false;
            if (player.GetComponent<ActorMovementController>().GetCurrentLayerIndex() != ObjectInfo.LayerIndex)
                return false;
            var tilemap = scene.GetTilemap();
            Vector2Int from = tilemap.GetTilePosition(role, ObjectInfo.LayerIndex);
            Vector2Int to = tilemap.GetTilePosition(target, ObjectInfo.LayerIndex);
            return SavingPointInteractionRules.IsStraightLineClear(from, to, (x, y) =>
                tilemap.TryGetTile(new Vector2Int(x, y), ObjectInfo.LayerIndex, out var step) &&
                map.CanGoTile(ObjectInfo.LayerIndex, x, y, ObjectInfo.Id, step.DistanceToNearestObstacle));
        }

        private bool PollApproach()
        {
            if (!_approachStarted)
            {
                _approachStarted = true;
                NativePlayerManager?.AddControlLocker(_machineControl);
                _nativeMovement.BeginNativeMechanismApproach(this);
            }
            var map = NativeMap?.GetNativeObjectOwnershipMap(_nativeScene);
            if (map == null)
                return RejectApproach();
            bool invalidHeight = false;
            int movementLayer = _nativeMovement.GetCurrentLayerIndex();
            var result = _nativeMovement.TickNativeMechanismApproach(this, _approachTarget, _rawCallbackDelta,
                point =>
                {
                    if (!_nativeScene.GetTilemap().TryGetTile(point, movementLayer, out var tile))
                        return false;
                    Vector2Int cell = _nativeScene.GetTilemap().GetTilePosition(point, movementLayer);
                    return map.CanGoMovementTile(movementLayer, cell.x, cell.y, tile.DistanceToNearestObstacle);
                }, point =>
                {
                    float ground = map.GetGroundHeight(movementLayer, point) + 2f / 20f;
                    invalidHeight |= !float.IsFinite(ground);
                    return ground;
                });
            if (invalidHeight)
            {
                _nativeMovement.EndNativeMechanismApproach(this);
                NativePlayerManager?.RemoveControlLocker(_machineControl);
                _nativeActions.Clear();
                NativeInteractionState = 0;
                PersistNativeThreePhaseState();
                EngineLogger.LogWarning("Native55 approach rejected an undefined native ground-height sample.");
                return true;
            }
            Vector3 remainder = _nativePlayer.Transform.Position - _approachTarget;
            remainder.y = 0f;
            if (result == ActorMovementController.NativeMechanismMoveResult.Canceled)
                return RejectApproach();
            if (result == ActorMovementController.NativeMechanismMoveResult.Moving && remainder.magnitude > 1f / 20f)
                return false;
            _nativeMovement.EndNativeMechanismApproach(this);
            if (remainder.magnitude > 36f / 20f)
                return RejectApproach();
            if (remainder.magnitude < 1f / 20f)
            {
                Vector3 position = _nativePlayer.Transform.Position;
                position.x = _approachTarget.x;
                position.z = _approachTarget.z;
                _nativePlayer.Transform.Position = position;
            }
            ObservePose(this);
            var updatedInfo = ObjectInfo;
            updatedInfo.SwitchState = ObjectInfo.SwitchState == 0 ? (byte)1 : (byte)0;
            ObjectInfo = updatedInfo;
            if (ObjectInfo.Times is > 0 and < 255)
            {
                var updatedInfo2 = ObjectInfo;
                updatedInfo2.Times--;
                ObjectInfo = updatedInfo2;
            }
            PersistNativeThreePhaseState();
            return true;
        }

        private bool RejectApproach()
        {
            _nativeMovement?.EndNativeMechanismApproach(this);
            NativePlayerManager?.RemoveControlLocker(_machineControl);
            _nativeScene.SetNativeMechanismPlayerControl(true);
            _nativeActions.Remove(NativeThreePhaseActionTimeline.Kind.Check);
            _nativeActions.Remove(NativeThreePhaseActionTimeline.Kind.Disable);
            _nativeActions.Remove(NativeThreePhaseActionTimeline.Kind.Enable);
            Pal3.Instance.Execute(new UIDisplayNoteCommand("距离太远，无法操作机关。"));
            if (!IsNativeActionCurrent())
                return true;
            NativeInteractionState = 0;
            PersistNativeThreePhaseState();
            // Native invalidates selected slots in place. The first hole stops
            // later rotation/bridge callbacks; it does not cancel every action.
            return true;
        }

        private bool IsNativeActionCurrent() => _nativeScene != null &&
            ReferenceEquals(ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene(), _nativeScene) &&
            ReferenceEquals(_nativeScene.GetSceneObject(ObjectInfo.Id), this);

        private bool PollCheck()
        {
            if (_checkWaiter == null)
            {
                _checkWaiter = new WaitUntilCanceled();
                Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(ObjectInfo.Id));
                if (!IsNativeActionCurrent())
                    return true;
                _nativePlayer.GetComponent<ActorActionController>().PerformAction(ActorActionType.Check, true, 1, _checkWaiter);
            }
            return !_checkWaiter.ShouldWait();
        }

        private IEnumerable<ThreePhaseSwitchObject> MatchingSwitches() => _nativeScene.GetSceneObjects()
            .OfType<ThreePhaseSwitchObject>().Where(item => item.IsNativeThreePhase &&
                (int)item.ObjectInfo.GetParameterValue(0) == _group);

        private IEnumerable<ThreePhaseBridgeObject> MatchingBridges() => _nativeScene.GetSceneObjects()
            .OfType<ThreePhaseBridgeObject>().Where(item => item.IsNativeThreePhase && item.ObjectInfo.LinkedObjectGroupId == _group);

        private bool PollRotation()
        {
            if (!_rotationStarted)
            {
                _rotationStarted = true;
                _stageElapsed = 0f;
                _rotationFrom = _actionPhase is 1 or 3 ? ObjectInfo.GameBoxZRotation : 0f;
                SetRotationDone(false);
                foreach (var item in MatchingSwitches())
                    ObservePose(item);
                PlaySfxIfAny();
                if (!IsNativeActionCurrent())
                    return true;
            }
            _stageElapsed = Math.Min(2.6f, _stageElapsed + _callbackDelta);
            if (_stageElapsed >= 2.6f)
                SetRotationDone(true);
            float target = _actionPhase == 0 ? 30f : _actionPhase == 2 ? -30f : 0f;
            float angle = Mathf.LerpUnclamped(_rotationFrom, target, _stageElapsed / 2.6f);
            foreach (var item in MatchingSwitches())
                item.SetNativeZRotation(angle);
            if (!RotationDone())
                return false;
            int phase = _actionPhase is 1 or 3 ? NativePhase == 1 ? 2 : NativePhase == 3 ? 0 : NativePhase : _actionPhase + 1;
            foreach (var item in MatchingSwitches())
                item.NativePhase = phase;
            return true;
        }

        private void SetRotationDone(bool done)
        {
            if (_actionPhase == 0)
                NativeProcess.RotationPositiveDone = done;
            else if (_actionPhase == 2)
                NativeProcess.RotationNegativeDone = done;
            else
                NativeProcess.RotationZeroDone = done;
        }

        private bool RotationDone() => _actionPhase == 0 ? NativeProcess.RotationPositiveDone :
            _actionPhase == 2 ? NativeProcess.RotationNegativeDone : NativeProcess.RotationZeroDone;

        internal static Vector3 SelectNativeBridgeCameraTarget(IEnumerable<NativeMinimapObjectMap.NativeObb> boxes)
        {
            float threshold = 100000f;
            Vector3 camera = Vector3.zero;
            foreach (NativeMinimapObjectMap.NativeObb box in boxes)
            {
                if (threshold > box.Transform.m13)
                {
                    // PAL3A 0x433EAD compares ty, but 0x433EB5 loads yw for the next comparison.
                    // In Unity's transposed matrix this is m31, zero for the affine M13 boxes.
                    // Their positive heights therefore keep the first match in scene order.
                    threshold = box.Transform.m31;
                    camera = new GameBoxVector3(box.Transform.m03, box.Transform.m13, box.Transform.m23).ToUnityPosition();
                }
            }

            return camera;
        }

        private bool PollBridge()
        {
            if (!_bridgeStarted)
            {
                _bridgeStarted = true;
                _stageElapsed = 0f;
                NativeProcess.BridgeDistance = _distance;
                NativeProcess.BridgeMovementDone = false;
                var bridgeBoxes = new List<NativeMinimapObjectMap.NativeObb>();
                foreach (var item in MatchingBridges())
                {
                    ObservePose(item);
                    item.CaptureNativeAxisOrigin(_axis);
                    if (item.TryGetNativeRawBox(out var box))
                        bridgeBoxes.Add(box);
                }
                NativeCamera?.BindNativeThreePhasePoint(SelectNativeBridgeCameraTarget(bridgeBoxes));
                PlaySfx("wg017");
                if (!IsNativeActionCurrent())
                    return true;
            }
            _stageElapsed = Math.Min(2f, _stageElapsed + _callbackDelta);
            if (_stageElapsed >= 2f)
                NativeProcess.BridgeMovementDone = true;
            foreach (var item in MatchingBridges())
            {
                float origin = item.ObjectInfo.GetParameterValue(_axis);
                float target = 0f;
                if (_actionPhase is 0 or 2)
                {
                    float direction = _axis == 0 ? _sign < 0 ? 1f : -1f : _sign < 0 ? -1f : 1f;
                    if (_actionPhase == 2)
                        direction = -direction;
                    target = origin + direction * NativeProcess.BridgeDistance;
                }
                item.SetNativeAxisPosition(_axis, Mathf.LerpUnclamped(origin, target, _stageElapsed / 2f));
                item.WriteNativeThreePhaseFootprint(_nativeScene, NativeMap);
            }
            if (!NativeProcess.BridgeMovementDone)
                return false;
            NativeInteractionState = 0;
            NativeCamera?.BindNativeThreePhasePlayer();
            NativeProcess.PublishCycle(_actionPhase);
            PersistNativeThreePhaseState();
            return true;
        }

        private void ObservePose(NativeThreePhaseObject item)
        {
            if (_observedPoses.Add(item))
                NativeMap?.BeginNativeObjectPoseUpdate(_nativeScene, item.ObjectInfo.Id);
        }

        private void ReleasePoseObservation()
        {
            foreach (var item in _observedPoses)
                NativeMap?.EndNativeObjectPoseUpdate(_nativeScene, item.ObjectInfo.Id);
            _observedPoses.Clear();
        }

        internal void TickNativeThreePhaseActions(GameScene scene, float delta)
        {
            if (!IsNativeThreePhase || _nativeScene != scene || !_nativeActions.HasPendingActions)
                return;
            _rawCallbackDelta = delta;
            _callbackDelta = delta * NativeActionTimeScale;
            _nativeActions.Tick(_callbackDelta);
        }

        internal void CancelNativeThreePhaseActions()
        {
            _nativeActions.Clear();
            _nativeMovement?.EndNativeMechanismApproach(this);
            _checkWaiter?.CancelWait();
            _checkWaiter = null;
            NativePlayerManager?.RemoveControlLocker(_machineControl);
            ReleasePoseObservation();
            _approachStarted = _rotationStarted = _bridgeStarted = false;
            _nativeScene = null;
        }

        internal void ApplyNativeThreePhasePostArchive(GameScene scene)
        {
            if (!IsNativeThreePhase || NativeProcess == null || NativeProcess.Cycle < 0 ||
                !SceneInfo.CityName.Equals("m13", StringComparison.OrdinalIgnoreCase))
                return;
            _nativeScene = scene;
            _axis = (int)ObjectInfo.GetParameterValue(1);
            _group = (int)ObjectInfo.GetParameterValue(0);
            _sign = ObjectInfo.GetParameterValue(3);
            int cycle = NativeProcess.Cycle;
            NativeProcess.PostArchiveDistance ??= ObjectInfo.GetParameterValue(2);
            NativePhase = cycle;
            foreach (var bridge in MatchingBridges())
            {
                ObservePose(bridge);
                float value = 0f;
                if (cycle is 0 or 2)
                {
                    float direction = _axis == 0 ? _sign < 0 ? 1f : -1f : _sign < 0 ? -1f : 1f;
                    if (cycle == 2)
                        direction = -direction;
                    value = direction * NativeProcess.PostArchiveDistance.Value;
                }
                bridge.SetNativeAxisPosition(_axis, value);
                bridge.WriteNativeThreePhaseFootprint(scene, NativeMap);
            }
            foreach (var item in MatchingSwitches())
            {
                ObservePose(item);
                item.NativePhase = (cycle + 1) % 4;
                item.SetNativeZRotation(cycle == 0 ? 30f : cycle == 2 ? -30f : 0f);
            }
            ReleasePoseObservation();
        }
    }
}
#endif
