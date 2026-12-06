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
    using Core.DataReader.Nav;
    using Engine.Extensions;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GhostAcceptedMovementUpdatesHeadingBloodMirrorAndExportWhileBlockedAimOnlyAndUnmovedPreserveYaw()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var sharedMirror = new GhostMirrorStateScope();
            using var scope = new TitleGhostScope();

            Pal3.Instance.Execute(new ActorRotateFacingCommand(0, 725));
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostMirrorPurchase(round, 1);

            GhostFixtureStartAndPark(round, GhostMechanicsFreePoint(round));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(725f));
            Assert.That((bool)Field(round, "_nativeEntryHeadingCompatible"), Is.False);

            // Zero-delta input must not move or overwrite raw entry yaw.
            yield return TitleGhostFrame(round, 0f, new MiniGameInput { Direction = Vector2.right });
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(725f));
            Assert.That((bool)Field(round, "_nativeEntryHeadingCompatible"), Is.False);

            // Aim-only mode ground click selects virtual prop target without changing player yaw.
            GhostMechanicsSet(round, "_aimOnly", true);
            GhostScreen(round).Point?.Invoke(new Vector2(40f, 30f));
            yield return TitleGhostFrame(round, .02f);
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(725f));
            Assert.That((bool)Field(round, "_nativeEntryHeadingCompatible"), Is.False);
            GhostMechanicsSet(round, "_aimOnly", false);

            // Blocked movement against an unwalkable cardinal boundary must preserve raw yaw.
            var map = (Tilemap)Field(round, "_map");
            var layer = map.GetLayer(0);
            (Vector3 Position, Vector2 Direction)? blockedCase = null;
            Vector2[] cardinals = { Vector2.right, Vector2.left, Vector2.up, Vector2.down };
            for (int y = 1; y < layer.Height - 1 && !blockedCase.HasValue; y++)
            {
                for (int x = 1; x < layer.Width - 1 && !blockedCase.HasValue; x++)
                {
                    var tile = new Vector2Int(x, y);
                    if (!map.TryGetTile(tile, 0, out NavTile info) || !info.IsWalkable())
                        continue;
                    Vector3 tilePos = map.GetWorldPosition(tile, 0);
                    foreach (Vector2 dir in cardinals)
                    {
                        Vector3 pushed = tilePos + new Vector3(dir.x, 0f, dir.y) * .5f;
                        if (!(bool)Call(round, "Walkable", pushed))
                        {
                            blockedCase = (tilePos, dir);
                            break;
                        }
                    }
                }
            }
            Assert.That(blockedCase.HasValue, Is.True, "Installed y01 NAV must contain a walkable boundary tile.");
            Call(round, "SetPlayerNativePosition", blockedCase.Value.Position);
            Vector3 beforeBlocked = (Vector3)Field(round, "_position");
            yield return TitleGhostFrame(round, .05f, new MiniGameInput { Direction = blockedCase.Value.Direction });
            Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(beforeBlocked));
            Assert.That((float)Field(round, "_nativePlayerYaw"), Is.EqualTo(725f));
            Assert.That((bool)Field(round, "_nativeEntryHeadingCompatible"), Is.False);

            // Move to an open area and verify accepted directional input updates yaw, aim, and body forward.
            Vector3 open = GhostMechanicsFreePoint(round);
            Call(round, "SetPlayerNativePosition", open);
            Vector2 moveDir = cardinals.First(dir => (bool)Call(round, "Walkable", open + new Vector3(dir.x, 0f, dir.y) * .5f));
            Vector3 beforeMove = (Vector3)Field(round, "_position");
            yield return TitleGhostFrame(round, .05f, new MiniGameInput { Direction = moveDir });
            Vector3 deltaMove = (Vector3)Field(round, "_position") - beforeMove;
            Assert.That(new Vector2(deltaMove.x, deltaMove.z).magnitude, Is.GreaterThan(.05f));
            float expectedYaw = Mathf.Atan2(-deltaMove.x, deltaMove.z) * Mathf.Rad2Deg;
            Assert.That(Mathf.Abs(Mathf.DeltaAngle((float)Field(round, "_nativePlayerYaw"), expectedYaw)), Is.LessThan(.01f));
            Assert.That((bool)Field(round, "_nativeEntryHeadingCompatible"), Is.True);
            Vector3 aimAfterMove = (Vector3)Field(round, "_aim");
            Vector3 expectedDir = new Vector3(deltaMove.x, 0f, deltaMove.z).normalized;
            Assert.That(Vector3.Dot(aimAfterMove.normalized, expectedDir), Is.GreaterThan(.9999f));
            Assert.That(Vector3.Dot(GhostRecoveryPlayer(round).Root.transform.forward.normalized, expectedDir), Is.GreaterThan(.9999f));

            // Click-to-move / destination path movement in a different direction updates yaw too.
            Vector2 secondDir = cardinals.First(dir => dir != moveDir &&
                (bool)Call(round, "Walkable", (Vector3)Field(round, "_position") + new Vector3(dir.x, 0f, dir.y) * 1.2f));
            Vector3 pathTarget = (Vector3)Field(round, "_position") + new Vector3(secondDir.x, 0f, secondDir.y) * 1.2f;
            Call(round, "SetDestination", pathTarget);
            Vector3 pathDelta = Vector3.zero;
            for (int frame = 0; frame < 8 && new Vector2(pathDelta.x, pathDelta.z).magnitude <= .05f; frame++)
            {
                Vector3 frameStart = (Vector3)Field(round, "_position");
                yield return TitleGhostFrame(round, .05f);
                pathDelta = (Vector3)Field(round, "_position") - frameStart;
            }
            Assert.That(new Vector2(pathDelta.x, pathDelta.z).magnitude, Is.GreaterThan(.05f));
            float expectedPathYaw = Mathf.Atan2(-pathDelta.x, pathDelta.z) * Mathf.Rad2Deg;
            Assert.That(Mathf.Abs(Mathf.DeltaAngle((float)Field(round, "_nativePlayerYaw"), expectedPathYaw)), Is.LessThan(.01f));
            Vector3 pathExpectedDir = new Vector3(pathDelta.x, 0f, pathDelta.z).normalized;
            Assert.That(Vector3.Dot(GhostRecoveryPlayer(round).Root.transform.forward.normalized, pathExpectedDir), Is.GreaterThan(.9999f));

            // Blood prop yaw, mirror quad forward, and native-frame export all reflect the updated movement heading.
            float movedYaw = (float)Field(round, "_nativePlayerYaw");
            yield return GhostPropsSelect(round, 0);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            var blood = GhostPropsStates(round).Cast<GhostHuntPropState>().Single(prop => prop.ItemType == 0);
            Assert.That(blood.RotationY, Is.EqualTo(movedYaw).Within(.001f));

            yield return GhostPropsSelect(round, 4);
            yield return GhostMirrorUse(round);
            yield return TitleGhostFrame(round, .125f);
            GameBoxVector3[] quad = GhostMirrorQuad(GhostMirrorState(round));
            Vector3 quadForwardUnity = (quad[2].ToUnityPosition() - quad[1].ToUnityPosition()).normalized;
            Assert.That(Vector3.Dot(quadForwardUnity, pathExpectedDir), Is.GreaterThan(.999f));

            NativePlayerEntryPose exported = round.CaptureNativeFramePlayerPose();
            Assert.That(exported.NativeYawDegrees, Is.EqualTo(movedYaw));
            Assert.That(exported.CompatibleHeading, Is.True);

            // Explicit native SCE 23 yaw control preserves strict non-compatible discrete proof.
            round.SetNativeFramePlayerYaw(45f);
            NativePlayerEntryPose scripted = round.CaptureNativeFramePlayerPose();
            Assert.That(scripted.NativeYawDegrees, Is.EqualTo(45f));
            Assert.That(scripted.CompatibleHeading, Is.False);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GhostModeToggleFromPendingTrapCancelsAndRefundsAcrossUiButtonAndControllerInput()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            var inventory = Get<InventoryManager>();

            foreach (bool useUiButton in new[] { false, true })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                int before = inventory.GetTotalMoney();
                Assert.That(before, Is.GreaterThanOrEqualTo(1000));
                int paperBefore = GhostPropsStock(1);
                Vector3 anchor = GhostMechanicsFreePoint(round);
                GhostMechanicsSet(round, "_selected", 1);
                GhostMechanicsSet(round, "_position", anchor);

                // First step of a two-step trap creates _placingTrap and debits the wallet.
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                Assert.That(Field(round, "_placingTrap"), Is.Not.Null);
                Assert.That(GhostMechanicsList(round, "_traps").Count, Is.EqualTo(1));
                int trapCost = before - inventory.GetTotalMoney();
                Assert.That(trapCost, Is.GreaterThan(0));
                Assert.That((int)Field(round, "_refundableTrapSpend"), Is.EqualTo(trapCost));

                // Switching to Props mode via either UI button or controller Toggle cancels & refunds pending trap.
                if (useUiButton)
                {
                    ((Button)Field(round, "_mode")).onClick.Invoke();
                    yield return TitleGhostFrame(round);
                }
                else
                    yield return TitleGhostFrame(round, input: new MiniGameInput { Toggle = true });

                Assert.That((bool)Field(round, "_propsMode"), Is.True);
                Assert.That(Field(round, "_placingTrap"), Is.Null, "Mode toggle must clear pending placement.");
                Assert.That(GhostMechanicsList(round, "_traps").Count, Is.Zero);
                Assert.That(GhostMechanicsOwners(round).GetOwner(anchor), Is.EqualTo(byte.MaxValue));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before), "Canceling pending trap on mode toggle refunds wallet.");
                Assert.That((int)Field(round, "_refundableTrapSpend"), Is.Zero);

                // Select prop 1 (纸钱, 200文) and press Primary/Buy button: must purchase prop, never confirm trap.
                yield return TitleGhostFrame(round, input: new MiniGameInput { Next = true });
                Assert.That((int)Field(round, "_prop"), Is.EqualTo(1));
                if (useUiButton)
                {
                    ((Button)Field(round, "_use")).onClick.Invoke();
                    yield return TitleGhostFrame(round);
                }
                else
                    yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });

                Assert.That(GhostPropsStock(1), Is.EqualTo(paperBefore + 1), "Props mode Primary must buy the prop.");
                Assert.That(GhostMechanicsList(round, "_traps").Count, Is.Zero);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before - 200));

                // Leaving editing opens exit confirmation immediately (not a stale trap cancel) and preserves wallet conservation.
                yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
                Assert.That((bool)Field(round, "_confirmEditingExit"), Is.True);
                yield return ArmTitleGhostChoice(round);
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                Assert.That(Get<MiniGameHost>().Current, Is.Null);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before - 200),
                    "Confirmed exit must conserve exact wallet minus prop purchase.");
            }

            // Overflow edge case: if wallet cannot accept pending trap refund, mode toggle refuses to hide _placingTrap.
            GhostHuntRound overflowRound = OpenTitleGhost(0);
            try
            {
                yield return ReadyTitleGhost(overflowRound);
                Vector3 anchor = GhostMechanicsFreePoint(overflowRound);
                GhostMechanicsSet(overflowRound, "_selected", 0);
                GhostMechanicsSet(overflowRound, "_position", anchor);
                yield return TitleGhostFrame(overflowRound, input: new MiniGameInput { Primary = true });
                object pending = Field(overflowRound, "_placingTrap");
                Assert.That(pending, Is.Not.Null);
                int currentMoney = inventory.GetTotalMoney();
                Assert.That(inventory.TryApplyInventoryChanges(new Dictionary<int, long>(), int.MaxValue - currentMoney), Is.True);
                yield return TitleGhostFrame(overflowRound, input: new MiniGameInput { Toggle = true });
                Assert.That((bool)Field(overflowRound, "_propsMode"), Is.False,
                    "When refund overflows wallet, mode toggle must not enter Props mode with a hidden pending trap.");
                Assert.That(Field(overflowRound, "_placingTrap"), Is.SameAs(pending));
            }
            finally
            {
                GhostScreen(overflowRound).Dispose();
            }

            AssertQaAudioMuted();
        }
    }
}
#endif
