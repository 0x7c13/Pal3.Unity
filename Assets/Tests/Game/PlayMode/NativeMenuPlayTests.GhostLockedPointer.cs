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
    using Core.Command.SceCommands;
    using Core.DataReader.Scn;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private static void GhostClickBoard(GhostHuntRound round, Vector2 boardPoint)
        {
            MiniGameScreen screen = GhostScreen(round);
            Vector2 clickScreenPoint = RectTransformUtility.WorldToScreenPoint(
                null,
                screen.Board.TransformPoint(boardPoint));
            var pointerData = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = clickScreenPoint,
            };
            screen.Board.GetComponent<MiniGamePointer>().OnPointerDown(pointerData);
        }

        private static bool TryFindVisibleWalkableBoardClick(
            GhostHuntRound round,
            Vector3 fromPosition,
            out Vector2 boardPoint,
            out Vector3 hitWorld)
        {
            var map = (Tilemap)Field(round, "_map");
            var stage = GhostMechanicsStage(round);
            MiniGameScreen screen = GhostScreen(round);
            var blocked = (HashSet<Vector2Int>)Field(round, "_blocked");
            Vector3 referencePosition = (Vector3)Field(round, "_position");

            foreach (Vector2Int tile in (IEnumerable<Vector2Int>)Field(round, "_free"))
            {
                Vector3 candidate = map.GetWorldPosition(tile, 0);
                if (Vector2.Distance(
                    new Vector2(candidate.x, candidate.z),
                    new Vector2(fromPosition.x, fromPosition.z)) < 2f)
                {
                    continue;
                }

                if (!stage.Project(candidate, out Vector2 projected) ||
                    Mathf.Abs(projected.x) > 0.42f ||
                    Mathf.Abs(projected.y) > 0.42f)
                {
                    continue;
                }

                Vector2 local = projected * screen.Board.sizeDelta;
                if (!stage.GroundPoint(local, out Vector3 firstHit, referencePosition.y))
                {
                    continue;
                }

                if (!map.IsTilePositionInsideTileMap(map.GetTilePosition(firstHit, 0), 0))
                {
                    continue;
                }

                Vector3 grounded = (Vector3)Call(round, "Ground", firstHit);
                if (!stage.GroundPoint(local, out Vector3 secondHit, grounded.y))
                {
                    continue;
                }

                if (!(bool)Call(round, "Walkable", secondHit))
                {
                    continue;
                }

                if (Vector2.Distance(
                    new Vector2(secondHit.x, secondHit.z),
                    new Vector2(fromPosition.x, fromPosition.z)) < 1.5f)
                {
                    continue;
                }

                Vector2Int[] path = map.FindPathToTilePositionThreadSafe(
                    map.GetTilePosition(fromPosition, 0),
                    map.GetTilePosition(secondHit, 0),
                    0,
                    blocked,
                    true);
                if (path.Length == 0)
                {
                    continue;
                }

                boardPoint = local;
                hitWorld = secondHit;
                return true;
            }

            boardPoint = default;
            hitWorld = default;
            return false;
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GhostLockedControlAndFixedTrapBoardClicksDoNotQueueDestinationAcrossUnlock()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();

            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            var map = (Tilemap)Field(round, "_map");

            // Editing board placement remains functional even when native input is locked.
            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            Assert.That((bool)Field(round, "_fixedControls"), Is.True);
            Vector3 editingBefore = (Vector3)Field(round, "_position");
            Assert.That(
                TryFindVisibleWalkableBoardClick(round, editingBefore, out Vector2 editingBoardPoint, out _),
                Is.True,
                "Editing view must provide a visible walkable board click.");
            GhostClickBoard(round, editingBoardPoint);
            Vector3 editingAfter = (Vector3)Field(round, "_position");
            Assert.That(
                Vector2.Distance(
                    new Vector2(editingAfter.x, editingAfter.z),
                    new Vector2(editingBefore.x, editingBefore.z)),
                Is.GreaterThan(0.5f),
                "Editing board click must still move the placement cursor while input is locked.");
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));

            // Enter playing phase, park player, and render once so stage projection matches the player camera.
            Vector3 startAnchor = GhostMechanicsFreePoint(round);
            GhostFixtureStartAndPark(round, startAnchor);
            Call(round, "SetPlayerNativePosition", startAnchor);
            Call(round, "SetNativeFramePlayerYaw", 725f);
            yield return TitleGhostFrame(round);

            Vector3 lockedPosition = (Vector3)Field(round, "_position");
            Vector3 lockedAim = (Vector3)Field(round, "_aim");
            Assert.That(
                TryFindVisibleWalkableBoardClick(round, lockedPosition, out Vector2 lockedBoardPoint, out _),
                Is.True,
                "Playing view must provide a visible, walkable, pathable board click.");

            // Lock via actual native SCE PlayerEnableInputCommand(0) and click the board.
            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            Assert.That((bool)Field(round, "_fixedControls"), Is.True);
            GhostClickBoard(round, lockedBoardPoint);
            Assert.That((Vector3?)Field(round, "_destination"), Is.Null);
            Assert.That(((Vector2Int[])Field(round, "_playerPath")).Length, Is.Zero);

            yield return TitleGhostFrame(round, 0.05f);
            Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(lockedPosition));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(725f));
            Assert.That((Vector3)Field(round, "_aim"), Is.EqualTo(lockedAim));
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));

            // Explicit native script pose commands still work while controls are locked.
            Vector2Int lockedTile = map.GetTilePosition(lockedPosition, 0);
            Vector2Int scriptedTile = ((IEnumerable<Vector2Int>)Field(round, "_free"))
                .Where(tile => tile != lockedTile)
                .OrderBy(tile => (map.GetWorldPosition(tile, 0) - lockedPosition).sqrMagnitude)
                .First();
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, scriptedTile.x, scriptedTile.y));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, 2));
            Assert.That(map.GetTilePosition((Vector3)Field(round, "_position"), 0), Is.EqualTo(scriptedTile));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(90f));
            Vector3 postScriptPosition = (Vector3)Field(round, "_position");
            Vector3 postScriptAim = (Vector3)Field(round, "_aim");

            // Unlock via actual native SCE PlayerEnableInputCommand(1): no stale move across unlock.
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That((bool)Field(round, "_fixedControls"), Is.False);
            for (int frame = 0; frame < 4; frame++)
            {
                yield return TitleGhostFrame(round, 0.05f);
            }

            Assert.That((Vector3?)Field(round, "_destination"), Is.Null);
            Assert.That(((Vector2Int[])Field(round, "_playerPath")).Length, Is.Zero);
            Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(postScriptPosition));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(90f));
            Assert.That((Vector3)Field(round, "_aim"), Is.EqualTo(postScriptAim));
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));

            // Fresh board click after unlock sets destination/path and moves the player.
            Assert.That(
                TryFindVisibleWalkableBoardClick(round, postScriptPosition, out Vector2 unlockedBoardPoint, out _),
                Is.True,
                "Unlocked playing view must provide a visible, walkable, pathable board click.");
            GhostClickBoard(round, unlockedBoardPoint);
            Assert.That(((Vector3?)Field(round, "_destination")).HasValue, Is.True);
            Assert.That(((Vector2Int[])Field(round, "_playerPath")).Length, Is.GreaterThan(0));
            for (int frame = 0; frame < 6; frame++)
            {
                yield return TitleGhostFrame(round, 0.05f);
            }

            Vector3 afterUnlockedMove = (Vector3)Field(round, "_position");
            Assert.That(
                Vector2.Distance(
                    new Vector2(afterUnlockedMove.x, afterUnlockedMove.z),
                    new Vector2(postScriptPosition.x, postScriptPosition.z)),
                Is.GreaterThan(0.1f),
                "Fresh board click after unlock must move the player normally.");

            // Trigger an actual fixed mechanism (type 57) cutscene and click the board while locked.
            object fixedTrap = GhostMechanicsList(round, "_fixed").Cast<object>()
                .First(value => (int)((ScnObjectInfo)Field(value, "Info")).Type == 57);
            Vector3 contact = GhostMechanicsFixedPoint(round, fixedTrap);
            GhostMechanicsSet(fixedTrap, "CompletedAt", (float)((double)Field(round, "_absoluteClock") - 11d));
            Call(round, "SetPlayerNativePosition", contact);
            yield return TitleGhostFrame(round);
            Assert.That((bool)Field(fixedTrap, "Busy"), Is.True);
            yield return TitleGhostFrame(round);
            Assert.That((bool)Field(round, "_fixedControls"), Is.True);
            Assert.That(Field(round, "_fixedCamera"), Is.Not.Null);
            yield return TitleGhostFrame(round, 0.02f);
            Assert.That((Vector3?)Field(round, "_destination"), Is.Null);
            Assert.That(((Vector2Int[])Field(round, "_playerPath")).Length, Is.Zero);

            Vector3 trapTarget = (Vector3)Field(fixedTrap, "Target");
            Vector3 safePoint = GhostMechanicsFreePoint(round, trapTarget);
            Vector3 ghostParking = GhostMechanicsFreePoint(round, safePoint);
            foreach (object ghost in GhostMechanicsList(round, "_ghosts"))
            {
                GhostMechanicsPose(ghost, ghostParking);
            }

            Call(round, "SetPlayerNativePosition", safePoint);
            Call(round, "SetNativeFramePlayerYaw", 725f);
            Vector3 fixedLockedPosition = (Vector3)Field(round, "_position");
            Vector3 fixedLockedAim = (Vector3)Field(round, "_aim");

            Assert.That(
                TryFindVisibleWalkableBoardClick(round, fixedLockedPosition, out Vector2 fixedCameraBoardPoint, out _),
                Is.True,
                "Fixed-camera cutscene view must provide a visible, walkable, pathable board click.");
            GhostClickBoard(round, fixedCameraBoardPoint);
            Assert.That((Vector3?)Field(round, "_destination"), Is.Null);
            Assert.That(((Vector2Int[])Field(round, "_playerPath")).Length, Is.Zero);

            for (int frame = 0; frame < 400 && (bool)Field(fixedTrap, "Busy"); frame++)
            {
                yield return TitleGhostFrame(round, 0.05f);
            }

            Assert.That((bool)Field(fixedTrap, "Busy"), Is.False);
            Assert.That((bool)Field(round, "_fixedControls"), Is.False);
            Assert.That(Field(round, "_fixedCamera"), Is.Null);

            for (int frame = 0; frame < 4; frame++)
            {
                yield return TitleGhostFrame(round, 0.05f);
            }

            Assert.That((Vector3?)Field(round, "_destination"), Is.Null);
            Assert.That(((Vector2Int[])Field(round, "_playerPath")).Length, Is.Zero);
            Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(fixedLockedPosition));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(725f));
            Assert.That((Vector3)Field(round, "_aim"), Is.EqualTo(fixedLockedAim));
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));

            // Finished modal board click confirmation remains preserved even though Finish locks controls.
            Call(round, "Finish", true);
            Assert.That((bool)Field(round, "_fixedControls"), Is.True);
            yield return TitleGhostFrame(round, GhostHuntResultFlow.VictoryCameraSeconds);
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.AwaitConfirmation));
            GhostClickBoard(round, Vector2.zero);
            yield return TitleGhostFrame(round);
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.ResultInformation));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GhostInactiveActorRejectsBoardClickAndPropUseWithoutCostOrHangThenResumesFreshInput()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var sharedMirror = new GhostMirrorStateScope();
            using var scope = new TitleGhostScope();

            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 startAnchor = GhostMechanicsFreePoint(round);
            GhostFixtureStartAndPark(round, startAnchor);
            Call(round, "SetPlayerNativePosition", startAnchor);
            Call(round, "SetNativeFramePlayerYaw", 725f);
            yield return TitleGhostFrame(round);

            GhostPropsSetStock(1, 3);
            GhostPropsSetStock(2, 2);
            GhostPropsSetStock(4, 2);
            int hpBefore = (int)Field(round, "_hp");
            Assert.That(hpBefore, Is.GreaterThan(1));

            Vector3 parkedPosition = (Vector3)Field(round, "_position");
            Vector3 parkedAim = (Vector3)Field(round, "_aim");
            Assert.That(
                TryFindVisibleWalkableBoardClick(round, parkedPosition, out Vector2 boardPoint, out _),
                Is.True,
                "Playing view must provide a visible, walkable, pathable board click.");
            var cursor = GhostPropsCursorPair(round);
            Vector2 propPointer = GhostPropsPointer(round, cursor.First);
            Vector2 useButtonPointer = GhostPropsButtonPointer((Button)Field(round, "_use"));

            // Deactivate actor via actual native SCE ActorActivateCommand(0, 0) without locking controls.
            Pal3.Instance.Execute(new ActorActivateCommand(0, 0));
            Assert.That((bool)Field(round, "_nativePlayerActorEnabled"), Is.False);
            Assert.That((bool)Field(round, "_fixedControls"), Is.False);

            // Board click while actor is inactive must not queue destination or path.
            GhostClickBoard(round, boardPoint);
            Assert.That((Vector3?)Field(round, "_destination"), Is.Null);
            Assert.That(((Vector2Int[])Field(round, "_playerPath")).Length, Is.Zero);

            // Throw prop slot 1 (纸钱) across Primary, Secondary, and UI Use button while inactive.
            yield return GhostPropsSelect(round, 1);
            yield return TitleGhostFrame(round, 0.02f, new MiniGameInput { Primary = true, PointerPosition = propPointer });
            yield return TitleGhostFrame(round, 0.02f, new MiniGameInput { Secondary = true, PointerPosition = propPointer });
            GhostPropsPressUseBeforeTheDriver(round, useButtonPointer, touch: false);
            yield return TitleGhostFrame(round, 0.02f);

            Assert.That(GhostPropsStock(1), Is.EqualTo(3));
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(-1));
            Assert.That((float)Field(round, "_throwRemaining"), Is.Zero);
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(725f));
            Assert.That((Vector3)Field(round, "_aim"), Is.EqualTo(parkedAim));
            Assert.That((bool)Field(round, "_nativeEntryHeadingCompatible"), Is.False);
            Assert.That(GhostPropsStates(round).Count, Is.Zero);

            // Throw prop slot 2 (火折子), blood slot 0 (血咒), and mirror slot 4 (镜子) while inactive.
            yield return GhostPropsSelect(round, 2);
            yield return TitleGhostFrame(round, 0.02f, new MiniGameInput { Secondary = true, PointerPosition = propPointer });
            Assert.That(GhostPropsStock(2), Is.EqualTo(2));
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(-1));
            Assert.That((float)Field(round, "_throwRemaining"), Is.Zero);
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));

            yield return GhostPropsSelect(round, 0);
            yield return TitleGhostFrame(round, 0.02f, new MiniGameInput { Primary = true, PointerPosition = propPointer });
            Assert.That((int)Field(round, "_hp"), Is.EqualTo(hpBefore));
            Assert.That(GhostPropsStates(round).Count, Is.Zero);

            yield return GhostPropsSelect(round, 4);
            yield return TitleGhostFrame(round, 0.02f, new MiniGameInput { Primary = true, PointerPosition = propPointer });
            Assert.That(GhostPropsStock(4), Is.EqualTo(2));
            Assert.That((float)Field(round, "_mirror"), Is.Zero);
            Assert.That(GhostPropsStates(round).Count, Is.Zero);

            // Reactivate actor via actual native SCE ActorActivateCommand(0, 1): no stale move or delayed throw.
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Assert.That((bool)Field(round, "_nativePlayerActorEnabled"), Is.True);
            for (int frame = 0; frame < 4; frame++)
            {
                yield return TitleGhostFrame(round, 0.05f);
            }

            Assert.That((Vector3?)Field(round, "_destination"), Is.Null);
            Assert.That(((Vector2Int[])Field(round, "_playerPath")).Length, Is.Zero);
            Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(parkedPosition));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(725f));
            Assert.That((Vector3)Field(round, "_aim"), Is.EqualTo(parkedAim));
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(-1));
            Assert.That((float)Field(round, "_throwRemaining"), Is.Zero);
            Assert.That(GhostPropsStock(1), Is.EqualTo(3));
            Assert.That(GhostPropsStates(round).Count, Is.Zero);

            // Fresh board click resumes normally after reactivation.
            GhostClickBoard(round, boardPoint);
            Assert.That(((Vector3?)Field(round, "_destination")).HasValue, Is.True);
            Assert.That(((Vector2Int[])Field(round, "_playerPath")).Length, Is.GreaterThan(0));
            for (int frame = 0; frame < 6; frame++)
            {
                yield return TitleGhostFrame(round, 0.05f);
            }

            Vector3 movedPosition = (Vector3)Field(round, "_position");
            Assert.That(
                Vector2.Distance(
                    new Vector2(movedPosition.x, movedPosition.z),
                    new Vector2(parkedPosition.x, parkedPosition.z)),
                Is.GreaterThan(0.1f),
                "Fresh board click after actor reactivation must move the player.");

            // Fresh prop throw resumes normally without any hang from prior rejected uses.
            yield return GhostPropsSelect(round, 1);
            var freshCursor = GhostPropsCursorPair(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput
            {
                Secondary = true,
                PointerPosition = GhostPropsPointer(round, freshCursor.First),
            });
            Assert.That(GhostPropsStock(1), Is.EqualTo(2));
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(1));
            Assert.That((float)Field(round, "_throwRemaining"), Is.GreaterThan(0f));
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("z10"));

            yield return GhostPropsReleaseRealWork(round);
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
            GhostPropsAssertModel(round, (GhostHuntPropState)GhostPropsStates(round)[0], "DJ02");
            AssertQaAudioMuted();
        }
    }
}
#endif
