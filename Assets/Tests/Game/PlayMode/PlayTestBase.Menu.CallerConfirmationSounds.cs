// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;
    using NUnit.Framework;
#if PAL3
#endif

    public abstract partial class PlayTestBase
    {
        private protected sealed class CallerConfirmationSoundProbe : IDisposable, ICommandExecutor<PlaySfxCommand>
        {
            private readonly ICommandExecutorRegistry<ICommand> _registry = CommandExecutorRegistry<ICommand>.Instance;
            private readonly ICommandExecutor<PlaySfxCommand>[] _original;
            internal readonly List<PlaySfxCommand> Commands = new();

            internal CallerConfirmationSoundProbe()
            {
                _original = _registry.GetRegisteredExecutors<PlaySfxCommand>().ToArray();
                Assert.That(_original, Is.Not.Empty, "Boot registered the real sound consumers before the dispatch-only spy replaces this interface.");
                try
                {
                    foreach (var handler in _original)
                        _registry.UnRegister<PlaySfxCommand>(handler);
                    _registry.Register<PlaySfxCommand>(this);
                    Assert.That(_registry.GetRegisteredExecutors<PlaySfxCommand>().Single(), Is.SameAs(this));
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Execute(PlaySfxCommand command) => Commands.Add(command); // Never forward to an AudioSource.

            internal void AssertAcceptedAnswers(int count)
            {
#if PAL3
                Assert.That(Commands.Count, Is.EqualTo(count));
                Assert.That(Commands.All(command => command.SfxName == "wa001" && command.LoopCount == 1), Is.True);
#elif PAL3A
                Assert.That(Commands, Is.Empty, "PAL3A does not inherit the independently proven PAL3 dialog sound.");
#endif
            }

            public void Dispose()
            {
                _registry.UnRegister<PlaySfxCommand>(this);
                foreach (var handler in _original)
                    _registry.Register<PlaySfxCommand>(handler);
                CollectionAssert.AreEquivalent(_original, _registry.GetRegisteredExecutors<PlaySfxCommand>().ToArray());
            }
        }
    }
}
