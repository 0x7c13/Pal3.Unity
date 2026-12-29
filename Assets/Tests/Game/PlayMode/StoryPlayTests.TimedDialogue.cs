// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class StoryPlayTests : PlayTestBase
    {
        private static UnityEngine.UIElements.VisualElement DialogueElement(DialogueManager dialogue, string name) =>
            (UnityEngine.UIElements.VisualElement)Field(Field(dialogue, "_view"), name);

        private static bool DialogueTimerVisible(DialogueManager dialogue) =>
            DialogueElement(dialogue, "_page").style.display == UnityEngine.UIElements.DisplayStyle.Flex &&
            DialogueElement(dialogue, "_timer").style.display == UnityEngine.UIElements.DisplayStyle.Flex;

        private static float TimeRemainingScale(DialogueManager dialogue) =>
            DialogueElement(dialogue, "_remaining").style.scale.value.value.x;

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TimedDialogueShowsRemainingTimeAndExpiryWithoutLeakingIntoOrdinaryDialogue()
        {
            yield return BootAndEnter();
            var dialogue = Get<DialogueManager>();
            Pal3.Instance.Execute(new DialogueRenderTextCommand("普通对白没有时限提示。"));
            yield return Wait(() => DialogueOpacity(dialogue) > .95f, "ordinary dialogue appears");
            Assert.That(DialogueTimerVisible(dialogue), Is.False);
            dialogue.Execute(new ResetGameStateCommand());

            Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("请及时回应。"));
            yield return Wait(() => DialogueTimerVisible(dialogue), "timed dialogue indicator appears");
            var label = (UnityEngine.UIElements.Label)DialogueElement(dialogue, "_seconds");
            Assert.That(label.text, Does.EndWith("秒"));
            float firstProgress = TimeRemainingScale(dialogue);
            string firstLabel = label.text;
            yield return new WaitForSecondsRealtime(1.2f);
            Assert.That(TimeRemainingScale(dialogue), Is.LessThan(firstProgress - .2f));
            Assert.That(label.text, Is.Not.EqualTo(firstLabel));
            AssertTimedDialogueFooterFits(dialogue);

            yield return Wait(() => DialogueElement(dialogue, "_page").style.display == UnityEngine.UIElements.DisplayStyle.None, "four seconds naturally close the dialogue without input");
            Assert.That(dialogue.PlayerReactedInTimeForLimitTimeDialogue(), Is.False);
            Assert.That(DialogueTimerVisible(dialogue), Is.False);

            Pal3.Instance.Execute(new DialogueRenderTextCommand("下一段普通对白。"));
            yield return Wait(() => DialogueOpacity(dialogue) > .95f, "next ordinary dialogue appears");
            Assert.That(DialogueTimerVisible(dialogue), Is.False);
            dialogue.Execute(new ResetGameStateCommand());

            Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("新的限时回应。"));
            yield return Wait(() => DialogueTimerVisible(dialogue), "new timed dialogue starts");
            Assert.That(label.text, Does.EndWith("秒"));
            Assert.That(TimeRemainingScale(dialogue), Is.GreaterThan(.75f));
            dialogue.Execute(new ResetGameStateCommand());
            Assert.That(DialogueTimerVisible(dialogue), Is.False, "reset clears a live timer immediately");
            Pal3.Instance.Execute(new DialogueRenderTextCommand("重置后的普通对白。"));
            yield return Wait(() => DialogueOpacity(dialogue) > .95f, "ordinary dialogue after reset appears");
            Assert.That(DialogueTimerVisible(dialogue), Is.False);
            dialogue.Execute(new ResetGameStateCommand());
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TimedDialogueIndicatorUsesTheSameDeadlineAsTheResponse()
        {
            yield return BootAndEnter();
            var dialogue = Get<DialogueManager>();
            Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("请及时回应。"));
            yield return Wait(() => DialogueTimerVisible(dialogue), "timed dialogue indicator appears");
            var label = (UnityEngine.UIElements.Label)DialogueElement(dialogue, "_seconds");
            double elapsed = (double)Field(dialogue, "_reactionElapsed");
            dialogue.Update((float)(4 - elapsed));
            dialogue.Present();
#if PAL3
            Assert.That(label.text, Is.EqualTo("1 秒"));
#elif PAL3A
            Assert.That(label.text, Is.EqualTo("已超时"));
#endif
            dialogue.Update(.001f);
            dialogue.Present();
            Assert.That(label.text, Is.EqualTo("已超时"));
            dialogue.Execute(new ResetGameStateCommand());
        }

        private static void AssertTimedDialogueFooterFits(DialogueManager dialogue)
        {
            var timer = DialogueElement(dialogue, "_timer").worldBound;
            var body = DialogueElement(dialogue, "_body").worldBound;
            Assert.That(timer.width, Is.GreaterThan(0));
            Assert.That(timer.yMin, Is.GreaterThanOrEqualTo(body.yMax - 1));
            float unit = Get<UI.TouchControlUIManager>().Hud.Unit;
            Assert.That(timer.yMax * unit, Is.LessThanOrEqualTo(Screen.height - Screen.safeArea.yMin + 1));
            Assert.That(timer.xMin * unit, Is.GreaterThanOrEqualTo(Screen.safeArea.xMin - 1));
            Assert.That(timer.xMax * unit, Is.LessThanOrEqualTo(Screen.safeArea.xMax + 1));
        }
    }
}
