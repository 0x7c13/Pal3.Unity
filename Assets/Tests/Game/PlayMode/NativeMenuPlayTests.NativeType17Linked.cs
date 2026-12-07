// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using GamePlay;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using NUnit.Framework;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class Native17LinkedProbe : IDisposable,
            ICommandExecutor<SceneActivateObjectCommand>,
            ICommandExecutor<DialogueRenderTextCommand>,
            ICommandExecutor<ScriptVarSetValueCommand>
        {
            private readonly int _targetId;
            private readonly uint _ownScriptId;
            internal readonly HashSet<PalScriptRunner> OwnRunners = new();
            internal int TargetVisibilityCommands;
            internal int OwnEffects;

            internal Native17LinkedProbe(int targetId, uint ownScriptId)
            {
                _targetId = targetId;
                _ownScriptId = ownScriptId;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(SceneActivateObjectCommand command)
            {
                if (command.ObjectId == _targetId)
                    TargetVisibilityCommands++;
            }

            public void Execute(DialogueRenderTextCommand command)
            {
#if PAL3
                if (command.DialogueText.Contains("要上船", StringComparison.Ordinal))
                    RecordOwnEffect();
#endif
            }

            public void Execute(ScriptVarSetValueCommand command)
            {
#if PAL3A
                if (command.Variable == 32783 && command.Value == 2)
                    RecordOwnEffect();
#endif
            }

            private void RecordOwnEffect()
            {
                PalScriptRunner runner = Get<ScriptManager>().ExecutingScript;
                if (runner?.ScriptId != _ownScriptId)
                    return;
                OwnRunners.Add(runner);
                OwnEffects++;
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private static int Native17LinkedScriptInstances(uint scriptId)
        {
            var scripts = Get<ScriptManager>();
            return ((IEnumerable<PalScriptRunner>)Field(scripts, "_pendingScripts"))
                .Concat((IEnumerable<PalScriptRunner>)Field(scripts, "_runningScripts"))
                .Where(runner => runner.ScriptId == scriptId && runner.ScriptType == PalScriptType.Scene)
                .Distinct().Count();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeType17ControlledRealMechanismLinkedTouchKeepsHiddenTargetAndRunsOwnScriptOnce()
        {
            yield return BootAndEnter();
            using var process = new Native17ProcessScope();
            // Separate production reset/load per leg: P's permanent state1
            // rejection must not turn the second leg into a vacuous busy test.
            foreach (bool throughSource in new[] { false, true })
            {
                Pal3.Instance.Execute(new ResetGameStateCommand());
#if PAL3
                Pal3.Instance.Execute(new ScriptVarSetValueCommand(32768, 21000));
                GameScene scene = ObjectMovementLoad("q03", "q03");
                const int sourceId = 37;
                const ushort targetId = 59;
                const uint ownScriptId = 1602;
#elif PAL3A
                Pal3.Instance.Execute(new ScriptVarSetValueCommand(32780, 0));
                Pal3.Instance.Execute(new ScriptVarSetValueCommand(32783, 0));
                GameScene scene = ObjectMovementLoad("q09", "b");
                const int sourceId = 46;
                const ushort targetId = 26;
                const uint ownScriptId = 3014;
#endif
                var source = scene.GetSceneObject(sourceId) as AutoTriggerObject;
                var target = scene.GetSceneObject(targetId) as StaticOrAnimatedObject;
                Assert.That(source, Is.Not.Null);
                Assert.That(target, Is.Not.Null);
                Assert.That(source.IsActivated, Is.True);
                Assert.That(target.UsesNativeType17, Is.True);
                Assert.That(target.NativeType17Record.SubState, Is.Zero);
                Assert.That(Native17CommonCount(target), Is.Zero);
                ushort originalLink = source.ObjectInfo.LinkedObjectId;
                uint originalOwnScript = target.ObjectInfo.ScriptId;
                try
                {
                    // Controlled link between real installed objects, not an
                    // authored story chain. Source script bytes are unchanged:
                    // P1001 exits at story21000; A3002 exits at var32780=0.
                    var updatedInfo = source.ObjectInfo;
                    updatedInfo.LinkedObjectId = targetId;
                    source.ObjectInfo = updatedInfo;
#if PAL3
                    Assert.That(source.ObjectInfo.ScriptId, Is.EqualTo(1001));
                    Assert.That(target.ObjectInfo.ScriptId, Is.EqualTo(ownScriptId));
#elif PAL3A
                    Assert.That(source.ObjectInfo.ScriptId, Is.EqualTo(3002));
                    Assert.That(target.ObjectInfo.ScriptId, Is.Zero);
                    // All eight installed q09/b type17 records have script0.
                    // Reuse unchanged original q09.sce3014 (Var32783=2), rather
                    // than introducing a synthetic script/marker in this leg.
                    var updatedInfo2 = target.ObjectInfo;
                    updatedInfo2.ScriptId = ownScriptId;
                    target.ObjectInfo = updatedInfo2;
#endif
                    Pal3.Instance.Execute(new SceneActivateObjectCommand(targetId, 0));
                    Assert.That(target.IsActivated, Is.False);
                    using var probe = new Native17LinkedProbe(targetId, ownScriptId);
                    using (var pause = new Native17PausedWorld())
                    {
                        Assert.That(Native17LinkedScriptInstances(ownScriptId), Is.Zero);
                        var ctx = new InteractionContext
                        {
                            CorrelationId = Guid.NewGuid(),
                            CurrentScene = scene,
                            InitObjectId = sourceId,
                            PlayerActorGameEntity = scene.GetActorGameEntity(Get<PlayerActorManager>().GetPlayerActorId()),
                            StartedByPlayer = true,
                        };
                        IEnumerator driver = throughSource
                            ? PlayerGamePlayManager.RunInteractionAsync(source.InteractAsync(ctx), () => false)
                            : source.ActivateOrInteractWithObjectIfAnyAsync(ctx, targetId);
                        try
                        {
                            // This real AutoTrigger source itself only submits
                            // its own script before the nested linked iterator.
                            // No claim that all mechanism sources are wait-free.
                            Assert.That(driver.MoveNext(), Is.False,
                                throughSource ? "Real source interaction drains the synchronous target branch."
                                    : "Native17 linked branch enqueues without yielding an animation or activation wait.");
                        }
                        finally { (driver as IDisposable)?.Dispose(); }
                        Assert.That(target.IsActivated, Is.False);
                        Assert.That(probe.TargetVisibilityCommands, Is.Zero);
                        Assert.That(Native17CommonCount(target), Is.EqualTo(1));
                        Assert.That(target.NativeType17Record.SubState, Is.EqualTo(1));
                        Assert.That(Native17LinkedScriptInstances(ownScriptId), Is.EqualTo(1));
                        Assert.That(Native17LinkedScriptInstances(source.ObjectInfo.ScriptId),
                            Is.EqualTo(throughSource ? 1 : 0), "The full leg really executes the original source handler.");
                    }
                    yield return Wait(() => probe.OwnEffects == 1,
                        "The linked native17 own script produces its installed dialogue/variable effect.");
#if PAL3
                    var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
                    var text = (TMPro.TextMeshProUGUI)Field(dialogue, "_dialogueTextDefault");
                    var canvas = (UnityEngine.CanvasGroup)Field(dialogue, "_dialogueCanvasGroup");
                    yield return Wait(() => canvas.alpha > .9f && text.isActiveAndEnabled &&
                        text.text.Contains("要上船", StringComparison.Ordinal), "The installed own-script question is visibly rendered.");
#elif PAL3A
                    Assert.That(Get<IUserVariableStore<ushort, int>>().Get(32783), Is.EqualTo(2),
                        "The original3014 command updates the production global variable store.");
#endif
                    yield return null;
                    Assert.That(probe.OwnEffects, Is.EqualTo(1));
                    Assert.That(probe.OwnRunners.Count, Is.EqualTo(1));
                    Assert.That(target.IsActivated, Is.False);
                    Assert.That(probe.TargetVisibilityCommands, Is.Zero);
                    AssertQaAudioMuted();
                }
                finally
                {
                    var updatedInfo3 = source.ObjectInfo;
                    updatedInfo3.LinkedObjectId = originalLink;
                    source.ObjectInfo = updatedInfo3;
                    var updatedInfo4 = target.ObjectInfo;
                    updatedInfo4.ScriptId = originalOwnScript;
                    target.ObjectInfo = updatedInfo4;
                    // Cancel P's real boat question instead of selecting travel.
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                }
            }
        }
    }
}
