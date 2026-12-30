// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GamePlay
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
    using GameSystems.Minimap;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using UnityEngine;

    /// <summary>The PAL3 Scene.CanGoTile owner grid, in native GameBox coordinates.</summary>
    internal sealed class Pal3SceneNavigationMap
    {
        private const float TileSize = 12f;
        private const int EmptyOwner = -1;
        private readonly ScnSceneInfo _scene;
        private readonly ScenePatch _patch;
        private readonly NavLayer[] _layers;
        private readonly ScnObjectInfo[] _authored;
        private readonly Func<int, ObjectSnapshot> _capture;
        private readonly Func<ScnObjectInfo, string, NativeObb?> _bounds;
        private readonly Func<int, int, int, NavTile?> _tile;
        private readonly int[][] _owners;
        private readonly ObjectSnapshot[] _snapshots;
        private readonly Footprint[] _footprints;
        private readonly ObjectSnapshot[] _createdSnapshots;
        private readonly PlacementMode[] _placementModes;
        private readonly int[] _poseUpdateDepth;
        private OwnershipCheckpoint _checkpoint;
        private int _mutationWriter = -1;
        private readonly bool _createFromAuthored;
        private readonly Func<int, bool> _authoredRestore;

        private enum PlacementMode
        {
            Initial,
            CommonSuppressed,
            CommonOwned,
        }

        private readonly HashSet<int> _unsupportedObjects = new();
        private bool _initialized;

        internal IReadOnlyCollection<int> UnsupportedObjectIds => _unsupportedObjects;

        internal Pal3SceneNavigationMap(GameScene scene, GameResourceProvider resources)
        {
            _createFromAuthored = true;
            _scene = scene.GetSceneInfo();
            _patch = ScenePatch.For(_scene);
            _authored = resources.GetGameResourceFile<ScnFile>(
                FileConstants.GetScnFileVirtualPath(_scene.CityName, _scene.SceneName)).ObjectInfos;
            _authoredRestore = index => scene.GetSceneObject(_authored[index].Id)?.UsesNativeScriptMovementRestore == true;
            Tilemap tilemap = scene.GetTilemap();
            _layers = new NavLayer[tilemap.GetLayerCount()];
            for (int i = 0; i < _layers.Length; i++)
                _layers[i] = tilemap.GetLayer(i);
            var models = new ModelBounds(resources, ServiceLocator.Instance.Get<ICpkFileSystem>(), _scene);
            _bounds = models.Get;
            _capture = index => Capture(scene.GetSceneObject(_authored[index].Id), _authored[index]);
            _tile = (layer, x, y) => scene.GetTilemap().TryGetTile(new Vector2Int(x, y), layer, out NavTile value)
                ? value : null;
            _owners = CreateOwners(_layers);
            _snapshots = new ObjectSnapshot[_authored.Length];
            _footprints = new Footprint[_authored.Length];
            _createdSnapshots = new ObjectSnapshot[_authored.Length];
            _placementModes = new PlacementMode[_authored.Length];
            _poseUpdateDepth = new int[_authored.Length];
            Refresh();
        }

        internal Pal3SceneNavigationMap(ScnSceneInfo scene, NavLayer[] layers, ScnObjectInfo[] authored,
            Func<int, ObjectSnapshot> capture, Func<ScnObjectInfo, string, NativeObb?> bounds,
            Func<int, int, int, NavTile?> tile = null, bool createFromAuthored = false)
        {
            _createFromAuthored = createFromAuthored;
            _authoredRestore = _ => true;
            _scene = scene;
            _patch = ScenePatch.For(_scene);
            _layers = layers;
            _authored = authored;
            _capture = capture;
            _bounds = bounds;
            _tile = tile ?? ((layer, x, y) => _layers[layer].Tiles[x + y * _layers[layer].Width]);
            _owners = CreateOwners(layers);
            _snapshots = new ObjectSnapshot[authored.Length];
            _footprints = new Footprint[authored.Length];
            _createdSnapshots = new ObjectSnapshot[authored.Length];
            _placementModes = new PlacementMode[authored.Length];
            _poseUpdateDepth = new int[authored.Length];
            Refresh();
        }

        // This resource-only entry shares the production bounds loader and owner
        // builder. It intentionally does not model scene runtime activation/state.
        internal static Pal3SceneNavigationMap FromAuthoredScene(ScnFile file, NavFile nav,
            ICpkFileSystem files, int codepage, Func<int, ObjectSnapshot> capture = null)
        {
            var models = new ModelBounds(files, file.SceneInfo, codepage);
            return new Pal3SceneNavigationMap(file.SceneInfo, nav.Layers, file.ObjectInfos, capture ?? (index =>
            {
                ScnObjectInfo info = file.ObjectInfos[index];
                return new ObjectSnapshot(info, info.InitActive != 0, ToVector(info.GameBoxPosition), NativeRotation(info));
            }), models.Get);
        }

        // SceneMapObj::Create writes every allocation in authored order, including
        // inactive objects. Movement clears its old cells before writing new ones;
        // clearing does not resurrect an owner which was overwritten earlier.
        internal bool Refresh()
        {
            bool changed = !_initialized;
            for (int i = 0; i < _snapshots.Length; i++)
            {
                _mutationWriter = i;
                ObjectSnapshot next = _capture(i);
                ObjectSnapshot previous = _snapshots[i];
                bool geometryChanged = !_initialized || !SameGeometry(previous, next);
                changed |= geometryChanged || previous.Active != next.Active || previous.NonBlocking != next.NonBlocking;
                _snapshots[i] = next;
                if (!_initialized)
                {
                    ObjectSnapshot created = _createFromAuthored && _authoredRestore(i) ? CreateSnapshot(i) : next;
                    _createdSnapshots[i] = created;
                    Footprint initial = BuildFootprint(created);
                    _footprints[i] = initial;
                    WriteFootprint(initial, i);
                    continue;
                }
                if (!geometryChanged || _placementModes[i] == PlacementMode.CommonSuppressed || _poseUpdateDepth[i] > 0 ||
                    HasQueryOnlyIdlePose(next.Info))
                    continue;
                if (_placementModes[i] == PlacementMode.CommonOwned)
                {
                    ApplyCommonFill(i, previous, clear: true);
                    ApplyCommonFill(i, next, clear: false);
                }
                else
                {
                    WriteFootprint(_footprints[i], EmptyOwner);
                    Footprint footprint = BuildFootprint(next);
                    _footprints[i] = footprint;
                    WriteFootprint(footprint, i);
                }
            }
            _initialized = true;
            return changed;
        }

        // This is ordinary Scene.CanGoTile (scene.cpp:869), not the two-type
        // Obj_CanRoleGoTile query. Inactive owners are deliberately ignored.
        internal bool CanGoTile(int layer, int x, int y)
        {
            if (!Inside(layer, x, y) || _tile(layer, x, y) is not { } tile)
                return false;
            bool passable = tile.DistanceToNearestObstacle > 1;
            int owner = _owners[layer][x + y * _layers[layer].Width];
            if (owner == EmptyOwner || !_snapshots[owner].Active)
                return passable;
            ObjectSnapshot state = _snapshots[owner];
            int type = (int)state.Info.Type;
            return type is 5 or 7 or 19 or 22 or 34 or 37 or 38 or 40 || type == 11 && Parameter(state.Info, 0) == 1
                ? passable || state.NonBlocking
                : passable && state.NonBlocking;
        }

        // Scene::CanJump checks each crossed cell but tests the destination
        // separately with CanGoTile. A blocked ray falls back to its last floor.
        internal Vector2Int FindReachableJumpTile(int layer, Vector2Int from, Vector2Int to)
        {
            int dx = Math.Abs(to.x - from.x);
            int dy = Math.Abs(to.y - from.y);
            int sx = Math.Sign(to.x - from.x);
            int sy = Math.Sign(to.y - from.y);
            int major = Math.Max(dx, dy);
            int minor = Math.Min(dx, dy);
            int error = 2 * minor - major;
            Vector2Int current = from;
            Vector2Int nearest = from;
            for (int step = 0; step < major; step++)
            {
                if (!Inside(layer, current.x, current.y) ||
                    _tile(layer, current.x, current.y) is not { } tile)
                    return nearest;

                // Type 38 can grant takeoff and ground but only type 44 bypasses
                // the native obstacle test along the ray (Scene::CanJump).
                int owner = GetOwner(layer, current.x, current.y);
                if (tile.DistanceToNearestObstacle <= 1 && tile.FloorType != Core.Contract.Enums.FloorType.Jumpable &&
                    (owner == EmptyOwner || (int)_authored[owner].Type != 44))
                    return nearest;
                if (CanGoTile(layer, current.x, current.y))
                    nearest = current;
                if (error >= 0)
                {
                    if (dy > dx)
                        current.x += sx;
                    else
                        current.y += sy;
                    error -= 2 * major;
                }
                if (dy > dx)
                    current.y += sy;
                else
                    current.x += sx;
                error += 2 * minor;
            }

            return CanGoTile(layer, from.x, from.y) && CanGoTile(layer, to.x, to.y) ? to : nearest;
        }

        internal bool CanGoInteractionTile(int layer, int x, int y, int allowedSceneObjectId)
        {
            if (!Inside(layer, x, y) || _tile(layer, x, y) is not { } tile)
                return false;
            bool passable = tile.DistanceToNearestObstacle > 1;
            int owner = _owners[layer][x + y * _layers[layer].Width];
            // Native Obj_CanRoleGoTile ignores the investigated allocation only,
            // retaining static NAV walls and the narrower 5/22 mechanism dispatch.
            if (owner == EmptyOwner || _authored[owner].Id == allowedSceneObjectId)
                return passable;
            ObjectSnapshot state = _snapshots[owner];
            return (int)state.Info.Type is 5 or 22 ? passable || state.NonBlocking : passable && state.NonBlocking;
        }

        // A script path keeps modern terrain rules and adds only the current
        // active sword-bridge owner's floor. Capture before entering a worker;
        // the returned array never reads live objects or changes the NAV data.
        internal bool[] CaptureSwordBridgeWalkability(int layer)
        {
            if (layer < 0 || layer >= _layers.Length)
                return null;
            bool hasBridge = false;
            foreach (ObjectSnapshot state in _snapshots)
                hasBridge |= (int)state.Info.Type == 34 && state.Active && state.NonBlocking && state.Info.LayerIndex == layer;
            if (!hasBridge)
                return null;

            NavLayer nav = _layers[layer];
            var walkability = new bool[nav.Tiles.Length];
            bool addedFloor = false;
            for (int index = 0; index < walkability.Length; index++)
            {
                bool terrain = _tile(layer, index % nav.Width, index / nav.Width)?.IsWalkable() == true;
                int owner = _owners[layer][index];
                bool bridge = owner != EmptyOwner && (int)_snapshots[owner].Info.Type == 34 &&
                    _snapshots[owner].Active && _snapshots[owner].NonBlocking;
                walkability[index] = terrain || bridge;
                addedFloor |= bridge && !terrain;
            }
            return addedFloor ? walkability : null;
        }

        // The caller owns ctype filtering and camera-center ordering. This
        // query uses raw collision bounds, never enlarged navigation footprints.
        internal bool TryGetInvestigationRayHit(int sceneObjectId, Ray unityRay, out Vector3 centerUnity)
        {
            centerUnity = default;
            int index = Array.FindIndex(_authored, info => info.Id == sceneObjectId);
            return index >= 0 && TryGetInvestigationRayHitAt(index, unityRay, out centerUnity);
        }

        internal ReadOnlySpan<ScnObjectInfo> InvestigationObjects => _authored;

        internal bool TryGetInvestigationRayHitAt(int index, Ray unityRay, out Vector3 centerUnity)
        {
            centerUnity = default;
            ObjectSnapshot state = _snapshots[index];
            if (!state.Active || state.Info.Times == 0)
                return false;
            if (_bounds(state.Info, state.ModelPath) is not { } raw)
            {
                _unsupportedObjects.Add(state.Info.Id);
                return false;
            }
            var nativeRay = new Ray(ToVector(unityRay.origin.ToGameBoxPosition()),
                ToVector(unityRay.direction.ToGameBoxPosition(1f)));
            bool hit;
            if ((int)state.Info.Type is 20 or 27)
            {
                // These two branches use the SCN world AABB directly in
                // SceneObj::IsCollideRay; object pose is deliberately ignored.
                hit = NativeRayIntersection.HitAabb(nativeRay,
                    ToVector(state.Info.GameBoxBoundsMin), ToVector(state.Info.GameBoxBoundsMax));
            }
            else
                hit = NativeRayIntersection.HitObb(nativeRay, raw.Size,
                    Matrix4x4.Translate(state.Position) * state.Rotation * raw.Transform);
            if (hit)
                centerUnity = new GameBoxVector3(state.Position.x, state.Position.y, state.Position.z).ToUnityPosition();
            return hit;
        }

        // Scene.GetTileHeight returns the ground plane; Role.UpdateRenderPos
        // owns its separate +1 GB render offset, so this method never adds it.
        internal float GetGroundHeight(int layer, Vector3 unityPosition)
        {
            if (layer < 0 || layer >= _layers.Length)
                return 0f;
            Vector2Int point = WorldToTile(ToVector(unityPosition.ToGameBoxPosition()), _layers[layer]);
            TryGetHeight(layer, point.x, point.y, out float height);
            return height.ToUnityYPosition();
        }

        internal bool TryGetHeight(int layer, int x, int y, out float height)
        {
            height = 0f;
            if (!Inside(layer, x, y) || _tile(layer, x, y) is not { } tile)
                return false;
            height = tile.GameBoxYPosition;
            int owner = _owners[layer][x + y * _layers[layer].Width];
            if (owner == EmptyOwner || !_snapshots[owner].Active)
                return true;
            ObjectSnapshot state = _snapshots[owner];
            switch ((int)state.Info.Type)
            {
                case 5:
                case 7:
                case 19:
                case 33:
                case 38:
                case 40:
                    height = state.Position.y;
                    break;
                case 11 when Parameter(state.Info, 0) == 1:
                    if (_bounds(state.Info, state.ModelPath) is { } raw)
                    {
                        float top = state.Position.y + raw.Size.y;
                        // Source and shipped PAL3 both shadow the tile-y
                        // parameter with box-top height before GetIndex(x,y).
                        // Preserve a valid wrong row, but never emulate an
                        // out-of-range native memory read with invented height.
                        int row = (int)top;
                        if (!Inside(layer, x, row) || _tile(layer, x, row) is not { } boxTile)
                        {
                            height = float.NaN;
                            return false;
                        }
                        height = boxTile.DistanceToNearestObstacle >= 2 ? Math.Max(top, boxTile.GameBoxYPosition) : top;
                    }
                    break;
                case 22:
                case 34:
                case 37:
                    height = tile.DistanceToNearestObstacle >= 2 ? Math.Max(state.Position.y, height) : state.Position.y;
                    break;
                case 29:
                    height = state.Position.y + 24f;
                    break;
            }
            return true;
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
            WriteFootprint(cleared, EmptyOwner);
            var filled = new Footprint(newLayer);
            FillModel(filled, projected);
            WriteFootprint(filled, index);
            _footprints[index] = filled;
            _snapshots[index] = current;
            // An explicit special-state fill must not release a still pending
            // Common9 clear phase; both native state machines can coexist.
            if (_placementModes[index] != PlacementMode.CommonSuppressed)
                _placementModes[index] = PlacementMode.CommonOwned;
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
            _snapshots[index] = _capture(index);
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
            var drift = new HashSet<int>();
            foreach (int objectId in driftObjectIds)
            {
                int index = Array.FindIndex(_authored, info => info.Id == objectId);
                if (index >= 0)
                    drift.Add(index);
            }
            for (int layer = 0; layer < _owners.Length; layer++)
                Array.Copy(saved.Owners[layer], _owners[layer], _owners[layer].Length);
            foreach (CellMutation mutation in saved.Mutations)
                if (!drift.Contains(mutation.Writer))
                {
                    _owners[mutation.Layer][mutation.At] = mutation.Value;
                }
            foreach (int index in drift)
            {
                _footprints[index] = saved.Footprints[index];
                _placementModes[index] = saved.Modes[index];
                _poseUpdateDepth[index] = saved.PoseDepth[index];
                _snapshots[index] = _capture(index);
            }
        }

        private void SetOwner(int layer, int at, int owner)
        {
            _owners[layer][at] = owner;
            _checkpoint?.Mutations.Add(new CellMutation(_mutationWriter, layer, at, owner, false));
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
            _snapshots[index] = state;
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
            _snapshots[index] = state;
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
            ObjectSnapshot frozen = MakeSnapshot(info, current, current.Position, current.Rotation);
            return new RecordPreCopyToken(this, index, frozen, effectiveMapLayer);
        }

        private sealed class RecordPreCopyToken
        {
            internal readonly Pal3SceneNavigationMap Owner;
            internal readonly int Index;
            internal readonly ObjectSnapshot Snapshot;
            internal readonly int EffectiveMapLayer;
            internal bool Consumed;

            internal RecordPreCopyToken(Pal3SceneNavigationMap owner, int index, ObjectSnapshot snapshot, int effectiveMapLayer)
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
            _snapshots[index] = current;
        }

        private ObjectSnapshot CreateSnapshot(int index)
        {
            ScnObjectInfo info = _authored[index];
            return new ObjectSnapshot(info, info.InitActive != 0, ToVector(info.GameBoxPosition), NativeRotation(info));
        }

        private static ObjectSnapshot MakeSnapshot(ScnObjectInfo info, ObjectSnapshot current, Vector3 position, Matrix4x4 rotation) =>
            new(info, current.Active, position, rotation, current.ModelPath, current.NonBlocking, current.Fallen, current.CompletedChest);

        private void ApplyCommonFill(int index, ObjectSnapshot state, bool clear, int? effectiveMapLayer = null)
        {
            var footprint = new Footprint(effectiveMapLayer ?? state.Info.LayerIndex);
            if (footprint.Layer >= 0 && footprint.Layer < _layers.Length)
                FillModel(footprint, state);
            WriteFootprint(footprint, clear ? EmptyOwner : index);
            _footprints[index] = footprint;
        }

        internal int GetOwner(int layer, int x, int y) =>
            Inside(layer, x, y) ? _owners[layer][x + y * _layers[layer].Width] : EmptyOwner;

        internal bool TryGetObjectOwnerId(int layer, int x, int y, out int objectId)
        {
            int owner = GetOwner(layer, x, y);
            objectId = owner == EmptyOwner ? -1 : _authored[owner].Id;
            return owner != EmptyOwner;
        }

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

        private static ObjectSnapshot Capture(SceneObject sceneObject, ScnObjectInfo authored)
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
                Quaternion delta = liveRotation * Quaternion.Inverse(
                    new GameBoxVector3(info.GameBoxXRotation, info.GameBoxYRotation, 0f).ToUnityQuaternion());
                Matrix4x4 reflection = Matrix4x4.Scale(new Vector3(-1f, 1f, 1f));
                rotation = reflection * Matrix4x4.Rotate(delta) * reflection * rotation;
            }
            bool? nonBlocking = sceneObject is LiftingPlatformObject platform ? platform.RuntimeNonBlocking : null;
            if (sceneObject is StaticOrAnimatedObject { UsesNativeType17: true })
                nonBlocking = info.IsNonBlocking != 0;
            if ((int)info.Type == 19 && entity != null && !entity.IsNullOrDisposed())
                nonBlocking = entity.GetComponent<StandingPlatformController>() != null;
            bool fallen = (int)info.Type == 36 && info.GameBoxPosition != authored.GameBoxPosition;
            if (fallen)
                nonBlocking = false;
            if ((int)info.Type == 37 && sceneObject != null)
                nonBlocking = modelPath?.EndsWith("2.pol", StringComparison.OrdinalIgnoreCase) != true;
            return new ObjectSnapshot(info, sceneObject?.IsActivated ?? info.InitActive != 0,
                position, rotation, modelPath, nonBlocking, fallen,
                sceneObject is RareChestObject { Pal3ChestCompleted: true } or ChestObject { RewardCollected: true });
        }

        internal readonly struct ObjectSnapshot
        {
            internal readonly ScnObjectInfo Info;
            internal readonly bool Active;
            internal readonly Vector3 Position;
            internal readonly Matrix4x4 Rotation;
            internal readonly string ModelPath;
            internal readonly bool NonBlocking;
            internal readonly bool Fallen;
            internal readonly bool CompletedChest;

            internal ObjectSnapshot(ScnObjectInfo info, bool active, Vector3 position,
                Matrix4x4 rotation, string modelPath = null, bool? nonBlocking = null, bool fallen = false, bool completedChest = false)
            {
                Info = info;
                Active = active;
                Position = position;
                Rotation = rotation;
                ModelPath = modelPath;
                NonBlocking = nonBlocking ?? InitialNonBlocking(info);
                Fallen = fallen;
                CompletedChest = completedChest;
            }
        }

        internal readonly struct NativeObb
        {
            internal readonly Vector3 Size;
            internal readonly Matrix4x4 Transform;

            internal NativeObb(Vector3 size, Matrix4x4 transform)
            {
                Size = size;
                Transform = transform;
            }
        }

        private sealed class Footprint
        {
            internal readonly int Layer;
            internal readonly HashSet<int> Tiles = new();

            internal Footprint(int layer)
            {
                Layer = layer;
            }
        }

        // SceneObj::Update 2375..2387 changes type17's floating renderY or
        // rotation without FillMapRect. Only explicit native writers may move
        // its ownership, including after a flag-only restore or Common fill.
        private static bool HasQueryOnlyIdlePose(ScnObjectInfo info) =>
            (int)info.Type == 17 && Parameter(info, 2) is 1 or 2;

        private static bool SameGeometry(ObjectSnapshot a, ObjectSnapshot b) =>
            a.Info.LayerIndex == b.Info.LayerIndex && a.Position == b.Position && a.Rotation == b.Rotation &&
            a.CompletedChest == b.CompletedChest && a.Fallen == b.Fallen && a.ModelPath == b.ModelPath && a.Info.Type == b.Info.Type && a.Info.Name == b.Info.Name &&
            SameRect(a.Info.TileMapTriggerRect, b.Info.TileMapTriggerRect);

        private static bool SameRect(GameBoxRect a, GameBoxRect b) =>
            a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

        private bool Inside(int layer, int x, int y) => layer >= 0 && layer < _layers.Length &&
            x >= 0 && y >= 0 && x < _layers[layer].Width && y < _layers[layer].Height;

        private static Vector3 ToVector(GameBoxVector3 value) => new(value.X, value.Y, value.Z);

        // Native uses row vectors: GetCollideOBB RightMultiply(X), then Y.
        internal static Matrix4x4 NativeRotation(ScnObjectInfo info) =>
            AxisRotation(info.GameBoxYRotation, 1) * AxisRotation(info.GameBoxXRotation, 0);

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

        // SceneObj::OnCreateMap overwrites the raw SCN cango values.
        private static bool InitialNonBlocking(ScnObjectInfo info) => (int)info.Type switch
        {
            5 or 7 or 29 or 33 or 34 or 36 or 38 or 40 => true,
            1 or 2 or 8 or 12 or 16 or 19 or 26 or 41 or 42 => false,
            11 => Parameter(info, 0) == 1,
            17 or 25 => Parameter(info, 0) != 0,
            22 => Parameter(info, 3) != 0,
            23 => Parameter(info, 0) == 1 && info.SwitchState != 0,
            28 when Parameter(info, 0) == 1 => info.SwitchState != 0,
            30 => info.SwitchState != 0,
            _ => info.IsNonBlocking != 0
        };

        // PAL3 _ObjCollideType, scenedata.cpp:149. Serialized TriggerType is
        // not the dispatch table used by the original SceneMapObj::Create.
        private static bool UsesTriggerRect(ScnObjectInfo info) => (int)info.Type is
            0 or 1 or 2 or 3 or 4 or 5 or 6 or 13 or 14 or 29 or 32 or 33 or 35 or 36 or 37 or 38 or 39 or 44;

        private Footprint BuildFootprint(ObjectSnapshot state)
        {
            var result = new Footprint(state.Info.LayerIndex);
            if (result.Layer < 0 || result.Layer >= _layers.Length || state.Info.Name == "+3")
                return result;
            int type = (int)state.Info.Type;
            bool fill = type is 1 or 2 or 5 or 7 or 8 or 11 or 12 or 13 or 16 or 17 or 19 or
                22 or 23 or 26 or 29 or 30 or 33 or 34 or 37 or 38 or 40 or 41 or 42 ||
                type == 25 && Parameter(state.Info, 0) == 0 || type == 28 && Parameter(state.Info, 0) == 1;
            fill |= type == 36 && state.Fallen;
            if (fill)
                FillModel(result, state);
            bool handled = type is 1 or 2 or 8 or 11 or 12 or 13 or 16 or 17 or 19 or 22 or 23 or
                24 or 25 or 26 or 28 or 29 or 30 or 31 or 33 or 34 or 37 or 38 or 40 or 41 or 42;
            // Types 5/7 intentionally fall through after FillMapRect in native.
            if (!handled && !(type == 36 && state.Fallen) && UsesTriggerRect(state.Info))
                AddRect(result.Tiles, state.Info.TileMapTriggerRect, _layers[result.Layer]);
            return result;
        }

        private void FillModel(Footprint result, ObjectSnapshot state)
        {
            // Type 26/41 OnLoad clears its footprint without hiding the mesh.
            if (state.CompletedChest)
                return;
            ScnObjectInfo info = state.Info;
            int type = (int)info.Type;
            NavLayer projection = _layers[info.LayerIndex];
            if (string.Equals(info.Name, "g01.cvd", StringComparison.OrdinalIgnoreCase))
                return;
            if (_bounds(info, state.ModelPath) is not { } raw)
            {
                _unsupportedObjects.Add(info.Id);
                return;
            }
            Vector3 size = AdjustSize(raw.Size, info);
            Matrix4x4 transform = Matrix4x4.Translate(state.Position) * state.Rotation * raw.Transform;
            var box = new NativeObb(size, transform);
            if (type is 37 or 38 or 42)
            {
                int radius = Math.Min((int)(size.x / TileSize), (int)(size.z / TileSize)) / 2;
                if (type == 38)
                    radius++;
                if (type == 42)
                    radius = 3;
                AddCircle(result.Tiles, WorldToTile(transform.MultiplyPoint3x4(Vector3.zero),
                    projection), radius, _layers[result.Layer]);
            }
            else if (type == 11 || _patch.UseAxisAlignedFootprint(info.Type))
                AddRect(result.Tiles, ProjectAabb(box, projection), _layers[result.Layer]);
            else
                AddObb(result.Tiles, box, _layers[result.Layer], projection);
        }

        internal static Vector3 AdjustSize(Vector3 size, ScnObjectInfo info)
        {
            switch ((int)info.Type)
            {
                case 29:
                case 33:
                    size.x -= 1.5f * TileSize;
                    size.z -= 1.5f * TileSize;
                    break;
                case 7:
                case 22:
                case 34:
                    float major = (int)info.Type == 7 ? 4.5f : 1.5f;
                    float minor = (int)info.Type == 7 ? 2.5f : 1.5f;
                    if (size.x > size.z)
                    {
                        size.x += major * TileSize;
                        size.z -= minor * TileSize;
                    }
                    else
                    {
                        size.x -= minor * TileSize;
                        size.z += major * TileSize;
                    }
                    break;
                case 11 when Parameter(info, 0) == 1:
                case 5:
                case 23:
                    size.x += 2.5f * TileSize;
                    size.z += 2.5f * TileSize;
                    break;
                case 11:
                case 26:
                    break;
                case 19:
                    size.x -= 3.5f * TileSize;
                    size.z += 1.5f * TileSize;
                    break;
                default:
                    size.x += 1.5f * TileSize;
                    size.z += 1.5f * TileSize;
                    break;
            }
            return size;
        }

        private void WriteFootprint(Footprint footprint, int owner)
        {
            if (footprint == null)
                return;
            foreach (int at in footprint.Tiles)
                SetOwner(footprint.Layer, at, owner);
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
            private readonly Func<string, byte[]> _readBytes;
            private readonly ScnSceneInfo _scene;
            private readonly Dictionary<string, NativeObb?> _cache = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> _authoredPaths = new(StringComparer.Ordinal);

            public ModelBounds(GameResourceProvider resources, ICpkFileSystem files, ScnSceneInfo scene)
            {
                _exists = resources.FileExists;
                _readPol = path => resources.GetGameResourceFile<PolFile>(path);
                _readCvd = path => resources.GetGameResourceFile<CvdFile>(path);
                _readBytes = files.ReadAllBytes;
                _scene = scene;
            }

            internal ModelBounds(ICpkFileSystem files, ScnSceneInfo scene, int codepage)
            {
                _exists = path => files.FileExists(path, out _);
                _readBytes = files.ReadAllBytes;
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
                _scene = scene;
            }

            public NativeObb? Get(ScnObjectInfo info, string modelPath)
            {
                if (TryGetFixedBounds(info, out NativeObb fixedBounds))
                    return fixedBounds;
                return Load(string.IsNullOrEmpty(modelPath) ? PathFor(info) : modelPath);
            }

            private string PathFor(ScnObjectInfo info)
            {
                if (string.IsNullOrEmpty(info.Name) || info.Name.StartsWith('+'))
                    return string.Empty;
                // Pointer hover can query the same authored model every frame.
                // Explicit runtime model paths still bypass this scene-local lookup.
                string name = info.Name;
                if (_authoredPaths.TryGetValue(name, out string path))
                    return path;
                path = name.StartsWith('_') ? FileConstants.GetGameObjectModelFileVirtualPath(_scene, name) :
                    name.Contains('.') ? FileConstants.GetGameObjectModelFileVirtualPath(name) :
                    FileConstants.GetGameItemModelFileVirtualPath(name);
                _authoredPaths.Add(name, path);
                return path;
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
                        result = FromCvd(_readCvd(path), _readBytes(path));
                }
                _cache[path] = result;
                return result;
            }
        }

        internal static bool TryGetFixedBounds(ScnObjectInfo info, out NativeObb bounds)
        {
            if ((int)info.Type is 20 or 27)
            {
                Vector3 min = ToVector(info.GameBoxBoundsMin);
                Vector3 max = ToVector(info.GameBoxBoundsMax);
                bounds = new NativeObb(max - min, Matrix4x4.Translate((max + min) * 0.5f));
                return true;
            }
            if (!string.IsNullOrEmpty(info.Name) && info.Name.StartsWith('+') &&
                int.TryParse(info.Name.AsSpan(1), out int effect))
            {
                switch (effect)
                {
                    case 0:
                        bounds = new NativeObb(new Vector3(60f, 48f, 48f), Matrix4x4.Translate(new Vector3(0f, 40f, 0f)));
                        return true;
                    case 1:
                        bounds = new NativeObb(new Vector3(40f, 60f, 40f), Matrix4x4.identity);
                        return true;
                    case 2:
                        bounds = new NativeObb(new Vector3(48f, 60f, 48f), Matrix4x4.identity);
                        return true;
                    case 3:
                        // MXFire::GetOBB zeroes the whole native box. OnCreateMap
                        // skips +3, but an explicit Common Fill still calls it.
                        bounds = new NativeObb(Vector3.zero, Matrix4x4.zero);
                        return true;
                    case 4:
                        // MXCEft inherits MeshFx::GetOBB's identity/zero box.
                        // FillMapRect still applies its ordinary 18 GB expansion.
                        bounds = new NativeObb(Vector3.zero, Matrix4x4.identity);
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
                    throw new InvalidDataException("Native scene ownership requires a CVD pose at time zero.");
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
