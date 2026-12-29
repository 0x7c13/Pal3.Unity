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
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using GamePlay;
    using NUnit.Framework;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class StoryPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator XueJianSkillHidesDuplicateHuaYingAndRestoresPresentationWithoutChangingScriptState()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m16", "1");
            var xueJian = scene.GetActorGameEntity((int)PlayerActorId.XueJian);
            var huaYing = scene.GetActorGameEntity((int)PlayerActorId.HuaYing);
            var xueJianController = xueJian.GetComponent<ActorController>();
            var huaYingController = huaYing.GetComponent<ActorController>();
            var follower = huaYing.GetComponent<HuaYingController>();
            var action = xueJian.GetComponent<VertexAnimationActorActionController>();
            var companionAction = huaYing.GetComponent<VertexAnimationActorActionController>();
            xueJianController.IsActive = true;
            xueJian.Transform.Position = scene.GetActorGameEntity(0).Transform.Position;
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)PlayerActorId.XueJian));
            Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(1));
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            yield return null;

            string skill = ActorConstants.ActionToNameMap[ActorActionType.Skill];
            string idle = scene.GetActor((int)PlayerActorId.XueJian).GetIdleAction();
            AssertSkillCompanionAlpha(companionAction, 1f);
            action.PerformAction(skill, overwrite: true, loopCount: 1);
            AssertSkillCompanionAlpha(companionAction, 0f);
            action.PerformAction(skill);
            AssertSkillCompanionAlpha(companionAction, 0f);
            Assert.That(huaYingController.IsActive, Is.True);
            Assert.That(follower.IsFollowingTarget, Is.True);
            Assert.That(follower.GetCurrentMode(), Is.EqualTo(1));

            // The follower changes animations while following; those rebuilds
            // must keep it hidden until the finite skill actually finishes.
            companionAction.PerformAction(scene.GetActor((int)PlayerActorId.HuaYing).GetIdleAction(), overwrite: true);
            AssertSkillCompanionAlpha(companionAction, 0f);
            float deadline = Time.realtimeSinceStartup + 15f;
            while (action.GetCurrentAction() == skill && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(action.GetCurrentAction(), Is.EqualTo(idle));
            AssertSkillCompanionAlpha(companionAction, 1f);

            action.PerformAction(skill, overwrite: true, loopCount: 1);
            AssertSkillCompanionAlpha(companionAction, 0f);
            action.PerformAction(idle, overwrite: true);
            AssertSkillCompanionAlpha(companionAction, 1f);

            action.PerformAction(skill, overwrite: true, loopCount: 1);
            Pal3.Instance.Execute(new ActorFadeOutCommand((int)PlayerActorId.HuaYing));
            yield return new WaitForSeconds(.2f);
            float scriptOpacity = (float)typeof(ActorActionController).GetField("_opacity", Members).GetValue(companionAction);
            Assert.That(scriptOpacity, Is.InRange(.01f, .99999f));
            AssertSkillCompanionAlpha(companionAction, 0f);
            action.PerformAction(idle, overwrite: true);
            AssertSkillCompanionAlpha(companionAction, scriptOpacity);
            Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(0));
            Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(1));

            // A real script hide during the skill must stay hidden afterward.
            action.PerformAction(skill, overwrite: true, loopCount: 1);
            Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(0));
            action.PerformAction(idle, overwrite: true);
            yield return null;
            Assert.That(huaYingController.IsActive, Is.False);
            Assert.That(follower.GetCurrentMode(), Is.Zero);
            Assert.That(follower.IsFollowingTarget, Is.False);

            Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(1));
            AssertSkillCompanionAlpha(companionAction, 1f);
            action.PerformAction(skill, overwrite: true, loopCount: 1);
            xueJianController.IsActive = false;
            AssertSkillCompanionAlpha(companionAction, 1f);
            Assert.That(follower.GetCurrentMode(), Is.EqualTo(1));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
        }

        private static void AssertSkillCompanionAlpha(VertexAnimationActorActionController action, float expected)
        {
            Assert.That(action.HasVisiblePose, Is.EqualTo(expected > 0));
            Material[] materials = action.GetComponentsInChildren<Renderer>()
                .SelectMany(renderer => renderer.sharedMaterials)
                .Where(material => material != null && material.HasProperty("_TintColor"))
                .ToArray();
            Assert.That(materials, Is.Not.Empty);
            foreach (Material material in materials)
                Assert.That(material.GetColor("_TintColor").a, Is.EqualTo(expected).Within(.0001f));
        }
    }
}
#endif
