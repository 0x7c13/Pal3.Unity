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
    using Core.Command.SceCommands;
    using Effect.Runtime;
    using Engine.Extensions;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using TouchPhase = UnityEngine.InputSystem.TouchPhase;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    public sealed partial class NativeMenuPlayTests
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
            var image = (RawImage)Field(GhostMechanicsStage(round), "_image");
            Rect rect = image.rectTransform.rect;
            Vector2 local = rect.center + Vector2.Scale(ndc * .5f, rect.size);
            Vector3 world = image.rectTransform.TransformPoint(local);
            return RectTransformUtility.WorldToScreenPoint(null, world);
        }

        private static Vector2 GhostPropsBoardPoint(GhostHuntRound round, Vector2 ndc)
        {
            var image = (RawImage)Field(GhostMechanicsStage(round), "_image");
            Rect rect = image.rectTransform.rect;
            Vector2 local = rect.center + Vector2.Scale(ndc * .5f, rect.size);
            return GhostScreen(round).Board.InverseTransformPoint(image.rectTransform.TransformPoint(local));
        }

        private static Vector2 GhostPropsButtonPointer(Button button) =>
            RectTransformUtility.WorldToScreenPoint(null, button.transform.position);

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
            ((Button)Field(round, "_use")).onClick.Invoke();
        }

        private static (Vector2 First, GameBoxVector3 Target, Vector2 Other) GhostPropsCursorPair(GhostHuntRound round)
        {
            // Observe this actual camera/NAV provider to choose distinguishable
            // pointer samples. This is controlled cursor placement, not a claim
            // that every screen pixel hits y01's NAV mesh.
            // The full-screen board shares pixels with the controls. In 4:3 the
            // old (-.6, -.4) sample hits the right direction button first.
            Canvas.ForceUpdateCanvases();
            var screen = GhostScreen(round);
            var raycaster = screen.Canvas.GetComponent<GraphicRaycaster>();
            var pointer = new PointerEventData(EventSystem.current);
            var hits = new List<RaycastResult>();
            Vector2[] candidates = { Vector2.zero, new(-.6f, -.4f), new(.6f, .4f), new(-.375f, -.25f),
                new(.375f, .25f), new(-.375f, .25f), new(.375f, -.25f), new(-.8f, .6f), new(.8f, -.6f) };
            var samples = new List<Vector2>();
            foreach (Vector2 sample in candidates)
            {
                pointer.position = GhostPropsPointer(round, sample);
                hits.Clear();
                raycaster.Raycast(pointer, hits);
                if (hits.Count > 0 && hits[0].gameObject == screen.Board.gameObject)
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
        public IEnumerator GhostPropsMouseUseButtonKeepsTheSelectedAimInsteadOfProjectingItsOwnRectangle()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(1, 2);
            yield return GhostPropsSelect(round, 1);
            var cursor = GhostPropsCursorPair(round);
            Button aim = GhostScreen(round).Root.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "转向 / 瞄准");
            aim.onClick.Invoke();
            Assert.That((bool)Field(round, "_aimOnly"), Is.True);
            GhostScreen(round).Point(GhostPropsBoardPoint(round, cursor.First));
            Vector2 pointer = GhostPropsButtonPointer((Button)Field(round, "_use"));
            yield return TitleGhostFrame(round, input: new MiniGameInput { PointerPosition = pointer });
            GhostPropsPressUseBeforeTheDriver(round, pointer, touch: false);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(1));
            Assert.That((GameBoxVector3)Field(round, "_pendingNativeThrowPoint"), Is.EqualTo(cursor.Target));
            Assert.That((bool)Field(round, "_virtualPropPointer"), Is.True);
            Assert.That(GhostPropsStock(1), Is.EqualTo(1));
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
            Vector2 pointer = GhostPropsButtonPointer((Button)Field(round, "_use"));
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
        public IEnumerator GhostPropsTouchShopCannotEditTheHiddenTrapUnderTheCursor()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            var round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            round.ApplyTouchLayout(new Vector2(1920, 1080));
            var anchor = GhostMechanicsFreePoint(round);
            yield return GhostMechanicsBuy(round, 1, anchor);
            GhostMechanicsSet(round, "_position", anchor);
            yield return TitleGhostFrame(round);
            var marker = GhostScreen(round).Board.Find("Placed trap").gameObject;
            Assert.That(marker.activeSelf, Is.True);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Toggle = true });
            Assert.That(marker.activeSelf, Is.False);
            var aim = (Vector3)Field(round, "_aim");
            int money = Get<InventoryManager>().GetTotalMoney();
            Assert.That(((Button)Field(round, "_up")).gameObject.activeSelf, Is.False);
            yield return TitleGhostFrame(round, .05f, new MiniGameInput
            {
                Delete = true,
                Rotate = true,
                Aim = new Vector2(.7f, .7f),
                Direction = Vector2.right
            });
            GhostScreen(round).Point(Vector2.zero);
            Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(anchor));
            Assert.That(GhostMechanicsList(round, "_traps").Count, Is.EqualTo(1));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
            Assert.That((Vector3)Field(round, "_aim"), Is.EqualTo(aim));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Toggle = true });
            Assert.That(marker.activeSelf, Is.True);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Delete = true });
            Assert.That(GhostMechanicsList(round, "_traps").Count, Is.Zero);
            Assert.That(marker.activeSelf, Is.False);
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.GreaterThan(money));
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
            var use = (Button)Field(round, "_use");
            var aim = new Vector2(.24f, -.17f);
            var expected = (GameBoxVector3)Call(round, "ProjectNativePropTarget", aim);
            yield return TitleGhostFrame(round, input: new MiniGameInput { PointerPosition = GhostPropsPointer(round, aim) });
            yield return TitleGhostFrame(round, input: new MiniGameInput { PointerPosition = GhostPropsButtonPointer(use) });
            use.onClick.Invoke();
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
            var view = (RawImage)Field(stage, "_image");
            foreach (var size in new[] { new Vector2Int(1024, 768), new Vector2Int(1560, 720), new Vector2Int(1280, 720) })
            {
                var restore = SetRenderSize(size);
                try
                {
                    yield return WaitForRenderSize(size);
                    yield return TitleGhostFrame(round);
                    Canvas.ForceUpdateCanvases();
                    var texture = (RenderTexture)view.texture;
                    Assert.That(new Vector2Int(texture.width, texture.height), Is.EqualTo(size));
                    var corners = new Vector3[4];
                    view.rectTransform.GetWorldCorners(corners);
                    Assert.That(Vector2.Distance(corners[0], Vector2.zero), Is.LessThan(1f));
                    Assert.That(Vector2.Distance(corners[2], size), Is.LessThan(1f));
                    Vector2 ndc = new(.32f, -.26f);
                    Vector2 pixel = Vector2.Scale((ndc + Vector2.one) * .5f, size);
                    var projected = (Vector2)Call(round, "PointerPropNdc", pixel);
                    Assert.That(Vector2.Distance(projected, ndc), Is.LessThan(.001f));
                    yield return TitleGhostFrame(round);
                    Assert.That(view.texture, Is.SameAs(texture));
                }
                finally
                {
                    restore();
                }
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostTouchSeparatesWalkingAimingAndTrackingTheBoss()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            var round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            round.ApplyTouchLayout(new Vector2(1024, 768));
            var screen = GhostScreen(round);
            var marker = (RectTransform)Field(round, "_bossMarker");
            var arrow = (RectTransform)Field(round, "_bossArrow");
            var aim = (Button)Field(round, "_turn");
            Assert.That(((Button)Field(round, "_previous")).GetComponentInChildren<TMPro.TextMeshProUGUI>().text, Is.EqualTo("上一种"));
            Assert.That(((Button)Field(round, "_next")).GetComponentInChildren<TMPro.TextMeshProUGUI>().text, Is.EqualTo("下一种"));
            Assert.That(marker.gameObject.activeSelf, Is.False);
            yield return GhostPropsStart(round);
            Assert.That(aim.gameObject.activeSelf, Is.False);
            Assert.That(marker.gameObject.activeSelf, Is.True);
            Assert.That(marker.GetComponentsInChildren<Graphic>().All(g => !g.raycastTarget), Is.True);
            Canvas.ForceUpdateCanvases();
            var pointer = arrow.GetComponentInChildren<Graphic>();
            Assert.That(pointer.canvasRenderer.GetMesh().vertexCount, Is.Positive);

            var boss = GhostMechanicsList(round, "_ghosts")[0];
            var origin = (Vector3)Field(round, "_position");
            foreach (var side in new[] { -1, 1 })
            {
                GhostMechanicsPose(boss, origin + Vector3.right * (side * 120));
                Call(round, "Render", 0f);
                Assert.That(arrow.right.x * side, Is.GreaterThan(.9f));
                Assert.That(marker.anchoredPosition.x * side, Is.InRange(60f, 368f));
            }
            GhostMechanicsPose(boss, origin + Vector3.back * 4);
            Call(round, "Render", 0f);
            Assert.That(marker.anchoredPosition.y, Is.LessThan(-30f), "The label should not cover the player.");
            GhostMechanicsPose(boss, origin + Vector3.forward * 3);
            Call(round, "Render", 0f);
            Assert.That(arrow.right.y, Is.LessThan(-.9f));

            foreach (string name in new[] { "_directionArea", "_selectorArea" })
            {
                var area = (Rect)Field(round, name);
                screen.Point(area.center - screen.Board.anchoredPosition);
                Assert.That(Field(round, "_destination"), Is.Null);
            }
            yield return GhostPropsSelect(round, 1);
            Assert.That(aim.gameObject.activeSelf, Is.True);
            GhostMechanicsSet(round, "_destination", (Vector3?)origin);
            aim.onClick.Invoke();
            Assert.That(Field(round, "_destination"), Is.Null);
            // Aim through the gold chevron where the right edge clamps the label.
            // The arrow extends past the caption's clearance even when the text is clear.
            GhostMechanicsPose(boss, origin + Vector3.right * 16f);
            Call(round, "Render", 0f);
            Vector2 arrowPoint = screen.Root.InverseTransformPoint(arrow.TransformPoint(Vector3.right * 3f));
            screen.Point(arrowPoint - screen.Board.anchoredPosition);
            Call(round, "Render", 0f);
            var cursor = ((TMPro.TextMeshProUGUI)Field(round, "_propCursor")).rectTransform;
            Assert.That(Vector2.Distance(cursor.anchoredPosition + screen.Board.anchoredPosition, arrowPoint), Is.LessThan(.01f));
            var cursorBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(screen.Root, cursor);
            var arrowBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(screen.Root, arrow);
            Assert.That(arrowBounds.Intersects(cursorBounds), Is.False, "The pointer must leave the selected throw point visible.");

            // The top HUD forces the label below the boss, directly over the
            // player. Leave room for both the player and a tap through the tag.
            GhostMechanicsPose(boss, origin + Vector3.forward * 8);
            Call(round, "Render", 0f);
            Vector2 tag = marker.anchoredPosition;
            Assert.That(Mathf.Abs(tag.x), Is.GreaterThan(50f));
            screen.Point(tag - screen.Board.anchoredPosition);
            Call(round, "Render", 0f);
            Assert.That(Mathf.Abs(marker.anchoredPosition.x - tag.x), Is.GreaterThan(44f));
            Assert.That(Mathf.Abs(marker.anchoredPosition.x), Is.GreaterThan(50f));

            // At the left edge the first sideways move would cover the player.
            GhostMechanicsPose(boss, origin + Vector3.forward * 8 + Vector3.left * 10);
            Call(round, "Render", 0f);
            tag = marker.anchoredPosition;
            screen.Point(tag - screen.Board.anchoredPosition);
            Call(round, "Render", 0f);
            Assert.That(Mathf.Abs(marker.anchoredPosition.x - tag.x), Is.GreaterThanOrEqualTo(44f));
            Assert.That(Mathf.Abs(marker.anchoredPosition.x), Is.GreaterThanOrEqualTo(52f));

            Vector2 previous = (Vector2)Field(round, "_virtualPropNdc");
            foreach (var caption in new[] { screen.Status, (TMPro.TextMeshProUGUI)Field(round, "_hint") })
            {
                var panel = (RectTransform)caption.transform.parent;
                screen.Point(panel.anchoredPosition - screen.Board.anchoredPosition);
                Assert.That((Vector2)Field(round, "_virtualPropNdc"), Is.EqualTo(previous));
            }
            foreach (string name in new[] { "_directionArea", "_selectorArea" })
            {
                var area = (Rect)Field(round, name);
                screen.Point(area.center - screen.Board.anchoredPosition);
                Assert.That((Vector2)Field(round, "_virtualPropNdc"), Is.EqualTo(previous));
            }
            var use = (Button)Field(round, "_use");
            Vector2 gap = (((RectTransform)aim.transform).anchoredPosition + ((RectTransform)use.transform).anchoredPosition) * .5f;
            screen.Point(gap - screen.Board.anchoredPosition);
            Assert.That((Vector2)Field(round, "_virtualPropNdc"), Is.EqualTo(previous));

            var hint = (TMPro.TextMeshProUGUI)Field(round, "_hint");
            Assert.That(hint.text, Does.Contain("方向"));
            var touch = CreateTestDevice<Touchscreen>();
            yield return null;
            // Began and Moved can both arrive before the EventSystem sends Down.
            var next = (RectTransform)((Button)Field(round, "_next")).transform;
            Vector2 FromRoot(Vector2 point) => RectTransformUtility.WorldToScreenPoint(null, screen.Root.TransformPoint(point));
            Vector2 edge = next.anchoredPosition + Vector2.up * next.rect.yMax;
            Vector2 outside = FromRoot(edge + Vector2.up * 10f);
            SendContact(touch, 1, FromRoot(edge - Vector2.up * 2f), TouchPhase.Began);
            SendContact(touch, 1, outside, TouchPhase.Moved);
            yield return null;
            SendContact(touch, 1, outside, TouchPhase.Ended);
            yield return null;
            Assert.That((Vector2)Field(round, "_virtualPropNdc"), Is.EqualTo(previous));

            // Keep one finger on the D-pad while another chooses a throw direction.
            SendContact(touch, 2, GhostPropsButtonPointer((Button)Field(round, "_left")), TouchPhase.Began);
            yield return null;
            Assert.That(screen.Direction, Is.EqualTo(Vector2.left));
            var target = new Vector2(.1f, -.1f);
            Vector2 point = GhostPropsPointer(round, target);
            SendContact(touch, 3, point, TouchPhase.Began);
            yield return null;
            Assert.That(Vector2.Distance((Vector2)Field(round, "_virtualPropNdc"), target), Is.LessThan(.001f));
            Assert.That(screen.Direction, Is.EqualTo(Vector2.left));
            SendContact(touch, 3, point, TouchPhase.Ended);
            SendContact(touch, 2, GhostPropsButtonPointer((Button)Field(round, "_left")), TouchPhase.Ended);
            yield return null;
            Assert.That(screen.Direction, Is.EqualTo(Vector2.zero));
            Assert.That(Field(round, "_destination"), Is.Null);
            GhostPropsSetStock(1, 1);
            ((Button)Field(round, "_use")).onClick.Invoke();
            Assert.That(GhostPropsStock(1), Is.Zero);
            Assert.That((bool)Field(round, "_aimOnly"), Is.False);
            aim.onClick.Invoke();
            yield return GhostPropsSelect(round, 2);
            Assert.That(hint.text, Does.Contain("落点"));
            yield return GhostPropsSelect(round, 3);
            Assert.That(aim.gameObject.activeSelf, Is.False);
            Assert.That((bool)Field(round, "_aimOnly"), Is.False);
            Assert.That((bool)Call(round, "IsControlArea", gap), Is.False, "A hidden aim button must not leave a dead zone.");
            FinishTitleGhostFixture(round, true);
            Call(round, "Render", 0f);
            Assert.That(marker.gameObject.activeSelf, Is.False);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsTouchLayoutUsesTheSafeWidthAndPreservesPicking()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            var screen = GhostScreen(round);
            var stage = GhostMechanicsStage(round);
            var image = ((RawImage)Field(stage, "_image")).rectTransform;
            foreach (var safe in new[] { new Vector2(2640, 1216), new Vector2(1920, 1080), new Vector2(1024, 768) })
            {
                round.ApplyTouchLayout(safe);
                Canvas.ForceUpdateCanvases();
                var size = screen.Board.rect.size;
                Assert.That(size.y, Is.GreaterThan(430));
                Assert.That(size.x / size.y, Is.EqualTo(Screen.width / (float)Screen.height).Within(.001f));
                Assert.That(image.rect.size, Is.EqualTo(size));
                var point = new Vector2(.24f, -.17f);
                Assert.That(Vector2.Distance(stage.ProjectionNdc(point * size), point * 2), Is.LessThan(.001f));

                float half = 300f * safe.x / safe.y;
                var areas = new List<Rect>();
                foreach (var button in screen.Root.GetComponentsInChildren<Button>())
                {
                    var rect = (RectTransform)button.transform;
                    var area = new Rect(rect.anchoredPosition - rect.rect.size * .5f, rect.rect.size);
                    Assert.That(area.height, Is.GreaterThanOrEqualTo(70), button.name);
                    Assert.That(area.xMin >= -half && area.xMax <= half && area.yMin >= -300 && area.yMax <= 300, Is.True, button.name);
                    Assert.That(areas.Any(other => area.Overlaps(other)), Is.False, button.name);
                    var face = button.targetGraphic;
                    Assert.That(face.rectTransform.rect.height, Is.InRange(55f, 64f));
                    Assert.That(face.canvasRenderer.GetMesh().vertexCount, Is.GreaterThan(0));
                    areas.Add(area);
                }
                Assert.That(areas.Count, Is.EqualTo(12));
            }
            var mode = (Button)Field(round, "_mode");
            var use = (Button)Field(round, "_use");
            var label = use.GetComponentInChildren<TMPro.TextMeshProUGUI>();
            void Tap(Button button, bool direction = false) =>
                Press(button.gameObject, GhostPropsButtonPointer(button), direction);

            void Press(GameObject expected, Vector2 position, bool direction = false)
            {
                Canvas.ForceUpdateCanvases();
                var pointer = new PointerEventData(EventSystem.current)
                {
                    pointerId = 9,
                    position = position,
                };
                pointer.pressPosition = pointer.position;
                var hits = new List<RaycastResult>();
                screen.Canvas.GetComponent<GraphicRaycaster>().Raycast(pointer, hits);
                Assert.That(hits, Is.Not.Empty, expected.name);
                pointer.pointerPressRaycast = pointer.pointerCurrentRaycast = hits[0];
                var target = ExecuteEvents.GetEventHandler<IPointerDownHandler>(hits[0].gameObject);
                Assert.That(target, Is.EqualTo(expected), expected.name);
                ExecuteEvents.Execute(target, pointer, ExecuteEvents.pointerDownHandler);
                if (direction)
                    Assert.That(screen.Direction, Is.EqualTo(Vector2.up));
                ExecuteEvents.Execute(target, pointer, ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(target, pointer, ExecuteEvents.pointerClickHandler);
                Assert.That(screen.Direction, Is.EqualTo(Vector2.zero));
            }

            Tap((Button)Field(round, "_up"), direction: true);
            Tap(mode);
            yield return TitleGhostFrame(round);
            Assert.That((bool)Field(round, "_propsMode"), Is.True);
            Assert.That(screen.Root.GetComponentsInChildren<Button>().Count(button =>
                button.GetComponentInChildren<TMPro.TextMeshProUGUI>().text.StartsWith("购买")), Is.Zero);
            Assert.That(use.gameObject.activeSelf, Is.False, "Blood curse costs HP and cannot be bought.");
            var hint = (TMPro.TextMeshProUGUI)Field(round, "_hint");
            Assert.That(hint.text, Does.Contain("下一种"));
            Tap((Button)Field(round, "_next"));
            yield return TitleGhostFrame(round);
            Assert.That(use.gameObject.activeSelf, Is.True);
            Assert.That(label.text, Is.EqualTo("购买"));
            Assert.That(hint.text, Does.Contain("上一种").And.Contain("下一种"));
            Assert.That(screen.Root.GetComponentsInChildren<Button>().Count(button =>
                button.GetComponentInChildren<TMPro.TextMeshProUGUI>().text.StartsWith("购买")), Is.EqualTo(1));
            GhostPropsSetStock(1, 0);
            int money = Get<InventoryManager>().GetTotalMoney();
            Tap(use);
            Assert.That(GhostPropsStock(1), Is.EqualTo(1));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money - 200));
            Tap(mode);
            yield return TitleGhostFrame(round);
            Assert.That(screen.Root.GetComponentsInChildren<Button>().Count(button =>
                button.GetComponentInChildren<TMPro.TextMeshProUGUI>().text.StartsWith("购买")), Is.Zero);
            Assert.That(label.text, Is.EqualTo("布置"));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Buy = true });
            Assert.That(GhostPropsStock(1), Is.EqualTo(1), "A gamepad shortcut must not buy a hidden item.");
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money - 200));
            yield return GhostPropsStart(round);
            GhostPropsSetStock(1, 2);
            yield return GhostPropsSelect(round, 1);
            Tap((Button)Field(round, "_turn"));
            var aim = new Vector2(.24f, -.17f);
            var expectedTarget = (GameBoxVector3)Call(round, "ProjectNativePropTarget", aim);
            Press(screen.Board.gameObject, GhostPropsPointer(round, aim));
            Tap(use);
            var actual = (GameBoxVector3)Field(round, "_pendingNativeThrowPoint");
            Assert.That(Vector3.Distance(actual.ToUnityPosition(), expectedTarget.ToUnityPosition()), Is.LessThan(.01f));
            Assert.That(GhostPropsStock(1), Is.EqualTo(1));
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
