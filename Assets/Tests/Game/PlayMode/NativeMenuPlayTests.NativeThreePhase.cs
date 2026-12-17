// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.IO;
    using Engine.Core.Abstraction;
    using Engine.Services;
    using Actor.Controllers;
    using Camera;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.DataReader.Nav;
    using Core.Primitives;
    using Data;
    using Dev;
    using Engine.Extensions;
    using GamePlay;
    using GameSystems.Minimap;
    using GameSystems.Team;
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
        private static readonly (string Room, int Source, int FirstBridge)[] ThreePhaseRooms =
        {
            ("1", 23, 8), ("2", 24, 8), ("3", 10, 12), ("4", 12, 13)
        };

        private static NativeThreePhaseProcessState ThreePhaseProcess => Get<SceneStateManager>().NativeThreePhase;

        private sealed class ThreePhaseColdProcessScope : IDisposable
        {
            private readonly NativeThreePhaseProcessState.Memento _previous = ThreePhaseProcess.CaptureMemento();

            internal ThreePhaseColdProcessScope()
            {
                // Test isolation only. Product Reset deliberately retains slot,
                // shared callback flags and cached distance across stories.
                ThreePhaseProcess.RestoreMemento(new NativeThreePhaseProcessState().CaptureMemento());
            }

            public void Dispose()
            {
                var scene = Get<SceneManager>().GetCurrentScene();
                if (scene != null)
                {
                    foreach (var source in scene.GetAllSceneObjects().Values.OfType<ThreePhaseSwitchObject>())
                        source.CancelNativeThreePhaseActions();
                    scene.SetNativeMechanismPlayerControl(true);
                }
                Get<MainMenu>().HideMenu();
                var camera = Get<CameraManager>();
                camera.BindNativeThreePhasePlayer();
                typeof(CameraManager).GetField("_nativeThreePhaseSpring", Members).SetValue(camera, false);
                ThreePhaseProcess.RestoreMemento(_previous);
            }
        }

        private static GameScene ThreePhaseLoad(string room)
        {
            Get<MainMenu>().HideMenu();
            GameScene scene = Get<SceneManager>().LoadScene("m13", room);
            ThreePhaseAssertRealAllocations(scene, room);
            return NativeRoadPrepareScene(scene);
        }

        private static void ThreePhaseAssertRealAllocations(GameScene scene, string room)
        {
            int[] bridges = room switch
            {
                "1" => Enumerable.Range(8, 14).ToArray(),
                "2" => Enumerable.Range(8, 12).ToArray(),
                "3" => new[] { 12, 13 },
                "4" => new[] { 13, 14 },
                _ => throw new ArgumentOutOfRangeException(nameof(room)),
            };
            int[] switches = room switch
            {
                "1" => new[] { 23, 24, 27, 28 },
                "2" => new[] { 24, 25, 26, 27 },
                "3" => new[] { 10 },
                "4" => new[] { 12 },
                _ => throw new ArgumentOutOfRangeException(nameof(room)),
            };
            CollectionAssert.AreEqual(bridges, scene.GetAllSceneObjects().Values.OfType<ThreePhaseBridgeObject>()
                .Select(item => item.ObjectInfo.Id).OrderBy(id => id).ToArray(), "Every actual54 allocation must be constructed.");
            CollectionAssert.AreEqual(switches, scene.GetAllSceneObjects().Values.OfType<ThreePhaseSwitchObject>()
                .Select(item => item.ObjectInfo.Id).OrderBy(id => id).ToArray(), "Every actual55 allocation must be constructed.");
        }

        private static IEnumerator ThreePhaseSettleEntry()
        {
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "real m13 entry finishes");
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            AssertQaAudioMuted();
        }

        private static ThreePhaseSwitchObject ThreePhaseSource(GameScene scene, int id) =>
            (ThreePhaseSwitchObject)scene.GetSceneObject(id);

        private static ThreePhaseBridgeObject[] ThreePhaseBridges(GameScene scene, ThreePhaseSwitchObject source) =>
            scene.GetAllSceneObjects().Values.OfType<ThreePhaseBridgeObject>()
                .Where(item => item.ObjectInfo.LinkedObjectGroupId == (int)source.ObjectInfo.GetParameterValue(0)).ToArray();

        private static Vector3 ThreePhaseExpectedCameraTarget(GameScene scene, ThreePhaseSwitchObject source)
        {
            Assert.That(source.IsNativeThreePhase, Is.True, "Source switch must be in native three-phase mode.");
            var rawBoxField = typeof(NativeThreePhaseObject).GetField("_nativeRawBox", Members);
            Assert.That(rawBoxField, Is.Not.Null, "NativeThreePhaseObject._nativeRawBox cache field must exist.");

            int group = (int)source.ObjectInfo.GetParameterValue(0);
            int matchedBridges = 0;
            bool selected = false;
            float minRawBoxY = 100000f;
            GameBoxVector3 selectedOrigin = default;

            foreach (SceneObject sceneObject in scene.GetSceneObjects())
            {
                if (sceneObject is not ThreePhaseBridgeObject bridge ||
                    !bridge.IsNativeThreePhase ||
                    bridge.ObjectInfo.LinkedObjectGroupId != group)
                {
                    continue;
                }

                matchedBridges++;
                var cachedBox = (NativeMinimapObjectMap.NativeObb?)rawBoxField.GetValue(bridge);
                if (bridge.ModelType == SceneObjectModelType.PolModel && !string.IsNullOrEmpty(bridge.ModelFileVirtualPath))
                {
                    Assert.That(cachedBox.HasValue, Is.True,
                        $"Native raw OBB cache must already be initialized for bridge {bridge.ObjectInfo.Id}.");
                }

                if (!cachedBox.HasValue)
                {
                    continue;
                }

                NativeMinimapObjectMap.NativeObb box = cachedBox.Value;
                if (box.Transform.m13 < minRawBoxY)
                {
                    minRawBoxY = box.Transform.m13;
                    selectedOrigin = new GameBoxVector3(box.Transform.m03, box.Transform.m13, box.Transform.m23);
                    selected = true;
                }
            }

            Assert.That(matchedBridges, Is.GreaterThan(0), "At least one native matching-group bridge must exist.");
            Assert.That(selected, Is.True, "At least one cached matching-group raw box must have m13 < 100000.");
            return selectedOrigin.ToUnityPosition();
        }

        private static void ThreePhasePositionPlayer(GameScene scene, ThreePhaseSwitchObject source)
        {
            int id = Get<PlayerActorManager>().GetPlayerActorId();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(id, source.ObjectInfo.LayerIndex));
            scene.GetActorGameEntity(id).Transform.Position = source.ObjectInfo.GameBoxPosition.ToUnityPosition() +
                new Vector3(.1f, .1f, .1f);
            scene.GetActorGameEntity(id).Transform.Forward =
                (source.ObjectInfo.GameBoxPosition.ToUnityPosition() - scene.GetActorGameEntity(id).Transform.Position).normalized;
            Physics.SyncTransforms();
        }

        private static void ThreePhaseTouch(GameScene scene, ThreePhaseSwitchObject source)
        {
            ThreePhasePositionPlayer(scene, source);
            // The production player coordinator supplies touch1. The selected
            // target and initial player position are controlled explicitly.
            IEnumerator routine = (IEnumerator)Call(Get<PlayerGamePlayManager>(), "InteractWithSceneObjectAsync", source, true);
            IEnumerator driver = PlayerGamePlayManager.RunInteractionAsync(routine, () => false);
            try
            {
                Assert.That(driver.MoveNext(), Is.False);
            }
            finally { (driver as IDisposable)?.Dispose(); }
            Assert.That(source.HasNativeThreePhaseActions, Is.True);
            Assert.That(source.NativeInteractionState, Is.EqualTo(1));
        }

        private static IEnumerator ThreePhaseFinish(ThreePhaseSwitchObject source)
        {
            yield return Wait(() => !source.HasNativeThreePhaseActions, "native55 check,2.6 rotation,2 bridge and enable");
            Assert.That(source.NativeInteractionState, Is.Zero);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            AssertQaAudioMuted();
        }

        private static void ThreePhaseSave99()
        {
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseAllFourRoomsRunFourNativePhasesWithRawAxesAndGroupSynchronization()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            foreach (var room in ThreePhaseRooms)
            {
                Pal3.Instance.Execute(new ResetGameStateCommand());
                ThreePhaseProcess.RestoreCycle(-1);
                GameScene scene = ThreePhaseLoad(room.Room);
                yield return ThreePhaseSettleEntry();
                var source = ThreePhaseSource(scene, room.Source);
                source.NativePhase = 0;
                var bridges = ThreePhaseBridges(scene, source);
                int axis = (int)source.ObjectInfo.GetParameterValue(1);
                float sign = axis == 0 ? source.ObjectInfo.GetParameterValue(3) < 0 ? 1 : -1 :
                    source.ObjectInfo.GetParameterValue(3) < 0 ? -1 : 1;
                Assert.That(source.ObjectInfo.GetParameterValue(2), Is.EqualTo(74.6f));
                foreach (var bridge in bridges)
                    Assert.That(bridge.ObjectInfo.GameBoxPosition.ToUnityPosition(), Is.EqualTo(Vector3.zero),
                        "Fresh54 does not apply the legacy minus-distance offset.");
                for (int phase = 0; phase < 4; phase++)
                {
                    ThreePhaseTouch(scene, source);
                    if (phase == 0)
                    {
                        yield return Wait(() => Field(Get<CameraManager>(), "_fixedLookAtPoint") != null, "native fixed raw-OBB camera target");
                        var expectedPoint = ThreePhaseExpectedCameraTarget(scene, source);
                        Assert.That((Vector3?)Field(Get<CameraManager>(), "_fixedLookAtPoint"), Is.EqualTo(expectedPoint));
                    }
                    yield return ThreePhaseFinish(source);
                    float expected = phase == 0 ? sign * 74.6f : phase == 2 ? -sign * 74.6f : 0f;
                    foreach (var bridge in bridges)
                    {
                        var p = bridge.ObjectInfo.GameBoxPosition;
                        Assert.That(axis == 0 ? p.X : p.Y, Is.EqualTo(expected).Within(.001f));
                        Assert.That(bridge.ScriptMovementPosition, Is.EqualTo(p.ToUnityPosition()));
                        Assert.That(ObjectMovementSaved(scene, bridge.ObjectInfo.Id).NativeThreePhaseRecord, Is.Not.Null);
                        Assert.That(Get<MinimapManager>().TryGetNativeThreePhaseStoredRect(scene, bridge.ObjectInfo.Id, out var rect), Is.True);
                        Assert.That(bridge.ObjectInfo.TileMapTriggerRect, Is.EqualTo(rect));
                        if (bridge.ObjectInfo.GetParameterValue(5) > 0f)
                            Assert.That(ObjectMovementOwnedCells(scene, bridge.ObjectInfo.Id), Is.Empty);
                    }
                    foreach (var item in scene.GetAllSceneObjects().Values.OfType<ThreePhaseSwitchObject>())
                    {
                        Assert.That(item.NativePhase, Is.EqualTo((phase + 1) % 4));
                        Assert.That(item.ObjectInfo.GameBoxZRotation,
                            Is.EqualTo(phase == 0 ? 30f : phase == 2 ? -30f : 0f).Within(.001f));
                    }
                    Assert.That(ThreePhaseProcess.Cycle, Is.EqualTo(phase));
                    Assert.That(source.ObjectInfo.Times, Is.EqualTo(255));
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseLinearMidpointsPreserveCameraBindingsAndNativeSpring()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 23);
            source.NativePhase = 0;
            ThreePhaseTouch(scene, source);
            var time = GameTimeProvider.Instance;
            Func<bool> oldPause = time.PauseRequested;
            try
            {
                yield return Wait(() => source.ObjectInfo.GameBoxZRotation > 0f, "real check completes before controlled callback samples");
                time.PauseRequested = () => true;
                // The real check has completed. Only subsequent object
                // callbacks use controlled deltas; actor/input updates are not
                // presented as an original-machine frame-rate simulation.
                float before = source.ObjectInfo.GameBoxZRotation;
                scene.TickScriptObjectMovements(.65f);
                Assert.That(source.ObjectInfo.GameBoxZRotation - before, Is.EqualTo(7.5f).Within(.01f));
                while (source.ObjectInfo.GameBoxZRotation < 30f)
                    scene.TickScriptObjectMovements(.05f);
                var bridge = (ThreePhaseBridgeObject)scene.GetSceneObject(8);
                float start = bridge.ObjectInfo.GameBoxPosition.X;
                scene.TickScriptObjectMovements(0f);
                Assert.That(bridge.ObjectInfo.GameBoxPosition.X, Is.EqualTo(start), "Zero-delta still polls the native writer without inventing displacement.");
                Assert.That(Get<MinimapManager>().TryGetNativeThreePhaseStoredRect(scene, 8, out var zeroRect), Is.True);
                Assert.That(bridge.ObjectInfo.TileMapTriggerRect, Is.EqualTo(zeroRect));
                var camera = Get<CameraManager>();
                Assert.That((Vector3?)Field(camera, "_fixedLookAtPoint"),
                    Is.EqualTo(ThreePhaseExpectedCameraTarget(scene, source)));
                Assert.That((bool)Field(camera, "_nativeThreePhaseSpring"), Is.True);
                scene.TickScriptObjectMovements(.5f);
                Assert.That(bridge.ObjectInfo.GameBoxPosition.X - start, Is.EqualTo(-74.6f * .25f).Within(.001f));
                while (source.HasNativeThreePhaseActions)
                    scene.TickScriptObjectMovements(.05f);
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.Null);
                Assert.That(Field(camera, "_lookAtGameEntity"), Is.Null);
            }
            finally { time.PauseRequested = oldPause; }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseFinishedBridgeFollowsSwitchedLeaderAndRetainsOrbitInput()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            using var formation = new GhostFrameDomainFormationScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 23);
            source.NativePhase = 0;
            ThreePhaseTouch(scene, source);
            yield return ThreePhaseFinish(source);
            var camera = Get<CameraManager>();
            var players = Get<PlayerActorManager>();
            var team = Get<TeamManager>();
            int originalLeader = players.GetPlayerActorId();
            Vector3 originalPosition = scene.GetActorGameEntity(originalLeader).Transform.Position;
            Vector3 originalOffset = (Vector3)Field(camera, "_cameraOffset");
            var cameraTransform = (ITransform)Field(camera, "_cameraTransform");
            Vector3 cameraPosition = cameraTransform.Position;
            Vector3 originalLookAt = (Vector3)Field(camera, "_actualLookAtPoint");
            try
            {
                Assert.That(originalLeader, Is.Zero);
                team.AddActor((PlayerActorId)0);
                team.AddActor((PlayerActorId)1);
                Assert.That(scene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
                // Exercise the same user request as leader switching. It does
                // not issue a camera focus command that could mask the old binding.
                Pal3.Instance.Execute(new SwitchPlayerActorRequest());
                Assert.That(players.GetPlayerActorId(), Is.EqualTo(1));
                var previousLeader = scene.GetActorGameEntity(originalLeader);
                var leader = scene.GetActorGameEntity(1);
                Assert.That(previousLeader.GetComponent<ActorController>().IsActive, Is.False);
                Vector3 frozenPosition = previousLeader.Transform.Position;
                var map = scene.GetTilemap();
                var layer = map.GetLayer(0);
                Vector2Int? destination = null;
                for (int index = 0; index < layer.Tiles.Length; index++)
                {
                    var tile = new Vector2Int(index % layer.Width, index / layer.Width);
                    if (layer.Tiles[index].DistanceToNearestObstacle <= 1 ||
                        Vector3.Distance(map.GetWorldPosition(tile, 0), frozenPosition) < 3f ||
                        Vector3.Distance(map.GetWorldPosition(tile, 0), originalLookAt) < 3f ||
                        scene.GetAllSceneObjects().Values.Any(item => item.IsActivated && item.ObjectInfo.LayerIndex == 0 &&
                            !item.ObjectInfo.TileMapTriggerRect.IsEmpty &&
                            item.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(tile.x, tile.y)))
                        continue;
                    destination = tile;
                    break;
                }
                Assert.That(destination.HasValue, Is.True, "The real m13 NAV must offer a clear separated camera-follow target.");
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(1, 0));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(1, destination.Value.x, destination.Value.y));
                // Controlled placement, followed by ordinary world Update and
                // LateUpdate: never write the camera target or invoke its updater.
                yield return null;
                yield return Wait(() => Vector3.Distance((Vector3)Field(camera, "_actualLookAtPoint"), leader.Transform.Position) < .05f,
                    "After the bridge and real leader switch, the live camera follows the new role rather than the inactive old role.");
                Assert.That(Vector3.Distance((Vector3)Field(camera, "_lastLookAtPoint"), leader.Transform.Position), Is.LessThan(.001f));
                Assert.That(previousLeader.Transform.Position, Is.EqualTo(frozenPosition));
                Assert.That(Vector3.Distance(cameraTransform.Position, cameraPosition), Is.GreaterThan(.5f),
                    "The installed scene camera must visibly follow the switched role.");
                Assert.That((bool)Field(camera, "_nativeThreePhaseSpring"), Is.True);
                yield return GhostAiFrameAssertActualOrbitInput(camera);
                AssertQaAudioMuted();
            }
            finally
            {
                if (ReferenceEquals(Get<SceneManager>().GetCurrentScene(), scene))
                {
                    Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(originalLeader));
                    scene.GetActorGameEntity(originalLeader).Transform.Position = originalPosition;
                }
                GhostMechanicsSet(camera, "_cameraOffset", originalOffset);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseHiddenSourceAndPeersKeepPollingWithoutImplicitOwnerRepaint()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("2");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 24);
            source.NativePhase = 0;
            ThreePhaseTouch(scene, source);
            yield return Wait(() => source.ObjectInfo.GameBoxZRotation > 0f, "native rotation starts");
            string[] owners = ObjectMovementOwnedCells(scene, 25);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(24, 0));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(25, 0));
            yield return ThreePhaseFinish(source);
            Assert.That(source.IsActivated, Is.False);
            var peer = ThreePhaseSource(scene, 25);
            Assert.That(peer.ObjectInfo.GameBoxZRotation, Is.EqualTo(30f));
            CollectionAssert.AreEqual(owners, ObjectMovementOwnedCells(scene, 25));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(25, 1));
            Assert.That(Quaternion.Angle(peer.GetGameEntity().Transform.Rotation,
                new GameBoxVector3(peer.ObjectInfo.GameBoxXRotation, peer.ObjectInfo.GameBoxYRotation, 30f).ToUnityQuaternion()), Is.LessThan(.001f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseFormal124IsRejectedAndRealPlayerCoordinatorStartsTouchOne()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 10);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(10));
            yield return null;
            Assert.That(source.HasNativeThreePhaseActions, Is.False);
            Assert.That(source.NativeInteractionState, Is.Zero);
            ThreePhaseTouch(scene, source);
            yield return ThreePhaseFinish(source);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseBusyAndRawPayloadRestoreWithoutRestartingAnActionQueue()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            using var slots = new SceneStorageSlotScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 23);
            // This full bundle represents an archive taken while an action was
            // busy; the native archive contains no scheduler queue.
            var record = source.NativeThreePhaseRecord with
            {
                InteractionCount = int.MinValue,
                InteractionState = 1,
                AnimationCompleted = 253,
                NonBlocking = 7,
                SubPosition = new GameBoxVector3(1, 2, 3),
                SubVelocity = new GameBoxVector3(-4, 5, 6),
                SubBoxState = 251,
                SubTime = -7.25f
            };
            var updatedInfo = source.ObjectInfo;
            updatedInfo.IsNonBlocking = 7;
            source.ObjectInfo = updatedInfo;
            Get<SceneStateManager>().SetNativeThreePhaseState(scene.GetSceneInfo(), 23, record, 249, source.ObjectInfo);
            scene.RestoreObjectState(23);
            ThreePhaseSave99();
            var saved = ObjectMovementRead99();
            Assert.That(saved.NativeThreePhaseCycle, Is.EqualTo(-1));
            yield return ObjectMovementRestore99();
            source = ThreePhaseSource(Get<SceneManager>().GetCurrentScene(), 23);
            Assert.That(source.NativeInteractionState, Is.EqualTo(1));
            Assert.That(source.NativeThreePhaseRecord.InteractionCount, Is.EqualTo(int.MinValue));
            Assert.That(source.NativeThreePhaseRecord.AnimationCompleted, Is.EqualTo(253));
            Assert.That(source.NativeThreePhaseRecord.SubTime, Is.EqualTo(-7.25f));
            Assert.That(source.ScriptMovementSpecialState, Is.EqualTo(249));
            Assert.That(source.HasNativeThreePhaseActions, Is.False);
            yield return null;
            Assert.That(source.NativeInteractionState, Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseSaveDuringMotionRestoresInfoAndPostArchiveWithoutResumingTheChain()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            using var slots = new SceneStorageSlotScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 10);
            source.NativePhase = 0;
            ThreePhaseTouch(scene, source);
            var bridge = (ThreePhaseBridgeObject)scene.GetSceneObject(12);
            yield return Wait(() => bridge.ObjectInfo.GameBoxPosition.Y > 5f && bridge.ObjectInfo.GameBoxPosition.Y < 70f,
                "native linear bridge midpoint");
            ThreePhaseSave99();
            var frozen = ObjectMovementRead99();
            Assert.That(frozen.NativeThreePhaseCycle, Is.EqualTo(-1));
            float midpoint = bridge.ObjectInfo.GameBoxPosition.Y;
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            source = ThreePhaseSource(scene, 10);
            bridge = (ThreePhaseBridgeObject)scene.GetSceneObject(12);
            Assert.That(source.HasNativeThreePhaseActions, Is.False);
            Assert.That(source.NativeInteractionState, Is.EqualTo(1));
            Assert.That(bridge.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(midpoint).Within(.001f));
            yield return null;
            yield return null;
            Assert.That(bridge.ObjectInfo.GameBoxPosition.Y, Is.EqualTo(midpoint).Within(.001f));
            Assert.That(bridge.ScriptMovementPosition.y, Is.EqualTo(midpoint / 20f).Within(.001f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseColdCycleMinusOneKeepsProcessPhaseAcrossNormalRoomAndResetHistory()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 23);
            source.NativePhase = 3;
            ThreePhaseLoad("4");
            yield return ThreePhaseSettleEntry();
            scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            Assert.That(ThreePhaseSource(scene, 23).NativePhase, Is.EqualTo(3));
            Pal3.Instance.Execute(new ResetGameStateCommand());
            scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            Assert.That(ThreePhaseSource(scene, 23).NativePhase, Is.EqualTo(3));
            Assert.That(ThreePhaseProcess.Cycle, Is.EqualTo(-1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseLegacyNullSessionResavesNullAndDoesNotInferNativePhaseFromAngles()
        {
            yield return BootAndEnter();
            using var waterProcess = new NativeWaterProcessScope();
            using var coldProcess = new ThreePhaseColdProcessScope();
            using var slots = new SceneStorageSlotScope(allowMazeSaving: true);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            ThreePhaseSave99();
            GameSaveSnapshot legacy = ObjectMovementRead99();
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            Assert.That(legacy.NativeThreePhaseCycle.HasValue, Is.True);
            Assert.That(legacy.KeepSceneEntryObjectChanges, Is.True);
            // Keep this policy rejection independent of the later type17
            // marker, so the original three-phase guard must still reject it.
            StripType17MetadataForLegacyFixture(legacy);
            Assert.That(store.Write(99, legacy, candidate => (bool)Call(saves, "ValidateSnapshot", candidate)), Is.True);
            var originalRevision = saves.GetSlotCardData(99).Revision;
            string primaryPath = store.GetSlotPath(99);
            byte[] primaryBytes = File.ReadAllBytes(primaryPath);
            bool hadBackup = File.Exists(primaryPath + ".bak");
            byte[] backupBytes = hadBackup ? File.ReadAllBytes(primaryPath + ".bak") : null;
            foreach (bool? keepEntry in new bool?[] { false, null })
            {
                // Change only this policy. The native cycle and complete real
                // m13 world bundle remain otherwise byte-for-byte equivalent.
                legacy.KeepSceneEntryObjectChanges = keepEntry;
                bool? validated = null;
                Assert.Throws<InvalidDataException>(() => store.Write(99, legacy, candidate =>
                {
                    bool accepted = (bool)Call(saves, "ValidateSnapshot", candidate);
                    validated = accepted;
                    return accepted;
                }), "The actual store rejects invalid snapshots before its writer starts.");
                Assert.That(validated, Is.False);
                Assert.That(originalRevision.Matches(saves.GetSlotCardData(99).Revision), Is.True);
                CollectionAssert.AreEqual(primaryBytes, File.ReadAllBytes(primaryPath));
                Assert.That(File.Exists(primaryPath + ".bak"), Is.EqualTo(hadBackup));
                if (hadBackup)
                    CollectionAssert.AreEqual(backupBytes, File.ReadAllBytes(primaryPath + ".bak"));
            }
            legacy.KeepSceneEntryObjectChanges = true;
            Assert.That(store.Write(99, legacy, candidate => (bool)Call(saves, "ValidateSnapshot", candidate)), Is.True);
            Assert.That(saves.SaveGameStateToSlot(99), Is.True, "The normal native producer remains writable.");
            legacy.NativeThreePhaseCycle = null;
            legacy.KeepSceneEntryObjectChanges = null;
            ProjectPreArchiveAndWaterLegacyFixture(legacy);
            foreach (var entry in legacy.World)
            {
                entry.State.NativeThreePhaseRecord = null;
                entry.State.NativeThreePhaseStoredRect = null;
                if (entry.State.ScriptMovementSpecialState.HasValue && entry.City.Equals("m13", StringComparison.OrdinalIgnoreCase))
                    entry.State.ScriptMovementSpecialState = null;
                if (Get<SceneManager>().GetCurrentScene().GetSceneObject(entry.Id) is ThreePhaseSwitchObject)
                {
                    entry.State.GameBoxZRotation = 30f;
                    entry.State.ThreePhaseSwitchPreviousState = 0;
                    entry.State.ThreePhaseSwitchCurrentState = 0;
                }
            }
            Assert.That(((SaveSlotStore)Field(Get<SaveManager>(), "_slots")).Write(99, legacy,
                snapshot => (bool)Call(Get<SaveManager>(), "ValidateSnapshot", snapshot)), Is.True);
            yield return ObjectMovementRestore99();
            Assert.That(ThreePhaseProcess.IsLegacySession, Is.True);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetAllSceneObjects().Values.OfType<NativeThreePhaseObject>()
                .All(item => !item.IsNativeThreePhase), Is.True);
            Assert.That((int)Field(ThreePhaseSource(Get<SceneManager>().GetCurrentScene(), 23), "_currentState"), Is.Zero,
                "Legacy fields remain authoritative even when the independent saved Info angle is30.");
            ThreePhaseSave99();
            Assert.That(ObjectMovementRead99().NativeThreePhaseCycle, Is.Null);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(ThreePhaseProcess.IsLegacySession, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseAuthoredPortalRouteVisitsEveryRealRoomAndPreservesEntryScripts()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            // Initial selection is controlled. Every later leg executes the
            // actual entry object/coordinator/SCE63 and its destination entry.
            // Real q04 entry6002 exposes portal51 only in [120400,121100).
            Pal3.Instance.Execute(new ScriptVarSetValueCommand(ScriptConstants.MainStoryVariableId, 120400));
            NativeRoadPrepareScene(Get<SceneManager>().LoadScene("q04", "wn"));
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "q04 entry");
            var entrance = Get<SceneManager>().GetCurrentScene().GetSceneObject(51);
            Assert.That(entrance.ObjectInfo.ScriptId, Is.EqualTo(1404u));
            Assert.That(entrance.IsActivated, Is.True, "The real story-window entry activates portal51.");
            yield return NativeDoorRunPlayerInteraction(entrance);
            yield return Wait(() => Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m13", "1"), "authored q04/wn51 to m13/1");
            ThreePhaseAssertRealAllocations(Get<SceneManager>().GetCurrentScene(), "1");
            yield return ThreePhaseSettleEntry();
            foreach (var route in new[] { (Room: "4", Id: 7, Script: 1001u),
                (Room: "2", Id: 10, Script: 1003u), (Room: "3", Id: 7, Script: 1005u) })
            {
                var sourceScene = Get<SceneManager>().GetCurrentScene();
                var entry = sourceScene.GetSceneObject(route.Id);
                Assert.That(entry.ObjectInfo.ScriptId, Is.EqualTo(route.Script));
                yield return NativeDoorRunPlayerInteraction(entry);
                yield return Wait(() => Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m13", route.Room), "authored m13 route " + route.Room);
                yield return ThreePhaseSettleEntry();
                ThreePhaseAssertRealAllocations(Get<SceneManager>().GetCurrentScene(), route.Room);
                Assert.That(Get<SceneManager>().GetCurrentScene().GetAllSceneObjects().Values.OfType<ThreePhaseSwitchObject>()
                    .All(item => item.IsActivated && item.ObjectInfo.Times == 255), Is.True);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseActualSpaceSelectionStartsTheNativePlayerEntry()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 10);
            ThreePhasePositionPlayer(scene, source);
            Assert.That((bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), Is.False);
            object[] selection = { null };
            Assert.That((bool)typeof(PlayerGamePlayManager).GetMethod("TrySelectNativeSpaceSavingPoint", Members)
                .Invoke(Get<PlayerGamePlayManager>(), selection), Is.True);
            Assert.That(selection[0], Is.SameAs(source), "The real native allocation/last-distance selector chooses this source.");
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(source.HasNativeThreePhaseActions, Is.True);
            yield return ThreePhaseFinish(source);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseControlledPointerRayUsesTheRealInvestigationSelector()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 10);
            ThreePhasePositionPlayer(scene, source);
            Assert.That(source.TryGetNativeRawBox(out var box), Is.True);
            var rotation = new GameBoxVector3(source.ObjectInfo.GameBoxXRotation, source.ObjectInfo.GameBoxYRotation,
                source.ObjectInfo.GameBoxZRotation).ToUnityQuaternion();
            Vector3 center = source.ScriptMovementPosition + rotation *
                new GameBoxVector3(box.Transform.m03, box.Transform.m13, box.Transform.m23).ToUnityPosition();
            var camera = Get<CameraManager>();
            var cameraTransform = camera.GetCameraTransform();
            Vector3 originalPosition = cameraTransform.Position;
            Quaternion originalRotation = cameraTransform.Rotation;
            try
            {
                cameraTransform.Position = center + new Vector3(6, 7, -9);
                cameraTransform.LookAt(center);
                var unityCamera = (UnityEngine.Camera)Field(camera, "_camera");
                Vector3 point = unityCamera.WorldToScreenPoint(center);
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members)
                    .SetValue(Get<PlayerGamePlayManager>(), (Vector2?)new Vector2(point.x, point.y));
                Assert.That((bool)Call(Get<PlayerGamePlayManager>(), "TryInteractWithTappedTarget"), Is.True);
                Assert.That(source.HasNativeThreePhaseActions, Is.True);
            }
            finally
            {
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(Get<PlayerGamePlayManager>(), null);
                cameraTransform.Position = originalPosition;
                cameraTransform.Rotation = originalRotation;
            }
            yield return ThreePhaseFinish(source);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseBlockedApproachKeepsTheOneAndThirtySixDistanceBranchesAndActionHole()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            foreach (bool near in new[] { true, false })
            {
                Pal3.Instance.Execute(new ResetGameStateCommand());
                ThreePhaseProcess.RestoreCycle(-1);
                GameScene scene = ThreePhaseLoad("3");
                yield return ThreePhaseSettleEntry();
                var source = ThreePhaseSource(scene, 10);
                source.NativePhase = 0;
                var player = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
                var movement = player.GetComponent<ActorMovementController>();
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(Get<PlayerActorManager>().GetPlayerActorId(), source.ObjectInfo.LayerIndex));
                var map = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
                var nav = scene.GetTilemap().GetLayer(source.ObjectInfo.LayerIndex);
                Vector3 target = default;
                bool found = false;
                // Use a real finite NAV line and prove that its starting tile
                // becomes ordinary-blocking, rather than trusting a thin wall.
                for (int angle = 0; angle < 32 && !found; angle++)
                    for (float radius = 1.5f; radius < 12f && !found; radius += .25f)
                    {
                        Vector3 offset = new(Mathf.Cos(angle * Mathf.PI / 16f) * radius, .1f,
                            Mathf.Sin(angle * Mathf.PI / 16f) * radius);
                        player.Transform.Position = source.ObjectInfo.GameBoxPosition.ToUnityPosition() + offset;
                        if (!source.TryFindNativeApproach(scene, player, out target))
                            continue;
                        Vector3 difference = target - player.Transform.Position;
                        difference.y = 0;
                        float remaining = difference.magnitude * 20f;
                        if (near ? remaining < 4f || remaining > 30f : remaining < 45f || remaining > 90f)
                            continue;
                        Vector2Int tile = scene.GetTilemap().GetTilePosition(player.Transform.Position, source.ObjectInfo.LayerIndex);
                        if (!scene.GetTilemap().TryGetTile(tile, source.ObjectInfo.LayerIndex, out _))
                            continue;
                        if (map.CanGoMovementTile(source.ObjectInfo.LayerIndex, tile.x, tile.y, 1))
                            continue;
                        found = true;
                    }
                Assert.That(found, Is.True, "A proven native ordinary-blocked approach position exists in this actual room.");
                float initialRemaining = Vector2.Distance(new Vector2(player.Transform.Position.x, player.Transform.Position.z),
                    new Vector2(target.x, target.z)) * 20f;
                var ctx = new InteractionContext
                {
                    CurrentScene = scene,
                    InitObjectId = 10,
                    PlayerActorGameEntity = player,
                    StartedByPlayer = true
                };
                Assert.That(source.EnqueueNativeThreePhaseInteraction(ctx), Is.True);
                byte[] distances = nav.Tiles.Select(tile => tile.DistanceToNearestObstacle).ToArray();
                var clock = GameTimeProvider.Instance;
                Func<bool> previous = clock.PauseRequested;
                try
                {
                    clock.PauseRequested = () => true;
                    for (int index = 0; index < nav.Tiles.Length; index++)
                        nav.Tiles[index].DistanceToNearestObstacle = 1;
                    scene.TickScriptObjectMovements(.001f);
                    Debug.Log($"[Native55Blocked] near={near} initialRemainingGB={initialRemaining:G9} busy={source.NativeInteractionState} hole={source.NativeThreePhaseBlockedByHole}");
                    if (near)
                    {
                        Assert.That(source.NativeThreePhaseBlockedByHole, Is.False);
                        Assert.That(source.ObjectInfo.SwitchState, Is.EqualTo(1));
                        Assert.That(source.NativeInteractionState, Is.EqualTo(1));
                    }
                    else
                    {
                        Assert.That(source.NativeThreePhaseBlockedByHole, Is.True);
                        Assert.That(source.HasNativeThreePhaseActions, Is.True, "The native residual slots are pending beyond the first hole.");
                        Assert.That(source.NativeInteractionState, Is.Zero);
                        Assert.That(source.ObjectInfo.SwitchState, Is.Zero);
                        Assert.That(source.NativePhase, Is.Zero);
                        Assert.That(ThreePhaseProcess.Cycle, Is.EqualTo(-1));
                        scene.TickScriptObjectMovements(10f);
                        Assert.That(source.ObjectInfo.GameBoxZRotation, Is.Zero);
                    }
                }
                finally
                {
                    for (int index = 0; index < nav.Tiles.Length; index++)
                        nav.Tiles[index].DistanceToNearestObstacle = distances[index];
                    clock.PauseRequested = previous;
                }
                if (near)
                    yield return ThreePhaseFinish(source);
                else
                {
                    ThreePhaseTouch(scene, source);
                    Assert.That(source.NativeThreePhaseBlockedByHole, Is.False, "A genuinely accepted retry clears the old group.");
                    yield return ThreePhaseFinish(source);
                }
                Assert.That(movement, Is.Not.Null);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseControlledConcurrentSourcesUseSharedCompletionAndLastWriterControl()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            var first = ThreePhaseSource(scene, 23);
            var second = ThreePhaseSource(scene, 24);
            first.NativePhase = second.NativePhase = 0;
            ThreePhaseTouch(scene, first);
            var bridge = (ThreePhaseBridgeObject)scene.GetSceneObject(8);
            yield return Wait(() => bridge.ObjectInfo.GameBoxPosition.X < -1f, "first source reaches bridge action");
            // Explicit controlled concurrent input plus native object-scale0.
            // The actual actor Check remains on its normal model clock. Holding
            // only the object clocks makes the last-writer window deterministic.
            float firstScale = first.NativeActionTimeScale, secondScale = second.NativeActionTimeScale;
            try
            {
                first.NativeActionTimeScale = second.NativeActionTimeScale = 0f;
                ThreePhaseTouch(scene, second);
                Assert.That(first.HasNativeThreePhaseActions && second.HasNativeThreePhaseActions, Is.True);
                yield return Wait(() => (bool)Field(second, "_rotationStarted"), "second actual Check/disable finishes before its scale0 rotation");
                first.NativeActionTimeScale = 1f;
                yield return Wait(() => !first.HasNativeThreePhaseActions, "first shared action finishes while second rotation is pending");
                Assert.That(second.HasNativeThreePhaseActions, Is.True);
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True,
                    "The original shared bool is last-writer, not a lock count held by the second source.");
                second.NativeActionTimeScale = 1f;
                yield return ThreePhaseFinish(second);
            }
            finally
            {
                first.NativeActionTimeScale = firstScale;
                second.NativeActionTimeScale = secondScale;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhasePointerSnapshotHonorsClearedFloorWithoutAnOwner()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            var scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            var map = scene.GetTilemap();
            var owners = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            var bridge = ThreePhaseBridges(scene, ThreePhaseSource(scene, 10))
                .First(item => item.ObjectInfo.GetParameterValue(5) <= 0f);
            var nav = map.GetLayer(0);
            var playerId = Get<PlayerActorManager>().GetPlayerActorId();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, 0));
            var movement = scene.GetActorGameEntity(playerId).GetComponent<ActorMovementController>();
            // Supply a controlled previous rectangle over open NAV. A normal
            // void under the moving bridge would hide a stale-floor regression.
            for (int i = 0; i < nav.Tiles.Length; i++)
            {
                var cell = new Vector2Int(i % nav.Width, i / nav.Width);
                if (!nav.Tiles[i].IsWalkable() || owners.GetOwner(0, cell.x, cell.y) >= 0 ||
                    owners.GetDistance(0, cell.x, cell.y, 255) != 255)
                    continue;

                var position = map.GetWorldPosition(cell, 0);
                if (!NativeRoadCanGo(movement, position, position, out _))
                    continue;

                var old = new GameBoxRect(cell.x, cell.y, cell.x, cell.y);
                long version = owners.SurfaceVersion;
                Assert.That(owners.UpdateNativeThreePhaseFootprint(bridge.ObjectInfo.Id, 0, old, out _), Is.True);
                Assert.That(owners.GetOwner(0, cell.x, cell.y), Is.Negative);
                Assert.That(owners.GetDistance(0, cell.x, cell.y, 255), Is.Zero);
                Assert.That(owners.CanGoMovementTile(0, cell.x, cell.y, 255), Is.False);
                var snapshot = map.CapturePointerMap(0, new HashSet<Vector2Int>());
                Assert.That(snapshot.IsMonsterTileWalkable(cell, 0), Is.False);
                Assert.That(map.IsMonsterTileWalkable(cell, 0), Is.False);
                Assert.That(NativeRoadCanGo(movement, position, position, out _), Is.False);
                Assert.That(owners.SurfaceVersion, Is.GreaterThan(version));

                var obstacles = new HashSet<Vector2Int>();
                Assert.That(map.CanEnterFormation(0, position, cell, obstacles, scene.MaxWalkingStep), Is.False);
                Assert.That(map.GetReachableFormationTiles(cell, cell, 0, 0f, obstacles), Is.Empty);
                Assert.That(map.CanTakeTeamStep(0, position, position), Is.False);
                map.AddClosedTeamSurfaces(0, obstacles);
                Assert.That(obstacles, Does.Contain(cell));
                yield break;
            }
            Assert.Fail("Missing unowned walkable NAV tile.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhasePointerSnapshotKeepsSwitchCellsBlocked()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            var scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            var map = scene.GetTilemap();
            var owners = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            var snapshot = map.CapturePointerMap(0, new HashSet<Vector2Int>());
            var nav = map.GetLayer(0);
            int checkedCells = 0;
            for (int i = 0; i < nav.Tiles.Length; i++)
            {
                var cell = new Vector2Int(i % nav.Width, i / nav.Width);
                if (!nav.Tiles[i].IsWalkable() || !owners.TryGetObjectOwnerId(0, cell.x, cell.y, out int id) ||
                    id != 10 || map.IsMonsterTileWalkable(cell, 0))
                    continue;
                Assert.That(snapshot.IsMonsterTileWalkable(cell, 0), Is.False);
                checkedCells++;
            }
            Assert.That(checkedCells, Is.Positive);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseActualStandingRiderUsesSingleNativeGroundSampleDuringRealBridgeMotion()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 10);
            source.NativePhase = 0;
            ThreePhaseTouch(scene, source);
            var bridges = ThreePhaseBridges(scene, source);
            yield return Wait(() => bridges.Any(item => item.ObjectInfo.GameBoxPosition.Y > 1f), "real accepted bridge motion starts");
            Get<MainMenu>().ShowMenu();
            var map = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            var player = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
            var movement = player.GetComponent<ActorMovementController>();
            CapsuleCollider capsule = player.GetComponent<ActorActionController>().GetCollider();
            Assert.That(capsule, Is.Not.Null);
            ThreePhaseBridgeObject bridge = null;
            Vector3 standing = default;
            bool found = false;
            Physics.SyncTransforms();
            // Native allocation order can overwrite a whole bridge footprint.
            // Select the actual owner, not the first visual bridge in the group.
            foreach (ThreePhaseBridgeObject candidate in bridges)
            {
                var platform = candidate.GetGameEntity().GetComponent<StandingPlatformController>();
                Assert.That(platform, Is.Not.Null);
                Collider trigger = platform.GetCollider();
                var layer = scene.GetTilemap().GetLayer(candidate.ObjectInfo.LayerIndex);
                int ownedCells = 0, passableCells = 0;
                for (int index = 0; index < layer.Tiles.Length && !found; index++)
                {
                    int tileX = index % layer.Width, tileY = index / layer.Width;
                    if (!map.TryGetObjectOwnerId(candidate.ObjectInfo.LayerIndex, tileX, tileY, out int id) || id != candidate.ObjectInfo.Id)
                        continue;
                    ownedCells++;
                    if (!map.CanGoMovementTile(candidate.ObjectInfo.LayerIndex, tileX, tileY, layer.Tiles[index].DistanceToNearestObstacle))
                        continue;
                    passableCells++;
                    standing = scene.GetTilemap().GetWorldPosition(new Vector2Int(tileX, tileY), candidate.ObjectInfo.LayerIndex);
                    standing.y = map.GetGroundHeight(candidate.ObjectInfo.LayerIndex, standing) + .1f;
                    // The real actor capsule extends below its native root;
                    // its root need not lie inside the standing trigger.
                    Vector3 capsulePosition = capsule.transform.position + standing - player.Transform.Position;
                    found = Physics.ComputePenetration(capsule, capsulePosition, capsule.transform.rotation,
                        trigger, trigger.transform.position, trigger.transform.rotation, out _, out _);
                }
                TestContext.WriteLine($"Native54 rider candidate {candidate.ObjectInfo.Id}: scannedOwnerCells={ownedCells}, scannedOrdinaryPassable={passableCells}, capsuleOverlap={found}");
                if (found)
                {
                    bridge = candidate;
                    break;
                }
            }
            Assert.That(found, Is.True, "An actual native owner/passable cell intersects the real actor capsule and standing trigger.");
            Assert.That(scene.GetTilemap().HasDirectMonsterRoute(bridge.ObjectInfo.LayerIndex, standing, standing), Is.True);
            int bridgeLayer = bridge.ObjectInfo.LayerIndex;
            var snapshot = scene.GetTilemap().CapturePointerMap(bridgeLayer, new HashSet<Vector2Int>());
            var cell = snapshot.GetTilePosition(standing, bridgeLayer);
            Assert.That(snapshot.RoutePosition(cell, bridgeLayer).y, Is.EqualTo(standing.y).Within(.001f));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(Get<PlayerActorManager>().GetPlayerActorId(), bridge.ObjectInfo.LayerIndex));
            player.Transform.Position = standing;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return Wait(() => (bool)Call(movement, "IsNearOrOnTopOfPlatform"), "real physics registers rider");
            Assert.That(NativeRoadCanGo(movement, standing, standing + new Vector3(.001f, 0, 0), out float groundY), Is.True);
            Assert.That(groundY, Is.EqualTo(map.GetGroundHeight(bridge.ObjectInfo.LayerIndex, standing) + .1f).Within(.001f));
            var host = new GameObject("[Test] Native54 post-Actor sample");
            var sampler = host.AddComponent<NativeRoadRiderLateSampler>();
            int frame = -1;
            float sampledPlayer = float.NaN, sampledGround = float.NaN;
            try
            {
                sampler.Observe = () =>
                {
                    if (!source.HasNativeThreePhaseActions)
                        return;
                    sampledPlayer = player.Transform.Position.y;
                    sampledGround = map.GetGroundHeight(bridge.ObjectInfo.LayerIndex, player.Transform.Position) + .1f;
                    frame = Time.frameCount;
                };
                int start = Time.frameCount;
                float pausedGround = map.GetGroundHeight(bridge.ObjectInfo.LayerIndex, standing) + .1f;
                Call(Get<MainMenu>(), "ToggleMainMenu");
                Assert.That(GameTimeProvider.Instance.IsPaused, Is.False);
                yield return Wait(() => frame > start && Mathf.Abs(sampledGround - pausedGround) > .001f,
                    "post-Late real moving bridge/rider pair has changed ground height");
                Assert.That(sampledPlayer, Is.EqualTo(sampledGround).Within(.001f), "No extra platform delta is applied after native ground height.");
            }
            finally
            {
                sampler.Observe = null;
                UnityEngine.Object.DestroyImmediate(host);
            }
            yield return ThreePhaseFinish(source);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseCommonNinetyAndBridgeCallbacksKeepIndependentSuppressionAndStoredRects()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 10);
            source.NativePhase = 0;
            var bridge = (ThreePhaseBridgeObject)scene.GetSceneObject(12);
            Pal3.Instance.Execute(new SceneMoveObjectCommand(12, 24, 0, 0, 60f));
            Assert.That(bridge.HasPendingScriptMovement, Is.True);
            ThreePhaseTouch(scene, source);
            yield return ThreePhaseFinish(source);
            Assert.That(bridge.HasPendingScriptMovement, Is.True, "55 does not cancel the independent Common queue.");
            // A controlled final Common callback drains the independent queue;
            // this is not a claim of a naturally occurring60-second frame.
            scene.TickScriptObjectMovements(60f);
            Assert.That(bridge.HasPendingScriptMovement, Is.False);
            Assert.That(Get<MinimapManager>().TryGetNativeThreePhaseStoredRect(scene, 12, out var rect), Is.True);
            Assert.That(bridge.ObjectInfo.TileMapTriggerRect, Is.EqualTo(rect));
            Assert.That(ObjectMovementSaved(scene, 12).NativeThreePhaseStoredRect, Is.EqualTo(rect));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseSceneLeaveAndResetReleaseLocalMovementAndSharedControlWithoutLateCallbacks()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 23);
            source.NativePhase = 0;
            ThreePhaseTouch(scene, source);
            yield return Wait(() => source.ObjectInfo.GameBoxZRotation > 0f, "native control is disabled during rotation");
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False);
            var next = ThreePhaseLoad("4");
            yield return ThreePhaseSettleEntry();
            Assert.That(source.HasNativeThreePhaseActions, Is.False);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            var newSource = ThreePhaseSource(next, 12);
            float angle = newSource.ObjectInfo.GameBoxZRotation;
            source.TickNativeThreePhaseActions(scene, 100f);
            Assert.That(newSource.ObjectInfo.GameBoxZRotation, Is.EqualTo(angle));
            ThreePhaseTouch(next, newSource);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            yield return null;
            Assert.That(newSource.HasNativeThreePhaseActions, Is.False);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseControlledObbApproachUsesOutDistanceRatherThanSixHundredCenterCap()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            // The actual m13 NAV need not contain any legal 610 GB center
            // position. Keep the real POL/source/coordinator and supply a
            // controlled open NAV with a precise 590 GB approach point.
            Vector3 direction = new Vector3(2, 0, 1).normalized;
            var outPoint = new GameBoxVector3(direction.x * 590f, 2f, direction.z * 590f);
            using var fixture = new ThreePhaseControlledNavigationScope(scene, outPoint, 128);
            Vector3 selected = fixture.Player.Transform.Position;
            Vector3 center = fixture.Source.ObjectInfo.GameBoxPosition.ToUnityPosition();
            Assert.That(fixture.Source.TryFindNativeApproach(scene, fixture.Player, out Vector3 target), Is.True,
                "The authentic POL OBB has a legal controlled native line with center over600 but out under600.");
            Assert.That(Vector3.Distance(selected, center) * 20f, Is.GreaterThan(600f));
            Assert.That(Vector3.Distance(selected, target) * 20f, Is.EqualTo(590f).Within(.001f));
            Assert.That(Vector3.Distance(selected, target) * 20f, Is.LessThan(600f));
            Assert.That(fixture.Source.IsDirectlyInteractable(Vector3.Distance(selected, center)), Is.True);
            fixture.EnterThroughRealCoordinator();
            Assert.That(fixture.Source.HasNativeThreePhaseActions, Is.True, "The production player coordinator actually enqueues this boundary vector.");
            Assert.That(fixture.Source.NativeInteractionState, Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseActualPostLateCameraUsesNativeSpringAtTheBoundRawTarget()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 23);
            source.NativePhase = 0;
            var camera = Get<CameraManager>();
            var host = new GameObject("[Test] Native55 post-camera Late sample");
            var sampler = host.AddComponent<NativeRoadRiderLateSampler>();
            int previousFrame = -1, samples = 0, positiveDeltaSamples = 0;
            bool allFinite = true, allDistancesNonIncreasing = true, allFixedBindingExact = true;
            Vector3 previousLookAt = default, previousTarget = default;
            float largestDisplacement = 0f, largestInwardProgress = 0f;
            try
            {
                sampler.Observe = () =>
                {
                    if (!(bool)Field(camera, "_nativeThreePhaseSpring") || Field(camera, "_fixedLookAtPoint") is not Vector3 target)
                    {
                        previousFrame = -1;
                        return;
                    }
                    Vector3 actual = (Vector3)Field(camera, "_nativeThreePhaseLookAt");
                    Vector3 actualLookAt = (Vector3)Field(camera, "_actualLookAtPoint");
                    Vector3 lastLookAt = (Vector3)Field(camera, "_lastLookAtPoint");
                    if (previousFrame == Time.frameCount - 1 && target == previousTarget)
                    {
                        // Modern zero-rest integration contract (G07) supersedes
                        // legacy 20 GB rest-length curve hardcoding without
                        // claiming bit-parity. Checks real Pal3 Late cadence,
                        // bound raw target, finite positive dt, nonincreasing
                        // distance, actual displacement, and inward progress.
                        float deltaTime = GameTimeProvider.Instance.DeltaTime;
                        bool sampleFinite = float.IsFinite(deltaTime)
                            && float.IsFinite(target.x) && float.IsFinite(target.y) && float.IsFinite(target.z)
                            && float.IsFinite(previousLookAt.x) && float.IsFinite(previousLookAt.y) && float.IsFinite(previousLookAt.z)
                            && float.IsFinite(actual.x) && float.IsFinite(actual.y) && float.IsFinite(actual.z)
                            && float.IsFinite(actualLookAt.x) && float.IsFinite(actualLookAt.y) && float.IsFinite(actualLookAt.z);
                        allFinite &= sampleFinite;
                        allFixedBindingExact &= Field(camera, "_lookAtGameEntity") == null
                            && Vector3.Distance(actualLookAt, actual) < .0001f
                            && Vector3.Distance(lastLookAt, target) < .0001f;
                        if (sampleFinite && deltaTime > 0f)
                            positiveDeltaSamples++;

                        float previousDistance = Vector3.Distance(previousLookAt, target);
                        float currentDistance = Vector3.Distance(actual, target);
                        allDistancesNonIncreasing &= currentDistance <= previousDistance + .0001f;
                        largestInwardProgress = Math.Max(largestInwardProgress, previousDistance - currentDistance);
                        largestDisplacement = Math.Max(largestDisplacement, Vector3.Distance(actual, previousLookAt));
                        samples++;
                    }
                    previousFrame = Time.frameCount;
                    previousTarget = target;
                    previousLookAt = actual;
                };
                ThreePhaseTouch(scene, source);
                yield return Wait(() => samples >= 2 && positiveDeltaSamples >= 2, "actual post-Pal3 Late samples with fixed native target");
                Assert.That(allFinite, Is.True, "Delta time, bound target, and sampled camera look-at points must stay finite.");
                Assert.That(allFixedBindingExact, Is.True, "Camera must stay bound to the fixed raw target with synchronized actual look-at.");
                Assert.That(allDistancesNonIncreasing, Is.True, "Distance to the bound raw target must be nonincreasing across consecutive samples.");
                Assert.That(largestDisplacement, Is.GreaterThan(.0001f), "The actual camera loop advanced; it was not a static target-only hook.");
                Assert.That(largestInwardProgress, Is.GreaterThan(.0001f), "The actual camera spring made real inward progress toward the bound raw target.");
            }
            finally
            {
                sampler.Observe = null;
                UnityEngine.Object.DestroyImmediate(host);
            }
            yield return ThreePhaseFinish(source);
        }

        // Controlled component host inside a real loaded m13 scene. The actor,
        // coordinator,55 implementation and POL OBB are real. Only NAV/owner
        // layout and Info translation are replaced, then restored in full.
        private sealed class ThreePhaseControlledNavigationScope : IDisposable
        {
            internal readonly GameScene Scene;
            internal readonly ThreePhaseSwitchObject Source;
            internal readonly Engine.Core.Abstraction.IGameEntity Player;
            internal readonly ActorMovementController Movement;
            internal readonly NavLayer[] Layers;
            internal readonly NativeMinimapObjectMap Map;
            private readonly Tilemap _oldSceneTilemap;
            private readonly Tilemap _oldMovementTilemap;
            private readonly Tilemap _oldHudTilemap;
            private readonly MinimapManager _manager;
            private readonly MinimapTextureCreator _creator;
            private readonly NativeMinimapObjectMap _oldMap;
            private readonly ScnObjectInfo _oldInfo;
            private readonly NativeThreePhaseObjectRecord _oldRecord;
            private readonly byte _oldSubState;
            private readonly Vector3 _oldSourcePosition, _oldPlayerPosition;
            private readonly Quaternion _oldSourceRotation, _oldPlayerRotation;
            private readonly int _oldPlayerLayer;
            private readonly string _oldAction;
            private readonly int _oldActionLoops;
            private readonly Func<bool> _oldPause;
            private readonly Vector3? _oldLastPosition;
            private readonly Vector2Int? _oldLastTile;
            private readonly int? _oldLastLayer;

            internal ThreePhaseControlledNavigationScope(GameScene scene, GameBoxVector3? outPoint = null, int navSide = 32)
            {
                Scene = scene;
                Source = ThreePhaseSource(scene, 10);
                Player = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
                Movement = Player.GetComponent<ActorMovementController>();
                _manager = Get<MinimapManager>();
                _creator = (MinimapTextureCreator)Field(_manager, "_miniMapTextureCreator");
                _oldMap = _creator.ObjectMap;
                _oldSceneTilemap = scene.GetTilemap();
                _oldMovementTilemap = (Tilemap)Field(Movement, "_tilemap");
                _oldHudTilemap = (Tilemap)Field(_manager, "_currentTilemap");
                _oldInfo = Source.ObjectInfo;
                _oldRecord = Source.NativeThreePhaseRecord;
                _oldSubState = Source.ScriptMovementSpecialState;
                _oldSourcePosition = Source.ScriptMovementPosition;
                _oldSourceRotation = Source.GetGameEntity().Transform.Rotation;
                _oldPlayerPosition = Player.Transform.Position;
                _oldPlayerRotation = Player.Transform.Rotation;
                _oldPlayerLayer = Movement.GetCurrentLayerIndex();
                _oldAction = Player.GetComponent<ActorActionController>().GetCurrentAction();
                _oldActionLoops = Player.GetComponent<ActorActionController>().CurrentActionLoopCount;
                _oldPause = GameTimeProvider.Instance.PauseRequested;
                _oldLastPosition = Get<PlayerActorManager>().LastKnownPosition;
                _oldLastTile = Get<PlayerActorManager>().LastKnownTilePosition;
                _oldLastLayer = Get<PlayerActorManager>().LastKnownLayerIndex;
                Assert.That(Source.TryGetNativeRawBox(out var raw), Is.True);
                // Production FromPol emits translation-only raw AABBs (and
                // Combine retains that identity basis), so this actual POL
                // projection is exact; no synthetic box dimensions are used.
                Assert.That((Vector3)raw.Transform.GetColumn(0), Is.EqualTo(Vector3.right));
                Assert.That((Vector3)raw.Transform.GetColumn(1), Is.EqualTo(Vector3.up));
                Assert.That((Vector3)raw.Transform.GetColumn(2), Is.EqualTo(Vector3.forward));
                Layers = new NavLayer[2];
                for (int layerIndex = 0; layerIndex < Layers.Length; layerIndex++)
                {
                    Layers[layerIndex] = new NavLayer
                    {
                        Width = navSide,
                        Height = navSide,
                        GameBoxMinWorldPosition = new GameBoxVector3(0, 0, 0),
                        GameBoxMaxWorldPosition = new GameBoxVector3(navSide * 12f, 0, navSide * 12f),
                        Portals = Array.Empty<GameBoxRect>(),
                        Tiles = Enumerable.Range(0, navSide * navSide).Select(_ => new NavTile
                        {
                            GameBoxYPosition = layerIndex == 0 ? 0f : 100f,
                            DistanceToNearestObstacle = 3,
                        }).ToArray(),
                    };
                }
                try
                {
                    GameTimeProvider.Instance.PauseRequested = () => true;
                    var tilemap = new Tilemap(new NavFile(Layers, Array.Empty<NavMeshData>()));
                    typeof(SceneBase).GetField("Tilemap", Members).SetValue(scene, tilemap);
                    typeof(ActorMovementController).GetField("_tilemap", Members).SetValue(Movement, tilemap);
                    typeof(MinimapManager).GetField("_currentTilemap", Members).SetValue(_manager, tilemap);
                    // Preserve the authentic POL dimensions. Choose its Info
                    // translation so the original h+24 formula gives the
                    // requested GB out point from role(0,2,0). The default
                    // (30,2,15) is the half-slope NAV tile(2,1) vector.
                    GameBoxVector3 approachPoint = outPoint ?? new GameBoxVector3(30f, 2f, 15f);
                    Vector3 direction = new Vector3(approachPoint.X, 0, approachPoint.Z).normalized;
                    float radius = (direction.x * raw.Size.x + direction.z * raw.Size.z) * .5f;
                    var updatedInfo = Source.ObjectInfo;
                    updatedInfo.GameBoxXRotation = 0;
                    Source.ObjectInfo = updatedInfo;
                    var updatedInfo2 = Source.ObjectInfo;
                    updatedInfo2.GameBoxYRotation = 0;
                    Source.ObjectInfo = updatedInfo2;
                    var updatedInfo3 = Source.ObjectInfo;
                    updatedInfo3.GameBoxZRotation = 0;
                    Source.ObjectInfo = updatedInfo3;
                    var updatedInfo4 = Source.ObjectInfo;
                    updatedInfo4.GameBoxPosition = new GameBoxVector3(approachPoint.X + direction.x * (radius + 24f),
                        approachPoint.Y, approachPoint.Z + direction.z * (radius + 24f));
                    Source.ObjectInfo = updatedInfo4;
                    Source.SetRuntimeMovementPosition(Source.ObjectInfo.GameBoxPosition.ToUnityPosition());
                    Source.SynchronizeNativeRuntimeRotation();
                    ScnObjectInfo controlledInfo = Source.ObjectInfo;
                    Map = new NativeMinimapObjectMap(scene.GetSceneInfo(), Layers, new[] { controlledInfo },
                        _ => NativeMinimapObjectMap.Capture(Source, controlledInfo), _ => raw);
                    _creator.ObjectMap = Map;
                    Pal3.Instance.Execute(new ActorSetNavLayerCommand(Get<PlayerActorManager>().GetPlayerActorId(), 0));
                    Movement.CancelMovement();
                    Player.Transform.Position = new GameBoxVector3(0, 2, 0).ToUnityPosition();
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal void EnterThroughRealCoordinator()
            {
                IEnumerator routine = (IEnumerator)Call(Get<PlayerGamePlayManager>(), "InteractWithSceneObjectAsync", Source, true);
                IEnumerator driver = PlayerGamePlayManager.RunInteractionAsync(routine, () => false);
                try
                {
                    Assert.That(driver.MoveNext(), Is.False);
                }
                finally { (driver as IDisposable)?.Dispose(); }
            }

            public void Dispose()
            {
                Source.CancelNativeThreePhaseActions();
                Scene.SetNativeMechanismPlayerControl(true);
                Source.ObjectInfo = _oldInfo;
                Source.RestoreNativeThreePhaseRecord(new SceneObjectStateOverride
                {
                    NativeThreePhaseRecord = _oldRecord,
                    ScriptMovementSpecialState = _oldSubState,
                });
                Source.SetRuntimeMovementPosition(_oldSourcePosition);
                Source.GetGameEntity().Transform.Rotation = _oldSourceRotation;
                _creator.ObjectMap = _oldMap;
                typeof(SceneBase).GetField("Tilemap", Members).SetValue(Scene, _oldSceneTilemap);
                typeof(ActorMovementController).GetField("_tilemap", Members).SetValue(Movement, _oldMovementTilemap);
                typeof(MinimapManager).GetField("_currentTilemap", Members).SetValue(_manager, _oldHudTilemap);
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(Get<PlayerActorManager>().GetPlayerActorId(), _oldPlayerLayer));
                Player.Transform.Position = _oldPlayerPosition;
                Player.Transform.Rotation = _oldPlayerRotation;
                Player.GetComponent<ActorActionController>().PerformAction(_oldAction, true, _oldActionLoops);
                Get<PlayerActorManager>().LastKnownPosition = _oldLastPosition;
                Get<PlayerActorManager>().LastKnownTilePosition = _oldLastTile;
                Get<PlayerActorManager>().LastKnownLayerIndex = _oldLastLayer;
                Source.PersistNativeThreePhaseState();
                GameTimeProvider.Instance.PauseRequested = _oldPause;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseControlledHalfSlopeEntryUsesTheProductionNativeLineWalkerOnBothSides()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            using var fixture = new ThreePhaseControlledNavigationScope(scene);
            var source = fixture.Source;
            Assert.That(source.TryFindNativeApproach(scene, fixture.Player, out Vector3 target), Is.True);
            Assert.That(scene.GetTilemap().GetTilePosition(fixture.Player.Transform.Position, 0), Is.EqualTo(Vector2Int.zero));
            Assert.That(scene.GetTilemap().GetTilePosition(target, 0), Is.EqualTo(new Vector2Int(2, 1)));
            var visited = new List<Vector2Int>();
            Assert.That(SavingPointInteractionRules.IsStraightLineClear(Vector2Int.zero, new Vector2Int(2, 1), (x, tileY) =>
            {
                visited.Add(new Vector2Int(x, tileY));
                return true;
            }), Is.True);
            Assert.That(visited.Contains(new Vector2Int(1, 1)), Is.True);
            Assert.That(visited.Contains(new Vector2Int(1, 0)), Is.False);
            // Native-only middle blocked: real preline/coordinator rejects with
            // no busy, phase, control or action effects. Old symmetric code
            // skipped(1,1), so this assertion also fails against that version.
            fixture.Layers[0].Tiles[1 + 32].DistanceToNearestObstacle = 1;
            fixture.EnterThroughRealCoordinator();
            Assert.That(source.HasNativeThreePhaseActions, Is.False);
            Assert.That(source.NativeInteractionState, Is.Zero);
            Assert.That(source.ObjectInfo.SwitchState, Is.Zero);
            Assert.That(source.NativePhase, Is.Zero);
            Assert.That(ThreePhaseProcess.Cycle, Is.EqualTo(-1));
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            fixture.Layers[0].Tiles[1 + 32].DistanceToNearestObstacle = 3;
            // Opposite-side middle blocked: native line ignores(1,0), whereas
            // ordinary actual walking will reach it and stop within36GB.
            fixture.Layers[0].Tiles[1].DistanceToNearestObstacle = 1;
            fixture.EnterThroughRealCoordinator();
            Assert.That(source.HasNativeThreePhaseActions, Is.True);
            Assert.That(source.NativeInteractionState, Is.EqualTo(1));
            Vector3 start = fixture.Player.Transform.Position;
            for (int tick = 0; tick < 240 && source.ObjectInfo.SwitchState == 0; tick++)
                scene.TickScriptObjectMovements(1f / 60f);
            Assert.That(source.ObjectInfo.SwitchState, Is.EqualTo(1));
            Assert.That(Vector3.Distance(start, fixture.Player.Transform.Position), Is.GreaterThan(.001f));
            Assert.That(fixture.Player.GetComponent<ActorActionController>().GetCurrentAction(),
                Is.EqualTo(ActorConstants.ActionToNameMap[ActorActionType.Check]));
            Assert.That(source.NativePhase, Is.Zero, "The real Check is still waiting on the paused actor model clock.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseControlledCrossLayerPointerRejectsFarButPreservesNearBypassAndRoleGround()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            using var fixture = new ThreePhaseControlledNavigationScope(scene);
            var source = fixture.Source;
            var camera = Get<CameraManager>();
            var transform = camera.GetCameraTransform();
            Vector3 cameraPosition = transform.Position;
            Quaternion cameraRotation = transform.Rotation;
            object previousTap = Field(Get<PlayerGamePlayManager>(), "_lastInputTapPosition");
            try
            {
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(Get<PlayerActorManager>().GetPlayerActorId(), 1));
                Assert.That(fixture.Movement.GetCurrentLayerIndex(), Is.EqualTo(1));
                Assert.That(source.ObjectInfo.LayerIndex, Is.Zero);
                Assert.That(source.TryGetNativeRawBox(out var box), Is.True);
                Vector3 center = source.ScriptMovementPosition +
                    new GameBoxVector3(box.Transform.m03, box.Transform.m13, box.Transform.m23).ToUnityPosition();
                transform.Position = center + new Vector3(6, 7, -9);
                transform.LookAt(center);
                var unityCamera = (UnityEngine.Camera)Field(camera, "_camera");
                Vector3 screen = unityCamera.WorldToScreenPoint(center);
                var tap = new Vector2(screen.x, screen.y);
                Ray ray = camera.GetScreenPointRay(tap);
                Assert.That(fixture.Map.TryGetInvestigationRayHit(source.ObjectInfo.Id, ray, out _), Is.True);
                Assert.That(Call(Get<PlayerGamePlayManager>(), "SelectNativeInteractionActor", (Ray?)ray), Is.Null);
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members)
                    .SetValue(Get<PlayerGamePlayManager>(), (Vector2?)tap);
                Assert.That(Get<PlayerGamePlayManager>().GetFieldCursor(tap), Is.EqualTo(UI.FieldCursor.Normal));
                Assert.That((bool)Call(Get<PlayerGamePlayManager>(), "TryInteractWithTappedTarget"), Is.True);
                Assert.That(source.HasNativeThreePhaseActions, Is.False);
                Assert.That(source.NativeInteractionState, Is.Zero);
                Assert.That(source.ObjectInfo.SwitchState, Is.Zero);
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
                // The native near24 branch bypasses layer/line/height checks.
                // This controlled pre-ground-sample frame intentionally keeps
                // renderY near the source while Role.layer has just changed.
                fixture.Player.Transform.Position = source.ObjectInfo.GameBoxPosition.ToUnityPosition();
                Assert.That(Get<PlayerGamePlayManager>().GetFieldCursor(tap), Is.EqualTo(UI.FieldCursor.Check));
                Assert.That((bool)Call(Get<PlayerGamePlayManager>(), "TryInteractWithTappedTarget"), Is.True);
                Assert.That(source.HasNativeThreePhaseActions, Is.True);
                scene.TickScriptObjectMovements(.001f);
                Assert.That(source.ObjectInfo.SwitchState, Is.EqualTo(1));
                Assert.That(fixture.Movement.GetCurrentLayerIndex(), Is.EqualTo(1));
                Assert.That(fixture.Player.Transform.Position.y, Is.EqualTo(102f / 20f).Within(.0001f),
                    "The actual near-bypass movement polls Role.layer1 NAV100GB plus native foot2GB, not source.layer0.");
                Assert.That(fixture.Player.GetComponent<ActorActionController>().GetCurrentAction(),
                    Is.EqualTo(ActorConstants.ActionToNameMap[ActorActionType.Check]));
            }
            finally
            {
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(Get<PlayerGamePlayManager>(), previousTap);
                transform.Position = cameraPosition;
                transform.Rotation = cameraRotation;
            }
            AssertQaAudioMuted();
        }

        private sealed class ThreePhaseLoadProbe : IDisposable, ICommandExecutor<ScenePostLoadingNotification>
        {
            internal Action<ScenePostLoadingNotification> Callback;

            internal ThreePhaseLoadProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(ScenePostLoadingNotification command) => Callback?.Invoke(command);

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseControlledPostArchiveFailureRollsBackProcessScratchBeforePreviousRecovery()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            using var slots = new SceneStorageSlotScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            ThreePhaseSource(scene, 23).NativePhase = 3;
            ThreePhaseSave99();
            GameSaveSnapshot candidate = ObjectMovementRead99();
            candidate.NativeThreePhaseCycle = 0;
            Assert.That(((SaveSlotStore)Field(Get<SaveManager>(), "_slots")).Write(99, candidate,
                snapshot => (bool)Call(Get<SaveManager>(), "ValidateSnapshot", snapshot)), Is.True);
            File.Delete(((SaveSlotStore)Field(Get<SaveManager>(), "_slots")).GetSlotPath(99) + ".bak");
            using var probe = new ThreePhaseLoadProbe();
            bool failedAfterArchive = false;
            int observedCandidatePhase = -1;
            probe.Callback = notice =>
            {
                if (failedAfterArchive || !notice.NewSceneInfo.Is("m13", "1"))
                    return;
                failedAfterArchive = true;
                observedCandidatePhase = ThreePhaseSource(Get<SceneManager>().GetCurrentScene(), 23).NativePhase;
                throw new InvalidOperationException("Controlled postArchive failure for process memento recovery");
            };
            yield return ObjectMovementRestore99();
            Assert.That(failedAfterArchive, Is.True);
            Assert.That(observedCandidatePhase, Is.EqualTo(1), "The intentionally failing candidate actually ran postArchive.");
            Assert.That(ThreePhaseProcess.Cycle, Is.EqualTo(-1));
            Assert.That(ThreePhaseSource(Get<SceneManager>().GetCurrentScene(), 23).NativePhase, Is.EqualTo(3));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeThreePhaseControlledRedirectCommitsProcessCycleThroughSuccessfulRedirectPath()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            using var slots = new SceneStorageSlotScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            ThreePhaseLoad("1");
            yield return ThreePhaseSettleEntry();
            ThreePhaseSave99();
            var candidate = ObjectMovementRead99();
            candidate.NativeThreePhaseCycle = 0;
            candidate.Fog = new SavedSceneFog { Mode = 2, Height = 50f, NativeFalloff = 2 };
            Assert.That(((SaveSlotStore)Field(Get<SaveManager>(), "_slots")).Write(99, candidate,
                snapshot => (bool)Call(Get<SaveManager>(), "ValidateSnapshot", snapshot)), Is.True);
            using var probe = new ThreePhaseLoadProbe();
            bool redirected = false;
            int beforeRedirectPhase = -1;
            probe.Callback = notice =>
            {
                if (redirected || !notice.NewSceneInfo.Is("m13", "1"))
                    return;
                redirected = true;
                beforeRedirectPhase = ThreePhaseSource(Get<SceneManager>().GetCurrentScene(), 23).NativePhase;
                Pal3.Instance.Execute(new SceneLoadCommand("m13", "4"));
            };
            yield return ObjectMovementRestore99();
            Assert.That(redirected, Is.True);
            Assert.That(beforeRedirectPhase, Is.EqualTo(1));
            // The redirect skips presentation restore. Only the shared falloff
            // follows the player to M13/4, not M13/1's plane.
            var fog = Get<SceneManager>().GetCurrentScene().CaptureFog();
            Assert.That(fog.NativeFalloff, Is.EqualTo(2));
            Assert.That(fog.Mode, Is.Zero);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m13", "4"), Is.True);
            Assert.That(ThreePhaseProcess.Cycle, Is.Zero);
            Assert.That(ThreePhaseSource(Get<SceneManager>().GetCurrentScene(), 12).NativePhase, Is.EqualTo(1));
        }
    }
}
#endif
