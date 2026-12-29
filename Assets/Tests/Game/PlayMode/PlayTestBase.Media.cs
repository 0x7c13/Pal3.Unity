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
    using Audio;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;
    using NUnit.Framework;
    using UnityEngine;

    public abstract partial class PlayTestBase
    {
#if PAL3
        private protected static object[] Native2DBindings(AudioManager audio) =>
            ((IEnumerable)Field(audio, "_native2DSoundBindings")).Cast<object>().ToArray();
#endif

        private protected sealed class OperationFeedbackSoundProbe : IDisposable, ICommandExecutor<PlaySfxCommand>
        {
            private readonly ICommandExecutorRegistry<ICommand> _registry = CommandExecutorRegistry<ICommand>.Instance;
            private readonly ICommandExecutor<PlaySfxCommand>[] _original;
            internal readonly List<PlaySfxCommand> Commands = new();

            internal OperationFeedbackSoundProbe()
            {
                _original = _registry.GetRegisteredExecutors<PlaySfxCommand>().ToArray();
                Assert.That(_original, Is.Not.Empty,
                    "Boot must register the real PlaySfxCommand executor before the dispatch-only spy replaces it.");
                try
                {
                    foreach (ICommandExecutor<PlaySfxCommand> handler in _original)
                    {
                        _registry.UnRegister<PlaySfxCommand>(handler);
                    }

                    _registry.Register<PlaySfxCommand>(this);
                    Assert.That(_registry.GetRegisteredExecutors<PlaySfxCommand>().Single(), Is.SameAs(this));
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Execute(PlaySfxCommand command)
            {
                // Observe synchronous command dispatch only. Never forward to AudioManager or an AudioSource.
                Commands.Add(command);
            }

            internal string[] Names() => Commands.Select(command => command.SfxName).ToArray();

            internal void ExpectOnce(string name)
            {
                CollectionAssert.AreEqual(new[] { name }, Names());
                Assert.That(Commands[0].LoopCount, Is.EqualTo(1));
                Commands.Clear();
            }

            public void Dispose()
            {
                _registry.UnRegister<PlaySfxCommand>(this);
                foreach (ICommandExecutor<PlaySfxCommand> handler in _original)
                {
                    _registry.Register<PlaySfxCommand>(handler);
                }

                CollectionAssert.AreEquivalent(_original, _registry.GetRegisteredExecutors<PlaySfxCommand>().ToArray());
            }
        }

        private protected sealed class VideoLifecycleErrors : IDisposable
        {
            private readonly List<string> _errors = new();

            internal VideoLifecycleErrors() => Application.logMessageReceived += Record;

            private void Record(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception or LogType.Assert)
                    _errors.Add(message + "\n" + stack);
            }

            public void Dispose()
            {
                Application.logMessageReceived -= Record;
                Assert.That(_errors, Is.Empty);
            }
        }
    }
}
