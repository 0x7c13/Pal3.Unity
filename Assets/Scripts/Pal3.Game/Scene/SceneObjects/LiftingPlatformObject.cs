// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using System.Threading;
    using Actor.Controllers;
    using Camera;
    using Command;
    using Command.Extensions;
    using Common;
    using Core.Command;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Engine.Animation;
    using Engine.Coroutine;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using GameSystems.Minimap;
    using State;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.LiftingPlatform)]
    public sealed partial class LiftingPlatformObject : SceneObject
    {
        private const float LIFTING_ANIMATION_DURATION = 2.5f;

        private StandingPlatformController _platformController;
        private SceneObjectMeshCollider _meshCollider;

        private bool _runtimeNonBlocking;

        internal bool RuntimeNonBlocking
        {
            get => _runtimeNonBlocking;
            set
            {
                _runtimeNonBlocking = value;
                NotifyNativeMapChanged();
            }
        }

        private void MarkNonBlocking()
        {
            RuntimeNonBlocking = true;
            ServiceLocator.Instance.Get<SceneStateManager>().SetLiftingPlatformNonBlocking(SceneInfo, ObjectInfo.Id, true);
        }

        public LiftingPlatformObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
#if PAL3
            RuntimeNonBlocking = objectInfo.Parameters[3] != 0;
            // Older saves recorded only the switch. Establish the correct layer
            // before the scene creates its ownership map and standing collider.
            if (objectInfo.Parameters[1] != 0)
            {
                objectInfo.LayerIndex = objectInfo.SwitchState == 1 ? (byte)1 : (byte)0;
                ObjectInfo = objectInfo;
                NativeMapLayer = objectInfo.LayerIndex;
            }
#elif PAL3A
            var updatedInfo = ObjectInfo;
            updatedInfo.IsNonBlocking = unchecked((byte)(int)objectInfo.GetParameterValue(3));
            ObjectInfo = updatedInfo;
            RuntimeNonBlocking = ObjectInfo.IsNonBlocking != 0;
#endif
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated) return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // Set to final position if the platform is already activated
#if PAL3
            if (ObjectInfo.SwitchState == 1)
#elif PAL3A
            if (ScriptMovementSpecialState == 2 && !IsActivatingForDisplay)
#endif
            {
                Vector3 position = sceneObjectGameEntity.Transform.Position;
                float gameBoxYPosition = ObjectInfo.GetParameterValue(0);
                float finalYPosition = gameBoxYPosition.ToUnityYPosition();
                position.y = finalYPosition;
                sceneObjectGameEntity.Transform.Position = position;
#if PAL3
                MarkNonBlocking();
#elif PAL3A
                // Explicit direct reconstruction preserves native cango; only
                // a completed movement/OnLoad branch changes and saves it.
                RuntimeNonBlocking = ObjectInfo.IsNonBlocking != 0;
#endif
            }

            Bounds meshBounds = GetMeshBounds();
            Bounds bounds = meshBounds;
            bounds.size += new Vector3(0.6f, 0.2f, 0.6f);
#if PAL3
            // Cover the bank margin along the span only. On the diagonal
            // Penglai bridge two margin cells meet at the negative X end.
            if (SceneInfo.Is("m06", "3") && ObjectInfo.Id == 10)
            {
                bounds.center += Vector3.left * .6f;
                bounds.size += Vector3.right * 1.2f;
            }
            else if (SceneInfo.Is("m19", "2"))
                bounds.size += Vector3.right * .6f;
            else if (SceneInfo.Is("m24", "3") && ObjectInfo.Id == 18)
                bounds.size += Vector3.forward * 1.2f;
#endif

            _platformController = sceneObjectGameEntity.AddComponent<StandingPlatformController>();
            _platformController.Init(bounds, ObjectInfo.LayerIndex);

            _platformController.CarriedObjectId = ObjectInfo.Parameters[2];
#if PAL3
            _platformController.CarriesAcrossLayers = ObjectInfo.Parameters[1] != 0;
            bool towerLift = SceneInfo.Is("m17", "7");
#elif PAL3A
            bool towerLift = SceneInfo.Is("m11", "4");
            if (SceneInfo.Is("m11", "8"))
                _platformController.UseTowerStones();
#endif
            // Preserve the generous boarding trigger, but only support the rider on the deck.
            if (towerLift)
            {
                var deck = _platformController;
                var pose = deck.GetCollider().transform;
                deck.DeckOverhang = point => ReferenceEquals(deck, _platformController)
                    ? TowerLiftOverhang(pose.InverseTransformPoint(point), meshBounds, pose)
                    : float.PositiveInfinity;
            }

#if PAL3A
            if (bounds.size.y > 1f)
            {
                // Add a mesh collider to block the player from walking into the object
                _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
                _meshCollider.Init(new Vector3(-0.3f, -0.8f, -0.3f));
            }
#endif

            return sceneObjectGameEntity;
        }

        internal void RestoreLegacyRiderLayer(GameScene scene, int playerId)
        {
            // Old saves can put the player at the carried switch's new height
            // but on the previous layer. Trigger contacts are not rebuilt yet.
            if (_platformController == null || ObjectInfo.Parameters[1] == 0)
                return;
#if PAL3
            bool towerLift = SceneInfo.Is("m17", "7");
            if (!towerLift)
                return;
#elif PAL3A
            bool towerLift = SceneInfo.Is("m11", "4");
            if (ObjectInfo.Parameters[2] == 0 || ScriptMovementSpecialState is not (0 or 2))
                return;
#endif

            var player = scene.GetActorGameEntity(playerId);
            var movement = player.GetComponent<ActorMovementController>();
            bool wrongLayer = movement.GetCurrentLayerIndex() != ObjectInfo.LayerIndex;
            if (!wrongLayer && !towerLift)
                return;

#if PAL3A
            // Native replay may have just moved the collider to the upper stop.
            // Its bounds can still describe the lower stop until the next physics tick.
            UnityEngine.Physics.SyncTransforms();
#endif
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
                 System.MathF.Abs(floor.GameBoxYPosition.ToUnityYPosition() - position.y) <= scene.MaxWalkingStep))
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

        private float TowerLiftOverhang(Vector3 local, Bounds mesh, UnityEngine.Transform pose)
        {
            local.y = mesh.max.y;
            Vector3 edge = mesh.ClosestPoint(local);
            Vector3 outward = local - edge;
            float distance = outward.magnitude;
            if (distance <= 0f || _platformController.LayerIndex != 1)
                return distance;

            // The upper bridges at stops 3 and 8 end less than one tile
            // short. Keep those connections only where a level bank exists.
            float tileSize = 12f.ToUnityDistance();
            if (distance > tileSize || (outward.x != 0f && outward.z != 0f))
                return distance;

            var scene = ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene();
            Vector3 bank = pose.TransformPoint(edge + outward.normalized * tileSize);
            if (scene != null && scene.GetTilemap().TryGetTile(bank, 1, out var tile) && tile.IsWalkable() &&
                System.MathF.Abs(tile.GameBoxYPosition.ToUnityYPosition() - bank.y) <= scene.MaxWalkingStep)
                return 0f;
            return distance;
        }

#if PAL3
        private CancellationTokenSource _liftLifetime;

        private void CompleteLayerChange(GameScene scene, MinimapManager ownership)
        {
            byte layer = ObjectInfo.SwitchState == 1 ? (byte)1 : (byte)0;
            if (layer >= scene.GetTilemap().GetLayerCount())
                return;

            int oldLayer = ObjectInfo.LayerIndex;
            ChangeAndSaveNavLayerIndex(layer);
            NativeMapLayer = layer;
            _platformController.SetLayerIndex(layer);
            ownership.TransferNativeObjectLayer(scene, ObjectInfo.Id, oldLayer, layer, layer);
            BindPlatformObjects(scene, ownership);
        }

        internal bool IsControlledBy(SwitchObject control) =>
            ObjectInfo.Parameters[1] != 0 && control.ObjectInfo.LinkedObjectId == ObjectInfo.Id &&
            (ObjectInfo.Parameters[2] == 0 || ObjectInfo.Parameters[2] == control.ObjectInfo.Id) &&
            control.ObjectInfo.Parameters[1] == 0 && control.ObjectInfo.Times == INFINITE_TIMES_COUNT;

        internal void BindPlatformObjects(GameScene scene, MinimapManager ownership)
        {
            if (ObjectInfo.Parameters[2] == 0)
            {
                // Fixed handles in M17/7 follow the last completed stop, but keep
                // their own position, navigation layer and map ownership.
                if (ObjectInfo.Parameters[1] != 0)
                {
                    foreach (var obj in scene.GetAllSceneObjects().Values)
                        if (obj is SwitchObject handle && IsControlledBy(handle))
                            handle.SyncLiftState(ObjectInfo.SwitchState);
                }
                return;
            }

            SceneObject carried = scene.GetSceneObject(ObjectInfo.Parameters[2]);
            if (carried == null || ReferenceEquals(carried, this))
                return;
            ownership?.BeginNativeObjectPoseUpdate(scene, carried.ObjectInfo.Id);
            try
            {
                // The last completed stop owns the handle pose, including on older
                // saves made after a ride was interrupted (M17/7).
                if (carried is SwitchObject control && IsControlledBy(control))
                    control.SyncLiftState(ObjectInfo.SwitchState);

                Vector3 position = carried.ScriptMovementPosition;
                position.y = ScriptMovementPosition.y;
                carried.SetRuntimeMovementPosition(position);
                int oldLayer = carried.ObjectInfo.LayerIndex;
                int newLayer = ObjectInfo.LayerIndex;
                if (oldLayer != newLayer)
                {
                    ownership?.TransferNativeObjectLayer(scene, carried.ObjectInfo.Id, oldLayer, newLayer, oldLayer);
                    carried.NativeMapLayer = newLayer;
                    carried.ChangeAndSaveNavLayerIndex((byte)newLayer);
                }
            }
            finally
            {
                ownership?.EndNativeObjectPoseUpdate(scene, carried.ObjectInfo.Id);
            }
        }
#endif

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
#if PAL3A
            if (BeginNativeLift(ctx) is { } arrival)
                yield return arrival;
#elif PAL3
            // Fix a bug in m22-4 where the script can interact with the platform
            // even though the platform is already activated with correct height.
            // This is to prevent the unwanted interaction triggered by the script
            // since the platform is not interactable in this scene by the player anyway.
            if (SceneInfo.Is("m22", "4"))
            {
                yield break;
            }

            if (PrepareLift(ctx) is { } animation)
                yield return animation;
#endif
        }

#if PAL3
        // Commit same-layer lifts before yielding. Their trigger can be a one-use
        // switch even when the lift itself has unlimited uses (M19/2). In M24/3
        // both lifts must remain raised if we leave during the first animation.
        private IEnumerator PrepareLift(InteractionContext ctx)
        {
            if (_platformController == null || !IsInteractableBasedOnTimesCount())
                return null;

            _liftLifetime ??= new CancellationTokenSource();
            bool raise = ObjectInfo.SwitchState == 0;
            bool commitOnArrival = _platformController.CarriesAcrossLayers || ObjectInfo.Parameters[2] != 0;
            if (!commitOnArrival)
                FlipAndSaveSwitchState();

            IEnumerator linked = ActivateOrInteractWithObjectIfAnyAsync(ctx, ObjectInfo.LinkedObjectId);
            if (ObjectInfo.LinkedObjectId != INVALID_SCENE_OBJECT_ID &&
                ctx.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId) is LiftingPlatformObject
                { IsActivated: true, ObjectInfo: { Times: 1 } } next)
                linked = next.PrepareLift(ctx);

            return AnimateLiftAsync(ctx, raise, commitOnArrival, linked, _liftLifetime.Token);
        }

        private IEnumerator AnimateLiftAsync(InteractionContext ctx, bool raise, bool commitOnArrival,
            IEnumerator linked, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
                yield break;

            ITransform liftingMechanismTransform = GetGameEntity().Transform;
            Vector3 position = liftingMechanismTransform.Position;

            using var focus = FocusOnLift(raise);
            float gameBoxYPosition = ObjectInfo.GetParameterValue(0);

            float finalYPosition = (raise ?
                gameBoxYPosition : ObjectInfo.GameBoxPosition.Y).ToUnityYPosition();
            float yOffset = finalYPosition - position.y;

            PlaySfxIfAny();

            var carried = ObjectInfo.Parameters[2] == 0 ? null : ctx.CurrentScene.GetSceneObject(ObjectInfo.Parameters[2]);
            IGameEntity passenger = carried?.GetGameEntity();
            bool HasPassenger() => !passenger.IsNullOrDisposed() && ReferenceEquals(passenger, carried.GetGameEntity());
            Vector3 passengerStart = HasPassenger() ? passenger.Transform.Position : Vector3.zero;

            bool riding = !ctx.PlayerActorGameEntity.IsNullOrDisposed() &&
                ctx.PlayerActorGameEntity.GetComponent<ActorMovementController>().IsRidingPlatform(_platformController);
            using (riding ? BeginRideCameraOrbit(ctx, focus) : null)
            {
                yield return CoreAnimation.EnumerateValueAsync(0f, yOffset, LIFTING_ANIMATION_DURATION,
                    AnimationCurveType.Sine, offset =>
                    {
                        liftingMechanismTransform.Position = position + Vector3.up * offset;
                        if (HasPassenger())
                            passenger.Transform.Position = passengerStart + Vector3.up * offset;
                    }, cancellationToken);
            }
            if (cancellationToken.IsCancellationRequested)
                yield break;

            if (commitOnArrival)
                FlipAndSaveSwitchState();

            // Native cango becomes true at either endpoint, and remains true
            // during later movement, independently of the toggling switch.
            MarkNonBlocking();

            if (_platformController is { CarriesAcrossLayers: true })
                CompleteLayerChange(ctx.CurrentScene, ServiceLocator.Instance.Get<MinimapManager>());

            // Save position of the object on the platform if any
            if (HasPassenger())
            {
                GameBoxVector3 objectGameBoxPosition = passenger.Transform.Position.ToGameBoxPosition();
                Pal3.Instance.Execute(new SceneSaveGlobalObjectPositionCommand(SceneInfo.CityName,
                        SceneInfo.SceneName,
                        ObjectInfo.Parameters[2],
                        objectGameBoxPosition.X,
                        objectGameBoxPosition.Y,
                        objectGameBoxPosition.Z));
            }

            if (cancellationToken.IsCancellationRequested || !IsCurrentRoom(ctx))
                yield break;

            // The two-second hold starts at arrival. Linked lifts and the
            // arrival script run during it, so a chain only holds at its end.
            double releaseAt = GameTimeProvider.Instance.TimeSinceStartup + 2d;
            ExecuteScriptIfAny();
            if (linked != null)
                yield return linked;

            float remaining = (float)(releaseAt - GameTimeProvider.Instance.TimeSinceStartup);
            if (remaining > 0f && !cancellationToken.IsCancellationRequested && IsCurrentRoom(ctx))
                yield return CoroutineYieldInstruction.WaitForGameSeconds(remaining);

            if (!cancellationToken.IsCancellationRequested && IsCurrentRoom(ctx))
                focus?.Complete();
        }
#endif

        private CameraManager.MechanismFocus FocusOnLift(bool raise)
        {
            // SceneObj type 22 (PAL3A 0x42845F..0x4284B9) locks a copy of
            // renderpos, replacing only Y on ascent. Never follow the moving deck.
            Vector3 point = GetGameEntity().Transform.Position;
            if (raise)
                point.y = ObjectInfo.GetParameterValue(0).ToUnityYPosition();
            return ServiceLocator.GetExisting<CameraManager>()?.BeginMechanismFocus(point);
        }

        public override void Deactivate()
        {
#if PAL3
            // Destroy runs at frame end. Cancel before a new room takes the camera.
            _liftLifetime?.Cancel();
            _liftLifetime?.Dispose();
            _liftLifetime = null;
#elif PAL3A
            _nativeLiftFocus?.Dispose();
            _nativeLiftFocus = null;
            _nativeLiftPlayer = false;
            _nativeInteractionContext = null;
#endif
            if (_platformController != null)
            {
                _platformController.Destroy();
                _platformController = null;
            }

            if (_meshCollider != null)
            {
                _meshCollider.Destroy();
                _meshCollider = null;
            }

            base.Deactivate();
        }
    }
}
