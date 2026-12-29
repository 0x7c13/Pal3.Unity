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
    using Core.DataReader.Mv3;
    using Core.DataReader.Pol;
    using GameSystems.MiniGames;
    using MiniGames;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MiniGamePlayTests : PlayTestBase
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

        private static SkiSession SkiNativeSession(MiniGameScreen screen) => (SkiSession)screen.Tick.Target;

        private static IEnumerator SkiNativeBegin(MiniGameScreen screen)
        {
            Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Instructions));
            yield return Pal3MiniGameSoundsFrame(screen);
            yield return Pal3MiniGameSoundsFrame(screen, .625f);
            Assert.That(SkiNativeSession(screen).State.CanAcceptModal, Is.True);
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
            Assert.That(SkiNativeSession(screen).State.Mode, Is.EqualTo(SkiRoundMode.Running));
            Assert.That(SkiNativeSession(screen).State.Seconds, Is.EqualTo(59));
        }

        private static MiniGameModelStage.Character SkiMotionSkier(MiniGameScreen screen) =>
            (MiniGameModelStage.Character)Field(SkiNativeSession(screen), "_skier");

        private static string SkiMotionMode(MiniGameScreen screen) => Field(SkiNativeSession(screen), "_motion").ToString();

        private static Bounds SkiMotionActorLocal(Mv3File file)
        {
            // Independent resource-header fixture: no Renderer bounds, board or height-based proxy.
            Vector3 low = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 high = new(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            foreach (var mesh in file.Meshes)
            {
                foreach (var raw in new[] { mesh.GameBoxBoundsMin, mesh.GameBoxBoundsMax })
                {
                    Vector3 value = new(-raw.X / 20, raw.Y / 20, raw.Z / 20);
                    low = Vector3.Min(low, value);
                    high = Vector3.Max(high, value);
                }
            }
            var result = new Bounds();
            result.SetMinMax(low, high);
            return result;
        }

        private static Bounds SkiMotionPolLocal(PolFile file)
        {
            Assert.That(file.NodeDescriptions.Length, Is.EqualTo(1));
            Assert.That(file.Meshes.Length, Is.EqualTo(1));
            var mesh = file.Meshes[0];
            var result = new Bounds();
            result.SetMinMax(new Vector3(-mesh.GameBoxBoundsMax.X / 20, mesh.GameBoxBoundsMin.Y / 20, mesh.GameBoxBoundsMin.Z / 20),
                new Vector3(-mesh.GameBoxBoundsMin.X / 20, mesh.GameBoxBoundsMax.Y / 20, mesh.GameBoxBoundsMax.Z / 20));
            return result;
        }

        private static Bounds SkiMotionActorWorld(MiniGameScreen screen)
        {
            var route = (SkiRoute)Field(SkiNativeSession(screen), "_route");
            Bounds local = SkiMotionActorLocal(SkiMotionSkier(screen).Model);
            Vector3 position = route.Sample((float)Field(SkiNativeSession(screen), "_distance"));
            if (SkiMotionMode(screen) == "Jumping")
                position.y = (float)Field(SkiNativeSession(screen), "_jumpWorldY");
            return new Bounds(local.center + position, local.size);
        }

        private static void SkiMotionClearContacts(MiniGameScreen screen)
        {
            // Move the actual installed models to isolate this controlled contract. Do not edit collision caches or outcomes.
            int index = 0;
            foreach (GameObject model in ((GameObject[])Field(SkiNativeSession(screen), "_obstacles"))
                .Concat((GameObject[])Field(SkiNativeSession(screen), "_treasureModels")))
                model.transform.position = new Vector3(10000 + 20 * index++, 10000, 10000);
        }
    }
}
#endif
