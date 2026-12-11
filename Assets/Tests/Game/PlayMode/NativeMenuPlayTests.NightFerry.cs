// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NightFerrySideEntrancesRespectAllThreeStoryRefusals()
        {
            yield return BootAndEnter();
            foreach (int progress in new[] { 30800, 30900, 31000 })
            {
                foreach (int id in new[] { 53, 54, 55, 56 })
                {
                    yield return NightFerryEnter(progress, id);
                    DialogueManager dialogue = Get<DialogueManager>();
                    string expected = progress == 30800 ? "歇息" : progress == 30900 ? "衣服" : "城隍庙";
                    yield return Wait(() => ((string)Field(dialogue, "_visibleDialogueText")).Contains(expected),
                        $"night ferry refusal {progress}/{id}");
                    Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().SceneName, Is.EqualTo("ba"));
                    for (int frame = 0; frame < 120 && Get<ScriptManager>().GetNumberOfRunningScripts() > 0; frame++)
                    {
                        Call(dialogue, "SkipDialoguePerformed", new InputAction.CallbackContext());
                        yield return null;
                    }
                    Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
                    Assert.That(Get<IUserVariableStore<ushort, int>>().Get(ScriptConstants.MainStoryVariableId), Is.EqualTo(progress));
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NightFerrySideEntranceStillAllowsTheAuthoredNightDestination()
        {
            yield return BootAndEnter();
            yield return NightFerryEnter(31100, 53);
            var dialogue = Get<DialogueManager>();
            yield return Wait(() => ((string)Field(dialogue, "_visibleDialogueText")).Contains("竹筏"), "night ferry question");
            for (int frame = 0; frame < 120 && !((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).Any(); frame++)
            {
                Call(dialogue, "SkipDialoguePerformed", new InputAction.CallbackContext());
                yield return null;
            }
            var yes = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).First().GetComponentInChildren<Button>();
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return Activate(yes, "touch");
            yield return Wait(() => Get<SceneManager>().GetCurrentScene().GetSceneInfo().SceneName == "xa", "night destination xa");
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "night ferry completion");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().LightMap, Is.EqualTo(1));
            GameScene west = Get<SceneManager>().GetCurrentScene();
            var returnFerry = (AutoTriggerObject)west.GetAllSceneObjects()[21];
            Assert.That(returnFerry.ObjectInfo.ScriptId, Is.EqualTo(314));
            yield return new WaitForSecondsRealtime(1.1f);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 205, 5));
            returnFerry.GetGameEntity().GetComponent<TilemapTriggerController>().Execute(
                new PlayerActorTilePositionUpdatedNotification(205, 5, 0, false));
            yield return Wait(() => ((string)Field(dialogue, "_visibleDialogueText")).Contains("竹筏"), "night return question");
            for (int frame = 0; frame < 120 && !((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).Any(); frame++)
            {
                Call(dialogue, "SkipDialoguePerformed", new InputAction.CallbackContext());
                yield return null;
            }
            yes = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).First().GetComponentInChildren<Button>();
            yield return null;
            Canvas.ForceUpdateCanvases();
            yield return Activate(yes, "touch");
            yield return Wait(() => Get<SceneManager>().GetCurrentScene().GetSceneInfo().SceneName == "ba", "night return destination ba");
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "night return completion");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().LightMap, Is.EqualTo(1));
        }

        private static IEnumerator NightFerryEnter(int progress, int id)
        {
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<DialogueManager>().Execute(new ResetGameStateCommand());
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, progress);
            GameScene scene = Get<SceneManager>().LoadScene("q01", "ba");
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Pal3.Instance.Execute(new CameraFadeInCommand());
            var ferry = (AutoTriggerObject)scene.GetAllSceneObjects()[id];
            ScnObjectInfo authored = ((ScnFile)typeof(SceneBase).GetField("ScnFile", Members).GetValue(scene)).ObjectInfos.First(info => info.Id == id);
            Assert.That(authored.ScriptId, Is.EqualTo(id == 55 ? 313 : 287), "Keep source SCN unchanged.");
            Assert.That(ferry.ObjectInfo.ScriptId, Is.EqualTo(313));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 100, 358));
            yield return new WaitForSecondsRealtime(1.1f);
            // Actual walkable cells in each authored rectangle, reachable from
            // 100,358 in B/B.nav (the side routes can avoid the centre trigger).
            var tile = id == 53 ? (80, 355) : id == 54 ? (82, 352) : id == 55 ? (83, 355) : (84, 353);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.Item1, tile.Item2));
            // Enter through the production tile notification/controller/interaction chain.
            ferry.GetGameEntity().GetComponent<TilemapTriggerController>().Execute(
                new PlayerActorTilePositionUpdatedNotification(tile.Item1, tile.Item2, 0, false));
        }
    }
}
#endif
