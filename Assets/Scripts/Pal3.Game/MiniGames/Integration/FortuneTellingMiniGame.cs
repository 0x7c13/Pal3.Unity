// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.MiniGames
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Script;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;
    using global::Pal3.Game.MiniGames;

    // The original two symbols return 1/2. Story ownership uses the same host as other games.
    public sealed class FortuneTellingMiniGame : IDisposable,
        ICommandExecutor<MiniGameStartFortuneTellingCommand>,
        ICommandExecutor<ScriptVarSetFortuneTellingResultCommand>, ICommandExecutor<ResetGameStateCommand>
    {
        private static readonly string[] Symbols = { "DE", "JING", "NAI", "WEI", "XIE", "YOU", "YUE" };
        private readonly MiniGameHost _host;
        private readonly IUserVariableStore<ushort, int> _variables;
        private MiniGameScreen _screen;
        private int _result;

        public bool IsOpen => _screen?.IsOpen == true;
        public int Result => _result;

        internal FortuneTellingMiniGame(MiniGameHost host, IUserVariableStore<ushort, int> variables)
        {
            _host = host;
            _variables = variables;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Execute(MiniGameStartFortuneTellingCommand command)
        {
            _result = 0;
            _host.Runtime.Open("请选择你的回应", screen =>
            {
                _screen = screen;
                int selected = 1;
                void Choose(int result)
                {
                    _result = result;
                    screen.Close();
                }
                int preview = 0;
                int shown = 0;
                var first = Choice(screen, command.Symbol1, 1, Choose);
                var second = Choice(screen, command.Symbol2, 2, Choose);
                void Highlight()
                {
                    int active = preview == 0 ? selected : preview;
                    if (active == shown)
                        return;

                    shown = active;
                    screen.Status.text = $"左右选择 · 已选第{shown}项 · 确认继续";
                    first.Focus(shown == 1);
                    second.Focus(shown == 2);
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
                first.Hover = inside => Preview(1, inside);
                second.Hover = inside => Preview(2, inside);
                screen.HeldInputCleared += () =>
                {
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
            });
        }

        private static FortuneSymbol Choice(MiniGameScreen screen, int symbol, int result, Action<int> choose)
        {
            symbol = Mathf.Clamp(symbol, 0, Symbols.Length - 1);
            Button button = screen.Button("", new Vector2(result == 1 ? -135 : 135, 0), () => choose(result), 230);
            button.name = "Choice" + result;
            ((RectTransform)button.transform).sizeDelta = new Vector2(230, 230);
            // PAL3A 0x4430F8 loads the three states used by 0x4431AA and drawn at 0x443489.
            string path = $"ui\\scene\\XZ_{Symbols[symbol]}";
            Image icon = MiniGameScreen.Rect("Symbol", button.transform, new Vector2(184, 184), Vector2.zero)
                .gameObject.AddComponent<Image>();
            icon.raycastTarget = false;
            button.targetGraphic = icon;
            button.transition = Selectable.Transition.SpriteSwap;
            Sprite normal = screen.Art.Get(path + "0.tga");
            Sprite focused = screen.Art.Get(path + "1.tga") ?? normal;
            button.spriteState = new SpriteState { pressedSprite = screen.Art.Get(path + "2.tga") ?? focused };
            var choice = button.gameObject.AddComponent<FortuneSymbol>();
            choice.Focus = active => icon.sprite = active ? focused : normal;
            return choice;
        }

        public void Execute(ScriptVarSetFortuneTellingResultCommand command) => _variables.Set(command.Variable, _result);

        public void Execute(ResetGameStateCommand command)
        {
            _screen?.Dispose();
            _result = 0;
        }

        public void Dispose()
        {
            try
            {
                _screen?.Dispose();
            }
            finally { CommandExecutorRegistry<ICommand>.Instance.UnRegister(this); }
        }
    }

    internal sealed class FortuneSymbol : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler, IPointerExitHandler
    {
        internal Action<bool> Focus;
        internal Action<bool> Hover;

        public void OnPointerEnter(PointerEventData data) => Hover?.Invoke(true);

        public void OnPointerMove(PointerEventData data)
        {
            if (data.delta != Vector2.zero)
                Hover?.Invoke(true);
        }

        public void OnPointerExit(PointerEventData data) => Hover?.Invoke(false);
    }
}
#endif
