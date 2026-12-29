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
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using GamePlay;
    using GameSystems.MiniGames;
    using NUnit.Framework;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MapPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator FlyInitializationFailureCancelsItsScriptOwnerAndPreservesUnrelatedScripts()
        {
            yield return BootAndEnter();
            using var world = new FlyWorldScope();
            var scripts = Get<ScriptManager>();
            var host = Get<MiniGameHost>();
            var states = Get<GameStateManager>();
            var variables = Get<IUserVariableStore<ushort, int>>();
            var file = (SceFile)Field(scripts, "_currentSceFile");
            const uint ownerId = 64387, otherId = 64388;
            const ushort ownerTail = 0xf6d1, otherTail = 0xf6d2;
            int oldOwner = variables.Get(ownerTail), oldOther = variables.Get(otherTail);
            Func<Texture2D> capture = host.Runtime.Context.CaptureFlyBackground;
            Assert.That(file.ScriptBlocks.ContainsKey(ownerId) || file.ScriptBlocks.ContainsKey(otherId), Is.False);
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
            try
            {
                variables.Set(ownerTail, 0);
                variables.Set(otherTail, 0);
                foreach (var entry in new[] { (Id: ownerId, Marker: ownerTail), (Id: otherId, Marker: otherTail) })
                {
                    using var stream = new MemoryStream();
                    using var writer = new BinaryWriter(stream);
                    writer.Write(entry.Id == ownerId ? (ushort)105 : (ushort)1);
                    writer.Write((ushort)0);
                    if (entry.Id == otherId)
                        writer.Write(30f);
                    writer.Write((ushort)13);
                    writer.Write((ushort)1);
                    writer.Write(99);
                    writer.Write(entry.Marker);
                    file.ScriptBlocks.Add(entry.Id, new SceScriptBlock
                    {
                        Id = entry.Id,
                        Description = "Controlled failed Fly admission and independent waiting script",
                        ScriptData = stream.ToArray(),
                        UserVariables = Array.Empty<SceUserVarInfo>(),
                    });
                }
                const string fault = "Controlled production Fly script admission failure";
                host.Runtime.Context.CaptureFlyBackground = () => throw new IOException(fault);
                Assert.That(scripts.TryAddScript(otherId, false, out var other), Is.True);
                Assert.That(scripts.TryAddScript(ownerId, false, out var owner), Is.True);
                Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
                var failure = Assert.Throws<System.Reflection.TargetInvocationException>(() => scripts.Update(0f));
                Assert.That(failure.InnerException, Is.TypeOf<IOException>());
                Assert.That(failure.InnerException.Message, Is.EqualTo(fault));
                Assert.That(host.Current, Is.Null);
                Assert.That(scripts.IsRunnerActive(owner), Is.False);
                Assert.That(scripts.IsRunnerActive(other), Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene), "The unrelated script still owns a cutscene, with no empty UI left behind.");
                Assert.That(variables.Get(ownerTail), Is.Zero);
                scripts.Update(0f);
                scripts.Update(30f);
                Assert.That(variables.Get(ownerTail), Is.Zero);
                Assert.That(variables.Get(otherTail), Is.EqualTo(99));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }
            finally
            {
                host.Runtime.Context.CaptureFlyBackground = capture;
                Call(scripts, "ClearScripts");
                file.ScriptBlocks.Remove(ownerId);
                file.ScriptBlocks.Remove(otherId);
                variables.Set(ownerTail, oldOwner);
                variables.Set(otherTail, oldOther);
                states.TryGoToState(GameState.Gameplay);
            }
        }

        private sealed class FlyWorldScope : IDisposable
        {
            private readonly SaveManager _saves = Get<SaveManager>();
            private readonly GameSaveSnapshot _snapshot;
            private readonly bool _autoSave;
            private readonly bool _input;

            internal FlyWorldScope()
            {
                // Cleanup memento only; this is not a save/load coverage leg.
                _snapshot = (GameSaveSnapshot)Call(_saves, "CaptureSnapshot");
                _autoSave = _saves.IsAutoSaveEnabled;
                _input = Get<PlayerActorManager>().IsPlayerInputEnabled();
                _saves.IsAutoSaveEnabled = false;
            }

            public void Dispose()
            {
                try
                {
                    Pal3.Instance.Execute(new ResetGameStateCommand());
                }
                finally
                {
                    try
                    {
                        Call(_saves, "RestoreProgressState", _snapshot);
                        var state = Get<SceneStateManager>();
                        state.RestoreOverrides(_snapshot.World);
                        state.RestoreMonsters(_snapshot.Monsters);
                        state.NativeArchiveQueries.Restore(_snapshot.NativeArchiveQueries);
                        state.RestoreNativeType17Semantics(_snapshot.NativeType17Semantics);
                        state.RestoreCompatibility(_snapshot.Compatibility ?? LegacySaveCompatibility.None);
                        Pal3.Instance.Execute(new EffectShowSnowCommand(_snapshot.SnowActive ? 1 : 0));
                        Get<PlayerActorManager>().Execute(new ActorEnablePlayerControlCommand(_snapshot.Player));
                        Get<PlayerActorManager>().Execute(new PlayerEnableInputCommand(_input ? 1 : 0));
                    }
                    finally { _saves.IsAutoSaveEnabled = _autoSave; }
                }
            }
        }
    }
}
#endif
