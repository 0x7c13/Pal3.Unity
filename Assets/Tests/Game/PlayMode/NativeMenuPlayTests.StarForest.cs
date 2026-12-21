// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using NUnit.Framework;
    using UnityEngine.TestTools;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using GameSystems.Dialogue;
    using State;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using System;
    using System.IO;
    using System.Buffers.Binary;
    using Data;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using Rendering.Renderer;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator StarForestCameraAndFoliageStayLocalAcrossReloads()
        {
            yield return BootAndEnter();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            var scene = SceneStorageLoad("m26", "1");
            var player = scene.GetActorGameEntity(0);
            Assert.That(camera.GetCheckpointDistance(), Is.EqualTo(57.2f).Within(.001f));
            var rotation = camera.GetCameraTransform().EulerAngles;
            camera.RestoreCheckpointView(player.Transform.Position, rotation, 0, 46f, null);
            Assert.That(camera.GetCheckpointDistance(), Is.EqualTo(57.2f).Within(.001f));
            camera.RestoreCheckpointView(player.Transform.Position, rotation, 0, 51f, null);
            Assert.That(camera.GetCheckpointDistance(), Is.EqualTo(51f).Within(.001f));

            scene = SceneStorageLoad("m26", "1");
            var view = scene.GetComponentInChildren<Scene.StarForestView>();
            Assert.That(view, Is.Not.Null);
            var filters = view.GetComponentsInChildren<MeshFilter>();
            Mesh Card(string name) => filters.Single(f => f.name == name).sharedMesh;
            Assert.That(Card("Plane316").GetIndexCount(0), Is.EqualTo(6), "Keep original POL meshes intact.");
            Assert.That(Card("Star Forest ink").GetIndexCount(0), Is.GreaterThan(0));
            Assert.That(Card("Plane317").GetIndexCount(0), Is.EqualTo(6), "Keep the original high-tree mesh intact.");

            var willow = filters.Single(f => f.name == "Plane1266").GetComponent<MeshRenderer>();
            var star = scene.GetAllActors().Values.Single(actor => actor.Name == "415");
            var runner = scene.GetActorGameEntity(star.Id).GetComponent<StarForestController>();
            var focus = scene.GetTilemap().GetWorldPosition(new Vector2Int(44, 112), 0);
            scene.GetActorGameEntity(0).Transform.Position = focus;
            runner.Transform.Position = scene.GetTilemap().GetWorldPosition(new Vector2Int(50, 109), 0);
            var cam = (Camera)Field(camera, "_camera");
            var props = new MaterialPropertyBlock();
            float Opacity(MeshRenderer renderer, float yaw)
            {
                var orbit = Quaternion.Euler(30.37f, yaw, 0);
                cam.transform.SetPositionAndRotation(focus + orbit * Vector3.back * 57.2f, orbit);
                Call(view, "BeforeCamera", default(UnityEngine.Rendering.ScriptableRenderContext), cam);
                renderer.GetPropertyBlock(props);
                return props.isEmpty ? 1f : props.GetColor("_TintColor").a;
            }

            var tint = new Color(.8f, .9f, 1f, .75f);
            props.SetColor("_TintColor", tint);
            props.SetFloat("_LightmapScale", 1.25f);
            willow.SetPropertyBlock(props);
            Assert.That(Opacity(willow, 135f), Is.EqualTo(tint.a * .15f).Within(.001f));
            Assert.That(props.GetColor("_TintColor").r, Is.EqualTo(tint.r).Within(.001f));
            Assert.That(props.GetFloat("_LightmapScale"), Is.EqualTo(1.25f));
            Assert.That(Opacity(willow, 0f), Is.EqualTo(tint.a).Within(.001f));
            Assert.That(props.GetFloat("_LightmapScale"), Is.EqualTo(1.25f));
            Assert.That(props.HasFloat("_Threshold"), Is.False);
            willow.SetPropertyBlock(null);

            var bank = filters.Single(f => f.name == "Plane1291").GetComponent<MeshRenderer>();
            Assert.That(Opacity(bank, 225f), Is.EqualTo(1f));
            typeof(StarForestController).GetField("_phase", Members).SetValue(runner, 3);
            Assert.That(Opacity(bank, 225f), Is.LessThan(.3f));
            Pal3.Instance.Execute(new ActorActivateCommand(star.Id, 0));
            Assert.That(Opacity(bank, 225f), Is.EqualTo(1f));

            var grassSea = SceneStorageLoad("m18", "1");
            Assert.That(grassSea.GetComponentInChildren<Scene.StarForestView>(), Is.Null);
            Assert.That(camera.GetCheckpointDistance(), Is.EqualTo(46f).Within(.001f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StarForestActiveDialogueSceneLeaveClearsOnlyItsUiAndReleasesCutscene()
        {
            yield return BootAndEnter();
            SceneStorageLoad("m26", "1");
            var dialogue = Get<DialogueManager>();
            Assert.That(dialogue.TryQueueStarForestDialogue("星森：\\n场景退出测试"), Is.True);
            yield return Wait(() => ((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha > .9f,
                "Actual star dialogue must be visible before testing cancellation.");
            Assert.That(((TMPro.TextMeshProUGUI)Field(dialogue, "_dialogueTextDefault")).text, Does.Not.Contain("\\n"));
            var returned = Get<Scene.SceneManager>().LoadScene("m26", "1");
            foreach (var actor in returned.GetAllActors().Values.Where(actor =>
                int.TryParse(actor.Name, out int name) && name is >= 415 and <= 424))
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
            Assert.That(Field(dialogue, "_starForestDialogue"), Is.Null);
            Assert.That(((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha, Is.Zero);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay),
                "A direct scene load without a script continuation must not retain the star Cutscene.");
            yield return null;
            Assert.That(((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha, Is.Zero);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StarForestOtherActorsContinueTheirTimersWhileReading()
        {
            yield return BootAndEnter();
            var crafting = Get<CraftingManager>();
            var previous = crafting.Capture();
            try
            {
                crafting.Restore(new SpecialGameplayState());
                var scene = SceneStorageLoad("m26", "1");
                var runner = scene.GetAllActors().Values.Single(actor => actor.Name == "415");
                var sleeper = scene.GetAllActors().Values.Single(actor => actor.Name == "416");
                var escaping = scene.GetActorGameEntity(runner.Id).GetComponent<StarForestController>();
                var waiting = scene.GetActorGameEntity(sleeper.Id).GetComponent<StarForestController>();
                scene.GetActorGameEntity(0).Transform.Position = waiting.Transform.Position + Vector3.right * 25;
                typeof(StarForestController).GetField("_phase", Members).SetValue(escaping, 3);
                typeof(StarForestController).GetField("_elapsed", Members).SetValue(escaping, 29.9f);
                typeof(StarForestController).GetField("_phase", Members).SetValue(waiting, 2);
                typeof(StarForestController).GetField("_delay", Members).SetValue(waiting, .1f);
                var dialogue = Get<DialogueManager>();
                Assert.That(dialogue.TryQueueStarForestDialogue("星森"), Is.True);
                yield return Wait(() => !runner.IsActive && (int)Field(waiting, "_phase") == 3,
                    "Reading another star's message must not freeze a timeout or a wakeup.");
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                Assert.That(dialogue.HasStarForestDialogue, Is.True);
                Assert.That(crafting.Capture().StarForest.Captures[0], Is.Zero);
            }
            finally
            {
                Get<DialogueManager>().Execute(new ResetGameStateCommand());
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                crafting.Restore(previous);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StarForestContactDuringDialogueSurvivesTimeoutAndSettlesOnlyOnce()
        {
            yield return BootAndEnter();
            var crafting = Get<CraftingManager>();
            var inventory = Get<InventoryManager>();
            var dialogue = Get<DialogueManager>();
            var previous = crafting.Capture();
            var items = inventory.GetItemsInBagOrder().ToDictionary(pair => pair.Key, pair => pair.Value);
            int money = inventory.GetTotalMoney();
            Mouse previousMouse = Mouse.current;
            Mouse mouse = CreateTestDevice<Mouse>();
            try
            {
                var state = new SpecialGameplayState();
                state.StarForest.Captures[4] = StarForestState.Threshold(4);
                crafting.Restore(state);
                foreach (string outcome in new[] { "leave", "full", "reward" })
                {
                    var scene = SceneStorageLoad("m26", "1");
                    var star = scene.GetAllActors().Values.Single(actor => actor.Name == "419");
                    foreach (var other in scene.GetAllActors().Values.Where(actor =>
                        int.TryParse(actor.Name, out int name) && name is >= 415 and <= 424 && name != 419))
                        Pal3.Instance.Execute(new ActorActivateCommand(other.Id, 0));
                    var runner = scene.GetActorGameEntity(star.Id).GetComponent<StarForestController>();
                    var player = scene.GetActorGameEntity(0);
                    typeof(StarForestController).GetField("_phase", Members).SetValue(runner, 3);
                    typeof(StarForestController).GetField("_elapsed", Members).SetValue(runner, 29.9f);
                    int quantity = outcome == "full" ? int.MaxValue : 0;
                    inventory.RestoreInventory(money, new System.Collections.Generic.Dictionary<int, int> { [6701] = quantity });
                    Assert.That(dialogue.TryQueueStarForestDialogue("星森"), Is.True);
                    player.Transform.Position = runner.Transform.Position;
                    Call(runner, "OnUpdateGameEntity", .01f);
                    player.Transform.Position += Vector3.right * 8f;
                    Call(runner, "OnUpdateGameEntity", .2f);
                    Assert.That(star.IsActive, Is.True, "Contact during another dialogue must survive the timeout.");
                    Assert.That(inventory.GetQuantity(6701), Is.EqualTo(quantity));
                    Assert.That(crafting.Capture().StarForest.Completed[4], Is.False);
                    if (outcome == "leave")
                    {
                        SceneStorageLoad("m26", "1");
                        yield return null;
                        Assert.That(inventory.GetQuantity(6701), Is.Zero);
                        Assert.That(crafting.Capture().StarForest.Completed[4], Is.False);
                        continue;
                    }

                    yield return StarForestDismissDialogue(mouse);
                    yield return Wait(() => !star.IsActive, "Deferred catch must settle or resume the escape timer.");
                    Assert.That(crafting.Capture().StarForest.Completed[4], Is.EqualTo(outcome == "reward"));
                    Assert.That(inventory.GetQuantity(6701), Is.EqualTo(outcome == "reward" ? 1 : quantity));
                    yield return StarForestDismissDialogue(mouse);
                    if (outcome == "reward")
                    {
                        yield return null;
                        Assert.That(inventory.GetQuantity(6701), Is.EqualTo(1));
                    }
                }
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                inventory.RestoreInventory(money, items);
                crafting.Restore(previous);
                InputSystem.RemoveDevice(mouse);
                previousMouse?.MakeCurrent();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StarForestShort422FallHoldsTheLastPoseOffCameraWithoutWrappingToStanding()
        {
            yield return BootAndEnter();
            var crafting = Get<CraftingManager>();
            SpecialGameplayState previous = crafting.Capture();
            float previousScale = Time.timeScale;
            Mouse previousMouse = Mouse.current;
            Mouse mouse = CreateTestDevice<Mouse>();
            Camera[] cameras = Camera.allCameras;
            int[] masks = cameras.Select(camera => camera.cullingMask).ToArray();
            try
            {
                crafting.Restore(new SpecialGameplayState());
                var scene = SceneStorageLoad("m26", "1");
                var star = scene.GetAllActors().Values.Single(actor => actor.Name == "422");
                foreach (var other in scene.GetAllActors().Values.Where(actor =>
                    int.TryParse(actor.Name, out int name) && name is >= 415 and <= 424 && name != 422))
                    Pal3.Instance.Execute(new ActorActivateCommand(other.Id, 0));
                var entity = scene.GetActorGameEntity(star.Id);
                var controller = entity.GetComponent<StarForestController>();
                scene.GetActorGameEntity(0).Transform.Position = entity.Transform.Position + Vector3.right * 2f;
                Time.timeScale = 5f;
                yield return Wait(() => (int)Field(controller, "_phase") == 1, "Real422 must enter its short B.MV3 fall.");
                foreach (var camera in cameras)
                    camera.cullingMask = 0;
                yield return null;
                yield return StarForestDismissDialogue(mouse);
                yield return Wait(() => (int)Field(controller, "_phase") == 2, "Short422 must finish falling while culled.");
                var model = entity.GetComponent<Mv3ModelRenderer>();
                Assert.That(model.AnimationDurationTicks, Is.LessThan(11197));
                var filters = controller.GetComponentsInChildren<MeshFilter>(true).Where(filter => filter.sharedMesh != null).ToArray();
                Vector3[] held = filters.SelectMany(filter => filter.sharedMesh.vertices).ToArray();
                Assert.That(held.Length, Is.GreaterThan(0));
                model.SampleAnimation(0);
                Vector3[] standing = filters.SelectMany(filter => filter.sharedMesh.vertices).ToArray();
                Assert.That(held.Zip(standing, Vector3.Distance).Any(distance => distance > .01f), Is.True,
                    "The held pose must differ from frame0 standing, not wrap at the short clip end.");
                model.SampleAnimation((model.AnimationDurationTicks - 1) / 4800f);
                Vector3[] expected = filters.SelectMany(filter => filter.sharedMesh.vertices).ToArray();
                Assert.That(held.Zip(expected, Vector3.Distance).All(distance => distance < .001f), Is.True);
            }
            finally
            {
                for (int i = 0; i < cameras.Length; i++)
                    if (cameras[i] != null)
                        cameras[i].cullingMask = masks[i];
                Get<DialogueManager>().Execute(new ResetGameStateCommand());
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                crafting.Restore(previous);
                Time.timeScale = previousScale;
                InputSystem.RemoveDevice(mouse);
                previousMouse?.MakeCurrent();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StarForestFullOriginalArchiveImportPreservesCapturedProgressAcrossMiscReconstruction()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            string path = Path.GetFullPath(Path.Combine(resources.DataRoot, "..", "..", "PAL3 Installation", "save", "pal02.arc"));
            if (!File.Exists(path))
                Assert.Ignore("Requires original PAL3 pal02.arc as a structural fixture.");
            byte[] original = File.ReadAllBytes(path);
            byte[] fixture = (byte[])original.Clone();
            int players = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(0x9C));
            int globals = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(0xA0));
            // PlayerMgr::OnSave: fixed records, counted 12-byte inventory entries,
            // money, counted DWORD monster catalogue, pet pose, active[10], exp[10].
            int cursor = checked(players + 0x1BA5);
            int itemCount = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(cursor));
            Assert.That(itemCount, Is.InRange(0, 10000));
            cursor = checked(cursor + 4 + itemCount * 12 + 4);
            int monsterCount = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(cursor));
            Assert.That(monsterCount, Is.InRange(0, 10000));
            cursor = checked(cursor + 4 + monsterCount * 4 + 0x1C);
            Assert.That(globals - cursor, Is.GreaterThanOrEqualTo(20));
            fixture[cursor + 4] = 0;
            fixture[cursor + 10 + 4] = 10;
            fixture[cursor + 1] = 1;
            fixture[cursor + 10 + 1] = 17;
            GameSaveSnapshot baseline = OriginalSaveImporter.Read(original, resources, Get<PlayerProgressManager>());
            GameSaveSnapshot imported = OriginalSaveImporter.Read(fixture, resources, Get<PlayerProgressManager>());
            Assert.That(imported.Special.StarForest.Completed[4], Is.True,
                "Final reward retirement must survive ReadPlayers and subsequent ReadMisc reconstruction.");
            Assert.That(imported.Special.StarForest.Captures[4], Is.EqualTo(10));
            Assert.That(imported.Special.StarForest.Completed[1], Is.False);
            Assert.That(imported.Special.StarForest.Captures[1], Is.EqualTo(17));
            for (int star = 0; star < 10; star++)
            {
                if (star is 1 or 4)
                    continue;
                Assert.That(imported.Special.StarForest.Completed[star], Is.EqualTo(baseline.Special.StarForest.Completed[star]));
                Assert.That(imported.Special.StarForest.Captures[star], Is.EqualTo(baseline.Special.StarForest.Captures[star]));
            }
            baseline.Special.StarForest = imported.Special.StarForest.Copy();
            baseline.OriginalArchiveSha256 = imported.OriginalArchiveSha256;
            Assert.That(JsonConvert.SerializeObject(imported), Is.EqualTo(JsonConvert.SerializeObject(baseline)),
                "Only the selected star fields and expected source hash may differ; misc, scene, inventory and progress stay unchanged.");
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(original), "Original retail archive must remain untouched.");
        }

        private static IEnumerator StarForestDismissDialogue(Mouse mouse)
        {
            float deadline = Time.realtimeSinceStartup + 15f;
            while (Get<GameStateManager>().GetCurrentState() == GameState.Cutscene && Time.realtimeSinceStartup < deadline)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(-100, -100) }.WithButton(MouseButton.Left));
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(-100, -100) });
                yield return null;
            }
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StarForestActualActorWandersFallsWaitsEscapesAndRewardsRealPlayerContact()
        {
            yield return BootAndEnter();
            var crafting = Get<CraftingManager>();
            SpecialGameplayState previous = crafting.Capture();
            float previousScale = Time.timeScale;
            Mouse previousMouse = Mouse.current;
            Mouse mouse = CreateTestDevice<Mouse>();
            var inventory = Get<InventoryManager>();
            int previousMoney = inventory.GetTotalMoney();
            try
            {
                crafting.Restore(new SpecialGameplayState());
                var scene = SceneStorageLoad("m26", "1");
                var star = scene.GetAllActors().Values.Single(actor => actor.Name == "415");
                foreach (var other in scene.GetAllActors().Values.Where(actor =>
                    int.TryParse(actor.Name, out int name) && name is >= 416 and <= 424))
                    Pal3.Instance.Execute(new ActorActivateCommand(other.Id, 0));
                var entity = scene.GetActorGameEntity(star.Id);
                var controller = entity.GetComponent<StarForestController>();
                var player = scene.GetActorGameEntity(0);
                Vector3 origin = entity.Transform.Position;
                player.Transform.Position = origin + Vector3.right * 20f;
                Time.timeScale = 5f;
                yield return Wait(() => Vector3.Distance(origin, entity.Transform.Position) > .05f, "Real star actor must wander on actual M26 navigation.");

                player.Transform.Position = entity.Transform.Position + Vector3.right * 2f;
                yield return Wait(() => (int)Field(controller, "_phase") == 1, "Approach starts the real fall action and original dialogue.");
                Assert.That(entity.GetComponent<ActorActionController>().GetCurrentAction(), Is.EqualTo("b"));
                yield return StarForestDismissDialogue(mouse);
                yield return Wait(() => (int)Field(controller, "_phase") == 2, "Fall animation must complete and hold its pose.");
                yield return new WaitForSeconds(2f);
                Assert.That((int)Field(controller, "_phase"), Is.EqualTo(2), "Nearby player keeps star playing dead.");
                Assert.That(crafting.Capture().StarForest.Captures[0], Is.Zero);

                player.Transform.Position = entity.Transform.Position + Vector3.right * 10f;
                yield return Wait(() => (int)Field(controller, "_phase") == 3, "Leaving for native 10-19.9 seconds starts escape.");
                Assert.That(((Vector3)Field(controller, "_escapeVelocity")).magnitude, Is.InRange(0f, 14f));
                Assert.That(entity.GetComponent<ActorActionController>().GetCurrentAction(), Is.EqualTo(star.GetMovementAction(Core.Contract.Enums.MovementMode.Run)));
                player.Transform.Position = entity.Transform.Position + Vector3.right * .8f;
                Physics.SyncTransforms();
                yield return Wait(() => !star.IsActive, "Real approach/contact must capture a fleeing star, without directly invoking reward APIs.");
                Assert.That(crafting.Capture().StarForest.Captures[0], Is.EqualTo(1));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(previousMoney + 1));
                Assert.That(crafting.Capture().StarForest.Completed[0], Is.False);
                yield return StarForestDismissDialogue(mouse);
            }
            finally
            {
                Get<DialogueManager>().Execute(new ResetGameStateCommand());
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                int gained = inventory.GetTotalMoney() - previousMoney;
                if (gained > 0)
                    inventory.TrySpendMoney(gained);
                crafting.Restore(previous);
                Time.timeScale = previousScale;
                InputSystem.RemoveDevice(mouse);
                previousMouse?.MakeCurrent();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StarForestActualSceneAttachesAllTenControllersAndPersistsUniqueRewardCompletion()
        {
            yield return BootAndEnter();
            var crafting = Get<CraftingManager>();
            var inventory = Get<InventoryManager>();
            SpecialGameplayState previous = crafting.Capture();
            int previousQuantity = inventory.GetQuantity(6701);
            try
            {
                var state = new SpecialGameplayState();
                state.StarForest.Captures[4] = 10;
                crafting.Restore(state);
                var scene = SceneStorageLoad("m26", "1");
                var stars = scene.GetAllActors().Values.Where(actor =>
                    int.TryParse(actor.Name, out int name) && name is >= 415 and <= 424).ToArray();
                Assert.That(stars.Length, Is.EqualTo(10));
                foreach (var star in stars)
                    Assert.That(scene.GetActorGameEntity(star.Id).GetComponent<StarForestController>(), Is.Not.Null);
                Assert.That(crafting.CatchStar(4, 0), Is.True);
                Assert.That(inventory.GetQuantity(6701), Is.EqualTo(previousQuantity + 1));
                Assert.That(crafting.CatchStar(4, 0), Is.False);
                var restored = crafting.Capture();
                crafting.Restore(restored);
                var returned = SceneStorageLoad("m26", "1");
                var completed = returned.GetAllActors().Values.Single(actor => actor.Name == "419");
                Assert.That(completed.IsActive, Is.False, "A claimed unique reward must not respawn after re-entering.");
                Assert.That(crafting.CatchStar(4, 0), Is.False);
                Assert.That(inventory.GetQuantity(6701), Is.EqualTo(previousQuantity + 1));
            }
            finally
            {
                int added = inventory.GetQuantity(6701) - previousQuantity;
                if (added > 0)
                    inventory.TryTake(6701, added);
                crafting.Restore(previous);
            }
        }
    }
}
#endif
