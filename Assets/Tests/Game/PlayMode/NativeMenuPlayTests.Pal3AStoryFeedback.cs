// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Dev;
    using GameSystems.Dialogue;
    using GameSystems.Favor;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using Rendering.Renderer;
    using Script;
    using Script.Patcher;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SituZhongStandsForTheSummonsButKeepsHisPoseBeforeTheSwordLesson()
        {
            yield return BootAndEnter();
            var scripts = Get<ScriptManager>();
            foreach (int progress in new[] { 20200, 20201 })
            {
                Get<IUserVariableStore<ushort, int>>().Set(32768, progress);
                var scene = SceneStorageLoad("q02", "xn01");
                var situ = scene.GetActorGameEntity(11);
                var controller = situ.GetComponent<ActorController>();
                var action = situ.GetComponent<ActorActionController>();
                Assert.That(controller.IsActive, Is.False);
                Assert.That(scripts.AddScript(6001), Is.True);
                yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Situ Zhong's room entry script finishes");

                Assert.That(controller.IsActive, Is.True);
                if (progress == 20200)
                {
                    Assert.That(action.GetCurrentAction(), Is.EqualTo("j04").IgnoreCase);
                    Assert.That(controller.GetCurrentBehaviour(), Is.EqualTo(ActorBehaviourType.Hold));
                    continue;
                }

                Assert.That(situ.GetComponent<ActorMovementController>().GetTilePosition(), Is.EqualTo(new Vector2Int(14, 9)));
                Assert.That(action.GetCurrentAction(), Is.EqualTo(controller.GetActor().GetIdleAction()).IgnoreCase);
                Assert.That(controller.GetCurrentBehaviour(), Is.EqualTo(ActorBehaviourType.None));
                Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));

                // Q02/2001 plays this gesture when he answers Nangong Huang.
                var gesture = new Script.Waiter.WaitUntilCanceled();
                action.PerformAction("j06", overwrite: true, loopCount: 1, waiter: gesture);
                yield return Wait(() => !gesture.ShouldWait(), "Situ Zhong finishes his reply");
                Assert.That(action.IsCurrentActionIdleAction(), Is.True, action.GetCurrentAction());
                Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShaoyangTigerReturnsToLoopingIdleBetweenLines()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m04", "1");
            Pal3.Instance.Execute(new ActorActivateCommand(46, 1));
            Pal3.Instance.Execute(new CameraSetTransformCommand(-108.45f, -17.17f, 664, 612.49f, 195.98f, 867.68f));
            Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
            var tiger = scene.GetActorGameEntity(46);
            var action = tiger.GetComponent<ActorActionController>();
            Assert.That(action.GetCurrentAction(), Is.EqualTo("z0"));

            // M04/2001 plays z1 twice for the introduction and once per later gesture.
            foreach (int loops in new[] { 2, 1 })
            {
                Pal3.Instance.Execute(new ActorPerformActionCommand(46, "z1", loops));
                Assert.That(action.GetCurrentAction(), Is.EqualTo("z1"));
                yield return Wait(() => action.GetCurrentAction() == "z0", "tiger returns to idle");
                Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));

                // Unity destroys the previous action's meshes at the end of the frame.
                yield return null;
                var body = tiger.GetComponentsInChildren<MeshFilter>()
                    .OrderByDescending(mesh => mesh.sharedMesh.vertexCount).First();
                var pose = body.sharedMesh.vertices;
                yield return Native17WaitForRendered(() => !body.sharedMesh.vertices.SequenceEqual(pose),
                    "tiger keeps moving between lines");
            }

            // A finite replay of the idle itself must also resume its infinite loop.
            var replay = new Script.Waiter.WaitUntilCanceled();
            action.PerformAction("z0", overwrite: true, loopCount: 1, waiter: replay);
            yield return Wait(() => !replay.ShouldWait(), "finite idle finishes");
            Assert.That(action.GetCurrentAction(), Is.EqualTo("z0"));
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));

            Pal3.Instance.Execute(new ActorAutoStandCommand(46, 0));
            // Another script can stop a hold before the animation reaches its hold point.
            var interrupted = new Script.Waiter.WaitUntilCanceled();
            action.PerformAction("z0", overwrite: true, loopCount: -2, waiter: interrupted);
            Pal3.Instance.Execute(new ActorStopActionCommand(46));
            Assert.That(interrupted.ShouldWait(), Is.False);
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1), "Explicit stop returns to looping idle.");

            var finite = new Script.Waiter.WaitUntilCanceled();
            action.PerformAction("z0", overwrite: true, loopCount: 2, waiter: finite);
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(46));
            Assert.That(finite.ShouldWait(), Is.False, "Stand must finish even a same-name action immediately.");
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));

            var held = new Script.Waiter.WaitUntilCanceled();
            action.PerformAction("z1", overwrite: true, loopCount: 1, waiter: held);
            yield return Wait(() => !held.ShouldWait(), "scripted gesture finishes without auto stand");
            Assert.That(action.GetCurrentAction(), Is.EqualTo("z1"));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LishushanLoopingMonsterIdleResumesAfterScriptedGesture()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("q04", "nn03");
            Pal3.Instance.Execute(new ActorActivateCommand(15, 1));
            var action = scene.GetActorGameEntity(15).GetComponent<ActorActionController>();
            Assert.That(action.GetCurrentAction(), Is.EqualTo("z0"));
            Pal3.Instance.Execute(new ActorPerformActionCommand(15, "z1", 2));
            Assert.That(action.GetCurrentAction(), Is.EqualTo("z1"));
            yield return Wait(() => action.GetCurrentAction() == "z0", "looping idle resumes after two gestures");
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SleepingNangongEmojiUsesTheHeadTagAndFacesTheSteepCamera()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("q04", "wnn09y");
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 29, 13));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, 4));
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorRotateFacingCommand(0, 327));
            var player = scene.GetActorGameEntity(0);
            player.GetComponent<ActorActionController>().PerformAction("j04", overwrite: true);
            Pal3.Instance.Execute(new CameraSetTransformCommand(15.51f, -59.38f, 688, -118.86f, 587.43f, 198.79f));
            Pal3.Instance.Execute(new ActorShowEmoji2Command(0, 8));
            yield return null;
            yield return null;
            var overlay = Get<global::Pal3.Game.Camera.CameraManager>().SceneOverlay;
            var icon = overlay.Find("Emoji_Bother").GetComponent<UnityEngine.UI.Image>();
            var actor = player.GetComponent<ActorActionController>();
            AssertHead(new Vector3(0f, 1.5f, -1.502f));

            // Command 173 does not block the next action. Z13 puts the head on the other side.
            actor.PerformAction("z13", overwrite: true);
            AssertHead(new Vector3(-.01f, 1.01f, 1.44f));

            void AssertHead(Vector3 localHead)
            {
                Canvas.ForceUpdateCanvases();
                Vector3 head = actor.transform.TransformPoint(localHead) + Vector3.up * .05f;
                Vector2 expected = UnityEngine.Camera.main.WorldToScreenPoint(head);
                Assert.That(Vector2.Distance(icon.rectTransform.position, expected), Is.LessThan(1f));
                Assert.That(icon.rectTransform.pivot, Is.EqualTo(new Vector2(.5f, 0f)));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShaoyinShellRevealsWenHuiOnlyWhenTheSnakeDisappears()
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("m14", "4");
            Pal3.Instance.Execute(new ActorActivateCommand(1, 0));
            Pal3.Instance.Execute(new ActorActivateCommand(15, 1));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(1, 86, 23));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(1, 7));
            Pal3.Instance.Execute(new ActorActivateCommand(1, 1));
            Assert.That(scene.GetActor(1).IsActive, Is.False);
            Assert.That(scene.GetActor(15).IsActive, Is.True);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(15, 85, 23));
            Pal3.Instance.Execute(new ActorActivateCommand(15, 0));
            Assert.That(scene.GetActor(1).IsActive, Is.True);
            Assert.That(scene.GetActor(15).IsActive, Is.False);
            Assert.That(scene.GetActorGameEntity(1).GetComponent<ActorMovementController>().GetTilePosition(),
                Is.EqualTo(new Vector2Int(86, 23)));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TangFortYuanJinchunOnlyKeepsHerSeatedPoseUntilRoleEndAction()
        {
            yield return BootAndEnter();
            foreach (bool stand in new[] { false, true })
            {
                // Q01 scripts 3001 and 3002 activate the same hidden role in different poses.
                var scene = SceneStorageLoad("q01", "n07a");
                var yuan = scene.GetActorGameEntity(11);
                var control = yuan.GetComponent<ActorController>();
                Assert.That(control.IsActive, Is.False);
                if (stand)
                {
                    Pal3.Instance.Execute(new ActorStopActionCommand(11));
                    Pal3.Instance.Execute(new ActorSetTilePositionCommand(11, 4, 8));
                }
                Pal3.Instance.Execute(new ActorActivateCommand(11, 1));
                Pal3.Instance.Execute(new ActorRotateFacingCommand(11, -27));
                yield return null;
                Assert.That(control.GetCurrentBehaviour(), Is.EqualTo(stand ? ActorBehaviourType.None : ActorBehaviourType.Hold));
                Assert.That(yuan.GetComponent<ActorActionController>().GetCurrentAction(),
                    Is.EqualTo(stand ? control.GetActor().GetIdleAction() : "z5").IgnoreCase);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShuangxiFlowersDeductOnlyLeaderHpOnArrivalAndLeaveOneHp()
        {
            yield return BootAndEnter();
            var team = Get<TeamManager>();
            team.AddActor(PlayerActorId.WenHui);
            var scene = LoadMazeMechanismScene("m08", "1");
            var progress = Get<PlayerProgressManager>();
            progress.Execute(new ActorSetAttributeToFullCommand(0, (int)ActorAttributeType.Hp));
            var (hp, maximum) = progress.GetHp(0);
            int other = progress.GetHp(1).Current;
            var flow = scene.GetSceneObject(1);
            yield return flow.InteractAsync(MechanismContact(scene, 1));
            Assert.That(flow.IsActivated, Is.False);
            Assert.That(progress.GetHp(0).Current, Is.EqualTo((int)(hp - maximum * .05f)));
            Assert.That(progress.GetHp(1).Current, Is.EqualTo(other));
            var back = scene.GetSceneObject(46);
            Assert.That(back.IsActivated, Is.True);
            progress.Execute(new ActorSetAttributeValueCommand(0, 0, 2));
            yield return back.InteractAsync(MechanismContact(scene, 46));
            Assert.That(progress.GetHp(0).Current, Is.EqualTo(1));
            Assert.That(progress.GetHp(1).Current, Is.EqualTo(other));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator DemonWaterSwitchesNangongBetweenHumanAndWolfTwice()
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("q02", "hn01");
            var scripts = Get<ScriptManager>();
            var player = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 20, 16));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, 2));
            yield return null;
            Vector3 position = player.Transform.Position;
            Quaternion facing = player.Transform.Rotation;
            int Vertices() => player.GetComponentsInChildren<MeshFilter>().Sum(mesh => mesh.sharedMesh.vertexCount);
            int human = Vertices();
            Assert.That(human, Is.Positive);
            // Q02 script 1049, after Xu Changqing administers the water.
            for (int cycle = 0; cycle < 2; cycle++)
            {
                if (cycle == 0)
                {
                    Pal3.Instance.Execute(new EffectAttachToActorCommand(-1));
                    Pal3.Instance.Execute(new EffectPlayCommand(315));
                }
                scripts.ExecuteDerivedCommand(null, new ActorEnablePlayerControlCommand(-1));
                yield return null;
                Assert.That(scene.GetActor(0).Name, Is.EqualTo(ActorConstants.NanGongHuangWolfModeActorName));
                Assert.That(Vertices(), Is.Positive.And.Not.EqualTo(human));
                Assert.That(Vector3.Distance(player.Transform.Position, position), Is.LessThan(.001f));
                Assert.That(Quaternion.Angle(player.Transform.Rotation, facing), Is.LessThan(.1f));
                yield return new WaitForSeconds(.8f);
                Assert.That(scene.GetActor(0).Name, Is.EqualTo(ActorConstants.NanGongHuangWolfModeActorName));
                if (cycle == 1)
                {
                    Pal3.Instance.Execute(new EffectAttachToActorCommand(-1));
                    Pal3.Instance.Execute(new EffectPlayCommand(315));
                }

                scripts.ExecuteDerivedCommand(null, new ActorEnablePlayerControlCommand(0));
                yield return null;
                Assert.That(scene.GetActor(0).Name, Is.EqualTo(ActorConstants.NanGongHuangHumanModeActorName));
                Assert.That(Vertices(), Is.EqualTo(human));
                Assert.That(Vector3.Distance(player.Transform.Position, position), Is.LessThan(.001f));
                if (cycle == 0)
                    yield return new WaitForSeconds(.8f);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator WolfRoleSurvivesBindingAndSlotRestoreUntilScriptSelectsHuman()
        {
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeMechanismScene("q02", "hn01");
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 20, 16));
            var scripts = Get<ScriptManager>();
            scripts.ExecuteDerivedCommand(null, new ActorEnablePlayerControlCommand(-1));
            Pal3.Instance.Execute(ActorEnablePlayerControlCommand.ForBindingOnly(0));
            yield return null;
            Assert.That(scene.GetActor(0).Name, Is.EqualTo(ActorConstants.NanGongHuangWolfModeActorName));
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<Scene.SceneManager>().GetCurrentScene();
            Assert.That(scene.GetActor(0).Name, Is.EqualTo(ActorConstants.NanGongHuangWolfModeActorName));
            Get<ScriptManager>().ExecuteDerivedCommand(null, new ActorEnablePlayerControlCommand(0));
            yield return null;
            Assert.That(scene.GetActor(0).Name, Is.EqualTo(ActorConstants.NanGongHuangHumanModeActorName));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TowerMirrorShotKeepsLeiYuangeOffscreenUntilHisReturn()
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("m11", "6");
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(4, 98, 170));
            Pal3.Instance.Execute(new ActorActivateCommand(4, 1));
            var actor = scene.GetActorGameEntity(4);
            var movement = actor.GetComponent<ActorMovementController>();
            var camera = UnityEngine.Camera.main;
            IPalScriptPatcher patcher = new PalScriptPatcher();
            var run = new ActorPathToCommand(4, 85, 170, 1);
            var enter = new ActorPathToCommand(4, 101, 172, 0);
            try
            {
                foreach (float aspect in new[] { 4f / 3f, 16f / 9f, 2640f / 1216f, 2.4f })
                {
                    camera.aspect = aspect;
                    bool changed = patcher.TryPatchCommandInScript(PalScriptType.Scene, 2001, "失足", 2724,
                        936, run, out var exit, "m11.sce");
                    Assert.That(changed, Is.EqualTo(aspect > 16f / 10f));
                    Pal3.Instance.Execute(new ActorSetTilePositionCommand(4, 98, 170));
                    Pal3.Instance.Execute((ActorPathToCommand)exit);
                    yield return null;
                    yield return Wait(() => !movement.HasScriptedMovement, "leave with the mirror");
                    Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(((ActorPathToCommand)exit).TileXPosition, 170)));
                    Pal3.Instance.Execute(new CameraSetTransformCommand(-14.25f, -39.52f, 1024, -27.05f, 346.65f, 1119.2f));
                    var model = actor.GetComponent<Mv3ModelRenderer>();
                    foreach (float seconds in new[] { 0f, 1.03f })
                    {
                        model.SampleAnimation(seconds);
                        float right = actor.GetComponentsInChildren<MeshFilter>().Max(mesh => mesh.sharedMesh.vertices.Max(vertex =>
                            camera.WorldToViewportPoint(mesh.transform.TransformPoint(vertex)).x));
                        Assert.That(right, Is.LessThan(0f), $"aspect {aspect}, pose {seconds}s");
                    }
                }

                Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 2001, "失足", 5347,
                    936, enter, out _, "m11.sce"), Is.False);
                Pal3.Instance.Execute(enter);
                yield return null;
                yield return Wait(() => !movement.HasScriptedMovement, "return to the party");
                Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(101, 172)));
            }
            finally
            {
                camera.ResetAspect();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShuangxiBananaTreeShotKeepsWenHuiOffscreenUntilCameraCuts()
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("m08", "1");
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(1, 211, 386));
            Pal3.Instance.Execute(new ActorActivateCommand(1, 1));
            Pal3.Instance.Execute(new ActorRotateFacingCommand(1, 119));
            Pal3.Instance.Execute(new CameraSetDefaultTransformCommand(0));
            foreach (int id in new[] { 65, 73, 80 })
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
            var wen = scene.GetActorGameEntity(1);
            var model = wen.GetComponent<Mv3ModelRenderer>();
            var meshes = wen.GetComponentsInChildren<MeshFilter>();
            var camera = UnityEngine.Camera.main;
            IPalScriptPatcher patcher = new PalScriptPatcher();
            var shot = new CameraSetTransformCommand(-45.6f, -28.72f, 904, 2759.93f, 434.35f, 4799.2f);
            try
            {
                foreach (float aspect in new[] { 4f / 3f, 16f / 9f, 2640f / 1216f, 2.4f })
                {
                    camera.aspect = aspect;
                    bool changed = patcher.TryPatchCommandInScript(PalScriptType.Scene, 2002, "出浴", 556,
                        936, shot, out ICommand current, "m08.sce");
                    Assert.That(changed, Is.EqualTo(aspect > 4f / 3f));
                    Pal3.Instance.Execute((CameraSetTransformCommand)current);
                    // Her feet clear the edge even when the idle animation enters the frame.
                    foreach (float seconds in new[] { 0f, 1.03f })
                    {
                        model.SampleAnimation(seconds);
                        float left = meshes.Min(mesh => mesh.sharedMesh.vertices.Min(vertex =>
                            camera.WorldToViewportPoint(mesh.transform.TransformPoint(vertex)).x));
                        Assert.That(left, Is.GreaterThan(1f), $"aspect {aspect}, pose {seconds}s");
                    }
                    Assert.That(camera.WorldToViewportPoint(scene.GetSceneObject(65).GetGameEntity().Transform.Position).x,
                        Is.InRange(0f, 1f));
                }

                var next = new CameraSetTransformCommand(47.1f, -24.37f, 664, 1955.04f, 273.95f, 4667.48f);
                Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 2002, "出浴", 676,
                    936, next, out _, "m08.sce"), Is.False);
                Pal3.Instance.Execute(next);
                Assert.That(camera.WorldToViewportPoint(wen.Transform.Position).x, Is.InRange(0f, 1f));
            }
            finally
            {
                camera.ResetAspect();
            }
        }

        private static void UnlockCrafting() =>
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, CraftingManager.CraftingUnlockStage);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WaterQuestGatesBagTasksAndPreviouslyLearnedRecipes()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var crafting = Get<CraftingManager>();
            var story = Get<IUserVariableStore<ushort, int>>();
            var inventory = Get<InventoryManager>();
            var recipe = crafting.GetRecipesForEntry(false).First();
            Get<TeamManager>().AddActor((PlayerActorId)recipe.Actor);
            Get<FavorManager>().AddFavor(recipe.Actor, 100);
            inventory.TryAdd(recipe.Blueprint, 1);
            foreach (var material in recipe.Materials)
                inventory.TryAdd(material.Key, material.Value);

            story.Set(ScriptConstants.MainStoryVariableId, 60099);
            menu.ShowMenu();
            menu.ShowNativeInventory();
            yield return null;
            Assert.That(View().Selectables.Any(b => b.name == "合成制作" && b.interactable), Is.False);
            Call(crafting, "ShowTasks", (System.Action)menu.HideMenu);
            yield return null;
            Assert.That(View().Selectables.Any(b => b.name == "合成制作" && b.interactable), Is.False);
            crafting.ShowHome(menu.HideMenu);
            yield return null;
            Assert.That(View().Selectables.Any(b => b.name == "合成与制作"), Is.False);
            int returns = 0;
            crafting.ShowCrafting(0, () => returns++);
            Assert.That(returns, Is.EqualTo(1));

            var state = crafting.Capture();
            state.KnownBlueprints.Add(recipe.Blueprint);
            crafting.Restore(state);
            Assert.That(crafting.TryCraftForEntry(recipe, false, null, out _, out _), Is.False);
            Assert.That(crafting.Capture().KnownBlueprints, Does.Contain(recipe.Blueprint));

            story.Set(ScriptConstants.MainStoryVariableId, 60100);
            Assert.That(crafting.CanCraft(recipe, false), Is.True);
            crafting.ShowHome(menu.HideMenu);
            yield return null;
            Assert.That(ButtonFor("合成与制作").interactable, Is.True);
            Call(crafting, "ShowTasks", (System.Action)menu.HideMenu);
            yield return null;
            Assert.That(ButtonFor("合成制作").interactable, Is.True);
            menu.ShowNativeInventory();
            yield return null;
            yield return Activate(ButtonFor("合成制作"), "touch");
            Assert.That(View().Scrolls.Any(s => s.name == "Craft list"), Is.True);
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator BlueprintGiftRechecksStoryWhenConfirmed()
        {
            yield return BootAndEnter();
            UnlockCrafting();
            var menu = Get<MainMenu>();
            var crafting = Get<CraftingManager>();
            var inventory = Get<InventoryManager>();
            var favor = Get<FavorManager>();
            var recipe = crafting.GetRecipesForEntry(false).First();
            Get<TeamManager>().AddActor((PlayerActorId)recipe.Actor);
            inventory.RestoreInventory(0, new System.Collections.Generic.Dictionary<int, int> { [recipe.Blueprint] = 1 });
            Assert.That(inventory.TryGetItemInfo(recipe.Blueprint, out var item), Is.True);
            int initial = favor.GetFavorByActor(recipe.Actor);
            Assert.That(menu.TryOpenServiceMenu(() => crafting.ShowCrafting(0, () => menu.CloseServiceMenu()), false), Is.True);
            yield return null;
            yield return Activate(ButtonFor("待赠送"), "mouse");
            yield return Activate(ButtonFor("赠予" + item.Name), "mouse");
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, 60099);
            yield return Activate(ButtonFor("是的"), "mouse");
            Assert.That(crafting.Capture().KnownBlueprints, Has.No.Member(recipe.Blueprint));
            Assert.That(favor.GetFavorByActor(recipe.Actor), Is.EqualTo(initial));
            Assert.That(inventory.GetQuantity(recipe.Blueprint), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator CraftingAllFourMakersUseOwnLinesAndRetainBlueprintsAcrossRestore()
        {
            yield return BootAndEnter();
            UnlockCrafting();
            var team = Get<TeamManager>();
            var inventory = Get<InventoryManager>();
            var favor = Get<FavorManager>();
            var menu = Get<MainMenu>();
            var crafting = Get<CraftingManager>();
            string[] names = { "", "温慧", "王蓬絮", "星璇", "雷元戈" };
            string Speech() => View().Content.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Craft feedback").text;
            string Name(int id) => inventory.TryGetItemInfo(id, out var item) ? item.Name : throw new System.InvalidOperationException();

            foreach (int actor in Enumerable.Range(1, 4))
            {
                var recipe = crafting.GetRecipesForEntry(false).First(r => r.Actor == actor);
                int material = recipe.Materials.Keys.Single();
                team.AddActor((PlayerActorId)actor);
                inventory.RestoreInventory(0, new System.Collections.Generic.Dictionary<int, int> { [recipe.Blueprint] = 1 });
                favor.AddFavor(actor, 100);
                int initial = favor.GetFavorByActor(actor);
                Assert.That(menu.TryOpenServiceMenu(() => crafting.ShowCrafting(0, () => menu.CloseServiceMenu()), false), Is.True);
                yield return null;
                yield return Activate(ButtonFor("待赠送"), "mouse");
                Assert.That(Speech(), Does.Contain(names[actor]).And.Contain(Name(recipe.Blueprint)));
                yield return Activate(ButtonFor("闲聊"), "mouse");
                Assert.That(Speech(), Does.Contain(names[actor]));
                yield return Activate(ButtonFor("赠予" + Name(recipe.Blueprint)), "mouse");
                yield return Activate(ButtonFor("是的"), "mouse");
                Assert.That(favor.GetFavorByActor(actor), Is.EqualTo(initial + 5));
                Assert.That(inventory.TryAdd(material, 1), Is.True);
                yield return Activate(ButtonFor("可制作"), "mouse");
                Assert.That(Speech(), Does.Contain(names[actor]).And.Contain(Name(material)).And.Contain(Name(recipe.Product)));
                yield return Activate(ButtonFor("确认制作"), "mouse");
                yield return Activate(ButtonFor("不行"), "mouse");
                Assert.That(inventory.GetQuantity(material), Is.EqualTo(1));
                yield return Activate(ButtonFor("确认制作"), "mouse");
                yield return Activate(ButtonFor("是的"), "mouse");
                Assert.That(Speech(), Does.Contain("+5"));
                Assert.That(inventory.GetQuantity(material), Is.Zero);
                Assert.That(inventory.GetQuantity(recipe.Blueprint), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(recipe.Product), Is.EqualTo(1));
                Assert.That(favor.GetFavorByActor(actor), Is.EqualTo(initial + 10));
                yield return Activate(ButtonFor("返回"), "mouse");

                var state = crafting.Capture();
                crafting.Restore(new SpecialGameplayState());
                crafting.Restore(state);
                Assert.That(crafting.Capture().KnownBlueprints, Does.Contain(recipe.Blueprint));
                Assert.That(crafting.Capture().CraftedBlueprints, Does.Contain(recipe.Blueprint));
                Assert.That(inventory.TryAdd(material, 1), Is.True);
                Assert.That(crafting.CanCraft(recipe, false), Is.EqualTo(actor >= 3));
                team.RemoveActor((PlayerActorId)actor);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CraftingChatLongAndShortLinesRefreshGamepadScrollingWithoutMovingRecipes()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var pad = Gamepad.current;
            if (pad == null || pad.native)
                pad = CreateTestDevice<Gamepad>();

            const string greeting = "温慧：你好。";
            string longLine = string.Join("\n", Enumerable.Repeat("温慧：我最擅长锻造兵器。", 7));
            string reply = longLine;
            var model = new MainMenu.NativeCraftingViewModel
            {
                Entries = Get<CraftingManager>().GetRecipesForEntry(false).Take(12).Select(recipe =>
                    new MainMenu.NativeCraftingEntry
                    {
                        ActorName = "温慧",
                        ProductName = recipe.Product.ToString(),
                        ProductId = recipe.Product,
                        BlueprintId = recipe.Blueprint,
                        Materials = System.Array.Empty<(int, string, int, int)>(),
                        Portrait = @"role\102\102B.TGA",
                        Speech = greeting,
                        Chat = () => reply,
                    }).ToArray(),
                SelectEntry = _ => { },
                Back = () => menu.CloseServiceMenu(),
            };

            try
            {
                Assert.That(menu.TryOpenServiceMenu(() => menu.NativeRenderCraftingView(model), false), Is.True);
                yield return null;
                var lines = View().Scrolls.Single(scroll => scroll.name == "Craft feedback scroll");
                var list = View().Scrolls.Single(scroll => scroll.name == "Craft list");
                var bar = lines.verticalScrollbar;
                Assert.That(list.content.rect.height, Is.GreaterThan(list.viewport.rect.height));
                Assert.That(bar.gameObject.activeInHierarchy, Is.False);

                yield return Activate(ButtonFor("闲聊"), "mouse");
                Assert.That(bar.gameObject.activeInHierarchy && bar.interactable, Is.True);
                Assert.That(lines.content.GetComponentInChildren<TMP_Text>().isTextTruncated, Is.False);
                yield return NavigateTo(bar, pad);
                float before = list.content.anchoredPosition.y;
                InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = Vector2.down });
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(lines.content.anchoredPosition.y, Is.GreaterThan(0f));
                Assert.That(list.content.anchoredPosition.y, Is.EqualTo(before).Within(.1f));

                reply = greeting;
                yield return Activate(ButtonFor("闲聊"), "touch");
                Assert.That(bar.gameObject.activeInHierarchy, Is.False);
                Assert.That(lines.content.anchoredPosition.y, Is.EqualTo(0f).Within(.1f));
                reply = longLine;
                yield return Activate(ButtonFor("闲聊"), "mouse");
                Assert.That(bar.gameObject.activeInHierarchy && bar.interactable, Is.True);
                Assert.That(lines.content.anchoredPosition.y, Is.EqualTo(0f).Within(.1f));
            }
            finally
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
                menu.CloseServiceMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CraftingFullProductKeepsMakerAndEarlierDialogueStates()
        {
            yield return BootAndEnter();
            UnlockCrafting();
            var crafting = Get<CraftingManager>();
            var inventory = Get<InventoryManager>();
            var menu = Get<MainMenu>();
            var recipe = crafting.GetRecipesForEntry(false).First();
            Assert.That(recipe.Actor, Is.EqualTo((int)PlayerActorId.WenHui));
            Get<TeamManager>().AddActor(PlayerActorId.WenHui);
            Get<FavorManager>().AddFavor(recipe.Actor, 100);
            int material = recipe.Materials.Keys.Single();
            inventory.RestoreInventory(0, new System.Collections.Generic.Dictionary<int, int>
            {
                [recipe.Product] = int.MaxValue,
                [recipe.Blueprint] = 1,
            });
            Assert.That(crafting.TryCraftForEntry(recipe, false, null, out _, out string feedback), Is.False);
            Assert.That(feedback, Does.Not.Contain("上限"));
            string Speech() => View().Content.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Craft feedback").text;
            var state = crafting.Capture();
            state.KnownBlueprints.Add(recipe.Blueprint);
            crafting.Restore(state);
            Assert.That(menu.TryOpenServiceMenu(() => crafting.ShowCrafting(0, () => menu.CloseServiceMenu()), false), Is.True);
            yield return null;
            Assert.That(Speech(), Does.Contain("缺少"));
            Assert.That(inventory.TryAdd(material, 1), Is.True);
            yield return Activate(ButtonFor("全部"), "mouse");
            Assert.That(Speech(), Does.Contain("上限"));
            Assert.That(View().Content.GetComponentsInChildren<UnityEngine.UI.Image>().Any(image =>
                image.name == "Craft portrait" && image.sprite != null), Is.True);
            yield return Activate(ButtonFor("闲聊"), "mouse");
            Assert.That(Speech(), Does.Contain("温慧"));
            Assert.That(crafting.TryCraftForEntry(recipe, false, null, out _, out feedback), Is.False);
            Assert.That(feedback, Does.Contain("上限"));
            Assert.That(inventory.GetQuantity(material), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(recipe.Product), Is.EqualTo(int.MaxValue));
            state.CraftedBlueprints.Add(recipe.Blueprint);
            crafting.Restore(state);
            yield return Activate(ButtonFor("全部"), "mouse");
            Assert.That(Speech(), Does.Contain("很不错"));
            yield return Activate(ButtonFor("返回"), "mouse");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InnStayOpensCraftingOnlyAfterWaterQuestWithCompanionAndResumesOnce()
        {
            yield return BootAndEnter();
            SceneStorageLoad("q01", "n03");
            var menu = Get<MainMenu>();
            var scripts = Get<ScriptManager>();
            var dialogue = Get<DialogueManager>();
            var canvas = (CanvasGroup)Field(dialogue, "_dialogueCanvasGroup");
            var inventory = Get<InventoryManager>();
            var team = Get<TeamManager>();
            var crafting = Get<CraftingManager>();
            var story = Get<IUserVariableStore<ushort, int>>();
            var states = Get<GameStateManager>();
            foreach (var member in team.GetActorsInTeam())
            {
                if (member != PlayerActorId.NanGongHuang)
                    team.RemoveActor(member);
            }
            inventory.Execute(new InventoryAddMoneyCommand(10000));

            IEnumerator FinishDialogue()
            {
                yield return Wait(() => canvas.alpha > .9f, "Innkeeper dialogue");
                float deadline = Time.realtimeSinceStartup + 15f;
                while (canvas.alpha > .9f && Time.realtimeSinceStartup < deadline)
                {
                    Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                    yield return null;
                }
                Assert.That(canvas.alpha, Is.LessThanOrEqualTo(.9f));
            }

            IEnumerator Stay(int stage, bool companion, bool opens)
            {
                story.Set(ScriptConstants.MainStoryVariableId, stage);
                if (companion)
                    team.AddActor(PlayerActorId.WenHui);
                else
                    team.RemoveActor(PlayerActorId.WenHui);
                int money = inventory.GetTotalMoney();
                Assert.That(scripts.TryAddCurrentSceneScript(5031), Is.True);
                yield return Wait(() => menu.IsServiceMenuOpen, "Q01 inn");
                yield return null;
                yield return Activate(ButtonFor("住宿"), "mouse");
                yield return Activate(ButtonFor("确认支付 50 文"), "mouse");
                yield return FinishDialogue();
                if (opens)
                {
                    yield return Wait(() => menu.IsServiceMenuOpen, "Crafting after Q01 script 5032");
                    yield return null;
                    Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money));
                    yield return Activate(ButtonFor("未收集"), "mouse");
                    Assert.That(View().Content.GetComponentsInChildren<TMP_Text>().Any(text =>
                        text.name == "Blueprint" && text.text.Contains("未收集")), Is.True);
                    Assert.That(inventory.TryAdd(6301, 1), Is.True);
                    yield return Activate(ButtonFor("待赠送"), "mouse");
                    var favor = Get<FavorManager>();
                    int before = favor.GetFavorByActor((int)PlayerActorId.WenHui);
                    string Speech() => View().Content.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Craft feedback").text;
                    Assert.That(Speech(), Does.Contain("伏羲八卦图"));
                    Assert.That(View().Content.GetComponentsInChildren<UnityEngine.UI.Image>().Any(image =>
                        image.name == "Craft portrait" && image.sprite != null), Is.True);
                    yield return Activate(ButtonFor("闲聊"), "mouse");
                    Assert.That(Speech(), Does.Contain("温慧"));
                    yield return Activate(ButtonFor("赠予伏羲八卦图"), "mouse");
                    yield return Activate(ButtonFor("不行"), "mouse");
                    Assert.That(crafting.Capture().KnownBlueprints.Contains(6301), Is.False);
                    Assert.That(favor.GetFavorByActor((int)PlayerActorId.WenHui), Is.EqualTo(before));
                    yield return Activate(ButtonFor("赠予伏羲八卦图"), "mouse");
                    yield return Activate(ButtonFor("是的"), "mouse");
                    Assert.That(favor.GetFavorByActor((int)PlayerActorId.WenHui), Is.EqualTo(before + 5));
                    Assert.That(Speech(), Does.Contain("+5"));
                    Assert.That(inventory.GetQuantity(6301), Is.EqualTo(1));
                    Assert.That(crafting.Capture().KnownBlueprints, Does.Contain(6301));
                    yield return Activate(ButtonFor("返回"), "mouse");
                }
                Assert.That(menu.IsServiceMenuOpen, Is.False, $"stage {stage}, team {string.Join(",", team.GetActorsInTeam())}");
                yield return FinishDialogue();
                yield return Wait(() => states.GetCurrentState() == GameState.Gameplay && scripts.GetNumberOfRunningScripts() == 0,
                    "Finish Q01 script 5034 after the crafting page closes");
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money - 50));
            }

            yield return Stay(60099, true, false);
            yield return Stay(60100, false, false);
            yield return Stay(60100, true, true);
        }
    }
}
#endif
