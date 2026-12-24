// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Command.Extensions;
    using Engine.Extensions;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Camera = UnityEngine.Camera;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    public sealed partial class NativeMenuPlayTests
    {
        private static GhostHuntBossEmoteOwner GhostEmoteOwner(GhostHuntRound round) =>
            (GhostHuntBossEmoteOwner)Field(round, "_bossEmote");

        private static IList GhostEmoteSlots(GhostHuntBossEmoteOwner owner) => (IList)Field(owner, "_slots");

        private static GhostHuntEmoteClock GhostEmoteClock(object slot) => (GhostHuntEmoteClock)Field(slot, "Clock");

        private static RawImage GhostEmoteImage(object slot) => (RawImage)Field(slot, "Image");

        private static bool GhostEmoteVisible(object slot) => (bool)Field(slot, "Visible");

        private static object GhostEmoteBoss(GhostHuntRound round) => GhostMechanicsList(round, "_ghosts").Cast<object>()
            .Single(ghost => (int)Field(ghost, "Type") == 0);

        private static void GhostEmoteCheckAtPlayer(GhostHuntRound round, object ghost)
        {
            // Controlled real actor-tail callback, not a naturally played AI
            // collision. Actual cached pose, native rect, prop and FX stay live.
            Call(round, "SetGhostNativePosition", ghost, (Vector3)Field(round, "_position"));
            Call(round, "CheckNativeBearTrap", ghost);
        }

        private static void GhostEmoteAssertFrameRowsAndMesh(RawImage image, byte[] tga, int frame)
        {
            var texture = image.texture as Texture2D;
            Assert.That(texture, Is.Not.Null);
            Assert.That(texture.width, Is.EqualTo(512));
            Assert.That(texture.height, Is.EqualTo(64));
            Assert.That(texture.isReadable, Is.True, "Screen.Picture uses the real readable Sprite texture path.");
            Assert.That(image.uvRect.x, Is.EqualTo(frame * 70f / 512f));
            Assert.That(image.uvRect.y, Is.Zero);
            Assert.That(image.uvRect.width, Is.EqualTo(70f / 512f));
            Assert.That(image.uvRect.height, Is.EqualTo(42f / 64f));
            using var mesh = new VertexHelper();
            MethodInfo populate = typeof(RawImage).GetMethod("OnPopulateMesh", BindingFlags.NonPublic | BindingFlags.Instance,
                binder: null, types: new[] { typeof(VertexHelper) }, modifiers: null);
            Assert.That(populate, Is.Not.Null);
            populate.Invoke(image, new object[] { mesh });
            Assert.That(mesh.currentVertCount, Is.EqualTo(4));
            UIVertex bottom = default, top = default, topRight = default, bottomRight = default;
            mesh.PopulateUIVertex(ref bottom, 0);
            mesh.PopulateUIVertex(ref top, 1);
            mesh.PopulateUIVertex(ref topRight, 2);
            mesh.PopulateUIVertex(ref bottomRight, 3);
            Assert.That(bottom.position.y, Is.LessThan(top.position.y));
            Assert.That(bottom.uv0.y, Is.Zero);
            Assert.That(top.uv0.y, Is.EqualTo(42f / 64f), "Native quad bottom->v0/top->v42/64; do not add a vertical flip.");
            Assert.That(bottom.uv0.x, Is.EqualTo(frame * 70f / 512f));
            Assert.That(top.uv0.x, Is.EqualTo(bottom.uv0.x));
            Assert.That(topRight.uv0.x, Is.EqualTo((frame + 1) * 70f / 512f));
            Assert.That(bottomRight.uv0.x, Is.EqualTo(topRight.uv0.x));
            Assert.That(topRight.uv0.y, Is.EqualTo(42f / 64f));
            Assert.That(bottomRight.uv0.y, Is.Zero);
            Assert.That(topRight.position.x - top.position.x, Is.EqualTo(70f));
            Assert.That(bottomRight.position.x - bottom.position.x, Is.EqualTo(70f));
            Assert.That(top.position.y - bottom.position.y, Is.EqualTo(42f));
            Assert.That(topRight.position.y - bottomRight.position.y, Is.EqualTo(42f));
            Assert.That(topRight.position.y, Is.EqualTo(top.position.y));
            Assert.That(bottomRight.position.y, Is.EqualTo(bottom.position.y));
            Color32[] pixels = texture.GetPixels32();
            int start = 18 + tga[0];
            bool found = false;
            for (int rawY = 0; rawY < 21 && !found; rawY++)
                for (int rawX = frame * 70; rawX < (frame + 1) * 70; rawX++)
                {
                    int index = rawY * 512 + rawX;
                    int opposite = (41 - rawY) * 512 + rawX;
                    byte alpha = tga[start + index * 4 + 3];
                    byte flippedAlpha = tga[start + opposite * 4 + 3];
                    if (alpha == 0 || alpha == flippedAlpha)
                        continue;
                    Assert.That(pixels[index].r, Is.EqualTo(tga[start + index * 4 + 2]));
                    Assert.That(pixels[index].g, Is.EqualTo(tga[start + index * 4 + 1]));
                    Assert.That(pixels[index].b, Is.EqualTo(tga[start + index * 4]));
                    Assert.That(pixels[index].a, Is.EqualTo(alpha));
                    Assert.That(pixels[opposite].a, Is.EqualTo(flippedAlpha));
                    Assert.That(pixels[index].a, Is.Not.EqualTo(pixels[opposite].a),
                        "Actual asymmetric raw rows distinguish orientation, beyond checking that some alpha was cropped.");
                    found = true;
                    break;
                }
            Assert.That(found, Is.True, "Every installed frame has an asymmetric bottom/top pixel pair.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteRealBossBearGuardLoadsTheNativeStripAndSchedulesWe05BeforeWd047()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            var owner = GhostEmoteOwner(round);
            IList slots = GhostEmoteSlots(owner);
            Assert.That(slots.Count, Is.EqualTo(6));
            Assert.That(slots.Cast<object>().Any(GhostEmoteVisible), Is.False);
            object boss = GhostEmoteBoss(round);
            object normal = GhostRecoveryNormal(round);
            Action<string> previous = GhostScreen(round).Context.PlaySound;
            var sounds = new List<string>();
            GhostScreen(round).Context.PlaySound = sounds.Add; // dispatch spy only, never unmute or play a sample
            try
            {
                GhostPropsSetStock(3, 4);
                yield return GhostPropsSelect(round, 3);
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                GhostEmoteCheckAtPlayer(round, normal);
                Assert.That(sounds.Contains("we05"), Is.False, "An ordinary ghost bear hit has no Boss emote.");
                Assert.That(slots.Cast<object>().Any(GhostEmoteVisible), Is.False);
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                GhostMechanicsSet(round, "_hp", 0); // synchronous guard probe; restore before an outcome callback
                GhostEmoteCheckAtPlayer(round, boss);
                Assert.That(sounds.Contains("we05"), Is.False, "The original guard reads playerHP, not BossHP.");
                Assert.That(slots.Cast<object>().Any(GhostEmoteVisible), Is.False);
                GhostMechanicsSet(round, "_hp", 5000);
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                sounds.Clear();
                int playerHealth = (int)Field(round, "_hp");
                int bossHealth = (int)Field(round, "_bossHp");
                GhostEmoteCheckAtPlayer(round, boss);
                Assert.That((int)Field(round, "_hp"), Is.EqualTo(playerHealth));
                Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(bossHealth));
                Assert.That(GhostAiStateOf(boss).TrapRemaining, Is.EqualTo(5f));
                Assert.That((bool)Field(round, "_fixedControls"), Is.False);
                Assert.That(sounds.Count(name => name == "we05"), Is.EqualTo(1));
                Assert.That(sounds.Count(name => name == "wd047"), Is.EqualTo(1));
                Assert.That(sounds.IndexOf("we05"), Is.LessThan(sounds.IndexOf("wd047")));
                Assert.That(GhostMechanicsEffects(GhostMechanicsStage(round)).Values.Cast<Effect.Runtime.EffectPlayer>()
                    .Any(effect => (int)Field(effect, "_groupId") == 426), Is.True);
                object slot = slots[0];
                Assert.That(GhostEmoteVisible(slot), Is.True);
                Assert.That(GhostEmoteClock(slot).Frame, Is.Zero);
                Assert.That((int)Field(owner, "_headRequest"), Is.EqualTo(1));
                Assert.That(GhostEmoteImage(slot).enabled, Is.False);
                yield return TitleGhostFrame(round);
                Assert.That((int)Field(owner, "_headRequest"), Is.EqualTo(2), "Actual Stage.Render captures the requested head after UI polling.");
                Assert.That(GhostEmoteImage(slot).enabled, Is.False);
                yield return TitleGhostFrame(round);
                Assert.That(GhostEmoteImage(slot).enabled, Is.True);
                var root = GhostScreen(round).Root;
                var marker = (RectTransform)Field(round, "_bossMarker");
                Assert.That(marker.gameObject.activeSelf, Is.True);
                var labelBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(root, marker);
                var dizzyBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(root, GhostEmoteImage(slot).rectTransform);
                Assert.That(labelBounds.Intersects(dizzyBounds), Is.False, "The boss label and pointer must leave the dizzy animation visible.");
                byte[] tga = GhostScreen(round).Resources.Catalog.FileSystem.ReadAllBytes(@"basedata.cpk\ui\EMOTE\EM_11.tga");
                Assert.That(tga[2], Is.EqualTo(2));
                Assert.That(tga[16], Is.EqualTo(32));
                Assert.That(tga[17], Is.EqualTo(8), "Actual asset is bottom-origin, eight alpha bits.");
                Assert.That(BitConverter.ToUInt16(tga, 12), Is.EqualTo(512));
                Assert.That(BitConverter.ToUInt16(tga, 14), Is.EqualTo(64));
                Texture first = GhostEmoteImage(slot).texture;
                Assert.That(slots.Cast<object>().All(value => ReferenceEquals(GhostEmoteImage(value).texture, first)), Is.True);
                for (int frame = 0; frame < 6; frame++)
                {
                    if (frame > 0)
                        yield return TitleGhostFrame(round, .21f);
                    Assert.That(GhostEmoteClock(slot).Frame, Is.EqualTo(frame));
                    GhostEmoteAssertFrameRowsAndMesh(GhostEmoteImage(slot), tga, frame);
                }
                // A real new bear, then a synchronous controlled HP probe. Do
                // not let outcome processing run while the Boss HP is zero.
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                sounds.Clear();
                int livingBossHealth = (int)Field(round, "_bossHp");
                Assert.That((int)Field(round, "_hp"), Is.GreaterThan(0));
                GhostMechanicsSet(round, "_bossHp", 0);
                try
                {
                    GhostEmoteCheckAtPlayer(round, boss);
                    Assert.That((int)Field(round, "_bossHp"), Is.Zero);
                    Assert.That(sounds.Count(name => name == "we05"), Is.EqualTo(1),
                        "Native guard reads positive player HP even when Boss HP is zero.");
                    Assert.That(sounds.Count(name => name == "wd047"), Is.EqualTo(1));
                    Assert.That(sounds.IndexOf("we05"), Is.LessThan(sounds.IndexOf("wd047")));
                    Assert.That(GhostEmoteVisible(slots[1]), Is.True);
                    Assert.That(GhostEmoteClock(slots[1]).Frame, Is.Zero);
                    Assert.That((int)Field(owner, "_headRequest"), Is.EqualTo(1));
                }
                finally
                {
                    GhostMechanicsSet(round, "_bossHp", livingBossHealth);
                }
                AssertQaAudioMuted();
            }
            finally
            {
                GhostScreen(round).Context.PlaySound = previous;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteSixSlotsOverflowAndOlderParentCompletionClearTheSharedHeadRequest()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            var owner = GhostEmoteOwner(round);
            IList slots = GhostEmoteSlots(owner);
            // Controlled repeated presentation requests on the actual bound
            // owner, not six naturally played bear collisions or fake slots.
            for (int count = 0; count < 6; count++)
                owner.ShowBossDizzy();
            Assert.That(slots.Cast<object>().Count(GhostEmoteVisible), Is.EqualTo(6));
            yield return TitleGhostFrame(round, .21f);
            Assert.That(slots.Cast<object>().All(slot => GhostEmoteClock(slot).Frame == 1), Is.True);
            owner.ShowBossDizzy();
            Assert.That(GhostEmoteClock(slots[0]).Frame, Is.Zero, "All slots busy reuses allocation zero.");
            Assert.That(slots.Cast<object>().Skip(1).All(slot => GhostEmoteClock(slot).Frame == 1), Is.True);
            for (int count = 0; count < 17; count++)
                yield return TitleGhostFrame(round, .21f);
            Assert.That(GhostEmoteClock(slots[0]).LoopsPassed, Is.EqualTo(2));
            Assert.That(slots.Cast<object>().Skip(1).All(slot => GhostEmoteClock(slot).LoopsPassed == 3), Is.True);
            Assert.That(slots.Cast<object>().Count(GhostEmoteVisible), Is.EqualTo(6));
            yield return TitleGhostFrame(round);
            Assert.That(slots.Cast<object>().Count(GhostEmoteVisible), Is.EqualTo(1));
            Assert.That(GhostEmoteVisible(slots[0]), Is.True);
            Assert.That(GhostEmoteImage(slots[0]).enabled, Is.False,
                "Native reverse UI order completes slots5..1 before reused slot0 publishes in this same callback.");
            Assert.That((int)Field(owner, "_headRequest"), Is.Zero,
                "An older completed slot clears the same actor flag even while allocation zero still runs.");
            yield return TitleGhostFrame(round);
            Assert.That(GhostEmoteVisible(slots[0]), Is.True);
            Assert.That(GhostEmoteImage(slots[0]).enabled, Is.False);
            Assert.That(GhostEmoteClock(slots[0]).LoopsPassed, Is.EqualTo(2));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteTwoSlotsPublishNewerOneBeforeOlderCompletionClearsTheSharedFlag()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            var owner = GhostEmoteOwner(round);
            IList slots = GhostEmoteSlots(owner);
            owner.ShowBossDizzy(); // controlled requests on the actual bound owner
            for (int count = 0; count < 17; count++)
            {
                yield return TitleGhostFrame(round, .21f);
            }
            Assert.That(GhostEmoteClock(slots[0]).LoopsPassed, Is.EqualTo(2));
            Assert.That(GhostEmoteClock(slots[0]).Frame, Is.EqualTo(5));
            owner.ShowBossDizzy();
            Assert.That(GhostEmoteVisible(slots[1]), Is.True);
            yield return TitleGhostFrame(round, .21f);
            Assert.That(GhostEmoteClock(slots[0]).LoopsPassed, Is.EqualTo(3));
            Assert.That(GhostEmoteVisible(slots[0]), Is.True,
                "Child completes after its parent poll, so its allocation survives to the next callback.");
            Assert.That(GhostEmoteClock(slots[1]).Frame, Is.EqualTo(1));
            Assert.That((int)Field(owner, "_headRequest"), Is.EqualTo(2));
            yield return TitleGhostFrame(round);
            Assert.That(GhostEmoteVisible(slots[0]), Is.False);
            Assert.That(GhostEmoteVisible(slots[1]), Is.True);
            Assert.That((int)Field(owner, "_headRequest"), Is.Zero);
            Assert.That(GhostEmoteImage(slots[1]).enabled, Is.True,
                "Native slot1 publishes before slot0 clears the shared flag, the reverse of overflow reuse.");
            yield return TitleGhostFrame(round);
            Assert.That(GhostEmoteVisible(slots[1]), Is.True);
            Assert.That(GhostEmoteImage(slots[1]).enabled, Is.False);
            Assert.That(GhostEmoteClock(slots[1]).Frame, Is.EqualTo(1));
            AssertQaAudioMuted();
        }

        // This controlled presentation callback uses the REAL stage camera and
        // owner, not a projection fake or a natural Boss movement claim. The
        // product supplies inclusive near/far acceptance and the Board-sized
        // mask; neither is installed or replaced by this fixture.
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteActualCameraDepthAndBoardMaskClipWithoutStoppingTheClock()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            var owner = GhostEmoteOwner(round);
            owner.ShowBossDizzy();
            yield return TitleGhostFrame(round);
            yield return TitleGhostFrame(round);
            object slot = GhostEmoteSlots(owner)[0];
            RawImage image = GhostEmoteImage(slot);
            Assert.That(image.enabled, Is.True);
            var preview = Field(GhostMechanicsStage(round), "_preview");
            var camera = (Camera)Field(preview, "_camera");
            Assert.That(camera.orthographic, Is.False);
            Vector3 oldPosition = camera.transform.position;
            Quaternion oldRotation = camera.transform.rotation;
            float oldNear = camera.nearClipPlane;
            float oldFar = camera.farClipPlane;
            var oldHead = (GameBoxVector3)Field(owner, "_cachedHead");
            try
            {
                camera.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                camera.nearClipPlane = 1f;
                camera.farClipPlane = 16f;
                // Center, identity view, and exact binary depths avoid blaming
                // an equality failure on a nativeGB/Unity roundtrip.
                float[] depths = { 1f, 16f, .5f, 32f, -1f, 0f, 2f };
                bool[] visible = { true, true, false, false, false, false, true };
                for (int index = 0; index < depths.Length; index++)
                {
                    GameBoxVector3 point = new Vector3(0f, 0f, depths[index]).ToGameBoxPosition();
                    point.Y -= 1f; // owner adds the original UI+1GB before projecting
                    GhostMechanicsSet(owner, "_cachedHead", point);
                    owner.AdvanceUi(.21f);
                    Assert.That(image.enabled, Is.EqualTo(visible[index]), "camera depth=" + depths[index]);
                    Assert.That(GhostEmoteVisible(slot), Is.True);
                    Assert.That(GhostEmoteClock(slot).LoopsPassed, Is.EqualTo((index + 1) / 6));
                    Assert.That(GhostEmoteClock(slot).Frame, Is.EqualTo((index + 1) % 6),
                        "Off-depth drawing suppression must not stop or free the live child clock.");
                }

                RectTransform board = GhostScreen(round).Board;
                RectMask2D mask = image.GetComponentInParent<RectMask2D>();
                Assert.That(mask, Is.Not.Null, "Use the product Board mask, never add one in the test.");
                Assert.That(mask.isActiveAndEnabled, Is.True);
                Assert.That(GhostEmoteSlots(owner).Cast<object>().All(value =>
                    GhostEmoteImage(value).GetComponentInParent<RectMask2D>() == mask), Is.True);
                Canvas.ForceUpdateCanvases();
                mask.PerformClipping();
                var boardCorners = new Vector3[4];
                var maskCorners = new Vector3[4];
                board.GetWorldCorners(boardCorners);
                mask.rectTransform.GetWorldCorners(maskCorners);
                for (int index = 0; index < 4; index++)
                {
                    Assert.That(Vector3.Distance(boardCorners[index], maskCorners[index]), Is.LessThan(.001f),
                        "Clip must match the actual scene Board, not its surrounding HUD or the full Canvas.");
                }

                Vector3 partial = camera.ViewportToWorldPoint(new Vector3(1f - 10f / board.rect.width, .5f, 2f));
                GameBoxVector3 partialHead = partial.ToGameBoxPosition();
                partialHead.Y -= 1f;
                GhostMechanicsSet(owner, "_cachedHead", partialHead);
                owner.AdvanceUi(0f);
                Canvas.ForceUpdateCanvases();
                mask.PerformClipping();
                Assert.That(image.enabled, Is.True, "A front-facing partially off-edge quad must remain admitted.");
                Assert.That(image.canvasRenderer.hasRectClipping, Is.True);
                Assert.That(image.canvasRenderer.cull, Is.False, "Partial clipping must not hide the entire image.");
                var imageCorners = new Vector3[4];
                image.rectTransform.GetWorldCorners(imageCorners);
                Assert.That(board.InverseTransformPoint(imageCorners[0]).x, Is.LessThan(board.rect.xMax));
                Assert.That(board.InverseTransformPoint(imageCorners[2]).x, Is.GreaterThan(board.rect.xMax),
                    "The real quad straddles the clip edge; it has not been clamped inside the scene.");

                Vector3 outside = camera.ViewportToWorldPoint(new Vector3(1f + 71f / board.rect.width, .5f, 2f));
                GameBoxVector3 outsideHead = outside.ToGameBoxPosition();
                outsideHead.Y -= 1f;
                GhostMechanicsSet(owner, "_cachedHead", outsideHead);
                owner.AdvanceUi(0f);
                Canvas.ForceUpdateCanvases();
                mask.PerformClipping();
                Assert.That(image.enabled, Is.True, "XY outside is handled by the actual mask, not a point-only admission gate.");
                Assert.That(image.canvasRenderer.hasRectClipping, Is.True);
                Assert.That(image.canvasRenderer.cull, Is.True, "A wholly off-Board quad cannot bleed onto HUD controls.");
                Assert.That(GhostEmoteVisible(slot), Is.True);
                AssertQaAudioMuted();
            }
            finally
            {
                camera.transform.SetPositionAndRotation(oldPosition, oldRotation);
                camera.nearClipPlane = oldNear;
                camera.farClipPlane = oldFar;
                GhostMechanicsSet(owner, "_cachedHead", oldHead);
                owner.AdvanceUi(0f);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteEighteenStrictChildAdvancesNeedAnotherParentPollEvenDuringFailureResult()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            var owner = GhostEmoteOwner(round);
            owner.ShowBossDizzy();
            object slot = GhostEmoteSlots(owner)[0];
            var clock = GhostEmoteClock(slot);
            yield return TitleGhostFrame(round);
            Assert.That(clock.Frame, Is.Zero);
            yield return TitleGhostFrame(round, .2f);
            Assert.That(clock.Frame, Is.EqualTo(1), "Single .2 is greater than the original unrounded1/5 threshold.");
            yield return TitleGhostFrame(round, 4f);
            Assert.That(clock.Frame, Is.EqualTo(2), "One huge callback advances only one child frame and drops excess time.");
            Assert.That(clock.Past, Is.Zero);
            GhostMechanicsSet(round, "_hp", 0); // controlled loss through the actual next outcome check
            for (int advances = 3; advances <= 18; advances++)
            {
                yield return TitleGhostFrame(round, .21f);
                Assert.That((bool)Field(round, "_finished"), Is.True);
                Assert.That((bool)Field(round, "_won"), Is.False);
                Assert.That(clock.LoopsPassed, Is.EqualTo(advances / 6));
                Assert.That(clock.Frame, Is.EqualTo(advances == 18 ? 5 : advances % 6));
                Assert.That(GhostEmoteVisible(slot), Is.True);
            }
            Assert.That(clock.LoopsPassed, Is.EqualTo(3));
            yield return TitleGhostFrame(round);
            Assert.That(GhostEmoteVisible(slot), Is.False);
            Assert.That(GhostEmoteImage(slot).enabled, Is.False);
            Assert.That((int)Field(owner, "_headRequest"), Is.Zero);
            Assert.That(GhostScreen(round).IsOpen, Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteDisabledActorDefersHeadCacheButCurrentRealActionBoundsDriveTheNextRender()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            object boss = GhostEmoteBoss(round);
            var recovery = GhostRecoveryActor(boss);
            MiniGameModelStage.Character model = GhostRecoveryModel(boss);
            var owner = GhostEmoteOwner(round);
            recovery.ActorEnabled = false;
            MiniGameModelStage.SetVisible(model.Root, false);
            GameBoxVector3 before = (GameBoxVector3)Field(owner, "_cachedHead");
            owner.ShowBossDizzy();
            object slot = GhostEmoteSlots(owner)[0];
            yield return TitleGhostFrame(round, .21f);
            Assert.That(GhostEmoteClock(slot).Frame, Is.EqualTo(1));
            Assert.That((int)Field(owner, "_headRequest"), Is.EqualTo(1));
            Assert.That((GameBoxVector3)Field(owner, "_cachedHead"), Is.EqualTo(before));
            Assert.That(GhostEmoteImage(slot).enabled, Is.False);
            recovery.ActorEnabled = true;
            MiniGameModelStage.SetVisible(model.Root, true);
            yield return TitleGhostFrame(round);
            Assert.That((int)Field(owner, "_headRequest"), Is.EqualTo(2));
            Assert.That(model.Model.TagNodes.Length, Is.Zero);
            float initialHeight = model.Model.Meshes.Max(mesh => mesh.GameBoxBoundsMax.Y) -
                model.Model.Meshes.Min(mesh => mesh.GameBoxBoundsMin.Y);
            GameBoxVector3 render = GhostPoseActor(boss).Render;
            Assert.That(((GameBoxVector3)Field(owner, "_cachedHead")).Y, Is.EqualTo(render.Y + initialHeight));
            model.SetAction("z17", restart: true); // installed GH04 action, controlled presentation change
            Assert.That(model.Model.TagNodes.Length, Is.Zero);
            float nextHeight = model.Model.Meshes.Max(mesh => mesh.GameBoxBoundsMax.Y) -
                model.Model.Meshes.Min(mesh => mesh.GameBoxBoundsMin.Y);
            Assert.That(Math.Abs(nextHeight - initialHeight), Is.GreaterThan(10f));
            yield return TitleGhostFrame(round);
            var head = (GameBoxVector3)Field(owner, "_cachedHead");
            Assert.That(head.Y, Is.EqualTo(render.Y + nextHeight));
            Assert.That(head.X, Is.EqualTo(render.X));
            Assert.That(head.Z, Is.EqualTo(render.Z));
            yield return TitleGhostFrame(round);
            var projected = head;
            projected.Y += 1f;
            GhostMechanicsStage(round).Project(projected.ToUnityPosition(), out Vector2 viewport);
            Vector2 size = GhostScreen(round).Board.sizeDelta;
            int y = (int)((.5f - viewport.y) * size.y);
            Assert.That(GhostEmoteImage(slot).rectTransform.anchoredPosition.y, Is.EqualTo(size.y * .5f - y + 21f),
                "UI adds1GB after the cached head, independently of the actor Render+2GB offset.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteBeginPreservesOldSlotClocksWhileResetDisposesThemAndRejectsLateOwnerUpdates()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            var owner = GhostEmoteOwner(round);
            object oldBoss = GhostEmoteBoss(round);
            owner.ShowBossDizzy();
            IList slots = GhostEmoteSlots(owner);
            object oldSlot = slots[0];
            yield return TitleGhostFrame(round, .21f);
            Assert.That(GhostEmoteClock(oldSlot).Frame, Is.EqualTo(1));
            Call(round, "Begin", 1);
            Assert.That(GhostEmoteOwner(round), Is.SameAs(owner));
            Assert.That(Field(owner, "_boss"), Is.Null);
            Assert.That((int)Field(owner, "_headRequest"), Is.Zero);
            Assert.That(GhostEmoteVisible(oldSlot), Is.True);
            Assert.That(GhostEmoteClock(oldSlot).Frame, Is.EqualTo(1));
            yield return TitleGhostFrame(round, .21f);
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Assert.That(GhostEmoteClock(oldSlot).Frame, Is.EqualTo(2), "Editing does not reset or pause the old global UI slot.");
            Assert.That(GhostEmoteImage(oldSlot).enabled, Is.False);
            yield return GhostPropsStart(round);
            object newBoss = GhostEmoteBoss(round);
            Assert.That(newBoss, Is.Not.SameAs(oldBoss));
            Assert.That(Field(owner, "_boss"), Is.SameAs(GhostRecoveryModel(newBoss)));
            Assert.That(GhostEmoteVisible(oldSlot), Is.True);
            owner.ShowBossDizzy();
            Assert.That(GhostEmoteVisible(slots[1]), Is.True, "The old visible slot remains allocated after actual Start rebinding.");
            Texture texture = GhostEmoteImage(oldSlot).texture;
            RawImage[] oldImages = slots.Cast<object>().Select(GhostEmoteImage).ToArray();
            int oldFrame = GhostEmoteClock(oldSlot).Frame;
            MiniGameScreen oldScreen = GhostScreen(round);
            GameScene oldWorld = Get<SceneManager>().GetCurrentScene();
            Assert.That(oldWorld, Is.Not.Null);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(oldScreen.IsOpen, Is.False);
            Assert.That((bool)Field(owner, "_disposed"), Is.True);
            owner.AdvanceUi(1000f);
            owner.CaptureAfterActorRender();
            Assert.That(GhostEmoteClock(oldSlot).Frame, Is.EqualTo(oldFrame));
            Assert.Throws<ObjectDisposedException>(() => owner.ShowBossDizzy());
            yield return null;
            Assert.That(oldImages.All(image => image == null), Is.True);
            Assert.That(texture == null, Is.True, "Screen owns the one shared texture and releases it on Reset.");
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null, "Reset disposes the admitted world as well as the mini-game.");
            GameScene newWorld = SceneStorageLoad("q01", "n04");
            Assert.That(newWorld, Is.Not.Null.And.SameAs(Get<SceneManager>().GetCurrentScene()).And.Not.SameAs(oldWorld));
            Assert.That(newWorld.GetActorGameEntity(0).IsNullOrDisposed(), Is.False);
            GhostHuntRound next = OpenTitleGhost(0);
            yield return ReadyTitleGhost(next);
            var newOwner = GhostEmoteOwner(next);
            Assert.That(newOwner, Is.Not.SameAs(owner));
            oldScreen.Advance(1000f, default);
            owner.AdvanceUi(1000f);
            owner.CaptureAfterActorRender();
            Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(next)));
            Assert.That(GhostEmoteSlots(newOwner).Cast<object>().Any(GhostEmoteVisible), Is.False);
            Assert.That((int)Field(newOwner, "_headRequest"), Is.Zero);
            AssertQaAudioMuted();
        }
    }
}
#endif
