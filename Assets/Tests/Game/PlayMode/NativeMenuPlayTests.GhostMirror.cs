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
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using global::Pal3.ResourceBrowser;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class GhostMirrorStateScope : IDisposable
        {
            private readonly GhostHuntFrameShadowState _state;
            private readonly FieldInfo[] _fields;
            private readonly object[] _values;

            internal GhostMirrorStateScope()
            {
                _state = Get<MiniGameHost>().Runtime.Context.GhostFrameShadow;
                _fields = typeof(GhostHuntFrameShadowState).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                    .Where(field => field.Name.EndsWith("k__BackingField", StringComparison.Ordinal)).ToArray();
                Assert.That(_fields.Length, Is.EqualTo(9), "Test cleanup captures every shared state field, not a product reset.");
                _values = _fields.Select(field => field.GetValue(_state)).ToArray();
            }

            public void Dispose()
            {
                for (int index = 0; index < _fields.Length; index++)
                    _fields[index].SetValue(_state, _values[index]);
            }
        }

        private static GhostHuntFrameShadowState GhostMirrorState(GhostHuntRound round) =>
            (GhostHuntFrameShadowState)Field(round, "_frameShadow");

        private static GameBoxVector3[] GhostMirrorQuad(GhostHuntFrameShadowState state) =>
            new[] { state.Point0, state.Point1, state.Point2, state.Point3 };

        private static IEnumerator GhostMirrorPurchase(GhostHuntRound round, int count)
        {
            // Inventory setup isolates the fixture; all paid additions use the real shop button.
            GhostPropsSetStock(4, 0);
            ((Button)Field(round, "_mode")).onClick.Invoke();
            yield return GhostPropsSelect(round, 4);
            int money = Get<InventoryManager>().GetTotalMoney();
            for (int purchase = 0; purchase < count; purchase++)
                ((Button)Field(round, "_buy")).onClick.Invoke();
            Assert.That(GhostPropsStock(4), Is.EqualTo(count));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money - count * 800));
        }

        private static IEnumerator GhostMirrorUse(GhostHuntRound round)
        {
            int stock = GhostPropsStock(4);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true, Secondary = true });
            Assert.That(GhostPropsStock(4), Is.EqualTo(stock - 1), "Two input edges in one callback consume one mirror.");
            Assert.That(GhostMirrorState(round).Active, Is.True);
            Assert.That((float)Field(round, "_mirror"), Is.EqualTo(2.5f));
        }

        private static void GhostMirrorAssertMesh(GhostHuntRound round)
        {
            MiniGameModelStage stage = GhostMechanicsStage(round);
            var root = (GameObject)Field(stage, "_nativeFrameShadowRoot");
            var mesh = (Mesh)Field(stage, "_nativeFrameShadowMesh");
            var renderer = (MeshRenderer)Field(stage, "_nativeFrameShadowRenderer");
            Assert.That(root, Is.Not.Null);
            Assert.That(renderer.enabled, Is.EqualTo(GhostMirrorState(round).Active));
            Assert.That(root.transform.IsChildOf(GhostRecoveryPlayer(round).Root.transform), Is.False);
            Assert.That(renderer.sharedMaterial, Is.SameAs(Field(stage, "_nativeFrameShadowMaterial")));
            Assert.That(renderer.sharedMaterial.shader.name, Is.EqualTo("Pal3/Effect"));
            CollectionAssert.AreEqual(new[] { 0, 1, 3, 3, 1, 2 }, mesh.triangles);
            CollectionAssert.AreEqual(new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up }, mesh.uv);
            GameBoxVector3[] quad = GhostMirrorQuad(GhostMirrorState(round));
            Vector3[] vertices = mesh.vertices;
            Assert.That(vertices.Length, Is.EqualTo(4));
            for (int index = 0; index < 4; index++)
                Assert.That(Vector3.Distance(root.transform.TransformPoint(vertices[index]), quad[index].ToUnityPosition()),
                    Is.LessThan(.00001f), "Uploaded world-space corner " + index);
        }

        private static Color32[] GhostMirrorReadRender(RenderTexture target, string captureName)
        {
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                string directory = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                if (string.IsNullOrEmpty(directory))
                    directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../../workspace/GhostMirrorCaptures"));
                directory = Path.Combine(directory, "ghost-mirror");
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(Path.Combine(directory, captureName + ".png"), image.EncodeToPNG());
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                MiniGameScreen.DestroyOwned(image);
            }
        }

        private static int GhostMirrorPixelDifference(Color32[] first, Color32[] second)
        {
            Assert.That(second.Length, Is.EqualTo(first.Length));
            int different = 0;
            for (int index = 0; index < first.Length; index++)
            {
                Color32 left = first[index];
                Color32 right = second[index];
                if (Math.Abs(left.r - right.r) > 2 || Math.Abs(left.g - right.g) > 2 || Math.Abs(left.b - right.b) > 2)
                    different++;
            }
            return different;
        }

        private static void GhostMirrorAssertTextureSlots(GhostHuntRound round)
        {
            MiniGameModelStage stage = GhostMechanicsStage(round);
            var textures = (ITexture2D[])Field(stage, "_nativeFrameShadowTextures");
            var paths = (string[])Field(stage, "_nativeFrameShadowRequestedPaths");
            Assert.That(textures.Length, Is.EqualTo(8));
            Assert.That(paths.Length, Is.EqualTo(8));
            Assert.That(textures[0], Is.Null, "Missing original slot0 stays0; frame8 cannot replace it.");
            var fileSystem = GhostScreen(round).Resources.Catalog.FileSystem;
            Assert.That(fileSystem.FileExists(@"basedata.cpk\ui\cg_FrameShadow\0.tga"), Is.False);
            Assert.That(fileSystem.FileExists(@"basedata.cpk\ui\cg_FrameShadow\0.dds"), Is.False);
            for (int frame = 0; frame < 8; frame++)
            {
                Assert.That(paths[frame], Is.EqualTo(@"ui\cg_FrameShadow\" + frame + ".tga"));
                if (frame == 0)
                    continue;
                byte[] raw = fileSystem.ReadAllBytes(@"basedata.cpk\" + paths[frame]);
                Assert.That(raw[2], Is.EqualTo(2));
                Assert.That(raw[16], Is.EqualTo(32));
                Assert.That(raw[17] & 0x30, Is.Zero, "Original bottom-origin, left-to-right rows.");
                var texture = textures[frame].NativeObject as Texture2D;
                Assert.That(texture, Is.Not.Null);
                int width = BitConverter.ToUInt16(raw, 12);
                int height = BitConverter.ToUInt16(raw, 14);
                Assert.That(texture.width, Is.EqualTo(width));
                Assert.That(texture.height, Is.EqualTo(height));
                Assert.That(width * height, Is.GreaterThan(1));
                var expected = new Color32[width * height];
                for (int pixel = 0; pixel < expected.Length; pixel++)
                {
                    int offset = 18 + raw[0] + pixel * 4;
                    expected[pixel] = new Color32(raw[offset + 2], raw[offset + 1], raw[offset], raw[offset + 3]);
                }
                CollectionAssert.AreEqual(expected, texture.GetPixels32(), "Actual installed BGRA rows, slot " + frame);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMirrorPurchasedUseDrawsOriginalFramesAndARealVisibleQuad()
        {
            yield return BootAndEnter();
            using var sharedState = new GhostMirrorStateScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost();
            yield return ReadyTitleGhost(round);
            yield return GhostMirrorPurchase(round, 1);
            yield return GhostPropsStart(round); // Real Start; park the actual bank before its first H callback.
            Call(round, "SetNativePlayerYaw", 0f, false); // Controlled orientation gives an independent geometric oracle.
            yield return TitleGhostFrame(round);
            MiniGameContext context = GhostScreen(round).Context;
            Action<string> previousSound = context.PlaySound;
            var sounds = new List<string>();
            context.PlaySound = sounds.Add; // Dispatch spy, never audio playback.
            try
            {
                uint crt = NativeType17Random.State;
                uint custom = NativeBattleRandom.State;
                uint calls = NativeBattleRandom.CallCount;
                float entryAccumulator = GhostMirrorState(round).Accumulator;
                yield return GhostMirrorUse(round);
                CollectionAssert.AreEqual(new[] { "wd048" }, sounds);
                Assert.That(NativeType17Random.State, Is.EqualTo(crt));
                Assert.That(NativeBattleRandom.State, Is.EqualTo(custom));
                Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(calls));
                Assert.That(GhostPropsStates(round).Count, Is.Zero, "Mirror creates no DJ05 prop or Life draw.");
                Assert.That(GhostPropsModels(round).Count, Is.Zero);
                GhostHuntFrameShadowState state = GhostMirrorState(round);
                Assert.That(state.FrameCount, Is.EqualTo(8));
                Assert.That(state.Rate, Is.EqualTo(10));
                int firstFrame = entryAccumulator > .1d ? 1 : 0;
                Assert.That(state.FrameIndex, Is.EqualTo(firstFrame), "Use preserves the process accumulator; F also runs at delta0.");
                GhostMirrorAssertTextureSlots(round);
                GhostMirrorAssertMesh(round);
                MiniGameModelStage stage = GhostMechanicsStage(round);
                var material = (Material)Field(stage, "_nativeFrameShadowMaterial");
                var mesh = (Mesh)Field(stage, "_nativeFrameShadowMesh");
                if (firstFrame == 0)
                {
                    Assert.That(material.mainTexture, Is.Null);
                    Assert.That(mesh.colors.All(color => color.a == 0f), Is.True,
                        "Explicit Unity missing-slot compatibility keeps the submitted quad transparent.");
                }
                yield return TitleGhostFrame(round, .125f);
                Assert.That(state.FrameIndex, Is.EqualTo(firstFrame + 1));
                var textures = (ITexture2D[])Field(stage, "_nativeFrameShadowTextures");
                Assert.That(material.mainTexture, Is.SameAs(textures[state.FrameIndex].NativeObject));
                Assert.That(mesh.colors.All(color => color == Color.white), Is.True);
                float scale = GhostRecoveryPlayer(round).Root.transform.localScale.x;
                Assert.That((float)Field(round, "_nativePlayerAiRadius"), Is.EqualTo(15.251343f).Within(.00001f));
                float half = 15.251343f * 2.5f * scale;
                GameBoxVector3 center = GhostPosePlayer(round).Render;
                // Yaw0: forward +Z, Cross(forward,up) is -X. This sign distinguishes the old mirrored basis.
                var expected = new[]
                {
                    center + new GameBoxVector3(half, 1, -half), center + new GameBoxVector3(-half, 1, -half),
                    center + new GameBoxVector3(-half, 1, half), center + new GameBoxVector3(half, 1, half)
                };
                for (int corner = 0; corner < 4; corner++)
                    Assert.That(Vector3.Distance(GhostMirrorQuad(state)[corner].ToUnityPosition(), expected[corner].ToUnityPosition()),
                        Is.LessThan(.00001f), "Independent standing quad, corner " + corner);
                GhostMirrorAssertMesh(round);

                var preview = (ResourceModelPreview)Field(stage, "_preview");
                var renderer = (MeshRenderer)Field(stage, "_nativeFrameShadowRenderer");
                Color32[] hidden;
                Color32[] visible;
                try
                {
                    // Same callback, frozen actor/model/camera: only the actual mirror renderer differs.
                    renderer.enabled = false;
                    hidden = GhostMirrorReadRender(preview.RenderIsolated(960, 540), "frame1-hidden-control");
                    renderer.enabled = true;
                    visible = GhostMirrorReadRender(preview.RenderIsolated(960, 540), "frame1-visible");
                }
                finally
                {
                    renderer.enabled = true;
                }
                Assert.That(GhostMirrorPixelDifference(hidden, visible), Is.GreaterThanOrEqualTo(8),
                    "The installed textured quad must actually change the real RenderTexture, not merely Active/enabled.");
                AssertQaAudioMuted();
            }
            finally
            {
                context.PlaySound = previousSound;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMirrorRepeatedUseKeepsItsCacheAndStrictZeroTimerDraw()
        {
            yield return BootAndEnter();
            using var sharedState = new GhostMirrorStateScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost();
            yield return ReadyTitleGhost(round);
            yield return GhostMirrorPurchase(round, 3);
            yield return GhostPropsStart(round);
            yield return GhostMirrorUse(round);
            yield return TitleGhostFrame(round, .125f);
            yield return TitleGhostFrame(round, .03125f);
            GhostHuntFrameShadowState state = GhostMirrorState(round);
            GameBoxVector3[] cached = GhostMirrorQuad(state);
            Vector3 position = GhostPosePlayer(round).Logical.ToUnityPosition();
            float oldRenderX = GhostPosePlayer(round).Render.X;
            try
            {
                round.SetNativeFramePlayerActive(false); // Actual query gate, with a different actual pose to make failure observable.
                Call(round, "SetPlayerNativePosition", position + Vector3.right);
                yield return TitleGhostFrame(round);
                CollectionAssert.AreEqual(cached, GhostMirrorQuad(state));
                Assert.That(GhostPosePlayer(round).Render.X, Is.Not.EqualTo(oldRenderX));
                GhostMirrorAssertMesh(round); // Failed query still submits the previous quad.
            }
            finally
            {
                round.SetNativeFramePlayerActive(true);
                Call(round, "SetPlayerNativePosition", position);
            }
            yield return TitleGhostFrame(round);
            int index = state.FrameIndex;
            float accumulator = state.Accumulator;
            cached = GhostMirrorQuad(state);
            yield return GhostMirrorUse(round);
            Assert.That(state.FrameIndex, Is.EqualTo(index));
            Assert.That(state.Accumulator, Is.EqualTo(accumulator));
            CollectionAssert.AreEqual(cached, GhostMirrorQuad(state));
            yield return TitleGhostFrame(round, 2.5f);
            Assert.That((float)Field(round, "_mirror"), Is.Zero);
            Assert.That(state.Active, Is.True, "Exact timer0 does not execute strict-negative Disable.");
            Assert.That(state.FrameIndex, Is.EqualTo((index + 1) % 8), "One callback advances at most one frame, not25.");
            int atZero = state.FrameIndex;
            accumulator = state.Accumulator;
            yield return TitleGhostFrame(round, .125f);
            Assert.That(state.FrameIndex, Is.EqualTo(atZero));
            Assert.That(state.Accumulator, Is.EqualTo(accumulator));
            GhostMirrorAssertMesh(round);
            yield return GhostMirrorUse(round);
            yield return TitleGhostFrame(round, 2.625f);
            Assert.That((float)Field(round, "_mirror"), Is.Zero);
            Assert.That(state.Active, Is.False);
            Assert.That(state.FrameIndex, Is.Zero);
            Assert.That(state.FrameCount, Is.EqualTo(8));
            Assert.That(((MeshRenderer)Field(GhostMechanicsStage(round), "_nativeFrameShadowRenderer")).enabled, Is.False);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMirrorRetryAndNewHostRetainOnlySharedAccumulatorAndQuad()
        {
            yield return BootAndEnter();
            using var sharedState = new GhostMirrorStateScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost();
            yield return ReadyTitleGhost(round);
            yield return GhostMirrorPurchase(round, 3);
            yield return GhostPropsStart(round);
            yield return GhostMirrorUse(round);
            yield return TitleGhostFrame(round, .125f);
            yield return TitleGhostFrame(round, .03125f);
            GhostHuntFrameShadowState state = GhostMirrorState(round);
            var oldStart = (Action<float>)Field(round, "_nativeMirrorStart");
            var oldMesh = (Mesh)Field(GhostMechanicsStage(round), "_nativeFrameShadowMesh");
            GhostMechanicsSet(round, "_hp", 0); // Controlled loss; the actual result UI must perform Retry/Begin.
            yield return TitleGhostFrame(round);
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice));
            yield return ArmTitleGhostChoice(round);
            float accumulator = state.Accumulator;
            GameBoxVector3[] cached = GhostMirrorQuad(state);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Assert.That(state.Active, Is.False);
            Assert.That(state.FrameCount, Is.Zero);
            Assert.That(state.FrameIndex, Is.Zero);
            Assert.That(state.Accumulator, Is.EqualTo(accumulator));
            CollectionAssert.AreEqual(cached, GhostMirrorQuad(state));
            Assert.That(Field(GhostMechanicsStage(round), "_nativeFrameShadowMesh"), Is.Null);
            oldStart(2.5f); // Retained old-generation request cannot recreate resources after Retry.
            Assert.That(state.Active, Is.False);
            yield return null;
            Assert.That(oldMesh == null, Is.True, "Deferred Unity geometry disposal has completed.");
            yield return GhostPropsStart(round);
            yield return GhostPropsSelect(round, 4);
            yield return GhostMirrorUse(round);
            yield return TitleGhostFrame(round, .125f);
            yield return TitleGhostFrame(round, .03125f);
            oldStart = (Action<float>)Field(round, "_nativeMirrorStart");
            MiniGameModelStage oldStage = GhostMechanicsStage(round);
            oldMesh = (Mesh)Field(oldStage, "_nativeFrameShadowMesh");
            accumulator = state.Accumulator;
            cached = GhostMirrorQuad(state);
            GhostScreen(round).Dispose();
            Assert.That(state.Active, Is.False);
            Assert.That(state.FrameCount, Is.Zero);
            Assert.That(state.Accumulator, Is.EqualTo(accumulator));
            CollectionAssert.AreEqual(cached, GhostMirrorQuad(state));
            Assert.That(Field(oldStage, "_nativeFrameShadowTextures"), Is.Null);
            yield return null;
            Assert.That(oldMesh == null, Is.True);

            round = OpenTitleGhost();
            yield return ReadyTitleGhost(round);
            Assert.That(GhostMirrorState(round), Is.SameAs(state), "One runtime context owns the cross-host scratch.");
            Assert.That(state.Accumulator, Is.EqualTo(accumulator));
            CollectionAssert.AreEqual(cached, GhostMirrorQuad(state));
            oldStart(2.5f); // A disposed screen cannot write the new host's shared state or resources.
            Assert.That(state.Active, Is.False);
            Assert.That(Field(GhostMechanicsStage(round), "_nativeFrameShadowRoot"), Is.Null);
            yield return GhostPropsStart(round);
            yield return GhostPropsSelect(round, 4);
            yield return GhostMirrorUse(round);
            Assert.That(Field(GhostMechanicsStage(round), "_nativeFrameShadowMesh"), Is.Not.Null);
            AssertQaAudioMuted();
        }

        private static void GhostMirrorAssertCurrentPoseAndVisiblePixels(GhostHuntRound round, string captureName)
        {
            GhostHuntFrameShadowState state = GhostMirrorState(round);
            Assert.That(state.Active, Is.True);
            Assert.That(state.FrameIndex, Is.InRange(1, 7), "This observation requires a real loaded frame, not missing0 compatibility.");
            GameBoxVector3[] quad = GhostMirrorQuad(state);
            Vector3 center = (quad[0].ToUnityPosition() + quad[1].ToUnityPosition() +
                quad[2].ToUnityPosition() + quad[3].ToUnityPosition()) * .25f;
            Vector3 expected = GhostPosePlayer(round).Render.ToUnityPosition() + Vector3.up * .05f;
            Assert.That(Vector3.Distance(center, expected), Is.LessThan(.00001f),
                "A successful query centers the actual cached quad on current render pose plus1GB, not the issue pose.");
            Assert.That(Vector3.Distance(GhostRecoveryPlayer(round).Root.transform.position,
                GhostPosePlayer(round).Render.ToUnityPosition()), Is.LessThan(.00001f));
            GhostMirrorAssertMesh(round);
            MiniGameModelStage stage = GhostMechanicsStage(round);
            var mesh = (Mesh)Field(stage, "_nativeFrameShadowMesh");
            var material = (Material)Field(stage, "_nativeFrameShadowMaterial");
            var textures = (ITexture2D[])Field(stage, "_nativeFrameShadowTextures");
            CollectionAssert.AreEqual(new[] { Color.white, Color.white, Color.white, Color.white }, mesh.colors,
                "Loaded mirror vertices keep alpha1 even when the actor's actual renderer opacity is below1.");
            Assert.That(material.mainTexture, Is.SameAs(textures[state.FrameIndex].NativeObject));
            var preview = (ResourceModelPreview)Field(stage, "_preview");
            var renderer = (MeshRenderer)Field(stage, "_nativeFrameShadowRenderer");
            Assert.That(renderer.enabled, Is.True);
            bool wasEnabled = renderer.enabled;
            Color32[] withoutMirror;
            Color32[] withMirror;
            try
            {
                // Same callback: camera, hurt/model samples, recovery alpha and every other renderer stay fixed.
                renderer.enabled = false;
                withoutMirror = GhostMirrorReadRender(preview.RenderIsolated(960, 540), captureName + "-hidden-control");
                renderer.enabled = true;
                withMirror = GhostMirrorReadRender(preview.RenderIsolated(960, 540), captureName + "-visible");
            }
            finally
            {
                renderer.enabled = wasEnabled;
            }
            Assert.That(GhostMirrorPixelDifference(withoutMirror, withMirror), Is.GreaterThanOrEqualTo(8),
                captureName + ": the real loaded mirror changes actual RenderTexture RGB pixels.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMirrorRealMovementTurnAndRecoveryFadeKeepTheLoadedQuadVisible()
        {
            yield return BootAndEnter();
            using var sharedState = new GhostMirrorStateScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost();
            yield return ReadyTitleGhost(round);
            MiniGameContext context = GhostScreen(round).Context;
            Action<string> previousSound = context.PlaySound;
            var requestedSounds = new List<string>();
            context.PlaySound = requestedSounds.Add; // Visual test dispatch spy; no audible or missing-we05 asset claim.
            try
            {
                yield return GhostMirrorPurchase(round, 1);
                yield return GhostPropsStart(round); // Actual Start creates the bank; controlled Park isolates mirror observations from AI.
                yield return GhostMirrorUse(round);
                yield return TitleGhostFrame(round, .125f); // Real F advances out of missing0 without forcing the frame or timer.
                GhostHuntFrameShadowState state = GhostMirrorState(round);
                GameBoxVector3 oldRender = GhostPosePlayer(round).Render;
                GameBoxVector3[] oldQuad = GhostMirrorQuad(state);
                Vector3 position = GhostPosePlayer(round).Logical.ToUnityPosition();
                Vector2[] choices = { Vector2.right, Vector2.up, Vector2.left, Vector2.down };
                // Select a legal nearby input direction using the installed real NAV and the production admission predicate.
                // No NAV/owner/height injection, and no position setter is used for the measured movement.
                Vector2 direction = choices.First(value => (bool)Call(round, "Walkable",
                    position + new Vector3(value.x, 0, value.y) * .125f));
                yield return TitleGhostFrame(round, .0125f, new MiniGameInput { Direction = direction });
                Vector3 displacement = GhostPosePlayer(round).Render.ToUnityPosition() - oldRender.ToUnityPosition();
                Assert.That(new Vector2(displacement.x, displacement.z).magnitude, Is.GreaterThan(.01f),
                    "The input must actually move the player; a blocked/no-op leg cannot satisfy this test.");
                Vector3 oldCenter = (oldQuad[0].ToUnityPosition() + oldQuad[1].ToUnityPosition() +
                    oldQuad[2].ToUnityPosition() + oldQuad[3].ToUnityPosition()) * .25f;
                GameBoxVector3[] movedQuad = GhostMirrorQuad(state);
                Vector3 movedCenter = (movedQuad[0].ToUnityPosition() + movedQuad[1].ToUnityPosition() +
                    movedQuad[2].ToUnityPosition() + movedQuad[3].ToUnityPosition()) * .25f;
                Assert.That(Vector3.Distance(movedCenter - oldCenter, displacement), Is.LessThan(.00002f),
                    "Successful queries follow actual movement including a changed terrain render height.");
                GhostMirrorAssertCurrentPoseAndVisiblePixels(round, "motion-after-direction-input");

                Vector3 edgeBefore = (movedQuad[1].ToUnityPosition() - movedQuad[0].ToUnityPosition()).normalized;
                float yawBefore = (float)Field(round, "_nativePlayerYaw");
                Vector3 renderBeforeTurn = GhostPosePlayer(round).Render.ToUnityPosition();
                yield return TitleGhostFrame(round, input: new MiniGameInput { Rotate = true });
                Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(yawBefore - 90f));
                Assert.That(Vector3.Distance(GhostPosePlayer(round).Render.ToUnityPosition(), renderBeforeTurn), Is.LessThan(.00001f));
                GameBoxVector3[] turnedQuad = GhostMirrorQuad(state);
                Vector3 edgeAfter = (turnedQuad[1].ToUnityPosition() - turnedQuad[0].ToUnityPosition()).normalized;
                Assert.That(Vector3.Distance(edgeAfter, Quaternion.AngleAxis(90f, Vector3.up) * edgeBefore), Is.LessThan(.0001f),
                    "Actual Rotate input changes corner order by a quarter-turn; an axis-aligned square's unchanged extent is insufficient.");
                GhostMirrorAssertCurrentPoseAndVisiblePixels(round, "motion-after-rotate-input");

                object boss = GhostMechanicsList(round, "_ghosts")[0];
                Assert.That((int)Field(boss, "Type"), Is.Zero);
                GhostHuntRecovery recovery = GhostRecoveryOwner(round);
                Assert.That(recovery.Player.Protected, Is.False);
                int health = (int)Field(round, "_hp");
                Assert.That(health, Is.GreaterThan(12));
                // Controlled entry into the real contact body, using the real Start-created Boss.
                // Parking intentionally bypasses natural AI/collision discovery; no recovery alpha/bank/timer is injected.
                Assert.That((bool)Call(round, "TryGhostPlayerContact", boss), Is.True);
                Assert.That((int)Field(round, "_hp"), Is.EqualTo(health - 12));
                Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("z05"));
                Assert.That(recovery.Boss.FlashActive, Is.True);
                yield return TitleGhostFrame(round, .03125f); // Actual C: alpha1 -16/32 = .5, before H sampling and mirror rendering.
                float opacity = GhostRecoveryOpacity(GhostRecoveryPlayer(round));
                Assert.That(opacity, Is.EqualTo(.5f).Within(.00001f));
                Assert.That(opacity, Is.LessThan(1f).And.GreaterThan(0f));
                Assert.That(recovery.Player.LastOpacity, Is.EqualTo(opacity));
                Assert.That(GhostRecoveryVisible(GhostRecoveryPlayer(round)), Is.True);
                Assert.That((bool)Field(round, "_nativePlayerActorEnabled"), Is.True);
                Assert.That((float)Field(round, "_mirror"), Is.GreaterThan(0f));
                GhostMirrorAssertCurrentPoseAndVisiblePixels(round, "motion-after-real-contact-half-opacity");
                Assert.That(GhostPropsStock(4), Is.Zero);
                Assert.That(GhostPropsStates(round).Count, Is.Zero);
                AssertQaAudioMuted();
            }
            finally
            {
                context.PlaySound = previousSound;
            }
        }
    }
}
#endif
