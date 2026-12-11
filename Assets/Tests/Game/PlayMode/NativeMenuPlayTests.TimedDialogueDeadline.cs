// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using Command.Extensions;
    using Core.DataReader.Sce;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using Script;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator Pal3TimedDialogueRealQ09OpcodesExpireResumeAndRespectFastSlowClicksPauseAndReset()
        {
            yield return BootAndEnter();
            SceneStorageLoad("q09", "c");
            var scripts = Get<ScriptManager>();
            var dialogue = Get<DialogueManager>();
            var states = Get<GameStateManager>();
            var file = (SceFile)Field(scripts, "_currentSceFile");
            var original = file.ScriptBlocks[1301];
            var pair = new byte[19];
            Array.Copy(original.ScriptData, 1514, pair, 0, pair.Length);
            Assert.That(BitConverter.ToUInt16(pair, 0), Is.EqualTo(76));
            Assert.That(BitConverter.ToUInt16(pair, 13), Is.EqualTo(77));
            const uint id = 60976;
            using var stream = new MemoryStream();
            stream.Write(pair);
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                writer.Write((ushort)4); // End after the original 76/77 pair, before story side effects.
                writer.Write((ushort)0);
            }
            file.ScriptBlocks.Add(id, new SceScriptBlock
            {
                Id = id,
                Description = "Real Q09/1301 timed-dialogue command pair; isolated from later story mutations",
                ScriptData = stream.ToArray(),
                UserVariables = original.UserVariables,
            });
            try
            {
                foreach (string mode in new[] { "timeout", "fast", "slow", "pause", "reset" })
                {
                    Assert.That(scripts.TryAddScript(id, false, out PalScriptRunner runner), Is.True);
                    yield return Wait(() => Field(dialogue, "_timedDialogueIndicator") is RectTransform timer && timer.gameObject.activeSelf,
                        "real Q09 opcode76 starts its timer");
                    var text = (TextMeshProUGUI)Field(dialogue, "_layoutText");
                    Assert.That(text.text, Does.Contain("住手"));
                    var locals = (IUserVariableStore<ushort, int>)Field(runner, "_userVariableStore");
                    if (mode == "fast")
                    {
                        Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                        yield return Wait(() => !(bool)Field(dialogue, "_isDialogueRenderingAnimationInProgress"),
                            "first click reveals the timed text");
                        Assert.That(runner.IsCompleted, Is.False, "first click reveals typing without committing");
                        Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                    }
                    else if (mode == "slow")
                    {
                        yield return new WaitForSecondsRealtime(1);
                        Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                    }
                    else if (mode == "pause")
                    {
                        states.EnterDebugState();
                        var progress = (UnityEngine.UI.Image)Field(dialogue, "_timedDialogueProgress");
                        float before = progress.fillAmount;
                        Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                        yield return new WaitForSecondsRealtime(4.3f);
                        Assert.That(runner.IsCompleted, Is.False);
                        Assert.That(progress.fillAmount, Is.EqualTo(before).Within(.01f));
                        states.LeaveDebugState();
                    }
                    else if (mode == "reset")
                    {
                        Call(scripts, "ClearScripts");
                        dialogue.Execute(new ResetGameStateCommand());
                        yield return new WaitForSecondsRealtime(4.3f);
                        Assert.That(((RectTransform)Field(dialogue, "_timedDialogueIndicator")).gameObject.activeSelf, Is.False);
                        Assert.That(locals.Get(0), Is.Zero, "canceled owner must never execute opcode77");
                        continue;
                    }
                    yield return Wait(() => runner.IsCompleted, "original opcode77 resumes without extra acknowledgement");
                    Assert.That(locals.Get(0), Is.EqualTo(mode is "fast" or "slow" ? 1 : 0),
                        "real Q09 conditional reads this result immediately after opcode77");
                    Assert.That(((RectTransform)Field(dialogue, "_timedDialogueIndicator")).gameObject.activeSelf, Is.False);
                }
            }
            finally
            {
                states.LeaveDebugState();
                Call(scripts, "ClearScripts");
                dialogue.Execute(new ResetGameStateCommand());
                file.ScriptBlocks.Remove(id);
            }
        }
    }
}
#endif
