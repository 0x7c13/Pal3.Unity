// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
#if PAL3
    using Command.Extensions;
#endif
    using Core.Command.SceCommands;
    using GameSystems.Dialogue;
    using GameSystems.Team;
#if PAL3
#endif
    using NUnit.Framework;
#if PAL3
    using Script;
#endif
#if PAL3
#endif
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator XueJianBedUsesOriginalRestScriptFromTheBedside()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q05", "n09");
            var progress = Get<PlayerProgressManager>();
            var scripts = Get<ScriptManager>();
            var dialogue = Get<DialogueManager>();
            progress.Execute(new ActorSetAttributeValueCommand(0, 0, 1));
            progress.Execute(new ActorSetAttributeValueCommand(0, 2, 1));
            int qi = progress.GetCurrentAttributes(0)[1];
            var bed = scene.GetSceneObject(3);
            Assert.That(bed.ObjectInfo.ScriptId, Is.EqualTo(1405));
            Assert.That(bed.IsDirectlyInteractable(Mathf.Sqrt(bed.GetRendererBounds().SqrDistance(
                bed.GetGameEntity().Transform.Position))), Is.False, "The misplaced origin is not the bed.");
            var running = (List<PalScriptRunner>)Field(scripts, "_runningScripts");

            // The stool next to the flower table used to activate the bed across the room.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 12, 23));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, 6));
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            for (int i = 0; i < 30; i++)
            {
                yield return null;
                Assert.That(running.Any(r => r.ScriptId == 1405), Is.False, "Rest started at the table.");
            }

            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 22, 12));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, 4));
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            for (int i = 0; i < 30 && !running.Any(r => r.ScriptId == 1405); i++)
                yield return null;
            Assert.That(running.Any(r => r.ScriptId == 1405), Is.True);
            for (int i = 0; i < 1800 && running.Any(r => r.ScriptId == 1405); i++)
            {
                Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                yield return null;
            }
            Assert.That(running.Any(r => r.ScriptId == 1405), Is.False);
            int[] max = progress.GetMaximumAttributes(0);
            int[] cur = progress.GetCurrentAttributes(0);
            Assert.That(cur[0], Is.EqualTo(max[0]));
            Assert.That(cur[2], Is.EqualTo(max[2]));
            Assert.That(cur[1], Is.EqualTo(qi));
        }

#endif
    }
}
