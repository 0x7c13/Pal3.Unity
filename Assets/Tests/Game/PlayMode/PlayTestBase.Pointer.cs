// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using Engine.Core.Abstraction;
    using GamePlay;
    using GameSystems.Dialogue;
    using GameSystems.Minimap;
    using NUnit.Framework;
#if PAL3
    using OwnershipMap = GamePlay.Pal3SceneNavigationMap;
#elif PAL3A
    using OwnershipMap = GameSystems.Minimap.NativeMinimapObjectMap;
#endif
    using System;
    using System.Collections;
    using System.Linq;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using TouchPhase = UnityEngine.InputSystem.TouchPhase;

    public abstract partial class PlayTestBase
    {
        private protected static IEnumerator NpcPointerLoadScene()
        {
#if PAL3
            Assert.That(Get<SceneManager>().CurrentSceneAddress, Is.EqualTo(("q01", "b")));
#elif PAL3A
            Get<SceneManager>().LoadScene("q01", "n01");
#endif
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "real NPC room initialization");
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            yield return null;
        }

        private protected static IEnumerator NpcPointerMouseClick(Vector2 point)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || mouse.native)
                mouse = CreateTestDevice<Mouse>();
            try
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point + Vector2.one * 2 });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
            }
            finally
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            }
            yield return null;
            yield return null;
        }

        private protected static IEnumerator NpcPointerGamepadConfirm()
        {
            Gamepad pad = Gamepad.current;
            if (pad == null || pad.native)
                pad = CreateTestDevice<Gamepad>();
            try
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                yield return null;
            }
            finally
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
            }
            yield return null;
            yield return null;
        }

        private protected static bool NpcPointerDialogueVisible(string speaker)
        {
            var dialogue = Get<DialogueManager>();
            return DialogueOpacity(dialogue) > .9f &&
                (DialogueSpeaker(dialogue).Contains(speaker, StringComparison.Ordinal) ||
                    DialogueBody(dialogue).text.Contains(speaker, StringComparison.Ordinal));
        }

        private protected static void SendContact(Touchscreen screen, int id, Vector2 position, TouchPhase phase)
        {
            InputSystem.QueueStateEvent(screen, new TouchState { touchId = id, phase = phase, position = position });
        }

        private protected static IEnumerator CrossDebugOverlay()
        {
            var states = Get<GameStateManager>();
            states.EnterDebugState();
            try
            {
                yield return null;
            }
            finally
            {
                states.LeaveDebugState();
            }
            yield return null;
        }

        private protected static GameScene LoadSavingPointScene()
        {
#if PAL3
            GameScene scene = Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            GameScene scene = Get<SceneManager>().LoadScene("m01", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            AssertQaAudioMuted();
            return scene;
        }

        private protected static (SavingPointObject Point, IGameEntity Player) PositionForSavingPoint(GameScene scene,
            float minimum = 7f, float maximum = 10f, System.Func<SavingPointObject, Vector3, bool> accepts = null)
        {
            Tilemap map = scene.GetTilemap();
            var gameplay = Get<PlayerGamePlayManager>();
#if PAL3
            var ordinaryNavigation = new Pal3SceneNavigationMap(scene, Get<Data.GameResourceProvider>());
#endif
            IGameEntity player = scene.GetActorGameEntity(0);
            foreach (var point in scene.GetAllSceneObjects().Values.OfType<SavingPointObject>().Where(value => value.IsActivated))
            {
                int layer = point.ObjectInfo.LayerIndex;
                Vector3 center = point.GetGameEntity().Transform.Position;
                Vector2Int tile = map.GetTilePosition(center, layer);
                for (int dx = -50; dx <= 50; dx++)
                {
                    for (int dy = -50; dy <= 50; dy++)
                    {
                        Vector2Int candidate = tile + new Vector2Int(dx, dy);
                        if (!map.TryGetTile(candidate, layer, out var nav) || nav.DistanceToNearestObstacle <= 1 || nav.IsObstacle)
                            continue;
                        Vector3 position = map.GetWorldPosition(candidate, layer);
                        Vector3 difference = center - position;
                        difference.y = 0;
                        if (difference.magnitude < minimum || difference.magnitude > maximum ||
                            !SavingPointInteractionRules.IsStraightLineClear(candidate, tile,
                                (x, y) => map.TryGetTile(new Vector2Int(x, y), layer, out var step) && step.DistanceToNearestObstacle > 1))
                            continue;
#if PAL3
                        Vector2Int destination = map.GetTilePosition(SavingPointInteractionRules.GetApproachTarget(position, center), layer);
                        if (!SavingPointInteractionRules.IsStraightLineClear(candidate, destination,
                                (x, y) => ordinaryNavigation.CanGoTile(layer, x, y)))
                            continue;
#elif PAL3A
                        if (!gameplay.CanApproachSavingPointOnStraightLine(scene, point, position, layer))
                            continue;
#endif
                        if (accepts != null && !accepts(point, position))
                            continue;
                        Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
                        player.GetComponent<ActorMovementController>().CancelMovement();
                        player.Transform.Position = position;
                        player.Transform.Forward = difference.normalized;
                        Physics.SyncTransforms();
                        return (point, player);
                    }
                }
            }
            Assert.Fail("The actual SCN/NAV must provide a native straight approach candidate.");
            return default;
        }

        private protected static void StartSavingPointFixture(GameScene scene, SavingPointObject point, IGameEntity player)
        {
            var context = new InteractionContext
            {
                StartedByPlayer = true,
                InitObjectId = point.ObjectInfo.Id,
                CurrentScene = scene,
                PlayerActorGameEntity = player,
            };
            Call(Get<PlayerGamePlayManager>(), "StartInteraction", point.InteractAsync(context));
        }

        private protected static OwnershipMap SavingPointOwnershipMap(GameScene scene)
        {
#if PAL3
            return Get<MinimapManager>().GetInteractionNavigationMap(scene);
#elif PAL3A
            return Get<MinimapManager>().GetInteractionObjectMap(scene);
#endif
        }
    }
}
