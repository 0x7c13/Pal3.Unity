// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Minimap;
    using State;
    using UnityEngine;

    public sealed partial class LiftingPlatformObject
    {
        private bool _nativePoseObserved;
        private SceneObject _nativeObservedCarried;
        private bool _nativeLiftPlayer;
        private IDisposable _nativeLiftFocus;
        private InteractionContext? _nativeInteractionContext;

        private void SetNativePlatformState(byte state)
        {
            ScriptMovementSpecialState = state;
            var states = ServiceLocator.Instance.Get<SceneStateManager>();
            states.SetScriptObjectSpecialState(SceneInfo, ObjectInfo.Id, state);
            states.SetLiftingPlatformNonBlocking(SceneInfo, ObjectInfo.Id, RuntimeNonBlocking);
        }

        internal IEnumerator BeginNativeLift(InteractionContext context)
        {
            var platform = _platformController;
            if (platform == null || ScriptMovementSpecialState is not (0 or 2) || !IsInteractableBasedOnTimesCount())
                return null;
            _nativeLiftPlayer = IsPlayerOnNativePlatform(context.CurrentScene, context.PlayerActorGameEntity);
            _nativeInteractionContext = context;
            SetNativePlatformState(ScriptMovementSpecialState == 0 ? (byte)1 : (byte)3);
            PlaySfxIfAny();
            _nativeLiftFocus = FocusOnLift(ScriptMovementSpecialState == 1);
            return WaitForArrival();

            IEnumerator WaitForArrival()
            {
                // An unloaded room no longer ticks this platform.
                using (_nativeLiftPlayer ? BeginRideCameraOrbit(context, _nativeLiftFocus) : null)
                {
                    while (ReferenceEquals(platform, _platformController) && ScriptMovementSpecialState is 1 or 3)
                        yield return null;
                }
                while (ReferenceEquals(platform, _platformController) && HasPendingScriptMovement)
                    yield return null;
            }
        }

        private bool IsPlayerOnNativePlatform(GameScene scene, Engine.Core.Abstraction.IGameEntity player)
        {
            if (player.IsNullOrDisposed() || player.GetComponent<ActorMovementController>().GetCurrentLayerIndex() != ObjectInfo.LayerIndex)
                return false;
            var ownership = ServiceLocator.Instance.Get<MinimapManager>().GetInteractionObjectMap(scene);
            if (ownership == null)
                return false;
            var resources = ServiceLocator.Instance.Get<GameResourceProvider>();
            ScnFile file = resources.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath(SceneInfo.CityName, SceneInfo.SceneName));
            int allocation = Array.FindIndex(file.ObjectInfos, info => info.Id == ObjectInfo.Id);
            Vector2Int tile = scene.GetTilemap().GetTilePosition(player.Transform.Position, ObjectInfo.LayerIndex);
            if (allocation < 0)
                return false;
            if (ownership.GetOwner(ObjectInfo.LayerIndex, tile.x, tile.y) == allocation)
                return true;

            // Both the carried switch and the walkable rim outside its NAV
            // footprint follow the deck. Use the actual platform contact.
            return ObjectInfo.Parameters[2] > 0 &&
                player.GetComponent<ActorMovementController>().IsRidingPlatform(_platformController);
        }

        internal void RestoreLegacyRiderLayer(GameScene scene, int playerId)
        {
            // Old saves can put the player at the carried switch's new height
            // but on the previous layer. Trigger contacts are not rebuilt yet.
            if (_platformController == null || ObjectInfo.Parameters[1] == 0 || ObjectInfo.Parameters[2] == 0 ||
                ScriptMovementSpecialState is not (0 or 2))
                return;

            var player = scene.GetActorGameEntity(playerId);
            var movement = player.GetComponent<ActorMovementController>();
            bool wrongLayer = movement.GetCurrentLayerIndex() != ObjectInfo.LayerIndex;
            bool towerLift = SceneInfo.Is("m11", "4");
            if (!wrongLayer && !towerLift)
                return;

            // Native replay may have just moved the collider to the upper stop.
            // Its bounds can still describe the lower stop until the next physics tick.
            Physics.SyncTransforms();
            var position = player.Transform.Position;
            if (!_platformController.IsPlayerOnDeck(playerId, position) ||
                !_platformController.ContainsStandingPoint(position))
                return;

            if (wrongLayer)
                movement.SetNavLayer(ObjectInfo.LayerIndex);

            // Older saves could leave the rider on the padded trigger over the
            // shaft. From there the switch still works but the lift leaves alone.
            if (!towerLift || _platformController.AllowsStandingAt(position, ObjectInfo.LayerIndex) ||
                (scene.GetTilemap().TryGetTile(position, ObjectInfo.LayerIndex, out var floor) && floor.IsWalkable() &&
                 MathF.Abs(floor.GameBoxYPosition.ToUnityYPosition() - position.y) <= scene.MaxWalkingStep))
                return;

            var pose = _platformController.GetCollider().transform;
            Bounds deck = GetMeshBounds();
            // Stay just inside the edge after converting back to world space.
            deck.Expand(new Vector3(-.02f, 0f, -.02f));
            Vector3 restored = pose.TransformPoint(deck.ClosestPoint(pose.InverseTransformPoint(position)));
            restored.y = _platformController.GetPlatformHeight();
            if (_platformController.AllowsStandingAt(restored, ObjectInfo.LayerIndex))
                player.Transform.Position = restored;
        }

        internal void TickNativePlatform(GameScene scene, float deltaTime)
        {
            if (!IsActivated || GetGameEntity().IsNullOrDisposed() || ScriptMovementSpecialState is not (1 or 3))
                return;
            var ownership = ServiceLocator.GetExisting<MinimapManager>();
            if (!_nativePoseObserved)
            {
                ownership?.BeginNativeObjectPoseUpdate(scene, ObjectInfo.Id);
                _nativeObservedCarried = ObjectInfo.Parameters[2] == 0 ? null : scene.GetSceneObject(ObjectInfo.Parameters[2]);
                if (_nativeObservedCarried != null)
                    ownership?.BeginNativeObjectPoseUpdate(scene, _nativeObservedCarried.ObjectInfo.Id);
                _nativePoseObserved = true;
            }
            bool up = ScriptMovementSpecialState == 1;
            Vector3 position = GetGameEntity().Transform.Position;
            float target = (up ? ObjectInfo.GetParameterValue(0) : ObjectInfo.GameBoxPosition.Y).ToUnityYPosition();
            position.y += (up ? 1f : -1f) * (30f / 20f) * deltaTime;
            bool complete = up ? position.y >= target : position.y <= target;
            if (complete)
            {
                position.y = target;
                // Hiding a moving lift ends the original interaction. A resumed
                // lift transfers only a rider on the replacement deck, checked
                // before the final step changes the deck height and layer.
                if (!_nativeInteractionContext.HasValue && ObjectInfo.Parameters[1] != 0)
                {
                    int playerId = ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId();
                    var player = scene.GetActorGameEntity(playerId);
                    _nativeLiftPlayer = !player.IsNullOrDisposed() &&
                        player.GetComponent<ActorMovementController>().IsRidingPlatform(_platformController);
                }
            }
            GetGameEntity().Transform.Position = position;
            if (complete)
            {
                SetNativePlatformState(up ? (byte)2 : (byte)0);
                var updatedInfo = ObjectInfo;
                updatedInfo.IsNonBlocking = 1;
                ObjectInfo = updatedInfo;
                MarkNonBlocking();
                if (ObjectInfo.Parameters[1] != 0)
                    MoveNativePlatformLayer(scene, ownership);
            }
            MoveNativeCarriedObject(scene, ownership);
            if (ScriptMovementSpecialState is not (1 or 3))
            {
                _nativeLiftPlayer = false;
                if (complete)
                {
                    var focus = _nativeLiftFocus;
                    EnqueueScriptMovementDelay(2f, () => focus?.Dispose());
                }
                else
                    _nativeLiftFocus?.Dispose();
                EndNativePoseObservation(scene, ownership);
                InteractionContext context = _nativeInteractionContext ?? new InteractionContext
                {
                    CurrentScene = scene,
                    InitObjectId = ObjectInfo.Id,
                    PlayerActorGameEntity = scene.GetActorGameEntity(ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId()),
                };
                _nativeInteractionContext = null;
                scene.StartNativeObjectAction(ActivateOrInteractWithObjectIfAnyAsync(context, ObjectInfo.LinkedObjectId));
                ExecuteScriptIfAny();
            }
        }

        private void MoveNativePlatformLayer(GameScene scene, MinimapManager ownership)
        {
            int oldLayer = ScriptMovementSpecialState == 2 ? 0 : 1;
            int newLayer = ScriptMovementSpecialState == 2 ? 1 : 0;
            if (newLayer >= scene.GetTilemap().GetLayerCount())
                return;
            var updatedInfo = ObjectInfo;
            updatedInfo.LayerIndex = (byte)newLayer;
            ObjectInfo = updatedInfo;
            ownership?.TransferNativeObjectLayer(scene, ObjectInfo.Id, oldLayer, newLayer, newLayer);
            NativeMapLayer = newLayer;
            _platformController?.SetLayerIndex(newLayer);
            Pal3.Instance.Execute(new SceneSaveGlobalObjectLayerIndexCommand(SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id, (byte)newLayer));
            if (_nativeLiftPlayer)
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId(), newLayer));
        }

        internal void MoveNativeCarriedObject(GameScene scene, MinimapManager ownership)
        {
            ApplyNativeDependentPlatform(scene, ownership);
            SceneObject carried = ObjectInfo.Parameters[2] == 0 ? null : scene.GetSceneObject(ObjectInfo.Parameters[2]);
            if (carried == null || ReferenceEquals(carried, this))
                return;
            Vector3 position = carried.ScriptMovementPosition;
            position.y = ScriptMovementPosition.y;
            carried.SetRuntimeMovementPosition(position);
            var updatedInfo = carried.ObjectInfo;
            updatedInfo.GameBoxPosition.Y = position.ToGameBoxPosition().Y;
            carried.ObjectInfo = updatedInfo;
            Pal3.Instance.Execute(new SceneSaveGlobalObjectPositionCommand(SceneInfo.CityName, SceneInfo.SceneName, carried.ObjectInfo.Id,
                carried.ObjectInfo.GameBoxPosition.X, carried.ObjectInfo.GameBoxPosition.Y, carried.ObjectInfo.GameBoxPosition.Z));
            int oldLayer = carried.ObjectInfo.LayerIndex;
            int newLayer = ObjectInfo.LayerIndex;
            if (oldLayer != newLayer)
            {
                ownership?.TransferNativeObjectLayer(scene, carried.ObjectInfo.Id, oldLayer, newLayer, oldLayer);
                carried.NativeMapLayer = newLayer;
                var updatedInfo2 = carried.ObjectInfo;
                updatedInfo2.LayerIndex = (byte)newLayer;
                carried.ObjectInfo = updatedInfo2;
                Pal3.Instance.Execute(new SceneSaveGlobalObjectLayerIndexCommand(SceneInfo.CityName, SceneInfo.SceneName,
                    carried.ObjectInfo.Id, (byte)newLayer));
            }
        }

        private void EndNativePoseObservation(GameScene scene, MinimapManager ownership)
        {
            ownership?.EndNativeObjectPoseUpdate(scene, ObjectInfo.Id);
            if (_nativeObservedCarried != null)
                ownership?.EndNativeObjectPoseUpdate(scene, _nativeObservedCarried.ObjectInfo.Id);
            _nativeObservedCarried = null;
            _nativePoseObserved = false;
        }

        internal void SyncNativePlatformLayer() => _platformController?.SetLayerIndex(ObjectInfo.LayerIndex);

        internal void BindCreatedNativeObjects(GameScene scene, MinimapManager ownership)
        {
            SceneObject carried = ObjectInfo.Parameters[2] == 0 ? null : scene.GetSceneObject(ObjectInfo.Parameters[2]);
            ownership?.BeginNativeObjectPoseUpdate(scene, ObjectInfo.Id);
            if (carried != null)
                ownership?.BeginNativeObjectPoseUpdate(scene, carried.ObjectInfo.Id);
            try
            {
                MoveNativeCarriedObject(scene, ownership);
            }
            finally
            {
                ownership?.EndNativeObjectPoseUpdate(scene, ObjectInfo.Id);
                if (carried != null)
                    ownership?.EndNativeObjectPoseUpdate(scene, carried.ObjectInfo.Id);
            }
        }

        private void ApplyNativeDependentPlatform(GameScene scene, MinimapManager ownership)
        {
            if (string.IsNullOrEmpty(ObjectInfo.DependentSceneName) || ObjectInfo.DependentObjectId == byte.MaxValue)
                return;
            var states = ServiceLocator.Instance.Get<SceneStateManager>();
            if (!states.TryGetSceneObjectStateOverride(SceneInfo.CityName, ObjectInfo.DependentSceneName,
                    ObjectInfo.DependentObjectId, out var dependency) || dependency.SwitchState is not > 0)
                return;
            Vector3 position = ScriptMovementPosition;
            position.y = ObjectInfo.GetParameterValue(0).ToUnityYPosition();
            SetRuntimeMovementPosition(position);
            var updatedInfo = ObjectInfo;
            updatedInfo.GameBoxPosition.Y = ObjectInfo.GetParameterValue(0);
            ObjectInfo = updatedInfo;
            SetNativePlatformState(2);
            var updatedInfo2 = ObjectInfo;
            updatedInfo2.IsNonBlocking = 1;
            ObjectInfo = updatedInfo2;
            MarkNonBlocking();
            Pal3.Instance.Execute(new SceneSaveGlobalObjectPositionCommand(SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id,
                ObjectInfo.GameBoxPosition.X, ObjectInfo.GameBoxPosition.Y, ObjectInfo.GameBoxPosition.Z));
            if (ObjectInfo.GetParameterValue(1) != 0f)
                MoveNativePlatformLayer(scene, ownership);
        }

        internal void ReplayNativePlatformRestore(GameScene scene, MinimapManager ownership, NativeScriptObjectRestore restore,
            object preCopyToken = null)
        {
            if (restore.IgnoreSavedRecord)
            {
                ownership?.ReplayScriptObjectRestore(scene, ObjectInfo.Id, NativeObjectRestorePlacement.RetainCreated);
                return;
            }
            SceneObject carried = ObjectInfo.Parameters[2] == 0 ? null : scene.GetSceneObject(ObjectInfo.Parameters[2]);
            ownership?.BeginNativeObjectPoseUpdate(scene, ObjectInfo.Id);
            if (carried != null)
                ownership?.BeginNativeObjectPoseUpdate(scene, carried.ObjectInfo.Id);
            try
            {
                if (restore.SpecialState == 2)
                    ownership?.ReplayScriptObjectRestore(scene, ObjectInfo.Id, NativeObjectRestorePlacement.ClearCreated,
                        clearBeforeRecordCopy: true, preCopyToken: preCopyToken);
                bool dependent = !string.IsNullOrEmpty(ObjectInfo.DependentSceneName) && ObjectInfo.DependentObjectId != byte.MaxValue;
                if (!dependent && restore.SpecialState == 2)
                {
                    Vector3 position = ScriptMovementPosition;
                    position.y = ObjectInfo.GetParameterValue(0).ToUnityYPosition();
                    SetRuntimeMovementPosition(position);
                    var updatedInfo = ObjectInfo;
                    updatedInfo.IsNonBlocking = 1;
                    ObjectInfo = updatedInfo;
                    MarkNonBlocking();
                    if (ObjectInfo.GetParameterValue(1) != 0f)
                        MoveNativePlatformLayer(scene, ownership);
                }
                if (dependent || restore.SpecialState == 2)
                    MoveNativeCarriedObject(scene, ownership);
                if (ObjectInfo.ScriptMoved != 0)
                    SetRuntimeMovementPosition(ObjectInfo.GameBoxPosition.ToUnityPosition());
                if (!dependent && restore.SpecialState == 2)
                    ownership?.EndScriptObjectMovement(scene, ObjectInfo.Id);
                SyncNativePlatformLayer();
                ownership?.ReplayScriptObjectRestore(scene, ObjectInfo.Id, NativeObjectRestorePlacement.RetainCreated);
            }
            finally
            {
                ownership?.EndNativeObjectPoseUpdate(scene, ObjectInfo.Id);
                if (carried != null)
                    ownership?.EndNativeObjectPoseUpdate(scene, carried.ObjectInfo.Id);
            }
        }
    }
}
#endif
