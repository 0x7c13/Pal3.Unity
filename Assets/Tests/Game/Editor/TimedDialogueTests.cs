// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using GameSystems.Dialogue;
    using NUnit.Framework;

    public sealed class TimedDialogueTests
    {
        [Test]
        public void DialoguePagesKeepEveryLineAndOnlyRepeatSpeakerNames()
        {
            Assert.That(DialogueTextProcessor.GetSubDialoguesAsync(""), Is.EqualTo(new[] { "" }));
            Assert.That(DialogueTextProcessor.GetSubDialoguesAsync("甲： \n一\n二\n三\n四\n五\n"),
                Is.EqualTo(new[] { "甲： \n一\n二", "甲： \n三\n四", "甲： \n五" }));
            Assert.That(DialogueTextProcessor.GetSubDialoguesAsync("甲：\n一\n二\n"), Is.EqualTo(new[] { "甲：\n一\n二" }));
            Assert.That(DialogueTextProcessor.GetSubDialoguesAsync("一\n\n三\n四"), Is.EqualTo(new[] { "一\n\n三", "四" }));
            Assert.That(DialogueTextProcessor.GetSubDialoguesAsync("一\n二\n三\n四\n五\n六\n七"),
                Is.EqualTo(new[] { "一\n二\n三", "四\n五\n六", "七" }));
            Assert.That(DialogueTextProcessor.GetSubDialoguesAsync("甲:　\n一\n二\n三"),
                Is.EqualTo(new[] { "甲:　\n一\n二", "甲:　\n三" }));
            Assert.That(DialogueTextProcessor.GetSubDialoguesAsync("\n\n\n"), Is.EqualTo(new[] { "" }));
            Assert.That(DialogueTextProcessor.SpeakerEnd("甲：第一行\n第二行"), Is.EqualTo(-1));
            Assert.That(DialogueTextProcessor.SpeakerEnd("没有姓名\n第二行"), Is.EqualTo(-1));
        }

        [Test]
        public void DialogueColorSpansCloseOnBothSidesOfAPageBreak()
        {
            string text = DialogueTextProcessor.GetDisplayText(@"甲：\n一\n\i二\n三\r", "#ABCDEF");
            Assert.That(DialogueTextProcessor.GetSubDialoguesAsync(text), Is.EqualTo(new[]
            {
                "甲：\n一\n<color=#ABCDEF>二</color>", "甲：\n<color=#ABCDEF>三</color>"
            }));
        }

        [TestCase(30)]
        [TestCase(50)]
        [TestCase(60)]
        [TestCase(90)]
        [TestCase(120)]
        public void TimedDialogueUsesVariantDeadlineAfterAccumulatedFrames(int framesPerSecond)
        {
            double elapsed = 0;
            for (int frame = 0; frame < 4 * framesPerSecond; frame++)
                elapsed += 1f / framesPerSecond;

            Assert.That(GameSystems.Dialogue.DialogueManager.ReactionExpired(elapsed),
                Is.EqualTo(GameSystems.Dialogue.DialogueManager.ReactionExpired(4)));
            Assert.That(GameSystems.Dialogue.DialogueManager.ReactionExpired(elapsed - .000001), Is.False);
            Assert.That(GameSystems.Dialogue.DialogueManager.ReactionExpired(elapsed + .000001), Is.True);
        }

        [Test]
        public void TimedDialogueUsesVariantDeadline()
        {
            Assert.That(GameSystems.Dialogue.DialogueManager.ReactionExpired(3.999), Is.False);
#if PAL3
            Assert.That(GameSystems.Dialogue.DialogueManager.ReactionExpired(4), Is.False);
#elif PAL3A
            Assert.That(GameSystems.Dialogue.DialogueManager.ReactionExpired(4), Is.True);
#endif
            Assert.That(GameSystems.Dialogue.DialogueManager.ReactionExpired(4.001), Is.True);
        }
    }
}
