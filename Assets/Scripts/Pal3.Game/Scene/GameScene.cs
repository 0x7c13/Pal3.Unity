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
    using Rendering.Material;
    using Rendering.Renderer;
    using SceneObjects;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.Rendering.Universal;
    using Color = Core.Primitives.Color;

    public sealed class GameScene : SceneBase,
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
        private IGameEntity _navigationBee;
        private bool _navigationBeePaused;
        private ParticleNode _waterMagic;

        private Light _mainLight;
        private readonly Dictionary<int, Light> _fireLights = new();
        private readonly Light[] _shadowedFires = new Light[SettingsBase.MaximumFireShadowBudget];
        private readonly Light[] _shadowCandidates = new Light[SettingsBase.MaximumFireShadowBudget];
        private readonly float[] _shadowCandidateScores = new float[SettingsBase.MaximumFireShadowBudget];
        private float _mainLightIntensity;
        private GameSettings _lightingSettings;
        private UnityEngine.Camera _lightingCamera;
        private ToonCameraLighting _cameraLighting;
        private readonly Plane[] _fireFrustum = new Plane[6];
        private bool _isNight;
        private bool _isIndoors;
        private bool _lightingDirty = true;
        private bool _enhancedFire;
        private float _nextFireUpdate;

        private readonly List<IGameEntity> _navMeshEntities = new ();

        private readonly HashSet<int> _activatedSceneObjects = new ();
        private readonly Dictionary<int, IGameEntity> _actorEntities = new ();

        private HashSet<int> _sceneObjectIdsToNotLoadFromSaveState;

        private GameResourceProvider _resourceProvider;
        private ISceneObjectFactory _sceneObjectFactory;
        private SceneStateManager _sceneStateManager;
        private bool _usesToonRendering;
        private IGameEntity _cameraEntity;
        private SkyBoxRenderer _skyBoxRenderer;
        private IMaterialManager _materialManager;

        protected override void OnEnableGameEntity()
        {
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        protected override void OnDisableGameEntity()
        {
            SetLightingActive(false);
            if (_lightingSettings != null) _lightingSettings.OnGameSettingsChanged -= OnLightingSettingsChanged;

            ScenePlaneFog.Clear();

            // Remove fog when scene is disabled
            if (RenderSettings.fog) RenderSettings.fog = false;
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

            foreach (int sceneObjectId in _activatedSceneObjects)
            {
                SceneObjects[sceneObjectId].Deactivate();
            }

            foreach (KeyValuePair<int, IGameEntity> actor in _actorEntities)
            {
                actor.Value.Destroy();
            }

            if (_skyBoxRenderer != null)
            {
                _skyBoxRenderer.Destroy();
            }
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
            _enhancedFire = _isNight && _lightingSettings?.ToonNightFireBoost == true;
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
                SetupEnvironmentLighting();
            }
            EngineLogger.Log($"SkyBox + NavMesh initialized in {timer.ElapsedMilliseconds} ms");
            timer.Restart();

            InitActorObjects(actorTintColor, Tilemap);
            EngineLogger.Log($"Actors initialized in {timer.ElapsedMilliseconds} ms");
            timer.Restart();

            InitSceneObjects();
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

        public SceneObject GetSceneObject(int id)
        {
            return SceneObjects.GetValueOrDefault(id);
        }

        internal byte GetScriptSwitchState(string sceneName, int objectId)
        {
            if (string.Equals(sceneName, ScnFile.SceneInfo.SceneName, StringComparison.OrdinalIgnoreCase))
                return GetSceneObject(objectId)?.ObjectInfo.SwitchState ?? 0;

            _sceneStateManager.TryGetSceneObjectStateOverride(ScnFile.SceneInfo.CityName,
                sceneName, objectId, out SceneObjectStateOverride state);

            return state?.SwitchState ?? FindObjectInRoom(sceneName, objectId)?.SwitchState ?? 0;
        }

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
        internal bool TryGetScriptChestState(string sceneName, int objectId, out byte state)
        {
            state = 0;
            if (FindObjectInRoom(sceneName, objectId) is not { Type: SceneObjectType.Chest or SceneObjectType.RareChest })
                return false;

            if (_sceneStateManager.TryGetSceneObjectStateOverride(ScnFile.SceneInfo.CityName,
                    sceneName, objectId, out SceneObjectStateOverride saved))
                state = saved.ChestState.GetValueOrDefault();

            return true;
        }
#endif

        public HashSet<int> GetAllActivatedSceneObjects()
        {
            return _activatedSceneObjects;
        }

        public Dictionary<int, SceneObject> GetAllSceneObjects()
        {
            return SceneObjects;
        }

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

        public bool IsPositionInsideJumpableArea(int layerIndex, Vector2Int tilePosition)
        {
            foreach (int objectId in _activatedSceneObjects)
            {
                SceneObject sceneObject = SceneObjects[objectId];
                if (sceneObject.ObjectInfo.Type == SceneObjectType.JumpableArea &&
                    layerIndex == sceneObject.ObjectInfo.LayerIndex &&
                    sceneObject.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(tilePosition.x, tilePosition.y))
                {
                    return true;
                }
            }

            return false;
        }

        private void RenderMesh()
        {
            // Render mesh
            _mesh = GameEntityFactory.Create($"Mesh_{ScnFile.SceneInfo.CityName}_{ScnFile.SceneInfo.SceneName}",
                _parent, worldPositionStays: false);
            _mesh.IsStatic = true; // Scene mesh is static

            PolyModelRenderer polyMeshRenderer = _mesh.AddComponent<PolyModelRenderer>();
            polyMeshRenderer.Render(ScenePolyMesh.PolFile,
                ScenePolyMesh.TextureProvider,
                _materialManager,
                isStaticObject: true,
                forceOpaqueWater: _usesToonRendering && HasOpaqueToonWater(ScnFile.SceneInfo));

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
            if (ScnFile.SceneInfo.SkyBox == 0) return;
            _skyBoxRenderer = _cameraEntity.AddComponent<SkyBoxRenderer>();
            ITexture2D[] skyBoxTextures = _resourceProvider.GetSkyBoxTextures((int) ScnFile.SceneInfo.SkyBox);
            IMaterial skyboxMaterial = _materialManager.CreateSkyboxMaterial(
                skyBoxTextures[0],
                skyBoxTextures[1],
                skyBoxTextures[2],
                skyBoxTextures[3],
                skyBoxTextures[4],
                skyBoxTextures[5]);
            _skyBoxRenderer.Render(_cameraEntity, skyboxMaterial);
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

        private void SetupEnvironmentLighting()
        {
            bool isNight = IsNightScene();
            bool isIndoors = ScnFile.SceneInfo.SceneType == SceneType.InDoor;
            Quaternion rotation = Quaternion.Euler(isIndoors ? 112f : 58f, isIndoors ? -20f : -30f, 0f);
            Color color = isNight ? new Color(0.68f, 0.77f, 1f) : new Color(1f, 0.94f, 0.86f);
            float intensity = isNight ? 0.7f : isIndoors ? 0.8f : 1f;

            string city = ScnFile.SceneInfo.CityName;
            var key = (city.ToLowerInvariant(), ScnFile.SceneInfo.SceneName.ToLowerInvariant());
            if (LightingConstants.MainLightColorInfoGlobal.TryGetValue(city, out Color cityColor))
                color = cityColor;
            if (LightingConstants.MainLightColorInfo.TryGetValue(key, out Color sceneColor))
                color = sceneColor;
            if (LightingConstants.MainLightRotationInfo.TryGetValue(key, out Quaternion sceneRotation))
                rotation = sceneRotation;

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
            if (_mainLight == null) return;

            _mainLight.enabled = active;
            if (active)
            {
                RenderSettings.sun = _mainLight;
                _cameraLighting?.SetScene(this, _isNight, _isIndoors);
            }
            else
            {
                if (RenderSettings.sun == _mainLight) RenderSettings.sun = null;
            }

            foreach (Light light in _fireLights.Values)
            {
                if (light != null) light.enabled = active;
            }

            _nextFireUpdate = 0f;
        }

        private void OnLightingSettingsChanged(string propertyName)
        {
            _lightingDirty = true;
            _nextFireUpdate = 0f;
        }

        private void LateUpdate()
        {
            if (_mainLight == null || !_mainLight.enabled) return;
            float now = Time.unscaledTime;
            if (now < _nextFireUpdate) return;
            _nextFireUpdate = now + 0.2f;

            if (_lightingDirty)
            {
                _enhancedFire = _isNight && _lightingSettings.ToonNightFireBoost;
                float contrast = _lightingSettings.ToonEnvironmentContrast
                    ? _lightingSettings.ToonEnvironmentContrastStrength : 0f;
                _mainLight.intensity = _mainLightIntensity * (_isNight && _isIndoors ? Mathf.Lerp(1f, 0.65f, contrast) : 1f);
                ToonLighting.ConfigureKeyShadows(_mainLight, _lightingSettings);
                foreach (Light light in _fireLights.Values)
                {
                    if (light != null)
                        ToonLighting.ConfigureFireFill(light, _enhancedFire, _isIndoors, _lightingSettings);
                }
                _lightingDirty = false;
            }

            bool fireShadows = _lightingSettings.ToonRealtimeShadows && _lightingSettings.ToonFireLighting &&
                               _lightingSettings.ToonFireShadows && _lightingSettings.ToonShadowStrength > 0f &&
                               _lightingSettings.ToonFireIntensityScale > 0f && _lightingSettings.ToonFireRangeScale > 0f;
            if (fireShadows && _lightingSettings.ToonFireShadowBudget > 0) SelectFireShadows();
            else ClearFireShadows();
        }

        private void SelectFireShadows()
        {
            GeometryUtility.CalculateFrustumPlanes(_lightingCamera, _fireFrustum);
            Transform cameraTransform = _lightingCamera.transform;
            Vector3 cameraPosition = cameraTransform.position;
            Vector3 forward = cameraTransform.forward;
            float shadowDistance = UniversalRenderPipeline.asset.shadowDistance;
            int budget = _lightingSettings.ToonFireShadowBudget;
            Array.Clear(_shadowCandidates, 0, _shadowCandidates.Length);
            Array.Fill(_shadowCandidateScores, float.PositiveInfinity);
            foreach (Light light in _fireLights.Values)
            {
                if (light == null || !light.isActiveAndEnabled || light.intensity <= 0f) continue;

                Vector3 position = light.transform.position;
                if (!IsFireInView(position, light.range) ||
                    (position - cameraPosition).sqrMagnitude > Mathf.Pow(shadowDistance + light.range, 2f))
                    continue;

                // Prefer coverage near the middle of the shot, including fires just beyond the frame.
                Vector3 toLight = position - cameraPosition;
                float depth = Vector3.Dot(toLight, forward);
                float lateral = (toLight - depth * forward).sqrMagnitude;
                float score = lateral / Mathf.Max(depth * depth, 1f) + Mathf.Abs(depth) * 0.005f;
                if (Array.IndexOf(_shadowedFires, light) >= 0) score *= 0.8f;

                // Keep the best candidates without allocating or sorting the whole light set.
                for (int index = 0; index < budget; index++)
                {
                    if (score >= _shadowCandidateScores[index]) continue;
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
                if (plane.GetDistanceToPoint(position) < -range) return false;
            }
            return true;
        }

        private void ClearFireShadows()
        {
            foreach (Light previous in _shadowedFires)
            {
                if (previous != null) previous.shadows = LightShadows.None;
            }
            Array.Clear(_shadowedFires, 0, _shadowedFires.Length);
        }

        private void InitSceneObjects()
        {
            foreach (SceneObject sceneObject in SceneObjects.Values)
            {
                if (!_sceneObjectIdsToNotLoadFromSaveState.Contains(sceneObject.ObjectInfo.Id) &&
                    _sceneStateManager.TryGetSceneObjectStateOverride(ScnFile.SceneInfo.CityName,
                        ScnFile.SceneInfo.SceneName,
                        sceneObject.ObjectInfo.Id,
                        out SceneObjectStateOverride state) && state.IsActivated.HasValue)
                {
                    if (state.IsActivated.Value)
                    {
                        ActivateSceneObject(sceneObject.ObjectInfo.Id);
                    }
                }
                else if (sceneObject.ObjectInfo.InitActive == 1)
                {
                    ActivateSceneObject(sceneObject.ObjectInfo.Id);
                }
            }
        }

        private void InitActorObjects(Color tintColor, Tilemap tilemap)
        {
            foreach (GameActor actorObject in Actors.Values)
            {
                CreateActorObject(actorObject, tintColor, tilemap);
            }
        }

        internal void RestoreObjectState(int id)
        {
            if (!SceneObjects.ContainsKey(id) || IgnoresSavedObjectState(id))
                return;

            ScnObjectInfo authored = ScnFile.ObjectInfos.Last(item => item.Id == id);
            _sceneStateManager.TryGetSceneObjectStateOverride(
                ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.SceneName, id, out SceneObjectStateOverride state);
            ScnObjectInfo info = state?.ApplyOverrides(authored) ?? authored;

            SceneObject restored = _sceneObjectFactory.Create(info, ScnFile.SceneInfo);
            RestoreMechanismState(restored, authored, state);
            DeactivateSceneObject(id);
            SceneObjects[id] = restored;
            if (state?.IsActivated ?? info.InitActive == 1)
                ActivateSceneObject(id);
        }

        public void ActivateSceneObject(int id)
        {
            if (_activatedSceneObjects.Contains(id)) return;
            SceneObject sceneObject = SceneObjects[id];

            Color tintColor = Color.White;
            if (IsNightScene())
            {
                tintColor = new Color(0.35f, 0.35f, 0.35f, 1f);
            }

            IGameEntity sceneObjectGameEntity;
            try
            {
                sceneObjectGameEntity = sceneObject.Activate(_resourceProvider, tintColor);
            }
            finally
            {
                // Scene disposal must also own an object whose activation threw.
                sceneObject.GetGameEntity()?.SetParent(_parent, worldPositionStays: false);
            }

            if (_usesToonRendering)
            {
                if (sceneObject.GraphicsEffectType == GraphicsEffectType.Fire &&
                    sceneObjectGameEntity.GetComponent<FireEffect>() is { } fireEffect &&
                    !fireEffect.EffectGameEntity.IsNullOrDisposed())
                {
                    var yOffset = EffectConstants.FireEffectInfo[fireEffect.FireEffectType].lightSourceYOffset;
                    var parent = (Transform)fireEffect.EffectGameEntity.Transform.NativeObject;
                    var light = ToonLighting.CreateFireFill(parent, yOffset, _enhancedFire, _isIndoors, _lightingSettings);
                    light.enabled = _mainLight.enabled;
                    _fireLights.Add(id, light);
                    _nextFireUpdate = 0f;
                }
            }

            _activatedSceneObjects.Add(sceneObject.ObjectInfo.Id);
        }

        public void DeactivateSceneObject(int id)
        {
            if (!_activatedSceneObjects.Contains(id)) return;
            _activatedSceneObjects.Remove(id);

            if (_fireLights.Remove(id, out Light light))
            {
                if (light != null)
                {
                    light.shadows = LightShadows.None;
                    light.enabled = false;
                }
                _nextFireUpdate = 0f;
            }

            SceneObjects[id].Deactivate();
        }

        private void CreateActorObject(GameActor actor, Color tintColor, Tilemap tileMap)
        {
            if (_actorEntities.ContainsKey(actor.Id)) return;

            IGameEntity actorGameEntity = ActorFactory.CreateActorGameEntity(_resourceProvider,
                actor,
                tileMap,
                isDropShadowEnabled: !_usesToonRendering,
                tintColor,
                ActorMovementMaxYDifferential,
                ActorMovementMaxYDifferentialCrossLayer,
                ActorMovementMaxYDifferentialCrossPlatform,
                GetAllActiveActorBlockingTilePositions,
                _parent);
            _actorEntities[actor.Id] = actorGameEntity;
            actorGameEntity.GetComponent<ActorActionController>().GetSceneActors = () => _actorEntities.Values;
        }

        /// <summary>
        /// Get all tile positions blocked by the active actors in current scene.
        /// </summary>
        internal HashSet<Vector2Int> GetAllActiveActorBlockingTilePositions(int layerIndex, int[] excludeActorIds)
        {
            Dictionary<int, IGameEntity> allActors = GetAllActorGameEntities();

            HashSet<Vector2Int> actorTiles = new HashSet<Vector2Int>();
            foreach ((int id, IGameEntity actor) in allActors)
            {
                if (excludeActorIds.Contains(id)) continue;
                if (actor.GetComponent<ActorController>().IsActive &&
                    !actor.GetComponent<ActorActionController>().AllowsActorOverlap)
                {
                    ActorMovementController actorMovementController = actor.GetComponent<ActorMovementController>();
                    if (actorMovementController.GetCurrentLayerIndex() != layerIndex) continue;
                    Vector2Int tilePosition = actorMovementController.GetTilePosition();
                    actorTiles.Add(tilePosition);
                }
            }

            HashSet<Vector2Int> obstacles = new();
            foreach (Vector2Int actorTile in actorTiles)
            {
                if (!Tilemap.IsTilePositionInsideTileMap(actorTile, layerIndex)) continue;

                obstacles.Add(actorTile);

                // Mark 8 tiles right next to the actor tile as obstacles
                foreach (Direction direction in DirectionUtils.AllDirections)
                {
                    Vector2Int neighbourTile = actorTile + DirectionUtils.ToVector2Int(direction);
                    if (Tilemap.IsTilePositionInsideTileMap(neighbourTile, layerIndex))
                    {
                        obstacles.Add(neighbourTile);
                    }
                }
            }

            return obstacles;
        }

        public void Execute(SceneEnablePlaneFogCommand command)
        {
            RenderSettings.fog = false;
            ScenePlaneFog.Set(command);
            foreach (var actor in GetAllActorGameEntities().Values)
                ScenePlaneFog.ApplyActor(actor);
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

        public void Execute(SceneActivateObjectCommand command)
        {
            if (!SceneObjects.ContainsKey(command.ObjectId)) return;

            if (command.IsActive == 1)
            {
                ActivateSceneObject(command.ObjectId);
            }
            else
            {
                DeactivateSceneObject(command.ObjectId);
            }

            // Save the activation state since it is activated/de-activated by the script
            _sceneStateManager.Execute(new SceneSaveGlobalObjectActivationStateCommand(
                ScnFile.SceneInfo.CityName,
                ScnFile.SceneInfo.SceneName,
                command.ObjectId,
                command.IsActive == 1));
        }

        public void Execute(ActorActivateCommand command)
        {
            if (!_actorEntities.TryGetValue(command.ActorId, out IGameEntity actorGameEntity)) return;

            bool active = command.IsActive == 1;
            actorGameEntity.GetComponent<ActorController>().IsActive = active;
            ScnNpcInfo actor = Actors[command.ActorId].Info;
            if (actor.Type == ActorType.CombatNpc && actor.MonsterCanRespawn == 0)
                _sceneStateManager.SetMonsterActivation(ScnFile.SceneInfo.CityName, ScnFile.SceneInfo.SceneName, actor.Id, active);
        }

        public void Execute(ActorLookAtActorCommand command)
        {
            if (!_actorEntities.ContainsKey(command.ActorId) ||
                !_actorEntities.ContainsKey(command.LookAtActorId)) return;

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
                    0f, _resourceProvider.EffectResources, 1, edits: null, continuous: true);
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
        }

        public void Execute(SceneMoveObjectCommand command)
        {
            if (_activatedSceneObjects.Contains(command.ObjectId))
            {
                SceneObject sceneObject = SceneObjects[command.ObjectId];

                GameBoxVector3 gameBoxPositionOffset = new(
                    command.GameBoxXOffset,
                    command.GameBoxYOffset,
                    command.GameBoxZOffset);

                GameBoxVector3 originalPosition = ScnFile.ObjectInfos.First(_ => _.Id == command.ObjectId).GameBoxPosition;

                // There are some objects that moved by scene scripts right after scene load which are persisted by
                // SceneStateManager. Next time when the scene is loaded, SceneStateManager will set these objects to
                // their final position. Thus we need to ignore these particular SceneMoveObject command issued by
                // scene script. We are doing this by checking if the object current position is the same as the
                // original position + SceneMoveObjectCommand offset.
                // Example: The climbable object in PAL3 scene m08 3.
                if (sceneObject.ObjectInfo.GameBoxPosition != originalPosition &&
                    GameBoxVector3.Distance(originalPosition + gameBoxPositionOffset, sceneObject.ObjectInfo.GameBoxPosition) < 0.01f)
                {
                    // Don't do anything since this object has already been moved by the SceneStateManager
                    EngineLogger.LogWarning($"Won't move object {command.ObjectId} since it has already been " +
                                   "moved by the SceneStateManager on scene load");
                    return;
                }

                IGameEntity sceneObjectEntity = sceneObject.GetGameEntity();
                Vector3 offset = gameBoxPositionOffset.ToUnityPosition();
                Vector3 toPosition = sceneObjectEntity.Transform.Position + offset;
                StartCoroutine(sceneObjectEntity.Transform.MoveAsync(toPosition, command.Duration));

                // Save the new position since it is moved by the script
                GameBoxVector3 toGameBoxPosition = toPosition.ToGameBoxPosition();
                Pal3.Instance.Execute(
                    new SceneSaveGlobalObjectPositionCommand(ScnFile.SceneInfo.CityName,
                        ScnFile.SceneInfo.SceneName,
                        command.ObjectId,
                        toGameBoxPosition.X,
                        toGameBoxPosition.Y,
                        toGameBoxPosition.Z));
            }
            else
            {
                EngineLogger.LogError($"Scene object not found or not activated yet: {command.ObjectId}");
            }
        }

        #if PAL3A
        public void Execute(SceneCloseDoorCommand command) => SetScriptDoorState(command.ObjectId, open: false);

        public void Execute(SceneEnableFogCommand command)
        {
            ScenePlaneFog.Clear();
            float intensity = Mathf.Clamp01(command.Intensity);
            Shader.SetGlobalFloat(FogReductionId, 1f - intensity);
            RenderSettings.fog = intensity > 0f;
            if (!RenderSettings.fog)
                return;

            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(
                command.Red / 255f,
                command.Green / 255f,
                command.Blue / 255f,
                command.Alpha / 255f).ToUnityColor();
            RenderSettings.fogStartDistance = command.StartDistance.ToUnityDistance();
            RenderSettings.fogEndDistance = command.EndDistance.ToUnityDistance();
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
