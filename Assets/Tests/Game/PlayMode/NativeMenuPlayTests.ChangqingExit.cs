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
    using Core.Command.SceCommands;
    using GamePlay;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using Scene;
    using Script;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OriginalShushanPrivateLessonRemovesChangqing() => CheckOriginalChangqingExit(boat: false);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OriginalTangjiabaoBoatChoiceClosesTeamAndRemovesChangqing() => CheckOriginalChangqingExit(boat: true);

        private IEnumerator CheckOriginalChangqingExit(bool boat)
        {
            yield return BootAndEnter();
            var variables = Get<IUserVariableStore<ushort, int>>();
            variables.Set(32768, boat ? 60901 : 50800);
            GameScene scene = SceneStorageLoad(boat ? "q05" : "q08", boat ? "q05" : "q08p");
            var scripts = Get<ScriptManager>();
            // SceneStorageLoad intentionally clears initialization. Run the real scene entry
            // script before interacting, so its original story condition binds Changqing.
            Assert.That(scripts.AddScript(1501), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0 &&
                scene.GetActor(4).GetScriptId() == (boat ? 1012u : 1003u), "original scene entry binds Changqing's story interaction");
            if (!boat)
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, boat ? 121 : 26, boat ? 25 : 285));
            Assert.That(scene.GetActor(4).GetScriptId(), Is.EqualTo(boat ? 1012u : 1003u));
            Assert.That(scene.GetActor(4).IsActive, Is.True);
            var entity = scene.GetActorGameEntity(4);
            var dialogue = Get<DialogueManager>();
            var canvas = (Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas");
            float previousCapture = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 30f;
                bool completed = false;
                IEnumerator Interact()
                {
                    yield return (IEnumerator)Call(Get<PlayerGamePlayManager>(), "InteractWithActorAsync", 4, entity);
                    completed = true;
                }
                Call(Get<PlayerGamePlayManager>(), "StartInteraction", Interact());
                bool selected = false;
                bool boarded = false;
                for (int frame = 0; frame < 3600; frame++)
                {
                    Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                    if (canvas.enabled)
                    {
                        canvas.GetComponentsInChildren<Button>().First(button => button.IsInteractable()).onClick.Invoke();
                        Assert.That(canvas.enabled, Is.False, "The original dialogue selection gate must accept boarding.");
                        selected = true;
                    }
                    yield return null;
                    if (boat && ReferenceEquals(Get<SceneManager>().GetCurrentScene(), scene) &&
                        variables.Get(32768) == 70100 && !scene.GetActor(0).IsActive)
                    {
                        Assert.That(completed, Is.True, "The original interaction cleanup must complete before boarding hides the party.");
                        boarded = true;
                        AssertChangqingIsHidden(scene);
                    }
                    bool reached = boat ? Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q09", "c") : variables.Get(32768) == 50801;
                    if (completed && reached && scripts.GetNumberOfRunningScripts() == 0)
                        break;
                }
                string pending = string.Join(";", ((System.Collections.Generic.List<PalScriptRunner>)Field(scripts, "_runningScripts"))
                    .Select(runner => runner.ScriptId + "@" + ((Core.DataReader.IBinaryReader)Field(runner, "_scriptDataReader")).Position));
                Assert.That(completed, Is.True, "Original actor interaction must complete: " + pending);
                Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero, "Original story scripts must finish without hanging: " + pending);
                if (boat)
                {
                    Assert.That(selected, Is.True, "The real dialogue choice must accept boarding.");
                    Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q09", "c"), Is.True, pending);
                }
                else
                    Assert.That(variables.Get(32768), Is.EqualTo(50801), pending);
                for (int frame = 0; frame < 5; frame++)
                    yield return null;
                if (boat)
                    Assert.That(boarded, Is.True, "The original boarding sequence must hide the party before leaving Tangjiabao.");
                else
                    AssertChangqingIsHidden(Get<SceneManager>().GetCurrentScene());
            }
            finally
            {
                Call(scripts, "ClearScripts");
                Time.captureDeltaTime = previousCapture;
            }
        }

        private static void AssertChangqingIsHidden(GameScene scene)
        {
            Assert.That(scene.GetActor(4).IsActive, Is.False, "Changqing must be logically hidden after the original story.");
            var entity = scene.GetActorGameEntity(4);
            var action = entity.GetComponent<ActorActionController>();
            Assert.That(action.GetCurrentAction(), Is.Empty, "Interaction cleanup must not reconstruct the hidden actor.");
            Assert.That(action.GetCollider(), Is.Null);
            Assert.That(entity.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled && renderer.gameObject.activeInHierarchy), Is.False);
        }
    }
}
#endif
