// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Minimap
{
    using System;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Engine.Services;
    using GamePlay;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.Utilities;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using Data;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;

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
        private readonly CanvasGroup _miniMapCanvasGroup;
        private readonly Image _miniMapImage;
        private readonly MinimapTextureCreator _miniMapTextureCreator;
        private readonly CanvasGroup _toggleGroup;
        private readonly InputAction _toggleAction;
        private readonly NativeMinimapView _view;
        private Vector3 _playerMapPosition;
        private bool _hasPlayerMapPosition;
        private ITexture2D[] _miniMapTextures;
        private ISprite[] _miniMapSprites;
        private Image[] _layerImages;
        private MinimapLayerExploration[] _layerExploration;
        private bool _trackExploration;
        private MinimapExplorationState _exploration = new();
        private Tilemap _currentTilemap;
        private GameScene _objectMapScene;
#if PAL3
        private Pal3SceneNavigationMap _navigationMap;
#endif
        private GameState _currentGameState = GameState.UI;

        public MinimapManager(GameResourceProvider resources, ITransform cameraTransform, SceneManager sceneManager,
            CanvasGroup miniMapCanvasGroup, Image miniMapImage, MinimapTextureCreator minimapTextureCreator)
        {
            _resources = Requires.IsNotNull(resources, nameof(resources));
            _cameraTransform = Requires.IsNotNull(cameraTransform, nameof(cameraTransform));
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _miniMapCanvasGroup = Requires.IsNotNull(miniMapCanvasGroup, nameof(miniMapCanvasGroup));
            _miniMapImage = Requires.IsNotNull(miniMapImage, nameof(miniMapImage));
            _miniMapTextureCreator = Requires.IsNotNull(minimapTextureCreator, nameof(minimapTextureCreator));
            _toggleGroup = _miniMapCanvasGroup;
            _view = new NativeMinimapView(resources, miniMapCanvasGroup, miniMapImage, ToggleExpanded);
            _toggleAction = new InputAction("Toggle minimap", InputActionType.Button);
            _toggleAction.AddBinding("<Keyboard>/n");
            _toggleAction.AddBinding("<Gamepad>/rightStickPress");
            _toggleAction.performed += OnToggle;
            _toggleAction.Enable();
            RefreshVisibility();
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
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
            if (_currentGameState == GameState.Gameplay && _currentTilemap != null && actor != null)
            {
                var movement = actor.GetComponent<ActorMovementController>();
                int layer = movement.GetCurrentLayerIndex();
                if (layer >= 0 && layer < _currentTilemap.GetLayerCount())
                {
                    _playerMapPosition = actor.Transform.Position;
                    _hasPlayerMapPosition = true;
                    RevealLayers(_playerMapPosition);
                }
            }
            _view.Update(deltaTime, IsAvailable(), _cameraTransform.EulerAngles.y, actor?.Transform.EulerAngles.y ?? 0f);
            LayoutLayers();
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

        private bool CanAcceptInput() => IsAvailable() &&
            ServiceLocator.GetExisting<GameStateManager>()?.IsDebugging != true;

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
                BuildCurrentMap(_sceneManager.GetCurrentScene());
        }

        private void OnToggle(InputAction.CallbackContext context) => ToggleExpanded();

        internal void ToggleExpanded()
        {
            if (!CanAcceptInput())
            {
                return;
            }

            _view.Toggle();
            RefreshVisibility();
        }

        private void RefreshVisibility()
        {
            _view.Update(0f, IsAvailable(), _cameraTransform.EulerAngles.y, PlayerEntity()?.Transform.EulerAngles.y ?? 0f);
            LayoutLayers();
        }

        public void Execute(PlayerActorTilePositionUpdatedNotification command) => UpdatePosition(command, reveal: true);

        private void UpdatePosition(PlayerActorTilePositionUpdatedNotification command, bool reveal)
        {
            if (_currentTilemap == null || command.LayerIndex < 0 || command.LayerIndex >= _currentTilemap.GetLayerCount())
                return;
            // Layers may have different grid origins. Project the actual leader position
            // onto each layer, retaining the tile fallback for detached notifications.
            var tile = new Vector2Int(command.TileXPosition, command.TileYPosition);
            var actor = PlayerEntity();
            _playerMapPosition = actor != null && _currentTilemap.GetTilePosition(actor.Transform.Position, command.LayerIndex) == tile
                ? actor.Transform.Position
                : _currentTilemap.GetWorldPosition(tile, command.LayerIndex);
            _hasPlayerMapPosition = true;
            if (reveal)
                RevealLayers(_playerMapPosition);
            RefreshVisibility();
        }

        private int LayerRank(int index)
        {
#if PAL3
            var scene = _sceneManager.GetCurrentScene().GetSceneInfo();
            if (scene.Is("q08", "q08") || scene.Is("q08", "q08f") || scene.Is("q08", "q08p"))
                return (index + 1) % 2;
#elif PAL3A
            // PAL3A normal HUD keeps its NAV layer order.
#endif
            return index;
        }

        private void RevealLayers(Vector3 position)
        {
            for (int i = 0; i < _layerImages.Length; i++)
            {
                NavLayer layer = _currentTilemap.GetLayer(i);
                Vector2Int tile = _currentTilemap.GetTilePosition(position, i);
                _miniMapTextureCreator.Reveal(_miniMapTextures[i], layer, _layerExploration[i], tile.x, tile.y, LayerRank(i), _trackExploration);
            }
        }

        private void LayoutLayers()
        {
            if (_layerImages == null)
                return;
            Vector2 viewport = _view.MapViewport.rect.size;
            for (int i = 0; i < _layerImages.Length; i++)
            {
                Image image = _layerImages[i];
                image.enabled = _view.DrawMap && _hasPlayerMapPosition;
                if (!image.enabled)
                    continue;
                NavLayer layer = _currentTilemap.GetLayer(i);
                Vector2Int tile = _currentTilemap.GetTilePosition(_playerMapPosition, i);
                Vector2 half;
#if PAL3
                NavLayer reference = _currentTilemap.GetLayer(LayerRank(0) == 1 && _layerImages.Length > 1 ? 1 : 0);
                half = new Vector2(.2f / (layer.Width / (float)reference.Width),
                    .2f / (layer.Height / (float)layer.Width) / (layer.Height / (float)reference.Height));
#elif PAL3A
                half = new Vector2(viewport.x / (3f * layer.Width), viewport.y / (3f * layer.Height));
#endif
                Vector2 size = new(viewport.x / (half.x * 2f), viewport.y / (half.y * 2f));
                image.color = new Color(1, 1, 1, i == 0 ? 1f : 200f / 255f);
                image.rectTransform.localScale = Vector3.one;
                image.rectTransform.localRotation = Quaternion.identity;
                image.rectTransform.sizeDelta = size;
                image.rectTransform.anchoredPosition = new Vector2(
                    (.5f - tile.x / (float)layer.Width) * size.x,
                    (tile.y / (float)layer.Height - .5f) * size.y);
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
            _currentTilemap = current.GetTilemap();
            EnsureSceneObjectOwnership(current);
            RefreshObjectOwnership();
            (string city, string scene) = _sceneManager.CurrentSceneAddress;
            string key = MinimapExplorationState.SceneKey(city, scene);
            _exploration.Enter(key);
            bool revealAll = sceneType == SceneType.OutDoor || _exploration.VisitedScenes.Contains(key);
#if PAL3
            _trackExploration = !revealAll;
#elif PAL3A
            // PAL3A still updates the player's field of view in a previously built maze.
            _trackExploration = !revealAll || sceneType == SceneType.Maze;
#endif
            int count = _currentTilemap.GetLayerCount();
            _miniMapTextures = new ITexture2D[count];
            _miniMapSprites = new ISprite[count];
            _layerImages = new Image[count];
            _layerExploration = new MinimapLayerExploration[count];
            for (int i = 0; i < count; i++)
            {
                NavLayer layer = _currentTilemap.GetLayer(i);
                _layerExploration[i] = _exploration.GetLayer(i, layer.Width, layer.Height, revealAll);
                // Native Build paints the texture before Read restores the saved mask.
                // On PAL3A an unknown upper pixel is repainted with the fog background.
                int rank = LayerRank(i);
#if PAL3
                bool prepainted = revealAll;
#elif PAL3A
                // Unknown base pixels retain their previous color. Painting the entire
                // floor here permanently hides partial exploration restored from a save.
                bool prepainted = revealAll && rank == 0 && sceneType != SceneType.Maze;
#endif
                _miniMapTextures[i] = _miniMapTextureCreator.CreateMinimapTexture(layer,
                    prepainted ? null : _layerExploration[i], rank);
                // Minimap exploration mutates alpha in place via Texture2D.Apply.
                // Tight sprite meshes freeze alpha padding to the initially revealed pixels,
                // clipping newly explored terrain outside the initial sprite bounds.
                _miniMapSprites[i] = new UnitySprite(Sprite.Create(
                    (Texture2D)_miniMapTextures[i].NativeObject,
                    new Rect(0f, 0f, MinimapTextureCreator.NativeSize, MinimapTextureCreator.NativeSize),
                    new Vector2(.5f, .5f),
                    100f,
                    0,
                    SpriteMeshType.FullRect));
                Image image = _miniMapImage;
                if (i > 0)
                {
                    var child = new GameObject("Minimap layer " + i, typeof(RectTransform), typeof(Image));
                    child.transform.SetParent(_view.MapViewport, false);
                    image = child.GetComponent<Image>();

                }
                image.transform.SetSiblingIndex(i);
                image.rectTransform.anchorMin = image.rectTransform.anchorMax = Vector2.one * .5f;
                image.rectTransform.pivot = Vector2.one * .5f;
                image.raycastTarget = false;
                image.preserveAspect = false;
                image.sprite = _miniMapSprites[i].NativeObject as Sprite;
                _layerImages[i] = image;
            }
            int player = ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId();
            var actor = _sceneManager.GetCurrentScene().GetActorGameEntity(player);
            var movement = actor?.GetComponent<ActorMovementController>();
            if (movement != null)
            {
                Vector2Int tile = movement.GetTilePosition();
                UpdatePosition(new PlayerActorTilePositionUpdatedNotification(tile.x, tile.y,
                    movement.GetCurrentLayerIndex(), false), reveal: true);
            }
            RefreshVisibility();
        }

        private void DisposeCurrentMap(bool preserveObjectOwnership = false)
        {
            if (_layerImages != null)
            {
                foreach (Image image in _layerImages)
                {
                    if (image != null && image != _miniMapImage)
                        UnityEngine.Object.Destroy(image.gameObject);
                }
            }
            _layerImages = null;
            _miniMapImage.sprite = null;
            _miniMapImage.enabled = false;
            _hasPlayerMapPosition = false;
            if (_miniMapSprites != null)
            {
                foreach (ISprite sprite in _miniMapSprites)
                    sprite?.Destroy();
            }
            if (_miniMapTextures != null)
            {
                foreach (ITexture2D texture in _miniMapTextures)
                    texture?.Destroy();
            }
            _miniMapSprites = null;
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

        public void Execute(GameStateChangedNotification command)
        {
            _currentGameState = command.NewState;
            RefreshVisibility();
        }
    }
}
