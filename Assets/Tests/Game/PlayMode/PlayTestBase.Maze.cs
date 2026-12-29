// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using Script;
    using State;
    using UI;
    using UnityEngine;
    using Vector3 = UnityEngine.Vector3;

    public abstract partial class PlayTestBase
    {
        private protected static GameScene LoadMazeMechanismScene(string city, string room)
        {
            GameScene scene = Get<SceneManager>().LoadScene(city, room);
            Call(Get<ScriptManager>(), "ClearScripts");
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Physics.SyncTransforms();
            return scene;
        }

#if PAL3

        private protected static IEnumerator StandOnMazePlatform(GameScene scene, int id)
        {
            var platform = scene.GetSceneObject(id).GetGameEntity();
            var position = platform.Transform.Position;
            position.y = platform.GetComponent<StandingPlatformController>().GetPlatformHeight();
            scene.GetActorGameEntity(0).Transform.Position = position;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
        }

#endif

#if PAL3A
        private protected static GameScene NativeRoadLoad(string city = "m06", string room = "2")
        {
            Get<MainMenu>().HideMenu();
            GameScene scene = Get<SceneManager>().LoadScene(city, room);
            return NativeRoadPrepareScene(scene);
        }

        private protected static GameScene NativeRoadPrepareScene(GameScene scene)
        {
            // Keep authored scene entry scripts. Only unrelated proximity
            // enemies are isolated, as in the existing object fixtures.
            foreach (var actor in scene.GetAllActors().Values.Where(value => value.Info.Type == ActorType.CombatNpc))
                Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
            var layer = scene.GetTilemap().GetLayer(0);
            int spawn = -1;
            for (int index = 0; index < layer.Tiles.Length; index++)
            {
                int x = index % layer.Width;
                int y = index / layer.Width;
                if (layer.Tiles[index].DistanceToNearestObstacle <= 1 ||
                    scene.GetAllSceneObjects().Values.Any(value => value.IsActivated && value.ObjectInfo.LayerIndex == 0 &&
                        !value.ObjectInfo.TileMapTriggerRect.IsEmpty &&
                        value.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(x, y)))
                    continue;
                spawn = index;
                break;
            }
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, spawn % layer.Width, spawn / layer.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            AssertQaAudioMuted();
            return scene;
        }

        private protected static RoadElevatorOrBlockerObject NativeRoad(GameScene scene, int id) =>
            (RoadElevatorOrBlockerObject)scene.GetSceneObject(id);

        private protected static bool NativeRoadCanGo(ActorMovementController movement, Vector3 from, Vector3 to, out float y)
        {
            object[] args = { from, to, false, 0f, false };
            bool result = (bool)typeof(ActorMovementController).GetMethod("CanGotoPosition", Members).Invoke(movement, args);
            y = (float)args[3];
            return result;
        }
#endif
    }
}
