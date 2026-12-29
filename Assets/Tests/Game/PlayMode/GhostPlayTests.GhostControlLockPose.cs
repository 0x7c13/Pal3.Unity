// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class GhostPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GhostNativeControlLockRejectsMovementAnimationAndRotationThenResumes()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            GhostFixtureStartAndPark(round, GhostMechanicsFreePoint(round));
            Call(round, "SetNativeFramePlayerYaw", 725f);
            Vector3 position = (Vector3)Field(round, "_position");
            Vector3 aim = (Vector3)Field(round, "_aim");
            Call(round, "SetNativeFrameInput", false);

            yield return TitleGhostFrame(round, .02f, new MiniGameInput { Direction = Vector2.right, Rotate = true });

            Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(position));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(725f));
            Assert.That((Vector3)Field(round, "_aim"), Is.EqualTo(aim));
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));

            Call(round, "SetNativeFrameInput", true);
            yield return TitleGhostFrame(round, .02f, new MiniGameInput { Rotate = true });
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(635f));

            Call(round, "SetNativeFramePlayerActive", false);
            aim = (Vector3)Field(round, "_aim");
            yield return TitleGhostFrame(round, .02f, new MiniGameInput { Direction = Vector2.right, Rotate = true });
            Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(position));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(635f));
            Assert.That((Vector3)Field(round, "_aim"), Is.EqualTo(aim));
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));
            Call(round, "SetNativeFramePlayerActive", true);

            Call(round, "Finish", false);
            yield return TitleGhostFrame(round, .02f, new MiniGameInput { Direction = Vector2.right, Rotate = true });
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(635f));
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));
            AssertQaAudioMuted();
        }
    }
}
#endif
