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
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Dev;
    using GameSystems.Dialogue;
    using GameSystems.Minimap;
    using GameSystems.MiniGames;
    using MiniGames;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using TMPro;
    using UI;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(600000)]
        public IEnumerator UiLayoutAuditCapturesFieldDialogueAndMiniGameOverlays()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            using var tabs = new LayoutTabScope(menu);
            var dialogue = Get<DialogueManager>();
            var information = (NativeInformationView)Field(Get<InformationManager>(), "_nativeInformation");
            var records = new List<object>();
            IEnumerator Shot(string name)
            {
                yield return null;
                yield return null;
                CaptureAllUiCanvases("Overlay-" + name, records);
            }
            foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
            {
                Action restore = SetRenderSize(size);
                try
                {
                    yield return WaitForRenderSize(size);
                    string suffix = "-" + size.x + "x" + size.y;
                    yield return Shot("Field" + suffix);
                    Get<MinimapManager>().ToggleExpanded();
                    yield return Shot("Minimap" + suffix);
                    Get<MinimapManager>().ToggleExpanded();
                    information.Note("获得紫菁玉蓉膏 × 99，金钱增加 999999 文。请注意背包中的物品数量。");
                    yield return Shot("Note" + suffix);
                    information.ClearNote();
                    information.Head("此处机关需要与同伴配合开启。前往另一侧寻找机关的位置，再返回这里重试。");
                    yield return Shot("Head-message" + suffix);
                    Call(information, "ClearHeadMessages");
                    string actor = Get<Scene.SceneManager>().GetCurrentScene().GetActor(0).Name;
                    foreach (int side in new[] { 0, 1 })
                    {
                        Pal3.Instance.Execute(new DialogueRenderActorAvatarCommand(0, actor + "A", side));
                        Pal3.Instance.Execute(new DialogueRenderTextCommand("这里有很长的一段对白，用来检查两侧立绘、文字的内边距、分页提示和多行显示。无论窗口尺寸如何变化，文字与立绘都应清楚显示。"));
                        yield return Wait(() => ((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha > .95f, "dialogue visible");
                        yield return Wait(() => (bool)Field(dialogue, "_isDialogueRenderingAnimationInProgress"), "dialogue typewriter started");
                        typeof(DialogueManager).GetField("_isSkipDialogueRequested", Members).SetValue(dialogue, true);
                        yield return Wait(() => (int)Field(dialogue, "_visibleCharacterCount") == int.MaxValue, "dialogue fully revealed");
                        var body = (TextMeshProUGUI)Field(dialogue, side == 0 ? "_dialogueTextLeft" : "_dialogueTextRight");
                        Call(dialogue, "RevealAllDialogueText", body, body.text);
                        yield return Shot("Dialogue-" + side + suffix);
                        dialogue.Execute(new ResetGameStateCommand());
                    }
                    Pal3.Instance.Execute(new DialogueAddSelectionsCommand(Enumerable.Range(1, 10)
                        .Select(i => (object)$"第 {i} 项：前往蜀山寻找同伴，然后继续调查地脉的消息。").ToArray()));
                    yield return Shot("Choices" + suffix);
                    var choices = (ScrollRect)Field(dialogue, "_choiceScroll");
                    choices.verticalNormalizedPosition = 0;
                    yield return Shot("Choices-bottom" + suffix);
                    dialogue.Execute(new ResetGameStateCommand());
                    Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("请在时限内作出回应。"));
                    yield return Wait(() => ((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha > .95f &&
                        Field(dialogue, "_timedDialogueIndicator") is RectTransform timer && timer.gameObject.activeSelf, "timed dialogue visible");
                    typeof(DialogueManager).GetField("_isDialogueRenderingAnimationInProgress", Members).SetValue(dialogue, false);
                    yield return null;
                    var timedBody = (TextMeshProUGUI)Field(dialogue, "_dialogueTextDefault");
                    Call(dialogue, "RevealAllDialogueText", timedBody, timedBody.text);
                    yield return Shot("Timed-dialogue" + suffix);
                    dialogue.Execute(new ResetGameStateCommand());
                    menu.OpenNativeGameOverView();
                    yield return Shot("Game-over" + suffix);
                    menu.HideMenu();
                }
                finally { restore(); }
            }
            yield return BootAndEnter();
            var host = Get<MiniGameHost>();
            Action restoreSize = SetRenderSize(new Vector2Int(1280, 720));
            try
            {
                yield return WaitForRenderSize(new Vector2Int(1280, 720));
#if PAL3
                foreach (string game in new[] { "Appraisal", "Ski", "Fly", "Encamp" })
                {
                    host.Current?.Dispose();
                    menu.CloseServiceMenu();
                    Get<State.GameStateManager>().TryGoToState(State.GameState.Gameplay);
                    host.OpenNativeFrame(() =>
                    {
                        switch (game)
                        {
                            case "Appraisal":
                                Pal3.Instance.Execute(new MiniGameStartAppraisalsCommand());
                                break;
                            case "Ski":
                                Pal3.Instance.Execute(new MiniGameStartSkiCommand(0));
                                break;
                            case "Fly":
                                Pal3.Instance.Execute(new MiniGameStartSwatAFlyCommand());
                                break;
                            case "Encamp":
                                Pal3.Instance.Execute(new MiniGameStartEncampCommand(0));
                                break;
                        }
                    });
                    yield return Wait(() => host.Current is { IsReady: true }, game + " ready");
                    yield return Shot(game + "-intro");
                    host.Current.Primary?.Invoke();
                    yield return Shot(game + "-active");
                    host.Current?.Dispose();
                    yield return null;
                }
#elif PAL3A
                Pal3.Instance.Execute(new MiniGameStartFortuneTellingCommand(0, 6));
                yield return Wait(() => host.Current is { IsReady: true }, "fortune ready");
                yield return Shot("Fortune");
                host.Current.Dispose();
                yield return null;
                using var scope = new TitleGhostScope();
                var round = OpenTitleGhost(4);
                yield return ReadyTitleGhost(round);
                yield return Shot("Ghost-editing");
                FinishTitleGhostFixture(round, true);
                yield return TitleGhostFrame(round, global::Pal3.MiniGames.GhostHuntResultFlow.VictoryCameraSeconds);
                yield return Shot("Ghost-victory");
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                yield return Shot("Ghost-result");
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                yield return Shot("Ghost-all-clear");
                host.Current?.Dispose();
#endif
            }
            finally
            {
                host.Current?.Dispose();
                restoreSize();
            }
            string output = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (!string.IsNullOrEmpty(output))
                File.WriteAllText(Path.Combine(output, Constants.GameConstants.AppName + "-overlay-geometry.json"), JsonConvert.SerializeObject(records, Formatting.Indented));
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UiLayoutAuditCapturesSandboxFolderPickerInsideTheViewport()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            using var tabs = new LayoutTabScope(menu);
            var records = new List<object>();
            foreach (var size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
            {
                Action restore = SetRenderSize(size);
                try
                {
                    yield return WaitForRenderSize(size);
                    menu.ShowMenu();
                    Call(menu, "ShowNativeGameDataSettings");
                    Call(menu, "ShowSandboxGameDataFolderPicker");
                    yield return Wait(() => SimpleFileBrowser.FileBrowser.IsOpen, "sandbox picker visible");
                    yield return null;
                    var browser = UnityEngine.Object.FindAnyObjectByType<SimpleFileBrowser.FileBrowser>();
                    var window = (RectTransform)Field(browser, "windowTR");
                    var corners = new Vector3[4];
                    window.GetWorldCorners(corners);
                    foreach (Vector3 corner in corners)
                    {
                        Vector2 point = RectTransformUtility.WorldToScreenPoint(null, corner);
                        Assert.That(point.x, Is.InRange(-1f, Screen.width + 1f), "picker horizontal bounds");
                        Assert.That(point.y, Is.InRange(-1f, Screen.height + 1f), "picker vertical bounds");
                    }
                    CaptureAllUiCanvases("Overlay-Data-folder-picker-" + size.x + "x" + size.y, records);
                }
                finally
                {
                    SimpleFileBrowser.FileBrowser.HideDialog(invokeCancelCallback: true);
                    menu.HideMenu();
                    restore();
                }
            }
            string output = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (!string.IsNullOrEmpty(output))
                File.WriteAllText(Path.Combine(output, Constants.GameConstants.AppName + "-picker-geometry.json"), JsonConvert.SerializeObject(records, Formatting.Indented));
        }

        private static void CaptureAllUiCanvases(string name, List<object> records = null)
        {
            string output = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (records == null && string.IsNullOrEmpty(output))
                return;

            Canvas.ForceUpdateCanvases();
            Canvas[] canvases = UnityEngine.Object.FindObjectsByType<Canvas>()
                .Where(canvas => canvas.isRootCanvas && canvas.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
            // Measure the live overlay layout before temporarily projecting it for PNG capture.
            if (records != null)
            {
                foreach (var label in canvases.SelectMany(canvas => canvas.GetComponentsInChildren<TextMeshProUGUI>()))
                {
                    if (label.canvasRenderer.GetInheritedAlpha() < .01f)
                        continue;
                    label.ForceMeshUpdate();
                    Assert.That(label.isTextOverflowing, Is.False, name + " / " + label.name + ": " + label.text);
                    if (string.IsNullOrEmpty(output))
                        continue;

                    records.Add(new
                    {
                        page = name,
                        label.name,
                        label.text,
                        label.fontSize,
                        label.isTextOverflowing,
                        size = label.rectTransform.rect.size.ToString(),
                        preferred = label.GetPreferredValues().ToString()
                    });
                }
            }
            if (string.IsNullOrEmpty(output))
                return;

            var modes = canvases.Select(canvas => (Canvas: canvas, Camera: canvas.worldCamera, Distance: canvas.planeDistance)).ToArray();
            var layers = canvases.SelectMany(canvas => canvas.GetComponentsInChildren<Transform>(true)).Distinct()
                .Select(transform => (Transform: transform, Layer: transform.gameObject.layer)).ToArray();
            Camera camera = Camera.main;
            Assert.That(camera, Is.Not.Null, "A scene camera is required for overlay captures.");
            int previousMask = camera.cullingMask;
            var target = new RenderTexture(Screen.width, Screen.height, 24);
            RenderTexture previousActive = RenderTexture.active;
            var image = new Texture2D(Screen.width, Screen.height, TextureFormat.RGBA32, false);
            try
            {
                foreach (var layer in layers)
                    layer.Transform.gameObject.layer = 30;
                camera.cullingMask |= 1 << 30;
                foreach (Canvas canvas in canvases)
                {
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = Mathf.Max(1f, camera.nearClipPlane + .1f);
                }
                Canvas.ForceUpdateCanvases();
                UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                    new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target });
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                Directory.CreateDirectory(output);
                File.WriteAllBytes(Path.Combine(output, Constants.GameConstants.AppName + "-" + name + ".png"), image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previousActive;
                foreach (var mode in modes)
                {
                    mode.Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    mode.Canvas.worldCamera = mode.Camera;
                    mode.Canvas.planeDistance = mode.Distance;
                }
                foreach (var layer in layers)
                    layer.Transform.gameObject.layer = layer.Layer;
                camera.cullingMask = previousMask;
                target.Release();
                UnityEngine.Object.Destroy(target);
                UnityEngine.Object.Destroy(image);
                Canvas.ForceUpdateCanvases();
            }
        }
    }
}
