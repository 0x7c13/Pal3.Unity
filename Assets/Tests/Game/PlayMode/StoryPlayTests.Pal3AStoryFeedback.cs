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
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using GameSystems.Special;
    using GameSystems.Team;
    using Input;
    using NUnit.Framework;
    using Rendering.Renderer;
    using Scene;
    using Script;
    using Script.Patcher;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class StoryPlayTests : PlayTestBase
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
        public IEnumerator ShaoyinShidongPortalLocksMovementBeforeFadeOut()
        {
            yield return BootAndEnter();
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, 140100);
            var scenes = Get<SceneManager>();
            var scene = NativeRoadPrepareScene(scenes.LoadScene("m14", "4"));
            var scripts = Get<ScriptManager>();
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Shaoyin portal activated");
            var actions = Get<PlayerInputActions>();
            Assert.That(actions.Gameplay.enabled, Is.True);
            var portal = scene.GetSceneObject(3);
            Assert.That(portal.IsActivated, Is.True);
            portal.RequestForInteraction();
            Assert.That(actions.Gameplay.enabled, Is.False);
            yield return Wait(() => Get<global::Pal3.Game.Camera.CameraManager>().IsScreenFadedOut, "Shidong fade-out");
            Assert.That(scenes.GetCurrentScene(), Is.SameAs(scene));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
            Assert.That(actions.Gameplay.enabled, Is.False);
            yield return Wait(() => scenes.GetCurrentScene().GetSceneInfo().Is("q10", "n01y"), "Shidong temple");
            Assert.That(actions.Gameplay.enabled, Is.False);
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
    }
}
#endif
