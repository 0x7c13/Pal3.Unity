// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Constants;
    using UnityEngine;

    internal static class SkiSession
    {
        private const float NativeRate = 46.68f;
        private const float BaseSpeed = 10.86f * NativeRate / 20;
        private const float MaximumSpeed = 28.86f * NativeRate / 20;

        internal static void Open(MiniGameRuntimeHost host, uint endCallback = 0) => host.Open("滑雪 · 冰风谷", screen => Initialize(screen, endCallback));

        private static void Initialize(MiniGameScreen screen, uint endCallback)
        {
            var _inventory = screen.Context.Economy;
            float baseSpeed = BaseSpeed * screen.Options.SkiSpeedScale;
            float maximumSpeed = MaximumSpeed * screen.Options.SkiSpeedScale;
            var stage = screen.Own(new MiniGameModelStage(screen));
            var route = new SkiRoute(screen.Resources.ReadBaseDataText("Skee_path.ASE"));
            stage.AddPol(@"basedata.cpk\SubGame\Skee\SkeeScene\Scene\m22-6.POL");
            var skier = stage.AddCharacter("101", "h02", @"basedata.cpk\SubGame\Skee\Weapon\J13.POL");
            float height = MiniGameModelStage.Bounds(skier.Root).size.y;
            var obstacles = new GameObject[6];
            var obstacleDistances = new float[6];
            for (int index = 0; index < obstacles.Length; index++)
            {
                obstacles[index] = stage.AddPol($@"basedata.cpk\SubGame\Skee\SkeeScene\Obstruct\obstruct{index}.POL");
                int node = (index + 1) * ((route.Points.Length - 6 * 260) / 6) + 300;
                obstacleDistances[index] = route.Distances[node];
                obstacles[index].transform.position = route.Points[node];
            }
            int[] treasures = { 6019, 6029, 6017 };
            var items = screen.Resources.GetGameItemInfos();
            var treasureModels = new GameObject[3];
            var treasureDistances = new float[3];
            for (int index = 0; index < treasures.Length; index++)
            {
                treasureModels[index] = stage.AddPol(FileConstants.GetGameItemModelFileVirtualPath(items[treasures[index]].ModelName));
                int node = screen.Random.Range(100, route.Points.Length);
                treasureDistances[index] = route.Distances[node];
                treasureModels[index].transform.position = route.Points[node] + Vector3.up * (height * 4 / 3);
            }
            GameObject ball = stage.AddPol(@"basedata.cpk\SubGame\Skee\SkeeScene\Ball\Ball.POL");
            float ballRadius = MiniGameModelStage.Bounds(ball).extents.magnitude;
            MiniGameModelStage.SetVisible(ball, false);
            float distance = 0, speed = baseSpeed, time = screen.Options.SkiSeconds, jump = 0, jumpSpeed = 6 * NativeRate / 20;
            float tumble = 0, ballDistance = -1, ballWait = 0;
            bool descending = false, ballStarted = false, finished = false, won = false, settled = false, overflow = false;
            var collected = new HashSet<int>();
            var passedObstacles = new HashSet<int>();
            UnityEngine.UI.Button abandon = null;
            void Finish(bool success)
            {
                if (finished)
                    return;
                finished = true;
                won = success;
                skier.SetAction("h01");
                int score = won ? (int)time * 30 + collected.Count * 100 : 0;
                screen.Status.text = (won ? "滑雪成功" : "滑雪结束") + $" · 得分 {score}";
                screen.Label(won && collected.Count > 0 ? "获得：" + string.Join("、", collected.Select(id => items[id].Name)) : "未获得古董",
                    screen.Board, new Vector2(700, 80), new Vector2(0, -110));
            }
            void Leave(bool discard = false)
            {
                if (!finished)
                {
                    Finish(false);
                    return;
                }
                if (settled)
                    return;
                var rewards = (won && !discard ? collected : Enumerable.Empty<int>()).ToDictionary(id => id, _ => 1L);
                if (!_inventory.TryApplyInventoryChanges(rewards))
                {
                    overflow = true;
                    abandon.gameObject.SetActive(true);
                    screen.Status.text = "古董持有已满，可选择放弃奖励，或按取消放弃并继续。";
                    return;
                }
                settled = true;
                foreach (int item in rewards.Keys)
                    _inventory.NotifyItemGranted(item, 1);
                screen.Close(callback: endCallback);
            }
            void Jump()
            {
                if (finished)
                {
                    Leave();
                    return;
                }
                if (tumble > 0 || jump > 0)
                    return;
                jumpSpeed = 6 * NativeRate / 20;
                descending = false;
                jump = .001f;
                skier.SetAction("h05");
            }
            void Accelerate()
            {
                if (ballStarted && !finished && tumble <= 0 && jump <= 0)
                    speed = Math.Min(maximumSpeed, speed + .2f * NativeRate / 20);
            }
            screen.Primary = Jump;
            screen.Point = _ => Accelerate();
            screen.Cancel = () => Leave(discard: overflow);
            screen.Button("跳跃 · 空格 / A", new Vector2(-205, -225), Jump, 240);
            screen.Button("加速 · E / X", new Vector2(85, -225), Accelerate, 240);
            screen.Button("结束", new Vector2(300, -225), () => Leave(discard: overflow), 110);
            abandon = screen.Button("放弃奖励并继续", new Vector2(0, -270), () => Leave(discard: true), 240);
            abandon.gameObject.SetActive(false);
            void Render(float delta)
            {
                Vector3 ground = route.Sample(distance);
                Vector3 forward = (route.Sample(Math.Min(route.Length, distance + 4)) - ground).normalized;
                if (forward.sqrMagnitude < .1f)
                    forward = Vector3.forward;
                skier.Root.transform.position = ground + Vector3.up * jump;
                skier.Root.transform.rotation = Quaternion.LookRotation(forward);
                skier.Sample(delta);
                Vector3 target = ground + Vector3.up * 10;
                stage.Render(target - forward * 27 + Vector3.up * 22, target, 45);
            }
            screen.Tick = delta =>
            {
                if (finished)
                {
                    Render(delta);
                    return;
                }
                if (screen.Input.Secondary)
                    Jump();
                if (screen.Input.Next || screen.Input.Alternate)
                    Accelerate();
                float remaining = delta;
                while (remaining > 0 && !finished)
                {
                    float step = Math.Min(remaining, 1f / 120);
                    remaining -= step;
                    time = Math.Max(0, time - step);
                    if (tumble > 0)
                    {
                        tumble -= step;
                        speed = Mathf.MoveTowards(speed, 0, .12f * NativeRate * NativeRate / 20 * step);
                        if (tumble <= 0)
                        {
                            skier.SetAction("h02");
                        }
                    }
                    else if (speed < baseSpeed)
                        speed = Mathf.MoveTowards(speed, baseSpeed, .12f * NativeRate * NativeRate / 20 * step);
                    if (jump > 0)
                    {
                        jump += (descending ? -1 : 1) * jumpSpeed * step;
                        if (!descending && jump >= height * 4 / 3)
                            descending = true;
                        if (descending)
                            jumpSpeed += .03f * NativeRate * NativeRate / 20 * step;
                        if (jump <= 0)
                        {
                            jump = 0;
                            skier.SetAction("h02");
                        }
                    }
                    distance = Math.Min(route.Length, distance + speed * step);
                    Vector3 position = route.Sample(distance) + Vector3.up * jump;
                    var body = new Bounds(position + Vector3.up * height / 2, new Vector3(height * .4f, height, height * .4f));
                    for (int index = 0; index < obstacles.Length; index++)
                    {
                        if (passedObstacles.Contains(index) || Math.Abs(obstacleDistances[index] - distance) > height * 3)
                            continue;
                        if (body.Intersects(MiniGameModelStage.Bounds(obstacles[index])))
                        {
                            passedObstacles.Add(index);
                            tumble = speed / (.12f * NativeRate * NativeRate / 20);
                            jump = 0;
                            skier.SetAction("h06");
                        }
                    }
                    for (int index = 0; index < treasures.Length; index++)
                    {
                        if (!collected.Contains(treasures[index]) && Math.Abs(treasureDistances[index] - distance) < height * 3 &&
                            body.Intersects(MiniGameModelStage.Bounds(treasureModels[index])))
                        {
                            collected.Add(treasures[index]);
                            MiniGameModelStage.SetVisible(treasureModels[index], false);
                        }
                    }
                    if (!ballStarted && distance >= route.Length / 2)
                    {
                        ballStarted = true;
                        ballWait = screen.Options.SkiBallDelay;
                        ballDistance = distance;
                    }
                    if (ballStarted)
                    {
                        ballWait -= step;
                        if (ballWait <= 0)
                        {
                            MiniGameModelStage.SetVisible(ball, true);
                            ballDistance += baseSpeed * screen.Options.SkiBallSpeedScale * step;
                            ball.transform.position = route.Sample(ballDistance);
                            ball.transform.Rotate(Vector3.right, 16 * NativeRate * step);
                            if (distance - ballDistance < ballRadius)
                                Finish(false);
                        }
                    }
                    if (!finished && distance >= route.Length)
                        Finish(true);
                    else if (!finished && time <= 0)
                        Finish(false);
                }
                if (!finished)
                    screen.Status.text = $"剩余 {Mathf.CeilToInt(time)} 秒 · 路程 {distance / route.Length:P0} · 古董 {collected.Count}/3" +
                        (ballStarted ? " · 雪球追来，连续加速！" : " · 看准障碍起跳");
                Render(delta);
            };
            screen.Status.text = "看准障碍跳跃；后半段雪球追来时连续加速。";
            Render(0);
        }
    }
}
#endif
