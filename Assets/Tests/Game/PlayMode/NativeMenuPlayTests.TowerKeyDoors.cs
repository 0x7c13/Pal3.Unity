// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using Actor.Controllers;
    using Camera;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Extensions;
    using NUnit.Framework;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeTowerKeyDoorFromSecretRoom() => CheckTowerKeyDoor(3, 155, 159, 155, 157, 148);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeTowerKeyDoorFromHall() => CheckTowerKeyDoor(3, 148, 159, 148, 146, 155);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeTowerKeyDoorFromTreasureRoom() => CheckTowerKeyDoor(4, 19, 13, 17, 17, 26);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeTowerKeyDoorFromPassage() => CheckTowerKeyDoor(4, 26, 13, 27, 27, 19);

        private static IEnumerator CheckTowerKeyDoor(int id, int startX, int row, int lockedX, int openX, int exitX)
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m17", "3");
            var door = scene.GetSceneObject(id);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            var variables = Get<IUserVariableStore<ushort, int>>();
            var doorPosition = door.GetGameEntity().Transform.Position;
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, startX, row + 1));
            var action = player.GetComponent<ActorActionController>();
            float side = Mathf.Sign(player.Transform.Position.x - doorPosition.x);
            bool capture = !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES"));
            if (capture)
            {
                // Look toward the door from this side, below the walkway over the gate.
                Pal3.Instance.Execute(new CameraSetDefaultTransformCommand(0));
                Get<CameraManager>().RestoreCheckpointView(player.Transform.Position,
                    new Vector3(16f, -side * 68f, 0f), 0, 10f, 48f);
            }

            foreach (bool hasKey in new[] { false, true })
            {
                // Ice Crystal Girl's quest opens #3. The chest in that room unlocks #4.
                variables.Set(32812, id == 3 && hasKey ? 1 : 0);
                variables.Set(32815, id == 4 && hasKey ? 1 : 0);
                Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(id));
                yield return null;
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                bool sawUnlock = false;
                bool sawOpening = false;
                yield return Wait(() =>
                {
                    Assert.That((player.Transform.Position.x - doorPosition.x) * side, Is.Positive,
                        $"Door {id}, key={hasKey}, tile={movement.GetTilePosition()}");
                    if (!sawUnlock && action.GetCurrentAction() == "c10")
                    {
                        sawUnlock = true;
                        Assert.That(door.IsActivated, Is.True);
                        if (capture)
                            Capture(View(), $"tower-key-{id}-{startX}");
                    }
                    if (!sawOpening && door.IsActivated && door.GetCvdModelRenderer().GetCurrentAnimationTime() >
                        door.GetCvdModelRenderer().GetDefaultAnimationDuration() * .4f)
                    {
                        Assert.That(sawUnlock, Is.True);
                        sawOpening = true;
                        if (capture)
                            Capture(View(), $"tower-opening-{id}-{startX}");
                    }
                    return scripts.GetNumberOfRunningScripts() == 0 && states.GetCurrentState() == GameState.Gameplay;
                }, $"Door {id} returns control");
                Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(hasKey ? openX : lockedX, row)));
                Assert.That(player.Transform.Forward.x * side, Is.LessThan(-.99f));
                Assert.That(sawUnlock, Is.EqualTo(hasKey));
                Assert.That(sawOpening, Is.EqualTo(hasKey));
                Assert.That(door.IsActivated, Is.EqualTo(!hasKey));
                Assert.That(Get<GamePlay.PlayerActorManager>().IsPlayerInputEnabled(), Is.True);
                if (capture && hasKey)
                    Capture(View(), $"tower-open-{id}-{startX}");
                Assert.That(scene.GetSceneObject(id == 3 ? 4 : 3).IsActivated, Is.True);
            }

            // Once the animation has finished, a normal tap must cross the doorway.
            var exit = new Vector2Int(exitX, row);
            var destination = scene.GetTilemap().GetWorldPosition(exit, 0);
            Assert.That(movement.MoveToTapPoint(new()
            {
                [0] = (destination, false)
            }, false), Is.True);
            yield return Wait(() => !movement.IsMovementInProgress(), "walk through the open door");
            Assert.That(movement.GetTilePosition(), Is.EqualTo(exit));
        }
    }
}
#endif
