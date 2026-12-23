// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.Primitives;
    using Data;
    using Dev;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using GamePlay;
    using GameSystems.Dialogue;
    using Input;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator ActorScriptIceValleyArchiveKeepsTheEncounterOnItsTrigger()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var resources = Get<GameResourceProvider>();
            var archive = System.IO.Path.Combine(resources.DataRoot, "..", "..", "others", "游戏存档", "PAL3", "save", "pal32.arc");
            var save = OriginalSaveImporter.Read(System.IO.File.ReadAllBytes(archive), resources, Get<GameSystems.Team.PlayerProgressManager>());
            var slots = (SaveSlotStore)Field(Get<SaveManager>(), "_slots");
            Assert.That(slots.Write(99, save, LegacyCheckpointValidate), Is.True);
            yield return ObjectMovementRestore99();

            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetSceneInfo().Is("m22", "3"), Is.True);
            var scripts = Get<ScriptManager>();
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Ice Valley initialization");
            var player = scene.GetActorGameEntity(0);
            var xueJian = scene.GetActorGameEntity(1);
            Assert.That(scene.GetActor(1).GetScriptId(), Is.EqualTo(1044));
            Assert.That(scene.GetActor(1).IsActive, Is.True);
            player.Transform.Position = xueJian.Transform.Position + Vector3.left;
            player.Transform.Forward = Vector3.right;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(xueJian.GetComponent<ActorController>().IsDirectlyInteractable(1), Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);

            var encounter = scene.GetAllSceneObjects().Values.Single(item => item.ObjectInfo.ScriptId == 1006);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(encounter.ObjectInfo.Id));
            Assert.That(scripts.CreateInteractionScriptWaiter(1006), Is.Not.Null);
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ActorScriptPointerRechecksTheTargetDuringApproach()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            yield return null;
            var gameplay = Get<PlayerGamePlayManager>();
            var actor = world.Scene.GetActor(world.NpcId);
            var script = actor.GetScriptId();
            var point = world.PointAtNpc();
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Talk));
            actor.ChangeScriptId(uint.MaxValue);
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Normal));
            typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, (Vector2?)point);
            Assert.That((bool)Call(gameplay, "TryInteractWithTappedTarget"), Is.True);
            Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);

            actor.ChangeScriptId(script);
            Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(FieldCursor.Talk));
            Assert.That((bool)Call(gameplay, "TryInteractWithTappedTarget"), Is.True);
            Assert.That(gameplay.IsApproachingNpcByPointer, Is.True);
            actor.ChangeScriptId(uint.MaxValue);
            yield return Wait(() => !gameplay.IsApproachingNpcByPointer, "stale NPC approach cancellation");
            Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator StationaryNpcReloadCorrectsOnlyTheLegacySpawn()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var scene = SceneStorageLoad("q03", "q03");
#if PAL3
            const int id = 30;
#elif PAL3A
            const int id = 13;
#endif
            var info = scene.GetActor(id).Info;
            var old = new GameBoxVector3(info.GameBoxXPosition, info.GameBoxYPosition, info.GameBoxZPosition).ToUnityPosition();
            var npc = scene.GetActorGameEntity(id);
            var movement = npc.GetComponent<ActorMovementController>();
            Vector3 grounded = movement.SpawnPosition;
            Assert.That(grounded, Is.Not.EqualTo(old));
            Assert.That(movement.RestoreSavedPosition(old + Vector3.up), Is.EqualTo(old + Vector3.up));
            Assert.That(movement.RestoreSavedPosition(old + Vector3.forward), Is.EqualTo(old + Vector3.forward));

            npc.Transform.Position = old;
            Assert.That(Get<MainMenu>().TryOpenSavingPointMenu(), Is.True);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            var restored = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(id);
            Assert.That(Vector3.Distance(restored.Transform.Position, grounded), Is.LessThan(.005f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StationaryNpcOnBlockedGroundKeepsItsFootingAndDialogue()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q03", "q03");
#if PAL3
            const int id = 30;
            const int script = 1223;
            var approach = new Vector2Int(88, 238);
            CheckStationaryNpcGround(scene, id, -44.5f);
            CheckStationaryNpcGround(scene, 29, 2.2f);
#elif PAL3A
            const int id = 13;
            const int script = 4002;
            var approach = new Vector2Int(127, 143);
            CheckStationaryNpcGround(scene, id, -10.3f);
#endif
            var player = scene.GetActorGameEntity(0);
            var npc = scene.GetActorGameEntity(id);
            var map = scene.GetTilemap();
            player.Transform.Position = map.GetWorldPosition(approach, 0);
            yield return new WaitForFixedUpdate();
            Vector3 toward = npc.Transform.Position - player.Transform.Position;
            Assert.That(Mathf.Abs(toward.y), Is.LessThan(.05f));
            toward.y = 0;
            player.Transform.Forward = toward.normalized;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(Get<ScriptManager>().CreateInteractionScriptWaiter(script), Is.Not.Null);
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator StationaryInnkeepersUseTheFloorBehindTheirCounters()
        {
            yield return BootAndEnter();
            CheckStationaryNpcGround(SceneStorageLoad("q05", "q05"), 57, 90.4f);
            CheckStationaryNpcGround(SceneStorageLoad("q02", "qn11"), 11, -8f);
            CheckStationaryNpcGround(SceneStorageLoad("q02", "qn11y"), 11, -8f);
            // The raised floor and the lower slab overlap under this counter.
            CheckStationaryNpcGround(SceneStorageLoad("q10", "n06"), 11, 5.8f);
            CheckStationaryNpcGround(SceneStorageLoad("q10", "n06y"), 11, 5.8f);
        }
#endif

        private static void CheckStationaryNpcGround(GameScene scene, int id, float gameBoxHeight)
        {
            var info = scene.GetActor(id).Info;
            var npc = scene.GetActorGameEntity(id);
            var expected = new GameBoxVector3(info.GameBoxXPosition, gameBoxHeight, info.GameBoxZPosition).ToUnityPosition();
            var movement = npc.GetComponent<ActorMovementController>();
            Assert.That(scene.GetTilemap().TryGetTile(expected, info.LayerIndex, out var tile), Is.True);
            Assert.That(tile.HasGround(), Is.False);
            Assert.That(Vector3.Distance(movement.SpawnPosition, expected), Is.LessThan(.005f), $"NPC {id}");
            Assert.That(npc.Transform.Position, Is.EqualTo(movement.SpawnPosition));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CounterInteractionKeepsTheAuthoredPositionOnTheWallMargin()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q02", "n04");
#elif PAL3A
            var scene = SceneStorageLoad("q01", "n02");
#endif
            var actor = scene.GetActor(11);
            var info = actor.Info;
            var authored = new GameBoxVector3(info.GameBoxXPosition, info.GameBoxYPosition,
                info.GameBoxZPosition).ToUnityPosition();
            var map = scene.GetTilemap();
            Assert.That(map.TryGetTile(authored, info.LayerIndex, out var tile), Is.True);
            Assert.That(tile.DistanceToNearestObstacle, Is.EqualTo(1));
            Assert.That(tile.IsWalkable(), Is.False);
            authored.y = tile.GameBoxYPosition.ToUnityYPosition();
            var keeper = scene.GetActorGameEntity(actor.Id);
            Assert.That(keeper.GetComponent<ActorMovementController>().SpawnPosition, Is.EqualTo(authored));
            Assert.That(keeper.Transform.Position, Is.EqualTo(authored));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CounterInteractionOpensAnInnFromTwoTilesBack()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q01", "xn01a");
            var aisle = new Vector2Int(30, 20);
            const int id = 13;
#elif PAL3A
            var scene = SceneStorageLoad("q01", "n03");
            var aisle = new Vector2Int(31, 17);
            const int id = 11;
#endif
            var player = scene.GetActorGameEntity(0);
            var keeper = scene.GetActorGameEntity(id);
            player.Transform.Position = scene.GetTilemap().GetWorldPosition(aisle, 0);
            Vector3 toward = keeper.Transform.Position - player.Transform.Position;
            toward.y = 0f;
            Assert.That(toward.magnitude, Is.GreaterThan(6f));
            player.Transform.Forward = toward.normalized;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(Get<ScriptManager>().CreateInteractionScriptWaiter(scene.GetActor(id).GetScriptId()), Is.Not.Null);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CounterInteractionReachesTheKeeperFromTheCustomerAisle()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q02", "n04");
            // Stay beyond the ordinary six-unit range of the authored keeper.
            var aisle = new Vector2Int(14, 17);
#elif PAL3A
            var scene = SceneStorageLoad("q02", "qn11");
            var aisle = new Vector2Int(15, 10);
#endif
            var player = scene.GetActorGameEntity(0);
            var keeper = scene.GetActorGameEntity(11);
            var scripts = Get<ScriptManager>();
            uint script = scene.GetActor(11).GetScriptId();
            var start = scene.GetTilemap().GetWorldPosition(aisle, 0);
            player.Transform.Position = start;
            Vector3 toward = keeper.Transform.Position - start;
            toward.y = 0f;
            Assert.That(toward.magnitude, Is.GreaterThan(6f));
            player.Transform.Forward = -toward.normalized;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(scripts.CreateInteractionScriptWaiter(script), Is.Null, "Do not extend reach behind the player.");
            player.Transform.Forward = toward.normalized;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(scripts.CreateInteractionScriptWaiter(script), Is.Not.Null);
            Assert.That(player.Transform.Position, Is.EqualTo(start));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CounterPointerApproachesFromTheCustomerAisle()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q02", "n04");
            var from = new Vector2Int(10, 17);
#elif PAL3A
            var scene = SceneStorageLoad("q02", "qn11");
            var from = new Vector2Int(15, 16);
#endif
            var player = scene.GetActorGameEntity(0);
            var keeper = scene.GetActorGameEntity(11);
            var map = scene.GetTilemap();
            Assert.That(map.TryGetTile(from, 0, out var floor) && floor.IsWalkable(), Is.True);
            player.Transform.Position = map.GetWorldPosition(from, 0);
            var gameplay = Get<PlayerGamePlayManager>();
            var scripts = Get<ScriptManager>();
            uint script = scene.GetActor(11).GetScriptId();
            Call(gameplay, "StartInteraction", Call(gameplay, "ApproachActorFromPointerAsync", (11, keeper)));
            yield return Wait(() => !gameplay.IsApproachingNpcByPointer, "approach shop counter");
            Assert.That(scripts.CreateInteractionScriptWaiter(script), Is.Not.Null);
            Assert.That(map.GetTilePosition(player.Transform.Position, 0), Is.Not.EqualTo(from));
            Assert.That(map.TryGetTile(player.Transform.Position, 0, out var end) && end.IsWalkable(), Is.True);
        }

        private sealed class NpcPointerEvents : IDisposable,
            ICommandExecutor<PlayerInteractionRequest>,
            ICommandExecutor<DialogueRenderTextCommand>,
            ICommandExecutor<ScriptFinishedRunningNotification>,
            ICommandExecutor<GameStateChangedNotification>
        {
            private readonly uint _script;
            private readonly string _speaker;
            private readonly InputAction _tap;
            private readonly int? _pointerTarget;
            private readonly GameScene _pointerScene;
            private readonly IGameEntity _pointerPlayer;
            private readonly IGameEntity _pointerNpc;
            internal float? AdmissionDistance;
            internal float? AdmissionLimit;
            internal string AdmissionAction;
            internal Vector3 AdmissionPosition;
            internal int Taps;
            internal int FacingRequests;
            internal int MatchingDialogues;
            internal int Finished;
            internal PalScriptRunner Runner;
            internal Vector2? LastWorldPoint;

            internal NpcPointerEvents(uint script, string speaker, int? pointerTarget = null)
            {
                _script = script;
                _speaker = speaker;
                _pointerTarget = pointerTarget;
                if (pointerTarget.HasValue)
                {
                    _pointerScene = Get<SceneManager>().GetCurrentScene();
                    _pointerPlayer = _pointerScene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
                    _pointerNpc = _pointerScene.GetActorGameEntity(pointerTarget.Value);
                }
                _tap = Get<PlayerInputActions>().Gameplay.OnTap;
                Assert.That(_tap.bindings.Count, Is.EqualTo(1));
                Assert.That(_tap.bindings[0].effectivePath, Is.EqualTo("<Mouse>/leftButton"));
                _tap.performed += OnTap;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            private void OnTap(InputAction.CallbackContext context)
            {
                // The production callback may already disable the gameplay map.
                // CallbackContext.control is no longer valid after that handoff.
                Taps++;
                LastWorldPoint = (Vector2?)Field(Get<PlayerGamePlayManager>(), "_lastInputTapPosition");
            }

            public void Execute(GameStateChangedNotification command)
            {
                if (!_pointerTarget.HasValue || AdmissionDistance.HasValue || command.PreviousState != GameState.Gameplay ||
                    command.NewState != GameState.Cutscene)
                    return;
                // InteractWithActorAsync publishes this synchronously before
                // Stop/LookAt can rotate either model and change its bounds.
                GameScene scene = Get<SceneManager>().GetCurrentScene();
                var player = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());
                var target = scene.GetActorGameEntity(_pointerTarget.Value);
                if (!ReferenceEquals(scene, _pointerScene) || !ReferenceEquals(player, _pointerPlayer) ||
                    !ReferenceEquals(target, _pointerNpc) || player.IsNullOrDisposed() || target.IsNullOrDisposed() ||
                    target.GetComponent<ActorController>().GetActor().GetScriptId() != _script ||
                    Get<PlayerGamePlayManager>().IsApproachingNpcByPointer)
                    return;
                var playerAction = player.GetComponent<ActorActionController>();
                AdmissionPosition = player.Transform.Position;
                AdmissionAction = playerAction.GetCurrentAction();
                AdmissionDistance = Vector3.Distance(playerAction.GetRendererBounds().center,
                    target.GetComponent<ActorActionController>().GetRendererBounds().center);
                AdmissionLimit = target.GetComponent<ActorController>().GetActor().GetInteractionMaxDistance();
                Debug.Log($"NPC pointer actual talk admission idle={AdmissionAction} distance={AdmissionDistance}/{AdmissionLimit}");
            }

            public void Execute(PlayerInteractionRequest command) => FacingRequests++;

            public void Execute(DialogueRenderTextCommand command)
            {
                var executing = (PalScriptRunner)Field(Get<ScriptManager>(), "_executingScript");
                if (executing?.ScriptId != _script || executing.ScriptType != PalScriptType.Scene ||
                    !command.DialogueText.Contains(_speaker, StringComparison.Ordinal))
                    return;
                Runner = executing;
                MatchingDialogues++;
            }

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (Runner != null && command.Matches(Runner))
                {
                    Assert.That(command.IsCanceled, Is.False, "The actual NPC dialogue must finish normally.");
                    Finished++;
                }
            }

            public void Dispose()
            {
                _tap.performed -= OnTap;
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            }
        }

        // This is a controlled component fixture in genuine SCN/NAV/model resources,
        // not a natural chapter. Only setup changes poses; all interaction legs use input.
        private sealed class NpcPointerWorld : IDisposable
        {
            internal readonly GameScene Scene;
            internal readonly IGameEntity Player;
            internal readonly IGameEntity Npc;
            internal readonly int NpcId;
            internal readonly uint Script;
            internal readonly string Speaker;
            internal readonly Vector2Int PlayerTile;
            internal readonly Vector2Int NpcTile;
            private readonly Vector3 _playerPosition, _npcPosition, _cameraPosition;
            private readonly Quaternion _playerRotation, _npcRotation, _cameraRotation;
            private readonly int _playerLayer, _npcLayer;
            private readonly bool _follow;
            private readonly Camera _camera;
#if PAL3A
            private readonly NativePlayerEntryPose[] _nativePoses;
#endif

            internal NpcPointerWorld(GameScene scene)
            {
                Scene = scene;
#if PAL3
                NpcId = 18;
                Script = 1203;
                Speaker = "阮闹儿";
#elif PAL3A
                NpcId = 13;
                Script = 4004;
                Speaker = "尹绯羽";
#endif
                Player = scene.GetActorGameEntity(0);
                Npc = scene.GetActorGameEntity(NpcId);
                Assert.That(scene.GetActor(NpcId).GetScriptId(), Is.EqualTo(Script));
                Assert.That(Npc.GetComponent<ActorController>().IsActive, Is.True);
                Assert.That(Npc.GetComponent<ActorController>().GetCurrentBehaviour(), Is.EqualTo(ActorBehaviourType.None));
                _playerPosition = Player.Transform.Position;
                _playerRotation = Player.Transform.Rotation;
                _npcPosition = Npc.Transform.Position;
                _npcRotation = Npc.Transform.Rotation;
                _playerLayer = Player.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
                _npcLayer = Npc.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
                _camera = (Camera)Field(Get<global::Pal3.Game.Camera.CameraManager>(), "_camera");
                Assert.That(_camera, Is.Not.Null);
                _cameraPosition = _camera.transform.position;
                _cameraRotation = _camera.transform.rotation;
                _follow = (bool)Field(Get<global::Pal3.Game.Camera.CameraManager>(), "_cameraFollowPlayer");
#if PAL3A
                _nativePoses = NativeMainActorPoseState.Process.CaptureForIsolation();
#endif
                (PlayerTile, NpcTile) = NpcPointerFindPair(scene, NpcId);
                Get<global::Pal3.Game.Camera.CameraManager>().Execute(new CameraFollowPlayerCommand(0));
                Place(Player, PlayerTile, 0);
                Place(Npc, NpcTile, NpcId);
                Vector3 away = Player.Transform.Position - Npc.Transform.Position;
                away.y = 0;
                Player.Transform.Forward = away.normalized;
                Physics.SyncTransforms();
            }

            internal void PlacePlayerForFacing()
            {
                Get<global::Pal3.Game.Camera.CameraManager>().Execute(new CameraFollowPlayerCommand(0));
                Tilemap map = Scene.GetTilemap();
                Vector2Int direction = new(Math.Sign(PlayerTile.x - NpcTile.x), Math.Sign(PlayerTile.y - NpcTile.y));
                Vector2Int near = NpcTile + direction * 2;
                Assert.That(map.TryGetTile(near, 0, out var nav) && nav.IsWalkable(), Is.True);
                Place(Player, near, 0);
                Vector3 facing = Npc.Transform.Position - Player.Transform.Position;
                facing.y = 0;
                Player.Transform.Forward = facing.normalized;
                Physics.SyncTransforms();
                PointAtNpc();
            }

            internal Vector2 PointAtNpc()
            {
                var geometry = new NativeActorInteractionGeometry(Get<GameResourceProvider>());
                Assert.That(geometry.TryGetBounds(Scene.GetActor(NpcId), Npc.GetComponent<ActorActionController>(),
                    initial: false, out var bounds), Is.True);
                Vector3 center = Npc.Transform.Position + new GameBoxVector3(
                    (bounds.Min.x + bounds.Max.x) / 2, (bounds.Min.y + bounds.Max.y) / 2,
                    (bounds.Min.z + bounds.Max.z) / 2).ToUnityPosition();
                Vector2 point = FrameLeft(center);
                Ray ray = Get<global::Pal3.Game.Camera.CameraManager>().GetScreenPointRay(point);
                Assert.That(NativeActorInteractionGeometry.RayHits(bounds, Npc.Transform.Position, ray), Is.True,
                    "Independent raw-model ray evidence, not the private production selector.");
                Assert.That(NativeActorInteractionGeometry.IsInCameraView(bounds, Npc,
                    Get<global::Pal3.Game.Camera.CameraManager>().GetInteractionFrustumPlanes()), Is.True);
                return point;
            }

            internal void PutNpcBehindScreenPoint(Vector2 point)
            {
                Get<global::Pal3.Game.Camera.CameraManager>().Execute(new CameraFollowPlayerCommand(0));
                var geometry = new NativeActorInteractionGeometry(Get<GameResourceProvider>());
                Assert.That(geometry.TryGetBounds(Scene.GetActor(NpcId), Npc.GetComponent<ActorActionController>(),
                    initial: false, out var bounds), Is.True);
                Vector3 center = Npc.Transform.Position + new GameBoxVector3(
                    (bounds.Min.x + bounds.Max.x) / 2, (bounds.Min.y + bounds.Max.y) / 2,
                    (bounds.Min.z + bounds.Max.z) / 2).ToUnityPosition();
                FrameAt(center, point);
                Assert.That(NativeActorInteractionGeometry.RayHits(bounds, Npc.Transform.Position,
                    Get<global::Pal3.Game.Camera.CameraManager>().GetScreenPointRay(point)), Is.True,
                    "The real role button must cover a genuine selectable model, not an unrelated empty ray.");
                Assert.That(NativeActorInteractionGeometry.IsInCameraView(bounds, Npc,
                    Get<global::Pal3.Game.Camera.CameraManager>().GetInteractionFrustumPlanes()), Is.True);
            }

            internal Vector2 FrameLeft(Vector3 point)
            {
                Vector2 screen = new(Screen.width * .3f, Screen.height * .5f);
                FrameAt(point, screen);
                return screen;
            }

            private void FrameAt(Vector3 center, Vector2 screen)
            {
                Get<global::Pal3.Game.Camera.CameraManager>().Execute(new CameraFollowPlayerCommand(0));
                // Use the real projection rather than guessing a fixed angle in the narrow native FOV.
                // Nonzero X/Y/Z offsets also avoid the native parallel-plane ray edge case.
                _camera.transform.position = center + new Vector3(6, 7, -9);
                _camera.transform.LookAt(center);
                Vector3 projected = _camera.WorldToScreenPoint(center);
                Assert.That(projected.z, Is.Positive);
                Vector3 atRequestedPixel = _camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, projected.z));
                _camera.transform.position += center - atRequestedPixel;
                Vector3 actual = _camera.WorldToScreenPoint(center);
                Assert.That(actual.z, Is.Positive);
                Assert.That(Vector2.Distance(actual, screen), Is.LessThan(2));
                Ray ray = Get<global::Pal3.Game.Camera.CameraManager>().GetScreenPointRay(screen);
                Debug.Log($"NPC pointer controlled camera: size={Screen.width}x{Screen.height}, fov={_camera.fieldOfView}, aspect={_camera.aspect}, requested={screen}, actual={actual}, rayOrigin={ray.origin:F6}, rayDirection={ray.direction:F6}.");
            }

            private void Place(IGameEntity entity, Vector2Int tile, int id)
            {
                entity.GetComponent<ActorMovementController>().CancelMovement();
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(id, 0));
                entity.Transform.Position = Scene.GetTilemap().GetWorldPosition(tile, 0);
            }

            public void Dispose()
            {
                // Cancel any failure-path dialogue/approach before restoring the fixture's transforms.
                Pal3.Instance.Execute(new ResetGameStateCommand());
                if (ReferenceEquals(Scene, Get<SceneManager>().GetCurrentScene()))
                {
                    Player.GetComponent<ActorMovementController>().CancelMovement();
                    Npc.GetComponent<ActorMovementController>().CancelMovement();
                    Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, _playerLayer));
                    Pal3.Instance.Execute(new ActorSetNavLayerCommand(NpcId, _npcLayer));
                    Player.Transform.SetPositionAndRotation(_playerPosition, _playerRotation);
                    Npc.Transform.SetPositionAndRotation(_npcPosition, _npcRotation);
                }
                Get<global::Pal3.Game.Camera.CameraManager>().Execute(new CameraFollowPlayerCommand(_follow ? 1 : 0));
                _camera.transform.SetPositionAndRotation(_cameraPosition, _cameraRotation);
#if PAL3A
                NativeMainActorPoseState.Process.RestoreForIsolation(_nativePoses);
#endif
                Physics.SyncTransforms();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator NpcWorldPointerMouseStartsTheActualNpcScriptWithoutFacingInteraction()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            using var events = new NpcPointerEvents(world.Script, world.Speaker, world.NpcId);
            yield return null;
            Vector3 pointerStart = world.Player.Transform.Position;
            float range = world.Npc.GetComponent<ActorController>().GetActor().GetInteractionMaxDistance();
            Assert.That(Vector3.Distance(pointerStart, world.Npc.Transform.Position), Is.GreaterThan(range + 1));
            Assert.That(Vector3.Dot(world.Player.Transform.Forward,
                (world.Npc.Transform.Position - world.Player.Transform.Position).normalized), Is.LessThan(0));
            Vector2 point = world.PointAtNpc();
            NpcPointerAssertNoFacingUi(point);
            var observations = new List<string>();
            void Observe()
            {
                var gameplay = Get<PlayerGamePlayManager>();
                var movement = world.Player.GetComponent<ActorMovementController>();
                var targetMovement = world.Npc.GetComponent<ActorMovementController>();
                var path = (Engine.Navigation.Path)Field(movement, "_currentPath");
                Vector3 center = world.Player.GetComponent<ActorActionController>().GetRendererBounds().center;
                Vector3 targetCenter = world.Npc.GetComponent<ActorActionController>().GetRendererBounds().center;
                observations.Add($"t={Time.realtimeSinceStartup:F3} taps={events.Taps} pending={gameplay.IsApproachingNpcByPointer} " +
                    $"moving={movement.IsMovementInProgress()} hold={Field(movement, "_isMovementOnHold")} " +
                    $"generation={Field(movement, "_movementGeneration")} path={path.GetAllWayPoints().Length}/" +
                    $"{Field(path, "_currentWayPointIndex")} next={(path.IsEndOfPath() ? "end" : path.GetCurrentWayPoint().ToString("F3"))} " +
                    $"player={world.Player.Transform.Position.ToString("F3")} target={world.Npc.Transform.Position.ToString("F3")} " +
                    $"layer={movement.GetCurrentLayerIndex()}/{targetMovement.GetCurrentLayerIndex()} " +
                    $"centers={center.ToString("F3")}/{targetCenter.ToString("F3")} distance={Vector3.Distance(center, targetCenter):F3}/{range} " +
                    $"collision={movement.IsDuringCollision()} state={Get<GameStateManager>().GetCurrentState()} " +
                    $"input={Get<PlayerActorManager>().IsPlayerInputEnabled()} control={Get<PlayerActorManager>().IsPlayerActorControlEnabled()} " +
                    $"moveInput={Get<PlayerInputActions>().Gameplay.Movement.ReadValue<Vector2>()} dt={Engine.Services.GameTimeProvider.Instance.DeltaTime:F3} " +
                    $"scripts={Get<ScriptManager>().GetNumberOfRunningScripts()}");
            }
            Observe();
            IEnumerator click = NpcPointerMouseClick(point);
            try
            {
                while (click.MoveNext())
                {
                    yield return click.Current;
                    Observe();
                }
            }
            finally
            {
                (click as IDisposable)?.Dispose();
            }
            float deadline = Time.realtimeSinceStartup + 45;
            float nextObservation = 0;
            while (!(events.MatchingDialogues > 0 && NpcPointerDialogueVisible(world.Speaker)) &&
                Time.realtimeSinceStartup < deadline && (Get<PlayerGamePlayManager>().IsApproachingNpcByPointer ||
                    Get<GameStateManager>().GetCurrentState() == GameState.Cutscene ||
                    Get<ScriptManager>().GetNumberOfRunningScripts() > 0))
            {
                if (Time.realtimeSinceStartup >= nextObservation)
                {
                    Observe();
                    nextObservation = Time.realtimeSinceStartup + .5f;
                }
                yield return null;
            }
            Observe();
            Debug.Log("NPC approach passive observations\n" + string.Join("\n", observations));
            Assert.That(events.MatchingDialogues > 0 && NpcPointerDialogueVisible(world.Speaker), Is.True,
                "actual Mouse OnTap must approach and start the authored NPC dialogue");
            Assert.That(events.Taps, Is.EqualTo(1));
            Assert.That(events.LastWorldPoint.HasValue, Is.True);
            Assert.That(Vector2.Distance(events.LastWorldPoint.Value, point), Is.LessThan(.01f));
            Assert.That(events.FacingRequests, Is.Zero,
                "Editor touch UI must not replace the world point with a facing/Space interaction.");
            Assert.That(events.Runner, Is.Not.Null);
            Assert.That(events.AdmissionDistance.HasValue, Is.True, "Observe the actual production talk admission before LookAt changes the model bounds.");
            Assert.That(events.AdmissionLimit, Is.EqualTo(range));
            Assert.That(events.AdmissionDistance.Value, Is.LessThanOrEqualTo(range));
            Assert.That(events.AdmissionAction, Is.EqualTo(world.Player.GetComponent<ActorController>().GetActor().GetIdleAction()).IgnoreCase);
            Assert.That(Vector3.ProjectOnPlane(events.AdmissionPosition - pointerStart, Vector3.up).magnitude, Is.GreaterThan(.3f));
            yield return NpcPointerFinishDialogue(events, 1);

            // Preserve existing Space interaction separately, after the point leg has proved itself.
            world.PlacePlayerForFacing();
            int taps = events.Taps;
            int facing = events.FacingRequests;
            int dialogues = events.MatchingDialogues;
            Vector3 spacePosition = world.Player.Transform.Position;
            yield return NaturalOpeningKey(Key.Space);
            yield return Wait(() => events.MatchingDialogues > dialogues && NpcPointerDialogueVisible(world.Speaker),
                "ordinary facing Space still starts the same genuine NPC script");
            Assert.That(events.Taps, Is.EqualTo(taps));
            Assert.That(events.FacingRequests, Is.EqualTo(facing), "Keyboard calls the existing facing handler directly, not the touch request.");
            Assert.That(Vector3.ProjectOnPlane(world.Player.Transform.Position - spacePosition, Vector3.up).magnitude,
                Is.LessThan(.01f), "Keyboard facing interaction must not acquire the mouse-only automatic approach.");
            yield return NpcPointerFinishDialogue(events, 2);

            world.PlacePlayerForFacing();
            int padDialogues = events.MatchingDialogues;
            Vector3 padPosition = world.Player.Transform.Position;
            yield return NpcPointerGamepadConfirm();
            yield return Wait(() => events.MatchingDialogues > padDialogues && NpcPointerDialogueVisible(world.Speaker),
                "gamepad keeps the existing near facing interaction");
            Assert.That(events.Taps, Is.EqualTo(taps));
            Assert.That(events.FacingRequests, Is.EqualTo(facing));
            Assert.That(Vector3.ProjectOnPlane(world.Player.Transform.Position - padPosition, Vector3.up).magnitude,
                Is.LessThan(.01f), "Gamepad facing interaction must not acquire automatic approach.");
            yield return NpcPointerFinishDialogue(events, 3);

            // This leg is genuine UI touch input; it is not used as evidence for the Mouse point fix.
            world.PlacePlayerForFacing();
            Vector3 touchPosition = world.Player.Transform.Position;
            var touch = Touchscreen.current;
            if (touch == null || touch.native)
                touch = CreateTestDevice<Touchscreen>();
            Vector2 right = new(Screen.width * .75f, Screen.height * .4f);
            int beforeTouchTaps = events.Taps;
            int beforeTouchFacing = events.FacingRequests;
            try
            {
                // Switch from the preceding gamepad through real left-side
                // touch input before testing the right-half facing action.
                // This does not claim first-touch wake-up acceptance.
                Vector2 wake = new(Screen.width * .1f, Screen.height * .4f);
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 26,
                    phase = UnityEngine.InputSystem.TouchPhase.Began,
                    position = wake,
                });
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 26,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = wake,
                });
                yield return null;
                yield return null;
                Assert.That(events.Taps, Is.EqualTo(beforeTouchTaps));
                Assert.That(events.FacingRequests, Is.EqualTo(beforeTouchFacing));
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 27,
                    phase = UnityEngine.InputSystem.TouchPhase.Began,
                    position = right,
                });
                yield return null;
                yield return null;
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = right }, hits);
                Assert.That(hits.FirstOrDefault().gameObject?.GetComponentInParent<FieldTouchInteractionArea>(), Is.Not.Null,
                    "The untouched right-half interaction overlay must be the actual touch recipient.");
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 27,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = right,
                });
                yield return Wait(() => events.FacingRequests > beforeTouchFacing && NpcPointerDialogueVisible(world.Speaker),
                    "actual right-half touch keeps its accepted facing interaction");
                Assert.That(events.Taps, Is.EqualTo(beforeTouchTaps), "Touch UI is separate from Mouse OnTap.");
                Assert.That(Vector3.ProjectOnPlane(world.Player.Transform.Position - touchPosition, Vector3.up).magnitude,
                    Is.LessThan(.01f), "Touch facing interaction must not acquire automatic approach.");
                yield return NpcPointerFinishDialogue(events, 4);
            }
            finally
            {
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 26,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = new Vector2(Screen.width * .1f, Screen.height * .4f),
                });
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 27,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = right,
                });
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator NpcWorldPointerHudButtonDoesNotStartTheNpcBehindIt()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            using var events = new NpcPointerEvents(world.Script, world.Speaker);
            var controls = Get<TouchControlUIManager>();
            var view = (FieldControlView)Field(controls, "_view");
            Button menuButton = view.MenuButton;
            yield return null;
            Canvas.ForceUpdateCanvases();
            Assert.That(menuButton.isActiveAndEnabled && menuButton.interactable, Is.True);
            var rect = (RectTransform)menuButton.transform;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            world.PutNpcBehindScreenPoint(point);
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Assert.That(hits.FirstOrDefault().gameObject?.GetComponentInParent<Button>(), Is.SameAs(menuButton));
            Vector3 before = world.Player.Transform.Position;
            yield return NpcPointerMouseClick(point);
            yield return Wait(() => Get<MainMenu>().IsOpen, "the actual role HUD button opens the normal menu");
            Assert.That(events.Taps, Is.EqualTo(1));
            Assert.That(events.FacingRequests, Is.Zero);
            Assert.That(events.MatchingDialogues, Is.Zero, "A UI click must not start the real NPC covered by that button.");
            Assert.That(events.Runner, Is.Null);
            Assert.That(Vector3.Distance(world.Player.Transform.Position, before), Is.LessThan(.01f));
            Assert.That(world.Player.GetComponent<ActorMovementController>().IsMovementInProgress(), Is.False);
            Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator NpcWorldPointerEmptyGroundKeepsOrdinaryMovement()
        {
            yield return BootAndEnter();
            yield return NpcPointerLoadScene();
            using var world = new NpcPointerWorld(Get<SceneManager>().GetCurrentScene());
            using var events = new NpcPointerEvents(world.Script, world.Speaker);
            Tilemap map = world.Scene.GetTilemap();
            Vector2Int away = new(Math.Sign(world.PlayerTile.x - world.NpcTile.x), Math.Sign(world.PlayerTile.y - world.NpcTile.y));
            Vector2Int goal = world.PlayerTile + away * 4;
            Assert.That(map.TryGetTile(goal, 0, out var tile) && tile.IsWalkable(), Is.True);
            var path = map.FindPathToTilePositionThreadSafe(world.PlayerTile, goal, 0,
                world.Scene.GetAllActiveActorBlockingTilePositions(0, new[] { 0 }), requireReachable: true);
            Assert.That(path, Is.Not.Empty);
            Assert.That(path.Any(step => NpcPointerInsideTrigger(world.Scene, step)), Is.False,
                "Choose ordinary ground, not a story or portal trigger.");
            Vector3 destination = map.GetWorldPosition(goal, 0);
            Vector3 start = world.Player.Transform.Position;
            Vector2 point = world.FrameLeft(destination);
            NpcPointerAssertNoFacingUi(point);
            Ray groundRay = Get<global::Pal3.Game.Camera.CameraManager>().GetScreenPointRay(point);
            var geometry = new NativeActorInteractionGeometry(Get<GameResourceProvider>());
            foreach (var actor in world.Scene.GetAllActorGameEntities().Where(item => item.Key != 0 && item.Key != 5 &&
                item.Value.GetComponent<ActorController>().IsActive))
            {
                if (geometry.TryGetBounds(world.Scene.GetActor(actor.Key), actor.Value.GetComponent<ActorActionController>(),
                    initial: false, out var bounds))
                    Assert.That(NativeActorInteractionGeometry.RayHits(bounds, actor.Value.Transform.Position, groundRay), Is.False,
                        "The empty-point fixture must not actually hit another real actor: " + actor.Key);
            }
            yield return NpcPointerMouseClick(point);
            yield return Wait(() => events.Taps == 1 && Vector3.Distance(world.Player.Transform.Position, start) > .3f,
                "an empty ground click reaches the existing movement consumer");
            yield return Wait(() => !world.Player.GetComponent<ActorMovementController>().IsMovementInProgress(),
                "ordinary ground movement settles");
            Assert.That(Vector3.ProjectOnPlane(world.Player.Transform.Position - destination, Vector3.up).magnitude,
                Is.LessThanOrEqualTo(.8f));
            Assert.That(events.FacingRequests, Is.Zero);
            Assert.That(events.MatchingDialogues, Is.Zero);
            Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(NaturalOpeningCanControl(), Is.True);
            AssertQaAudioMuted();
        }

        private static IEnumerator NpcPointerLoadScene()
        {
#if PAL3
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(("q01", "b")));
#elif PAL3A
            Get<SceneManager>().LoadScene("q01", "n01");
#endif
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "real NPC room initialization");
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            yield return null;
        }

        private static (Vector2Int Player, Vector2Int Npc) NpcPointerFindPair(GameScene scene, int npcId)
        {
            Tilemap map = scene.GetTilemap();
            var layer = map.GetLayer(0);
            var offsets = new[] { new Vector2Int(16, 0), new Vector2Int(-16, 0), new Vector2Int(0, 16), new Vector2Int(0, -16) };
            var obstacles = scene.GetAllActiveActorBlockingTilePositions(0, new[] { 0, npcId });
            for (int y = 5; y < layer.Height - 5; y++)
                for (int x = 5; x < layer.Width - 5; x++)
                {
                    var player = new Vector2Int(x, y);
                    if (!map.TryGetTile(player, 0, out var from) || !from.IsWalkable() || from.DistanceToNearestObstacle <= 2 ||
                        obstacles.Contains(player) || NpcPointerInsideTrigger(scene, player))
                        continue;
                    foreach (Vector2Int offset in offsets)
                    {
                        Vector2Int npc = player + offset;
                        Vector2Int ground = player - offset / 16 * 4;
                        Vector2Int near = npc - offset / 16 * 2;
                        if (!map.TryGetTile(npc, 0, out var to) || !to.IsWalkable() || to.DistanceToNearestObstacle <= 2 ||
                            !map.TryGetTile(ground, 0, out var empty) || !empty.IsWalkable() ||
                            !map.TryGetTile(near, 0, out var close) || !close.IsWalkable() ||
                            NpcPointerInsideTrigger(scene, npc) || NpcPointerInsideTrigger(scene, ground) || obstacles.Contains(npc))
                            continue;
                        Vector3 npcPosition = map.GetWorldPosition(npc, 0);
                        if (scene.GetAllActorGameEntities().Any(item => item.Key != 0 && item.Key != npcId &&
                            item.Value.GetComponent<ActorController>().IsActive && Vector3.Distance(item.Value.Transform.Position, npcPosition) < 5))
                            continue;
                        Vector2Int[] path = map.FindPathToTilePositionThreadSafe(player, ground, 0, obstacles, requireReachable: true);
                        if (path.Length == 0 || path.Any(step => NpcPointerInsideTrigger(scene, step)))
                            continue;
                        Vector2Int[] approach = map.FindPathToTilePositionThreadSafe(player, npc, 0, obstacles, requireReachable: true);
                        if (approach.Length == 0 || approach.Any(step => NpcPointerInsideTrigger(scene, step)))
                            continue;
                        return (player, npc);
                    }
                }
            Assert.Fail("The genuine scene NAV must provide a controlled open NPC/ground fixture.");
            return default;
        }

        private static bool NpcPointerInsideTrigger(GameScene scene, Vector2Int tile) =>
            scene.GetSceneObjects().Any(item => item.IsActivated && item.ObjectInfo.Type == SceneObjectType.AutoTrigger &&
                item.ObjectInfo.LayerIndex == 0 && !item.ObjectInfo.TileMapTriggerRect.IsEmpty &&
                item.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(tile.x, tile.y));

        private static void NpcPointerAssertNoFacingUi(Vector2 point)
        {
            Canvas.ForceUpdateCanvases();
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Assert.That(hits.Any(hit => hit.gameObject.GetComponentInParent<FieldTouchInteractionArea>() != null), Is.False,
                "Keep the actual point left of the right-half facing interaction region.");
            Debug.Log("NPC point actual UI recipients: " + string.Join(" > ", hits.Select(hit => hit.gameObject.name)));
        }

        private static IEnumerator NpcPointerMouseClick(Vector2 point)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || mouse.native)
                mouse = CreateTestDevice<Mouse>();
            try
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point + Vector2.one * 2 });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
            }
            finally
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            }
            yield return null;
            yield return null;
        }

        private static IEnumerator NpcPointerGamepadConfirm()
        {
            Gamepad pad = Gamepad.current;
            if (pad == null || pad.native)
                pad = CreateTestDevice<Gamepad>();
            try
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                yield return null;
            }
            finally
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
            }
            yield return null;
            yield return null;
        }

        private static bool NpcPointerDialogueVisible(string speaker)
        {
            var dialogue = Get<DialogueManager>();
            return ((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha > .9f &&
                ((string)Field(dialogue, "_visibleDialogueText")).Contains(speaker, StringComparison.Ordinal);
        }

        private static IEnumerator NpcPointerFinishDialogue(NpcPointerEvents events, int completed)
        {
            float deadline = Time.realtimeSinceStartup + 30;
            while (events.Finished < completed || !NaturalOpeningCanControl() || Get<ScriptManager>().GetNumberOfRunningScripts() != 0)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Complete the real NPC dialogue and release its runner/control.");
                if (Get<GameStateManager>().GetCurrentState() == GameState.Cutscene)
                    yield return NaturalOpeningKey(Key.Space);
                else
                    yield return null;
            }
        }
    }
}
