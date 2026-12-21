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
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.DataReader.Pol;
    using Core.DataReader.Sce;
    using Core.DataReader.Ui;
    using Dev;
    using Engine.Core.Abstraction;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using MiniGames;
    using NUnit.Framework;
    using ResourceBrowser;
    using Scene;
    using Script;
    using Script.Waiter;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
        private static AppraisalSession AppraisalNativeSession(MiniGameScreen screen) => (AppraisalSession)screen.Tick.Target;

        private static AppraisalPresentation AppraisalNativeView(MiniGameScreen screen) =>
            (AppraisalPresentation)Field(AppraisalNativeSession(screen), "_view");

        private static Button AppraisalNativeButton(MiniGameScreen screen, string name) =>
            screen.Canvas.GetComponentsInChildren<Button>(true).Single(button => button.name == name);

        private static IEnumerator AppraisalNativeUiReady()
        {
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
        }

        private static IEnumerator AppraisalNativeStart(MiniGameScreen screen, int item = 0, bool mouse = false)
        {
            AppraisalPresentation view = AppraisalNativeView(screen);
            if (mouse)
            {
                yield return AppraisalNativeUiReady();
                yield return Activate(view.StudyTargets[item], "mouse");
                yield return AppraisalNativeUiReady();
                yield return Activate(AppraisalNativeButton(screen, "Begin appraisal"), "mouse");
            }
            else
            {
                view.StudyTargets[item].onClick.Invoke(); // Controlled callback leg, not a real pointer claim.
                yield return Pal3MiniGameSoundsFrame(screen);
                AppraisalNativeButton(screen, "Begin appraisal").onClick.Invoke();
            }
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Comparing));
            Assert.That(AppraisalNativeSession(screen).State.CurrentItem, Is.EqualTo(item));
        }

        private static IEnumerator AppraisalNativeEnd(MiniGameScreen screen)
        {
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Cancel = true });
            Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Comparing));
            Button end = AppraisalNativeButton(screen, "退出鉴定");
            Assert.That(end.isActiveAndEnabled, Is.True);
            yield return null;
            end.onClick.Invoke();
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Result));
        }

        private static IEnumerator AppraisalNativeAck(MiniGameScreen screen, bool mouse = false)
        {
            AppraisalMode mode = AppraisalNativeSession(screen).State.Mode;
            Assert.That(mode == AppraisalMode.CorrectAcknowledgement || mode == AppraisalMode.FailedAcknowledgement, Is.True);
            // The controlled sound fixture disables its driver. Use ordinary Tick, not state.Acknowledge/private clocks.
            for (int step = 0; step < 4; step++)
                yield return Pal3MiniGameSoundsFrame(screen, .25f);
            if (mouse)
                yield return Activate(AppraisalNativeButton(screen, "Answer acknowledgement"), "mouse");
            else
                yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
        }

        private static IEnumerator AppraisalNativeAnswer(MiniGameScreen screen, int side)
        {
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput
            {
                Primary = true,
                LeftHeld = side == 0,
                RightHeld = side == 1,
            });
        }

        private static IEnumerator AppraisalNativeNaturalMouseStep(MiniGameScreen screen)
        {
            // Natural route: actual production driver/clock and real native controls; never inspect CorrectSide.
            yield return AppraisalNativeUiReady();
            if (!screen.IsOpen)
                yield break;
            AppraisalState state = AppraisalNativeSession(screen).State;
            AppraisalPresentation view = AppraisalNativeView(screen);
            Button target = state.Mode switch
            {
                AppraisalMode.Study => state.StudyZoomed ? AppraisalNativeButton(screen, "Begin appraisal") : view.StudyTargets[0],
                AppraisalMode.Comparing => state.SelectedSide < 0 ? AppraisalNativeButton(screen, "Answer 0") : AppraisalNativeButton(screen, "Confirm appraisal"),
                AppraisalMode.MagnifierArmed => view.ComparisonTargets[0],
                AppraisalMode.Magnified => AppraisalNativeButton(screen, "返回"),
                AppraisalMode.CorrectAcknowledgement or AppraisalMode.FailedAcknowledgement => AppraisalNativeButton(screen, "Answer acknowledgement"),
                AppraisalMode.Result => AppraisalNativeButton(screen, "Claim appraisal result"),
                _ => throw new InvalidOperationException("Unexpected native appraisal mode."),
            };
            if (target.isActiveAndEnabled && target.IsInteractable())
                yield return Activate(target, "mouse");
            else
                yield return null; // Acknowledgement's strict600ms gate remains production-owned.
        }

        private sealed class AppraisalNativeDevices : IDisposable
        {
            private readonly FieldInputScope _input = FieldInputScope.Begin();

            internal readonly Mouse Mouse = CreateTestDevice<Mouse>();
            internal readonly Touchscreen Touch = CreateTestDevice<Touchscreen>();
            internal readonly Gamepad Pad = CreateTestDevice<Gamepad>();

            public void Dispose() => _input.Dispose();
        }

        private sealed class AppraisalNativeScriptOwner : IDisposable
        {
            private const uint Id = 60104;
            internal const ushort Marker = 0xF6A4;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            private readonly SceFile _file;
            private readonly SceFile _originalFile;
            internal readonly PalScriptRunner Runner;

            internal AppraisalNativeScriptOwner()
            {
                Assert.That(_scripts.GetNumberOfRunningScripts(), Is.Zero);
                _originalFile = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_originalFile.ScriptBlocks.ContainsKey(Id), Is.False);
                // Keep controlled test scripts out of the cached original resource, even if a nested coroutine assertion aborts cleanup.
                _file = new SceFile(_originalFile.Indexes, _originalFile.ScriptBlocks.Values.ToArray(), _originalFile.Codepage);
                typeof(ScriptManager).GetField("_currentSceFile", Members).SetValue(_scripts, _file);
                Get<IUserVariableStore<ushort, int>>().Set(Marker, 0);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                writer.Write((ushort)104);
                writer.Write((ushort)0);
                writer.Write((ushort)13);
                writer.Write((ushort)1);
                writer.Write(20);
                writer.Write(Marker);
                try
                {
                    _file.ScriptBlocks.Add(Id, new SceScriptBlock
                    {
                        Id = Id,
                        Description = "Controlled production opcode104 owner and post-game tail; not a natural NPC-route claim",
                        ScriptData = stream.ToArray(),
                        UserVariables = Array.Empty<SceUserVarInfo>(),
                    });
                    Assert.That(_scripts.TryAddScript(Id, false, out Runner), Is.True);
                }
                catch
                {
                    RestoreFile();
                    throw;
                }
            }

            public void Dispose()
            {
                Call(_scripts, "ClearScripts");
                RestoreFile();
            }

            private void RestoreFile()
            {
                if (ReferenceEquals(Field(_scripts, "_currentSceFile"), _file))
                    typeof(ScriptManager).GetField("_currentSceFile", Members).SetValue(_scripts, _originalFile);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator AppraisalNativeLensClearsTheChoiceAndWideEdgesAdvanceAnAcknowledgement()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            using var devices = new AppraisalNativeDevices();
            Vector2Int size = new(1560, 720);
            Action restore = SetRenderSize(size);
            try
            {
                yield return WaitForRenderSize(size);
                const int seed = 913;
                using MiniGameScreen screen = Pal3MiniGameSoundsOpen(false, seed);
                yield return Pal3MiniGameSoundsReady(screen);
                yield return AppraisalNativeStart(screen);
                AppraisalState state = AppraisalNativeSession(screen).State;
                yield return AppraisalNativeUiReady();
                yield return Activate(AppraisalNativeView(screen).ComparisonTargets[0], "touch");
                Assert.That(state.SelectedSide, Is.Zero);
                yield return Activate(AppraisalNativeButton(screen, "Magnifier 0"), "touch");
                yield return Activate(AppraisalNativeButton(screen, "Answer 1"), "touch");
                Assert.That(state.SelectedSide, Is.EqualTo(-1));
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.MagnifierArmed));
                Assert.That(state.MagnifiersRemaining, Is.EqualTo(3));
                yield return Activate(AppraisalNativeButton(screen, "返回"), "touch");
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing));
                Assert.That(AppraisalNativeButton(screen, "Confirm appraisal").gameObject.activeSelf, Is.False);

                yield return AppraisalNativeAnswer(screen, new System.Random(seed).Next(0, 2));
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.CorrectAcknowledgement));
                yield return AppraisalNativeAckElapsed(screen, 601);
                yield return AppraisalNativeUiReady();
                Button ack = AppraisalNativeButton(screen, "Answer acknowledgement");
                var hits = new List<RaycastResult>();
                foreach (float x in new[] { 60f, size.x - 60f })
                {
                    var data = new PointerEventData(EventSystem.current) { position = new Vector2(x, size.y / 2f) };
                    EventSystem.current.RaycastAll(data, hits);
                    Assert.That(hits, Is.Not.Empty);
                    Assert.That(hits[0].gameObject, Is.SameAs(ack.gameObject));
                }
                var point = new Vector2(60, size.y / 2f);
                yield return AppraisalNativeMouse(devices.Mouse, point, false);
                yield return AppraisalNativeMouse(devices.Mouse, point, true);
                yield return AppraisalNativeMouse(devices.Mouse, point, false);
                Assert.That(state.CompletedMask, Is.EqualTo(1));
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing));
            }
            finally
            {
                restore();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AppraisalNativeActualInputsKeepTheScriptOwnerAndMirrorIdentityUntilStrictFreshAcknowledgement()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            using var devices = new AppraisalNativeDevices();
            var host = Get<MiniGameHost>();
            var variables = Get<IUserVariableStore<ushort, int>>();
            variables.Set(0xFFFC, 0);
            variables.Set(0xFFFD, 0);
            const int seed = 913;
            host.Runtime.Context.Options.Seed = seed;
            Func<bool> pausePolicy = Get<ScriptManager>().SuspendUpdates;
            using var owner = new AppraisalNativeScriptOwner();
            yield return Wait(() => host.Current is { IsReady: true }, "real SCE104 creates its ordinary host screen");
            MiniGameScreen screen = host.Current;
            Assert.That(Get<ScriptManager>().SuspendUpdates, Is.SameAs(pausePolicy));
            Assert.That(screen.IsManual, Is.False);
            Assert.That(owner.Runner.IsWaitingFor((IScriptRunnerWaiter)Field(host, "_waiter")), Is.True);
            Assert.That(variables.Get(AppraisalNativeScriptOwner.Marker), Is.Zero);
            // Keep real InputSystem/UI processing; controlled callbacks now isolate the exact timer boundary and zero pose.
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            yield return AppraisalNativeStart(screen, 3, mouse: true);
            Assert.That(variables.Get(0xFFFC), Is.EqualTo(1));
            AppraisalState state = AppraisalNativeSession(screen).State;
            AppraisalPresentation view = AppraisalNativeView(screen);
            var expectedSides = new System.Random(seed);
            expectedSides.Next(0, 2); // Start with selected item3.
            yield return Activate(AppraisalNativeButton(screen, "Queue 4"), "mouse");
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(state.CurrentItem, Is.EqualTo(4));
            int correct = expectedSides.Next(0, 2);
            Assert.That(state.CorrectSide, Is.EqualTo(correct));
            object models = Field(AppraisalNativeSession(screen), "_models");
            var preview = (ResourceModelPreview)Field(models, "_preview");
            Camera modelCamera = (Camera)Field(preview, "_camera");
            float normalHalfHeight = modelCamera.orthographicSize;
            Vector2 point = AppraisalNativePoint(view.ComparisonTargets[0]);
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Assert.That(hits.Count, Is.GreaterThan(0));
            Assert.That(hits[0].gameObject.GetComponentInParent<Button>(), Is.SameAs(view.ComparisonTargets[0]));
            yield return AppraisalNativeMouse(devices.Mouse, point + Vector2.right * 2, false);
            yield return AppraisalNativeMouse(devices.Mouse, point, true);
            yield return AppraisalNativeMouse(devices.Mouse, point, false);
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing), "A model click without a carried mirror cannot freely zoom.");
            Assert.That(modelCamera.orthographicSize, Is.EqualTo(normalHalfHeight));
            Assert.That(state.SelectedSide, Is.Zero);
            Assert.That(state.MagnifiersRemaining, Is.EqualTo(3));
            yield return Activate(view.ComparisonTargets[1], "touch");
            Assert.That(state.SelectedSide, Is.EqualTo(1));
            yield return Activate(view.ComparisonTargets[1], "touch");
            Assert.That(state.SelectedSide, Is.EqualTo(-1));
            for (int slot = 0; slot < 3; slot++)
            {
                int side = slot % 2;
                yield return Activate(AppraisalNativeButton(screen, "Magnifier " + slot), "touch");
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.MagnifierArmed));
                Assert.That(state.MagnifiersRemaining, Is.EqualTo(3 - slot));
                yield return Activate(view.ComparisonTargets[side], "touch");
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Magnified));
                Assert.That(state.MagnifiersRemaining, Is.EqualTo(2 - slot));
                Assert.That(state.ZoomedSide, Is.EqualTo(side));
                AppraisalNativeAssertVisibleModel(models, side == correct ? 0 : 1, 4);
                AppraisalNativeAssertUv(models, side == correct ? 0 : 1, 4, screen);
                Assert.That(modelCamera.orthographicSize, Is.GreaterThanOrEqualTo(21.75f - .0001f));
                AppraisalZoomAssertProjection(preview, modelCamera, view);
                yield return Activate(AppraisalNativeButton(screen, "返回"), "touch");
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing));
                Assert.That(state.MagnifiersRemaining, Is.EqualTo(2 - slot));
                Assert.That(AppraisalNativeButton(screen, "Magnifier " + slot).interactable, Is.False);
            }
            // Real virtual-pad events are consumed by the production Devices/driver path.
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = true;
            InputSystem.QueueStateEvent(devices.Pad, new GamepadState());
            yield return null;
            InputSystem.QueueStateEvent(devices.Pad, new GamepadState().WithButton(correct == 0 ? GamepadButton.LeftShoulder : GamepadButton.RightShoulder));
            yield return null;
            InputSystem.QueueStateEvent(devices.Pad, new GamepadState());
            yield return null;
            Assert.That(state.SelectedSide, Is.EqualTo(correct));
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing), "Selecting is not judging.");
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            yield return Activate(AppraisalNativeButton(screen, "Confirm appraisal"), "mouse");
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.CorrectAcknowledgement));
            Assert.That(state.CompletedMask, Is.Zero);
            Button ack = AppraisalNativeButton(screen, "Answer acknowledgement");
            yield return AppraisalNativeAckElapsed(screen, 600);
            Assert.That(ack.interactable, Is.False);
            point = AppraisalNativePoint(ack);
            yield return AppraisalNativeMouse(devices.Mouse, point + Vector2.right * 2, false);
            yield return AppraisalNativeMouse(devices.Mouse, point, false);
            yield return AppraisalNativeMouse(devices.Mouse, point, true);
            yield return AppraisalNativeAckElapsed(screen, 601);
            Assert.That(ack.interactable, Is.True);
            yield return AppraisalNativeMouse(devices.Mouse, point, false);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.CorrectAcknowledgement), "Release after the gate cannot accept a press made before it.");
            Assert.That(state.CompletedMask, Is.Zero);
            yield return Activate(ack, "mouse");
            Assert.That(state.CompletedMask, Is.EqualTo(16));
            Assert.That(state.CurrentItem, Is.Zero);
            Assert.That(variables.Get(AppraisalNativeScriptOwner.Marker), Is.Zero);
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = true;
            for (int press = 0; press < 2; press++)
            {
                InputSystem.QueueStateEvent(devices.Pad, new GamepadState());
                yield return null;
                InputSystem.QueueStateEvent(devices.Pad, new GamepadState().WithButton(GamepadButton.South));
                yield return null;
                InputSystem.QueueStateEvent(devices.Pad, new GamepadState());
                yield return null;
                if (press == 0)
                {
                    Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing));
                    Assert.That(state.SelectedSide, Is.Zero, "Actual first Pad South selects; it must not directly judge.");
                }
            }
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            int nextCorrect = expectedSides.Next(0, 2);
            Assert.That(state.Mode, Is.EqualTo(nextCorrect == 0 ? AppraisalMode.CorrectAcknowledgement : AppraisalMode.FailedAcknowledgement));
            yield return AppraisalNativeAck(screen);
            if (state.Mode == AppraisalMode.Comparing)
                yield return AppraisalNativeEnd(screen);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Result));
            yield return AppraisalNativeUiReady(); // Let newly enabled masked graphics join the actual UI raycaster.
            yield return Activate(AppraisalNativeButton(screen, "Claim appraisal result"), "mouse");
            yield return Wait(() => variables.Get(AppraisalNativeScriptOwner.Marker) == 20, "the actual waiting SCE104 owner resumes after claim");
            Assert.That(variables.Get(0xFFFD), Is.EqualTo(-1));
            Assert.That(Get<ScriptManager>().IsRunnerActive(owner.Runner), Is.False);
            Assert.That(host.Current, Is.Null);
            Assert.That(Get<ScriptManager>().SuspendUpdates, Is.SameAs(pausePolicy));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator AppraisalTimerCropsTheStripWithoutSquashingTheDial()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            Get<MiniGameHost>().Runtime.Context.Options.AppraisalSeconds = 60f;
            var screen = Pal3MiniGameSoundsOpen(false, 913);
            yield return Pal3MiniGameSoundsReady(screen);
            yield return AppraisalNativeStart(screen);
            var view = AppraisalNativeView(screen);
            var state = AppraisalNativeSession(screen).State;
            var foreground = (Image)Field(view, "_timeForeground");
            var digits = (Image[])Field(view, "_digits");
            Assert.That(digits[0].sprite, Is.SameAs(screen.Art.Get(@"SubGame\Appraise\Number\6.tga", 0)));
            Assert.That(digits[1].sprite, Is.SameAs(screen.Art.Get(@"SubGame\Appraise\Number\0.tga", 0)));
            view.Animate(.1f);
            for (int i = 0; i < 51; i++)
            {
                state.Tick(0f); // Arm the next second after the previous tick.
                state.Tick(1.01f);
                view.Animate(1.01f);
            }
            view.Refresh();
            AppraisalNativeCapture(screen, "timer-low");
            Assert.That(state.Second, Is.InRange(8, 10));
            Assert.That(foreground.rectTransform.rect.width, Is.EqualTo(772f));
            Assert.That(foreground.type, Is.EqualTo(Image.Type.Filled));
            Assert.That(foreground.fillMethod, Is.EqualTo(Image.FillMethod.Horizontal));
            Assert.That(foreground.fillOrigin, Is.EqualTo((int)Image.OriginHorizontal.Left));
            Assert.That(foreground.fillAmount, Is.EqualTo(state.ProgressValue / 620f).Within(.001f));
            Pal3.Instance.Execute(new ResetGameStateCommand());
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AppraisalNativeOriginalProjectionAndTransparentModelsRemainVisibleAtThreeRealRatios()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            Get<MiniGameHost>().Runtime.Context.Options.AppraisalSeconds = 60f;
            MiniGameScreen screen = Pal3MiniGameSoundsOpen(false, 913);
            yield return Pal3MiniGameSoundsReady(screen);
            AppraisalPresentation view = AppraisalNativeView(screen);
            object models = Field(AppraisalNativeSession(screen), "_models");
            Array cache = (Array)Field(models, "_models");
            Assert.That(cache.Length, Is.EqualTo(10));
            var preview = (ResourceModelPreview)Field(models, "_preview");
            Camera camera = (Camera)Field(preview, "_camera");
            Vector3[] nativePositions = { new(19, 6.8f, 0), new(-19, 6.8f, 0), new(31, -26, 0), new(0, -26, 0), new(-31, -26, 0) };
            Vector2[] projectedOrigins = { new(271.18644f, 253.89831f), new(528.81356f, 253.89831f), new(189.83051f, 476.27119f), new(400, 476.27119f), new(610.16949f, 476.27119f) };
            foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1560, 720) })
            {
                Action restore = SetRenderSize(size);
                try
                {
                    yield return AppraisalNativeUiReady();
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size));
                    Assert.That(camera.orthographic, Is.True);
                    Assert.That(camera.orthographicSize, Is.EqualTo(44.25f).Within(.0001f));
                    Assert.That(camera.aspect, Is.EqualTo(4f / 3).Within(.00001f));
                    Assert.That(camera.nearClipPlane, Is.EqualTo(2.5f));
                    Assert.That(camera.farClipPlane, Is.EqualTo(300));
                    Assert.That(Vector3.Distance(camera.transform.position, new Vector3(0, 0, 80)), Is.LessThan(.0001f));
                    for (int item = 0; item < 5; item++)
                    {
                        GameObject target = AppraisalNativeModel(models, 0, item);
                        Assert.That(target.transform.localScale, Is.EqualTo(Vector3.one));
                        Assert.That(Vector3.Distance(target.transform.localPosition, nativePositions[item]), Is.LessThan(.0001f));
                        Vector3 viewport = camera.WorldToViewportPoint(target.transform.position);
                        Assert.That(Vector2.Distance(new Vector2(viewport.x * 800, (1 - viewport.y) * 600), projectedOrigins[item]), Is.LessThan(.03f), "Raw pivots share the independent native camera; no item may be bounds-fitted.");
                        Assert.That(target.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.True);
                    }
                    Assert.That(view.ModelsImage.uvRect, Is.EqualTo(new Rect(0, 0, 1, 1)));
                    Assert.That(view.ModelsImage.rectTransform.sizeDelta, Is.EqualTo(new Vector2(800, 600)));
                    Color32[] modelPixels = AppraisalNativeRead((RenderTexture)view.ModelsImage.texture, "models-overview-" + size.x, write: true);
                    Assert.That(modelPixels.Count(pixel => pixel.a == 0), Is.GreaterThan(modelPixels.Length * 3 / 4));
                    Assert.That(modelPixels.Count(pixel => pixel.a > 16), Is.GreaterThan(100));
                    Color32[] visible = AppraisalNativeCapture(screen, "overview-" + size.x + "x" + size.y);
                    bool before = view.ModelsImage.enabled;
                    Color32[] hidden;
                    try
                    {
                        view.ModelsImage.enabled = false;
                        hidden = AppraisalNativeCapture(screen, "overview-hidden-models-" + size.x + "x" + size.y);
                    }
                    finally
                    {
                        view.ModelsImage.enabled = before;
                    }
                    Assert.That(visible.Where((pixel, index) => !pixel.Equals(hidden[index])).Count(), Is.GreaterThan(100), "Predeclared same-frame hide-models negative: actual cached RT must affect the UI pixels.");
                    foreach (Button target in view.StudyTargets)
                        WorldMapNativeAssertInsideSafeArea((RectTransform)target.transform);
                    Assert.That(screen.Board.gameObject.activeSelf, Is.False);
                    AppraisalNativeAssertArt(screen, "Study cells", @"SubGame\Appraise\Exhibit\ExhibitBk.tga", "3.tga", new Rect(0, 557, 632, 467));
                }
                finally
                {
                    restore();
                }
            }
            // The previous finally restored the real screen size. Its disabled driver must sample the new safe area
            // through the ordinary Advance path before a real pointer position is calculated.
            yield return AppraisalNativeUiReady();
            yield return Pal3MiniGameSoundsFrame(screen);
            yield return AppraisalNativeUiReady();
            yield return Activate(view.StudyTargets[4], "mouse");
            yield return AppraisalNativeUiReady();
            Assert.That(AppraisalNativeSession(screen).State.StudyZoomed, Is.True, "The actual overview click must select study zoom before projection checks.");
            for (int ratio = 0; ratio < 3; ratio++)
            {
                Vector2Int size = new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1560, 720) }[ratio];
                Action restore = SetRenderSize(size);
                try
                {
                    yield return AppraisalNativeUiReady();
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(camera.orthographicSize, Is.GreaterThanOrEqualTo(21f - .0001f));
                    AppraisalZoomAssertProjection(preview, camera, view);
                    AppraisalNativeAssertProjected(camera, Vector3.zero, new Vector2(400, 380));
                    AppraisalNativeAssertArt(screen, "Zoom frame", @"SubGame\Appraise\Exhibit\ExhibitZoom.tga", "2.tga", new Rect(0, 368, 626, 467));
                    AppraisalNativeAssertArt(screen, "Native artwork", @"SubGame\Appraise\Exhibit\Do0.tga", "1.tga", new Rect(627, 738, 116, 25), AppraisalNativeButton(screen, "Begin appraisal").transform);
                    Assert.That(AppraisalNativeButton(screen, "Begin appraisal").GetComponentsInChildren<TMPro.TextMeshProUGUI>(), Is.Empty);
                    screen.Status.ForceMeshUpdate();
                    Assert.That(screen.Status.text, Does.Contain("拖动"));
                    Assert.That(screen.Status.isTextTruncated, Is.False);
                    AppraisalNativeCapture(screen, "study-zoom-item4-" + size.x + "x" + size.y);
                }
                finally
                {
                    restore();
                }
            }
            yield return AppraisalNativeUiReady();
            yield return Pal3MiniGameSoundsFrame(screen);
            yield return AppraisalNativeUiReady();
            yield return Activate(AppraisalNativeButton(screen, "Begin appraisal"), "mouse");
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(AppraisalNativeSession(screen).State.Mode, Is.EqualTo(AppraisalMode.Comparing), "The actual Begin click must enter comparison before projection checks.");
            int correct = new System.Random(913).Next(0, 2);
            for (int ratio = 0; ratio < 3; ratio++)
            {
                Vector2Int size = new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1560, 720) }[ratio];
                Action restore = SetRenderSize(size);
                try
                {
                    yield return AppraisalNativeUiReady();
                    yield return Pal3MiniGameSoundsFrame(screen);
                    Assert.That(camera.orthographicSize, Is.EqualTo(22.5f).Within(.0001f));
                    AppraisalNativeAssertProjected(camera, new Vector3(11, -4, 0), new Vector2(253.33333f, 380));
                    AppraisalNativeAssertProjected(camera, new Vector3(-11, -4, 0), new Vector2(546.66667f, 380));
                    AppraisalNativeAssertArt(screen, "Comparison frame", @"SubGame\Appraise\Do\doingBk.tga", "1.tga", new Rect(0, 89, 625, 467));
                    AppraisalNativeAssertArt(screen, "Timer background", @"SubGame\Appraise\Do\TimeBarbk.tga", "2.tga", new Rect(0, 838, 771, 91));
                    Assert.That(AppraisalNativeButton(screen, "Queue 4").interactable, Is.False);
                    var back = (RectTransform)AppraisalNativeButton(screen, "返回").transform;
                    Vector2 center = RectTransformUtility.WorldToScreenPoint(null, back.TransformPoint(back.rect.center));
                    Assert.That(Screen.safeArea.Contains(center), Is.True);
                    if (size.x > 800)
                        Assert.That(back.anchoredPosition.x, Is.LessThan(-400));
                    AppraisalNativeCapture(screen, "comparison-item4-" + size.x + "x" + size.y);
                    int side = ratio % 2;
                    yield return Activate(AppraisalNativeButton(screen, "Magnifier " + ratio), "mouse");
                    yield return Activate(view.ComparisonTargets[side], "mouse");
                    yield return Pal3MiniGameSoundsFrame(screen);
                    AppraisalNativeAssertVisibleModel(models, side == correct ? 0 : 1, 4);
                    AppraisalNativeAssertUv(models, side == correct ? 0 : 1, 4, screen);
                    Assert.That(camera.orthographicSize, Is.GreaterThanOrEqualTo(21.75f - .0001f));
                    AppraisalZoomAssertProjection(preview, camera, view);
                    AppraisalNativeAssertProjected(camera, Vector3.zero, new Vector2(400, 361.33333f));
                    AppraisalNativeCapture(screen, "magnified-item4-side" + side + "-" + size.x + "x" + size.y);
                    yield return Activate(AppraisalNativeButton(screen, "返回"), "mouse");
                    yield return Pal3MiniGameSoundsFrame(screen);
                }
                finally
                {
                    restore();
                }
            }
            yield return Pal3MiniGameSoundsFrame(screen, 1.001953125f);
            Assert.That(AppraisalNativeSession(screen).State.Second, Is.EqualTo(59));
            Assert.That(AppraisalNativeSession(screen).State.ProgressValue, Is.EqualTo(610));
            yield return AppraisalNativeEnd(screen);
            Assert.That(screen.Status.text, Does.Contain("剩余时间：59").And.Contain("剩余放大镜：0").And.Contain("总分数：80"));
            foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1560, 720) })
            {
                Action restore = SetRenderSize(size);
                try
                {
                    yield return AppraisalNativeUiReady();
                    yield return Pal3MiniGameSoundsFrame(screen);
                    yield return AppraisalNativeUiReady();
                    AppraisalNativeCapture(screen, "result-no-success-" + size.x + "x" + size.y);
                }
                finally
                {
                    restore();
                }
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AppraisalNativeTitleSuccessSuppressesRewardsAndSceneResetRetiresOldModelAndButtonOwners()
        {
            yield return BootAndEnter();
            using var preferences = new ReplayPreferences();
            var menu = Get<MainMenu>();
            Get<GameSettings>().Progress.UnlockMiniGame(TitleMiniGame.Appraisal);
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            Call(menu, "ShowNativeTitleReplays");
            yield return Activate(ButtonFor("古董鉴定"), "pad");
            yield return Activate(ButtonFor("开始游戏"), "pad");
            MiniGameRuntimeHost runtime = menu.TitleReplays.Runtime;
            MiniGameScreen screen = runtime.Current;
            yield return Wait(() => screen.IsReady, "actual title appraisal ready");
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            runtime.Random = new global::Pal3.MiniGames.MiniGameRandom(913); // Controlled side generator before Begin; no answer/result field writes.
            var answers = new System.Random(913);
            var commands = new List<string>();
            screen.Context.PlaySound = commands.Add;
            Assert.That(screen.Context.AppraisalRewardsAllowed, Is.False);
            var inventory = Get<InventoryManager>();
            int money = inventory.GetTotalMoney();
            var items = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            Assert.That(Get<SaveManager>().CanSave(), Is.False);
            yield return AppraisalNativeStart(screen, mouse: true);
            for (int item = 0; item < 5; item++)
            {
                yield return AppraisalNativeAnswer(screen, answers.Next(0, 2));
                yield return AppraisalNativeAck(screen, mouse: true);
            }
            AppraisalState state = AppraisalNativeSession(screen).State;
            Assert.That(state.Success, Is.True);
            Assert.That(state.Score, Is.EqualTo(3200));
            Assert.That(screen.Status.text, Does.Contain("总分数：3200").And.Contain("鉴定成功：5").And.Not.Contain("获得物品"));
            Assert.That(((global::Pal3.MiniGames.MiniGameSandboxState)screen.Context.Economy).Items, Is.Empty, "Title replay suppresses even sandbox reward grants, not only real inventory writes.");
            yield return Activate(AppraisalNativeButton(screen, "Claim appraisal result"), "mouse");
            yield return Wait(() => menu.TitleReplays.Active == null && menu.IsOpen, "completed title appraisal returns to selection");
            Assert.That(View().Title, Is.EqualTo("把臂同游"));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money));
            CollectionAssert.AreEquivalent(items, inventory.GetAllItems());
            Assert.That(Get<SaveManager>().IsTitleReplayActive, Is.False);
            SceneStorageLoad("q01", "yn09a"); // Controlled lifecycle setup, not a replay-world persistence claim.
            using var scope = new Pal3MiniGameSoundScope();
            foreach (bool reset in new[] { false, true })
            {
                MiniGameScreen old = Pal3MiniGameSoundsOpen(false, 913);
                yield return Pal3MiniGameSoundsReady(old);
                yield return AppraisalNativeStart(old);
                yield return AppraisalNativeAnswer(old, new System.Random(913).Next(0, 2));
                yield return AppraisalNativeAck(old);
                Assert.That(AppraisalNativeSession(old).State.SuccessfulMask, Is.EqualTo(1));
                object models = Field(AppraisalNativeSession(old), "_models");
                var preview = (ResourceModelPreview)Field(models, "_preview");
                GameObject modelRoot = preview.Root;
                var oldAction = AppraisalNativeButton(old, "Answer 0").onClick;
                var oldAcknowledgement = AppraisalNativeButton(old, "Answer acknowledgement").onClick;
                var retiredTexture = (RenderTexture)AppraisalNativeView(old).ModelsImage.texture;
                Assert.That(retiredTexture, Is.Not.Null);
                yield return AppraisalNativeEnd(old);
                Assert.That(AppraisalNativeSession(old).State.Mode, Is.EqualTo(AppraisalMode.Result));
                var oldClaim = AppraisalNativeButton(old, "Claim appraisal result").onClick;
                int soundCount = scope.Sounds.Count;
                if (reset)
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                else
                    SceneStorageLoad("q01", "yn09");
                yield return null;
                Assert.That(old.IsOpen, Is.False);
                Assert.That(modelRoot == null, Is.True, "The original loaded preview owner has actually been destroyed.");
                Assert.That(retiredTexture == null || !retiredTexture.IsCreated(), Is.True);
                // Reset legitimately clears economy/globals; compare only effects of the retired callbacks.
                var beforeLateItems = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
                int beforeLateMoney = inventory.GetTotalMoney();
                int beforeLateResult = Get<IUserVariableStore<ushort, int>>().Get(0xFFFD);
                oldAction.Invoke();
                oldAcknowledgement.Invoke();
                oldClaim.Invoke();
                old.Advance(1, new MiniGameInput { Primary = true });
                Assert.That(scope.Sounds.Count, Is.EqualTo(soundCount));
                CollectionAssert.AreEquivalent(beforeLateItems, inventory.GetAllItems());
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(beforeLateMoney));
                Assert.That(Get<IUserVariableStore<ushort, int>>().Get(0xFFFD), Is.EqualTo(beforeLateResult), "Retirement is not claiming the pending successful item's reward.");
                SceneStorageLoad("q01", "yn09a");
                MiniGameScreen replacement = Pal3MiniGameSoundsOpen(false, 914);
                yield return Pal3MiniGameSoundsReady(replacement);
                oldAction.Invoke();
                oldAcknowledgement.Invoke();
                oldClaim.Invoke();
                CollectionAssert.AreEquivalent(beforeLateItems, inventory.GetAllItems());
                Assert.That(Get<IUserVariableStore<ushort, int>>().Get(0xFFFD), Is.EqualTo(beforeLateResult));
                Assert.That(replacement.IsOpen, Is.True);
                Assert.That(AppraisalNativeSession(replacement).State.Mode, Is.EqualTo(AppraisalMode.Study));
                Assert.That(AppraisalNativeSession(replacement).State.CompletedMask, Is.Zero);
                replacement.Dispose();
            }
            AssertQaAudioMuted();
        }

        private static IEnumerator AppraisalNativeMouse(Mouse mouse, Vector2 point, bool pressed)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = pressed ? (ushort)1 : (ushort)0 });
            yield return null;
        }

        private static Vector2 AppraisalNativePoint(Button button) => RectTransformUtility.WorldToScreenPoint(null,
            ((RectTransform)button.transform).TransformPoint(((RectTransform)button.transform).rect.center));

        private static IEnumerator AppraisalNativeAckElapsed(MiniGameScreen screen, int milliseconds)
        {
            object session = AppraisalNativeSession(screen);
            double start = (double)Field(session, "_acknowledgementStarted");
            double now = (double)Field(session, "_uiMilliseconds");
            double target = start + milliseconds + .25; // Interior of an integer-ms bin, never write the clock or readiness.
            Assert.That(target, Is.GreaterThanOrEqualTo(now));
            yield return Pal3MiniGameSoundsFrame(screen, (float)((target - now) / 1000));
            double sampled = Math.Floor((double)Field(session, "_uiMilliseconds")) - start;
            Assert.That(sampled, Is.EqualTo(milliseconds));
        }

        private static void AppraisalNativeAssertProjected(Camera camera, Vector3 world, Vector2 expected)
        {
            Vector3 viewport = camera.WorldToViewportPoint(world);
            Assert.That(Vector2.Distance(new Vector2(viewport.x * 800, (1 - viewport.y) * 600), expected), Is.LessThan(.03f));
        }

        private static void AppraisalNativeAssertArt(MiniGameScreen screen, string imageName, string path, string library, Rect topDown, Transform parent = null)
        {
            Image image = (parent ?? screen.Root).GetComponentsInChildren<Image>(true).Single(item => item.name == imageName);
            string normalized = UiAtlasEntry.Normalize(path);
            Assert.That(image.sprite.name, Is.EqualTo(normalized));
            Assert.That(screen.Art.ContainsAtlasEntry(path), Is.True);
            var entries = (Dictionary<string, UiAtlasEntry>)Field(screen.Art, "_entries");
            Assert.That(entries.TryGetValue(normalized, out UiAtlasEntry entry), Is.True);
            Assert.That(entry.Library, Is.EqualTo(library).IgnoreCase);
            Assert.That(entry.LibraryWidth, Is.EqualTo(1024));
            Assert.That(entry.LibraryHeight, Is.EqualTo(1024));
            Assert.That(new Rect(entry.X, entry.Y, entry.Width, entry.Height), Is.EqualTo(topDown));
            var textures = (IDictionary)Field(screen.Art, "_textures");
            Assert.That(textures.Contains(@"ui\UILib\" + library), Is.True);
            var atlas = (ITexture2D)textures[@"ui\UILib\" + library];
            Assert.That(atlas.Width, Is.EqualTo(1024));
            Assert.That(atlas.Height, Is.EqualTo(1024));
            var expectedPackedRect = new Rect(topDown.x, 1024 - topDown.y - topDown.height, topDown.width, topDown.height);
            if (ReferenceEquals(atlas.NativeObject, image.sprite.texture))
            {
                Assert.That(image.sprite.rect, Is.EqualTo(expectedPackedRect));
                Assert.That(image.sprite.texture.width, Is.EqualTo(1024));
                Assert.That(image.sprite.texture.height, Is.EqualTo(1024));
            }
            else
            {
                var isolated = (HashSet<Texture2D>)Field(screen.Art, "_isolatedTextures");
                Assert.That(isolated.Contains(image.sprite.texture), Is.True,
                    "A non-atlas appraisal sprite texture must come from NativeMenuArt opaque-neighbor isolation.");
                Assert.That(image.sprite.rect, Is.EqualTo(new Rect(0, 0, topDown.width, topDown.height)));
                Assert.That(image.sprite.texture.width, Is.EqualTo((int)topDown.width));
                Assert.That(image.sprite.texture.height, Is.EqualTo((int)topDown.height));
                Assert.That(image.sprite.texture.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
                int w = (int)topDown.width;
                int h = (int)topDown.height;
                int sx = (int)expectedPackedRect.x;
                int sy = (int)expectedPackedRect.y;
                Color32[] isolatedPixels = image.sprite.texture.GetPixels32();
                Assert.That(isolatedPixels.Length, Is.EqualTo(w * h));
                int mismatches = 0;
                if (atlas.NativeObject is Texture2D nativeAtlas && nativeAtlas.isReadable)
                {
                    Color[] sourcePixels = nativeAtlas.GetPixels(sx, sy, w, h);
                    for (int i = 0; i < isolatedPixels.Length; i++)
                    {
                        if (!isolatedPixels[i].Equals((Color32)sourcePixels[i]))
                            mismatches++;
                    }
                }
                else
                {
                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            (float r, float g, float b, float a) pixel = atlas.GetPixel(sx + x, sy + y);
                            if (!isolatedPixels[y * w + x].Equals((Color32)new Color(pixel.r, pixel.g, pixel.b, pixel.a)))
                                mismatches++;
                        }
                    }
                }
                Assert.That(mismatches, Is.Zero, "The isolated appraisal texture must match every pixel of the source atlas crop.");
            }
            Assert.That(image.type, Is.EqualTo(Image.Type.Simple));
            Assert.That(image.color, Is.EqualTo(Color.white), "The native opaque art has not had its alpha stripped by a generic frame helper.");
        }

        private static GameObject AppraisalNativeModel(object models, int identity, int item) =>
            (GameObject)Field(((Array)Field(models, "_models")).GetValue(identity, item), "Object");

        private static void AppraisalNativeAssertVisibleModel(object models, int identity, int item)
        {
            for (int kind = 0; kind < 2; kind++)
            {
                for (int index = 0; index < 5; index++)
                {
                    Assert.That(AppraisalNativeModel(models, kind, index).GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled),
                        Is.EqualTo(kind == identity && index == item));
                }
            }
        }

        private static void AppraisalNativeAssertUv(object models, int identity, int item, MiniGameScreen screen)
        {
            Assert.That(item, Is.EqualTo(4));
            string path = @"SubGame\Appraise\Exhibit\Data\" + (identity == 0 ? "D01.POL" : "J05.POL");
            object loaded = ((Array)Field(models, "_models")).GetValue(identity, item);
            Assert.That(((string)Field(loaded, "Path")).Equals(path, StringComparison.OrdinalIgnoreCase), Is.True);
            byte[] rawBytes = screen.Resources.Catalog.FileSystem.ReadAllBytes("basedata.cpk\\" + path);
            using (var sha = SHA256.Create())
            {
                string expectedHash = identity == 0
                    ? "a05727bae8db1700474ded14bd5f4986957535ea1e068907c8cc425ee283f860"
                    : "c51b29b2d83bbfea5e8cbf59cc90e29df178cdf8a9e09e811e614815bc17fb78";
                Assert.That(BitConverter.ToString(sha.ComputeHash(rawBytes)).Replace("-", "").ToLowerInvariant(), Is.EqualTo(expectedHash));
            }
            PolFile original = screen.Resources.GetGameResourceFile<PolFile>("basedata.cpk\\" + path);
            PolMesh sourceMesh = original.Meshes.Single();
            PolVertexInfo source = sourceMesh.VertexInfo;
            // This released model has one material group. Compare its referenced raw vertices in
            // first-index order; unlike a position-only search this preserves J05's distinct seam UVs.
            int[] sourceIndices = sourceMesh.Textures.Single().GameBoxTriangles.Distinct().ToArray();
            MeshFilter filter = AppraisalNativeModel(models, identity, item).GetComponentsInChildren<MeshFilter>().Single();
            Vector3[] vertices = filter.sharedMesh.vertices;
            Vector2[] uvs = filter.sharedMesh.uv;
            Assert.That(vertices.Length, Is.EqualTo(sourceIndices.Length).And.GreaterThan(0));
            Assert.That(uvs.Length, Is.EqualTo(vertices.Length));
            for (int vertex = 0; vertex < vertices.Length; vertex++)
            {
                var raw = source.GameBoxPositions[sourceIndices[vertex]];
                var uv = source.Uvs[0][sourceIndices[vertex]];
                Assert.That(Vector3.Distance(vertices[vertex], new Vector3(-raw.X / 20, raw.Y / 20, raw.Z / 20)), Is.LessThan(.00001f));
                Assert.That(Vector2.Distance(uvs[vertex], new Vector2(uv.X, uv.Y)), Is.LessThan(.00001f),
                    "Actual bound J05 UVs must not be substituted with the equal-XYZ D01 mesh.");
            }
        }

        private static Color32[] AppraisalNativeRead(RenderTexture target, string name, bool write)
        {
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                if (write && PlayModeTestArtifacts.TryGetOptionalDirectory(out string folder, "AppraisalNative"))
                {
                    File.WriteAllBytes(Path.Combine(folder, name + ".png"), image.EncodeToPNG());
                    File.WriteAllText(Path.Combine(folder, name + ".json"), Newtonsoft.Json.JsonConvert.SerializeObject(new
                    {
                        width = target.width,
                        height = target.height,
                        scope = "Controlled cached model RT or temporary ScreenSpaceCamera UI capture; not a phone/Overlay screenshot",
                        gameOnlyMuted = true,
                    }));
                }
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.Destroy(image);
            }
        }

        private static Color32[] AppraisalNativeCapture(MiniGameScreen screen, string name)
        {
            Canvas canvas = screen.Canvas;
            RenderMode mode = canvas.renderMode;
            Camera beforeCamera = canvas.worldCamera;
            float distance = canvas.planeDistance;
            var layers = canvas.GetComponentsInChildren<Transform>(true).Select(item => (Item: item, Layer: item.gameObject.layer)).ToArray();
            var cameraObject = new GameObject("Controlled appraisal capture camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 1 << 30;
            var target = new RenderTexture(Screen.width, Screen.height, 24);
            try
            {
                foreach (var item in layers)
                    item.Item.gameObject.layer = 30;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 1;
                Canvas.ForceUpdateCanvases();
                RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
                return AppraisalNativeRead(target, name, write: true);
            }
            finally
            {
                canvas.renderMode = mode;
                canvas.worldCamera = beforeCamera;
                canvas.planeDistance = distance;
                foreach (var item in layers)
                    item.Item.gameObject.layer = item.Layer;
                Object.Destroy(cameraObject);
                target.Release();
                Object.Destroy(target);
                Canvas.ForceUpdateCanvases();
            }
        }
    }
}
#endif
