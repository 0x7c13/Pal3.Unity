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

    internal static class EncampSession
    {
        internal static int RecoveryPercent(float angle)
        {
            angle = Mathf.Repeat(angle, 360);
            return angle <= 180 ? 0 : angle <= 270 ? 30 : angle <= 318.6f ? 50 : angle <= 354.2f ? 75 : angle <= 359 ? 100 : 0;
        }

        internal static string ApplyResult(global::Pal3.MiniGames.IMiniGameParty _actors, int[] portraits, int percent)
        {
            int[] actors = _actors.Members;
            int same = portraits.Length == 4 && portraits.All(actor => actor == portraits[0]) && actors.Contains(portraits[0]) ? portraits[0] : -1;
            foreach (int actor in actors)
            {
                if (actor == same && actor is 0 or 4)
                {
                    for (int attribute = 0; attribute < 3; attribute++)
                        _actors.SetAttribute(actor, attribute, _actors.GetMaximumAttributes(actor)[attribute]);
                }
                else
                {
                    int maximum = _actors.GetMaximumAttributes(actor)[0];
                    int healing = maximum * percent / 100;
                    int current = _actors.GetCurrentAttributes(actor)[0];
                    _actors.SetAttribute(actor, 0, (int)Math.Min(maximum, (long)current + healing * (actor == same ? 2L : 1L)));
                }
            }
            if (same is >= 1 and <= 3)
                _actors.AddFavor(same, 10);
            return $"全队恢复精 {percent}%" + (same is 0 or 4 ? $"\n{_actors.GetName(same)}的精、气、神全部恢复" :
                same >= 0 ? $"\n{_actors.GetName(same)}额外恢复精，好感 +10" : "");
        }

        internal static void Open(MiniGameRuntimeHost host, int direction) => host.Open("四方象枢 · " + new[] { "东", "西", "南", "北" }[Math.Clamp(direction, 0, 3)], Initialize);

        private static void Initialize(MiniGameScreen screen)
        {
            var _actors = screen.Context.Party;
            screen.Status.text = "停下星轮，积蓄天地灵气。四张相同头像另有恢复或好感奖励。";
            // Remove power-of-two padding and rotate the pointer about its ring, not the texture center.
            RawImage wheel = screen.Picture(@"SubGame\Encampment\TurnTable.tga", screen.Board, new Vector2(260, 256.25f), new Vector2(0, 20));
            wheel.uvRect = new Rect(0, 0, 416f / 512, 410f / 512);
            RawImage pointer = screen.Picture(@"SubGame\Encampment\Pointer.tga", screen.Board, new Vector2(28.125f, 84.375f), new Vector2(0, 20));
            pointer.uvRect = new Rect(1f / 64, 57f / 256, 45f / 64, 135f / 256);
            pointer.rectTransform.pivot = new Vector2(22f / 45, 38f / 135);
            int[] members = _actors.Members;
            if (members.Length == 0)
                throw new InvalidOperationException("Encampment requires a party member.");
            var portraits = new int[4];
            var images = new RawImage[5];
            for (int actor = 0; actor < 5; actor++)
            {
                images[actor] = screen.Picture($@"SubGame\Encampment\head{actor}.tga", screen.Board, new Vector2(55, 65), Vector2.zero);
                images[actor].gameObject.SetActive(false);
            }
            var slots = Enumerable.Range(0, 4).Select(index =>
            {
                var image = MiniGameScreen.Rect("Portrait" + index, screen.Board, new Vector2(55, 65), new Vector2(-120 + index * 80, -125))
                    .gameObject.AddComponent<RawImage>();
                image.raycastTarget = false;
                return image;
            }).ToArray();
            void Shuffle()
            {
                for (int slot = 0; slot < 4; slot++)
                {
                    portraits[slot] = members[screen.Random.Range(0, members.Length)];
                    slots[slot].texture = images[portraits[slot]].texture;
                }
            }
            Shuffle();
            float speed = 0, angle = 0, shuffleTime = 0;
            bool stopping = false, finished = false;
            Button stop = screen.Button("停轮 · 确认", new Vector2(0, -225), () => screen.Primary());
            screen.Primary = () =>
            {
                if (finished)
                    screen.Close();
                else
                    stopping = true;
            };
            screen.Point = _ => screen.Primary();
            screen.Cancel = () => { if (finished) screen.Close(); };
            screen.Tick = delta =>
            {
                if (finished)
                    return;
                // Native 36.6 Hz acceleration and angular speed, integrated in bounded steps.
                float remaining = delta * screen.Options.EncampSpeedScale;
                while (remaining > 0)
                {
                    float step = Math.Min(remaining, 1f / 120);
                    remaining -= step;
                    speed = Mathf.Clamp(speed + (stopping ? -1 : 1) * .08f * 36.6f * step, 0, 5);
                    angle = Mathf.Repeat(angle + speed * 36.6f * step, 360);
                }
                pointer.rectTransform.localRotation = Quaternion.Euler(0, 0, angle);
                shuffleTime += delta;
                if (shuffleTime >= .08f)
                {
                    shuffleTime = 0;
                    Shuffle();
                }
                if (stopping && speed <= 0)
                {
                    Shuffle();
                    finished = true;
                    screen.Status.text = ApplyResult(_actors, portraits, RecoveryPercent(360 - angle));
                    stop.GetComponentInChildren<TMPro.TextMeshProUGUI>().text = "继续";
                }
            };
        }
    }
}
#endif
