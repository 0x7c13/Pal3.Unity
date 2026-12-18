// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using Core.Command.SceCommands;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Script;
    using State;
    using UnityEngine.EventSystems;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FortuneTellingSymbolsFollowHoverPressAndDirectionalSelection()
        {
            yield return BootAndEnter();
            var game = Get<FortuneTellingMiniGame>();
            var variables = Get<IUserVariableStore<ushort, int>>();
            foreach (int answer in new[] { 1, 2 })
            {
                game.Execute(new MiniGameStartFortuneTellingCommand(5, 3));
                var screen = Get<MiniGameHost>().Current;
                yield return Wait(() => screen.CanAcceptInput, "fortune telling input");
                Button first = screen.Root.Find("Choice1").GetComponent<Button>();
                Button second = screen.Root.Find("Choice2").GetComponent<Button>();

                void Check(Button button, string name, int state)
                {
                    var sprite = screen.Art.Get($@"ui\scene\XZ_{name}{state}.tga");
                    Assert.That(sprite, Is.Not.Null);
                    Assert.That(button.image.overrideSprite, Is.SameAs(sprite));
                }
                Check(first, "YOU", 1);
                Check(second, "WEI", 0);
                PreviewEntry(second, pointer: true);
                Check(first, "YOU", 0);
                Check(second, "WEI", 1);
                var pointer = new PointerEventData(EventSystem.current) { pointerId = -1 };
                ExecuteEvents.Execute(second.gameObject, pointer, ExecuteEvents.pointerDownHandler);
                Check(second, "WEI", 2);
                Assert.That(game.Result, Is.Zero);
                ExecuteEvents.Execute(second.gameObject, pointer, ExecuteEvents.pointerUpHandler);
                Check(second, "WEI", 1);
                EndRowHover(second);
                Check(first, "YOU", 1);
                Check(second, "WEI", 0);

                screen.Advance(0f, new MiniGameInput { Next = true });
                Check(first, "YOU", 0);
                Check(second, "WEI", 1);
                if (answer == 1)
                    screen.Advance(0f, new MiniGameInput { Previous = true, Primary = true });
                else
                {
                    PreviewEntry(first, pointer: true);
                    Check(first, "YOU", 1);
                    var states = Get<GameStateManager>();
                    states.EnterDebugState();
                    try
                    {
                        EndRowHover(first);
                        screen.Advance(0f, new MiniGameInput { Primary = true });
                        Assert.That(game.IsOpen, Is.True);
                    }
                    finally
                    {
                        states.LeaveDebugState();
                    }
                    Check(first, "YOU", 0);
                    Check(second, "WEI", 1);
                    second.onClick.Invoke();
                }
                Assert.That(game.IsOpen, Is.False);
                game.Execute(new ScriptVarSetFortuneTellingResultCommand(0xFFFD));
                Assert.That(variables.Get(0xFFFD), Is.EqualTo(answer));
                yield return null;
            }
            AssertQaAudioMuted();
        }
    }
}
#endif
