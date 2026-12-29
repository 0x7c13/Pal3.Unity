// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using Actor.Controllers;
    using System.Linq;
    using GamePlay;
    using GameSystems.Dialogue;
    using GameSystems.Team;
    using Script;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using Core.Command.SceCommands;
    using NUnit.Framework;
    using UnityEngine.TestTools;

    public sealed partial class StoryPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator BeggarLeavesAfterTheOriginalPoetryQuestTail()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q01", "b");
            Pal3.Instance.Execute(new ActorActivateCommand(13, 1));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(13, 252, 255));
            Pal3.Instance.Execute(new ActorMoveOutOfScreenCommand(13, 252, 266, 0));
            yield return Wait(() => !scene.GetActor(13).IsActive, "The beggar must leave without reloading the scene.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OriginalPoetryQuestInteractionCompletesAndRemovesItsBeggar()
        {
            yield return BootAndEnter();
            var variables = Get<IUserVariableStore<ushort, int>>();
            variables.Set(32774, 2);
            var scene = SceneStorageLoad("q01", "b");
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 248, 249));
            Pal3.Instance.Execute(new ActorActivateCommand(13, 1));
            Assert.That(scene.GetActor(13).GetScriptId(), Is.EqualTo(1806u));
            var play = Get<PlayerGamePlayManager>();
            var dialogue = Get<DialogueManager>();
            var scripts = Get<ScriptManager>();
            float previousCapture = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 30f;
                var routine = (IEnumerator)Call(play, "InteractWithActorAsync", 13, scene.GetActorGameEntity(13));
                Call(play, "StartInteraction", routine);
                for (int frame = 0; frame < 2400; frame++)
                {
                    Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                    yield return null;
                    if (variables.Get(32774) == 3 && scripts.GetNumberOfRunningScripts() == 0)
                        break;
                }
                var runners = (System.Collections.Generic.List<PalScriptRunner>)Field(scripts, "_runningScripts");
                string diagnostic = string.Join(";", runners.Select(r => $"{r.ScriptId}@{((Core.DataReader.IBinaryReader)Field(r, "_scriptDataReader")).Position}"));
                Assert.That(variables.Get(32774), Is.EqualTo(3), "Original script1806 must have completed its quest writeback: " + diagnostic);
                Assert.That(Get<PlayerProgressManager>().GetSkills(0).Any(skill => skill.Id == 4103), Is.True);
                yield return Wait(() => !scene.GetActor(13).IsActive, "The original interaction must remove the beggar without a reload.");
                for (int frame = 0; frame < 5; frame++)
                    yield return null;
                var action = scene.GetActorGameEntity(13).GetComponent<ActorActionController>();
                Assert.That(action.GetCurrentAction(), Is.Empty, "An inactive beggar must not have its mesh rebuilt by interaction cleanup.");
                Assert.That(action.GetCollider(), Is.Null);
                Assert.That(scene.GetActorGameEntity(13).GetComponent<Rendering.Renderer.Mv3ModelRenderer>().IsInitialized, Is.False);
                Assert.That(scene.GetActorGameEntity(13).GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy), Is.False);
            }
            finally
            {
                Call(scripts, "ClearScripts");
                Time.captureDeltaTime = previousCapture;
            }
        }
    }
}
#endif
