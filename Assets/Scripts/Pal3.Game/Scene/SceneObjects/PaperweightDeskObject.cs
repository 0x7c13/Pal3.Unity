// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using System.IO;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Core.Utilities;
    using Data;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Minimap;
    using Script;
    using Script.Waiter;
    using UnityEngine;

    [ScnSceneObject(SceneObjectType.PaperweightDesk)]
    public sealed class PaperweightDeskObject : SceneObject
    {
        private const float MAX_INTERACTION_DISTANCE = 2f;
        private GameScene.PaperweightSelection _selection;
        private int _nativeGeneration;
        private string _boundsPath;
        private NativeMinimapObjectMap.NativeObb? _bounds;

        internal int NativePaperweightGeneration => _nativeGeneration;

        internal bool HasNativePaperweightWork => _selection?.IsCurrent == true;

        public PaperweightDeskObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override bool IsDirectlyInteractable(float distance) =>
            IsActivated && ObjectInfo.Times != 0 && distance < MAX_INTERACTION_DISTANCE;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        internal float GetNativePaperweightRawWidth(GameScene scene)
        {
            if (_bounds == null || !string.Equals(_boundsPath, ModelFileVirtualPath, StringComparison.OrdinalIgnoreCase))
            {
                _bounds = scene.GetNativePaperweightModelBounds(this);
                _boundsPath = ModelFileVirtualPath;
            }
            if (_bounds is not { } box || !float.IsFinite(box.Size.x) || box.Size.x < 0f)
                throw new InvalidDataException($"Paperweight desk has no loaded raw model bounds: {ModelFileVirtualPath}");
            return box.Size.x;
        }

        internal void EnqueueNativePaperweightDeskInteraction(InteractionContext context)
        {
            context.StartedByPlayer = false; // explicit linked/opcode124 is touch2
            context.CurrentScene?.StartNativeObjectAction(InteractAsync(context));
        }

        public override IEnumerator InteractAsync(InteractionContext context)
        {
            var selection = context.CurrentScene?.BeginNativePaperweightSelection(this, context);
            if (selection == null)
                yield break;
            _selection = selection;
            bool registered = false;
            var movement = context.PlayerActorGameEntity.GetComponent<ActorMovementController>();
            try
            {
                selection.LockControl();
                if (movement == null)
                    yield break;
                if (!TryFindApproach(context, out Vector3 target))
                {
                    if (selection.IsCurrent)
                        ShowNativePaperweightOutOfDistance();
                    yield break;
                }
                RecordInteraction();
                movement.BeginNativeMechanismApproach(selection);
                try
                {
                    var map = ServiceLocator.Instance.Get<MinimapManager>().GetNativeObjectOwnershipMap(context.CurrentScene);
                    bool reached = false;
                    while (selection.IsCurrent)
                    {
                        if (GameTimeProvider.Instance.IsPaused)
                        {
                            yield return null;
                            continue;
                        }
                        int layer = movement.GetCurrentLayerIndex();
                        bool invalidHeight = false;
                        var result = movement.TickNativeMechanismApproach(selection, target, GameTimeProvider.Instance.DeltaTime,
                            point =>
                            {
                                if (!context.CurrentScene.GetTilemap().TryGetTile(point, layer, out var tile))
                                    return false;
                                Vector2Int cell = context.CurrentScene.GetTilemap().GetTilePosition(point, layer);
                                return map.CanGoMovementTile(layer, cell.x, cell.y, tile.DistanceToNearestObstacle);
                            }, point =>
                            {
                                float height = map.GetGroundHeight(layer, point) + 2f / 20f;
                                invalidHeight |= !float.IsFinite(height);
                                return height;
                            });
                        if (invalidHeight || result is ActorMovementController.NativeMechanismMoveResult.Blocked or
                            ActorMovementController.NativeMechanismMoveResult.Canceled)
                            yield break;
                        if (result == ActorMovementController.NativeMechanismMoveResult.Reached)
                        {
                            reached = true;
                            break;
                        }
                        yield return null;
                    }
                    if (!reached)
                        yield break;
                }
                finally
                {
                    movement.EndNativeMechanismApproach(selection);
                }
                if (!selection.IsCurrent)
                    yield break;
                Vector3 position = context.PlayerActorGameEntity.Transform.Position;
                Vector3 center = ScriptMovementPosition;
                Vector3 facing = new(center.x, position.y, center.z);
                if ((facing - position).sqrMagnitude > 0f)
                    context.PlayerActorGameEntity.Transform.LookAt(facing);
                selection.BeginHint();
                if (context.StartedByPlayer && ObjectInfo.ScriptId is > 0 and < ushort.MaxValue)
                {
                    var scripts = ServiceLocator.Instance.Get<ScriptManager>();
                    if (!scripts.TryAddScript(ObjectInfo.ScriptId, false, out PalScriptRunner runner))
                    {
                        Pal3.Instance.Execute(new ScriptFailedToRunNotification(ObjectInfo.ScriptId));
                        yield break;
                    }
                    // Native4349C8 publishes the actual runner and this owner.
                    // It is not just type0's Add(null, runner) registration.
                    scripts.NativeInteractions.Register(this, runner,
                        owner => owner is not PaperweightDeskObject desk || !desk.HasNativePaperweightWork);
                    using var waiter = new WaitUntilScriptFinished(runner);
                    selection.TrackHint(runner, waiter);
                    try
                    {
                        while (selection.IsCurrent && waiter.keepWaiting)
                            yield return null;
                        if (!selection.IsCurrent || waiter.IsCanceled)
                            yield break;
                    }
                    finally
                    {
                        selection.ReleaseHint(cancel: waiter.keepWaiting);
                    }
                }
                if (!selection.IsCurrent)
                    yield break;
                selection.Register();
                registered = selection.IsCurrent;
            }
            finally
            {
                if (!registered)
                    selection.Cancel(resume: true);
            }
        }

        private bool TryFindApproach(InteractionContext context, out Vector3 target)
        {
            Vector3 role = context.PlayerActorGameEntity.Transform.Position;
            Vector3 center = ScriptMovementPosition;
            target = role;
            var movement = context.PlayerActorGameEntity.GetComponent<ActorMovementController>();
            var map = ServiceLocator.Instance.Get<MinimapManager>().GetNativeObjectOwnershipMap(context.CurrentScene);
            if (map == null || movement.GetCurrentLayerIndex() != ObjectInfo.LayerIndex)
                return false;
            // Reuse the accepted modern mechanism approach. This is not a new
            // claim of native navigation/float parity. Bounds remain raw GB.
            if (Vector3.Distance(role, center) >= 24f / 20f)
            {
                center.y = role.y;
                Vector3 direction = (role - center).normalized;
                var box = _bounds.Value;
                Quaternion rotation = new GameBoxVector3(ObjectInfo.GameBoxXRotation,
                    ObjectInfo.GameBoxYRotation, ObjectInfo.GameBoxZRotation).ToUnityQuaternion();
                Vector3 basisX = box.Transform.GetColumn(0), basisY = box.Transform.GetColumn(1), basisZ = box.Transform.GetColumn(2);
                basisX.x = -basisX.x;
                basisY.x = -basisY.x;
                basisZ.x = -basisZ.x;
                float radius = (Mathf.Abs(Vector3.Dot(direction, rotation * basisX)) * box.Size.x +
                    Mathf.Abs(Vector3.Dot(direction, rotation * basisY)) * box.Size.y +
                    Mathf.Abs(Vector3.Dot(direction, rotation * basisZ)) * box.Size.z) / 40f;
                target = center + direction * (radius + 24f / 20f);
            }
            if (Vector3.Distance(role, target) >= 600f / 20f)
                return false;
            float height = map.GetGroundHeight(ObjectInfo.LayerIndex, target);
            if (!float.IsFinite(height) || MathF.Abs(height - role.y) > 36f / 20f)
                return false;
            var tiles = context.CurrentScene.GetTilemap();
            return SavingPointInteractionRules.IsStraightLineClear(tiles.GetTilePosition(role, ObjectInfo.LayerIndex),
                tiles.GetTilePosition(target, ObjectInfo.LayerIndex), (x, y) =>
                    tiles.TryGetTile(new Vector2Int(x, y), ObjectInfo.LayerIndex, out var step) &&
                    map.CanGoTile(ObjectInfo.LayerIndex, x, y, ObjectInfo.Id, step.DistanceToNearestObstacle));
        }

        private static void ShowNativePaperweightOutOfDistance()
        {
            var resources = ServiceLocator.Instance.Get<GameResourceProvider>();
            foreach (string line in resources.ReadBaseDataText("datascript\\lang.txt").Split('\n'))
            {
                int dollar = line.IndexOf('$'), end = line.LastIndexOf('&');
                if (dollar < 0 || end < dollar ||
                    !string.Equals(line[..dollar].Trim(), "outdist", StringComparison.OrdinalIgnoreCase))
                    continue;
                Pal3.Instance.Execute(new UIDisplayNoteCommand(line[(dollar + 1)..end]));
                return;
            }
            throw new InvalidDataException("Missing native paperweight text: outdist");
        }

        internal void InvalidateNativePaperweightOwner()
        {
            _nativeGeneration++;
            _selection?.Cancel(resume: true);
        }

        public override void Deactivate()
        {
            InvalidateNativePaperweightOwner();
            base.Deactivate();
        }
    }
}
#endif
