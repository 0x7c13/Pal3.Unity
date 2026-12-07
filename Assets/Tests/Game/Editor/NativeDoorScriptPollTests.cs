// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using NUnit.Framework;
    using Script;
    using Script.Patcher;
    using Script.Waiter;

    public sealed class NativeDoorScriptPollTests
    {
        private const ushort AfterDoor = 0x8001;
        private const ushort InsideGroup = 0x8002;

        [TestCase(false)]
        [TestCase(true)]
        public void ReadyNativeObjectsConsumeAPollBeforeDecodingWithoutInterruptingTheCommandGroup(bool group)
        {
            using var host = new PollHost(group);
            host.Manager.AddScript(51);
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(AfterDoor), Is.Zero);
            Assert.That(host.Variables.Get(InsideGroup), Is.EqualTo(group ? 1 : 0),
                "Native87 registers an ordinary group waiter rather than interrupting mode2.");
            Assert.That(host.QueryCalls, Is.Zero);
            host.Manager.Update(.5f);
            Assert.That(host.QueryCalls, Is.EqualTo(1));
            Assert.That(host.Variables.Get(AfterDoor), Is.Zero,
                "The native waitlist-removal update does not resume instruction decoding.");
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(AfterDoor), Is.EqualTo(1));
            Assert.That(host.QueryCalls, Is.EqualTo(1));
        }

        [Test]
        public void AZeroStateKeepsTheScriptBlockedUntilANativeReadyPollAndTheFollowingUpdate()
        {
            using var host = new PollHost(false);
            host.Manager.AddScript(51);
            host.Manager.Update(0f);
            // This controls the native query between script updates. It is not
            // a claim that any installed POL87 command follows this branch.
            host.NativeState = 0;
            host.Manager.Update(1f);
            host.Manager.Update(1f);
            Assert.That(host.Variables.Get(AfterDoor), Is.Zero);
            Assert.That(host.QueryCalls, Is.EqualTo(2));
            host.NativeState = 2;
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(AfterDoor), Is.Zero);
            Assert.That(host.QueryCalls, Is.EqualTo(3));
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(AfterDoor), Is.EqualTo(1));
        }

        [Test]
        public void ReturningToZeroAfterNativeRemovalDoesNotReinsertTheObjectIntoTheWaitlist()
        {
            using var host = new PollHost(false);
            host.Manager.AddScript(51);
            host.Manager.Update(0f);
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(AfterDoor), Is.Zero);
            host.NativeState = 0;
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(AfterDoor), Is.EqualTo(1));
            Assert.That(host.QueryCalls, Is.EqualTo(1),
                "The original waitlist has already removed the object, so later state changes cannot delay decoding.");
        }

        private sealed class PollHost : IDisposable
        {
            private readonly CommandDispatcher<ICommand> _dispatcher = new(CommandExecutorRegistry<ICommand>.Instance);

            internal readonly UserVariableManager Variables = new();
            internal readonly ScriptManager Manager;
            internal byte NativeState = 2;
            internal int QueryCalls;

            internal PollHost(bool group)
            {
                byte[] bytes = Script(group);
                var block = new SceScriptBlock
                {
                    Id = 51,
                    Description = "Native object wait polling",
                    ScriptData = bytes,
                    UserVariables = Array.Empty<SceUserVarInfo>(),
                };
                var file = new SceFile(Array.Empty<SceIndex>(), new[] { block }, 936);
                var resolver = new SceCommandTypeResolver();
                resolver.Init();
                Manager = new ScriptManager(file, file, Variables, new SceCommandParser(resolver), new NoPatches(), Dispatch);
            }

            private void Dispatch(ICommand command)
            {
                if (command is SceneOpenDoorCommand)
                {
                    Assert.That(Manager.ExecutingScript, Is.Not.Null);
                    Manager.ExecutingScript.Execute(new ScriptRunnerAddWaiterRequest(new WaitForNativeObjectPoll(() =>
                    {
                        QueryCalls++;
                        return NativeState == 0;
                    })));
                }
                _dispatcher.TryDispatchAndExecute(command);
            }

            void IDisposable.Dispose()
            {
                Manager.Dispose();
                Variables.Dispose();
            }
        }

        private sealed class NoPatches : IPalScriptPatcher
        {
            public Dictionary<string, ICommand> PatchedCommands { get; } = new();
        }

        private static byte[] Script(bool group)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
            {
                if (group)
                {
                    writer.Write((ushort)2);
                    writer.Write((ushort)0);
                    writer.Write(2);
                }
                writer.Write((ushort)87);
                writer.Write((ushort)0);
                writer.Write(9);
                if (group)
                {
                    Set(writer, InsideGroup);
                    writer.Write((ushort)2);
                    writer.Write((ushort)0);
                    writer.Write(1);
                }
                Set(writer, AfterDoor);
            }
            return stream.ToArray();
        }

        private static void Set(BinaryWriter writer, ushort variable)
        {
            writer.Write((ushort)13);
            writer.Write((ushort)1);
            writer.Write(1);
            writer.Write(variable);
        }
    }
}
#endif
