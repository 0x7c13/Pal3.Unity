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
        public IEnumerator StarForestShort422FallHoldsTheLastPoseOffCameraWithoutWrappingToStanding()
        {
            yield return BootAndEnter();
            var crafting = Get<CraftingManager>();
            SpecialGameplayState previous = crafting.Capture();
            float previousScale = Time.timeScale;
            Mouse previousMouse = Mouse.current;
            Mouse mouse = InputSystem.AddDevice<Mouse>();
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
            Mouse mouse = InputSystem.AddDevice<Mouse>();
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
