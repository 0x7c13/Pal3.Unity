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

    }
}
#endif
