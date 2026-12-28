// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System.Collections;
    using System.Threading;
    using Constants;
    using Input;
    using Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.Controls;
    using UnityEngine.InputSystem.DualShock;
    using UnityEngine.UIElements;

    internal static class StartupNotice
    {
        private const string ProjectNotice =
            "本项目为非官方、非商业的开源复刻项目，仅供学习交流使用。游戏原版素材版权归原著作权人所有，本项目不包含任何原版游戏资源，请自行购买正版游戏并导入游戏数据。\n" +
            "当前复刻版游戏还处于开发测试阶段，" +
            "大部分内容和实现已经完成，但是还有大量的细节和体验需要打磨、修复、优化。" +
            "复刻版实现是免费提供给大家学习使用的，如果你是花钱得到的请帮我问候一下卖给你的奸商的家人们，" +
            "游戏最新的进度和通知请在B站关注UP主<color=#F1D49A>“柒才”</color>获取第一手信息。" +
            "或者加入复刻版<nobr>QQ交流群：<color=#F1D49A>252315306</color>。</nobr>\n" +
            "项目完整源码已在 GitHub 开源，欢迎共建。\n" +
            "<color=#F1D49A><nobr>" + GameConstants.GithubRepoUrl + "</nobr></color>";

        private const string HealthyGaming =
            "抵制不良游戏，拒绝盗版游戏。\n" +
            "注意自我保护，谨防受骗上当。\n" +
            "适度游戏益脑，沉迷游戏伤身。\n" +
            "合理安排时间，享受健康生活。";

        internal static readonly Color BackgroundColor = new Color32(34, 34, 34, 255);

        private static VisualOverlay Background(Transform owner, string name)
        {
            var overlay = VisualOverlay.Create(owner, name, -1);
            overlay.Root.style.backgroundColor = BackgroundColor;
            return overlay;
        }

        internal static IEnumerator Show(Transform owner, CancellationToken cancellation)
        {
            var overlay = Background(owner, "Startup Notice");
            try
            {
                var title = MenuPage.Add(overlay.Root, new GameLabel(), default, "gold");
                var body = MenuPage.Add(overlay.Root, new GameLabel { name = "Notice Text", enableRichText = true }, default);
                body.style.whiteSpace = WhiteSpace.Normal;
                var hint = MenuPage.Add(overlay.Root, new GameLabel("点击屏幕、按空格键或手柄任意键继续"), default, "muted");
                for (int page = 0; page < 2 && !cancellation.IsCancellationRequested; page++)
                {
                    bool first = page == 0;
                    title.text = first ? "用户须知" : "健康游戏忠告";
                    body.text = first ? ProjectNotice : HealthyGaming;
                    body.style.unityTextAlign = first ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
                    overlay.Layout = safe =>
                    {
                        float u = Mathf.Min(safe.width / 39f, safe.height / 25f);
                        float width = Mathf.Min(safe.width * .81f, u * 35);
                        float x = safe.center.x - width / 2;
                        MenuScreen.Place(title, x, safe.center.y - u * 10, width, u * 3);
                        title.style.fontSize = 1.48f * u;
                        title.style.letterSpacing = u * .14f;
                        MenuScreen.Place(body, x, safe.center.y - u * 7, width, 14 * u);
                        body.style.fontSize = u * (first ? .87f : 1.08f);
                        body.style.unityParagraphSpacing = u * (first ? .5f : 1.06f);
                        MenuScreen.Place(hint, safe.x, safe.center.y + 8 * u, safe.width, 2 * u);
                        hint.style.fontSize = u * .69f;
                    };
                    overlay.Resize();
                    do
                    {
                        yield return null;
                    }
                    while (!cancellation.IsCancellationRequested && !Pressed());
                }
            }
            finally
            {
                if (overlay != null)
                    overlay.Close();
            }
        }

        internal static Label Loading(Transform owner)
        {
            var overlay = Background(owner, "Loading");
            var label = MenuPage.Add(overlay.Root, new GameLabel { enableRichText = false }, default, "gold");
            label.style.whiteSpace = WhiteSpace.Normal;
            overlay.Layout = safe =>
            {
                float u = Mathf.Min(safe.width / 39, safe.height / 25);
                MenuScreen.Place(label, safe.x + safe.width * .1f, safe.center.y - 3 * u, safe.width * .8f, 6 * u);
                label.style.fontSize = u * .9f;
            };
            overlay.Resize();
            return label;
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

            foreach (var stick in Joystick.all)
            {
                if (InputManager.JoystickPressed(stick, CommonUsages.Submit))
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
