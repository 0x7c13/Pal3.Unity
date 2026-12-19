// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Dev;
    using Engine.Extensions;
    using Engine.Services;
    using Engine.Utilities;
    using GamePlay;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Vector3 = UnityEngine.Vector3;

    public sealed partial class NativeMenuPlayTests
    {
        private delegate SceneObjectStateOverride NativeRoadOriginalReader(ReadOnlySpan<byte> data,
            ScnObjectInfo info, ScnSceneInfo scene, Data.GameResourceProvider resources, int activeCycle);

        private static GameScene NativeRoadLoad(string city = "m06", string room = "2")
        {
            Get<MainMenu>().HideMenu();
            GameScene scene = Get<SceneManager>().LoadScene(city, room);
            return NativeRoadPrepareScene(scene);
        }

        private static GameScene NativeRoadPrepareScene(GameScene scene)
        {
            // Keep authored scene entry scripts. Only unrelated proximity
            // enemies are isolated, as in the existing object fixtures.
            foreach (var actor in scene.GetAllActors().Values.Where(value => value.Info.Type == ActorType.CombatNpc))
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
            var layer = scene.GetTilemap().GetLayer(0);
            int spawn = -1;
            for (int index = 0; index < layer.Tiles.Length; index++)
            {
                int x = index % layer.Width;
                int y = index / layer.Width;
                if (layer.Tiles[index].DistanceToNearestObstacle <= 1 ||
                    scene.GetAllSceneObjects().Values.Any(value => value.IsActivated && value.ObjectInfo.LayerIndex == 0 &&
                        !value.ObjectInfo.TileMapTriggerRect.IsEmpty &&
                        value.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(x, y)))
                    continue;
                spawn = index;
                break;
            }
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, spawn % layer.Width, spawn / layer.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            AssertQaAudioMuted();
            return scene;
        }

        private static GameScene NativeRoadControlledM21ResourceScene()
        {
            // This real SCN/NAV/model set has no installed m21.sce and no
            // discovered authored63 entrance. Exercise its four actual switch
            // definitions in a controlled component host, without inventing
            // an SCE, an entry script, or a SceneManager load fallback.
            Get<MainMenu>().HideMenu();
            var manager = Get<SceneManager>();
            var resources = Get<Data.GameResourceProvider>();
            ScnFile scn = resources.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath("m21", "1"));
            Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero,
                "The resource host cannot inherit an unrelated live script.");
            Call(manager, "DisposeCurrentScene", (object)null);
            Pal3.Instance.Execute(new ScenePreLoadingNotification(scn.SceneInfo));
            var root = Engine.Core.Implementation.GameEntityFactory.Create("Controlled_M21_Road_Resource_Host");
            var scene = root.AddComponent<GameScene>();
            typeof(SceneManager).GetField("_currentSceneRoot", Members).SetValue(manager, root);
            typeof(SceneManager).GetField("_currentGameScene", Members).SetValue(manager, scene);
            typeof(SceneManager).GetProperty("CurrentSceneAddress", Members).SetValue(manager, ("m21", "1"));
            scene.Init(resources, (ISceneObjectFactory)Field(manager, "_sceneObjectFactory"),
                Get<SceneStateManager>(), resources.GetMaterialManager().UsesToonRendering,
                (Engine.Core.Abstraction.IGameEntity)Field(manager, "_cameraEntity"),
                new HashSet<int>(), Get<GameSystems.Team.PlayerProgressManager>());
            scene.Load(scn, root);
            scene.SetWaterMagicActive(manager.IsWaterMagicActive);
            // The actual listener fanout binds PlayerGamePlayManager's new
            // player entity and the logical map. ScriptId0 states that this
            // host has no entry script; it is not a fictional native entry.
            Pal3.Instance.Execute(new ScenePostLoadingNotification(scn.SceneInfo, 0));
            Assert.That(Get<MinimapManager>().GetNativeObjectOwnershipMap(scene), Is.Not.Null);
            return NativeRoadPrepareScene(scene);
        }

        private static RoadElevatorOrBlockerObject NativeRoad(GameScene scene, int id) =>
            (RoadElevatorOrBlockerObject)scene.GetSceneObject(id);

        private static SceneObjectStateOverride NativeRoadRecord(int count, int state, bool completed, bool cango,
            GameBoxVector3 position, byte sub = 0) => new()
            {
                RoadMechanismInteractionCount = count,
                RoadInteractionState = state,
                ScriptMovementSpecialState = sub,
                InteractionAnimationCompleted = completed,
                RoadNonBlocking = cango,
                GameBoxPosition = position,
                ScriptMovementRecordEligible = true,
            };

        private static (Vector2Int Tile, Vector3 Position) NativeRoadOwnedFloor(GameScene scene, RoadElevatorOrBlockerObject road, bool requireStanding = false)
        {
            var map = Get<MinimapManager>().GetInteractionObjectMap(scene);
            int layer = road.ObjectInfo.LayerIndex;
            var nav = scene.GetTilemap().GetLayer(layer);
            Physics.SyncTransforms();
            for (int y = 0; y < nav.Height; y++)
                for (int x = 0; x < nav.Width; x++)
                {
                    if (!nav.Tiles[x + y * nav.Width].IsWalkable() || nav.Tiles[x + y * nav.Width].DistanceToNearestObstacle <= 1 ||
                        !map.TryGetObjectOwnerId(layer, x, y, out int owner) || owner != road.ObjectInfo.Id)
                        continue;
                    Vector3 position = scene.GetTilemap().GetWorldPosition(new Vector2Int(x, y), layer);
                    if (requireStanding)
                    {
                        var controller = road.GetGameEntity().GetComponent<StandingPlatformController>();
                        Vector3 ground = position;
                        ground.y = road.ObjectInfo.GameBoxPosition.Y / 20f + .1f;
                        if (controller == null || !UnityEngineUtility.IsPointInsideCollider(controller.GetCollider(), ground))
                            continue;
                    }
                    return (new Vector2Int(x, y), position);
                }
            Assert.Fail($"No ordinary walkable native owner cell for road{road.ObjectInfo.Id}.");
            return default;
        }

        private static bool NativeRoadCanGo(ActorMovementController movement, Vector3 from, Vector3 to, out float y)
        {
            object[] args = { from, to, false, 0f, false };
            bool result = (bool)typeof(ActorMovementController).GetMethod("CanGotoPosition", Members).Invoke(movement, args);
            y = (float)args[3];
            return result;
        }

        private static bool NativeRoadFinished(RoadElevatorOrBlockerObject road) =>
            road.InteractionState == 0 && !road.HasNativeRoadActions;

        private static IEnumerator NativeRoadObservePlayerInteraction(SceneObject mechanism, Action observe, Func<bool> observationCompleted)
        {
            bool completed = false;
            var randomState = UnityEngine.Random.state;
            IEnumerator Run()
            {
                yield return NativeDoorRunPlayerInteraction(mechanism);
                completed = true;
            }
            Coroutine routine = Pal3.Instance.StartCoroutine(Run());
            try
            {
                float deadline = Time.realtimeSinceStartup + 45f;
                while ((!completed || !observationCompleted()) && Time.realtimeSinceStartup < deadline)
                {
                    observe();
                    yield return null;
                }
                observe();
                Assert.That(completed, Is.True, "The real source interaction finishes without replacing its authored script waits.");
                Assert.That(observationCompleted(), Is.True, "The native action event is observed independently of the source coroutine lifetime.");
            }
            finally
            {
                if (!completed)
                    Pal3.Instance.StopCoroutine(routine);
                UnityEngine.Random.state = randomState;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadActualM06TriggerStartsAcceleratingLinkedChainBeforeMotionEnds()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            var first = NativeRoad(scene, 1);
            var last = NativeRoad(scene, 7);
            Assert.That(scene.GetSceneObject(11), Is.TypeOf<AutoTriggerObject>());
            Assert.That(scene.GetSceneObject(11).ObjectInfo.ScriptId, Is.EqualTo(1309));
            Assert.That(first.ObjectInfo.GetParameterValue(1), Is.EqualTo(.2f));
            Assert.That(last.ObjectInfo.GetParameterValue(1), Is.EqualTo(.35f));
            float startY = first.ObjectInfo.GameBoxPosition.Y;
            int[][] owners = NativeDoorOwners(scene);
            yield return NativeDoorRunPlayerInteraction(scene.GetSceneObject(11));
            Assert.That(first.InteractionCount, Is.EqualTo(1));
            yield return Wait(() => first.NativeLinkedStartedAt.HasValue, "p3 starts the actual next road");
            Assert.That(first.NativeLinkedStartedAt.Value - first.NativeMotionStartedAt.Value,
                Is.GreaterThanOrEqualTo(.2f - 1e-5f));
            Assert.That(first.NativeLinkedStartedAt.Value - first.NativeMotionStartedAt.Value,
                Is.LessThanOrEqualTo(.2f + Time.maximumDeltaTime + .001f));
            Assert.That(first.InteractionState, Is.Zero, "The link releases busy before the still-running motion ends.");
            Assert.That(first.HasNativeRoadActions, Is.True);
            Assert.That(first.ObjectInfo.GameBoxPosition.Y, Is.GreaterThan(startY - 1000f));
            Assert.That(NativeRoad(scene, 2).InteractionCount, Is.EqualTo(1));
            yield return Wait(() => Enumerable.Range(1, 7).All(id => NativeRoadFinished(NativeRoad(scene, id))),
                "actual source11 chain1..7 reaches every clamped endpoint");
            Assert.That(first.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(startY - 1000f).Within(.002f));
            Assert.That(first.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(52.5f).Within(.002f));
            foreach (int id in Enumerable.Range(1, 7))
            {
                var road = NativeRoad(scene, id);
                Assert.That(road.ObjectInfo.SwitchState, Is.Zero);
                Assert.That(road.InteractionCount, Is.EqualTo(1));
                ObjectMovementAssertPosition(road, road.ObjectInfo.GameBoxPosition.ToUnityPosition());
                Assert.That(ObjectMovementSaved(scene, id).GameBoxPosition, Is.EqualTo(road.ObjectInfo.GameBoxPosition));
            }
            NativeDoorAssertOwners(scene, owners);
            AssertNativeRoadRoutes(scene, first);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadControlled60HzM18LinksKeepTimesUntilMotionEndpoint()
        {
            yield return BootAndEnter();
            foreach (var fixture in new[] { (Room: "1", Source: 8, Road: 4, Target: 25, Delay: .2f),
                         (Room: "2", Source: 15, Road: 14, Target: 32, Delay: .3f) })
            {
                Pal3.Instance.Execute(new ResetGameStateCommand());
                GameScene scene = NativeRoadLoad("m18", fixture.Room);
                var road = NativeRoad(scene, fixture.Road);
                var target = NativeRoad(scene, fixture.Target);
                var source = scene.GetSceneObject(fixture.Source);
                Assert.That(source, Is.TypeOf<AutoTriggerObject>());
                Assert.That(source.ObjectInfo.ScriptId, Is.EqualTo(1304));
                Assert.That(source.ObjectInfo.LinkedObjectId, Is.EqualTo(fixture.Road));
                float origin = road.ObjectInfo.GameBoxPosition.Y;
                float endpoint = origin - MathF.Abs(road.ObjectInfo.GetParameterValue(2));
                Assert.That(road.ObjectInfo.Times, Is.EqualTo(1));
                Assert.That(road.ModelType, Is.EqualTo(SceneObjectModelType.CvdModel));
                // Native acceleration is per callback while p3 is in seconds.
                // A sufficiently high callback rate can legitimately reach
                // the end before p3. This vector controls the actual world
                // callbacks at60Hz to exercise the required early-link case.
                // It does not cap the application or change original params.
                // Actor/input Unity updates remain real but are not a full
                // simulation of an original60Hz machine or natural pacing.
                const float cadence = 1f / 60f;
                var clock = GameTimeProvider.Instance;
                Func<bool> previousPause = clock.PauseRequested;
                int linkTick = -1;
                int endpointTick = -1;
                int animationTick = -1;
                bool finished = false;
                IEnumerator interaction = null;
                clock.PauseRequested = () => true;
                try
                {
                    interaction = NativeDoorRunPlayerInteraction(source);
                    Assert.That(interaction.MoveNext(), Is.False,
                        "The real Auto source synchronously enqueues its linked Road and unchanged1304 SCE; it has no player-check animation wait.");
                    Assert.That(road.InteractionCount, Is.EqualTo(1));
                    Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.GreaterThan(0));
                    for (int tick = 1; tick <= 1200; tick++)
                    {
                        // Between these explicit callbacks the normal Pal3
                        // loop sees IsPaused and cannot double-tick scripts or
                        // world. Inline use the production caller order:
                        // clock -> script -> SCN-order actions/model/Common
                        // -> PlayerGamePlayManager; every system is real.
                        clock.PauseRequested = previousPause;
                        try
                        {
                            Assert.That(clock.IsPaused, Is.False);
                            clock.Tick(cadence);
                            Get<ScriptManager>().Update(cadence);
                            Assert.That(Get<GameStateManager>().GetCurrentState(),
                                Is.EqualTo(GameState.Gameplay).Or.EqualTo(GameState.Cutscene));
                            scene.TickScriptObjectMovements(cadence);
                            Get<PlayerGamePlayManager>().Update(cadence);
                        }
                        finally
                        {
                            clock.PauseRequested = () => true;
                        }
                        Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                        if (road.ObjectInfo.GameBoxPosition.Y > endpoint + .002f)
                        {
                            Assert.That(road.ObjectInfo.Times, Is.EqualTo(1), "Times remains available on every pre-endpoint callback.");
                            Assert.That(road.NativeAnimationTime, Is.Zero, "The CVD cannot advance before displacement ends.");
                        }
                        if (linkTick < 0 && road.NativeLinkedStartedAt.HasValue)
                        {
                            linkTick = tick;
                            TestContext.WriteLine($"m18/{fixture.Room} controlled60Hz link tick={tick} frame={Time.frameCount} dt={cadence:G9} clock={road.NativeRoadClock:G9} motionStart={road.NativeMotionStartedAt:G9} linkStart={road.NativeLinkedStartedAt:G9} y={road.ObjectInfo.GameBoxPosition.Y:G9} times={road.ObjectInfo.Times}");
                            Assert.That(road.NativeLinkedStartedAt.Value - road.NativeMotionStartedAt.Value,
                                Is.InRange(fixture.Delay - 1e-5f, fixture.Delay + cadence + 1e-5f));
                            Assert.That(target.InteractionCount, Is.EqualTo(1));
                            Assert.That(road.ObjectInfo.Times, Is.EqualTo(1), "At the controlled60Hz early link, the original endpoint has not been reached.");
                            Assert.That(road.NativeAnimationTime, Is.Zero);
                            Assert.That(road.ObjectInfo.GameBoxPosition.Y, Is.GreaterThan(endpoint));
                        }
                        if (road.ObjectInfo.Times == 0)
                        {
                            if (endpointTick < 0)
                            {
                                endpointTick = tick;
                                TestContext.WriteLine($"m18/{fixture.Room} controlled60Hz endpoint tick={tick} frame={Time.frameCount} dt={cadence:G9} clock={road.NativeRoadClock:G9} motionStart={road.NativeMotionStartedAt:G9} linkStart={road.NativeLinkedStartedAt:G9} y={road.ObjectInfo.GameBoxPosition.Y:G9} times={road.ObjectInfo.Times}");
                            }
                            Assert.That(road.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(endpoint).Within(.002f));
                            Assert.That(road.RuntimeNonBlocking, Is.False);
                        }
                        if (animationTick < 0 && road.NativeAnimationTime > 0f)
                            animationTick = tick;
                        if (road.NativeRoadCompleted && NativeRoadFinished(road) &&
                            target.NativeRoadCompleted && NativeRoadFinished(target) &&
                            Get<ScriptManager>().GetNumberOfRunningScripts() == 0)
                        {
                            finished = true;
                            break;
                        }
                        yield return null;
                        Assert.That(clock.IsPaused, Is.True, "The automatic world loop remains suspended between the controlled callbacks.");
                    }
                }
                finally
                {
                    (interaction as IDisposable)?.Dispose();
                    clock.PauseRequested = previousPause;
                    clock.Tick(0f);
                }
                Assert.That(finished, Is.True, "The unchanged1304 SCE and both real CVD actions finish under the explicit callback cadence.");
                Assert.That(linkTick, Is.GreaterThan(0));
                Assert.That(endpointTick, Is.GreaterThan(linkTick));
                Assert.That(animationTick, Is.GreaterThanOrEqualTo(endpointTick));
                Assert.That(road.ObjectInfo.SwitchState, Is.Zero);
                Assert.That(road.ObjectInfo.Times, Is.Zero);
                Assert.That(clock.PauseRequested, Is.SameAs(previousPause));
                Assert.That(clock.IsPaused, Is.False);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                int count = road.InteractionCount;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(road.ObjectInfo.Id));
                Assert.That(road.InteractionCount, Is.EqualTo(count), "Times0 rejects a repeat independently of busy0.");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator NativeRoadPanguSlowFrameSaveSettlesBothLinkedDropsOnRestore()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = NativeRoadLoad("m18", "2");
            var source = scene.GetSceneObject(19);
            int[] ids = { 18, 33 };
            var drops = ids.Select(id => NativeRoad(scene, id)).ToArray();
            var endpoints = drops.Select(drop => drop.ObjectInfo.GameBoxPosition.Y -
                MathF.Abs(drop.ObjectInfo.GetParameterValue(2))).ToArray();
            Assert.That(source.IsInteractableBasedOnTimesCount(), Is.True);
            Assert.That(NativeDoorRunPlayerInteraction(source).MoveNext(), Is.False);
            // A49 accelerates per update. At long frame intervals script
            // 1304 releases the player before these two drops can land.
            var scripts = Get<ScriptManager>();
            var clock = GameTimeProvider.Instance;
            const float delta = .25f;
            for (int tick = 0; tick < 16 && scripts.GetNumberOfRunningScripts() > 0; tick++)
            {
                clock.Tick(delta);
                scripts.Update(delta);
                scene.TickScriptObjectMovements(delta);
                Get<PlayerGamePlayManager>().Update(delta);
            }
            clock.Tick(0f);
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(source.ObjectInfo.Times, Is.Zero);
            Assert.That(drops.All(drop => drop.InteractionCount == 1 && drop.ObjectInfo.Times == 1), Is.True);
            // Older builds could save the leader riding the falling drop.
            int layer = drops[0].NativeMapLayer;
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            var tile = scene.GetTilemap().GetTilePosition(drops[0].GetGameEntity().Transform.Position, layer);
            var floor = scene.GetTilemap().GetWorldPosition(tile, layer);
            scene.GetActorGameEntity(0).Transform.Position = floor + Vector3.up * 2f;
            Vector3 recovered = default;
            for (int cycle = 0; cycle < 2; cycle++)
            {
                Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
                yield return ObjectMovementRestore99();
                scene = Get<SceneManager>().GetCurrentScene();
                for (int i = 0; i < ids.Length; i++)
                {
                    var drop = NativeRoad(scene, ids[i]);
                    Assert.That(drop.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(endpoints[i]).Within(.002f));
                    Assert.That(drop.HasNativeRoadActions, Is.False);
                    Assert.That(drop.NativeRoadCompleted, Is.True);
                    Assert.That(drop.ObjectInfo.Times, Is.Zero);
                    Assert.That(drop.RuntimeNonBlocking, Is.False);
                    Assert.That(drop.InteractionState, Is.Zero);
                }
                Assert.That(NativeRoad(scene, 16).RuntimeNonBlocking, Is.True, "An untriggered drop stays open.");
                var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
                var position = movement.GetWorldPosition();
                Assert.That(NativeRoadCanGo(movement, position, position, out _), Is.True);
                Assert.That(Vector3.Distance(position, floor), Is.InRange(.5f, 3.1f));
                if (cycle == 0)
                    recovered = position;
                else
                    Assert.That(Vector3.Distance(position, recovered), Is.LessThan(.01f));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator NativeRoadPanguLandedDropStaysClosedWhenSavedBeforeTheSplashEnds()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = NativeRoadLoad("m18", "1");
            var road = NativeRoad(scene, 2);
            var floor = NativeRoadOwnedFloor(scene, road);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(2));
            yield return Wait(() => road.InteractionCount > 0, "drop accepted");
            for (int i = 0; i < 600 && road.RuntimeNonBlocking; i++)
                road.TickNativeRoadActions(scene, 1f / 60f);
            Assert.That(road.RuntimeNonBlocking, Is.False);
            Assert.That(road.ObjectInfo.Times, Is.Zero);
            Assert.That(road.NativeRoadCompleted, Is.False);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            road = NativeRoad(scene, 2);
            Assert.That(road.HasNativeRoadActions, Is.False);
            Assert.That(road.RuntimeNonBlocking, Is.False, "The splash cannot reopen the landing.");
            Assert.That(road.NativeRoadCompleted, Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            var saved = ObjectMovementRead99().World.Single(row => row.City == "m18" && row.Scene == "1" && row.Id == 2).State;
            Assert.That(saved.InteractionAnimationCompleted, Is.True);
            var renderer = road.GetCvdModelRenderer();
            Assert.That(renderer.GetCurrentAnimationTime(),
                Is.EqualTo(renderer.GetDefaultAnimationDuration() * .99f).Within(.001f));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, road.NativeMapLayer));
            var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Assert.That(NativeRoadCanGo(movement, floor.Position, floor.Position, out _), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadPanguWaitsForScriptControlBeforeClearingTheLanding()
        {
            yield return BootAndEnter();
            var scene = NativeRoadLoad("m18", "2");
            var drop = NativeRoad(scene, 16);
            var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, drop.NativeMapLayer));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 19, 227));
            var before = movement.GetWorldPosition();
            Call(movement, "BeginScriptedMovement");
            drop.EnqueueNativeRoadInteraction(MechanismContact(scene, 17));
            drop.TickNativeRoadActions(scene, .01f);
            Assert.That(movement.HasScriptedMovement, Is.True);
            Assert.That(movement.GetWorldPosition(), Is.EqualTo(before));
            movement.CancelMovement();
            drop.TickNativeRoadActions(scene, .01f);
            var after = movement.GetWorldPosition();
            Assert.That(NativeRoadCanGo(movement, after, after, out _), Is.True);
            Assert.That(Vector3.Distance(before, after), Is.InRange(.5f, 3.1f));
            // The closest open cell is diagonally across the blocked bank.
            var trace = scene.GetTilemap().TraceTiles(drop.NativeMapLayer, before, after);
            while (trace.Cell != trace.Target)
            {
                trace.Advance(out _);
                Assert.That(scene.GetTilemap().TryGetTile(trace.Cell, drop.NativeMapLayer, out var tile) && tile.IsWalkable(), Is.True);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator NativeRoadPanguDropsCloseWithoutCarryingOrTrappingThePlayer()
        {
            yield return BootAndEnter();
            yield return CheckDrops("1", new[] { 1, 2, 3, 4, 25 }, 2);
            yield return CheckDrops("2", new[] { 14, 16, 18, 20, 32, 33, 34 }, 16);

            static IEnumerator CheckDrops(string room, int[] ids, int occupied)
            {
                var scene = NativeRoadLoad("m18", room);
                var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
                var tiles = scene.GetTilemap();
                var cells = new Dictionary<int, Vector3>();
                foreach (int id in ids)
                {
                    var drop = NativeRoad(scene, id);
                    int layer = drop.NativeMapLayer;
                    var tile = tiles.GetTilePosition(drop.GetGameEntity().Transform.Position, layer);
                    cells[id] = tiles.GetWorldPosition(tile, layer);
                    Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
                    Assert.That(NativeRoadCanGo(movement, cells[id], cells[id], out _), Is.True, id.ToString());
                }

                int playerLayer = NativeRoad(scene, occupied).NativeMapLayer;
                var start = tiles.GetTilePosition(cells[occupied], playerLayer);
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, playerLayer));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, start.x, start.y));
                yield return null;
                // The first four drops are directly triggered. The rest
                // must be started by their linked parent, including 14 -> 32.
                foreach (int id in ids.Take(4))
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(id));
                yield return Wait(() => NativeRoad(scene, occupied).InteractionCount > 0, "drop begins");
                Assert.That(NativeRoadCanGo(movement, cells[occupied], cells[occupied], out _), Is.False);
                yield return Wait(() => ids.All(id => NativeRoad(scene, id).NativeRoadCompleted), "drops settle");
                var position = movement.GetWorldPosition();
                Assert.That(Vector3.Distance(position, cells[occupied]), Is.InRange(.5f, 3.1f));
                Assert.That(NativeRoadCanGo(movement, position, position, out _), Is.True);
                foreach (int id in ids)
                {
                    var drop = NativeRoad(scene, id);
                    Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, drop.NativeMapLayer));
                    Assert.That(NativeRoadCanGo(movement, cells[id], cells[id], out _), Is.False, id.ToString());
                    Assert.That(drop.GetGameEntity().GetComponent<StandingPlatformController>(), Is.Null);
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadActualSwitchStartsAReentryAfterEarlyBusyRelease()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            SceneObject mechanism = scene.GetSceneObject(41);
            Assert.That(mechanism, Is.TypeOf<ToggleSwitchObject>());
            Assert.That(mechanism.ObjectInfo.LinkedObjectId, Is.EqualTo(12));
            var road = NativeRoad(scene, 12);
            bool reentered = false;
            bool observedPositiveVelocity = false;
            float middle = float.NaN;
            yield return NativeRoadObservePlayerInteraction(mechanism, () =>
            {
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                if (!reentered && road.InteractionCount == 1 && road.InteractionState == 0 && road.HasNativeRoadActions)
                {
                    middle = road.ObjectInfo.GameBoxPosition.Y;
                    reentered = true;
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(12));
                    Assert.That(road.InteractionCount, Is.EqualTo(2));
                    Assert.That(road.InteractionState, Is.EqualTo(1));
                }
                if (reentered && road.NativeMotionStartedAt.HasValue && road.NativeRoadVelocity > 0f)
                    observedPositiveVelocity = true;
            }, () => reentered && observedPositiveVelocity);
            Assert.That(reentered, Is.True, "Capture the early busy-release frame while the real switch script/camera is still running.");
            Assert.That(observedPositiveVelocity, Is.True, "The replacement motion uses the even-count direction.");
            yield return Wait(() => NativeRoadFinished(road), "new native origin and even-count direction finish");
            Assert.That(road.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(middle + 1000f).Within(.002f));
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadAllSixZeroTravelCvdsStillUseTheirEndpointAndAnimationActions()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            foreach (int source in new[] { 47, 48, 49 })
                yield return NativeDoorRunPlayerInteraction(scene.GetSceneObject(source));
            // The natural motion entrance for61 is still unclosed; this is an
            // explicit legal124, not a claim of a discovered authored route.
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(61));
            foreach (int id in new[] { 44, 45, 46, 61, 62, 63 })
            {
                var road = NativeRoad(scene, id);
                Assert.That(road.ObjectInfo.GetParameterValue(0), Is.Zero);
                Assert.That(road.ObjectInfo.GetParameterValue(2), Is.Zero);
                yield return Wait(() => road.NativeRoadCompleted && NativeRoadFinished(road), $"zero-travel CVD{id} finishes");
                Assert.That(road.InteractionCount, Is.EqualTo(1));
                Assert.That(road.RuntimeNonBlocking, Is.False);
                Assert.That(road.ObjectInfo.SwitchState, Is.Zero);
                Assert.That(road.GetCvdModelRenderer().GetCurrentAnimationTime(),
                    Is.EqualTo(road.GetCvdModelRenderer().GetDefaultAnimationDuration() * .99f).Within(.001f));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadM05ActualSwitchesUseRelativePositiveAndNegativeTravel()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad("m05", "3");
            foreach (var pair in new[] { (Source: 2, Road: 4, Delta: 50f), (Source: 1, Road: 5, Delta: -50f),
                         (Source: 3, Road: 6, Delta: -50f) })
            {
                var road = NativeRoad(scene, pair.Road);
                float origin = road.ObjectInfo.GameBoxPosition.Y;
                int[][] owners = NativeDoorOwners(scene);
                yield return NativeDoorRunPlayerInteraction(scene.GetSceneObject(pair.Source));
                yield return Wait(() => NativeRoadFinished(road), "real m05 constant-speed displacement");
                Assert.That(road.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(origin + pair.Delta).Within(.002f));
                Assert.That(road.InteractionCount, Is.EqualTo(1));
                NativeDoorAssertOwners(scene, owners);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadControlledM21ResourceSwitchesRaiseTheirFourRelativeHeights()
        {
            yield return BootAndEnter();
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "The normal boot scene is idle before the controlled resource host.");
            try
            {
                GameScene scene = NativeRoadControlledM21ResourceScene();
                var fixtures = new[] { (Source: 3, Road: 17, Height: 60f), (Source: 4, Road: 18, Height: 45f),
                    (Source: 2, Road: 19, Height: 30f), (Source: 5, Road: 20, Height: 15f) };
                foreach (var fixture in fixtures)
                {
                    var road = NativeRoad(scene, fixture.Road);
                    var source = scene.GetSceneObject(fixture.Source);
                    Assert.That(source, Is.TypeOf<ToggleSwitchObject>());
                    Assert.That(source.ObjectInfo.LinkedObjectId, Is.EqualTo(fixture.Road));
                    Assert.That(source.ObjectInfo.ScriptId, Is.Zero);
                    Assert.That(road.ObjectInfo.Times, Is.EqualTo(1));
                    float origin = road.ObjectInfo.GameBoxPosition.Y;
                    yield return NativeDoorRunPlayerInteraction(source);
                    yield return Wait(() => NativeRoadFinished(road), "controlled real-resource switch and Pal3 world tick finish the single-use positive road");
                    Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                    Assert.That(road.InteractionCount, Is.EqualTo(1));
                    Assert.That(road.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(origin + fixture.Height).Within(.002f));
                    Assert.That(road.ObjectInfo.Times, Is.Zero);
                    Assert.That(road.NativeRoadCompleted, Is.False, "POL has no CVD completion callback.");
                }
            }
            finally
            {
                // Normal production loading disposes this root/commands and
                // rebinds every scene/player/map listener to an installed SCE.
                NativeRoadLoad();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadM17AuthoredSwitchScriptsHideFloorsWithoutInventingMotion()
        {
            yield return BootAndEnter();
            foreach (string room in new[] { "2", "3", "4" })
            {
                Pal3.Instance.Execute(new ResetGameStateCommand());
                GameScene scene = NativeRoadLoad("m17", room);
                var roads = scene.GetAllSceneObjects().Values.OfType<RoadElevatorOrBlockerObject>().ToArray();
                Assert.That(roads.All(road => !road.RuntimeNonBlocking), Is.True);
                Assert.That(scene.GetSceneObject(4).ObjectInfo.ScriptId, Is.EqualTo(1299 + int.Parse(room)));
                yield return NativeDoorRunPlayerInteraction(scene.GetSceneObject(4));
                yield return Wait(() => roads.All(road => !road.IsActivated), "The actual1301/1302/1303 script performs its staged85 operations after the switch returns.");
                yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0,
                    "The original staged hiding script finishes its final camera/input operations.");
                Assert.That(roads.All(road => !road.IsActivated), Is.True);
                Assert.That(roads.All(road => road.InteractionCount == 0 && !road.HasNativeRoadActions), Is.True,
                    "The authored85 sequence does not issue a touch2 motion.");
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadM17ControlledMotionKeepsItsUnclosedEntranceAndFinalCangoRulesExplicit()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad("m17", "4");
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(6));
            yield return Wait(() => new[] { 6, 7, 8 }.All(id => NativeRoadFinished(NativeRoad(scene, id))),
                "controlled124 traverses the original three-road chain");
            Assert.That(NativeRoad(scene, 6).RuntimeNonBlocking, Is.False);
            Assert.That(NativeRoad(scene, 7).RuntimeNonBlocking, Is.False);
            Assert.That(NativeRoad(scene, 8).RuntimeNonBlocking, Is.True, "Only p4>0 flipscango at the endpoint.");
            Assert.That(NativeRoad(scene, 8).ObjectInfo.GameBoxPosition.Y,
                Is.EqualTo(-30.44884872f).Within(.002f));
            scene = NativeRoadLoad("m17", "4");
            Assert.That(NativeRoad(scene, 8).RuntimeNonBlocking, Is.False,
                "Native OnLoad derives p5=0; POL has no completed-CVD override.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadZeroDeltaAndZeroObjectScalePollVelocityWithoutMovingOrAdvancingClock()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            var road = NativeRoad(scene, 1);
            Get<MainMenu>().ShowMenu();
            try
            {
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(1));
                float origin = road.ObjectInfo.GameBoxPosition.Y;
                float clock = road.NativeRoadClock;
                road.TickNativeRoadActions(scene, 0);
                Assert.That(road.NativeRoadVelocity, Is.EqualTo(-60f).Within(.001f));
                road.NativeActionTimeScale = 0;
                road.TickNativeRoadActions(scene, .5f);
                Assert.That(road.NativeRoadVelocity, Is.EqualTo(-72f).Within(.001f));
                Assert.That(road.NativeRoadClock, Is.EqualTo(clock));
                Assert.That(road.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(origin));
                road.NativeActionTimeScale = 1;
                road.TickNativeRoadActions(scene, .1f);
                Assert.That(road.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(origin - 7.2f).Within(.002f));
                Assert.That(road.NativeRoadVelocity, Is.EqualTo(-86.4f).Within(.002f));
                Assert.That(road.NativeRoadClock, Is.EqualTo(clock + .1f).Within(1e-5f));
            }
            finally
            {
                road.NativeActionTimeScale = 1;
                Get<MainMenu>().HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadHiddenMotionAndSceneResetKeepDifferentLifetimes()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad("m18", "1");
            var road = NativeRoad(scene, 4);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(4));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(4, 0));
            float origin = road.ObjectInfo.GameBoxPosition.Y;
            yield return Wait(() => road.ObjectInfo.GameBoxPosition.Y < origin - 1f, "hidden action still moves Info");
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
            Assert.That(road.IsActivated, Is.False);
            Assert.That(road.NativeAnimationTime, Is.Zero);
            yield return Wait(() => road.ObjectInfo.Times == 0, "hidden displacement reaches endpoint");
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
            yield return null;
            Assert.That(road.NativeRoadCompleted, Is.False);
            Assert.That(road.HasNativeRoadActions, Is.True);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(4, 1));
            yield return Wait(() => road.NativeRoadCompleted, "show resumes only the model portion");
            scene = NativeRoadLoad();
            var old = NativeRoad(scene, 1);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(1));
            yield return null;
            float stopped = old.ObjectInfo.GameBoxPosition.Y;
            Pal3.Instance.Execute(new ResetGameStateCommand());
            NativeRoadLoad("m05", "3");
            yield return new WaitForSecondsRealtime(.3f);
            Assert.That(old.HasNativeRoadActions, Is.False);
            Assert.That(old.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(stopped));
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride("m06", "2", 1, out _), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadActualMidMotionSlotSavesCurrentInfoAndRestoresBusyWithoutInventingAQueue()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            GameScene scene = NativeRoadLoad("m05", "3");
            var road = NativeRoad(scene, 4);
            float origin = road.ObjectInfo.GameBoxPosition.Y;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(4));
            yield return Wait(() => road.ObjectInfo.GameBoxPosition.Y > origin + 1f, "native motion begins before capture");
            Assert.That(road.InteractionState, Is.EqualTo(1));
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True,
                "This is a controlled legal save permission window, not a claim of a naturally reachable savepoint mid-motion.");
            float current = road.ObjectInfo.GameBoxPosition.Y;
            yield return new WaitForSecondsRealtime(.2f);
            Assert.That(road.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(current), "The real menu pauses world action updates.");
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            var stored = ObjectMovementRead99().World.Single(row => row.City == "m05" && row.Scene == "3" && row.Id == 4).State;
            Assert.That(stored.RoadInteractionState, Is.EqualTo(1));
            Assert.That(stored.GameBoxPosition.Value.Y, Is.EqualTo(current));
            Assert.That(stored.GameBoxPosition.Value.Y, Is.InRange(origin, origin + 50f));
            Assert.That(stored.RoadMechanismInteractionCount, Is.EqualTo(1));
            yield return ObjectMovementRestore99();
            road = NativeRoad(Get<SceneManager>().GetCurrentScene(), 4);
            Assert.That(road.InteractionState, Is.EqualTo(1));
            Assert.That(road.HasNativeRoadActions, Is.False, "Archive contains no velocity/origin/timeline to resume.");
            Assert.That(road.ScriptMovementPosition.y, Is.EqualTo(current / 20f).Within(.0001f));
            yield return null;
            yield return null;
            Assert.That(road.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(current));
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(4));
            Assert.That(road.InteractionCount, Is.EqualTo(1), "The preserved nonzero native busy state rejects touch2.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadOriginalCvdAndPolRecordsUsePostCopyPositionAndIndependentRawPayload()
        {
            yield return BootAndEnter();
            foreach (var fixture in new[] { (City: "m18", Room: "1", Id: 4, Completed: true),
                         (City: "m06", Room: "2", Id: 1, Completed: false) })
            {
                Pal3.Instance.Execute(new ResetGameStateCommand());
                GameScene scene = NativeRoadLoad(fixture.City, fixture.Room);
                ScnObjectInfo info = ObjectMovementAuthored(scene, fixture.Id);
                byte[] bytes = new byte[0x28C];
                bytes[0] = info.Id;
                bytes[1] = 1;
                bytes[2] = info.Times;
                bytes[3] = 1;
                bytes[0x25] = 0;
                bytes[0x48] = (byte)info.Type;
                bytes[0x4A] = info.LayerIndex;
                void Single(int offset, float value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), BitConverter.SingleToInt32Bits(value));
                Single(0x28, info.GameBoxPosition.X);
                Single(0x2C, info.GameBoxPosition.Y - 20f);
                Single(0x30, info.GameBoxPosition.Z);
                Single(0x34, info.GameBoxYRotation);
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x25C), int.MinValue + 1);
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x260), -9);
                bytes[0x264] = fixture.Completed ? (byte)7 : (byte)0;
                bytes[0x265] = 0xFF;
                bytes[0x266] = 0xAA;
                bytes[0x267] = 0x55;
                bytes[0x284] = 209;
                var read = (NativeRoadOriginalReader)typeof(OriginalSaveImporter).GetMethod("ReadObject",
                    BindingFlags.NonPublic | BindingFlags.Static).CreateDelegate(typeof(NativeRoadOriginalReader));
                var record = read(bytes, info, scene.GetSceneInfo(), Get<Data.GameResourceProvider>(), 0);
                Assert.That(record.HasCompleteNativeRoadState, Is.True);
                Assert.That(record.ScriptMoved, Is.EqualTo(0u));
                Get<SceneStateManager>().RestoreOverrides(new[] { new SavedSceneObject
                {
                    City = fixture.City, Scene = fixture.Room, Id = fixture.Id, State = record,
                } });
                scene = NativeRoadLoad(fixture.City, fixture.Room);
                var road = NativeRoad(scene, fixture.Id);
                Assert.That(road.InteractionCount, Is.EqualTo(int.MinValue + 1));
                Assert.That(road.InteractionState, Is.EqualTo(-9));
                Assert.That(road.ScriptMovementSpecialState, Is.EqualTo(209));
                Assert.That(road.NativeRoadCompleted, Is.EqualTo(fixture.Completed));
                Assert.That(road.RuntimeNonBlocking, Is.EqualTo(!fixture.Completed),
                    "OnLoad p5=1 precedes the completed-CVD cango0 tail; saved cango0 alone is not final.");
                Assert.That(road.ObjectInfo.SwitchState, Is.EqualTo(1));
                Assert.That(road.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(info.GameBoxPosition.Y - 20f));
                Assert.That(road.ScriptMovementPosition.y, Is.EqualTo((info.GameBoxPosition.Y - 20f) / 20f).Within(.0001f));
                Assert.That(road.HasNativeRoadActions, Is.False);
                yield return null;
                yield return null;
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene), "The raw-record fixture does not enter a real scene exit.");
                Assert.That(road.HasNativeRoadActions, Is.False);
                if (fixture.Completed)
                {
                    Assert.That(road.IsActivated, Is.True);
                    Assert.That(road.GetCvdModelRenderer(), Is.Not.Null);
                    Assert.That(road.GetCvdModelRenderer().GetCurrentAnimationTime(),
                        Is.EqualTo(road.GetCvdModelRenderer().GetDefaultAnimationDuration() * .99f).Within(.001f));
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadLegacyCountAndOpcode90FlagDoNotOptInUntilANewAcceptedNativeAction()
        {
            yield return BootAndEnter();
            using var waterProcess = new NativeWaterProcessScope();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            GameScene scene = NativeRoadLoad();
            var saves = Get<SaveManager>();
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            StripType17MetadataForLegacyFixture(snapshot);
            ProjectPreArchiveAndWaterLegacyFixture(snapshot);
            snapshot.KeepSceneEntryObjectChanges = null;
            snapshot.NativeThreePhaseCycle = null;
            var info = NativeRoad(scene, 1).ObjectInfo;
            var position = info.GameBoxPosition;
            position.Y -= 20f;
            snapshot.World.Single(row => row.City == "m06" && row.Scene == "2" && row.Id == 1).State =
                new SceneObjectStateOverride
                {
                    RoadMechanismInteractionCount = 2,
                    SwitchState = 0,
                    GameBoxPosition = position,
                    ScriptMoved = 1u,
                    ScriptMovementRecordEligible = true
                };
            Assert.That(((SaveSlotStore)Field(saves, "_slots")).Write(99, snapshot,
                value => (bool)Call(saves, "ValidateSnapshot", value)), Is.True);
            yield return ObjectMovementRestore99();
            var road = NativeRoad(Get<SceneManager>().GetCurrentScene(), 1);
            Assert.That(road.HasNativeRoadState, Is.False);
            Assert.That(road.InteractionCount, Is.EqualTo(2));
            Assert.That(road.ObjectInfo.ScriptMoved, Is.EqualTo(1u));
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            var rewritten = ObjectMovementRead99();
            Assert.That(rewritten.KeepSceneEntryObjectChanges, Is.False);
            Assert.That(rewritten.World.Single(row => row.City == "m06" && row.Scene == "2" && row.Id == 1)
                .State.HasNativeRoadState, Is.False);
            Get<MainMenu>().HideMenu();
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(1));
            Assert.That(road.HasNativeRoadState, Is.True);
            Assert.That(road.InteractionCount, Is.EqualTo(3));
            Assert.That(road.ObjectInfo.ScriptMoved, Is.EqualTo(1u), "Promotion does not invent or erase the independent90 flag.");
            Assert.That(ObjectMovementSaved(Get<SceneManager>().GetCurrentScene(), 1).HasCompleteNativeRoadState, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadFullDwordWrapKeepsUnsignedDirectionAndSignedHeightSeparate()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            var road = NativeRoad(scene, 1);
            Get<MainMenu>().ShowMenu();
            try
            {
                foreach (var fixture in new[] { (Before: int.MaxValue, After: int.MinValue, Velocity: 60f),
                             (Before: -1, After: 0, Velocity: -60f) })
                {
                    road.CancelNativeRoadActions();
                    road.RestoreNativeRoadState(NativeRoadRecord(fixture.Before, 0, false, true, road.ObjectInfo.GameBoxPosition));
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(1));
                    road.TickNativeRoadActions(scene, 0);
                    Assert.That(road.InteractionCount, Is.EqualTo(fixture.After));
                    Assert.That(road.NativeRoadVelocity, Is.EqualTo(fixture.Velocity).Within(.001f));
                    Assert.That(ObjectMovementSaved(scene, 1).RoadMechanismInteractionCount, Is.EqualTo(fixture.After));
                }
            }
            finally
            {
                Get<MainMenu>().HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadPointerSearchUsesTheCapturedSurface()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            var road = NativeRoad(scene, 1);
            var sample = NativeRoadOwnedFloor(scene, road);
            var map = scene.GetTilemap();
            int layer = road.ObjectInfo.LayerIndex;
            var deck = road.ObjectInfo.GameBoxPosition;
            road.RestoreNativeRoadState(NativeRoadRecord(0, 0, false, true, deck));
            var open = map.CapturePointerMap(layer, new HashSet<Vector2Int>());
            road.RestoreNativeRoadState(NativeRoadRecord(0, 0, false, false, deck));
            var closed = map.CapturePointerMap(layer, new HashSet<Vector2Int>());
            var point = sample.Position + Vector3.up * .1f;
            Assert.That(map.HasDirectMonsterRoute(layer, point, point), Is.False);
            road.RestoreNativeRoadState(NativeRoadRecord(0, 0, false, true, deck));
            var reopened = map.CapturePointerMap(layer, new HashSet<Vector2Int>());

            Vector2Int[] Search(Tilemap snapshot) => NpcPointerApproachPath.FindPath(snapshot, layer,
                sample.Tile, point, .2f, new HashSet<Vector2Int>());
            Assert.That(Search(open), Is.Not.Empty);
            Assert.That(Search(closed), Is.Empty, "The worker must not find the floor under the closed deck.");
            Assert.That(Search(reopened), Is.Not.Empty);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator NativeRoadPointerDetoursWhenTheBridgeClosesDuringMovement()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            var map = scene.GetTilemap();
            var road = NativeRoad(scene, 1);
            void Open(bool value) => road.RestoreNativeRoadState(NativeRoadRecord(0, 0, false, value, road.ObjectInfo.GameBoxPosition));
            foreach (int id in new[] { 2, 3 })
            {
                var other = NativeRoad(scene, id);
                other.RestoreNativeRoadState(NativeRoadRecord(0, 0, false, true, other.ObjectInfo.GameBoxPosition));
            }
            var start = new Vector2Int(163, 310);
            var end = new Vector2Int(163, 324);
            var from = map.GetWorldPosition(start, 0);
            var goal = map.GetWorldPosition(end, 0);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Open(false);
            Assert.That(map.HasDirectMonsterRoute(0, from, goal), Is.False);
            var blocked = map.CapturePointerMap(0, new HashSet<Vector2Int>());
            var route = blocked.FindPointerRoute(start, end, 0, new HashSet<Vector2Int>(), default);
            Assert.That(route.Length, Is.GreaterThan(1));
            Assert.That(route[^1], Is.EqualTo(end));

            // A ray hitting an open native deck is still a ground order.
            // Road 1 already blocks the direct approach to its neighbour.
            var owners = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            bool tested = false;
            for (int y = 315; y >= 310 && !tested; y--)
            {
                for (int x = 163; x >= 157; x--)
                {
                    if (!owners.TryGetObjectOwnerId(0, x, y, out int id) || id != 2)
                        continue;
                    var deck = map.RoutePosition(new Vector2Int(x, y), 0);
                    if (map.HasDirectMonsterRoute(0, goal, deck) ||
                        !map.AppendStairRoute(0, goal, deck, scene.MaxWalkingStep, new List<Vector3>()))
                        continue;
                    player.Transform.Position = goal;
                    Assert.That(movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [0] = (deck, true) }, false), Is.True);
                    Assert.That(((Engine.Navigation.Path)Field(movement, "_currentPath")).HasNextWayPoint(), Is.True);
                    tested = true;
                    break;
                }
            }
            Assert.That(tested, Is.True);
            foreach (bool groundTap in new[] { true, false })
            {
                Open(true);
                Assert.That(map.HasDirectMonsterRoute(0, from, goal), Is.True);
                movement.CancelMovement();
                player.Transform.Position = from;
                bool arrived = false;
                IEnumerator approach = null;
                if (groundTap)
                {
                    Assert.That(movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [0] = (goal, false) }, false), Is.True);
                }
                else
                {
                    approach = movement.ApproachFromPointerAsync(goal, null, .2f, new object(), () => true,
                        () => movement.GetTilePosition() == end, value => arrived = value, groundTarget: true);
                    while (!movement.IsMovementInProgress())
                    {
                        Assert.That(approach.MoveNext(), Is.True);
                        yield return null;
                    }
                }
                Open(false);
                bool detoured = false;
                for (int frame = 0; frame < 600; frame++)
                {
                    if (groundTap ? !movement.IsMovementInProgress() : !approach.MoveNext())
                        break;
                    var tile = movement.GetTilePosition();
                    detoured |= tile.x != start.x;
                    Assert.That(map.IsMonsterTileWalkable(tile, 0), Is.True, tile.ToString());
                    yield return null;
                }
                Assert.That(movement.GetTilePosition(), Is.EqualTo(end), $"ground tap {groundTap}");
                Assert.That(detoured, Is.True);
                Assert.That(groundTap || arrived, Is.True);
            }
        }

        private static void AssertNativeRoadRoutes(GameScene scene, RoadElevatorOrBlockerObject road)
        {
            var sample = NativeRoadOwnedFloor(scene, road);
            int layer = road.ObjectInfo.LayerIndex;
            var map = scene.GetTilemap();
            var route = new Queue<Vector3>();
            var deck = road.ObjectInfo.GameBoxPosition;
            Vector3 start = sample.Position;
            start.y = deck.Y / 20f + .1f;
            Vector3 next = start + Vector3.right * .05f;
            var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            Assert.That(NativeRoadCanGo(movement, start, next, out var height), Is.True);
            Assert.That(height, Is.EqualTo(start.y).Within(.001f));
            map.BuildMonsterRoute(layer, start, next, route);
            Assert.That(route.Count, Is.EqualTo(1));
            Assert.That(route.Peek().y, Is.EqualTo(height).Within(.001f));
            var snapshot = map.CapturePointerMap(layer, new HashSet<Vector2Int>());
            Assert.That(snapshot.RoutePosition(sample.Tile, layer).y, Is.EqualTo(height).Within(.001f));
            var steps = new List<Vector3>();
            Assert.That(map.AppendStairRoute(layer, start, sample.Position, scene.MaxWalkingStep, steps), Is.True);
            Assert.That(steps[^1].y, Is.EqualTo(height).Within(.001f));
            road.RestoreNativeRoadState(NativeRoadRecord(1, 0, false, false, deck));
            map.BuildMonsterRoute(layer, start, next, route);
            Assert.That(route, Is.Empty);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator NativeRoadActualRiderAndOrdinaryStepsUseNativeOwnerHeightAndPassability()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            var road = NativeRoad(scene, 1);
            var sample = NativeRoadOwnedFloor(scene, road);
            var nav = scene.GetTilemap().GetLayer(road.ObjectInfo.LayerIndex);
            int index = sample.Tile.x + sample.Tile.y * nav.Width;
            var position = road.ObjectInfo.GameBoxPosition;
            position.Y = nav.Tiles[index].GameBoxYPosition - 20f;
            Get<SceneStateManager>().SetNativeRoadState(scene.GetSceneInfo(), 1, 1, 0, 0, false, true, position);
            scene = NativeRoadLoad();
            road = NativeRoad(scene, 1);
            sample = NativeRoadOwnedFloor(scene, road, requireStanding: true);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, road.ObjectInfo.LayerIndex));
            movement.CancelMovement();
            Vector3 standing = sample.Position;
            standing.y = road.ObjectInfo.GameBoxPosition.Y / 20f + .1f;
            player.Transform.Position = standing;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That((bool)Call(movement, "IsNearOrOnTopOfPlatform"), Is.True, "The actual standing trigger registers the rider.");
            Vector3 next = standing + new Vector3(.01f, 0, 0);
            Assert.That(NativeRoadCanGo(movement, standing, next, out float ground), Is.True);
            Assert.That(ground, Is.EqualTo(road.ObjectInfo.GameBoxPosition.Y / 20f + .1f).Within(.0001f));
            Assert.That(ground, Is.LessThan(sample.Position.y - .5f), "A higher NAV floor cannot override the owned road.");
            Assert.That(movement.MoveTowardsOnCurrentLayer(next, MovementMode.Walk, .02f, 1f), Is.EqualTo(MovementResult.Completed));
            Assert.That(player.Transform.Position.y, Is.EqualTo(ground).Within(.0001f));
            // Odd count is required for native standing. A second accepted
            // touch would be even and intentionally remove that floor. Prepare
            // an explicit count0 record, enqueue the real first touch while the
            // world is paused, and register the physical rider before its first
            // motion callback. No trigger callback is invoked by the test.
            road.RestoreNativeRoadState(NativeRoadRecord(0, 0, false, true, road.ObjectInfo.GameBoxPosition));
            yield return Wait(() => !(bool)Call(movement, "IsNearOrOnTopOfPlatform"), "old standing contact leaves");
            Get<MainMenu>().ShowMenu();
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(1));
            player.Transform.Position = standing;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return Wait(() => (bool)Call(movement, "IsNearOrOnTopOfPlatform"), "physical rider registers before motion");
            float riderOrigin = road.ObjectInfo.GameBoxPosition.Y;
            var lateObject = new GameObject("[Test] Native Road rider LateUpdate sample");
            var lateSampler = lateObject.AddComponent<NativeRoadRiderLateSampler>();
            int sampledFrame = -1;
            float sampledPlayerY = float.NaN, sampledRoadY = float.NaN, sampledClock = float.NaN;
            try
            {
#if UNITY_EDITOR
                int movementOrder = UnityEditor.MonoImporter.GetExecutionOrder(
                    UnityEditor.MonoScript.FromMonoBehaviour(movement));
                Assert.That(movementOrder, Is.LessThan(32000), "The sampler runs after the production Actor LateUpdate.");
#endif
                lateSampler.Observe = () =>
                {
                    // Store both heights during the same post-Actor callback.
                    // The test coroutine resumes before a later LateUpdate;
                    // comparing live fields there would mix two world frames.
                    if (!road.HasNativeRoadActions || road.ObjectInfo.GameBoxPosition.Y >= riderOrigin - 2f)
                        return;
                    sampledPlayerY = player.Transform.Position.y;
                    sampledRoadY = road.ObjectInfo.GameBoxPosition.Y;
                    sampledClock = road.NativeRoadClock;
                    sampledFrame = Time.frameCount;
                };
                Call(Get<MainMenu>(), "ToggleMainMenu");
                Assert.That(Get<MainMenu>().IsOpen, Is.False);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(GameTimeProvider.Instance.IsPaused, Is.False);
                yield return Wait(() => road.ObjectInfo.GameBoxPosition.Y < riderOrigin - 2f,
                    "the real accepted Road motion carries an already-registered rider");
                int firstMotionFrame = Time.frameCount;
                yield return Wait(() => sampledFrame >= firstMotionFrame,
                    "a real post-Actor LateUpdate samples the moving Road and rider in the same frame");
                Debug.Log($"[NativeRoadRiderLate] sampledFrame={sampledFrame} observedFrame={Time.frameCount} " +
                    $"clock={sampledClock:G9} infoY={sampledRoadY:G9} playerY={sampledPlayerY:G9}");
                Assert.That(sampledClock, Is.GreaterThan(0f));
                Assert.That(sampledRoadY, Is.LessThan(riderOrigin - 2f));
                Assert.That(sampledPlayerY, Is.EqualTo(sampledRoadY / 20f + .1f).Within(.001f),
                    "Native Info height is sampled once, without an extra platform carry delta.");
            }
            finally
            {
                lateSampler.Observe = null;
                UnityEngine.Object.DestroyImmediate(lateObject);
            }
            road.CancelNativeRoadActions();
            standing = player.Transform.Position;
            next = standing + new Vector3(.01f, 0, 0);
            nav = scene.GetTilemap().GetLayer(road.ObjectInfo.LayerIndex);
            index = sample.Tile.x + sample.Tile.y * nav.Width;
            byte distance = nav.Tiles[index].DistanceToNearestObstacle;
            try
            {
                nav.Tiles[index].DistanceToNearestObstacle = 1;
                Assert.That(NativeRoadCanGo(movement, standing, next, out _), Is.False,
                    "Road ground cannot bypass the native ordinary AND distance>1 gate.");
            }
            finally
            {
                nav.Tiles[index].DistanceToNearestObstacle = distance;
            }
            road.RestoreNativeRoadState(NativeRoadRecord(2, 0, false, false, road.ObjectInfo.GameBoxPosition));
            yield return Wait(() => !(bool)Call(movement, "IsNearOrOnTopOfPlatform"),
                "cango0 releases the actual standing component and physics contact");
            Assert.That(NativeRoadCanGo(movement, standing, next, out _), Is.False,
                "A cango0 owned tile is blocked even without a standing controller and with walkable NAV.");
            Assert.That(road.GetGameEntity().GetComponent<SceneObjectMeshCollider>(), Is.Null,
                "The exact native owner gate replaces the larger raw mesh blocker in the new path.");
            road.RestoreNativeRoadState(NativeRoadRecord(2, 0, false, true, road.ObjectInfo.GameBoxPosition));
            Assert.That(NativeRoadCanGo(movement, standing, next, out float evenGround), Is.True);
            Assert.That(evenGround, Is.EqualTo(sample.Position.y + .1f).Within(.0001f),
                "A cango1 even count returns NAV rather than InfoY.");
            bool edgeChecked = false;
            var map = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            foreach (var candidateRoad in scene.GetAllSceneObjects().Values.OfType<RoadElevatorOrBlockerObject>())
            {
                if (!candidateRoad.IsActivated)
                    continue;
                Bounds raw = (Bounds)Call(candidateRoad, "GetMeshBounds");
                var transform = ((GameObject)candidateRoad.GetGameEntity().NativeObject).transform;
                Vector3 center = transform.TransformPoint(raw.center);
                var layerInfo = scene.GetTilemap().GetLayer(candidateRoad.NativeMapLayer);
                int minX = layerInfo.Width - 1, minY = layerInfo.Height - 1, maxX = 0, maxY = 0;
                foreach (int sx in new[] { -1, 1 })
                    foreach (int sy in new[] { -1, 1 })
                        foreach (int sz in new[] { -1, 1 })
                        {
                            Vector3 corner = raw.center + Vector3.Scale(raw.extents, new Vector3(sx, sy, sz));
                            Vector2Int cell = scene.GetTilemap().GetTilePosition(transform.TransformPoint(corner), candidateRoad.NativeMapLayer);
                            minX = Math.Min(minX, cell.x);
                            minY = Math.Min(minY, cell.y);
                            maxX = Math.Max(maxX, cell.x);
                            maxY = Math.Max(maxY, cell.y);
                        }
                for (int y = Math.Max(0, minY); y <= Math.Min(layerInfo.Height - 1, maxY) && !edgeChecked; y++)
                    for (int x = Math.Max(0, minX); x <= Math.Min(layerInfo.Width - 1, maxX) && !edgeChecked; x++)
                    {
                        var tile = layerInfo.Tiles[x + y * layerInfo.Width];
                        if (!tile.IsWalkable() || tile.DistanceToNearestObstacle <= 1 ||
                            map.TryGetObjectOwnerId(candidateRoad.NativeMapLayer, x, y, out _))
                            continue;
                        Vector3 target = scene.GetTilemap().GetWorldPosition(new Vector2Int(x, y), candidateRoad.NativeMapLayer);
                        Vector3 inBox = target;
                        inBox.y = center.y;
                        if (!raw.Contains(transform.InverseTransformPoint(inBox)))
                            continue;
                        Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, candidateRoad.NativeMapLayer));
                        candidateRoad.RestoreNativeRoadState(NativeRoadRecord(0, 0, false, false, candidateRoad.ObjectInfo.GameBoxPosition));
                        Assert.That(NativeRoadCanGo(movement, target, target, out _), Is.True,
                            "A walkable unowned cell inside the old raw box is not a native Road obstacle.");
                        Assert.That(candidateRoad.GetGameEntity().GetComponent<SceneObjectMeshCollider>(), Is.Null);
                        TestContext.WriteLine($"Actual raw-box-only walkable edge checked: road{candidateRoad.ObjectInfo.Id}, tile{x},{y}.");
                        edgeChecked = true;
                    }
                if (edgeChecked)
                    break;
            }
            if (!edgeChecked)
                TestContext.WriteLine("No raw-box-only walkable empty-owner tile found in this resource fixture; exact owner, blocked-cell and raw-collider removal assertions still executed.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadGeneric87ActualScriptAndSlotKeepTheSingleSubstateWithoutCreatingMotion()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            GameScene scene = NativeRoadLoad("m18", "1");
            var road = NativeRoad(scene, 4);
            using var script = new NativeDoorScriptScope(4, group: false);
            yield return Wait(() => road.NativeAnimationTime > .05f, "real SCE87 controls the Road CVD clock");
            Assert.That(road.ScriptMovementSpecialState, Is.EqualTo(2));
            Assert.That(road.InteractionCount, Is.Zero);
            Assert.That(road.HasNativeRoadActions, Is.False);
            Assert.That(road.RuntimeNonBlocking, Is.True);
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            var saved = ObjectMovementRead99().World.Single(row => row.City == "m18" && row.Scene == "1" && row.Id == 4).State;
            Assert.That(saved.ScriptMovementSpecialState, Is.EqualTo(2));
            Assert.That(saved.HasCompleteNativeRoadState, Is.True);
            yield return ObjectMovementRestore99();
            road = NativeRoad(Get<SceneManager>().GetCurrentScene(), 4);
            Assert.That(road.ScriptMovementSpecialState, Is.EqualTo(2));
            Assert.That(road.NativeAnimationTime, Is.Zero);
            Assert.That(road.NativeRoadCompleted, Is.False);
            Assert.That(road.HasNativeRoadActions, Is.False);
            yield return null;
            Assert.That(road.NativeAnimationTime, Is.Zero, "Loading the SubObj byte does not replay87 or an action queue.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadExplicitEndpointWriterKeepsTheIndependentOpcode90Suppression()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            var road = NativeRoad(scene, 44);
            var map = Get<MinimapManager>().GetInteractionObjectMap(scene);
            var authored = (ScnObjectInfo[])Field(map, "_authored");
            int allocation = Array.FindIndex(authored, value => value.Id == 44);
            Get<MainMenu>().ShowMenu();
            try
            {
                Pal3.Instance.Execute(new SceneMoveObjectCommand(44, 40, 0, 0, 1f));
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(44));
                scene.TickScriptObjectMovements(.1f);
                Assert.That(road.ObjectInfo.IsNonBlocking, Is.Zero);
                Assert.That(road.HasPendingScriptMovement, Is.True);
                Assert.That(((Array)Field(map, "_placementModes")).GetValue(allocation).ToString(), Is.EqualTo("CommonSuppressed"));
                int[][] first = NativeDoorOwners(scene);
                Vector3 afterFirst = road.ScriptMovementPosition;
                scene.TickScriptObjectMovements(.1f);
                Assert.That(road.ScriptMovementPosition.x, Is.Not.EqualTo(afterFirst.x));
                NativeDoorAssertOwners(scene, first);
                for (int i = 0; i < 10; i++)
                    scene.TickScriptObjectMovements(.1f);
                Assert.That(road.HasPendingScriptMovement, Is.False);
                Assert.That(((Array)Field(map, "_placementModes")).GetValue(allocation).ToString(), Is.EqualTo("CommonOwned"));
                Assert.That(((int[])Field(map, "_poseUpdateDepth"))[allocation], Is.Zero);
                Assert.That(ObjectMovementOwnedCells(scene, 44), Is.Not.Empty);
            }
            finally
            {
                Get<MainMenu>().HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadOrdinaryDestinationUsesTheActualLaterOwnerAfterARealOpcode90Move()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            var road = NativeRoad(scene, 1);
            var other = NativeRoad(scene, 2);
            var sample = NativeRoadOwnedFloor(scene, road);
            var low = road.ObjectInfo.GameBoxPosition;
            low.Y = sample.Position.y * 20f - 20f;
            Get<SceneStateManager>().SetNativeRoadState(scene.GetSceneInfo(), 1, 1, 0, 0, false, true, low);
            scene = NativeRoadLoad();
            road = NativeRoad(scene, 1);
            other = NativeRoad(scene, 2);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var to = road.ObjectInfo.GameBoxPosition;
            var from = other.ObjectInfo.GameBoxPosition;
            Get<MainMenu>().ShowMenu();
            try
            {
                Pal3.Instance.Execute(new SceneMoveObjectCommand(2, to.X - from.X, to.Y - from.Y, to.Z - from.Z, .04f));
                scene.TickScriptObjectMovements(.1f);
                sample = NativeRoadOwnedFloor(scene, other);
                Assert.That(other.InteractionCount, Is.Zero);
                Assert.That(other.RuntimeNonBlocking, Is.True);
                Assert.That(Get<MinimapManager>().TryGetNativeRoadPassability(scene, 1, 0, sample.Position, out _), Is.False);
                Assert.That(Get<MinimapManager>().TryGetNativeRoadPassability(scene, 2, 0, sample.Position, out bool passable), Is.True);
                Assert.That(passable, Is.True);
                Vector3 current = sample.Position;
                current.y = low.Y / 20f + .1f;
                player.Transform.Position = current;
                Assert.That(NativeRoadCanGo(movement, current, sample.Position, out float actualGround), Is.True);
                Assert.That(actualGround, Is.EqualTo(sample.Position.y + .1f).Within(.0001f),
                    "The later owner's count0 selects NAV, never the first Road's lower InfoY.");
            }
            finally
            {
                Get<MainMenu>().HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRoadOrdinaryOwnerGateWorksWithStaleHudAndRejectsAnOldSceneReference()
        {
            yield return BootAndEnter();
            GameScene scene = NativeRoadLoad();
            var road = NativeRoad(scene, 1);
            var sample = NativeRoadOwnedFloor(scene, road);
            road.RestoreNativeRoadState(NativeRoadRecord(0, 0, false, false, road.ObjectInfo.GameBoxPosition));
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var minimap = Get<MinimapManager>();
            var tiles = scene.GetTilemap();
            Assert.That(tiles.GroundOwners, Is.Not.Null);
            var hud = typeof(MinimapManager).GetField("_currentTilemap", Members);
            object oldHud = hud.GetValue(minimap);
            try
            {
                hud.SetValue(minimap, null);
                Assert.That(scene.CanInitializeNativeObjectOwnership, Is.True);
                Assert.That(minimap.GetNativeObjectOwnershipMap(scene), Is.SameAs(tiles.GroundOwners));
                Assert.That(NativeRoadCanGo(movement, sample.Position, sample.Position, out _), Is.False,
                    "The native Road cango0 gate remains live without a HUD tilemap and without standing.");
                Assert.That(scene.GetTilemap().HasDirectMonsterRoute(road.ObjectInfo.LayerIndex, sample.Position, sample.Position),
                    Is.False, "A closed Road cannot be a pursuit destination.");
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, road.ObjectInfo.LayerIndex));
                movement.CancelMovement();
                player.Transform.Position = sample.Position;
                Assert.That(movement.RecoverStuckPlayer(scene), Is.EqualTo("已移至最近的可通行位置。"));
                Assert.That(player.Transform.Position, Is.Not.EqualTo(sample.Position));
                road.RestoreNativeRoadState(NativeRoadRecord(0, 0, false, true, road.ObjectInfo.GameBoxPosition));
                Assert.That(scene.GetTilemap().HasDirectMonsterRoute(road.ObjectInfo.LayerIndex, sample.Position, sample.Position),
                    Is.True, "Reopening the same Road should immediately allow pursuit.");
                player.Transform.Position = sample.Position;
                Assert.That(movement.RecoverStuckPlayer(scene), Is.EqualTo("当前位置可以通行，无需脱困。"));
                Assert.That(player.Transform.Position, Is.EqualTo(sample.Position));
            }
            finally
            {
                hud.SetValue(minimap, oldHud);
            }
            NativeRoadLoad("m05", "3");
            Assert.That(tiles.GroundOwners, Is.Null);
            Assert.That(scene.CanInitializeNativeObjectOwnership, Is.False);
            Assert.That(minimap.GetNativeObjectOwnershipMap(scene), Is.Null);
            Assert.That(minimap.TryGetNativeRoadPassability(scene, 1, 0, sample.Position, out _), Is.False);
        }

    }
}
#endif
