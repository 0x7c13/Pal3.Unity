// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingControlsWaitForReadinessAndHideAgainOnSegmentLoad()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
            try
            {
                // Enter through the production command while already in a cutscene:
                // no new Cutscene notification can hide a newly created HUD.
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                var hud = (GameObject)Field(sailing, "_hud");
                Button full = hud.GetComponentsInChildren<Button>(true).Single(button => button.name == "全速");
                MiniGamePointer left = hud.GetComponentsInChildren<MiniGamePointer>(true)
                    .Single(pointer => pointer.name == "左舵");
                Assert.That(hud.activeSelf, Is.False);
                Assert.That(Field(sailing, "_ready"), Is.False);
                full.onClick.Invoke();
                left.Pressed(Vector2.zero);
                Assert.That(Field(sailing, "_gear"), Is.EqualTo(1));
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(2.26f));
                Assert.That(Field(sailing, "_heldTurn"), Is.EqualTo(0f));

                // Complete only this controlled entry's script ownership, then
                // run the real readiness transition without moving the boat.
                Call(scripts, "ClearScripts");
                sailing.Update(0f);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(hud.activeSelf, Is.True);
                full.onClick.Invoke();
                left.Pressed(Vector2.zero);
                Assert.That(Field(sailing, "_gear"), Is.EqualTo(3));
                Assert.That(Field(sailing, "_heldTurn"), Is.EqualTo(-1f));
                Assert.That(states.TryGoToState(GameState.UI), Is.True);
                Assert.That(hud.activeSelf, Is.False);
                full.onClick.Invoke();
                left.Pressed(Vector2.zero);
                Assert.That(Field(sailing, "_heldTurn"), Is.EqualTo(0f));
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(hud.activeSelf, Is.True);

                Call(sailing, "LoadSegment", 1);
                Assert.That(hud.activeSelf, Is.False, "A new segment has its own readiness boundary even when the old state was Gameplay.");
                full.onClick.Invoke();
                left.Pressed(Vector2.zero);
                Assert.That(Field(sailing, "_gear"), Is.EqualTo(1));
                Assert.That(Field(sailing, "_targetSpeed"), Is.EqualTo(2.26f));
                Assert.That(Field(sailing, "_heldTurn"), Is.EqualTo(0f));
            }
            finally
            {
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                states.TryGoToState(GameState.Gameplay);
            }
        }
    }
}
#endif
