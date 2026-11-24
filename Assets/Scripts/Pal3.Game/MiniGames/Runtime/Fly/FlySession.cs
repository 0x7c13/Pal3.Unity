// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Linq;
    using UnityEngine;
    using UnityEngine.UI;

    internal static class FlySession
    {
        private sealed class Fly
        {
            internal RawImage Image;
            internal Vector2 Position;
            internal Vector2 Target;
            internal float Speed;
            internal int Edges;
            internal int Reward;
            internal bool Dead;
            internal bool Gone;
        }

        internal static int HealthCost(int health) => health <= 0 ? 0 : Math.Max(1, health / 100);

        internal static Vector2 StepFly(Vector2 position, Vector2 target, float distance, out bool reached)
        {
            reached = Math.Abs(target.x - position.x) <= distance || Math.Abs(target.y - position.y) <= distance;
            return new Vector2(Mathf.MoveTowards(position.x, target.x, distance), Mathf.MoveTowards(position.y, target.y, distance));
        }

        internal static void Open(MiniGameRuntimeHost host) => host.Open("打苍蝇", Initialize);

        private static void Initialize(MiniGameScreen screen)
        {
            var _inventory = screen.Context.Economy;
            var _actors = screen.Context.Party;
            int healthCost = HealthCost(_actors.GetCurrentAttributes(0)[0]);
            screen.Status.text = $"点击苍蝇，或移动准星后确认挥拍。结束消耗精 {healthCost}。";
            int count = screen.Random.Value < .1f ? 3 : 1;
            var flies = new Fly[count];
            var deadTexture = screen.Picture(@"SubGame\KillFlyer\FlyerDie.tga", screen.Board, new Vector2(32, 32), Vector2.zero);
            deadTexture.gameObject.SetActive(false);
            for (int index = 0; index < count; index++)
            {
                bool gold = count == 3 && index == 0;
                flies[index] = new Fly
                {
                    Image = screen.Picture(gold ? @"SubGame\KillFlyer\Flyer_gold.tga" : @"SubGame\KillFlyer\Flyer_nor.tga",
                        screen.Board, new Vector2(32, 32), Vector2.zero),
                    Speed = (screen.Random.Range(-6, 6) * .1f + .8f) * (gold ? 1.6f : 1) * screen.Options.FlySpeedScale,
                    Reward = gold ? screen.Random.Range(100, 200) : screen.Random.Range(1, 21),
                };
            }
            var crosshair = screen.Label("＋", screen.Board, new Vector2(55, 55), Vector2.zero, 40);
            Vector2 aim = Vector2.zero;
            int money = 0, killed = 0;
            bool finished = false, settled = false, overflow = false;
            Button abandon = null;
            float cooldown = 0;
            void Settle(bool discard = false)
            {
                if (settled)
                    return;
                if (!discard && !_inventory.TryApplyInventoryChanges(new System.Collections.Generic.Dictionary<int, long>(), money))
                {
                    overflow = true;
                    abandon.gameObject.SetActive(true);
                    screen.Status.text = "金钱已达上限。可选择放弃奖励，或按取消放弃并离开。";
                    return;
                }
                settled = true;
                int health = _actors.GetCurrentAttributes(0)[0];
                _actors.SetAttribute(0, 0, health <= 0 ? 0 : Math.Max(1, health - healthCost));
                screen.Status.text = $"击落 {killed} 只苍蝇，获得 {money} 文，精减少 {healthCost}。";
            }
            void Swat(Vector2 point)
            {
                if (finished)
                {
                    Settle();
                    if (settled)
                        screen.Close();
                    return;
                }
                if (cooldown > 0)
                    return;
                aim = point;
                cooldown = .18f;
                foreach (Fly fly in flies)
                {
                    if (fly.Gone || fly.Dead || Math.Abs(fly.Position.x - point.x) > 38.5f || Math.Abs(fly.Position.y - point.y) > 38.5f)
                        continue;
                    fly.Dead = true;
                    fly.Speed = .3f;
                    fly.Image.texture = deadTexture.texture;
                }
            }
            screen.Primary = () => Swat(aim);
            screen.Point = Swat;
            screen.Cancel = () =>
            {
                finished = true;
                Settle(discard: overflow);
                if (settled)
                    screen.Close();
            };
            screen.Button("挥拍", new Vector2(0, -225), () => screen.Primary());
            screen.Button("离开", new Vector2(220, -225), () => screen.Cancel());
            abandon = screen.Button("放弃奖励并离开", new Vector2(0, -270), () =>
            {
                Settle(discard: true);
                screen.Close();
            }, 240);
            abandon.gameObject.SetActive(false);
            screen.DirectionButton("◀", new Vector2(-275, -225), Vector2.left);
            screen.DirectionButton("▶", new Vector2(-195, -225), Vector2.right);
            screen.Tick = delta =>
            {
                if (finished)
                    return;
                aim += screen.Direction * (280 * delta);
                aim = new Vector2(Mathf.Clamp(aim.x, -360, 360), Mathf.Clamp(aim.y, -160, 160));
                crosshair.rectTransform.anchoredPosition = aim;
                cooldown -= delta;
                foreach (Fly fly in flies)
                {
                    if (fly.Gone)
                        continue;
                    if (fly.Dead)
                    {
                        fly.Position.y -= fly.Speed * 60 * delta;
                        fly.Speed += .01f * 60 * delta;
                        if (fly.Position.y <= -160)
                        {
                            fly.Gone = true;
                            money += fly.Reward;
                            killed++;
                        }
                    }
                    else
                    {
                        if ((fly.Target - fly.Position).sqrMagnitude < 4)
                            fly.Target = new Vector2(screen.Random.Range(-375f, 375f), screen.Random.Range(-175f, 175f));
                        fly.Position = StepFly(fly.Position, fly.Target, fly.Speed * 60 * delta, out bool reached);
                        if (reached)
                            fly.Target = fly.Position;
                        if (Math.Abs(fly.Position.x) >= 352 || Math.Abs(fly.Position.y) >= 152)
                        {
                            fly.Target = Vector2.zero;
                            if (++fly.Edges >= 2)
                                fly.Gone = true;
                        }
                    }
                    fly.Image.rectTransform.anchoredPosition = fly.Position;
                    fly.Image.gameObject.SetActive(!fly.Gone);
                }
                if (flies.All(fly => fly.Gone))
                {
                    finished = true;
                    Settle();
                }
            };
        }
    }
}
#endif
