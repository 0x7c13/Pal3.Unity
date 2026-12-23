// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using Scene.Details;
    using TMPro;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialoguePortraitsKeepTheSameSourceWidthAndMirrorAcrossSides()
        {
            yield return BootAndEnter();
            var dialogue = Get<DialogueManager>();
            var canvas = (CanvasGroup)Field(dialogue, "_dialogueCanvasGroup");
            var root = (RectTransform)canvas.transform;
            var scene = Get<global::Pal3.Game.Scene.SceneManager>().GetCurrentScene();
#if PAL3
            int secondActorId = 3;
#elif PAL3A
            int secondActorId = 1;
#endif
            foreach (var size in new[] { new Vector2Int(1600, 900), new Vector2Int(1024, 768), new Vector2Int(432, 936) })
            {
                Action restore = SetRenderSize(size);
                try
                {
                    yield return WaitForRenderSize(size);
                    float sourceWidth = 0f;
                    foreach (int actorId in new[] { 0, secondActorId })
                    {
                        string actor = scene.GetActor(actorId).Name;
                        Bounds leftBounds = default;
                        for (int side = 0; side < 2; side++)
                        {
                            Pal3.Instance.Execute(new DialogueRenderActorAvatarCommand(actorId, actor + "A", side));
                            const string firstPage = "景天：\n这是需要自动折行的第一行对白，换到另一边的立绘也要留出足够的空间。\n第二行正文在窄屏下仍然应该完整显示，不能丢失末尾的文字。";
                            Pal3.Instance.Execute(new DialogueRenderTextCommand(firstPage + "\n下一页。"));
                            yield return Wait(() => canvas.alpha >= 1f, "portrait dialogue is fully visible");
                            Canvas.ForceUpdateCanvases();

                            var portrait = (Image)Field(dialogue, side == 0 ? "_avatarImageLeft" : "_avatarImageRight");
                            Assert.That(portrait.sprite, Is.Not.Null, actor);
                            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(root, portrait.rectTransform);
                            Assert.That(bounds.size.y, Is.GreaterThan(0f));
                            Rect crop = portrait.sprite.rect;
                            Assert.That(bounds.size.x / bounds.size.y, Is.EqualTo(crop.width / crop.height).Within(.001f));
                            float canvasWidth = bounds.size.x / crop.width * portrait.sprite.texture.width;
                            if (actorId == 0 && side == 0)
                            {
                                sourceWidth = canvasWidth;
                            }

                            Assert.That(canvasWidth, Is.EqualTo(sourceWidth).Within(.02f), $"Source width at {size}, actor {actor}, side {side}");
                            var text = (TextMeshProUGUI)Field(dialogue, "_layoutText");
                            Assert.That(Field(dialogue, "_pageText"), Is.EqualTo(firstPage));
                            float preferredHeight = text.GetPreferredValues(text.text, text.rectTransform.rect.width, 0f).y;
                            Assert.That(preferredHeight, Is.LessThanOrEqualTo(text.rectTransform.rect.height + 1f),
                                $"Wrapped dialogue at {size}, actor {actor}, side {side}");
                            Bounds textBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(root, text.rectTransform);
                            Assert.That(bounds.Intersects(textBounds), Is.False, "The portrait must leave the text column clear.");

                            if (side == 0)
                            {
                                leftBounds = bounds;
                            }
                            else
                            {
                                Assert.That(bounds.size.x, Is.EqualTo(leftBounds.size.x).Within(.02f));
                                Assert.That(bounds.size.y, Is.EqualTo(leftBounds.size.y).Within(.02f));
                                Assert.That(bounds.min.y, Is.EqualTo(leftBounds.min.y).Within(.02f));
                                Assert.That(bounds.min.x - root.rect.xMin, Is.EqualTo(root.rect.xMax - leftBounds.max.x).Within(.02f));
                            }

                            dialogue.Execute(new ResetGameStateCommand());
                        }
                    }
                }
                finally
                {
                    dialogue.Execute(new ResetGameStateCommand());
                    restore();
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueReflowsAfterThePortraitTextureIsReleased()
        {
            yield return BootAndEnter();
            var dialogue = Get<DialogueManager>();
            var scene = Get<global::Pal3.Game.Scene.SceneManager>().GetCurrentScene();
            var canvas = (CanvasGroup)Field(dialogue, "_dialogueCanvasGroup");
            string actor = scene.GetActor(0).Name;
            Pal3.Instance.Execute(new DialogueRenderActorAvatarCommand(0, actor + "A", 0));
            Pal3.Instance.Execute(new DialogueRenderTextCommand("对白窗口重新排版。"));
            yield return Wait(() => canvas.alpha >= 1f, "portrait dialogue is fully visible");

            var portrait = (Image)Field(dialogue, "_avatarImageLeft");
            var texture = new Texture2D(16, 32);
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, 16f, 32f), Vector2.zero);
            try
            {
                portrait.sprite = sprite;
                UnityEngine.Object.Destroy(texture);
                yield return null;

                Assert.That(sprite != null, Is.True, "The cropped Sprite outlives its cached texture.");
                Assert.That(sprite.texture == null, Is.True);
                var text = (TextMeshProUGUI)Field(dialogue, "_layoutText");
                Call(dialogue, "SetDialoguePage", text, "对白窗口重新排版。");
                Assert.That(portrait.rectTransform.rect.size, Is.EqualTo(Vector2.zero));
                Assert.That(text.rectTransform.rect.width, Is.GreaterThan(0f));
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                UnityEngine.Object.Destroy(sprite);
            }
        }

        private static readonly ScenePackTarget DialoguePlugin = ScenePackTarget.FromDirectory("base-dialogue");

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialoguePluginKeepsPortraitWidthsAndReflows()
        {
            yield return BootAndEnter();
            var settings = Get<global::Pal3.Game.Settings.GameSettings>();
            bool enabled = settings.ToonSceneDetails;
            ScenePackStore.Current.SetEnabled(DialoguePlugin, true);
            try
            {
                settings.ToonSceneDetails = true;
                yield return DialoguePortraitsKeepTheSameSourceWidthAndMirrorAcrossSides();
                yield return DialogueReflowsAfterThePortraitTextureIsReleased();
                Assert.That((bool)Field(Get<DialogueManager>(), "_usesOriginalStyle"), Is.True);
            }
            finally
            {
                settings.ToonSceneDetails = enabled;
            }
        }

        private static bool IsDrawn(RectTransform frame) => frame != null && frame.gameObject.activeInHierarchy &&
            Array.Exists(frame.GetComponentsInChildren<Graphic>(), graphic => graphic.color.a > 0f &&
                graphic.TryGetComponent(out CanvasRenderer canvasRenderer) &&
                canvasRenderer.materialCount > 0 && canvasRenderer.absoluteDepth >= 0);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialoguePluginSwitchesStylesWithoutARestart()
        {
            yield return BootAndEnter();
            var dialogue = Get<DialogueManager>();
            var settings = Get<global::Pal3.Game.Settings.GameSettings>();
            var store = ScenePackStore.Current;
            var canvas = (CanvasGroup)Field(dialogue, "_dialogueCanvasGroup");
            string actor = Get<global::Pal3.Game.Scene.SceneManager>().GetCurrentScene().GetActor(0).Name;
            bool enabled = settings.ToonSceneDetails;
            try
            {
                settings.ToonSceneDetails = true;
                var steps = new (Action Change, bool Original)[]
                {
                    (() => { }, true),
                    (() => store.SetEnabled(DialoguePlugin, false), false),
                    (() => store.SetEnabled(DialoguePlugin, true), true),
                    (() => settings.ToonSceneDetails = false, false),
                    (() => settings.ToonSceneDetails = true, true)
                };
                foreach (var (change, original) in steps)
                {
                    change();
                    Pal3.Instance.Execute(new DialogueRenderActorAvatarCommand(0, actor + "A", 0));
                    Pal3.Instance.Execute(new DialogueRenderTextCommand("景天：\n切换插件后，下一段对话使用对应的样式。"));
                    yield return Wait(() => canvas.alpha >= 1f, "dialogue is fully visible");
                    Canvas.ForceUpdateCanvases();
                    yield return null;

                    var frame = (RectTransform)Field(dialogue, "_originalFrame");
                    Assert.That(frame != null && frame.gameObject.activeInHierarchy, Is.EqualTo(original));
                    Assert.That(IsDrawn(frame), Is.EqualTo(original), "The frame must reach the canvas.");
                    var background = (Image)Field(dialogue, "_dialogueBackgroundImage");
                    Assert.That(background.sprite == null, Is.EqualTo(original));
                    Assert.That(background.color.a > 0f, Is.EqualTo(!original));
                    Assert.That(((TextMeshProUGUI)Field(dialogue, "_layoutText")).enableAutoSizing, Is.EqualTo(!original));

                    // A visible window keeps its style until it closes.
                    bool active = settings.ToonSceneDetails;
                    settings.ToonSceneDetails = !active;
                    yield return null;
                    Assert.That(background.sprite == null, Is.EqualTo(original));
                    settings.ToonSceneDetails = active;

                    dialogue.Execute(new ResetGameStateCommand());
                    Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "好的", "再想想" }));
                    yield return null;
                    var choices = (RectTransform)Field(dialogue, "_originalChoiceFrame");
                    Assert.That(choices != null && choices.gameObject.activeInHierarchy, Is.EqualTo(original));
                    Canvas.ForceUpdateCanvases();
                    Assert.That(IsDrawn(choices), Is.EqualTo(original), "The choice frame must reach the canvas.");
                    if (!original)
                    {
                        Assert.That(Field(Field(dialogue, "_dialogueSkin"), "_nativeButton") as Sprite != null, Is.True,
                            "The default choices keep the button art from the game data.");
                    }
                    dialogue.Execute(new ResetGameStateCommand());
                }
            }
            finally
            {
                store.SetEnabled(DialoguePlugin, true);
                settings.ToonSceneDetails = enabled;
                dialogue.Execute(new ResetGameStateCommand());
            }
        }
    }
}
