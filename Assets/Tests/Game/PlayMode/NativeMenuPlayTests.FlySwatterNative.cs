// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using Core.DataReader.Ui;
    using Engine.Core.Abstraction;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Dialogue;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using GameSystems.Team;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using Script;
    using Script.Waiter;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
        private static FlySwatterPresentation FlyNativeView(MiniGameScreen screen) =>
            ((List<IDisposable>)Field(screen, "_owned")).OfType<FlySwatterPresentation>().Single();

        private static Image FlyNativeImage(MiniGameScreen screen) =>
            screen.Board.GetComponentsInChildren<Image>(true).Single(image => image.name == "Native fly swatter");

        private static RawImage FlyNativeLiveFly(MiniGameScreen screen) =>
            screen.Board.GetComponentsInChildren<RawImage>(true).Single(image => image.name.EndsWith("Flyer_nor.tga", StringComparison.OrdinalIgnoreCase));

        private static MiniGameScreen FlyNativeOpen(int seed = 1, float speed = .0001f)
        {
            var host = Get<MiniGameHost>();
            Assert.That(host.Current, Is.Null);
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            host.Runtime.Context.Options.UseFixedSeed = true;
            host.Runtime.Context.Options.Seed = seed;
            // Supported developer speed, not a private fly/dead/position write.
            // Tests use real delta-zero callbacks to retain initial fly position.
            host.Runtime.Context.Options.FlySpeedScale = speed;
            host.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartSwatAFlyCommand()));
            MiniGameScreen screen = host.Current;
            Assert.That(screen, Is.Not.Null);
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            return screen;
        }

        private static IEnumerator FlyNativeReady(MiniGameScreen screen)
        {
            yield return Pal3MiniGameSoundsReady(screen);
            // No EOF in ordinary Host cases: batchmode must not wait for a
            // visible Game view. Overlay-only cases explicitly wait real EOF.
            yield return null;
            yield return null;
            Assert.That(screen.Canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
        }

        private static Vector2 FlyNativeScreenPoint(MiniGameScreen screen, Vector2 local) =>
            RectTransformUtility.WorldToScreenPoint(null, screen.Board.TransformPoint(local));

        private static IEnumerator FlyNativeMouse(Mouse mouse, MiniGameScreen screen, Vector2 local, bool down)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState
            {
                position = FlyNativeScreenPoint(screen, local),
                buttons = down ? (ushort)1 : (ushort)0,
            });
            yield return null;
        }

        private static int FlyNativeReward()
        {
            var source = new System.Random(1);
            Assert.That(source.NextDouble(), Is.GreaterThanOrEqualTo(.1), "Independent deterministic single-fly fixture.");
            source.Next(-6, 6);
            return source.Next(1, 21);
        }

        private static int FlyNativeHealthAfter(int before) => before <= 0 ? 0 :
            Math.Max(1, before - Math.Max(1, before / 100));

        private static IEnumerator FlyNativeDrop(MiniGameScreen screen)
        {
            // Normal dead-fly motion crosses the actual bottom; never set Dead,
            // Gone, reward, finished or invoke Settle/Finish privately.
            float lastVisibleY = float.PositiveInfinity;
            for (int frame = 0; frame < 24 && !FlyNativeView(screen).State.IsFinished; frame++)
            {
                lastVisibleY = FlyNativeLiveFly(screen).rectTransform.anchoredPosition.y;
                yield return Pal3MiniGameSoundsFrame(screen, .25f);
            }
            Assert.That(FlyNativeView(screen).State.IsFinished, Is.True);
            Assert.That(FlyNativeLiveFly(screen).gameObject.activeSelf, Is.False);
            Assert.That(lastVisibleY, Is.GreaterThan(-244), "Last live centre is above the native56 threshold.");
            Assert.That(FlyNativeLiveFly(screen).rectTransform.anchoredPosition.y, Is.LessThanOrEqualTo(-244), "Natural death crossing uses centre600-56, not the old160 or an extra sprite16.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FlySwatterStopsBuzzingAtLastHitBeforeSettlement()
        {
            yield return BootAndEnter();
            using var world = new EncampM06WorldScope();
            using var scope = new EncampNativeScope();
            var inventory = Get<InventoryManager>();
            int triple = Enumerable.Range(0, 200).First(seed => new System.Random(seed).NextDouble() < .1);
            foreach (int seed in new[] { 1, triple })
            {
                bool overflow = seed == triple;
                inventory.RestoreInventory(overflow ? int.MaxValue : 0, inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value));
                scope.Events.Clear();
                MiniGameScreen screen = FlyNativeOpen(seed);
                yield return FlyNativeReady(screen);
                var flies = screen.Board.GetComponentsInChildren<RawImage>().Where(image =>
                    image.name.EndsWith("Flyer_nor.tga", StringComparison.OrdinalIgnoreCase) ||
                    image.name.EndsWith("Flyer_gold.tga", StringComparison.OrdinalIgnoreCase)).ToArray();
                Assert.That(flies.Length, Is.EqualTo(overflow ? 3 : 1));
                screen.Point(new Vector2(200, 0));
                CollectionAssert.DoesNotContain(scope.Events, "loop.end:wa039");
                screen.Point(new Vector2(10, -7));
                foreach (RawImage fly in flies)
                    FlyFullAssertDead(screen, fly);
                Assert.That(FlyNativeView(screen).State.IsFinished, Is.False);
                Assert.That(scope.Events.Count(item => item == "loop.end:wa039"), Is.EqualTo(1));
                for (int frame = 0; frame < 24 && !FlyNativeView(screen).State.IsFinished; frame++)
                    yield return Pal3MiniGameSoundsFrame(screen, .25f);
                Assert.That(FlyNativeView(screen).State.IsFinished, Is.True);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(overflow ? int.MaxValue : FlyNativeReward()));
                var leave = Pal3MiniGameSoundsButton(screen, "离开");
                Assert.That(leave.GetComponentInChildren<TMPro.TextMeshProUGUI>().text,
                    Is.EqualTo(overflow ? "放弃并离开" : "离开"));
                Assert.That(Pal3MiniGameSoundsButton(screen, "挥拍").GetComponentInChildren<TMPro.TextMeshProUGUI>().text,
                    Is.EqualTo(overflow ? "重试领取" : "重新开始"));
                Assert.That(screen.Root.GetComponentsInChildren<Button>(true).Any(button => button.name == "放弃奖励并离开"), Is.False);
                screen.Cancel();
                Assert.That(screen.IsOpen, Is.False);
                Assert.That(scope.Events.Count(item => item == "loop.end:wa039"), Is.EqualTo(1));
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FlySwatterRestartReplaysOnTheSameScreenAndSettlesEachRoundOnce()
        {
            yield return BootAndEnter();
            using var world = new EncampM06WorldScope();
            using var scope = new EncampNativeScope();
            using var devices = new AppraisalNativeDevices();
            var inventory = Get<InventoryManager>();
            var progress = Get<PlayerProgressManager>();
            inventory.RestoreInventory(0, inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value));
            int health = progress.GetCurrentAttributes(0)[0];
            var screen = FlyNativeOpen();
            yield return FlyNativeReady(screen);
            var primary = Pal3MiniGameSoundsButton(screen, "挥拍");
            var label = primary.GetComponentInChildren<TMPro.TextMeshProUGUI>();
            var owned = (List<IDisposable>)Field(screen, "_owned");
            int initialOwners = owned.Count;
            int reward = 0;

            for (int round = 1; round <= 3; round++)
            {
                var flies = screen.Board.GetComponentsInChildren<RawImage>()
                    .Where(image => image.name.EndsWith("Flyer_nor.tga", StringComparison.OrdinalIgnoreCase) ||
                        image.name.EndsWith("Flyer_gold.tga", StringComparison.OrdinalIgnoreCase)).ToArray();
                Assert.That(flies.Length, Is.EqualTo(1).Or.EqualTo(3));
                Assert.That(owned.Count, Is.EqualTo(initialOwners));
                Assert.That(label.text, Is.EqualTo("挥拍"));
                Assert.That(FlyNativeImage(screen).enabled, Is.True);
                Assert.That(FlyFullView(screen).State.ResultVisible, Is.False);
                Assert.That(scope.Events.Count(item => item == "loop.begin:wa039"), Is.EqualTo(round));
                screen.Point(Vector2.zero);
                foreach (var fly in flies)
                    FlyFullAssertDead(screen, fly);
                for (int frame = 0; frame < 24 && !FlyNativeView(screen).State.IsFinished; frame++)
                    yield return Pal3MiniGameSoundsFrame(screen, .25f);
                yield return FlyFullResultReady(screen);
                Assert.That(label.text, Is.EqualTo("重新开始"));
                Assert.That(scope.Events.Count(item => item == "loop.end:wa039"), Is.EqualTo(round));
                Assert.That(scope.Events.Count(item => item == "sound:wa040"), Is.EqualTo(round));
                int earned = inventory.GetTotalMoney() - reward;
                Assert.That(earned, Is.InRange(flies.Length == 1 ? 1 : 102, flies.Length == 1 ? 20 : 239));
                reward += earned;
                health = FlyNativeHealthAfter(health);
                Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(health));
                if (round == 3)
                    break;

                yield return Activate(primary, round == 1 ? "touch" : "mouse");
                Assert.That(Get<MiniGameHost>().Current, Is.SameAs(screen));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(reward));
                Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(health));
                Assert.That(flies.All(image => image == null), Is.True);
            }

            yield return Activate(Pal3MiniGameSoundsButton(screen, "离开"), "touch");
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(reward));
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(health));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FlySwatterHostUsesRealPointerEdgesRapidPressAndOnceOnlyEconomyIncludingOverflow()
        {
            yield return BootAndEnter();
            using var logs = new WorldFireLogs();
            using var world = new EncampM06WorldScope();
            using var scope = new EncampNativeScope();
            using var devices = new AppraisalNativeDevices();
            var inventory = Get<InventoryManager>();
            var progress = Get<PlayerProgressManager>();
            inventory.RestoreInventory(0, inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value));
            var itemsBefore = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            int health = Math.Min(200, progress.GetMaximumAttributes(0)[0]);
            Assert.That(health, Is.GreaterThan(1));
            progress.Execute(new ActorSetAttributeValueCommand(0, 0, health)); // Legal injured real-party fixture, restored by scope.
            MiniGameScreen screen = FlyNativeOpen();
            yield return FlyNativeReady(screen);
            FlySwatterPresentation view = FlyNativeView(screen);
            RawImage fly = FlyNativeLiveFly(screen);
            Texture live = fly.texture;
            Rect liveUv = fly.uvRect;
            FlyFullAssertFrame(fly, 101);
            Assert.That(fly.rectTransform.anchoredPosition, Is.EqualTo(Vector2.zero));
            yield return FlyNativeMouse(devices.Mouse, screen, new Vector2(-40, 0), false);
            Assert.That(Vector2.Distance(view.State.Aim, new Vector2(-40, 0)), Is.LessThan(.01f));
            Assert.That(view.State.IsPressed, Is.False, "Hover is not a swing.");
            Assert.That(FlyNativeImage(screen).raycastTarget, Is.False);
            yield return FlyNativeMouse(devices.Mouse, screen, new Vector2(-40, 0), true);
            yield return FlyNativeMouse(devices.Mouse, screen, new Vector2(-40, 0), false);
            Assert.That(view.State.IsPressed, Is.True);
            CollectionAssert.DoesNotContain(scope.Events, "loop.end:wa039");
            Assert.That(fly.texture, Is.SameAs(live), "A fly 40 units right of the paddle hotspot is outside the striking face.");
            Assert.That(fly.uvRect, Is.EqualTo(liveUv));
            yield return Pal3MiniGameSoundsFrame(screen, 1f / 16);
            yield return FlyNativeMouse(devices.Mouse, screen, new Vector2(45, 0), true);
            yield return FlyNativeMouse(devices.Mouse, screen, new Vector2(45, 0), false);
            Assert.That(scope.Events.Count(item => item == "sound:wa040"), Is.EqualTo(2),
                "62.5ms of controlled UI time; the previous 180ms veto must not survive.");
            FlyFullAssertDead(screen, fly);
            Assert.That(scope.Events.Count(item => item == "loop.end:wa039"), Is.EqualTo(1),
                "The last hit must silence the loop while the dead fly is still falling.");
            Assert.That(fly.uvRect, Is.Not.EqualTo(liveUv), "Fly relative to aim=(-45,0): actual dead atlas slice changes on the real second press; same Lib1 texture is valid.");
            int killedSounds = scope.Events.Count;
            yield return FlyNativeDrop(screen);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(FlyNativeReward()));
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(FlyNativeHealthAfter(health)));
            yield return Pal3MiniGameSoundsFrame(screen, 1);
            Assert.That(scope.Events.Count, Is.EqualTo(killedSounds), "Settlement must not stop the retired loop twice or replay the swat.");
            Action oldPrimary = screen.Primary, oldCancel = screen.Cancel;
            Action<Vector2> oldPoint = screen.Point;
            yield return FlyFullResultReady(screen); // New native Note completion/fresh-frame gate.
            screen.Cancel(); // Leaving a settled round must not apply its rewards or health cost again.
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            oldPrimary();
            oldCancel();
            oldPoint(Vector2.zero);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(FlyNativeReward()));
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(FlyNativeHealthAfter(health)));
            Assert.That(scope.Events.Count(item => item == "loop.begin:wa039"), Is.EqualTo(1));
            Assert.That(scope.Events.Count(item => item == "loop.end:wa039"), Is.EqualTo(1));
            CollectionAssert.AreEquivalent(itemsBefore, inventory.GetAllItems());

            inventory.RestoreInventory(int.MaxValue, inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value));
            health = progress.GetCurrentAttributes(0)[0];
            screen = FlyNativeOpen();
            yield return FlyNativeReady(screen);
            MiniGamePointer overflowPointer = screen.Board.GetComponent<MiniGamePointer>();
            overflowPointer.OnPointerMove(new PointerEventData(EventSystem.current)
            {
                position = FlyNativeScreenPoint(screen, new Vector2(10, -7)),
            });
            screen.Advance(0, new MiniGameInput { Primary = true }); // Containment: fly relative to aim=(-10,+7), modern positive area.
            yield return FlyNativeDrop(screen);
            Assert.That(screen.IsOpen, Is.True);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(int.MaxValue));
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(health), "Unclaimed overflow cannot apply health twice or prematurely.");
            yield return FlyFullResultReady(screen);
            screen.Primary(); // Actual capacity retry after the new confirmation gate, not an ignored early press.
            Assert.That(screen.IsOpen, Is.True);
            Button discard = Pal3MiniGameSoundsButton(screen, "离开");
            Assert.That(discard.gameObject.activeSelf, Is.True);
            yield return FlyNativeButtonReady(screen, discard);
            yield return FlyFullOverflowVisual(screen, discard);
            yield return Activate(discard, "touch");
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(int.MaxValue));
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(FlyNativeHealthAfter(health)));
            CollectionAssert.AreEquivalent(itemsBefore, inventory.GetAllItems());
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FlySwatterDirectionalTouchAndResetRetireOldInputsWithoutChargingAReplacement()
        {
            yield return BootAndEnter();
            using var logs = new WorldFireLogs();
            using var world = new EncampM06WorldScope();
            using var scope = new EncampNativeScope();
            using var devices = new AppraisalNativeDevices();
            var keys = CreateTestDevice<Keyboard>();
            MiniGameScreen screen = FlyNativeOpen();
            yield return FlyNativeReady(screen);
            // Actual sampled virtual gamepad + keyboard, not direct state movement.
            InputSystem.QueueStateEvent(devices.Pad, new GamepadState { leftStick = Vector2.right });
            yield return null;
            MiniGameInput padInput = MiniGameInput.Devices();
            Assert.That(padInput.Direction.x, Is.GreaterThan(.9f));
            screen.Advance(.25f, padInput);
            Assert.That(FlyNativeView(screen).State.Aim.x, Is.EqualTo(70).Within(.01f));
            InputSystem.QueueStateEvent(devices.Pad, new GamepadState().WithButton(GamepadButton.South));
            yield return null;
            screen.Advance(0, MiniGameInput.Devices());
            Assert.That(scope.Events.Count(item => item == "sound:wa040"), Is.EqualTo(1));
            InputSystem.QueueStateEvent(devices.Pad, new GamepadState());
            yield return null;
            Keyboard keyboard = keys;
            Assert.That(Keyboard.current, Is.SameAs(keyboard));
            Assert.That(keyboard.native, Is.False);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftArrow));
            yield return null;
            screen.Advance(.125f, MiniGameInput.Devices());
            Assert.That(FlyNativeView(screen).State.Aim.x, Is.EqualTo(35).Within(.01f));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Button right = screen.Root.GetComponentsInChildren<Button>(true).Single(button => button.name == "▶");
            Vector2 directionPoint = AppraisalNativePoint(right);
            InputSystem.QueueStateEvent(devices.Touch, new TouchState { touchId = 770, phase = UnityEngine.InputSystem.TouchPhase.Began, position = directionPoint });
            yield return null;
            screen.Advance(.125f, default);
            Assert.That(FlyNativeView(screen).State.Aim.x, Is.EqualTo(70).Within(.01f), "Actual held on-screen direction still moves virtual aim.");
            InputSystem.QueueStateEvent(devices.Touch, new TouchState { touchId = 770, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = directionPoint });
            yield return null;
            screen.Advance(.125f, default);
            Assert.That(FlyNativeView(screen).State.Aim.x, Is.EqualTo(70).Within(.01f), "Release clears the on-screen held direction.");
            Vector2 touchPoint = FlyNativeScreenPoint(screen, new Vector2(-120, 60));
            InputSystem.QueueStateEvent(devices.Touch, new TouchState { touchId = 771, phase = UnityEngine.InputSystem.TouchPhase.Began, position = touchPoint });
            yield return null;
            InputSystem.QueueStateEvent(devices.Touch, new TouchState { touchId = 771, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = touchPoint });
            yield return null;
            Assert.That(Vector2.Distance(FlyNativeView(screen).State.Aim, new Vector2(-120, 60)), Is.LessThan(.01f));
            Assert.That(scope.Events.Count(item => item == "sound:wa040"), Is.EqualTo(2));
            Action oldPrimary = screen.Primary, oldCancel = screen.Cancel;
            Action<Vector2> oldPoint = screen.Point;
            var oldButton = screen.Root.GetComponentsInChildren<Button>(true).Single(button => button.name == "挥拍").onClick;
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            // Reset legitimately resets game services; compare late callbacks
            // against the POST-Reset baseline, not the retired world's values.
            int money = Get<InventoryManager>().GetTotalMoney();
            int health = Get<PlayerProgressManager>().GetCurrentAttributes(0)[0];
            MiniGameScreen replacement = FlyNativeOpen();
            yield return FlyNativeReady(replacement);
            int events = scope.Events.Count;
            oldPrimary();
            oldCancel();
            oldPoint(Vector2.zero);
            oldButton.Invoke();
            screen.Advance(10, new MiniGameInput { Primary = true, Cancel = true });
            Assert.That(scope.Events.Count, Is.EqualTo(events));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
            Assert.That(Get<PlayerProgressManager>().GetCurrentAttributes(0)[0], Is.EqualTo(health));
            Assert.That(FlyNativeView(replacement).State.IsFinished, Is.False);
            Action repeatedCancel = replacement.Cancel;
            replacement.Advance(0, new MiniGameInput { Cancel = true });
            Assert.That(replacement.IsOpen, Is.False);
            repeatedCancel();
            Assert.That(Get<PlayerProgressManager>().GetCurrentAttributes(0)[0], Is.EqualTo(FlyNativeHealthAfter(health)));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
            AssertQaAudioMuted();
        }

        private static void FlyNativeObserveButton(Button button, string phase)
        {
            Graphic graphic = button.targetGraphic;
            RectTransform rect = (RectTransform)button.transform;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Debug.Log("Fly button admission " + Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                phase,
                frame = Time.frameCount,
                button.name,
                active = button.gameObject.activeInHierarchy,
                button.interactable,
                graphicEnabled = graphic != null && graphic.enabled,
                depth = graphic != null ? graphic.depth : -99,
                culled = graphic != null && graphic.canvasRenderer.cull,
                raycastTarget = graphic != null && graphic.raycastTarget,
                screenPoint = new[] { point.x, point.y },
                size = new[] { rect.rect.width, rect.rect.height },
                groups = button.GetComponentsInParent<CanvasGroup>(true).Select(group => new
                {
                    group.name,
                    group.alpha,
                    group.interactable,
                    group.blocksRaycasts,
                    group.ignoreParentGroups,
                }).ToArray(),
                hits = hits.Select(hit => new { hit.gameObject.name, hit.depth, hit.sortingOrder }).ToArray(),
            }));
        }

        private static IEnumerator FlyNativeButtonReady(MiniGameScreen screen, Button button)
        {
            // Activation happens inside Advance after that helper's yield. It
            // does not establish a completed UGUI frame. Observe, then allow
            // real frames; retain Activate's exact raycast and touch admission.
            FlyNativeObserveButton(button, "same-frame-activated");
            yield return null;
            yield return null;
            Assert.That(screen.IsOpen && button.isActiveAndEnabled && button.IsInteractable(), Is.True);
            FlyNativeObserveButton(button, "after-two-real-frames");
        }

        private sealed class Fly681Observer : IDisposable, ICommandExecutor<MiniGameStartSwatAFlyCommand>, ICommandExecutor<ScriptFinishedRunningNotification>,
            ICommandExecutor<PlayerActorTilePositionUpdatedNotification>, ICommandExecutor<PlayerInteractWithObjectCommand>
        {
            internal PalScriptRunner Runner;
            private readonly TilemapTriggerController _controller;
            internal int Starts, Finished, Canceled, InsideContacts, ObjectRequests, EnteredEdges;
            internal readonly List<bool> InsideNotificationFlags = new();

            internal Fly681Observer(TilemapTriggerController controller)
            {
                _controller = controller ?? throw new ArgumentNullException(nameof(controller));
                _controller.OnPlayerActorEntered += OnPlayerEntered;
                try
                {
                    CommandExecutorRegistry<ICommand>.Instance.Register(this);
                }
                catch
                {
                    _controller.OnPlayerActorEntered -= OnPlayerEntered;
                    throw;
                }
            }

            private void OnPlayerEntered(object sender, (int x, int y) tile)
            {
                Assert.That(sender, Is.SameAs(_controller));
                Assert.That(tile.x, Is.EqualTo(6));
                Assert.That(tile.y, Is.EqualTo(2));
                EnteredEdges++;
                Debug.Log("Fly actual AutoTrigger entered edge: tile6,2 count=" + EnteredEdges);
            }

            public void Execute(PlayerActorTilePositionUpdatedNotification command)
            {
                if (Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().Is("q07", "n10") != true || command.LayerIndex != 0)
                    return;
                if (command.TileXPosition == 6 && command.TileYPosition == 2)
                {
                    InsideContacts++;
                    InsideNotificationFlags.Add(command.MovedByScript);
                    Debug.Log("Fly original contact: tile6,2 layer0 movedByScript=" + command.MovedByScript);
                }
            }

            public void Execute(PlayerInteractWithObjectCommand command)
            {
                if (Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().Is("q07", "n10") == true && command.SceneObjectId == 2)
                    ObjectRequests++;
            }

            public void Execute(MiniGameStartSwatAFlyCommand command)
            {
                var caller = Get<ScriptManager>().GetCommandCallRoot(command);
                Assert.That(caller?.ScriptId, Is.EqualTo(681u));
                Assert.That(caller.ScriptType, Is.EqualTo(PalScriptType.Scene));
                Runner = caller;
                Starts++;
            }

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (Runner == null || !command.Matches(Runner))
                    return;
                Assert.That(command.Runner, Is.SameAs(Runner), "A legacy id/type fallback cannot stand in for this original runner.");
                if (command.IsCanceled)
                    Canceled++;
                else
                    Finished++;
            }

            public void Dispose()
            {
                _controller.OnPlayerActorEntered -= OnPlayerEntered;
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            }
        }

        private static void Fly681AssertOriginal(SceFile file)
        {
            byte[] body = file.ScriptBlocks[681].ScriptData;
            using var hash = SHA256.Create();
            Assert.That(BitConverter.ToString(hash.ComputeHash(body)).Replace("-", "").ToLowerInvariant(),
                Is.EqualTo("eb9224b872b1ea7d1ca45e08be32f226d6f9ca93be63f240057b9990ec04bafe"));
            Assert.That(BitConverter.ToUInt16(body, 220), Is.EqualTo(105));
        }

        private static IEnumerator Fly681AdvanceDialogue(Keyboard keyboard)
        {
            // Pin the owned nonnative device; do not choose/create another
            // process keyboard through the older convenience helper.
            Assert.That(keyboard.added && keyboard.enabled && !keyboard.native, Is.True);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return NaturalOpeningInputUpdate();
            try
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
                yield return NaturalOpeningInputUpdate();
            }
            finally
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            }
            yield return NaturalOpeningInputUpdate();
            yield return new WaitForSecondsRealtime(.08f);
        }

        [UnityTest, Category("LocalGameData"), Timeout(240000)]
        public IEnumerator FlySwatterOriginalQ07ObjectTwoRunsUnmodified681Choice105AndReturnsOnce()
        {
            yield return BootAndEnter();
            using var logs = new WorldFireLogs();
            using var world = new EncampM06WorldScope();
            using var scope = new EncampNativeScope();
            using var capture = new FlyFullCaptureObserver();
            using var devices = new AppraisalNativeDevices();
            var keys = CreateTestDevice<Keyboard>();
            var host = Get<MiniGameHost>();
            host.Runtime.Context.Options.UseFixedSeed = true;
            host.Runtime.Context.Options.Seed = 1;
            host.Runtime.Context.Options.FlySpeedScale = .0001f;
            var inventory = Get<InventoryManager>();
            inventory.RestoreInventory(0, inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value));
            Pal3.Instance.Execute(new SceneLoadCommand("q07", "n10"));
            var scripts = Get<ScriptManager>();
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Q07/n10 entry completes normally, without ClearScripts");
            GameScene scene = Get<SceneManager>().GetCurrentScene();
            var target = scene.GetSceneObject(2) as AutoTriggerObject;
            Assert.That(target, Is.Not.Null);
            Assert.That(target.IsActivated, Is.True);
            Assert.That(target.ObjectInfo.ScriptId, Is.EqualTo(681u));
            Assert.That(target.ObjectInfo.Times, Is.EqualTo(255));
            Assert.That(target.ObjectInfo.LayerIndex, Is.Zero);
            Assert.That((int)target.ObjectInfo.Type, Is.Zero, "Raw SCN type0 is AutoTrigger, not investigation16.");
            Assert.That(target.ObjectInfo.LinkedObjectId, Is.EqualTo(65535));
            Assert.That(target.ShouldGoToCutsceneWhenInteractionStarted(), Is.False);
            var trigger = target.ObjectInfo.TileMapTriggerRect;
            CollectionAssert.AreEqual(new[] { 6, 2, 10, 10 }, new[] { trigger.Left, trigger.Top, trigger.Right, trigger.Bottom });
            var map = scene.GetTilemap();
            Vector2Int outside = new(5, 2), inside = new(6, 2);
            Assert.That(map.TryGetTile(outside, 0, out var outsideTile) && outsideTile.IsWalkable(), Is.True);
            Assert.That(map.TryGetTile(inside, 0, out var insideTile) && insideTile.IsWalkable(), Is.True);
            Assert.That(outsideTile.DistanceToNearestObstacle, Is.EqualTo(2));
            Assert.That(insideTile.DistanceToNearestObstacle, Is.EqualTo(2));
            Assert.That(trigger.IsPointInsideRect(outside.x, outside.y), Is.False);
            Assert.That(trigger.IsPointInsideRect(inside.x, inside.y), Is.True);
            Assert.That(scene.GetAllSceneObjects().Values.Any(item => item != target && item.IsActivated && item.ObjectInfo.LayerIndex == 0 &&
                !item.ObjectInfo.TileMapTriggerRect.IsEmpty && item.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(outside.x, outside.y)), Is.False);
            var file = (SceFile)Field(scripts, "_currentSceFile");
            Fly681AssertOriginal(file);
            uint[] scriptKeys = file.ScriptBlocks.Keys.OrderBy(key => key).ToArray();
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            int health = Get<PlayerProgressManager>().GetCurrentAttributes(0)[0];
            Func<bool> suspend = scripts.SuspendUpdates;
            int baselineLocks = EncampNativeLockers().Count;
            TilemapTriggerController controller = target.GetGameEntity().GetComponent<TilemapTriggerController>();
            Assert.That(controller, Is.Not.Null);
            using var observer = new Fly681Observer(controller);
            // Controlled adjacent legal tile contact, not natural walking or
            // hardware HID. Normal PGP.Update alone emits the non-script tile
            // notification, then the actual AutoTrigger requests interaction.
            // Never publish either notification/request or call an interaction
            // helper directly. Do not change original type, rect or script.
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, outside.x, outside.y));
            yield return Wait(() => Get<PlayerActorManager>().LastKnownTilePosition == outside &&
                Get<PlayerActorManager>().LastKnownLayerIndex == 0 && scripts.GetNumberOfRunningScripts() == 0,
                "real PGP update observes the legal outside tile");
            Assert.That(observer.Starts + observer.ObjectRequests + observer.InsideContacts + observer.EnteredEdges, Is.Zero);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled() && Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            // Auto681 is below PortalScriptIdMax1000: respect its actual1s
            // activation grace; an early ignored inside edge is not replayed.
            yield return new WaitForSecondsRealtime(1.1f);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, inside.x, inside.y));
            var dialogue = Get<DialogueManager>();
            bool selected = false;
            float deadline = Time.realtimeSinceStartup + 100;
            while (host.Current == null)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                if (((Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas")).enabled)
                {
                    yield return null;
                    yield return null; // First enabled Canvas needs ordinary real frames before raycast/click.
                    Button choice = ((List<GameObject>)Field(dialogue, "_selectionButtons"))
                        .Select(item => item.GetComponentInChildren<Button>()).First();
                    Assert.That(choice.GetComponentInChildren<TMPro.TextMeshProUGUI>().text, Does.Contain("打苍蝇"));
                    yield return Activate(choice, "mouse");
                    selected = true;
                }
                else if (((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha > .9f)
                    yield return Fly681AdvanceDialogue(keys);
                else
                    yield return null;
            }
            Assert.That(selected, Is.True);
            MiniGameScreen screen = host.Current;
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            yield return FlyNativeReady(screen);
            capture.AssertOwned(screen, "q07", "n10");
            Assert.That(capture.Calls, Is.EqualTo(1));
            Assert.That(observer.Starts, Is.EqualTo(1));
            Assert.That(observer.EnteredEdges, Is.EqualTo(1), "Count the real controller's admitted entry edge, not all tile notifications.");
            Assert.That(observer.InsideNotificationFlags.Any(movedByScript => !movedByScript), Is.True,
                "The actual PGP contact must include an eligible non-script notification; ignored reconciliation updates remain logged.");
            Assert.That(observer.ObjectRequests, Is.EqualTo(1));
            var waiter = (IScriptRunnerWaiter)Field(host, "_waiter");
            Assert.That(observer.Runner.IsWaitingFor(waiter), Is.True);
            Assert.That(EncampNativeLockers().Count, Is.EqualTo(baselineLocks + 1),
                "Unlinked AutoTrigger adds no PGP cutscene locker; original681 is Mode1 at105, so only Host owns a lock.");
            Assert.That(scripts.SuspendUpdates, Is.SameAs(suspend));
            RawImage liveFly = FlyNativeLiveFly(screen);
            Assert.That(liveFly.gameObject.activeSelf, Is.True);
            Rect liveUv = liveFly.uvRect;
            FlyFullAssertFrame(liveFly, 101);
            Vector2 contactAim = liveFly.rectTransform.anchoredPosition + new Vector2(10, -7);
            MiniGamePointer boardPointer = screen.Board.GetComponent<MiniGamePointer>();
            boardPointer.OnPointerMove(new PointerEventData(EventSystem.current)
            {
                position = FlyNativeScreenPoint(screen, contactAim),
            });
            Assert.That(Vector2.Distance(FlyNativeView(screen).State.Aim, contactAim), Is.LessThan(.01f),
                "A legitimate choice hover may already move aim; establish the real live-fly containment input explicitly.");
            screen.Advance(0, new MiniGameInput { Primary = true });
            FlyFullAssertDead(screen, liveFly);
            Assert.That(liveFly.uvRect, Is.Not.EqualTo(liveUv), "Actual production Primary selects the real dead atlas; never force Dead/Gone/Finish.");
            yield return FlyNativeDrop(screen);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(FlyNativeReward()));
            Assert.That(Get<PlayerProgressManager>().GetCurrentAttributes(0)[0], Is.EqualTo(FlyNativeHealthAfter(health)));
            Assert.That(observer.Finished, Is.Zero);
            yield return FlyFullResultReady(screen);
            Assert.That(observer.Finished, Is.Zero, "Original105 waits through the real Note expansion.");
            screen.Primary();
            screen.Cancel(); // A second input in the restart frame must not settle the new round.
            Assert.That(host.Current, Is.SameAs(screen));
            Assert.That(observer.Runner.IsWaitingFor(waiter), Is.True);
            Assert.That(observer.Finished, Is.Zero);
            Assert.That(capture.Calls, Is.EqualTo(1));
            Assert.That(FlyFullView(screen).State.ResultVisible, Is.False);
            Assert.That(FlyNativeView(screen).State.IsFinished, Is.False);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(FlyNativeReward()));
            Assert.That(Get<PlayerProgressManager>().GetCurrentAttributes(0)[0], Is.EqualTo(FlyNativeHealthAfter(health)));
            yield return null;
            screen.Advance(0, new MiniGameInput { Cancel = true });
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(Get<PlayerProgressManager>().GetCurrentAttributes(0)[0], Is.EqualTo(FlyNativeHealthAfter(FlyNativeHealthAfter(health))));
            deadline = Time.realtimeSinceStartup + 60;
            while (observer.Finished == 0 || scripts.GetNumberOfRunningScripts() != 0)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                if (((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha > .9f)
                    yield return Fly681AdvanceDialogue(keys);
                else
                    yield return null;
            }
            Assert.That(observer.Starts, Is.EqualTo(1));
            Assert.That(observer.Finished, Is.EqualTo(1));
            Assert.That(observer.Canceled, Is.Zero);
            Assert.That(observer.ObjectRequests, Is.EqualTo(1));
            Assert.That(observer.EnteredEdges, Is.EqualTo(1));
            Assert.That(observer.InsideNotificationFlags.Any(movedByScript => !movedByScript), Is.True);
            Debug.Log("Fly original tile notification qualification " + Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                rawFlags = observer.InsideNotificationFlags.ToArray(),
                rawCount = observer.InsideContacts,
                eligibleCount = observer.InsideNotificationFlags.Count(movedByScript => !movedByScript),
                ignoredScriptCount = observer.InsideNotificationFlags.Count(movedByScript => movedByScript),
                observer.EnteredEdges,
                observer.ObjectRequests,
                observer.Starts,
                observer.Finished,
                observer.Canceled,
            }));
            Assert.That(waiter.ShouldWait(), Is.False);
            Assert.That(EncampNativeLockers().Count, Is.EqualTo(baselineLocks));
            Assert.That(scripts.SuspendUpdates, Is.SameAs(suspend));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.True);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(FlyNativeReward()));
            Fly681AssertOriginal(file);
            CollectionAssert.AreEqual(scriptKeys, file.ScriptBlocks.Keys.OrderBy(key => key));
            Assert.That(capture.Textures.Single() == null, Is.True, "Normal original681 return releases its real scene snapshot.");
            Debug.Log("Fly original controlled Q07/n10 id2 AutoTrigger -> real non-script tile contact -> unchanged681 -> realchoice ->105 -> normaltail; requests=1/starts=1/finished=1.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FlySwatterNormalOverlay800x600UsesActualAtlasAndPressFeedback() => FlyNativeOverlay(new Vector2Int(800, 600));

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FlySwatterNormalOverlay1280x720UsesActualAtlasAndPressFeedback() => FlyNativeOverlay(new Vector2Int(1280, 720));

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FlySwatterNormalOverlay1560x720UsesActualAtlasAndPressFeedback() => FlyNativeOverlay(new Vector2Int(1560, 720));

        private static void FlyNativeAssertAtlas(MiniGameScreen screen, Sprite sprite, bool pressed)
        {
            string path = pressed ? @"SubGame\KillFlyer\Kill_pa.tga" : @"SubGame\KillFlyer\Kill.tga";
            string normalized = UiAtlasEntry.Normalize(path);
            Assert.That(sprite.name.Equals(normalized, StringComparison.OrdinalIgnoreCase), Is.True);
            Assert.That(screen.Art.ContainsAtlasEntry(path), Is.True);
            var entries = (Dictionary<string, UiAtlasEntry>)Field(screen.Art, "_entries");
            Assert.That(entries.TryGetValue(normalized, out UiAtlasEntry entry), Is.True);
            Assert.That(entry.Library, Is.EqualTo("1.tga").IgnoreCase);
            Assert.That(entry.LibraryWidth, Is.EqualTo(1024));
            Assert.That(entry.LibraryHeight, Is.EqualTo(1024));
            var expectedPackedRect = new Rect(828, pressed ? 67 : 128, 64, 57);
            Assert.That(new Rect(entry.X, entry.LibraryHeight - entry.Y - entry.Height, entry.Width, entry.Height),
                Is.EqualTo(expectedPackedRect));
            var textures = (IDictionary)Field(screen.Art, "_textures");
            Assert.That(textures.Contains(@"ui\UILib\1.tga"), Is.True);
            var atlas = (ITexture2D)textures[@"ui\UILib\1.tga"];
            Assert.That(atlas.Width, Is.EqualTo(1024));
            Assert.That(atlas.Height, Is.EqualTo(1024));
            if (ReferenceEquals(atlas.NativeObject, sprite.texture))
            {
                Assert.That(sprite.rect, Is.EqualTo(expectedPackedRect));
                Assert.That(sprite.texture.width, Is.EqualTo(1024));
                Assert.That(sprite.texture.height, Is.EqualTo(1024));
            }
            else
            {
                var isolated = (HashSet<Texture2D>)Field(screen.Art, "_isolatedTextures");
                Assert.That(isolated.Contains(sprite.texture), Is.True,
                    "A non-atlas swatter sprite texture must come from NativeMenuArt opaque-neighbor isolation.");
                Assert.That(sprite.rect, Is.EqualTo(new Rect(0, 0, 64, 57)));
                Assert.That(sprite.texture.width, Is.EqualTo(64));
                Assert.That(sprite.texture.height, Is.EqualTo(57));
                Assert.That(sprite.texture.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
                Color32[] isolatedPixels = sprite.texture.GetPixels32();
                Color[] sourcePixels = ((Texture2D)atlas.NativeObject).GetPixels(
                    (int)expectedPackedRect.x, (int)expectedPackedRect.y, 64, 57);
                Assert.That(isolatedPixels.Length, Is.EqualTo(sourcePixels.Length));
                int mismatches = 0;
                for (int i = 0; i < isolatedPixels.Length; i++)
                {
                    if (!isolatedPixels[i].Equals((Color32)sourcePixels[i]))
                        mismatches++;
                }
                Assert.That(mismatches, Is.Zero, "The isolated swatter texture must match every pixel of the source atlas crop.");
            }
            Color[] pixels = sprite.texture.GetPixels((int)sprite.rect.x, (int)sprite.rect.y, 64, 57);
            Assert.That(pixels.Count(color => color.a > 0), Is.EqualTo(pressed ? 1351 : 1210));
            Assert.That(pixels.Count(color => color.a > 0 && color.a < 1), Is.EqualTo(pressed ? 911 : 737));
        }

        private static IEnumerator FlyNativeOverlay(Vector2Int size)
        {
            Assert.That(Application.isBatchMode, Is.False, "Real Overlay ScreenCapture requires the visible QA Game view, not an offscreen substitute.");
            yield return BootAndEnter();
            using var logs = new WorldFireLogs();
            using var paused = new Native17PausedWorld(); // Controlled world only; UI still receives real render frames.
            using var scope = new EncampNativeScope();
            Action restore = SetRenderSize(size);
            MiniGameScreen screen = null;
            try
            {
                screen = FlyNativeOpen();
                yield return FlyNativeReady(screen);
                Image image = FlyNativeImage(screen);
                Assert.That(image.rectTransform.sizeDelta, Is.EqualTo(new Vector2(64.5f, 57.5f)));
                Assert.That(Vector2.Distance(image.rectTransform.anchoredPosition - FlyNativeView(screen).State.Aim,
                    new Vector2(.25f, .75f)), Is.LessThan(.001f), "Ready may already receive real hover; the invariant is art offset from aim, not aim zero.");
                Assert.That(image.raycastTarget, Is.False);
                FlyNativeAssertAtlas(screen, image.sprite, false);
                // Real Pointer events exercise the production hover conversion.
                MiniGamePointer pointer = screen.Board.GetComponent<MiniGamePointer>();
                var data = new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                    position = FlyNativeScreenPoint(screen, new Vector2(150, 80)),
                };
                pointer.OnPointerEnter(data);
                pointer.OnPointerMove(data);
                Assert.That(Vector2.Distance(FlyNativeView(screen).State.Aim, new Vector2(150, 80)), Is.LessThan(.01f));
                Assert.That(Vector2.Distance(image.rectTransform.anchoredPosition, new Vector2(150.25f, 80.75f)), Is.LessThan(.01f));
                yield return new WaitForEndOfFrame();
                Color32[] idle = FlyNativeOverlayCapture(screen, size, "normal");
                pointer.OnPointerDown(data);
                pointer.OnPointerUp(data);
                FlyNativeAssertAtlas(screen, image.sprite, true);
                yield return new WaitForEndOfFrame();
                Color32[] pressed = FlyNativeOverlayCapture(screen, size, "pressed");
                Assert.That(FlyNativeOverlayChanged(image, size, idle, pressed), Is.GreaterThan(40),
                    "Actual Overlay pixels INSIDE the swatter change; world is paused.");
                Color32[] hidden;
                image.enabled = false; // Graphics-only negative, no state/position/clock or private render mutation.
                try
                {
                    yield return new WaitForEndOfFrame();
                    hidden = FlyNativeOverlayCapture(screen, size, "hidden-negative", visible: false);
                }
                finally
                {
                    image.enabled = true;
                }
                Assert.That(FlyNativeOverlayChanged(image, size, pressed, hidden), Is.GreaterThan(40),
                    "Removing only the swatter changes actual Overlay pixels inside its quad; a blank graphic cannot pass.");
                yield return Pal3MiniGameSoundsFrame(screen, .125f);
                Assert.That(image.sprite, Is.SameAs(screen.Art.Get(@"SubGame\KillFlyer\Kill.tga")));
                yield return new WaitForEndOfFrame();
                Color32[] restored = FlyNativeOverlayCapture(screen, size, "normal-restored");
                Assert.That(FlyNativeOverlayChanged(image, size, idle, restored), Is.Zero,
                    "Only the original paddle ROI is restored; native cost/UI time may change elsewhere in the image.");
                pointer.OnPointerExit(data);
                Assert.That(image.enabled, Is.False);
                AssertQaAudioMuted();
            }
            finally
            {
                screen?.Dispose();
                restore();
            }
        }

        private static int FlyNativeOverlayChanged(Image image, Vector2Int size, Color32[] first, Color32[] second)
        {
            var corners = new Vector3[4];
            image.rectTransform.GetWorldCorners(corners);
            Vector2 low = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
            Vector2 high = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
            int changed = 0;
            for (int y = Math.Max(0, Mathf.CeilToInt(low.y)); y < Math.Min(size.y, Mathf.FloorToInt(high.y)); y++)
                for (int x = Math.Max(0, Mathf.CeilToInt(low.x)); x < Math.Min(size.x, Mathf.FloorToInt(high.x)); x++)
                {
                    int pixel = y * size.x + x;
                    if (first[pixel].Equals(second[pixel]) == false)
                        changed++;
                }
            return changed;
        }

        private static Color32[] FlyNativeOverlayCapture(MiniGameScreen screen, Vector2Int size, string state, bool visible = true)
        {
            Assert.That(screen.Canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size));
            Texture2D texture = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                Assert.That(texture, Is.Not.Null);
                Assert.That(new Vector2Int(texture.width, texture.height), Is.EqualTo(size));
                Color32[] pixels = texture.GetPixels32();
                Assert.That(pixels.Distinct().Count(), Is.GreaterThan(32));
                Image swatter = FlyNativeImage(screen);
                if (PlayModeTestArtifacts.TryGetOptionalDirectory(out string folder, "FlySwatterNative"))
                {
                    string stem = size.x + "x" + size.y + "-" + state;
                    File.WriteAllBytes(Path.Combine(folder, stem + ".png"), texture.EncodeToPNG());
                    File.WriteAllText(Path.Combine(folder, stem + ".json"), Newtonsoft.Json.JsonConvert.SerializeObject(new
                    {
                        scope = "Normal Overlay after actual EOF; component pointer edges, not hardware HID",
                        width = size.x,
                        height = size.y,
                        state,
                        expectedVisible = visible,
                        swatter.enabled,
                        swatter.depth,
                        swatter.canvasRenderer.cull,
                        position = new[] { swatter.rectTransform.anchoredPosition.x, swatter.rectTransform.anchoredPosition.y },
                        rect = new[] { swatter.rectTransform.sizeDelta.x, swatter.rectTransform.sizeDelta.y },
                        sprite = swatter.sprite.name,
                        atlasRect = new[] { swatter.sprite.rect.x, swatter.sprite.rect.y, swatter.sprite.rect.width, swatter.sprite.rect.height },
                        aim = new[] { FlyNativeView(screen).State.Aim.x, FlyNativeView(screen).State.Aim.y },
                    }, Newtonsoft.Json.Formatting.Indented));
                }

                Assert.That(swatter.enabled, Is.EqualTo(visible));
                if (visible)
                    Assert.That(!swatter.canvasRenderer.cull && swatter.depth >= 0, Is.True);
                return pixels;
            }
            finally
            {
                if (texture != null)
                    Object.Destroy(texture);
            }
        }
    }
}
#endif
