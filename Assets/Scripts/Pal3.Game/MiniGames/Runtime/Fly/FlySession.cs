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

        internal static bool HitEdge(Vector2 position, Vector2 motion) =>
            motion.x > 0 && position.x > FlyPresentationState.EdgeX ||
            motion.x < 0 && position.x <= -FlyPresentationState.EdgeX ||
            motion.y > 0 && position.y >= FlyPresentationState.EdgeY ||
            motion.y < 0 && position.y <= -FlyPresentationState.EdgeY;

        internal static Vector2 ClampToEdges(Vector2 position) => new(
            Mathf.Clamp(position.x, -FlyPresentationState.EdgeX, FlyPresentationState.EdgeX),
            Mathf.Clamp(position.y, -FlyPresentationState.EdgeY, FlyPresentationState.EdgeY));

        internal static Vector2 StepLiveFly(ref Vector2 position, ref Vector2 target, float speed, float delta,
            ref int edges, ref bool gone, Func<Vector2> nextTarget)
        {
            if ((target - position).sqrMagnitude < 4)
                target = nextTarget();
            Vector2 previous = position;
            position = StepFly(position, target, speed * 60 * delta, out bool reached);
            Vector2 motion = position - previous;
            if (reached)
                target = position;
            if (HitEdge(position, motion))
            {
                target = Vector2.zero;
                if (++edges >= 2)
                    gone = true;
                else
                    position = ClampToEdges(position);
            }
            return motion;
        }

        internal static void Open(MiniGameRuntimeHost host) => host.Open("打苍蝇", Initialize);

        private static void Initialize(MiniGameScreen screen)
        {
            IDisposable buzzing = screen.PlayLoop("wa039");
            var _inventory = screen.Context.Economy;
            var _actors = screen.Context.Party;
            int healthCost = HealthCost(_actors.GetCurrentAttributes(0)[0]);
            var view = screen.Own(new FlyPresentation(screen, healthCost));
            int count = screen.Random.Value < .1f ? 3 : 1;
            var flies = new Fly[count];
            for (int index = 0; index < count; index++)
            {
                bool gold = count == 3 && index == 0;
                flies[index] = new Fly
                {
                    Image = view.CreateFly(gold),
                    Speed = (screen.Random.Range(-6, 6) * .1f + .8f) * (gold ? 1.6f : 1) * screen.Options.FlySpeedScale,
                    Reward = gold ? screen.Random.Range(100, 200) : screen.Random.Range(1, 21),
                };
            }
            var swatter = screen.Own(new FlySwatterPresentation(screen));
            int money = 0, killed = 0;
            bool finished = false, settled = false, overflow = false;
            Button abandon = null, primary = null;
            void StopBuzzing()
            {
                buzzing?.Dispose();
                buzzing = null;
            }
            void BeginResult()
            {
                view.BeginResult(killed, money);
                primary.GetComponentInChildren<TMPro.TextMeshProUGUI>().text = "继续";
            }
            void Settle(bool discard = false)
            {
                if (!screen.IsOpen || settled)
                    return;
                StopBuzzing();
                if (!discard && !_inventory.TryApplyInventoryChanges(new System.Collections.Generic.Dictionary<int, long>(), money))
                {
                    overflow = true;
                    abandon.gameObject.SetActive(true);
                    view.SetMessage("金钱已达上限。可选择放弃奖励，或按取消放弃并离开。");
                    return;
                }
                settled = true;
                int health = _actors.GetCurrentAttributes(0)[0];
                _actors.SetAttribute(0, 0, health <= 0 ? 0 : Math.Max(1, health - healthCost));
                view.SetMessage(null);
            }
            void Swat(Vector2 point)
            {
                if (!screen.IsOpen)
                    return;
                if (finished)
                {
                    if (!view.CanConfirm)
                        return;
                    Settle();
                    if (settled)
                        screen.Close();
                    return;
                }
                if (!swatter.Press(point))
                    return;
                screen.Context.PlaySound?.Invoke("wa040");
                foreach (Fly fly in flies)
                {
                    if (fly.Gone || fly.Dead || !FlySwatterState.Hits(point, fly.Position))
                        continue;
                    fly.Dead = true;
                    fly.Speed = .3f;
                    view.MarkDead(fly.Image);
                }
                if (flies.All(fly => fly.Dead || fly.Gone))
                    StopBuzzing();
            }
            screen.Primary = () => Swat(swatter.State.Aim);
            view.Confirm = () => Swat(swatter.State.Aim);
            screen.PointerMoved = point =>
            {
                if (screen.IsOpen && !finished)
                    swatter.MovePointer(point);
            };
            screen.PointerLeft = swatter.LeavePointer;
            screen.Point = Swat;
            screen.Cancel = () =>
            {
                if (!screen.IsOpen)
                    return;
                finished = true;
                swatter.Finish();
                Settle(discard: overflow);
                if (settled)
                    screen.Close();
                else
                    BeginResult();
            };
            primary = screen.Button("挥拍", new Vector2(0, -270), () => screen.Primary());
            screen.Button("离开", new Vector2(220, -270), () => screen.Cancel());
            abandon = screen.Button("放弃奖励并离开", new Vector2(0, -225), () =>
            {
                if (!screen.IsOpen)
                    return;
                Settle(discard: true);
                screen.Close();
            }, 240);
            abandon.gameObject.SetActive(false);
            screen.DirectionButton("◀", new Vector2(-275, -270), Vector2.left);
            screen.DirectionButton("▶", new Vector2(-195, -270), Vector2.right);
            screen.Tick = delta =>
            {
                if (!screen.IsOpen)
                    return;
                view.Advance(delta);
                if (finished)
                    return;
                if (screen.Direction != Vector2.zero)
                {
                    Vector2 aim = swatter.State.Aim + screen.Direction * (280 * delta);
                    swatter.MovePointer(new Vector2(Mathf.Clamp(aim.x, -400, 400), Mathf.Clamp(aim.y, -300, 300)));
                }
                swatter.Advance(delta);
                bool escaped = false;
                foreach (Fly fly in flies)
                {
                    if (fly.Gone)
                        continue;
                    if (fly.Dead)
                    {
                        fly.Position.y -= fly.Speed * 60 * delta;
                        fly.Speed += .01f * 60 * delta;
                        if (fly.Position.y <= FlyPresentationState.DeadY)
                        {
                            fly.Gone = true;
                            money += fly.Reward;
                            killed++;
                        }
                    }
                    else
                    {
                        Vector2 motion = StepLiveFly(ref fly.Position, ref fly.Target, fly.Speed, delta,
                            ref fly.Edges, ref fly.Gone,
                            () => new Vector2(screen.Random.Range(-400f, 400f), screen.Random.Range(-300f, 300f)));
                        escaped |= fly.Gone;
                        if (motion.sqrMagnitude > 0)
                            fly.Image.rectTransform.localRotation = Quaternion.Euler(0, 0, FlyPresentationState.Heading(motion));
                    }
                    fly.Image.rectTransform.anchoredPosition = fly.Position;
                    fly.Image.gameObject.SetActive(!fly.Gone);
                }
                if (escaped && flies.All(fly => fly.Dead || fly.Gone))
                    StopBuzzing();
                if (flies.All(fly => fly.Gone))
                {
                    finished = true;
                    swatter.Finish();
                    BeginResult();
                    Settle();
                }
            };
        }
    }
}
#endif
