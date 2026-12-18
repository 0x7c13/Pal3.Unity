// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using Dev;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using UI;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class SavePointTouchFacedObject : SceneObject
        {
            private readonly Bounds _bounds;

            internal bool Interacted;

            internal SavePointTouchFacedObject(ScnObjectInfo info, ScnSceneInfo scene, Vector3 center)
                : base(info, scene, hasModel: false)
            {
                _bounds = new Bounds(center, Vector3.one * .5f);
                IsActivated = true;
            }

            public override Bounds GetRendererBounds() => _bounds;

            public override bool IsDirectlyInteractable(float distance) => IsActivated && distance < 3;

            public override bool ShouldGoToCutsceneWhenInteractionStarted() => false;

            public override IEnumerator InteractAsync(InteractionContext context)
            {
                Interacted = true;
                yield break;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointTouchFacesThePointInsteadOfAnInteractableBehindThePlayer()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var (point, player) = PositionForSavingPoint(scene, 5.4f, 6.3f);
            var gameplay = Get<PlayerGamePlayManager>();
            player.Transform.Forward = point.GetGameEntity().Transform.Position - player.Transform.Position;
            byte id = (byte)Enumerable.Range(0, 255).First(candidate => !scene.GetAllSceneObjects().ContainsKey(candidate));
            Vector3 center = player.GetComponent<Actor.Controllers.ActorActionController>().GetRendererBounds().center - player.Transform.Forward * 1.5f;
            var info = new ScnObjectInfo { Id = id, Name = "", Type = SceneObjectType.Switch, InitActive = 1, Times = 255, Parameters = new int[6] };
            var behind = new SavePointTouchFacedObject(info, scene.GetSceneInfo(), center);
            scene.GetAllSceneObjects().Add(id, behind);
            scene.GetAllActivatedSceneObjects().Add(id);
            try
            {
                Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = true });
                yield return Wait(() => Get<MainMenu>().IsOpen, "Facing a reachable point wins over an interactable behind the player");
                Assert.That(behind.Interacted, Is.False);
            }
            finally
            {
                scene.GetAllActivatedSceneObjects().Remove(id);
                scene.GetAllSceneObjects().Remove(id);
                Get<MainMenu>().CloseServiceMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointTouchNearbyPointCannotReplaceAFacedChestOrSwitch()
        {
            yield return BootAndEnter();
            foreach (SceneObjectType type in new[] { SceneObjectType.Chest, SceneObjectType.Switch })
            {
                GameScene scene = LoadSavingPointScene();
                var (point, player) = PositionForSavingPoint(scene, 5.4f, 6.3f);
                var gameplay = Get<PlayerGamePlayManager>();
                player.Transform.Forward = player.Transform.Position - point.GetGameEntity().Transform.Position;
                object[] selection = { null };
                Assert.That((bool)Call(gameplay, "TrySelectNearbyTouchSavingPoint", selection), Is.True);
                byte id = (byte)Enumerable.Range(0, 255).First(candidate => !scene.GetAllSceneObjects().ContainsKey(candidate));
                Vector3 center = player.GetComponent<Actor.Controllers.ActorActionController>().GetRendererBounds().center + player.Transform.Forward;
                var faced = new SavePointTouchFacedObject(new ScnObjectInfo
                {
                    Id = id,
                    Name = string.Empty,
                    Type = type,
                    Times = 255,
                    LayerIndex = point.ObjectInfo.LayerIndex,
                    Parameters = new int[6],
                }, scene.GetSceneInfo(), center);
                scene.GetAllSceneObjects().Add(id, faced);
                scene.GetAllActivatedSceneObjects().Add(id);
                try
                {
                    Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = true });
                    yield return null;
                    Assert.That(faced.Interacted, Is.True, "The ordinary faced object keeps priority over touch saving-point assistance.");
                    Assert.That(gameplay.IsApproachingSavingPoint, Is.False);
                    Assert.That(point.IsInteracting, Is.False);
                    Assert.That(Get<MainMenu>().IsOpen, Is.False);
                }
                finally
                {
                    scene.GetAllActivatedSceneObjects().Remove(id);
                    scene.GetAllSceneObjects().Remove(id);
                }
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointTouchRetainsNativeSelectionFromRealBoundaryFloor()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m22", "3");
            var point = (SavingPointObject)scene.GetSceneObject(24);
            Assert.That(point.IsActivated, Is.True);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<Actor.Controllers.ActorMovementController>();
            var tilePosition = new Vector2Int(239, 119);
            Assert.That(scene.GetTilemap().TryGetTile(tilePosition, 0, out var tile), Is.True);
            Assert.That(tile.HasGround(), Is.True);
            Assert.That(tile.IsWalkable(), Is.False, "A boundary tile can support interaction but not a new walking step.");
            Assert.That(tile.DistanceToNearestObstacle, Is.EqualTo(1));
            movement.CancelMovement();
            player.Transform.Position = scene.GetTilemap().GetWorldPosition(tilePosition, 0) + Vector3.up / 20;
            Vector3 forward = point.GetGameEntity().Transform.Position - player.Transform.Position;
            forward.y = 0;
            player.Transform.Forward = forward.normalized;
            var gameplay = Get<PlayerGamePlayManager>();
            try
            {
                object[] nativeSelection = { null };
                Assert.That((bool)Call(gameplay, "TrySelectNativeSpaceSavingPoint", nativeSelection), Is.True);
                Assert.That(nativeSelection[0], Is.SameAs(point), "The real boundary-floor position already has a valid native target.");
                object[] assistedSelection = { null };
                Assert.That((bool)Call(gameplay, "TrySelectNearbyTouchSavingPoint", assistedSelection), Is.False,
                    "The expanded-range assist keeps its strict native visibility check, including this Distance=1 start tile.");
                Assert.That(assistedSelection[0], Is.Null);
                Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = true });
                yield return Wait(() => Get<MainMenu>().IsOpen,
                    "Touch retains the native saving point instead of rejecting it through the expanded-range assist");
            }
            finally
            {
                Call(gameplay, "CancelSavingPointApproach");
                Get<MainMenu>().CloseServiceMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointTouchClosePointDoesNotRequireSpaceBehindThePlayer()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            Tilemap map = scene.GetTilemap();
            var navigation = Get<GameSystems.Minimap.MinimapManager>().GetInteractionNavigationMap(scene);
            bool CanBlockOnlyBehindPlayer(SavingPointObject candidate, Vector3 position)
            {
                int layer = candidate.ObjectInfo.LayerIndex;
                Vector3 target = SavingPointInteractionRules.GetApproachTarget(position, candidate.GetGameEntity().Transform.Position);
                Vector2Int behind = map.GetTilePosition(target, layer);
                Vector2Int start = map.GetTilePosition(position, layer);
                if (behind == start || !map.TryGetTile(behind, layer, out var before))
                    return false;
                var tiles = map.GetLayer(layer).Tiles;
                int index = behind.x + behind.y * map.GetLayer(layer).Width;
                try
                {
                    tiles[index].DistanceToNearestObstacle = 1;
                    return !navigation.CanGoTile(layer, behind.x, behind.y) &&
                        SavingPointInteractionRules.IsStraightLineClear(start,
                            map.GetTilePosition(candidate.GetGameEntity().Transform.Position, layer),
                            (x, y) => navigation.CanGoInteractionTile(layer, x, y, candidate.ObjectInfo.Id));
                }
                finally
                {
                    tiles[index] = before;
                }
            }
            SavingPointObject point = null;
            var player = scene.GetActorGameEntity(0);
            foreach (var candidate in scene.GetAllSceneObjects().Values.OfType<SavingPointObject>().Where(value => value.IsActivated))
            {
                int layer = candidate.ObjectInfo.LayerIndex;
                Vector2Int center = map.GetTilePosition(candidate.GetGameEntity().Transform.Position, layer);
                for (int dx = -8; dx <= 8 && point == null; dx++)
                    for (int dy = -8; dy <= 8 && point == null; dy++)
                    {
                        Vector2Int tile = center + new Vector2Int(dx, dy);
                        if (!map.TryGetTile(tile, layer, out var ground) || ground.DistanceToNearestObstacle <= 1)
                            continue;
                        Vector3 position = map.GetWorldPosition(tile, layer);
                        Vector3 offset = position - candidate.GetGameEntity().Transform.Position;
                        offset.y = 0;
                        if (offset.magnitude is < 1.3f or > 2.1f || !CanBlockOnlyBehindPlayer(candidate, position))
                            continue;
                        point = candidate;
                        Pal3.Instance.Execute(new Core.Command.SceCommands.ActorSetNavLayerCommand(0, layer));
                        player.GetComponent<Actor.Controllers.ActorMovementController>().CancelMovement();
                        player.Transform.Position = position;
                    }
                if (point != null)
                    break;
            }
            Assert.That(point, Is.Not.Null,
                "Choose real nearby floor using investigation passability, not the target-blocking ordinary movement map.");
            var gameplay = Get<PlayerGamePlayManager>();
            int pointLayer = point.ObjectInfo.LayerIndex;
            Vector3 oldTarget = SavingPointInteractionRules.GetApproachTarget(player.Transform.Position, point.GetGameEntity().Transform.Position);
            Vector2Int blocked = map.GetTilePosition(oldTarget, pointLayer);
            var tiles = map.GetLayer(pointLayer).Tiles;
            int blockedIndex = blocked.x + blocked.y * map.GetLayer(pointLayer).Width;
            var original = tiles[blockedIndex];
            try
            {
                tiles[blockedIndex].DistanceToNearestObstacle = 1;
                Assert.That(navigation.CanGoTile(pointLayer, blocked.x, blocked.y), Is.False);
                Assert.That((bool)Call(gameplay, "CanApproachSavingPointFromTouch", scene, point), Is.True,
                    "An obstacle behind the player is outside the player-to-point visibility line.");
                object[] selection = { null };
                Assert.That((bool)Call(gameplay, "TrySelectNearbyTouchSavingPoint", selection), Is.True);
                Assert.That(selection[0], Is.SameAs(point));
                StartSavingPointFixture(scene, point, player);
                yield return Wait(() => Get<MainMenu>().IsOpen, "the close saving point opens despite the blocked native retreat target");
            }
            finally
            {
                tiles[blockedIndex] = original;
                Call(gameplay, "CancelSavingPointApproach");
                Get<MainMenu>().CloseServiceMenu();
            }
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointTouchAssistanceKeepsNativeThreePhaseSwitchInvestigation()
        {
            yield return BootAndEnter();
            using var coldProcess = new ThreePhaseColdProcessScope();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            ThreePhaseProcess.RestoreCycle(-1);
            GameScene scene = ThreePhaseLoad("3");
            yield return ThreePhaseSettleEntry();
            var source = ThreePhaseSource(scene, 10);
            ThreePhasePositionPlayer(scene, source);
            object[] selection = { null };
            Assert.That((bool)Call(Get<PlayerGamePlayManager>(), "TrySelectNativeSpaceSavingPoint", selection), Is.True);
            Assert.That(selection[0], Is.SameAs(source));
            Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = true });
            Assert.That(source.HasNativeThreePhaseActions, Is.True);
            Assert.That(Get<PlayerGamePlayManager>().IsApproachingSavingPoint, Is.False);
            yield return ThreePhaseFinish(source);
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointTouchDirectLeftHalfTapIgnoresCancellationAndOpensNearbyPoint()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = LoadSavingPointScene();
            var (point, player) = PositionForSavingPoint(scene, 3f, 4f);
#elif PAL3A
            var scene = SceneStorageLoad("m01", "2");
            var point = (SavingPointObject)scene.GetSceneObject(28);
            var player = scene.GetActorGameEntity(0);
            player.Transform.Position = scene.GetTilemap().GetWorldPosition(new Vector2Int(95, 31), 0);
#endif
            player.Transform.Forward = player.Transform.Position - point.GetGameEntity().Transform.Position;
            yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(fadeIn: true, out _);
            using var input = FieldInputScope.Begin();
            var touch = input.AddDevice<Touchscreen>();
            var field = (FieldControlView)Field(Get<TouchControlUIManager>(), "_view");
            yield return null;
            var camera = Camera.main;
            var previous = camera.transform.position;
            var rotation = camera.transform.rotation;
            Vector3 target = point.GetGameEntity().Transform.Position + Vector3.up * .4f;
            Vector2 Aim()
            {
                camera.transform.position = target + new Vector3(6, 7, -9);
                camera.transform.LookAt(target);
                camera.transform.position += camera.transform.right * 2f;
                return camera.WorldToScreenPoint(target);
            }
            // Keep the point on the left when the follow camera moves at the end of the frame.
            var cameraManager = Get<global::Pal3.Game.Camera.CameraManager>();
            bool follow = (bool)Field(cameraManager, "_cameraFollowPlayer");
            int taps = 0;
            void CountTap(Vector2 origin) => taps++;
            field.Joystick.Tapped += CountTap;
            cameraManager.Execute(new Core.Command.SceCommands.CameraFollowPlayerCommand(0));
            try
            {
                for (int id = 300; id <= 302; id++)
                {
                    Vector2 tap = Aim();
                    Assert.That(tap.x, Is.InRange(1f, Screen.width * .5f - 1));
                    InputSystem.QueueStateEvent(touch, new TouchState
                    {
                        touchId = id,
                        position = tap,
                        phase = UnityEngine.InputSystem.TouchPhase.Began,
                    });
                    yield return null;
                    Assert.That(field.Joystick.HasCapture, Is.True);
                    if (id == 300)
                    {
                        InputSystem.QueueStateEvent(touch, new TouchState
                        {
                            touchId = id,
                            position = tap + Vector2.right * 25,
                            phase = UnityEngine.InputSystem.TouchPhase.Moved,
                        });
                        yield return null;
                    }
                    InputSystem.QueueStateEvent(touch, new TouchState
                    {
                        touchId = id,
                        position = tap,
                        phase = id == 301 ? UnityEngine.InputSystem.TouchPhase.Canceled : UnityEngine.InputSystem.TouchPhase.Ended,
                    });
                    yield return null;
                    if (id != 302)
                    {
                        Assert.That(taps, Is.Zero);
                        Assert.That(Get<MainMenu>().IsOpen, Is.False);
                        Assert.That(Get<PlayerGamePlayManager>().IsApproachingSavingPoint, Is.False);
                    }
                }
                Assert.That(taps, Is.EqualTo(1));
                Assert.That(Get<MainMenu>().IsOpen || Get<PlayerGamePlayManager>().IsApproachingSavingPoint, Is.True);
                yield return Wait(() => Get<MainMenu>().IsOpen, "direct left-half save point tap");
            }
            finally
            {
                cameraManager.Execute(new Core.Command.SceCommands.CameraFollowPlayerCommand(follow ? 1 : 0));
                field.Joystick.Tapped -= CountTap;
                camera.transform.SetPositionAndRotation(previous, rotation);
                Call(Get<PlayerGamePlayManager>(), "CancelSavingPointApproach");
                Get<MainMenu>().CloseServiceMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointTouchRightHalfTapOpensNearbyPointWithoutPreciseFacing()
        {
            if (!Application.isBatchMode)
                yield return GameplayFeedbackFocusGameView();
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var (point, player) = PositionForSavingPoint(scene, 5.4f, 6.3f,
                (candidate, position) => !scene.IsPositionInsideJumpableArea(candidate.ObjectInfo.LayerIndex,
                    scene.GetTilemap().GetTilePosition(position, candidate.ObjectInfo.LayerIndex)));
            var gameplay = Get<PlayerGamePlayManager>();
            player.Transform.Forward = player.Transform.Position - point.GetGameEntity().Transform.Position;
            Assert.That(SavingPointInteractionRules.IsNearForSpace(player.Transform.Position,
                point.GetGameEntity().Transform.Position, player.Transform.Forward), Is.False,
                "The fixture must fail the strict native keyboard range/facing gate.");
            object[] selection = { null };
            Assert.That((bool)Call(gameplay, "TrySelectNearbyTouchSavingPoint", selection), Is.True);
            Assert.That(selection[0], Is.SameAs(point));
            yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(fadeIn: true, out _);
            if (!Application.isBatchMode)
                yield return GameplayFeedbackFocusGameView();
            using var input = FieldInputScope.Begin();
            var manager = Get<global::Pal3.Game.Input.InputManager>();
            var mouse = input.AddDevice<Mouse>(makeActive: false);
            var parked = new Vector2(Screen.width * .25f, Screen.height * .6f);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = parked });
            yield return NaturalOpeningInputUpdate();
            manager.RecordActiveDevice(Keyboard.current);
            var field = (FieldControlView)Field(Get<TouchControlUIManager>(), "_view");
            Assert.That(field.TouchVisible, Is.False);
            Assert.That(field.Joystick.enabled, Is.True, "The hidden joystick must stay registered across device switches.");
            var touch = input.AddDevice<Touchscreen>(makeActive: false);
            try
            {
                Vector2 wake = new(Screen.width * .1f, Screen.height * .4f);
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 310,
                    phase = UnityEngine.InputSystem.TouchPhase.Began,
                    position = wake,
                });
                yield return null;
                yield return null;
                Assert.That(manager.GetLastActiveInputDevice(), Is.SameAs(touch));
                Assert.That(field.TouchVisible, Is.True);
                Assert.That(field.Joystick.HasCapture, Is.True, "The first touch must also engage the joystick.");
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 310,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = wake,
                });
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = parked + Vector2.right * 16f });
                yield return NaturalOpeningInputUpdate();
                Assert.That(manager.GetLastActiveInputDevice(), Is.SameAs(mouse), "Real mouse movement must still take over.");
                Assert.That(field.TouchVisible, Is.False);
                Vector2 tap = new(Screen.width * .75f, Screen.height * .4f);
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 311,
                    phase = UnityEngine.InputSystem.TouchPhase.Began,
                    position = tap,
                });
                yield return null;
                Assert.That(field.InteractionArea.HasCapture, Is.True, "The first tap after mouse input must reach the interaction area.");
                Assert.That(manager.GetLastActiveInputDevice(), Is.SameAs(touch));
                Assert.That(field.TouchVisible, Is.True);
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = tap }, hits);
                Debug.Log("Savepoint touch targets: " + string.Join(" > ", hits.Select(hit => hit.gameObject.name)));
                Assert.That(hits.Count, Is.GreaterThan(0));
                Assert.That(hits[0].gameObject.GetComponentInParent<FieldTouchInteractionArea>(), Is.Not.Null,
                    "The real right-half interaction area must receive this tap.");
                InputSystem.QueueStateEvent(touch, new TouchState
                {
                    touchId = 311,
                    phase = UnityEngine.InputSystem.TouchPhase.Ended,
                    position = tap,
                });
                yield return Wait(() => Get<MainMenu>().IsOpen, "nearby saving point opens from actual right-half touch");
                Assert.That(gameplay.IsApproachingSavingPoint, Is.False);
                Assert.That(SavingPointInteractionRules.IsWithinFinalDistance(player.Transform.Position,
                    point.GetGameEntity().Transform.Position), Is.True);
            }
            finally
            {
                Call(gameplay, "CancelSavingPointApproach");
                Get<MainMenu>().CloseServiceMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointTouchSelectionRejectsWrongLayerZeroTimesAndBlockedApproaches()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            bool CanInstallBlockedApproach(SavingPointObject candidate, Vector3 position)
            {
                bool blocked = BlockSavingPointApproachRegion(scene, candidate, position, out var originals, out _);
                var tiles = scene.GetTilemap().GetLayer(candidate.ObjectInfo.LayerIndex).Tiles;
                foreach (var pair in originals)
                    tiles[pair.Key] = pair.Value;
                return blocked;
            }
            var (point, player) = PositionForSavingPoint(scene, 5.4f, 6.3f, CanInstallBlockedApproach);
            var gameplay = Get<PlayerGamePlayManager>();
            var movement = player.GetComponent<ActorMovementController>();
            int layer = movement.GetCurrentLayerIndex();
            var originalInfo = point.ObjectInfo;
            object[] candidateSelection = { null };
            Call(gameplay, "TrySelectNearbyTouchSavingPoint", candidateSelection);
            Assert.That(candidateSelection[0], Is.SameAs(point));
            try
            {
                var exhausted = originalInfo;
                exhausted.Times = 0;
                point.ObjectInfo = exhausted;
                Call(gameplay, "TrySelectNearbyTouchSavingPoint", candidateSelection);
                Assert.That(candidateSelection[0], Is.Not.SameAs(point));

                // Static points can resolve to the actual floor even with incorrect SCN metadata.
                point.ObjectInfo = originalInfo;
                movement.SetNavLayer(layer == 0 ? 1 : 0);
                Call(gameplay, "TrySelectNearbyTouchSavingPoint", candidateSelection);
                Assert.That(candidateSelection[0], Is.Not.SameAs(point));
            }
            finally
            {
                point.ObjectInfo = originalInfo;
                movement.SetNavLayer(layer);
            }
            var tiles = scene.GetTilemap().GetLayer(layer).Tiles;
            Assert.That(BlockSavingPointApproachRegion(scene, point, player.Transform.Position, out var original, out _), Is.True);
            try
            {
                Assert.That((bool)Call(gameplay, "CanApproachSavingPointFromTouch", scene, point), Is.False);
                object[] selection = { null };
                Call(gameplay, "TrySelectNearbyTouchSavingPoint", selection);
                Assert.That(selection[0], Is.Not.SameAs(point));
                Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = true });
                Assert.That(gameplay.IsApproachingSavingPoint, Is.False);
                Assert.That(Get<MainMenu>().IsOpen, Is.False);
            }
            finally
            {
                foreach (var pair in original)
                    tiles[pair.Key] = pair.Value;
            }
        }
    }
}
