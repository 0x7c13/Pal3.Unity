// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.MiniGames
{
    using Core.Command.SceCommands;
    using UI.Toolkit;
    using UnityEngine;
    using UnityEngine.UIElements;
    using global::Pal3.Game.MiniGames;

    public sealed partial class FortuneTellingMiniGame
    {
        private static readonly string[] Symbols = { "DE", "JING", "NAI", "WEI", "XIE", "YOU", "YUE" };

        private void ShowChoices(MiniGameScreen screen, MiniGameStartFortuneTellingCommand command)
        {
            _screen = screen;
            screen.Closing += _ => _screen = null;
            screen.UseWorldView();
            var hud = screen.Hud;
            var heading = MiniGameHud.Caption(screen.Root, "请选择你的回应", new Rect(234, 78, 332, 56), 25);
            heading.AddToClassList("plaque");
            heading.AddToClassList("gold");
            var status = MiniGameHud.Caption(screen.Root, "", new Rect(234, 466, 332, 45), 16);
            status.AddToClassList("plaque");
            int selected = 1;
            void Choose(int result)
            {
                _result = result;
                screen.Close();
            }
            int preview = 0;
            int shown = 0;
            var choices = new VisualElement[2];
            var icons = new Image[2];
            var sprites = new Sprite[2, 3];
            for (int i = 0; i < 2; i++)
            {
                int index = i;
                int symbol = Mathf.Clamp(i == 0 ? command.Symbol1 : command.Symbol2, 0, Symbols.Length - 1);
                string path = $"ui\\scene\\XZ_{Symbols[symbol]}";
                for (int state = 0; state < 3; state++)
                    sprites[i, state] = screen.Art.Get(path + state + ".tga") ?? sprites[i, 0];
                var card = choices[i] = hud.ActionButton("", new Rect(157 + i * 268, 181, 218, 238),
                    () => screen.CanAcceptInput, () => Choose(index + 1),
                    pressed => icons[index].sprite = sprites[index, pressed ? 2 : shown == index + 1 ? 1 : 0],
                    parent: screen.Root);
                icons[i] = MenuPage.Add(card, new Image { scaleMode = ScaleMode.ScaleToFit }, new Rect(20, 11, 176, 176));
                MiniGameHud.Caption(card, i == 0 ? "壹" : "贰", new Rect(0, 184, 216, 40));
                card.RegisterCallback<PointerEnterEvent>(_ => Preview(index + 1, true));
                card.RegisterCallback<PointerLeaveEvent>(_ => Preview(index + 1, false));
            }
            void Highlight()
            {
                int active = preview == 0 ? selected : preview;
                if (active == shown)
                    return;

                shown = active;
                status.text = $"左右选择   ·   第 {shown} 项   ·   确认继续";
                for (int i = 0; i < 2; i++)
                {
                    choices[i].EnableInClassList("selected", shown == i + 1);
                    icons[i].sprite = sprites[i, shown == i + 1 ? 1 : 0];
                }
            }
            void Preview(int choice, bool inside)
            {
                if (!screen.CanAcceptInput)
                    return;
                if (inside)
                    preview = choice;
                else if (preview == choice)
                    preview = 0;
                Highlight();
            }
            screen.HeldInputCleared += () =>
            {
                hud.Cancel();
                // Pointer exits can be swallowed while the game is paused.
                preview = 0;
                Highlight();
            };

            void Select()
            {
                bool left = screen.Direction.x < -.4f || screen.Input.Previous;
                bool right = screen.Direction.x > .4f || screen.Input.Next;
                if (left || right)
                {
                    preview = 0;
                    selected = right ? 2 : 1;
                }
                Highlight();
            }
            screen.Primary = () =>
            {
                Select();
                Choose(shown);
            };
            screen.Tick = _ => Select();
            Highlight();
        }
    }
}
#endif
