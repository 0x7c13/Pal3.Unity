// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using Engine.Core.Abstraction;
    using Newtonsoft.Json;
    using System.Linq;
    using Core.DataReader.Mv3;
    using Core.DataReader.Pol;
    using GameSystems.MiniGames;
    using MiniGames;
    using NUnit.Framework;
    using Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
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

        private static Bounds SkiMotionFirstTreasureLocal(MiniGameScreen screen) => SkiMotionPolLocal(
            screen.Resources.GetGameResourceFile<PolFile>(Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(
                screen.Resources.GetGameItemInfos()[6019].ModelName)));

        private static void SkiMotionClearContacts(MiniGameScreen screen)
        {
            // Move the actual installed models to isolate this controlled contract. Do not edit collision caches or outcomes.
            int index = 0;
            foreach (GameObject model in ((GameObject[])Field(SkiNativeSession(screen), "_obstacles"))
                .Concat((GameObject[])Field(SkiNativeSession(screen), "_treasureModels")))
                model.transform.position = new Vector3(10000 + 20 * index++, 10000, 10000);
        }

        private static void SkiMotionAssertFinishingPoseAndBoard(MiniGameScreen screen)
        {
            var session = SkiNativeSession(screen);
            Assert.That(session.State.Mode == SkiRoundMode.Finishing || session.State.Mode == SkiRoundMode.Result, Is.True);
            var skier = SkiMotionSkier(screen);
            Assert.That(((Mv3ModelRenderer)Field(skier, "_renderer")).RightWeaponVisible, Is.False);
            SkiMotionAssertAttachedBoard(screen, visible: false);
            var route = (SkiRoute)Field(session, "_route");
            float distance = (float)Field(session, "_distance");
            Vector3 forward = (route.Sample(Math.Min(route.Length, distance + 4)) - route.Sample(distance)).normalized;
            if (forward.sqrMagnitude < .1f)
            {
                for (int index = route.Points.Length - 1; index > 0; index--)
                {
                    Vector3 segment = route.Points[index] - route.Points[index - 1];
                    if (segment.sqrMagnitude == 0)
                        continue;
                    forward = segment.normalized;
                    break;
                }
                Assert.That(forward.sqrMagnitude, Is.GreaterThan(.9f));
            }
            float angle = Mathf.Acos(Mathf.Clamp(forward.z, -1, 1)) * Mathf.Rad2Deg;
            if (forward.x > 0)
                angle = 360 - angle;
            Assert.That(Quaternion.Angle(skier.Root.transform.rotation, Quaternion.AngleAxis(90 - angle, Vector3.up)), Is.LessThan(.01));
        }

        private static Renderer[] SkiMotionAssertAttachedBoard(MiniGameScreen screen, bool visible)
        {
            var skier = SkiMotionSkier(screen);
            var renderer = (Mv3ModelRenderer)Field(skier, "_renderer");
            int index = Array.FindIndex(skier.Model.TagNodes, tag => tag.Name.Equals("tag_weapon1", StringComparison.OrdinalIgnoreCase));
            Assert.That(index, Is.GreaterThanOrEqualTo(0), "This positive control must use an action with the actual board attachment, never c01's empty tag list.");
            var tags = (IGameEntity[])Field(renderer, "_tagNodes");
            Assert.That(tags[index], Is.Not.Null);
            var board = tags[index].NativeObject as GameObject;
            Assert.That(board, Is.Not.Null);
            Renderer[] attached = board.GetComponentsInChildren<Renderer>(true);
            Assert.That(attached, Is.Not.Empty);
            Assert.That(attached.All(item => item.enabled == visible), Is.True);
            var meshes = (IGameEntity[])Field(renderer, "_meshEntities");
            Renderer[] body = meshes.Where(entity => entity?.NativeObject is GameObject)
                .SelectMany(entity => ((GameObject)entity.NativeObject).GetComponentsInChildren<Renderer>(true)).Except(attached).ToArray();
            Assert.That(body, Is.Not.Empty);
            Assert.That(body.Any(item => item.enabled), Is.True, "Hiding the board must retain an enabled renderer from the actor's actual mesh entities.");
            return attached;
        }

        private static string SkiMotionVisualState(MiniGameScreen screen)
        {
            var session = SkiNativeSession(screen);
            var skier = SkiMotionSkier(screen);
            var warning = (SkiWarningCamera)Field(session, "_warningCamera");
            return JsonConvert.SerializeObject(new
            {
                mode = session.State.Mode.ToString(),
                motion = SkiMotionMode(screen),
                session.State.Seconds,
                warning.YawOffset,
                warning.Returning,
                distance = (float)Field(session, "_distance"),
                speed = (float)Field(session, "_speed"),
                jump = (float)Field(session, "_jump"),
                ballSpin = (float)Field(session, "_ballSpin"),
                treasureSpin = (float)Field(session, "_treasureSpin"),
                session.State.ExitFadeAlpha,
                action = skier.Action,
                time = skier.PlaybackTime,
                position = new[] { skier.Root.transform.position.x, skier.Root.transform.position.y, skier.Root.transform.position.z },
                rotation = new[] { skier.Root.transform.rotation.x, skier.Root.transform.rotation.y, skier.Root.transform.rotation.z, skier.Root.transform.rotation.w },
                rightWeapon = ((Mv3ModelRenderer)Field(skier, "_renderer")).RightWeaponVisible,
            });
        }

        private static IEnumerator SkiMotionCapture(MiniGameScreen screen, string name)
        {
            Assert.That(Application.isBatchMode, Is.False);
            Assert.That(Application.isFocused, Is.True);
            Assert.That(screen.Canvas.GetComponent<MiniGameDriver>().enabled, Is.False);
            Assert.That(screen.Canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            string state = SkiMotionVisualState(screen);
            // No Advance/Render/Submit is called here. In particular an extra delta0 callback changes camera/ball angles.
            yield return new WaitForEndOfFrame();
            Assert.That(SkiMotionVisualState(screen), Is.EqualTo(state));
            Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(new Vector2Int(1280, 720)));
            object stage = Field(SkiNativeSession(screen), "_stage");
            var image = (RawImage)Field(stage, "_image");
            AppraisalNativeRead((RenderTexture)image.texture, "ski-motion-" + name + "-cached-world", write: true);
            Texture2D actual = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                Assert.That(actual, Is.Not.Null);
                Assert.That(new Vector2Int(actual.width, actual.height), Is.EqualTo(new Vector2Int(1280, 720)));
                string root = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                Assert.That(root, Is.Not.Null.And.Not.Empty);
                string folder = Path.Combine(root, "SkiMotion");
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), actual.EncodeToPNG());
                File.WriteAllText(Path.Combine(folder, name + ".json"), JsonConvert.SerializeObject(new
                {
                    frame = Time.frameCount,
                    actual.width,
                    actual.height,
                    scope = "Actual normal Overlay Screenshot after EOF plus separately read cached world RT; no extra simulation callback or camera/canvas swap",
                    state = JsonConvert.DeserializeObject(state),
                    gameOnlyMuted = true,
                }, Formatting.Indented));
            }
            finally
            {
                if (actual != null)
                    Object.Destroy(actual);
            }
            Assert.That(SkiMotionVisualState(screen), Is.EqualTo(state));
        }

        private sealed class SkiMotionCaptureSize : IDisposable
        {
            private readonly Action _restore;

            internal SkiMotionCaptureSize() => _restore = SetRenderSize(new Vector2Int(1280, 720));

            public void Dispose() => _restore();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SkiMotionWarningCameraUsesThePriorCameraPhaseThenKeepsReturningThroughResultUntilDisposal()
        {
            yield return BootAndEnter();
            using var captureSize = new SkiMotionCaptureSize();
            yield return NaturalRouteFocusGameView();
            using var scope = new Pal3MiniGameSoundScope();
            Get<MiniGameHost>().Runtime.Context.Options.SkiSpeedScale = .01f;
            MiniGameScreen screen = Pal3MiniGameSoundsOpen(true, 412);
            yield return Pal3MiniGameSoundsReady(screen);
            yield return SkiNativeBegin(screen);
            SkiMotionClearContacts(screen);
            var session = SkiNativeSession(screen);
            var route = (SkiRoute)Field(session, "_route");
            var warning = (SkiWarningCamera)Field(session, "_warningCamera");
            object stage = Field(session, "_stage");
            var preview = (global::Pal3.ResourceBrowser.ResourceModelPreview)Field(stage, "_preview");
            var camera = (Camera)Field(preview, "_camera");
            Pal3MiniGameSoundsSetSkiPosition(screen, route.Length / 2);
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(session.State.WarningVisible, Is.True);
            Assert.That(warning.Active, Is.True);
            Assert.That(warning.YawOffset, Is.Zero, "Half-course occurs after the actual camera phase.");
            Vector3 before = camera.transform.forward;
            yield return SkiMotionCapture(screen, "camera-trigger-0");
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(warning.YawOffset, Is.EqualTo(1));
            Assert.That(Vector3.Angle(camera.transform.forward, Quaternion.AngleAxis(1, Vector3.up) * before), Is.LessThan(.01));
            for (int frame = 1; frame < 80; frame++)
                yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(warning.YawOffset, Is.EqualTo(80));
            Assert.That(Vector3.Angle(camera.transform.forward, Quaternion.AngleAxis(80, Vector3.up) * before), Is.LessThan(.01));
            yield return SkiMotionCapture(screen, "camera-hold-80");
            screen.Cancel(); // Legitimate running Cancel enters Finishing, without disposing the warning owner.
            Assert.That(session.State.Mode, Is.EqualTo(SkiRoundMode.Finishing));
            Assert.That(warning.Active, Is.True);
            yield return Pal3MiniGameSoundsFrame(screen, 2.5f);
            yield return Pal3MiniGameSoundsFrame(screen, 103f / 1024); // Integer plateau elapsed2600.
            Assert.That(warning.Returning, Is.False);
            Assert.That(session.State.Mode, Is.EqualTo(SkiRoundMode.Finishing));
            yield return Pal3MiniGameSoundsFrame(screen, 1f / 1024);
            Assert.That(warning.Returning, Is.True);
            Assert.That(warning.YawOffset, Is.EqualTo(80));
            Assert.That(session.State.Mode, Is.EqualTo(SkiRoundMode.Result));
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(warning.YawOffset, Is.EqualTo(79));
            for (int frame = 0; frame < 78; frame++)
                yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(warning.YawOffset, Is.EqualTo(1));
            yield return SkiMotionCapture(screen, "camera-return-1");
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(warning.YawOffset, Is.Zero);
            Assert.That(warning.Active, Is.False);
            screen.Dispose();
            yield return null;
            Assert.That(warning.Begin(), Is.False);
            warning.Tick(5);
            screen.Advance(5, new MiniGameInput());
            Assert.That(warning.YawOffset, Is.Zero);
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SkiMotionRealHeaderCollisionAndLoopOverDriveJumpLandingAndRepeatableObstacleRecovery()
        {
            yield return BootAndEnter();
            using var captureSize = new SkiMotionCaptureSize();
            yield return NaturalRouteFocusGameView();
            using var scope = new Pal3MiniGameSoundScope();
            Get<MiniGameHost>().Runtime.Context.Options.SkiSpeedScale = .01f;
            MiniGameScreen screen = Pal3MiniGameSoundsOpen(true, 412);
            yield return Pal3MiniGameSoundsReady(screen);
            yield return SkiNativeBegin(screen);
            SkiMotionClearContacts(screen);
            var session = SkiNativeSession(screen);
            var skier = SkiMotionSkier(screen);
            Assert.That((float)Field(session, "_height"), Is.EqualTo(76.03804076462984 / 20).Within(.00001));
            Bounds sliding = SkiMotionActorLocal(skier.Model);
            Assert.That(Vector3.Distance(sliding.size, new Vector3(30.174347400665283f, 67.81409361958504f, 50.03039741516113f) / 20), Is.LessThan(.00001));
            Assert.That(skier.Model.AnimationEvents, Is.Empty);
            // Explicit component contract: h03 has no authored events, but a real loop produces OVER once.
            skier.SetAction("h03");
            Assert.That(skier.Model.TotalGameBoxTicks, Is.EqualTo(3041));
            Assert.That(skier.Model.AnimationEvents, Is.Empty);
            skier.SampleNativeLoop(skier.Duration + 1f / 64);
            Assert.That(skier.ConsumeEvent("over"), Is.True);
            Assert.That(skier.ConsumeEvent("over"), Is.False);
            float time = skier.PlaybackTime;
            skier.SetAction("h03");
            Assert.That(skier.PlaybackTime, Is.EqualTo(time));
            skier.SetAction("h02"); // End the isolated component leg before the ordinary Session input leg.
            screen.Primary();
            Assert.That(skier.Action, Is.EqualTo("h02"));
            Assert.That((float)Field(session, "_jump"), Is.Zero);
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(skier.Action, Is.EqualTo("h05"));
            Assert.That(skier.Model.TotalGameBoxTicks, Is.EqualTo(6081));
            Assert.That(skier.Model.AnimationEvents, Is.Empty);
            Assert.That((float)Field(session, "_jump"), Is.Zero, "The request callback begins the jump at its native ground origin.");
            yield return Pal3MiniGameSoundsFrame(screen, 1f / 64);
            Assert.That((float)Field(session, "_jump"), Is.GreaterThan(0));
            yield return SkiMotionCapture(screen, "action-h05-airborne");
            time = skier.PlaybackTime;
            skier.SetAction("h05");
            Assert.That(skier.PlaybackTime, Is.EqualTo(time), "A same-name action must preserve its real animation clock.");
            bool crossed = false;
            for (int frame = 0; frame < 160 && skier.Action != "h04"; frame++)
            {
                bool crossing = skier.Action == "h05" && skier.PlaybackTime + 1f / 64 >= skier.Duration;
                yield return Pal3MiniGameSoundsFrame(screen, 1f / 64);
                crossed |= crossing && skier.Action == "h05";
            }
            Assert.That(crossed, Is.True);
            Assert.That(skier.Action, Is.EqualTo("h04"), "The Session must consume the synthesized completed h05 loop, not wait for a nonexistent MV3 event.");
            Assert.That(skier.Model.AnimationEvents, Is.Empty);
            yield return SkiMotionCapture(screen, "action-h04-after-over");
            Assert.That(SkiMotionMode(screen), Is.EqualTo("Sliding"));
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { SecondaryHeld = true });
            Assert.That(SkiMotionMode(screen), Is.EqualTo("Jumping"));
            bool heldRepeated = false;
            for (int frame = 0; frame < 160 && !heldRepeated; frame++)
            {
                bool descending = (bool)Field(session, "_descending");
                yield return Pal3MiniGameSoundsFrame(screen, 1f / 64, new MiniGameInput { SecondaryHeld = true });
                heldRepeated = descending && !(bool)Field(session, "_descending") && (float)Field(session, "_jumpHeight") == 0 && SkiMotionMode(screen) == "Jumping";
            }
            Assert.That(heldRepeated, Is.True, "Held native right-button input must start a new jump after landing without a fresh Space edge.");
            screen.Dispose();

            screen = Pal3MiniGameSoundsOpen(true, 412);
            yield return Pal3MiniGameSoundsReady(screen);
            yield return SkiNativeBegin(screen);
            SkiMotionClearContacts(screen);
            session = SkiNativeSession(screen);
            skier = SkiMotionSkier(screen);
            var obstacles = (GameObject[])Field(session, "_obstacles");
            Bounds obstacle = SkiMotionPolLocal(screen.Resources.GetGameResourceFile<PolFile>(@"basedata.cpk\SubGame\Skee\SkeeScene\Obstruct\obstruct0.POL"));
            Assert.That(Vector3.Distance(obstacle.size, new Vector3(144.7532501220703f, 29.81915581226349f, 55.072837829589844f) / 20), Is.LessThan(.00001));
            Bounds body = SkiMotionActorWorld(screen);
            obstacles[0].transform.position = body.center - obstacle.center + Vector3.forward * (body.extents.z + obstacle.extents.z - .05f);
            Assert.That(body.Intersects(new Bounds(obstacle.center + obstacles[0].transform.position, obstacle.size)), Is.True);
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(SkiMotionMode(screen), Is.EqualTo("Tumbling"));
            Assert.That(skier.Action, Is.EqualTo("h06"));
            yield return SkiMotionCapture(screen, "action-h06-tumbling");
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
            Assert.That(SkiMotionMode(screen), Is.EqualTo("Tumbling"));
            Assert.That((float)Field(session, "_jump"), Is.Zero);
            float beforeRecovery = (float)Field(session, "_distance");
            yield return Pal3MiniGameSoundsFrame(screen, .125f);
            Assert.That(SkiMotionMode(screen), Is.EqualTo("Sliding"));
            Assert.That((float)Field(session, "_distance") - beforeRecovery, Is.EqualTo(144.7532501220703 / 20 * 2).Within(.001));
            float recoveredDistance = (float)Field(session, "_distance");
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That((float)Field(session, "_distance"), Is.EqualTo(recoveredDistance));
            for (int frame = 0; frame < 100 && Field(session, "_previousMotion").ToString() == "Tumbling"; frame++)
                yield return Pal3MiniGameSoundsFrame(screen, 1f / 64);
            Assert.That(Field(session, "_previousMotion").ToString(), Is.Not.EqualTo("Tumbling"));
            body = SkiMotionActorWorld(screen);
            obstacles[0].transform.position = body.center - obstacle.center;
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(SkiMotionMode(screen), Is.EqualTo("Tumbling"), "The same real obstacle is not permanently suppressed by an old passed-obstacle set.");
            yield return Pal3MiniGameSoundsFrame(screen, .125f);
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { SecondaryHeld = true });
            Assert.That(SkiMotionMode(screen), Is.EqualTo("Jumping"));
            Assert.That(skier.Action, Is.EqualTo("h05"));
            screen.Dispose();
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SkiMotionTimeoutCoastsAndReleasesItsPendingBallWhileCourseAndOldBallContactStopTravel()
        {
            yield return BootAndEnter();
            using var captureSize = new SkiMotionCaptureSize();
            yield return NaturalRouteFocusGameView();
            using var scope = new Pal3MiniGameSoundScope();
            var options = Get<MiniGameHost>().Runtime.Context.Options;
            options.SkiSeconds = .01f; // Accelerates only the UI clock; every accepted sample remains an actual Session Tick.
            options.SkiBallDelay = .3f;
            MiniGameScreen screen = Pal3MiniGameSoundsOpen(true, 412);
            yield return Pal3MiniGameSoundsReady(screen);
            yield return SkiNativeBegin(screen);
            SkiMotionClearContacts(screen);
            var session = SkiNativeSession(screen);
            var route = (SkiRoute)Field(session, "_route");
            Pal3MiniGameSoundsSetSkiPosition(screen, route.Length / 2);
            yield return Pal3MiniGameSoundsFrame(screen);
            for (int sample = 0; sample < 59; sample++)
            {
                yield return Pal3MiniGameSoundsFrame(screen);
                yield return Pal3MiniGameSoundsFrame(screen, 1f / 4096);
            }
            Assert.That(session.State.Seconds, Is.Zero);
            Assert.That(session.State.Mode, Is.EqualTo(SkiRoundMode.Finishing));
            Assert.That(session.State.Success, Is.False);
            Assert.That((bool)Field(session, "_allowPendingBall"), Is.True);
            Assert.That((bool)Field(session, "_stopAtFinish"), Is.False);
            Assert.That(session.State.BallReleased, Is.False);
            float distance = (float)Field(session, "_distance");
            float treasureAngle = (float)Field(session, "_treasureSpin");
            yield return Pal3MiniGameSoundsFrame(screen, .01f);
            Assert.That(Mathf.DeltaAngle(treasureAngle, (float)Field(session, "_treasureSpin")), Is.EqualTo(6 * 46.68f * .01f).Within(.001));
            Assert.That((float)Field(session, "_distance"), Is.GreaterThan(distance));
            SkiMotionAssertFinishingPoseAndBoard(screen);
            yield return Pal3MiniGameSoundsFrame(screen, .3125f);
            Assert.That(session.State.BallReleased, Is.True);
            Assert.That((bool)Field(session, "_ballVisible"), Is.True);
            Assert.That((float)Field(session, "_ballSpin"), Is.EqualTo(16));
            screen.Dispose();

            options.SkiSeconds = 59;
            options.SkiBallDelay = 100;
            screen = Pal3MiniGameSoundsOpen(true, 412);
            yield return Pal3MiniGameSoundsReady(screen);
            yield return SkiNativeBegin(screen);
            SkiMotionClearContacts(screen);
            session = SkiNativeSession(screen);
            Assert.That(SkiMotionSkier(screen).Action, Is.EqualTo("h02"));
            Renderer[] attachedBoard = SkiMotionAssertAttachedBoard(screen, visible: true);
            yield return SkiNativeReachControlledFinish(screen);
            Assert.That(SkiMotionSkier(screen).Action, Is.EqualTo("h02"));
            SkiMotionAssertAttachedBoard(screen, visible: false);
            Assert.That(attachedBoard.All(renderer => renderer != null && !renderer.enabled), Is.True, "The same real h02 attachment has been retired, not a new no-tag c01 empty set.");
            Assert.That(session.State.ExitFadeAlpha, Is.LessThan(.01f));
            yield return SkiMotionCapture(screen, "finish-h02-board-hidden-low-fade");
            Assert.That((bool)Field(session, "_stopAtFinish"), Is.True);
            distance = (float)Field(session, "_distance");
            yield return Pal3MiniGameSoundsFrame(screen, .125f);
            Assert.That((float)Field(session, "_distance"), Is.EqualTo(distance));
            Assert.That(session.State.Success, Is.True);
            SkiMotionAssertFinishingPoseAndBoard(screen);
            screen.Dispose();

            options.SkiBallDelay = 0;
            options.SkiBallSpeedScale = .01f;
            screen = Pal3MiniGameSoundsOpen(true, 412);
            yield return Pal3MiniGameSoundsReady(screen);
            yield return SkiNativeBegin(screen);
            SkiMotionClearContacts(screen);
            session = SkiNativeSession(screen);
            route = (SkiRoute)Field(session, "_route");
            Pal3MiniGameSoundsSetSkiPosition(screen, route.Length / 2);
            yield return Pal3MiniGameSoundsFrame(screen);
            yield return Pal3MiniGameSoundsFrame(screen);
            yield return Pal3MiniGameSoundsFrame(screen, 1f / 512);
            Assert.That(session.State.BallReleased, Is.True);
            Assert.That((bool)Field(session, "_ballVisible"), Is.True);
            Assert.That(session.State.Mode, Is.EqualTo(SkiRoundMode.Running), "A newly released object-phase ball cannot collide in the already completed slider phase.");
            float ball = (float)Field(session, "_ballDistance");
            distance = (float)Field(session, "_distance");
            Assert.That(Math.Abs(distance - ball), Is.LessThan((float)Field(session, "_ballRadius")));
            float treasureSpin = (float)Field(session, "_treasureSpin");
            Assert.That((float)Field(session, "_ballSpin"), Is.EqualTo(16));
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(session.State.Mode, Is.EqualTo(SkiRoundMode.Finishing));
            Assert.That(session.State.Success, Is.False);
            Assert.That((bool)Field(session, "_stopAtFinish"), Is.True);
            Assert.That((float)Field(session, "_ballSpin"), Is.EqualTo(32), "Native ball roll advances16 per callback even at delta0.");
            Assert.That((float)Field(session, "_treasureSpin"), Is.EqualTo(treasureSpin));
            yield return Pal3MiniGameSoundsFrame(screen, .125f);
            Assert.That((float)Field(session, "_distance"), Is.EqualTo(distance));
            SkiMotionAssertFinishingPoseAndBoard(screen);
            screen.Dispose();
            AssertQaAudioMuted();
        }
    }
}
#endif
