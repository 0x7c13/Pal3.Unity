// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Text;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Trading;
    using NUnit.Framework;
    using Script;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class OperationFeedbackSoundProbe : IDisposable, ICommandExecutor<PlaySfxCommand>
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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MenuClickAudioFieldPortraitOpensMenuOnce()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var hud = Get<UI.TouchControlUIManager>();
            hud.Update();
            var portrait = ((UI.FieldControlView)Field(hud, "_view")).MenuButton;
            using var sounds = new OperationFeedbackSoundProbe();
            try
            {
                yield return ActivatePoint(portrait.Bounds.center, "touch");
                Assert.That(menu.IsOpen, Is.True);
                sounds.ExpectOnce("wa001");
                portrait.Clicked?.Invoke();
                Assert.That(sounds.Commands, Is.Empty);
                Assert.That(menu.IsOpen, Is.True);
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OperationFeedbackAudioRealSfxPathsResolveExistingWavFiles()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();

            var resources = Get<GameResourceProvider>();
            string[] ids =
            {
                MainMenu.NativeSfxSave,
                "wa002", "wa003", "wa004", "wa005", "wa016", "wa030",
#if PAL3
                "wa026", "wa027",
#endif
                TradingManager.NativeTradeSuccessSfxName,
                InventoryManager.NativeItemObtainSfxName,
            };

            foreach (string id in ids)
            {
                string path = resources.GetSfxFilePath(id);
                Assert.That(File.Exists(path), Is.True, $"Resolved SFX file must exist on disk: {path}");
                byte[] header = File.ReadAllBytes(path);
                Assert.That(header.Length, Is.GreaterThanOrEqualTo(44), path);
                Assert.That(Encoding.ASCII.GetString(header, 0, 4), Is.EqualTo("RIFF"), path);
                Assert.That(Encoding.ASCII.GetString(header, 8, 4), Is.EqualTo("WAVE"), path);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OperationFeedbackAudioKeyItemObtainPlaysWa006OnceAtVisibleBoundaryWithoutLayering()
        {
            yield return BootAndEnter();
            AssertQaAudioMuted();

            var resources = Get<GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            Dictionary<int, int> savedItems = inventory.GetAllItems().ToDictionary(item => item.Key, item => item.Value);
            int savedMoney = inventory.GetTotalMoney();

            int[] sampleIds = resources.GetGameItemInfos().Values
                .Where(item => item.Id > 0 && !string.IsNullOrWhiteSpace(item.Name) &&
                    InventoryManager.GetScriptRewardCompanions((int)item.Id).Length == 0)
                .OrderByDescending(item => item.Type == ItemType.Plot)
                .ThenBy(item => item.Id)
                .Select(item => (int)item.Id)
                .Take(2)
                .ToArray();
            Assert.That(sampleIds.Length, Is.EqualTo(2));

            MethodInfo executeScriptCommand = typeof(ScriptManager)
                .GetMethod("ExecuteScriptCommand", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(executeScriptCommand, Is.Not.Null);

            using var sounds = new OperationFeedbackSoundProbe();
            try
            {
                // Single visible key-item grant dispatches wa006 once.
                yield return null;
                sounds.Commands.Clear();
                Pal3.Instance.Execute(new InventoryAddItemCommand(sampleIds[0], 1));
                CollectionAssert.AreEqual(new[] { InventoryManager.NativeItemObtainSfxName }, sounds.Names());
                Assert.That(sounds.Commands[0].LoopCount, Is.EqualTo(1));

                // Same-frame multi-item + money batch deduplicates to one wa006.
                yield return null;
                sounds.Commands.Clear();
                Pal3.Instance.Execute(new InventoryAddItemCommand(sampleIds[0], 1));
                Pal3.Instance.Execute(new InventoryAddItemCommand(sampleIds[1], 1));
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(50));
                CollectionAssert.AreEqual(new[] { InventoryManager.NativeItemObtainSfxName }, sounds.Names());

                // Next frame positive money grant dispatches wa006 once.
                yield return null;
                sounds.Commands.Clear();
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(25));
                CollectionAssert.AreEqual(new[] { InventoryManager.NativeItemObtainSfxName }, sounds.Names());

                // Negative money command stays silent.
                yield return null;
                sounds.Commands.Clear();
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(-10));
                Assert.That(sounds.Commands, Is.Empty);

                // Low-level TryAdd and RestoreInventory stay silent.
                yield return null;
                sounds.Commands.Clear();
                Assert.That(inventory.TryAdd(sampleIds[0], 1), Is.True);
                inventory.RestoreInventory(savedMoney, savedItems);
                Assert.That(sounds.Commands, Is.Empty);

                // Faded-out screen suppresses wa006; fade-in restores it.
                yield return null;
                sounds.Commands.Clear();
                Pal3.Instance.Execute(new CameraFadeOutCommand());
                Assert.That(camera.IsScreenFadedOut, Is.True);
                Pal3.Instance.Execute(new InventoryAddItemCommand(sampleIds[0], 1));
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(10));
                Assert.That(sounds.Commands, Is.Empty);
                yield return camera.FadeForRest(fadeIn: true, out _);
                Assert.That(camera.IsScreenFadedOut, Is.False);

                // Explicit script PlaySfxCommand("wa006", 1) + InventoryAddItemCommand never double-layers in either order.
                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 1) });
                executeScriptCommand.Invoke(null, new object[] { new InventoryAddItemCommand(sampleIds[0], 1) });
                CollectionAssert.AreEqual(new[] { InventoryManager.NativeItemObtainSfxName }, sounds.Names());

                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new InventoryAddItemCommand(sampleIds[1], 1) });
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 1) });
                CollectionAssert.AreEqual(new[] { InventoryManager.NativeItemObtainSfxName }, sounds.Names());

                // Pure script-owned PlaySfxCommand calls without an inventory grant are not suppressed.
                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 1) });
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 1) });
                CollectionAssert.AreEqual(
                    new[] { InventoryManager.NativeItemObtainSfxName, InventoryManager.NativeItemObtainSfxName },
                    sounds.Names());

                // Script LoopCount == 0 (start loop) passes through and prevents same-frame inventory wa006 layering.
                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 0) });
                executeScriptCommand.Invoke(null, new object[] { new InventoryAddItemCommand(sampleIds[0], 1) });
                Assert.That(sounds.Commands.Count, Is.EqualTo(1));
                Assert.That(sounds.Commands[0].SfxName, Is.EqualTo(InventoryManager.NativeItemObtainSfxName));
                Assert.That(sounds.Commands[0].LoopCount, Is.EqualTo(0));

                // Script LoopCount == -1 (stop loop) passes through and does NOT suppress subsequent same-frame inventory wa006.
                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, -1) });
                executeScriptCommand.Invoke(null, new object[] { new InventoryAddItemCommand(sampleIds[1], 1) });
                Assert.That(sounds.Commands.Count, Is.EqualTo(2));
                Assert.That(sounds.Commands[0].LoopCount, Is.EqualTo(-1));
                Assert.That(sounds.Commands[1].LoopCount, Is.EqualTo(1));

                // Inventory one-shot does NOT swallow subsequent script loop-start (0) or stop (-1) in the same frame.
                yield return null;
                sounds.Commands.Clear();
                executeScriptCommand.Invoke(null, new object[] { new InventoryAddItemCommand(sampleIds[0], 1) });
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, 0) });
                executeScriptCommand.Invoke(null, new object[] { new PlaySfxCommand(InventoryManager.NativeItemObtainSfxName, -1) });
                Assert.That(sounds.Commands.Select(command => command.LoopCount).ToArray(), Is.EqualTo(new[] { 1, 0, -1 }));
            }
            finally
            {
                if (camera.IsScreenFadedOut)
                {
                    camera.CancelRestFade();
                    Pal3.Instance.Execute(new CameraFadeInCommand());
                }

                inventory.RestoreInventory(savedMoney, savedItems);
            }

            AssertQaAudioMuted();
        }

    }
}
