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
    using Core.DataReader.Nav;
    using GameSystems.Inventory;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Scene;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GhostEditingCursorEscapesUnwalkableClickAndWallRotateWhilePlacementPlayingAndStartButtonStayCorrect()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            var inventory = Get<InventoryManager>();

            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            MiniGameScreen screen = GhostScreen(round);
            var map = (Tilemap)Field(round, "_map");
            var stage = (MiniGameModelStage)Field(round, "_stage");
            var layer = map.GetLayer(0);

            // 1. Find an interior unwalkable cell (self + all 8 neighbors unwalkable) near the visible center
            // so the real Board pointer click route lands directly on an unwalkable cell.
            Vector2? unwalkableBoardPoint = null;
            for (int radius = 1; radius < 40 && !unwalkableBoardPoint.HasValue; radius++)
            {
                Vector2Int center = map.GetTilePosition((Vector3)Field(round, "_position"), 0);
                for (int dy = -radius; dy <= radius && !unwalkableBoardPoint.HasValue; dy++)
                {
                    for (int dx = -radius; dx <= radius && !unwalkableBoardPoint.HasValue; dx++)
                    {
                        if (Mathf.Abs(dx) != radius && Mathf.Abs(dy) != radius)
                            continue;
                        int tx = center.x + dx;
                        int ty = center.y + dy;
                        if (tx <= 1 || ty <= 1 || tx >= layer.Width - 2 || ty >= layer.Height - 2)
                            continue;
                        bool interiorUnwalkable = true;
                        for (int oy = -1; oy <= 1 && interiorUnwalkable; oy++)
                            for (int ox = -1; ox <= 1 && interiorUnwalkable; ox++)
                                if (map.TryGetTile(new Vector2Int(tx + ox, ty + oy), 0, out NavTile neighbor) && neighbor.IsWalkable())
                                    interiorUnwalkable = false;
                        if (!interiorUnwalkable)
                            continue;
                        Vector3 world = map.GetWorldPosition(new Vector2Int(tx, ty), 0);
                        if (!stage.Project(world, out Vector2 projected) ||
                            Mathf.Abs(projected.x) > 0.45f || Mathf.Abs(projected.y) > 0.45f)
                            continue;
                        Vector2 boardPoint = projected * screen.Board.sizeDelta;
                        if (stage.GroundPoint(boardPoint, out Vector3 hit, ((Vector3)Field(round, "_position")).y) &&
                            map.IsTilePositionInsideTileMap(map.GetTilePosition(hit, 0), 0) &&
                            !(bool)Call(round, "Walkable", hit))
                            unwalkableBoardPoint = boardPoint;
                    }
                }
            }
            Assert.That(unwalkableBoardPoint.HasValue, Is.True, "Installed y01 NAV must contain a visible interior unwalkable region.");

            // Click onto the unwalkable cell through the real Board MiniGamePointer route.
            Vector2 clickScreenPoint = RectTransformUtility.WorldToScreenPoint(
                null, screen.Board.TransformPoint(unwalkableBoardPoint.Value));
            var pointerData = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = clickScreenPoint,
            };
            screen.Board.GetComponent<MiniGamePointer>().OnPointerDown(pointerData);
            Vector3 stuckCandidate = (Vector3)Field(round, "_position");
            Assert.That((bool)Call(round, "Walkable", stuckCandidate), Is.False,
                "Editing click should move cursor onto the clicked unwalkable cell.");

            // Placement on an unwalkable cell must still be strictly rejected.
            int moneyBefore = inventory.GetTotalMoney();
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(GhostMechanicsList(round, "_traps").Count, Is.Zero);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(moneyBefore));

            // Escape at 60 FPS using the real UI DirectionButton ("→").
            Button rightButton = screen.Root.GetComponentsInChildren<Button>(true).Single(button => button.name == "→");
            MiniGamePointer rightHold = rightButton.GetComponent<MiniGamePointer>();
            rightHold.Pressed?.Invoke(Vector2.zero);
            yield return TitleGhostFrame(round, 1f / 60f);
            Vector3 afterUiStep = (Vector3)Field(round, "_position");
            rightHold.Released?.Invoke();
            Assert.That(Vector3.Distance(new Vector3(afterUiStep.x, 0f, afterUiStep.z),
                new Vector3(stuckCandidate.x, 0f, stuckCandidate.z)), Is.GreaterThan(0.2f),
                "Editing cursor must move freely off an interior unwalkable cell via UI direction button at 60 FPS.");

            // 2. Near-wall legal placement -> RotateAim onto unwalkable cell -> Cancel -> directional escape.
            (Vector3 Legal, Vector3 PreRotateAim)? wallRotateCase = null;
            Vector3[] aims = { Vector3.forward, Vector3.right, Vector3.back, Vector3.left };
            for (int y = 3; y < layer.Height - 3 && !wallRotateCase.HasValue; y++)
            {
                for (int x = 3; x < layer.Width - 3 && !wallRotateCase.HasValue; x++)
                {
                    Vector3 candidate = map.GetWorldPosition(new Vector2Int(x, y), 0);
                    if (!(bool)Call(round, "PlacementAllowed", candidate))
                        continue;
                    foreach (Vector3 aim in aims)
                    {
                        Vector3 rotatedAim = Quaternion.Euler(0f, 90f, 0f) * aim;
                        Vector3 target = candidate + rotatedAim * 1.8f;
                        if (map.IsTilePositionInsideTileMap(map.GetTilePosition(target, 0), 0) &&
                            !(bool)Call(round, "Walkable", target))
                        {
                            wallRotateCase = (candidate, aim);
                            break;
                        }
                    }
                }
            }
            Assert.That(wallRotateCase.HasValue, Is.True, "Installed y01 NAV must contain a near-wall legal placement cell.");
            GhostMechanicsSet(round, "_selected", 1);
            GhostMechanicsSet(round, "_position", wallRotateCase.Value.Legal);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(Field(round, "_placingTrap"), Is.Not.Null);

            // RotateAim pushes cursor onto the unwalkable cell; canceling leaves _placingTrap null on that unwalkable cell.
            GhostMechanicsSet(round, "_aim", wallRotateCase.Value.PreRotateAim);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Rotate = true });
            Vector3 rotatedCursor = (Vector3)Field(round, "_position");
            Assert.That((bool)Call(round, "Walkable", rotatedCursor), Is.False);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That(Field(round, "_placingTrap"), Is.Null);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(moneyBefore));

            // Directional input at 60 FPS must escape immediately and remain inside map bounds when pushed toward borders.
            Vector3 backToLegal = wallRotateCase.Value.Legal - rotatedCursor;
            Vector2 escapeDir = new Vector2(backToLegal.x, backToLegal.z).normalized;
            yield return TitleGhostFrame(round, 1f / 60f, new MiniGameInput { Direction = escapeDir });
            Vector3 afterRotateEscape = (Vector3)Field(round, "_position");
            Assert.That(Vector3.Distance(new Vector3(afterRotateEscape.x, 0f, afterRotateEscape.z),
                new Vector3(rotatedCursor.x, 0f, rotatedCursor.z)), Is.GreaterThan(0.2f));
            for (int step = 0; step < 30; step++)
                yield return TitleGhostFrame(round, 0.05f, new MiniGameInput { Direction = Vector2.left });
            Assert.That(map.IsTilePositionInsideTileMap(map.GetTilePosition((Vector3)Field(round, "_position"), 0), 0), Is.True,
                "Editing cursor must remain bounded inside the NAV tilemap.");

            // 3. Start button visible during editing, hidden during playing, restored on failure choice and retry editing.
            Button startButton = (Button)Field(round, "_start");
            Assert.That(startButton.gameObject.activeSelf, Is.True);
            GhostFixtureStartAndPark(round, GhostMechanicsFreePoint(round));
            Assert.That(startButton.gameObject.activeSelf, Is.False,
                "Start button must be hidden during active GhostHunt playing phase.");

            // Real playing movement still strictly enforces walkability against walls.
            (Vector3 Position, Vector2 Direction)? playingWallCase = null;
            Vector2[] cardinals = { Vector2.right, Vector2.left, Vector2.up, Vector2.down };
            for (int y = 1; y < layer.Height - 1 && !playingWallCase.HasValue; y++)
            {
                for (int x = 1; x < layer.Width - 1 && !playingWallCase.HasValue; x++)
                {
                    var tile = new Vector2Int(x, y);
                    if (!map.TryGetTile(tile, 0, out NavTile info) || !info.IsWalkable())
                        continue;
                    Vector3 pos = map.GetWorldPosition(tile, 0);
                    foreach (Vector2 dir in cardinals)
                    {
                        if (!(bool)Call(round, "Walkable", pos + new Vector3(dir.x, 0f, dir.y) * 0.5f))
                        {
                            playingWallCase = (pos, dir);
                            break;
                        }
                    }
                }
            }
            Assert.That(playingWallCase.HasValue, Is.True);
            Call(round, "SetPlayerNativePosition", playingWallCase.Value.Position);
            Vector3 playingBefore = (Vector3)Field(round, "_position");
            yield return TitleGhostFrame(round, 0.05f, new MiniGameInput { Direction = playingWallCase.Value.Direction });
            Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(playingBefore),
                "Playing movement must remain strictly restricted by walkability.");

            // Leaving playing enters RetryChoice and restores _start button; retrying restores editing with "开始 · X".
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice));
            Assert.That(startButton.gameObject.activeSelf, Is.True);
            yield return ArmTitleGhostChoice(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Assert.That(startButton.gameObject.activeSelf, Is.True);
            Assert.That(startButton.GetComponentInChildren<TextMeshProUGUI>().text, Is.EqualTo("开始 · X"));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GhostCashOverflowForfeitButtonAcceptsRealMouseAndTouchPressReleaseInLiveFrameOrder()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            var inventory = Get<InventoryManager>();
            var emptyItems = new Dictionary<int, int>();

            foreach (string mode in new[] { "mouse-multiframe", "touch-multiframe", "mouse-sameframe", "touch-sameframe" })
            {
                inventory.RestoreInventory(int.MaxValue - 10, emptyItems);
                GhostHuntRound round = OpenTitleGhost(0);
                try
                {
                    yield return ReadyTitleGhost(round);
                    bool touchLayout = mode.StartsWith("touch");
                    if (touchLayout)
                        round.ApplyTouchLayout(Screen.safeArea.size);
                    FinishTitleGhostFixture(round, true);
                    yield return TitleGhostFrame(round, GhostHuntResultFlow.VictoryCameraSeconds);
                    Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.AwaitConfirmation));

                    yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                    Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.CashOverflow));
                    MiniGameScreen screen = GhostScreen(round);
                    Assert.That(screen.PointerPressConfirms, Is.False);

                    Button forfeit = (Button)Field(round, "_forfeit");
                    Assert.That(forfeit.gameObject.activeInHierarchy && forfeit.interactable, Is.True);
                    Assert.That(forfeit.GetComponentInChildren<TMPro.TextMeshProUGUI>().text,
                        Is.EqualTo(touchLayout ? "放弃本次现金" : "放弃本次现金 · Y"));

                    // Restore live MiniGameDriver so real Unity EventSystem (-1000) -> MiniGameDriver (0) order runs.
                    screen.Canvas.GetComponent<MiniGameDriver>().enabled = true;
                    yield return null;
                    Canvas.ForceUpdateCanvases();

                    if (mode == "mouse-multiframe")
                        yield return Activate(forfeit, "mouse");
                    else if (mode == "touch-multiframe")
                        yield return Activate(forfeit, "touch");
                    else if (mode == "mouse-sameframe")
                    {
                        Vector2 point = RectTransformUtility.WorldToScreenPoint(null,
                            ((RectTransform)forfeit.transform).TransformPoint(((RectTransform)forfeit.transform).rect.center));
                        var mouse = Mouse.current;
                        if (mouse == null || mouse.native)
                            mouse = CreateTestDevice<Mouse>();
                        InputSystem.QueueStateEvent(mouse, new MouseState { position = point + Vector2.one * 2f });
                        yield return null;
                        InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                        yield return null;
                        // Same-frame press + release through real EventSystem before live MiniGameDriver.Update.
                        InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                        InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                        yield return null;
                        yield return null;
                    }
                    else
                    {
                        Vector2 point = RectTransformUtility.WorldToScreenPoint(null,
                            ((RectTransform)forfeit.transform).TransformPoint(((RectTransform)forfeit.transform).rect.center));
                        var touch = Touchscreen.current;
                        if (touch == null || touch.native)
                        {
                            touch = CreateTestDevice<Touchscreen>();
                            yield return null;
                        }
                        // Same-frame touch Began + Ended through real EventSystem before live MiniGameDriver.Update.
                        InputSystem.QueueStateEvent(touch, new TouchState { touchId = 2, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
                        InputSystem.QueueStateEvent(touch, new TouchState { touchId = 2, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
                        yield return null;
                        yield return null;
                    }

                    Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.ResultInformation),
                        $"Mode '{mode}' must discard overflow cash cleanly without dropping the click.");
                    Assert.That(GhostResult(round).CashReceived, Is.Zero);
                    Assert.That(inventory.GetTotalMoney(), Is.EqualTo(int.MaxValue - 10),
                        $"Mode '{mode}' must not double-pay or alter overflow wallet.");
                }
                finally
                {
                    GhostScreen(round).Dispose();
                }
            }

            AssertQaAudioMuted();
        }
    }
}
#endif
