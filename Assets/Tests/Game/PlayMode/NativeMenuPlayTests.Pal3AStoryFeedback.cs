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
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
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
                    yield return Activate(ButtonFor("学习制作（赠予图谱）"), "mouse");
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
