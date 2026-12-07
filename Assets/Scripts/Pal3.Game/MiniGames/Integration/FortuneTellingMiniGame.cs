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
                Button first = Choice(screen, command.Symbol1, 1, Choose);
                Button second = Choice(screen, command.Symbol2, 2, Choose);
                void Highlight()
                {
                    screen.Status.text = $"左右选择 · 已选第{selected}项 · 确认继续";
                    first.image.color = selected == 1 ? new Color(.5f, .3f, .4f) : new Color(.23f, .31f, .37f);
                    second.image.color = selected == 2 ? new Color(.5f, .3f, .4f) : new Color(.23f, .31f, .37f);
                }
                void Select()
                {
                    if (screen.Direction.x < -.4f || screen.Input.Previous)
                        selected = 1;
                    if (screen.Direction.x > .4f || screen.Input.Next)
                        selected = 2;
                    Highlight();
                }
                screen.Primary = () =>
                {
                    Select();
                    Choose(selected);
                };
                screen.Tick = _ => Select();
                Highlight();
            });
        }

        private static Button Choice(MiniGameScreen screen, int symbol, int result, Action<int> choose)
        {
            symbol = Mathf.Clamp(symbol, 0, Symbols.Length - 1);
            Button button = screen.Button("", new Vector2(result == 1 ? -135 : 135, 0), () => choose(result), 230);
            button.name = "Choice" + result;
            ((RectTransform)button.transform).sizeDelta = new Vector2(230, 230);
            screen.Picture($"ui\\scene\\XZ_{Symbols[symbol]}0.tga", button.transform, new Vector2(184, 184), Vector2.zero);
            return button;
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
}
#endif
