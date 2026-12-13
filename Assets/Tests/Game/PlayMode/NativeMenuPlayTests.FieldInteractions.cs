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
    using Core.Command.SceCommands;
    using Dev;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldJoystickFullDeflectionReachesThePaintedRing()
        {
            if (!Application.isBatchMode)
                yield return GameplayFeedbackFocusGameView();
            yield return BootAndEnter();
            var touchscreen = InputSystem.AddDevice<Touchscreen>();
            try
            {
                Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(touchscreen));
                yield return null;
                var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
                var joystick = view.Joystick;
                var surface = (RectTransform)Field(joystick, "_base");
                var handle = (RectTransform)Field(joystick, "_handle");
                var glow = (RectTransform)Field(joystick, "_glow");
                var trail = (RectTransform)Field(joystick, "_trail");
                var origin = new Vector2(Screen.width * .25f, Screen.height * .5f);
                var pointer = new PointerEventData(EventSystem.current) { pointerId = 5, position = origin };
                joystick.OnPointerDown(pointer);
                Assert.That(surface.gameObject.activeSelf, Is.True);
                float radius = surface.rect.width * 118f / 256f;
                var area = (RectTransform)joystick.transform;
                pointer.position = origin + Vector2.right * (18f * area.lossyScale.x);
                joystick.OnDrag(pointer);
                Assert.That(handle.anchoredPosition.x, Is.EqualTo(radius * .5f).Within(.01f));
                foreach (Vector2 direction in new[] { Vector2.right, Vector2.up, new Vector2(3, 4).normalized })
                {
                    pointer.position = origin + direction * Screen.width;
                    joystick.OnDrag(pointer);
                    Assert.That(Vector2.Distance(handle.anchoredPosition, direction * radius), Is.LessThan(.01f));
                    Assert.That(glow.anchoredPosition, Is.EqualTo(handle.anchoredPosition));
                    Assert.That(trail.sizeDelta.y, Is.EqualTo(radius).Within(.01f));
                }
                if (!Application.isBatchMode && System.Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS") is { } folder)
                {
                    yield return new WaitForEndOfFrame();
                    Texture2D frame = ScreenCapture.CaptureScreenshotAsTexture();
                    try
                    {
                        System.IO.Directory.CreateDirectory(folder);
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "joystick.png"), frame.EncodeToPNG());
                    }
                    finally
                    {
                        Object.Destroy(frame);
                    }
                }
                joystick.OnPointerUp(pointer);
                Assert.That(handle.anchoredPosition, Is.EqualTo(Vector2.zero));
                Assert.That(trail.sizeDelta.y, Is.Zero);
                Assert.That(surface.gameObject.activeSelf, Is.False);
            }
            finally
            {
                InputSystem.RemoveDevice(touchscreen);
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GuchengAltarKeepsBothCompanionsWhenCheckpointHidThem()
        {
            yield return BootAndEnter();
            var team = Get<GameSystems.Team.TeamManager>();
            team.AddActor(Core.Contract.Enums.PlayerActorId.LongKui);
            team.AddActor(Core.Contract.Enums.PlayerActorId.ZiXuan);
            Get<IUserVariableStore<ushort, int>>().Set(32768, 110600);
            SceneStorageLoad("q12", "n06");
            var scripts = Get<ScriptManager>();
            Assert.That(scripts.AddScript(120), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "leaving the town elder's house");
            AssertAltar();

            // Returning via the cave runs TeamOpenOnSceneChange after Q12's entry script.
            SceneStorageLoad("m19", "3");
            Assert.That(scripts.AddScript(2044), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "returning via Lingshan");
            AssertAltar();

            var saves = Get<SaveManager>();
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            snapshot.Actors[2] = new SavedSceneActor { Active = false };
            snapshot.Actors[3] = new SavedSceneActor { Active = false };
            bool restored = false;
            Call(saves, "RestoreWithRecovery", snapshot, (System.Action)(() => { }),
                (System.Action)(() => restored = true), (System.Func<GameSaveSnapshot>)null, false);
            yield return Wait(() => !saves.IsRestoring, "altar checkpoint");
            Assert.That(restored, Is.True);
            AssertAltar();

            void AssertAltar()
            {
                var scene = Get<SceneManager>().GetCurrentScene();
                Assert.That(scene.GetSceneInfo().Is("q12", "q12"), Is.True);
                foreach (var (id, tile) in new[] { (2, new Vector2Int(239, 254)), (3, new Vector2Int(238, 243)) })
                {
                    var entity = scene.GetActorGameEntity(id);
                    Assert.That(entity.GetComponent<ActorController>().IsActive, Is.True, $"actor {id}");
                    Assert.That(entity.GetComponent<ActorMovementController>().GetTilePosition(), Is.EqualTo(tile));
                    Assert.That(((Transform)entity.Transform.NativeObject).GetComponentsInChildren<Renderer>().Any(r => r.enabled), Is.True);
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AnimalSoundInteractionsKeepFacingAndWalkingAnimation()
        {
            yield return BootAndEnter();
            Get<IUserVariableStore<ushort, int>>().Set(32768, 110600);
            foreach (var (city, ids) in new[] { ("q11", new[] { 25, 26 }), ("q03", new[] { 38, 39 }), ("q07", new[] { 29 }) })
            {
                var scene = SceneStorageLoad(city, city);
                yield return null;
                foreach (int id in ids)
                {
                    var animal = scene.GetActorGameEntity(id);
                    var action = animal.GetComponent<ActorActionController>();
                    var rotation = animal.Transform.Rotation;
                    string previous = action.GetCurrentAction();
                    scene.GetActorGameEntity(0).Transform.Position = animal.Transform.Position + Vector3.left * 1.8f;
                    if (id == 26)
                    {
                        var movement = animal.GetComponent<ActorMovementController>();
                        Assert.That(movement.WaitForPointerTalk(animal.Transform.Position + Vector3.left * 6f), Is.True);
                        Assert.That(Quaternion.Angle(animal.Transform.Rotation, rotation), Is.LessThan(.1f));
                        movement.ResumeAfterPointerTalk();
                        Assert.That(action.GetCurrentAction(), Is.EqualTo(previous));
                    }

                    var interaction = (IEnumerator)Call(Get<PlayerGamePlayManager>(), "InteractWithActorAsync", id, animal);
                    try
                    {
                        Assert.That(interaction.MoveNext(), Is.True);
                        Assert.That(Quaternion.Angle(animal.Transform.Rotation, rotation), Is.LessThan(.1f), $"{city} actor {id}");
                        Assert.That(action.GetCurrentAction(), Is.EqualTo(previous));
                        yield return interaction.Current;
                        Assert.That(interaction.MoveNext(), Is.False);
                    }
                    finally
                    {
                        (interaction as System.IDisposable)?.Dispose();
                    }
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DeyangArrivalPreservesLongKuiAtTheWellAndRepairsHiddenSave()
        {
            yield return BootAndEnter();
            var story = Get<IUserVariableStore<ushort, int>>();
            Get<GameSystems.Team.TeamManager>().AddActor(Core.Contract.Enums.PlayerActorId.LongKui);
            story.Set(32768, 40400);
            story.Set(32781, 0);
            SceneStorageLoad("m08", "1b");
            var scripts = Get<ScriptManager>();
            Assert.That(scripts.AddScript(2018), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Jiudingshan arrival in Deyang");
            AssertWell();

            var saves = Get<SaveManager>();
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(snapshot.Actors[2].Script, Is.EqualTo(1253));
            snapshot.Actors[2] = new SavedSceneActor { Active = false, Script = 1253 };
            bool restored = false;
            Call(saves, "RestoreWithRecovery", snapshot, (System.Action)(() => { }),
                (System.Action)(() => restored = true), (System.Func<GameSaveSnapshot>)null, false);
            yield return Wait(() => !saves.IsRestoring, "Deyang checkpoint");
            Assert.That(restored, Is.True);
            AssertWell();

            void AssertWell()
            {
                var scene = Get<SceneManager>().GetCurrentScene();
                Assert.That(scene.GetSceneInfo().Is("q06", "q06"), Is.True);
                Assert.That(scene.GetActorGameEntity(13).GetComponent<ActorController>().IsActive, Is.True);
                var actor = scene.GetActorGameEntity(2);
                Assert.That(actor.GetComponent<ActorController>().IsActive, Is.True);
                Assert.That(actor.GetComponent<ActorMovementController>().GetTilePosition(), Is.EqualTo(new Vector2Int(24, 125)));
                Assert.That(((Transform)actor.Transform.NativeObject).GetComponentsInChildren<Renderer>().Any(r => r.enabled), Is.True);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NvwaTempleCaptionFitsVisibleColumnsWithoutScalingItsTransparentMargin()
        {
            yield return BootAndEnter();
            var captions = Get<GameSystems.Caption.CaptionRenderer>();
            try
            {
                captions.Execute(new UIDisplayCaptionCommand("10D", 15));
                yield return null;
                Canvas.ForceUpdateCanvases();
                var page = (GameObject)Field(captions, "_page");
                var columns = page.GetComponentsInChildren<UnityEngine.UI.RawImage>();
                Assert.That(columns.Length, Is.EqualTo(16));
                var first = columns[0];
                var last = columns[15];
                var bounds = (RectTransform)page.transform;
                // Exercise both limits of FitInParent without resizing the Game view.
                foreach (var size in new[] { bounds.rect.size, new Vector2(1024, 768), new Vector2(3840, 1080) })
                {
                    bounds.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, size.x);
                    bounds.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, size.y);
                    Canvas.ForceUpdateCanvases();
                    float expectedWidth = Mathf.Min(size.x / 16f, size.y * 42f / 256f);
                    Assert.That(first.rectTransform.rect.width, Is.EqualTo(expectedWidth).Within(.01f), $"10D at {size}");
                }

                Assert.That(first.uvRect.xMax, Is.EqualTo(1f).Within(.0001f));
                Assert.That(last.uvRect.xMin, Is.EqualTo(1f - 16f * 42f / 1024f).Within(.0001f));
                Assert.That(first.rectTransform.anchorMax.x, Is.EqualTo(1f));
                Assert.That(last.rectTransform.anchorMin.x, Is.EqualTo(0f).Within(.0001f));
            }
            finally
            {
                captions.Execute(new ResetGameStateCommand());
            }
        }

        private static void FaceFieldObject(GameScene scene, int id, int x, int y, int layer = 0)
        {
            var player = scene.GetActorGameEntity(0);
            var target = scene.GetSceneObject(id).GetGameEntity().Transform.Position;
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, x, y));
            player.Transform.LookAt(new Vector3(target.x, player.Transform.Position.y, target.z));
            player.GetComponent<ActorActionController>().PerformAction("c01");
            Physics.SyncTransforms();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BishanSluiceRequiresTheUpperBank()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m01", "1");
            var sluice = (SwitchObject)scene.GetSceneObject(9);
            var water = scene.GetSceneObject(30);
            foreach (var lower in new[] { new Vector2Int(182, 158), new Vector2Int(183, 159) })
            {
                FaceFieldObject(scene, 9, lower.x, lower.y);
                yield return null;
                Assert.That(scene.GetActorGameEntity(0).Transform.Position.y,
                    Is.LessThan(sluice.GetGameEntity().Transform.Position.y - 4f));
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return null;
                Assert.That(sluice.ObjectInfo.Times, Is.EqualTo(1));
                Assert.That(water.IsActivated, Is.True);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }
            FaceFieldObject(scene, 9, 190, 159);
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Wait(() => !water.IsActivated, "upper-bank sluice runs water release script 500");
            Assert.That(sluice.ObjectInfo.Times, Is.Zero);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TangKitchenExitIncludesTheInnerThresholdOnly()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q05", "n07");
            var exit = scene.GetSceneObject(1);
            Assert.That(exit.ObjectInfo.ScriptId, Is.EqualTo(514));
            var trigger = exit.GetGameEntity().GetComponent<TilemapTriggerController>();
            int entered = 0;
            trigger.OnPlayerActorEntered += (_, _) => entered++;
            // Approach from inside so only the transfer delay can block entry.
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(19, 13, 0, false));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 13, 0, false));
            Assert.That(entered, Is.Zero, "scene transfer grace period");
            yield return new WaitForSecondsRealtime(1.1f);
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(19, 13, 0, false));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 10, 0, false));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 13, 0, true));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 13, 1, false));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 14, 0, false));
            Assert.That(entered, Is.Zero, "spawn, jamb, scripted movement and other floors");
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(19, 13, 0, false));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 13, 0, false));
            Assert.That(entered, Is.EqualTo(1));
            yield return Wait(() => Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().SceneName == "q05",
                "return to Tang Manor via script 514");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ShushanBedDoesNotStealLongKuiDialogue()
        {
            yield return CheckShushanBedInteraction(faceLongKui: true);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ShushanBedRemainsUsableWithLongKuiToTheSide()
        {
            yield return CheckShushanBedInteraction(faceLongKui: false);
        }

        private static IEnumerator CheckShushanBedInteraction(bool faceLongKui)
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q08", "qn08");
            var bed = scene.GetSceneObject(4);
            Assert.That(bed.ObjectInfo.ScriptId, Is.EqualTo(1416));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(2, 8, 11));
            Pal3.Instance.Execute(new ActorActivateCommand(2, 1));
            Pal3.Instance.Execute(new ActorSetScriptCommand(2, 1005));
            FaceFieldObject(scene, 4, 11, 15);
            var player = scene.GetActorGameEntity(0);
            var speaker = scene.GetActorGameEntity(2);
            var direction = speaker.Transform.Position - player.Transform.Position;
            if (!faceLongKui)
                direction = Quaternion.AngleAxis(60f, Vector3.up) * direction;
            player.Transform.LookAt(player.Transform.Position + direction);
            yield return null;
            var running = (List<PalScriptRunner>)Field(Get<ScriptManager>(), "_runningScripts");
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Wait(() => running.Any(r => r.ScriptId is 1005 or 1416), "interaction near Shushan bed");
            Assert.That(running.Any(r => r.ScriptId == 1005), Is.EqualTo(faceLongKui));
            Assert.That(running.Any(r => r.ScriptId == 1416), Is.EqualTo(!faceLongKui));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PickupUsesTheActualFloorWhenTheSceneLayerIsWrong()
        {
            yield return BootAndEnter();
            var failures = new List<string>();
            foreach (var sample in new[]
            {
                // The line to (125, 54) passes exactly between a wall and open floor.
                (city: "m08", room: "1a", id: 37, layer: 1, x: 124, y: 52),
                (city: "m15", room: "c1", id: 8, layer: 1, x: 12, y: 105),
                (city: "m22", room: "4", id: 15, layer: 1, x: 228, y: 113),
                (city: "q08", room: "q08", id: 19, layer: 1, x: 156, y: 105),
                (city: "q08", room: "q08", id: 20, layer: 1, x: 326, y: 282),
                (city: "q08", room: "qn09", id: 1, layer: 0, x: 3, y: 16),
                (city: "q09", room: "fn05", id: 1, layer: 0, x: 5, y: 17),
            })
            {
                var scene = SceneStorageLoad(sample.city, sample.room);
                var item = (CollectableObject)scene.GetSceneObject(sample.id);
                var player = scene.GetActorGameEntity(0);
                string label = $"{sample.city}/{sample.room} #{sample.id}";
                Assert.That(item.ObjectInfo.LayerIndex, Is.Not.EqualTo(sample.layer), label);
                FaceFieldObject(scene, sample.id, sample.x, sample.y, sample.layer);
                yield return null;
                Assert.That(player.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.EqualTo(sample.layer), label);
                var center = player.GetComponent<ActorActionController>().GetRendererBounds().center;
                Assert.That(item.IsDirectlyInteractable(Vector3.Distance(center, item.GetRendererBounds().ClosestPoint(center))),
                    Is.True, label);
                int id = item.ObjectInfo.Parameters[0];
                var inventory = Get<GameSystems.Inventory.InventoryManager>();
                int before = inventory.GetQuantity(id);
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return null;
                if (item.IsActivated || inventory.GetQuantity(id) != before + 1)
                    failures.Add(label);
            }
            Assert.That(failures, Is.Empty, "A nearby item on the player's floor must reach the inventory.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PickupBesideStairsCannotBeTakenFromTheFloorAbove()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q16", "n06");
            var item = (CollectableObject)scene.GetSceneObject(3);
            Assert.That(item.ObjectInfo.LayerIndex, Is.Zero);
            FaceFieldObject(scene, 3, 2, 17, 1);
            yield return null;
            var player = scene.GetActorGameEntity(0);
            Assert.That(player.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.EqualTo(1));
            var center = player.GetComponent<ActorActionController>().GetRendererBounds().center;
            Assert.That(item.IsDirectlyInteractable(Vector3.Distance(center, item.GetRendererBounds().ClosestPoint(center))),
                Is.True, "Distance alone would let the player reach through the floor.");
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return null;
            Assert.That(item.IsActivated, Is.True);

            FaceFieldObject(scene, 3, 36, 17);
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return null;
            Assert.That(item.IsActivated, Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TowerSixPickupsStayOnTheirOwnAisle()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m17", "5");
            foreach (var sample in new[]
            {
                (id: 14, across: new Vector2Int(43, 199), near: new Vector2Int(36, 194)),
                (id: 9, across: new Vector2Int(190, 33), near: new Vector2Int(196, 40)),
            })
            {
                var item = (CollectableObject)scene.GetSceneObject(sample.id);
                FaceFieldObject(scene, sample.id, sample.across.x, sample.across.y);
                yield return null;
                var center = scene.GetActorGameEntity(0).GetComponent<ActorActionController>().GetRendererBounds().center;
                Assert.That(item.IsDirectlyInteractable(Vector3.Distance(center, item.GetRendererBounds().ClosestPoint(center))),
                    Is.True, "The old bounds-only rule must accept the opposite aisle.");
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return null;
                Assert.That(item.IsActivated, Is.True);
                FaceFieldObject(scene, sample.id, sample.near.x, sample.near.y);
                yield return null;
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return Wait(() => !item.IsActivated, "same aisle pickup " + sample.id);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator JiudingSavingPointOpensAlongTheWalkableEdge()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m08", "1b");
            var manager = Get<PlayerGamePlayManager>();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            // The line to (70, 30) falls between floor (69, 29) and wall (70, 29).
            foreach (bool touch in new[] { false, true })
            {
                FaceFieldObject(scene, 24, 69, 28);
                yield return null;
                Assert.That(scene.GetActorGameEntity(0).GetComponent<ActorMovementController>().GetTilePosition(),
                    Is.EqualTo(new Vector2Int(69, 28)));
                Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = touch });
                yield return null;
                yield return Wait(() => !manager.IsApproachingSavingPoint, "Jiuding saving point approach");
                Assert.That(menu.IsOpen, Is.True, touch ? "touch" : "ordinary interaction");
                Assert.That(saves.NativeSystemSaveEnabled, Is.True);
                menu.CloseServiceMenu();
                Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DistantSavingPointCannotStartAnApproachThroughACorner()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m10", "2");
            FaceFieldObject(scene, 23, 70, 37, 1);
            yield return null;
            var player = scene.GetActorGameEntity(0);
            var point = (SavingPointObject)scene.GetSceneObject(23);
            var movement = player.GetComponent<ActorMovementController>();
            var target = point.GetGameEntity().Transform.Position;
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(70, 37)));
            Assert.That(SavingPointInteractionRules.CanSelect(player.Transform.Position, target,
                movement.GetCurrentLayerIndex(), point.ObjectInfo.LayerIndex, point.ObjectInfo.Times), Is.True);
            Assert.That(SavingPointInteractionRules.IsWithinFinalDistance(player.Transform.Position, target), Is.False);

            // From this side only the reverse trace clears the corner at (62, 41).
            StartSavingPointFixture(scene, point, player);
            Assert.That(Get<PlayerGamePlayManager>().IsApproachingSavingPoint, Is.False);
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TowerSixSavingPointRequiresAnOpenAisle()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m17", "5");
            FaceFieldObject(scene, 27, 23, 227);
            yield return null;
            var manager = Get<PlayerGamePlayManager>();
            var point = (SavingPointObject)scene.GetSceneObject(27);
            StartSavingPointFixture(scene, point, scene.GetActorGameEntity(0));
            Assert.That(manager.IsApproachingSavingPoint, Is.False);
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            FaceFieldObject(scene, 27, 29, 221);
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Wait(() => Get<MainMenu>().IsOpen, "same aisle saving point");
            Get<MainMenu>().CloseServiceMenu();
        }
#endif
    }
}
