// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Sce;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Data;
    using Engine.Extensions;
    using GamePlay;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class FieldPlayTests : PlayTestBase
    {
        // Opt in via PAL3_INTERACTION_REPORT. This loads scenes without running
        // their entry scripts and records possible positions without granting rewards.
        [UnityTest, Category("LocalGameData"), Timeout(2400000)]
        public IEnumerator AuditInteractionReach()
        {
            string destination = Environment.GetEnvironmentVariable("PAL3_INTERACTION_REPORT");
            if (string.IsNullOrWhiteSpace(destination))
                Assert.Ignore("Set PAL3_INTERACTION_REPORT in the isolated QA project to run the full survey.");
            Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
            string filter = Environment.GetEnvironmentVariable("PAL3_INTERACTION_ROOMS");
            var include = new HashSet<string>((filter ?? "").Split(',').Select(name => name.Trim())
                .Where(name => name.Length > 0), StringComparer.OrdinalIgnoreCase);
            var remaining = new HashSet<string>(include, StringComparer.OrdinalIgnoreCase);
            var failures = new List<string>();
            using var log = new StreamWriter(destination);
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var files = Get<ICpkFileSystem>();
            var paths = files.Search(".scn").Where(p => p.EndsWith(".scn", StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
            Assert.That(paths.Length, Is.Positive);
            int expectedRooms = include.Count == 0 ? paths.Length : include.Count;
            log.WriteLine(JsonConvert.SerializeObject(new
            {
                game = Constants.GameConstants.AppName,
                expectedRooms
            }));
            var entries = InteractionEntrances(files, resources, log, failures);
            int total = 0;
            foreach (string path in paths)
            {
                var parts = path.ToLowerInvariant().Replace('\\', '/').Split('/');
                string file = Path.GetFileNameWithoutExtension(parts[^1]);
#if PAL3
                string city = Path.GetFileNameWithoutExtension(parts[0]);
                string room = file;
#elif PAL3A
                string city = parts[^2];
                string room = file[(city.Length + 1)..];
#endif
                string key = city + "/" + room;
                if (include.Count != 0 && !include.Contains(key))
                    continue;
                remaining.Remove(key);
                total++;
                try
                {
                    var data = resources.GetGameResourceFile<ScnFile>(path);
                    int rewards = data.ObjectInfos.Count(o => o.Type is SceneObjectType.Collectable or SceneObjectType.Chest or SceneObjectType.RareChest);
                    log.WriteLine(JsonConvert.SerializeObject(new
                    {
                        key,
                        path,
                        objects = data.ObjectInfos.Length,
                        rewards,
                        npcIds = data.NpcInfos.Select(npc => (int)npc.Id),
                        model = data.SceneInfo.Model
                    }));
                    GameScene scene;
                    try
                    {
                        scene = Get<SceneManager>().LoadScene(city, room, saveCurrentScene: false);
                    }
                    catch (FileNotFoundException error) when (rewards == 0 && IsUnusedRoomAsset(key, error.Message))
                    {
                        log.WriteLine(JsonConvert.SerializeObject(new
                        {
                            key,
                            unavailable = error.Message
                        }));
                        continue;
                    }
                    Call(Get<ScriptManager>(), "ClearScripts");
                    Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
                    Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                    Physics.SyncTransforms();
                    new InteractionSurvey(scene, key, log, entries).Scan(failures);
                }
                catch (Exception error)
                {
                    failures.Add($"{key}: {error.Message}");
                    log.WriteLine(JsonConvert.SerializeObject(new
                    {
                        key,
                        error = error.Message
                    }));
                }
                log.Flush();
                yield return null;
            }
            foreach (string missing in remaining)
            {
                failures.Add($"Unknown room {missing}");
                log.WriteLine(JsonConvert.SerializeObject(new
                {
                    key = missing,
                    error = "Unknown room"
                }));
            }
            AssertQaAudioMuted();
            log.WriteLine(JsonConvert.SerializeObject(new
            {
                completedRooms = total
            }));
            Assert.That(total, Is.EqualTo(expectedRooms), string.Join(", ", remaining));
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        // These unused SCNs ship without a model or script. An unrelated
        // missing file, even in the same room, must still fail the audit.
        private static bool IsUnusedRoomAsset(string key, string message)
        {
            string asset = key switch
            {
#if PAL3
                "q01/sa" => @"q01.cpk\s\1\s.pol",
                "q09/cn13a" => @"q09.cpk\cn13\1\cn13.pol",
#elif PAL3A
                "m21/1" => @"sce.cpk\sce\m21.sce",
                "q01/1" => @"q01.cpk\1\1.pol",
#endif
                _ => null
            };
            return asset != null && message.Contains($"<{asset}>", StringComparison.OrdinalIgnoreCase);
        }

        // First player placement after a scene load is a possible entrance.
        // Branches, world positions and scripted travel need individual verification.
        private static Dictionary<string, HashSet<Vector2Int>> InteractionEntrances(
            ICpkFileSystem files, GameResourceProvider resources, TextWriter log, List<string> failures)
        {
            var entrances = new Dictionary<string, HashSet<Vector2Int>>(StringComparer.OrdinalIgnoreCase);
            var parser = Get<ISceCommandParser>();
            foreach (string path in files.Search(".sce"))
            {
                string city = Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));
                if (!FileConstants.GetSceneSceFileVirtualPath(city).Equals(path, StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    var script = resources.GetGameResourceFile<SceFile>(path);
                    foreach (var block in script.ScriptBlocks.Values)
                    {
                        using var reader = new SafeBinaryReader(block.ScriptData);
                        string key = null;
                        int layer = 0;
                        while (reader.Position < reader.Length)
                        {
                            switch (parser.ParseNextCommand(reader, script.Codepage, out _))
                            {
                                case SceneLoadCommand load:
                                    key = load.SceneCityName + "/" + load.SceneName;
                                    layer = 0;
                                    break;
                                case ActorSetNavLayerCommand { ActorId: ActorConstants.PlayerActorVirtualID } change:
                                    layer = change.LayerIndex;
                                    break;
                                case ActorSetTilePositionCommand { ActorId: ActorConstants.PlayerActorVirtualID } move when key != null:
                                    string location = key + "/" + layer;
                                    if (!entrances.TryGetValue(location, out var entries))
                                    {
                                        entries = new HashSet<Vector2Int>();
                                        entrances.Add(location, entries);
                                    }
                                    entries.Add(new Vector2Int(move.TileXPosition, move.TileYPosition));
                                    key = null;
                                    break;
                            }
                        }
                    }
                }
                catch (Exception error)
                {
                    failures.Add($"{path}: {error.Message}");
                    log.WriteLine(JsonConvert.SerializeObject(new
                    {
                        script = path,
                        error = error.Message
                    }));
                }
            }
            return entrances;
        }

        private sealed class InteractionSurvey
        {
            private readonly GameScene _scene;
            private readonly Tilemap _tiles;
            private readonly string _key;
            private readonly TextWriter _log;
            private readonly Engine.Core.Abstraction.IGameEntity _player;
            private readonly PlayerGamePlayManager _play = Get<PlayerGamePlayManager>();
            private readonly Vector3 _offset;
            private readonly Dictionary<int, HashSet<Vector2Int>> _blocked = new();
            private readonly List<StandingPlatformController> _decks = new();

            private readonly Dictionary<string, HashSet<Vector2Int>> _entries;
            private readonly Dictionary<(int layer, Vector2Int cell), (int size, bool? connected)> _regions = new();

            // Reverse the same flood fill used by NpcPointerApproachPath.
            // A disconnected component can still have a lift, jump or portal.
            private (int size, bool? connected) Region(int layer, Vector2Int start)
            {
                if (_regions.TryGetValue((layer, start), out var known))
                    return known;

                var grid = _tiles.GetLayer(layer);
                var area = _tiles.GetReachableFormationTiles(start, start, layer, Math.Max(grid.Width, grid.Height),
                    _blocked[layer], includeNarrowSteps: true, checkStepHeight: true);
                bool? connected = _entries.TryGetValue(_key + "/" + layer, out var entries)
                    ? area.Overlaps(entries) : null;
                foreach (var cell in area)
                    _regions[(layer, cell)] = (area.Count, connected);
                return (area.Count, connected);
            }

            internal InteractionSurvey(GameScene scene, string key, TextWriter log, Dictionary<string, HashSet<Vector2Int>> entries)
            {
                _entries = entries;
                _scene = scene;
                _key = key;
                _log = log;
                _tiles = scene.GetTilemap();
                _player = scene.GetActorGameEntity(0);
                _offset = _player.GetComponent<ActorActionController>().GetRendererBounds().center - _player.Transform.Position;
                foreach (var obj in scene.GetSceneObjects())
                {
                    if (!obj.IsActivated)
                        continue;
                    var deck = obj.GetGameEntity().GetComponent<StandingPlatformController>();
                    if (deck != null)
                        _decks.Add(deck);
                }
            }

            internal void Scan(List<string> failures)
            {
                int ordinal = 0;
                foreach (var obj in _scene.GetSceneObjects().ToArray())
                {
                    var info = obj.ObjectInfo;
                    bool active = obj.IsActivated;
                    bool primary = ReferenceEquals(_scene.GetSceneObject(info.Id), obj);
                    bool temporary = false;
                    int layer = info.LayerIndex;
                    var result = new Result();
                    try
                    {
                        bool pickup = obj is CollectableObject or ChestObject or RareChestObject;
                        if (!primary)
                            result.state = "duplicate";
                        else if (!active && !pickup)
                            result.state = "inactive";
                        else
                        {
                            if (!active)
                            {
                                temporary = true;
                                _scene.ActivateSceneObject(info.Id);
                                _regions.Clear();
                                _blocked.Clear();
                            }
                            if (obj.IsActivated)
                                Check(obj, ref layer, result);
                            else
                                result.state = "inactive";
                        }
                    }
                    catch (Exception error)
                    {
                        failures.Add($"{_key} #{info.Id}: {error.Message}");
                        result.state = "error";
                        result.reason = error.Message;
                    }
                    finally
                    {
                        if (temporary && obj.IsActivated)
                        {
                            _scene.DeactivateSceneObject(info.Id);
                            _regions.Clear();
                            _blocked.Clear();
                        }
                    }
                    _log.WriteLine(JsonConvert.SerializeObject(new
                    {
                        key = _key,
                        ordinal,
                        id = info.Id,
                        type = info.Type.ToString(),
                        name = info.Name,
                        active,
                        info.Times,
                        info.Parameters,
                        info.ScriptId,
                        layer,
                        result
                    }));
                    ordinal++;
                }
#if PAL3
                // M09 starts flooded. Check the released soil as a separate
                // state, without applying this shortcut to other mechanisms.
                if (_scene.GetSceneInfo().IsCity("m09"))
                {
                    foreach (var water in _scene.GetSceneObjects().OfType<WaterSurfaceRoadBlockerObject>().Where(o => o.IsActivated).ToArray())
                        _scene.DeactivateSceneObject(water.ObjectInfo.Id);
                    _regions.Clear();
                    _blocked.Clear();
                    foreach (var obj in _scene.GetSceneObjects().Where(o => o.IsActivated && o is (CollectableObject or AutoTriggerObject)))
                    {
                        int floor = obj.ObjectInfo.LayerIndex;
                        var drained = new Result();
                        Check(obj, ref floor, drained);
                        _log.WriteLine(JsonConvert.SerializeObject(new
                        {
                            key = _key,
                            afterDrain = obj.ObjectInfo.Id,
                            drained
                        }));
                    }
                }
#endif
                foreach (var actor in _scene.GetAllActors().Values)
                {
                    if (actor.Info.Type == ActorType.MainActor)
                        continue;
                    var result = new Result();
                    int layer = actor.Info.LayerIndex;
                    if (!actor.IsActive || actor.Info.Type == ActorType.CombatNpc || actor.GetScriptId() == ScriptConstants.InvalidScriptId)
                        result.state = "indirect";
                    else
                    {
                        var entity = _scene.GetActorGameEntity(actor.Id);
                        var controller = entity.GetComponent<ActorController>();
                        var center = controller.GetInteractionCenter();
                        layer = entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
                        var bounds = new Bounds(center, Vector3.zero);
                        Sample(layer, bounds, result, (pos, d) => controller.IsDirectlyInteractable(d) ||
                            PlayerGamePlayManager.CanTalkAcrossCounter(_scene, layer, entity, pos));
                    }
                    _log.WriteLine(JsonConvert.SerializeObject(new
                    {
                        key = _key,
                        actor = actor.Id,
                        type = actor.Info.Type.ToString(),
                        name = actor.Name,
                        active = actor.IsActive,
                        script = actor.GetScriptId(),
                        layer,
                        result
                    }));
                }
            }

            private sealed class Result
            {
                public string state = "indirect";
                public string reason;
                public int count;
                public int x;
                public int y;
                public float? distance;
                public int regionSize;
                public bool? reachesEntrance;
#if PAL3A
                [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
                public Result space;
#endif
            }

            private void Check(SceneObject obj, ref int layer, Result result)
            {
                var info = obj.ObjectInfo;
                if (obj is DoorObject or AutoTriggerObject or PiranhaFlowerObject or JumpableAreaObject)
                {
                    var rect = info.TileMapTriggerRect;
                    if (layer >= _tiles.GetLayerCount() || rect.IsEmpty)
                        return;
                    result.state = "no-contact";
                    var grid = _tiles.GetLayer(layer);
                    for (int x = Math.Max(0, rect.Left); x <= Math.Min(grid.Width - 1, rect.Right); x++)
                    {
                        for (int y = Math.Max(0, rect.Top); y <= Math.Min(grid.Height - 1, rect.Bottom); y++)
                        {
                            var tile = new Vector2Int(x, y);
                            if (!Walkable(layer, tile))
                                continue;
                            Record(tile, layer, null, result);
                            result.state = "contact";
                            return;
                        }
                    }
                    result.reason = $"trigger ({rect.Left},{rect.Top}) to ({rect.Right},{rect.Bottom})";
                    return;
                }
                if (obj is not (CollectableObject or ChestObject or RareChestObject or SavingPointObject or
                    ClimbableObject or InvestigationTriggerObject
#if PAL3
                    or SpecialSwitchObject or SwitchObject or PushableObject or WishPoolObject
#elif PAL3A
                    or ElementSwitchObject or ToggleSwitchObject or ThreePhaseSwitchObject or PaperweightDeskObject
#endif
                    ))
                    return;
                var origin = obj.GetGameEntity().Transform.Position;
                Bounds bounds = PlayerGamePlayManager.PointerInteractionBounds(obj);
                if (obj is SavingPointObject point)
                    layer = point.GetInteractionLayer(_scene);
#if PAL3
                if (obj is CollectableObject && info.Parameters[1] != 1 || obj is ChestObject || info.Type == SceneObjectType.InvestigationTrigger)
                    layer = _tiles.GetStaticObjectLayer(origin, layer);
#endif
                if (layer >= _tiles.GetLayerCount())
                {
                    result.state = "invalid-layer";
                    return;
                }
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
                if (obj is not SavingPointObject &&
#if PAL3
                    obj is not PushableObject &&
#endif
                    !obj.IsDirectlyInteractable(0f))
                {
                    result.state = "locked";
                    return;
                }
                int current = layer;
                bool Accept(Vector3 pos, float distance)
                {
                    _player.Transform.Position = pos;
                    Vector3 forward = origin - pos;
                    forward.y = 0f;
                    if (forward.sqrMagnitude > .00001f)
                        _player.Transform.Forward = forward.normalized;
                    if (obj is SavingPointObject save)
                        return obj.IsDirectlyInteractable(distance) && _play.CanSelectSavingPoint(_scene, save, pos, current);
#if PAL3
                    if (obj is PushableObject box)
                        return distance < 3f && box.CanPushFromPointer(pos);
                    return obj.IsDirectlyInteractable(distance) && _play.CanReachFieldObject(obj, current);
#elif PAL3A
                    if (obj is RareChestObject { UsesNativeChest: true })
                        return obj.TryFindNativeChestApproach(_scene, _player, out _);
                    if (obj is ChestObject { UsesNativeChest: true })
                        return obj.CanInteractNativeChest41FromPointer(_scene, _player);
                    if (obj is ThreePhaseSwitchObject { IsNativeThreePhase: true } mechanism)
                        return mechanism.TryFindNativeApproach(_scene, _player, out _);
                    if (obj is ElementSwitchObject wall && !wall.CanReachFrom(pos))
                        return false;
                    return obj.IsDirectlyInteractable(distance) &&
                        (obj is not ClimbableObject ladder || ladder.IsInInteractionRange(pos, forward));
#endif
                }

                Sample(current, bounds, result, Accept);
#if PAL3A
                // A41 uses a separate horizontal range for Space. Test both
                // input paths before a temporarily enabled chest is removed.
                if (obj is ChestObject { UsesNativeChest: true })
                {
                    result.space = new Result();
                    Sample(current, bounds, result.space, (pos, _) =>
                    {
                        _player.Transform.Position = pos;
                        Vector3 offset = pos - origin;
                        offset.y = 0;
                        return obj.CanInteractNativeChest41FromSpace(_scene, _player, offset.sqrMagnitude);
                    });
                }
#endif
                if (result.state == "no-stance" && obj is ClimbableObject && _tiles.GetLayerCount() > 1)
                {
                    current = 1 - current;
                    Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, current));
                    Sample(current, bounds, result, Accept);
                    layer = current;
                }
                if (result.state == "no-stance")
                {
                    foreach (var deck in _decks)
                    {
                        if (deck.LayerIndex != layer)
                            continue;
                        Sample(layer, bounds, result, Accept, deck);
                        if (result.state == "platform")
                            return;
                    }
                }
            }

            private bool Walkable(int layer, Vector2Int cell)
            {
                if (!_blocked.TryGetValue(layer, out var blocked))
                {
                    blocked = _scene.GetAllActiveActorBlockingTilePositions(layer, new[] { 0 }, _player.GetComponent<ActorActionController>().GetCollider());
                    _tiles.CapturePointerMap(layer, blocked);
                    _blocked.Add(layer, blocked);
                }
                if (blocked.Contains(cell) || !_tiles.TryGetTile(cell, layer, out _))
                    return false;

                var position = _tiles.RoutePosition(cell, layer);
                return float.IsFinite(position.y) && _tiles.HasDirectWalkingRoute(layer, position, position);
            }

            private void Record(Vector2Int cell, int layer, float? distance, Result result)
            {
                result.x = cell.x;
                result.y = cell.y;
                result.distance = distance;
                (result.regionSize, result.reachesEntrance) = Region(layer, cell);
            }

            private void Sample(int layer, Bounds bounds, Result result, Func<Vector3, float, bool> accepts, StandingPlatformController deck = null)
            {
                if (deck == null)
                {
                    result.state = "no-stance";
                    result.distance = null;
                }
                if (layer >= _tiles.GetLayerCount())
                    return;
                var start = _tiles.GetTilePosition(bounds.min, layer);
                var end = _tiles.GetTilePosition(bounds.max, layer);
                var grid = _tiles.GetLayer(layer);
                var cells = new List<(float distance, Vector2Int cell, Vector3 pos)>();
                // Fifteen NAV cells add a nine-unit margin around the entire
                // object, including meshes whose center is off the floor.
                int minX = Math.Max(0, Math.Min(start.x, end.x) - 15);
                int maxX = Math.Min(grid.Width - 1, Math.Max(start.x, end.x) + 15);
                int minY = Math.Max(0, Math.Min(start.y, end.y) - 15);
                int maxY = Math.Min(grid.Height - 1, Math.Max(start.y, end.y) + 15);
                for (int x = minX; x <= maxX; x++)
                {
                    for (int y = minY; y <= maxY; y++)
                    {
                        Vector2Int cell = new(x, y);
                        Vector3 pos;
                        if (deck == null)
                        {
                            if (!Walkable(layer, cell))
                                continue;
                            pos = _tiles.RoutePosition(cell, layer);
                        }
                        else
                        {
                            pos = _tiles.GetWorldPosition(cell, layer);
                            pos.y = deck.GetPlatformHeight();
                            if (!deck.ContainsStandingPoint(pos) || !deck.AllowsStandingAt(pos, layer))
                                continue;
                        }
                        if (!float.IsFinite(pos.y))
                            continue;
                        float d = Mathf.Sqrt(bounds.SqrDistance(pos + _offset));
                        cells.Add((d, cell, pos));
                    }
                }
                cells.Sort((a, b) => a.distance.CompareTo(b.distance));
                if (deck == null)
                    result.count = cells.Count;
                foreach (var (distance, cell, pos) in cells)
                {
                    if (!result.distance.HasValue)
                    {
                        result.distance = distance;
                        result.x = cell.x;
                        result.y = cell.y;
                    }
                    if (result.state == "stance")
                    {
                        var region = Region(layer, cell);
                        if (region.size <= result.regionSize && region.connected != true)
                            continue;
                    }
                    if (!accepts(pos, distance))
                        continue;
                    if (deck != null)
                    {
                        result.state = "platform";
                        result.x = cell.x;
                        result.y = cell.y;
                        result.distance = distance;
                        return;
                    }
                    result.state = "stance";
                    Record(cell, layer, distance, result);
                    if (result.reachesEntrance == true || (result.reachesEntrance == null && result.regionSize >= 10))
                        return;
                }
            }
        }
    }
}
