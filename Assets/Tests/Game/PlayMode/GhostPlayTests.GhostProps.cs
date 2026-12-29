// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Command.Extensions;
    using Effect.Runtime;
    using Engine.Extensions;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    public sealed partial class GhostPlayTests : PlayTestBase
    {
        private static IList GhostPropsStates(GhostHuntRound round) => (IList)Field(round, "_nativePropStates");

        private static IDictionary GhostPropsModels(GhostHuntRound round) => (IDictionary)Field(round, "_nativePropModels");

        private static GameObject GhostPropsModel(GhostHuntRound round, GhostHuntPropState state) =>
            (GameObject)Field(GhostPropsModels(round)[state], "Model");

        private static void GhostPropsAssertModel(GhostHuntRound round, GhostHuntPropState state, string name)
        {
            object record = GhostPropsModels(round)[state];
            Assert.That(Field(record, "Native"), Is.SameAs(state));
            Assert.That((int)Field(record, "Generation"), Is.EqualTo((int)Field(round, "_nativePropGeneration")));
            GameObject model = GhostPropsModel(round, state);
            Assert.That(model, Is.Not.Null);
            Assert.That(model.name.ToUpperInvariant(), Does.Contain(name));
            Assert.That(model.GetComponentsInChildren<MeshFilter>(true).Any(mesh => mesh.sharedMesh != null), Is.True,
                "A real installed POL mesh is owned by the stage, not a label or a substitute test model.");
            Assert.That(model.transform.position, Is.EqualTo(new Vector3(-state.Position.X, state.Position.Y, state.Position.Z) / 20f));
        }

        private static int GhostPropsStock(int slot) => Get<InventoryManager>().GetAllItems()
            .Where(item => item.Key == 6701 + slot).Select(item => item.Value).DefaultIfEmpty(0).Single();

        private static void GhostPropsSetStock(int slot, int amount)
        {
            Assert.That(Get<InventoryManager>().TryApplyInventoryChanges(
                new Dictionary<int, long> { [6701 + slot] = amount - GhostPropsStock(slot) }), Is.True);
        }

        private static IEnumerator GhostPropsStart(GhostHuntRound round)
        {
            Vector3 point = GhostMechanicsFreePoint(round);
            yield return null;
            GhostFixtureStartAndPark(round, point);
            Call(round, "SetPlayerNativePosition", point);
            yield return TitleGhostFrame(round);
            Assert.That((bool)Field(round, "_editing"), Is.False);
            Assert.That((bool)Field(round, "_fixedControls"), Is.False);
        }

        private static IEnumerator GhostPropsSelect(GhostHuntRound round, int slot)
        {
            for (int step = 0; step < 5 && (int)Field(round, "_prop") != slot; step++)
                yield return TitleGhostFrame(round, input: new MiniGameInput { Next = true });
            Assert.That((int)Field(round, "_prop"), Is.EqualTo(slot));
        }

        private static Vector2 GhostPropsPointer(GhostHuntRound round, Vector2 ndc)
        {
            var image = (UnityEngine.UIElements.Image)Field(GhostMechanicsStage(round), "_image");
            Rect rect = image.worldBound;
            Vector2 point = (rect.center + Vector2.Scale(new Vector2(ndc.x, -ndc.y) * .5f, rect.size)) * GhostScreen(round).Hud.Scale;
            return new Vector2(point.x, Screen.height - point.y);
        }

        private static Vector2 GhostPropsBoardPoint(GhostHuntRound round, Vector2 ndc)
        {
            MiniGameScreen screen = GhostScreen(round);
            Vector2 point = GhostPropsPointer(round, ndc);
            Vector2 local = new Vector2(point.x, Screen.height - point.y) / screen.Hud.Scale - screen.Board.worldBound.center;
            return new Vector2(local.x, -local.y);
        }

        private static Vector2 GhostPropsButtonPointer(GhostHuntRound round)
        {
            var button = (UnityEngine.UIElements.VisualElement)Field(round, "_use");
            Vector2 point = button.worldBound.center * GhostScreen(round).Hud.Scale;
            return new Vector2(point.x, Screen.height - point.y);
        }

        private static void GhostPropsPressUseBeforeTheDriver(GhostHuntRound round, Vector2 pointer, bool touch)
        {
            MiniGameScreen screen = GhostScreen(round);
            // Controlled previous-driver snapshot. Invoke the actual button's
            // callback before another Advance, as EventSystem may do. No claim
            // of physical mouse/touch hardware is made by this semantic test.
            screen.Input = new MiniGameInput
            {
                PointerPosition = pointer,
                PointerFromTouch = touch,
                Aim = Vector2.up,
                Secondary = true
            };
            Call(round, "PrimaryFromButton");
        }

        private static (Vector2 First, GameBoxVector3 Target, Vector2 Other) GhostPropsCursorPair(GhostHuntRound round)
        {
            // Observe this actual camera/NAV provider to choose distinguishable
            // pointer samples. This is controlled cursor placement, not a claim
            // that every screen pixel hits y01's NAV mesh.
            // The gaps between the direction buttons also belong to the pad.
            // Toolkit can pick the board there even though aiming ignores the point.
            Canvas.ForceUpdateCanvases();
            var screen = GhostScreen(round);
            Vector2[] candidates = { Vector2.zero, new(-.6f, -.4f), new(.6f, .4f), new(-.375f, -.25f),
                new(.375f, .25f), new(-.375f, .25f), new(.375f, -.25f), new(-.8f, .6f), new(.8f, -.6f) };
            var samples = new List<Vector2>();
            foreach (Vector2 sample in candidates)
            {
                Vector2 point = GhostPropsPointer(round, sample);
                if (screen.Board.panel.Pick(new Vector2(point.x, Screen.height - point.y) / screen.Hud.Scale) == screen.Board &&
                    !(bool)Call(round, "IsOverControl", point))
                    samples.Add(sample);
            }
            GameBoxVector3 player = GhostPosePlayer(round).Render;
            foreach (Vector2 first in samples)
            {
                var target = (GameBoxVector3)Call(round, "ProjectNativePropTarget", first);
                Vector2 direction = new(target.X - player.X, target.Z - player.Z);
                if (direction.magnitude < 40)
                    continue;
                foreach (Vector2 other in samples)
                {
                    var alternate = (GameBoxVector3)Call(round, "ProjectNativePropTarget", other);
                    Vector2 otherDirection = new(alternate.X - player.X, alternate.Z - player.Z);
                    if (otherDirection.magnitude > 40 && Vector2.Distance(direction.normalized, otherDirection.normalized) > .5f)
                        return (first, target, other);
                }
            }
            Assert.Fail("The real camera must supply two distinct nonparallel current-pointer targets.");
            return default;
        }

        private static IEnumerator GhostPropsReleaseRealWork(GhostHuntRound round)
        {
            MiniGameModelStage.Character player = GhostRecoveryPlayer(round);
            Assert.That(player.Action, Is.EqualTo("z10"));
            Assert.That(player.Model.AnimationEvents.Any(evt => evt.Name.ToLowerInvariant() == "work"), Is.True);
            float remaining = player.EventTime("work") - player.PlaybackTime;
            Assert.That(remaining, Is.GreaterThan(0));
            yield return TitleGhostFrame(round, remaining + .001f);
            Assert.That((int)Field(round, "_pendingProp"), Is.GreaterThanOrEqualTo(0),
                "F polls before this callback's actual actor-model sample emits work.");
            yield return TitleGhostFrame(round);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(-1));
            Assert.That(player.Action, Is.EqualTo("z10"));
            Assert.That(player.Completed, Is.False, "The original work message releases UI busy before animation completion.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsBloodUsesRealDj01AndHpGateWithoutNaturalLifeCountdown()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostMechanicsSet(round, "_hp", 3); // controlled local HP, original actor/resource/input path
            Vector2 pointer = GhostPropsPointer(round, Vector2.zero);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true, PointerPosition = pointer });
            Assert.That((int)Field(round, "_hp"), Is.EqualTo(2));
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
            var first = (GhostHuntPropState)GhostPropsStates(round)[0];
            GhostPropsAssertModel(round, first, "DJ01");
            Assert.That(first.ItemType, Is.Zero);
            Assert.That(first.Position.Y, Is.EqualTo(GhostPosePlayer(round).Render.Y));
            Assert.That(first.AgeEnabled, Is.False);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Secondary = true, PointerPosition = pointer });
            Assert.That((int)Field(round, "_hp"), Is.EqualTo(1));
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(2), "The next callback has no invented .4-second use cooldown.");
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true, PointerPosition = pointer });
            Assert.That((int)Field(round, "_hp"), Is.EqualTo(1));
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(2), "HP1 cannot pay another blood drop.");
            yield return TitleGhostFrame(round, 20f);
            Assert.That(first.Life, Is.InRange(5f, 14f));
            Assert.That(first.Age, Is.Zero);
            Assert.That(GhostPropsStates(round).Contains(first), Is.True, "Static blood does not age out merely because20s passed.");
            GhostPropsAssertModel(round, first, "DJ01");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsPaperUsesRealWorkAndRetainsTheUseTimePointerUntilDj02Creation()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(1, 3);
            yield return GhostPropsSelect(round, 1);
            var cursor = GhostPropsCursorPair(round);
            GameBoxVector3 render = GhostPosePlayer(round).Render;
            yield return TitleGhostFrame(round, input: new MiniGameInput
            {
                Secondary = true,
                PointerPosition = GhostPropsPointer(round, cursor.First)
            });
            Assert.That(GhostPropsStock(1), Is.EqualTo(2));
            Assert.That(GhostPropsStates(round).Count, Is.Zero);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(1));
            Assert.That((GameBoxVector3)Field(round, "_pendingNativeThrowPoint"), Is.EqualTo(cursor.Target));
            MiniGameModelStage.Character player = GhostRecoveryPlayer(round);
            Assert.That(player.EventTime("work"), Is.GreaterThan(.41f));
            yield return TitleGhostFrame(round, .41f, new MiniGameInput { PointerPosition = GhostPropsPointer(round, cursor.Other) });
            Assert.That(GhostPropsStates(round).Count, Is.Zero, "Passing the old .4-second timeout cannot invent a work event.");
            Assert.That((GameBoxVector3)Field(round, "_pendingNativeThrowPoint"), Is.EqualTo(cursor.Target));
            yield return GhostPropsReleaseRealWork(round);
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
            var paper = (GhostHuntPropState)GhostPropsStates(round)[0];
            GhostPropsAssertModel(round, paper, "DJ02");
            Vector2 actual = new(paper.Target.X - paper.Previous.X, paper.Target.Z - paper.Previous.Z);
            Vector2 saved = new(cursor.Target.X - render.X, cursor.Target.Z - render.Z);
            Assert.That(Vector2.Distance(actual.normalized, saved.normalized), Is.LessThan(.0001f),
                "The released throw follows the saved target, not the later pointer.");
            yield return TitleGhostFrame(round, input: new MiniGameInput
            {
                Primary = true,
                PointerPosition = GhostPropsPointer(round, cursor.Other)
            });
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(1));
            Assert.That(GhostPropsStock(1), Is.EqualTo(1), "Work release permits another real use while the preceding z10 had not completed.");
            Assert.That((GameBoxVector3)Field(round, "_pendingNativeThrowPoint"), Is.Not.EqualTo(cursor.Target));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsTouchUseButtonRetainsTheLastInViewTargetAfterPhysicalMouseOwnership()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(1, 2);
            yield return GhostPropsSelect(round, 1);
            var cursor = GhostPropsCursorPair(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput
            {
                PointerPosition = GhostPropsPointer(round, cursor.First)
            });
            Assert.That((bool)Field(round, "_virtualPropPointer"), Is.False);
            Vector2 pointer = GhostPropsButtonPointer(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput
            {
                PointerPosition = pointer,
                PointerFromTouch = true
            });
            GhostPropsPressUseBeforeTheDriver(round, pointer, touch: true);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(1));
            Assert.That((GameBoxVector3)Field(round, "_pendingNativeThrowPoint"), Is.EqualTo(cursor.Target));
            Assert.That((bool)Field(round, "_virtualPropPointer"), Is.True);
            Assert.That(GhostPropsStock(1), Is.EqualTo(1));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsTouchButtonHoverPreservesTheLastBoardTarget()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            var round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            round.ApplyTouchLayout(new Vector2(1024, 768));
            yield return GhostPropsStart(round);
            GhostPropsSetStock(1, 2);
            yield return GhostPropsSelect(round, 1);
            var aim = new Vector2(.24f, -.17f);
            var expected = (GameBoxVector3)Call(round, "ProjectNativePropTarget", aim);
            yield return TitleGhostFrame(round, input: new MiniGameInput { PointerPosition = GhostPropsPointer(round, aim) });
            yield return TitleGhostFrame(round, input: new MiniGameInput { PointerPosition = GhostPropsButtonPointer(round) });
            Call(round, "PrimaryFromButton");
            var actual = (GameBoxVector3)Field(round, "_pendingNativeThrowPoint");
            Assert.That(Vector3.Distance(actual.ToUnityPosition(), expected.ToUnityPosition()), Is.LessThan(.01f));
            Assert.That(GhostPropsStock(1), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostViewTracksScreenSizeAndKeepsPickingAlignedAfterResize()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            var round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            var screen = GhostScreen(round);
            var stage = GhostMechanicsStage(round);
            var view = (UnityEngine.UIElements.Image)Field(stage, "_image");
            foreach (var size in new[] { new Vector2Int(1024, 768), new Vector2Int(1560, 720), new Vector2Int(1280, 720) })
            {
                var restore = SetRenderSize(size);
                try
                {
                    yield return WaitForRenderSize(size);
                    yield return TitleGhostFrame(round);
                    yield return null;
                    var texture = (RenderTexture)view.image;
                    Assert.That(new Vector2Int(texture.width, texture.height), Is.EqualTo(size));
                    Assert.That(Vector2.Distance(view.worldBound.min * screen.Hud.Scale, Vector2.zero), Is.LessThan(1f));
                    Assert.That(Vector2.Distance(view.worldBound.max * screen.Hud.Scale, size), Is.LessThan(1f));
                    Vector2 ndc = new(.32f, -.26f);
                    Vector2 pixel = Vector2.Scale((ndc + Vector2.one) * .5f, size);
                    var projected = (Vector2)Call(round, "PointerPropNdc", pixel);
                    Assert.That(Vector2.Distance(projected, ndc), Is.LessThan(.001f));
                    yield return TitleGhostFrame(round);
                    Assert.That(view.image, Is.SameAs(texture));
                }
                finally
                {
                    restore();
                }
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsRightClickReclaimsAnUnmovedPhysicalPointerAfterStickAiming()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(1, 2);
            yield return GhostPropsSelect(round, 1);
            var cursor = GhostPropsCursorPair(round);
            Vector2 pointer = GhostPropsPointer(round, cursor.First);
            yield return TitleGhostFrame(round, input: new MiniGameInput { PointerPosition = pointer });
            Assert.That((bool)Field(round, "_virtualPropPointer"), Is.False);
            yield return TitleGhostFrame(round, .05f, new MiniGameInput
            {
                Aim = Vector2.right,
                PointerPosition = pointer
            });
            Assert.That((bool)Field(round, "_virtualPropPointer"), Is.True,
                "Stick aiming owns the virtual cursor while the physical pointer remains stationary.");
            yield return TitleGhostFrame(round, input: new MiniGameInput
            {
                Secondary = true,
                PointerPosition = pointer
            });
            Assert.That((bool)Field(round, "_virtualPropPointer"), Is.False);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(1));
            Assert.That((GameBoxVector3)Field(round, "_pendingNativeThrowPoint"), Is.EqualTo(cursor.Target),
                "Right-click projects the current physical pointer without an extra mouse-move event.");
            Assert.That(GhostPropsStock(1), Is.EqualTo(1));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsPrimaryAndSecondaryShareOneConsumptionPerFrameWithoutAnExtraCooldown()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(3, 4);
            yield return GhostPropsSelect(round, 3);
            var input = new MiniGameInput { Primary = true, Secondary = true, PointerPosition = GhostPropsPointer(round, Vector2.zero) };
            yield return TitleGhostFrame(round, input: input);
            Assert.That(GhostPropsStock(3), Is.EqualTo(3));
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
            yield return TitleGhostFrame(round, input: input);
            Assert.That(GhostPropsStock(3), Is.EqualTo(2));
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(2));
            foreach (GhostHuntPropState state in GhostPropsStates(round))
                GhostPropsAssertModel(round, state, "DJ04");
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(-1));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsRealBearModelUsesHalfOpenTilesAndDefersConsumedRemovalUntilTheNextGPhase()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(3, 1);
            yield return GhostPropsSelect(round, 3);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            var state = (GhostHuntPropState)GhostPropsStates(round)[0];
            GameObject model = GhostPropsModel(round, state);
            GhostPropsAssertModel(round, state, "DJ04");
            object normal = GhostRecoveryNormal(round);
            var layer = ((Tilemap)Field(round, "_map")).GetLayer(0);
            var effects = GhostMechanicsEffects(GhostMechanicsStage(round));
            int count = effects.Count;
            foreach (Vector2Int excluded in new[] { new Vector2Int(state.Rect.Right, state.Rect.Top), new Vector2Int(state.Rect.Left, state.Rect.Bottom) })
            {
                var native = new GameBoxVector3(layer.GameBoxMinWorldPosition.X + (excluded.x + .25f) * 12f, 0,
                    layer.GameBoxMinWorldPosition.Z + (excluded.y + .25f) * 12f);
                Call(round, "SetGhostNativePosition", normal, native.ToUnityPosition());
                Assert.That((Vector2Int)Call(round, "NativeTilePosition", GhostPoseActor(normal).Render), Is.EqualTo(excluded));
                Call(round, "CheckNativeBearTrap", normal); // controlled actor-tail entry, not naturally played AI
                Assert.That(state.State, Is.Zero);
                Assert.That(GhostAiStateOf(normal).TrapRemaining, Is.Zero);
                Assert.That(effects.Count, Is.EqualTo(count));
            }
            var included = new Vector2Int(state.Rect.Left, state.Rect.Top);
            var inside = new GameBoxVector3(layer.GameBoxMinWorldPosition.X + (included.x + .25f) * 12f, 0,
                layer.GameBoxMinWorldPosition.Z + (included.y + .25f) * 12f);
            Call(round, "SetGhostNativePosition", normal, inside.ToUnityPosition());
            Call(round, "CheckNativeBearTrap", normal);
            Assert.That(state.State, Is.EqualTo(2));
            Assert.That(GhostAiStateOf(normal).TrapRemaining, Is.EqualTo(5f));
            Assert.That(GhostRecoveryActor(normal).Phase, Is.Zero, "Bear sets pause, not the direct-hit fade/recovery phase.");
            Assert.That(effects.Count, Is.EqualTo(count + 1));
            var effect = effects.Values.Cast<EffectPlayer>().Single(player => (int)Field(player, "_groupId") == 426);
            Assert.That(effect.gameObject.transform.position.y, Is.EqualTo((GhostPoseActor(normal).Render.Y + 20f) / 20f).Within(.00001f));
            Assert.That(GhostPropsStates(round).Contains(state), Is.True);
            Assert.That(model != null, Is.True, "State2 retains its model through this actor callback.");
            yield return TitleGhostFrame(round);
            Assert.That(GhostPropsStates(round).Contains(state), Is.False);
            Assert.That(GhostPropsModels(round).Contains(state), Is.False);
            yield return null;
            Assert.That(model == null, Is.True, "The next real G phase releases the actual POL root.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsBeginAndResetReleaseRealModelsAndInvalidateOldPendingWorkAndLandingCallbacks()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(2, 2);
            GhostPropsSetStock(1, 2);
            yield return GhostPropsSelect(round, 2);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            yield return GhostPropsReleaseRealWork(round);
            var old = (GhostHuntPropState)GhostPropsStates(round)[0];
            GameObject oldModel = GhostPropsModel(round, old);
            GhostPropsAssertModel(round, old, "DJ03");
            yield return GhostPropsSelect(round, 1);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(1));
            Call(round, "Begin", 1); // genuine same-screen level initialization, controlled retry entry
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(-1));
            Assert.That(GhostPropsStates(round).Count, Is.Zero);
            Assert.That(GhostPropsModels(round).Count, Is.Zero);
            Call(round, "OnNativeFireLanding", old); // stale production callback must fail its owner/generation guard
            yield return TitleGhostFrame(round, 2f);
            Assert.That(oldModel == null, Is.True);
            Assert.That(GhostPropsStates(round).Count, Is.Zero, "Old work cannot create a new-level prop.");
            yield return GhostPropsStart(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            var resetProp = (GhostHuntPropState)GhostPropsStates(round)[0];
            GameObject resetModel = GhostPropsModel(round, resetProp);
            yield return GhostPropsSelect(round, 1);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(1));
            MiniGameScreen oldScreen = GhostScreen(round);
            GameScene oldWorld = Get<SceneManager>().GetCurrentScene();
            Assert.That(oldWorld, Is.Not.Null);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(oldScreen.IsOpen, Is.False);
            Assert.That(GhostPropsStates(round).Count, Is.Zero);
            Assert.That(GhostPropsModels(round).Count, Is.Zero);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(-1));
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null, "Reset disposes the admitted world as well as the mini-game.");
            GameScene newWorld = SceneStorageLoad("q01", "n04");
            Assert.That(newWorld, Is.SameAs(Get<SceneManager>().GetCurrentScene()).And.Not.SameAs(oldWorld));
            Assert.That(newWorld.GetActorGameEntity(0).IsNullOrDisposed(), Is.False);
            GhostHuntRound next = OpenTitleGhost(0);
            yield return ReadyTitleGhost(next);
            oldScreen.Advance(1000f, new MiniGameInput { Primary = true, Secondary = true });
            Call(round, "OnNativeFireLanding", old);
            Assert.That(resetModel == null, Is.True);
            Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(next)));
            Assert.That(GhostPropsStates(next).Count, Is.Zero);
            Assert.That(GhostPropsModels(next).Count, Is.Zero);
            Assert.That((int)Field(next, "_pendingProp"), Is.EqualTo(-1));
            AssertQaAudioMuted();
        }
    }
}
#endif
