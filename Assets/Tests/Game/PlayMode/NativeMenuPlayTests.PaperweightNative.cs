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
    using System.Security.Cryptography;
    using System.Reflection;
    using System.Runtime.CompilerServices;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Sce;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Data;
    using Dev;
    using Engine.Extensions;
    using Engine.Services;
    using Input;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Dialogue;
    using GameSystems.Inventory;
    using GameSystems.Minimap;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using Settings;
    using TMPro;
    using UnityEngine;
    using UnityEngine.Events;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    using BattleModel = global::Pal3.Battle;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator PaperweightNativeDeskPointerSelectorDispatchesTheActualApproachAndSelection()
        {
            using var devices = new PaperweightDevices();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var progress = new NativeWaterProcessProgressScope();
            using var world = new LegacyCheckpointWorldScope();
            using var files = new SceneStorageSlotScope();
            using var source = new PaperweightSource();
            using var probe = new PaperweightProbe();
            yield return PaperweightFixture("8", new Vector2Int(17, 7));
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            var desk = (PaperweightDeskObject)scene.GetSceneObject(20);
            // Isolate the selected desk from overlapping investigative OBBs.
            // A hit on20 alone does not prove it wins the native nearest-center
            // selector when other authored objects lie on the same camera ray.
            foreach (SceneObject peer in scene.GetSceneObjects().Where(item => item.IsActivated && !ReferenceEquals(item, desk) &&
                         (SavingPointInteractionRules.HasNativeInvestigationFlag(item.ObjectInfo) || (int)item.ObjectInfo.Type == 47)).ToArray())
                scene.Execute(new SceneActivateObjectCommand(peer.ObjectInfo.Id, 0));
            PaperweightAssertNativeDeskApproach(scene, desk, PaperweightPlayer(scene));
            NativeMinimapObjectMap.NativeObb box = (NativeMinimapObjectMap.NativeObb)Field(desk, "_bounds");
            Quaternion rotation = new Core.Primitives.GameBoxVector3(desk.ObjectInfo.GameBoxXRotation,
                desk.ObjectInfo.GameBoxYRotation, desk.ObjectInfo.GameBoxZRotation).ToUnityQuaternion();
            Vector3 center = desk.ScriptMovementPosition + rotation *
                new Core.Primitives.GameBoxVector3(box.Transform.m03, box.Transform.m13, box.Transform.m23).ToUnityPosition();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            var transform = camera.GetCameraTransform();
            Vector3 position = transform.Position;
            Quaternion orientation = transform.Rotation;
            var gameplay = Get<PlayerGamePlayManager>();
            object previousTap = Field(gameplay, "_lastInputTapPosition");
            try
            {
                transform.Position = center + new Vector3(6, 7, -9);
                transform.LookAt(center);
                var unityCamera = (UnityEngine.Camera)Field(camera, "_camera");
                Vector2 tap = unityCamera.WorldToScreenPoint(center);
                Ray ray = camera.GetScreenPointRay(tap);
                var map = Get<MinimapManager>().GetInteractionObjectMap(scene);
                map.Refresh();
                Assert.That(map.TryGetInvestigationRayHit(desk.ObjectInfo.Id, ray, out _), Is.True);
                int[] candidates = scene.GetAuthoredNativeObjects()
                    .Where(info => SavingPointInteractionRules.HasNativeInvestigationFlag(info) || (int)info.Type == 47)
                    .Where(info => map.TryGetInvestigationRayHit(info.Id, ray, out _)).Select(info => (int)info.Id).ToArray();
                Assert.That(candidates, Is.EqualTo(new[] { desk.ObjectInfo.Id }), "Qualify the actual selected object before testing dispatch.");
                SceneObject selected = scene.GetSceneObject(candidates.Single());
                Assert.That(selected, Is.SameAs(desk));
                Assert.That(selected, Is.TypeOf<PaperweightDeskObject>());
                Assert.That((int)selected.ObjectInfo.Type, Is.EqualTo(47));
                Assert.That(Call(gameplay, "SelectNativeInteractionActor", (Ray?)ray), Is.Null);
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, (Vector2?)tap);
                Assert.That((bool)Call(gameplay, "TryInteractWithTappedTarget"), Is.True,
                    "The selected type47 must dispatch, instead of falling through to ground movement.");
                float deadline = Time.realtimeSinceStartup + 45f;
                while (scene.NativePaperweightSelection?.Phase != GameScene.PaperweightSelectionPhase.Waiting)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline),
                        "The real pointer route must approach, run1301 and register this desk.");
                    var dialogue = (CanvasGroup)Field(Get<DialogueManager>(), "_dialogueCanvasGroup");
                    if (dialogue.alpha > .9f)
                        yield return NaturalOpeningKey(Key.Space);
                    else
                        yield return null;
                }
                Assert.That(scene.NativePaperweightSelection.Desk, Is.SameAs(desk));
                Assert.That(probe.Hints, Is.EqualTo(1));
                Assert.That(Get<MainMenu>().IsOpen, Is.False);
            }
            finally
            {
                typeof(PlayerGamePlayManager).GetField("_lastInputTapPosition", Members).SetValue(gameplay, previousTap);
                transform.Position = position;
                transform.Rotation = orientation;
            }
            AssertQaAudioMuted();
        }

        // Controlled late-chapter component route, not a new-story walkthrough.
        // Initial placement and explicit lifecycle/range vectors use public
        // commands. Every positive desk submission is ordinary inventory UI.
        [UnityTest, Category("LocalGameData"), Timeout(900000)]
        public IEnumerator PaperweightNativeM19OrdinaryInventoryPlacesThreeItemsAndRestoresTheExit()
        {
            using var devices = new PaperweightDevices();
            using var errors = new WaterSlotsErrors();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var progress = new NativeWaterProcessProgressScope();
            using var world = new LegacyCheckpointWorldScope();
            using var files = new SceneStorageSlotScope();
            using var source = new PaperweightSource();
            using var probe = new PaperweightProbe();
            using var events = new NaturalOpeningEvents();
            yield return PaperweightFixture("1", new Vector2Int(287, 122), prepareRouteParty: true);
            yield return PaperweightWalkTile(new Vector2Int(287, 119), events);
            yield return new WaitForSecondsRealtime(1.1f);
            yield return PaperweightPortal(9, 1001, "8", probe, events);
            PaperweightAssertM19Rows();
            var stock = Get<InventoryManager>();
            Assert.That(stock.GetQuantity(6657), Is.EqualTo(2));
            Assert.That(stock.GetQuantity(6659), Is.EqualTo(1));
            Assert.That(stock.GetQuantity(6658), Is.EqualTo(1));
            yield return PaperweightPlace(20, 4, 6657, "mouse", probe, events);
            Assert.That(stock.GetQuantity(6657), Is.EqualTo(1));
            PaperweightAssertActive(1, 0, 0);

            yield return PaperweightUseRepelFromOrdinaryInventory();
            yield return PaperweightPortal(2, 1002, "1", probe, events);
            yield return PaperweightSaveAt36AndReload(probe, events);
            foreach (var tile in PaperweightPoint36Waypoints.Reverse())
                yield return PaperweightWalkTile(tile, events);
            yield return PaperweightWalkTile(new Vector2Int(287, 119), events);
            yield return PaperweightPortal(9, 1001, "8", probe, events);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneObject(20).ObjectInfo.Times, Is.Zero);
            PaperweightAssertActive(1, 0, 0);
            Assert.That(stock.GetQuantity(6657), Is.EqualTo(1));
            yield return PaperweightPlace(21, 6, 6659, "pad", probe, events);
            PaperweightAssertActive(1, 0, 1);
            Assert.That(stock.GetQuantity(6659), Is.Zero);
            Assert.That(stock.GetAllItems().Any(pair => pair.Key == 6659), Is.False, "An exhausted actual inventory row is erased.");
            yield return PaperweightPlace(22, 5, 6658, "touch", probe, events);
            PaperweightAssertActive(1, 1, 1);
            Assert.That(probe.NormalFinished.Count(runner => runner.ScriptId == 1303), Is.EqualTo(1));
            Assert.That(probe.WrongHints, Is.Zero);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneObject(26).IsActivated, Is.True);
            int quantity = stock.GetQuantity(6658);
            // A real repeated opcode124 must not replay a consumed desk.
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(22));
            yield return null;
            yield return null;
            Assert.That(stock.GetQuantity(6658), Is.EqualTo(quantity));
            Assert.That(Get<SceneManager>().GetCurrentScene().NativePaperweightSelection, Is.Null);
            Assert.That(probe.NormalFinished.Count(runner => runner.ScriptId == 1303), Is.EqualTo(1));
            yield return PaperweightPortal(26, 1067, "3", probe, events);
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m19", "3"), Is.True);
            Assert.That(probe.NormalFinished.Count(runner => runner.ScriptId == 1067), Is.EqualTo(1));
            Assert.That(PaperweightReady(), Is.True);
            source.AssertUnchanged();
            PaperweightArtifact("route.json", new
            {
                events = probe.Events,
                items = stock.GetAllItems().ToArray(),
                state = Get<GameStateManager>().GetCurrentState().ToString()
            });
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator PaperweightNativeSpecialEligibilityAndCancelKeepOrdinaryInventorySemantics()
        {
            using var devices = new PaperweightDevices();
            using var errors = new WaterSlotsErrors();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var progress = new NativeWaterProcessProgressScope();
            using var world = new LegacyCheckpointWorldScope();
            using var source = new PaperweightSource();
            using var probe = new PaperweightProbe();
            using var events = new NaturalOpeningEvents();
            yield return PaperweightFixture("8", new Vector2Int(14, 20));
            yield return PaperweightOpenDesk(20, probe, events);
            var scene = Get<SceneManager>().GetCurrentScene();
            var lease = scene.NativePaperweightSelection;
            var stock = Get<InventoryManager>();
            int expected = stock.GetQuantity(6657), wrong = stock.GetQuantity(6659);
            yield return PaperweightInventory("mouse");
            yield return Activate(NamedRow("ItemRow 6659"), "mouse");
            // The control metadata remains 使用; the displayed quest action is
            // 放置. Unlike ButtonFor, this query deliberately includes disabled controls.
            Button rejected = View().Content.GetComponentsInChildren<UI.NativeMenus.NativeMenuControl>()
                .Where(control => control.Label == "使用").Select(control => control.GetComponent<Button>()).Single();
            Assert.That(rejected, Is.Not.Null);
            Assert.That(rejected.GetComponentsInChildren<TextMeshProUGUI>(true).Any(text => text.text == "放置"), Is.True);
            Assert.That(rejected.interactable, Is.False, "Wrong special inventory row is visible but cannot naturally publish a wrong result.");
            // This direct negative is stopped by the disabled UI wrapper.
            // Check owner admission separately without publishing a positive
            // or a naturally impossible wrong result.
            rejected.onClick.Invoke();
            Assert.That(lease.CanSelect(6659), Is.False);
            Assert.That(lease.TrySubmit(6659), Is.False, "Negative admission only; no wrong result is injected.");
            yield return null;
            Assert.That(lease.Phase, Is.EqualTo(GameScene.PaperweightSelectionPhase.Waiting));
            Assert.That(stock.GetQuantity(6657), Is.EqualTo(expected));
            Assert.That(stock.GetQuantity(6659), Is.EqualTo(wrong));
            Assert.That(probe.WrongHints, Is.Zero);
            Assert.That(scene.GetSceneObject(20).ObjectInfo.Times, Is.EqualTo(1));
            PaperweightAssertActive(0, 0, 0);

            var actors = Get<PlayerProgressManager>();
            Pal3.Instance.Execute(new ActorSetAttributeValueCommand(0, 0, 1));
            int medicine = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(item => item.Type == ItemType.Healing && item.TargetRangeType == TargetRangeType.FirstPartySingle)
                .Select(item => (int)item.Id).First(id => actors.TryGetFieldItem(id, out var item) &&
                    item.AttributeImpacts.TryGetValue(ActorAttributeType.Hp, out var effect) && effect.Value > 0);
            Assert.That(stock.TryAdd(medicine, 2), Is.True);
            int beforeMedicine = stock.GetQuantity(medicine);
            yield return Activate(NamedRow("PropTab 恢复"), "touch");
            yield return Activate(NamedRow("ItemRow " + medicine), "touch");
            yield return Activate(ButtonFor("使用"), "touch");
            yield return Activate(ButtonFor(actors.GetName(0)), "touch");
            Assert.That(actors.GetCurrentAttributes(0)[0], Is.GreaterThan(1));
            Assert.That(stock.GetQuantity(medicine), Is.EqualTo(beforeMedicine - 1));
            yield return Activate(ButtonFor("返回"), "pad");
            yield return Activate(NamedRow("PropTab 特殊"), "pad");
            Assert.That(scene.NativePaperweightSelection, Is.SameAs(lease));
            yield return Activate(NamedRow("ItemRow 6657"), "mouse");
            PaperweightCapture("Paperweight-special-qualified");
            yield return Activate(ButtonFor("返回游戏"), "mouse");
            yield return Wait(() => PaperweightReady(), "ordinary inventory close retires its selection without a refund");
            Assert.That(scene.NativePaperweightSelection, Is.Null);
            Assert.That(lease.HasWork, Is.False);
            Assert.That(stock.GetQuantity(6657), Is.EqualTo(expected));
            Assert.That(stock.GetQuantity(6659), Is.EqualTo(wrong));
            Assert.That(stock.GetQuantity(medicine), Is.EqualTo(beforeMedicine - 1));
            Assert.That(scene.GetSceneObject(20).ObjectInfo.Times, Is.EqualTo(1));
            PaperweightAssertActive(0, 0, 0);
            // A plain new inventory session must not retain the quest capability.
            yield return PaperweightInventory("mouse");
            yield return Activate(NamedRow("ItemRow 6657"), "mouse");
            Assert.That(View().Content.GetComponentsInChildren<UI.NativeMenus.NativeMenuControl>()
                .Where(control => control.Label == "使用").Select(control => control.GetComponent<Button>()).Single().interactable, Is.False);
            yield return Activate(ButtonFor("返回游戏"), "mouse");
            yield return PaperweightOpenDesk(20, probe, events);
            yield return PaperweightInventory("mouse");
            yield return Activate(NamedRow("ItemRow 6657"), "mouse");
            Action oldUse = PaperweightCaptureClick(ButtonFor("使用"));
            Assert.That(stock.TryTake(6657, expected), Is.True, "Controlled competing consumer removes the real stock, not the selection result.");
            oldUse.Invoke();
            yield return null;
            Assert.That(stock.GetQuantity(6657), Is.Zero);
            Assert.That(scene.GetSceneObject(20).ObjectInfo.Times, Is.EqualTo(1));
            PaperweightAssertActive(0, 0, 0);
            Get<MainMenu>().HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            source.AssertUnchanged();
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(600000)]
        public IEnumerator PaperweightNativeRetiredSelectionCannotCompleteAgainstAReplacement()
        {
            using var devices = new PaperweightDevices();
            using var errors = new WaterSlotsErrors();
            using var poses = new GhostEntryProcessIsolation();
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var progress = new NativeWaterProcessProgressScope();
            using var world = new LegacyCheckpointWorldScope();
            using var source = new PaperweightSource();
            using var probe = new PaperweightProbe();
            using var events = new NaturalOpeningEvents();
            yield return PaperweightFixture("8", new Vector2Int(14, 20));
            yield return PaperweightOpenDesk(20, probe, events);
            var scene = Get<SceneManager>().GetCurrentScene();
            var retired = scene.NativePaperweightSelection;
            yield return PaperweightInventory("mouse");
            yield return Activate(NamedRow("ItemRow 6657"), "mouse");
            Action oldUse = PaperweightCaptureClick(ButtonFor("使用"));
            Action oldRow = PaperweightCaptureClick(NamedRow("ItemRow 6657"));
            Get<MainMenu>().HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            yield return PaperweightOpenDesk(21, probe, events);
            var current = scene.NativePaperweightSelection;
            yield return PaperweightInventory("mouse");
            oldUse.Invoke();
            oldRow.Invoke();
            yield return null;
            Assert.That(current.IsCurrent, Is.True, "An old page/use capability may not close/cancel a newer ordinary menu lease.");
            Assert.That(Get<MainMenu>().IsOpen, Is.True);
            Assert.That(retired.HasWork, Is.False);
            Assert.That(Get<InventoryManager>().GetQuantity(6657), Is.EqualTo(2));
            PaperweightAssertActive(0, 0, 0);
            Get<MainMenu>().HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);

            // No result + actual key movement outside the resource-derived
            // range must cancel; a later submitted result is a separate vector.
            yield return PaperweightOpenDesk(20, probe, events);
            var noResult = scene.NativePaperweightSelection;
            var desk = (PaperweightDeskObject)scene.GetSceneObject(20);
            Vector3 far = PaperweightFindFarTile(scene, desk, clear: true, minimum: 5.5f).World;
            yield return Pal3ANaturalWalk(() => far, .3f, null, 0, null, events);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
            Assert.That(Vector3.ProjectOnPlane(PaperweightPlayer(scene).Transform.Position - far, Vector3.up).magnitude,
                Is.LessThanOrEqualTo(.35f), "Reach the actual far endpoint by ordinary input before claiming range cancellation.");
            Assert.That(noResult.IsOutOfRange(), Is.True);
            yield return Wait(() => !noResult.HasWork, "no-result far range retires through the normal poll");
            Assert.That(Get<InventoryManager>().GetQuantity(6657), Is.EqualTo(2));
            Assert.That(desk.ObjectInfo.Times, Is.EqualTo(1));
            PaperweightAssertActive(0, 0, 0);

            // Submit via the current production button synchronously, then
            // put the actor outside the range before the next coroutine frame.
            // This is a controlled scheduling endpoint, not natural UI travel.
            yield return PaperweightOpenDesk(20, probe, events);
            var captured = scene.NativePaperweightSelection;
            yield return PaperweightInventory("mouse");
            yield return Activate(NamedRow("ItemRow 6657"), "mouse");
            Button submit = ButtonFor("使用");
            Assert.That(submit.interactable, Is.True);
            submit.onClick.Invoke();
            Assert.That(captured.Phase, Is.EqualTo(GameScene.PaperweightSelectionPhase.Submitted));
            var farTile = PaperweightFindFarTile(scene, desk, clear: true, minimum: 5.5f);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, farTile.Tile.x, farTile.Tile.y));
            Assert.That(captured.IsOutOfRange(), Is.True);
            yield return PaperweightAwaitCheckAndLink(scene, desk, 4, captured, 2);
            Assert.That(Get<InventoryManager>().GetQuantity(6657), Is.EqualTo(1));

            // Explicit hide and rebuild are allocation/generation retirement,
            // distinct from the preceding range-only captured-positive vector.
            yield return PaperweightOpenDesk(21, probe, events);
            var hidden = scene.NativePaperweightSelection;
            scene.Execute(new SceneActivateObjectCommand(21, 0));
            yield return null;
            Assert.That(hidden.IsCurrent || hidden.HasWork, Is.False);
            Assert.That(Get<InventoryManager>().GetQuantity(6659), Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(6).ObjectInfo.InitActive, Is.Zero);
            scene.RestoreObjectState(21);
            Assert.That(scene.GetSceneObject(21), Is.Not.SameAs(hidden.Desk));
            Assert.That(hidden.IsCurrent, Is.False);

            // Fresh independent fixture retains the actual hidden47, approach
            // and live command path. No85-show or near-table start substitutes.
            yield return PaperweightFixture("8", new Vector2Int(14, 20));
            scene = Get<SceneManager>().GetCurrentScene();
            desk = (PaperweightDeskObject)scene.GetSceneObject(20);
            scene.Execute(new SceneActivateObjectCommand(20, 0));
            var start = PaperweightFindFarTile(scene, desk, clear: true, minimum: 5.5f, qualifySurface: true);
            PaperweightWaypoint(scene, start.Tile);
            Vector3 actualStart = PaperweightPlayer(scene).Transform.Position;
            int oldHints = probe.Hints;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(20));
            yield return Wait(() => scene.NativePaperweightSelection?.Phase == GameScene.PaperweightSelectionPhase.Waiting,
                "hidden47 actual opcode124 far clear approach reaches and registers");
            var approached = scene.NativePaperweightSelection;
            Assert.That(Vector3.ProjectOnPlane(PaperweightPlayer(scene).Transform.Position - actualStart, Vector3.up).magnitude, Is.GreaterThan(1f));
            Assert.That(desk.IsActivated, Is.False, "Touch2 must approach hidden47 without showing it.");
            Assert.That(probe.Hints, Is.EqualTo(oldHints), "Touch2 skips player hint1301.");
            scene.Execute(new SceneActivateObjectCommand(20, 0));
            yield return null;
            Assert.That(approached.HasWork, Is.False, "Repeated explicit hide of an already hidden desk still retires its owner.");
            var blocked = PaperweightFindFarTile(scene, desk, clear: false, minimum: 5.5f, qualifySurface: true);
            PaperweightWaypoint(scene, blocked.Tile);
            int notesBeforeBlockedRequest = probe.Notes.Count;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(20));
            yield return null;
            yield return null;
            Assert.That(probe.Notes.Skip(notesBeforeBlockedRequest), Is.EqualTo(new[] { "距离太远" }),
                "Fresh A datascript/lang.txt outdist value must be requested exactly once by actual blocked124, not by the pure diagnostic predicate.");
            var information = Get<global::Pal3.Game.UI.InformationManager>();
            var nativeInformation = Field(information, "_nativeInformation");
            var actualNoteText = (TextMeshProUGUI)Field(nativeInformation, "_noteText");
            var actualNoteGroup = (RectTransform)Field(nativeInformation, "_note");
            yield return Wait(() => actualNoteText != null && actualNoteText.isActiveAndEnabled &&
                actualNoteGroup != null && actualNoteGroup.gameObject.activeInHierarchy &&
                actualNoteText.text.Contains("距离太远"), "actual native outdist text becomes visible through InformationManager");
            Debug.Log("PAPERWEIGHT_NOTE_VISIBLE_DIAGNOSTIC " + JsonConvert.SerializeObject(new
            {
                text = actualNoteText.text,
                alpha = actualNoteText.alpha,
                active = actualNoteText.isActiveAndEnabled && actualNoteGroup.gameObject.activeInHierarchy,
                frame = Time.frameCount,
            }));
            Assert.That(scene.NativePaperweightSelection, Is.Null, "Actual blocked preline cannot register/debit remotely.");
            Assert.That(PaperweightReady(), Is.True, "Failed touch2 approach must release its Cutscene/control ownership without a forced state change.");
            Assert.That(desk.IsActivated, Is.False);
            Assert.That(Get<InventoryManager>().GetQuantity(6657), Is.EqualTo(2));
            Assert.That(desk.ObjectInfo.Times, Is.EqualTo(1));
            Assert.That(probe.Hints, Is.EqualTo(oldHints));

            // Native434D80 observes departure from player state4. A real Stop
            // can finish that same valid owner; it is not a stale-owner test.
            yield return PaperweightFixture("8", new Vector2Int(14, 20));
            scene = Get<SceneManager>().GetCurrentScene();
            yield return PaperweightOpenDesk(20, probe, events);
            yield return PaperweightInventory("mouse");
            yield return Activate(NamedRow("ItemRow 6657"), "mouse");
            yield return Activate(ButtonFor("使用"), "mouse");
            yield return Wait(() => scene.NativePaperweightSelection?.Phase == GameScene.PaperweightSelectionPhase.Checking,
                "actual Check begins before interrupted-action vector");
            var interrupted = scene.NativePaperweightSelection;
            Assert.That(PaperweightPlayer(scene).GetComponent<ActorActionController>().NativeActionIsWaiting, Is.True);
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(0));
            yield return new WaitForSecondsRealtime(2f);
            Assert.That(scene.GetSceneObject(4).ObjectInfo.InitActive, Is.EqualTo(1), "Same-owner action departure follows the native state-exit completion contract.");
            Assert.That(Get<InventoryManager>().GetQuantity(6657), Is.EqualTo(1), "A committed debit is not an invented refund on cancellation.");
            Assert.That(scene.GetSceneObject(20).ObjectInfo.Times, Is.Zero);
            Assert.That(interrupted.HasWork, Is.False);
            Assert.That(PaperweightReady(), Is.True);

            // Invalidate an allocation while its actual Check waiter is
            // outstanding, then make that old waiter finish. This is distinct
            // from Stop with an otherwise valid owner immediately above.
            yield return PaperweightFixture("8", new Vector2Int(14, 20));
            scene = Get<SceneManager>().GetCurrentScene();
            yield return PaperweightOpenDesk(20, probe, events);
            yield return PaperweightInventory("mouse");
            yield return Activate(NamedRow("ItemRow 6657"), "mouse");
            yield return Activate(ButtonFor("使用"), "mouse");
            yield return Wait(() => scene.NativePaperweightSelection?.Phase == GameScene.PaperweightSelectionPhase.Checking,
                "a live actual Check is required before the stale completion negative");
            var staleCheck = scene.NativePaperweightSelection;
            Assert.That(PaperweightPlayer(scene).GetComponent<ActorActionController>().NativeActionIsWaiting, Is.True);
            int oldFollowups = probe.NormalFinished.Count(runner => runner.ScriptId == 1303);
            scene.Execute(new SceneActivateObjectCommand(20, 0));
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(0));
            yield return new WaitForSecondsRealtime(2f);
            Assert.That(staleCheck.HasWork || staleCheck.IsCurrent, Is.False);
            Assert.That(scene.GetSceneObject(4).ObjectInfo.InitActive, Is.Zero);
            Assert.That(probe.NormalFinished.Count(runner => runner.ScriptId == 1303), Is.EqualTo(oldFollowups));
            Assert.That(Get<InventoryManager>().GetQuantity(6657), Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(20).ObjectInfo.Times, Is.Zero);
            Assert.That(PaperweightReady(), Is.True);

            yield return PaperweightAllocationGate(probe);
            yield return PaperweightFixture("8", new Vector2Int(14, 20));
            scene = Get<SceneManager>().GetCurrentScene();
            yield return PaperweightOpenDesk(20, probe, events);
            var leaving = scene.NativePaperweightSelection;
            // Deliberate public scene-lifetime negative, not the positive1002 route.
            Pal3.Instance.Execute(new SceneLoadCommand("m19", "1"));
            yield return Wait(PaperweightReady, "public scene leave retires old pending selection");
            Assert.That(leaving.HasWork, Is.False);
            Assert.That(Get<SceneManager>().GetCurrentScene().NativePaperweightSelection, Is.Null);
            yield return PaperweightFixture("8", new Vector2Int(14, 20));
            scene = Get<SceneManager>().GetCurrentScene();
            yield return PaperweightOpenDesk(20, probe, events);
            var reset = scene.NativePaperweightSelection;
            Pal3.Instance.Execute(new ResetGameStateCommand());
            yield return null;
            Assert.That(reset.HasWork, Is.False);
            Assert.That(reset.IsCurrent, Is.False);
            oldUse.Invoke();
            oldRow.Invoke();
            Assert.That(reset.HasWork, Is.False);
            source.AssertUnchanged();
            AssertQaAudioMuted();
        }

        private static IEnumerator PaperweightAllocationGate(PaperweightProbe probe)
        {
            yield return PaperweightFixture("8", new Vector2Int(14, 20));
            var scene = Get<SceneManager>().GetCurrentScene();
            // Controlled extra allocation, not a claim that shipped M19 has
            // duplicate IDs. Actual scene/factory/allocation scan/body are used;
            // the natural three-item positive remains exclusively ordinary UI.
            ScnObjectInfo copied = NativeObjectInfo.Copy(scene.GetSceneObject(4).ObjectInfo);
            copied.InitActive = 0;
            var duplicate = (PaperweightObject)NativeChestAllocationInvoke(typeof(SceneBase), scene,
                "CreateSceneObjectAllocation", copied);
            NativeChestAllocationInvoke(typeof(SceneBase), scene, "RegisterSceneObjectAllocation", duplicate);
            Assert.That(scene.ContainsNativeAllocation(duplicate), Is.True);
            Assert.That(scene.GetSceneObjects().Count(item => item.ObjectInfo.Id == 4), Is.EqualTo(2));
            Assert.That(scene.GetSceneObject(4), Is.Not.SameAs(duplicate));
            int before = probe.NormalFinished.Count(runner => runner.ScriptId == 1303);
            try
            {
                foreach (int id in new[] { 4, 5, 6 })
                {
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(id));
                    yield return null;
                    yield return null;
                }
                PaperweightAssertActive(1, 1, 1);
                Assert.That(duplicate.ObjectInfo.InitActive, Is.Zero);
                Assert.That(probe.NormalFinished.Count(runner => runner.ScriptId == 1303), Is.EqualTo(before),
                    "The inactive matching duplicate allocation must block the actual full-allocation join.");
                Assert.That(scene.GetSceneObject(26).IsActivated, Is.False);
                Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride("m19", "8", 4, out var first), Is.True);
                Assert.That(first.IsActivated, Is.True, "The inactive extra row cannot overwrite the first ID owner's checkpoint.");
                var context = new InteractionContext
                {
                    CorrelationId = Guid.NewGuid(),
                    InitObjectId = 4,
                    CurrentScene = scene,
                    PlayerActorGameEntity = PaperweightPlayer(scene),
                    StartedByPlayer = false,
                };
                // Only this explicit artificial-allocation rule leg calls the
                // reference-qualified48 body; it is not a UI placement claim.
                duplicate.EnqueueNativePaperweightInteraction(context);
                yield return Wait(() => probe.NormalFinished.Count(runner => runner.ScriptId == 1303) == before + 1,
                    "The final matching allocation releases the actual27/1303 successor");
                Assert.That(duplicate.IsActivated, Is.True);
                Assert.That(duplicate.ObjectInfo.ScriptActivated, Is.EqualTo(copied.ScriptActivated));
                Assert.That(duplicate.ObjectInfo.Times, Is.EqualTo(255));
                scene.Execute(new SceneActivateObjectCommand(4, 0));
                Assert.That(scene.GetSceneObject(4).IsActivated, Is.False);
                Assert.That(duplicate.IsActivated, Is.True, "The public ID command still selects the first allocation.");
                duplicate.EnqueueNativePaperweightInteraction(context);
                yield return null;
                yield return null;
                Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride("m19", "8", 4, out var unchanged), Is.True);
                Assert.That(unchanged.IsActivated, Is.False, "Secondary48 activation must not steal a first-ID override.");
                Assert.That(probe.NormalFinished.Count(runner => runner.ScriptId == 1303), Is.EqualTo(before + 1));
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(4));
                yield return Wait(() => probe.NormalFinished.Count(runner => runner.ScriptId == 1303) == before + 2,
                    "A later legal all-active48 admission is not a permanent one-shot latch");
            }
            finally
            {
                duplicate.Deactivate();
                // It remains scene-owned: the following fixture Reset (or the
                // outer cleanup after an assertion failure) disposes that row.
            }
        }

        private sealed class PaperweightDevices : IDisposable
        {
            private readonly HashSet<InputDevice> _before = InputSystem.devices.ToHashSet();
            private readonly InputDevice _previous;

            internal PaperweightDevices()
            {
                var owner = UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?.GetAllRegisteredServices()
                    .OfType<InputManager>().FirstOrDefault();
                _previous = owner?.GetLastActiveInputDevice() ?? (InputDevice)Keyboard.current ?? Mouse.current;
            }

            public void Dispose()
            {
                // Includes devices created by Boot/the shared input helpers;
                // leave every pre-existing native or virtual device intact.
                foreach (var device in InputSystem.devices.Where(device => !_before.Contains(device) && !device.native).ToArray())
                    if (device.added)
                        InputSystem.RemoveDevice(device);
                var owner = UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?.GetAllRegisteredServices()
                    .OfType<InputManager>().FirstOrDefault();
                if (owner == null)
                    return;
                typeof(InputManager).GetField("_lastActiveInputDevice", Members).SetValue(owner, _previous is { added: true } ? _previous : null);
                if (_previous is { added: true })
                    Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(_previous));
            }
        }

        private static Action PaperweightCaptureClick(Button button)
        {
            // Controlled retained-callback negative, not proof that production
            // queues callbacks after Clear. Snapshot the actual nonempty use/row
            // listeners; retaining UnityEvent itself would be vacuous because
            // NativeMenuView.Clear removes that event's runtime listeners.
            MethodInfo prepare = typeof(UnityEventBase).GetMethod("PrepareInvoke", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(prepare, Is.Not.Null);
            var calls = ((IEnumerable)prepare.Invoke(button.onClick, null)).Cast<object>().ToArray();
            Assert.That(calls, Is.Not.Empty);
            var captured = calls.Select(call =>
            {
                MethodInfo invoke = call.GetType().GetMethod("Invoke", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    binder: null, types: new[] { typeof(object[]) }, modifiers: null);
                Assert.That(invoke, Is.Not.Null, "The captured actual Unity callback must expose Invoke(object[]).");
                return (Call: call, Invoke: invoke);
            }).ToArray();
            return () =>
            {
                foreach (var call in captured)
                    call.Invoke.Invoke(call.Call, new object[] { Array.Empty<object>() });
            };
        }

        private static bool PaperweightReady() => Get<SceneManager>().GetCurrentScene() != null &&
            Get<GameStateManager>().GetCurrentState() == GameState.Gameplay &&
            Get<ScriptManager>().GetNumberOfRunningScripts() == 0 &&
            Get<PlayerActorManager>().IsPlayerInputEnabled() && Get<PlayerActorManager>().IsPlayerActorControlEnabled();

        private static Engine.Core.Abstraction.IGameEntity PaperweightPlayer(GameScene scene) =>
            scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId());

        private static IEnumerator PaperweightFixture(string room, Vector2Int initial, bool prepareRouteParty = false)
        {
            Get<MainMenu>().HideMenu();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Get<SaveManager>().IsAutoSaveEnabled = false;
            // Controlled legitimate late-chapter value, not an attempt to
            // navigate the entire earlier story or rewrite an entry script.
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, 190402);
            for (int actor = 0; actor < 4; actor++)
                Get<TeamManager>().AddActor((PlayerActorId)actor);
            if (prepareRouteParty)
            {
                Assert.That(Get<GameSettings>().IsTurnBasedCombatEnabled, Is.True);
                var actors = Get<PlayerProgressManager>();
                var items = Get<GameResourceProvider>().GetGameItemInfos();
                var stockBeforeLoad = Get<InventoryManager>();
                var chapterLoadout = new Dictionary<int, (int Weapon, int Hat, int Cloth, int Shoes)>
                {
                    // Declared controlled Lv60 initial fixture (gear assigned before SceneLoadCommand; 6204x16+6230x8 seeded once after M19 load before route, no post-load reseed).
                    // Verified pre-M19 (0x8000 <= 190402) PAL3A DealScript shop tiers/callers (does not claim natural gold/acquisition or strict minimal necessity):
                    // - q02/q04/q10 >= 150100 (q02:5011/5021, q04:5011/5021, q10:5011/5021): 82107, 80112, 80113, 84120, 84018, 83117, 83014;
                    // - late q09 >= 120100 / >= 180300 (q09:5011/5021) or Q04/nn01 (q04:5022): 84020, 83015, 84121, 83118, 82306, 82206, 82406;
                    // - earlier q05/q06 or earlier-phase shops (q05:5011, q06:5011, q02/q04/q09 earlier tiers): hats 80011, 80013.
                    // Replaces empty/Ch.1 armor (DEF 263-273 on actors 0-2) after closed runtime-v6 Battle #2 (1x7412+4x7410) had a Turn-1 two-actor collapse (party:0/2) and full GameOver at tick 1532 under basic-Attack-only input.
                    [0] = (82107, 80011, 84020, 83015), // 大夏龙雀, 太极天冠, 青龙宝甲, 魅影神靴
                    [1] = (82206, 80112, 84120, 83117), // 百炼锤, 天蚕发带, 凤纹披风, 鲨皮靴
                    [2] = (82306, 80113, 84121, 83118), // 紫竹巴乌, 夜光七彩兜, 圣灵披风, 冰蚕鞋
                    [3] = (82406, 80013, 84018, 83014), // 破邪爪, 玄天帽, 癸鬼袍, 王乔仙履
                };
                foreach (PlayerActorId actor in Get<TeamManager>().GetActorsInTeam())
                {
                    int id = (int)actor;
                    var gear = chapterLoadout[id];
                    Pal3.Instance.Execute(new PlayerSetProgressCommand(id, 60, gear.Weapon));
                    Assert.That(actors.GetLevel(id), Is.EqualTo(60));
                    Assert.That(actors.GetEquipment(id, EquipmentSlot.Weapon), Is.EqualTo(gear.Weapon));
                    foreach (var piece in new[] { (EquipmentSlot.Hat, gear.Hat), (EquipmentSlot.Clothing, gear.Cloth), (EquipmentSlot.Shoes, gear.Shoes) })
                    {
                        Assert.That(stockBeforeLoad.TryAdd(piece.Item2, 1), Is.True);
                        Assert.That(actors.TryEquip(id, piece.Item1, piece.Item2), Is.True);
                        Assert.That(actors.GetEquipment(id, piece.Item1), Is.EqualTo(piece.Item2));
                    }
                }
                Assert.That(items[6204].Type, Is.EqualTo(ItemType.Healing));
                Assert.That(items[6230].Type, Is.EqualTo(ItemType.Healing));
                Assert.That(actors.TryGetFieldItem(6204, out _), Is.True);
                Assert.That(actors.TryGetFieldItem(6230, out _), Is.True);
                Debug.Log("PAPERWEIGHT_ROUTE_PARTY controlled initial fixture: Lv60 full 4-slot gear (weapon/hat/clothing/shoes) assigned before SceneLoadCommand(m19); recovery stock 6204x16+6230x8 seeded once after M19 scene load before route starts, no post-load reseed.");
            }
            Pal3.Instance.Execute(new SceneLoadCommand("m19", room));
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "original M19 entry ends without ClearScripts");
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetSceneInfo().Is("m19", room), Is.True);
            Assert.That((int)scene.GetSceneInfo().SceneType, Is.EqualTo(2));
            PaperweightWaypoint(scene, initial);
            var stock = Get<InventoryManager>();
            Assert.That(stock.TryApplyInventoryChanges(new Dictionary<int, long>
            {
                [6657] = 2L - stock.GetQuantity(6657),
                [6659] = 1L - stock.GetQuantity(6659),
                [6658] = 1L - stock.GetQuantity(6658),
            }), Is.True);
            if (prepareRouteParty)
            {
                Assert.That(stock.TryApplyInventoryChanges(new Dictionary<int, long>
                {
                    [6204] = 16L - stock.GetQuantity(6204),
                    [6230] = 8L - stock.GetQuantity(6230),
                }), Is.True);
            }
            yield return null;
            Assert.That(PaperweightReady(), Is.True);
            Assert.That(Get<SaveManager>().CanSave(), Is.False);
            AssertQaAudioMuted();
        }

        private static void PaperweightWaypoint(GameScene scene, Vector2Int tile)
        {
            Assert.That(scene.GetTilemap().TryGetTile(tile, 0, out var raw) && raw.IsWalkable() &&
                raw.DistanceToNearestObstacle > 1, Is.True, "A controlled endpoint must be on real layer0 NAV.");
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            Physics.SyncTransforms();
        }

        private static IEnumerator PaperweightWalkTile(Vector2Int tile, NaturalOpeningEvents events)
        {
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetTilemap().TryGetTile(tile, 0, out var raw) && raw.IsWalkable(), Is.True);
            Vector3 target = scene.GetTilemap().GetWorldPosition(tile, 0);
            PaperweightFieldTrace("beforeWaypoint", scene, tile);
            float deadline = Time.realtimeSinceStartup + 300f;
            do
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "The same actual waypoint, including any real battle, must finish within a bounded deadline.");
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                if (Get<GameStateManager>().GetCurrentState() == GameState.Combat)
                {
                    yield return PaperweightWinRouteCombat(scene);
                    yield return PaperweightHealRoutePartyViaMenu();
                }
                Assert.That(PaperweightReady(), Is.True, "Only a genuine settled Gameplay owner may resume ordinary walking.");
                yield return Pal3ANaturalWalk(() => target, .25f, null, 0, null, events);
            }
            while (Get<GameStateManager>().GetCurrentState() == GameState.Combat);
            PaperweightFieldTrace("afterWaypoint", scene, tile);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
            Assert.That(PaperweightPlayer(scene).GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.Zero);
            Assert.That(Vector3.ProjectOnPlane(PaperweightPlayer(scene).Transform.Position - target, Vector3.up).magnitude,
                Is.LessThanOrEqualTo(.3f), "Do not continue after a path interrupted before its actual waypoint.");
            Assert.That(PaperweightReady(), Is.True);
        }

        private static IEnumerator PaperweightHealRoutePartyViaMenu()
        {
            Assert.That(PaperweightReady(), Is.True);
            var actors = Get<PlayerProgressManager>();
            var team = Get<TeamManager>().GetActorsInTeam().Select(actor => (int)actor).ToArray();
            int[] injured = team.Where(id => actors.GetCurrentAttributes(id)[0] < actors.GetMaximumAttributes(id)[0]).ToArray();
            int[] poisoned = team.Where(id => actors.GetFieldPoison(id).HasValue).ToArray();
            if (injured.Length == 0 && poisoned.Length == 0)
                yield break;

            var stock = Get<InventoryManager>();
            int healBefore = stock.GetQuantity(6204);
            int cureBefore = stock.GetQuantity(6230);
            Assert.That(healBefore, Is.GreaterThanOrEqualTo(injured.Length), "Declared route medicine stock must cover real menu healing.");
            Assert.That(cureBefore, Is.GreaterThanOrEqualTo(poisoned.Length), "Declared route antidote stock must cover real menu poison cure.");

            yield return NaturalOpeningKey(Key.U);
            yield return Wait(() => Get<MainMenu>().IsOpen, "ordinary menu for post-battle route recovery");
            yield return Activate(ButtonFor("物品"), "mouse");
            yield return Activate(NamedRow("PropTab 恢复"), "mouse");

            if (injured.Length > 0)
            {
                yield return Activate(NamedRow("ItemRow 6204"), "mouse");
                yield return Activate(ButtonFor("使用"), "mouse");
                foreach (int id in injured)
                {
                    int beforeQty = stock.GetQuantity(6204);
                    int beforeHp = actors.GetCurrentAttributes(id)[0];
                    int maxHp = actors.GetMaximumAttributes(id)[0];
                    yield return Activate(ButtonFor(actors.GetName(id)), "mouse");
                    Assert.That(stock.GetQuantity(6204), Is.EqualTo(beforeQty - 1));
                    Assert.That(actors.GetCurrentAttributes(id)[0], Is.EqualTo(maxHp));
                    Assert.That(actors.GetCurrentAttributes(id)[0], Is.GreaterThan(beforeHp));
                }
                yield return Activate(ButtonFor("返回"), "mouse");
            }

            if (poisoned.Length > 0)
            {
                yield return Activate(NamedRow("ItemRow 6230"), "mouse");
                yield return Activate(ButtonFor("使用"), "mouse");
                foreach (int id in poisoned)
                {
                    int beforeQty = stock.GetQuantity(6230);
                    yield return Activate(ButtonFor(actors.GetName(id)), "mouse");
                    Assert.That(stock.GetQuantity(6230), Is.EqualTo(beforeQty - 1));
                    Assert.That(actors.GetFieldPoison(id), Is.Null);
                }
                yield return Activate(ButtonFor("返回"), "mouse");
            }

            yield return Activate(ButtonFor("返回游戏"), "mouse");
            yield return Wait(() => PaperweightReady(), "ordinary recovery menu closes back to settled Gameplay");
            Debug.Log("PAPERWEIGHT_ROUTE_MENU_RECOVERY " + JsonConvert.SerializeObject(new
            {
                injured,
                poisoned,
                healStock = new[] { healBefore, stock.GetQuantity(6204) },
                cureStock = new[] { cureBefore, stock.GetQuantity(6230) },
                hp = team.Select(id => new[] { actors.GetCurrentAttributes(id)[0], actors.GetMaximumAttributes(id)[0] }).ToArray(),
            }));
        }

        [Test]
        public void PaperweightWalkTurnStickRuleClearsDeadzoneStaysWalkAndNormalizesDirection()
        {
            Assert.That(PaperweightComputeWalkTurnStick(Vector2.zero, 0.15f, 0.975f), Is.EqualTo(Vector2.zero));
            foreach ((float deadzoneMin, float deadzoneMax) in new[] { (0.15f, 0.975f), (0.125f, 0.925f) })
            {
                foreach (Vector2 direction in new[]
                {
                    new Vector2(1f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(-1f, 1f),
                    new Vector2(-0.68f, 0.73f),
                    new Vector2(0.25f, -0.95f),
                })
                {
                    Vector2 stick = PaperweightComputeWalkTurnStick(direction, deadzoneMin, deadzoneMax);
                    float rawMagnitude = stick.magnitude;
                    float processed = PaperweightEstimateStickDeadzoneProcessedMagnitude(rawMagnitude, deadzoneMin, deadzoneMax);
                    Assert.That(float.IsFinite(stick.x) && float.IsFinite(stick.y), Is.True);
                    Assert.That(rawMagnitude, Is.GreaterThan(deadzoneMin).And.LessThan(deadzoneMax));
                    Assert.That(processed, Is.GreaterThan(0.01f).And.LessThan(0.7f));
                    Assert.That(Vector2.Angle(stick.normalized, direction.normalized), Is.LessThan(0.01f));
                }
            }
        }

        [Test]
        public void PaperweightHudPlanHandlesEvadePoisonRecoveryAndAdmissibleCosts()
        {
            var poisonThreat = new PaperweightHudDecisionSnapshot(
                actorId: "party:3",
                defaultAttackTarget: "enemy:3",
                allies: new[]
                {
                    new PaperweightHudActorState("party:3", 400, 625, alive: true, hasEvade: false, hasBarrier: false, hasPoison: true),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:3", 381, 920, alive: true, hasEvade: true, hasBarrier: false, hasPoison: false),
                },
                abilities: new[]
                {
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Skill, 4407, 0, BattleModel.BattleTargetRange.OpponentAll, 800, 0, curesPoison: false, isMagic: false, stock: 0, admissible: false),
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Magic, 322, 4, BattleModel.BattleTargetRange.OpponentAll, 55, 0, curesPoison: false, isMagic: true, stock: 0, admissible: true),
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Item, 6204, 0, BattleModel.BattleTargetRange.OwnSingle, 0, 100, curesPoison: false, isMagic: false, stock: 10, admissible: true),
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Item, 6230, 0, BattleModel.BattleTargetRange.OwnSingle, 0, 0, curesPoison: true, isMagic: false, stock: 8, admissible: true),
                },
                canAttack: true);
            PaperweightHudPlan curePlan = PaperweightSelectHudPlan(poisonThreat);
            Assert.That(curePlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Item));
            Assert.That(curePlan.AbilityId, Is.EqualTo(6230));
            Assert.That(curePlan.TargetId, Is.EqualTo("party:3"));

            var criticalHp = new PaperweightHudDecisionSnapshot(
                actorId: "party:3",
                defaultAttackTarget: "enemy:3",
                allies: new[]
                {
                    new PaperweightHudActorState("party:3", 200, 625, alive: true, hasEvade: false, hasBarrier: false, hasPoison: true),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:3", 381, 920, alive: true, hasEvade: true, hasBarrier: false, hasPoison: false),
                },
                abilities: poisonThreat.Abilities,
                canAttack: true);
            PaperweightHudPlan healPlan = PaperweightSelectHudPlan(criticalHp);
            Assert.That(healPlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Item));
            Assert.That(healPlan.AbilityId, Is.EqualTo(6204));
            Assert.That(healPlan.TargetId, Is.EqualTo("party:3"));

            var duplicateHealSuppressed = new PaperweightHudDecisionSnapshot(
                actorId: "party:0",
                defaultAttackTarget: "enemy:3",
                allies: new[]
                {
                    new PaperweightHudActorState("party:0", 550, 550, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                    new PaperweightHudActorState("party:3", 200, 625, alive: true, hasEvade: false, hasBarrier: false, hasPoison: true,
                        hasPendingHeal: true, hasPendingPoisonCure: true),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:3", 381, 920, alive: true, hasEvade: true, hasBarrier: false, hasPoison: false),
                },
                abilities: poisonThreat.Abilities,
                canAttack: true);
            PaperweightHudPlan noDupHealPlan = PaperweightSelectHudPlan(duplicateHealSuppressed);
            Assert.That(noDupHealPlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Magic));
            Assert.That(noDupHealPlan.AbilityId, Is.EqualTo(322));

            var singleEvadeNoSp = new PaperweightHudDecisionSnapshot(
                actorId: "party:3",
                defaultAttackTarget: "enemy:3",
                allies: new[]
                {
                    new PaperweightHudActorState("party:3", 625, 625, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:3", 381, 920, alive: true, hasEvade: true, hasBarrier: false, hasPoison: false),
                },
                abilities: poisonThreat.Abilities,
                canAttack: true);
            PaperweightHudPlan evadeMagicPlan = PaperweightSelectHudPlan(singleEvadeNoSp);
            Assert.That(evadeMagicPlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Magic));
            Assert.That(evadeMagicPlan.AbilityId, Is.EqualTo(322));
            Assert.That(evadeMagicPlan.Category, Is.EqualTo(4));

            var multiEnemyAoe = new PaperweightHudDecisionSnapshot(
                actorId: "party:3",
                defaultAttackTarget: "enemy:0",
                allies: new[]
                {
                    new PaperweightHudActorState("party:0", 550, 550, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                    new PaperweightHudActorState("party:3", 625, 625, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:0", 920, 920, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                    new PaperweightHudActorState("enemy:1", 860, 860, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                abilities: new[]
                {
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Skill, 4403, 0, BattleModel.BattleTargetRange.OpponentAll, 300, 0, curesPoison: false, isMagic: false, stock: 0, admissible: true),
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Skill, 4407, 0, BattleModel.BattleTargetRange.OpponentAll, 800, 0, curesPoison: false, isMagic: false, stock: 0, admissible: true),
                },
                canAttack: true);
            PaperweightHudPlan aoePlan = PaperweightSelectHudPlan(multiEnemyAoe);
            Assert.That(aoePlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Skill));
            Assert.That(aoePlan.AbilityId, Is.EqualTo(4407));

            var mixedEvadeSwitch = new PaperweightHudDecisionSnapshot(
                actorId: "party:0",
                defaultAttackTarget: "enemy:0",
                allies: new[]
                {
                    new PaperweightHudActorState("party:0", 550, 550, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:0", 920, 920, alive: true, hasEvade: true, hasBarrier: false, hasPoison: false),
                    new PaperweightHudActorState("enemy:1", 500, 860, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                abilities: new[]
                {
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Magic, 306, 1, BattleModel.BattleTargetRange.OpponentSingle, 28, 0, curesPoison: false, isMagic: true, stock: 0, admissible: true),
                },
                canAttack: true);
            PaperweightHudPlan switchTargetPlan = PaperweightSelectHudPlan(mixedEvadeSwitch);
            Assert.That(switchTargetPlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Attack));
            Assert.That(switchTargetPlan.TargetId, Is.EqualTo("enemy:1"));

            var cleanFallback = new PaperweightHudDecisionSnapshot(
                actorId: "party:0",
                defaultAttackTarget: "enemy:1",
                allies: new[]
                {
                    new PaperweightHudActorState("party:0", 550, 550, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                enemies: new[]
                {
                    new PaperweightHudActorState("enemy:1", 400, 860, alive: true, hasEvade: false, hasBarrier: false, hasPoison: false),
                },
                abilities: new[]
                {
                    new PaperweightHudAbilityCandidate(PaperweightHudPlanKind.Magic, 306, 1, BattleModel.BattleTargetRange.OpponentSingle, 28, 0, curesPoison: false, isMagic: true, stock: 0, admissible: true),
                },
                canAttack: true);
            PaperweightHudPlan fallbackPlan = PaperweightSelectHudPlan(cleanFallback);
            Assert.That(fallbackPlan.Kind, Is.EqualTo(PaperweightHudPlanKind.Attack));
            Assert.That(fallbackPlan.TargetId, Is.EqualTo("enemy:1"));
        }

        private enum PaperweightHudPlanKind
        {
            Attack,
            Skill,
            Magic,
            Item,
        }

        private readonly struct PaperweightHudActorState
        {
            internal readonly string Id;
            internal readonly int Hp;
            internal readonly int MaxHp;
            internal readonly bool Alive;
            internal readonly bool HasEvade;
            internal readonly bool HasBarrier;
            internal readonly bool HasPoison;
            internal readonly bool HasPendingHeal;
            internal readonly bool HasPendingPoisonCure;

            internal PaperweightHudActorState(string id, int hp, int maxHp, bool alive, bool hasEvade, bool hasBarrier, bool hasPoison,
                bool hasPendingHeal = false, bool hasPendingPoisonCure = false)
            {
                Id = id;
                Hp = hp;
                MaxHp = maxHp;
                Alive = alive;
                HasEvade = hasEvade;
                HasBarrier = hasBarrier;
                HasPoison = hasPoison;
                HasPendingHeal = hasPendingHeal;
                HasPendingPoisonCure = hasPendingPoisonCure;
            }
        }

        private readonly struct PaperweightHudAbilityCandidate
        {
            internal readonly PaperweightHudPlanKind Kind;
            internal readonly int AbilityId;
            internal readonly int Category;
            internal readonly BattleModel.BattleTargetRange Range;
            internal readonly int DamagePower;
            internal readonly int HealPower;
            internal readonly bool CuresPoison;
            internal readonly bool IsMagic;
            internal readonly int Stock;
            internal readonly bool Admissible;

            internal PaperweightHudAbilityCandidate(PaperweightHudPlanKind kind, int abilityId, int category,
                BattleModel.BattleTargetRange range, int damagePower, int healPower, bool curesPoison, bool isMagic, int stock, bool admissible)
            {
                Kind = kind;
                AbilityId = abilityId;
                Category = category;
                Range = range;
                DamagePower = damagePower;
                HealPower = healPower;
                CuresPoison = curesPoison;
                IsMagic = isMagic;
                Stock = stock;
                Admissible = admissible;
            }

            internal bool IsMultiEnemy => Range is BattleModel.BattleTargetRange.OpponentAll
                or BattleModel.BattleTargetRange.OpponentRow
                or BattleModel.BattleTargetRange.OpponentColumn;
        }

        private sealed class PaperweightHudDecisionSnapshot
        {
            internal readonly string ActorId;
            internal readonly string DefaultAttackTarget;
            internal readonly IReadOnlyList<PaperweightHudActorState> Allies;
            internal readonly IReadOnlyList<PaperweightHudActorState> Enemies;
            internal readonly IReadOnlyList<PaperweightHudAbilityCandidate> Abilities;
            internal readonly bool CanAttack;

            internal PaperweightHudDecisionSnapshot(string actorId, string defaultAttackTarget,
                IReadOnlyList<PaperweightHudActorState> allies, IReadOnlyList<PaperweightHudActorState> enemies,
                IReadOnlyList<PaperweightHudAbilityCandidate> abilities, bool canAttack)
            {
                ActorId = actorId;
                DefaultAttackTarget = defaultAttackTarget;
                Allies = allies;
                Enemies = enemies;
                Abilities = abilities;
                CanAttack = canAttack;
            }
        }

        private readonly struct PaperweightHudPlan
        {
            internal readonly PaperweightHudPlanKind Kind;
            internal readonly int AbilityId;
            internal readonly int Category;
            internal readonly string TargetId;
            internal readonly string Reason;

            internal PaperweightHudPlan(PaperweightHudPlanKind kind, int abilityId, int category, string targetId, string reason)
            {
                Kind = kind;
                AbilityId = abilityId;
                Category = category;
                TargetId = targetId;
                Reason = reason;
            }
        }

        private static bool PaperweightHasActivePoison(BattleModel.BattleSession session, string actorId) =>
            session.HasActiveState(actorId, BattleModel.BattleState.PoisonWater) ||
            session.HasActiveState(actorId, BattleModel.BattleState.PoisonFire) ||
            session.HasActiveState(actorId, BattleModel.BattleState.PoisonThunder) ||
            session.HasActiveState(actorId, BattleModel.BattleState.PoisonWind) ||
            session.HasActiveState(actorId, BattleModel.BattleState.PoisonEarth);

        private static bool PaperweightAbilityCuresPoison(BattleModel.BattleAbilityDefinition ability) =>
            ability.States.Any(state => state.Remove && state.State is BattleModel.BattleState.PoisonWater
                or BattleModel.BattleState.PoisonFire
                or BattleModel.BattleState.PoisonThunder
                or BattleModel.BattleState.PoisonWind
                or BattleModel.BattleState.PoisonEarth);

        private static int PaperweightAbilityDamagePower(BattleModel.BattleAbilityDefinition ability) =>
            ability.Attributes.Where(effect => effect.Attribute == 0 && effect.Value < 0).Sum(effect => -effect.Value);

        private static int PaperweightAbilityHealPower(BattleModel.BattleAbilityDefinition ability) =>
            ability.Attributes.Where(effect => effect.Attribute == 0 &&
                (effect.Mode == BattleModel.BattleValueMode.RecoverToMax || effect.Value > 0))
                .Sum(effect => effect.Mode == BattleModel.BattleValueMode.RecoverToMax ? 1000 : effect.Value);

        private static bool PaperweightIsMagicMenu(BattleModel.BattleAbilityDefinition ability) =>
            ability.SkillTypeId is 1 or 2 or 3 || (ability.SkillTypeId == -1 && ability.IsMagic);

        private static bool PaperweightCanAffordCosts(BattleModel.BattleSession session, BattleModel.BattleCommand command) =>
            session.GetCostEstimate(command).All(cost => cost.Available >= cost.Required);

        private static PaperweightHudDecisionSnapshot PaperweightBuildHudDecisionSnapshot(BattleModel.BattleSession session, string actorId)
        {
            var definitions = session.Definitions;
            var actors = session.Actors;
            var acting = actors.First(actor => actor.Id == actorId);
            var pendingHeals = new HashSet<string>(StringComparer.Ordinal);
            var pendingPoisonCures = new HashSet<string>(StringComparer.Ordinal);
            bool pendingPartyHeal = false;
            bool pendingPartyPoisonCure = false;
            if (definitions != null)
            {
                foreach (var other in actors.Where(actor => actor.Side == BattleModel.BattleSide.Ally && actor.Alive &&
                             actor.Id != actorId && actor.AbilityId > 0 &&
                             actor.CurrentAction is BattleModel.BattleAction.Item or BattleModel.BattleAction.Skill))
                {
                    var table = other.CurrentAction == BattleModel.BattleAction.Item ? definitions.Items : definitions.Skills;
                    if (!table.TryGetValue(other.AbilityId, out var inFlight))
                        continue;
                    if (PaperweightAbilityHealPower(inFlight) > 0)
                    {
                        if (inFlight.Range == BattleModel.BattleTargetRange.OwnAll)
                            pendingPartyHeal = true;
                        else if (!string.IsNullOrEmpty(other.Target))
                            pendingHeals.Add(other.Target);
                    }

                    if (PaperweightAbilityCuresPoison(inFlight))
                    {
                        if (inFlight.Range == BattleModel.BattleTargetRange.OwnAll)
                            pendingPartyPoisonCure = true;
                        else if (!string.IsNullOrEmpty(other.Target))
                            pendingPoisonCures.Add(other.Target);
                    }
                }
            }

            var allies = actors.Where(actor => actor.Side == BattleModel.BattleSide.Ally)
                .Select(actor => new PaperweightHudActorState(actor.Id, actor.Hp, actor.MaxHp, actor.Alive,
                    session.HasActiveState(actor.Id, BattleModel.BattleState.Evade),
                    session.HasActiveState(actor.Id, BattleModel.BattleState.Barrier),
                    PaperweightHasActivePoison(session, actor.Id),
                    pendingPartyHeal || pendingHeals.Contains(actor.Id),
                    pendingPartyPoisonCure || pendingPoisonCures.Contains(actor.Id)))
                .ToArray();
            var enemies = actors.Where(actor => actor.Side == BattleModel.BattleSide.Enemy)
                .Select(actor => new PaperweightHudActorState(actor.Id, actor.Hp, actor.MaxHp, actor.Alive,
                    session.HasActiveState(actor.Id, BattleModel.BattleState.Evade),
                    session.HasActiveState(actor.Id, BattleModel.BattleState.Barrier),
                    PaperweightHasActivePoison(session, actor.Id)))
                .ToArray();
            var attackQuery = new BattleModel.BattleCommand(actorId, BattleModel.BattleAction.Attack);
            string defaultAttackTarget = session.GetDefaultTarget(attackQuery);
            bool canAttack = defaultAttackTarget != null &&
                session.CanSubmit(new BattleModel.BattleCommand(actorId, BattleModel.BattleAction.Attack, defaultAttackTarget)) == null;

            var candidates = new List<PaperweightHudAbilityCandidate>();
            if (definitions != null)
            {
                bool sealedMagic = session.HasActiveState(actorId, BattleModel.BattleState.Seal);
                bool forbiddenItems = session.HasActiveState(actorId, BattleModel.BattleState.Forbidden);
                bool skillFormOk = session.FormActionDenial(actorId, BattleModel.BattleAction.Skill) == null;
                bool magicFormOk = !sealedMagic && session.FormActionDenial(actorId, BattleModel.BattleAction.Skill, magic: true) == null;
                bool itemFormOk = !forbiddenItems && session.FormActionDenial(actorId, BattleModel.BattleAction.Item) == null;
                int blockedMagicCategory = definitions.Variant == "PAL3A" && session.FiveSpiritForce == 2 && session.FiveSpiritElement != 0
                    ? BattleModel.BattleMagicSlots.Group(1 << (session.FiveSpiritElement - 1))
                    : -1;
                var magicGroups = BattleModel.BattleMagicSlots.Capture(definitions.Variant, definitions,
                        definitions.Actors[actorId].Identity, acting.Skills)
                    .GroupBy(slot => slot.SkillId)
                    .ToDictionary(group => group.Key, group => group.First().Group);

                foreach (int skillId in acting.Skills.Where(skill => skill.Mastered).Select(skill => skill.Id).Distinct())
                {
                    if (!definitions.Skills.TryGetValue(skillId, out var ability))
                        continue;
                    bool isMagic = PaperweightIsMagicMenu(ability);
                    int category = 0;
                    bool pageAdmissible = skillFormOk;
                    if (isMagic)
                    {
                        if (!magicFormOk || !magicGroups.TryGetValue(skillId, out category) || category == blockedMagicCategory)
                            pageAdmissible = false;
                    }

                    var query = new BattleModel.BattleCommand(actorId, BattleModel.BattleAction.Skill, abilityId: skillId);
                    string target = session.GetTargetCandidates(query).FirstOrDefault()?.Id;
                    var testCommand = new BattleModel.BattleCommand(actorId, BattleModel.BattleAction.Skill, target, skillId);
                    bool admissible = pageAdmissible && target != null &&
                        session.CanSubmit(testCommand) == null &&
                        PaperweightCanAffordCosts(session, testCommand);
                    candidates.Add(new PaperweightHudAbilityCandidate(
                        isMagic ? PaperweightHudPlanKind.Magic : PaperweightHudPlanKind.Skill,
                        skillId,
                        category,
                        ability.Range,
                        PaperweightAbilityDamagePower(ability),
                        PaperweightAbilityHealPower(ability),
                        PaperweightAbilityCuresPoison(ability),
                        isMagic,
                        stock: 0,
                        admissible: admissible));
                }

                foreach (var entry in session.InventoryEntries.Where(item => item.Count > 0))
                {
                    if (!definitions.Items.TryGetValue(entry.Id, out var ability) || ability.ItemType is < 1 or > 3)
                        continue;
                    var query = new BattleModel.BattleCommand(actorId, BattleModel.BattleAction.Item, abilityId: entry.Id);
                    string target = session.GetTargetCandidates(query).FirstOrDefault()?.Id;
                    var testCommand = new BattleModel.BattleCommand(actorId, BattleModel.BattleAction.Item, target, entry.Id);
                    bool admissible = itemFormOk && target != null && session.CanSubmit(testCommand) == null;
                    candidates.Add(new PaperweightHudAbilityCandidate(
                        PaperweightHudPlanKind.Item,
                        entry.Id,
                        ability.ItemType - 1,
                        ability.Range,
                        PaperweightAbilityDamagePower(ability),
                        PaperweightAbilityHealPower(ability),
                        PaperweightAbilityCuresPoison(ability),
                        isMagic: false,
                        stock: entry.Count,
                        admissible: admissible));
                }
            }

            return new PaperweightHudDecisionSnapshot(actorId, defaultAttackTarget, allies, enemies, candidates, canAttack);
        }

        private static PaperweightHudPlan PaperweightSelectHudPlan(PaperweightHudDecisionSnapshot state)
        {
            var aliveAllies = state.Allies.Where(actor => actor.Alive && actor.MaxHp > 0).ToArray();
            var aliveEnemies = state.Enemies.Where(actor => actor.Alive).ToArray();
            var nonEvadeEnemies = aliveEnemies.Where(actor => !actor.HasEvade).ToArray();
            bool anyEvadeEnemy = aliveEnemies.Any(actor => actor.HasEvade);
            bool allEnemiesEvade = aliveEnemies.Length > 0 && nonEvadeEnemies.Length == 0;
            bool anyEnemyNoBarrier = aliveEnemies.Any(actor => !actor.HasBarrier);

            // Priority 1: Critical HP recovery using existing healing stock (e.g. 6204),
            // deduplicating in-flight heals and conserving post-battle menu recovery stock.
            var criticalAlly = aliveAllies
                .Where(actor => !actor.HasPendingHeal &&
                    (actor.Hp * 100 <= actor.MaxHp * (actor.HasPoison ? 45 : 35) ||
                    (aliveAllies.Length <= 2 && actor.Hp * 100 <= actor.MaxHp * 50)))
                .OrderBy(actor => (double)actor.Hp / actor.MaxHp)
                .FirstOrDefault();
            if (criticalAlly.Id != null)
            {
                bool emergencyLastStand = aliveAllies.Length <= 2 || criticalAlly.Hp * 100 <= criticalAlly.MaxHp * 20;
                var healItem = state.Abilities
                    .Where(item => item.Kind == PaperweightHudPlanKind.Item && item.Admissible && item.Stock > 0 &&
                        (emergencyLastStand || item.Stock > 4) &&
                        item.HealPower > 0 && item.Range is BattleModel.BattleTargetRange.OwnSingle or BattleModel.BattleTargetRange.OwnAll)
                    .OrderByDescending(item => item.HealPower)
                    .FirstOrDefault();
                if (healItem.AbilityId != 0)
                {
                    return new PaperweightHudPlan(PaperweightHudPlanKind.Item, healItem.AbilityId, healItem.Category,
                        healItem.Range == BattleModel.BattleTargetRange.OwnAll ? null : criticalAlly.Id,
                        "critical-hp-item");
                }
            }

            // Priority 2: Cure active poison using existing antidote stock (e.g. 6230) when poison threatens survival,
            // skipping targets that already have an in-flight cure.
            var poisonedAlly = aliveAllies
                .Where(actor => actor.HasPoison && !actor.HasPendingPoisonCure &&
                    (actor.Hp * 100 <= actor.MaxHp * 75 || aliveAllies.Length <= 2 || anyEvadeEnemy))
                .OrderBy(actor => (double)actor.Hp / actor.MaxHp)
                .FirstOrDefault();
            if (poisonedAlly.Id != null)
            {
                var cureItem = state.Abilities
                    .Where(item => item.Kind == PaperweightHudPlanKind.Item && item.Admissible && item.Stock > 0 &&
                        (aliveAllies.Length <= 2 || item.Stock > 2) &&
                        item.CuresPoison && item.Range is BattleModel.BattleTargetRange.OwnSingle or BattleModel.BattleTargetRange.OwnAll)
                    .OrderByDescending(item => item.Stock)
                    .FirstOrDefault();
                if (cureItem.AbilityId != 0)
                {
                    return new PaperweightHudPlan(PaperweightHudPlanKind.Item, cureItem.AbilityId, cureItem.Category,
                        cureItem.Range == BattleModel.BattleTargetRange.OwnAll ? null : poisonedAlly.Id,
                        "poison-cure-item");
                }
            }

            // Priority 3: Mastered offensive AoE technique (bypasses both Evade and away-from-home),
            // preferring the smallest AoE that finishes remaining enemy HP to conserve SP across battles.
            if (aliveEnemies.Length >= 2 || anyEvadeEnemy)
            {
                int maxEnemyHp = aliveEnemies.Length > 0 ? aliveEnemies.Max(enemy => enemy.Hp) : 0;
                var aoeSkills = state.Abilities
                    .Where(item => item.Kind == PaperweightHudPlanKind.Skill && item.Admissible &&
                        item.IsMultiEnemy && item.DamagePower > 0)
                    .ToArray();
                if (aoeSkills.Length > 0)
                {
                    var finisher = aoeSkills
                        .Where(item => item.DamagePower >= maxEnemyHp + 80)
                        .OrderBy(item => item.DamagePower)
                        .FirstOrDefault();
                    var aoeSkill = finisher.AbilityId != 0
                        ? finisher
                        : aoeSkills.OrderByDescending(item => item.DamagePower).First();
                    return new PaperweightHudPlan(PaperweightHudPlanKind.Skill, aoeSkill.AbilityId, 0, null, "aoe-skill");
                }
            }

            // Priority 4: Counter Evade (or large multi-enemy pack when SP is spent) using mastered non-physical skills/magic.
            if (allEnemiesEvade)
            {
                string evadeTarget = aliveEnemies.OrderBy(actor => actor.Hp).First().Id;
                var singleSkill = state.Abilities
                    .Where(item => item.Kind == PaperweightHudPlanKind.Skill && item.Admissible && item.DamagePower > 0)
                    .OrderByDescending(item => item.DamagePower)
                    .FirstOrDefault();
                if (singleSkill.AbilityId != 0)
                {
                    return new PaperweightHudPlan(PaperweightHudPlanKind.Skill, singleSkill.AbilityId, 0,
                        singleSkill.IsMultiEnemy ? null : evadeTarget,
                        "evade-counter-skill");
                }

                if (anyEnemyNoBarrier)
                {
                    var magic = state.Abilities
                        .Where(item => item.Kind == PaperweightHudPlanKind.Magic && item.Admissible && item.DamagePower > 0)
                        .OrderByDescending(item => item.IsMultiEnemy ? 1 : 0)
                        .ThenByDescending(item => item.DamagePower)
                        .FirstOrDefault();
                    if (magic.AbilityId != 0)
                    {
                        string magicTarget = aliveEnemies.Where(actor => !actor.HasBarrier).OrderBy(actor => actor.Hp).First().Id;
                        return new PaperweightHudPlan(PaperweightHudPlanKind.Magic, magic.AbilityId, magic.Category,
                            magic.IsMultiEnemy ? null : magicTarget,
                            "evade-counter-magic");
                    }
                }
            }

            if ((aliveEnemies.Length >= 3 || (aliveEnemies.Length >= 2 && anyEvadeEnemy)) && anyEnemyNoBarrier)
            {
                var aoeMagic = state.Abilities
                    .Where(item => item.Kind == PaperweightHudPlanKind.Magic && item.Admissible &&
                        item.IsMultiEnemy && item.DamagePower > 0)
                    .OrderByDescending(item => item.DamagePower)
                    .FirstOrDefault();
                if (aoeMagic.AbilityId != 0)
                    return new PaperweightHudPlan(PaperweightHudPlanKind.Magic, aoeMagic.AbilityId, aoeMagic.Category, null, "aoe-magic");
            }

            // Priority 5: Non-critical party/ally recovery via mastered SP/MP healing when an ally is moderately injured.
            var injuredAlly = aliveAllies
                .Where(actor => !actor.HasPendingHeal && actor.Hp * 100 <= actor.MaxHp * 60)
                .OrderBy(actor => (double)actor.Hp / actor.MaxHp)
                .FirstOrDefault();
            if (injuredAlly.Id != null)
            {
                var healAbility = state.Abilities
                    .Where(item => item.Kind is PaperweightHudPlanKind.Skill or PaperweightHudPlanKind.Magic &&
                        item.Admissible && item.HealPower > 0 &&
                        item.Range is BattleModel.BattleTargetRange.OwnSingle or BattleModel.BattleTargetRange.OwnAll)
                    .OrderByDescending(item => item.Range == BattleModel.BattleTargetRange.OwnAll ? 1 : 0)
                    .ThenByDescending(item => item.HealPower)
                    .FirstOrDefault();
                if (healAbility.AbilityId != 0)
                {
                    return new PaperweightHudPlan(healAbility.Kind, healAbility.AbilityId, healAbility.Category,
                        healAbility.Range == BattleModel.BattleTargetRange.OwnAll ? null : injuredAlly.Id,
                        "moderate-heal-ability");
                }
            }

            // Priority 6: Ordinary physical Attack, explicitly avoiding Evade enemies when a non-Evade enemy exists.
            string attackTarget = state.DefaultAttackTarget;
            if (nonEvadeEnemies.Length > 0 && !nonEvadeEnemies.Any(actor => actor.Id == attackTarget))
                attackTarget = nonEvadeEnemies.OrderBy(actor => actor.Hp).First().Id;
            return new PaperweightHudPlan(PaperweightHudPlanKind.Attack, 0, 0, attackTarget,
                attackTarget != state.DefaultAttackTarget ? "attack-switch-non-evade" : "attack-default");
        }

        private static IEnumerator PaperweightGamepadPulse(Gamepad pad, params GamepadButton[] buttons)
        {
            var state = new GamepadState();
            foreach (GamepadButton button in buttons)
                state = state.WithButton(button);
            InputSystem.QueueStateEvent(pad, state);
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
        }

        private static IEnumerator PaperweightGamepadRadialConfirm(Gamepad pad, GamepadButton direction)
        {
            // On BattleHudPage.Commands, releasing D-pad to neutral resets focus to "attack".
            // Hold the radial direction while pressing Confirm, then release both to neutral.
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(direction));
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(direction).WithButton(GamepadButton.South));
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
        }

        private static object PaperweightHudPresenter(BattleManager manager)
        {
            var overlay = (BattleGameOverlay)Field(manager, "_overlay");
            object hud = overlay == null ? null : Field(overlay, "_hud");
            return hud == null ? null : Field(hud, "_presenter");
        }

        private static object PaperweightHudProp(object instance, string name) =>
            instance?.GetType().GetProperty(name, Members)?.GetValue(instance);

        private static (int Id, string Denied, int Count)[] PaperweightReadHudAbilities(object presenter)
        {
            if (presenter == null)
                return Array.Empty<(int Id, string Denied, int Count)>();
            var rows = ((IEnumerable)Call(presenter, "Abilities")).Cast<object>().ToArray();
            var result = new (int Id, string Denied, int Count)[rows.Length];
            for (int index = 0; index < rows.Length; index++)
            {
                var definition = (BattleModel.BattleAbilityDefinition)PaperweightHudProp(rows[index], "Definition");
                string denied = PaperweightHudProp(rows[index], "Denied") as string;
                int count = (int)PaperweightHudProp(rows[index], "Count");
                result[index] = (definition.Id, denied, count);
            }

            return result;
        }

        private static GamepadButton PaperweightAbilityNavigationStep(object presenter, (int Id, string Denied, int Count)[] abilities, int targetAbilityId)
        {
            int targetIndex = -1;
            int currentIndex = -1;
            string focused = PaperweightHudProp(presenter, "FocusedId") as string;
            for (int index = 0; index < abilities.Length; index++)
            {
                int id = abilities[index].Id;
                if (id == targetAbilityId)
                    targetIndex = index;
                if (focused == "ability:" + id)
                    currentIndex = index;
            }

            if (targetIndex < 0 || currentIndex < 0 || abilities.Length <= 1)
                return GamepadButton.DpadDown;
            int forward = (targetIndex - currentIndex + abilities.Length) % abilities.Length;
            int backward = (currentIndex - targetIndex + abilities.Length) % abilities.Length;
            return forward <= backward ? GamepadButton.DpadDown : GamepadButton.DpadUp;
        }

        private static IEnumerator PaperweightDriveHudTurn(BattleManager manager, BattleModel.BattleSession session,
            Gamepad pad, PaperweightBattleTrace trace, string waitingActor, PaperweightHudPlan plan)
        {
            int beforeInputs = session.RecordedInputCount;
            BattleModel.BattleAction expectedAction = plan.Kind switch
            {
                PaperweightHudPlanKind.Attack => BattleModel.BattleAction.Attack,
                PaperweightHudPlanKind.Item => BattleModel.BattleAction.Item,
                _ => BattleModel.BattleAction.Skill,
            };
            int expectedAbilityId = plan.Kind == PaperweightHudPlanKind.Attack ? 0 : plan.AbilityId;
            string desiredFocusId = "ability:" + plan.AbilityId;

            for (int step = 0; step < 32; step++)
            {
                if (manager.Session != session || manager.Results != null || session.WaitingActor != waitingActor ||
                    session.RecordedInputCount != beforeInputs)
                    yield break;
                trace.Observe("beforeGameOverAssertion", force: manager.ShowingGameOver);
                Assert.That(manager.ShowingGameOver, Is.False, "Preserve an actual defeat as a failed route.");
                if (!Application.isFocused)
                    yield return Pal3ANaturalFocusGameView();
                Assert.That(Application.isFocused, Is.True);

                object presenter = PaperweightHudPresenter(manager);
                string controller = PaperweightHudProp(presenter, "Controller") as string;
                if (presenter == null || controller != waitingActor)
                {
                    yield return null;
                    continue;
                }

                string page = PaperweightHudProp(presenter, "Page")?.ToString();
                switch (page)
                {
                    case "Commands":
                        if (plan.Kind == PaperweightHudPlanKind.Attack)
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.West);
                            yield return PaperweightGamepadPulse(pad, GamepadButton.South);
                        }
                        else
                        {
                            GamepadButton direction = plan.Kind switch
                            {
                                PaperweightHudPlanKind.Skill => GamepadButton.DpadUp,
                                PaperweightHudPlanKind.Magic => GamepadButton.DpadLeft,
                                PaperweightHudPlanKind.Item => GamepadButton.DpadDown,
                                _ => GamepadButton.DpadUp,
                            };
                            yield return PaperweightGamepadRadialConfirm(pad, direction);
                        }

                        break;

                    case "Skills":
                    {
                        if (plan.Kind != PaperweightHudPlanKind.Skill)
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.East);
                            break;
                        }

                        var abilities = PaperweightReadHudAbilities(presenter);
                        if (!abilities.Any(row => row.Id == plan.AbilityId && row.Denied == null))
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.East);
                            yield break;
                        }

                        if ((PaperweightHudProp(presenter, "FocusedId") as string) == desiredFocusId)
                            yield return PaperweightGamepadPulse(pad, GamepadButton.South);
                        else
                            yield return PaperweightGamepadPulse(pad, PaperweightAbilityNavigationStep(presenter, abilities, plan.AbilityId));
                        break;
                    }

                    case "Magic":
                    {
                        if (plan.Kind != PaperweightHudPlanKind.Magic)
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.East);
                            break;
                        }

                        if ((int)PaperweightHudProp(presenter, "Category") != plan.Category)
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.RightShoulder);
                            break;
                        }

                        var abilities = PaperweightReadHudAbilities(presenter);
                        if (!abilities.Any(row => row.Id == plan.AbilityId && row.Denied == null))
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.East);
                            yield break;
                        }

                        if ((PaperweightHudProp(presenter, "FocusedId") as string) == desiredFocusId)
                            yield return PaperweightGamepadPulse(pad, GamepadButton.South);
                        else
                            yield return PaperweightGamepadPulse(pad, PaperweightAbilityNavigationStep(presenter, abilities, plan.AbilityId));
                        break;
                    }

                    case "Items":
                    {
                        if (plan.Kind != PaperweightHudPlanKind.Item)
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.East);
                            break;
                        }

                        if ((int)PaperweightHudProp(presenter, "Category") != plan.Category)
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.RightShoulder);
                            break;
                        }

                        var abilities = PaperweightReadHudAbilities(presenter);
                        if (!abilities.Any(row => row.Id == plan.AbilityId && row.Denied == null && row.Count > 0))
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.East);
                            yield break;
                        }

                        if ((PaperweightHudProp(presenter, "FocusedId") as string) == desiredFocusId)
                            yield return PaperweightGamepadPulse(pad, GamepadButton.South);
                        else
                            yield return PaperweightGamepadPulse(pad, PaperweightAbilityNavigationStep(presenter, abilities, plan.AbilityId));
                        break;
                    }

                    case "Targets":
                    {
                        var command = (BattleModel.BattleCommand)PaperweightHudProp(presenter, "Command");
                        if (command.Action != expectedAction || command.AbilityId != expectedAbilityId)
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.East);
                            break;
                        }

                        var range = (BattleModel.BattleTargetRange)PaperweightHudProp(presenter, "Range");
                        string currentTarget = PaperweightHudProp(presenter, "Target") as string;
                        var targets = (IReadOnlyList<BattleModel.BattleActorSnapshot>)PaperweightHudProp(presenter, "Targets");
                        if (range is BattleModel.BattleTargetRange.OpponentAll or BattleModel.BattleTargetRange.OwnAll ||
                            string.IsNullOrEmpty(plan.TargetId) || currentTarget == plan.TargetId)
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.South);
                            yield return new WaitForSecondsRealtime(.04f);
                        }
                        else if (!targets.Any(target => target.Id == plan.TargetId))
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.East);
                            yield break;
                        }
                        else
                        {
                            yield return PaperweightGamepadPulse(pad, GamepadButton.RightShoulder);
                        }

                        break;
                    }

                    default:
                        yield return PaperweightGamepadPulse(pad, GamepadButton.East);
                        break;
                }
            }
        }

        private static IEnumerator PaperweightWinRouteCombat(GameScene overworld)
        {
            var manager = Get<BattleManager>();
            BattleContext finishedContext = null;
            BattleModel.BattleResult finishedResult = null;
            int completions = 0;
            void Finished(BattleContext context, BattleModel.BattleResult result)
            {
                completions++;
                finishedContext = context;
                finishedResult = result;
            }
            manager.OnBattleFinished += Finished;
            Gamepad pad = Gamepad.current;
            if (pad == null || pad.native)
                pad = InputSystem.AddDevice<Gamepad>();
            try
            {
                yield return Wait(() => manager.Session != null, "The actual route collision must create its formal BattleSession.");
                var session = manager.Session;
                var context = (BattleContext)Field(manager, "_context");
                var scenario = (BattleModel.BattleScenario)Field(session, "_scenario");
                Assert.That(context, Is.Not.Null);
                Assert.That(context.IsScriptTriggeredBattle, Is.False);
                Assert.That(context.MazeActorId, Is.Not.Null);
                Assert.That(overworld.GetActor(context.MazeActorId.Value).Info.Type, Is.EqualTo(ActorType.CombatNpc));
                Assert.That(context.EnemyIds.Any(id => id != 0), Is.True);
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(overworld));
                Debug.Log("PAPERWEIGHT_ROUTE_BATTLE " + JsonConvert.SerializeObject(new
                {
                    context.MazeActorId,
                    context.EnemyIds,
                    context.IsScriptTriggeredBattle,
                    context.BattleSceneName,
                    context.BattleMusicName,
                    seed = scenario?.Seed,
                    encounter = scenario?.Encounter.ToString(),
                }));
                var trace = new PaperweightBattleTrace(manager, session);
                trace.Observe("start", force: true);
                yield return Pal3ANaturalFocusGameView();
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                float deadline = Time.realtimeSinceStartup + 180f;
                float nextTrace = 0f;
                bool commandReady = false;
                while (manager.Session != null)
                {
                    Assert.That(manager.Session, Is.SameAs(session));
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Actual HUD combat/settlement timed out; never force a result or tick the session manually.");
                    trace.Observe("beforeGameOverAssertion", force: manager.ShowingGameOver);
                    Assert.That(manager.ShowingGameOver, Is.False, "Preserve an actual defeat as a failed route.");
                    Assert.That(Time.timeScale, Is.EqualTo(1f));
                    if (!Application.isFocused)
                        yield return Pal3ANaturalFocusGameView();
                    Assert.That(Application.isFocused, Is.True);
                    if (Time.realtimeSinceStartup >= nextTrace)
                    {
                        Debug.Log($"PAPERWEIGHT_ROUTE_BATTLE_PROGRESS status={session.Status}, waiting={session.WaitingActor}, inputs={session.RecordedInputCount}, result={manager.Results != null}.");
                        nextTrace = Time.realtimeSinceStartup + 5f;
                    }
                    if (manager.Results != null || session.IsCoAttackPresentationBlockingInput)
                    {
                        yield return PaperweightGamepadPulse(pad, GamepadButton.South);
                        yield return new WaitForSecondsRealtime(.08f);
                        continue;
                    }
                    string waitingActor = session.WaitingActor;
                    commandReady |= waitingActor != null;
                    if (waitingActor == null)
                    {
                        yield return null;
                        continue;
                    }

                    // Page-aware real gamepad HUD navigation over Commands/Skills/Magic/Items/Targets.
                    // Never submits directly, never enables AI, never alters profile/stock/RNG.
                    PaperweightHudDecisionSnapshot decisionState = PaperweightBuildHudDecisionSnapshot(session, waitingActor);
                    PaperweightHudPlan plan = PaperweightSelectHudPlan(decisionState);
                    int beforeInputs = session.RecordedInputCount;
                    object presenterBefore = PaperweightHudPresenter(manager);
                    Debug.Log("PAPERWEIGHT_HUD_SELECTION " + JsonConvert.SerializeObject(new
                    {
                        actor = waitingActor,
                        tick = session.Tick,
                        page = PaperweightHudProp(presenterBefore, "Page")?.ToString(),
                        kind = plan.Kind.ToString(),
                        abilityId = plan.AbilityId,
                        category = plan.Category,
                        target = plan.TargetId,
                        reason = plan.Reason,
                    }));
                    yield return PaperweightDriveHudTurn(manager, session, pad, trace, waitingActor, plan);
                    trace.Observe("afterHudTurn", force: session.RecordedInputCount != beforeInputs);
                    yield return new WaitForSecondsRealtime(.04f);
                }
                trace.Observe("terminal-session-retired", force: true);
                Assert.That(commandReady, Is.True);
                var allyActorIds = new HashSet<string>(session.Actors
                    .Where(actor => actor.Side == BattleModel.BattleSide.Ally)
                    .Select(actor => actor.Id), StringComparer.Ordinal);
                var allyCommands = session.Inputs
                    .Where(input => input.Kind == BattleModel.BattleInputKind.Command && input.Actor != null && allyActorIds.Contains(input.Actor))
                    .ToArray();
                Assert.That(allyCommands, Is.Not.Empty);
                Assert.That(allyCommands.All(input => !input.FromTestAi && !input.Automatic), Is.True,
                    "Every ally command must remain real manual HUD input (FromTestAi=false, Automatic=false).");
                Assert.That(session.Inputs.Any(input => input.Kind == BattleModel.BattleInputKind.Command && !input.FromTestAi &&
                    session.Actors.Any(actor => actor.Id == input.Actor && actor.Side == BattleModel.BattleSide.Ally)), Is.True);
                Debug.Log("PAPERWEIGHT_ROUTE_BATTLE_MANUAL_SUMMARY " + JsonConvert.SerializeObject(new
                {
                    seed = scenario?.Seed,
                    encounter = scenario?.Encounter.ToString(),
                    allyCommandCount = allyCommands.Length,
                    actions = allyCommands.GroupBy(input => input.Action + ":" + input.AbilityId)
                        .ToDictionary(group => group.Key, group => group.Count()),
                }));
                Assert.That(completions, Is.EqualTo(1));
                Assert.That(finishedContext, Is.SameAs(context));
                Assert.That(finishedResult, Is.Not.Null);
                Assert.That(finishedResult.Status, Is.EqualTo(BattleModel.BattleSessionStatus.Completed));
                Assert.That(finishedResult.Winner, Is.EqualTo(BattleModel.BattleSide.Ally));
                Assert.That(finishedResult.Escaped, Is.False);
                yield return Wait(() => PaperweightReady() && manager.Session == null && !Get<BattleCoordinator>().HasActiveBattle,
                    "Actual settlement/overworld owner and Gameplay control must finish before resuming the same waypoint.");
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(overworld));
                Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(finishedResult.MoneyAfter));
                Assert.That(manager.Progress.Capture().LastOutcome, Is.EqualTo(EncounterOutcome.Victory));
                Assert.That(Field(manager, "_context"), Is.Null);
                Debug.Log($"PAPERWEIGHT_ROUTE_BATTLE_SETTLED completed={completions}, status={finishedResult.Status}, winner={finishedResult.Winner}, gameplay={Get<GameStateManager>().GetCurrentState()}.");
            }
            finally
            {
                manager.OnBattleFinished -= Finished;
                InputSystem.QueueStateEvent(pad, new GamepadState());
            }
        }

        private sealed class PaperweightBattleTrace
        {
            private readonly BattleManager _manager;
            private readonly BattleModel.BattleSession _session;
            private int _inputCursor, _eventCursor, _loggedInputs, _loggedEvents, _snapshots, _records;
            private float _next;
            private bool _terminalObserved;

            internal PaperweightBattleTrace(BattleManager manager, BattleModel.BattleSession session)
            {
                _manager = manager;
                _session = session;
            }

            internal void Observe(string stage, bool force = false)
            {
                // Snapshot getters only: no Synchronize/Send/Submit/Tick or RNG.
                // Retain a final defeated snapshot before its assertion throws.
                bool terminal = _session.Status != BattleModel.BattleSessionStatus.Running;
                if (!force && _records >= 128)
                    return;
                if (!force && _session.RecordedInputCount == _inputCursor && Time.realtimeSinceStartup < _next &&
                    (!terminal || _terminalObserved))
                    return;
                _records++;
                _terminalObserved |= terminal;
                _next = Time.realtimeSinceStartup + 5f;
                var inputs = _session.Inputs;
                var events = _session.Events;
                var newInputs = inputs.Skip(_inputCursor).Take(Math.Max(0, 256 - _loggedInputs)).ToArray();
                var relevant = events.Skip(_eventCursor).Where(item => item.Kind is
                    BattleModel.BattleEventKind.Hit or BattleModel.BattleEventKind.Miss or BattleModel.BattleEventKind.Death or
                    BattleModel.BattleEventKind.ResourceChanged or BattleModel.BattleEventKind.StatusAdded or
                    BattleModel.BattleEventKind.StatusRemoved or BattleModel.BattleEventKind.Ended).ToArray();
                var newEvents = relevant.Take(Math.Max(0, 1024 - _loggedEvents)).ToArray();
                int omittedInputs = inputs.Count - _inputCursor - newInputs.Length;
                int omittedEvents = relevant.Length - newEvents.Length;
                _inputCursor = inputs.Count;
                _eventCursor = events.Count;
                _loggedInputs += newInputs.Length;
                _loggedEvents += newEvents.Length;
                bool includeActors = force || _snapshots < 80;
                if (includeActors)
                    _snapshots++;
                var overlay = (BattleGameOverlay)Field(_manager, "_overlay");
                object hud = overlay == null ? null : Field(overlay, "_hud");
                object presenter = hud == null ? null : Field(hud, "_presenter");
                var definitions = _session.Definitions;
                var result = _session.Result;
                Debug.Log("PAPERWEIGHT_BATTLE_SNAPSHOT " + JsonConvert.SerializeObject(new
                {
                    stage,
                    frame = Time.frameCount,
                    _session.Tick,
                    _session.SimulationTick,
                    status = _session.Status.ToString(),
                    _session.WaitingActor,
                    showingGameOver = _manager.ShowingGameOver,
                    actualFocused = Application.isFocused,
                    result = result == null ? null : new
                    {
                        status = result.Status.ToString(),
                        winner = result.Winner.ToString(),
                        result.GameOver,
                        result.Escaped
                    },
                    definitionsFingerprint = definitions?.Fingerprint,
                    hud = presenter == null ? null : new
                    {
                        page = Prop(presenter, "Page")?.ToString(),
                        Controller = Prop(presenter, "Controller") as string,
                        FocusedId = Prop(presenter, "FocusedId") as string,
                        Target = Prop(presenter, "Target") as string,
                        ActivatedControl = Prop(presenter, "ActivatedControl") as string,
                    },
                    actorSnapshotOmittedByCap = !includeActors,
                    diagnosticRecords = _records,
                    actorCount = _session.Actors.Count,
                    actors = includeActors ? _session.Actors.Take(16).Select(actor =>
                    {
                        BattleModel.BattleActorDefinition definition = null;
                        definitions?.Actors.TryGetValue(actor.Id, out definition);
                        return new
                        {
                            actor.Id,
                            actor.ActorId,
                            actor.NativeIndex,
                            side = actor.Side.ToString(),
                            actor.Level,
                            actor.Hp,
                            actor.MaxHp,
                            actor.Mp,
                            actor.MaxMp,
                            actor.Sp,
                            actor.MaxSp,
                            attributeCount = actor.Attributes.Count,
                            stateCount = actor.States.Count,
                            skillCount = actor.Skills.Count,
                            equipmentCount = definition?.Equipment.Count,
                            attributes = actor.Attributes.Take(32).ToArray(),
                            states = actor.States.Take(32).Select(state => new { state = state.State.ToString(), state.LatentRounds, state.RemainingRounds, state.Permanent }).ToArray(),
                            skills = actor.Skills.Take(64).Select(skill => new { skill.Id, skill.Level, skill.Uses, skill.Mastered, skill.NativeMagicGroup, skill.NativeMagicSlot }).ToArray(),
                            equipment = definition?.Equipment.Take(6).Select(item => new { item.Id, item.Slot, item.Name, item.WeaponType, item.ElementMask, unsupported = Limit(item.UnsupportedReason) }).ToArray(),
                            actor.Ready,
                            actor.Alive,
                            actor.Guarding,
                            action = actor.CurrentAction?.ToString(),
                            actor.AbilityId,
                            actor.Target,
                        };
                    }).ToArray() : null,
                    inputs = newInputs.Select(input => new
                    {
                        input.Tick,
                        kind = input.Kind.ToString(),
                        input.Actor,
                        side = input.Side.ToString(),
                        action = input.Action.ToString(),
                        input.AbilityId,
                        input.Target,
                        input.Automatic,
                        input.FromTestAi,
                        reason = Limit(input.Reason),
                    }).ToArray(),
                    events = newEvents.Select(item => new
                    {
                        item.Tick,
                        kind = item.Kind.ToString(),
                        item.Source,
                        item.Target,
                        item.ActionId,
                        item.AbilityId,
                        item.RequestedDelta,
                        item.ActualDelta,
                        item.HpBefore,
                        item.HpAfter,
                        item.Resource,
                        item.ValueBefore,
                        item.ValueAfter,
                        item.Critical,
                        item.Dodged,
                        detail = Limit(item.Detail),
                    }).ToArray(),
                    observedInputs = inputs.Count,
                    observedEvents = events.Count,
                    omittedInputs,
                    omittedEvents,
                }));
            }

            private static object Prop(object instance, string name) =>
                instance?.GetType().GetProperty(name, Members)?.GetValue(instance);

            private static string Limit(string value) => value?.Length > 384 ? value[..384] : value;
        }

        private static IEnumerator PaperweightPortal(int id, uint script, string destination,
            PaperweightProbe probe, NaturalOpeningEvents events)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            SceneObject item = scene.GetSceneObject(id);
            Assert.That(item.IsActivated, Is.True);
            Assert.That(item.ObjectInfo.ScriptId, Is.EqualTo(script));
            Assert.That((int)item.ObjectInfo.Type, Is.EqualTo(id == 9 ? 14 : 0));
            Assert.That(item.ObjectInfo.LinkedObjectId, Is.EqualTo(65535));
            int oldFinishes = probe.NormalFinished.Count(runner => runner.ScriptId == script);
            yield return Pal3ANaturalObject(id, script, () =>
                Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m19", destination) && PaperweightReady(), events);
            Assert.That(probe.NormalFinished.Count(runner => runner.ScriptId == script), Is.EqualTo(oldFinishes + 1));
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m19", destination), Is.True);
            Assert.That(PaperweightReady(), Is.True);
        }

        private static IEnumerator PaperweightOpenDesk(int id, PaperweightProbe probe, NaturalOpeningEvents events)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            var desk = scene.GetSceneObject(id) as PaperweightDeskObject;
            var capturedPlayer = PaperweightPlayer(scene);
            Assert.That(desk, Is.Not.Null);
            Assert.That(desk.IsActivated && desk.ObjectInfo.Times != 0, Is.True);
            Assert.That(desk.ObjectInfo.ScriptId, Is.EqualTo(1301));
            int hints = probe.Hints;
            PaperweightDeskTrace("beforeWalk", scene, desk, capturedPlayer);
            // Fresh original NAV/current surface proof qualifies these fixed
            // side cells; reaching the renderer center is not a native admission rule.
            Vector2Int stance = id switch
            {
                20 => new Vector2Int(17, 7),
                21 => new Vector2Int(17, 13),
                22 => new Vector2Int(11, 9),
                _ => throw new ArgumentOutOfRangeException(nameof(id)),
            };
            Vector3 stancePosition = scene.GetTilemap().GetWorldPosition(stance, desk.ObjectInfo.LayerIndex);
            yield return Pal3ANaturalWalk(() => stancePosition, .12f, null, desk.ObjectInfo.LayerIndex, null, events);
            Assert.That(Vector3.ProjectOnPlane(capturedPlayer.Transform.Position - stancePosition, Vector3.up).magnitude,
                Is.LessThanOrEqualTo(.15f), "Reach the actual side stance through ordinary input; do not substitute a near teleport.");
            PaperweightDeskTrace("afterWalk", scene, desk, capturedPlayer);
            PaperweightAssertDeskEndpoint(scene, desk, capturedPlayer);
            Assert.That(PaperweightReady(), Is.True);
            yield return PaperweightFaceDeskWithWalkStick(scene, desk, capturedPlayer);
            PaperweightDeskTrace("afterFace-preSpace", scene, desk, capturedPlayer);
            PaperweightAssertDeskEndpoint(scene, desk, capturedPlayer);
            PaperweightAssertNativeDeskApproach(scene, desk, capturedPlayer);
            Vector3 actualPreSpacePosition = capturedPlayer.Transform.Position;
            using (var input = new PaperweightSpaceSnapshot(scene, desk, capturedPlayer))
            {
                yield return NaturalOpeningKey(Key.Space);
                Assert.That(input.Seen, Is.True, "Observe the actual Space input update, not a private interaction call.");
            }
            string previous = PaperweightDeskTrace("postDecision-surfaceRecompute", scene, desk, capturedPlayer, recomputeSurface: true, preSpacePosition: actualPreSpacePosition);
            float deadline = Time.realtimeSinceStartup + 30f;
            while (scene.NativePaperweightSelection?.Phase != GameScene.PaperweightSelectionPhase.Waiting)
            {
                string now = PaperweightDeskPhaseKey(scene);
                if (now != previous)
                    previous = PaperweightDeskTrace("phaseChanged", scene, desk, capturedPlayer);
                if (Time.realtimeSinceStartup >= deadline)
                    PaperweightDeskTrace("timeout", scene, desk, capturedPlayer);
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "A real player interaction must approach/run1301/register this desk, not silently idle.");
                var dialogue = (CanvasGroup)Field(Get<DialogueManager>(), "_dialogueCanvasGroup");
                if (dialogue.alpha > .9f)
                    yield return NaturalOpeningKey(Key.Space);
                else
                    yield return null;
            }
            PaperweightDeskTrace("Waiting", scene, desk, capturedPlayer);
            Assert.That(scene.NativePaperweightSelection.Desk, Is.SameAs(desk));
            Assert.That(scene.NativePaperweightSelection.IsCurrent, Is.True);
            Assert.That(Get<MainMenu>().IsOpen, Is.False, "Registration is not an automatic correct-only inventory modal.");
            Assert.That(probe.Hints, Is.EqualTo(hints + 1));
            Assert.That(PaperweightReady(), Is.True);
        }

        private static IEnumerator PaperweightUseRepelFromOrdinaryInventory()
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetSceneInfo().Is("m19", "8") && PaperweightReady(), Is.True);
            var stock = Get<InventoryManager>();
            // Controlled inventory preparation only. Effect/consumption use
            // the real ordinary tab, actual use button and all-party target.
            Assert.That(stock.TryAdd(6402, 1), Is.True);
            int before = stock.GetQuantity(6402);
            yield return NaturalOpeningKey(Key.U);
            yield return Wait(() => Get<MainMenu>().IsOpen, "ordinary menu before real repel item use");
            yield return Activate(ButtonFor("物品"), "mouse");
            yield return Activate(NamedRow("PropTab 仙宝"), "mouse");
            yield return Activate(NamedRow("ItemRow 6402"), "mouse");
            yield return Activate(ButtonFor("使用"), "mouse");
            yield return Activate(ButtonFor("全队"), "mouse");
            Assert.That(stock.GetQuantity(6402), Is.EqualTo(before - 1));
            var progress = Get<PlayerProgressManager>();
            Assert.That(progress.HasFieldEffect(PlayerProgressManager.FieldEffects.RepelDetection), Is.True);
            Assert.That(progress.CaptureProgress()[0].FieldExperienceBoostRemaining, Is.GreaterThan(0f));
            yield return Activate(ButtonFor("返回"), "mouse");
            yield return Activate(ButtonFor("返回游戏"), "mouse");
            Assert.That(PaperweightReady(), Is.True);
            PaperweightFieldTrace("ordinaryRepelUsed", scene, null);
        }

        private static int? PaperweightIdentity(object value) => value == null ? null : RuntimeHelpers.GetHashCode(value);

        private static float?[] PaperweightScalars(Vector3 value) => new[]
        {
            float.IsFinite(value.x) ? (float?)value.x : null,
            float.IsFinite(value.y) ? (float?)value.y : null,
            float.IsFinite(value.z) ? (float?)value.z : null,
        };

        private static void PaperweightFieldTrace(string stage, GameScene scene, Vector2Int? target)
        {
            var progress = Get<PlayerProgressManager>();
            var player = PaperweightPlayer(scene);
            Vector3 position = player.Transform.Position;
            Debug.Log("PAPERWEIGHT_FIELD_DIAGNOSTIC " + JsonConvert.SerializeObject(new
            {
                stage,
                frame = Time.frameCount,
                sameScene = ReferenceEquals(scene, Get<SceneManager>().GetCurrentScene()),
                state = Get<GameStateManager>().GetCurrentState().ToString(),
                target = target.HasValue ? new[] { target.Value.x, target.Value.y } : null,
                position = PaperweightScalars(position),
                repel = progress.HasFieldEffect(PlayerProgressManager.FieldEffects.RepelDetection),
                remaining = progress.CaptureProgress()[0].FieldExperienceBoostRemaining,
                liveEnemies = scene.GetAllActors().Values.Where(actor => actor.Info.Type == ActorType.CombatNpc && actor.IsActive)
                    .Select(actor => (Actor: actor, Entity: scene.GetActorGameEntity(actor.Id)))
                    .Where(item => !item.Entity.IsNullOrDisposed())
                    .OrderBy(item => Vector3.Distance(position, item.Entity.Transform.Position)).Take(5)
                    .Select(item => new
                    {
                        id = item.Actor.Id,
                        position = PaperweightScalars(item.Entity.Transform.Position),
                        layer = item.Entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex(),
                        monsters = item.Actor.Info.MonsterIds,
                    }).ToArray(),
            }));
        }

        private static void PaperweightAssertDeskEndpoint(GameScene scene, PaperweightDeskObject desk,
            Engine.Core.Abstraction.IGameEntity player)
        {
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene), "Walk/face must not silently return from a changed scene.");
            Assert.That(PaperweightPlayer(scene), Is.SameAs(player));
            Assert.That(Field(Get<PlayerGamePlayManager>(), "_playerActorGameEntity"), Is.SameAs(player));
            Assert.That(player.IsNullOrDisposed(), Is.False);
            Assert.That(player.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.EqualTo(desk.ObjectInfo.LayerIndex));
            Bounds actorBounds = player.GetComponent<ActorActionController>().GetRendererBounds();
            Vector3 closest = desk.GetRendererBounds().ClosestPoint(actorBounds.center);
            Assert.That(desk.IsDirectlyInteractable(Vector3.Distance(actorBounds.center, closest)), Is.True,
                "After facing, actual renderer-to-actor distance must still admit the real desk.");
            Assert.That(scene.GetSceneObject(desk.ObjectInfo.LinkedObjectId).ObjectInfo.InitActive, Is.Zero,
                "A linked item already active is a different fixture state, not an unstarted selector timeout.");
        }

        private const float PaperweightWalkTurnTargetProcessedMagnitude = 0.35f;
        private const float PaperweightWalkTurnAngleToleranceDegrees = 8f;
        private const float PaperweightWalkTurnTimeoutSeconds = 2f;

        private static float PaperweightEstimateStickDeadzoneProcessedMagnitude(
            float rawMagnitude,
            float deadzoneMin,
            float deadzoneMax)
        {
            if (!float.IsFinite(rawMagnitude) || !float.IsFinite(deadzoneMin) || !float.IsFinite(deadzoneMax))
                return 0f;
            if (deadzoneMax <= deadzoneMin || rawMagnitude <= deadzoneMin)
                return 0f;
            if (rawMagnitude >= deadzoneMax)
                return 1f;
            return (rawMagnitude - deadzoneMin) / (deadzoneMax - deadzoneMin);
        }

        private static Vector2 PaperweightComputeWalkTurnStick(
            Vector2 cameraDirection,
            float deadzoneMin,
            float deadzoneMax)
        {
            if (!float.IsFinite(cameraDirection.x) || !float.IsFinite(cameraDirection.y) ||
                cameraDirection.sqrMagnitude < 1e-8f)
            {
                return Vector2.zero;
            }

            float min = float.IsFinite(deadzoneMin) ? Mathf.Clamp(deadzoneMin, 0f, 0.45f) : 0.15f;
            float max = float.IsFinite(deadzoneMax) ? Mathf.Clamp(deadzoneMax, min + 0.25f, 1f) : 0.975f;
            float rawAmplitude = Mathf.Clamp(
                min + (PaperweightWalkTurnTargetProcessedMagnitude * (max - min)),
                min + 0.05f,
                max - 0.05f);
            return cameraDirection.normalized * rawAmplitude;
        }

        private static IEnumerator PaperweightFaceDeskWithWalkStick(
            GameScene scene,
            PaperweightDeskObject desk,
            Engine.Core.Abstraction.IGameEntity player)
        {
            var movement = player.GetComponent<ActorMovementController>();
            var action = player.GetComponent<ActorActionController>();
            int layer = desk.ObjectInfo.LayerIndex;
            Vector3 target = desk.GetRendererBounds().center;
            Vector3 startPosition = player.Transform.Position;
            Vector3 startFacing = Vector3.ProjectOnPlane(movement.Transform.Forward, Vector3.up);
            Vector3 startDirection = Vector3.ProjectOnPlane(target - startPosition, Vector3.up);
            float startAngle = startDirection.sqrMagnitude < .0001f ? 0f : Vector3.Angle(startFacing, startDirection);
            Vector2Int startTile = movement.GetTilePosition();

            float deadzoneMin = InputSystem.settings.defaultDeadzoneMin;
            float deadzoneMax = InputSystem.settings.defaultDeadzoneMax;
            Gamepad pad = Gamepad.current;
            if (pad == null || pad.native)
                pad = InputSystem.AddDevice<Gamepad>();

            int turnFrames = 0;
            Vector2 lastStick = Vector2.zero;
            float lastProcessedMagnitude = 0f;
            float deadline = Time.realtimeSinceStartup + PaperweightWalkTurnTimeoutSeconds;

            try
            {
                while (ReferenceEquals(Get<SceneManager>().GetCurrentScene(), scene) && NaturalOpeningCanControl())
                {
                    Vector3 direction = Vector3.ProjectOnPlane(target - player.Transform.Position, Vector3.up);
                    Vector3 facing = Vector3.ProjectOnPlane(movement.Transform.Forward, Vector3.up);
                    if (direction.sqrMagnitude < .0001f ||
                        Vector3.Angle(facing, direction) <= PaperweightWalkTurnAngleToleranceDegrees)
                    {
                        break;
                    }

                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline),
                        "Real Walk-stick movement input did not face the intended desk.");

                    var camera = Get<global::Pal3.Game.Camera.CameraManager>().GetCameraTransform();
                    Vector3 right = Vector3.ProjectOnPlane(camera.Right, Vector3.up);
                    Vector3 forward = Vector3.ProjectOnPlane(camera.Forward, Vector3.up);
                    Assert.That(right.magnitude, Is.GreaterThan(.01f));
                    Assert.That(forward.magnitude, Is.GreaterThan(.01f));

                    Vector2 cameraDirection = new Vector2(
                        Vector3.Dot(direction, right.normalized) / right.magnitude,
                        Vector3.Dot(direction, forward.normalized) / forward.magnitude);
                    Vector2 stick = PaperweightComputeWalkTurnStick(cameraDirection, deadzoneMin, deadzoneMax);
                    float processed = PaperweightEstimateStickDeadzoneProcessedMagnitude(
                        stick.magnitude, deadzoneMin, deadzoneMax);
                    Assert.That(processed, Is.GreaterThan(0.01f).And.LessThan(0.7f),
                        "Paperweight local turn stick must clear deadzone while staying in Walk mode.");

                    InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = stick });
                    lastStick = stick;
                    lastProcessedMagnitude = processed;
                    turnFrames++;
                    yield return null;
                }
            }
            finally
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
            }

            yield return null;
            yield return null;
            for (int settle = 0; settle < 10 && movement.IsMovementInProgress(); settle++)
                yield return null;

            Vector3 endPosition = player.Transform.Position;
            Vector3 endFacing = Vector3.ProjectOnPlane(movement.Transform.Forward, Vector3.up);
            Vector3 endDirection = Vector3.ProjectOnPlane(target - endPosition, Vector3.up);
            float endAngle = endDirection.sqrMagnitude < .0001f ? 0f : Vector3.Angle(endFacing, endDirection);
            Vector2Int endTile = movement.GetTilePosition();
            bool endTileExists = scene.GetTilemap().TryGetTile(endTile, layer, out var endNavTile);
            Vector2 postNeutralStick = pad.leftStick.ReadValue();

            Debug.Log("PAPERWEIGHT_DESK_TURN_DIAGNOSTIC " + JsonConvert.SerializeObject(new
            {
                desk = desk.ObjectInfo.Id,
                frame = Time.frameCount,
                turnFrames,
                deadzoneMin,
                deadzoneMax,
                startPosition = PaperweightScalars(startPosition),
                endPosition = PaperweightScalars(endPosition),
                displacementXZ = Vector3.ProjectOnPlane(endPosition - startPosition, Vector3.up).magnitude,
                startTile = new[] { startTile.x, startTile.y },
                endTile = new[] { endTile.x, endTile.y },
                endTileExists,
                endTileRawDistance = endTileExists ? (int?)endNavTile.DistanceToNearestObstacle : null,
                startFacing = PaperweightScalars(startFacing),
                endFacing = PaperweightScalars(endFacing),
                startAngleDegrees = startAngle,
                endAngleDegrees = endAngle,
                moving = movement.IsMovementInProgress(),
                currentAction = action.GetCurrentAction(),
                lastQueuedStick = new[] { lastStick.x, lastStick.y },
                lastQueuedStickMagnitude = lastStick.magnitude,
                lastEstimatedProcessedMagnitude = lastProcessedMagnitude,
                postNeutralPadLeftStick = new[] { postNeutralStick.x, postNeutralStick.y },
            }));
        }

        private static void PaperweightAssertNativeDeskApproach(GameScene scene, PaperweightDeskObject desk,
            Engine.Core.Abstraction.IGameEntity player)
        {
            // Explicit controlled fixture qualification in the test iterator,
            // never inside an input/state observer. This primes derived bounds/map
            // only; it does not Begin/Tick/Submit or move/activate any allocation.
            desk.GetNativePaperweightRawWidth(scene);
            var map = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            map.Refresh();
            int layer = desk.ObjectInfo.LayerIndex;
            var tiles = scene.GetTilemap();
            var movement = player.GetComponent<ActorMovementController>();
            var action = player.GetComponent<ActorActionController>();
            Vector2Int from = movement.GetTilePosition();
            Assert.That(tiles.TryGetTile(from, layer, out var raw), Is.True);
            int ownerOrdinal = map.GetOwner(layer, from.x, from.y);
            bool canGoTile = map.CanGoTile(layer, from.x, from.y, desk.ObjectInfo.Id, raw.DistanceToNearestObstacle);
            Assert.That(canGoTile, Is.True,
                $"Ignoring the desk owner must not bypass a raw distance1 start. " +
                $"desk={desk.ObjectInfo.Id}, layer={layer}, from=({from.x},{from.y}), " +
                $"rawDistance={raw.DistanceToNearestObstacle}, ownerOrdinal={ownerOrdinal}, " +
                $"pos={player.Transform.Position}, facing={player.Transform.Forward}, " +
                $"moving={movement.IsMovementInProgress()}, action={action.GetCurrentAction()}");
            MethodInfo find = typeof(PaperweightDeskObject).GetMethod("TryFindApproach", Members);
            Assert.That(find, Is.Not.Null);
            object[] arguments =
            {
                new InteractionContext { CurrentScene = scene, PlayerActorGameEntity = player, InitObjectId = desk.ObjectInfo.Id, StartedByPlayer = true },
                Vector3.zero,
            };
            Assert.That((bool)find.Invoke(desk, arguments), Is.True, "Actual live native approach qualification, not a center-distance assumption.");
            Vector3 target = (Vector3)arguments[1];
            Vector2Int to = tiles.GetTilePosition(target, layer);
            float height = map.GetGroundHeight(layer, target);
            Assert.That(float.IsFinite(height), Is.True);
            Assert.That(MathF.Abs(height - player.Transform.Position.y), Is.LessThanOrEqualTo(36f / 20f));
            Assert.That(SavingPointInteractionRules.IsStraightLineClear(from, to, (x, y) =>
                tiles.TryGetTile(new Vector2Int(x, y), layer, out var step) &&
                map.CanGoTile(layer, x, y, desk.ObjectInfo.Id, step.DistanceToNearestObstacle)), Is.True);
            Debug.Log("PAPERWEIGHT_DESK_SIDE_QUALIFIED " + JsonConvert.SerializeObject(new
            {
                desk = desk.ObjectInfo.Id,
                layer,
                from = new[] { from.x, from.y },
                rawDistance = raw.DistanceToNearestObstacle,
                ownerOrdinal,
                position = PaperweightScalars(player.Transform.Position),
                facing = PaperweightScalars(player.Transform.Forward),
                moving = movement.IsMovementInProgress(),
                currentAction = action.GetCurrentAction(),
                target = PaperweightScalars(target),
                to = new[] { to.x, to.y },
                height,
            }));
        }

        private static string PaperweightDeskPhaseKey(GameScene scene) =>
            string.Join("|", scene.GetSceneObjects().OfType<PaperweightDeskObject>().Select(desk =>
            {
                var retained = (GameScene.PaperweightSelection)Field(desk, "_selection");
                return desk.ObjectInfo.Id + ":" + PaperweightIdentity(retained) + ":" + retained?.Phase + ":" + retained?.IsCurrent;
            })) + ";current=" + PaperweightIdentity(scene.NativePaperweightSelection) + ";state=" + Get<GameStateManager>().GetCurrentState();

        private static string PaperweightDeskTrace(string stage, GameScene scene, PaperweightDeskObject desk,
            Engine.Core.Abstraction.IGameEntity capturedPlayer, bool recomputeSurface = false, Vector3? preSpacePosition = null)
        {
            var current = Get<SceneManager>().GetCurrentScene();
            bool sameScene = ReferenceEquals(current, scene);
            var player = sameScene ? PaperweightPlayer(scene) : null;
            var pgpPlayer = Field(Get<PlayerGamePlayManager>(), "_playerActorGameEntity");
            var linked = scene.GetSceneObject(desk.ObjectInfo.LinkedObjectId);
            object geometry = null;
            UnityEngine.Camera camera = UnityEngine.Camera.main;
            if (sameScene && !player.IsNullOrDisposed() && scene.ContainsNativeAllocation(desk))
            {
                var movement = player.GetComponent<ActorMovementController>();
                int layer = movement.GetCurrentLayerIndex();
                var tiles = scene.GetTilemap();
                var minimap = Get<MinimapManager>();
                var creator = (MinimapTextureCreator)Field(minimap, "_miniMapTextureCreator");
                var cachedMap = creator.ObjectMap;
                var cachedBox = (NativeMinimapObjectMap.NativeObb?)Field(desk, "_bounds");
                Vector3 position = player.Transform.Position;
                Bounds renderer = desk.GetRendererBounds();
                Bounds actorBounds = player.GetComponent<ActorActionController>().GetRendererBounds();
                Vector3 closest = renderer.ClosestPoint(actorBounds.center);
                Vector3 offset = closest - actorBounds.center;
                var from = movement.GetTilePosition();
                object surface = null;
                // Observer callbacks and all preSpace snapshots read existing
                // state only. Only the ordinary post-input test iterator may
                // create/refresh derived caches and recompute this pure predicate.
                if (recomputeSurface)
                {
                    var map = minimap.GetNativeObjectOwnershipMap(scene);
                    map.Refresh();
                    float rawWidth = desk.GetNativePaperweightRawWidth(scene);
                    var rawBox = (NativeMinimapObjectMap.NativeObb?)Field(desk, "_bounds");
                    MethodInfo predicate = typeof(PaperweightDeskObject).GetMethod("TryFindApproach", Members);
                    Assert.That(predicate, Is.Not.Null);
                    object[] arguments =
                    {
                        new InteractionContext { CurrentScene = scene, PlayerActorGameEntity = player, InitObjectId = desk.ObjectInfo.Id, StartedByPlayer = true },
                        Vector3.zero,
                    };
                    bool eligible = (bool)predicate.Invoke(desk, arguments);
                    Vector3 target = (Vector3)arguments[1];
                    var to = tiles.GetTilePosition(target, desk.ObjectInfo.LayerIndex);
                    int[] firstReject = null;
                    bool straight = SavingPointInteractionRules.IsStraightLineClear(from, to, (x, y) =>
                    {
                        bool allowed = tiles.TryGetTile(new Vector2Int(x, y), desk.ObjectInfo.LayerIndex, out var step) &&
                            map.CanGoTile(desk.ObjectInfo.LayerIndex, x, y, desk.ObjectInfo.Id, step.DistanceToNearestObstacle);
                        if (!allowed && firstReject == null)
                            firstReject = new[] { x, y };
                        return allowed;
                    });
                    float height = map.GetGroundHeight(desk.ObjectInfo.LayerIndex, target);
                    object Cell(Vector2Int cell)
                    {
                        bool exists = tiles.TryGetTile(cell, desk.ObjectInfo.LayerIndex, out var value);
                        return new
                        {
                            xy = new[] { cell.x, cell.y },
                            exists,
                            rawDistance = exists ? (int?)value.DistanceToNearestObstacle : null,
                            ownerOrdinal = map.GetOwner(desk.ObjectInfo.LayerIndex, cell.x, cell.y),
                            canGoIgnoringDesk = exists && map.CanGoTile(desk.ObjectInfo.LayerIndex, cell.x, cell.y, desk.ObjectInfo.Id, value.DistanceToNearestObstacle),
                            canGoMovement = exists && map.CanGoMovementTile(desk.ObjectInfo.LayerIndex, cell.x, cell.y, value.DistanceToNearestObstacle),
                        };
                    }
                    surface = new
                    {
                        qualification = "controlled postDecision recomputation, not production preSpace values",
                        postDecisionPoseMatchesPreSpace = preSpacePosition.HasValue ? (bool?)(position == preSpacePosition.Value) : null,
                        preSpacePosition = preSpacePosition.HasValue ? PaperweightScalars(preSpacePosition.Value) : null,
                        rawWidthGB = rawWidth,
                        rawBoxSizeGB = rawBox.HasValue ? PaperweightScalars(rawBox.Value.Size) : null,
                        eligible,
                        target = PaperweightScalars(target),
                        targetHeightFinite = float.IsFinite(height),
                        targetHeight = float.IsFinite(height) ? (float?)height : null,
                        heightDelta = float.IsFinite(height) ? (float?)MathF.Abs(height - position.y) : null,
                        straight,
                        firstRejectInPredicateCallOrder = firstReject,
                        firstRejectedCell = firstReject == null ? null : Cell(new Vector2Int(firstReject[0], firstReject[1])),
                        currentCell = Cell(from),
                        targetCell = Cell(to),
                    };
                }
                geometry = new
                {
                    layer,
                    position = PaperweightScalars(position),
                    facing = PaperweightScalars(player.Transform.Forward),
                    nativeLogicalYGB = NativeMainActorPoseState.Process.Read(Get<PlayerActorManager>().GetPlayerActorId()).LogicalYGB,
                    actorBounds = new
                    {
                        center = PaperweightScalars(actorBounds.center),
                        size = PaperweightScalars(actorBounds.size)
                    },
                    rendererBounds = new
                    {
                        center = PaperweightScalars(renderer.center),
                        size = PaperweightScalars(renderer.size)
                    },
                    root = PaperweightScalars(desk.ScriptMovementPosition),
                    closest = PaperweightScalars(closest),
                    closestDistance = Vector3.Distance(actorBounds.center, closest),
                    closestFacingAngle = Vector2.Angle(new Vector2(player.Transform.Forward.x, player.Transform.Forward.z), new Vector2(offset.x, offset.z)),
                    centerDistanceXZ = Vector3.ProjectOnPlane(position - renderer.center, Vector3.up).magnitude,
                    cachedBoundsPresent = cachedBox.HasValue,
                    cachedRawBoxSizeGB = cachedBox.HasValue ? PaperweightScalars(cachedBox.Value.Size) : null,
                    cachedMapReference = PaperweightIdentity(cachedMap),
                    cachedMapSceneMatches = ReferenceEquals(Field(minimap, "_objectMapScene"), scene),
                    surfacePostDecision = surface,
                    mechanismOwner = PaperweightIdentity(Field(movement, "_savingPointMovementOwner")),
                    moving = movement.IsMovementInProgress(),
                    visibleObjectCandidates = scene.GetSceneObjects().Where(item => item.IsActivated).Select(item =>
                    {
                        Vector3 point = item.GetRendererBounds().ClosestPoint(actorBounds.center);
                        Vector3 toward = point - actorBounds.center;
                        float distance = Vector3.Distance(actorBounds.center, point);
                        return new
                        {
                            id = item.ObjectInfo.Id,
                            type = (int)item.ObjectInfo.Type,
                            distance,
                            angle = Vector2.Angle(new Vector2(player.Transform.Forward.x, player.Transform.Forward.z), new Vector2(toward.x, toward.z)),
                            directlyInteractable = item.IsDirectlyInteractable(distance),
                        };
                    }).Where(item => item.directlyInteractable).OrderBy(item => item.angle).Take(8).ToArray(),
                };
            }
            object Selection(GameScene.PaperweightSelection selection)
            {
                if (selection == null)
                    return null;
                var context = (InteractionContext)Field(selection, "_context");
                return new
                {
                    reference = PaperweightIdentity(selection),
                    selection.Generation,
                    phase = selection.Phase.ToString(),
                    selection.HasWork,
                    selection.IsCurrent,
                    expected = selection.ExpectedItemId,
                    captured = selection.CapturedItemId,
                    selectionDeskId = selection.Desk.ObjectInfo.Id,
                    exactDesk = ReferenceEquals(selection.Desk, desk),
                    deskStillAllocated = scene.ContainsNativeAllocation(selection.Desk),
                    capturedDeskGeneration = (int)Field(selection, "_deskGeneration"),
                    actualDeskGeneration = selection.Desk.NativePaperweightGeneration,
                    capturedScriptSceneGeneration = (int)Field(selection, "_scriptSceneGeneration"),
                    actualScriptSceneGeneration = Get<ScriptManager>().NativeInteractions.SceneGeneration,
                    capturedLinkedRef = PaperweightIdentity(Field(selection, "_linked")),
                    actualLinkedRef = PaperweightIdentity(scene.GetSceneObject(selection.Desk.ObjectInfo.LinkedObjectId)),
                    sameLinked = ReferenceEquals(Field(selection, "_linked"), scene.GetSceneObject(selection.Desk.ObjectInfo.LinkedObjectId)),
                    sameCapturedScene = ReferenceEquals(Field(selection, "_scene"), Get<SceneManager>().GetCurrentScene()),
                    context.StartedByPlayer,
                    context.InitObjectId,
                    sameContextPlayer = ReferenceEquals(context.PlayerActorGameEntity, capturedPlayer),
                    hintRunner = PaperweightIdentity(Field(selection, "_hintRunner")),
                };
            }
            Debug.Log("PAPERWEIGHT_DESK_DIAGNOSTIC " + JsonConvert.SerializeObject(new
            {
                stage,
                frame = Time.frameCount,
                sameScene,
                sceneRef = PaperweightIdentity(scene),
                currentSceneRef = PaperweightIdentity(current),
                playerRef = PaperweightIdentity(player),
                capturedPlayerRef = PaperweightIdentity(capturedPlayer),
                pgpPlayerRef = PaperweightIdentity(pgpPlayer),
                samePlayer = ReferenceEquals(player, capturedPlayer),
                samePgpPlayer = ReferenceEquals(player, pgpPlayer),
                state = Get<GameStateManager>().GetCurrentState().ToString(),
                control = Get<PlayerActorManager>().IsPlayerActorControlEnabled(),
                input = Get<PlayerActorManager>().IsPlayerInputEnabled(),
                playerId = Get<PlayerActorManager>().GetPlayerActorId(),
                delta = GameTimeProvider.Instance.DeltaTime,
                paused = GameTimeProvider.Instance.IsPaused,
                focused = Application.isFocused,
                camera = camera == null ? null : new
                {
                    reference = PaperweightIdentity(camera),
                    camera.enabled,
                    position = PaperweightScalars(camera.transform.position),
                    forward = PaperweightScalars(camera.transform.forward)
                },
                desk = new
                {
                    id = desk.ObjectInfo.Id,
                    desk.IsActivated,
                    desk.ObjectInfo.Times,
                    desk.NativePaperweightGeneration,
                    desk.ModelFileVirtualPath,
                    sameAllocation = scene.ContainsNativeAllocation(desk)
                },
                linked = linked == null ? null : new
                {
                    reference = PaperweightIdentity(linked),
                    id = linked.ObjectInfo.Id,
                    type = (int)linked.ObjectInfo.Type,
                    linked.IsActivated,
                    linked.ObjectInfo.InitActive,
                    linked.ObjectInfo.NotUsed,
                    linked.ObjectInfo.Times,
                    linked.ModelFileVirtualPath,
                    root = PaperweightScalars(linked.ScriptMovementPosition)
                },
                currentSelection = Selection(scene.NativePaperweightSelection),
                all47Retained = scene.GetSceneObjects().OfType<PaperweightDeskObject>().Select(item => new { id = item.ObjectInfo.Id, ownerGeneration = item.NativePaperweightGeneration, retained = Selection((GameScene.PaperweightSelection)Field(item, "_selection")) }).ToArray(),
                registeredObjects = Get<ScriptManager>().NativeInteractions.ObjectCount,
                registeredScripts = Get<ScriptManager>().NativeInteractions.ScriptCount,
                geometry,
            }));
            return PaperweightDeskPhaseKey(scene);
        }

        private sealed class PaperweightSpaceSnapshot : IDisposable, ICommandExecutor<GameStateChangedNotification>
        {
            private readonly GameScene _scene;
            private readonly PaperweightDeskObject _desk;
            private readonly Engine.Core.Abstraction.IGameEntity _player;
            private readonly Keyboard _keyboard;
            internal bool Seen;
            private int _notifications;

            internal PaperweightSpaceSnapshot(GameScene scene, PaperweightDeskObject desk, Engine.Core.Abstraction.IGameEntity player)
            {
                _scene = scene;
                _desk = desk;
                _player = player;
                _keyboard = NaturalOpeningKeyboard();
                InputSystem.onAfterUpdate += Observe;
                try
                {
                    CommandExecutorRegistry<ICommand>.Instance.Register(this);
                }
                catch
                {
                    InputSystem.onAfterUpdate -= Observe;
                    throw;
                }
            }

            public void Execute(GameStateChangedNotification command)
            {
                if (_notifications++ < 3)
                    PaperweightDeskTrace("Space-state-notification", _scene, _desk, _player);
            }

            private void Observe()
            {
                if (Seen || !_keyboard.added || !_keyboard.spaceKey.wasPressedThisFrame)
                    return;
                Seen = true;
                PaperweightDeskTrace("postSpaceImmediate-inputUpdate", _scene, _desk, _player);
            }

            public void Dispose()
            {
                InputSystem.onAfterUpdate -= Observe;
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            }
        }

        private sealed class PaperweightPassiveButtonObserver : MonoBehaviour,
            IPointerDownHandler,
            IPointerUpHandler,
            IPointerClickHandler
        {
            private List<object> _events;

            internal void Bind(List<object> events) => _events = events;

            public void OnPointerDown(PointerEventData eventData) =>
                PaperweightRecordInventoryButtonEvent(_events, "pointerDown", eventData);

            public void OnPointerUp(PointerEventData eventData) =>
                PaperweightRecordInventoryButtonEvent(_events, "pointerUp", eventData);

            public void OnPointerClick(PointerEventData eventData) =>
                PaperweightRecordInventoryButtonEvent(_events, "pointerClick", eventData);
        }

        private static void PaperweightRecordInventoryButtonEvent(
            List<object> events,
            string kind,
            PointerEventData eventData)
        {
            if (events == null)
                return;

            var menu = Get<MainMenu>();
            var view = View();
            GameObject selected = EventSystem.current?.currentSelectedGameObject;
            events.Add(new
            {
                kind,
                frame = Time.frameCount,
                pointerId = eventData?.pointerId,
                button = eventData?.button.ToString(),
                position = eventData == null ? null : new[] { eventData.position.x, eventData.position.y },
                clickCount = eventData?.clickCount,
                selected = selected == null ? null : selected.name,
                mainMenuOpen = menu.IsOpen,
                nativePage = Field(menu, "_nativePage")?.ToString(),
                viewTitle = view?.Title,
            });
        }

        private static object[] PaperweightSnapshotUiPointerStates()
        {
            try
            {
                var module = EventSystem.current?.GetComponent<InputSystemUIInputModule>();
                if (module == null)
                    return null;

                FieldInfo field = typeof(InputSystemUIInputModule).GetField("m_PointerStates", Members);
                if (field == null)
                    return null;

                object states = field.GetValue(module);
                if (states == null)
                    return Array.Empty<object>();

                Type statesType = states.GetType();
                int length = (int)(statesType.GetField("length", Members)?.GetValue(states) ?? 0);
                if (length <= 0)
                    return Array.Empty<object>();

                object firstValue = statesType.GetField("firstValue", Members)?.GetValue(states);
                Array additional = statesType.GetField("additionalValues", Members)?.GetValue(states) as Array;
                var rows = new List<object>(length);
                for (int i = 0; i < length; i++)
                {
                    object model = i == 0 ? firstValue : (additional != null && i - 1 < additional.Length ? additional.GetValue(i - 1) : null);
                    if (model == null)
                        continue;

                    Type modelType = model.GetType();
                    object eventData = modelType.GetField("eventData", Members)?.GetValue(model);
                    Type eventType = eventData?.GetType();
                    object screenPosObj = modelType.GetProperty("screenPosition", Members)?.GetValue(model) ??
                        modelType.GetField("m_ScreenPosition", Members)?.GetValue(model);
                    float[] screenPos = screenPosObj is Vector2 v ? new[] { v.x, v.y } : null;
                    object leftButton = modelType.GetField("leftButton", Members)?.GetValue(model);
                    Type leftType = leftButton?.GetType();
                    InputDevice device = eventType?.GetProperty("device", Members)?.GetValue(eventData) as InputDevice;

                    rows.Add(new
                    {
                        index = i,
                        pointerType = modelType.GetProperty("pointerType", Members)?.GetValue(model)?.ToString(),
                        changedThisFrame = modelType.GetField("changedThisFrame", Members)?.GetValue(model),
                        screenPosition = screenPos,
                        deviceId = device?.deviceId,
                        deviceName = device?.name,
                        deviceNative = device?.native,
                        pointerId = eventType?.GetProperty("pointerId", Members)?.GetValue(eventData),
                        touchId = eventType?.GetProperty("touchId", Members)?.GetValue(eventData),
                        leftPressed = leftType?.GetProperty("isPressed", Members)?.GetValue(leftButton),
                        leftWasPressed = leftType?.GetProperty("wasPressedThisFrame", Members)?.GetValue(leftButton),
                        leftWasReleased = leftType?.GetProperty("wasReleasedThisFrame", Members)?.GetValue(leftButton),
                    });
                }

                return rows.ToArray();
            }
            catch (Exception ex)
            {
                return new object[] { new { readError = ex.GetType().Name, message = ex.Message } };
            }
        }

        private static string PaperweightInventoryTrace(
            string stage,
            string input,
            Button itemsButton,
            List<object> observedEvents)
        {
            var menu = Get<MainMenu>();
            var view = View();
            GameObject selected = EventSystem.current?.currentSelectedGameObject;
            var activeRoots = new List<object>();
            if (view?.Root != null)
            {
                Transform rootTransform = view.Root.transform;
                for (int i = 0; i < rootTransform.childCount; i++)
                {
                    Transform child = rootTransform.GetChild(i);
                    activeRoots.Add(new
                    {
                        name = child.name,
                        activeSelf = child.gameObject.activeSelf,
                        activeInHierarchy = child.gameObject.activeInHierarchy,
                    });
                }
            }

            object[] visibleButtons = view?.Content == null
                ? Array.Empty<object>()
                : view.Content.GetComponentsInChildren<Button>(false).Select(button =>
                {
                    var control = button.GetComponent<UI.NativeMenus.NativeMenuControl>();
                    return (object)new
                    {
                        name = button.name,
                        label = control?.Label,
                        interactable = button.interactable,
                        activeInHierarchy = button.gameObject.activeInHierarchy,
                    };
                }).ToArray();

            string payload = JsonConvert.SerializeObject(new
            {
                stage,
                input,
                frame = Time.frameCount,
                gameState = Get<GameStateManager>().GetCurrentState().ToString(),
                focused = Application.isFocused,
                eventSystemFocused = EventSystem.current?.isFocused,
                mainMenuOpen = menu.IsOpen,
                nativePage = Field(menu, "_nativePage")?.ToString(),
                viewVisible = view?.IsVisible,
                viewTitle = view?.Title,
                activeRoots,
                visibleButtons,
                selectedControl = selected == null
                    ? null
                    : new
                    {
                        name = selected.name,
                        activeInHierarchy = selected.activeInHierarchy,
                        instanceId = PaperweightIdentity(selected),
                    },
                lastActiveInputDevice = Get<InputManager>()?.GetLastActiveInputDevice()?.ToString(),
                devices = InputSystem.devices.Select(device => new
                {
                    id = device.deviceId,
                    name = device.name,
                    layout = device.layout,
                    native = device.native,
                    enabled = device.enabled,
                }).ToArray(),
                mice = InputSystem.devices.OfType<Mouse>().Select(mouse =>
                {
                    Vector2 pos = mouse.position.ReadValue();
                    return new
                    {
                        id = mouse.deviceId,
                        name = mouse.name,
                        native = mouse.native,
                        enabled = mouse.enabled,
                        position = new[] { pos.x, pos.y },
                        leftPressed = mouse.leftButton.isPressed,
                    };
                }).ToArray(),
                touchscreens = InputSystem.devices.OfType<Touchscreen>().Select(touch =>
                {
                    Vector2 primaryPos = touch.primaryTouch.position.ReadValue();
                    bool hasTouch0 = touch.touches.Count > 0;
                    Vector2 t0Pos = hasTouch0 ? touch.touches[0].position.ReadValue() : Vector2.zero;
                    return new
                    {
                        id = touch.deviceId,
                        name = touch.name,
                        native = touch.native,
                        enabled = touch.enabled,
                        primaryPhase = touch.primaryTouch.phase.ReadValue().ToString(),
                        primaryPosition = new[] { primaryPos.x, primaryPos.y },
                        touch0Id = hasTouch0 ? (int?)touch.touches[0].touchId.ReadValue() : null,
                        touch0Phase = hasTouch0 ? touch.touches[0].phase.ReadValue().ToString() : null,
                        touch0Position = hasTouch0 ? new[] { t0Pos.x, t0Pos.y } : null,
                    };
                }).ToArray(),
                gamepads = InputSystem.devices.OfType<Gamepad>().Select(pad =>
                {
                    Vector2 stick = pad.leftStick.ReadValue();
                    Vector2 dpad = pad.dpad.ReadValue();
                    return new
                    {
                        id = pad.deviceId,
                        name = pad.name,
                        native = pad.native,
                        enabled = pad.enabled,
                        leftStick = new[] { stick.x, stick.y },
                        dpad = new[] { dpad.x, dpad.y },
                        southPressed = pad.buttonSouth.isPressed,
                    };
                }).ToArray(),
                uiPointerStates = PaperweightSnapshotUiPointerStates(),
                itemsButtonDestroyed = !ReferenceEquals(itemsButton, null) && itemsButton == null,
                itemsButton = itemsButton == null
                    ? null
                    : new
                    {
                        name = itemsButton.name,
                        interactable = itemsButton.interactable,
                        activeInHierarchy = itemsButton.gameObject.activeInHierarchy,
                    },
                observedItemButtonEvents = observedEvents?.ToArray(),
            });
            Debug.Log("PAPERWEIGHT_INVENTORY_OBSERVATION " + payload);
            return payload;
        }

        private static IEnumerator PaperweightInventory(string input)
        {
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            PaperweightInventoryTrace("beforeKeyU", input, null, null);
            yield return NaturalOpeningKey(Key.U); // real Gameplay.ToggleMainMenu binding
            yield return Wait(() => Get<MainMenu>().IsOpen, "real ordinary menu input");
            Button itemsButton = ButtonFor("物品");
            var observedEvents = new List<object>();
            PaperweightInventoryTrace("afterMenuOpen-beforeItemsActivate", input, itemsButton, observedEvents);
            var passiveObserver = itemsButton.gameObject.AddComponent<PaperweightPassiveButtonObserver>();
            passiveObserver.Bind(observedEvents);
            UnityAction onClickRecorder = () => PaperweightRecordInventoryButtonEvent(observedEvents, "onClick", null);
            itemsButton.onClick.AddListener(onClickRecorder);
            try
            {
                yield return Activate(itemsButton, input);
            }
            finally
            {
                if (itemsButton != null)
                    itemsButton.onClick.RemoveListener(onClickRecorder);
                if (passiveObserver != null)
                    UnityEngine.Object.Destroy(passiveObserver);
            }

            PaperweightInventoryTrace("afterItemsActivate-beforePropTab", input, itemsButton, observedEvents);
            Button specialTab;
            try
            {
                specialTab = NamedRow("PropTab 特殊");
            }
            catch (Exception ex)
            {
                string diag = PaperweightInventoryTrace("namedRowFailed-PropTabSpecial", input, itemsButton, observedEvents);
                throw new InvalidOperationException(
                    $"NamedRow(\"PropTab 特殊\") failed during PaperweightInventory(input={input}): {ex.Message}; diagnostic={diag}",
                    ex);
            }

            yield return Activate(specialTab, input);
            yield return null;
            yield return null;
            Assert.That(View().Title, Is.EqualTo("物品"));
        }

        private static IEnumerator PaperweightPlace(int id, int linkedId, int itemId, string input,
            PaperweightProbe probe, NaturalOpeningEvents events)
        {
            yield return PaperweightOpenDesk(id, probe, events);
            var scene = Get<SceneManager>().GetCurrentScene();
            var desk = (PaperweightDeskObject)scene.GetSceneObject(id);
            var lease = scene.NativePaperweightSelection;
            int before = Get<InventoryManager>().GetQuantity(itemId);
            Assert.That(lease.ExpectedItemId, Is.EqualTo(itemId));
            yield return PaperweightInventory(input);
            Assert.That(Get<InventoryManager>().GetQuantity(itemId), Is.EqualTo(before), "Browsing never pre-debits.");
            Assert.That(desk.ObjectInfo.Times, Is.EqualTo(1));
            yield return Activate(NamedRow("ItemRow " + itemId), input);
            Button use = ButtonFor("使用");
            Assert.That(use.GetComponentsInChildren<TextMeshProUGUI>(true).Any(text => text.text == "放置"), Is.True);
            Assert.That(Get<InventoryManager>().GetQuantity(itemId), Is.EqualTo(before));
            PaperweightCapture("Paperweight-place-" + id + "-" + input);
            yield return Activate(use, input);
            yield return PaperweightAwaitCheckAndLink(scene, desk, linkedId, lease, before);
        }

        private static IEnumerator PaperweightAwaitCheckAndLink(GameScene scene, PaperweightDeskObject desk,
            int linkedId, GameScene.PaperweightSelection lease, int previousQuantity)
        {
            var linked = (PaperweightObject)scene.GetSceneObject(linkedId);
            uint activated = linked.ObjectInfo.ScriptActivated;
            byte times = linked.ObjectInfo.Times;
            var action = PaperweightPlayer(scene).GetComponent<ActorActionController>();
            yield return Wait(() => lease.Phase == GameScene.PaperweightSelectionPhase.Checking, "real submitted stock starts Check");
            Assert.That(Get<InventoryManager>().GetQuantity(lease.ExpectedItemId), Is.EqualTo(previousQuantity - 1));
            Assert.That(desk.ObjectInfo.Times, Is.Zero);
            Assert.That(action.GetCurrentAction(), Is.EqualTo(ActorConstants.ActionToNameMap[ActorActionType.Check]).IgnoreCase);
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(1));
            Assert.That(action.NativeActionIsWaiting, Is.True);
            Assert.That(Get<SaveManager>().CanSave(), Is.False);
            Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False);
            double began = GameTimeProvider.Instance.TimeSinceStartup;
            int frames = 0;
            float deadline = Time.realtimeSinceStartup + 30f;
            while (action.NativeActionIsWaiting)
            {
                Assert.That(linked.ObjectInfo.InitActive, Is.Zero, "The real Check waiter, not an arbitrary .8s timer, gates linked activation.");
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                frames++;
                yield return null;
            }
            Assert.That(frames, Is.GreaterThan(0), "Observe the actual live action completion boundary.");
            yield return Wait(() => !lease.HasWork && PaperweightReady(), "actual Check/link owner and lockers retire");
            Assert.That(linked.ObjectInfo.InitActive, Is.EqualTo(1));
            Assert.That(linked.IsActivated, Is.True);
            Assert.That(linked.GetGameEntity().IsNullOrDisposed(), Is.False);
            Assert.That(linked.GetGameEntity().GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.True);
            Assert.That(linked.ObjectInfo.ScriptActivated, Is.EqualTo(activated), "Native active is not generic opcode85.");
            Assert.That(linked.ObjectInfo.Times, Is.EqualTo(times));
            Assert.That(linked.NativePaperweightSelectedRole, Is.True);
            foreach (var peer in scene.GetSceneObjects().OfType<PaperweightObject>().Where(item => item.ObjectInfo.Id != linkedId &&
                item.ObjectInfo.LinkedObjectGroupId == 1))
                Assert.That(peer.NativePaperweightSelectedRole, Is.False);
            yield return null;
            yield return null;
            Assert.That(Get<InventoryManager>().GetQuantity(lease.ExpectedItemId), Is.EqualTo(previousQuantity - 1));
            Assert.That(desk.ObjectInfo.Times, Is.Zero);
            PaperweightArtifact("check-" + desk.ObjectInfo.Id + "-" + lease.Generation + ".json", new
            {
                desk = desk.ObjectInfo.Id,
                generation = lease.Generation,
                expected = lease.ExpectedItemId,
                frames,
                actualGameSecondsObserved = GameTimeProvider.Instance.TimeSinceStartup - began,
                linked = linked.ObjectInfo.Id,
                active = linked.ObjectInfo.InitActive,
                scriptActivated = linked.ObjectInfo.ScriptActivated,
            });
        }

        private static readonly Vector2Int[] PaperweightPoint36Waypoints =
        {
            new(287, 141), new(289, 141), new(289, 166),
            new(291, 166), new(291, 170), new(292, 170),
            new(292, 171), new(296, 171), new(296, 175),
            new(297, 175), new(297, 176), new(308, 176),
            new(308, 199), new(311, 199), new(311, 200),
        };

        private static IEnumerator PaperweightSaveAt36AndReload(PaperweightProbe probe, NaturalOpeningEvents events)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetSceneInfo().Is("m19", "1"), Is.True);
            var point = scene.GetSceneObject(36) as SavingPointObject;
            Assert.That(point, Is.Not.Null);
            Assert.That(point.IsActivated && point.ObjectInfo.Times == 255, Is.True);
            // Successor raw-NAV proof requires distance>=2 on every cell;
            // these waypoints avoid the distance1 route in the sealed initial
            // fixture report. Actual dynamic path execution remains asserted.
            foreach (var tile in PaperweightPoint36Waypoints)
                yield return PaperweightWalkTile(tile, events);
            var saves = Get<SaveManager>();
            Assert.That(saves.CanSave(), Is.False);
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(Get<PlayerGamePlayManager>().CanApproachSavingPointOnStraightLine(scene, point,
                PaperweightPlayer(scene).Transform.Position, 0), Is.True);
            yield return NaturalOpeningKey(Key.Space);
            yield return Wait(() => Get<MainMenu>().IsOpen && !Get<PlayerGamePlayManager>().IsApproachingSavingPoint,
                "real point36 player interaction obtains the scoped system-save menu");
            // Wait one frame for Unity's canvas render/depth pass after TryOpenSavingPointMenu
            // activates NativeMenuRoot on this Update frame, matching menu-open tests.
            yield return null;
            bool scopedPermission = saves.CanSave() && saves.NativeSystemSaveEnabled;
            Assert.That(scopedPermission, Is.True);
            GameSaveSnapshot before = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            JToken durable = Pal3ANaturalDurableState(before);
            Button group = View().Content.GetComponentsInChildren<UI.NativeMenus.NativeMenuControl>()
                .Single(control => control.Label.StartsWith("存档 ", StringComparison.Ordinal)).GetComponent<Button>();
            yield return Activate(group, "mouse");
            yield return Activate(ButtonFor("90–99"), "mouse");
            PaperweightCapture("Paperweight-point36-slot99");
            yield return Activate(View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99"), "pad");
            Assert.That(saves.GetSlotCardData(99).Readable, Is.True);
            var card = saves.GetSlotCardData(99);
            Get<MainMenu>().HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(saves.CanSave(), Is.False, "Closing the point service cannot permanently unlock this maze.");
            Get<InventoryManager>().Execute(new InventoryAddMoneyCommand(before.Money == int.MaxValue ? -1 : 1));
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => Get<MainMenu>().IsOpen && (bool)Field(Get<MainMenu>(), "_isInInitView"), "real title before public slot reload");
            Assert.That(saves.TryLoadSlot(99, card.Revision, Get<MainMenu>().HideMenu, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => PaperweightReady() && Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m19", "1"),
                "real point36-produced slot restores through the production load");
            bool durableEqual = JToken.DeepEquals(durable, Pal3ANaturalDurableState((GameSaveSnapshot)Call(saves, "CaptureSnapshot")));
            Assert.That(durableEqual, Is.True);
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(saves.CanSave(), Is.False);
            PaperweightArtifact("partial-checkpoint.json", new
            {
                slot = 99,
                savedRoom = "m19/1",
                actualPoint = point.ObjectInfo.Id,
                changed,
                readable = card.Readable,
                permissionDuringSave = scopedPermission,
                permissionAfterLoad = saves.NativeSystemSaveEnabled,
                canSaveAfterLoad = saves.CanSave(),
                durableEqual,
                scenes = events.Scenes.Select(value => value.ToLowerInvariant()).ToArray(),
                events = probe.Events,
            });
        }

        private static (Vector2Int Tile, Vector3 World) PaperweightFindFarTile(GameScene scene, PaperweightDeskObject desk,
            bool clear, float minimum, bool qualifySurface = false)
        {
            Tilemap tiles = scene.GetTilemap();
            var layer = tiles.GetLayer(0);
            var map = Get<MinimapManager>().GetNativeObjectOwnershipMap(scene);
            map.Refresh();
            var candidates = new List<(Vector2Int Tile, Vector3 World)>();
            for (int index = 0; index < layer.Tiles.Length; index++)
            {
                var tile = new Vector2Int(index % layer.Width, index / layer.Width);
                if (!tiles.TryGetTile(tile, 0, out var raw) || raw.DistanceToNearestObstacle <= 1 || !raw.IsWalkable())
                    continue;
                Vector3 position = tiles.GetWorldPosition(tile, 0);
                float distance = Vector3.ProjectOnPlane(position - desk.ScriptMovementPosition, Vector3.up).magnitude;
                if (scene.GetSceneObjects().Any(item => item.IsActivated && !item.ObjectInfo.TileMapTriggerRect.IsEmpty &&
                        item.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(tile.x, tile.y)))
                    continue;
                float ground = map.GetGroundHeight(0, position);
                float deskGround = map.GetGroundHeight(0, desk.ScriptMovementPosition);
                if (!float.IsFinite(distance) || !float.IsFinite(ground) || !float.IsFinite(deskGround) ||
                    distance < minimum || distance > 12f ||
                    !map.CanGoMovementTile(0, tile.x, tile.y, raw.DistanceToNearestObstacle) ||
                    MathF.Abs(ground - deskGround) > 36f / 20f)
                    continue;
                // The desk center can be NAV0. Neither range-only travel nor
                // the actual OBB surface approach requires walking into that center.
                candidates.Add((tile, position));
            }
            Assert.That(candidates, Is.Not.Empty, "The actual M19 NAV needs a real " + (clear ? "clear" : "blocked") + " far47 endpoint.");
            var ordered = candidates.OrderBy(candidate => Vector3.Distance(candidate.World, desk.ScriptMovementPosition)).ToArray();
            if (!qualifySurface)
            {
                // Range-only vectors require a normally reachable actual far
                // endpoint, not a native line through the desk's solid center.
                var player = PaperweightPlayer(scene);
                Vector2Int from = player.GetComponent<ActorMovementController>().GetTilePosition();
                var obstacles = scene.GetAllActiveActorBlockingTilePositions(0, new[] { Get<PlayerActorManager>().GetPlayerActorId() });
                var walkability = new bool[layer.Tiles.Length];
                for (int index = 0; index < walkability.Length; index++)
                {
                    int x = index % layer.Width, y = index / layer.Width;
                    var raw = layer.Tiles[index];
                    walkability[index] = raw.IsWalkable() && map.CanGoMovementTile(0, x, y, raw.DistanceToNearestObstacle);
                }
                foreach (var candidate in ordered)
                {
                    var path = tiles.FindPathToTilePositionThreadSafe(from, candidate.Tile, 0, obstacles,
                        requireReachable: true, walkability: walkability);
                    if (path.Length != 0)
                        return candidate;
                }
                Assert.Fail("No real ordinary-path reachable far47 endpoint; do not replace range cancellation with a near point.");
                return default;
            }
            // This is a read-only fixture predicate, not interaction/selection
            // dispatch. Center-line obstruction alone is insufficient: the
            // actual approach stops at a loaded-OBB surface, before the center.
            desk.GetNativePaperweightRawWidth(scene);
            MethodInfo find = typeof(PaperweightDeskObject).GetMethod("TryFindApproach", Members);
            Assert.That(find, Is.Not.Null);
            foreach (var candidate in ordered)
            {
                PaperweightWaypoint(scene, candidate.Tile);
                var player = PaperweightPlayer(scene);
                object[] arguments =
                {
                    new InteractionContext { CurrentScene = scene, PlayerActorGameEntity = player, InitObjectId = desk.ObjectInfo.Id },
                    Vector3.zero,
                };
                bool eligible = (bool)find.Invoke(desk, arguments);
                Vector3 target = (Vector3)arguments[1];
                float heightDelta = MathF.Abs(map.GetGroundHeight(0, target) - player.Transform.Position.y);
                bool exactLine = SavingPointInteractionRules.IsStraightLineClear(candidate.Tile,
                    tiles.GetTilePosition(target, 0), (x, y) => tiles.TryGetTile(new Vector2Int(x, y), 0, out var step) &&
                        map.CanGoTile(0, x, y, desk.ObjectInfo.Id, step.DistanceToNearestObstacle));
                if (eligible != clear || !float.IsFinite(heightDelta) || heightDelta > 36f / 20f || exactLine != clear)
                    continue;
                PaperweightArtifact("hidden-approach-" + (clear ? "clear" : "blocked") + ".json", new
                {
                    clear,
                    eligible,
                    exactLine,
                    startTile = new[] { candidate.Tile.x, candidate.Tile.y },
                    start = new[] { player.Transform.Position.x, player.Transform.Position.y, player.Transform.Position.z },
                    actualSurfaceTarget = new[] { target.x, target.y, target.z },
                    heightDelta,
                    desk = desk.ObjectInfo.Id,
                    hidden = !desk.IsActivated,
                });
                return candidate;
            }
            Assert.Fail("No actual loaded-OBB surface " + (clear ? "clear" : "blocked") + " far endpoint: do not substitute center-line or invalid height.");
            return default;
        }

        private static void PaperweightAssertM19Rows()
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(scene.GetSceneInfo().Is("m19", "8"), Is.True);
            Assert.That(scene.GetSceneObjects().Count(), Is.EqualTo(24));
            foreach (var pair in new[] { (Desk: 20, Link: 4, Item: 6657), (Desk: 21, Link: 6, Item: 6659), (Desk: 22, Link: 5, Item: 6658) })
            {
                var desk = scene.GetSceneObject(pair.Desk);
                Assert.That(desk, Is.TypeOf<PaperweightDeskObject>());
                Assert.That(desk.ObjectInfo.Times, Is.EqualTo(1));
                Assert.That(desk.ObjectInfo.LinkedObjectId, Is.EqualTo(pair.Link));
                Assert.That(desk.ObjectInfo.ScriptId, Is.EqualTo(1301));
                var paper = (PaperweightObject)scene.GetSceneObject(pair.Link);
                Assert.That(paper.ObjectInfo.NotUsed, Is.EqualTo(pair.Item));
                Assert.That(paper.ObjectInfo.LinkedObjectGroupId, Is.EqualTo(1));
                Assert.That(paper.ObjectInfo.LinkedObjectId, Is.EqualTo(27));
                Assert.That(paper.ObjectInfo.Times, Is.EqualTo(255));
                Assert.That(paper.ObjectInfo.ScriptId, Is.EqualTo(1302));
                Assert.That(paper.NativePaperweightSelectedRole, Is.False);
            }
            Assert.That(scene.GetSceneObject(26).IsActivated, Is.False);
            Assert.That(scene.GetSceneObject(27).ObjectInfo.ScriptId, Is.EqualTo(1303));
            PaperweightAssertActive(0, 0, 0);
        }

        private static void PaperweightAssertActive(int four, int five, int six)
        {
            var scene = Get<SceneManager>().GetCurrentScene();
            Assert.That(new[] { 4, 5, 6 }.Select(id => (int)scene.GetSceneObject(id).ObjectInfo.InitActive), Is.EqualTo(new[] { four, five, six }));
            Assert.That(new[] { 4, 5, 6 }.Select(id => scene.GetSceneObject(id).IsActivated),
                Is.EqualTo(new[] { four != 0, five != 0, six != 0 }));
        }

        private static void PaperweightCapture(string name)
        {
            string output = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            Assert.That(output, Is.Not.Null.And.Not.Empty, "The isolated runner owns these controlled UI-camera captures.");
            Capture(View(), name);
            var scene = Get<SceneManager>().GetCurrentScene();
            PaperweightArtifact("capture-" + name + ".json", new
            {
                name,
                width = Screen.width,
                height = Screen.height,
                title = View().Title,
                city = scene.GetSceneInfo().CityName.ToLowerInvariant(),
                room = scene.GetSceneInfo().SceneName,
                menu = Get<MainMenu>().IsOpen,
                selection = scene.NativePaperweightSelection?.Phase.ToString(),
                frame = Time.frameCount,
            });
        }

        private static void PaperweightArtifact(string name, object value)
        {
            string root = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
            Assert.That(root, Is.Not.Null.And.Not.Empty);
            string directory = Path.Combine(root, "PaperweightNative");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, name), JsonConvert.SerializeObject(value, Formatting.Indented));
        }

        private sealed class PaperweightProbe : IDisposable,
            ICommandExecutor<DialogueRenderTextCommand>, ICommandExecutor<SceneLoadCommand>,
            ICommandExecutor<SceneActivateObjectCommand>, ICommandExecutor<ScriptFinishedRunningNotification>,
            ICommandExecutor<UIDisplayNoteCommand>, ICommandExecutor<BattleActorCollideWithPlayerActorNotification>
        {
            internal int Hints, WrongHints;
            internal readonly List<PalScriptRunner> NormalFinished = new();
            internal readonly List<string> Events = new();
            internal readonly List<string> Notes = new();
            private readonly HashSet<PalScriptRunner> _owners = new();

            internal PaperweightProbe() => CommandExecutorRegistry<ICommand>.Instance.Register(this);

            public void Execute(UIDisplayNoteCommand command)
            {
                Notes.Add(command.Note);
                Debug.Log("PAPERWEIGHT_NOTE_DIAGNOSTIC " + JsonConvert.SerializeObject(new
                {
                    note = command.Note,
                    frame = Time.frameCount
                }));
            }

            public void Execute(BattleActorCollideWithPlayerActorNotification command)
            {
                Debug.Log("PAPERWEIGHT_COLLISION_DIAGNOSTIC " + JsonConvert.SerializeObject(new
                {
                    command.CombatActorId,
                    command.PlayerActorId,
                    frame = Time.frameCount,
                    state = Get<GameStateManager>().GetCurrentState().ToString(),
                }));
                var scene = Get<SceneManager>().GetCurrentScene();
                if (scene != null)
                    PaperweightFieldTrace("actualBattleCollision", scene, null);
            }

            public void Execute(DialogueRenderTextCommand command)
            {
                var caller = Get<ScriptManager>().GetCommandCallRoot(command);
                if (caller?.ScriptId is not (1301 or 1302))
                    return;
                Assert.That(caller.ScriptType, Is.EqualTo(PalScriptType.Scene));
                _owners.Add(caller);
                var scene = Get<SceneManager>().GetCurrentScene();
                if (caller.ScriptId == 1301)
                {
                    Hints++;
                    Assert.That(scene.NativePaperweightSelection?.Phase, Is.EqualTo(GameScene.PaperweightSelectionPhase.Hint));
                    Assert.That(Get<ScriptManager>().NativeInteractions.ObjectCount, Is.GreaterThan(0));
                    Assert.That(Get<ScriptManager>().NativeInteractions.ScriptCount, Is.GreaterThan(0));
                    Assert.That(Field(scene.NativePaperweightSelection, "_hintRunner"), Is.SameAs(caller));
                }
                else
                    WrongHints++;
                Events.Add("dialogue:" + caller.ScriptId);
            }

            public void Execute(SceneLoadCommand command)
            {
                var caller = Get<ScriptManager>().GetCommandCallRoot(command);
                if (caller?.ScriptId is 1001 or 1002 or 1067)
                {
                    _owners.Add(caller);
                    Events.Add("scene:" + caller.ScriptId + ":" + command.SceneCityName.ToLowerInvariant() + "/" + command.SceneName.ToLowerInvariant());
                }
            }

            public void Execute(SceneActivateObjectCommand command)
            {
                var caller = Get<ScriptManager>().GetCommandCallRoot(command);
                if (caller?.ScriptId != 1303)
                    return;
                Assert.That(command.ObjectId, Is.EqualTo(26));
                Assert.That(command.IsActive, Is.EqualTo(1));
                _owners.Add(caller);
                Events.Add("1303:85(26,1)");
            }

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (command.Runner == null || !_owners.Contains(command.Runner))
                    return;
                Assert.That(command.IsCanceled, Is.False, "The observed original route/hint must finish normally.");
                Assert.That(command.Matches(command.Runner), Is.True);
                NormalFinished.Add(command.Runner);
                Events.Add("normal:" + command.ScriptId);
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class PaperweightSource : IDisposable
        {
            private readonly GameResourceProvider _resources = Get<GameResourceProvider>();
            private readonly ICpkFileSystem _files;
            private readonly Dictionary<uint, string> _allBlocks;
            private readonly uint[] _keys;
            private static readonly Dictionary<uint, string> Expected = new()
            {
                [1001] = "9790dee5f1ddbce7f98a9cde9acb831f626a17fde301d902a76899b57306c9ca",
                [1002] = "f2750e622f766ef70aa480aecdb82c07f0804af75010dd9bfb548cc6590744f2",
                [1067] = "bd8f0e622b005cd8880a84cc41dfde9bd9eceb3e49b7fb2b3edaca5839f11f62",
                [1301] = "325775fae1ad4998835e3f63c058fd7fbe13760eaf1733f2377a68018201e494",
                [1302] = "4dde8f82460745dd2d9a76b5829633ceb5cb30da07daa60a460e7d3004348727",
                [1303] = "f22210d18f794efa8f5acc0d1cf6e98a800923e1e8411897fe9ae36e11423ef2",
            };

            internal PaperweightSource()
            {
                _files = (ICpkFileSystem)Field(_resources, "_fileSystem");
                Assert.That(Hash(_files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("m19", "1"))), Is.EqualTo("11ccd0d4c40b7ba412f2a7bc76da3d318b8f7e35e3fcd11a46e5bd5e19a376cc"));
                Assert.That(Hash(_files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("m19", "8"))), Is.EqualTo("fa1283cdbdb466aee898ab2823d47b6297205a565d143d093ff72bd0402432f3"));
                Assert.That(Hash(_files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("m19", "3"))), Is.EqualTo("79dc3a3c068c2ba3f35e46b122f9c829c063f035858e26272a8cddb0fd28f2c6"));
                SceFile scripts = _resources.GetGameResourceFile<SceFile>(FileConstants.GetSceneSceFileVirtualPath("m19"));
                _allBlocks = scripts.ScriptBlocks.ToDictionary(pair => pair.Key, pair => Hash(pair.Value.ScriptData));
                _keys = scripts.ScriptBlocks.Keys.OrderBy(id => id).ToArray();
                AssertUnchanged();
            }

            private static string Hash(byte[] bytes)
            {
                using var hash = SHA256.Create();
                return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
            }

            internal void AssertUnchanged()
            {
                Assert.That(Hash(_files.ReadAllBytes(FileConstants.GetSceneSceFileVirtualPath("m19"))), Is.EqualTo("5e3630a85eb06f7055395cb790a891fd2162f4b9cf4fe013d1f7293b110c3411"));
                var source = _resources.GetGameResourceFile<SceFile>(FileConstants.GetSceneSceFileVirtualPath("m19"));
                Assert.That(source.ScriptBlocks.Keys.OrderBy(id => id), Is.EqualTo(_keys));
                foreach (var expected in _allBlocks)
                    Assert.That(Hash(source.ScriptBlocks[expected.Key].ScriptData), Is.EqualTo(expected.Value));
                foreach (var expected in Expected)
                    Assert.That(Hash(source.ScriptBlocks[expected.Key].ScriptData), Is.EqualTo(expected.Value));
                if (Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().CityName.Equals("m19", StringComparison.OrdinalIgnoreCase) == true)
                {
                    var active = (SceFile)Field(Get<ScriptManager>(), "_currentSceFile");
                    Assert.That(active.ScriptBlocks.Keys.OrderBy(id => id), Is.EqualTo(_keys));
                    foreach (var expected in _allBlocks)
                        Assert.That(Hash(active.ScriptBlocks[expected.Key].ScriptData), Is.EqualTo(expected.Value));
                }
            }

            public void Dispose() => AssertUnchanged();
        }
    }
}
#endif
