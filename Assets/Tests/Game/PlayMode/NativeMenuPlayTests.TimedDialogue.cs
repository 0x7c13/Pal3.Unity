// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Reflection;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator TimedDialogueShowsRemainingTimeAndExpiryWithoutLeakingIntoOrdinaryDialogue()
        {
            yield return BootAndEnter();
            var dialogue = Get<DialogueManager>();
            var canvas = (CanvasGroup)Field(dialogue, "_dialogueCanvasGroup");
            Pal3.Instance.Execute(new DialogueRenderTextCommand("普通对白没有时限提示。"));
            yield return Wait(() => canvas.alpha > .95f, "ordinary dialogue appears");
            Assert.That(Field(dialogue, "_timedDialogueIndicator") is not RectTransform ordinaryTimer || !ordinaryTimer.gameObject.activeSelf, Is.True);
            dialogue.Execute(new ResetGameStateCommand());

            Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("请及时回应。"));
            yield return Wait(() => Field(dialogue, "_timedDialogueIndicator") is RectTransform indicator && indicator.gameObject.activeSelf,
                "timed dialogue indicator appears");
            var timer = (RectTransform)Field(dialogue, "_timedDialogueIndicator");
            var progress = (Image)Field(dialogue, "_timedDialogueProgress");
            var label = (TextMeshProUGUI)Field(dialogue, "_timedDialogueLabel");
            Assert.That(progress.sprite.name, Is.EqualTo(@"ui\scene\timep.tga"));
            Assert.That(timer.GetComponentInChildren<Image>().sprite.name, Is.EqualTo(@"ui\scene\timebk.tga"));
            Assert.That(timer.GetComponentInChildren<Image>().sprite.rect.size, Is.EqualTo(new Vector2(134, 32)));
            Assert.That(progress.sprite.rect.size, Is.EqualTo(new Vector2(122, 11)));
            AssertTimedDialogueVisiblePixelProgress(progress);
            Assert.That(label.text, Does.StartWith("限时 "));
            Assert.That(progress.raycastTarget, Is.False);
            Assert.That(label.raycastTarget, Is.False);
            float firstProgress = progress.fillAmount;
            string firstLabel = label.text;
            yield return new WaitForSecondsRealtime(1.2f);
            Assert.That(progress.fillAmount, Is.GreaterThan(firstProgress + .2f));
            Assert.That(label.text, Is.Not.EqualTo(firstLabel));
            AssertTimedDialogueFooterFits(dialogue);

            yield return Wait(() => canvas.alpha < .01f, "four seconds naturally close the dialogue without input");
            Assert.That(((CanvasGroup)Field(dialogue, "_nativeDialogueBackground")).alpha, Is.EqualTo(1));
            Assert.That(dialogue.PlayerReactedInTimeForLimitTimeDialogue(), Is.False);
            Assert.That(timer.gameObject.activeSelf, Is.False);

            Pal3.Instance.Execute(new DialogueRenderTextCommand("下一段普通对白。"));
            yield return Wait(() => canvas.alpha > .95f, "next ordinary dialogue appears");
            Assert.That(timer.gameObject.activeSelf, Is.False);
            dialogue.Execute(new ResetGameStateCommand());

            Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("新的限时回应。"));
            yield return Wait(() => timer.gameObject.activeSelf, "new timed dialogue starts");
            Assert.That(label.text, Does.StartWith("限时 "));
            Assert.That(progress.fillAmount, Is.LessThan(.25f));
            dialogue.Execute(new ResetGameStateCommand());
            Assert.That(timer.gameObject.activeSelf, Is.False, "reset clears a live timer immediately");
            Pal3.Instance.Execute(new DialogueRenderTextCommand("重置后的普通对白。"));
            yield return Wait(() => canvas.alpha > .95f, "ordinary dialogue after reset appears");
            Assert.That(timer.gameObject.activeSelf, Is.False);
            dialogue.Execute(new ResetGameStateCommand());
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TimedDialogueIndicatorUsesTheSameDeadlineAsTheResponse()
        {
            yield return BootAndEnter();
            var dialogue = Get<DialogueManager>();
            Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("请及时回应。"));
            yield return Wait(() => Field(dialogue, "_timedDialogueIndicator") is RectTransform timer && timer.gameObject.activeSelf,
                "timed dialogue indicator appears");
            var label = (TextMeshProUGUI)Field(dialogue, "_timedDialogueLabel");
            double elapsed = (double)Field(dialogue, "_reactionElapsed");
            dialogue.Update((float)(4 - elapsed));
#if PAL3
            Assert.That(label.text, Is.EqualTo("限时 1秒"));
#elif PAL3A
            Assert.That(label.text, Is.EqualTo("已超时"));
#endif
            dialogue.Update(.001f);
            Assert.That(label.text, Is.EqualTo("已超时"));
            dialogue.Execute(new ResetGameStateCommand());
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TimedDialogueFooterStaysBelowTheBodyAtFourNativeScreenSizes()
        {
            yield return BootAndEnter();
            var dialogue = Get<DialogueManager>();
            foreach (var size in new[] { new Vector2Int(800, 600), new Vector2Int(1600, 900), new Vector2Int(1024, 768), new Vector2Int(432, 936) })
            {
                Action restore = SetRenderSize(size);
                try
                {
                    yield return WaitForRenderSize(size);
                    foreach (int side in new[] { -1, 0, 1 })
                    {
                        if (side >= 0)
                        {
#if PAL3
                            int actorId = side == 0 ? 0 : 3;
#elif PAL3A
                            int actorId = side == 0 ? 0 : 1;
#endif
                            string actor = Get<global::Pal3.Game.Scene.SceneManager>().GetCurrentScene().GetActor(actorId).Name;
                            Pal3.Instance.Execute(new DialogueRenderActorAvatarCommand(actorId, actor + "A", side));
                        }
                        Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("限时回应：\\n请在时限内回应，时间进度与对白分开显示。"));
                        yield return Wait(() => Field(dialogue, "_timedDialogueIndicator") is RectTransform timer && timer.gameObject.activeSelf,
                            "timed footer laid out");
                        Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                        yield return Wait(() => !(bool)Field(dialogue, "_isDialogueRenderingAnimationInProgress"), "dialogue body revealed");
                        Canvas.ForceUpdateCanvases();
                        AssertTimedDialogueFooterFits(dialogue);
                        if (side >= 0)
                        {
                            var portrait = (Image)Field(dialogue, side == 0 ? "_avatarImageLeft" : "_avatarImageRight");
                            Assert.That(portrait.sprite, Is.Not.Null, "Use the game's real actor portrait rather than a synthetic placeholder.");
                            Assert.That(Field(dialogue, "_layoutText"), Is.SameAs(Field(dialogue, side == 0 ? "_dialogueTextLeft" : "_dialogueTextRight")));
                            var root = (RectTransform)((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).transform;
                            Bounds timerBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(root, (RectTransform)Field(dialogue, "_timedDialogueIndicator"));
                            Bounds portraitBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(root, portrait.rectTransform);
                            bool overlap = timerBounds.min.x < portraitBounds.max.x && timerBounds.max.x > portraitBounds.min.x &&
                                timerBounds.min.y < portraitBounds.max.y && timerBounds.max.y > portraitBounds.min.y;
                            Assert.That(overlap, Is.False, "The footer must not cover the real left/right portrait.");
                        }
                        string captures = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
                        if (!Application.isBatchMode && !string.IsNullOrEmpty(captures))
                        {
                            yield return new WaitForEndOfFrame();
                            Texture2D frame = ScreenCapture.CaptureScreenshotAsTexture();
                            try
                            {
                                Directory.CreateDirectory(captures);
                                File.WriteAllBytes(Path.Combine(captures, $"{Constants.GameConstants.AppName}-F90-timed-dialogue-{size.x}x{size.y}-side{side}.png"), frame.EncodeToPNG());
                            }
                            finally
                            {
                                UnityEngine.Object.Destroy(frame);
                            }
                        }
                        dialogue.Execute(new ResetGameStateCommand());
                    }
                }
                finally
                {
                    dialogue.Execute(new ResetGameStateCommand());
                    restore();
                }
            }
        }

        private static void AssertTimedDialogueVisiblePixelProgress(Image progress)
        {
            float originalFill = progress.fillAmount;
            try
            {
                Color32[] pixels = progress.sprite.texture.GetPixels32();
                int fullWidth = TimedDialogueVisibleColumns(progress, pixels, 1);
                Assert.That(fullWidth, Is.EqualTo(122), "The native fill rect must contain actual visible pixels all the way across.");
                foreach (float fraction in new[] { .25f, .5f, .75f })
                {
                    int visibleWidth = TimedDialogueVisibleColumns(progress, pixels, fraction);
                    Assert.That(visibleWidth / (float)fullWidth, Is.EqualTo(fraction).Within(.02f),
                        "Real alpha pixels clipped by the generated Image mesh must keep advancing throughout the four-second interval.");
                }
            }
            finally
            {
                progress.fillAmount = originalFill;
            }
        }

        private static int TimedDialogueVisibleColumns(Image progress, Color32[] pixels, float fraction)
        {
            progress.fillAmount = fraction;
            using var mesh = new VertexHelper();
            MethodInfo populate = typeof(Image).GetMethod("OnPopulateMesh", BindingFlags.NonPublic | BindingFlags.Instance,
                binder: null, types: new[] { typeof(VertexHelper) }, modifiers: null);
            populate.Invoke(progress, new object[] { mesh });
            float endU = 0;
            for (int index = 0; index < mesh.currentVertCount; index++)
            {
                UIVertex vertex = default;
                mesh.PopulateUIVertex(ref vertex, index);
                endU = Mathf.Max(endU, vertex.uv0.x);
            }
            Rect region = progress.sprite.rect;
            int textureWidth = progress.sprite.texture.width;
            int endX = Mathf.Min((int)region.xMax, Mathf.FloorToInt(endU * textureWidth + .001f));
            int columns = 0;
            for (int x = (int)region.xMin; x < endX; x++)
            {
                for (int y = (int)region.yMin; y < (int)region.yMax; y++)
                {
                    if (pixels[y * textureWidth + x].a <= 64)
                        continue;
                    columns++;
                    break;
                }
            }
            return columns;
        }

        private static void AssertTimedDialogueFooterFits(DialogueManager dialogue)
        {
            var root = (RectTransform)((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).transform;
            var timer = (RectTransform)Field(dialogue, "_timedDialogueIndicator");
            var text = (TextMeshProUGUI)Field(dialogue, "_layoutText");
            var label = (TextMeshProUGUI)Field(dialogue, "_timedDialogueLabel");
            Bounds timerBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(root, timer);
            Bounds textBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(root, text.rectTransform);
            Assert.That(timerBounds.max.y, Is.LessThanOrEqualTo(textBounds.min.y), "The timer must not cover the body text.");
            Assert.That(timerBounds.min.x, Is.GreaterThanOrEqualTo(textBounds.min.x));
            Assert.That(timerBounds.max.x, Is.LessThanOrEqualTo(textBounds.max.x));
            var corners = new Vector3[4];
            timer.GetWorldCorners(corners);
            Assert.That(corners[0].y, Is.GreaterThanOrEqualTo(Screen.safeArea.yMin));
            Assert.That(corners[2].y, Is.LessThanOrEqualTo(Screen.safeArea.yMax));
            Assert.That(label.GetPreferredValues(label.text).x, Is.LessThanOrEqualTo(label.rectTransform.rect.width), "The time label must remain fully readable.");
        }
    }
}
