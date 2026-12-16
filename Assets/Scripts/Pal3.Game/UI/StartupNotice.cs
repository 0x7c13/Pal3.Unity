// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System.Collections;
    using System.Threading;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.InputSystem.DualShock;
    using UnityEngine.UI;

    internal static class StartupNotice
    {
        private const string ProjectNotice =
            "<align=center><size=145%><color=#F1D49A>用户须知：</color></size></align>\n" +
            "本项目为非官方、非商业的开源复刻项目，仅供学习交流使用。游戏原版素材版权归原著作权人所有，本项目不包含任何原版游戏资源，请自行购买正版游戏并导入游戏数据。\n" +
            "当前复刻版游戏还处于开发测试阶段，" +
            "大部分内容和实现已经完成，但是还有大量的细节和体验需要打磨、修复、优化。" +
            "复刻版实现是免费提供给大家学习使用的，如果你是花钱得到的请帮我问候一下卖给你的奸商的家人们，" +
            "游戏最新的进度和通知请在B站关注UP主<color=#F1D49A>“柒才”</color>获取第一手信息。" +
            "或者加入复刻版<nobr>QQ交流群：<color=#F1D49A>252315306</color>。</nobr>\n" +
            "项目完整源码已在 GitHub 开源，欢迎共建。\n" +
            "<color=#F1D49A><nobr>https://github.com/0x7c13/Pal3.Unity</nobr></color>";

        private const string HealthyGaming =
            "抵制不良游戏，拒绝盗版游戏。\n" +
            "注意自我保护，谨防受骗上当。\n" +
            "适度游戏益脑，沉迷游戏伤身。\n" +
            "合理安排时间，享受健康生活。";

        internal static IEnumerator Show(TextMeshProUGUI template, CancellationToken cancellation)
        {
            var background = new GameObject("Startup Notice", typeof(RectTransform), typeof(Image));
            background.layer = template.gameObject.layer;
            var root = (RectTransform)background.transform;
            root.SetParent(template.transform.parent, false);
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = root.offsetMax = Vector2.zero;
            background.GetComponent<Image>().color = new Color32(13, 29, 33, 255);

            try
            {
                var body = CreateLabel(template, root, "Notice Text");
                var hint = CreateLabel(template, root, "Notice Hint");
                hint.color = new Color32(159, 196, 189, 255);
                hint.text = "点击屏幕、按空格键或手柄任意键继续";
                hint.textWrappingMode = TextWrappingModes.NoWrap;

                for (int page = 0; page < 2 && !cancellation.IsCancellationRequested; page++)
                {
                    bool first = page == 0;
                    body.text = first ? ProjectNotice : HealthyGaming;
                    body.alignment = first ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center;
                    body.color = first ? new Color32(235, 239, 227, 255) : new Color32(241, 212, 154, 255);
                    body.textWrappingMode = first ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
                    body.lineSpacing = 14f;
                    body.paragraphSpacing = first ? 42f : 58f;

                    Rect previousSafe = default;
                    Vector2 previousSize = default;
                    do
                    {
                        Rect safe = Screen.safeArea;
                        Vector2 size = root.rect.size;
                        if (size.x > 0f && size.y > 0f && (safe != previousSafe || size != previousSize))
                        {
                            Layout(body, hint, size, safe, first);
                            previousSafe = safe;
                            previousSize = size;
                        }

                        // Always present the new page before sampling another press.
                        yield return null;
                    }
                    while (!cancellation.IsCancellationRequested && !Pressed());
                }
            }
            finally
            {
                if (background != null)
                {
                    background.SetActive(false);
                    Object.Destroy(background);
                }
            }
        }

        private static TextMeshProUGUI CreateLabel(TextMeshProUGUI template, RectTransform parent, string name)
        {
            var label = Object.Instantiate(template, parent, false);
            label.name = name;
            label.fontStyle = FontStyles.Normal;
            label.raycastTarget = false;
            label.enableAutoSizing = true;
            label.fontSizeMin = 1f;
            label.rectTransform.anchorMin = label.rectTransform.anchorMax = Vector2.one * .5f;
            return label;
        }

        private static void Layout(TextMeshProUGUI body, TextMeshProUGUI hint, Vector2 size, Rect safe, bool first)
        {
            Vector2 screen = new(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height));
            if (safe.width <= 0f || safe.height <= 0f)
            {
                safe = new Rect(Vector2.zero, screen);
            }

            Vector2 scale = size / screen;
            Vector2 center = safe.center * scale - size * .5f;
            float height = safe.height * scale.y;
            float width = Mathf.Min(safe.width * scale.x * .86f, height * 1.55f);
            body.rectTransform.sizeDelta = new Vector2(width, height * .78f);
            body.rectTransform.anchoredPosition = center + Vector2.up * (height * .035f);
            // Keep the repository address on one line even in portrait orientation.
            float columns = Mathf.Clamp(24f * width / height, 21f, 36f);
            body.fontSizeMax = first ? width / columns : Mathf.Min(width / 16f, height / 15f);

            hint.rectTransform.sizeDelta = new Vector2(width, height * .08f);
            hint.rectTransform.anchoredPosition = center - Vector2.up * (height * .425f);
            hint.fontSizeMax = Mathf.Min(width / 25f, height / 31f);
        }

        internal static bool Pressed()
        {
            if (Keyboard.current?.spaceKey.wasPressedThisFrame == true ||
                Touchscreen.current?.primaryTouch.press.wasPressedThisFrame == true ||
                Mouse.current is { } mouse && (mouse.leftButton.wasPressedThisFrame ||
                    mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame))
            {
                return true;
            }

            foreach (var pad in Gamepad.all)
            {
                foreach (var control in pad.allControls)
                {
                    // Stick directions are synthetic buttons. A stick click is a separate physical button.
                    if (control is not ButtonControl button || button.parent is StickControl)
                    {
                        continue;
                    }

                    // DualShock and DualSense also report a digital bit before the analog trigger
                    // reaches its press point. Use only the standard leftTrigger/rightTrigger controls.
                    if (pad is DualShockGamepad && button.name is "leftTriggerButton" or "rightTriggerButton")
                    {
                        continue;
                    }

                    if (button.wasPressedThisFrame)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
