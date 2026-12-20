// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.FileSystem;
    using Data;
    using Engine.Core.Abstraction;
    using GameSystems.WorldMap;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.UI;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapDialogTimingAndRepeatedRegionFlagsRespectVariant()
        {
            yield return BootAndEnter();
            using var fixture = new WorldMapNativeFixture();
            fixture.Open(2);
            WorldMapView view = fixture.View;
            var regions = (HashSet<int>)Field(fixture.Map, "_newRegions");
            view.Tick(2);
            Assert.That(regions, Is.Empty);
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(fixture.Current, 2));
#if PAL3
            Assert.That(regions, Does.Contain(fixture.Current));
            Button region = ((Dictionary<int, Button>)Field(view, "_buttons"))[fixture.Current];
            view.Tick(.2f);
            float before = region.targetGraphic.canvasRenderer.GetAlpha();
            Assert.That(before, Is.EqualTo(120f / 255).Within(.01f));
            Call(fixture.Map, "SelectRegion", fixture.Current);
            Assert.That(WorldMapNativeButton(view, "确定").IsInteractable(), Is.True);
            view.Tick(2);
            Assert.That(region.targetGraphic.canvasRenderer.GetAlpha(), Is.EqualTo(before).Within(.01f));
            Assert.That(regions, Does.Contain(fixture.Current));
            Assert.That(view.CancelDialog(), Is.True);
            view.Tick(.3f);
            Assert.That(regions, Does.Contain(fixture.Current));
            view.Tick(1);
            Assert.That(regions, Is.Empty);
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(fixture.Current, 1));
            Assert.That(regions, Does.Contain(fixture.Current));
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(fixture.Current, 0));
            Assert.That(regions, Is.Empty);
#elif PAL3A
            Assert.That(regions, Is.Empty);
            int other = fixture.OtherRegion();
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(other, 1));
            view.Tick(.2f);
            Button region = ((Dictionary<int, Button>)Field(view, "_buttons"))[other];
            Assert.That(region.targetGraphic.canvasRenderer.GetAlpha(), Is.EqualTo(120f / 255).Within(.01f));
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(other, 0));
            Assert.That(regions, Is.Empty);

            Pal3.Instance.Execute(new ToggleWorldMapRequest());
            Assert.That(fixture.Map.TryOpenForPlayer(), Is.True);
            view = fixture.View;
            Assert.That(regions, Is.EquivalentTo(new[] { fixture.Current }));
            foreach (int state in new[] { 2, 1 })
            {
                Pal3.Instance.Execute(new WorldMapEnableRegionCommand(fixture.Current, state));
                Call(fixture.Map, "SelectRegion", fixture.Current);
                Button answer = WorldMapNativeButton(view, "确定");
                Assert.That(answer.IsInteractable(), Is.False);
                answer.onClick.Invoke();
                Assert.That(view.CancelDialog(), Is.True);
                Assert.That(view.HasDialog, Is.True);
                view.Tick(0);
                if (state == 2)
                    view.Tick(.6f);
                else
                    for (int frame = 0; frame < 60; frame++)
                        view.Tick(.01f);
                Pal3.Instance.Execute(new ToggleWorldMapRequest());
                Assert.That(fixture.Map.IsVisible(), Is.True);
                Assert.That(view.HasDialog, Is.True);
                Assert.That(answer.IsInteractable(), Is.False);
                ExecuteEvents.Execute(answer.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                Assert.That(view.HasDialog, Is.True);
                Assert.That(view.IsFlying, Is.False);
                view.Tick(.001f);
                Assert.That(answer.IsInteractable(), Is.True);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(answer.gameObject));
                Assert.That(((Image)answer.targetGraphic).overrideSprite, Is.SameAs(answer.spriteState.selectedSprite));
                if (state == 2)
                    WorldMapNativeButton(view, "取消").onClick.Invoke();
                else
                    answer.onClick.Invoke();
                Assert.That(view.HasDialog || view.IsFlying, Is.False);
            }
            Pal3.Instance.Execute(new ToggleWorldMapRequest());
            Assert.That(fixture.Map.IsVisible(), Is.False);
#endif
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapNativeDialogUsesIndependentOriginalAtlasGeometryAtThreeActualRatios()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var files = new SceneStorageSlotScope();
            using var fixture = new WorldMapNativeFixture();
            using var world = new LegacyCheckpointWorldScope();
            fixture.Open(2);
            WorldMapView view = fixture.View;
            WorldMapNativeCheckLibrary();
            yield return WorldMapNativeReady();
            Call(fixture.Map, "SelectRegion", fixture.Current);
            Assert.That(view.HasDialog, Is.True);
            WorldMapNativeAssertDialog(view, dual: true);
            foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1560, 720) })
            {
                Action restoreSize = SetRenderSize(size);
                try
                {
                    yield return WorldMapNativeReady();
                    Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size));
                    RectTransform viewport = (RectTransform)Field(view, "_viewport");
                    WorldMapNativeAssertInsideSafeArea(viewport);
                    WorldMapNativeAssertDialog(view, dual: true);
                    foreach (Button button in WorldMapNativeDialog(view).GetComponentsInChildren<Button>())
                        WorldMapNativeAssertInsideSafeArea((RectTransform)button.transform);
                    string label = "dual-" + size.x + "x" + size.y;
                    Color32[] shown = WorldMapNativeCapture(view, label);
                    GameObject dialog = WorldMapNativeDialog(view);
                    Color32[] hidden;
                    try
                    {
                        dialog.SetActive(false); // rendering-only negative; keep the real modal owner and camera unchanged
                        hidden = WorldMapNativeCapture(view, label + "-hidden-control");
                    }
                    finally
                    {
                        dialog.SetActive(true);
                    }
                    Assert.That(shown.Where((pixel, index) => !pixel.Equals(hidden[index])).Count(), Is.GreaterThan(100));
                }
                finally
                {
                    restoreSize();
                }
            }
            yield return WorldMapNativeReady();
            yield return WorldMapNativeClick(fixture, WorldMapNativeButton(view, "取消"), touch: true);
            Assert.That(view.HasDialog, Is.False);
            Assert.That(view.IsFlying, Is.False);
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(fixture.Current, 1));
            Call(fixture.Map, "SelectRegion", fixture.Current);
            yield return WorldMapNativeReady();
            WorldMapNativeAssertDialog(view, dual: false);
            WorldMapNativeCapture(view, "single-native-qualified-art");
            yield return WorldMapNativeClick(fixture, WorldMapNativeButton(view, "确定"), touch: true);
            Assert.That(fixture.Map.IsVisible(), Is.True);
            Assert.That(view.HasDialog || view.IsFlying, Is.False);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator WorldMapNativeDialogActualMouseAndTouchUseStateSpritesAndQueueOneTravelRunner()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var files = new SceneStorageSlotScope();
            using var fixture = new WorldMapNativeFixture();
            using var world = new LegacyCheckpointWorldScope();
            fixture.Open(2);
            int destination = fixture.OtherRegion();
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(destination, 2));
            yield return WorldMapNativeSelectByMouse(fixture, destination, traceReady: true);
            WorldMapView view = fixture.View;
            Button yes = WorldMapNativeButton(view, "确定"), no = WorldMapNativeButton(view, "取消");
            int yesClicks = 0, noClicks = 0;
            yes.onClick.AddListener(() => yesClicks++);
            no.onClick.AddListener(() => noClicks++);
            WorldMapNativeAssertDialog(view, dual: true);
            RectTransform viewport = (RectTransform)Field(view, "_viewport");
#if PAL3
            Vector2 cancelEdge = new(427, 290); // outside No visual442..532, inside independent hit425..549
#elif PAL3A
            Vector2 cancelEdge = new(379, 310.5f); // No hit starts378, visual starts390
            Assert.That(WorldMapNativeHit(WorldMapNativePoint(viewport, new Vector2(377.5f, 310.5f))), Is.SameAs(yes));
            Assert.That(WorldMapNativeHit(WorldMapNativePoint(viewport, new Vector2(378.5f, 310.5f))), Is.SameAs(no));
#endif
            Vector2 touchPoint = WorldMapNativePoint(viewport, cancelEdge);
            Assert.That(WorldMapNativeHit(touchPoint), Is.SameAs(no));
            InputSystem.QueueStateEvent(fixture.Touch, new TouchState { touchId = 37, phase = UnityEngine.InputSystem.TouchPhase.Began, position = touchPoint });
            yield return null;
            Assert.That(((Image)no.targetGraphic).overrideSprite, Is.SameAs(no.spriteState.pressedSprite));
            WorldMapNativeCapture(view, "touch-cancel-pressed");
            InputSystem.QueueStateEvent(fixture.Touch, new TouchState { touchId = 37, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = touchPoint });
            yield return WorldMapNativeReady();
            Assert.That(noClicks, Is.EqualTo(1));
            Assert.That(yesClicks, Is.Zero);
            Assert.That(fixture.Map.IsVisible(), Is.True);
            Assert.That(view.HasDialog || view.IsFlying, Is.False);
            Assert.That(WorldMapNativeTravelRunners(destination), Is.Empty);

            yield return WorldMapNativeSelectByMouse(fixture, destination, traceReady: true);
            yes = WorldMapNativeButton(view, "确定");
            int confirmed = 0;
            yes.onClick.AddListener(() => confirmed++);
            Vector2 point = WorldMapNativeFindPoint(yes);
            // Selected and highlighted deliberately share frame1. Clear controlled setup selection
            // and move outside both buttons before proving the real pointer0 ->1 transition.
            EventSystem.current.SetSelectedGameObject(null);
            InputSystem.QueueStateEvent(fixture.Mouse, new MouseState
            {
                position = WorldMapNativePoint(viewport, new Vector2(600, 520)),
            });
            yield return WorldMapNativeReady();
            Image yesImage = (Image)yes.targetGraphic;
            // Image.overrideSprite's public getter returns the active/base sprite when no override
            // is set; null is not the public normal-state oracle in this installed uGUI version.
            Assert.That(yesImage.overrideSprite, Is.SameAs(yesImage.sprite), "Unselected pointer-away must render original normal frame0.");
            InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point + Vector2.right * 2 });
            yield return null;
            InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point });
            yield return WorldMapNativeReady();
            Assert.That(((Image)yes.targetGraphic).overrideSprite, Is.SameAs(yes.spriteState.highlightedSprite));
            InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point, buttons = 1 });
            yield return null;
            Assert.That(((Image)yes.targetGraphic).overrideSprite, Is.SameAs(yes.spriteState.pressedSprite));
            WorldMapNativeCapture(view, "mouse-confirm-pressed");
            Assert.That(confirmed, Is.Zero, "Press alone must not confirm.");
            InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point });
            yield return null;
            Assert.That(confirmed, Is.EqualTo(1));
            yield return Wait(() => !fixture.Map.IsVisible(), "actual UI flight completes; the normal arrival queues its world-map script");
            PalScriptRunner[] arrivals = WorldMapNativeTravelRunners(destination);
            Assert.That(arrivals.Length, Is.EqualTo(1));
            Assert.That(arrivals[0].ScriptId, Is.EqualTo((uint)(100 + destination)));
            Assert.That(arrivals[0].ScriptType, Is.EqualTo(PalScriptType.WorldMap));
            yield return WorldMapNativeReady();
            Assert.That(WorldMapNativeTravelRunners(destination), Is.EqualTo(arrivals), "No second arrival from a retired view/held submit.");
            Assert.That(confirmed, Is.EqualTo(1));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapDialogTouchDragAndMouseToGamepadKeepOneAnswer()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var files = new SceneStorageSlotScope();
            using var fixture = new WorldMapNativeFixture();
            using var world = new LegacyCheckpointWorldScope();
            fixture.Open(2);
            WorldMapView view = fixture.View;
            WorldMapNativeCheckLibrary();
            yield return WorldMapNativeReady();
            Call(fixture.Map, "SelectRegion", fixture.Current);
            Assert.That(view.HasDialog, Is.True);

            Button yes = WorldMapNativeButton(view, "确定"), no = WorldMapNativeButton(view, "取消");
            int yesClicks = 0, noClicks = 0;
            yes.onClick.AddListener(() => yesClicks++);
            no.onClick.AddListener(() => noClicks++);
            yield return WorldMapNativeReady();
            Vector2 point = WorldMapNativeFindPoint(no);
            Vector2 blank = WorldMapNativePoint((RectTransform)Field(view, "_viewport"), new Vector2(600, 520));
            Image yesImage = (Image)yes.targetGraphic;
            Image noImage = (Image)no.targetGraphic;
            Assert.That(yesImage.overrideSprite, Is.SameAs(yes.spriteState.selectedSprite));
            InputSystem.QueueStateEvent(fixture.Touch, new TouchState { touchId = 42, phase = UnityEngine.InputSystem.TouchPhase.Began, position = blank });
            yield return WorldMapNativeReady();
            InputSystem.QueueStateEvent(fixture.Touch, new TouchState { touchId = 42, phase = UnityEngine.InputSystem.TouchPhase.Moved, position = point });
            yield return WorldMapNativeReady();
            Assert.That(noImage.overrideSprite, Is.SameAs(noImage.sprite), "A drag from outside must not hover Cancel.");
            InputSystem.QueueStateEvent(fixture.Touch, new TouchState { touchId = 42, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
            yield return WorldMapNativeReady();
            Assert.That(yesClicks + noClicks, Is.Zero);
            InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point });
            yield return WorldMapNativeReady();
            Assert.That(noImage.overrideSprite, Is.SameAs(no.spriteState.highlightedSprite));
            Assert.That(yesImage.overrideSprite, Is.SameAs(yesImage.sprite));

            // Cross the parked mouse with a second touch. The mouse preview
            // must retire even though there is no matching mouse exit.
            yield return DragMenuRow(fixture.Touch, blank, point);
            Assert.That(yesImage.overrideSprite, Is.SameAs(yes.spriteState.selectedSprite));
            Assert.That(noImage.overrideSprite, Is.SameAs(noImage.sprite));
            InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point + Vector2.right });
            yield return WorldMapNativeReady();
            Assert.That(noImage.overrideSprite, Is.SameAs(no.spriteState.highlightedSprite));
            Assert.That(yesImage.overrideSprite, Is.SameAs(yesImage.sprite));
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState().WithButton(GamepadButton.South));
            yield return null;
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
            yield return null;
            Assert.That(noClicks, Is.EqualTo(1));
            Assert.That(yesClicks, Is.Zero);
            Assert.That(view.HasDialog || view.IsFlying, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapNativeSingleModalContainsRealKeyboardAndPadNavigationBeforeSubmitAndCancel()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var files = new SceneStorageSlotScope();
            using var fixture = new WorldMapNativeFixture();
            using var world = new LegacyCheckpointWorldScope();
            fixture.Open(1); // only the real current-city region; baseline Automatic can search the background exit above it
            yield return WorldMapNativeSelectByMouse(fixture, fixture.Current);
            WorldMapView view = fixture.View;
            GameObject dialog = WorldMapNativeDialog(view);
            Assert.That(dialog.GetComponentsInChildren<Button>().Length, Is.EqualTo(1));
            Assert.That(EventSystem.current.currentSelectedGameObject.transform.IsChildOf(dialog.transform), Is.True);
            // Do not precede this real navigation with a native-art or exit.interactable assertion:
            // this whole must reach the same user input when compiled with the old View baseline.
            for (int pulse = 0; pulse < 2; pulse++)
            {
                InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState(Key.UpArrow));
                yield return WorldMapNativeReady();
                Assert.That(EventSystem.current.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>()
                    .move.action.ReadValue<Vector2>().y, Is.GreaterThan(0), "Observe the actual UI action, not merely a queued synthetic event.");
                InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState());
                yield return WorldMapNativeReady();
                Debug.Log("World-map single modal actual keyboard Up pulse" + pulse + ": " + EventSystem.current.currentSelectedGameObject?.name);
            }
            WorldMapNativeAssertFocusIn(dialog);
            for (int pulse = 0; pulse < 2; pulse++)
            {
                InputSystem.QueueStateEvent(fixture.Pad, new GamepadState().WithButton(GamepadButton.DpadUp));
                yield return WorldMapNativeReady();
                Assert.That(EventSystem.current.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>()
                    .move.action.ReadValue<Vector2>().y, Is.GreaterThan(0));
                InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
                yield return WorldMapNativeReady();
                Debug.Log("World-map single modal actual Pad Up pulse" + pulse + ": " + EventSystem.current.currentSelectedGameObject?.name);
            }
            WorldMapNativeAssertFocusIn(dialog);
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState().WithButton(GamepadButton.South));
            yield return null;
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
            yield return WorldMapNativeReady();
            Assert.That(fixture.Map.IsVisible(), Is.True);
            Assert.That(view.HasDialog || view.IsFlying, Is.False);
            Assert.That(WorldMapNativeTravelRunners(fixture.Current), Is.Empty);
            yield return WorldMapNativeSelectByMouse(fixture, fixture.Current);
            dialog = WorldMapNativeDialog(view);
            // A live region update cannot re-enable the background beneath either modal form.
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(fixture.Current, 2));
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState().WithButton(GamepadButton.East));
            yield return null;
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
            yield return WorldMapNativeReady();
            Assert.That(fixture.Map.IsVisible(), Is.True);
            Assert.That(view.HasDialog, Is.False);
            Assert.That(view.IsFlying, Is.False);
            yield return WorldMapNativeSelectByMouse(fixture, fixture.Current);
            dialog = WorldMapNativeDialog(view);
            Assert.That(dialog.GetComponentsInChildren<Button>().Length, Is.EqualTo(2));
            // Warm up this device on a self-edge before the meaningful rightward move.
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState().WithButton(GamepadButton.DpadUp));
            yield return null;
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
            yield return WorldMapNativeReady();
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState().WithButton(GamepadButton.DpadRight));
            yield return null;
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
            yield return null;
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(WorldMapNativeButton(view, "取消").gameObject));
            InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState(Key.Enter));
            yield return null;
            InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState());
            yield return WorldMapNativeReady();
            Assert.That(fixture.Map.IsVisible(), Is.True);
            Assert.That(view.HasDialog || view.IsFlying, Is.False);
            Assert.That(fixture.Map.GetRegionEnablementInfo()[fixture.Current], Is.EqualTo(2));
            Assert.That(WorldMapNativeTravelRunners(fixture.Current), Is.Empty);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator WorldMapNativeModalRejectsCapturedExitReleaseAndRetiredFlightCannotArrive()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var files = new SceneStorageSlotScope();
            using var fixture = new WorldMapNativeFixture();
            using var world = new LegacyCheckpointWorldScope();
            fixture.Open(2);
            WorldMapView view = fixture.View;
            yield return WorldMapNativeReady();
            Button exit = (Button)Field(view, "_exit");
            int exits = 0;
            exit.onClick.AddListener(() => exits++);
            Vector2 point = WorldMapNativeFindPoint(exit);
            InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point + Vector2.right * 2 });
            yield return null;
            InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point, buttons = 1 });
            yield return null;
            Assert.That(fixture.Mouse.leftButton.isPressed, Is.True);
            Assert.That((bool)Call(exit, "IsPressed"), Is.True, "The actual Selectable processed pointer-down before the modal opens.");
            Assert.That(exits, Is.Zero);
            // Controlled programmatic opening while a real UI pointer is captured by the old exit.
            // No direct click handler or fake pointer-up is used for the release itself.
            Call(fixture.Map, "SelectRegion", fixture.Current);
            Assert.That(view.HasDialog, Is.True);
            InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point });
            yield return WorldMapNativeReady();
            Assert.That(fixture.Map.IsVisible(), Is.True);
            Assert.That(view.HasDialog, Is.True);
            Assert.That(exits, Is.Zero, "Modal still open: a captured background Button may not activate on release.");
            yield return WorldMapNativeClick(fixture, WorldMapNativeButton(view, "取消"), touch: true);
            Assert.That(view.HasDialog, Is.False);

            foreach (bool reset in new[] { false, true })
            {
                int destination = fixture.OtherRegion();
                Pal3.Instance.Execute(new WorldMapEnableRegionCommand(destination, 2));
                yield return WorldMapNativeSelectByMouse(fixture, destination);
                yield return WorldMapNativeClick(fixture, WorldMapNativeButton(fixture.View, "确定"), touch: false);
                WorldMapView retiring = fixture.View;
                Assert.That(retiring.IsFlying, Is.True);
                var flight = (WorldMapFlight)Field(retiring, "_flight");
                Vector2 target = WorldMapDefinition.Regions[destination].Point;
#if PAL3A
                target -= Vector2.one * 32;
#endif
                Vector2 remaining = target - flight.Position;
                float observe = Mathf.Max(1f, Mathf.Max(Mathf.Abs(remaining.x), Mathf.Abs(remaining.y)) / 120f + .5f);
                Assert.That(((Button)Field(retiring, "_exit")).IsInteractable(), Is.False);
                retiring.RestoreNavigationFocus();
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null);
                Call(fixture.Map, "ToggleWorldMap");
                Call(fixture.Map, "CloseForPlayer");
                Assert.That(fixture.Map.IsVisible() && retiring.IsFlying, Is.True);
                if (reset)
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                else
                    fixture.Map.CloseScriptView();
                Assert.That(fixture.Map.IsVisible(), Is.False);
                double deadline = Time.realtimeSinceStartupAsDouble + observe;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    Assert.That(WorldMapNativeTravelRunners(destination), Is.Empty);
                    yield return null;
                }
                Assert.That(WorldMapNativeTravelRunners(destination), Is.Empty);
                Assert.That(retiring.HasDialog || retiring.IsFlying, Is.False);
                if (!reset)
                {
                    Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
                    Assert.That(fixture.Map.TryOpenForPlayer(), Is.True);
                    yield return WorldMapNativeSelectByMouse(fixture, fixture.Current);
                    Assert.That(fixture.View, Is.Not.SameAs(retiring));
                    yield return WorldMapNativeClick(fixture, WorldMapNativeButton(fixture.View, "取消"), touch: true);
                }
            }
            AssertQaAudioMuted();
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapSubmitAfterPanningRevealsTheHiddenRegionFirst()
        {
            yield return BootAndEnter();
            using var fixture = new WorldMapNativeFixture();
            fixture.Open(2);
            yield return WorldMapNativeReady();
            var region = ((Dictionary<int, Button>)Field(fixture.View, "_buttons"))[fixture.Current];
            region.Select();
            Rect target = WorldMapDefinition.Regions[fixture.Current].Bounds;
            fixture.View.Pan(new Vector2(0, 1000));
            bool Visible() => new Rect((Vector2)Field(fixture.View, "_offset"), WorldMapDefinition.ViewSize).Overlaps(target);
            Assert.That(Visible(), Is.False);
            for (int i = 0; i < 2; i++)
            {
                InputSystem.QueueStateEvent(fixture.Pad, new GamepadState().WithButton(GamepadButton.South));
                yield return null;
                InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
                yield return null;
                Assert.That(fixture.View.HasDialog, Is.EqualTo(i == 1));
                Assert.That(Visible(), Is.True);
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DismissingTravelConfirmationCannotTransferItsDragToTheMap()
        {
            yield return BootAndEnter();
            using var fixture = new WorldMapNativeFixture();
            fixture.Open(2);
            var view = fixture.View;
            yield return WorldMapNativeReady();
            view.ShowDialog("测试");
            yield return WorldMapNativeReady();
            Vector2 blank = WorldMapNativePoint((RectTransform)Field(view, "_viewport"), new Vector2(600, 520));
            void Send(UnityEngine.InputSystem.TouchPhase phase, Vector2 position) =>
                InputSystem.QueueStateEvent(fixture.Touch, new TouchState { touchId = 23, phase = phase, position = position });
            Send(UnityEngine.InputSystem.TouchPhase.Began, blank);
            yield return null;
            Send(UnityEngine.InputSystem.TouchPhase.Moved, blank + Vector2.up * 24);
            yield return null;
            Assert.That(view.DismissDialog(), Is.True);
            yield return WorldMapNativeReady();
            Vector2 offset = (Vector2)Field(view, "_offset");
            Vector2 end = blank + Vector2.right * (offset.x > 300 ? 60 : -60);
            Send(UnityEngine.InputSystem.TouchPhase.Moved, end);
            yield return null;
            Send(UnityEngine.InputSystem.TouchPhase.Ended, end);
            yield return null;
            Assert.That((Vector2)Field(view, "_offset"), Is.EqualTo(offset));
            Assert.That(view.HasDialog, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DisablingWorldMapDuringAPanReleasesItsPointer()
        {
            yield return BootAndEnter();
            using var fixture = new WorldMapNativeFixture();
            fixture.Open(2);
            yield return WorldMapNativeReady();
            var surface = ((RectTransform)Field(fixture.View, "_viewport")).GetComponent<WorldMapPanSurface>();
            var data = new PointerEventData(EventSystem.current) { pointerId = 23 };
            surface.OnInitializePotentialDrag(data);
            surface.OnBeginDrag(data);
            Assert.That(surface.Highlights.Presses.IsPressed(surface), Is.True);
            surface.enabled = false;
            Assert.That(surface.Highlights.Presses.IsPressed(surface), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ReturningToARegionAfterAMapDragIsNotATap()
        {
            yield return BootAndEnter();
            using var fixture = new WorldMapNativeFixture();
            fixture.Open(2);
            fixture.View.FocusRegion(fixture.Current, reveal: true);
            yield return WorldMapNativeReady();
            var region = ((Dictionary<int, Button>)Field(fixture.View, "_buttons"))[fixture.Current];
            int clicks = 0;
            region.onClick.AddListener(() => clicks++);
            Vector2 start = WorldMapNativeFindPoint(region);
            Vector2 offset = (Vector2)Field(fixture.View, "_offset");
            Vector2 delta = Vector2.right * (offset.x > 300 ? 60 : -60);
            void Send(UnityEngine.InputSystem.TouchPhase phase, Vector2 position) =>
                InputSystem.QueueStateEvent(fixture.Touch, new TouchState { touchId = 23, phase = phase, position = position });
            Send(UnityEngine.InputSystem.TouchPhase.Began, start);
            yield return null;
            Send(UnityEngine.InputSystem.TouchPhase.Moved, start + delta);
            yield return null;
#if PAL3
            Assert.That((Vector2)Field(fixture.View, "_offset"), Is.Not.EqualTo(offset));
#endif
            Send(UnityEngine.InputSystem.TouchPhase.Moved, start);
            yield return null;
            Assert.That(WorldMapNativeHit(start), Is.SameAs(region));
            Send(UnityEngine.InputSystem.TouchPhase.Ended, start);
            yield return null;
            yield return null;
            Assert.That(clicks, Is.Zero);
            Assert.That(fixture.View.HasDialog, Is.False);
            yield return WorldMapNativeClick(fixture, region, touch: true);
            Assert.That(clicks, Is.EqualTo(1));
            Assert.That(fixture.View.HasDialog, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapGamepadConfirmsHoveredCloseInsteadOfThePreviousRegion()
        {
            yield return BootAndEnter();
            using var fixture = new WorldMapNativeFixture();
            fixture.Open(2);
            var buttons = (Dictionary<int, Button>)Field(fixture.View, "_buttons");
            Button region = buttons[fixture.Current];
            Button exit = (Button)Field(fixture.View, "_exit");
            yield return WorldMapNativeReady();
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState().WithButton(GamepadButton.DpadUp));
            yield return null;
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
            yield return null;
            region.Select();
            yield return WorldMapNativeReady();
            InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = MenuButtonCenter(exit) });
            yield return new WaitForSecondsRealtime(.2f);
            Assert.That(exit.targetGraphic.canvasRenderer.GetColor(), Is.EqualTo(exit.colors.highlightedColor));
            Assert.That(exit.colors.highlightedColor, Is.Not.EqualTo(exit.colors.normalColor));
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState().WithButton(GamepadButton.South));
            yield return null;
            InputSystem.QueueStateEvent(fixture.Pad, new GamepadState());
            yield return null;
            Assert.That(fixture.Map.IsVisible(), Is.False);
        }

        private static IEnumerator WorldMapNativeReady()
        {
            yield return null;
            yield return null;
#if PAL3A
            if (Field(Get<WorldMapManager>(), "_view") is WorldMapView { HasDialog: true } view)
            {
                Button answer = WorldMapNativeButton(view, "确定");
                yield return Wait(() => answer.IsInteractable(), "PAL3A world map dialog input delay");
            }
#endif
            Canvas.ForceUpdateCanvases();
        }

        private static GameObject WorldMapNativeDialog(WorldMapView view) => (GameObject)Field(view, "_dialog");

        private static Button WorldMapNativeButton(WorldMapView view, string label) => WorldMapNativeDialog(view)
            .GetComponentsInChildren<Button>().Single(button => button.name == label);

        private static void WorldMapNativeAssertFocusIn(GameObject dialog)
        {
            GameObject selected = EventSystem.current.currentSelectedGameObject;
            Assert.That(selected, Is.Not.Null);
            Assert.That(selected.transform.IsChildOf(dialog.transform), Is.True,
                "Real UI Navigate must stay inside the live modal, rather than selecting the background exit or region.");
        }

        private static IEnumerator WorldMapNativeSelectByMouse(WorldMapNativeFixture fixture, int region, bool traceReady = false)
        {
            fixture.View.FocusRegion(region, reveal: true); // controlled visibility setup; interaction below is actual mouse/UI input
            yield return WorldMapNativeReady();
            var buttons = (Dictionary<int, Button>)Field(fixture.View, "_buttons");
            yield return WorldMapNativeClick(fixture, buttons[region], touch: false);
            Assert.That(fixture.View.HasDialog, Is.True);
            if (traceReady)
                WorldMapNativeLogModalRayState(fixture.View, "admitted-before-ready");
            // The release can create this modal in the very Update that resumes the click coroutine.
            // Wait for normal canvas processing before inspecting its GraphicRaycaster hit targets.
            yield return WorldMapNativeReady();
            if (traceReady)
            {
                WorldMapNativeLogModalRayState(fixture.View, "admitted-after-ready");
                foreach (Button button in WorldMapNativeDialog(fixture.View).GetComponentsInChildren<Button>())
                    Assert.That(button.GetComponent<Image>().depth, Is.GreaterThanOrEqualTo(0),
                        "A rendered modal hit graphic must exist before the original strict edge/midpoint raycast oracle.");
            }
        }

        private static IEnumerator WorldMapNativeClick(WorldMapNativeFixture fixture, Button button, bool touch)
        {
            yield return WorldMapNativeReady();
            Assert.That(button.IsInteractable(), Is.True);
            Vector2 point = WorldMapNativeFindPoint(button);
            if (touch)
            {
                InputSystem.QueueStateEvent(fixture.Touch, new TouchState { touchId = 37, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
                yield return null;
                InputSystem.QueueStateEvent(fixture.Touch, new TouchState { touchId = 37, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
            }
            else
            {
                InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point + Vector2.right * 2 });
                yield return null;
                InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
                InputSystem.QueueStateEvent(fixture.Mouse, new MouseState { position = point });
            }
            yield return null;
        }

        private static Button WorldMapNativeHit(Vector2 point)
        {
            var results = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, results);
            return results.Count == 0 ? null : results[0].gameObject.GetComponentInParent<Button>();
        }

        private static void WorldMapNativeLogModalRayState(WorldMapView view, string phase)
        {
            GameObject dialog = WorldMapNativeDialog(view);
            var viewport = (RectTransform)Field(view, "_viewport");
            var graphics = dialog.GetComponentsInChildren<Graphic>(true).Select(graphic =>
            {
                Rect bounds = WorldMapNativeRect(viewport, graphic.rectTransform);
                return new
                {
                    name = graphic.name,
                    type = graphic.GetType().Name,
                    graphic.depth,
                    cull = graphic.canvasRenderer.cull,
                    cullTransparentMesh = graphic.canvasRenderer.cullTransparentMesh,
                    graphic.raycastTarget,
                    graphic.enabled,
                    active = graphic.gameObject.activeInHierarchy,
                    alpha = graphic.color.a,
                    bounds = new[] { bounds.x, bounds.y, bounds.width, bounds.height },
                };
            }).ToArray();
#if PAL3
            Vector2[] probes = { new(427, 290) };
#elif PAL3A
            Vector2[] probes = { new(377.5f, 310.5f), new(378.5f, 310.5f), new(379, 310.5f) };
#endif
            var rays = probes.Select(native =>
            {
                Vector2 screen = WorldMapNativePoint(viewport, native);
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = screen }, hits);
                return new
                {
                    native = new[] { native.x, native.y },
                    screen = new[] { screen.x, screen.y },
                    topHits = hits.Select(hit => new
                    {
                        name = hit.gameObject == null ? null : hit.gameObject.name,
                        button = hit.gameObject == null ? null : hit.gameObject.GetComponentInParent<Button>()?.name,
                        hit.depth,
                        hit.sortingOrder,
                    }).ToArray(),
                };
            }).ToArray();
            Debug.Log("World-map modal ray readiness " + JsonConvert.SerializeObject(new
            {
                phase,
                frame = Time.frameCount,
                Screen.width,
                Screen.height,
                graphics,
                rays,
            }));
        }

        private static Vector2 WorldMapNativeFindPoint(Button button)
        {
            RectTransform rect = (RectTransform)button.transform;
            var view = (WorldMapView)Field(Get<WorldMapManager>(), "_view");
            var viewport = (RectTransform)Field(view, "_viewport");
            foreach (float y in new[] { .5f, .25f, .75f, .125f, .875f })
                foreach (float x in new[] { .5f, .25f, .75f, .125f, .875f })
                {
                    Vector2 local = new(Mathf.Lerp(rect.rect.xMin, rect.rect.xMax, x), Mathf.Lerp(rect.rect.yMin, rect.rect.yMax, y));
                    Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(local));
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport, screen, null, out Vector2 mapPoint);
                    if (Mathf.Abs(mapPoint.x) < 376 && Mathf.Abs(mapPoint.y) < 276 && WorldMapNativeHit(screen) == button)
                        return screen;
                }
            Assert.Fail("No real rendered EventSystem raycast hits the requested world-map Button: " + button.name);
            return default;
        }

        private static Vector2 WorldMapNativePoint(RectTransform viewport, Vector2 native) =>
            RectTransformUtility.WorldToScreenPoint(null, viewport.TransformPoint(new Vector2(viewport.rect.xMin + native.x, viewport.rect.yMax - native.y)));

        private static Rect WorldMapNativeRect(RectTransform viewport, RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector3 low = viewport.InverseTransformPoint(corners[0]), high = viewport.InverseTransformPoint(corners[2]);
            return new Rect(low.x - viewport.rect.xMin, viewport.rect.yMax - high.y, high.x - low.x, high.y - low.y);
        }

        private static void WorldMapNativeAssertRect(Rect actual, Rect expected)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(.02f));
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(.02f));
            Assert.That(actual.width, Is.EqualTo(expected.width).Within(.02f));
            Assert.That(actual.height, Is.EqualTo(expected.height).Within(.02f));
        }

        private static void WorldMapNativeAssertInsideSafeArea(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            foreach (Vector3 corner in corners)
            {
                Vector2 point = RectTransformUtility.WorldToScreenPoint(null, corner);
                Assert.That(point.x, Is.InRange(Screen.safeArea.xMin - 1, Screen.safeArea.xMax + 1));
                Assert.That(point.y, Is.InRange(Screen.safeArea.yMin - 1, Screen.safeArea.yMax + 1));
            }
        }

        private static void WorldMapNativeAssertDialog(WorldMapView view, bool dual)
        {
            RectTransform viewport = (RectTransform)Field(view, "_viewport");
            GameObject dialog = WorldMapNativeDialog(view);
            Assert.That(dialog, Is.Not.Null);
            Image background = dialog.GetComponentsInChildren<Image>().Single(image => image.name == "Native dialog background");
            TextMeshProUGUI question = dialog.GetComponentsInChildren<TextMeshProUGUI>().Single();
#if PAL3
            Rect box = new(250, 200, 308, 109), text = new(264, 214, 280, 49);
            Rect yes = dual ? new Rect(276, 277, 90, 26) : new Rect(359, 277, 90, 26);
            Rect no = new(442, 277, 90, 26);
            Rect yesHitExpected = dual ? new Rect(259, 268, 124, 44) : new Rect(342, 268, 124, 44);
            Rect noHitExpected = new(425, 268, 124, 44);
            Color32 color = new(31, 251, 255, 255);
            WorldMapNativeAssertSprite(background.sprite, "DlgBackground.tga", new Rect(715, 0, 309, 108));
#elif PAL3A
            Rect box = new(250, 200, 256, 128), text = new(264, 214, 228, 68);
            Rect yes = dual ? new Rect(276, 298, 90, 25) : new Rect(333, 298, 90, 25);
            Rect no = new(390, 298, 90, 25);
            Rect yesHitExpected = dual ? new Rect(254, 288.5f, 124, 44) : new Rect(316, 288.5f, 124, 44);
            Rect noHitExpected = new(378, 288.5f, 124, 44);
            Color32 color = new(255, 255, 255, 255);
            WorldMapNativeAssertSprite(background.sprite, "DlgBackground.tga", new Rect(744, 233, 256, 128));
#endif
            Assert.That(background.type, Is.EqualTo(Image.Type.Simple));
            Assert.That((Color32)background.color, Is.EqualTo(new Color32(255, 255, 255, 255)));
            Assert.That(background.preserveAspect, Is.False);
            WorldMapNativeAssertRect(WorldMapNativeRect(viewport, background.rectTransform), box);
            WorldMapNativeAssertRect(WorldMapNativeRect(viewport, question.rectTransform), text);
            Assert.That((Color32)question.color, Is.EqualTo(color));
            Assert.That(question.fontSize, Is.EqualTo(16));
            Assert.That(question.alignment, Is.EqualTo(TextAlignmentOptions.Center));
            Button yesButton = WorldMapNativeButton(view, "确定");
            WorldMapNativeAssertControl(viewport, yesButton, yes, yesControl: true);
            WorldMapNativeAssertRect(WorldMapNativeRect(viewport, (RectTransform)yesButton.transform), yesHitExpected);
            Assert.That(dialog.GetComponentsInChildren<Button>().Length, Is.EqualTo(dual ? 2 : 1));
            if (dual)
            {
                Button noButton = WorldMapNativeButton(view, "取消");
                WorldMapNativeAssertControl(viewport, noButton, no, yesControl: false);
                WorldMapNativeAssertRect(WorldMapNativeRect(viewport, (RectTransform)noButton.transform), noHitExpected);
                Rect yesHit = WorldMapNativeRect(viewport, (RectTransform)yesButton.transform);
                Rect noHit = WorldMapNativeRect(viewport, (RectTransform)noButton.transform);
                Assert.That(yesHit.xMax, Is.LessThanOrEqualTo(noHit.xMin + .02f), "Expanded touch regions may meet, never overlap.");
            }
        }

        private static void WorldMapNativeAssertControl(RectTransform viewport, Button button, Rect visualBounds, bool yesControl)
        {
            Assert.That(button.GetComponentsInChildren<TextMeshProUGUI>(true), Is.Empty, "Do not overlay TMP on the original baked button text.");
            Assert.That(button.transition, Is.EqualTo(Selectable.Transition.SpriteSwap));
            Image image = (Image)button.targetGraphic;
            Assert.That(image.gameObject, Is.Not.SameAs(button.gameObject), "Transparent hit and original-sized visible image have different owners.");
            Assert.That(image.type, Is.EqualTo(Image.Type.Simple));
            Assert.That((Color32)image.color, Is.EqualTo(new Color32(255, 255, 255, 255)));
            Assert.That(image.preserveAspect, Is.False);
            Assert.That(button.GetComponent<Image>().color.a, Is.Zero);
            Assert.That(button.GetComponent<Image>().raycastTarget, Is.True);
            Assert.That(image.raycastTarget, Is.False);
            WorldMapNativeAssertRect(WorldMapNativeRect(viewport, image.rectTransform), visualBounds);
            Rect hit = WorldMapNativeRect(viewport, (RectTransform)button.transform);
            Assert.That(hit.width, Is.EqualTo(124).Within(.02f));
            Assert.That(hit.height, Is.EqualTo(44).Within(.02f));
            string prefix = yesControl ? "Yes" : "No";
#if PAL3
            Rect[] cuts = yesControl ? new[] { new Rect(727, 588, 89, 25), new Rect(635, 558, 89, 25), new Rect(727, 558, 89, 25) }
                : new[] { new Rect(276, 214, 89, 25), new Rect(184, 214, 89, 25), new Rect(92, 214, 89, 25) };
#elif PAL3A
            float x = yesControl ? 1 : 91;
            Rect[] cuts = { new(x, 277, 89, 25), new(x, 225, 89, 25), new(x, 251, 89, 25) };
#endif
            WorldMapNativeAssertSprite(image.sprite, prefix + "0.tga", cuts[0]);
            WorldMapNativeAssertSprite(button.spriteState.highlightedSprite, prefix + "1.tga", cuts[1]);
            WorldMapNativeAssertSprite(button.spriteState.selectedSprite, prefix + "1.tga", cuts[1]);
            WorldMapNativeAssertSprite(button.spriteState.pressedSprite, prefix + "2.tga", cuts[2]);
        }

        private static void WorldMapNativeAssertSprite(Sprite sprite, string leaf, Rect topDown)
        {
            Assert.That(sprite, Is.Not.Null);
            Assert.That(sprite.name, Is.EqualTo((@"ui\GameMainUI\MUIDialog\Normal\" + leaf).ToLowerInvariant()));
            Assert.That(sprite.texture.width, Is.EqualTo(1024));
            Assert.That(sprite.texture.height, Is.EqualTo(1024));
            Assert.That(sprite.rect, Is.EqualTo(new Rect(topDown.x, 1024 - topDown.y - topDown.height, topDown.width, topDown.height)));
            var view = (WorldMapView)Field(Get<WorldMapManager>(), "_view");
            var textures = (IDictionary)Field(Field(view, "_art"), "_textures");
#if PAL3
            const string library = @"ui\UILib\3.tga"; // logical atlas name; real bytes are DDS-first, independently pinned above
#elif PAL3A
            const string library = @"ui\UILib\2.tga";
#endif
            Assert.That(textures.Contains(library), Is.True);
            Assert.That(((ITexture2D)textures[library]).NativeObject, Is.SameAs(sprite.texture),
                "The actual bound texture must be the independently identified library, not another1024 atlas with relabeled sprites.");
        }

        private static void WorldMapNativeCheckLibrary()
        {
#if PAL3
            const string path = @"basedata.cpk\ui\UILib\3.dds";
            const string expected = "1B69A3D15776DFDE490C21B5D8A132CAC803AE4A1F430345928A5FE09441FBEE";
#elif PAL3A
            const string path = @"basedata.cpk\ui\UILib\2.tga";
            const string expected = "9F6A43A3A5E9033FC6583D84EAF1A3C3B0B59F64FC5B220A8E919B1E02EDC893";
#endif
            byte[] raw = ((ICpkFileSystem)Field(Get<GameResourceProvider>(), "_fileSystem")).ReadAllBytes(path);
            using var sha = SHA256.Create();
            Assert.That(BitConverter.ToString(sha.ComputeHash(raw)).Replace("-", ""), Is.EqualTo(expected));
        }

        private static PalScriptRunner[] WorldMapNativeTravelRunners(int destination)
        {
            var scripts = Get<ScriptManager>();
            return ((IEnumerable)Field(scripts, "_pendingScripts")).Cast<PalScriptRunner>()
                .Concat(((IEnumerable)Field(scripts, "_runningScripts")).Cast<PalScriptRunner>())
                .Where(runner => runner.ScriptType == PalScriptType.WorldMap && runner.ScriptId == (uint)(100 + destination)).ToArray();
        }

        private static Color32[] WorldMapNativeCapture(WorldMapView view, string name)
        {
            Canvas canvas = ((GameObject)Field(view, "_root")).GetComponent<Canvas>();
            RenderMode mode = canvas.renderMode;
            UnityEngine.Camera beforeCamera = canvas.worldCamera;
            float beforeDistance = canvas.planeDistance;
            var layers = canvas.GetComponentsInChildren<Transform>(true).Select(item => (Item: item, Layer: item.gameObject.layer)).ToArray();
            var cameraObject = new GameObject("World-map capture camera");
            var fallback = cameraObject.AddComponent<UnityEngine.Camera>();
            fallback.enabled = false;
            fallback.clearFlags = CameraClearFlags.SolidColor;
            fallback.backgroundColor = Color.black;
            fallback.cullingMask = 1 << 30;
            UnityEngine.Camera camera = UnityEngine.Camera.main is { enabled: true } main ? main : fallback;
            int beforeMask = camera.cullingMask;
            var target = new RenderTexture(Screen.width, Screen.height, 24);
            RenderTexture previousActive = RenderTexture.active;
            Texture2D image = null;
            try
            {
                camera.cullingMask |= 1 << 30;
                foreach (var entry in layers)
                    entry.Item.gameObject.layer = 30;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = Mathf.Max(1f, camera.nearClipPlane + .1f);
                Canvas.ForceUpdateCanvases();
                UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                    new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target });
                RenderTexture.active = target;
                image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                if (PlayModeTestArtifacts.TryGetOptionalDirectory(out string output, "WorldMapNativeDialogs"))
                {
                    string file = Constants.GameConstants.AppName + "-" + name;
                    File.WriteAllBytes(Path.Combine(output, file + ".png"), image.EncodeToPNG());
                    File.WriteAllText(Path.Combine(output, file + ".json"), JsonConvert.SerializeObject(new
                    {
                        Screen.width,
                        Screen.height,
                        safeArea = new
                        {
                            Screen.safeArea.x,
                            Screen.safeArea.y,
                            Screen.safeArea.width,
                            Screen.safeArea.height
                        },
                        simulatedInput = true,
                        captureMode = "Controlled temporary ScreenSpaceCamera canvas + URP SingleCameraRequest; not a final Overlay/device screenshot",
                    }));
                }
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previousActive;
                camera.cullingMask = beforeMask;
                canvas.renderMode = mode;
                canvas.worldCamera = beforeCamera;
                canvas.planeDistance = beforeDistance;
                foreach (var entry in layers)
                    entry.Item.gameObject.layer = entry.Layer;
                if (image != null)
                    UnityEngine.Object.Destroy(image);
                UnityEngine.Object.Destroy(cameraObject);
                target.Release();
                UnityEngine.Object.Destroy(target);
                Canvas.ForceUpdateCanvases();
            }
        }

        private sealed class WorldMapNativeFixture : IDisposable
        {
            internal readonly WorldMapManager Map = Get<WorldMapManager>();
            internal readonly Mouse Mouse;
            internal readonly Keyboard Keyboard;
            internal readonly Gamepad Pad;
            internal readonly Touchscreen Touch;
            internal readonly int Current;
            private readonly Dictionary<int, int> _regions;
            private readonly int[] _newRegions;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            private readonly Func<bool> _suspend;
            private readonly FieldInputScope _input;
#if PAL3
            private readonly bool _sword;
#endif

            internal WorldMapView View => (WorldMapView)Field(Map, "_view");

            internal WorldMapNativeFixture()
            {
                Assert.That(Map.IsVisible(), Is.False);
                Assert.That(_scripts.GetNumberOfRunningScripts(), Is.Zero);
                _regions = new Dictionary<int, int>(Map.GetRegionEnablementInfo());
                _newRegions = ((HashSet<int>)Field(Map, "_newRegions")).ToArray();
                _suspend = _scripts.SuspendUpdates;
#if PAL3
                _sword = Get<GameSystems.Special.CraftingManager>().SwordSkillEnabled;
#endif
                Current = WorldMapDefinition.FindCity(Get<SceneManager>().GetCurrentScene().GetSceneInfo().CityName);
#if PAL3
                Assert.That(Current, Is.EqualTo(36));
#elif PAL3A
                Assert.That(Current, Is.Zero);
#endif
                try
                {
                    _input = FieldInputScope.Begin();
                    Mouse = CreateTestDevice<Mouse>();
                    Keyboard = CreateTestDevice<Keyboard>();
                    Pad = CreateTestDevice<Gamepad>();
                    Touch = CreateTestDevice<Touchscreen>();
                    _scripts.SuspendUpdates = () => true; // queue oracle only; never execute/replace the original travel SCE
#if PAL3
                    Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
#endif
                    Map.GetRegionEnablementInfo().Clear();
                    ((HashSet<int>)Field(Map, "_newRegions")).Clear();
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal void Open(int state)
            {
                Pal3.Instance.Execute(new WorldMapEnableRegionCommand(Current, state));
                Assert.That(Map.TryOpenForPlayer(), Is.True);
            }

            internal int OtherRegion() => WorldMapDefinition.Regions.Where(region => region.Texture != null && region.Id != Current)
                .OrderByDescending(region => (region.Point - WorldMapDefinition.Regions[Current].Point).sqrMagnitude).First().Id;

            public void Dispose()
            {
                try
                {
                    Map.CloseScriptView();
                    Call(_scripts, "ClearScripts");
                    Map.RestoreRegionEnablement(_regions);
                    var restored = (HashSet<int>)Field(Map, "_newRegions");
                    restored.Clear();
                    restored.UnionWith(_newRegions);
#if PAL3
                    Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(_sword ? 1 : 0));
#endif
                }
                finally
                {
                    _scripts.SuspendUpdates = _suspend;
                    _input.Dispose();
                }
            }
        }
    }
}
