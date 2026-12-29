// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using GameSystems.Dialogue;
    using GameSystems.MiniGames;
    using MiniGames;
    using NUnit.Framework;
    using Script;
    using Script.Waiter;
    using State;
    using Scene;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class MiniGamePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AppraisalActualZhaoWenchangStoryWaitsForExplicitStudyExitBeforeAdvancing()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            var scripts = Get<ScriptManager>();
            var variables = Get<IUserVariableStore<ushort, int>>();
            var host = Get<MiniGameHost>();
            variables.Set(32768, 10202);
            variables.Set(0xFFFC, 0);
            variables.Set(0xFFFD, 0);
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "yn02"));
            yield return null;
            Call(scripts, "ClearScripts");
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 17, 12));
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q01", "yn02"), Is.True);
            var file = (Core.DataReader.Sce.SceFile)Field(scripts, "_currentSceFile");
            Assert.That(file.ScriptBlocks[1003].Description, Does.Contain("赵文昌"));
            // Start the shipped NPC script from offset zero, including its camera, pose and dialogue setup.
            Assert.That(scripts.TryAddScript(1003, false, out PalScriptRunner runner), Is.True);
            var dialogue = Get<DialogueManager>();
            string Describe()
            {
                long offset = runner.IsCompleted ? -1 : ((Core.DataReader.SafeBinaryReader)Field(runner, "_scriptDataReader")).Position;
                string waiters = string.Join(",", ((IEnumerable)Field(runner, "_waiters")).Cast<object>().Select(waiter => waiter.GetType().Name));
                int queued = ((ICollection)Field(dialogue, "_dialogueRenderQueue")).Count;
                return $"offset={offset} waiters=[{waiters}] queuedDialogue={queued} global={variables.Get(32768)} state={Get<GameStateManager>().GetCurrentState()}";
            }
            IEnumerator WaitStory(Func<bool> complete, string phase)
            {
                float deadline = Time.realtimeSinceStartup + 45;
                float nextLog = Time.realtimeSinceStartup;
                while (!complete() && Time.realtimeSinceStartup < deadline)
                {
                    Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                    if (Time.realtimeSinceStartup >= nextLog)
                    {
                        Debug.Log($"[Appraisal story] {phase}: {Describe()}");
                        nextLog = Time.realtimeSinceStartup + 5;
                    }
                    yield return null;
                }
                Debug.Log($"[Appraisal story] {phase} completed={complete()}: {Describe()}");
                Assert.That(complete(), Is.True, phase + ": " + Describe());
            }
            try
            {
                yield return WaitStory(() => host.Current is { IsReady: true }, "actual Q01/1003 enters appraisal");
                MiniGameScreen screen = host.Current;
                ((GameObject)Field(screen, "_owner")).GetComponent<MiniGameDriver>().enabled = false;
                Assert.That(runner.IsWaitingFor((IScriptRunnerWaiter)Field(host, "_waiter")), Is.True);
                screen.Advance(0f, new MiniGameInput { Cancel = true });
                yield return null;
                Assert.That(variables.Get(32768), Is.EqualTo(10202));
                Assert.That(runner.IsWaitingFor((IScriptRunnerWaiter)Field(host, "_waiter")), Is.True);
                screen.Advance(0f, new MiniGameInput { Primary = true });
                Assert.That(screen.IsOpen, Is.True);
                Assert.That(AppraisalNativeSession(screen).State.StudyZoomed, Is.False);
                yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Cancel = true });
                yield return null;
                screen.Advance(0f, new MiniGameInput { Direction = Vector2.right, Primary = true });
                Assert.That(screen.IsOpen, Is.False);
                yield return WaitStory(() => variables.Get(32768) == 10300, "actual one-time appraisal story continues after explicit exit");
                Assert.That(variables.Get(0xFFFC), Is.Zero);
                Assert.That(variables.Get(0xFFFD), Is.Zero);
                Assert.That(host.Current, Is.Null);
            }
            finally
            {
                host.Current?.Dispose();
                Call(scripts, "ClearScripts");
            }
            AssertQaAudioMuted();
        }
    }
}
#endif
