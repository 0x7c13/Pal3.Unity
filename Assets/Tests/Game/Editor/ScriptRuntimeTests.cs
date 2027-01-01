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
    using Command;
    using Command.Extensions;
    using Constants;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Gdb;
    using Core.FileSystem;
    using Engine.Services;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Core.DataReader.Sce;
    using NUnit.Framework;
    using GamePlay;
    using Script;
    using Script.Patcher;
    using Script.Waiter;
    using UnityEngine.TestTools;

    public sealed class ScriptRuntimeTests
    {
        private const ushort Marker = 0x8001;
        private const ushort OtherMarker = 0x8002;
        private Host _host;

        [TearDown]
        public void TearDown() => _host?.Dispose();

        [TestCase(false)]
        [TestCase(true)]
        public void CommandTraceRespectsSwitchWithoutChangingWaitOrResult(bool enabled)
        {
            bool previous = PalScriptRunner.TraceCommands;
            var traces = new List<string>();

            void Capture(string message, string stackTrace, UnityEngine.LogType type)
            {
                if (message.StartsWith("[PalScriptRunner] System Script ", StringComparison.Ordinal))
                {
                    traces.Add(message);
                }
            }

            UnityEngine.Application.logMessageReceived += Capture;
            try
            {
                PalScriptRunner.TraceCommands = enabled;
                _host = new Host(Block(51, Bytes(w =>
                {
                    Wait(w, 1);
                    Set(w, Marker, 42);
                })));
                _host.Manager.AddScript(51);
                _host.Manager.Update(0);
                _host.Manager.Update(0.5f);
                Assert.That(_host.Variables.Get(Marker), Is.Zero);
                _host.Manager.Update(0.5f);
                Assert.That(_host.Variables.Get(Marker), Is.EqualTo(42));
                Assert.That(_host.Completions, Is.EqualTo(1));
                Assert.That(traces, Has.Count.EqualTo(enabled ? 2 : 0));
                if (enabled)
                {
                    Assert.That(traces[0], Does.Contain("[51 Script runtime regression] [0]: ScriptRunnerWaitUntilTime [1]"));
                    Assert.That(traces[0], Does.Contain("\"Time\":1"));
                    Assert.That(traces[1], Does.Contain("[8]:").And.Contain("[13]").And.Contain("42"));
                }
            }
            finally
            {
                UnityEngine.Application.logMessageReceived -= Capture;
                PalScriptRunner.TraceCommands = previous;
            }
        }

        [TestCase(6, -1, 1)]
        [TestCase(7, 1, -1)]
        [TestCase(10, -1, 1)]
        [TestCase(11, 1, -1)]
        public void OrderedScriptComparisonsUseUnsignedValues(int opcode, int value, int operand)
        {
            var script = Bytes(w =>
            {
                Op(w, 5);
                w.Write(0);
                Op(w, (ushort)opcode, 1);
                w.Write(operand);
                w.Write(Marker);
                Op(w, 12);
                w.Write(int.MaxValue);
                Set(w, OtherMarker, 1);
            });
            _host = new Host(Block(51, script));
            _host.Variables.Set(Marker, value);
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(1));
        }

        [Test]
        public void TwoVariableComparisonUsesTheSameUnsignedOrdering()
        {
            var script = Bytes(w =>
            {
                Op(w, 5);
                w.Write(0);
                Op(w, 10, 3);
                w.Write(OtherMarker);
                w.Write(Marker);
                Op(w, 12);
                w.Write(int.MaxValue);
                Set(w, Marker, 1);
            });
            _host = new Host(Block(51, script));
            _host.Variables.Set(Marker, -1);
            _host.Variables.Set(OtherMarker, 1);
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
        }

        [TestCase(1, false)]
        [TestCase(2, true)]
        public void ConditionClearAndInvertBypassTheCurrentBooleanOperator(int operation, bool clear)
        {
            _host = new Host(Block(51, Bytes(w =>
            {
                Op(w, 5);
                w.Write(operation);
                if (clear)
                {
                    Op(w, 8, 1);
                    w.Write(0);
                    w.Write(Marker);
                    Op(w, 4);
                }
                Op(w, 18);
                Op(w, 12);
                w.Write(int.MaxValue);
                Set(w, OtherMarker, 1);
            })));
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(1));
        }

        [TestCase(int.MinValue, 1, int.MaxValue)]
        [TestCase(4, -7, 11)]
        public void SubtractCommandPreservesNativeSignedWraparound(int initial, int amount, int expected)
        {
            _host = new Host(Block(51, Bytes(w =>
            {
                Set(w, Marker, initial);
                Op(w, 15, 1);
                w.Write(amount);
                w.Write(Marker);
            })));
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(expected));
        }

#if PAL3A
        [Test]
        public void NativeEmptyHandlersPreserveTheFollowingInstructionAndDoNotWait()
        {
            using var legacy = new Pal3ALegacyCommandExecutor(null, null, null, null);
            _host = new Host(Block(51, Bytes(w =>
            {
                foreach (ushort id in new ushort[] { 101, 103, 104, 105, 106, 107, 108, 120, 121, 122, 123, 127, 129 })
                {
                    Op(w, id);
                    int count = id is 104 or 105 ? 0 : id == 127 ? 2 : 1;
                    for (int index = count - 1; index >= 0; index--)
                        w.Write(100 + index);
                }
                Set(w, Marker, 7);
            })));
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(7));
            Assert.That(legacy.LastUnavailableNativeState, Is.Zero);
        }
#endif

        [Test]
        public void GroupTimersAdvanceConcurrently()
        {
            var script = Bytes(w => { Mode(w, 2); Wait(w, 1); Wait(w, 1.5f); Mode(w, 1); Set(w, Marker, 1); });
            _host = new Host(Block(51, script));
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            _host.Manager.Update(1.6f);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
        }

        [Test]
        public void PendingScriptsRunInRegistrationOrderAfterExistingRunners()
        {
            _host = new Host(
                Block(51, Bytes(w =>
                {
                    Wait(w, 1);
                    Set(w, Marker, 1);
                })),
                Block(52, Bytes(w => Set(w, Marker, 2))),
                Block(53, Bytes(w => Set(w, Marker, 3))));
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            _host.Manager.AddScript(52);
            _host.Manager.AddScript(53);
            _host.Manager.Update(2);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(3));
        }

        [Test]
        public void InterruptingWaiterPausesTheGroupAndOtherRunners()
        {
            var gate = new WaitUntilCanceled();
            _host = new Host(
                Block(51, Bytes(w =>
                {
                    Mode(w, 2);
                    Note(w);
                    Set(w, Marker, 1);
                })),
                Block(52, Bytes(w => Set(w, OtherMarker, 1))));
            bool battleActive = false;
            _host.Manager.SuspendUpdates = () => battleActive;
            _host.BeforeDispatch = command =>
            {
                if (command is UIDisplayNoteCommand)
                {
                    _host.Dispatch(new ScriptRunnerAddWaiterRequest(gate, interruptsGroup: true));
                    battleActive = true;
                }
            };
            _host.Manager.AddScript(51);
            _host.Manager.AddScript(52);
            _host.Manager.Update(0);
            _host.Manager.Update(1);
            Assert.That(_host.Variables.Get(Marker), Is.Zero);
            Assert.That(_host.Variables.Get(OtherMarker), Is.Zero);

            gate.CancelWait();
            battleActive = false;
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
            Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(1));
        }

        [Test]
        public void DialogueDoesNotPostponeTimerBelowIt()
        {
            var gate = new WaitUntilCanceled();
            _host = new Host(Block(51, Bytes(w => { Mode(w, 2); Wait(w, 1); Note(w); Mode(w, 1); Set(w, Marker, 1); })));
            _host.BeforeDispatch = c => { if (c is UIDisplayNoteCommand) _host.Dispatch(new ScriptRunnerAddWaiterRequest(gate)); };
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            _host.Manager.Update(.6f);
            _host.Manager.Update(.6f);
            Assert.That(_host.Variables.Get(Marker), Is.Zero);
            gate.CancelWait();
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
        }

        [Test]
        public void AllFinishedWaitersAreRemovedInOneUpdate()
        {
            var gates = new[] { new WaitUntilCanceled(), new WaitUntilCanceled() };
            int next = 0;
            _host = new Host(Block(51, Bytes(w => { Mode(w, 2); Note(w); Note(w); Mode(w, 1); Set(w, Marker, 1); })));
            _host.BeforeDispatch = c => { if (c is UIDisplayNoteCommand) _host.Dispatch(new ScriptRunnerAddWaiterRequest(gates[next++])); };
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            foreach (var gate in gates) gate.CancelWait();
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
        }

        [Test]
        public void LocalInitializerIsAppliedAndNewInstancesStartFresh()
        {
            _host = new Host(Block(51, Bytes(w => { IfEqual(w, 0, 7); Add(w, 0, 1); Add(w, Marker, 1); }), 7));
            for (int i = 0; i < 2; i++)
            {
                Assert.That(_host.Manager.AddScript(51), Is.True);
                _host.Manager.Update(0);
            }
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(2));
        }

        [TestCase(false, 750, false)]
        [TestCase(true, 499, false)]
        [TestCase(true, 500, true)]
        public void InventoryAndMoneyConditionsReadTheActualProgress(bool grant, int balance, bool expected)
        {
            const int item = 72;
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo>
            {
                [item] = new() { Type = ItemType.Plot }
            });
            ServiceLocator.Instance.Register(inventory);
            try
            {
                _host = new Host(Block(51, Bytes(w =>
                {
                    if (grant)
                    {
                        Op(w, 46);
                        w.Write(1);
                        w.Write(item);
                    }
                    Op(w, 48);
                    w.Write(balance);
                    Op(w, 49, 1);
                    w.Write((ushort)0);
                    Op(w, 5);
                    w.Write(0);
                    Op(w, 78);
                    w.Write(item);
                    Op(w, 5);
                    w.Write(1);
                    Op(w, 10, 1);
                    w.Write(500);
                    w.Write((ushort)0);
                    Op(w, 12);
                    int markerLength = 10;
                    w.Write((int)w.BaseStream.Position + sizeof(int) + markerLength + 8);
                    Set(w, Marker, 1);
                    Op(w, 47);
                    w.Write(item);
                })));
                Assert.That(_host.Manager.AddScript(51), Is.True);
                for (int i = 0; i < 25; i++)
                    _host.Manager.Update(0);
                Assert.That(_host.Variables.Get(Marker), Is.EqualTo(expected ? 1 : 0));
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(balance));
                Assert.That(inventory.HaveItem(item), Is.EqualTo(grant && !expected));
            }
            finally
            {
                ServiceLocator.Instance.Unregister<InventoryManager>();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        [Category("LocalGameData")]
        public void ShippedItemBranchConsumesOnlyARealItem(bool grant)
        {
            string root = Environment.GetEnvironmentVariable(GameConstants.AppName + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                Assert.Ignore("Set the variant test data root to run the local script.");

#if PAL3
            const string archive = "Q01.cpk", city = "q01";
            const int item = 6322, stage = 121200, questBefore = 0;
            const uint scriptId = 1807;
            const ushort quest = 32775;
#elif PAL3A
            const string archive = "sce.cpk", city = "m06";
            const int item = 6206, stage = 50600, questBefore = 1;
            const uint scriptId = 3001;
            const ushort quest = 32776;
#endif

            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(root, crc, 936);
            fs.Mount(Path.Combine("scene", archive), 936);
            fs.Mount(FileConstants.BaseDataCpkFileRelativePath, 936);
            using var playerData = new SafeBinaryReader(fs.ReadAllBytes(
                FileConstants.CombatDataFolderVirtualPath + $"{GameConstants.AppName}_Softstar.gdb"));
            var itemInfos = new GdbFileReader().Read(playerData, 936).GameItemInfos;
            using var scriptData = new SafeBinaryReader(fs.ReadAllBytes(FileConstants.GetSceneSceFileVirtualPath(city)));
            var block = new SceFileReader().Read(scriptData, 936).ScriptBlocks[scriptId];

            using var inventory = new InventoryManager(itemInfos);
            ServiceLocator.Instance.Register(inventory);
            try
            {
                _host = new Host(block);
                _host.Variables.Set(32768, stage);
                _host.Variables.Set(quest, questBefore);
                if (grant)
                    _host.Dispatch(new InventoryAddItemCommand(item, 1));

                Assert.That(_host.Manager.TryAddSceneScript(new SceFile(Array.Empty<SceIndex>(), new[] { block }, 936),
                    block.Description, out uint loaded), Is.True);
                Assert.That(loaded, Is.EqualTo(scriptId));
                for (int i = 0; i < 150 && _host.Manager.GetNumberOfRunningScripts() != 0; i++)
                    _host.Manager.Update(10);
                Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(_host.Variables.Get(quest), Is.EqualTo(questBefore + (grant ? 1 : 0)));
                Assert.That(inventory.GetQuantity(item), Is.Zero);
            }
            finally
            {
                ServiceLocator.Instance.Unregister<InventoryManager>();
            }
        }

#if PAL3A
        [Test]
        public void ShushanPoisonDialogueCorrectsOnlyTheOriginalSimplifiedTypo()
        {
            var patcher = new PalScriptPatcher();
            var line = new DialogueRenderTextCommand("南宫煌：\\n不用担心，我的毒没什幺大碍的，哼！");
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 2033, "", 534, 936,
                line, out var patched, "Q02.sce"), Is.True);
            Assert.That(((DialogueRenderTextCommand)patched).DialogueText, Is.EqualTo("南宫煌：\\n不用担心，我的毒没什么大碍的，哼！"));
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 2033, "", 534, 936,
                line, out _, "q04.sce"), Is.False);
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 2033, "", 534, 936,
                patched, out _, "q02.sce"), Is.False);
        }

        [TestCase(1, true, false)]
        [TestCase(2, false, false)]
        [TestCase(2, true, true)]
        [Category("LocalGameData")]
        public void YuzhouAntiqueDoorRequiresBothTheLacquerBoxAndItsPickupScript(int stage, bool hasBox, bool advances)
        {
            string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT");
            if (!Directory.Exists(root))
                Assert.Ignore("Set PAL3A_TEST_DATA_ROOT to read the Yuzhou script.");

            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(root, crc, 936);
            fs.Mount(Path.Combine("scene", "sce.cpk"), 936);
            using var reader = new SafeBinaryReader(fs.ReadAllBytes(FileConstants.GetSceneSceFileVirtualPath("q09")));
            var file = new SceFileReader().Read(reader, 936);
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo> { [6649] = new() });
            if (hasBox)
                inventory.TryAdd(6649, 1);
            ServiceLocator.Instance.Register(inventory);
            try
            {
                var scenes = new List<string>();
                _host = new Host(file.ScriptBlocks[1021]);
                _host.BeforeDispatch = command =>
                {
                    if (command is SceneLoadCommand load)
                        scenes.Add(load.SceneName);
                };
                _host.Variables.Set(0x800F, stage);
                Assert.That(_host.Manager.TryAddSceneScript(file, file.ScriptBlocks[1021].Description, out uint id), Is.True);
                Assert.That(id, Is.EqualTo(1021));
                for (int i = 0; i < 200 && _host.Manager.GetNumberOfRunningScripts() > 0; i++)
                    _host.Manager.Update(10);
                Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(_host.Variables.Get(0x800F), Is.EqualTo(advances ? 3 : stage));
                if (advances)
                    Assert.That(scenes, Is.EqualTo(new[] { "bn02b", "b" }));
            }
            finally
            {
                ServiceLocator.Instance.Unregister<InventoryManager>();
            }
        }
#endif

        [Test]
        public void ConsumeFirstUsesCallerOrderAndWritesTheCurrentScriptsVariable()
        {
            const int first = 23, second = 13;
            var script = Bytes(w =>
            {
                Note(w);
                IfEqual(w, 0, 0);
                Set(w, Marker, 1);
            });
            _host = new Host(Block(51, script, 7));
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo> { [first] = new(), [second] = new() });
            ServiceLocator.Instance.Register(inventory);
            try
            {
                inventory.Execute(new InventoryAddItemCommand(first, 1));
                inventory.Execute(new InventoryAddItemCommand(second, 2));
                _host.BeforeDispatch = command =>
                {
                    if (command is UIDisplayNoteCommand)
                        _host.Dispatch(new InventoryConsumeFirstCommand(0, new[] { first, second }));
                };

                _host.Manager.AddScript(51);
                _host.Manager.Update(0);
                Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(first), Is.Zero);
                Assert.That(inventory.GetQuantity(second), Is.EqualTo(2));

                _host.Dispatch(new InventoryConsumeFirstCommand(0, new[] { second }));
                Assert.That(inventory.GetQuantity(second), Is.EqualTo(2), "A local variable needs an active script.");
                _host.Dispatch(new InventoryConsumeFirstCommand(OtherMarker, new[] { first, second }));
                Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(second), Is.EqualTo(1));
                _host.Dispatch(new InventoryConsumeFirstCommand(OtherMarker, new[] { first }));
                Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(-1));
                Assert.That(inventory.GetQuantity(second), Is.EqualTo(1));
            }
            finally
            {
                ServiceLocator.Instance.Unregister<InventoryManager>();
            }
        }

        [Test]
        public void ConsumeFirstWithAnOutOfRangeLocalLeavesTheBagIntact()
        {
            const int item = 23;
            _host = new Host(Block(51, Bytes(w =>
            {
                Note(w);
                Set(w, Marker, 1);
            }), 7));
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo> { [item] = new() });
            ServiceLocator.Instance.Register(inventory);
            try
            {
                inventory.Execute(new InventoryAddItemCommand(item, 1));
                _host.BeforeDispatch = command =>
                {
                    if (command is UIDisplayNoteCommand)
                        _host.Dispatch(new InventoryConsumeFirstCommand(2, new[] { item }));
                };

                _host.Manager.AddScript(51);
                Assert.DoesNotThrow(() => _host.Manager.Update(0));
                Assert.That(inventory.GetQuantity(item), Is.EqualTo(1));
                Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
            }
            finally
            {
                ServiceLocator.Instance.Unregister<InventoryManager>();
            }
        }

        [Test, Category("LocalGameData")]
        public void AuthoredInventoryRulesApplyAtTheDecodedScriptCallSite()
        {
            string root = Environment.GetEnvironmentVariable(GameConstants.AppName + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                Assert.Ignore("Set the variant test data root to validate authored rules with local data.");

            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(root, crc, 936);
            fs.Mount(FileConstants.BaseDataCpkFileRelativePath, 936);
            using var reader = new SafeBinaryReader(fs.ReadAllBytes(
                FileConstants.CombatDataFolderVirtualPath + $"{GameConstants.AppName}_Softstar.gdb"));
            var gdb = new GdbFileReader().Read(reader, 936);
            using var inventory = new InventoryManager(gdb.GameItemInfos);
            using var progress = new PlayerProgressManager(gdb.CombatActorInfos, gdb.GameItemInfos, null, inventory, gdb.SkillInfos);
            int[] clothes = gdb.GameItemInfos.Keys.OrderBy(id => id)
                .Where(id => progress.CanEquip(0, EquipmentSlot.Clothing, id)).Take(2).ToArray();
            int[] linked = gdb.GameItemInfos.Where(pair => pair.Key > 0 && pair.Value.Type == ItemType.Plot)
                .Select(pair => pair.Key).OrderBy(id => id).Take(3).ToArray();
            Assert.That(clothes, Has.Length.EqualTo(2));
            Assert.That(linked, Has.Length.EqualTo(3));
            int item = clothes[0], payment = clothes[1], bonus = linked[0], token = linked[2];

            long rewardOffset = -1;
            var block = Block(51, Bytes(w =>
            {
                Set(w, 0, 99);
                IfEqual(w, 0, 1);
                rewardOffset = w.BaseStream.Position;
                Op(w, 46);
                w.Write(2);
                w.Write(item);
                Set(w, Marker, 1);
            }));
            string json = FormattableString.Invariant($@"[
                {{
                    ""codePage"": 936, ""scriptType"": ""System"", ""scriptId"": 51,
                    ""description"": ""{block.Description}"", ""offset"": 0,
                    ""turnIn"": {{ ""expectedVariable"": 0, ""expectedValue"": 99, ""candidates"": [{linked[1]}, {payment}] }}
                }},
                {{
                    ""codePage"": 936, ""scriptType"": ""System"", ""scriptId"": 51,
                    ""description"": ""{block.Description}"", ""offset"": {rewardOffset},
                    ""reward"": {{ ""expectedItemId"": {item}, ""actorId"": 0, ""slot"": {(int)EquipmentSlot.Clothing},
                        ""linkedChanges"": [{token}, -1, {bonus}, 2] }}
                }}
            ]");
            string directory = Environment.GetEnvironmentVariable("PAL3_BATTLE_QA_ROOT") ?? Path.GetTempPath();
            Directory.CreateDirectory(directory);
            string config = Path.Combine(directory, Guid.NewGuid() + ".json");
            ServiceLocator.Instance.Register(inventory);
            try
            {
                File.WriteAllText(config, json);
                var basePatcher = new Patcher();
                var rules = InventoryScriptPatcher.Load(basePatcher, config, gdb.GameItemInfos.ContainsKey);
                Assert.That(rules, Is.Not.SameAs(basePatcher));

                var grant = new InventoryAddItemCommand(item, 2);
                Assert.That(rules.TryPatchCommandInScript(PalScriptType.System, 51, block.Description,
                    rewardOffset, 950, grant, out var differentCodePage), Is.False);
                Assert.That(differentCodePage, Is.SameAs(grant));
                Assert.That(rules.TryPatchCommandInScript(PalScriptType.System, 51, block.Description,
                    rewardOffset, 936, new InventoryAddItemCommand(payment, 2), out _), Is.False);

                _host = new Host(rules, block);
                Assert.That(inventory.TryAdd(payment, 1), Is.True);
                Assert.That(inventory.TryAdd(token, 1), Is.True);
                _host.Manager.AddScript(51);
                _host.Manager.Update(0);
                Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(payment), Is.Zero);
                Assert.That(inventory.GetQuantity(token), Is.Zero);
                Assert.That(inventory.GetQuantity(bonus), Is.EqualTo(2));
                Assert.That(inventory.GetQuantity(item), Is.EqualTo(1));
                Assert.That(progress.GetEquipment(0, EquipmentSlot.Clothing), Is.EqualTo(item));

                var builtInGrant = new InventoryAddItemCommand(bonus, 3);
                string key = $"{936}_{PalScriptType.System}_{51}_{block.Description}_{rewardOffset}_{typeof(InventoryAddItemCommand)}";
                basePatcher.PatchedCommands.Add(key, builtInGrant);
                Assert.That(rules.TryPatchCommandInScript(PalScriptType.System, 51, block.Description,
                    rewardOffset, 936, grant, out var chosenPatch), Is.True);
                Assert.That(chosenPatch, Is.SameAs(builtInGrant));

                // Ambiguous and malformed files fall back to the built-in patcher.
                string entries = json.Trim()[1..^1];
                File.WriteAllText(config, $"[{entries},{entries}]");
                Assert.That(InventoryScriptPatcher.Load(basePatcher, config, gdb.GameItemInfos.ContainsKey), Is.SameAs(basePatcher));
                File.WriteAllText(config, "{invalid rule}");
                Assert.That(InventoryScriptPatcher.Load(basePatcher, config, gdb.GameItemInfos.ContainsKey), Is.SameAs(basePatcher));
            }
            finally
            {
                ServiceLocator.Instance.Unregister<InventoryManager>();
                if (File.Exists(config))
                    File.Delete(config);
            }
        }

#if PAL3
        [Test]
        public void ForgePreservesLinkedRewardsFromAnExactInventoryRule()
        {
            string directory = Environment.GetEnvironmentVariable("PAL3_BATTLE_QA_ROOT") ?? Path.GetTempPath();
            Directory.CreateDirectory(directory);
            string config = Path.Combine(directory, Guid.NewGuid() + ".json");
            try
            {
                File.WriteAllText(config, @"[{
                    ""codePage"": 936, ""scriptType"": ""Scene"", ""scriptFile"": ""m24.sce"",
                    ""scriptId"": 1005, ""description"": ""forge"", ""offset"": 100,
                    ""reward"": { ""expectedItemId"": 6324, ""linkedChanges"": [6201, 2] }
                }]");
                var rules = InventoryScriptPatcher.Load(new PalScriptPatcher(), config, id => id is 6324 or 6201);
                var grant = new InventoryAddItemCommand(6324, 1);
                Assert.That(rules.TryPatchCommandInScript(PalScriptType.Scene, 1005, "forge",
                    100, 936, grant, out var patched, "M24.sce"), Is.True);
                Assert.That(patched, Is.TypeOf<InventoryGrantRewardCommand>());
                var reward = (InventoryGrantRewardCommand)patched;
                var items = new Dictionary<int, GameItemInfo>
                {
                    [6324] = new() { Name = "剧情物品" },
                    [6201] = new() { Name = "附加奖励" }
                };
                var messages = new List<string>();
                using var inventory = new InventoryManager(items, messages.Add);
                using var progress = new PlayerProgressManager(new Dictionary<int, CombatActorInfo>(), items, null, inventory);
                progress.Execute(reward);
                Assert.That(inventory.GetQuantity(6324), Is.EqualTo(1));
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(2));
                Assert.That(messages, Is.EqualTo(new[] { "得到附加奖励" }));

                Assert.That(rules.TryPatchCommandInScript(PalScriptType.Scene, 1005, "forge",
                    101, 936, grant, out var fallback, "M24.sce"), Is.True);
                progress.Execute((InventoryGrantRewardCommand)fallback);
                Assert.That(inventory.GetQuantity(6324), Is.EqualTo(2));
                Assert.That(inventory.GetQuantity(6201), Is.EqualTo(2));
                Assert.That(messages.Count, Is.EqualTo(1));
            }
            finally
            {
                File.Delete(config);
            }
        }

        [TestCase(1005u, 6324, 6602)]
        [TestCase(1006u, 6323, 6603)]
        [Category("LocalGameData")]
        public void ForgeOnlyAnnouncesTheChosenEquipment(uint scriptId, int plotItem, int equipment)
        {
            string root = Environment.GetEnvironmentVariable("PAL3_TEST_DATA_ROOT");
            if (!Directory.Exists(root))
                Assert.Ignore("Set PAL3_TEST_DATA_ROOT to read the forge scripts.");

            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(root, crc, 936);
            fs.Mount(FileConstants.GetSceneCpkFileRelativePath("M24.cpk"), 936);
            fs.Mount(FileConstants.BaseDataCpkFileRelativePath, 936);
            using var database = new SafeBinaryReader(fs.ReadAllBytes(FileConstants.CombatDataFolderVirtualPath + "PAL3_Softstar.gdb"));
            var gdb = new GdbFileReader().Read(database, 936);
            using var reader = new SafeBinaryReader(fs.ReadAllBytes(FileConstants.GetSceneSceFileVirtualPath("m24")));
            var block = new SceFileReader().Read(reader, 936).ScriptBlocks[scriptId];
            var resolver = new SceCommandTypeResolver();
            resolver.Init();
            var parser = new SceCommandParser(resolver);
            var patcher = new PalScriptPatcher();
            var messages = new List<string>();
            using var inventory = new InventoryManager(gdb.GameItemInfos, messages.Add);
            using var progress = new PlayerProgressManager(gdb.CombatActorInfos, gdb.GameItemInfos, null, inventory, gdb.SkillInfos);
            _host = new Host(block);
            using var instructions = new SafeBinaryReader(block.ScriptData);
            while (instructions.Position < instructions.Length)
            {
                long offset = instructions.Position;
                if (parser.ParseNextCommand(instructions, 936, out _) is not InventoryAddItemCommand grant)
                    continue;

                Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, scriptId, block.Description,
                    offset, 936, grant, out _, "m17.sce"), Is.False);
                if (patcher.TryPatchCommandInScript(PalScriptType.Scene, scriptId, block.Description,
                        offset, 936, grant, out var patched, "M24.sce"))
                    _host.Dispatch(patched);
                else if (!progress.TryHandleScriptReward(grant))
                    _host.Dispatch(grant);
            }

            Assert.That(inventory.GetQuantity(plotItem), Is.EqualTo(1));
            Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(equipment));
            Assert.That(messages, Is.EqualTo(new[] { "得到" + gdb.GameItemInfos[equipment].Name }));
        }

        [Test, Category("LocalGameData")]
        public void SceneInventoryRuleOnlyAppliesToItsShippedScriptFile()
        {
            string root = Environment.GetEnvironmentVariable(GameConstants.AppName + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                Assert.Ignore("Set the test data root to validate both shipped scene scripts.");

            const uint scriptId = 655;
            const long offset = 2398;
            const int itemId = 6413;
            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(root, crc, 936);
            var resolver = new SceCommandTypeResolver();
            resolver.Init();
            var parser = new SceCommandParser(resolver);
            var sites = new List<(string File, string Description, InventoryAddItemCommand Command)>();
            foreach (string city in new[] { "t01", "t02" })
            {
                fs.Mount(FileConstants.GetSceneCpkFileRelativePath($"{city.ToUpperInvariant()}.cpk"), 936);
                using var reader = new SafeBinaryReader(fs.ReadAllBytes(FileConstants.GetSceneSceFileVirtualPath(city)));
                var block = new SceFileReader().Read(reader, 936).ScriptBlocks[scriptId];
                using var instructions = new SafeBinaryReader(block.ScriptData);
                instructions.Seek(offset, SeekOrigin.Begin);
                var grant = parser.ParseNextCommand(instructions, 936, out _) as InventoryAddItemCommand;
                Assert.That(grant?.ItemId, Is.EqualTo(itemId));
                Assert.That(grant.Count, Is.EqualTo(1));
                sites.Add(($"{city}.sce", block.Description, grant));
            }

            Assert.That(sites[0].Description, Is.EqualTo(sites[1].Description));
            string directory = Environment.GetEnvironmentVariable("PAL3_BATTLE_QA_ROOT") ?? Path.GetTempPath();
            Directory.CreateDirectory(directory);
            string config = Path.Combine(directory, Guid.NewGuid() + ".json");
            try
            {
                var basePatcher = new Patcher();
                string rule = FormattableString.Invariant($@"[{{
                    ""codePage"": 936, ""scriptType"": ""Scene"", ""scriptId"": {scriptId},
                    ""description"": ""{sites[0].Description}"", ""offset"": {offset},
                    ""reward"": {{ ""expectedItemId"": {itemId}, ""linkedChanges"": [] }}
                }}]");
                File.WriteAllText(config, rule);
                Assert.That(InventoryScriptPatcher.Load(basePatcher, config, id => id == itemId), Is.SameAs(basePatcher));

                File.WriteAllText(config, rule.Insert(2,
                    $@"""scriptFile"": ""{sites[0].File}"", ""ScriptFile"": ""{sites[1].File}"", "));
                Assert.That(InventoryScriptPatcher.Load(basePatcher, config, id => id == itemId), Is.SameAs(basePatcher));

                string scopedRule = rule.Insert(2, $@"""scriptFile"": ""{sites[0].File.ToUpperInvariant()}"", ");
                foreach (string invalidItem in new[] { $"{itemId}.25", "9999999999999999999999999" })
                {
                    File.WriteAllText(config, scopedRule.Replace($@"""expectedItemId"": {itemId}", $@"""expectedItemId"": {invalidItem}"));
                    Assert.That(InventoryScriptPatcher.Load(basePatcher, config, id => id == itemId), Is.SameAs(basePatcher));
                }

                File.WriteAllText(config, scopedRule);
                var patcher = InventoryScriptPatcher.Load(basePatcher, config, id => id == itemId);
                Assert.That(patcher, Is.Not.SameAs(basePatcher));
                Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, scriptId, sites[0].Description,
                    offset, 936, sites[0].Command, out var patched, sites[0].File), Is.True);
                Assert.That(patched, Is.TypeOf<InventoryGrantRewardCommand>());
                Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, scriptId, sites[1].Description,
                    offset, 936, sites[1].Command, out _, sites[1].File), Is.False);
                Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, scriptId, sites[0].Description,
                    offset, 936, sites[0].Command, out _), Is.False);
            }
            finally
            {
                File.Delete(config);
            }
        }
#endif

        [Test]
        public void ConcurrentScriptsHaveSeparateLocalsAndSharedGlobals()
        {
            _host = new Host(
                Block(51, Bytes(w => { Set(w, 0, 7); Wait(w, .5f); IfEqual(w, 0, 7); Set(w, Marker, 1); Add(w, 0x8000, 1); })),
                Block(52, Bytes(w => { Set(w, 0, 9); Wait(w, 1); IfEqual(w, 0, 9); Set(w, OtherMarker, 1); Add(w, 0x8000, 1); })));
            _host.Manager.AddScript(51);
            _host.Manager.AddScript(52);
            _host.Manager.Update(0);
            _host.Manager.Update(.6f);
            _host.Manager.Update(.6f);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
            Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(1));
            Assert.That(_host.Variables.Get(0x8000), Is.EqualTo(2));
            Assert.That(_host.Variables.All(v => (v.Key & ScriptConstants.GlobalVariableFlag) != 0), Is.True);
            Assert.Throws<InvalidOperationException>(() => _host.Variables.Get(0));
        }

        [Test]
        public void CommandExceptionRestoresVariableScopeAndExecutingFlag()
        {
            _host = new Host(Block(51, Bytes(w =>
            {
                Set(w, Marker, 0);
                Note(w);
                Set(w, Marker, 1);
            })));
            var failure = new InvalidOperationException("Injected failure");
            _host.BeforeDispatch = command =>
            {
                if (command is UIDisplayNoteCommand)
                {
                    throw failure;
                }
            };
            _host.Manager.AddScript(51);
            LogAssert.Expect(UnityEngine.LogType.Warning,
                "[PalScriptRunner] System script [51 Script runtime regression] failed at offset 10.");
            Assert.That(Assert.Throws<InvalidOperationException>(() => _host.Manager.Update(0)), Is.SameAs(failure));
            Assert.Throws<InvalidOperationException>(() => _host.Variables.Set(0, 99));
            _host.BeforeDispatch = null;
            // Outside execution this request must not attach a permanent waiter.
            _host.Dispatch(new ScriptRunnerAddWaiterRequest(new WaitUntilCanceled()));
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
        }

        [Test]
        public void ChildCallUsesVariantSpecificWaitingAndSeparateLocals()
        {
            _host = new Host(
                Block(51, Bytes(w => { Mode(w, 2); Set(w, 0, 7); Call(w, 52); IfEqual(w, 0, 7); Set(w, Marker, 1); })),
                Block(52, Bytes(w => { Set(w, 0, 9); Wait(w, 1); Set(w, OtherMarker, 1); })));
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            #if PAL3A
            Assert.That(_host.Variables.Get(Marker), Is.Zero, "PAL3A parent pauses even in grouped execution");
#elif PAL3
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1), "PAL3 calls remain asynchronous");
            #endif
            _host.Manager.Update(0);
            _host.Manager.Update(1.1f);
            Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(1));
#if PAL3A
            Assert.That(_host.Variables.Get(Marker), Is.Zero, "The caller already had its turn before the child finished.");
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.EqualTo(1));
            _host.Manager.Update(0);
#endif
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.Zero);
        }

        #if PAL3A
        [Test]
        public void NestedCallsResumeTheirOwnParents()
        {
            _host = new Host(
                Block(51, Bytes(w => { Call(w, 52); Set(w, Marker, 1); })),
                Block(52, Bytes(w => { Call(w, 53); Set(w, OtherMarker, 1); })),
                Block(53, Bytes(w => { Wait(w, 1); Set(w, 0x8003, 1); })));
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            _host.Manager.Update(0);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.Zero);
            Assert.That(_host.Variables.Get(OtherMarker), Is.Zero);
            _host.Manager.Update(1.1f);
            Assert.That(_host.Variables.Get(0x8003), Is.EqualTo(1));
            Assert.That(_host.Variables.Get(OtherMarker), Is.Zero);
            Assert.That(_host.Variables.Get(Marker), Is.Zero);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(1));
            Assert.That(_host.Variables.Get(Marker), Is.Zero);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.Zero);
        }

        [Test]
        public void ExistingGroupTimersPauseWhileWaitingForChild()
        {
            _host = new Host(
                Block(51, Bytes(w => { Mode(w, 2); Wait(w, 1); Call(w, 52); Mode(w, 1); Set(w, Marker, 1); })),
                Block(52, Bytes(w => Wait(w, 2))));
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            _host.Manager.Update(0);
            _host.Manager.Update(2.1f);
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.EqualTo(1));
            _host.Manager.Update(.5f);
            Assert.That(_host.Variables.Get(Marker), Is.Zero, "Time spent waiting for the child must not count toward the parent's timer.");
            _host.Manager.Update(.5f);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
        }
        #endif

        [Test]
        public void FailedChildCallDoesNotLeaveParentWaiting()
        {
            _host = new Host(Block(51, Bytes(w => { Mode(w, 2); Call(w, 0); Set(w, Marker, 1); })));
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            Assert.That(_host.Failures, Is.EqualTo(1));
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ScriptStartedByAnotherCommandDoesNotPauseItsCaller(bool objectInteraction)
        {
            _host = new Host(
                Block(51, Bytes(w =>
                {
                    Mode(w, 2);
                    if (objectInteraction) { Op(w, 124); w.Write(7); }
                    else Note(w);
                    Set(w, Marker, 1);
                })),
                Block(52, Bytes(w => { Wait(w, 1); Set(w, OtherMarker, 1); })));
            _host.BeforeDispatch = command =>
            {
                if (command is PlayerInteractWithObjectCommand || command is UIDisplayNoteCommand)
                    _host.Dispatch(new ScriptExecuteCommand(52));
            };
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1), "Only a decoded command 16 pauses a PAL3A caller");
            Assert.That(_host.Variables.Get(OtherMarker), Is.Zero);
            _host.Manager.Update(0);
            _host.Manager.Update(1.1f);
            Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(1));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void LoadSceneFinishesCallerTailAndSnapshotBeforeRunningInitializer(int mode)
        {
            _host = new Host(
                Block(51, Bytes(w =>
                {
                    Mode(w, mode);
                    LoadScene(w);
                    if (mode == 2)
                        Mode(w, 1);
                    Set(w, Marker, 1);
                    Call(w, 53);
                })),
                Block(52, Bytes(w => Set(w, Marker, 2))),
                Block(53, Bytes(w => Set(w, OtherMarker, 2))));
            var loader = Block(1000, Bytes(w => Set(w, OtherMarker, 1)));
            var scene = new SceFile(Array.Empty<SceIndex>(), new[] { loader }, 936);
            var order = new List<uint>();
            _host.BeforeDispatch = command =>
            {
                if (command is SceneLoadCommand)
                    Assert.That(_host.Manager.TryAddSceneScript(scene, loader.Description, out _), Is.True);
                if (command is ScriptVarSetValueCommand)
                    order.Add(_host.Manager.ExecutingScript.ScriptId);
            };
            _host.Manager.AddScript(51);
            _host.Manager.AddScript(52);
            _host.Manager.Update(0f);
            Assert.That(order, Is.EqualTo(new uint[] { 51, 52, 1000, 53 }));
            _host.Manager.Update(0f);
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.Zero);
        }

        [Test]
        public void ChainedSceneLoadsRunAtMostOneAdditionalPassPerUpdate()
        {
            _host = new Host(
                Block(51, Bytes(LoadScene)),
                Block(53, Bytes(w => Set(w, Marker, 2))));
            var first = Block(1000, Bytes(w =>
            {
                LoadScene(w);
                Set(w, Marker, 1);
            }));
            var second = Block(1001, Bytes(w =>
            {
                Set(w, OtherMarker, 1);
                Call(w, 53);
            }));
            int loads = 0;
            _host.BeforeDispatch = command =>
            {
                if (command is SceneLoadCommand)
                {
                    var loader = ++loads == 1 ? first : second;
                    var scene = new SceFile(Array.Empty<SceIndex>(), new[] { loader }, 936);
                    Assert.That(_host.Manager.TryAddSceneScript(scene, loader.Description, out _), Is.True);
                }
            };
            _host.Manager.AddScript(51);
            _host.Manager.Update(0f);
            Assert.That(loads, Is.EqualTo(2));
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
            Assert.That(_host.Variables.Get(OtherMarker), Is.Zero);
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.EqualTo(1));
            _host.Manager.Update(0f);
            Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(1));
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(2), "The second load must still request a pass for script 53");
#if PAL3A
            // CALL blocks the initializer until its child has finished.
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.EqualTo(1));
            _host.Manager.Update(0f);
#endif
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.Zero);
        }

        [Test]
        public void StartingSceneScriptDoesNotAdvanceOtherTimersByAnArtificialSecond()
        {
            _host = new Host(
                Block(51, Bytes(w => { Wait(w, .5f); Set(w, Marker, 1); })),
                Block(52, Bytes(Note)));
            var loader = Block(1000, Bytes(w => { Wait(w, .5f); Set(w, OtherMarker, 1); }));
            var scene = new SceFile(Array.Empty<SceIndex>(), new[] { loader }, 936);
            _host.BeforeDispatch = command =>
            {
                if (command is UIDisplayNoteCommand)
                    Assert.That(_host.Manager.TryAddSceneScript(scene, loader.Description, out _), Is.True);
            };
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            _host.Manager.AddScript(52);
            _host.Manager.Update(.25f);
            Assert.That(_host.Variables.Get(Marker), Is.Zero);
            Assert.That(_host.Variables.Get(OtherMarker), Is.Zero);
            _host.Manager.Update(.3f);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
            Assert.That(_host.Variables.Get(OtherMarker), Is.Zero);
            _host.Manager.Update(.21f);
            Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ResetClearsPendingAndRunningScriptsWithoutCompletionNotifications(bool startFirst)
        {
            _host = new Host(
                Block(51, Bytes(w => { Call(w, 52); Wait(w, 3); Set(w, Marker, 1); })),
                Block(52, Bytes(w => Wait(w, 3))));
            _host.Manager.AddScript(51);
            if (startFirst) _host.Manager.Update(0);
            _host.Dispatch(new ResetGameStateCommand());
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.Zero);
            _host.Manager.Update(10);
            Assert.That(_host.Completions, Is.Zero);
            Assert.That(_host.Variables.Get(Marker), Is.Zero);
        }

        [Test]
        public void ResetInsideCommandStopsOldUpdateImmediately()
        {
            _host = new Host(Block(51, Bytes(w => { Note(w); Set(w, Marker, 1); })));
            _host.BeforeDispatch = c => { if (c is UIDisplayNoteCommand) _host.Dispatch(new ResetGameStateCommand()); };
            _host.Manager.AddScript(51);
            Assert.DoesNotThrow(() => _host.Manager.Update(0));
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.Zero);
            _host.Manager.Update(1);
            Assert.That(_host.Variables.Get(Marker), Is.Zero);
            Assert.That(_host.Completions, Is.Zero);
        }

        [Test]
        public void ResetFromCompletionDoesNotPublishRestOfOldBatch()
        {
            _host = new Host(Block(51, Array.Empty<byte>()), Block(52, Array.Empty<byte>()));
            _host.BeforeDispatch = c =>
            {
                if (c is ScriptFinishedRunningNotification) _host.Dispatch(new ResetGameStateCommand());
            };
            _host.Manager.AddScript(51);
            _host.Manager.AddScript(52);
            Assert.DoesNotThrow(() => _host.Manager.Update(0));
            _host.Manager.Update(1);
            Assert.That(_host.Completions, Is.EqualTo(1), "Only the notification that triggered reset is delivered");
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.Zero);
        }

        [Test]
        public void InterruptedUpdateDoesNotDuplicateAlreadyCollectedCompletions()
        {
            _host = new Host(Block(51, Bytes(w => { Note(w); Set(w, Marker, 1); })), Block(52, Array.Empty<byte>()));
            _host.BeforeDispatch = c => { if (c is UIDisplayNoteCommand) throw new InvalidOperationException("Interrupted batch"); };
            _host.Manager.AddScript(52); // Collected as finished before script 51 throws.
            _host.Manager.AddScript(51);
            Assert.Throws<InvalidOperationException>(() => _host.Manager.Update(0));
            _host.BeforeDispatch = null;
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
            Assert.That(_host.Completions, Is.EqualTo(2));
            Assert.That(_host.Manager.GetNumberOfRunningScripts(), Is.Zero);
        }

        [Test]
        public void ActorScriptLookupFollowsTheCurrentSceneAndDoesNotStartScripts()
        {
            _host = new Host(Block(51, Array.Empty<byte>()), Block(1044, Array.Empty<byte>()));
            var manager = _host.Manager;
            Assert.That(manager.HasInteractionScript(0), Is.False);
            Assert.That(manager.HasInteractionScript(51), Is.True);
            Assert.That(manager.HasInteractionScript(1044), Is.False);

            var scene = new SceFile(Array.Empty<SceIndex>(), new[]
            {
                Block(52, Array.Empty<byte>()),
                Block(1044, Array.Empty<byte>())
            }, 936);
            manager.TryAddSceneScript(scene, "no initializer", out _);
            Assert.That(manager.HasInteractionScript(52), Is.False);
            Assert.That(manager.HasInteractionScript(1044), Is.True);
            manager.TryAddSceneScript(new SceFile(Array.Empty<SceIndex>(), Array.Empty<SceScriptBlock>(), 936),
                "no initializer", out _);
            Assert.That(manager.HasInteractionScript(1044), Is.False);
            Assert.That(manager.HasInteractionScript(51), Is.True);
            Assert.That(manager.GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(_host.Failures, Is.Zero);
        }

        [Test]
        public void InteractionWaitFollowsTheSystemScriptEvenWhenStartedTwice()
        {
            _host = new Host(Block(51, Bytes(w =>
            {
                Wait(w, 1);
                Set(w, Marker, 1);
            })));
            _host.Dispatch(new ScriptExecuteCommand(51));
            using var queued = _host.Manager.CreateInteractionScriptWaiter(51);
            Assert.That(queued, Is.Not.Null);
            Assert.That(queued.keepWaiting, Is.True);

            _host.Manager.Update(0);
            _host.Dispatch(new ScriptExecuteCommand(51));
            using var running = _host.Manager.CreateInteractionScriptWaiter(51);
            Assert.That(running, Is.Not.Null);
            Assert.That(_host.Failures, Is.Zero);

            _host.Manager.Update(1);
            Assert.That(queued.keepWaiting, Is.False);
            Assert.That(running.keepWaiting, Is.True);
            _host.Manager.Update(1);
            Assert.That(running.keepWaiting, Is.False);
            Assert.That(running.IsCanceled, Is.False);
            Assert.That(_host.Completions, Is.EqualTo(2));
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InteractionDoesNotWaitWhenTheRequestedSceneScriptWasNotStarted(bool worldMapAlreadyRunning)
        {
            const int scriptId = 1050;
            _host = new Host(Block(scriptId, Bytes(w => Set(w, Marker, 1))));
            if (worldMapAlreadyRunning)
                Assert.That(_host.Manager.AddScript(scriptId, isWorldMapScript: true), Is.True);

            string expectedError = "[ScriptManager] Script not found: Scene 1050";
            LogAssert.Expect(UnityEngine.LogType.Error, expectedError);
            _host.Dispatch(new ScriptExecuteCommand(scriptId));
            Assert.That(_host.Manager.CreateInteractionScriptWaiter(scriptId), Is.Null);
            Assert.That(_host.Failures, Is.EqualTo(1));

            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(worldMapAlreadyRunning ? 1 : 0));
        }

        [Test]
        public void ConcurrentInstancesOfOneScriptHaveIndependentCompletionWaiters()
        {
            _host = new Host(Block(51, Bytes(w =>
            {
                Wait(w, 1);
                Set(w, Marker, 1);
            })));
            _host.Manager.TryAddScript(51, false, out var first);
            using var firstWait = new WaitUntilScriptFinished(first);
            _host.Manager.Update(0);
            _host.Manager.Update(.5f);
            _host.Manager.TryAddScript(51, false, out var second);
            using var secondWait = new WaitUntilScriptFinished(second);
            Assert.That(second, Is.Not.SameAs(first));
            _host.Manager.Update(.5f);
            Assert.That(firstWait.keepWaiting, Is.False);
            Assert.That(secondWait.keepWaiting, Is.True, "The older instance cannot release a newer call");
            _host.Manager.Update(1);
            Assert.That(secondWait.keepWaiting, Is.False);
            Assert.That(_host.Completions, Is.EqualTo(2));
        }

        [Test]
        public void SceneRollbackOnlyRetainsAnExtraPassForAnotherInitializer([Values] bool keepAnother, [Values] bool serviceCanceled)
        {
            _host = new Host(
                Block(51, Bytes(w => Call(w, 52))),
                Block(52, Bytes(w => Set(w, Marker, 1))));
            var entry = Block(1050, Bytes(w => Set(w, OtherMarker, 1)));
            var file = new SceFile(Array.Empty<SceIndex>(), new[] { entry }, 936);
            Assert.That(_host.Manager.TryStartSceneScript(file, entry.Description, out var first), Is.True);
            if (keepAnother)
                Assert.That(_host.Manager.TryStartSceneScript(file, entry.Description, out _), Is.True);
            if (serviceCanceled)
                _host.Manager.CancelServiceScripts(null, first);
            else
                _host.Manager.CancelPendingSceneScript(first);
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(keepAnother ? 1 : 0));
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
        }

        [Test]
        public void FailedInitializerNotificationDoesNotAdvanceAnUnrelatedCall()
        {
            _host = new Host(
                Block(51, Bytes(w => Call(w, 52))),
                Block(52, Bytes(w => Set(w, Marker, 1))));
            var entry = Block(1050, Bytes(w => Set(w, OtherMarker, 1)));
            var file = new SceFile(Array.Empty<SceIndex>(), new[] { entry }, 936);
            Assert.That(_host.Manager.TryStartSceneScript(file, entry.Description, out _), Is.True);
            _host.BeforeDispatch = command =>
            {
                if (command is ScriptFinishedRunningNotification)
                    throw new InvalidOperationException("Interrupted scene completion");
            };
            Assert.Throws<InvalidOperationException>(() => _host.Manager.Update(0));
            _host.BeforeDispatch = null;
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.Zero);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
        }

        [Test]
        public void SceneEntryRollbackCancelsOnlyItsOwnPendingInstance()
        {
            _host = new Host();
            var entry = Block(1050, Bytes(w => Set(w, Marker, 1)));
            var file = new SceFile(Array.Empty<SceIndex>(), new[] { entry }, 936);
            Assert.That(_host.Manager.TryStartSceneScript(file, entry.Description, out var first), Is.True);
            using var firstWait = new WaitUntilScriptFinished(first);
            Assert.That(_host.Manager.TryStartSceneScript(file, entry.Description, out var second), Is.True);
            using var secondWait = new WaitUntilScriptFinished(second);
            _host.Manager.CancelPendingSceneScript(first);
            Assert.That(firstWait.keepWaiting, Is.False);
            Assert.That(firstWait.IsCanceled, Is.True);
            Assert.That(secondWait.keepWaiting, Is.True);
            _host.Manager.Update(0);
            Assert.That(secondWait.keepWaiting, Is.False);
            Assert.That(secondWait.IsCanceled, Is.False);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
            Assert.That(_host.Completions, Is.EqualTo(2));
        }

        [Test]
        public void ResetCancelsExternalWaitersBeforeScriptIdsCanBeReused()
        {
            _host = new Host(Block(51, Bytes(w => Set(w, Marker, 1))));
            using var completion = new WaitUntilScriptFinished(PalScriptType.System, 51);
            _host.Manager.AddScript(51);
            _host.Dispatch(new ResetGameStateCommand());
            Assert.That(completion.keepWaiting, Is.False);
            Assert.That(completion.IsCanceled, Is.True);
            Assert.That(CommandExecutorRegistry<ICommand>.Instance.GetRegisteredExecutors<ResetGameStateCommand>()
                .Any(executor => ReferenceEquals(executor, completion)), Is.False);
            Assert.That(CommandExecutorRegistry<ICommand>.Instance.GetRegisteredExecutors<ScriptFinishedRunningNotification>()
                .Any(executor => ReferenceEquals(executor, completion)), Is.False);
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            Assert.That(_host.Variables.Get(Marker), Is.EqualTo(1));
            Assert.That(completion.IsCanceled, Is.True, "A new instance cannot complete the canceled interaction");
        }

        [Test]
        public void ResetAfterCompletionStillCancelsBeforeCoroutineConsumesResult()
        {
            _host = new Host(Block(51, Array.Empty<byte>()));
            using var completion = new WaitUntilScriptFinished(PalScriptType.System, 51);
            _host.Dispatch(new ScriptFinishedRunningNotification(51, PalScriptType.Scene));
            _host.Dispatch(new ScriptFinishedRunningNotification(52, PalScriptType.System));
            Assert.That(completion.keepWaiting, Is.True, "Type and ID must both match");
            _host.Manager.AddScript(51);
            _host.Manager.Update(0);
            Assert.That(completion.keepWaiting, Is.False);
            Assert.That(completion.IsCanceled, Is.False);
            _host.Dispatch(new ResetGameStateCommand());
            Assert.That(completion.IsCanceled, Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DisposingExternalWaiterRemovesBothSubscriptions(bool completeFirst)
        {
            _host = new Host(Block(51, Array.Empty<byte>()));
            var completion = new WaitUntilScriptFinished(PalScriptType.System, 51);
            if (completeFirst) _host.Dispatch(new ScriptFinishedRunningNotification(51, PalScriptType.System));
            completion.Dispose();
            Assert.That(completion.keepWaiting, Is.False);
            Assert.That(completion.IsCanceled, Is.EqualTo(!completeFirst));
            Assert.That(CommandExecutorRegistry<ICommand>.Instance.GetRegisteredExecutors<ResetGameStateCommand>()
                .Any(executor => ReferenceEquals(executor, completion)), Is.False);
            Assert.That(CommandExecutorRegistry<ICommand>.Instance.GetRegisteredExecutors<ScriptFinishedRunningNotification>()
                .Any(executor => ReferenceEquals(executor, completion)), Is.False);
        }

        [Test]
        public void ResetUnwindsNestedObjectInteractionsWithoutResumingTheirParents()
        {
            _host = new Host(Block(51, Array.Empty<byte>()));
            bool canceled = false;
            int resumed = 0, disposed = 0;
            WaitUntilScriptFinished completion = null;
            IEnumerator Child()
            {
                try
                {
                    using (completion = new WaitUntilScriptFinished(PalScriptType.System, 51))
                    {
                        yield return completion;
                        resumed++;
                    }
                }
                finally { disposed++; }
            }
            IEnumerator Parent()
            {
                try { yield return Child(); resumed++; }
                finally { disposed++; }
            }
            var interaction = PlayerGamePlayManager.RunInteractionAsync(Parent(), () => canceled);
            Assert.That(interaction.MoveNext(), Is.True);
            _host.Dispatch(new ResetGameStateCommand());
            canceled = true;
            Assert.That(interaction.MoveNext(), Is.False);
            Assert.That(completion.IsCanceled, Is.True);
            Assert.That(resumed, Is.Zero, "Neither the object nor a linked parent may run post-script actions");
            Assert.That(disposed, Is.EqualTo(2));
            Assert.That(CommandExecutorRegistry<ICommand>.Instance.GetRegisteredExecutors<ResetGameStateCommand>()
                .Any(executor => ReferenceEquals(executor, completion)), Is.False);
        }

        [Test]
        public void CancelingBattleWaitUnwindsNestedInteractionsButKeepsOtherScripts()
        {
            var battle = new WaitUntilCanceled();
            _host = new Host(
                Block(51, Bytes(w =>
                {
                    Mode(w, 2);
                    Note(w);
                    Set(w, Marker, 1);
                })),
                Block(52, Bytes(w =>
                {
                    Wait(w, 1);
                    Set(w, OtherMarker, 1);
                })));
            _host.BeforeDispatch = command =>
            {
                if (command is UIDisplayNoteCommand)
                    _host.Dispatch(new ScriptRunnerAddWaiterRequest(battle, interruptsGroup: true));
            };

            int resumed = 0, disposed = 0;
            using var completion = new WaitUntilScriptFinished(PalScriptType.System, 51);
            IEnumerator Child()
            {
                try
                {
                    yield return completion;
                    resumed++;
                }
                finally
                {
                    disposed++;
                }
            }

            IEnumerator Parent()
            {
                try
                {
                    yield return Child();
                    resumed++;
                }
                finally
                {
                    disposed++;
                }
            }

            _host.Manager.AddScript(51);
            _host.Manager.AddScript(52);
            _host.Manager.Update(0);
            var interaction = PlayerGamePlayManager.RunInteractionAsync(Parent(), () => false);
            Assert.That(interaction.MoveNext(), Is.True);
            battle.CancelWait();
            _host.Manager.CancelScriptsWaitingFor(battle);
            Assert.That(interaction.MoveNext(), Is.False);
            Assert.That(completion.IsCanceled, Is.True);
            Assert.That(resumed, Is.Zero);
            Assert.That(disposed, Is.EqualTo(2));

            _host.Manager.Update(1.1f);
            Assert.That(_host.Variables.Get(Marker), Is.Zero);
            Assert.That(_host.Variables.Get(OtherMarker), Is.EqualTo(1));
        }

        [Test]
        public void NestedInteractionsPreserveNormalYieldAndCompletionOrder()
        {
            object nativeYield = new();
            var order = new List<int>();
            IEnumerator Child() { order.Add(1); yield return nativeYield; order.Add(2); }
            IEnumerator Parent() { yield return Child(); order.Add(3); }
            var interaction = PlayerGamePlayManager.RunInteractionAsync(Parent(), () => false);
            Assert.That(interaction.MoveNext(), Is.True);
            Assert.That(interaction.Current, Is.SameAs(nativeYield));
            Assert.That(order, Is.EqualTo(new[] { 1 }));
            Assert.That(interaction.MoveNext(), Is.False);
            Assert.That(order, Is.EqualTo(new[] { 1, 2, 3 }));
        }

#if PAL3
        [TestCase(936)]
        [TestCase(950)]
        public void TangjiabaoSkipsOnlyThePlayerApproachOnEntry(int codepage)
        {
            var patcher = new PalScriptPatcher();
            var walk = new ActorPathToCommand(-1, 28, 130, 0);
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1501, "_q05_q05",
                1144, codepage, walk, out var patched, "Q05.sce"), Is.True);
            Assert.That(((ScriptRunnerGotoCommand)patched).Offset, Is.EqualTo(1176));
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1501, "_q06_q06",
                1144, codepage, walk, out _, "q06.sce"), Is.False);
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1501, "_q05_q05",
                1144, codepage, new ActorPathToCommand(1, 28, 130, 0), out _, "q05.sce"), Is.False);
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1302, "毒龙胆",
                76, codepage, new ActorPathToCommand(-1, 29, 132, 0), out _, "q05.sce"), Is.False);
        }

        [TestCase(936)]
        [TestCase(950)]
        public void PenglaiOnlyStagesTheBoatInstantlyBeforeTheVisibleTrip(int codepage)
        {
            var patcher = new PalScriptPatcher();
            var staging = new SceneMoveObjectCommand(10, -500f, 0f, 0f, .1f);
            var arrival = new SceneMoveObjectCommand(10, 500f, 0f, 0f, 8f);
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1601, "进入蓬莱码头",
                56, codepage, staging, out var patched, "M06.sce"), Is.True);
            var move = (SceneMoveObjectCommand)patched;
            Assert.That(move.Duration, Is.Zero);
            Assert.That(move.GameBoxXOffset, Is.EqualTo(-500f));
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1601, "进入蓬莱码头",
                104, codepage, arrival, out _, "m06.sce"), Is.False);
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1601, "进入镇江码头",
                56, codepage, staging, out _, "q03.sce"), Is.False);
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1602, "离开蓬莱码头",
                56, codepage, staging, out _, "m06.sce"), Is.False);
        }

        [Test]
        public void Pal3XueJianLineCorrectsOnlyTheNewImmortalRealmChoice()
        {
            var patcher = new PalScriptPatcher();
            var line = new DialogueRenderTextCommand("可我还是会选择象现在这样");
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1002, "新仙界入口处（雪见）",
                2701, 936, line, out var corrected, "m25.sce"), Is.True);
            Assert.That(((DialogueRenderTextCommand)corrected).DialogueText, Is.EqualTo("可我还是会选择像现在这样"));
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1002, "新仙界入口处（雪见）",
                2701, 936, line, out _, "m24.sce"), Is.False);
        }

        [Test]
        public void Pal3CompassTutorialPatchUpdatesOnlyExactQ01TargetsAndPreservesFormatting()
        {
            var gbk = System.Text.Encoding.GetEncoding(936);
            byte[] DialogueScriptAtOffset(int offset, string text) => Bytes(w =>
            {
                Assert.That(offset % 4, Is.EqualTo(0));
                for (int i = 0; i < offset / 4; i++)
                    Op(w, 18);
                byte[] encoded = gbk.GetBytes(text);
                Op(w, 62);
                w.Write((ushort)(encoded.Length + 1));
                w.Write(encoded);
                w.Write((byte)0);
            });

            SceScriptBlock NamedBlock(uint id, string description, byte[] bytes) => new()
            {
                Id = id,
                Description = description,
                ScriptData = bytes,
                UserVariables = Array.Empty<SceUserVarInfo>(),
            };

            const string originalXiaoSi = "小四：\\n看见没？\\i左下角\\r那东西叫作\\i“司南”\\r，只要点一下，就能看到地图，认清方向了。";
            const string expectedXiaoSi = "小四：\\n看见没？\\i左上角\\r那东西叫作\\i“司南”\\r，只要点一下，就能看到地图，认清方向了。";
            const string originalRen = "任从容：\\n地图是行走江湖所必备的东西！有了它，你在野外迷了路也不要紧。看见没？左下角那东西叫“司南”，只要点一下，就能看到地图，认清方向了，这可是救人命的好东西。";
            const string expectedRen = "任从容：\\n地图是行走江湖所必备的东西！有了它，你在野外迷了路也不要紧。看见没？左上角那东西叫“司南”，只要点一下，就能看到地图，认清方向了，这可是救人命的好东西。";
            const string originalTao = "陶维扬：\\n渡过西边渡口再向西就是九龙坡，那是好大一片森林，很容易迷路。\\n要是不熟路径，可以买个司南指路，但最好还是请熟悉道路的樵夫带路。";
            const string unrelatedBottomLeft = "路人：\\n左下角有棵树。";

            var patcher = new PalScriptPatcher();
            var dispatched = new List<DialogueRenderTextCommand>();
            var tutorialBlocks = new[]
            {
                NamedBlock(1285, "小四", DialogueScriptAtOffset(80, originalXiaoSi)),
                NamedBlock(1318, "任从容", DialogueScriptAtOffset(828, originalRen)),
                NamedBlock(1224, "陶维扬", DialogueScriptAtOffset(80, originalTao)),
                NamedBlock(1284, "韩用－小四", DialogueScriptAtOffset(56, "原始欢迎词")),
                NamedBlock(1999, "路人", DialogueScriptAtOffset(80, unrelatedBottomLeft))
            };
            _host = new Host(patcher, tutorialBlocks);
            _host.BeforeDispatch = command =>
            {
                if (command is DialogueRenderTextCommand dialogue)
                    dispatched.Add(dialogue);
            };

            Assert.That(_host.Manager.TryStartSceneScript(
                new SceFile(Array.Empty<SceIndex>(), tutorialBlocks, 936), "小四", out _, "q01.sce"), Is.True);
            _host.Manager.Update(0f);
            foreach (uint scriptId in new uint[] { 1318, 1224, 1284, 1999 })
            {
                _host.Manager.AddScript(scriptId);
                _host.Manager.Update(0f);
            }

            Assert.That(dispatched.Count, Is.EqualTo(5));
            Assert.That(dispatched[0].DialogueText, Is.EqualTo(expectedXiaoSi));
            Assert.That(dispatched[1].DialogueText, Is.EqualTo(expectedRen));
            Assert.That(dispatched[2].DialogueText, Is.EqualTo(originalTao));
            Assert.That(dispatched[3].DialogueText, Does.Contain("柒才").And.Not.Contain("左上角"));
            Assert.That(dispatched[4].DialogueText, Is.EqualTo(unrelatedBottomLeft));

            // Bounded CP950 support preserves Traditional wording/formatting without assuming unverified offsets,
            // and never touches non-q01 scenes or unrelated dialogue.
            var traditionalXiaoSi = new DialogueRenderTextCommand("小四：\\n看見沒？\\i左下角\\r那東西叫作\\i「司南」\\r，只要點一下，就能看到地圖，認清方向了。");
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1285, "小四", 84, 950,
                traditionalXiaoSi, out ICommand patchedTraditional, "q01.sce"), Is.True);
            Assert.That(((DialogueRenderTextCommand)patchedTraditional).DialogueText,
                Is.EqualTo("小四：\\n看見沒？\\i左上角\\r那東西叫作\\i「司南」\\r，只要點一下，就能看到地圖，認清方向了。"));

            var traditionalRen = new DialogueRenderTextCommand("任從容：\\n看見沒？左下角那東西叫「司南」。");
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1318, "任從容", 840, 950,
                traditionalRen, out ICommand patchedTraditionalRen, "q01.sce"), Is.True);
            Assert.That(((DialogueRenderTextCommand)patchedTraditionalRen).DialogueText,
                Is.EqualTo("任從容：\\n看見沒？左上角那東西叫「司南」。"));

            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1285, "小四", 84, 950,
                traditionalXiaoSi, out ICommand wrongScene, "q02.sce"), Is.False);
            Assert.That(wrongScene, Is.SameAs(traditionalXiaoSi));

            var wrongOffset = new DialogueRenderTextCommand(originalXiaoSi);
            Assert.That(patcher.TryPatchCommandInScript(PalScriptType.Scene, 1285, "小四", 84, 936,
                wrongOffset, out ICommand unpatchedWrongOffset, "q01.sce"), Is.False);
            Assert.That(unpatchedWrongOffset, Is.SameAs(wrongOffset));
        }
#endif

        private sealed class Host : IDisposable,
            ICommandExecutor<ScriptFinishedRunningNotification>,
            ICommandExecutor<ScriptFailedToRunNotification>
        {
            public UserVariableManager Variables { get; } = new();
            public ScriptManager Manager { get; }
            public Action<ICommand> BeforeDispatch;
            public int Completions;
            public int Failures;
            private readonly CommandDispatcher<ICommand> _dispatcher = new(CommandExecutorRegistry<ICommand>.Instance);

            public Host(params SceScriptBlock[] blocks) : this(new Patcher(), blocks)
            {
            }

            public Host(IPalScriptPatcher patcher, params SceScriptBlock[] blocks)
            {
                var file = new SceFile(Array.Empty<SceIndex>(), blocks, 936);
                var resolver = new SceCommandTypeResolver();
                resolver.Init();
                Manager = new ScriptManager(file, file, Variables, new SceCommandParser(resolver), patcher, Dispatch);
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Dispatch(ICommand command)
            {
                BeforeDispatch?.Invoke(command);
                _dispatcher.TryDispatchAndExecute(command);
            }

            public void Execute(ScriptFinishedRunningNotification command) => Completions++;
            public void Execute(ScriptFailedToRunNotification command) => Failures++;
            public void Dispose()
            {
                Manager.Dispose();
                Variables.Dispose();
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            }
        }

        private sealed class Patcher : IPalScriptPatcher
        {
            public Dictionary<string, ICommand> PatchedCommands { get; } = new();
        }

        private static SceScriptBlock Block(uint id, byte[] bytes, int initial = 0) => new()
        {
            Id = id, Description = "Script runtime regression", ScriptData = bytes,
            UserVariables = new[] { new SceUserVarInfo { Type = 1, InitData = BitConverter.GetBytes(initial) } }
        };

        private static byte[] Bytes(Action<BinaryWriter> write)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) write(writer);
            return stream.ToArray();
        }

        private static void Op(BinaryWriter w, ushort id, ushort mask = 0) { w.Write(id); w.Write(mask); }
        private static void Mode(BinaryWriter w, int mode) { Op(w, 2); w.Write(mode); }
        private static void Wait(BinaryWriter w, float seconds) { Op(w, 1); w.Write(seconds); }
        private static void Set(BinaryWriter w, ushort variable, int value) { Op(w, 13, 1); w.Write(value); w.Write(variable); }
        private static void Add(BinaryWriter w, ushort variable, int value) { Op(w, 14, 1); w.Write(value); w.Write(variable); }
        private static void Call(BinaryWriter w, int script) { Op(w, 16); w.Write(script); }

        private static void LoadScene(BinaryWriter w)
        {
            Op(w, 63);
            foreach (byte name in new byte[] { (byte)'c', (byte)'s' })
            {
                w.Write((ushort)2);
                w.Write(name);
                w.Write((byte)0);
            }
        }

        private static void Note(BinaryWriter w) { Op(w, 68); w.Write((ushort)2); w.Write((byte)'x'); w.Write((byte)0); }
        private static void IfEqual(BinaryWriter w, ushort variable, int value)
        {
            Op(w, 5); w.Write(0);
            Op(w, 8, 1); w.Write(value); w.Write(variable);
            // An incorrect condition takes an intentionally invalid jump. The test
            // must fail instead of silently succeeding with a missing marker.
            Op(w, 12); w.Write(int.MaxValue);
        }
    }
}
