// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using NUnit.Framework;

    public sealed class TimedDialogueTests
    {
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
