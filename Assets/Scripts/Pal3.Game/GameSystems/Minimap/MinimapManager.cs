// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Minimap
{
    using System;
    using UI.Field;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using Actor;
    using Actor.Controllers;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.Utilities;
    using Engine.Core.Abstraction;
    using Scene;
    using Scene.SceneObjects;
    using Settings;
    using State;
    using Data;
    using UnityEngine;
    using UnityEngine.InputSystem;

    using GameBoxVector3 = Core.Primitives.GameBoxVector3;
    using GameBoxRect = Core.Primitives.GameBoxRect;

    public sealed class MinimapManager : IDisposable,
        ICommandExecutor<PlayerActorTilePositionUpdatedNotification>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<ScenePostLoadingNotification>,
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private readonly ITransform _cameraTransform;
        private readonly GameResourceProvider _resources;
        private readonly SceneManager _sceneManager;
        private readonly MinimapTextureCreator _miniMapTextureCreator;
        private readonly InputAction _toggleAction;
        private readonly GameStateManager _state;
        private readonly GameSettings _settings;
        private readonly MinimapView _view;
        private readonly UI.Field.FieldHud _hud;
        private string _location;
        private Vector3 _playerMapPosition;
        private bool _hasPlayerMapPosition;
        private ITexture2D[] _miniMapTextures;
        private (MinimapLayerExploration Mask, bool Track)[] _layerExploration;
        private MinimapExplorationState _exploration = new();
        private Tilemap _currentTilemap;
        private GameScene _objectMapScene;
#if PAL3
        private Pal3SceneNavigationMap _navigationMap;
#elif PAL3A
        private long _lastPaintVersion;
        private bool _terrainVisible;
#endif
        private GameState _currentGameState = GameState.UI;

        public MinimapManager(GameResourceProvider resources, ITransform cameraTransform, SceneManager sceneManager,
            MinimapTextureCreator minimapTextureCreator)
        {
            _resources = Requires.IsNotNull(resources, nameof(resources));
            _cameraTransform = Requires.IsNotNull(cameraTransform, nameof(cameraTransform));
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _miniMapTextureCreator = Requires.IsNotNull(minimapTextureCreator, nameof(minimapTextureCreator));
            _settings = ServiceLocator.Instance.Get<GameSettings>();
            _hud = ServiceLocator.Instance.Get<UI.TouchControlUIManager>().Hud;
            _view = new MinimapView(ToggleExpanded, _hud);
            _hud.MapButton.Clicked += OpenPanorama;
            _hud.DirectionButton.Clicked += ToggleDirection;
            _toggleAction = new InputAction("Toggle map", InputActionType.Button,
                interactions: "tap(duration=0.42);hold(duration=0.42)");
            _toggleAction.AddBinding("<Keyboard>/m");
            _toggleAction.AddBinding("<Gamepad>/select");
            _toggleAction.performed += OnToggle;
            _state = ServiceLocator.Instance.Get<GameStateManager>();
            _state.DebugStateLeft += CancelPendingShortcut;
            _toggleAction.Enable();
            RefreshVisibility();
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            _hud.MapButton.Clicked -= OpenPanorama;
            _hud.DirectionButton.Clicked -= ToggleDirection;
            _state.DebugStateLeft -= CancelPendingShortcut;
            _toggleAction.Dispose();
            DisposeCurrentMap();
            _view.Dispose();
        }

        internal void EnsureSceneObjectOwnership(GameScene scene)
        {
            if (scene == null || scene.GetTilemap() == null ||
                !ReferenceEquals(scene, _sceneManager.GetCurrentScene()) || ReferenceEquals(_objectMapScene, scene))
                return;
#if PAL3A
            if (!scene.CanInitializeNativeObjectOwnership)
                return;
#endif
            _objectMapScene = scene;
#if PAL3
            _navigationMap = new Pal3SceneNavigationMap(scene, _resources);
#elif PAL3A
            _miniMapTextureCreator.ObjectMap?.Dispose();
            _miniMapTextureCreator.ObjectMap = new NativeMinimapObjectMap(scene, _resources,
                NativeMinimapObjectMap.ResolveRuntimeInteractionCount,
                NativeMinimapObjectMap.ResolveRuntimeNonBlocking);
            scene.GetTilemap().GroundOwners = _miniMapTextureCreator.ObjectMap;
#endif
        }

#if PAL3A
        internal bool TryGetNativeRoadPassability(GameScene scene, int objectId, int layer,
            Vector3 unityPosition, out bool passable)
        {
            passable = false;
            if (scene == null || !scene.CanInitializeNativeObjectOwnership)
                return false;
            EnsureSceneObjectOwnership(scene);
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()) ||
                scene.GetSceneObject(objectId) is not Scene.SceneObjects.RoadElevatorOrBlockerObject)
                return false;
            Tilemap tilemap = scene.GetTilemap();
            if (tilemap == null || layer < 0 || layer >= tilemap.GetLayerCount())
                return false;
            Vector2Int tile = tilemap.GetTilePosition(unityPosition, layer);
            if (!tilemap.TryGetTile(tile, layer, out NavTile info))
                return false;
            NativeMinimapObjectMap map = _miniMapTextureCreator.ObjectMap;
            map?.SyncPendingChanges();
            return map != null && map.TryGetNativeRoadPassability(objectId, layer, tile.x, tile.y,
                info.DistanceToNearestObstacle, out passable);
        }

        internal bool PrepareNativeThreePhaseRestore(GameScene scene, int objectId)
        {
            NativeMinimapObjectMap map = NativeThreePhaseMap(scene, objectId);
            return map != null && map.PrepareNativeThreePhaseRestore(objectId,
                scene.GetSceneObject(objectId).NativeMapLayer);
        }

        internal bool UpdateNativeThreePhaseFootprint(GameScene scene, int objectId,
            GameBoxRect previousStoredRect, out GameBoxRect nextStoredRect)
        {
            nextStoredRect = previousStoredRect;
            NativeMinimapObjectMap map = NativeThreePhaseMap(scene, objectId);
            return map != null && map.UpdateNativeThreePhaseFootprint(objectId,
                scene.GetSceneObject(objectId).NativeMapLayer, previousStoredRect, out nextStoredRect);
        }

        internal bool TryGetNativeThreePhaseStoredRect(GameScene scene, int objectId, out GameBoxRect storedRect)
        {
            storedRect = default;
            NativeMinimapObjectMap map = NativeThreePhaseMap(scene, objectId);
            return map != null && map.TryGetNativeThreePhaseStoredRect(objectId, out storedRect);
        }

        private NativeMinimapObjectMap NativeThreePhaseMap(GameScene scene, int objectId)
        {
            if (scene == null || !scene.CanInitializeNativeObjectOwnership ||
                !ReferenceEquals(scene, _sceneManager.GetCurrentScene()) ||
                scene.GetSceneObject(objectId)?.ObjectInfo.Type != SceneObjectType.ThreePhaseBridge)
                return null;
            EnsureSceneObjectOwnership(scene);
            return ReferenceEquals(scene, _objectMapScene) ? _miniMapTextureCreator.ObjectMap : null;
        }

        internal void WriteNativeChestFootprint(GameScene scene, int objectId, bool clear)
        {
            if (scene == null)
                return;
            EnsureSceneObjectOwnership(scene);
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()) ||
                scene.GetSceneObject(objectId) is not { UsesNativeChest: true } chest)
                return;
            _miniMapTextureCreator.ObjectMap?.WriteNativeChestFootprint(objectId, clear, chest.NativeMapLayer);
        }

        internal void WriteNativeRoadFootprint(GameScene scene, int objectId, bool clear)
        {
            if (scene == null)
                return;
            EnsureSceneObjectOwnership(scene);
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()) ||
                scene.GetSceneObject(objectId) is not Scene.SceneObjects.RoadElevatorOrBlockerObject road)
                return;
            _miniMapTextureCreator.ObjectMap?.WriteNativeRoadFootprint(objectId, clear, road.NativeMapLayer);
        }
#endif

        internal void BeginNativeObjectPoseUpdate(GameScene scene, int objectId)
        {
            EnsureSceneObjectOwnership(scene);
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return;
#if PAL3
            _navigationMap?.BeginNativeObjectPoseUpdate(objectId);
#elif PAL3A
            _miniMapTextureCreator.ObjectMap?.BeginNativeObjectPoseUpdate(objectId);
#endif
        }

        internal void EndNativeObjectPoseUpdate(GameScene scene, int objectId)
        {
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return;
#if PAL3
            _navigationMap?.EndNativeObjectPoseUpdate(objectId);
#elif PAL3A
            _miniMapTextureCreator.ObjectMap?.EndNativeObjectPoseUpdate(objectId);
#endif
        }

        internal void TransferNativeObjectLayer(GameScene scene, int objectId, int oldLayer, int newLayer, int navProjectionLayer)
        {
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return;
#if PAL3
            _navigationMap?.TransferNativeObjectLayer(objectId, oldLayer, newLayer, navProjectionLayer);
#elif PAL3A
            _miniMapTextureCreator.ObjectMap?.TransferNativeObjectLayer(objectId, oldLayer, newLayer, navProjectionLayer);
#endif
        }

        internal object CaptureLegacyObjectOwnership(GameScene scene)
        {
            EnsureSceneObjectOwnership(scene);
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return null;
#if PAL3
            return _navigationMap?.CaptureLegacyObjectOwnership();
#elif PAL3A
            return _miniMapTextureCreator.ObjectMap?.CaptureLegacyObjectOwnership();
#endif
        }

        internal void RestoreLegacyObjectOwnership(GameScene scene, object checkpoint, IReadOnlyCollection<int> driftObjectIds)
        {
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return;
#if PAL3
            _navigationMap?.RestoreLegacyObjectOwnership(checkpoint, driftObjectIds);
#elif PAL3A
            _miniMapTextureCreator.ObjectMap?.RestoreLegacyObjectOwnership(checkpoint, driftObjectIds);
#endif
        }

        internal void DiscardLegacyObjectOwnership(GameScene scene, object checkpoint)
        {
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return;
#if PAL3
            _navigationMap?.DiscardLegacyObjectOwnership(checkpoint);
#elif PAL3A
            _miniMapTextureCreator.ObjectMap?.DiscardLegacyObjectOwnership(checkpoint);
#endif
        }

        internal void BeginScriptObjectMovement(GameScene scene, int objectId)
        {
            EnsureSceneObjectOwnership(scene);
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return;
            int? effectiveLayer = scene.GetSceneObject(objectId) is StaticOrAnimatedObject { UsesNativeType17: true } nativeType17
                ? nativeType17.NativeMapLayer : null;
#if PAL3
            _navigationMap?.BeginScriptObjectMovement(objectId, effectiveLayer);
#elif PAL3A
            _miniMapTextureCreator.ObjectMap?.BeginScriptObjectMovement(objectId, effectiveLayer);
#endif
        }

        internal void EndScriptObjectMovement(GameScene scene, int objectId)
        {
            EnsureSceneObjectOwnership(scene);
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return;
            int? effectiveLayer = scene.GetSceneObject(objectId) is StaticOrAnimatedObject { UsesNativeType17: true } nativeType17
                ? nativeType17.NativeMapLayer : null;
#if PAL3
            _navigationMap?.EndScriptObjectMovement(objectId, effectiveLayer);
#elif PAL3A
            _miniMapTextureCreator.ObjectMap?.EndScriptObjectMovement(objectId, effectiveLayer);
#endif
        }

        internal object CaptureScriptObjectRestore(GameScene scene, int objectId, int effectiveMapLayer)
        {
            EnsureSceneObjectOwnership(scene);
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return null;
#if PAL3
            return _navigationMap?.CaptureScriptObjectRestore(objectId, effectiveMapLayer);
#elif PAL3A
            return _miniMapTextureCreator.ObjectMap?.CaptureScriptObjectRestore(objectId, effectiveMapLayer);
#endif
        }

        internal void ReplayScriptObjectRestore(GameScene scene, int objectId, NativeObjectRestorePlacement placement,
            GameBoxVector3? nativePlacementPosition = null, bool clearBeforeRecordCopy = false, object preCopyToken = null)
        {
            EnsureSceneObjectOwnership(scene);
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return;
#if PAL3
            _navigationMap?.ReplayScriptObjectRestore(objectId, placement, nativePlacementPosition, clearBeforeRecordCopy, preCopyToken);
#elif PAL3A
            _miniMapTextureCreator.ObjectMap?.ReplayScriptObjectRestore(objectId, placement, nativePlacementPosition, clearBeforeRecordCopy, preCopyToken);
#endif
        }

        // Owner allocation is scene state, independent of HUD visibility,
        // exploration, or world-clock pause. Sample after scene component updates.
        internal void RefreshObjectOwnership()
        {
            if (_objectMapScene == null || !ReferenceEquals(_objectMapScene, _sceneManager.GetCurrentScene()))
                return;
#if PAL3
            _navigationMap?.Refresh();
#elif PAL3A
            _miniMapTextureCreator.ObjectMap?.SyncPendingChanges();
#endif
        }

        public void LateUpdate(float deltaTime)
        {
            var actor = PlayerEntity();
            if (_currentGameState == GameState.Gameplay && actor != null)
                RevealLeaderPosition(actor);
            RefreshVisibility(deltaTime, actor);
        }

        private void RevealLeaderPosition(IGameEntity actor, bool restored = false)
        {
            var movement = actor.GetComponent<ActorMovementController>();
            if (movement == null || (uint)movement.GetCurrentLayerIndex() >= (uint)_currentTilemap.GetLayerCount())
                return;

            Vector3 position = actor.Transform.Position;
            // Entry scripts can place the leader several frames after loading. The
            // synthetic spawn may already have been snapped onto walkable ground.
            if (!restored && !_hasPlayerMapPosition && movement.PlacementVersion == 0 && position == movement.SpawnPosition)
            {
                var info = actor.GetComponent<ActorController>().GetActor().Info;
                var initial = new GameBoxVector3(info.GameBoxXPosition, info.GameBoxYPosition, info.GameBoxZPosition);
                if (initial.ToUnityPosition() == NpcInfoFactory.ActorInitPosition)
                    return;
            }
            RevealLayers(position);
        }

        private IGameEntity PlayerEntity()
        {
            if (_currentTilemap == null)
                return null;
            int player = ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId();
            return _sceneManager.GetCurrentScene()?.GetActorGameEntity(player);
        }

        private bool IsAvailable() => _currentGameState == GameState.Gameplay && _currentTilemap != null &&
            _sceneManager.GetCurrentScene().GetSceneInfo().SceneType != SceneType.InDoor;

        private bool CanAcceptInput() => IsAvailable() && !_state.IsDebugging;

        internal MinimapExplorationState Capture() => _exploration.Copy();

        internal void Restore(MinimapExplorationState state)
        {
            if (state != null && !state.IsValid())
                throw new ArgumentException("Invalid minimap exploration.", nameof(state));
            bool rebuild = _currentTilemap != null;
            DisposeCurrentMap(preserveObjectOwnership: true);
            _exploration = state?.Copy() ?? new MinimapExplorationState();
            // A valid older checkpoint may carry only visited rooms. Re-enter the
            // live room after restoring history, even when no current mask was saved.
            if (rebuild)
            {
                BuildCurrentMap(_sceneManager.GetCurrentScene());
                // The checkpoint has already restored the final leader position.
                if (PlayerEntity() is { } actor)
                    RevealLeaderPosition(actor, restored: true);
                RefreshVisibility();
            }
        }

        private void OnToggle(InputAction.CallbackContext context)
        {
            if (ServiceLocator.GetExisting<UI.MainMenu>()?.ClosePanorama() == true)
            {
                UI.UiSound.Play(UI.UiCue.Back);
                return;
            }
            if (context.interaction is UnityEngine.InputSystem.Interactions.HoldInteraction)
                ToggleExpanded();
            else
                OpenPanorama();
        }

        private void OpenPanorama()
        {
            if (!CanAcceptInput() || !_hasPlayerMapPosition)
                return;
            ServiceLocator.GetExisting<UI.MainMenu>()?.OpenPanorama(_location, BuildPanoramaLayers,
                _playerMapPosition, PlayerEntity()?.Transform.EulerAngles.y ?? 0);
        }

        private Task<UI.Toolkit.PanoramaScreen.Layer[]> BuildPanoramaLayers()
        {
            // The panorama can open while the minimap is collapsed.
            RevealLayers(_playerMapPosition, panorama: true);
            var layers = new UI.Toolkit.PanoramaScreen.Layer[_miniMapTextures.Length];
            var masks = new MinimapLayerExploration[layers.Length];
            for (int i = 0; i < layers.Length; i++)
            {
                var layer = _currentTilemap.GetLayer(i);
                var origin = -_currentTilemap.ToGridPosition(_playerMapPosition, i);
                var grid = new Rect(origin, new Vector2(layer.Width, layer.Height));
                var (mask, track) = _layerExploration[i];
                int rank = LayerRank(i);
                layers[rank] = new UI.Toolkit.PanoramaScreen.Layer((Texture)_miniMapTextures[i].NativeObject, grid, grid);
                if (track)
                    masks[rank] = mask.Copy();
            }

            // The page may close while the scan runs. Only read snapshots, never live scene data.
            return Task.Run(() =>
            {
                for (int i = 0; i < layers.Length; i++)
                {
                    if (masks[i] == null)
                        continue;
                    var layer = layers[i];
                    layers[i] = new UI.Toolkit.PanoramaScreen.Layer(layer.Texture, layer.Grid,
                        ExploredBounds(masks[i], layer.Grid.min));
                }
                return layers;
            });
        }

        // Fit the known paths once on opening. A newly entered maze can be hundreds of tiles wide.
        private static Rect ExploredBounds(MinimapLayerExploration mask, Vector2 origin)
        {
            Vector2 min = Vector2.zero;
            Vector2 max = Vector2.zero;
            for (int i = 0; i < mask.Bits.Length; i++)
            {
                int bits = mask.Bits[i];
                for (int index = i * 8; bits != 0; index++, bits >>= 1)
                {
                    if ((bits & 1) == 0)
                        continue;
                    var tile = origin + new Vector2(index % mask.Width, index / mask.Width);
                    min = Vector2.Min(min, tile);
                    max = Vector2.Max(max, tile + Vector2.one);
                }
            }
            return new Rect(min, max - min);
        }

        internal void ToggleExpanded()
        {
            if (!CanAcceptInput())
            {
                return;
            }

            _view.Toggle();
            UI.UiSound.Play(_view.Expanded ? UI.UiCue.Open : UI.UiCue.Back);
            RefreshVisibility();
        }

        private void ToggleDirection()
        {
            if (!CanAcceptInput())
                return;
            _settings.MinimapFollowsCamera = !_settings.MinimapFollowsCamera;
            UI.UiSound.Play(_settings.MinimapFollowsCamera ? UI.UiCue.On : UI.UiCue.Off);
            _settings.SaveSettings();
            RefreshVisibility();
        }

        private void RefreshVisibility(float deltaTime = 0, IGameEntity actor = null)
        {
            _view.Update(deltaTime, IsAvailable(), _cameraTransform.EulerAngles.y,
                (actor ?? PlayerEntity())?.Transform.EulerAngles.y ?? 0f, _settings.MinimapFollowsCamera);
            LayoutLayers();
        }

        public void Execute(PlayerActorTilePositionUpdatedNotification command)
        {
            if (_currentTilemap == null || command.LayerIndex < 0 || command.LayerIndex >= _currentTilemap.GetLayerCount())
                return;
            // Layers may have different grid origins. Project the actual leader position
            // onto each layer, retaining the tile fallback for detached notifications.
            var tile = new Vector2Int(command.TileXPosition, command.TileYPosition);
            var actor = PlayerEntity();
            if (actor != null && _currentTilemap.GetTilePosition(actor.Transform.Position, command.LayerIndex) == tile)
                RevealLeaderPosition(actor);
            else
                RevealLayers(_currentTilemap.GetWorldPosition(tile, command.LayerIndex));
            RefreshVisibility();
        }

        private int LayerRank(int index)
        {
#if PAL3
            var scene = _sceneManager.GetCurrentScene().GetSceneInfo();
            if (_miniMapTextures.Length == 2 && (scene.Is("q08", "q08") || scene.Is("q08", "q08f") || scene.Is("q08", "q08p")))
                return (index + 1) % 2;
#elif PAL3A
            // PAL3A normal HUD keeps its NAV layer order.
#endif
            return index;
        }

        private void RevealLayers(Vector3 position, bool panorama = false)
        {
            var previous = _playerMapPosition;
            bool refresh = !_hasPlayerMapPosition;
            bool visible = panorama || _view.DrawMap || _view.Expanded;
#if PAL3A
            // Doors and other mechanisms can change the terrain under a stationary player.
            long version = _miniMapTextureCreator.ObjectMap?.PaintVersion ?? 0;
            refresh |= version != _lastPaintVersion || visible && !_terrainVisible;
            _lastPaintVersion = version;
            _terrainVisible = visible;
#endif
            if (!refresh && previous.Equals(position))
                return;
            _playerMapPosition = position;
            _hasPlayerMapPosition = true;
            for (int i = 0; i < _miniMapTextures.Length; i++)
            {
                NavLayer layer = _currentTilemap.GetLayer(i);
                Vector2Int tile = _currentTilemap.GetTilePosition(position, i);
                var (mask, track) = _layerExploration[i];
#if PAL3
                if (!track)
                    continue;
#endif
                if (!refresh && (!track || _currentTilemap.GetTilePosition(previous, i) == tile))
                    continue;
#if PAL3A
                // The base layer can be rebuilt from the mask when shown. Upper layers
                // preserve discovered moving platforms in their previous pixels.
                if (i == 0 && !visible && !refresh)
                {
                    mask.Reveal(tile.x, tile.y);
                    continue;
                }
#endif
                _miniMapTextureCreator.Reveal(_miniMapTextures[i], layer, mask, tile.x, tile.y, LayerRank(i), track, visible);
            }
        }

        private void LayoutLayers()
        {
            if (_miniMapTextures == null || !_view.DrawMap || !_hasPlayerMapPosition)
                return;
            // Use the same world scale for all floors, including offset upper walkways.
            var reference = _currentTilemap.GetLayer(0);
            float scale = Mathf.Clamp(1080f / Mathf.Max(reference.Width, reference.Height), 3.5f, 5f) * .9f;
            for (int i = 0; i < _miniMapTextures.Length; i++)
            {
                NavLayer layer = _currentTilemap.GetLayer(i);
                Vector2 size = new Vector2(layer.Width, layer.Height) * scale;
                Vector2 center = size * .5f - _currentTilemap.ToGridPosition(_playerMapPosition, i) * scale;
                _hud.PlaceLayer(LayerRank(i), size, new Vector2(center.x, -center.y));
            }
        }

        public void Execute(ResetGameStateCommand command)
        {
            DisposeCurrentMap();
            _exploration = new MinimapExplorationState();
        }

        public void Execute(ScenePostLoadingNotification command)
        {
            // An earlier listener may have synchronously entered another room and
            // already built its map before the outer notification reaches us.
            GameScene current = _sceneManager.GetCurrentScene();
            if (current == null || ReferenceEquals(_currentTilemap, current.GetTilemap()))
                return;
            BuildCurrentMap(current);
            RefreshVisibility();
        }

#if PAL3
        internal Pal3SceneNavigationMap GetInteractionNavigationMap(GameScene scene, bool refresh = true)
        {
            if (!ReferenceEquals(scene, _objectMapScene) || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return null;
            if (refresh)
                _navigationMap?.Refresh();
            return _navigationMap;
        }
#elif PAL3A
        internal NativeMinimapObjectMap GetNativeObjectOwnershipMap(GameScene scene)
        {
            if (scene == null || !scene.CanInitializeNativeObjectOwnership ||
                !ReferenceEquals(scene, _sceneManager.GetCurrentScene()))
                return null;
            EnsureSceneObjectOwnership(scene);
            if (!ReferenceEquals(scene, _objectMapScene))
                return null;
            NativeMinimapObjectMap map = _miniMapTextureCreator.ObjectMap;
            map?.SyncPendingChanges();
            return map;
        }

        internal NativeMinimapObjectMap GetInteractionObjectMap(GameScene scene)
        {
            if (!ReferenceEquals(scene, _sceneManager.GetCurrentScene()) ||
                !ReferenceEquals(scene.GetTilemap(), _currentTilemap))
                return null;
            NativeMinimapObjectMap map = _miniMapTextureCreator.ObjectMap;
            map?.SyncPendingChanges();
            return map;
        }
#endif

        private void BuildCurrentMap(GameScene current)
        {
            SceneType sceneType = current.GetSceneInfo().SceneType;
#if PAL3
            // The final New Immortal Realm floor is labelled outdoor in the scene file.
            if (current.GetSceneInfo().Is("m25", "3"))
                sceneType = SceneType.Maze;
#endif
            _currentTilemap = current.GetTilemap();
            EnsureSceneObjectOwnership(current);
            RefreshObjectOwnership();
            (string city, string scene) = _sceneManager.CurrentSceneAddress;
            string key = MinimapExplorationState.SceneKey(city, scene);
            _exploration.Enter(key);
            int count = _currentTilemap.GetLayerCount();
            _miniMapTextures = new ITexture2D[count];
            _location = UI.SceneDisplayName.Get(city, scene);
            _layerExploration = new (MinimapLayerExploration, bool)[count];
            for (int i = 0; i < count; i++)
            {
                NavLayer layer = _currentTilemap.GetLayer(i);
                var (mask, revealAll) = _exploration.GetMapLayer(i, layer.Width, layer.Height, sceneType);
                int rank = LayerRank(i);
                _layerExploration[i] = (mask, !revealAll);
                // Indoor scenes retain exploration for saves, but never display a minimap.
                if (sceneType == SceneType.InDoor)
                    continue;
                _miniMapTextures[i] = _miniMapTextureCreator.CreateMinimapTexture(layer,
                    revealAll ? null : mask, rank);
            }
            // HUD, panorama and exploration use the same floor order, even in inverted Shu Mountain maps.
            for (int i = 0; i < count && sceneType != SceneType.InDoor; i++)
            {
                _hud.AddLayer((Texture)_miniMapTextures[LayerRank(i)].NativeObject, _location);
            }
        }

        private void DisposeCurrentMap(bool preserveObjectOwnership = false)
        {
            _hud.ClearMap();
            _hasPlayerMapPosition = false;
            if (_miniMapTextures != null)
            {
                foreach (ITexture2D texture in _miniMapTextures)
                    texture?.Destroy();
            }
            _miniMapTextures = null;
            _layerExploration = null;
            _currentTilemap = null;
            if (!preserveObjectOwnership)
            {
                _objectMapScene = null;
#if PAL3
                _navigationMap = null;
#elif PAL3A
                _miniMapTextureCreator.ObjectMap?.Dispose();
                _miniMapTextureCreator.ObjectMap = null;
#endif
            }
            RefreshVisibility();
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            if (_currentTilemap != null)
                _exploration.Leave();
            DisposeCurrentMap();
        }

        private void CancelPendingShortcut()
        {
            // The shortcut stays enabled across input maps. A pending press belongs
            // to the screen where it began, even when leaving the debug console.
            if (_toggleAction.phase == InputActionPhase.Started)
                _toggleAction.Reset();
        }

        public void Execute(GameStateChangedNotification command)
        {
            CancelPendingShortcut();
            _currentGameState = command.NewState;
            RefreshVisibility();
        }
    }
}
