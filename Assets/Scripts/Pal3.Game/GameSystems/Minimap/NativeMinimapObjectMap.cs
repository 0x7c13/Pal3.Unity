// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.Minimap
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.InteropServices;
    using Core.Contract.Constants;
    using Core.DataReader;
    using Core.DataReader.Cvd;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using Data;
    using Engine.Extensions;
    using Engine.Services;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;

    /// <summary>
    /// The PAL3A scene's native ownership grid. Coordinates and OBB sizes
    /// stay in GameBox units; this does not use rendered or collider bounds.
    /// </summary>
    public sealed class NativeMinimapObjectMap : IDisposable
    {
        private const float TileSize = 12f;
        private const int EmptyOwner = -1;
        private readonly ScnSceneInfo _scene;
        private readonly ScenePatch _patch;
        private readonly NavLayer[] _layers;
        private readonly ScnObjectInfo[] _authored;
        private readonly Func<int, ObjectSnapshot> _capture;
        private readonly Func<int, bool> _completeMapCreation;
        private readonly Func<ScnObjectInfo, string, NativeObb?> _bounds;
        private readonly Func<ScnObjectInfo, string, NativeObb?> _subBounds;
        private readonly int[][] _owners;
        private readonly Dictionary<int, byte>[] _distanceOverrides;
        private readonly ObjectSnapshot[] _snapshots;
        private readonly Footprint[] _footprints;
        private readonly ObjectSnapshot[] _createdSnapshots;
        private readonly PlacementMode[] _placementModes;
        private readonly int[] _poseUpdateDepth;
        private OwnershipCheckpoint _checkpoint;
        private int _mutationWriter = -1;
        private readonly bool _createFromAuthored;
        private readonly Func<int, bool> _authoredRestore;
        private readonly GameBoxRect[] _storedNativeRects;

        private enum PlacementMode
        {
            Initial,
            CommonSuppressed,
            CommonOwned,
        }

        private readonly Func<int, int, int, NavTile?> _tile;
        private readonly HashSet<int> _unsupportedObjects = new();
        private bool _initialized;
        private SceneObject[] _observedObjects;
        private Action[] _changeHandlers;
        private ulong[] _pendingChanges;
        private bool _hasPendingChanges;
        private bool _disposed;
        private GameScene _trackedScene;
        private HashSet<NativeThreePhaseProcessState> _observedPolicies;

        public IReadOnlyCollection<int> UnsupportedObjectIds => _unsupportedObjects;

        public NativeMinimapObjectMap(GameScene scene, GameResourceProvider resources,
            Func<SceneObject, int> interactionCount = null,
            Func<SceneObject, bool?> nonBlocking = null)
        {
            _createFromAuthored = true;
            _scene = scene.GetSceneInfo();
            _patch = ScenePatch.For(_scene);
            _authored = scene.GetAuthoredNativeObjects();
            _authoredRestore = index => scene.GetNativeAllocation(index).UsesNativeScriptMovementRestore;
            _completeMapCreation = index => scene.GetNativeAllocation(index).CompleteNativeChestMapCreation();
            Tilemap tilemap = scene.GetTilemap();
            _tile = (layer, x, y) => scene.GetTilemap().TryGetTile(new Vector2Int(x, y), layer, out NavTile tile) ? tile : null;
            _layers = new NavLayer[tilemap.GetLayerCount()];
            for (int i = 0; i < _layers.Length; i++)
                _layers[i] = tilemap.GetLayer(i);

            var models = new ModelBounds(resources, ServiceLocator.Instance.Get<ICpkFileSystem>(), _scene);
            _bounds = models.GetLive;
            _subBounds = models.GetSubObjectLive;
            _capture = index => Capture(scene.GetNativeAllocation(index), _authored[index],
                interactionCount, nonBlocking);
            _owners = CreateOwners(_layers);
            _distanceOverrides = CreateDistanceOverrides(_layers.Length);
            _snapshots = new ObjectSnapshot[_authored.Length];
            _footprints = new Footprint[_authored.Length];
            _createdSnapshots = new ObjectSnapshot[_authored.Length];
            _placementModes = new PlacementMode[_authored.Length];
            _poseUpdateDepth = new int[_authored.Length];
            _storedNativeRects = new GameBoxRect[_authored.Length];
            Refresh();
            // Only built-in state sources have observable invalidation. External
            // delegates retain full polling so closure changes stay visible.
            if ((interactionCount == null || interactionCount == (Func<SceneObject, int>)ResolveRuntimeInteractionCount) &&
                (nonBlocking == null || nonBlocking == (Func<SceneObject, bool?>)ResolveRuntimeNonBlocking))
            {
                var objects = new SceneObject[_authored.Length];
                for (int i = 0; i < objects.Length; i++)
                    objects[i] = scene.GetNativeAllocation(i);
                TrackChanges(objects, scene);
            }
        }

        internal NativeMinimapObjectMap(ScnSceneInfo scene, NavLayer[] layers, ScnObjectInfo[] authored,
            Func<int, ObjectSnapshot> capture, Func<ScnObjectInfo, NativeObb?> bounds,
            Func<ScnObjectInfo, NativeObb?> subBounds = null, bool createFromAuthored = false,
            Func<int, bool> completeMapCreation = null)
        {
            _createFromAuthored = createFromAuthored;
            _authoredRestore = _ => true;
            _completeMapCreation = completeMapCreation;
            _scene = scene;
            _patch = ScenePatch.For(_scene);
            _layers = layers;
            _tile = (layer, x, y) => Inside(layer, x, y) ? _layers[layer].Tiles[x + y * _layers[layer].Width] : null;
            _authored = authored;
            _capture = capture;
            _bounds = (info, _) => bounds(info);
            _subBounds = subBounds == null ? null : (info, _) => subBounds(info);
            _owners = CreateOwners(layers);
            _distanceOverrides = CreateDistanceOverrides(layers.Length);
            _snapshots = new ObjectSnapshot[authored.Length];
            _footprints = new Footprint[authored.Length];
            _createdSnapshots = new ObjectSnapshot[authored.Length];
            _placementModes = new PlacementMode[authored.Length];
            _poseUpdateDepth = new int[authored.Length];
            _storedNativeRects = new GameBoxRect[authored.Length];
            Refresh();
        }

        internal static NativeMinimapObjectMap FromAuthoredScene(ScnFile file, NavFile nav,
            ICpkFileSystem files, int codepage, Func<int, ObjectSnapshot> capture = null)
        {
            var models = new ModelBounds(files, file.SceneInfo, codepage);
            return new NativeMinimapObjectMap(file.SceneInfo, nav.Layers, file.ObjectInfos, capture ?? (index =>
            {
                ScnObjectInfo info = file.ObjectInfos[index];
                return new ObjectSnapshot(info, info.InitActive != 0, ToVector(info.GameBoxPosition), NativeRotation(info));
            }), models.Get, models.GetSubObject);
        }

        /// <summary>
        /// Refresh before sampling a texture. Active flags and counters change
        /// colors; movement clears the old native footprint and writes the new one.
        /// Inactive owners deliberately remain in the grid.
        /// </summary>
        public bool Refresh()
        {
            if (_disposed)
                return false;
            if (_pendingChanges != null)
                Array.Clear(_pendingChanges, 0, _pendingChanges.Length);
            _hasPendingChanges = false;
            bool changed = !_initialized;
            for (int i = 0; i < _snapshots.Length; i++)
                changed |= RefreshAllocation(i);
            _initialized = true;
            return changed;
        }

        // Queries synchronize actual changes, including multiple changes in one
        // frame. An unchanged scene requires no captures or native Transform reads.
        internal bool SyncPendingChanges()
        {
            if (_disposed)
                return false;
            if (_observedObjects == null)
                return Refresh();
            if (!_hasPendingChanges)
                return false;
            _hasPendingChanges = false;
            bool changed = false;
            for (int word = 0; word < _pendingChanges.Length; word++)
            {
                ulong pending = _pendingChanges[word];
                _pendingChanges[word] = 0;
                // Ascending allocation order preserves the full observer's
                // last-writer behavior, independently of notification order.
                for (int bit = 0; pending != 0; bit++, pending >>= 1)
                    if ((pending & 1) != 0)
                        changed |= RefreshAllocation((word << 6) + bit);
            }
            return changed;
        }

        internal long PaintVersion
        {
            get; private set;
        }

        // Keep a sparse superset of cells ever painted by a native moving
        // surface. Recheck the current owner when taking a worker snapshot:
        // mechanisms can overlap, move, or restore a prior ownership grid.
        private static bool IsSurfaceType(ScnObjectInfo info) =>
            info.Type is Core.Contract.Enums.SceneObjectType.RoadElevatorOrBlocker or
                Core.Contract.Enums.SceneObjectType.ThreePhaseBridge or Core.Contract.Enums.SceneObjectType.ThreePhaseSwitch;

        private readonly HashSet<(int Layer, int Index)> _surfaceCells = new();
        private long _surfaceVersion;

        internal long SurfaceVersion
        {
            get
            {
                if (_hasPendingChanges)
                    SyncPendingChanges();
                return _surfaceVersion;
            }
        }

        private readonly List<int> _doors = new();
        private readonly Dictionary<int, (long Version, HashSet<Vector2Int> Cells)> _closedDoorTiles = new();

        internal HashSet<Vector2Int> GetClosedDoorTiles(int layer)
        {
            if (_doors.Count == 0)
                return null;
            if (_hasPendingChanges)
                SyncPendingChanges();
            if (_closedDoorTiles.TryGetValue(layer, out var cached) && cached.Version == PaintVersion)
                return cached.Cells;

            // Scene::CanGoTile checks the current owner. POL gates toggle
            // active and CVD gates toggle cango without repainting the grid.
            var cells = cached.Cells ?? new HashSet<Vector2Int>();
            cells.Clear();
            foreach (int index in _doors)
            {
                var footprint = _footprints[index];
                if (footprint.Layer != layer || EvaluateMovementPassability(true, _snapshots[index]))
                    continue;

                int width = _layers[layer].Width;
                foreach (int tile in footprint.Tiles)
                    if (_owners[layer][tile] == index)
                        cells.Add(new Vector2Int(tile % width, tile / width));
            }
            _closedDoorTiles[layer] = (PaintVersion, cells);
            return cells;
        }

        internal Dictionary<Vector2Int, float> CaptureSurfaceHeights(int layer, NavLayer nav)
        {
            if (_hasPendingChanges)
                SyncPendingChanges();
            Dictionary<Vector2Int, float> heights = null;
            foreach (var cell in _surfaceCells)
            {
                if (cell.Layer != layer)
                    continue;
                var point = new Vector2Int(cell.Index % nav.Width, cell.Index / nav.Width);
                var tile = nav.Tiles[cell.Index];
                if (GetSurfacePassability(layer, point.x, point.y, tile.DistanceToNearestObstacle) is not bool open)
                    continue;
                heights ??= new Dictionary<Vector2Int, float>();
                heights[point] = open ? GetMovementHeight(layer, point, tile) : float.NaN;
            }
            return heights;
        }

        private void StoreSnapshot(int index, ObjectSnapshot next)
        {
            // Color and climbable markers can change without a new footprint.
            ObjectSnapshot previous = _snapshots[index];
            if (previous.Active != next.Active || previous.Info.Type != next.Info.Type ||
                previous.Info.LayerIndex != next.Info.LayerIndex || previous.NonBlocking != next.NonBlocking ||
                previous.InteractionCount != next.InteractionCount || previous.HasClimbAction != next.HasClimbAction ||
                (next.Info.Type == Core.Contract.Enums.SceneObjectType.Climbable && !previous.Position.Equals(next.Position)))
                PaintVersion++;
            if (IsSurfaceType(next.Info) && (previous.Active != next.Active ||
                previous.NonBlocking != next.NonBlocking || previous.InteractionCount != next.InteractionCount ||
                previous.Position.y != next.Position.y))
                _surfaceVersion++;
            _snapshots[index] = next;
        }

        private bool RefreshAllocation(int i)
        {
            _mutationWriter = i;
            ObjectSnapshot next = _capture(i);
            ObjectSnapshot previous = _snapshots[i];
            bool geometryChanged = !_initialized || !SameGeometry(previous, next);
            bool changed = geometryChanged || previous.Active != next.Active ||
                       previous.InteractionCount != next.InteractionCount ||
                       previous.NonBlocking != next.NonBlocking;
            StoreSnapshot(i, next);
            if (!_initialized)
            {
                ObjectSnapshot created = _createFromAuthored && _authoredRestore(i) ? CreateSnapshot(i) : next;
                _createdSnapshots[i] = created;
                if (created.Info.Type == Core.Contract.Enums.SceneObjectType.Door && Parameter(created.Info, 1) != 0)
                    _doors.Add(i);
                Footprint initial = BuildFootprint(created);
                _footprints[i] = initial;
                WriteFootprint(initial, i, clear: false, created.Info);
                if (created.Info.LayerIndex < _layers.Length && _completeMapCreation?.Invoke(i) == true)
                {
                    // A DLL5D2E..5D3D does Fill(false) before the live-byte
                    // assignment. Re-sample that completed create state;
                    // later Archive.OnLoad is free to restore any raw byte.
                    ObjectSnapshot initialized = _capture(i);
                    StoreSnapshot(i, initialized);
                    ScnObjectInfo createdInfo = created.Info;
                    createdInfo.IsNonBlocking = initialized.Info.IsNonBlocking;
                    _createdSnapshots[i] = new ObjectSnapshot(createdInfo, created.Active, created.Position,
                        created.Rotation, created.InteractionCount, initialized.NonBlocking, created.ModelPath,
                        created.NativeType17);
                }
                _storedNativeRects[i] = initial.NativeRect is { } initialRect && (int)created.Info.Type == 54
                    ? ClipNativeStoredRect(initialRect, created.Info.LayerIndex)
                    : initial.NativeRect ?? created.Info.TileMapTriggerRect;
                return changed;
            }
            if (!geometryChanged || (next.NativeType17 && (int)next.Info.GetParameterValue(2) is 1 or 2) || _placementModes[i] == PlacementMode.CommonSuppressed || _poseUpdateDepth[i] > 0)
                return changed;
            if (_placementModes[i] == PlacementMode.CommonOwned)
            {
                ApplyCommonFill(i, previous, clear: true);
                ApplyCommonFill(i, next, clear: false);
            }
            else
            {
                WriteFootprint(_footprints[i], i, clear: true, previous.Info);
                Footprint footprint = BuildFootprint(next);
                _footprints[i] = footprint;
                WriteFootprint(footprint, i, clear: false, next.Info);
                _storedNativeRects[i] = footprint.NativeRect ?? _storedNativeRects[i];
            }
            return changed;
        }

        internal void TrackChanges(SceneObject[] objects, GameScene scene = null)
        {
            if (_observedObjects != null || _disposed || objects.Length != _snapshots.Length)
                throw new InvalidOperationException("Invalid native ownership observer binding.");
            _observedObjects = new SceneObject[objects.Length];
            _changeHandlers = new Action[objects.Length];
            _pendingChanges = new ulong[(objects.Length + 63) >> 6];
            for (int i = 0; i < objects.Length; i++)
                BindObservedAllocation(i, objects[i]);
            _trackedScene = scene;
            if (scene != null)
                scene.NativeAllocationReplaced += ReplaceObservedAllocation;
        }

        private void ReplaceObservedAllocation(int index, SceneObject sceneObject)
        {
            if ((uint)index >= (uint)_observedObjects.Length)
                return;
            BindObservedAllocation(index, sceneObject);
            MarkChanged(index);
        }

        private void BindObservedAllocation(int index, SceneObject sceneObject)
        {
            if ((uint)index >= (uint)_observedObjects.Length)
                return;
            if (_observedObjects[index] != null)
                _observedObjects[index].NativeMapChanged -= _changeHandlers[index];
            _observedObjects[index] = sceneObject;
            _changeHandlers[index] ??= () => MarkChanged(index);
            if (sceneObject != null)
                sceneObject.NativeMapChanged += _changeHandlers[index];
            ObservePolicy(index);
        }

        private void ObservePolicy(int index)
        {
            if (_observedObjects[index] is NativeThreePhaseObject { NativeProcess: { } process } &&
                (_observedPolicies ??= new HashSet<NativeThreePhaseProcessState>()).Add(process))
                process.PolicyChanged += OnPolicyChanged;
        }

        private void OnPolicyChanged()
        {
            _surfaceVersion++;
            for (int i = 0; i < _observedObjects.Length; i++)
                if (_observedObjects[i] is NativeThreePhaseObject)
                    MarkChanged(i);
        }

        private void MarkChanged(int index)
        {
            ObservePolicy(index);
            _pendingChanges[index >> 6] |= 1UL << (index & 63);
            _hasPendingChanges = true;
        }

        internal void AssertSynchronized()
        {
            SyncPendingChanges();
            for (int i = 0; i < _snapshots.Length; i++)
            {
                ObjectSnapshot actual = _capture(i);
                ObjectSnapshot observed = _snapshots[i];
                if (!SameGeometry(observed, actual) || observed.Active != actual.Active ||
                    observed.NonBlocking != actual.NonBlocking || observed.InteractionCount != actual.InteractionCount ||
                    observed.NativeType17 != actual.NativeType17 || observed.Info.Type != actual.Info.Type ||
                    observed.Info.Times != actual.Info.Times || observed.Info.IsNonBlocking != actual.Info.IsNonBlocking)
                    throw new InvalidOperationException($"Native ownership observer missed allocation {i}, object {actual.Info.Id}.");
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_trackedScene != null)
            {
                _trackedScene.NativeAllocationReplaced -= ReplaceObservedAllocation;
                if (_trackedScene.GetTilemap() is { } tiles && ReferenceEquals(tiles.GroundOwners, this))
                    tiles.GroundOwners = null;
            }
            if (_observedObjects != null)
                for (int i = 0; i < _observedObjects.Length; i++)
                    if (_observedObjects[i] != null)
                        _observedObjects[i].NativeMapChanged -= _changeHandlers[i];
            if (_observedPolicies != null)
            {
                foreach (NativeThreePhaseProcessState process in _observedPolicies)
                    process.PolicyChanged -= OnPolicyChanged;
                _observedPolicies.Clear();
            }
            _trackedScene = null;
        }

        /// <summary>Matches the ordinary UpdateRect cyan override after NAV shading.</summary>
        public bool IsCyan(int layer, int x, int y, byte distance)
        {
            if (_scene.SceneType != Core.Contract.Enums.SceneType.Maze || layer != 0 || !Inside(layer, x, y))
                return false;
            int owner = _owners[layer][x + y * _layers[layer].Width];
            if (owner == EmptyOwner)
                return false;
            ObjectSnapshot state = _snapshots[owner];
            if (!state.Active || state.Info.LayerIndex != layer)
                return false;
            switch ((int)state.Info.Type)
            {
                case 5:
                case 14:
                case 32:
                case 38:
                case 52:
                case 54:
                case 56:
                case 59:
                    return true;
                case 22:
                    return _patch.ShowLiftSurface(distance, state.NonBlocking);
                case 49:
                    return _patch.ShowRoadSurface(state.InteractionCount);
                default:
                    return false;
            }
        }

        // Obj_CanRoleGoTile uses the allocation owner, not FloorType or SCN ID
        // arithmetic. Translate the allowed object ID through the captured owner.
        internal bool CanGoTile(int layer, int x, int y, int allowedSceneObjectId, byte? currentDistance = null)
        {
            if (!Inside(layer, x, y))
                return false;
            int tile = x + y * _layers[layer].Width;
            bool staticPassable = GetDistance(layer, x, y, currentDistance ?? _layers[layer].Tiles[tile].DistanceToNearestObstacle) > 1;
            int owner = _owners[layer][tile];
            if (owner == EmptyOwner || _authored[owner].Id == allowedSceneObjectId)
                return staticPassable;
            ObjectSnapshot state = _snapshots[owner];
            return (int)state.Info.Type is 5 or 22
                ? staticPassable || state.NonBlocking
                : staticPassable && state.NonBlocking;
        }

        // Common_MovePlayer uses ordinary Scene.CanGoTile: inactive owners
        // do not participate, and there is no exception for the current object.
        internal bool CanGoMovementTile(int layer, int x, int y, byte currentDistance)
        {
            if (!Inside(layer, x, y))
                return false;
            bool staticPassable = GetDistance(layer, x, y, currentDistance) > 1;
            int owner = _owners[layer][x + y * _layers[layer].Width];
            if (owner == EmptyOwner || !_snapshots[owner].Active)
                return staticPassable;
            // Reserve the landing as soon as a drop starts moving. The
            // native cango flag only flips at the end of its descent.
            if (_snapshots[owner].InteractionCount > 0 &&
                _observedObjects?[owner] is RoadElevatorOrBlockerObject { IsPanguDrop: true, HasNativeRoadActions: true })
                return false;
            return EvaluateMovementPassability(staticPassable, _snapshots[owner]);
        }

        // A route must not use the static floor beneath a closed mechanism.
        // Read the live owner instead of retaining its state between searches.
        internal bool? GetSurfacePassability(int layer, int x, int y, byte distance, bool requireOwner = false)
        {
            if (_hasPendingChanges)
                SyncPendingChanges();
            int owner = GetOwner(layer, x, y);
            if (owner == EmptyOwner || !_snapshots[owner].Active)
            {
                // UpdateRect54 clears the stored rectangle on layer zero
                // even when the moving deck no longer owns those cells.
                // A cleared floor vetoes NAV, but cannot supply a rider height.
                if (!requireOwner && layer == 0 && _observedPolicies != null && GetDistance(layer, x, y, byte.MaxValue) == 0)
                {
                    foreach (var process in _observedPolicies)
                        if (!process.IsLegacySession)
                            return false;
                }
                return null;
            }
            if (_observedObjects?[owner] is not (RoadElevatorOrBlockerObject { HasNativeRoadState: true } or
                    NativeThreePhaseObject { IsNativeThreePhase: true }))
                return null;
            return CanGoMovementTile(layer, x, y, distance);
        }

        internal static bool EvaluateMovementPassability(bool staticPassable, ObjectSnapshot state)
        {
            if (!state.Active)
                return staticPassable;
            int type = (int)state.Info.Type;
            if (type == 14 && Parameter(state.Info, 1) == 0)
                return staticPassable;
            bool usesOr = type is 5 or 7 or 19 or 22 or 34 or 37 or 38 or 40 or 54 ||
                type == 11 && Parameter(state.Info, 0) == 1;
            return usesOr ? staticPassable || state.NonBlocking : staticPassable && state.NonBlocking;
        }

        internal bool TryGetInvestigationRayHit(int sceneObjectId, Ray unityRay, out Vector3 centerUnity)
        {
            centerUnity = default;
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            return index >= 0 && TryGetInvestigationRayHitAt(index, unityRay, out centerUnity);
        }

        internal SceneObject GetInvestigationObject(GameScene scene, int index) =>
            _observedObjects?[index] ?? scene.GetSceneObject(_authored[index].Id);

        internal ReadOnlySpan<ScnObjectInfo> InvestigationObjects => _authored;

        internal bool TryGetInvestigationRayHitAt(int index, Ray unityRay, out Vector3 centerUnity)
        {
            centerUnity = default;
            ObjectSnapshot state = _snapshots[index];
            // M05/2 has zero uses on both the working ladder and the decorative models.
            bool canClimb = state.Info.Type == Core.Contract.Enums.SceneObjectType.Climbable &&
                ClimbableObject.HasClimbAction(state.Info);
            if (!state.Active || (state.Info.Times == 0 && !canClimb) || _bounds(state.Info, state.ModelPath) is not { } raw)
                return false;
            var nativeRay = new Ray(ToVector(unityRay.origin.ToGameBoxPosition()),
                ToVector(unityRay.direction.ToGameBoxPosition(1f)));
            bool hit = (int)state.Info.Type == 20
                ? GamePlay.NativeRayIntersection.HitAabb(nativeRay, ToVector(state.Info.GameBoxBoundsMin), ToVector(state.Info.GameBoxBoundsMax))
                : GamePlay.NativeRayIntersection.HitObb(nativeRay, raw.Size,
                    Matrix4x4.Translate(state.Position) * state.Rotation * raw.Transform);
            if (!hit)
                return false;
            centerUnity = new GameBoxVector3(state.Position.x, state.Position.y, state.Position.z).ToUnityPosition();
            return true;
        }

        // Scene.GetTileHeight returns native ground height; the role's two-GB
        // render offset belongs to the caller, not the scene ownership map.
        internal float GetGroundHeight(int layer, Vector3 unityPosition)
        {
            Vector2Int point = WorldToTile(ToVector(unityPosition.ToGameBoxPosition()), _layers[layer]);
            if (!Inside(layer, point.x, point.y) || _tile(layer, point.x, point.y) is not { } tile)
                return float.NaN;
            return GetGroundHeight(layer, point, tile);
        }

        internal float GetMovementHeight(int layer, Vector2Int point, NavTile tile) =>
            GetGroundHeight(layer, point, tile) + 2f / 20f;

        private float GetGroundHeight(int layer, Vector2Int point, NavTile tile)
        {
            int owner = _owners[layer][point.x + point.y * _layers[layer].Width];
            float height = tile.GameBoxYPosition;
            if (owner == EmptyOwner || !_snapshots[owner].Active)
                return height.ToUnityYPosition();
            ObjectSnapshot state = _snapshots[owner];
            bool hasFloor = GetDistance(layer, point.x, point.y, tile.DistanceToNearestObstacle) >= 2;
            switch ((int)state.Info.Type)
            {
                case 5:
                    height = hasFloor ? height : state.Position.y;
                    break;
                case 7:
                case 19:
                case 33:
                case 38:
                case 40:
                case 56:
                case 59:
                    height = state.Position.y;
                    break;
                case 22:
                case 34:
                case 37:
                    height = hasFloor ? Math.Max(height, state.Position.y) : state.Position.y;
                    break;
                case 29:
                    height = state.Position.y + 24;
                    break;
                case 11:
                    if (Parameter(state.Info, 0) != 1)
                        return 0;
                    if (_bounds(state.Info, state.ModelPath) is not { } box)
                        return float.NaN;
                    height = state.Position.y + box.Size.y;
                    // Both native versions shadow tile Y with the top height.
                    // Preserve a valid wrong-row read, but never read outside NAV.
                    int wrongRow = (int)height;
                    if (!Inside(layer, point.x, wrongRow) || _tile(layer, point.x, wrongRow) is not { } wrongTile)
                        return float.NaN;
                    if (GetDistance(layer, point.x, wrongRow, wrongTile.DistanceToNearestObstacle) >= 2)
                        height = Math.Max(height, wrongTile.GameBoxYPosition);
                    break;
                case 49:
                    if (_observedObjects?[owner] is RoadElevatorOrBlockerObject { IsPanguDrop: true })
                        break;
                    if (!state.NonBlocking)
                        return 0;
                    height = state.InteractionCount > 0 && (state.InteractionCount & 1) != 0
                        ? state.Info.GameBoxPosition.Y : hasFloor ? height : 0;
                    break;
                case 54:
                    foreach (ObjectSnapshot other in _snapshots)
                    {
                        if ((int)other.Info.Type == 55 && (int)other.Info.GetParameterValue(0) == (byte)state.Info.LinkedObjectGroupId &&
                            (int)other.Info.GetParameterValue(1) == 1)
                        {
                            height += state.Position.y;
                            break;
                        }
                    }
                    break;
                default:
                    height = hasFloor ? height : 0;
                    break;
            }
            return height.ToUnityYPosition();
        }

        /// <summary>Type 54 changes the native layer-zero distance values too.</summary>
        public byte GetDistance(int layer, int x, int y, byte originalDistance)
        {
            return Inside(layer, x, y) &&
                   _distanceOverrides[layer].TryGetValue(x + y * _layers[layer].Width, out byte value)
                ? value : originalDistance;
        }

        /// <summary>
        /// Native top-left texture coordinates. Paint each center's 3 by 3 square
        /// yellow after cyan, clipping to the texture. Do not flip here.
        /// </summary>
        public IEnumerable<Vector2Int> GetClimbableMarkerCenters(int layer,
            MinimapLayerExploration exploration, int textureSize = 256)
        {
            if (_scene.SceneType != Core.Contract.Enums.SceneType.Maze ||
                layer < 0 || layer >= _layers.Length || textureSize <= 0)
                yield break;
            NavLayer nav = _layers[layer];
            foreach (ObjectSnapshot state in _snapshots)
            {
                if (!state.Active || state.Info.Type != Core.Contract.Enums.SceneObjectType.Climbable ||
                    state.Info.LayerIndex != layer || !ClimbableObject.HasClimbAction(state.Info))
                    continue;
                Vector2Int tile = WorldToTile(state.Position, nav);
                if (Inside(layer, tile.x, tile.y) && exploration.IsRevealed(tile.x, tile.y))
                    yield return new Vector2Int(tile.x * textureSize / nav.Width,
                        tile.y * textureSize / nav.Height);
            }
        }

        internal void TransferNativeObjectLayer(int sceneObjectId, int oldLayer, int newLayer, int navProjectionLayer)
        {
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            if (index < 0 || oldLayer < 0 || newLayer < 0 || navProjectionLayer < 0 ||
                oldLayer >= _layers.Length || newLayer >= _layers.Length || navProjectionLayer >= _layers.Length)
                return;
            _mutationWriter = index;
            ObjectSnapshot current = _capture(index);
            ScnObjectInfo projectedInfo = current.Info;
            projectedInfo.LayerIndex = (byte)navProjectionLayer;
            ObjectSnapshot projected = MakeSnapshot(projectedInfo, current, current.Position, current.Rotation);
            var cleared = new Footprint(oldLayer);
            FillModel(cleared, projected);
            WriteFootprint(cleared, index, clear: true, projectedInfo);
            var filled = new Footprint(newLayer);
            FillModel(filled, projected);
            WriteFootprint(filled, index, clear: false, projectedInfo);
            _footprints[index] = filled;
            StoreSnapshot(index, current);
            // An explicit special-state fill must not release a still pending
            // Common9 clear phase; both native state machines can coexist.
            if (_placementModes[index] != PlacementMode.CommonSuppressed)
                _placementModes[index] = PlacementMode.CommonOwned;
        }

        internal void WriteNativeChestFootprint(int sceneObjectId, bool clear, int effectiveMapLayer)
        {
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            if (index < 0 || (int)_authored[index].Type is not (26 or 41) ||
                effectiveMapLayer < 0 || effectiveMapLayer >= _layers.Length)
                return;
            ObjectSnapshot current = _capture(index);
            _mutationWriter = index;
            ApplyCommonFill(index, current, clear, effectiveMapLayer);
            StoreSnapshot(index, current);
            if (!clear && _placementModes[index] != PlacementMode.CommonSuppressed)
                _placementModes[index] = PlacementMode.CommonOwned;
        }

        internal void WriteNativeRoadFootprint(int sceneObjectId, bool clear, int effectiveMapLayer)
        {
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            if (index < 0 || (int)_authored[index].Type != 49 ||
                effectiveMapLayer < 0 || effectiveMapLayer >= _layers.Length)
                return;
            ObjectSnapshot current = _capture(index);
            if ((int)current.Info.Type != 49 || current.Info.LayerIndex >= _layers.Length)
                return;
            _mutationWriter = index;
            // Native49 writes at the callback's current pose. Its observer
            // lease and a parallel Common9 clear phase remain independent.
            ApplyCommonFill(index, current, clear, effectiveMapLayer);
            StoreSnapshot(index, current);
            if (!clear && _placementModes[index] != PlacementMode.CommonSuppressed)
                _placementModes[index] = PlacementMode.CommonOwned;
        }

        internal bool TryGetNativeThreePhaseStoredRect(int sceneObjectId, out GameBoxRect storedRect)
        {
            storedRect = default;
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            if (index < 0 || (int)_authored[index].Type != 54 || _footprints[index]?.NativeRect == null)
                return false;
            storedRect = _storedNativeRects[index];
            return true;
        }

        internal bool PrepareNativeThreePhaseRestore(int sceneObjectId, int effectiveMapLayer)
        {
            if (!TryBuildNativeThreePhaseFootprint(sceneObjectId, effectiveMapLayer,
                    out int index, out ObjectSnapshot current, out Footprint footprint))
                return false;
            _mutationWriter = index;
            GameBoxRect stored = current.Info.TileMapTriggerRect;
            _storedNativeRects[index] = stored;
            if (current.Info.GetParameterValue(5) <= 0f)
            {
                WriteNativeThreePhaseRect(index, effectiveMapLayer, stored, clear: true);
                SetNativeThreePhaseFloor(index, effectiveMapLayer, stored, 0, footprint.NativeRect.Value);
            }
            _footprints[index] = footprint;
            StoreSnapshot(index, current);
            return true;
        }

        internal bool UpdateNativeThreePhaseFootprint(int sceneObjectId, int effectiveMapLayer,
            GameBoxRect previousStoredRect, out GameBoxRect nextStoredRect)
        {
            nextStoredRect = previousStoredRect;
            if (!TryBuildNativeThreePhaseFootprint(sceneObjectId, effectiveMapLayer,
                    out int index, out ObjectSnapshot current, out Footprint footprint))
                return false;
            _mutationWriter = index;
            GameBoxRect projected = footprint.NativeRect.Value;
            bool writesMap = current.Info.GetParameterValue(5) <= 0f;
            // UpdateRect54 first clears the old Info.SCNrect. SetRectFloor
            // writes its distance and reasserts the current m_maprect owner.
            // Every assignment remains journaled, including identical values.
            if (writesMap)
            {
                WriteNativeThreePhaseRect(index, effectiveMapLayer, previousStoredRect, clear: true);
                SetNativeThreePhaseFloor(index, effectiveMapLayer, previousStoredRect, 0, projected);
            }
            nextStoredRect = ClipNativeStoredRect(projected, current.Info.LayerIndex);
            _storedNativeRects[index] = nextStoredRect;
            if (writesMap)
            {
                WriteNativeThreePhaseRect(index, effectiveMapLayer, nextStoredRect, clear: false);
                SetNativeThreePhaseFloor(index, effectiveMapLayer, nextStoredRect, 3, projected);
            }
            _footprints[index] = footprint;
            ScnObjectInfo writtenInfo = current.Info;
            writtenInfo.TileMapTriggerRect = nextStoredRect;
            StoreSnapshot(index, MakeSnapshot(writtenInfo, current, current.Position, current.Rotation));
            // A type54 callback is independent of a still-pending Common9.
            if (_placementModes[index] != PlacementMode.CommonSuppressed)
                _placementModes[index] = PlacementMode.CommonOwned;
            return true;
        }

        private bool TryBuildNativeThreePhaseFootprint(int sceneObjectId, int effectiveMapLayer,
            out int index, out ObjectSnapshot current, out Footprint footprint)
        {
            index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            current = default;
            footprint = null;
            if (index < 0 || (int)_authored[index].Type != 54 ||
                effectiveMapLayer < 0 || effectiveMapLayer >= _layers.Length)
                return false;
            current = _capture(index);
            if ((int)current.Info.Type != 54 || current.Info.LayerIndex >= _layers.Length)
                return false;
            footprint = new Footprint(effectiveMapLayer);
            FillModel(footprint, current);
            return footprint.NativeRect.HasValue;
        }

        private GameBoxRect ClipNativeStoredRect(GameBoxRect rect, int projectionLayer)
        {
            NavLayer nav = _layers[projectionLayer];
            if (rect.Right >= nav.Width)
                rect.Right = nav.Width - 1;
            if (rect.Bottom >= nav.Height)
                rect.Bottom = nav.Height - 1;
            return rect;
        }

        private void WriteNativeThreePhaseRect(int index, int layer, GameBoxRect rect, bool clear)
        {
            var tiles = new HashSet<int>();
            AddRect(tiles, rect, _layers[layer]);
            foreach (int at in tiles)
                SetOwner(layer, at, clear ? EmptyOwner : index);
        }

        private void SetNativeThreePhaseFloor(int index, int ownerLayer, GameBoxRect stored,
            byte distance, GameBoxRect projected)
        {
            var tiles = new HashSet<int>();
            AddRect(tiles, stored, _layers[0]);
            foreach (int at in tiles)
                SetDistance(0, at, distance);
            // Native SetRectFloor ends with WriteRect(current m_maprect, owner),
            // even when called for another stored rect or to write distance zero.
            WriteNativeThreePhaseRect(index, ownerLayer, projected, clear: false);
        }

        internal void BeginNativeObjectPoseUpdate(int sceneObjectId)
        {
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            if (index >= 0)
                _poseUpdateDepth[index]++;
        }

        internal void EndNativeObjectPoseUpdate(int sceneObjectId)
        {
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            if (index < 0 || _poseUpdateDepth[index] == 0)
                return;
            _poseUpdateDepth[index]--;
            StoreSnapshot(index, _capture(index));
        }

        // This is the modern legacy-checkpoint contract, not an original archive
        // field. Replay real writes from retained entry objects in their order.
        internal object CaptureLegacyObjectOwnership()
        {
            Refresh();
            _checkpoint = new OwnershipCheckpoint
            {
                Owners = Array.ConvertAll(_owners, layer => (int[])layer.Clone()),
                Footprints = (Footprint[])_footprints.Clone(),
                Modes = (PlacementMode[])_placementModes.Clone(),
                PoseDepth = (int[])_poseUpdateDepth.Clone(),
                Distances = Array.ConvertAll(_distanceOverrides, layer => new Dictionary<int, byte>(layer)),
                StoredRects = (GameBoxRect[])_storedNativeRects.Clone(),
            };
            return _checkpoint;
        }

        internal void DiscardLegacyObjectOwnership(object checkpoint)
        {
            if (ReferenceEquals(checkpoint, _checkpoint))
                _checkpoint = null;
        }

        internal void RestoreLegacyObjectOwnership(object checkpoint, IReadOnlyCollection<int> driftObjectIds)
        {
            if (checkpoint is not OwnershipCheckpoint saved || !ReferenceEquals(saved, _checkpoint))
                return;
            _checkpoint = null;
            PaintVersion++;
            _surfaceVersion++;
            var drift = new HashSet<int>();
            foreach (int objectId in driftObjectIds)
            {
                int index = Array.FindIndex(_authored, info => info.Id == objectId);
                if (index >= 0)
                    drift.Add(index);
            }
            for (int layer = 0; layer < _owners.Length; layer++)
                Array.Copy(saved.Owners[layer], _owners[layer], _owners[layer].Length);
            for (int layer = 0; layer < _distanceOverrides.Length; layer++)
            {
                _distanceOverrides[layer].Clear();
                foreach (var entry in saved.Distances[layer])
                    _distanceOverrides[layer].Add(entry.Key, entry.Value);
            }
            foreach (CellMutation mutation in saved.Mutations)
                if (!drift.Contains(mutation.Writer))
                {
                    if (mutation.Distance)
                        _distanceOverrides[mutation.Layer][mutation.At] = (byte)mutation.Value;
                    else
                        _owners[mutation.Layer][mutation.At] = mutation.Value;
                }
            foreach (int index in drift)
            {
                _footprints[index] = saved.Footprints[index];
                _placementModes[index] = saved.Modes[index];
                _poseUpdateDepth[index] = saved.PoseDepth[index];
                _storedNativeRects[index] = saved.StoredRects[index];
                StoreSnapshot(index, _capture(index));
            }
        }

        private void SetOwner(int layer, int at, int owner)
        {
            if (_owners[layer][at] != owner)
            {
                PaintVersion++;
                if (owner != EmptyOwner && IsSurfaceType(_authored[owner]))
                    _surfaceCells.Add((layer, at));
                if (_surfaceCells.Contains((layer, at)))
                    _surfaceVersion++;
            }
            _owners[layer][at] = owner;
            _checkpoint?.Mutations.Add(new CellMutation(_mutationWriter, layer, at, owner, false));
        }

        private void SetDistance(int layer, int at, byte distance)
        {
            PaintVersion++;
            if (!_distanceOverrides[layer].TryGetValue(at, out byte previous) || previous != distance)
            {
                _surfaceCells.Add((layer, at));
                _surfaceVersion++;
            }
            _distanceOverrides[layer][at] = distance;
            _checkpoint?.Mutations.Add(new CellMutation(_mutationWriter, layer, at, distance, true));
        }

        private readonly struct CellMutation
        {
            internal readonly int Writer;
            internal readonly int Layer;
            internal readonly int At;
            internal readonly int Value;
            internal readonly bool Distance;

            internal CellMutation(int writer, int layer, int at, int value, bool distance)
            {
                Writer = writer;
                Layer = layer;
                At = at;
                Value = value;
                Distance = distance;
            }
        }

        private sealed class OwnershipCheckpoint
        {
            internal int[][] Owners;
            internal Footprint[] Footprints;
            internal PlacementMode[] Modes;
            internal int[] PoseDepth;
            internal Dictionary<int, byte>[] Distances;
            internal GameBoxRect[] StoredRects;
            internal readonly List<CellMutation> Mutations = new();
        }

        internal void BeginScriptObjectMovement(int sceneObjectId, int? effectiveMapLayer = null)
        {
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            if (index < 0)
                return;
            _mutationWriter = index;
            ObjectSnapshot state = _capture(index);
            ApplyCommonFill(index, state, clear: true, effectiveMapLayer);
            StoreSnapshot(index, state);
            _placementModes[index] = PlacementMode.CommonSuppressed;
        }

        internal void EndScriptObjectMovement(int sceneObjectId, int? effectiveMapLayer = null)
        {
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            if (index < 0)
                return;
            _mutationWriter = index;
            ObjectSnapshot state = _capture(index);
            ApplyCommonFill(index, state, clear: false, effectiveMapLayer);
            StoreSnapshot(index, state);
            _placementModes[index] = PlacementMode.CommonOwned;
        }

        internal object CaptureScriptObjectRestore(int sceneObjectId, int effectiveMapLayer)
        {
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            if (index < 0 || effectiveMapLayer < 0 || effectiveMapLayer >= _layers.Length)
                return null;
            ObjectSnapshot current = _capture(index);
            ScnObjectInfo info = current.Info;
            info.Parameters = info.Parameters == null ? null : (int[])info.Parameters.Clone();
            info.RawParameters = info.RawParameters == null ? null : (float[])info.RawParameters.Clone();
            ObjectSnapshot frozen = MakeSnapshot(info, current, current.Position, current.Rotation);
            return new RecordPreCopyToken(this, index, frozen, effectiveMapLayer);
        }

        private sealed class RecordPreCopyToken
        {
            internal readonly NativeMinimapObjectMap Owner;
            internal readonly int Index;
            internal readonly ObjectSnapshot Snapshot;
            internal readonly int EffectiveMapLayer;
            internal bool Consumed;

            internal RecordPreCopyToken(NativeMinimapObjectMap owner, int index, ObjectSnapshot snapshot, int effectiveMapLayer)
            {
                Owner = owner;
                Index = index;
                Snapshot = snapshot;
                EffectiveMapLayer = effectiveMapLayer;
            }
        }

        internal void ReplayScriptObjectRestore(int sceneObjectId, NativeObjectRestorePlacement placement,
            GameBoxVector3? nativePlacementPosition = null, bool clearBeforeRecordCopy = false, object preCopyToken = null)
        {
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            if (index < 0)
                return;
            _mutationWriter = index;
            ObjectSnapshot current = _capture(index);
            if (placement != NativeObjectRestorePlacement.RetainCreated)
            {
                ObjectSnapshot created = _createdSnapshots[index];
                ScnObjectInfo clearInfo = current.Info;
                clearInfo.LayerIndex = created.Info.LayerIndex;
                Matrix4x4 rotation = (int)clearInfo.Type == 7 ? created.Rotation : NativeRotation(clearInfo);
                ObjectSnapshot clear = MakeSnapshot(clearInfo, current, created.Position, rotation);
                int? clearMapLayer = null;
                if (clearBeforeRecordCopy)
                {
                    if (preCopyToken is not RecordPreCopyToken token || !ReferenceEquals(token.Owner, this) ||
                        token.Index != index || token.Consumed)
                        return;
                    token.Consumed = true;
                    clear = token.Snapshot;
                    clearMapLayer = token.EffectiveMapLayer;
                }
                ApplyCommonFill(index, clear, clear: true, clearMapLayer);
                _placementModes[index] = PlacementMode.CommonSuppressed;
                if (placement == NativeObjectRestorePlacement.ReplaceCreatedWithRuntime)
                {
                    ObjectSnapshot filled = nativePlacementPosition is { } position
                        ? MakeSnapshot(current.Info, current, ToVector(position), current.Rotation) : current;
                    ApplyCommonFill(index, filled, clear: false);
                    _placementModes[index] = PlacementMode.CommonOwned;
                }
            }
            else if (_placementModes[index] == PlacementMode.Initial)
                _placementModes[index] = PlacementMode.CommonOwned;
            // A flag-only tail assignment changes query pose without allocating
            // ownership at that pose. It also must not undo a prior clear-only.
            StoreSnapshot(index, current);
        }

        private ObjectSnapshot CreateSnapshot(int index)
        {
            ScnObjectInfo info = _authored[index];
            return new ObjectSnapshot(info, info.InitActive != 0, ToVector(info.GameBoxPosition), NativeRotation(info));
        }

        private static ObjectSnapshot MakeSnapshot(ScnObjectInfo info, ObjectSnapshot current, Vector3 position, Matrix4x4 rotation) =>
            new(info, current.Active, position, rotation, current.InteractionCount, current.NonBlocking, current.ModelPath, current.NativeType17);

        private void ApplyCommonFill(int index, ObjectSnapshot state, bool clear, int? effectiveMapLayer = null)
        {
            var footprint = new Footprint(effectiveMapLayer ?? state.Info.LayerIndex);
            if (footprint.Layer < 0 || footprint.Layer >= _layers.Length)
                return;
            FillModel(footprint, state);
            if ((int)state.Info.Type == 54)
            {
                GameBoxRect stored = _storedNativeRects[index];
                if (!clear)
                {
                    stored = footprint.NativeRect is { } projected
                        ? ClipNativeStoredRect(projected, state.Info.LayerIndex) : stored;
                    _storedNativeRects[index] = stored;
                }
                if (state.Info.GetParameterValue(5) > 0f)
                {
                    _footprints[index] = footprint;
                    return;
                }
                var storedTiles = new HashSet<int>();
                AddRect(storedTiles, stored, _layers[footprint.Layer]);
                foreach (int at in storedTiles)
                    SetOwner(footprint.Layer, at, clear ? EmptyOwner : index);
                var distanceTiles = new HashSet<int>();
                AddRect(distanceTiles, stored, _layers[0]);
                foreach (int at in distanceTiles)
                    SetDistance(0, at, clear ? (byte)0 : (byte)3);
                // SetRectFloor ends by writing this call's current m_maprect,
                // even when clear first erased an older stored SCN rect.
                foreach (int at in footprint.Tiles)
                    SetOwner(footprint.Layer, at, index);
            }
            else
                WriteFootprint(footprint, index, clear, state.Info);
            _footprints[index] = footprint;
        }

        internal bool TryGetNativeRoadPassability(int sceneObjectId, int layer, int x, int y,
            byte currentDistance, out bool passable)
        {
            passable = false;
            if (!TryGetObjectOwnerId(layer, x, y, out int ownerId) || ownerId != sceneObjectId)
                return false;
            int owner = _owners[layer][x + y * _layers[layer].Width];
            if ((int)_snapshots[owner].Info.Type != 49)
                return false;
            passable = CanGoMovementTile(layer, x, y, currentDistance);
            return true;
        }

        internal bool TryGetObjectOwnerId(int layer, int x, int y, out int objectId)
        {
            objectId = -1;
            if (!Inside(layer, x, y))
                return false;
            int owner = _owners[layer][x + y * _layers[layer].Width];
            if (owner == EmptyOwner)
                return false;
            objectId = _authored[owner].Id;
            return true;
        }

        internal int GetOwner(int layer, int x, int y) =>
            Inside(layer, x, y) ? _owners[layer][x + y * _layers[layer].Width] : EmptyOwner;

        private static int[][] CreateOwners(NavLayer[] layers)
        {
            var result = new int[layers.Length][];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = new int[checked(layers[i].Width * layers[i].Height)];
                Array.Fill(result[i], EmptyOwner);
            }
            return result;
        }

        private static Dictionary<int, byte>[] CreateDistanceOverrides(int count)
        {
            var result = new Dictionary<int, byte>[count];
            for (int i = 0; i < count; i++)
                result[i] = new Dictionary<int, byte>();
            return result;
        }

        internal static bool? ResolveRuntimeNonBlocking(SceneObject sceneObject) => sceneObject switch
        {
            StaticOrAnimatedObject { UsesNativeType17: true } animated => animated.ObjectInfo.IsNonBlocking != 0,
            { UsesNativeChest: true } chest => chest.ObjectInfo.IsNonBlocking != 0,
            LiftingPlatformObject platform => platform.RuntimeNonBlocking,
            DoorObject door => door.RuntimeNonBlocking,
            RetractableBlockerObject blocker => blocker.ObjectInfo.IsNonBlocking != 0,
            SectorBridgeObject bridge => bridge.RuntimeNonBlocking,
            RoadElevatorOrBlockerObject road => road.RuntimeNonBlocking,
            NativeThreePhaseObject threePhase when threePhase.IsNativeThreePhase => threePhase.ObjectInfo.IsNonBlocking != 0,
            _ => null,
        };

        internal static int ResolveRuntimeInteractionCount(SceneObject sceneObject) =>
            sceneObject is RoadElevatorOrBlockerObject road ? unchecked((int)road.InteractionCount) : 0;

        internal static ObjectSnapshot Capture(SceneObject sceneObject, ScnObjectInfo authored,
            Func<SceneObject, int> interactionCount = null, Func<SceneObject, bool?> nonBlocking = null)
        {
            ScnObjectInfo info = sceneObject?.ObjectInfo ?? authored;
            Vector3 position = ToVector(info.GameBoxPosition);
            Matrix4x4 rotation = NativeRotation(info);
            string modelPath = sceneObject?.ModelFileVirtualPath;
            var entity = sceneObject?.GetGameEntity();
            Vector3? livePosition = null;
            Quaternion liveRotation = default;
            if (entity != null && !entity.IsNullOrDisposed())
            {
                livePosition = entity.Transform.Position;
                liveRotation = entity.Transform.Rotation;
            }
            else if (sceneObject is { IsActivated: false, RetainedRuntimePose: { } retained })
            {
                livePosition = retained.Position;
                liveRotation = retained.Rotation;
                modelPath = retained.ModelPath;
            }
            if (livePosition is { } capturedPosition)
            {
                position = ToVector(capturedPosition.ToGameBoxPosition());
                // Apply only the live delta to the authored GameBox orientation.
                Quaternion delta = liveRotation * Quaternion.Inverse(sceneObject.ObjectInfoRotation);
                Matrix4x4 reflection = Matrix4x4.Scale(new Vector3(-1f, 1f, 1f));
                rotation = reflection * Matrix4x4.Rotate(delta) * reflection * rotation;
            }
            return new ObjectSnapshot(info, sceneObject?.IsActivated ?? info.InitActive != 0,
                position, rotation, sceneObject == null ? 0 : interactionCount?.Invoke(sceneObject) ?? ResolveRuntimeInteractionCount(sceneObject),
                sceneObject == null ? null : nonBlocking?.Invoke(sceneObject) ?? ResolveRuntimeNonBlocking(sceneObject), modelPath,
                sceneObject is StaticOrAnimatedObject { UsesNativeType17: true });
        }

        internal readonly struct ObjectSnapshot
        {
            public readonly ScnObjectInfo Info;
            public readonly bool Active;
            public readonly Vector3 Position;
            public readonly Matrix4x4 Rotation;
            public readonly int InteractionCount;
            public readonly bool NonBlocking;
            public readonly string ModelPath;
            public readonly bool NativeType17;
            // Parameters is shared by struct copies. Capture the value before a later in-place edit.
            public readonly bool HasClimbAction;

            public ObjectSnapshot(ScnObjectInfo info, bool active, Vector3 position,
                Matrix4x4 rotation, int interactionCount = 0, bool? nonBlocking = null, string modelPath = null, bool nativeType17 = false)
            {
                Info = info;
                Active = active;
                Position = position;
                Rotation = rotation;
                InteractionCount = interactionCount;
                NonBlocking = nonBlocking ?? InitialNonBlocking(info);
                ModelPath = modelPath;
                NativeType17 = nativeType17;
                HasClimbAction = active && info.Type == Core.Contract.Enums.SceneObjectType.Climbable &&
                    ClimbableObject.HasClimbAction(info);
            }
        }

        internal readonly struct NativeObb
        {
            public readonly Vector3 Size;
            public readonly Matrix4x4 Transform;

            public NativeObb(Vector3 size, Matrix4x4 transform)
            {
                Size = size;
                Transform = transform;
            }
        }

        private sealed class Footprint
        {
            public readonly int Layer;
            public readonly HashSet<int> Tiles = new();
            public readonly HashSet<int> DistanceTiles = new();
            public GameBoxRect? NativeRect;

            public Footprint(int layer)
            {
                Layer = layer;
            }
        }

        private static bool SameGeometry(ObjectSnapshot a, ObjectSnapshot b)
        {
            // A14 changes cango/active/model state without FillMapRect. Its
            // serialized switch also does not change the native footprint.
            return a.Info.LayerIndex == b.Info.LayerIndex && a.Position == b.Position &&
                   a.Rotation == b.Rotation && a.ModelPath == b.ModelPath &&
                   ((int)a.Info.Type == 14 && (int)b.Info.Type == 14 || a.Info.SwitchState == b.Info.SwitchState) &&
                   a.Info.GameBoxPosition == b.Info.GameBoxPosition &&
                   ((int)a.Info.Type == 54 && (int)b.Info.Type == 54 ||
                    a.Info.TileMapTriggerRect.Equals(b.Info.TileMapTriggerRect));
        }

        private bool Inside(int layer, int x, int y) => layer >= 0 && layer < _layers.Length &&
            x >= 0 && y >= 0 && x < _layers[layer].Width && y < _layers[layer].Height;

        private static Vector3 ToVector(GameBoxVector3 value) => new(value.X, value.Y, value.Z);

        // PAL3A GetCollideOBB (0x42CCB1) builds X * Y, then Z * (X * Y)
        // for row vectors. Unity applies the transposed product to column vectors.
        internal static Matrix4x4 NativeRotation(ScnObjectInfo info) =>
            AxisRotation(info.GameBoxYRotation, 1) *
            AxisRotation(info.GameBoxXRotation, 0) *
            AxisRotation(info.GameBoxZRotation, 2);

        private static Matrix4x4 AxisRotation(float degrees, int axis)
        {
            float radians = degrees * (MathF.PI / 180f);
            float cosine = MathF.Cos(radians);
            float sine = MathF.Sin(radians);
            Matrix4x4 result = Matrix4x4.identity;
            int a = (axis + 1) % 3;
            int b = (axis + 2) % 3;
            result[a, a] = cosine;
            result[a, b] = -sine;
            result[b, a] = sine;
            result[b, b] = cosine;
            return result;
        }

        private static Vector2Int WorldToTile(Vector3 position, NavLayer nav) => new(
            (int)((position.x - nav.GameBoxMinWorldPosition.X) / TileSize),
            (int)((position.z - nav.GameBoxMinWorldPosition.Z) / TileSize));

        private static int Parameter(ScnObjectInfo info, int index) =>
            info.Parameters != null && index < info.Parameters.Length ? info.Parameters[index] : 0;

        private static bool InitialNonBlocking(ScnObjectInfo info)
        {
            return (int)info.Type switch
            {
                5 or 8 or 29 or 33 or 34 or 36 or 38 or 40 or 56 or 57 or 58 => true,
                >= 60 and <= 69 => true,
                1 or 2 or 12 or 16 or 19 or 23 or 26 or 27 or 30 or 41 or 42 or 52 or 54 or 55 or 59 => false,
                11 => Parameter(info, 0) == 1,
                14 => Parameter(info, 2) <= 0,
                17 or 25 => Parameter(info, 0) != 0,
                22 => Parameter(info, 3) != 0,
                28 when Parameter(info, 0) == 1 => info.SwitchState != 0,
                49 or 51 => Parameter(info, 5) > 0,
                _ => info.IsNonBlocking != 0
            };
        }

        // _ObjCollideType replaces the serialized ctype during SceneObj::Create.
        private static bool UsesTriggerRect(ScnObjectInfo info) => (int)info.Type is
            0 or 1 or 3 or 4 or 5 or 6 or 7 or 13 or 14 or 29 or 32 or 33 or 35 or
            36 or 37 or 38 or 39 or 44 or 47 or 49 ||
            (int)info.Type == 25 && info.Name.StartsWith('+') && Parameter(info, 0) == 0;

        private Footprint BuildFootprint(ObjectSnapshot state)
        {
            var result = new Footprint(state.Info.LayerIndex);
            if (result.Layer < 0 || result.Layer >= _layers.Length || state.Info.Name == "+3")
                return result;
            int type = (int)state.Info.Type;
            bool fill = type is 1 or 2 or 4 or 5 or 8 or 11 or 12 or 13 or 14 or 16 or
                17 or 19 or 22 or 23 or 26 or 27 or 29 or 30 or 33 or 34 or 38 or 40 or
                41 or 42 or 49 or 51 or 52 or 54 or 55 or 56 or 57 or 58 or 59 || type is >= 60 and <= 69;
            fill |= type == 25 && Parameter(state.Info, 0) == 0 ||
                    type == 28 && Parameter(state.Info, 0) == 1;
            if (fill)
                FillModel(result, state);
            bool handled = type is 1 or 2 or 8 or 11 or 12 or 13 or 14 or 16 or 17 or
                19 or 22 or 23 or 24 or 25 or 26 or 27 or 28 or 29 or 30 or 31 or 33 or 34 or
                37 or 38 or 40 or 41 or 42 or 49 or 51 or 52 or 54 or 55 or 56 or 57 or 58 or 59 ||
                type is >= 60 and <= 69;
            if (!handled && UsesTriggerRect(state.Info))
                AddRect(result.Tiles, state.Info.TileMapTriggerRect, _layers[result.Layer]);
            return result;
        }

        private void FillModel(Footprint result, ObjectSnapshot state)
        {
            ScnObjectInfo info = state.Info;
            int type = (int)info.Type;
            NavLayer projection = _layers[info.LayerIndex];
            if (string.Equals(info.Name, "g01.cvd", StringComparison.OrdinalIgnoreCase) || info.Name == "+4")
                return;
            if (type == 14 && Parameter(info, 2) <= 0 || type == 25 && info.Name.StartsWith('+'))
            {
                AddRect(result.Tiles, info.TileMapTriggerRect, _layers[result.Layer]);
                return;
            }
            if (type is >= 60 and <= 68)
            {
                Vector2Int center = WorldToTile(ToVector(info.GameBoxPosition), projection);
                AddRect(result.Tiles, new GameBoxRect(center.x - 1, center.y - 1,
                    center.x + 1, center.y + 1), _layers[result.Layer]);
                return;
            }
            if (_bounds(info, state.ModelPath) is not { } raw)
            {
                _unsupportedObjects.Add(info.Id);
                return;
            }
            Vector3 size = AdjustSize(raw.Size, info);
            Matrix4x4 transform = Matrix4x4.Translate(state.Position) * state.Rotation * raw.Transform;
            NativeObb box = new(size, transform);
            if (type == 54 && info.GetParameterValue(5) > 0f)
            {
                result.NativeRect = ProjectAabb(box, projection);
                return;
            }
            if (type is 37 or 38)
            {
                int radius = Math.Min((int)(size.x / TileSize), (int)(size.z / TileSize)) / 2;
                if (type == 38)
                    radius++;
                AddCircle(result.Tiles, WorldToTile(transform.MultiplyPoint3x4(Vector3.zero),
                    projection), radius, _layers[result.Layer]);
            }
            else if (type is 2 or 4 or 11 or 22 or 42 or 54 or 55 or 59 ||
                     _patch.UseAxisAlignedFootprint(info.Type))
            {
                GameBoxRect rect = ProjectAabb(box, projection);
                AddRect(result.Tiles, rect, _layers[result.Layer]);
                if (type == 54 && _layers.Length > 0)
                {
                    result.NativeRect = rect;
                    AddRect(result.DistanceTiles, ClipNativeStoredRect(rect, info.LayerIndex), _layers[0]);
                }
            }
            else
                AddObb(result.Tiles, box, _layers[result.Layer], projection);
            if (type == 52 && _subBounds?.Invoke(info, state.ModelPath) is { } sub)
            {
                Matrix4x4 rotation = AxisRotation(info.GameBoxYRotation, 1) *
                                     AxisRotation(info.GameBoxXRotation, 0);
                AddObb(result.Tiles, new NativeObb(sub.Size,
                    Matrix4x4.Translate(ToVector(info.GameBoxPosition)) * rotation * sub.Transform),
                    _layers[result.Layer], projection);
            }
        }

        private Vector3 AdjustSize(Vector3 size, ScnObjectInfo info)
        {
            float amount;
            switch ((int)info.Type)
            {
                case 2:
                case 27:
                case 39:
                case 52:
                case 55:
                case 56:
                    return size;
                case 4:
                    amount = 4.5f;
                    break;
                case 5:
                case 23:
                    amount = 2.5f;
                    break;
                case 11 when Parameter(info, 0) == 1:
                    amount = 2.5f;
                    break;
                case 11:
                case 26:
                    return size;
                case 14:
                    if (_patch.DoorExpansion is float extra)
                    {
                        size.x += extra * TileSize;
                        size.z += extra * TileSize;
                    }
                    size.x = Math.Max(0.1f, size.x);
                    size.z = Math.Max(0.1f, size.z);
                    return size;
                case 19:
                    size.x -= 3.5f * TileSize;
                    size.z += 1.5f * TileSize;
                    return size;
                case 22:
                    size.x += (_patch.LiftWidthAdjustment ?? 1f) * TileSize;
                    size.z += TileSize;
                    return size;
                case 29:
                case 33:
                case 49:
                    if ((int)info.Type == 49 && _patch.KeepRoadFootprint)
                        return size;
                    amount = -1.5f;
                    break;
                case 34:
                    if (size.x > size.z)
                    {
                        size.x += 4.5f * TileSize;
                        size.z -= 2.5f * TileSize;
                    }
                    else
                    {
                        size.x -= 2.5f * TileSize;
                        size.z += 4.5f * TileSize;
                    }
                    return size;
                case 42:
                    size.x *= 0.6f;
                    size.z *= 0.6f;
                    return size;
                case 51:
                    amount = 1f;
                    break;
                case 54:
                    amount = -1f;
                    break;
                case 57:
                case 58:
                case 59:
                    amount = -3f;
                    break;
                default:
                    amount = 1.5f;
                    break;
            }
            size.x += amount * TileSize;
            size.z += amount * TileSize;
            return size;
        }

        private void WriteFootprint(Footprint footprint, int owner, bool clear, ScnObjectInfo info)
        {
            if (footprint == null || footprint.Layer < 0 || footprint.Layer >= _layers.Length)
                return;
            // Three-phase bridge clearing changes dist but restores its owner.
            if (clear && (int)info.Type == 54)
            {
                foreach (int at in footprint.DistanceTiles)
                    SetDistance(0, at, 0);
                foreach (int at in footprint.Tiles)
                    SetOwner(footprint.Layer, at, owner);
                return;
            }
            foreach (int at in footprint.Tiles)
                SetOwner(footprint.Layer, at, clear ? EmptyOwner : owner);
            foreach (int at in footprint.DistanceTiles)
                SetDistance(0, at, clear ? (byte)0 : (byte)3);
        }

        private static void AddRect(HashSet<int> target, GameBoxRect rect, NavLayer nav)
        {
            for (int y = Math.Max(0, rect.Top); y <= Math.Min(nav.Height - 1, rect.Bottom); y++)
                for (int x = Math.Max(0, rect.Left); x <= Math.Min(nav.Width - 1, rect.Right); x++)
                    target.Add(x + y * nav.Width);
        }

        private static void AddCircle(HashSet<int> target, Vector2Int center, int radius, NavLayer nav)
        {
            for (int y = Math.Max(0, center.y - radius); y <= Math.Min(nav.Height - 1, center.y + radius); y++)
                for (int x = Math.Max(0, center.x - radius); x <= Math.Min(nav.Width - 1, center.x + radius); x++)
                    if ((x - center.x) * (x - center.x) + (y - center.y) * (y - center.y) <= radius * radius)
                        target.Add(x + y * nav.Width);
        }

        private static GameBoxRect ProjectAabb(NativeObb box, NavLayer nav)
        {
            Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 max = new(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < 8; i++)
            {
                Vector3 point = box.Transform.MultiplyPoint3x4(new Vector3(
                    ((i & 1) == 0 ? -0.5f : 0.5f) * box.Size.x,
                    ((i & 2) == 0 ? -0.5f : 0.5f) * box.Size.y,
                    ((i & 4) == 0 ? -0.5f : 0.5f) * box.Size.z));
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }
            Vector2Int a = WorldToTile(min, nav);
            Vector2Int b = WorldToTile(max, nav);
            return new GameBoxRect(Math.Min(a.x, b.x), Math.Min(a.y, b.y),
                Math.Max(a.x, b.x), Math.Max(a.y, b.y));
        }

        private static readonly Vector3[][] Faces =
        {
            new[] { new Vector3(-1, 1, 1), new Vector3(1, 1, 1), new Vector3(1, -1, 1), new Vector3(-1, -1, 1) },
            new[] { new Vector3(-1, 1, -1), new Vector3(1, 1, -1), new Vector3(1, -1, -1), new Vector3(-1, -1, -1) },
            new[] { new Vector3(-1, 1, 1), new Vector3(-1, 1, -1), new Vector3(-1, -1, -1), new Vector3(-1, -1, 1) },
            new[] { new Vector3(1, 1, 1), new Vector3(1, 1, -1), new Vector3(1, -1, -1), new Vector3(1, -1, 1) },
            new[] { new Vector3(-1, 1, 1), new Vector3(1, 1, 1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1) },
            new[] { new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, -1, -1), new Vector3(-1, -1, -1) }
        };

        internal static void AddObb(HashSet<int> target, NativeObb box, NavLayer nav, NavLayer? projection = null)
        {
            var selected = new Vector3[4];
            float minY = float.PositiveInfinity;
            foreach (Vector3[] face in Faces)
            {
                var points = new Vector3[4];
                for (int i = 0; i < 4; i++)
                    points[i] = box.Transform.MultiplyPoint3x4(Vector3.Scale(face[i], box.Size) * 0.5f);
                float extentY = EdgeExtent(points, 1);
                if (extentY < minY && EdgeExtent(points, 0) > 0.05f && EdgeExtent(points, 2) > 0.05f)
                {
                    minY = extentY;
                    selected = points;
                }
            }
            if (float.IsPositiveInfinity(minY))
                for (int i = 0; i < 4; i++)
                    selected[i] = box.Transform.MultiplyPoint3x4(Vector3.Scale(Faces[0][i], box.Size) * 0.5f);
            var tiles = new Vector2Int[4];
            for (int i = 0; i < tiles.Length; i++)
                tiles[i] = WorldToTile(selected[i], projection ?? nav);
            AddOrientedRect(target, tiles, nav);
        }

        private static float EdgeExtent(Vector3[] face, int axis) =>
            Math.Abs(face[0][axis] - face[1][axis]) + Math.Abs(face[1][axis] - face[2][axis]) +
            Math.Abs(face[2][axis] - face[3][axis]);

        internal static void AddOrientedRect(HashSet<int> target, Vector2Int[] points, NavLayer nav)
        {
            int minX = int.MaxValue;
            int maxX = int.MinValue;
            foreach (Vector2Int point in points)
            {
                minX = Math.Min(minX, point.x);
                maxX = Math.Max(maxX, point.x);
            }
            ExpandNarrowRange(ref minX, ref maxX);
            for (int x = Math.Max(0, minX); x < Math.Min(nav.Width, maxX); x++)
            {
                int count = 0;
                int y0 = 0;
                int y1 = 0;
                for (int i = 0; i < points.Length; i++)
                {
                    Vector2Int a = points[i];
                    Vector2Int b = points[(i + 1) % points.Length];
                    if (a.x == b.x)
                    {
                        if (x != a.x)
                            continue;
                        y0 = a.y;
                        y1 = b.y;
                        count = 2;
                        break;
                    }
                    if (x > Math.Max(a.x, b.x) || x <= Math.Min(a.x, b.x))
                        continue;
                    float k = (float)(b.y - a.y) / (b.x - a.x);
                    int y = (int)(k * x + a.y - k * a.x + 0.5f);
                    if (y < Math.Min(a.y, b.y) || y > Math.Max(a.y, b.y))
                        continue;
                    if (count == 0)
                        y0 = y;
                    else if (count == 1)
                        y1 = y;
                    count++;
                }
                if (count != 2)
                    continue;
                int minY = Math.Min(y0, y1);
                int maxY = Math.Max(y0, y1);
                ExpandNarrowRange(ref minY, ref maxY);
                for (int y = Math.Max(0, minY); y < Math.Min(nav.Height, maxY); y++)
                    target.Add(x + y * nav.Width);
            }
        }

        private static void ExpandNarrowRange(ref int min, ref int max)
        {
            if (max - min >= 4)
                return;
            float center = (max + min) * 0.5f;
            min = (int)(center - 2.5f);
            max = (int)(center + 2.5f);
        }

        private sealed class ModelBounds
        {
            private readonly Func<string, bool> _exists;
            private readonly Func<string, PolFile> _readPol;
            private readonly Func<string, CvdFile> _readCvd;
            private readonly ICpkFileSystem _files;
            private readonly ScnSceneInfo _scene;
            private readonly Dictionary<string, NativeObb?> _cache = new(StringComparer.OrdinalIgnoreCase);

            public ModelBounds(GameResourceProvider resources, ICpkFileSystem files, ScnSceneInfo scene)
            {
                _exists = resources.FileExists;
                _readPol = path => resources.GetGameResourceFile<PolFile>(path);
                _readCvd = path => resources.GetGameResourceFile<CvdFile>(path);
                _files = files;
                _scene = scene;
            }

            public ModelBounds(ICpkFileSystem files, ScnSceneInfo scene, int codepage)
            {
                _files = files;
                _scene = scene;
                _exists = files.FileExists;
                _readPol = path =>
                {
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    return new PolFileReader().Read(reader, codepage);
                };
                _readCvd = path =>
                {
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    return new CvdFileReader().Read(reader, codepage);
                };
            }

            public NativeObb? Get(ScnObjectInfo info) => GetLive(info, null);

            public NativeObb? GetLive(ScnObjectInfo info, string modelPath)
            {
                if (TryGetFixedBounds(info, out NativeObb fixedBounds))
                    return fixedBounds;
                return Load(string.IsNullOrEmpty(modelPath) ? PathFor(info) : modelPath);
            }

            public NativeObb? GetSubObject(ScnObjectInfo info) => GetSubObjectLive(info, null);

            public NativeObb? GetSubObjectLive(ScnObjectInfo info, string modelPath)
            {
                string path = string.IsNullOrEmpty(modelPath) ? PathFor(info) : modelPath;
                if (!path.EndsWith("1.pol", StringComparison.OrdinalIgnoreCase))
                    return null;
                string subPath = path[..^5] + "2.pol";
                if (!_exists(subPath))
                    return null;
                PolFile sub = _readPol(subPath);
                // PAL3A uses GetTotalOBBox for both main and secondary models.
                return FromPol(sub);
            }

            private string PathFor(ScnObjectInfo info)
            {
                if (string.IsNullOrEmpty(info.Name) || info.Name.StartsWith('+'))
                    return string.Empty;
                if (info.Name.StartsWith('_'))
                    return FileConstants.GetGameObjectModelFileVirtualPath(_scene, info.Name);
                return info.Name.Contains('.')
                    ? FileConstants.GetGameObjectModelFileVirtualPath(info.Name)
                    : FileConstants.GetGameItemModelFileVirtualPath(info.Name);
            }

            private NativeObb? Load(string path)
            {
                if (string.IsNullOrEmpty(path))
                    return null;
                if (_cache.TryGetValue(path, out NativeObb? cached))
                    return cached;
                NativeObb? result = null;
                if (_exists(path))
                {
                    if (path.EndsWith(".pol", StringComparison.OrdinalIgnoreCase))
                        result = FromPol(_readPol(path));
                    else if (path.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase))
                        result = FromCvd(_readCvd(path), _files.ReadAllBytes(path));
                }
                _cache[path] = result;
                return result;
            }
        }

        internal static bool TryGetFixedBounds(ScnObjectInfo info, out NativeObb bounds)
        {
            // PAL3A GetRawOBB special-cases only type 20. Its type 27 is a
            // toggle switch with real geometry, unlike the PAL3 wishing pool.
            if ((int)info.Type == 20)
            {
                Vector3 min = ToVector(info.GameBoxBoundsMin);
                Vector3 max = ToVector(info.GameBoxBoundsMax);
                bounds = new NativeObb(max - min, Matrix4x4.Translate((max + min) * 0.5f));
                return true;
            }
            // MyMdl::Load selects MeshFx by ObjectInfo.effect, not by parsing
            // the '+' name or by using the visible effect's rendered bounds.
            if (!string.IsNullOrEmpty(info.Name) && info.Name.StartsWith('+'))
            {
                switch (info.EffectModelType)
                {
                    case 0: // MXPoisonFog::GetOBB, 0x4ADBB9.
                        bounds = new NativeObb(new Vector3(60f, 48f, 48f),
                            Matrix4x4.Translate(new Vector3(0f, 40f, 0f)));
                        return true;
                    case 1: // MXTransport::GetOBB, 0x4AF4DA.
                        bounds = new NativeObb(new Vector3(40f, 60f, 40f), Matrix4x4.identity);
                        return true;
                    case 2: // MXSavePoint::GetOBB, 0x4A9E93.
                        bounds = new NativeObb(new Vector3(48f, 60f, 48f), Matrix4x4.identity);
                        return true;
                }
            }
            bounds = default;
            return false;
        }

        internal static NativeObb? FromPol(PolFile file)
        {
            var boxes = new List<NativeObb>();
            foreach (PolMesh mesh in file.Meshes)
            {
                Vector3 min = ToVector(mesh.GameBoxBoundsMin);
                Vector3 max = ToVector(mesh.GameBoxBoundsMax);
                boxes.Add(new NativeObb(max - min, Matrix4x4.Translate((max + min) * 0.5f)));
            }
            return Combine(boxes);
        }

        internal static NativeObb? FromCvd(CvdFile file, byte[] bytes)
        {
            // The render reader drops unreferenced vertices. Native IPOL bounds
            // include every vertex of every morph frame, so retain the raw bounds.
            var rawBounds = ReadCvdMeshBounds(bytes);
            var boxes = new List<NativeObb>();
            int at = 0;
            foreach (CvdGeometryNode root in file.RootNodes)
                AddCvdBounds(root, rawBounds, boxes, ref at);
            if (at != rawBounds.Count)
                throw new InvalidDataException("CVD geometry count disagrees with its native bounds.");
            return Combine(boxes);
        }

        private static void AddCvdBounds(CvdGeometryNode node, List<NativeObb> bounds,
            List<NativeObb> boxes, ref int at)
        {
            if (node.IsGeometryNode)
            {
                NativeObb box = bounds[at++];
                if (node.PositionKeyInfos.Length == 0 || node.RotationKeyInfos.Length == 0 ||
                    node.ScaleKeyInfos.Length == 0 || node.PositionKeyInfos[0].Time != 0f ||
                    node.RotationKeyInfos[0].Time != 0f || node.ScaleKeyInfos[0].Time != 0f)
                    throw new InvalidDataException("Native minimap requires a CVD pose at time zero.");
                CvdAnimationScaleKeyFrame scale = node.ScaleKeyInfos[0];
                Quaternion scaleRotation = NativeQuaternion(scale.GameBoxRotation);
                Matrix4x4 pose = AxisRotation(-90f, 0) *
                                 Matrix4x4.Translate(ToVector(node.PositionKeyInfos[0].GameBoxPosition)) *
                                 Matrix4x4.Scale(Vector3.one * node.Scale) *
                                 Matrix4x4.Rotate(NativeQuaternion(node.RotationKeyInfos[0].GameBoxRotation)) *
                                 Matrix4x4.Rotate(scaleRotation) *
                                 Matrix4x4.Scale(ToVector(scale.GameBoxScale)) *
                                 Matrix4x4.Rotate(new Quaternion(-scaleRotation.x, -scaleRotation.y, -scaleRotation.z, scaleRotation.w));
                boxes.Add(new NativeObb(box.Size, pose * box.Transform));
            }
            // Original LoadCVDFromStream flattens the hierarchy; parenttm is read
            // and discarded, and child poses are not multiplied by parent poses.
            foreach (CvdGeometryNode child in node.Children)
                AddCvdBounds(child, bounds, boxes, ref at);
        }

        private static Quaternion NativeQuaternion(GameBoxQuaternion value) =>
            new(value.X, value.Y, value.Z, -value.W);

        private static NativeObb? Combine(List<NativeObb> boxes)
        {
            if (boxes.Count == 0)
                return null;
            if (boxes.Count == 1)
                return boxes[0];
            Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 max = new(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            foreach (NativeObb box in boxes)
                for (int i = 0; i < 8; i++)
                {
                    Vector3 point = box.Transform.MultiplyPoint3x4(new Vector3(
                        ((i & 1) == 0 ? -0.5f : 0.5f) * box.Size.x,
                        ((i & 2) == 0 ? -0.5f : 0.5f) * box.Size.y,
                        ((i & 4) == 0 ? -0.5f : 0.5f) * box.Size.z));
                    min = Vector3.Min(min, point);
                    max = Vector3.Max(max, point);
                }
            return new NativeObb(max - min, Matrix4x4.Translate((max + min) * 0.5f));
        }

        private static List<NativeObb> ReadCvdMeshBounds(byte[] bytes)
        {
            using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
            string label = new(reader.ReadChars(4));
            bool materials = label == "cvds";
            if (!materials && label != "cvdf")
                throw new InvalidDataException("Invalid CVD header.");
            int roots = reader.ReadInt32();
            var result = new List<NativeObb>();
            for (int i = 0; i < roots; i++)
                ReadCvdBoundsNode(reader, materials, result);
            return result;
        }

        private static void Skip(BinaryReader reader, long count)
        {
            if (count < 0 || count > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("CVD bounds exceed the resource length.");
            reader.BaseStream.Position += count;
        }

        private static void SkipKeys(BinaryReader reader, int recordSize)
        {
            int count = reader.ReadInt32();
            Skip(reader, checked(1L + (long)count * recordSize));
        }

        private static void ReadCvdBoundsNode(BinaryReader reader, bool materials, List<NativeObb> result)
        {
            if (reader.ReadByte() != 0)
            {
                SkipKeys(reader, Math.Max(Marshal.SizeOf<CvdTcbVector3Key>(),
                    Math.Max(Marshal.SizeOf<CvdBezierVector3Key>(), Marshal.SizeOf<CvdLinearVector3Key>())));
                SkipKeys(reader, Math.Max(Marshal.SizeOf<CvdTcbRotationKey>(),
                    Math.Max(Marshal.SizeOf<CvdBezierRotationKey>(), Marshal.SizeOf<CvdLinearRotationKey>())));
                SkipKeys(reader, Math.Max(Marshal.SizeOf<CvdTcbScaleKey>(),
                    Math.Max(Marshal.SizeOf<CvdBezierScaleKey>(), Marshal.SizeOf<CvdLinearScaleKey>())));
                Skip(reader, sizeof(float));
                int frames = reader.ReadInt32();
                int vertices = reader.ReadInt32();
                if (frames <= 0 || vertices <= 0 || (long)frames * vertices > reader.BaseStream.Length / 32)
                    throw new InvalidDataException("Invalid CVD vertex count.");
                Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                Vector3 max = new(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                for (int frame = 0; frame < frames; frame++)
                    for (int vertex = 0; vertex < vertices; vertex++)
                    {
                        Skip(reader, 20); // UV and normal precede XYZ in Disk_Vert.
                        var point = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        min = Vector3.Min(min, point);
                        max = Vector3.Max(max, point);
                    }
                result.Add(new NativeObb(max - min, Matrix4x4.Translate((max + min) * 0.5f)));
                Skip(reader, checked((long)frames * sizeof(float)));
                int sections = reader.ReadInt32();
                for (int i = 0; i < sections; i++)
                {
                    Skip(reader, 85);
                    int faces = reader.ReadInt32();
                    Skip(reader, checked((long)faces * 6));
                    if (materials)
                    {
                        int materialFrames = reader.ReadInt32();
                        Skip(reader, checked((long)materialFrames * 72));
                    }
                }
                Skip(reader, 64);
            }
            int children = reader.ReadInt32();
            for (int i = 0; i < children; i++)
                ReadCvdBoundsNode(reader, materials, result);
        }
    }
}
#endif
