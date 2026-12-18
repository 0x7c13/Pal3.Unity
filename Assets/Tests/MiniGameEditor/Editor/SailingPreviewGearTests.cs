// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.MiniGameEditor.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Game.MiniGames;
    using MiniGames;
    using NUnit.Framework;
    using UnityEngine.UI;

    public sealed class SailingPreviewGearTests
    {
        private static string DataRoot
        {
            get
            {
                string root = Environment.GetEnvironmentVariable("PAL3_TEST_DATA_ROOT");
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                    Assert.Ignore("Set PAL3_TEST_DATA_ROOT to run native-resource tests.");
                return root;
            }
        }

        [Test, Category("LocalGameData")]
        public void SailingPreviewRestartsGentleSteeringAfterInputIsCleared()
        {
            using var session = new MiniGameEditorSession(DataRoot, 936, MiniGameKind.Sailing,
                new MiniGameOptions { UseFixedSeed = true });
            var round = (SailingPreviewSession)session.Screen.Tick.Target;
            session.Advance(0f, default);
            session.Advance(0f, default);

            var turn = new MiniGameInput { Direction = UnityEngine.Vector2.left };
            for (int i = 0; i < 7; i++)
                session.Advance(1f / 60f, turn);
            float before = round.State.SideSpeed;
            Assert.That(before, Is.GreaterThan(.5f));
            session.Screen.ClearHeldInputs();
            session.Advance(1f / 60f, turn);
            Assert.That(round.State.SideSpeed - before, Is.EqualTo(.058f * 1.96f * .7f).Within(.0001f));
        }

        [Test, Category("LocalGameData")]
        public void SailingPreviewSeparatesUnshiftedNativeSpeedFromManualGears()
        {
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo gearField = typeof(SailingPreviewSession).GetField("_gear", members);
            MethodInfo loadMethod = typeof(SailingPreviewSession).GetMethod("Load", members);

            using var session = new MiniGameEditorSession(DataRoot, 936, MiniGameKind.Sailing,
                new MiniGameOptions { UseFixedSeed = true });
            var round = (SailingPreviewSession)session.Screen.Tick.Target;

            // Ready the manual screen.
            session.Advance(0f, default);
            session.Advance(0f, default);

            Assert.That(gearField.GetValue(round), Is.Null);
            Assert.That(round.State.Speed, Is.EqualTo(2.26f));
            Assert.That(round.State.TargetSpeed, Is.EqualTo(2.26f));
            Assert.That(session.Screen.Status.text, Does.Contain("原速"));
            Assert.That(session.Screen.Status.text, Does.Not.Contain("挡位 2"));

            // Relative Up while unshifted keeps native 2.26 without reverse slowdown.
            session.Advance(0f, new MiniGameInput { Next = true });
            Assert.That(gearField.GetValue(round), Is.Null);
            Assert.That(round.State.TargetSpeed, Is.EqualTo(2.26f));
            Assert.That(session.Screen.Status.text, Does.Contain("原速"));

            // Relative Down while unshifted selects top manual gear 3 (1.6).
            session.Advance(0f, new MiniGameInput { Previous = true });
            Assert.That(gearField.GetValue(round), Is.EqualTo(3));
            Assert.That(round.State.TargetSpeed, Is.EqualTo(1.6f));
            Assert.That(session.Screen.Status.text, Does.Contain("挡位 4"));

            // Subsequent relative Down/Up traverse the four manual gears cleanly.
            session.Advance(0f, new MiniGameInput { Previous = true });
            Assert.That(gearField.GetValue(round), Is.EqualTo(2));
            Assert.That(round.State.TargetSpeed, Is.EqualTo(1.26f));

            session.Advance(0f, new MiniGameInput { Previous = true });
            Assert.That(gearField.GetValue(round), Is.EqualTo(1));
            Assert.That(round.State.TargetSpeed, Is.EqualTo(0.68f));

            session.Advance(0f, new MiniGameInput { Previous = true });
            Assert.That(gearField.GetValue(round), Is.EqualTo(0));
            Assert.That(round.State.TargetSpeed, Is.EqualTo(0.28f));

            session.Advance(0f, new MiniGameInput { Next = true });
            Assert.That(gearField.GetValue(round), Is.EqualTo(1));
            Assert.That(round.State.TargetSpeed, Is.EqualTo(0.68f));

            // Reloading resets to unshifted initial state, and clicking "中速" directly applies 0.68.
            loadMethod.Invoke(round, new object[] { 1 });
            session.Advance(0f, default);
            Assert.That(gearField.GetValue(round), Is.Null);
            Assert.That(round.State.TargetSpeed, Is.EqualTo(2.26f));
            Assert.That(session.Screen.Status.text, Does.Contain("原速"));

            Button medium = session.Screen.Root.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "中速");
            medium.onClick.Invoke();
            session.Advance(0f, default);
            Assert.That(gearField.GetValue(round), Is.EqualTo(1));
            Assert.That(round.State.TargetSpeed, Is.EqualTo(0.68f));
            Assert.That(session.Screen.Status.text, Does.Contain("挡位 2"));
        }
    }
}
#endif
