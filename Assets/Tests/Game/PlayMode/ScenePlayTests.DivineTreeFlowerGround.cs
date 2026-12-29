// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using Data;
    using UI;
    using GamePlay;
    using GameSystems.Team;
    using Engine.Extensions;
    using State;
    using Scene;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
        private static int ClearPal3RewardSubstates(byte[] bytes)
        {
            // pal01.arc contains claimed pickups and chests (revision 8).
            // Clear only their SubObj.state in a private copy, so the flower
            // flag can still independently exercise revisions 4 and 5.
            const int recordSize = 0x290;
            int rareChest = -1;
            int offset = BitConverter.ToInt32(bytes, 0xA4);
            int scenes = BitConverter.ToInt32(bytes, offset);
            offset += sizeof(int);
            for (int i = 0; i < scenes; i++)
            {
                offset += 0x84;
                int objects = BitConverter.ToInt32(bytes, offset);
                offset += sizeof(int);
                for (int j = 0; j < objects; j++, offset += recordSize)
                {
                    var type = (SceneObjectType)bytes[offset + 0x48];
                    if (type == SceneObjectType.RareChest && bytes[offset + 1] == 1)
                        rareChest = offset;
                    if (type is SceneObjectType.Collectable or SceneObjectType.Chest)
                        bytes[offset + recordSize - 8] = 0;
                }

                int monsters = BitConverter.ToInt32(bytes, offset);
                offset += sizeof(int) + monsters * 2;
            }
            Assert.That(offset, Is.EqualTo(BitConverter.ToInt32(bytes, 0xA8)));
            return rareChest;
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OriginalClosedDivineTreeFlowersSurviveResaveUntilTheMasterIsLoaded()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var resources = Get<GameResourceProvider>();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            bool Valid(GameSaveSnapshot save) => (bool)Call(saves, "ValidateSnapshot", save);
            string path = Path.GetFullPath(Path.Combine(resources.DataRoot, "..", "..", "others", "游戏存档",
                GameSaveSnapshot.CurrentGame, "save", "pal01.arc"));
            if (!File.Exists(path))
                Assert.Ignore("Requires local original archive pal01.arc");

            byte[] bytes = File.ReadAllBytes(path);
            int misc = BitConverter.ToInt32(bytes, 0xAC);
            bytes[misc + 8] = 1;
            var claimed = OriginalSaveImporter.Read(bytes, resources, Get<PlayerProgressManager>());
            Assert.That(claimed.World.Any(item => item.State.RewardCollected), Is.True);
            Assert.That(claimed.OriginalImportRevision, Is.EqualTo(OriginalSaveImporter.ImportRevision));

            byte[] flowerOnly = (byte[])bytes.Clone();
            int rareChest = ClearPal3RewardSubstates(flowerOnly);
            var unchanged = OriginalSaveImporter.Read(flowerOnly, resources, Get<PlayerProgressManager>());
            Assert.That(unchanged.World.Any(item => item.State.RewardCollected), Is.False);
            Assert.That(unchanged.OriginalImportRevision, Is.EqualTo(4), "Keep unchanged imports deduplicated.");
            // Hidden and unopened used to look like a completed rare chest.
            Assert.That(rareChest, Is.GreaterThan(0));
            var hidden = (byte[])flowerOnly.Clone();
            hidden[rareChest + 1] = 0;
            hidden[rareChest + 0x290 - 8] = 0;
            var hiddenChest = OriginalSaveImporter.Read(hidden, resources, Get<PlayerProgressManager>());
            Assert.That(hiddenChest.OriginalImportRevision, Is.EqualTo(OriginalSaveImporter.IndependentStateImportRevision));
            Assert.That(hiddenChest.World.Any(row => row.State.RareChestCompleted == false && row.State.IsActivated == false), Is.True);
            // An old completed chest with an explicit 85 flag cannot be
            // disambiguated by ResolveLegacyRareChest. Allow the ARC to repair it.
            var scripted = (byte[])flowerOnly.Clone();
            scripted[rareChest + 0x290 - 8] = 1;
            BitConverter.GetBytes(1u).CopyTo(scripted, rareChest + 0x194);
            var scriptedChest = OriginalSaveImporter.Read(scripted, resources, Get<PlayerProgressManager>());
            Assert.That(scriptedChest.World.Any(row => row.State is
            { RareChestCompleted: true, IsActivated: null, ScriptActivated: 1 }), Is.True);
            Assert.That(scriptedChest.OriginalImportRevision, Is.EqualTo(OriginalSaveImporter.IndependentStateImportRevision));
            flowerOnly[misc + 8] = 0;
            var closed = OriginalSaveImporter.Read(flowerOnly, resources, Get<PlayerProgressManager>());
            Assert.That(closed.OriginalImportRevision, Is.EqualTo(OriginalSaveImporter.MechanismImportRevision));

            bytes[misc + 8] = 0;
            var original = OriginalSaveImporter.Read(bytes, resources, Get<PlayerProgressManager>());
            var document = saves.OpenEditorDocumentAsync(bytes, null, "pal01.arc", () => true);
            while (!document.IsCompleted)
                yield return null;

            var edited = document.GetAwaiter().GetResult();
            Assert.That(original.OriginalImportRevision, Is.EqualTo(OriginalSaveImporter.ImportRevision));
            Assert.That(edited.OriginalImportRevision, Is.Zero);
            foreach (var imported in new[] { original, edited })
            {
                var save = imported;
                for (int pass = 0; pass < 2; pass++)
                {
                    Assert.That(slots.Write(99, save, Valid), Is.True);
                    Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                        Get<MainMenu>().HideMenu, out bool changed), Is.True);
                    Assert.That(changed, Is.False);
                    yield return Wait(() => !saves.IsRestoring, "restore the native flower state");
                    // First arrive by transition, then reload directly into the flower room.
                    var room = pass == 0 ? SceneStorageLoad("m16", "5") : Get<SceneManager>().GetCurrentScene();
                    var flower = room.GetSceneObject(11);
                    save = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                    Assert.That(save.NativeDivineTreeFlowersOpen, Is.False);
                    Assert.That(save.World.Any(o => o.City == "m16" && o.Scene == "4" && o.Id == 22), Is.False);
                    Assert.That(flower.GetGameEntity().GetComponent<StandingPlatformController>(), Is.Null,
                        "The closed native flower must not provide a standing platform.");
                    SceneStorageLoad("m16", "4");
                    Assert.That(Get<SceneStateManager>().NativeDivineTreeFlowersOpen, Is.Null);
                    flower = SceneStorageLoad("m16", "5").GetSceneObject(11);
                    Assert.That(flower.GetGameEntity().GetComponent<StandingPlatformController>(), Is.Not.Null);
                }
            }

            SceneStorageLoad("m16", "4");
            var masterRoom = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            masterRoom.NativeDivineTreeFlowersOpen = false;
            Assert.That(slots.Write(99, masterRoom, Valid), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                Get<MainMenu>().HideMenu, out bool recovered), Is.True);
            Assert.That(recovered, Is.False);
            yield return Wait(() => !saves.IsRestoring, "restore the master switch room");
            Assert.That(Get<SceneStateManager>().NativeDivineTreeFlowersOpen, Is.Null);
            Assert.That(Get<SceneStateManager>().DivineTreeFlowersOpen, Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeSecondFloorBranchRequiresFourthFloorSwitch()
        {
            yield return BootAndEnter();
            for (int visit = 0; visit < 3; visit++)
            {
                int state = visit % 2;
                if (visit > 0)
                {
                    GameScene fourth = SceneStorageLoad("m16", "4");
                    var master = fourth.GetSceneObject(22);
                    yield return master.InteractAsync(new InteractionContext
                    {
                        CurrentScene = fourth,
                        InitObjectId = 22,
                        PlayerActorGameEntity = fourth.GetActorGameEntity(0)
                    });
                    Assert.That(master.ObjectInfo.SwitchState, Is.EqualTo(state));
                }

                GameScene scene = SceneStorageLoad("m16", "2");
                Assert.That(scene.GetScriptSwitchState("4", 22), Is.EqualTo(state));
                var map = scene.GetTilemap();
                var actor = scene.GetActorGameEntity(0);
                actor.Transform.Position = map.GetWorldPosition(new Vector2Int(52, 207), 0);
                Assert.That(Get<Script.ScriptManager>().AddScript(1502), Is.True);
                yield return Wait(() => scene.GetSceneObject(6).IsActivated == (state == 0) &&
                    scene.GetSceneObject(27).IsActivated == (state == 1), "second floor flower selection");

                var chest = map.GetWorldPosition(new Vector2Int(51, 181), 0);
                Assert.That(map.AppendStairRoute(0, actor.Transform.Position, chest, scene.MaxWalkingStep,
                    new List<Vector3>()), Is.EqualTo(state == 1), $"Route to chest with fourth floor switch {state}");
                Assert.That(WalkDivineTreeBranch(scene, (42, 192), (42, 188), (42, 187), (44, 186)), Is.EqualTo(state == 1),
                    $"Fourth floor switch {state}");
                if (state == 1)
                    Assert.That(WalkFromPetalsToChest(scene), Is.True);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeSecondFloorOldSaveCanReturnWithoutOpeningTheShortcut()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = SceneStorageLoad("m16", "2");
            // Recreate the position a pre-fix save could contain on the chest side.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 51, 181));
            var scripts = Get<Script.ScriptManager>();
            Assert.That(scripts.AddScript(1502), Is.True);
            yield return Wait(() => scene.GetSceneObject(6).IsActivated && !scene.GetSceneObject(27).IsActivated &&
                scripts.GetNumberOfRunningScripts() == 0, "closed branch");

            var saves = Get<State.SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "restore the chest-side save");
            scene = Get<SceneManager>().GetCurrentScene();
            var moves = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Assert.That(scene.GetSceneObject(6).IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(27).IsActivated, Is.False);
            Assert.That(moves.GetTilePosition(), Is.EqualTo(new Vector2Int(51, 181)));
            Assert.That(WalkDivineTreeBranch(scene, (48, 183), (46, 184), (46, 185), (44, 186)), Is.True);
            Assert.That(WalkFromPetalsToChest(scene), Is.False,
                "A save under the petals must not allow walking back to the chest.");
            Assert.That(WalkDivineTreeBranch(scene, (44, 186), (42, 187), (42, 188), (42, 192), (52, 207)), Is.True);
            Assert.That(scene.GetScriptSwitchState("4", 22), Is.Zero);
            Assert.That(WalkDivineTreeBranch(scene, (42, 192), (42, 188), (42, 187), (44, 186)), Is.False);
        }

        private static bool WalkFromPetalsToChest(GameScene scene) =>
            WalkDivineTreeBranch(scene, (46, 185), (46, 184), (48, 183), (51, 181));

        private static bool WalkDivineTreeBranch(GameScene scene, params (int x, int y)[] path)
        {
            var actor = scene.GetActorGameEntity(0);
            var moves = actor.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            foreach (var (x, y) in path)
            {
                Vector3 target = map.GetWorldPosition(new Vector2Int(x, y), 0);
                // Follow the bends of the branch. Cutting a wall corner would make a
                // closed-flower assertion pass even if the petals did not block it.
                Assert.That(map.HasDirectWalkingRoute(0, actor.Transform.Position, target), Is.True,
                    $"Invalid branch segment from {moves.GetTilePosition()} to ({x}, {y})");
                MovementResult result = MovementResult.InProgress;
                for (int step = 0; step < 150 && result == MovementResult.InProgress; step++)
                    result = moves.MoveTowards(target, MovementMode.Run, false, .12f, Mathf.PI);
                Assert.That(result, Is.Not.EqualTo(MovementResult.InProgress), $"Timed out approaching ({x}, {y})");
                if (result == MovementResult.Blocked)
                    return false;
            }
            return true;
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeFlowerCannotWalkAcrossBoxCornerVoidOutsideNativeCircle()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "5");
            var flower = scene.GetSceneObject(11) as DivineTreeFlowerObject;
            Assert.That(flower, Is.Not.Null);
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            Assert.That(platform, Is.Not.Null);
            var tilemap = scene.GetTilemap();
            Vector2Int center = tilemap.GetTilePosition(flower.GetGameEntity().Transform.Position, 0);
            Assert.That(center, Is.EqualTo(new Vector2Int(60, 7)));
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Vector3 start = tilemap.GetWorldPosition(new Vector2Int(47, 12), 0);
            start.y = platform.GetPlatformHeight();
            Vector3 goal = tilemap.GetWorldPosition(new Vector2Int(46, 13), 0);
            goal.y = start.y;
            Assert.That(tilemap.TryGetTile(goal, 0, out var goalTile), Is.True);
            Assert.That(goalTile.IsWalkable(), Is.False, "The shortcut must cross actual void NAV.");
            player.Transform.Position = start;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            var entered = ((IEnumerable)Field(movement, "_activeStandingPlatforms")).Cast<object>();
            Assert.That(entered.Any(info => ReferenceEquals(Field(info, "Platform"), platform)), Is.True,
                "The real broad-phase trigger must register the flower through physics.");
            var samples = new List<string> { $"center={center} start={start} goal={goal} platform={platform.GetPlatformHeight()}" };
            bool walkedAcrossVoid = false;
            for (int frame = 0; frame < 20; frame++)
            {
                MovementResult result = movement.MoveTowardsOnCurrentLayer(goal, MovementMode.Walk, 0.08f, Mathf.PI);
                yield return null;
                Vector3 position = player.Transform.Position;
                Vector2Int tile = tilemap.GetTilePosition(position, 0);
                Vector2Int offset = tile - center;
                bool outside = offset.sqrMagnitude > 14 * 14;
                bool isVoid = tilemap.TryGetTile(position, 0, out var info) && !info.IsWalkable();
                samples.Add($"frame={frame} result={result} position={position} tile={tile} radiusSquared={offset.sqrMagnitude} void={isVoid}");
                walkedAcrossVoid |= outside && isVoid;
            }
            movement.CancelMovement();
            WriteFlowerGroundSamples("flower-void-steps.txt", samples);
            ScreenEffectsPlayTests.CaptureCamera(Camera.main, "flower-void-movement");
            Assert.That(walkedAcrossVoid, Is.False, "Actual obstacle-checked movement must reject box-corner void outside the native r14 NAV circle.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeFlowerAllowsInteriorMovementAndClosedFlowerRemovesGround()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "5");
            var flower = scene.GetSceneObject(11) as DivineTreeFlowerObject;
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var tilemap = scene.GetTilemap();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Vector3 start = tilemap.GetWorldPosition(new Vector2Int(47, 12), 0);
            start.y = platform.GetPlatformHeight();
            Vector3 goal = tilemap.GetWorldPosition(new Vector2Int(48, 12), 0);
            goal.y = start.y;
            player.Transform.Position = start;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            for (int frame = 0; frame < 16; frame++)
            {
                movement.MoveTowardsOnCurrentLayer(goal, MovementMode.Walk, 0.08f, Mathf.PI);
                yield return null;
            }
            Assert.That(Vector3.Distance(player.Transform.Position, goal), Is.LessThan(0.02f));
            // A real master switch state refresh disposes the old controller.
            // Its captured footprint must not keep granting ground this frame.
            Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m16", "4", 22, 1));
            scene.RefreshDivineTreeFlowers();
            Vector3 closedGoal = tilemap.GetWorldPosition(new Vector2Int(47, 12), 0);
            closedGoal.y = start.y;
            Vector3 before = player.Transform.Position;
            movement.MoveTowardsOnCurrentLayer(closedGoal, MovementMode.Walk, 0.08f, Mathf.PI);
            Assert.That(player.Transform.Position, Is.EqualTo(before));
            yield return null;
            Assert.That((bool)Call(movement, "IsNearOrOnTopOfPlatform"), Is.False);
            Assert.That(flower.GetGameEntity().GetComponent<StandingPlatformController>(), Is.Null);
            Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m16", "4", 22, 0));
            scene.RefreshDivineTreeFlowers();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeFlowerKeepsOutsideNavHeightAndAllowsEnteringNativeCircle()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "1");
            var flower = scene.GetSceneObject(7) as DivineTreeFlowerObject;
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            var tilemap = scene.GetTilemap();
            var center = tilemap.GetTilePosition(flower.GetGameEntity().Transform.Position, 0);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            (Vector3 start, Vector3 goal) = FlowerNativeNavEntry(scene, flower);
            player.Transform.Position = start;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(Mathf.Abs(player.Transform.Position.y - start.y), Is.LessThan(0.1f),
                "Broad-phase overlap outside the native circle must preserve the ordinary NAV height.");
            Assert.That((bool)Call(movement, "IsNearOrOnTopOfPlatform"), Is.False);
            var samples = new List<string> { $"center={center} start={start} goal={goal}" };
            for (int frame = 0; frame < 20; frame++)
            {
                movement.MoveTowardsOnCurrentLayer(goal, MovementMode.Walk, 0.08f, Mathf.PI);
                yield return null;
                samples.Add($"frame={frame} pos={player.Transform.Position}");
            }
            WriteFlowerGroundSamples("flower-nav-entry.txt", samples);
            Assert.That(Vector3.Distance(player.Transform.Position, goal), Is.LessThan(0.03f));
            Assert.That((bool)Call(movement, "IsNearOrOnTopOfPlatform"), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeFlowerBroadPhaseDoesNotInterceptOutsideNavTapOrPortal()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "1");
            var flower = (DivineTreeFlowerObject)scene.GetSceneObject(7);
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            var (target, _) = FlowerNativeNavEntry(scene, flower);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var gameplay = Get<PlayerGamePlayManager>();
            var camera = Camera.main;
            Vector3 cameraPosition = camera.transform.position;
            Quaternion cameraRotation = camera.transform.rotation;
            object previousTap = Field(gameplay, "_lastInputTapPosition");
            try
            {
                camera.transform.position = target + Vector3.up * 15f;
                camera.transform.rotation = Quaternion.Euler(90, 0, 0);
                Physics.SyncTransforms();
                Vector2 screen = camera.WorldToScreenPoint(target);
                var hits = new (Vector3 point, IGameEntity entity)[10];
                int count = Get<Engine.Services.IPhysicsManager>().CameraRaycastFromScreenPoint(screen, hits);
                Assert.That(hits.Take(count).Any(hit => ReferenceEquals(hit.entity.GetComponent<StandingPlatformController>(), platform)), Is.True,
                    "The actual ray must hit the flower's broad-phase over the outside NAV cell.");
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, (Vector2?)screen);
                Call(gameplay, "MoveToTapPosition", false);
                var points = (Dictionary<int, (Vector3 point, bool isPlatform)>)Field(gameplay, "_validTapPoints");
                Assert.That(points.ContainsKey(0), Is.True, "The underlying real NAV must remain a valid tap destination.");
                var selected = points[0];
                movement.CancelMovement();
                Vector3 beforePortal = player.Transform.Position;
                Call(gameplay, "PortalToTapPosition");
                Vector3 afterPortal = player.Transform.Position;
                WriteFlowerGroundSamples("flower-ray-target.txt", new[]
                {
                    $"target={target} selected={selected.point} isPlatform={selected.isPlatform} hits={count}",
                    $"beforePortal={beforePortal} afterPortal={afterPortal}",
                });
                Assert.That(selected.isPlatform, Is.False, "An excluded broad-phase hit must not steal the underlying NAV tap.");
                Assert.That(selected.point.y, Is.EqualTo(target.y).Within(0.03f));
                Assert.That(afterPortal, Is.EqualTo(beforePortal), "An excluded broad-phase hit must not grant a standing-platform portal destination.");
            }
            finally
            {
                movement.CancelMovement();
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, previousTap);
                camera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreeTiltedFlowerGroundDoesNotFollowBroadPhaseBounds()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "4");
            var flower = (DivineTreeFlowerObject)scene.GetSceneObject(3);
            Assert.That(flower.ObjectInfo.GameBoxXRotation, Is.EqualTo(1f).Within(0.001f));
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            float expectedY = flower.GetGameEntity().Transform.Position.y - 0.05f;
            Assert.That(platform.GetCollider().bounds.max.y, Is.GreaterThan(expectedY + 0.1f),
                "This real tilted flower distinguishes detection-box bounds from authored ground.");
            var tilemap = scene.GetTilemap();
            var center = tilemap.GetTilePosition(flower.GetGameEntity().Transform.Position, 0);
            Vector3 start = default, goal = default;
            bool found = false;
            for (int y = -10; y <= 10 && !found; y++)
                for (int x = -10; x < 10 && !found; x++)
                {
                    var tile = center + new Vector2Int(x, y);
                    var next = tile + Vector2Int.right;
                    if ((tile - center).sqrMagnitude > 100 || (next - center).sqrMagnitude > 100 ||
                        !tilemap.TryGetTile(tile, 0, out var one) || one.IsWalkable() ||
                        !tilemap.TryGetTile(next, 0, out var two) || two.IsWalkable())
                        continue;
                    start = tilemap.GetWorldPosition(tile, 0);
                    goal = tilemap.GetWorldPosition(next, 0);
                    start.y = goal.y = expectedY;
                    found = true;
                }
            Assert.That(found, Is.True);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            player.Transform.Position = start;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            for (int frame = 0; frame < 16; frame++)
            {
                movement.MoveTowardsOnCurrentLayer(goal, MovementMode.Walk, 0.08f, Mathf.PI);
                yield return null;
            }
            Assert.That(Vector3.Distance(player.Transform.Position, goal), Is.LessThan(0.03f));
            Assert.That(player.Transform.Position.y, Is.EqualTo(expectedY).Within(0.01f));
            Assert.That((bool)Call(movement, "IsNearOrOnTopOfPlatform"), Is.True);
        }

        private static (Vector3 Start, Vector3 Goal) FlowerNativeNavEntry(GameScene scene, DivineTreeFlowerObject flower)
        {
            var platform = flower.GetGameEntity().GetComponent<StandingPlatformController>();
            var tilemap = scene.GetTilemap();
            var center = tilemap.GetTilePosition(flower.GetGameEntity().Transform.Position, 0);
            Vector3 start = default, goal = default;
            bool found = false;
            for (int x = center.x - 14; x <= center.x + 14 && !found; x++)
                for (int y = center.y - 14; y <= center.y + 14 && !found; y++)
                {
                    var inside = new Vector2Int(x, y);
                    if ((inside - center).sqrMagnitude > 14 * 14)
                        continue;
                    foreach (var step in new[] { Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down })
                    {
                        var outside = inside + step;
                        if ((outside - center).sqrMagnitude <= 14 * 14 ||
                            !tilemap.TryGetTile(outside, 0, out var tile) || !tile.IsWalkable())
                            continue;
                        start = tilemap.GetWorldPosition(outside, 0);
                        float heightDifference = platform.GetPlatformHeight() - start.y;
                        if (heightDifference < 0.15f || heightDifference > 1.8f)
                            continue;
                        goal = tilemap.GetWorldPosition(inside, 0);
                        goal.y = platform.GetPlatformHeight();
                        found = true;
                        break;
                    }
                }
            Assert.That(found, Is.True, "The actual native bridge must expose a NAV-to-flower boundary.");
            return (start, goal);

        }

        private static void WriteFlowerGroundSamples(string filename, IEnumerable<string> samples)
        {
            string folder = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
            if (string.IsNullOrEmpty(folder))
                return;
            Directory.CreateDirectory(folder);
            File.WriteAllLines(Path.Combine(folder, filename), samples);
        }
    }
}
#endif
