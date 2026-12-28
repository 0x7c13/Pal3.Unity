// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using Script.Waiter;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ChoiceScrollNeverCommitsTheTouchedAnswer()
        {
            yield return BootAndEnter();
            var touch = Touchscreen.current ?? CreateTestDevice<Touchscreen>();
            var dialogue = Get<DialogueManager>();
            Pal3.Instance.Execute(new DialogueAddSelectionsCommand(Enumerable.Range(1, 18).Select(i => (object)$"前往第 {i} 处").ToArray()));
            yield return null;
            yield return null;
            var view = Field(dialogue, "_view");
            var hud = (UI.Field.FieldHud)Field(view, "_hud");
            var rows = (UnityEngine.UIElements.VisualElement)Field(view, "_rows");
            Vector2 middle = hud.ScreenPoint(rows.worldBound.center);
            yield return DragMenuRow(touch, middle, middle + Vector2.up * 180);
            Assert.That(DialogueRows(dialogue).Count, Is.EqualTo(18));
            Assert.That((float)Field(view, "_offset"), Is.GreaterThan(0));
            dialogue.Execute(new ResetGameStateCommand());
        }

        private sealed class WaiterCapture : IDisposable, ICommandExecutor<ScriptRunnerAddWaiterRequest>
        {
            internal IScriptRunnerWaiter LastWaiter
            {
                get;
                private set;
            }

            internal WaiterCapture()
            {
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(ScriptRunnerAddWaiterRequest command)
            {
                LastWaiter = command.Waiter;
            }

            public void Dispose()
            {
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            }
        }
    }
}
