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
    using GameSystems.Favor;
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
            var favor = Get<FavorManager>();
            const uint id = 60976;
            // Keep the actual 76, 77, operator, comparison and conditional jump.
            // Bypass both cutscenes, preserving the success branch's Long Kui +10.
            Assert.That(BitConverter.ToUInt16(original.ScriptData, 1514), Is.EqualTo(76));
            Assert.That(BitConverter.ToUInt16(original.ScriptData, 1527), Is.EqualTo(77));
            Assert.That(BitConverter.ToUInt16(original.ScriptData, 1551), Is.EqualTo(12));
            Assert.That(BitConverter.ToInt32(original.ScriptData, 1555), Is.EqualTo(1992));
            Assert.That(BitConverter.ToUInt16(original.ScriptData, 2182), Is.EqualTo(43));
            using var stream = new MemoryStream();
            stream.Write(original.ScriptData, 1514, 1555 - 1514);
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(53); // Responded. Go to opcode 43.
                writer.Write((ushort)3);
                writer.Write((ushort)0);
                writer.Write(65); // Timeout. Skip opcode 43.
                writer.Write(original.ScriptData, 2182, 12);
            }
            file.ScriptBlocks.Add(id, new SceScriptBlock
            {
                Id = id,
                Description = "Q09/1301 timed response and favor branch",
                ScriptData = stream.ToArray(),
                UserVariables = original.UserVariables,
            });
            try
            {
                foreach (string mode in new[] { "timeout", "fast", "slow", "pause", "reset" })
                {
                    int beforeFavor = favor.GetFavorByActor(2);
                    Assert.That(scripts.TryAddScript(id, false, out PalScriptRunner runner), Is.True);
                    yield return Wait(() => Field(dialogue, "_timedDialogueIndicator") is RectTransform timer && timer.gameObject.activeSelf,
                        "real Q09 opcode76 starts its timer");
                    var text = (TextMeshProUGUI)Field(dialogue, "_layoutText");
                    Assert.That(text.text, Does.Contain("住手"));
                    var locals = (IUserVariableStore<ushort, int>)Field(runner, "_userVariableStore");
                    if (mode == "fast")
                    {
                        Assert.That((bool)Field(dialogue, "_isDialogueRenderingAnimationInProgress"), Is.False);
                        Assert.That(text.maxVisibleCharacters, Is.GreaterThanOrEqualTo(3));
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
                        Assert.That(favor.GetFavorByActor(2), Is.EqualTo(beforeFavor));
                        continue;
                    }
                    yield return Wait(() => runner.IsCompleted, "original opcode77 resumes without extra acknowledgement");
                    Assert.That(favor.GetFavorByActor(2) - beforeFavor, Is.EqualTo(mode is "fast" or "slow" ? 10 : 0));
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
