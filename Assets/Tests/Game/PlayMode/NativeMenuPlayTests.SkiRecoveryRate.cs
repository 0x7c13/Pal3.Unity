// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using Core.DataReader.Pol;
    using GameSystems.MiniGames;
    using MiniGames;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SkiSessionPostTumbleRecoveryMatchesNativeRateAcrossThirtyAndOneTwentyFps()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            var options = Get<MiniGameHost>().Runtime.Context.Options;
            options.SkiSpeedScale = 1f;
            float[] oneSecondGain = new float[2];
            int[] rates = { 30, 120 };

            for (int run = 0; run < rates.Length; run++)
            {
                int fps = rates[run];
                MiniGameScreen screen = Pal3MiniGameSoundsOpen(true, 412);
                try
                {
                    yield return Pal3MiniGameSoundsReady(screen);
                    yield return SkiNativeBegin(screen);
                    SkiMotionClearContacts(screen);
                    SkiSession session = SkiNativeSession(screen);
                    float baseSpeed = (float)Field(session, "_baseSpeed");
                    var obstacles = (GameObject[])Field(session, "_obstacles");
                    Bounds obstacle = SkiMotionPolLocal(screen.Resources.GetGameResourceFile<PolFile>(
                        @"basedata.cpk\SubGame\Skee\SkeeScene\Obstruct\obstruct0.POL"));
                    Bounds body = SkiMotionActorWorld(screen);
                    obstacles[0].transform.position = body.center - obstacle.center +
                        Vector3.forward * (body.extents.z + obstacle.extents.z - .05f);

                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(SkiMotionMode(screen), Is.EqualTo("Tumbling"));
                    SkiMotionClearContacts(screen);

                    for (int frame = 0; frame < 180 && SkiMotionMode(screen) == "Tumbling"; frame++)
                        yield return Pal3MiniGameSoundsFrame(screen, 1f / 60f);
                    Assert.That(SkiMotionMode(screen), Is.EqualTo("Sliding"));

                    float speedAtRecoveryStart = (float)Field(session, "_speed");
                    Assert.That(speedAtRecoveryStart, Is.LessThan(baseSpeed * .1f));

                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That((float)Field(session, "_speed"), Is.EqualTo(speedAtRecoveryStart),
                        "Zero-delta callback must not add per-render recovery speed.");

                    float step = 1f / fps;
                    for (int frame = 0; frame < fps; frame++)
                        yield return Pal3MiniGameSoundsFrame(screen, step);
                    float afterOneSecond = (float)Field(session, "_speed");
                    oneSecondGain[run] = afterOneSecond - speedAtRecoveryStart;
                    Assert.That(afterOneSecond, Is.LessThan(baseSpeed));
                    Assert.That(oneSecondGain[run], Is.EqualTo(.12f * 46.68f * 46.68f / 20f).Within(.02f),
                        $"One second of real SkiSession recovery at {fps} FPS");

                    for (int frame = 0; frame < fps * 2; frame++)
                        yield return Pal3MiniGameSoundsFrame(screen, step);
                    Assert.That((float)Field(session, "_speed"), Is.EqualTo(baseSpeed).Within(.0001f));
                }
                finally
                {
                    screen.Dispose();
                }
            }

            Assert.That(Math.Abs(oneSecondGain[0] - oneSecondGain[1]), Is.LessThan(.01f),
                "30 FPS and 120 FPS must recover at the same native 46.68 Hz rate.");
            AssertQaAudioMuted();
        }
    }
}
#endif
