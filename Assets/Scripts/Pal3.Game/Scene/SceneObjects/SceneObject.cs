// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Camera;
    using Command;
    using Command.Extensions;
    using Common;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Core.Utilities;
    using Data;
    using Dev.Presenters;
    using Effect;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using Rendering.Material;
    using Rendering.Renderer;
    using Script;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using Quaternion = UnityEngine.Quaternion;
    using Vector3 = UnityEngine.Vector3;

    public struct InteractionContext
    {
        public Guid CorrelationId;
        public int InitObjectId;
        public GameScene CurrentScene;
        public IGameEntity PlayerActorGameEntity;
        public bool StartedByPlayer;
    }

    public abstract partial class SceneObject
    {
        internal const ushort INVALID_SCENE_OBJECT_ID = 0xFFFF;
        internal const byte INFINITE_TIMES_COUNT = 0xFF;

        private ScnObjectInfo _objectInfo;
        private bool _isActivated;
        private string _modelFileVirtualPath;
        private RuntimePose? _retainedRuntimePose;
        private Action _nativeMapChanged;
        private UnityTransform _nativeMapTransform;

        public ScnObjectInfo ObjectInfo
        {
            get => _objectInfo;
            set
            {
                _objectInfo = value;
                NotifyNativeMapChanged();
            }
        }

        internal event Action NativeMapChanged
        {
            add
            {
                _nativeMapChanged += value;
                ObserveNativeMapTransform();
            }

            remove
            {
                _nativeMapChanged -= value;
                if (_nativeMapChanged == null && _nativeMapTransform != null)
                {
                    _nativeMapTransform.Changed -= NotifyNativeMapChanged;
                    _nativeMapTransform = null;
                }
            }
        }

        internal void NotifyNativeMapChanged() => _nativeMapChanged?.Invoke();

        private void ObserveNativeMapTransform()
        {
            if (_nativeMapChanged == null)
                return;
            var next = !_sceneObjectGameEntity.IsNullOrDisposed() ? _sceneObjectGameEntity.Transform as UnityTransform : null;
            if (ReferenceEquals(next, _nativeMapTransform))
                return;
            if (_nativeMapTransform != null)
                _nativeMapTransform.Changed -= NotifyNativeMapChanged;
            _nativeMapTransform = next;
            if (next != null)
                next.Changed += NotifyNativeMapChanged;
        }

        public ScnSceneInfo SceneInfo;

        public GraphicsEffectType GraphicsEffectType
        {
            get;
        }

        public SceneObjectModelType ModelType
        {
            get;
        }

        internal bool IsActivated
        {
            get => _isActivated;
            set
            {
                _isActivated = value;
                ObserveNativeMapTransform();
                NotifyNativeMapChanged();
            }
        }

        internal string ModelFileVirtualPath
        {
            get => _modelFileVirtualPath;
            set
            {
                _modelFileVirtualPath = value;
                NotifyNativeMapChanged();
            }
        }

        // Visibility toggles and scene owner maps retain the last runtime pose.
        // ObjectInfo is the current runtime/save anchor; raw SCN stays read-only.
        internal RuntimePose? RetainedRuntimePose
        {
            get => _retainedRuntimePose;
            private set
            {
                _retainedRuntimePose = value;
                NotifyNativeMapChanged();
            }
        }

        private RuntimePose? _displayActivationPose;
        private bool _activatingForDisplay;

        protected bool IsActivatingForDisplay => _activatingForDisplay;

        internal readonly struct RuntimePose
        {
            internal readonly Vector3 Position;
            internal readonly Quaternion Rotation;
            internal readonly string ModelPath;

            internal RuntimePose(Vector3 position, Quaternion rotation, string modelPath)
            {
                Position = position;
                Rotation = rotation;
                ModelPath = modelPath;
            }
        }

        private IEffect _effectComponent;
        private IGameEntity _sceneObjectGameEntity;

        private PolyModelRenderer _polyModelRenderer;
        private CvdModelRenderer _cvdModelRenderer;

        protected SceneObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo, bool hasModel = true)
        {
            ObjectInfo = objectInfo;
            SceneInfo = sceneInfo;
            NativeMapLayer = objectInfo.LayerIndex;

            ModelFileVirtualPath = hasModel && !string.IsNullOrEmpty(objectInfo.Name) ?
                GetModelFilePath(objectInfo, sceneInfo) : string.Empty;

            ModelType = SceneObjectModelTypeResolver.GetType(
                CoreUtility.GetFileName(ModelFileVirtualPath, CpkConstants.DirectorySeparatorChar));

            GraphicsEffectType = GetEffectType(objectInfo);
        }

#if PAL3A
        private bool IsInnerCityDungeonBridge => _objectInfo.Id == 1 &&
            _objectInfo.Type == SceneObjectType.General && SceneInfo.Is("m19", "1") &&
            string.Equals(_objectInfo.Name, "_1.pol", StringComparison.OrdinalIgnoreCase);
#endif

        // Apply the same bank alignment on first load and on archive replay.
        // Keep the SCN coordinates and the actual transfer triggers unchanged.
        private Vector3 AlignBridgeDisplay(Vector3 position)
        {
#if PAL3A
            if (IsInnerCityDungeonBridge)
                return position + Vector3.up * .09f;
            // The animated markers run behind the near floating post. Anchor
            // them on the approach, as on the daytime Q04/n side.
            if (_objectInfo.Type == SceneObjectType.General &&
                string.Equals(_objectInfo.Name, "wz06.cvd", StringComparison.OrdinalIgnoreCase))
            {
                if (_objectInfo.Id == 68 && SceneInfo.Is("q04", "wn"))
                    return position + new Vector3(3.8f, 0f, -3.8f);
                if (_objectInfo.Id == 33 && SceneInfo.Is("m19", "1"))
                    return position + new Vector3(-2.3f, 0f, 2.6f);
            }
#endif
            return position;
        }

        internal Quaternion ObjectInfoRotation
        {
            get
            {
#if PAL3
                const float roll = 0f;
#elif PAL3A
                float roll = _objectInfo.GameBoxZRotation;
                // The M10 ramp rises along GameBox X. Its save disc inherits the
                // object's tilt, which must follow the reflected X axis in Unity.
                if (_objectInfo.Type == SceneObjectType.SavingPoint && _objectInfo.Id == 38 && SceneInfo.Is("m10", "2"))
                    roll = -roll;
                // The Q04 bridge decks slope along local X. Reflecting X reverses
                // their roll, including both ends of the inner city crossing.
                if (roll != 0f && _objectInfo.Type == SceneObjectType.General &&
                    string.Equals(_objectInfo.Name, "_1.pol", StringComparison.OrdinalIgnoreCase) &&
                    ((_objectInfo.Id == 7 && SceneInfo.Is("q04", "wb")) ||
                     (_objectInfo.Id is 18 or 25 && SceneInfo.Is("q04", "wn")) ||
                     (_objectInfo.Id == 10 && (SceneInfo.Is("q04", "n") || SceneInfo.Is("q04", "ny")))))
                    roll = -roll;
                // The dungeon has a level approach with a slight crossfall.
                // The SCN's full-degree tilt buries opposite corners of the slab.
                if (IsInnerCityDungeonBridge)
                    return new GameBoxVector3(-.5f, _objectInfo.GameBoxYRotation, 0f).ToUnityQuaternion();
#endif
                return new GameBoxVector3(_objectInfo.GameBoxXRotation, _objectInfo.GameBoxYRotation, roll).ToUnityQuaternion();
            }
        }

        private GraphicsEffectType GetEffectType(ScnObjectInfo objectInfo)
        {
            if (!objectInfo.Name.StartsWith('+'))
                return GraphicsEffectType.None;

            if (objectInfo.Parameters[1] == 1 && ModelType == SceneObjectModelType.CvdModel)
            {
                // Dead object
                return GraphicsEffectType.None;
            }

            return EffectTypeResolver.GetEffectByNameAndType(objectInfo.Name, objectInfo.EffectModelType);
        }

        private bool UsesItemLighting(PolFile model, GameResourceProvider resources)
        {
            if (ObjectInfo.Type == SceneObjectType.Collectable)
                return true;

            string name = ObjectInfo.Name;
            if (name.StartsWith('_') || name.Contains('.'))
                return false;

            // General objects include both story props and scenery such as signs.
            // Preserve the fill on actual items even when their normals were authored.
            bool missingNormals = model.Meshes.Any(mesh => (mesh.VertexFvfFlag & GameBoxVertexType.Normal) == 0);
            bool IsItemModel() => resources.GetGameItemInfos().Values.Any(item =>
                string.Equals(item.ModelName, name, StringComparison.OrdinalIgnoreCase));

            if (ObjectInfo.Type == SceneObjectType.General)
                return missingNormals || IsItemModel();

            // Triggers and switches also use this directory for scenery such as boats.
            return missingNormals && IsItemModel();
        }

        private string GetModelFilePath(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
        {
            string modelFilePath = string.Empty;

            if (objectInfo.Name.StartsWith('_')) // is object model in current scene folder
            {
                modelFilePath = FileConstants.GetGameObjectModelFileVirtualPath(sceneInfo, objectInfo.Name);
            }
            else if (objectInfo.Name.StartsWith('+'))
            {
                // Special vfx effect.
            }
            else if (!objectInfo.Name.Contains('.')) // is item name
            {
                modelFilePath = FileConstants.GetGameItemModelFileVirtualPath(objectInfo.Name);
            }
            else // is object model in game object folder
            {
                modelFilePath = FileConstants.GetGameObjectModelFileVirtualPath(objectInfo.Name);
            }

            return modelFilePath;
        }

        // Only scene visibility restoration enters this scope. Direct subclass
        // rebuilds must still initialize their explicit state from ObjectInfo.
        internal IGameEntity ActivateForDisplay(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            _displayActivationPose = RetainedRuntimePose;
            _activatingForDisplay = true;
            try
            {
                IGameEntity entity = Activate(resourceProvider, tintColor);
#if PAL3A
                SynchronizeNativeAnimationPose();
#endif
                return entity;
            }
            finally
            {
                _displayActivationPose = null;
                _activatingForDisplay = false;
            }
        }

        public virtual IGameEntity Activate(GameResourceProvider resourceProvider,
            Color tintColor)
        {
            if (IsActivated)
                return _sceneObjectGameEntity;

            _sceneObjectGameEntity = GameEntityFactory.Create($"Object_{ObjectInfo.Id}_{ObjectInfo.Type}");
            ObserveNativeMapTransform();

            // Attach SceneObjectInfo to the GameEntity for better debuggability
#if UNITY_EDITOR
            SceneObjectInfoPresenter infoPresenter = _sceneObjectGameEntity.AddComponent<SceneObjectInfoPresenter>();
            infoPresenter.sceneObjectInfo = ObjectInfo;
#endif

            IMaterialManager materialManager = resourceProvider.GetMaterialManager();

            if (ModelType == SceneObjectModelType.PolModel)
            {
                PolFile polFile = resourceProvider.GetGameResourceFile<PolFile>(ModelFileVirtualPath);
                ITextureResourceProvider textureProvider = resourceProvider.CreateTextureResourceProvider(
                    CoreUtility.GetDirectoryName(ModelFileVirtualPath, CpkConstants.DirectorySeparatorChar));
                _polyModelRenderer = _sceneObjectGameEntity.AddComponent<PolyModelRenderer>();
                _polyModelRenderer.Render(polFile,
                    textureProvider,
                    materialManager,
                    isStaticObject: false,
                    tintColor,
                    characterAttachment: materialManager.UsesToonRendering && UsesItemLighting(polFile, resourceProvider));
            }
            else if (ModelType == SceneObjectModelType.CvdModel)
            {
                CvdFile cvdFile = resourceProvider.GetGameResourceFile<CvdFile>(ModelFileVirtualPath);
                ITextureResourceProvider textureProvider = resourceProvider.CreateTextureResourceProvider(
                    CoreUtility.GetDirectoryName(ModelFileVirtualPath, CpkConstants.DirectorySeparatorChar));
                _cvdModelRenderer = _sceneObjectGameEntity.AddComponent<CvdModelRenderer>();
                _cvdModelRenderer.Init(cvdFile,
                    textureProvider,
                    materialManager,
                    tintColor);

                if (ObjectInfo.Type == SceneObjectType.General)
                {
                    _cvdModelRenderer.LoopAnimation();
                }
            }

            Vector3 newPosition = AlignBridgeDisplay(ObjectInfo.GameBoxPosition.ToUnityPosition());
            Quaternion newRotation = ObjectInfoRotation;

            if (_displayActivationPose is { } retained)
            {
                newPosition = retained.Position;
                newRotation = retained.Rotation;
            }
            _sceneObjectGameEntity.Transform.SetPositionAndRotation(newPosition, newRotation);

            if (GraphicsEffectType != GraphicsEffectType.None &&
                EffectTypeResolver.GetEffectComponentType(GraphicsEffectType) is { } effectComponentType)
            {
                _effectComponent = _sceneObjectGameEntity.AddComponent(effectComponentType) as IEffect;
#if PAL3
                uint effectParameter = ObjectInfo.EffectModelType;
#elif PAL3A
                uint effectParameter = (uint)ObjectInfo.Parameters[5];
#endif
                EngineLogger.Log($"Adding {GraphicsEffectType} [{effectParameter}] effect for scene object {ObjectInfo.Id}");
                _effectComponent!.Init(resourceProvider, effectParameter);
            }

            IsActivated = true;
#if PAL3A
            SynchronizeNativeAnimationPose();
#endif
            return _sceneObjectGameEntity;
        }

        protected Bounds GetMeshBounds()
        {
            if (_polyModelRenderer != null)
            {
                return _polyModelRenderer.GetMeshBounds();
            }

            if (_cvdModelRenderer != null)
            {
                return _cvdModelRenderer.GetMeshBounds();
            }

            return new Bounds
            {
                center = Vector3.zero,
                size = Vector3.one
            };
        }

        public virtual Bounds GetRendererBounds()
        {
            if (_polyModelRenderer != null)
            {
                return _polyModelRenderer.GetRendererBounds();
            }

            if (_cvdModelRenderer != null)
            {
                return _cvdModelRenderer.GetRendererBounds();
            }

            return new Bounds
            {
                center = ObjectInfo.GameBoxPosition.ToUnityPosition(),
                size = Vector3.one
            };
        }

        public CvdModelRenderer GetCvdModelRenderer()
        {
            return _cvdModelRenderer;
        }

        public PolyModelRenderer GetPolyModelRenderer()
        {
            return _polyModelRenderer;
        }

        public IGameEntity GetGameEntity()
        {
            return _sceneObjectGameEntity;
        }

        public abstract bool IsDirectlyInteractable(float distance);

        protected bool IsOnPlayerNavigationLayer()
        {
            var scene = ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene();
            int player = ServiceLocator.Instance.Get<GamePlay.PlayerActorManager>().GetPlayerActorId();
            return scene?.GetActorGameEntity(player)?.GetComponent<Actor.Controllers.ActorMovementController>()
                ?.GetCurrentLayerIndex() == ObjectInfo.LayerIndex;
        }

        public abstract bool ShouldGoToCutsceneWhenInteractionStarted();

        public abstract IEnumerator InteractAsync(InteractionContext ctx);

        /// <summary>
        /// Should be called after the child class has finished its own deactivation.
        /// </summary>
        public virtual void Deactivate()
        {
            if (!IsActivated)
                return;

            // A display toggle retains the last settled pose. A half-finished
            // animation is not the starting point of the next interaction.
            CancelPendingMotion();
            _rideCameraOrbit?.Dispose();
            _rideCameraOrbit = null;
            if (!_sceneObjectGameEntity.IsNullOrDisposed())
            {
                RetainedRuntimePose = new RuntimePose(_sceneObjectGameEntity.Transform.Position,
                    _sceneObjectGameEntity.Transform.Rotation, ModelFileVirtualPath);
            }
            IsActivated = false;
            _interactionOwner = null;

            if (_effectComponent != null)
            {
                _effectComponent.Dispose();
                _effectComponent = null;
            }

            if (_polyModelRenderer != null)
            {
                _polyModelRenderer.Dispose();
                _polyModelRenderer.Destroy();
                _polyModelRenderer = null;
            }

            if (_cvdModelRenderer != null)
            {
                _cvdModelRenderer.Dispose();
                _cvdModelRenderer.Destroy();
                _cvdModelRenderer = null;
            }

            if (_sceneObjectGameEntity != null)
            {
                _sceneObjectGameEntity.Destroy();
                _sceneObjectGameEntity = null;
            }
            ObserveNativeMapTransform();
        }

        #region Internal helpper methods

        internal void RequestForInteraction()
        {
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(ObjectInfo.Id));
        }

        private IGameEntity _interactionOwner;
        private PendingMotion _pendingMotion;
        private IDisposable _rideCameraOrbit;

        // Hide/show captures the pose before the suspended coroutine can
        // unwind. Roll back here as well as on ordinary iterator disposal.
        internal bool HasPendingMotion => _pendingMotion != null;

        // A passenger rollback needs the live deck collider. Carriers call
        // this before destroying their platform component.
        protected void CancelPendingMotion() => _pendingMotion?.Dispose();

        internal sealed class PendingMotion : IDisposable
        {
            private readonly SceneObject _target;
            private readonly IGameEntity _owner;
            private readonly Vector3 _position;
            private readonly Quaternion _rotation;
            private IGameEntity _passenger;

            internal PendingMotion(SceneObject target, Vector3? settledPosition = null)
            {
                _target = target;
                _owner = target.GetGameEntity();
                _position = settledPosition ?? _owner.Transform.Position;
                _rotation = _owner.Transform.Rotation;
                target._pendingMotion = this;
            }

            internal void TrackPassenger(IGameEntity passenger) => _passenger = passenger;

            internal bool IsCurrent => _target._pendingMotion == this &&
                ReferenceEquals(_owner, _target.GetGameEntity()) && !_owner.IsNullOrDisposed();

            internal void Commit()
            {
                if (_target._pendingMotion == this)
                    _target._pendingMotion = null;
            }

            public void Dispose()
            {
                if (IsCurrent)
                {
                    if (!_passenger.IsNullOrDisposed())
                        _passenger.GetComponent<ActorMovementController>()?.CancelPlatformRide(
                            _owner.GetComponent<StandingPlatformController>(), _position);
                    _owner.Transform.SetPositionAndRotation(_position, _rotation);
                }
                Commit();
            }
        }

        protected static bool IsCurrentRoom(InteractionContext ctx) =>
            !ctx.PlayerActorGameEntity.IsNullOrDisposed() &&
            ctx.CurrentScene != null && ReferenceEquals(ctx.CurrentScene, ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene());

        // The interaction keeps its normal cutscene lock. Only the live passenger
        // may use the separate camera input map, never a linked empty platform.
        protected IDisposable BeginRideCameraOrbit(InteractionContext ctx, IDisposable focus = null)
        {
            var owner = GetGameEntity();
            var players = ServiceLocator.GetExisting<GamePlay.PlayerActorManager>();
            bool IsCurrentPassenger() => IsActivated && !owner.IsNullOrDisposed() && ReferenceEquals(owner, GetGameEntity()) &&
                IsCurrentRoom(ctx) && players != null &&
                ReferenceEquals(ctx.PlayerActorGameEntity, ctx.CurrentScene.GetActorGameEntity(players.GetPlayerActorId()));
            _rideCameraOrbit = ServiceLocator.GetExisting<CameraManager>()?.BeginClimbCameraOrbitLease(IsCurrentPassenger, focus);
            return _rideCameraOrbit;
        }

        protected IEnumerator RunExclusiveInteraction(IEnumerator interaction)
        {
            var entity = GetGameEntity();
            if (!IsActivated || entity == null || ReferenceEquals(entity, _interactionOwner))
                yield break;

            _interactionOwner = entity;
            try
            {
                yield return interaction;
            }
            finally
            {
                if (ReferenceEquals(entity, _interactionOwner))
                    _interactionOwner = null;
            }
        }

#if PAL3A
        protected void RecordInteraction() =>
            ServiceLocator.Instance.Get<State.SceneStateManager>().RecordInteraction(SceneInfo, ObjectInfo.Id);

        protected State.SceneObjectStateOverride SavedInteraction()
        {
            var states = ServiceLocator.Instance.Get<State.SceneStateManager>();
            states.TryGetSceneObjectStateOverride(SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id, out var saved);
            return saved;
        }

        protected bool? SavedAnimationCompleted() => SavedInteraction()?.InteractionAnimationCompleted;

        protected void SaveCompletedAnimation()
        {
            Pal3.Instance.Execute(new SceneSaveGlobalObjectAnimationCompletedCommand(
                SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id, true));
        }
#endif

        internal bool RewardCollected
        {
            get; set;
        }

        internal bool CanCollectReward => IsActivated && !RewardCollected && ObjectInfo.Times != 0;

#if PAL3
        // Ground items and small chests both grant one item from parameter zero.
        protected bool CheckPickupCapacity()
        {
            int itemId = ObjectInfo.Parameters[0];
            if (itemId == 0)
                return true;

            var inventory = ServiceLocator.Instance.Get<GameSystems.Inventory.InventoryManager>();
            if (inventory.GetGrantCapacity(itemId) > 0)
                return true;

            if (inventory.TryGetItemInfo(itemId, out var item))
                Pal3.Instance.Execute(new UIDisplayHeadMessageCommand($"{item.Name}已达持有上限"));
            return false;
        }
#endif

        // Type 24 and PAL3 type 41 clear Info.active directly, not via
        // script command 85. Preserve both the script flag and native Times.
        protected bool TryCollectReward()
        {
            var scene = ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene();
            if (!CanCollectReward || scene == null || !ReferenceEquals(scene.GetSceneObject(ObjectInfo.Id), this))
                return false;

            RewardCollected = true;
            var info = ObjectInfo;
            info.InitActive = 0;
            ObjectInfo = info;
            ServiceLocator.Instance.Get<State.SceneStateManager>().MarkRewardCollected(SceneInfo, info.Id);
            scene.DeactivateSceneObject(info.Id);
            return true;
        }

        internal bool IsInteractableBasedOnTimesCount()
        {
            switch (ObjectInfo.Times)
            {
                case INFINITE_TIMES_COUNT:
                    return true;
                case <= 0:
                    return false;
                default:
                {
                    var updatedInfo = ObjectInfo;
                    updatedInfo.Times--;
                    ObjectInfo = updatedInfo;
                }
                // AutoTrigger spends the use immediately, even when IfNeedSave
                // omits it. Such triggers reset on re-entry (e.g. q16/q16 67).
                if (this is AutoTriggerObject && !State.NativeArchiveQueryEligibility.IsEligible(ObjectInfo, SceneInfo))
                {
#if PAL3
                    // Old PAL3 slots only had IsActivated for 85. Preserve the
                    // remaining use without inventing an archive script flag.
                    var states = ServiceLocator.Instance.Get<State.SceneStateManager>();
                    if (!states.TryGetSceneObjectStateOverride(SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id, out var saved) ||
                        !saved.IsActivated.HasValue || saved.ScriptActivated.HasValue)
                        return true;
#elif PAL3A
                    return true;
#endif
                }
                Pal3.Instance.Execute(new SceneSaveGlobalObjectTimesCountCommand(
                        SceneInfo.CityName,
                        SceneInfo.SceneName,
                        ObjectInfo.Id,
                        ObjectInfo.Times));
                return true;
            }
        }

        internal void ExecuteScriptIfAny()
        {
            if (ObjectInfo.ScriptId == ScriptConstants.InvalidScriptId)
                return;
#if PAL3A
            // Type0 registers its own runner before linked activation, even
            // when the caller does not wait for that runner to finish.
            if ((int)ObjectInfo.Type == 0)
            {
                if (!ServiceLocator.Instance.Get<ScriptManager>().TryAddRegisteredScript(ObjectInfo.ScriptId, out _))
                    Pal3.Instance.Execute(new ScriptFailedToRunNotification(ObjectInfo.ScriptId));
                return;
            }
#endif
            Pal3.Instance.Execute(new ScriptExecuteCommand((int)ObjectInfo.ScriptId));
        }

        internal IEnumerator ExecuteScriptAndWaitForFinishIfAnyAsync()
        {
            uint scriptId = ObjectInfo.ScriptId;
            if (scriptId == ScriptConstants.InvalidScriptId)
                yield break;
#if PAL3A
            // Only native type0 has Add(null, ownScript) at this entry. Other
            // objects can use this coroutine without acquiring ObjLockInput.
            var scripts = ServiceLocator.Instance.Get<ScriptManager>();
            using var completion = (int)ObjectInfo.Type == 0
                ? scripts.StartRegisteredInteractionScript(scriptId)
                : scripts.StartInteractionScript(scriptId);
#elif PAL3
            using var completion = ServiceLocator.Instance.Get<ScriptManager>().StartInteractionScript(scriptId);
#endif
            if (completion != null)
                yield return completion;
        }

        internal void PlaySfxIfAny()
        {
            if (!string.IsNullOrEmpty(ObjectInfo.SfxName))
            {
                Pal3.Instance.Execute(new PlaySfxCommand(ObjectInfo.SfxName, 1));
            }
        }

        internal void PlaySfx(string sfxName, int loopCount = 1)
        {
            Pal3.Instance.Execute(new PlaySfxCommand(sfxName, loopCount));
        }

        internal void ChangeAndSaveActivationState(bool isActivated)
        {
            Pal3.Instance.Execute(new SceneActivateObjectCommand(ObjectInfo.Id, isActivated ? 1 : 0));
            // Scene will receive this command and save its global activation state
            // so no need to dispatch a SceneSaveGlobalObjectActivationStateCommand here
        }

        internal void FlipAndSaveSwitchState()
        {
            var updatedInfo = ObjectInfo;
            updatedInfo.SwitchState = ObjectInfo.SwitchState == 0 ? (byte)1 : (byte)0;
            ObjectInfo = updatedInfo;
            Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand(SceneInfo.CityName,
                    SceneInfo.SceneName,
                    ObjectInfo.Id,
                    ObjectInfo.SwitchState));
        }

        internal IEnumerator ActivateOrInteractWithObjectIfAnyAsync(InteractionContext ctx, ushort objectId)
        {
            if (objectId == INVALID_SCENE_OBJECT_ID || ctx.CurrentScene.GetSceneObject(objectId) == null)
                yield break;
#if PAL3A
            if (ctx.CurrentScene.GetSceneObject(objectId) is PaperweightObject paperweight)
            {
                paperweight.EnqueueNativePaperweightInteraction(ctx);
                yield break;
            }
            if (ctx.CurrentScene.GetSceneObject(objectId) is PaperweightDeskObject desk)
            {
                desk.EnqueueNativePaperweightDeskInteraction(ctx);
                yield break;
            }
#endif
#if PAL3A
            // Linked dispatch is native touch2, including self-links. Neither
            // A26 nor A41 admits touch2; it must not become generic85/show.
            if (ctx.CurrentScene.GetSceneObject(objectId) is { UsesNativeChest: true })
                yield break;
#endif

#if PAL3A
            if (ctx.CurrentScene.GetSceneObject(objectId) is DoorObject door)
            {
                door.EnqueueNativeDoorInteraction(ctx);
                yield break;
            }
#endif
#if PAL3A
            if (ctx.CurrentScene.GetSceneObject(objectId) is RoadElevatorOrBlockerObject road)
            {
                road.EnqueueNativeRoadInteraction(ctx);
                yield break;
            }
#endif
            if (ctx.CurrentScene.GetSceneObject(objectId) is StaticOrAnimatedObject { UsesNativeType17: true } animated)
            {
                animated.EnqueueNativeType17Interaction(ctx);
                yield break;
            }
#if PAL3A
            if (ctx.CurrentScene.GetSceneObject(objectId) is WaterSurfaceObject { UsesNativeWater: true } water)
            {
                // Native LinkObject dispatches touch2 even to a hidden water
                // allocation; it does not turn that dispatch into85/show.
                water.EnqueueNativeWaterInteraction(ctx);
                yield break;
            }
#endif
            HashSet<int> allActivatedSceneObjects = ctx.CurrentScene.GetAllActivatedSceneObjects();

            if (!allActivatedSceneObjects.Contains(objectId))
            {
                Pal3.Instance.Execute(new SceneActivateObjectCommand(objectId, 1));
            }
            else
            {
                SceneObject target = ctx.CurrentScene.GetSceneObject(objectId);
                yield return target.InteractAsync(ctx);
                // Active lifts dispatch their own links in both games. After a
                // canceled ride the old room's allocations may already be gone.
                if (target is LiftingPlatformObject)
                    yield break;
#if PAL3
                // Active bridges dispatch their own next span before releasing control.
                if (target is SwordBridgeObject or RotatingBridgeObject)
                    yield break;
#endif
            }

            // A child animation may have ended because its room was unloaded.
            SceneObject linkedObject = ctx.CurrentScene.GetSceneObject(objectId);
            if (linkedObject == null)
                yield break;
            ushort nextLinkedObjectId = linkedObject.ObjectInfo.LinkedObjectId;
#if PAL3
            if (nextLinkedObjectId != INVALID_SCENE_OBJECT_ID)
            {
                yield return CoroutineYieldInstruction.WaitForGameSeconds(0.5f);
                yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, nextLinkedObjectId);
            }
#elif PAL3A
            // PAL3A has additional activation logic for chained objects
            // When all objects linked to a child object are activated, the child object will be activated
            if (nextLinkedObjectId != INVALID_SCENE_OBJECT_ID)
            {
                HashSet<int> activatedObjects = ctx.CurrentScene.GetAllActivatedSceneObjects();
                if (ctx.CurrentScene.GetAllSceneObjects()
                    .Where(_ => _.Value.ObjectInfo.LinkedObjectId == nextLinkedObjectId)
                    .All(_ => activatedObjects.Contains(_.Key)))
                {
                    SceneObject nextLinkedObject = ctx.CurrentScene.GetSceneObject(nextLinkedObjectId);

                    if (linkedObject.ObjectInfo.Type != nextLinkedObject.ObjectInfo.Type)
                    {
                        yield return CoroutineYieldInstruction.WaitForGameSeconds(1);
                        if (!IsCurrentRoom(ctx))
                            yield break;
                        using var focus = BeginObjectFocus(nextLinkedObject.ObjectInfo.GameBoxPosition);
                        yield return CoroutineYieldInstruction.WaitForGameSeconds(2f);
                        if (!IsCurrentRoom(ctx))
                            yield break;
                        yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, nextLinkedObjectId);
                        yield return CoroutineYieldInstruction.WaitForGameSeconds(1);
                    }
                    else
                    {
                        yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, nextLinkedObjectId);
                    }
                }
            }
#endif
        }

        internal void ChangeAndSaveNavLayerIndex(byte layerIndex)
        {
            var updatedInfo = ObjectInfo;
            updatedInfo.LayerIndex = layerIndex;
            ObjectInfo = updatedInfo;
            Pal3.Instance.Execute(new SceneSaveGlobalObjectLayerIndexCommand(SceneInfo.CityName,
                    SceneInfo.SceneName,
                    ObjectInfo.Id,
                    layerIndex));
        }

        internal void SaveCurrentPosition(bool updateAnchor = false) =>
            SavePosition(_sceneObjectGameEntity.Transform.Position, updateAnchor);

        protected void SavePosition(Vector3 position, bool updateAnchor)
        {
            GameBoxVector3 gameBoxPosition = position.ToGameBoxPosition();
            if (updateAnchor)
            {
                // Some mechanisms still use their authored origin to compute
                // travel. Only absolute endpoints replace the live anchor.
                var info = ObjectInfo;
                info.GameBoxPosition = gameBoxPosition;
                ObjectInfo = info;
            }
            Pal3.Instance.Execute(new SceneSaveGlobalObjectPositionCommand(SceneInfo.CityName,
                    SceneInfo.SceneName,
                    ObjectInfo.Id,
                    gameBoxPosition.X,
                    gameBoxPosition.Y,
                    gameBoxPosition.Z));
        }

        internal void SaveYRotation(float gameBoxAngle)
        {
            // Unity Euler angles wrap every turn. The archive keeps the signed
            // cumulative angle (e.g. M19/3 +630 and PAL3A M09/1 -858).
            var info = ObjectInfo;
            info.GameBoxYRotation = gameBoxAngle;
            ObjectInfo = info;
            Pal3.Instance.Execute(new SceneSaveGlobalObjectYRotationCommand(SceneInfo.CityName,
                SceneInfo.SceneName, info.Id, gameBoxAngle));
        }

#if PAL3A
        // 0x4395C8 locks a world point. Using a player-relative displacement
        // would retain any offset from a previous pan or a lagging follow camera.
        protected static IDisposable BeginObjectFocus(GameBoxVector3 point) =>
            ServiceLocator.GetExisting<CameraManager>()?.BeginMechanismFocus(point.ToUnityPosition());
#endif

        internal void ResetCamera()
        {
            ServiceLocator.Instance.Get<CameraManager>().ReturnToPlayer();
        }

        #endregion
    }
}
