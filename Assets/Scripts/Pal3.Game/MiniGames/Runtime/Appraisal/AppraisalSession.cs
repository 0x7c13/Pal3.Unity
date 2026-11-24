// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Linq;
    using System.Text.RegularExpressions;
    using Core.DataReader.Pol;
    using ResourceBrowser;
    using UnityEngine;
    using UnityEngine.UI;

    internal static class AppraisalSession
    {
        private static readonly int[] TrueItems = { 6025, 6021, 6023, 6010, 6001 };
        private static readonly int[] Rewards = { 6301, 6302, 6303, 6304, 6305 };

        internal static void Open(MiniGameRuntimeHost host) => host.Open("古董鉴定", Initialize);

        private static void Initialize(MiniGameScreen screen)
        {
            var _inventory = screen.Context.Economy;
            screen.Context.AppraisalResult?.Invoke(0);
            var models = screen.Own(new Exhibits(screen));
            var items = screen.Resources.GetGameItemInfos();
            string text = screen.Resources.ReadBaseDataText(@"SubGame\Appraise\Exhibit\Appraise.dft");
            string[] hints = Enumerable.Range(0, 5).Select(index => Regex.Match(text, $@"Diffent{index}\s*\$([^&]+)&").Groups[1].Value).ToArray();
            int study = 0, current = 0, correctSide = 0, selected = 0, mask = 0;
            int phase = 0; // study, comparison, correct-answer acknowledgement, final result
            float remaining = screen.Options.AppraisalSeconds, yaw = 145, pitch = 20, zoom = 1;
            bool success = false, settled = false, overflow = false;
            var first = MiniGameScreen.Rect("Left exhibit", screen.Board, new Vector2(350, 285), new Vector2(-185, 10)).gameObject.AddComponent<RawImage>();
            var second = MiniGameScreen.Rect("Right exhibit", screen.Board, new Vector2(350, 285), new Vector2(185, 10)).gameObject.AddComponent<RawImage>();
            first.raycastTarget = second.raycastTarget = false;
            var instruction = screen.Label("", screen.Board, new Vector2(720, 65), new Vector2(0, -145), 18);
            Button left = null, right = null, next = null, start = null, abandon = null;
            string Model(int item) => $@"SubGame\Appraise\Exhibit\Data\{items[item].ModelName}.POL";
            void Load(string a, string b)
            {
                yaw = 145;
                pitch = 20;
                zoom = 1;
                models.Load(a, b);
            }
            void Study()
            {
                phase = 0;
                second.gameObject.SetActive(false);
                first.rectTransform.anchoredPosition = new Vector2(0, 10);
                screen.Status.text = items[TrueItems[study]].Name + " · 真品观摩 · 确认开始，Tab / 手柄 X 换件";
                instruction.text = hints[study];
                Load(Model(TrueItems[study]), null);
            }
            void Compare()
            {
                if (phase == 0)
                    screen.Context.AppraisalStarted?.Invoke();
                phase = 1;
                selected = 0;
                correctSide = screen.Random.Range(0, 2);
                string real = Model(TrueItems[current]), fake = Model(Rewards[current]);
                Load(correctSide == 0 ? real : fake, correctSide == 1 ? real : fake);
                first.rectTransform.anchoredPosition = new Vector2(-185, 10);
                second.gameObject.SetActive(true);
                instruction.text = "找出真品：点击左右答案；1 / 2 或手柄肩键选边，确认作答。";
                left.gameObject.SetActive(true);
                right.gameObject.SetActive(true);
                next.gameObject.SetActive(false);
                start.gameObject.SetActive(false);
            }
            void Settle(bool discard = false)
            {
                if (settled)
                    return;
                var changes = Enumerable.Range(0, 5).Where(index => !discard && (mask & (1 << index)) != 0)
                    .ToDictionary(index => Rewards[index], _ => 1L);
                if (!_inventory.TryApplyInventoryChanges(changes))
                {
                    overflow = true;
                    abandon.gameObject.SetActive(true);
                    instruction.text = "赝品持有已达上限。可选择放弃奖励，或按取消放弃并继续。";
                    return;
                }
                settled = true;
                screen.Context.AppraisalResult?.Invoke(success ? 1 : -1);
                foreach (int item in changes.Keys)
                    _inventory.NotifyItemGranted(item, 1);
            }
            void Finish(bool won)
            {
                success = won;
                phase = 3;
                screen.Status.text = won ? "全部鉴定正确" : "鉴定结束";
                instruction.text = "答对的古董将获得对应赝品。按确认领取并继续。";
                left.gameObject.SetActive(false);
                right.gameObject.SetActive(false);
                next.gameObject.SetActive(true);
                next.GetComponentInChildren<TMPro.TextMeshProUGUI>().text = "领取并继续";
                start.gameObject.SetActive(false);
            }
            void Answer(int side)
            {
                if (phase != 1)
                    return;
                if (side != correctSide)
                {
                    Finish(false);
                    instruction.text = "鉴定有误。" + hints[current] + "\n按确认领取已答对的赝品并继续。";
                    return;
                }
                mask |= 1 << current;
                phase = 2;
                screen.Status.text = "鉴定正确 · " + items[TrueItems[current]].Name;
                instruction.text = "按确认继续下一件。";
                left.gameObject.SetActive(false);
                right.gameObject.SetActive(false);
                next.gameObject.SetActive(true);
                next.GetComponentInChildren<TMPro.TextMeshProUGUI>().text = "下一件";
            }
            left = screen.Button("左为真 · 1", new Vector2(-235, -210), () => Answer(0), 180);
            right = screen.Button("右为真 · 2", new Vector2(235, -210), () => Answer(1), 180);
            next = screen.Button("下一件真品", new Vector2(0, -210), () =>
            {
                if (phase == 0)
                {
                    study = (study + 1) % 5;
                    Study();
                }
                else
                    screen.Primary();
            }, 180);
            start = screen.Button("开始鉴定", new Vector2(235, -210), Compare, 180);
            left.gameObject.SetActive(false);
            right.gameObject.SetActive(false);
            screen.Primary = () =>
            {
                if (phase == 0)
                {
                    Compare();
                }
                else if (phase == 1)
                {
                    if (screen.Input.LeftHeld)
                        selected = 0;
                    if (screen.Input.RightHeld)
                        selected = 1;
                    Answer(selected);
                }
                else if (phase == 2)
                {
                    if (++current == 5)
                        Finish(true);
                    else
                        Compare();
                }
                else
                {
                    Settle();
                    if (settled)
                        screen.Close();
                }
            };
            screen.Cancel = () =>
            {
                if (phase == 3 && overflow)
                {
                    Settle(discard: true);
                    screen.Close();
                }
                else if (phase == 3)
                    screen.Primary();
                else
                    Finish(false);
            };
            abandon = screen.Button("放弃奖励并继续", new Vector2(235, -210), () =>
            {
                Settle(discard: true);
                screen.Close();
            }, 220);
            abandon.gameObject.SetActive(false);
            screen.Button("放大", new Vector2(-235, -266), () => zoom = Mathf.Clamp(zoom * .85f, .4f, 2), 100);
            screen.Button("缩小", new Vector2(-115, -266), () => zoom = Mathf.Clamp(zoom / .85f, .4f, 2), 100);
            screen.DirectionButton("↶", new Vector2(15, -266), Vector2.left);
            screen.DirectionButton("↷", new Vector2(90, -266), Vector2.right);
            screen.DirectionButton("↑", new Vector2(165, -266), Vector2.up);
            screen.DirectionButton("↓", new Vector2(240, -266), Vector2.down);
            screen.Tick = delta =>
            {
                yaw += screen.Direction.x * 80 * delta;
                pitch = Mathf.Clamp(pitch + screen.Direction.y * 80 * delta, -85, 85);
                models.Render(first, second, yaw, pitch, zoom);
                if (phase == 0 && (screen.Input.Alternate))
                {
                    study = (study + 1) % 5;
                    Study();
                }
                if (phase != 1)
                    return;
                remaining = Math.Max(0, remaining - delta);
                if (screen.Input.Previous)
                    selected = 0;
                if (screen.Input.Next)
                    selected = 1;
                screen.Status.text = $"{current + 1}/5 · {items[TrueItems[current]].Name} · 剩余 {Mathf.CeilToInt(remaining)} 秒 · 已选{(selected == 0 ? "左" : "右")}";
                if (remaining <= 0)
                    Finish(false);
            };
            Study();
        }

        private sealed class Exhibits : IDisposable
        {
            private readonly MiniGameScreen _screen;
            private readonly ResourceCatalog _catalog;
            private readonly ResourceModelPreview[] _models = new ResourceModelPreview[2];
            private readonly float[] _distances = new float[2];
            private readonly Vector3[] _centers = new Vector3[2];

            internal Exhibits(MiniGameScreen screen)
            {
                _screen = screen;
                _catalog = screen.Resources.Catalog;
            }

            internal void Load(params string[] paths)
            {
                for (int index = 0; index < 2; index++)
                {
                    _models[index]?.Dispose();
                    _models[index] = null;
                    if (paths[index] == null)
                        continue;
                    var model = _models[index] = new ResourceModelPreview(_catalog, false);
                    string path = "basedata.cpk\\" + paths[index];
                    GameObject exhibit = model.CreateObject(paths[index]);
                    model.AddPolyModel(exhibit, path, _screen.Resources.GetGameResourceFile<PolFile>(path));
                    model.Frame();
                    model.HideFromRuntimeCameras();
                    model.GetCamera(out Vector3 position, out _centers[index], out _);
                    _distances[index] = Vector3.Distance(position, _centers[index]);
                }
            }

            internal void Render(RawImage first, RawImage second, float yaw, float pitch, float zoom)
            {
                for (int index = 0; index < 2; index++)
                {
                    if (_models[index] == null)
                        continue;
                    _models[index].SetCamera(_centers[index] + Quaternion.Euler(pitch, yaw, 0) * Vector3.back * (_distances[index] * zoom), _centers[index], 40);
                    (index == 0 ? first : second).texture = _models[index].RenderIsolated(480, 360, UI.NativeMenus.NativeMenuSkin.PanelColor);
                }
            }

            public void Dispose()
            {
                foreach (ResourceModelPreview model in _models)
                    model?.Dispose();

            }
        }

    }
}
#endif
