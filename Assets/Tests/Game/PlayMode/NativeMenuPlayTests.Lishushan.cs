// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator LishushanEntryReplacesTheOldThunderPortalAfterShuangxi()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var globals = Get<IUserVariableStore<ushort, int>>();
            var scripts = Get<ScriptManager>();
            var state = Get<SceneStateManager>();
            globals.Set(32768, 50200);
            var scene = SceneStorageLoad("q04", "wn");
            Assert.That(scripts.AddScript(6002), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Q04/wn thunder entry");
            Assert.That(scene.GetSceneObject(46).IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(49).IsActivated, Is.False);
            Assert.That(state.TryGetSceneObjectStateOverride("q04", "wn", 46, out _), Is.False);

            SceneStorageLoad("q04", "wb");
            // Real 0.88-era saves have the World activation but no archive row.
            Assert.That(state.NativeArchiveQueries.Lookup("q04", "wn", 46).Status, Is.EqualTo(NativeArchiveQueryStatus.Absent));
            var old = new SavedSceneObject { City = "q04", Scene = "wn", Id = 46 };
            old.State.IsActivated = true;
            state.RestoreOverrides(new[] { old });
            globals.Set(32768, 80700);
            scene = SceneStorageLoad("q04", "wn");
            Assert.That(scripts.AddScript(6002), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Q04/wn after Shuangxi");
            Assert.That(scene.GetSceneObject(46).IsActivated, Is.False);
            Assert.That(scene.GetSceneObject(49).IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(49).ObjectInfo.ScriptId, Is.EqualTo(1403));
            Assert.That(state.TryGetSceneObjectStateOverride("q04", "wn", 46, out _), Is.False);
            Assert.That(old.State.IsActivated, Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator LishushanIngredientQuestLeavesWenHuiHidden()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var globals = Get<IUserVariableStore<ushort, int>>();
            globals.Set(32768, 80700);
            globals.Set(32775, 2);
            var scene = SceneStorageLoad("q04", "wn");
            foreach (int id in new[] { 1, 2, 3 })
                Pal3.Instance.Execute(new TeamAddOrRemoveActorSilentlyCommand(id, 1));
            Pal3.Instance.Execute(new InventoryAddItemCommand(6220, 1));
            var scripts = Get<ScriptManager>();
            Assert.That(scripts.AddScript(6002), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Q04/wn ingredient quest entry");
            Assert.That(scene.GetActor(1).IsActive, Is.False);
            Assert.That(scene.GetActor(2).IsActive, Is.True);
            Assert.That(scene.GetActor(3).IsActive, Is.True);
            var wenHui = scene.GetActorGameEntity(1);
            var action = wenHui.GetComponent<ActorActionController>();
            var dialogue = Get<DialogueManager>();
            float previousCapture = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 30f;
                Assert.That(scripts.AddScript(3011), Is.True);
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 14, 420));
                for (int frame = 0; frame < 3600 && scripts.GetNumberOfRunningScripts() != 0; frame++)
                {
                    Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                    yield return null;
                    Assert.That(action.GetCurrentAction(), Is.Empty, "A hidden companion cannot perform the scripted c10 on screen.");
                }
                Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(globals.Get(32775), Is.EqualTo(3), "The original apple jam request must finish.");
                Assert.That(scene.GetActor(1).IsActive, Is.False);
                Assert.That(action.GetCollider(), Is.Null);
                Assert.That(wenHui.GetComponentsInChildren<Renderer>().Any(r => r.enabled && r.gameObject.activeInHierarchy), Is.False);

                Pal3.Instance.Execute(new ActorActivateCommand(1, 1));
                Pal3.Instance.Execute(new ActorPerformActionCommand(1, "c10", 1));
                Assert.That(action.GetCurrentAction(), Is.EqualTo("c10"));
            }
            finally
            {
                Call(scripts, "ClearScripts");
                Time.captureDeltaTime = previousCapture;
            }
        }
    }
}
#endif
