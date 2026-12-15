// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.Primitives;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Minimap;
    using Actor.Controllers;
    using UnityEngine;

    public abstract partial class SceneObject
    {
        private bool CanStartNativeChest41() => (int)ObjectInfo.Type == 41 && NativeChestOwnerIsCurrent() && IsActivated &&
            ObjectInfo.Times != 0 && _nativeChest.InteractionState == 0 && _nativeChest41Owner == null &&
            ModelType == SceneObjectModelType.CvdModel;

        internal bool CanInteractNativeChest41FromPointer(GameScene scene, IGameEntity player)
        {
            if (!CanStartNativeChest41() || player.IsNullOrDisposed() ||
                !IsDirectlyInteractable(Vector3.Distance(player.Transform.Position, ScriptMovementPosition)) ||
                _nativeChestBounds is not { } box)
                return false;
            int layer = player.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            if (layer != ObjectInfo.LayerIndex)
                return false;
            Vector3 role = player.Transform.Position;
            Vector3 center = ScriptMovementPosition;
            Vector3 target = role;
            if (Vector3.Distance(role, center) >= 36f / 20f)
            {
                center.y = role.y;
                Vector3 direction = (role - center).normalized;
                Quaternion rotation = new GameBoxVector3(ObjectInfo.GameBoxXRotation,
                    ObjectInfo.GameBoxYRotation, ObjectInfo.GameBoxZRotation).ToUnityQuaternion();
                Vector3 basisX = box.Transform.GetColumn(0), basisY = box.Transform.GetColumn(1), basisZ = box.Transform.GetColumn(2);
                basisX.x = -basisX.x;
                basisY.x = -basisY.x;
                basisZ.x = -basisZ.x;
                float radius = (Mathf.Abs(Vector3.Dot(direction, rotation * basisX)) * box.Size.x +
                    Mathf.Abs(Vector3.Dot(direction, rotation * basisY)) * box.Size.y +
                    Mathf.Abs(Vector3.Dot(direction, rotation * basisZ)) * box.Size.z) / 40f;
                target = center + direction * (radius + 36f / 20f);
            }
            // The existing modern A41 action has no native approach owner.
            // Pointer selection must honor its authored direct-interaction
            // range and accessible same-layer stance before starting rewards.
            var owners = ServiceLocator.Instance.Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            if (owners == null)
                return false;
            float height = owners.GetGroundHeight(layer, target);
            if (!float.IsFinite(height) || MathF.Abs(height - role.y) > 36f / 20f)
                return false;
            Tilemap tiles = scene.GetTilemap();
            return SavingPointInteractionRules.IsStraightLineClear(tiles.GetTilePosition(role, layer),
                tiles.GetTilePosition(target, layer), (x, y) => tiles.TryGetTile(new Vector2Int(x, y), layer, out var step) &&
                    owners.CanGoTile(layer, x, y, ObjectInfo.Id, step.DistanceToNearestObstacle));
        }

        // A41's existing gameplay route now writes the same canonical Sub as
        // generic87 and raw restoration. It does not pretend to serialize its
        // asynchronous action or create a queued animation on load.
        internal IEnumerator InteractNativeChest41Async(InteractionContext context)
        {
            if (!context.StartedByPlayer || context.InitObjectId != ObjectInfo.Id || !CanStartNativeChest41())
                yield break;
            object owner = new();
            _nativeChest41Owner = owner;
            _nativeChest.InteractionCount = unchecked(_nativeChest.InteractionCount + 1);
            _nativeChest.InteractionState = 1;
            ServiceLocator.Instance.Get<PlayerActorManager>().AddControlLocker(_nativeChestControl);
            bool completed = false;
            try
            {
                Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
                Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(ObjectInfo.Id));
                Pal3.Instance.Execute(new ActorPerformActionCommand(ActorConstants.PlayerActorVirtualID,
                    ActorConstants.ActionToNameMap[ActorActionType.Check], 1));
                PlaySfx("wg011");
                StartNativeChestAnimation(reset: false);
                PersistNativeChestStateCore();
                while (IsNativeChest41InteractionCurrent(owner) && IsActivated && !ConsumeNativeChestAnimationIsOver())
                    yield return null;
                if (!IsNativeChest41InteractionCurrent(owner) || !IsActivated)
                    yield break;
                completed = true;
                HoldNativeChestAnimation();
                _nativeChest.AnimationCompleted = 1;
                _nativeChest.SubState = 2;
                _nativeChest.InteractionState = 0;
                var updatedInfo = ObjectInfo;
                // The native type 41 action flips Info.switch once on arrival.
                // Our interrupted openings roll back to a closed chest, so commit
                // the flip with the reward. Open archives have both Times 0 and 1.
                updatedInfo.SwitchState = updatedInfo.SwitchState == 0 ? (byte)1 : (byte)0;
                updatedInfo.InitActive = 0;
                ObjectInfo = updatedInfo;
                ServiceLocator.Instance.Get<MinimapManager>().WriteNativeChestFootprint(_nativeChestScene, ObjectInfo.Id, clear: true);
                _nativeChestScene.SetNativeChestActivation(this, false);
                ExecuteScriptIfAny();
                for (int index = 0; index < 4; index++)
                    if (ObjectInfo.GetParameterValue(index) > 0f)
                        Pal3.Instance.Execute(new InventoryAddItemCommand((int)ObjectInfo.GetParameterValue(index), 1));
                if (ObjectInfo.GetParameterValue(5) > 0f)
                    Pal3.Instance.Execute(new InventoryAddMoneyCommand((int)ObjectInfo.GetParameterValue(5)));
                PersistNativeChestState();
            }
            finally
            {
                EndNativeChest41Interaction(owner, completed);
            }
        }

        private bool IsNativeChest41InteractionCurrent(object owner) =>
            ReferenceEquals(owner, _nativeChest41Owner) && NativeChestOwnerIsCurrent();

        private void ResetNativeChestAnimationToClosed()
        {
            _nativeChestModel?.Reset(0f);
            _nativeChestModel?.SetTimeScale(0f);
            _nativeChestModel?.Update(0d);
            while (ConsumeNativeChestAnimationIsOver())
            {
            }
            SynchronizeNativeChestPose();
        }

        private void EndNativeChest41Interaction(object owner, bool completed)
        {
            if (!ReferenceEquals(owner, _nativeChest41Owner))
                return;
            _nativeChest41Owner = null;
            if (!completed)
            {
                if (_nativeChest != null && _nativeChest.InteractionState != 0)
                    _nativeChest.InteractionState = 0;
                ResetNativeChestAnimationToClosed();
                PersistNativeChestStateCore();
            }
            ReleaseNativeChestControl();
        }

        internal void CancelNativeChest41Interaction(bool persistIfCurrent)
        {
            if (_nativeChest41Owner == null)
                return;
            _nativeChest41Owner = null;
            if (_nativeChest != null && _nativeChest.InteractionState != 0)
                _nativeChest.InteractionState = 0;
            ResetNativeChestAnimationToClosed();
            if (persistIfCurrent)
                PersistNativeChestStateCore();
            ReleaseNativeChestControl();
        }
    }
}
#endif
