// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using NUnit.Framework;
    using Script;
    using State;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;

    public sealed partial class StoryPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ScriptTraceStartsDisabledAndRespondsToConsole()
        {
            yield return BootAndEnter();
            try
            {
                Assert.That(PalScriptRunner.TraceCommands, Is.False);
                IngameDebugConsole.DebugLogConsole.ExecuteCommand("Script.Trace true");
                Assert.That(PalScriptRunner.TraceCommands, Is.True);
                IngameDebugConsole.DebugLogConsole.ExecuteCommand("Script.Trace false");
                Assert.That(PalScriptRunner.TraceCommands, Is.False);
            }
            finally
            {
                PalScriptRunner.TraceCommands = false;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LongDialogueChoicesScrollToGamepadFocusAndAcceptTouch()
        {
            yield return BootAndEnter();
            var pad = Gamepad.current ?? CreateTestDevice<Gamepad>();
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
            object[] choices = Enumerable.Range(0, 10).Select(index => (object)$"选项 {index + 1}：继续前往目的地，途中留意同伴和任务线索。这条长选项需要自动换行。").ToArray();
            Pal3.Instance.Execute(new DialogueAddSelectionsCommand(choices));
            yield return null;
            yield return null;
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var view = Field(dialogue, "_view");
            Assert.That((float)Field(view, "_content"), Is.GreaterThan((float)Field(view, "_height")));
            for (int index = 1; index < choices.Length; index++)
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadDown));
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
            }
            Assert.That((int)Field(view, "_focus"), Is.EqualTo(9));
            Assert.That((float)Field(view, "_offset"), Is.GreaterThan(0));
            yield return TapDialogueChoice(dialogue, 9);
            Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.EqualTo(9));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TimedDialogueKeepsItsWarningColorAndResetClearsTimer()
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("请及时选择。"));
            yield return Wait(() => DialogueTimerVisible(dialogue), "visible timer");
            var bar = DialogueElement(dialogue, "_remaining");
            var initial = bar.style.backgroundColor.value;
            dialogue.Update(3.2f);
            dialogue.Present();
            Assert.That(bar.style.backgroundColor.value, Is.Not.EqualTo(initial));
            Assert.That(DialogueElement(dialogue, "_seconds").style.color.value, Is.EqualTo(bar.style.backgroundColor.value));
            dialogue.Execute(new ResetGameStateCommand());
            Assert.That(DialogueTimerVisible(dialogue), Is.False);
        }
    }
}
