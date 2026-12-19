// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Dev;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;

    public sealed partial class NativeMenuPlayTests
    {
        private static GameScene LoadSavingPointScene()
        {
#if PAL3
            GameScene scene = Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            GameScene scene = Get<SceneManager>().LoadScene("m01", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            AssertQaAudioMuted();
            return scene;
        }

        private static (SavingPointObject Point, IGameEntity Player) PositionForSavingPoint(GameScene scene,
            float minimum = 7f, float maximum = 10f, System.Func<SavingPointObject, Vector3, bool> accepts = null)
        {
            Tilemap map = scene.GetTilemap();
            var gameplay = Get<PlayerGamePlayManager>();
#if PAL3
            var ordinaryNavigation = new Pal3SceneNavigationMap(scene, Get<Data.GameResourceProvider>());
#endif
            IGameEntity player = scene.GetActorGameEntity(0);
            foreach (var point in scene.GetAllSceneObjects().Values.OfType<SavingPointObject>().Where(value => value.IsActivated))
            {
                int layer = point.ObjectInfo.LayerIndex;
                Vector3 center = point.GetGameEntity().Transform.Position;
                Vector2Int tile = map.GetTilePosition(center, layer);
                for (int dx = -50; dx <= 50; dx++)
                {
                    for (int dy = -50; dy <= 50; dy++)
                    {
                        Vector2Int candidate = tile + new Vector2Int(dx, dy);
                        if (!map.TryGetTile(candidate, layer, out var nav) || nav.DistanceToNearestObstacle <= 1 || nav.IsObstacle)
                            continue;
                        Vector3 position = map.GetWorldPosition(candidate, layer);
                        Vector3 difference = center - position;
                        difference.y = 0;
                        if (difference.magnitude < minimum || difference.magnitude > maximum ||
                            !SavingPointInteractionRules.IsStraightLineClear(candidate, tile,
                                (x, y) => map.TryGetTile(new Vector2Int(x, y), layer, out var step) && step.DistanceToNearestObstacle > 1))
                            continue;
#if PAL3
                        Vector2Int destination = map.GetTilePosition(SavingPointInteractionRules.GetApproachTarget(position, center), layer);
                        if (!SavingPointInteractionRules.IsStraightLineClear(candidate, destination,
                                (x, y) => ordinaryNavigation.CanGoTile(layer, x, y)))
                            continue;
#elif PAL3A
                        if (!gameplay.CanApproachSavingPointOnStraightLine(scene, point, position, layer))
                            continue;
#endif
                        if (accepts != null && !accepts(point, position))
                            continue;
                        Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
                        player.GetComponent<ActorMovementController>().CancelMovement();
                        player.Transform.Position = position;
                        player.Transform.Forward = difference.normalized;
                        Physics.SyncTransforms();
                        return (point, player);
                    }
                }
            }
            Assert.Fail("The actual SCN/NAV must provide a native straight approach candidate.");
            return default;
        }

        private static void StartSavingPointFixture(GameScene scene, SavingPointObject point, IGameEntity player)
        {
            var context = new InteractionContext
            {
                StartedByPlayer = true,
                InitObjectId = point.ObjectInfo.Id,
                CurrentScene = scene,
                PlayerActorGameEntity = player,
            };
            Call(Get<PlayerGamePlayManager>(), "StartInteraction", point.InteractAsync(context));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachLocallyLocksControlWithoutLeavingGameplayAndReleasesBeforeSaving()
        {
            yield return BootAndEnter();
            using var permission = new MazeSavingScope(false);
            GameScene scene = LoadSavingPointScene();
            var (point, player) = PositionForSavingPoint(scene);
            var gameplay = Get<PlayerGamePlayManager>();
            Vector3 start = player.Transform.Position;
            StartSavingPointFixture(scene, point, player);
            Assert.That(gameplay.IsApproachingSavingPoint, Is.True);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(player.GetComponent<ActorController>().IsActive, Is.True);
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
            yield return Wait(() => !gameplay.IsApproachingSavingPoint, "native saving-point approach finishes");
            Assert.That(Get<MainMenu>().IsOpen, Is.True);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            Assert.That(SavingPointInteractionRules.IsWithinFinalDistance(player.Transform.Position,
                point.GetGameEntity().Transform.Position), Is.True);
            Assert.That(player.Transform.Position, Is.Not.EqualTo(start));
            Assert.That(Get<SaveManager>().NativeSystemSaveEnabled, Is.True);
            Assert.That(Get<SaveManager>().CanSave(), Is.True);
            Get<MainMenu>().CloseServiceMenu();
            Assert.That(Get<SaveManager>().NativeSystemSaveEnabled, Is.False, "The saving point's scoped permission ends with the menu.");
            Assert.That(Get<SaveManager>().CanSave(), Is.False, "Closing the save point must restore the default maze restriction.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachResetAndObjectDeactivationCannotPublishALateMenu()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var (point, player) = PositionForSavingPoint(scene);
            var gameplay = Get<PlayerGamePlayManager>();
            StartSavingPointFixture(scene, point, player);
            Assert.That(gameplay.IsApproachingSavingPoint, Is.True);
            point.Deactivate();
            yield return Wait(() => !gameplay.IsApproachingSavingPoint, "hidden point cancels its approach");
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);

            scene = LoadSavingPointScene();
            (point, player) = PositionForSavingPoint(scene);
            StartSavingPointFixture(scene, point, player);
            Assert.That(gameplay.IsApproachingSavingPoint, Is.True);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            yield return null;
            yield return null;
            Assert.That(gameplay.IsApproachingSavingPoint, Is.False);
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachRejectsScriptTriggerAndZeroTimesButNeverConsumesOneTime()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var (point, player) = PositionForSavingPoint(scene, 3f, 4f);
            byte times = point.ObjectInfo.Times;
            try
            {
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(point.ObjectInfo.Id));
                Assert.That(Get<PlayerGamePlayManager>().IsApproachingSavingPoint, Is.False);
                Assert.That(Get<MainMenu>().IsOpen, Is.False);
                var updatedInfo = point.ObjectInfo;
                updatedInfo.Times = 0;
                point.ObjectInfo = updatedInfo;
                StartSavingPointFixture(scene, point, player);
                Assert.That(Get<PlayerGamePlayManager>().IsApproachingSavingPoint, Is.False);
                var updatedInfo2 = point.ObjectInfo;
                updatedInfo2.Times = 1;
                point.ObjectInfo = updatedInfo2;
                for (int repetition = 0; repetition < 2; repetition++)
                {
                    StartSavingPointFixture(scene, point, player);
                    yield return Wait(() => Get<MainMenu>().IsOpen, "finite-times save point remains reusable");
                    Assert.That(point.ObjectInfo.Times, Is.EqualTo(1));
                    Get<MainMenu>().CloseServiceMenu();
                }
            }
            finally
            {
                var updatedInfo3 = point.ObjectInfo;
                updatedInfo3.Times = times;
                point.ObjectInfo = updatedInfo3;
                Get<MainMenu>().CloseServiceMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachBlockedMovementUsesFinalRadiusRatherThanRequiringFortyEight()
        {
            yield return BootAndEnter();
            foreach (bool near in new[] { true, false })
            {
                GameScene scene = LoadSavingPointScene();
                bool AcceptsBlockedRegion(SavingPointObject candidate, Vector3 position)
                {
                    bool blocked = BlockSavingPointApproachRegion(scene, candidate, position, out var original, out _);
                    var tiles = scene.GetTilemap().GetLayer(candidate.ObjectInfo.LayerIndex).Tiles;
                    foreach (var pair in original)
                        tiles[pair.Key] = pair.Value;
                    return blocked;
                }
                var (point, player) = PositionForSavingPoint(scene, near ? 3f : 8f, near ? 4f : 10f, AcceptsBlockedRegion);
                var gameplay = Get<PlayerGamePlayManager>();
                Tilemap map = scene.GetTilemap();
                int layer = point.ObjectInfo.LayerIndex;
                var nav = map.GetLayer(layer);
                var changed = new System.Collections.Generic.Dictionary<int, Core.DataReader.Nav.NavTile>();
                var clock = Engine.Services.GameTimeProvider.Instance;
                System.Func<bool> oldPause = clock.PauseRequested;
                Vector3 initial = player.Transform.Position;
                Vector3 center = point.GetGameEntity().Transform.Position;
                Vector3 target = SavingPointInteractionRules.GetApproachTarget(initial, center);
                float InitialDistance(Vector3 position) => new Vector2(position.x - center.x, position.z - center.z).magnitude * 20f;
                try
                {
                    // Admit against the unchanged real map (including A's
                    // preline). Pause only while installing the obstruction so
                    // the first native destination check cannot run ahead of it.
                    clock.PauseRequested = () => true;
                    StartSavingPointFixture(scene, point, player);
                    Assert.That(gameplay.IsApproachingSavingPoint, Is.True);
                    Assert.That(player.Transform.Position, Is.EqualTo(initial));
                    Assert.That(BlockSavingPointApproachRegion(scene, point, initial, out changed, out string owners), Is.True,
                        "Every possible destination tile on this approach must fail the actual ordinary owner query.");
                    float speed = scene.GetActor(0).GetMovementSpeed(MovementMode.Walk);
                    TestContext.WriteLine($"Blocked fixture near={near}, startGB={InitialDistance(initial):F3}, targetGB={InitialDistance(target):F3}, " +
                        $"walkUnitsPerSecond={speed:F3}, ordinaryOwners={owners}");
                    clock.PauseRequested = oldPause;
                    yield return Wait(() => !gameplay.IsApproachingSavingPoint, "blocked common movement terminates");
                    float actualDelta = (float)Field(clock, "_deltaTime");
                    bool remainsBlocked = BlockSavingPointApproachRegion(scene, point, initial, out _, out string finalOwners);
                    float drift = Vector3.Distance(initial, player.Transform.Position);
                    TestContext.WriteLine($"Blocked result near={near}, finalGB={InitialDistance(player.Transform.Position):F3}, " +
                        $"driftUnits={drift:G9}, rawDelta={actualDelta:F6}, stepUnits={speed * actualDelta:F3}, ordinaryOwners={finalOwners}");
                    Assert.That(remainsBlocked, Is.True, "A dynamic OR owner must not have made this fixture passable during the frame.");
                    Assert.That(drift, Is.LessThanOrEqualTo(.001f),
                        "Allow at most 0.02 GB transform/physics precision drift, far below the native movement and 132 GB gate margins.");
                    Assert.That(Get<MainMenu>().IsOpen, Is.EqualTo(near),
                        "Blocked movement still opens inside 132 GB and rejects outside it.");
                    Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
                }
                finally
                {
                    clock.PauseRequested = oldPause;
                    Call(gameplay, "CancelSavingPointApproach");
                    foreach (var pair in changed)
                        nav.Tiles[pair.Key] = pair.Value;
                    Get<MainMenu>().CloseServiceMenu();
                }
            }
        }

        private static bool BlockSavingPointApproachRegion(GameScene scene, SavingPointObject point, Vector3 position,
            out System.Collections.Generic.Dictionary<int, Core.DataReader.Nav.NavTile> original, out string diagnostic)
        {
            Tilemap map = scene.GetTilemap();
            int layer = point.ObjectInfo.LayerIndex;
            var nav = map.GetLayer(layer);
            Vector2Int start = map.GetTilePosition(position, layer);
            Vector3 targetPosition = SavingPointInteractionRules.GetApproachTarget(position, point.GetGameEntity().Transform.Position);
            Vector2Int target = map.GetTilePosition(targetPosition, layer);
            original = new();
            var ownerDescriptions = new System.Collections.Generic.HashSet<string>();
#if PAL3
            var owners = Get<GameSystems.Minimap.MinimapManager>().GetInteractionNavigationMap(scene);
#elif PAL3A
            var owners = Get<GameSystems.Minimap.MinimapManager>().GetInteractionObjectMap(scene);
#endif
            Assert.That(owners, Is.Not.Null);
            owners.Refresh();
            var info = scene.GetSceneInfo();
            var authored = Get<Data.GameResourceProvider>().GetGameResourceFile<Core.DataReader.Scn.ScnFile>(
                Core.Contract.Constants.FileConstants.GetScnFileVirtualPath(info.CityName, info.SceneName)).ObjectInfos;
            bool allBlocked = true;
            // Native movement tests its next destination, without sweeping
            // intervening tiles. Cover the complete segment and one-tile margin
            // so a large frame cannot legitimately jump a thin 3x3 obstruction.
            for (int x = Mathf.Min(start.x, target.x) - 1; x <= Mathf.Max(start.x, target.x) + 1; x++)
            {
                for (int y = Mathf.Min(start.y, target.y) - 1; y <= Mathf.Max(start.y, target.y) + 1; y++)
                {
                    if (!map.TryGetTile(new Vector2Int(x, y), layer, out var before))
                        continue;
                    int index = x + y * nav.Width;
                    original.Add(index, before);
                    nav.Tiles[index].DistanceToNearestObstacle = 1;
                    int owner = owners.GetOwner(layer, x, y);
#if PAL3
                    bool passable = owners.CanGoTile(layer, x, y);
#elif PAL3A
                    bool passable = owners.CanGoMovementTile(layer, x, y, nav.Tiles[index].DistanceToNearestObstacle);
#endif
                    allBlocked &= !passable;
                    string description = owner < 0 ? "empty" : $"allocation={owner}/id={authored[owner].Id}/type={(int)authored[owner].Type}";
                    ownerDescriptions.Add($"{description}/canGo={passable}");
                }
            }
            diagnostic = $"startTile={start}, targetTile={target}, cells={original.Count}, " + string.Join(";", ownerDescriptions);
            return original.Count != 0 && allBlocked;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachNativeStepChecksItsDestinationWithoutSweepingAThinBlockedTile()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            Tilemap map = scene.GetTilemap();
            float speed = scene.GetActor(0).GetMovementSpeed(MovementMode.Walk);
            const float delta = 1f / 3f;
            float step = speed * delta;
            Vector2Int thinTile = default;
            Vector3 landing = default;
            bool CanGo(int layer, Vector3 position)
            {
                Vector2Int tile = map.GetTilePosition(position, layer);
#if PAL3
                var owners = Get<GameSystems.Minimap.MinimapManager>().GetInteractionNavigationMap(scene);
                owners.Refresh();
                return owners.CanGoTile(layer, tile.x, tile.y);
#elif PAL3A
                var owners = Get<GameSystems.Minimap.MinimapManager>().GetInteractionObjectMap(scene);
                return map.TryGetTile(tile, layer, out var nav) && owners.CanGoMovementTile(layer, tile.x, tile.y, nav.DistanceToNearestObstacle);
#endif
            }
            bool AcceptsThinObstacle(SavingPointObject candidate, Vector3 position)
            {
                int layer = candidate.ObjectInfo.LayerIndex;
                Vector3 target = SavingPointInteractionRules.GetApproachTarget(position, candidate.GetGameEntity().Transform.Position);
                landing = Vector3.MoveTowards(position, target, step);
                thinTile = map.GetTilePosition(Vector3.Lerp(position, landing, .5f), layer);
                if (thinTile == map.GetTilePosition(position, layer) || thinTile == map.GetTilePosition(landing, layer) ||
                    !map.TryGetTile(thinTile, layer, out var before) || !CanGo(layer, landing))
                    return false;
                var nav = map.GetLayer(layer);
                int index = thinTile.x + thinTile.y * nav.Width;
                try
                {
                    nav.Tiles[index].DistanceToNearestObstacle = 1;
                    return !CanGo(layer, map.GetWorldPosition(thinTile, layer)) && CanGo(layer, landing);
                }
                finally
                {
                    nav.Tiles[index] = before;
                }
            }
            var (point, player) = PositionForSavingPoint(scene, 8f, 10f, AcceptsThinObstacle);
            int pointLayer = point.ObjectInfo.LayerIndex;
            var layerData = map.GetLayer(pointLayer);
            int thinIndex = thinTile.x + thinTile.y * layerData.Width;
            var original = layerData.Tiles[thinIndex];
            Vector3 initial = player.Transform.Position;
            var checkedTiles = new System.Collections.Generic.List<Vector2Int>();
            try
            {
                layerData.Tiles[thinIndex].DistanceToNearestObstacle = 1;
                Assert.That(CanGo(pointLayer, map.GetWorldPosition(thinTile, pointLayer)), Is.False);
                Assert.That(CanGo(pointLayer, landing), Is.True);
                System.Func<Vector3, bool> query = position =>
                {
                    checkedTiles.Add(map.GetTilePosition(position, pointLayer));
                    return CanGo(pointLayer, position);
                };
                System.Func<Vector3, float> height = position => map.GetWorldPosition(map.GetTilePosition(position, pointLayer), pointLayer).y;
                Vector3 target = SavingPointInteractionRules.GetApproachTarget(initial, point.GetGameEntity().Transform.Position);
                object result = Call(player.GetComponent<ActorMovementController>(), "MoveTowardsInternal",
                    target, MovementMode.Walk, false, step, 0f, false, query, height, false);
                Assert.That(result.ToString(), Is.EqualTo("InProgress"));
                Assert.That(checkedTiles, Is.EqualTo(new[] { map.GetTilePosition(landing, pointLayer) }),
                    "The native dedicated step evaluates the destination tile, not an interpolated obstacle sweep.");
                Assert.That(Vector2.Distance(new Vector2(player.Transform.Position.x, player.Transform.Position.z),
                    new Vector2(landing.x, landing.z)), Is.LessThan(.0001f));
                TestContext.WriteLine($"Native thin-tile step: delta={delta:F6}, stepUnits={step:F3}, blocked={thinTile}, landing={checkedTiles[0]}");
            }
            finally
            {
                layerData.Tiles[thinIndex] = original;
                player.Transform.Position = initial;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachNativeRayIgnoresNonInvestigableCollidersAndSelectsThePoint()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var (point, player) = PositionForSavingPoint(scene);
            var camera = Camera.main;
            Assert.That(camera, Is.Not.Null);
            Vector3 previous = camera.transform.position;
            Quaternion rotation = camera.transform.rotation;
            var blockers = new System.Collections.Generic.List<GameObject>();
            try
            {
                Vector3 target = point.GetGameEntity().Transform.Position + Vector3.up * .4f;
                camera.transform.position = target + new Vector3(6, 7, -9);
                camera.transform.LookAt(target);
                Vector2 screen = camera.WorldToScreenPoint(target);
                // Native Scene.GetObjSelect tests investigative model OBBs,
                // not arbitrary physics walls. These twelve non-SCN colliders
                // must not become a modern visibility restriction.
                for (int index = 0; index < 12; index++)
                {
                    var blocker = new GameObject("SavePointRayOccluder", typeof(BoxCollider));
                    blocker.transform.position = Vector3.Lerp(camera.transform.position, target, .2f + index * .015f);
                    blocker.GetComponent<BoxCollider>().size = Vector3.one * .3f;
                    blockers.Add(blocker);
                }
                Physics.SyncTransforms();
                Get<PlayerGamePlayManager>().GetType().GetField("_lastInputTapPosition", Members).SetValue(Get<PlayerGamePlayManager>(), screen);
                Call(Get<PlayerGamePlayManager>(), "MoveToTapPosition", false);
                Assert.That(Get<PlayerGamePlayManager>().IsApproachingSavingPoint, Is.True,
                    "Only original investigative OBB candidates participate; arbitrary walls do not hide the point.");
                Pal3.Instance.Execute(new ResetGameStateCommand());
            }
            finally
            {
                foreach (GameObject blocker in blockers)
                    Object.Destroy(blocker);
                camera.transform.SetPositionAndRotation(previous, rotation);
            }
            yield return null;
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachDengyunUpperPointIgnoresLowerTerraceInView()
        {
            yield return BootAndEnter();
            var scene = Get<SceneManager>().LoadScene("m01", "2");
            Call(Get<ScriptManager>(), "ClearScripts");
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            var player = scene.GetActorGameEntity(0);
            player.GetComponent<ActorMovementController>().CancelMovement();
            player.Transform.Position = scene.GetTilemap().GetWorldPosition(new Vector2Int(95, 31), 0);
            var point = (SavingPointObject)scene.GetSceneObject(28);
            player.Transform.Forward = (point.GetGameEntity().Transform.Position - player.Transform.Position).normalized;
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            Physics.SyncTransforms();
            var gameplay = Get<PlayerGamePlayManager>();
            Assert.That(gameplay.CanApproachSavingPointOnStraightLine(scene, point, player.Transform.Position, 0), Is.True);
            object[] selection = { null };
            Assert.That(Call(gameplay, "TrySelectNativeSpaceSavingPoint", selection), Is.True);
            Assert.That(selection[0], Is.SameAs(point));
            Keyboard keyboard = Keyboard.current ?? CreateTestDevice<Keyboard>();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return Wait(() => Get<MainMenu>().IsOpen, "Dengyun upper terrace save point");
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachLaterDistantObjectUsesTheVariantRangeRule()
        {
            yield return BootAndEnter();
#if PAL3
            GameScene scene = Get<SceneManager>().LoadScene("m17", "3");
            var position = new Core.Primitives.GameBoxVector3(241.47247f, .00014379f, -111.7677f);
            var forward = new Core.Primitives.GameBoxVector3(-.991600411f, 0, -.1293391855f);
            const int pointId = 14;
#elif PAL3A
            GameScene scene = Get<SceneManager>().LoadScene("m05", "1");
            var position = new Core.Primitives.GameBoxVector3(-1381.9454f, .00006614573f, 1509.6377f);
            var forward = new Core.Primitives.GameBoxVector3(.0535993159f, 0, -.9985625235f);
            const int pointId = 30;
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            var player = scene.GetActorGameEntity(0);
            player.GetComponent<ActorMovementController>().CancelMovement();
            player.Transform.Position = position.ToUnityPosition();
            player.Transform.Forward = forward.ToUnityPosition(1f).normalized;
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            Physics.SyncTransforms();
            var point = (SavingPointObject)scene.GetSceneObject(pointId);
            Assert.That(point.IsDirectlyInteractable(0), Is.True, "The point itself is within its short geometry range.");
            Assert.That((bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), Is.False);
            // Keep every real SCN object/NPC in place. A later eligible authored
            // object makes native lastD exceed the range despite this near point.
            var gameplay = Get<PlayerGamePlayManager>();
            object[] selection = { null };
            Assert.That(Call(gameplay, "TrySelectNativeSpaceSavingPoint", selection), Is.True);
            var candidates = (System.Collections.Generic.List<SavingPointInteractionRules.SpaceCandidate>)Field(gameplay, "_nativeSpaceCandidates");
            var (nearest, selectedDistance, lastDistance) = SavingPointInteractionRules.FindNativeSpaceCandidate(
                candidates, player.Transform.Position, player.Transform.Forward, 0);
            Assert.That(SavingPointInteractionRules.PassesSavingPointSpaceRange(selectedDistance), Is.True);
            Assert.That(candidates[nearest].Info.Id, Is.EqualTo(pointId));
            Assert.That(SavingPointInteractionRules.PassesSavingPointSpaceRange(lastDistance), Is.False);
            Keyboard keyboard = Keyboard.current ?? CreateTestDevice<Keyboard>();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
#if PAL3
            Assert.That(selection[0], Is.Null);
            yield return null;
            Assert.That(Get<PlayerGamePlayManager>().IsApproachingSavingPoint, Is.False);
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
            Assert.That(point.IsInteracting, Is.False);
#elif PAL3A
            Assert.That(selection[0], Is.SameAs(point));
            yield return Wait(() => Get<MainMenu>().IsOpen, "M05/1 must use the selected nearby point's own distance.");
#endif
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachCombatNpcWinsSpaceSelectionAndRejectsWithoutFallingThrough()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var (point, player) = PositionForSavingPoint(scene, 3f, 4f);
            var gameplay = Get<PlayerGamePlayManager>();
            bool selectedPoint = false;
            for (int angle = 0; angle < 360 && !selectedPoint; angle += 15)
            {
                player.Transform.Forward = Quaternion.Euler(0, angle, 0) * Vector3.forward;
                object[] selection = { null };
                selectedPoint = (bool)Call(gameplay, "TrySelectNativeSpaceSavingPoint", selection) && ReferenceEquals(selection[0], point);
            }
            Assert.That(selectedPoint, Is.True, "Choose a real near-point facing with no later eligible distant object.");
            var enemy = scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc &&
                actor.Info.MonsterIds[0] != 0).OrderBy(actor => actor.Id).First();
            bool wasActive = enemy.IsActive;
            Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
            IGameEntity npc = scene.GetActorGameEntity(enemy.Id);
            Vector3 previous = npc.Transform.Position;
            int previousLayer = npc.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            var camera = Camera.main;
            Vector3 cameraPosition = camera.transform.position;
            Quaternion cameraRotation = camera.transform.rotation;
            try
            {
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(enemy.Id, point.ObjectInfo.LayerIndex));
                npc.Transform.Position = player.Transform.Position + player.Transform.Forward * .5f;
                camera.transform.position = player.Transform.Position + new Vector3(0, 7, -9);
                camera.transform.LookAt(player.Transform.Position + Vector3.up);
                Physics.SyncTransforms();
                object chosen = Call(gameplay, "SelectNativeInteractionActor", new object[] { null });
                Assert.That(chosen, Is.Not.Null);
                Assert.That(((System.ValueTuple<int, IGameEntity>)chosen).Item1, Is.EqualTo(enemy.Id),
                    "Selection must include the real combat NPC before TalkTo rejects its kind.");
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                Assert.That(gameplay.IsApproachingSavingPoint, Is.False);
                Assert.That(Get<MainMenu>().IsOpen, Is.False);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(point.IsInteracting, Is.False);
            }
            finally
            {
                npc.Transform.Position = previous;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(enemy.Id, previousLayer));
                if (!wasActive)
                    Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 0));
                camera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                Physics.SyncTransforms();
            }
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachActiveFlyingCompanionCannotConsumeSpaceOrPointerInvestigation()
        {
            yield return BootAndEnter();
            foreach (bool pointer in new[] { false, true })
            {
                GameScene scene = LoadSavingPointScene();
                var gameplay = Get<PlayerGamePlayManager>();
                IGameEntity player = scene.GetActorGameEntity(0);
                IGameEntity pet = scene.GetActorGameEntity(5);
                Assert.That(pet, Is.Not.Null, "Use the real Factory-created flying companion, not a synthetic actor.");
                var flight = pet.GetComponent<HuaYingController>();
                var controller = pet.GetComponent<ActorController>();
                var action = pet.GetComponent<ActorActionController>();
                Assert.That(flight, Is.Not.Null);
                Assert.That(controller.GetActor().HasColliderAndRigidBody(), Is.False);
                Assert.That(controller.GetActor().GetScriptId(), Is.EqualTo(0),
                    "The genuine companion would consume the old selection without starting a conversation.");
                var geometry = new NativeActorInteractionGeometry(Get<Data.GameResourceProvider>());
                Assert.That(geometry.TryGetBounds(controller.GetActor(), action, false, out var bounds), Is.True,
                    "The installed companion model must supply the raw bounds that previously made it selectable.");
                int oldMode = flight.GetCurrentMode();
                bool oldFollowing = flight.IsFollowingTarget;
                bool oldActive = controller.IsActive;
                Vector3 oldPosition = pet.Transform.Position;
                int oldLayer = pet.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
                var camera = Camera.main;
                Vector3 oldCameraPosition = camera.transform.position;
                Quaternion oldCameraRotation = camera.transform.rotation;
                try
                {
                    Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(2));
                    Pal3.Instance.Execute(new ActorActivateCommand(5, 1));
                    Assert.That(controller.IsActive, Is.True);
                    Assert.That(flight.IsFollowingTarget, Is.False);
                    Vector3 chosenForward = default;
                    Vector3 chosenCameraPosition = default;
                    Quaternion chosenCameraRotation = default;
                    Vector3 chosenPetPosition = default;
                    int rejected = 0;
                    bool AcceptsFormalInvestigation(SavingPointObject candidate, Vector3 position)
                    {
                        Vector3 previous = player.Transform.Position;
                        Vector3 forward = player.Transform.Forward;
                        int layer = player.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
                        Vector3 cameraPosition = camera.transform.position;
                        Quaternion cameraRotation = camera.transform.rotation;
                        try
                        {
                            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, candidate.ObjectInfo.LayerIndex));
                            player.Transform.Position = position;
                            Vector3 target = candidate.GetGameEntity().Transform.Position + Vector3.up * .4f;
                            Vector3 direction = target - position;
                            direction.y = 0;
                            direction.Normalize();
                            camera.transform.position = pointer
                                ? position - direction * 4f + Vector3.up * 2f + Vector3.Cross(Vector3.up, direction) * .3f
                                : target + new Vector3(6, 7, -9);
                            camera.transform.LookAt(target);
                            Ray ray = Get<global::Pal3.Game.Camera.CameraManager>().GetScreenPointRay(camera.WorldToScreenPoint(target));
                            for (int angle = 0; angle < (pointer ? 1 : 360); angle += 15)
                            {
                                player.Transform.Forward = pointer ? direction : Quaternion.Euler(0, angle, 0) * Vector3.forward;
                                if (pointer)
                                {
                                    float distance = Vector3.Dot(position - ray.origin, ray.direction);
                                    Vector3 center = (bounds.Min + bounds.Max) * .5f;
                                    Vector3 offset = new Core.Primitives.GameBoxVector3(center.x, center.y, center.z).ToUnityPosition();
                                    pet.Transform.Position = ray.GetPoint(distance) - offset;
                                    if (!NativeActorInteractionGeometry.RayHits(bounds, pet.Transform.Position, ray) ||
                                        Vector3.Distance(position, pet.Transform.Position) >= Vector3.Distance(position, candidate.GetGameEntity().Transform.Position))
                                        continue;
                                }
                                else
                                    pet.Transform.Position = position + player.Transform.Forward * .5f;
                                bool eligible = DescribeSavingPointInvestigation(scene, candidate, player, pointer ? ray : null, out string diagnostic);
                                if (!eligible)
                                {
                                    if (rejected++ < 8)
                                        TestContext.WriteLine($"Pet fixture rejected pointer={pointer}: {diagnostic}");
                                    continue;
                                }
                                chosenForward = player.Transform.Forward;
                                chosenCameraPosition = camera.transform.position;
                                chosenCameraRotation = camera.transform.rotation;
                                chosenPetPosition = pet.Transform.Position;
                                return true;
                            }
                            return false;
                        }
                        finally
                        {
                            player.Transform.Position = previous;
                            player.Transform.Forward = forward;
                            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
                            camera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                        }
                    }
                    float minRange = SavingPointInteractionRules.ApproachDistance +
                        scene.GetActor(0).GetMovementSpeed(MovementMode.Walk) * Time.maximumDeltaTime + .01f;
                    var (point, positionedPlayer) = PositionForSavingPoint(scene, minRange, 4.9f, AcceptsFormalInvestigation);
                    Assert.That(positionedPlayer, Is.SameAs(player));
                    player.Transform.Forward = chosenForward;
                    pet.Transform.Position = chosenPetPosition;
                    Pal3.Instance.Execute(new ActorSetNavLayerCommand(5, point.ObjectInfo.LayerIndex));
                    camera.transform.SetPositionAndRotation(chosenCameraPosition, chosenCameraRotation);
                    Physics.SyncTransforms();
                    Vector3 selectedTarget = point.GetGameEntity().Transform.Position + Vector3.up * .4f;
                    Ray selectedRay = Get<global::Pal3.Game.Camera.CameraManager>().GetScreenPointRay(camera.WorldToScreenPoint(selectedTarget));
                    bool eligibleNow = DescribeSavingPointInvestigation(scene, point, player, pointer ? selectedRay : null, out string selectedDiagnostic);
                    TestContext.WriteLine($"Pet fixture selected pointer={pointer}: {selectedDiagnostic}");
                    Assert.That(eligibleNow, Is.True, "The formal entrance must select this point without another legitimate action taking priority.");
                    Vector3 approach = SavingPointInteractionRules.GetApproachTarget(player.Transform.Position, point.GetGameEntity().Transform.Position);
                    Assert.That(Vector3.Distance(player.Transform.Position, approach),
                        Is.GreaterThan(scene.GetActor(0).GetMovementSpeed(MovementMode.Walk) * Time.maximumDeltaTime),
                        "Keep one actual maximum-delta step before completion so the formal in-progress assertion is meaningful.");
                    if (pointer)
                    {
                        Assert.That(NativeActorInteractionGeometry.RayHits(bounds, pet.Transform.Position, selectedRay), Is.True);
                        Assert.That(Vector3.Distance(player.Transform.Position, pet.Transform.Position),
                            Is.LessThan(Vector3.Distance(player.Transform.Position, point.GetGameEntity().Transform.Position)));
                        Vector2 screen = camera.WorldToScreenPoint(selectedTarget);
                        gameplay.GetType().GetField("_lastInputTapPosition", Members).SetValue(gameplay, screen);
                        Call(gameplay, "MoveToTapPosition", false);
                    }
                    else
                    {
                        Assert.That(SavingPointInteractionRules.IsInView(player.Transform.Position, pet.Transform.Position, player.Transform.Forward), Is.True);
                        Assert.That(Vector3.Distance(player.Transform.Position, pet.Transform.Position) - bounds.Radius, Is.LessThan(54f / 20f));
                        Pal3.Instance.Execute(new PlayerInteractionRequest());
                    }
                    TestContext.WriteLine($"Pet formal result pointer={pointer}, approaching={gameplay.IsApproachingSavingPoint}, " +
                        $"state={Get<GameStateManager>().GetCurrentState()}, pointInteracting={point.IsInteracting}");
                    Assert.That(gameplay.IsApproachingSavingPoint, Is.True,
                        "The active companion must not swallow the formal saving-point request.");
                    yield return Wait(() => Get<MainMenu>().IsOpen, "saving point opens despite the active flying companion");
                    Get<MainMenu>().CloseServiceMenu();
                }
                finally
                {
                    Call(gameplay, "CancelSavingPointApproach");
                    Get<MainMenu>().CloseServiceMenu();
                    Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(oldMode));
                    flight.RestoreFollowing(oldFollowing);
                    Pal3.Instance.Execute(new ActorActivateCommand(5, oldActive ? 1 : 0));
                    Pal3.Instance.Execute(new ActorSetNavLayerCommand(5, oldLayer));
                    pet.Transform.Position = oldPosition;
                    camera.transform.SetPositionAndRotation(oldCameraPosition, oldCameraRotation);
                    Physics.SyncTransforms();
                }
            }
        }

        private static bool DescribeSavingPointInvestigation(GameScene scene, SavingPointObject point, IGameEntity player,
            Ray? ray, out string diagnostic)
        {
            var gameplay = Get<PlayerGamePlayManager>();
            int layer = player.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            bool geometryJump = scene.IsPositionInsideJumpableArea(layer, scene.GetTilemap().GetTilePosition(player.Transform.Position, layer));
            bool cachedJump = (bool)Call(gameplay, "IsPlayerActorInsideJumpableArea");
            object[] selection = { null };
            bool spaceContext = (bool)Call(gameplay, "TrySelectNativeSpaceSavingPoint", selection);
            var candidates = (System.Collections.Generic.List<SavingPointInteractionRules.SpaceCandidate>)Field(gameplay, "_nativeSpaceCandidates");
            var (nearest, _, lastSquared) = SavingPointInteractionRules.FindNativeSpaceCandidate(
                candidates, player.Transform.Position, player.Transform.Forward, layer);
            int nearestId = nearest < 0 ? -1 : candidates[nearest].Info.Id;
            bool lastGate = SavingPointInteractionRules.PassesSavingPointSpaceRange(lastSquared);
            object actor = Call(gameplay, "SelectNativeInteractionActor", new object[] { ray });
            int actorId = actor == null ? -1 : ((System.ValueTuple<int, IGameEntity>)actor).Item1;
            string actorDescription = actorId < 0 ? "none" : $"id={actorId}/type={scene.GetActor(actorId).Info.Type}/script={scene.GetActor(actorId).GetScriptId()}";
            int rayObject = -1;
            if (ray is { } pointer)
            {
                var info = scene.GetSceneInfo();
                var authored = Get<Data.GameResourceProvider>().GetGameResourceFile<Core.DataReader.Scn.ScnFile>(
                    Core.Contract.Constants.FileConstants.GetScnFileVirtualPath(info.CityName, info.SceneName)).ObjectInfos;
#if PAL3
                var owners = Get<GameSystems.Minimap.MinimapManager>().GetInteractionNavigationMap(scene);
#elif PAL3A
                var owners = Get<GameSystems.Minimap.MinimapManager>().GetInteractionObjectMap(scene);
#endif
                owners.Refresh();
                float minimum = float.PositiveInfinity;
                Vector3 camera = Get<global::Pal3.Game.Camera.CameraManager>().GetCameraTransform().Position;
                foreach (var candidate in authored)
                {
                    bool investigates = SavingPointInteractionRules.HasNativeInvestigationFlag(candidate);
#if PAL3A
                    investigates |= (int)candidate.Type == 47;
#endif
                    if (!investigates || !owners.TryGetInvestigationRayHit(candidate.Id, pointer, out Vector3 center))
                        continue;
                    float distance = (center - camera).sqrMagnitude;
                    if (distance < minimum)
                    {
                        minimum = distance;
                        rayObject = candidate.Id;
                    }
                }
            }
            bool input = Get<PlayerActorManager>().IsPlayerInputEnabled();
            bool control = Get<PlayerActorManager>().IsPlayerActorControlEnabled();
            GameState state = Get<GameStateManager>().GetCurrentState();
            bool pointWins = ray.HasValue ? rayObject == point.ObjectInfo.Id : spaceContext && ReferenceEquals(selection[0], point);
            diagnostic = $"point={point.ObjectInfo.Id}, player={player.Transform.Position}, layer={layer}, " +
                $"geometryJump={geometryJump}, cachedJump={cachedJump}, input={input}, control={control}, state={state}, " +
                $"actor={actorDescription}, nativeClosestObject={nearestId}, lastDGB={Mathf.Sqrt(lastSquared) * 20f:G9}, " +
                $"lastGate={lastGate}, selectedSpacePoint={(selection[0] as SavingPointObject)?.ObjectInfo.Id}, " +
                $"rayObject={rayObject}, pointWins={pointWins}";
            // This fixture isolates companion exclusion while preserving every
            // authored actor and object. Competing native actions remain valid.
            return pointWins && actor == null && !geometryJump && !cachedJump && input && control && state == GameState.Gameplay;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachFormalContactBattleCancelsTheLocalLockAndCannotResumeTheOldRequest()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var (point, player) = PositionForSavingPoint(scene);
            var gameplay = Get<PlayerGamePlayManager>();
            var settings = Get<Settings.GameSettings>();
            bool enabled = settings.IsTurnBasedCombatEnabled;
            settings.IsTurnBasedCombatEnabled = true;
            settings.MusicVolume = settings.SfxVolume = 0f;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            try
            {
                var enemy = scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc &&
                    actor.Info.MonsterIds[0] != 0).OrderBy(actor => actor.Id).FirstOrDefault();
                Assert.That(enemy, Is.Not.Null, "The installed save-point maze must have a real authored combat NPC.");
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                StartSavingPointFixture(scene, point, player);
                Assert.That(gameplay.IsApproachingSavingPoint, Is.True);
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                // Deliver the formal collision notification with actual SCN
                // actor/monster IDs; this does not claim a physical chase.
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, 0));
                Assert.That(Get<GameSystems.Battle.BattleCoordinator>().HasActiveBattle, Is.True);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Combat));
                Assert.That(gameplay.IsApproachingSavingPoint, Is.False);
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
                Assert.That(Get<MainMenu>().IsOpen, Is.False);
                yield return null;
                Call(Get<GameSystems.Battle.BattleCoordinator>(), "CancelActiveBattle", true, false);
                Get<GameSystems.Battle.BattleManager>().ExitBattle();
                Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
                yield return null;
                yield return null;
                Assert.That(gameplay.IsApproachingSavingPoint, Is.False);
                Assert.That(Get<MainMenu>().IsOpen, Is.False, "A canceled request cannot open a menu after returning.");
            }
            finally
            {
                Call(Get<GameSystems.Battle.BattleCoordinator>(), "CancelActiveBattle", true, false);
                Get<GameSystems.Battle.BattleManager>().ExitBattle();
                settings.IsTurnBasedCombatEnabled = enabled;
                settings.MusicVolume = settings.SfxVolume = 0f;
                AudioListener.pause = true;
                AudioListener.volume = 0f;
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointApproachNativeStraightGuardRejectsBlockedLineAndExcessHeight()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var (point, player) = PositionForSavingPoint(scene);
            var gameplay = Get<PlayerGamePlayManager>();
            int layer = point.ObjectInfo.LayerIndex;
            Vector3 position = player.Transform.Position;
            Assert.That(gameplay.CanApproachSavingPointOnStraightLine(scene, point, position, layer), Is.True,
                "The actual dynamic map must allow the save point's own allocation footprint.");
            Tilemap map = scene.GetTilemap();
            Assert.That(map.TryGetTile(point.GetGameEntity().Transform.Position, layer, out var targetNav), Is.True);
            Vector3 excessHeight = position;
            excessHeight.y = targetNav.GameBoxYPosition.ToUnityYPosition() + 2f;
            Assert.That(gameplay.CanApproachSavingPointOnStraightLine(scene, point, excessHeight, layer), Is.False);
            Vector2Int middle = map.GetTilePosition(Vector3.Lerp(position, point.GetGameEntity().Transform.Position, .5f), layer);
            var nav = map.GetLayer(layer);
            int index = middle.x + middle.y * nav.Width;
            var original = nav.Tiles[index];
            try
            {
                nav.Tiles[index].DistanceToNearestObstacle = 1;
                Assert.That(gameplay.CanApproachSavingPointOnStraightLine(scene, point, position, layer), Is.False,
                    "A straight-line failure is not replaced with a route around it.");
                StartSavingPointFixture(scene, point, player);
                Assert.That(gameplay.IsApproachingSavingPoint, Is.False);
                Assert.That(Get<MainMenu>().IsOpen, Is.False);
                Assert.That(player.Transform.Position, Is.EqualTo(position));
            }
            finally
            {
                nav.Tiles[index] = original;
            }
        }
#endif
    }
}
