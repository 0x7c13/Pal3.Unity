// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Dev;
    using NUnit.Framework;
    using Settings;
    using TMPro;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator SettingsTypographyGalleryAndCornerClose()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            var method = settings.Upscaling;
            var quality = settings.UpscalingQuality;
            float scale = settings.ResolutionScale;
            float speed = settings.CameraRotationSpeed;
            bool battles = settings.IsTurnBasedCombatEnabled;
            bool toon = settings.ToonRendering;
            bool debug = settings.IsDebugInfoEnabled;
            var size = new Vector2Int(1280, 720);
            Action restoreSize = SetRenderSize(size);
            void FieldValue(string name, object value) => typeof(MainMenu).GetField(name, Members).SetValue(menu, value);
            void Category(int index)
            {
                var field = typeof(MainMenu).GetField("_settingsCategory", Members);
                field.SetValue(menu, Enum.ToObject(field.FieldType, index));
                Call(menu, "ShowNativeSettings");
            }
            IEnumerator Shot(string name)
            {
                yield return null;
                var sceneTarget = new RenderTexture(Screen.width, Screen.height, 24);
                try
                {
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(UnityEngine.Camera.main,
                        new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = sceneTarget });
                    Get<RenderingSettingsManager>().Upscaling.Update();
                }
                finally
                {
                    UnityEngine.Object.Destroy(sceneTarget);
                }
                Canvas.ForceUpdateCanvases();
                AssertVisibleControlsFit(View(), name);
                var panel = View().Content.GetComponentsInChildren<RectTransform>().Single(rect => rect.name == "Panel backdrop");
                Assert.That(panel.GetComponentsInChildren<Image>().Single(image => image.name == "Panel fill").sprite,
                    Is.Not.Null, name + ": use the current game's native panel texture.");
                foreach (Button button in View().Selectables.OfType<Button>())
                    Assert.That(((Image)button.targetGraphic).sprite, Is.Not.Null, name + ": " + button.name);
                foreach (var text in View().Content.GetComponentsInChildren<TextMeshProUGUI>())
                {
                    text.ForceMeshUpdate();
                    if (text.name.EndsWith(" label", StringComparison.Ordinal) || text.name.EndsWith(" hint", StringComparison.Ordinal))
                        Assert.That(text.isTextOverflowing, Is.False, name + ": " + text.name);
                }
                // Match overlay resolution and exclude scene geometry. This gallery
                // verifies UI layout rather than the upscaled scene's image quality.
                Capture(View(), "UX-" + name, overlayOnly: true);
            }
            IEnumerator Choice(string prefix, string name)
            {
                View().Selectables.OfType<Button>().Single(button => button.name.StartsWith(prefix + "：", StringComparison.Ordinal)).onClick.Invoke();
                int page = 1;
                while (true)
                {
                    Assert.That(View().Title, Is.EqualTo("游戏设置 - " + prefix));
                    if (prefix == "超分辨率")
                    {
                        var upscaling = Get<RenderingSettingsManager>().Upscaling;
                        Assert.That(View().Content.GetComponentsInChildren<Button>().Any(button => button.name.StartsWith("自动", StringComparison.Ordinal)), Is.False);
                        foreach (UpscalingMethod candidate in UpscalingPolicy.Methods)
                            if (!string.IsNullOrEmpty(upscaling.UnavailableReason(candidate)))
                                Assert.That(View().Content.GetComponentsInChildren<Button>()
                                    .Any(button => button.name == UpscalingPolicy.Label(candidate)), Is.False, candidate.ToString());
                    }
                    yield return Shot(name + "-" + page);
                    Button next = View().Selectables.OfType<Button>().FirstOrDefault(button => button.name == "下一页");
                    if (next == null || !next.interactable)
                        break;
                    next.onClick.Invoke();
                    page++;
                }
                ButtonFor("关闭选项").onClick.Invoke();
            }
            try
            {
                yield return WaitForRenderSize(size);
                settings.Upscaling = UpscalingMethod.Basic;
                settings.UpscalingQuality = UpscalingQuality.Quality;
                settings.ResolutionScale = .75f;
                settings.IsDebugInfoEnabled = false;
                settings.IsTurnBasedCombatEnabled = true;
                settings.ToonRendering = true;
                menu.ShowMenu();
                FieldValue("_settingsEffects", false);
                Category(0);
                yield return Shot("01-Display");
                settings.UpscalingQuality = UpscalingQuality.Custom;
                Call(menu, "ShowNativeSettings");
                yield return Shot("02-Display-Custom");
                FieldValue("_settingsEffects", true);
                Call(menu, "ShowNativeSettings");
                yield return Shot("03-Effects");
                Category(1);
                yield return Shot("04-Audio");
                Category(2);
                yield return Shot("05-Controls");
                yield return Choice("按键提示", "15-Prompts");
                Category(3);
                yield return Shot("06-Game");
                Assert.That(View().Selectables.OfType<Button>().Any(button => button.name.StartsWith("运行信息显示：", StringComparison.Ordinal)), Is.True);
                Assert.That(View().Selectables.OfType<Button>().Any(button => button.name.StartsWith("进阶信息：", StringComparison.Ordinal)), Is.False);
                yield return Choice("原版数据文字版本", "16-Language");
                yield return Choice("运行信息显示", "17-Diagnostics");
                Category(4);
                yield return Shot("08-Data");
                Call(menu, "ShowNativeGameDataSettings");
                yield return Shot("09-Resource-Directory");
                yield return Activate(ButtonFor("关闭选项"), "touch");
                Assert.That(View().Title, Is.EqualTo("游戏设置"));
                FieldValue("_settingsEffects", false);
                Category(0);
                yield return Choice("超分辨率", "10-Methods");
                yield return Choice("清晰度", "11-Quality");
                Assert.That(View().Selectables.OfType<Button>().Any(button => button.name.StartsWith("抗锯齿：", StringComparison.Ordinal)), Is.False);
                yield return Choice("帧率上限", "13-Frame-Rate");
                var upscaling = Get<RenderingSettingsManager>().Upscaling;
                var unavailable = UpscalingPolicy.Methods.FirstOrDefault(candidate =>
                    settings.AllowsUpscalingMethod(candidate) && !string.IsNullOrEmpty(upscaling.UnavailableReason(candidate)));
                if (unavailable != default)
                {
                    settings.Upscaling = unavailable;
                    upscaling.Update();
                    Call(menu, "ShowNativeSettings");
                    Assert.That(View().Selectables.OfType<Button>().Any(button => button.name == "超分辨率：" + UpscalingPolicy.Label(unavailable)), Is.False);
                    Assert.That(View().Selectables.OfType<Button>().Any(button => button.name == "超分辨率：" + UpscalingPolicy.Label(upscaling.EffectiveMethod)), Is.True);
                    Assert.That(settings.Upscaling, Is.EqualTo(unavailable), "A temporary device fallback must preserve the saved preference.");
                }
                settings.Upscaling = UpscalingMethod.STP;
                Get<RenderingSettingsManager>().Upscaling.Update();
                Call(menu, "ShowNativeSettings");
                yield return Shot("14-Display-Temporal");
                settings.CameraRotationSpeed = 1.2f;
                Assert.That(View().Selectables.OfType<Button>().Any(button => button.name is "返回" or "返回标题"), Is.False);
                yield return Activate(ButtonFor("关闭设置"), "mouse");
                Assert.That(PlayerPrefs.GetFloat(nameof(GameSettings.CameraRotationSpeed)), Is.EqualTo(1.2f).Within(.001f));
            }
            finally
            {
                settings.Upscaling = method;
                settings.UpscalingQuality = quality;
                settings.ResolutionScale = scale;
                settings.CameraRotationSpeed = speed;
                settings.IsTurnBasedCombatEnabled = battles;
                settings.ToonRendering = toon;
                settings.IsDebugInfoEnabled = debug;
                settings.SaveSettings();
                menu.HideMenu();
                restoreSize();
            }
        }
    }
}
