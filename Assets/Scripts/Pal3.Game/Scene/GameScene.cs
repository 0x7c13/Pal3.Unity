// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Linq;
    using Actor;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Camera;
    using Constants;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Data;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using GamePlay;
    using GameSystems.Team;
    using Effect;
    using Effect.Runtime;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Navigation;
    using Engine.Renderer;
    using Engine.Services;
    using Engine.Utilities;
    using Rendering.Toon;
    using Rendering.Water;
    using Rendering.Material;
    using Rendering.Renderer;
    using SceneObjects;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.Rendering.Universal;
    using Color = Core.Primitives.Color;

    public sealed partial class GameScene : SceneBase,
        ICommandExecutor<PlayerActorTilePositionUpdatedNotification>,
        ICommandExecutor<SceneActivateObjectCommand>,
        ICommandExecutor<SceneRefreshAntiqueDisplayCommand>,
        ICommandExecutor<SceneEnablePlaneFogCommand>,
        ICommandExecutor<SceneMoveObjectCommand>,
        ICommandExecutor<SceneOpenDoorCommand>,
        ICommandExecutor<NavigationBeeFlyToCommand>,
#if PAL3
        ICommandExecutor<SceneInitDivineTreeFlowerCommand>,
#endif
#if PAL3A
        ICommandExecutor<FengYaSongCommand>,
        ICommandExecutor<SceneCloseDoorCommand>,
        ICommandExecutor<SceneEnableFogCommand>,
#endif
        ICommandExecutor<ActorActivateCommand>,
        ICommandExecutor<ActorLookAtActorCommand>
    {
        private const float SCENE_CVD_ANIMATION_DEFAULT_TIMESCALE = .2f;
        private const float NAVIGATION_BEE_SPEED = 80f / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
#if PAL3A
        private static readonly int FogReductionId = Shader.PropertyToID("_Pal3FogReduction");
#endif

        private IGameEntity _parent;
        private IGameEntity _mesh;
        private PolyModelRenderer _sceneModel;
        private IGameEntity _navigationBee;
        private bool _navigationBeePaused;
        private ParticleNode _waterMagic;

        private Light _mainLight;
        private readonly Dictionary<SceneObject, Light> _fireLights = new();
        private readonly Light[] _shadowedFires = new Light[SettingsBase.MaximumFireShadowBudget];
        private readonly Light[] _shadowCandidates = new Light[SettingsBase.MaximumFireShadowBudget];
        private readonly float[] _shadowCandidateScores = new float[SettingsBase.MaximumFireShadowBudget];
        private float _mainLightIntensity;

        internal Transform StaticSceneModelRoot => _sceneModel != null ? _sceneModel.transform : null;

        internal WaterSceneStyle WaterStyle
        {
            get; private set;
        }

        internal WaterWake WaterWake
        {
            get; set;
        }

        private GameSettings _lightingSettings;
        private UnityEngine.Camera _lightingCamera;
        private ToonCameraLighting _cameraLighting;
        private readonly Plane[] _fireFrustum = new Plane[6];
        private bool _isNight;
        private bool _isIndoors;
        private bool _lightingDirty = true;
        private float _nextFireUpdate;

        private readonly List<IGameEntity> _navMeshEntities = new();

        private readonly HashSet<int> _activatedSceneObjects = new();
        private readonly HashSet<SceneObject> _activatedSceneObjectAllocations = new();
        private readonly List<int> _trapIds = new();
        private TrapObject _contactTrap;
        private readonly List<JumpableAreaObject> _activeJumpAreas = new();
        private readonly Dictionary<int, IGameEntity> _actorEntities = new();

        private HashSet<int> _sceneObjectIdsToNotLoadFromSaveState;

        private GameResourceProvider _resourceProvider;
        private ISceneObjectFactory _sceneObjectFactory;
        private SceneStateManager _sceneStateManager;
        private bool _usesToonRendering;
#if PAL3A
        private bool _pendingWenHuiReveal;
        private readonly Guid _nativeDoorControlOwner = Guid.NewGuid();
        private SceneObject _nativeDoorControlSource;

        // Input callbacks can run before the native object poll, including on the
        // first frame after contact. Track the entry for its whole lifetime.
        internal HashSet<DoorObject> PlayerDoorEntries { get; } = new();

        internal bool CanInitializeNativeObjectOwnership
        {
            get; private set;
        }

#endif
        private IGameEntity _cameraEntity;
        private SkyBoxRenderer _skyBoxRenderer;
        private IMaterialManager _materialManager;

        protected override void OnEnableGameEntity()
        {
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        protected override void OnDisableGameEntity()
        {
#if PAL3A
            CancelNativePaperweightSelection();
            CanInitializeNativeObjectOwnership = false;
#endif
            DetachScenePacks();
            SetLightingActive(false);
            if (_lightingSettings != null)
                _lightingSettings.OnGameSettingsChanged -= OnLightingSettingsChanged;

            ScenePlaneFog.Clear();

            // Remove fog when scene is disabled
            if (RenderSettings.fog)
                RenderSettings.fog = false;
#if PAL3A
            Shader.SetGlobalFloat(FogReductionId, 0f);
#endif

            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);

            _mesh?.Destroy();
            StopNavigationBee();
            _navigationBeePaused = false;
            _waterMagic?.Dispose();
            _waterMagic = null;

            foreach (IGameEntity navMeshEntity in _navMeshEntities)
            {
                navMeshEntity.Destroy();
            }

            foreach (SceneObject sceneObject in SceneObjectAllocations)
                if (_activatedSceneObjectAllocations.Contains(sceneObject))
                    sceneObject.Deactivate();
            _activatedSceneObjectAllocations.Clear();
            _activeJumpAreas.Clear();
            _trapIds.Clear();
            _contactTrap = null;
            JumpAreaRefreshPending = false;
            _activatedSceneObjects.Clear();
            foreach (SceneObject sceneObject in SceneObjectAllocations)
            {
                sceneObject.DisposeScriptMovement();
#if PAL3A
                sceneObject.CancelNativeChestActions();
                if (sceneObject is WaterSurfaceObject water)
                    water.CancelNativeWaterActions();
                if (sceneObject is DoorObject door)
                    door.CancelNativeDoorActions();
                if (sceneObject is RoadElevatorOrBlockerObject road)
                    road.CancelNativeRoadActions();
                if (sceneObject is ThreePhaseSwitchObject threePhaseSwitch)
                    threePhaseSwitch.CancelNativeThreePhaseActions();
#endif
            }
#if PAL3A
            SetNativeDoorPlayerControl(true);
#endif

            foreach (KeyValuePair<int, IGameEntity> actor in _actorEntities)
            {
                actor.Value.Destroy();
            }

            if (_skyBoxRenderer != null)
            {
                _skyBoxRenderer.Destroy();
            }
            SceneObjectAllocations.Clear();
            SceneObjects.Clear();
            _fireLights.Clear();
        }

        public void Init(GameResourceProvider resourceProvider,
            ISceneObjectFactory sceneObjectFactory,
            SceneStateManager sceneStateManager,
            bool usesToonRendering,
            IGameEntity cameraEntity,
            HashSet<int> sceneObjectIdsToNotLoadFromSaveState,
            PlayerProgressManager playerProgress = null)
        {
            PlayerProgress = playerProgress;
            _resourceProvider = resourceProvider;
            _sceneObjectFactory = sceneObjectFactory;
            _sceneStateManager = sceneStateManager;
            _usesToonRendering = usesToonRendering;
            _cameraEntity = cameraEntity;
            _sceneObjectIdsToNotLoadFromSaveState = sceneObjectIdsToNotLoadFromSaveState;
            _materialManager = resourceProvider.GetMaterialManager();
            if (usesToonRendering)
            {
                _lightingSettings = ServiceLocator.Instance.Get<GameSettings>();
                _lightingSettings.OnGameSettingsChanged += OnLightingSettingsChanged;
                _lightingCamera = ((GameObject)cameraEntity.NativeObject).GetComponent<UnityEngine.Camera>();
                _cameraLighting = _lightingCamera.GetComponent<ToonCameraLighting>();
            }
        }

        public void Load(ScnFile scnFile, IGameEntity parent)
        {
            Load(scnFile, parent, (scnFile.SceneInfo.CityName, scnFile.SceneInfo.SceneName));
        }

        internal void Load(ScnFile scnFile, IGameEntity parent, (string City, string Scene) address)
        {
#if PAL3A
            CanInitializeNativeObjectOwnership = false;
#endif
            _parent = parent;

            Stopwatch timer = Stopwatch.StartNew();

            base.Init(_resourceProvider,
                scnFile,
                _sceneObjectFactory,
                _sceneStateManager,
                _sceneObjectIdsToNotLoadFromSaveState);

            EngineLogger.Log($"Scene data initialized in {timer.ElapsedMilliseconds} ms");
            timer.Restart();

            _isNight = IsNightScene();
            _isIndoors = ScnFile.SceneInfo.SceneType == SceneType.InDoor;
            Color actorTintColor = Color.White;
            if (_isNight)
            {
                actorTintColor = new Color(0.7f, 0.7f, 0.7f, 1f);
            }

            timer.Restart();
            RenderMesh();
            EngineLogger.Log($"Mesh initialized in {timer.ElapsedMilliseconds} ms");
            timer.Restart();

            RenderSkyBox();
            SetupNavMesh();
            if (_usesToonRendering)
            {
                AttachScenePacks();
                SetupEnvironmentLighting(address);
                _mesh.GetComponent<CvdModelRenderer>()?.SetWaterfalls(ActiveWaterfallLook);
            }
            EngineLogger.Log($"SkyBox + NavMesh initialized in {timer.ElapsedMilliseconds} ms");
            timer.Restart();

            InitActorObjects(actorTintColor, Tilemap);
#if PAL3
            if (ScnFile.SceneInfo.Is("m26", "1"))
            {
                var view = _sceneModel.GetComponent<StarForestView>() ?? _sceneModel.gameObject.AddComponent<StarForestView>();
                view.Bind(this, _cameraEntity.GetComponent<UnityEngine.Camera>(), _sceneModel);
            }
#endif

            EngineLogger.Log($"Actors initialized in {timer.ElapsedMilliseconds} ms");
            timer.Restart();

#if PAL3A
            foreach (SceneObject chest in SceneObjectAllocations.Where(item => (int)item.ObjectInfo.Type is 26 or 41))
                chest.PrepareNativeChest(this, _resourceProvider);
            foreach (DoorObject door in SceneObjectAllocations.OfType<DoorObject>())
                door.PrepareNativeAnimation(_resourceProvider);
            foreach (RoadElevatorOrBlockerObject road in SceneObjectAllocations.OfType<RoadElevatorOrBlockerObject>())
                road.PrepareNativeRoad(_resourceProvider);
            foreach (var item in SceneObjectAllocations.OfType<NativeThreePhaseObject>())
                item.PrepareNativeThreePhase(_resourceProvider);
#endif
#if PAL3A
            foreach (WaterSurfaceObject water in SceneObjectAllocations.OfType<WaterSurfaceObject>())
                BindWaterObject(water);
#endif
            InitSceneObjects();
#if PAL3A
            CanInitializeNativeObjectOwnership = true;
#endif
            var ownership = ScriptObjectOwnership();
            ownership?.EnsureSceneObjectOwnership(this);
            foreach (StaticOrAnimatedObject animated in SceneObjectAllocations.OfType<StaticOrAnimatedObject>())
                animated.CompleteNativeType17MapCreation();
#if PAL3A
            foreach (var bridge in SceneObjectAllocations.OfType<ThreePhaseBridgeObject>())
                bridge.InitializeNativeStoredRect(this, ownership);
#endif
            BindCreatedPlatformObjects(ownership);
            ApplyNativeObjectRecords(ownership);
#if PAL3A
            RestoreShushanTreasurePortals();
            CaptureNativeWaterStates();
#endif
#if PAL3A
            foreach (DoorObject door in SceneObjectAllocations.OfType<DoorObject>())
                door.PersistNativeDoorState();
            foreach (RoadElevatorOrBlockerObject road in SceneObjectAllocations.OfType<RoadElevatorOrBlockerObject>())
                road.PersistNativeRoadState();
            foreach (var source in GetSceneObjects().OfType<ThreePhaseSwitchObject>())
                source.ApplyNativeThreePhasePostArchive(this);
            foreach (var item in SceneObjectAllocations.OfType<NativeThreePhaseObject>())
                item.PersistNativeThreePhaseState();
#endif
            EngineLogger.Log($"Objects initialized in {timer.ElapsedMilliseconds} ms");
        }

        public ScnSceneInfo GetSceneInfo()
        {
            return ScnFile.SceneInfo;
        }

        public Tilemap GetTilemap()
        {
            return Tilemap;
        }

        internal IEnumerable<SceneObject> GetSceneObjects() => SceneObjectAllocations;

        internal bool ContainsNativeAllocation(SceneObject sceneObject)
        {
            if (sceneObject == null)
                return false;
            foreach (SceneObject item in SceneObjectAllocations)
            {
                if (ReferenceEquals(item, sceneObject))
                    return true;
            }
            return false;
        }

        public SceneObject GetSceneObject(int id)
        {
            return SceneObjects.GetValueOrDefault(id);
        }

        internal byte GetScriptSwitchState(string sceneName, int objectId) =>
            GetCompatibleScriptSwitchState(sceneName, objectId);

        private ScnObjectInfo? FindObjectInRoom(string sceneName, int objectId)
        {
            if (string.Equals(sceneName, ScnFile.SceneInfo.SceneName, StringComparison.OrdinalIgnoreCase))
                return GetSceneObject(objectId)?.ObjectInfo;

            string path = FileConstants.GetScnFileVirtualPath(ScnFile.SceneInfo.CityName, sceneName);
            if (!_resourceProvider.FileExists(path))
                return null;

            ScnFile room = _resourceProvider.GetGameResourceFile<ScnFile>(path);
            int index = Array.FindIndex(room.ObjectInfos, info => info.Id == objectId);
            return index >= 0 ? room.ObjectInfos[index] : null;
        }

#if PAL3A
        internal bool TryGetScriptChestState(string sceneName, int objectId, out byte state) =>
            TryGetCompatibleScriptChestState(sceneName, objectId, out state);
#endif

        public HashSet<int> GetAllActivatedSceneObjects()
        {
            return _activatedSceneObjects;
        }

        public Dictionary<int, SceneObject> GetAllSceneObjects()
        {
            return SceneObjects;
        }

#if PAL3
        // Q12 script 1502 places the companions before the cave and world
        // map arrival animations run. Script 1003 assumes they are still there.
        internal bool IsGuchengAltarCompanion(int actorId) =>
            actorId is (int)PlayerActorId.LongKui or (int)PlayerActorId.ZiXuan &&
            GetSceneInfo().Is("q12", "q12") && GetActor(actorId) is { IsActive: true } &&
            ServiceLocator.Instance.Get<Script.IUserVariableStore<ushort, int>>().Get(ScriptConstants.MainStoryVariableId) == 110600;

        // Q16 entry script 1501 places each companion independently. Their
        // event scripts distinguish these poses from a normal party arrival.
        internal bool IsAnxiEventCompanion(int actorId)
        {
            if (!GetSceneInfo().Is("q16", "q16") || GetActor(actorId) is not { IsActive: true } actor)
                return false;

            return ((PlayerActorId)actorId, actor.GetScriptId()) is
                (PlayerActorId.XueJian, 1267) or (PlayerActorId.LongKui, 1001) or (PlayerActorId.ZiXuan, 1265);
        }

        // Q06 entry script 1501 places Long Kui at the well and assigns
        // dialogue 1253 only while the side quest needs her in the scene.
        internal bool IsLongKuiAtDeyangWell(int actorId) =>
            actorId == (int)PlayerActorId.LongKui && GetSceneInfo().Is("q06", "q06") &&
            GetActor(actorId) is { IsActive: true } actor && actor.GetScriptId() == 1253;
#endif

        public GameActor GetActor(int id)
        {
            return Actors.GetValueOrDefault(id);
        }

        public Dictionary<int, GameActor> GetAllActors()
        {
            return Actors;
        }

        public IGameEntity GetActorGameEntity(int id)
        {
            return _actorEntities.GetValueOrDefault(id);
        }

        public Dictionary<int, IGameEntity> GetAllActorGameEntities()
        {
            return _actorEntities;
        }

        internal bool HasTraps => _trapIds.Count > 0;

        internal TrapObject FindTrap(int layer, Vector2Int tile, Vector3 position)
        {
#if PAL3
            if (!HasTraps)
                return null;

            // SceneMapObj stores one owner per tile. In M06/2 the later jump
            // area covers parts of the trap rectangles, including takeoff tiles.
            var map = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().GetInteractionNavigationMap(this, refresh: false);
            if (map == null || !map.TryGetObjectOwnerId(layer, tile.x, tile.y, out int id))
                return null;
            return GetSceneObject(id) is TrapObject trap && trap.Contains(layer, tile, position) ? trap : null;
#elif PAL3A
            foreach (int id in _trapIds)
            {
                if (GetSceneObject(id) is TrapObject trap && trap.Contains(layer, tile, position))
                    return trap;
            }
            return null;
#endif
        }

        public void Execute(PlayerActorTilePositionUpdatedNotification notification)
        {
            int layer = notification.LayerIndex;
            if (_trapIds.Count == 0)
                return;
            Vector2Int tile = new(notification.TileXPosition, notification.TileYPosition);
            if (layer < 0 || layer >= Tilemap.GetLayerCount() || !Tilemap.TryGetTile(tile, layer, out _))
            {
                _contactTrap = null;
                return;
            }
            UpdateTrapContact(layer, tile, notification.WorldPosition ?? Tilemap.GetWorldPosition(tile, layer), notification.MovedByScript);
        }

        internal void UpdateTrapContact(int layer, Vector2Int tile, Vector3 position, bool movedByScript)
        {
            // Scripted travel can leave a trap, but cannot trigger or consume
            // a new contact before control returns to the player.
            if (movedByScript)
            {
                if (_contactTrap != null && !ReferenceEquals(_contactTrap, FindTrap(layer, tile, position)))
                    _contactTrap = null;
                return;
            }
            TrapObject next = FindTrap(layer, tile, position);
            if (ReferenceEquals(_contactTrap, next))
                return;
            _contactTrap = next;
            next?.Enter(this);
        }

        internal bool JumpAreaRefreshPending
        {
            get; private set;
        }

        internal void UpdateJumpAreaContacts(int layerIndex, Vector2Int tile, bool movedByScript)
        {
            JumpAreaRefreshPending = movedByScript && _activeJumpAreas.Count > 0;
            foreach (JumpableAreaObject area in _activeJumpAreas)
                area.UpdateContact(layerIndex, tile, movedByScript);
        }

        public bool IsPositionInsideJumpableArea(int layerIndex, Vector2Int tilePosition, Vector2Int? origin = null)
        {
            foreach (JumpableAreaObject area in _activeJumpAreas)
            {
                if (area.Contains(layerIndex, tilePosition, origin))
                {
                    return true;
                }
            }

            return false;
        }

        internal void PrepareRoomTransition(ScnSceneInfo next)
        {
            // Restore original meshes and materials before disabling the static model.
            SuspendDetails(true);
            _resourceProvider.RoomCache.BeginUnload(ScnFile.SceneInfo, next, ScenePolyMesh.PolFile,
                _sceneModel, _usesToonRendering && HasOpaqueToonWater(ScnFile.SceneInfo));
            if (_resourceProvider.RoomCache.Retains(_sceneModel) && DetailLayer != null &&
                _showDetails && _appliedRevisions != null && DetailLayer.Snow == null &&
                GameResourceProvider.SceneDigest(ScnFile) is { } digest)
            {
                _resourceProvider.RoomCache.KeepDetails(new RoomTransitionCache.StreetDetails
                {
                    Layer = DetailLayer,
                    Revisions = _appliedRevisions,
                    SceneDigest = digest,
                    Navigation = NavFile,
                    Camera = _lightingCamera,
                    Night = _isNight,
                });
                DetailLayer = null;
            }
            DetachScenePacks();
        }

        private void RenderMesh()
        {
            // Render mesh
            _mesh = GameEntityFactory.Create($"Mesh_{ScnFile.SceneInfo.CityName}_{ScnFile.SceneInfo.SceneName}",
                _parent, worldPositionStays: false);
            _mesh.IsStatic = true; // Scene mesh is static

            bool opaqueWater = _usesToonRendering && HasOpaqueToonWater(ScnFile.SceneInfo);
            _sceneModel = _resourceProvider.RoomCache.TakeModel(ScnFile.SceneInfo, ScenePolyMesh.PolFile, opaqueWater,
                _mesh, out var details);
            if (details?.Layer != null)
            {
                // The destination SCN is read before the previous city's files are
                // evicted. A room return can therefore parse the same bytes again.
                if (_lightingSettings.ToonSceneDetails && details.SceneDigest == GameResourceProvider.SceneDigest(ScnFile) &&
                    ReferenceEquals(details.Navigation, NavFile) && details.Camera == _lightingCamera && details.Night == _isNight)
                {
                    DetailLayer = details.Layer;
                    DetailLayer.transform.SetParent(((GameObject)_mesh.NativeObject).transform, false);
                    _appliedRevisions = details.Revisions;
                }
                else
                {
                    details.Layer.Retire();
                }
            }
            if (_sceneModel == null)
            {
                IGameEntity pol = GameEntityFactory.Create("POL", _mesh, worldPositionStays: false);
                pol.IsStatic = true;
                _sceneModel = pol.AddComponent<PolyModelRenderer>();
                _sceneModel.Render(ScenePolyMesh.PolFile, ScenePolyMesh.TextureProvider, _materialManager,
                    isStaticObject: true, forceOpaqueWater: opaqueWater);
                _sceneModel.BatchSceneShadows();
            }

            if (SceneCvdMesh != null)
            {
                CvdModelRenderer cvdMeshRenderer = _mesh.AddComponent<CvdModelRenderer>();
                cvdMeshRenderer.Init(SceneCvdMesh.Value.CvdFile,
                    SceneCvdMesh.Value.TextureProvider,
                    _materialManager);
                cvdMeshRenderer.LoopAnimation(SCENE_CVD_ANIMATION_DEFAULT_TIMESCALE);
            }
        }

        private static bool HasOpaqueToonWater(ScnSceneInfo sceneInfo)
        {
#if PAL3
            return sceneInfo.Is("q17", "q17");
#elif PAL3A
            return sceneInfo.IsCity("m07") || sceneInfo.IsCity("m12");
#else
            return false;
#endif
        }

        private void RenderSkyBox()
        {
            if (ScnFile.SceneInfo.SkyBox == 0)
                return;
            _skyBoxRenderer = _cameraEntity.AddComponent<SkyBoxRenderer>();
            ITexture2D[] skyBoxTextures = _resourceProvider.GetSkyBoxTextures((int)ScnFile.SceneInfo.SkyBox);
            IMaterial skyboxMaterial = _materialManager.CreateSkyboxMaterial(
                skyBoxTextures[0],
                skyBoxTextures[1],
                skyBoxTextures[2],
                skyBoxTextures[3],
                skyBoxTextures[4],
                skyBoxTextures[5]);
            _skyBoxRenderer.Render(_cameraEntity, skyboxMaterial);
        }

        internal bool TryRaycastNavLayer(Ray ray, int layer, out Vector3 point)
        {
            // Query the layer itself so a crowded scene cannot push its
            // triangle out of the fixed-size general physics hit buffer.
            if (layer >= 0 && layer < _navMeshEntities.Count &&
                _navMeshEntities[layer].GetComponent<MeshCollider>() is { enabled: true } mesh &&
                mesh.Raycast(ray, out var hit, float.PositiveInfinity))
            {
                point = hit.point;
                return true;
            }
            point = default;
            return false;
        }

        private void SetupNavMesh()
        {
            if (UnityEngineUtility.IsHandheldDevice())
            {
                // We only enable joystick/gamepad control for the gameplay on mobile
                // devices so there is no need for setting up nav mesh.
                return;
            }

            for (int i = 0; i < NavFile.Layers.Length; i++)
            {
                IGameEntity navMeshGameEntity = GameEntityFactory.Create($"NavMesh_Layer_{i}",
                    _parent, worldPositionStays: false);
                navMeshGameEntity.IsStatic = true; // NavMesh is static

                NavMesh navMesh = navMeshGameEntity.AddComponent<NavMesh>();
                navMesh.Init(layerIndex: i, NavFile.MeshData[i]);

                _navMeshEntities.Add(navMeshGameEntity);
            }
        }

        private void SetupEnvironmentLighting((string City, string Scene) address)
        {
            var (rotation, color, intensity) = ToonSceneLighting.Resolve(address, ScnFile.SceneInfo, _isNight, _isIndoors);
            WaterStyle = WaterSceneStyle.Resolve(address, color.ToUnityColor(), _isNight, _isIndoors);
            _waterfallLook = WaterStyle.ForSurface(WaterMaterialStyle.DefaultPalette, 0, HasOpaqueToonWater(ScnFile.SceneInfo));
            _mainLightIntensity = intensity;
            _mainLight = ToonLighting.CreateKey(transform, rotation, color.ToUnityColor(), intensity,
                _lightingSettings.ToonRealtimeShadows ? _lightingSettings.ToonShadowStrength : 0f);
            RenderSettings.sun = _mainLight;
            _cameraLighting?.SetScene(this, _isNight, _isIndoors);
        }

        internal void SetLightingActive(bool active)
        {
            if (!active)
            {
                _cameraLighting?.ClearScene(this);
                ClearFireShadows();
            }
            if (_mainLight == null)
                return;

            _mainLight.enabled = active;
            if (active)
            {
                RenderSettings.sun = _mainLight;
                _cameraLighting?.SetScene(this, _isNight, _isIndoors);
            }
            else
            {
                if (RenderSettings.sun == _mainLight)
                    RenderSettings.sun = null;
            }

            foreach (Light light in _fireLights.Values)
            {
                if (light != null)
                    light.enabled = active;
            }

            _nextFireUpdate = 0f;
        }

        private WaterLook _waterfallLook;

        private WaterLook? ActiveWaterfallLook =>
            _lightingSettings is { EnhancedGraphicsActive: true, ToonWaterReflection: true } ? _waterfallLook : null;

        private void OnLightingSettingsChanged(string propertyName)
        {
            if (propertyName == nameof(GameSettings.ToonWaterReflection))
            {
                _mesh?.GetComponent<CvdModelRenderer>()?.SetWaterfalls(ActiveWaterfallLook);
                foreach (SceneObject item in _activatedSceneObjectAllocations)
                {
                    if (item.IsActivated)
                        item.GetCvdModelRenderer()?.SetWaterfalls(ActiveWaterfallLook);
                }
            }

            if (_snowSurface != null && _packs != null &&
                propertyName is nameof(GameSettings.ToonSnow) or nameof(GameSettings.ToonSceneDetails))
            {
                RefreshDetailsForSettings();
            }
            else if (propertyName == nameof(GameSettings.ToonSceneDetails))
            {
                ShowDetails(_lightingSettings.ToonSceneDetails);
            }
            _lightingDirty = true;
            _nextFireUpdate = 0f;
        }

        private void LateUpdate()
        {
            if (_mainLight == null || !_mainLight.enabled)
                return;
            var clock = GameTimeProvider.Instance;
            if (clock.IsPaused && !_lightingDirty)
                return;
            float now = (float)clock.UnscaledTimeSinceStartup;
            // A waterfall can run without any pool, when the reflection controller sleeps.
            if (_lightingSettings.ToonWaterReflection)
                Shader.SetGlobalFloat(WaterReflectionController.WaterTimeId, now);

            if (now < _nextFireUpdate)
                return;
            _nextFireUpdate = now + 0.2f;

            if (_lightingDirty)
            {
                float contrast = _lightingSettings.ToonEnvironmentContrast
                    ? _lightingSettings.ToonEnvironmentContrastStrength : 0f;
                _mainLight.intensity = _mainLightIntensity * (_isNight && _isIndoors ? Mathf.Lerp(1f, 0.65f, contrast) : 1f);
                ToonLighting.ConfigureKeyShadows(_mainLight, _lightingSettings);
                foreach (Light light in _fireLights.Values)
                {
                    if (light != null)
                        ToonLighting.ConfigureFireFill(light, _isNight, _isIndoors, _lightingSettings);
                }
                _lightingDirty = false;
            }

            int budget = _lightingSettings.ActiveFireShadowBudget;
            if (budget == 0 || _fireLights.Count == 0)
            {
                ClearFireShadows();
                // Adding a light, resuming the scene or changing lighting settings wakes selection.
                _nextFireUpdate = float.PositiveInfinity;
                return;
            }

            SelectFireShadows(budget);
        }

        private void SelectFireShadows(int budget)
        {
            GeometryUtility.CalculateFrustumPlanes(_lightingCamera, _fireFrustum);
            Transform cameraTransform = _lightingCamera.transform;
            Vector3 cameraPosition = cameraTransform.position;
            Vector3 forward = cameraTransform.forward;
            float shadowDistance = UniversalRenderPipeline.asset.shadowDistance;
            Array.Clear(_shadowCandidates, 0, _shadowCandidates.Length);
            Array.Fill(_shadowCandidateScores, float.PositiveInfinity);
            foreach (Light light in _fireLights.Values)
            {
                if (light == null || !light.isActiveAndEnabled || light.intensity <= 0f)
                    continue;

                Vector3 position = light.transform.position;
                Vector3 toLight = position - cameraPosition;
                float range = light.range;
                float reach = shadowDistance + range;
                if (toLight.sqrMagnitude > reach * reach || !IsFireInView(position, range))
                    continue;

                // Prefer coverage near the middle of the shot, including fires just beyond the frame.
                float depth = Vector3.Dot(toLight, forward);
                float lateral = (toLight - depth * forward).sqrMagnitude;
                float score = lateral / Mathf.Max(depth * depth, 1f) + Mathf.Abs(depth) * 0.005f;
                if (Array.IndexOf(_shadowedFires, light) >= 0)
                    score *= 0.8f;

                // Keep the best candidates without allocating or sorting the whole light set.
                for (int index = 0; index < budget; index++)
                {
                    if (score >= _shadowCandidateScores[index])
                        continue;
                    for (int next = budget - 1; next > index; next--)
                    {
                        _shadowCandidates[next] = _shadowCandidates[next - 1];
                        _shadowCandidateScores[next] = _shadowCandidateScores[next - 1];
                    }
                    _shadowCandidates[index] = light;
                    _shadowCandidateScores[index] = score;
                    break;
                }
            }

            foreach (Light previous in _shadowedFires)
            {
                if (previous != null && Array.IndexOf(_shadowCandidates, previous) < 0)
                    previous.shadows = LightShadows.None;
            }
            Array.Copy(_shadowCandidates, _shadowedFires, _shadowedFires.Length);
            foreach (Light selected in _shadowedFires)
            {
                if (selected != null && selected.shadows != LightShadows.Soft)
                    selected.shadows = LightShadows.Soft;
            }
        }

        private bool IsFireInView(Vector3 position, float range)
        {
            foreach (Plane plane in _fireFrustum)
            {
                if (plane.GetDistanceToPoint(position) < -range)
                    return false;
            }
            return true;
        }

        private void ClearFireShadows()
        {
            foreach (Light previous in _shadowedFires)
            {
                if (previous != null)
                    previous.shadows = LightShadows.None;
            }
            Array.Clear(_shadowedFires, 0, _shadowedFires.Length);
        }

        private void InitSceneObjects()
        {
            foreach (SceneObject sceneObject in SceneObjectAllocations)
            {
                var info = sceneObject.ObjectInfo;
                // Resolve by ID at contact time, including after checkpoint rebuilds.
                if (sceneObject is TrapObject && ReferenceEquals(GetSceneObject(info.Id), sceneObject))
                    _trapIds.Add(info.Id);
#if PAL3A
                if (TryGetProgressActivation(info, out bool progressActive))
                {
                    if (progressActive)
                        ActivateSceneObjectAllocation(sceneObject, restoreRuntimePose: false);
                    continue;
                }
#endif
                if (ReferenceEquals(GetSceneObject(info.Id), sceneObject) &&
                    !sceneObject.UsesNativeScriptMovementRestore && !_sceneObjectIdsToNotLoadFromSaveState.Contains(info.Id) &&
                    _sceneStateManager.TryGetSceneObjectStateOverride(ScnFile.SceneInfo.CityName,
                        ScnFile.SceneInfo.SceneName,
                        info.Id,
                        out SceneObjectStateOverride state) && state.IsActivated.HasValue)
                {
                    if (state.IsActivated.Value)
                    {
                        ActivateSceneObjectAllocation(sceneObject, restoreRuntimePose: false);
                    }
                }
                else if (info.InitActive == 1)
                {
                    ActivateSceneObjectAllocation(sceneObject, restoreRuntimePose: false);
                }
            }
        }

#if PAL3A
        // The original archive keeps the tree and the invisible return triggers,
        // but not the three portal effects. Read their progress after record copy.
        private void RestoreShushanTreasurePortals()
        {
            if (!ScnFile.SceneInfo.Is("q02", "ht") ||
                GetSceneObject(29)?.ObjectInfo is not { ScriptId: 1301, Times: 0 } tree)
                return;

            // 1302 disables the tree upon transfer. 1303 disables both fallback
            // triggers on return, after which none of the portals should reopen.
            if (tree.InitActive != 0)
            {
                OpenPortal(30, 1302);
            }
            else if (GetSceneObject(33)?.ObjectInfo is { ScriptId: 1303, InitActive: 1, Times: > 0 } &&
                GetSceneObject(34)?.ObjectInfo is { ScriptId: 1303, InitActive: 1, Times: > 0 })
            {
                OpenPortal(31, 1303);
                OpenPortal(32, 1303);
            }

            void OpenPortal(int id, uint scriptId)
            {
                if (GetSceneObject(id) is AutoTriggerObject { IsActivated: false } portal &&
                    portal.ObjectInfo.ScriptId == scriptId && portal.ObjectInfo.Times > 0 &&
                    !NativeArchiveQueryEligibility.IsEligible(portal.ObjectInfo))
                    Execute(new SceneActivateObjectCommand(id, 1));
            }
        }

        private bool TryGetProgressActivation(in ScnObjectInfo info, out bool active)
        {
            int id = info.Id;
            // PAL3A 41ECE9 reads the ten gift flags, independently of crafting
            // success or the saved room activation, for every Shushan garden.
            if (id is >= 60 and <= 69 && info.Type == SceneObjectType.General &&
                string.Equals(info.Name, "jc57.pol", StringComparison.OrdinalIgnoreCase) &&
                ScnFile.SceneInfo.IsCity("q02"))
            {
                active = id - 60 < ServiceLocator.Instance.Get<GameSystems.Special.CraftingManager>().ReceivedFlowerSeedCount;
                return true;
            }

            active = false;
            if (id != 163 || !ScnFile.SceneInfo.Is("q01", "q01"))
                return false;

            var titles = ServiceLocator.Instance.GetAllRegisteredServices()
                .OfType<GameSystems.Special.TitleAchievementManager>().FirstOrDefault();
            // Native activation is determined by the separate C1C33C byte,
            // overriding the SCN default and any saved scene-object activation.
            active = titles?.IsGoldenStatueActive == true;
            return true;
        }
#endif

        private void InitActorObjects(Color tintColor, Tilemap tilemap)
        {
            foreach (GameActor actorObject in Actors.Values)
            {
                CreateActorObject(actorObject, tintColor, tilemap);
            }
        }

        internal void RestoreObjectState(int id, bool restoreCheckpointObjects = false)
        {
            if (!SceneObjects.ContainsKey(id) || IgnoresSavedObjectState(id))
                return;

            SceneObject previous = SceneObjects[id];
            int allocationOrdinal = SceneObjectAllocations.FindIndex(item => ReferenceEquals(item, previous));
            if (allocationOrdinal < 0)
                throw new InvalidOperationException("A scene object is missing its native allocation.");
            ScnObjectInfo authored = ScnFile.ObjectInfos[allocationOrdinal];
            _sceneStateManager.TryGetSceneObjectStateOverride(
                ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.SceneName, id, out SceneObjectStateOverride state);
#if PAL3A
            if ((int)authored.Type == 53 && !restoreCheckpointObjects)
                state = ReadWaterRestoreState(authored.Id, state);
#endif
            NativeScriptObjectRestore scriptRestore = NativeScriptObjectRestore.Create(authored, state, _sceneStateManager.UseNativeType17);
            ScnObjectInfo info = scriptRestore?.CreateInfo ?? state?.ApplyOverrides(authored) ?? authored;

            SceneObject restored = CreateSceneObjectAllocation(info);
            restored.ScriptMovementRestore = scriptRestore;
            if (restored is StaticOrAnimatedObject restoredType17)
            {
                restoredType17.PrepareNativeType17(_resourceProvider, _sceneStateManager.UseNativeType17);
                restoredType17.CompleteNativeType17MapCreation();
            }
#if PAL3A
            if ((int)restored.ObjectInfo.Type is 26 or 41)
                restored.PrepareNativeChest(this, _resourceProvider);
            if (restored is WaterSurfaceObject restoredWater)
                BindWaterObject(restoredWater);
            if (restored is NativeThreePhaseObject threePhase)
            {
                threePhase.BindNativeThreePhase(_sceneStateManager.NativeThreePhase, allocationOrdinal);
                threePhase.PrepareNativeThreePhase(_resourceProvider);
            }
            if (restored is DoorObject preparedDoor)
                preparedDoor.PrepareNativeAnimation(_resourceProvider);
            if (restored is RoadElevatorOrBlockerObject preparedRoad)
                preparedRoad.PrepareNativeRoad(_resourceProvider);
#endif
            RestoreMechanismState(restored, authored, scriptRestore != null ? null : state);
#if PAL3A
            // Rebuilding an allocation reuses its created ownership grid.
            // Reproduce the post-Fill byte before any typed record is copied;
            // typed OnLoad remains free to restore0/1/255 afterwards.
            if ((int)restored.ObjectInfo.Type is 26 or 41 && Tilemap != null &&
                restored.ObjectInfo.LayerIndex < Tilemap.GetLayerCount())
                restored.CompleteNativeChestMapCreation();
            previous.CancelNativeChestActions();
            if (previous is WaterSurfaceObject previousWater)
                previousWater.CancelNativeWaterActions();
            if (previous is ThreePhaseSwitchObject previousSwitch)
            {
                previousSwitch.CancelNativeThreePhaseActions();
                if (ReferenceEquals(_nativeDoorControlSource, previousSwitch))
                    SetNativeMechanismPlayerControl(true);
            }
            if (previous is RoadElevatorOrBlockerObject previousRoad)
                previousRoad.CancelNativeRoadActions();
            if (previous is DoorObject previousDoor)
            {
                previousDoor.CancelNativeDoorActions();
                if (ReferenceEquals(_nativeDoorControlSource, previousDoor))
                    SetNativeDoorPlayerControl(true);
            }
#endif
            previous.DisposeScriptMovement();
            DeactivateSceneObjectAllocation(previous);
            if (!ReplaceSceneObjectAllocation(previous, restored))
                throw new InvalidOperationException("The scene object allocation changed during restore.");
            bool active = scriptRestore != null ? authored.InitActive == 1 : state?.IsActivated ?? info.InitActive == 1;
#if PAL3A
            if (TryGetProgressActivation(authored, out bool progressActive))
                active = progressActive;
#endif
            if (active)
                ActivateSceneObjectAllocation(restored, restoreRuntimePose: false);
            ApplyNativeObjectRecord(restored, ScriptObjectOwnership());
        }

        private void ApplyNativeObjectRecords(GameSystems.Minimap.MinimapManager ownership)
        {
            // Per-allocation remake metadata was attached during Create. This
            // is not the original archive's ordered-record/first-ID consumer.
            foreach (SceneObject sceneObject in SceneObjectAllocations)
                ApplyNativeObjectRecord(sceneObject, ownership);
        }

        private void ApplyNativeObjectRecord(SceneObject sceneObject, GameSystems.Minimap.MinimapManager ownership)
        {
            if (sceneObject.ScriptMovementRestore is not { } restore)
                return;
#if PAL3A
            if (!restore.IgnoreSavedRecord && sceneObject is WaterSurfaceObject water &&
                restore.SavedState.NativeWaterRecord != null)
            {
                water.RestoreNativeWaterRecord(restore.SavedState.NativeWaterRecord);
                if (water.ObjectInfo.InitActive != 0 && !water.IsActivated)
                    ActivateSceneObjectAllocation(water, restoreRuntimePose: true);
                else if (water.ObjectInfo.InitActive == 0 && water.IsActivated)
                    DeactivateSceneObjectAllocation(water);
                return;
            }
            if (sceneObject.UsesNativeChest && restore.SavedState.NativeChestRecord != null)
            {
                // Suppress observation-driven repaint across the whole native
                // record copy. Only the typed OnLoad Fill(false) may write.
                int objectId = sceneObject.ObjectInfo.Id;
                ownership?.BeginNativeObjectPoseUpdate(this, objectId);
                try
                {
                    sceneObject.ApplyScriptMovementRestore();
                    sceneObject.CompleteNativeChestRestore(this, ownership);
                    if (sceneObject.ObjectInfo.InitActive != 0 && !sceneObject.IsActivated)
                        ActivateSceneObjectAllocation(sceneObject, restoreRuntimePose: true);
                    else if (sceneObject.ObjectInfo.InitActive == 0 && sceneObject.IsActivated)
                        DeactivateSceneObjectAllocation(sceneObject);
                }
                finally
                {
                    ownership?.EndNativeObjectPoseUpdate(this, objectId);
                }
                return;
            }
#endif
            object preCopyToken = null;
#if PAL3A
            if (!restore.IgnoreSavedRecord && restore.ClearBeforeRecordCopy)
                preCopyToken = ownership?.CaptureScriptObjectRestore(this, sceneObject.ObjectInfo.Id,
                    sceneObject.NativeMapLayer);
#endif
#if PAL3A
            bool threePhase = !restore.IgnoreSavedRecord && sceneObject is NativeThreePhaseObject { IsNativeThreePhase: true };
            if (threePhase)
            {
                ownership?.BeginNativeObjectPoseUpdate(this, sceneObject.ObjectInfo.Id);
                if (sceneObject is ThreePhaseBridgeObject)
                    ownership?.PrepareNativeThreePhaseRestore(this, sceneObject.ObjectInfo.Id);
            }
#endif
            sceneObject.ApplyScriptMovementRestore();
#if PAL3A
            if (!restore.IgnoreSavedRecord && sceneObject is DoorObject door)
                door.RestoreNativeDoorState(restore.SavedState);
#endif
#if PAL3A
            if (threePhase)
            {
                ((NativeThreePhaseObject)sceneObject).RestoreNativeThreePhaseRecord(restore.SavedState);
                if (sceneObject is ThreePhaseBridgeObject bridge)
                    bridge.WriteNativeThreePhaseFootprint(this, ownership);
                ownership?.EndNativeObjectPoseUpdate(this, sceneObject.ObjectInfo.Id);
            }
            else if (!restore.IgnoreSavedRecord && sceneObject is RoadElevatorOrBlockerObject road)
                road.ReplayNativeRoadRestore(this, ownership, restore.SavedState);
            else
#endif
                ReplayScriptObjectRestore(sceneObject, ownership, preCopyToken);
#if PAL3
            if (!restore.IgnoreSavedRecord && sceneObject is StaticOrAnimatedObject animated)
                animated.RestoreStoryAnimation(restore.SavedState.StoryAnimationStarted == true);
#endif
            if (restore.IgnoreSavedRecord || restore.SavedState.IsActivated is not { } active)
                return;
            if (active && !sceneObject.IsActivated)
                ActivateSceneObjectAllocation(sceneObject, restoreRuntimePose: true);
            else if (!active && sceneObject.IsActivated)
                DeactivateSceneObjectAllocation(sceneObject);
            ownership?.ReplayScriptObjectRestore(this, sceneObject.ObjectInfo.Id,
                GameSystems.Minimap.NativeObjectRestorePlacement.RetainCreated);
        }

        private void BindCreatedPlatformObjects(GameSystems.Minimap.MinimapManager ownership)
        {
            foreach (SceneObject sceneObject in SceneObjectAllocations)
            {
#if PAL3
                if (sceneObject is LiftingPlatformObject platform)
                    platform.BindPlatformObjects(this, ownership);
#elif PAL3A
                if (sceneObject is LiftingPlatformObject platform)
                    platform.BindCreatedNativeObjects(this, ownership);
                else if (sceneObject is DoorObject door)
                    door.BindCreatedNativeDoor(this);
#endif
            }
        }

        public void ActivateSceneObject(int id) => ActivateSceneObjectCore(id, restoreRuntimePose: false);

        private void ActivateSceneObjectCore(int id, bool restoreRuntimePose) =>
            ActivateSceneObjectAllocation(SceneObjects[id], restoreRuntimePose);

        private void ActivateSceneObjectAllocation(SceneObject sceneObject, bool restoreRuntimePose)
        {
            if (!ContainsNativeAllocation(sceneObject) || _activatedSceneObjectAllocations.Contains(sceneObject))
                return;
            bool wasActive = sceneObject.IsActivated;
            SceneObject.RuntimePose? retained = restoreRuntimePose && !wasActive ? sceneObject.RetainedRuntimePose : null;

            Color tintColor = Color.White;
            // Toon lighting already owns night exposure and color. The legacy
            // flat-renderer tint would darken scene objects a second time.
            if (IsNightScene() && !_usesToonRendering)
            {
                tintColor = new Color(0.35f, 0.35f, 0.35f, 1f);
            }

            IGameEntity sceneObjectGameEntity;
            try
            {
                sceneObjectGameEntity = restoreRuntimePose
                    ? sceneObject.ActivateForDisplay(_resourceProvider, tintColor)
                    : sceneObject.Activate(_resourceProvider, tintColor);
            }
            finally
            {
                // Scene disposal must also own an object whose activation threw.
                sceneObject.GetGameEntity()?.SetParent(_parent, worldPositionStays: false);
            }

#if PAL3
            if (sceneObject is AutoTriggerObject && sceneObject.SceneInfo.SceneType == SceneType.InDoor &&
                sceneObject.ObjectInfo.ScriptId != ScriptConstants.InvalidScriptId &&
                sceneObject.ObjectInfo.ScriptId < ScriptConstants.PortalScriptIdMax &&
                sceneObjectGameEntity.GetComponent<SceneObjects.Common.TilemapTriggerController>() is { } exit)
            {
                exit.IncludeIndoorThreshold(Tilemap);
            }
#elif PAL3A
            // Objects can appear or rebuild their model after command 139.
            ScenePlaneFog.ApplyToModel(sceneObjectGameEntity);
#endif

            // A visibility toggle does not reapply a subclass's initial state
            // offset (for example, a lifted platform). Explicit model/state
            // rebuilds use the other activation path and keep their own result.
            if (retained is { } pose && sceneObject.IsActivated && !sceneObjectGameEntity.IsNullOrDisposed() &&
                string.Equals(pose.ModelPath, sceneObject.ModelFileVirtualPath, StringComparison.OrdinalIgnoreCase))
            {
                sceneObjectGameEntity.Transform.SetPositionAndRotation(pose.Position, pose.Rotation);
            }

            if (_usesToonRendering)
            {
                sceneObject.GetCvdModelRenderer()?.SetWaterfalls(ActiveWaterfallLook);
                if (sceneObject.GetPolyModelRenderer() != null || sceneObject.GetCvdModelRenderer() != null)
                {
                    NotifyWaterPropChanged(sceneObjectGameEntity, true);
                }
                if (sceneObject.GraphicsEffectType == GraphicsEffectType.Fire &&
                    sceneObjectGameEntity.GetComponent<FireEffect>() is { } fireEffect &&
                    !fireEffect.EffectGameEntity.IsNullOrDisposed())
                {
                    var yOffset = EffectConstants.FireEffectInfo[fireEffect.FireEffectType].lightSourceYOffset;
                    var parent = (Transform)fireEffect.EffectGameEntity.Transform.NativeObject;
                    var light = ToonLighting.CreateFireFill(parent, yOffset, _isNight, _isIndoors, _lightingSettings);
                    light.enabled = _mainLight.enabled;
                    _fireLights.Add(sceneObject, light);
                    _nextFireUpdate = 0f;
                }
            }

#if PAL3
            Tilemap?.SetMonsterBarrier(sceneObject, true);
#endif
            Tilemap?.SetPlayerBarrier(sceneObject, true);
            _activatedSceneObjectAllocations.Add(sceneObject);
            if (sceneObject is JumpableAreaObject area)
            {
                _activeJumpAreas.Add(area);
                JumpAreaRefreshPending = true;
            }
            if (ReferenceEquals(GetSceneObject(sceneObject.ObjectInfo.Id), sceneObject))
                _activatedSceneObjects.Add(sceneObject.ObjectInfo.Id);
        }

        public void DeactivateSceneObject(int id)
        {
            if (SceneObjects.TryGetValue(id, out SceneObject sceneObject))
                DeactivateSceneObjectAllocation(sceneObject);
        }

        private void DeactivateSceneObjectAllocation(SceneObject sceneObject)
        {
            if (!_activatedSceneObjectAllocations.Remove(sceneObject))
            {
#if PAL3A
                // A hidden47 can have an explicit touch2 selection even without
                // a renderer. A later hide still retires that exact owner.
                if (sceneObject is PaperweightDeskObject desk)
                    desk.InvalidateNativePaperweightOwner();
#endif
                return;
            }
            if (sceneObject is JumpableAreaObject area)
                _activeJumpAreas.Remove(area);
            if (ReferenceEquals(GetSceneObject(sceneObject.ObjectInfo.Id), sceneObject))
                _activatedSceneObjects.Remove(sceneObject.ObjectInfo.Id);

            if (_fireLights.Remove(sceneObject, out Light light))
            {
                if (light != null)
                {
                    light.shadows = LightShadows.None;
                    light.enabled = false;
                }
                _nextFireUpdate = 0f;
            }

#if PAL3
            Tilemap?.SetMonsterBarrier(sceneObject, false);
#endif
            Tilemap?.SetPlayerBarrier(sceneObject, false);
            if (sceneObject.GetPolyModelRenderer() != null || sceneObject.GetCvdModelRenderer() != null)
            {
                NotifyWaterPropChanged(sceneObject.GetGameEntity(), false);
            }
            sceneObject.Deactivate();
        }

        internal void NotifyWaterPropChanged(IGameEntity entity, bool active)
        {
            if (_usesToonRendering && _lightingSettings.ToonWaterReflection &&
                !entity.IsNullOrDisposed() && _lightingCamera != null &&
                _lightingCamera.TryGetComponent(out WaterReflectionController water))
            {
                water.Renderer.UpdateProp(transform, (Transform)entity.Transform.NativeObject, active);
            }
        }

        private void CreateActorObject(GameActor actor, Color tintColor, Tilemap tileMap)
        {
            if (_actorEntities.ContainsKey(actor.Id))
                return;

            IGameEntity actorGameEntity = ActorFactory.CreateActorGameEntity(_resourceProvider,
                actor,
                tileMap,
                isDropShadowEnabled: !_usesToonRendering,
                tintColor,
                MaxWalkingStep,
                ActorMovementMaxYDifferentialCrossLayer,
                ActorMovementMaxYDifferentialCrossPlatform,
                GetAllActiveActorBlockingTilePositions,
                _parent);
            if (actor.Info.Type == ActorType.MainActor &&
                ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)actor.Id))
            {
                actorGameEntity.GetComponent<ActorController>().BindScale(_sceneStateManager.GetMainActorScale(actor.Id));
            }
            _actorEntities[actor.Id] = actorGameEntity;
            actorGameEntity.GetComponent<ActorActionController>().GetSceneActors = () => _actorEntities.Values;
#if PAL3
            if (ScnFile.SceneInfo.CityName.Equals("m26", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(actor.Name, out int starName) && starName is >= 415 and <= 424)
                actorGameEntity.AddComponent<StarForestController>().Init(this, actor, starName - 415);
#endif
        }

        /// <summary>
        /// Get all tile positions blocked by the active actors in current scene.
        /// </summary>
        internal HashSet<Vector2Int> GetAllActiveActorBlockingTilePositions(int layerIndex, int[] excludeActorIds) =>
            GetAllActiveActorBlockingTilePositions(layerIndex, excludeActorIds, null);

        internal HashSet<Vector2Int> GetAllActiveActorBlockingTilePositions(int layerIndex, int[] excludeActorIds,
            CapsuleCollider traveller)
        {
            HashSet<Vector2Int> obstacles = new();
            float radius = traveller != null ? WorldRadius(traveller) : 0f;
            foreach ((int id, IGameEntity actor) in GetAllActorGameEntities())
            {
                if (Array.IndexOf(excludeActorIds, id) >= 0 || !actor.GetComponent<ActorController>().IsActive)
                    continue;
                var action = actor.GetComponent<ActorActionController>();
                var movement = actor.GetComponent<ActorMovementController>();
                if (action.AllowsActorOverlap || movement.GetCurrentLayerIndex() != layerIndex)
                    continue;
                Vector2Int tile = movement.GetTilePosition();
                if (!Tilemap.IsTilePositionInsideTileMap(tile, layerIndex))
                    continue;

                // Preserve the ordinary nine-cell footprint. Pointer routes and recovery
                // also need room for both capsules around a large or off-center actor.
                for (int y = tile.y - 1; y <= tile.y + 1; y++)
                {
                    for (int x = tile.x - 1; x <= tile.x + 1; x++)
                    {
                        var cell = new Vector2Int(x, y);
                        if (Tilemap.IsTilePositionInsideTileMap(cell, layerIndex))
                            obstacles.Add(cell);
                    }
                }
                if (traveller != null && action.GetCollider() is { isTrigger: false } other &&
                    !Physics.GetIgnoreCollision(traveller, other))
                    Tilemap.AddActorClearance(layerIndex, other.transform.TransformPoint(other.center),
                        radius + WorldRadius(other), obstacles);
            }
            return obstacles;
        }

        private static float WorldRadius(CapsuleCollider capsule)
        {
            Vector3 scale = capsule.transform.lossyScale;
            return capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        }

        public void Execute(SceneEnablePlaneFogCommand command)
        {
#if PAL3A
            _fog = new SavedSceneFog
            {
                Mode = 2,
                Red = SavedSceneFog.Channel(command.Red),
                Green = SavedSceneFog.Channel(command.Green),
                Blue = SavedSceneFog.Channel(command.Blue),
                Alpha = 255f,
                Height = command.Height,
            };
            command = new SceneEnablePlaneFogCommand(command.Height, (int)_fog.Red, (int)_fog.Green, (int)_fog.Blue);
#endif
            ApplyPlaneFog(command);
        }

        private void ApplyPlaneFog(SceneEnablePlaneFogCommand command, GameBoxVector3? normal = null, float end = 0f)
        {
            RenderSettings.fog = false;
#if PAL3A
            Shader.SetGlobalFloat(FogReductionId, 0f);
#endif
            ScenePlaneFog.Set(command, normal, end);
            foreach (var actor in GetAllActorGameEntities().Values)
                ScenePlaneFog.ApplyToModel(actor);
#if PAL3A
            // PAL3 clears fog after the character pass. PAL3A sets it again
            // before rendering the room and its objects (0x407ABC..0x407B94).
            ScenePlaneFog.ApplyToModel(_mesh);
            foreach (var item in _activatedSceneObjectAllocations)
                ScenePlaneFog.ApplyToModel(item.GetGameEntity());
#endif
        }

        public void Execute(SceneRefreshAntiqueDisplayCommand command)
        {
            var inventory = ServiceLocator.Instance.Get<GameSystems.Inventory.InventoryManager>();
            var items = _resourceProvider.GetGameItemInfos();
            bool all = true;
            foreach (var item in GetAllSceneObjects().Values)
            {
                if (item.ObjectInfo.Id == 32 || (int)item.ObjectInfo.Type != 25)
                    continue;
                bool owned = inventory.GetAllItems().Any(pair => items.TryGetValue(pair.Key, out var info) &&
                    string.Equals(info.ModelName, item.ObjectInfo.Name, StringComparison.OrdinalIgnoreCase));
                Execute(new SceneActivateObjectCommand(item.ObjectInfo.Id, owned ? 1 : 0));
                all &= owned;
            }
            if (GetSceneObject(32) != null)
                Execute(new SceneActivateObjectCommand(32, all ? 1 : 0));
        }

        private void SaveAutoTriggerUses(ScnObjectInfo info)
        {
            if (info.Type == SceneObjectType.AutoTrigger && info.Times != SceneObject.INFINITE_TIMES_COUNT)
                _sceneStateManager.Execute(new SceneSaveGlobalObjectTimesCountCommand(
                    ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.SceneName, info.Id, info.Times));
        }

        public void Execute(SceneActivateObjectCommand command)
        {
            SceneObject sceneObject = FindNativeQueryLive(unchecked((ushort)command.ObjectId));
            if (sceneObject == null)
                return;
            int objectId = sceneObject.ObjectInfo.Id;
            var updatedInfo = sceneObject.ObjectInfo;
            updatedInfo.ScriptActivated = 1;
            sceneObject.ObjectInfo = updatedInfo;
            var updatedInfo2 = sceneObject.ObjectInfo;
            updatedInfo2.InitActive = unchecked((byte)command.IsActive);
            sceneObject.ObjectInfo = updatedInfo2;

            if (sceneObject.ObjectInfo.InitActive != 0)
            {
                ActivateSceneObjectCore(objectId, restoreRuntimePose: true);
            }
            else
            {
                DeactivateSceneObject(objectId);
            }

#if PAL3A
            // PAL3A IfNeedSave (0x42FFF9) ignores ScriptActivated. Keep 85 live
            // without leaking it into World on a save or ordinary room change.
            // Type 17 already handles its own native and legacy checkpoints.
            if (sceneObject is not StaticOrAnimatedObject &&
                !NativeArchiveQueryEligibility.IsEligible(sceneObject.ObjectInfo))
            {
                _sceneStateManager.ForgetScriptActivation(ScnFile.SceneInfo, objectId);
                return;
            }
#elif PAL3
            // An earlier use can become persistent when 85 marks the trigger.
            SaveAutoTriggerUses(sceneObject.ObjectInfo);
#endif
            _sceneStateManager.SaveScriptActivation(ScnFile.SceneInfo, sceneObject.ObjectInfo);
#if PAL3A
            if (sceneObject is WaterSurfaceObject water)
                water.PersistNativeWaterState();
#endif
        }

        public void Execute(ActorActivateCommand command)
        {
            if (!_actorEntities.TryGetValue(command.ActorId, out IGameEntity actorGameEntity))
                return;

            bool active = command.IsActive == 1;
#if PAL3A
            // M14/1006 stages the human behind a shell before the snake
            // reaches it. Wide screens expose both forms during the dialogue.
            if (ScnFile.SceneInfo.Is("m14", "4"))
            {
                const int snakeId = 15;
                const int wenHui = (int)PlayerActorId.WenHui;
                if (command.ActorId == wenHui)
                {
                    _pendingWenHuiReveal = active && GetActor(snakeId) is { IsActive: true, Name: "520" } &&
                        actorGameEntity.GetComponent<ActorMovementController>().GetTilePosition() == new Vector2Int(86, 23);
                    if (_pendingWenHuiReveal)
                        return;
                }
                else if (command.ActorId == snakeId && !active && _pendingWenHuiReveal)
                {
                    _pendingWenHuiReveal = false;
                    GetActorGameEntity(wenHui).GetComponent<ActorController>().IsActive = true;
                }
            }
#endif
            actorGameEntity.GetComponent<ActorController>().IsActive = active;
            ScnNpcInfo actor = Actors[command.ActorId].Info;
            if (actor.Type == ActorType.CombatNpc && actor.MonsterCanRespawn == 0)
                _sceneStateManager.SetMonsterActivation(ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.SceneName, actor.Id, active);
        }

        public void Execute(ActorLookAtActorCommand command)
        {
            if (!_actorEntities.ContainsKey(command.ActorId) ||
                !_actorEntities.ContainsKey(command.LookAtActorId))
                return;

            if (command.ActorId == command.LookAtActorId)
            {
                EngineLogger.LogWarning($"Actor {command.ActorId} cannot look at itself");
                return;
            }

            ITransform actorTransform = _actorEntities[command.ActorId].Transform;
            ITransform lookAtActorTransform = _actorEntities[command.LookAtActorId].Transform;
            Vector3 lookAtActorPosition = lookAtActorTransform.Position;

            actorTransform.LookAt(new Vector3(
                lookAtActorPosition.x,
                actorTransform.Position.y,
                lookAtActorPosition.z));
        }

        public void Execute(NavigationBeeFlyToCommand command)
        {
            if (_navigationBeePaused)
                return;

            const string beeModel = "dxa";
            int layer = command.NavLayerIndex;
            Vector2Int tile = new(command.TileXPosition, command.TileYPosition);
            if (layer < 0 || layer >= Tilemap.GetLayerCount() ||
                !Tilemap.IsTilePositionInsideTileMap(tile, layer))
                return;

            int playerId = ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId();
            IGameEntity player = GetActorGameEntity(playerId);
            if (player.IsNullOrDisposed() || _resourceProvider.GetActorActionConfig(beeModel, $"{beeModel}.ini") == null)
                return;

            StopNavigationBee();

            GameActor actor = new(_resourceProvider, new ScnNpcInfo
            {
                Id = 254,
                Name = beeModel,
                InitActive = 1,
                InitBehaviour = ActorBehaviourType.None,
                Type = ActorType.StoryNpc,
            });
            _navigationBee = GameEntityFactory.Create("Navigation bee", _parent, worldPositionStays: false);
            var animation = _navigationBee.AddComponent<VertexAnimationActorActionController>();
            animation.Init(_resourceProvider, actor, hasColliderAndRigidBody: false, isDropShadowEnabled: false,
                autoStand: false, canPerformHoldAnimation: false);
#if PAL3
            animation.PerformAction("z2");
#elif PAL3A
            animation.PerformAction("dxa");
#endif

            // NAV coordinates are relative to the scene root, which is moved out of view during battle.
            Vector3 height = Vector3.up * 80f.ToUnityDistance();
            Vector3 start = transform.InverseTransformPoint(player.Transform.Position) + height;
            Vector3 target = Tilemap.GetWorldPosition(tile, layer) + height;
            StartCoroutine(FlyNavigationBee(_navigationBee, start, target));
        }

        private IEnumerator FlyNavigationBee(IGameEntity bee, Vector3 start, Vector3 target)
        {
            ITransform beeTransform = bee.Transform;
            beeTransform.LocalPosition = start;
            Vector3 direction = target - start;
            direction.y = 0f;
            if (direction.sqrMagnitude > 0f)
                beeTransform.LocalRotation = Quaternion.LookRotation(direction);

            while (ReferenceEquals(_navigationBee, bee) && !bee.IsNullOrDisposed())
            {
                if (GameTimeProvider.Instance.IsPaused)
                {
                    yield return null;
                    continue;
                }

                if (!_navigationBeePaused)
                {
                    if (beeTransform.LocalPosition == target)
                        break;

                    beeTransform.LocalPosition = Vector3.MoveTowards(beeTransform.LocalPosition, target,
                        NAVIGATION_BEE_SPEED * GameTimeProvider.Instance.DeltaTime);
                }

                yield return null;
            }

            if (ReferenceEquals(_navigationBee, bee))
                StopNavigationBee();
        }

        internal void SetNavigationBeePaused(bool paused)
        {
            _navigationBeePaused = paused;
        }

        internal void StopNavigationBee()
        {
            _navigationBee?.Destroy();
            _navigationBee = null;
        }

#if PAL3
        internal void RefreshDivineTreeFlowers()
        {
            int[] activeFlowers = _activatedSceneObjects
                .Where(id => SceneObjects[id] is DivineTreeFlowerObject)
                .ToArray();
            foreach (int id in activeFlowers)
            {
                DeactivateSceneObject(id);
                ActivateSceneObject(id);
            }
        }

        public void Execute(SceneInitDivineTreeFlowerCommand command) => RefreshDivineTreeFlowers();
#endif

        internal void SetWaterMagicActive(bool active)
        {
            if (!active)
            {
                _waterMagic?.Dispose();
                _waterMagic = null;
                return;
            }

            const string particlePath = "effect\\gbparticle\\slht.par";
            if (_waterMagic != null || !_resourceProvider.FileExists(EffectResources.Normalize(particlePath)))
                return;

            var root = new GameObject("Water magic") { hideFlags = HideFlags.DontSave };
            root.transform.SetParent(transform, worldPositionStays: false);
            try
            {
                var definition = new EffectDefinition
                {
                    ParticleFileName = particlePath,
                    InitSize = 8f,
                    InitColor = uint.MaxValue,
                };
                _waterMagic = new ParticleNode(root, definition, Array.Empty<EffectTask>(), Vector3.zero,
                    0f, _resourceProvider.EffectResources, 1, edits: null, continuous: true, sceneEffect: true);
                _resourceProvider.Effects.TrackSceneEffect(new GameEntity(root));
                StartCoroutine(UpdateWaterMagic(root, _waterMagic,
                    ServiceLocator.Instance.Get<PlayerActorManager>()));
            }
            catch (Exception exception)
            {
                UnityEngine.Object.Destroy(root);
                EngineLogger.LogWarning($"Unable to start water magic: {exception.Message}");
            }
        }

        private IEnumerator UpdateWaterMagic(GameObject root, ParticleNode effect, PlayerActorManager player)
        {
            float time = 0f;
            while (ReferenceEquals(_waterMagic, effect))
            {
                if (GameTimeProvider.Instance.IsPaused)
                {
                    yield return null;
                    continue;
                }

                var playerEntity = GetActorGameEntity(player.GetPlayerActorId());
                if (!playerEntity.IsNullOrDisposed())
                {
                    float step = GameTimeProvider.Instance.DeltaTime;
                    time += step;
                    root.transform.position = playerEntity.Transform.Position + Vector3.up * 40f.ToUnityDistance();
                    effect.Step(time, step);
                    effect.Render(_lightingCamera);
                }

                yield return null;
            }
        }

        public void Execute(SceneOpenDoorCommand command) => SetScriptDoorState(command.ObjectId, open: true);

        private void SetScriptDoorState(int objectId, bool open)
        {
            if (SceneObjects.TryGetValue(objectId, out SceneObject type17Object) &&
                type17Object is StaticOrAnimatedObject { UsesNativeType17: true } animated)
            {
                //187 is type14-only.87 works even while17 is hidden, and waits
                // on its original reverse state query, not model completion.
                if (open)
                {
                    animated.OpenNativeType17ScriptAnimation();
                    ServiceLocator.Instance.Get<Script.ScriptManager>().ExecutingScript?.Execute(
                        new ScriptRunnerAddWaiterRequest(new Script.Waiter.WaitForNativeObjectPoll(() =>
                            SceneObjects.GetValueOrDefault(objectId) == animated && animated.NativeType17Record.SubState == 0)));
                }
                return;
            }
#if PAL3A
            if (!SceneObjects.TryGetValue(objectId, out SceneObject nativeObject))
                return;
            if (!open && (nativeObject is not DoorObject || nativeObject.ModelType != SceneObjectModelType.CvdModel))
                return;
            nativeObject.PrepareNativeAnimation(_resourceProvider);
            if (open)
            {
                nativeObject.OpenNativeScriptAnimation();
                if (nativeObject is DoorObject nativeDoor)
                    nativeDoor.PersistNativeDoorState();
                else if (nativeObject is RoadElevatorOrBlockerObject nativeRoad)
                    nativeRoad.PersistNativeRoadAnimationState();
                ServiceLocator.Instance.Get<Script.ScriptManager>().ExecutingScript?.Execute(
                    new ScriptRunnerAddWaiterRequest(new Script.Waiter.WaitForNativeObjectPoll(() =>
                        SceneObjects.GetValueOrDefault(objectId) == nativeObject && nativeObject.ScriptMovementSpecialState == 0)));
            }
            else
                nativeObject.ResetNativeAnimation(completedPose: false);
#elif PAL3
            if (!_activatedSceneObjects.Contains(objectId))
            {
                EngineLogger.LogError($"Scene object not found or not activated yet: {objectId}");
                return;
            }

            SceneObject sceneObject = SceneObjects[objectId];
            if (sceneObject is DoorObject door)
                door.SetOpenFromScript(open);
            else if (sceneObject.GetGameEntity().GetComponent<CvdModelRenderer>() is { } model)
            {
                if (open)
                {
                    sceneObject.PlaySfxIfAny();
                    model.StartOneTimeAnimation(true);
                }
                else
                {
                    model.StopCurrentAnimation();
                    model.SetCurrentTime(0f);
                }
            }
#endif
        }

#if PAL3A
        internal void SetNativeDoorPlayerControl(bool enabled, DoorObject source = null) =>
            SetNativeMechanismPlayerControl(enabled, source);

        internal void SetNativeMechanismPlayerControl(bool enabled, SceneObject source = null)
        {
            _nativeDoorControlSource = enabled ? null : source;
            var player = ServiceLocator.GetExisting<PlayerActorManager>();
            if (enabled)
                player?.RemoveControlLocker(_nativeDoorControlOwner);
            else
                player?.AddControlLocker(_nativeDoorControlOwner);
        }

        internal void SetNativeDoorActivation(DoorObject door, bool active) =>
            SetNativeMechanismActivation(door, active);
#endif

        internal void SetNativeMechanismActivation(SceneObject item, bool active)
        {
            if (!ContainsNativeAllocation(item))
                return;
            var updatedInfo = item.ObjectInfo;
            updatedInfo.InitActive = active ? (byte)1 : (byte)0;
            item.ObjectInfo = updatedInfo;
            if (active)
                ActivateSceneObjectAllocation(item, restoreRuntimePose: true);
            else
                DeactivateSceneObjectAllocation(item);
            // This is native Info.active, not a script85 ScriptActivated write.
            _sceneStateManager.Execute(new SceneSaveGlobalObjectActivationStateCommand(
                ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.SceneName, item.ObjectInfo.Id, active));
        }

        public void Execute(SceneMoveObjectCommand command)
        {
            if (SceneObjects.TryGetValue(command.ObjectId, out SceneObject sceneObject))
            {
                GameBoxVector3 gameBoxPositionOffset = new(
                    command.GameBoxXOffset,
                    command.GameBoxYOffset,
                    command.GameBoxZOffset);
                try
                {
                    sceneObject.EnqueueScriptMovement(gameBoxPositionOffset.ToUnityPosition(), command.Duration, clear =>
                    {
                        var ownership = ScriptObjectOwnership();
                        if (clear)
                            ownership?.BeginScriptObjectMovement(this, command.ObjectId);
                        else
                        {
                            ownership?.EndScriptObjectMovement(this, command.ObjectId);
#if PAL3A
                            if (sceneObject is ThreePhaseBridgeObject nativeBridge)
                            {
                                nativeBridge.InitializeNativeStoredRect(this, ownership);
                                nativeBridge.PersistNativeThreePhaseState();
                            }
#endif
                        }
                    }, _ => _sceneStateManager.SetScriptObjectMovement(ScnFile.SceneInfo, command.ObjectId,
                        sceneObject.ObjectInfo.ScriptMoved, sceneObject.ObjectInfo.GameBoxPosition,
                        IsScriptMovedObjectArchiveEligible(sceneObject)));
                }
                catch (ArgumentException exception)
                {
                    EngineLogger.LogWarning($"Rejected object movement {command.ObjectId}: {exception.Message}");
                    return;
                }
                if (MarksScriptObjectMoved())
                {
                    var updatedInfo = sceneObject.ObjectInfo;
#if PAL3A
                    bool pendingActivation = updatedInfo.ScriptActivated != 0 && !NativeArchiveQueryEligibility.IsEligible(updatedInfo);
#endif
                    updatedInfo.ScriptMoved = 1;
                    sceneObject.ObjectInfo = updatedInfo;
                    // Once 90 admits the object, the original saves current Info,
                    // including earlier uses and any previously transient 85.
                    SaveAutoTriggerUses(updatedInfo);
#if PAL3A
                    if (pendingActivation)
                        _sceneStateManager.SaveScriptActivation(ScnFile.SceneInfo, updatedInfo);
#endif
                }
#if PAL3A
                if (sceneObject is LiftingPlatformObject platform && sceneObject.ScriptMovementSpecialState is 0 or 2)
                {
                    sceneObject.ScriptMovementSpecialState = sceneObject.ScriptMovementSpecialState == 0 ? (byte)2 : (byte)0;
                    var updatedInfo2 = sceneObject.ObjectInfo;
                    updatedInfo2.IsNonBlocking = 1;
                    sceneObject.ObjectInfo = updatedInfo2;
                    platform.RuntimeNonBlocking = true;
                    _sceneStateManager.SetLiftingPlatformNonBlocking(ScnFile.SceneInfo, command.ObjectId, true);
                }
                if (sceneObject is LiftingPlatformObject)
                    _sceneStateManager.SetScriptObjectSpecialState(ScnFile.SceneInfo, command.ObjectId, sceneObject.ScriptMovementSpecialState);
#endif
                _sceneStateManager.SetScriptObjectMovement(ScnFile.SceneInfo, command.ObjectId, sceneObject.ObjectInfo.ScriptMoved,
                    recordEligible: IsScriptMovedObjectArchiveEligible(sceneObject),
                    carrierAtEnd: (sceneObject as MovableCarrierObject)?.RememberStopForScriptMovement());
            }
            else
            {
                EngineLogger.LogError($"Scene object not found: {command.ObjectId}");
            }
        }

        private GameSystems.Minimap.MinimapManager ScriptObjectOwnership() =>
            ServiceLocator.GetExisting<GameSystems.Minimap.MinimapManager>();

        private void ReplayScriptObjectRestore(SceneObject sceneObject, GameSystems.Minimap.MinimapManager ownership,
            object preCopyToken = null)
        {
            if (sceneObject.ScriptMovementRestore is not { } restore)
                return;
#if PAL3A
            if (sceneObject is LiftingPlatformObject platform)
            {
                platform.ReplayNativePlatformRestore(this, ownership, restore, preCopyToken);
                return;
            }
#endif
            ownership?.ReplayScriptObjectRestore(this, sceneObject.ObjectInfo.Id, restore.Placement,
                restore.PlacementPosition, restore.ClearBeforeRecordCopy);
        }

        private bool MarksScriptObjectMoved()
        {
#if PAL3
            return !ScnFile.SceneInfo.Is("m08", "3") &&
                !(ScnFile.SceneInfo.CityName.Equals("m15", StringComparison.OrdinalIgnoreCase) &&
                    new[] { "A", "B", "C", "D", "A1", "B1", "C1", "D1" }.Contains(ScnFile.SceneInfo.SceneName, StringComparer.OrdinalIgnoreCase));
#elif PAL3A
            return true;
#endif
        }

        private bool IsScriptMovedObjectArchiveEligible(SceneObject sceneObject)
        {
            if (_sceneStateManager.TryGetSceneObjectStateOverride(ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.SceneName,
                    sceneObject.ObjectInfo.Id, out SceneObjectStateOverride saved) && saved.ScriptMovementRecordEligible == true)
                return true;
#if PAL3
            // Old remake slots could retain the visibility override without the
            // native script flag. Otherwise follow the same rule as SaveScene.
            return saved?.IsActivated.HasValue == true ||
                NativeArchiveQueryEligibility.IsEligible(sceneObject.ObjectInfo, ScnFile.SceneInfo);
#elif PAL3A
            // Every valid A90 sets ScriptMoved before this query. Do not copy
            // PAL3's ActiveChanged shortcut into the different A IfNeedSave.
            return sceneObject.ObjectInfo.ScriptMoved != 0;
#endif
        }

        internal void CaptureNativeType17States()
        {
            foreach (StaticOrAnimatedObject animated in SceneObjectAllocations.OfType<StaticOrAnimatedObject>())
                animated.CaptureNativeType17State();
        }

        internal void TickScriptObjectMovements(float deltaTime, double? nativeType17EngineDelta = null)
        {
            double engineDelta = nativeType17EngineDelta ?? ServiceLocator.GetExisting<CameraManager>()?.NativeCvdFrameDelta ?? 0d;
            foreach (SceneObject sceneObject in SceneObjectAllocations)
            {
#if PAL3A
                if (sceneObject is WaterSurfaceObject water)
                    water.TickNativeWaterActions(this, deltaTime);
                sceneObject.TickNativeChestActions(deltaTime);
                sceneObject.TickNativeChestModel(engineDelta);
                if (sceneObject is DoorObject door)
                    door.TickNativeDoorActions(this);
                else if (sceneObject is RoadElevatorOrBlockerObject road)
                    road.TickNativeRoadActions(this, deltaTime);
                if (sceneObject is ThreePhaseSwitchObject threePhase)
                    threePhase.TickNativeThreePhaseActions(this, deltaTime);
                sceneObject.TickNativeAnimation(deltaTime);
#endif
                if (sceneObject is StaticOrAnimatedObject { UsesNativeType17: true } animated)
                    animated.TickNativeType17Model(engineDelta);
                sceneObject.TickScriptMovement(deltaTime);
                if (sceneObject is StaticOrAnimatedObject { UsesNativeType17: true } nativeType17)
                    nativeType17.TickNativeType17Body(deltaTime);
#if PAL3A
                sceneObject.TickNativeChestCommon(deltaTime);
                sceneObject.TickNativeChestBody();
                if (sceneObject is LiftingPlatformObject platform)
                    platform.TickNativePlatform(this, deltaTime);
                else if (sceneObject is MovableCarrierObject carrier)
                    carrier.TickEmptyTrip(deltaTime);
#endif
            }
        }

        internal void StartNativeObjectAction(IEnumerator action) => StartCoroutine(action);

#if PAL3A
        public void Execute(SceneCloseDoorCommand command) => SetScriptDoorState(command.ObjectId, open: false);

        private SavedSceneFog _fog = new();

        internal SavedSceneFog CaptureFog()
        {
            var fog = _fog.Copy();
            fog.NativeFalloff = _sceneStateManager.NativeFogFalloff;
            return fog;
        }

        internal void RestoreFog(SavedSceneFog fog)
        {
            if (fog == null)
                return;
            _sceneStateManager.NativeFogFalloff = fog.NativeFalloff;
            switch (fog.Mode)
            {
                case 0:
                    DisableFog();
                    break;
                case 1:
                    ApplyDistanceFog(fog.Copy());
                    break;
                case 2:
                    ApplyPlaneFog(new SceneEnablePlaneFogCommand(fog.Height, Mathf.RoundToInt(fog.Red),
                        Mathf.RoundToInt(fog.Green), Mathf.RoundToInt(fog.Blue)), fog.PlaneNormal, fog.End);
                    _fog = fog.Copy();
                    break;
            }
        }

        private void DisableFog()
        {
            _fog = new SavedSceneFog();
            ScenePlaneFog.Clear();
            RenderSettings.fog = false;
            Shader.SetGlobalFloat(FogReductionId, 0f);
        }

        public void Execute(SceneEnableFogCommand command)
        {
            ApplyDistanceFog(new SavedSceneFog
            {
                Mode = 1,
                Red = SavedSceneFog.Channel(command.Red),
                Green = SavedSceneFog.Channel(command.Green),
                Blue = SavedSceneFog.Channel(command.Blue),
                Alpha = SavedSceneFog.Channel(command.Alpha),
                Start = command.StartDistance,
                End = command.EndDistance,
                Intensity = command.Intensity,
            });
        }

        private void ApplyDistanceFog(SavedSceneFog fog)
        {
            // PAL3A command 162 clamps the stored density and clears the type
            // at zero (0x440AC3..0x440AF2). M16 passes 1.1. Older remake slots
            // can still contain the raw argument, so restore follows this path too.
            if (!(fog.Intensity > 0f))
            {
                DisableFog();
                return;
            }

            fog.Intensity = Mathf.Min(1f, fog.Intensity);
            _fog = fog;
            ScenePlaneFog.Clear();
            Shader.SetGlobalFloat(FogReductionId, 1f - fog.Intensity);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(
                fog.Red / 255f,
                fog.Green / 255f,
                fog.Blue / 255f,
                fog.Alpha / 255f).ToUnityColor();
            RenderSettings.fogStartDistance = fog.Start.ToUnityDistance();
            RenderSettings.fogEndDistance = fog.End.ToUnityDistance();
        }

        public void Execute(FengYaSongCommand command)
        {
            switch (command.ModelType)
            {
                case 3:
                {
                    // Hide all existing birds
                    foreach (FengYaSongActorId actorId in Enum.GetValues(typeof(FengYaSongActorId)))
                    {
                        Pal3.Instance.Execute(new ActorActivateCommand((int)actorId, 0));
                    }
                    break;
                }
                case >= 0 and <= 2:
                {
                    FengYaSongActorId activeBirdActorId = command.ModelType switch
                    {
                        0 => FengYaSongActorId.Feng,
                        1 => FengYaSongActorId.Ya,
                        2 => FengYaSongActorId.Song,
                        _ => throw new ArgumentOutOfRangeException()
                    };

                    // Hide all other birds
                    foreach (FengYaSongActorId actorId in Enum.GetValues(typeof(FengYaSongActorId)))
                    {
                        if (actorId != activeBirdActorId)
                        {
                            Pal3.Instance.Execute(new ActorActivateCommand((int)actorId, 0));
                        }
                    }

                    IGameEntity leiYuanGeActorGameEntity = GetActorGameEntity((int)PlayerActorId.LeiYuanGe);
                    Vector3 leiYuanGePosition = leiYuanGeActorGameEntity.Transform.Position;
                    float leiYuanGeHeight = leiYuanGeActorGameEntity.GetComponent<ActorActionController>()
                        .GetActorHeight();

                    // Height adjustment based on bird action type
                    float yOffset = command.ActionType == 0 ? -0.23f : 0.23f;

                    IGameEntity birdActorGameEntity = GetActorGameEntity((int)activeBirdActorId);
                    birdActorGameEntity.Transform.Position = new Vector3(leiYuanGePosition.x,
                        leiYuanGePosition.y + leiYuanGeHeight + yOffset,
                        leiYuanGePosition.z);
                    birdActorGameEntity.Transform.Forward = leiYuanGeActorGameEntity.Transform.Forward;
                    birdActorGameEntity.GetComponent<ActorController>().IsActive = true;
                    birdActorGameEntity.GetComponent<ActorActionController>()
                        .PerformAction(command.ActionType == 0 ? ActorActionType.Stand : ActorActionType.Walk);
                    break;
                }
            }
        }
#endif
    }
}
