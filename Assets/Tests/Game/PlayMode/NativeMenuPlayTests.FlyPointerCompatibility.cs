// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FlyPointerOptionalHoverPreservesExistingPressReleaseAndSelectionInBothGames()
        {
            // Shared component contract, not hardware touch or natural gameplay.
            yield return BootAndEnter();
            using var logs = new WorldFireLogs();
            var host = Get<MiniGameHost>();
            GameState previousState = Get<GameStateManager>().GetCurrentState();
            GameObject selection = EventSystem.current.currentSelectedGameObject;
            MiniGameScreen screen = null;
            try
            {
                host.OpenNativeFrame(() => screen = host.Runtime.Open("Optional pointer compatibility"));
                screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
                yield return null;
                yield return null;
                screen.Advance(0, default);
                Assert.That(screen.IsReady, Is.True);
                MiniGamePointer pointer = screen.Board.GetComponent<MiniGamePointer>();
                int pressed = 0, released = 0;
                Vector2 received = default;
                screen.Point = point =>
                {
                    received = point;
                    pressed++;
                };
                pointer.Released = () => released++;
                var data = new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                    pointerId = 7001,
                    position = RectTransformUtility.WorldToScreenPoint(null, screen.Board.TransformPoint(new Vector2(31, -17))),
                };
                GameObject openSelection = EventSystem.current.currentSelectedGameObject;
#if PAL3
                Assert.That(screen.PointerMoved, Is.Null, "Other games do not acquire a Fly hover consumer.");
                Assert.That(screen.PointerLeft, Is.Null);
                pointer.OnPointerEnter(data);
                pointer.OnPointerMove(data);
#elif PAL3A
                Assert.That(typeof(MiniGameScreen).GetField("PointerMoved", Members), Is.Null,
                    "The P-only extension must not silently install an A Fly consumer.");
#endif
                pointer.OnPointerDown(data);
                pointer.OnPointerUp(data);
                Assert.That(pressed, Is.EqualTo(1));
                Assert.That(Vector2.Distance(received, new Vector2(31, -17)), Is.LessThan(.01f));
                pointer.OnPointerExit(data);
                Assert.That(released, Is.EqualTo(2));
                data.button = PointerEventData.InputButton.Right;
                pointer.OnPointerDown(data);
                Assert.That(pressed, Is.EqualTo(1));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(openSelection));
                screen.Close();
                Assert.That(host.Current, Is.Null);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(selection));
            }
            finally
            {
                screen?.Dispose();
                Get<GameStateManager>().TryGoToState(previousState);
            }
            AssertQaAudioMuted();
        }
    }
}
