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
    using GamePlay;
    using NUnit.Framework;
    using Script;
    using Script.Patcher;

    // These are real parser/manager/runner tests of the frame-update boundary.
    // The controlled160 sink does not replace the formal q09/Host lifecycle tests.
    public sealed class NativeInteractionScriptTests
    {
        private const ushort Tail = 0x8001;
        private const ushort Other = 0x8002;
        private const ushort Pending = 0x8003;

        [Test]
        public void RegisteredCallInheritsActualChildIdentityUntilItsRealWaitEnds()
        {
            using var host = new Host(Block(51, writer => Call(writer, 52)), Block(52, writer => Wait(writer, 1f)));
            Assert.That(host.Manager.TryAddRegisteredScript(51, out PalScriptRunner parent), Is.True);
            host.Manager.Update(0f);
            var registry = host.Manager.NativeInteractions;
            Assert.That(registry.ScriptCount, Is.EqualTo(2));
            Assert.That(registry.ContainsScript(parent), Is.True);
            registry.Update();
            Assert.That(registry.IsContactClear, Is.False, "The actual child is pending, already in the native-equivalent pool.");
            host.Manager.Update(0f);
            host.Manager.Update(.5f);
            Assert.That(registry.ScriptCount, Is.EqualTo(2));
            Assert.That(host.Manager.IsRunnerActive(parent), Is.True);
            host.Manager.Update(.5f);
            Assert.That(host.Manager.GetNumberOfRunningScripts(), Is.EqualTo(1));
            registry.Update();
            Assert.That(registry.ScriptCount, Is.EqualTo(1));
            Assert.That(registry.ContainsScript(parent), Is.True, "The caller remains registered until its next turn.");
            host.Manager.Update(0f);
            Assert.That(host.Manager.GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(registry.IsContactClear, Is.False, "Actual retirement is not an implicit D-phase cleanup.");
            registry.Update();
            Assert.That(registry.IsContactClear, Is.True);
        }

        [Test]
        public void OrdinaryCallAndItsWaitingChildDoNotAcquireNativeRegistration()
        {
            using var host = new Host(Block(51, writer => Call(writer, 52)), Block(52, writer => Wait(writer, 1f)));
            Assert.That(host.Manager.AddScript(51), Is.True);
            host.Manager.Update(0f);
            host.Manager.Update(0f);
            Assert.That(host.Manager.GetNumberOfRunningScripts(), Is.EqualTo(2));
            Assert.That(host.Manager.NativeInteractions.ScriptCount, Is.Zero);
            Assert.That(host.Manager.NativeInteractions.IsContactClear, Is.True);
        }

        [Test]
        public void EqualScriptIdsRetireByActualPoolIdentityRatherThanCompletedFlag()
        {
            using var host = new Host(Block(51, writer => Wait(writer, 1f)));
            Assert.That(host.Manager.TryAddRegisteredScript(51, out PalScriptRunner first), Is.True);
            host.Manager.Update(0f);
            Assert.That(host.Manager.TryAddRegisteredScript(51, out PalScriptRunner second), Is.True);
            Assert.That(second, Is.Not.SameAs(first));
            // Controlled public runner update isolates native liveness: decoding
            // may finish while the manager still owns the same allocation.
            Assert.That(first.Update(1f), Is.False);
            Assert.That(first.IsCompleted, Is.True);
            Assert.That(host.Manager.IsRunnerActive(first), Is.True);
            var registry = host.Manager.NativeInteractions;
            registry.Update();
            Assert.That(registry.ScriptCount, Is.EqualTo(2));
            host.Manager.Update(0f);
            registry.Update();
            Assert.That(registry.ScriptCount, Is.EqualTo(1));
            Assert.That(registry.ContainsScript(first), Is.False);
            Assert.That(registry.ContainsScript(second), Is.True);
            host.Manager.Update(1f);
            registry.Update();
            Assert.That(registry.IsContactClear, Is.True);
        }

        [Test]
        public void NativeFrameEntryRetiresItsTailAndFinishesOnlyTheInitialSnapshot()
        {
            using var host = new Host(
                Block(51, writer =>
                {
                    Open(writer);
                    Set(writer, Tail);
                }),
                Block(52, writer =>
                {
                    Set(writer, Other);
                    Call(writer, 53);
                }),
                Block(53, writer => Set(writer, Pending)));
            Assert.That(host.Manager.TryAddRegisteredScript(51, out PalScriptRunner opening), Is.True);
            host.Manager.AddScript(52);
            bool observedRetirement = false;
            host.BeforeDispatch = command =>
            {
                if (command is ScriptVarSetValueCommand)
                    observedRetirement |= host.Variables.Get(Tail) == 1 && !host.Manager.IsRunnerActive(opening);
            };
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(Tail), Is.EqualTo(1));
            Assert.That(host.Variables.Get(Other), Is.EqualTo(1));
            Assert.That(observedRetirement, Is.True, "Completed opening runner retires before the next initial allocation updates.");
            Assert.That(host.Variables.Get(Pending), Is.Zero, "New child cannot gain a recursive native frame update.");
            Assert.That(host.Manager.IsRunnerActive(opening), Is.False);
            Assert.That(host.Manager.NativeInteractions.IsContactClear, Is.False);
            host.Manager.NativeInteractions.Update();
            Assert.That(host.Manager.NativeInteractions.IsContactClear, Is.True);
            host.Manager.Update(10f);
            Assert.That(host.Variables.Get(Pending), Is.Zero, "The following outer manager update remains suspended.");
        }

        [Test]
        public void ARealPostFrameWaitRemainsPooledAndRegisteredWhileTheFrameIsOpen()
        {
            using var host = new Host(Block(51, writer =>
            {
                Open(writer);
                Wait(writer, 1f);
                Set(writer, Tail);
            }));
            Assert.That(host.Manager.TryAddRegisteredScript(51, out PalScriptRunner opening), Is.True);
            host.Manager.Update(0f);
            host.Manager.NativeInteractions.Update();
            Assert.That(host.Variables.Get(Tail), Is.Zero);
            Assert.That(host.Manager.IsRunnerActive(opening), Is.True);
            Assert.That(host.Manager.NativeInteractions.IsContactClear, Is.False);
            host.Manager.Update(10f);
            Assert.That(host.Manager.IsRunnerActive(opening), Is.True, "CG does not repeatedly resume the world script manager.");
            host.FrameAlive = false;
            host.Suspended = false;
            host.Manager.Update(1f);
            Assert.That(host.Variables.Get(Tail), Is.EqualTo(1));
            Assert.That(host.Manager.IsRunnerActive(opening), Is.False);
            host.Manager.NativeInteractions.Update();
            Assert.That(host.Manager.NativeInteractions.IsContactClear, Is.True);
        }

        [Test]
        public void AnInvalidFrameOrCombatSuspensionKeepsNormalCompletionDeferral()
        {
            using var host = new Host(Block(51, Open), Block(52, writer => Set(writer, Other)));
            host.FrameAlive = false;
            host.Manager.TryAddRegisteredScript(51, out PalScriptRunner opening);
            host.Manager.AddScript(52);
            host.Manager.Update(0f);
            Assert.That(opening.IsCompleted, Is.True);
            Assert.That(host.Manager.IsRunnerActive(opening), Is.True, "A false native-frame ownership predicate cannot bypass ordinary/Combat suspension.");
            Assert.That(host.Variables.Get(Other), Is.Zero);
            host.Suspended = false;
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(Other), Is.EqualTo(1));
            Assert.That(host.Manager.GetNumberOfRunningScripts(), Is.Zero);
        }

        [Test]
        public void FrameSceneSourceRestoresNewCallsWithoutReplacingExistingDecoderInstances()
        {
            using var host = new Host();
            var worldSource = new SceFile(Array.Empty<SceIndex>(), new[]
            {
                Block(3100, writer => { Open(writer);
                Set(writer, Tail);
                Call(writer, 3101); }),
                Block(3101, writer => Set(writer, Other)),
            }, 936);
            var frameSource = new SceFile(Array.Empty<SceIndex>(), new[]
            {
                Block(3101, writer => Set(writer, Pending)),
            }, 936);
            host.Manager.LoadNativeFrameSceneSource(worldSource, "q09.sce");
            NativeSceneScriptSource saved = host.Manager.CaptureNativeFrameSceneSource();
            host.BeforeDispatch = command =>
            {
                if (command is MiniGameStartGhostHuntingCommand)
                    host.Manager.LoadNativeFrameSceneSource(frameSource, "y01.sce");
            };
            Assert.That(host.Manager.TryAddRegisteredScript(3100, out PalScriptRunner opening), Is.True);
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(Tail), Is.EqualTo(1), "The opening decoder keeps its original world bytes.");
            Assert.That(host.Variables.Get(Pending), Is.Zero, "Its frame-source child is pending until a later permitted pass.");
            Assert.That(host.Manager.IsRunnerActive(opening), Is.True, "An explicit real child wait remains alive.");
            host.Manager.RestoreNativeFrameSceneSource(saved);
            host.FrameAlive = false;
            host.Suspended = false;
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(Pending), Is.EqualTo(1), "Already-created child keeps its own frame-source decoder after restore.");
            Assert.That(host.Variables.Get(Other), Is.Zero);
            Assert.That(host.Manager.IsRunnerActive(opening), Is.True);
            host.Manager.Update(0f);
            Assert.That(host.Manager.GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(host.Manager.AddScript(3101), Is.True);
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(Other), Is.EqualTo(1), "A new interaction/CALL resolves the restored actual source, not y01.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NativeFrameRetiringAnInitializerCannotAdvanceAnUnrelatedCall(bool hasWaitingScript)
        {
            using var host = new Host(Block(50, writer => Wait(writer, 10f)),
                Block(51, writer => Call(writer, 52)), Block(52, writer => Set(writer, Other)));
            if (hasWaitingScript)
                host.Manager.AddScript(50);
            var initializer = Block(3102, Open);
            var source = new SceFile(Array.Empty<SceIndex>(), new[] { initializer }, 936);
            Assert.That(host.Manager.TryStartSceneScript(source, initializer.Description, out _), Is.True);
            host.Manager.Update(0f);
            Assert.That(host.Suspended, Is.True);
            Assert.That(host.Manager.GetNumberOfRunningScripts(), Is.EqualTo(hasWaitingScript ? 1 : 0));

            host.FrameAlive = false;
            host.Suspended = false;
            host.Manager.AddScript(51);
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(Other), Is.Zero);
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(Other), Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SceneInitializerFlushDependsOnLiveNativeFrameOwnership(bool frameAlive)
        {
            using var host = new Host(
                Block(51, Open), Block(52, writer => Set(writer, Other)));
            SceScriptBlock initializer = Block(3102, writer => Set(writer, Pending));
            var source = new SceFile(Array.Empty<SceIndex>(), new[] { initializer }, 936);
            host.BeforeDispatch = command =>
            {
                if (command is ScriptVarSetValueCommand { Variable: Other })
                {
                    // Isolate frame ownership from the separate suspension gate.
                    host.FrameAlive = frameAlive;
                    host.Suspended = false;
                    Assert.That(host.Manager.TryStartSceneScript(source, initializer.Description, out _, "redirect.sce"), Is.True);
                }
            };
            host.Manager.AddScript(51);
            host.Manager.AddScript(52);
            host.Manager.Update(0f);
            Assert.That(host.Variables.Get(Other), Is.EqualTo(1));
            if (frameAlive)
            {
                Assert.That(host.Variables.Get(Pending), Is.Zero);
                Assert.That(host.Manager.GetNumberOfRunningScripts(), Is.EqualTo(1));
                host.FrameAlive = false;
                host.Manager.Update(0f);
            }
            Assert.That(host.Variables.Get(Pending), Is.EqualTo(1));
            Assert.That(host.Manager.GetNumberOfRunningScripts(), Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NativeInputWritesReplaceTheOldBaselineButPreserveLaterScriptCancellationOwnership(bool laterNativeWrite)
        {
            using var host = new Host(Block(51, writer =>
            {
                Input(writer, false);
                Open(writer);
                Input(writer, false);
                Wait(writer, 30f);
            }));
            using var data = new PlayerActorManager(host.Manager);
            data.Execute(new PlayerEnableInputCommand(1));
            host.BeforeDispatch = command =>
            {
                if (command is MiniGameStartGhostHuntingCommand)
                {
                    Assert.That(data.IsPlayerInputEnabled(), Is.False, "The actual opening script disabled input before160.");
                    // Native CG SceneLoad/Init writes1 without dispatching world
                    // PGP/GameState changes. This is the actual data executor.
                    data.Execute(new PlayerEnableInputCommand(1));
                }
            };
            host.Manager.TryAddRegisteredScript(51, out PalScriptRunner source);
            host.Manager.Update(0f);
            Assert.That(host.Manager.IsRunnerActive(source), Is.True);
            Assert.That(data.IsPlayerInputEnabled(), Is.False, "A real decoded27(false) AFTER160 remains the last writer.");
            if (laterNativeWrite)
            {
                // Even an equal false value is a NEW native last writer. It
                // must not be debounced or undone by canceling an older script.
                data.Execute(new PlayerEnableInputCommand(0));
            }
            host.Manager.CancelServiceScripts(null, source);
            Assert.That(host.Manager.IsRunnerActive(source), Is.False);
            Assert.That(data.IsPlayerInputEnabled(), Is.EqualTo(!laterNativeWrite),
                "Without a later native writer cancellation restores the nativeLoad1 baseline; with it the newer0 remains authoritative.");
        }

        [TestCase(0, false)]
        [TestCase(1, true)]
        [TestCase(2, false)]
        public void NativeFrameInputUsesExactOneAndRetainsDecodedScriptOwner(int argument, bool expected)
        {
            using var host = new Host(Block(51, writer =>
            {
                Op(writer, 27);
                writer.Write(argument);
                Wait(writer, 30f);
            }));
            using var data = new PlayerActorManager(host.Manager);
            data.Execute(new PlayerEnableInputCommand(1));
            host.InterceptDispatch = command =>
            {
                if (command is not PlayerEnableInputCommand input)
                    return false;
                // Match the formal frame's direct data sink, preserving the
                // exact command instance known to ScriptManager's owner map.
                data.ExecuteNativeFrameInput(input);
                return true;
            };
            host.Manager.TryAddRegisteredScript(51, out PalScriptRunner source);
            host.Manager.Update(0f);
            Assert.That(data.IsPlayerInputEnabled(), Is.EqualTo(expected));
            Assert.That(host.Manager.IsRunnerActive(source), Is.True);
            host.Manager.CancelServiceScripts(null, source);
            Assert.That(data.IsPlayerInputEnabled(), Is.True,
                "Canceling the real decoded writer must restore its original enabled baseline.");
            Assert.That(host.Manager.IsRunnerActive(source), Is.False);
        }

        private sealed class Host : IDisposable
        {
            internal readonly UserVariableManager Variables = new();
            internal readonly ScriptManager Manager;
            internal Action<ICommand> BeforeDispatch;
            internal Func<ICommand, bool> InterceptDispatch;
            internal bool Suspended;
            internal bool FrameAlive = true;
            private readonly CommandDispatcher<ICommand> _dispatcher = new(CommandExecutorRegistry<ICommand>.Instance);

            internal Host(params SceScriptBlock[] blocks)
            {
                var file = new SceFile(Array.Empty<SceIndex>(), blocks, 936);
                var resolver = new SceCommandTypeResolver();
                resolver.Init();
                Manager = new ScriptManager(file, file, Variables, new SceCommandParser(resolver), new NoPatches(), Dispatch);
                Manager.SuspendUpdates = () => Suspended;
            }

            private void Dispatch(ICommand command)
            {
                BeforeDispatch?.Invoke(command);
                if (InterceptDispatch?.Invoke(command) == true)
                    return;
                if (command is MiniGameStartGhostHuntingCommand)
                {
                    Suspended = true;
                    Manager.ContinueCurrentUpdateForNativeFrame(() => FrameAlive);
                }
                _dispatcher.TryDispatchAndExecute(command);
            }

            public void Dispose()
            {
                Manager.Dispose();
                Variables.Dispose();
            }
        }

        private sealed class NoPatches : IPalScriptPatcher
        {
            public Dictionary<string, ICommand> PatchedCommands { get; } = new();
        }

        private static SceScriptBlock Block(uint id, Action<BinaryWriter> write)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
                write(writer);
            return new SceScriptBlock
            {
                Id = id,
                Description = "Native interaction frame boundary",
                ScriptData = stream.ToArray(),
                UserVariables = Array.Empty<SceUserVarInfo>(),
            };
        }

        private static void Op(BinaryWriter writer, ushort id, ushort mask = 0)
        {
            writer.Write(id);
            writer.Write(mask);
        }

        private static void Open(BinaryWriter writer) => Op(writer, 160);

        private static void Call(BinaryWriter writer, int id)
        {
            Op(writer, 16);
            writer.Write(id);
        }

        private static void Wait(BinaryWriter writer, float seconds)
        {
            Op(writer, 1);
            writer.Write(seconds);
        }

        private static void Input(BinaryWriter writer, bool enabled)
        {
            Op(writer, 27);
            writer.Write(enabled ? 1 : 0);
        }

        private static void Set(BinaryWriter writer, ushort variable)
        {
            Op(writer, 13, 1);
            writer.Write(1);
            writer.Write(variable);
        }
    }
}
#endif
