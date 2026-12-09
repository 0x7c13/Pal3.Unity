// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.DataReader;
    using Core.DataReader.Sce;
    using Data;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using Script;
    using Script.Patcher;
    using Settings;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;
    using CameraManager = global::Pal3.Game.Camera.CameraManager;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator Pal3CompassTutorialQ01ScriptsPatchToTopLeftAndCaptureDialogue()
        {
            yield return BootAndEnter();
            SceneStorageLoad("q01", "q01");

            var settings = Get<GameSettings>();
            float previousMusic = settings.MusicVolume;
            float previousSfx = settings.SfxVolume;
            var camera = Get<CameraManager>();
            var scriptManager = Get<ScriptManager>();
            var dialogue = Get<DialogueManager>();
            var stateManager = Get<GameStateManager>();
            var sceFile = (SceFile)Field(scriptManager, "_currentSceFile");
            var parser = Get<ISceCommandParser>();
            var patcher = (IPalScriptPatcher)Field(scriptManager, "_scriptPatcher");
            int codepage = Get<GameResourceProvider>().Codepage;

            DialogueRenderTextCommand ParseCommandAtOffset(uint scriptId, long expectedOffset, out SceScriptBlock block)
            {
                Assert.That(sceFile.ScriptBlocks.TryGetValue(scriptId, out block), Is.True,
                    $"Expected q01.sce script block {scriptId}.");
                using var reader = new SafeBinaryReader(block.ScriptData);
                while (reader.Position < reader.Length)
                {
                    long offset = reader.Position;
                    ICommand parsed = parser.ParseNextCommand(reader, codepage, out _);
                    if (offset == expectedOffset)
                    {
                        Assert.That(parsed, Is.InstanceOf<DialogueRenderTextCommand>(),
                            $"Expected DialogueRenderTextCommand at script {scriptId} offset {expectedOffset}.");
                        return (DialogueRenderTextCommand)parsed;
                    }
                }

                Assert.Fail($"Offset {expectedOffset} not reached in q01.sce script {scriptId}.");
                return null;
            }

            try
            {
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                if (camera.IsScreenFadedOut)
                    yield return camera.FadeForRest(fadeIn: true, out _);

                DialogueRenderTextCommand rawXiaoSi = ParseCommandAtOffset(1285, 80, out SceScriptBlock xiaoSiBlock);
                Assert.That(rawXiaoSi.DialogueText, Does.Contain("\\i左下角\\r").And.Contain("\\i“司南”\\r"));
                Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, xiaoSiBlock.Id, xiaoSiBlock.Description,
                    80, codepage, rawXiaoSi, out ICommand patchedXiaoSiCmd, "q01.sce"), Is.True);
                var patchedXiaoSi = (DialogueRenderTextCommand)patchedXiaoSiCmd;
                Assert.That(patchedXiaoSi.DialogueText,
                    Is.EqualTo("小四：\\n看见没？\\i左上角\\r那东西叫作\\i“司南”\\r，只要点一下，就能看到地图，认清方向了。"));

                DialogueRenderTextCommand rawRen = ParseCommandAtOffset(1318, 828, out SceScriptBlock renBlock);
                Assert.That(rawRen.DialogueText, Does.Contain("左下角那东西叫“司南”"));
                Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, renBlock.Id, renBlock.Description,
                    828, codepage, rawRen, out ICommand patchedRenCmd, "q01.sce"), Is.True);
                var patchedRen = (DialogueRenderTextCommand)patchedRenCmd;
                Assert.That(patchedRen.DialogueText,
                    Is.EqualTo("任从容：\\n地图是行走江湖所必备的东西！有了它，你在野外迷了路也不要紧。看见没？左上角那东西叫“司南”，只要点一下，就能看到地图，认清方向了，这可是救人命的好东西。"));

                // Adjacent q01 scripts must remain untouched or preserve existing welcome patch.
                DialogueRenderTextCommand rawTao = ParseCommandAtOffset(1224, 80, out SceScriptBlock taoBlock);
                Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, taoBlock.Id, taoBlock.Description,
                    80, codepage, rawTao, out ICommand unpatchedTaoCmd, "q01.sce"), Is.False);
                Assert.That(unpatchedTaoCmd, Is.SameAs(rawTao));

                DialogueRenderTextCommand rawWelcome = ParseCommandAtOffset(1284, 56, out SceScriptBlock welcomeBlock);
                Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, welcomeBlock.Id, welcomeBlock.Description,
                    56, codepage, rawWelcome, out ICommand patchedWelcomeCmd, "q01.sce"), Is.True);
                Assert.That(((DialogueRenderTextCommand)patchedWelcomeCmd).DialogueText, Does.Contain("柒才"));

                var textUi = (TextMeshProUGUI)Field(dialogue, "_dialogueTextDefault");
                var canvas = (CanvasGroup)Field(dialogue, "_dialogueCanvasGroup");

                IEnumerator ShowVerifyAndCaptureDialogue(DialogueRenderTextCommand command, string speakerPrefix, string capturePrefix)
                {
                    dialogue.Execute(new ResetGameStateCommand());
                    Pal3.Instance.Execute(command);
                    yield return Wait(() => canvas.alpha > 0.95f && textUi.isActiveAndEnabled &&
                        (bool)Field(dialogue, "_isDialogueRenderingAnimationInProgress"),
                        $"dialogue typing started for {capturePrefix}");
                    Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                    yield return Wait(() => !(bool)Field(dialogue, "_isDialogueRenderingAnimationInProgress") &&
                        textUi.textInfo.characterCount > 0 &&
                        textUi.maxVisibleCharacters >= textUi.textInfo.characterCount,
                        $"full patched text revealed for {capturePrefix}");
                    string rendered = textUi.GetParsedText();
                    Assert.That(rendered, Does.StartWith(speakerPrefix));
                    Assert.That(rendered, Does.Contain("左上角").And.Contain("司南").And.Not.Contain("左下角"));

                    string captures = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
                    if (!Application.isBatchMode && !string.IsNullOrEmpty(captures))
                    {
                        foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1600, 900) })
                        {
                            Action restoreSize = SetRenderSize(size);
                            try
                            {
                                yield return WaitForRenderSize(size);
                                Canvas.ForceUpdateCanvases();
                                yield return new WaitForEndOfFrame();
                                Assert.That(canvas.alpha, Is.GreaterThan(0.95f));
                                Texture2D frame = ScreenCapture.CaptureScreenshotAsTexture();
                                try
                                {
                                    System.IO.Directory.CreateDirectory(captures);
                                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(captures,
                                        $"{Constants.GameConstants.AppName}-{capturePrefix}-{size.x}x{size.y}.png"), frame.EncodeToPNG());
                                }
                                finally
                                {
                                    UnityEngine.Object.Destroy(frame);
                                }
                            }
                            finally
                            {
                                restoreSize();
                            }
                        }
                    }

                    dialogue.Execute(new ResetGameStateCommand());
                }

                yield return ShowVerifyAndCaptureDialogue(patchedXiaoSi, "小四：", "F21-compass-tutorial-xiaosi-1285");
                yield return ShowVerifyAndCaptureDialogue(patchedRen, "任从容：", "F21-compass-tutorial-rencongrong-1318");
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                settings.MusicVolume = previousMusic;
                settings.SfxVolume = previousSfx;
                SceneStorageLoad("q01", "b");
                stateManager.TryGoToState(GameState.Gameplay);
            }
        }
    }
}

#endif
