// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Linq;
    using System.IO;
    using GameSystems.Battle;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using State;
    using Model = global::Pal3.Battle;
    using Hud = global::Pal3.Battle.Presentation;

    public sealed class BattlePlayerMemorySaveTests
    {
#if PAL3A
        [Test]
        public void PlayerHeaderPreservesPal3FavorSeparatelyFromPal3AFavor()
        {
            var data = new byte[0x38];
            var save = new GameSaveSnapshot();
            int[] values = { int.MinValue, -2, 0, 20, 45, int.MaxValue };
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), 82);
            for (int i = 0; i < values.Length; i++)
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8 + i * 4), values[i]);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x20), 33);
            OriginalSaveImporter.ReadPal3APlayerHeader(data, save);
            Assert.That(save.NativePal3Favor, Is.EqualTo(values));
            Assert.That(save.NativeSwordAttackBonus, Is.EqualTo(82));
            var draft = save.CopyForEdit();
            draft.NativePal3Favor[0] = 1;
            Assert.That(save.NativePal3Favor, Is.EqualTo(values));

            // Keep the normal v2 representation when the PAL3 block is empty,
            // even if PAL3A's following favor table has a nonzero first row.
            Array.Clear(data, 8, 24);
            foreach (int attack in new[] { int.MinValue, 0, 35 })
            {
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), attack);
                OriginalSaveImporter.ReadPal3APlayerHeader(data, save);
                Assert.That(save.NativeSwordAttackBonus, Is.Null);
                Assert.That(save.NativePal3Favor, Is.Null);
            }
        }
#endif

        [Test]
        public void GlobalAutomaticProfileGuaranteesAttackWithoutGrantingExtraResources()
        {
            for (int flags = 0; flags < 64; flags++)
            {
                int effective = BattleManager.GlobalAutomaticProfile(flags);
                Assert.That(effective & 33, Is.EqualTo(33));
                Assert.That(effective & 16, Is.EqualTo(flags & 16));
                Assert.That(effective & 14, Is.EqualTo((flags & 15) == 0 ? 14 : flags & 14));
                Assert.That(BattleManager.GlobalAutomaticProfile(effective), Is.EqualTo(effective));
            }
        }

#if PAL3
        [Test]
        public void LegacyReservedBytesDifferFromSevenExhaustedTreasures()
        {
            var battle = new SavedBattleProgress();
            var tail = new byte[80];
            OriginalSaveImporter.ReadPal3TreasureTail(Array.Empty<byte>(), battle);
            OriginalSaveImporter.ReadPal3TreasureTail(tail, battle);
            Assert.That(battle.TreasureUses, Is.Empty);
            tail[0] = 3;
            OriginalSaveImporter.ReadPal3TreasureTail(tail, battle);
            Assert.That(battle.TreasureUses.Count, Is.EqualTo(7));
            Assert.That(battle.TreasureUses.Values, Is.All.EqualTo(0));
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadPal3TreasureTail(new byte[7], battle));
        }
#endif

        [Test]
        public void NativeTreasureCountersKeepZeroAndMapElementsToItems()
        {
            var battle = new SavedBattleProgress();
            OriginalSaveImporter.ReadTreasureUses(new byte[] { 9, 1, 2, 0, 4, 5, 6, 7 }, battle);
#if PAL3
            int[] expected = { 0, 4, 1, 2, 5, 7, 6 };
#elif PAL3A
            int[] expected = { 0, 4, 1, 2, 5, 7 };
#endif
            Assert.That(battle.TreasureUses.Count, Is.EqualTo(expected.Length));
            for (int i = 0; i < expected.Length; i++)
                Assert.That(battle.TreasureUses[6119 + i], Is.EqualTo(expected[i]));
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadTreasureUses(new byte[7], battle));
        }

        private static SavedBattlePlayerMemory Player() => new()
        {
            ActorIdentity = 0,
            Repeat = new Model.BattleRepeatCommand { ActorIdentity = 0, Kind = 0x105, AbilityId = 301 },
            MagicPage = 3,
            AbilityRows = new List<SavedBattleAbilityMemory>
            {
                new() { Page = Hud.BattleHudPage.Magic, Category = 3, AbilityId = 301 },
                new() { Page = Hud.BattleHudPage.Skills, Category = 0, AbilityId = 201 },
            },
        };

        [Test]
        public void OptionalV2MemoryRoundtripsDeepCopiesAndMissingOldFieldIsEmpty()
        {
            Assert.That(GameSaveSnapshot.CurrentVersion, Is.EqualTo(2));
            var progress = new SavedBattleProgress { PlayerMemory = new List<SavedBattlePlayerMemory> { Player() } };
            Assert.That(progress.IsValid(), Is.True);
            var json = JObject.FromObject(progress);
            var restored = JsonConvert.DeserializeObject<SavedBattleProgress>(json.ToString());
            Assert.That(restored.IsValid(), Is.True);
            Assert.That(restored.PlayerMemory[0].MagicPage, Is.EqualTo(3));
            Assert.That(restored.PlayerMemory[0].Repeat.AbilityId, Is.EqualTo(301));
            var copy = restored.Copy();
            copy.PlayerMemory[0].Repeat.AbilityId = 9999;
            copy.PlayerMemory[0].AbilityRows[0].AbilityId = 9998;
            copy.PlayerMemory.Clear();
            Assert.That(restored.PlayerMemory[0].Repeat.AbilityId, Is.EqualTo(301));
            Assert.That(restored.PlayerMemory[0].AbilityRows[0].AbilityId, Is.EqualTo(301));
            Assert.That(json.Remove("PlayerMemory"), Is.True);
            var legacy = JsonConvert.DeserializeObject<SavedBattleProgress>(json.ToString());
            Assert.That(legacy.IsValid(), Is.True);
            Assert.That(BattlePlayerMemoryStorage.Commands(legacy.PlayerMemory), Is.Empty);
            Assert.That(BattlePlayerMemoryStorage.Menu(legacy.PlayerMemory).MagicCategories, Is.Empty);
            Assert.That(BattlePlayerMemoryStorage.Menu(legacy.PlayerMemory).AbilityRows, Is.Empty);
        }

        [Test]
        public void RuntimeMemoryUsesStablePlayerIdentityAndAbilityIdAndDetachesEveryBoundary()
        {
            var player = Player();
            var players = new List<SavedBattlePlayerMemory> { player };
            var commands = BattlePlayerMemoryStorage.Commands(players);
            var menu = BattlePlayerMemoryStorage.Menu(players);
            var encoded = BattlePlayerMemoryStorage.Capture(commands, menu, Array.Empty<SavedBattlePlayerMemory>());
            Assert.That(encoded.Single().ActorIdentity, Is.Zero);
            Assert.That(encoded.Single().AbilityRows.Select(row => row.AbilityId), Is.EquivalentTo(new[] { 301, 201 }));
            player.Repeat.AbilityId = 9997;
            commands[0].AbilityId = 9998;
            menu.AbilityRows.Clear();
            Assert.That(encoded[0].Repeat.AbilityId, Is.EqualTo(301));
            Assert.That(encoded[0].AbilityRows, Has.Count.EqualTo(2));
            var custom = new Hud.BattleHudMenuMemory(new Dictionary<string, int> { ["A"] = 3 }, null);
            Assert.That(BattlePlayerMemoryStorage.Capture(new Dictionary<int, Model.BattleRepeatCommand>(),
                custom, Array.Empty<SavedBattlePlayerMemory>()), Is.Empty);
        }

        [Test]
        public void MutatingACapturedSnapshotDoesNotChangeTheLiveOwnersMenu()
        {
            var owner = new BattleProgress(null, null, null, null);
            owner.MenuMemory.MagicCategories["party:0"] = 4;
            var key = new Hud.BattleHudAbilityMemoryKey("party:0", Hud.BattleHudPage.Magic, 4);
            owner.MenuMemory.AbilityRows[key] = 325;
            SavedBattleProgress snapshot = owner.Capture();
            snapshot.PlayerMemory[0].MagicPage = 2;
            snapshot.PlayerMemory[0].AbilityRows[0].AbilityId = 9999;
            snapshot.PlayerMemory.Clear();
            Assert.That(owner.MenuMemory.MagicCategories["party:0"], Is.EqualTo(4));
            Assert.That(owner.MenuMemory.AbilityRows[key], Is.EqualTo(325));
            Assert.That(owner.Capture().PlayerMemory[0].MagicPage, Is.EqualTo(4));
        }

#if PAL3
        [TestCase(0, 0x4E00)]
        [TestCase(1, 0x3000)]
        [TestCase(2, 0x2000)]
        [TestCase(3, 0x2000)]
#elif PAL3A
        [TestCase(0, 0x3FE)]
        [TestCase(1, 0x3FE)]
        [TestCase(2, 0x3F0)]
        [TestCase(3, 0x3F0)]
#endif
        public void FixedMiscEndsBeforeEveryApplicableExplorationLayer(int layers, int length)
        {
#if PAL3
            const int maps = 0xB0;
            const int first = 0x3000, second = 0x2000;
#elif PAL3A
            const int maps = 0xB8;
            const int first = 0x3FE, second = 0x3F0;
#endif
            var file = new byte[layers == 0 ? 0x200 + length : 0x5000];
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(maps), 0x200 + first);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(maps + 4), 0x200 + second);
            Assert.That(OriginalSaveImporter.ReadFixedMisc(file, 0x200, file.Length, layers).Length, Is.EqualTo(length));
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(maps), 0x201);
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.ReadFixedMisc(file, 0x200, file.Length, 1).Length.ToString());
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        public void MalformedMemoryIsRejectedBeforePublishingAnyOwnerCache(int problem)
        {
            var progress = new SavedBattleProgress { PlayerMemory = new List<SavedBattlePlayerMemory> { Player() } };
            var player = progress.PlayerMemory[0];
            switch (problem)
            {
                case 0:
                    player.ActorIdentity = 5;
                    break;
                case 1:
                    player.MagicPage = 6;
                    break;
                case 2:
                    player.Repeat.ActorIdentity = 1;
                    break;
                case 3:
                    player.Repeat.Kind = 0x999;
                    break;
                case 4:
                    player.AbilityRows[0].Category = 6;
                    break;
                case 5:
                    player.AbilityRows.Add(player.AbilityRows[0].Copy());
                    break;
                case 6:
                    progress.PlayerMemory.Add(player.Copy());
                    break;
                case 7:
                    progress.PlayerMemory = null;
                    break;
            }
            Assert.That(progress.IsValid(), Is.False);
            var owner = new BattleProgress(null, null, null, null);
            owner.MenuMemory.MagicCategories["party:0"] = 4;
            var before = owner.MenuMemory;
            Assert.Throws<ArgumentException>(() => owner.Restore(progress));
            Assert.That(owner.MenuMemory, Is.SameAs(before));
            Assert.That(owner.MenuMemory.MagicCategories["party:0"], Is.EqualTo(4));
        }

#if PAL3
        private const int MemoryOffset = 0x27978;
#elif PAL3A
        private const int MemoryOffset = 0x44;
#endif

        private static byte[] NativeMemory(int page)
        {
            var data = new byte[MemoryOffset + 11 * 0x34];
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(MemoryOffset), 0x105);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(MemoryOffset + 4), 301);
            data[MemoryOffset + 0x28] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(MemoryOffset + 0x2C), page);
            return data;
        }

        [Test]
        public void EquipmentThrowSaveKeepsUnknownCommandOutOfLegacyRepeat()
        {
            byte[] data = NativeMemory(-1);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(MemoryOffset), 0x10f);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(MemoryOffset + 4), 82101);
            var players = OriginalSaveImporter.ReadOriginalBattlePlayerMemory(data);
#if PAL3
            Assert.That(BattlePlayerMemoryStorage.Commands(players), Is.Empty);
#elif PAL3A
            var commands = new Dictionary<int, Model.BattleRepeatCommand>
            {
                [0] = new Model.BattleRepeatCommand { ActorIdentity = 0, Kind = 0x10f, AbilityId = 82101 }
            };
            var captured = BattlePlayerMemoryStorage.Capture(commands, new Hud.BattleHudMenuMemory(), players);
            Assert.That(commands[0].Kind, Is.EqualTo(0x10f), "Saving must not change the live command.");
            Assert.That(players.Single(entry => entry.ActorIdentity == 0).Repeat.Kind, Is.EqualTo(0x106));
            Assert.That(players.Single(entry => entry.ActorIdentity == 0).Repeat.AbilityId, Is.EqualTo(82101));
            Assert.That(captured.Single().Repeat.Kind, Is.EqualTo(0x106));
            Assert.That(JObject.FromObject(captured.Single()).Properties().Select(property => property.Name),
                Is.EquivalentTo(JObject.FromObject(Player()).Properties().Select(property => property.Name)));

            string root = Path.Combine(Path.GetTempPath(), "Pal3Throw-" + Guid.NewGuid().ToString("N"));
            try
            {
                var snapshot = new GameSaveSnapshot { City = "m10", Scene = "2", Battle = new SavedBattleProgress { PlayerMemory = captured } };
                Assert.That(new SaveSlotStore(root).Write(1, snapshot, save => save.Battle.IsValid()), Is.True);
                var loaded = new SaveSlotStore(root).Read(1, save => save.Battle.IsValid());
                Assert.That(loaded.RecoveredBackup, Is.False);
                var restored = BattlePlayerMemoryStorage.Commands(loaded.Snapshot.Battle.PlayerMemory)[0];
                Assert.That(restored.Kind, Is.EqualTo(0x106));
                Assert.That(restored.AbilityId, Is.EqualTo(82101));
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, true);
            }
#endif
        }

        [TestCase(0, 1)]
        [TestCase(1, 2)]
        [TestCase(2, 8)]
        [TestCase(3, 4)]
        [TestCase(4, 16)]
        [TestCase(5, 3)]
        public void NativeMagicPageUsesCombatOrderAndDoesNotInventAnAbilityRow(int page, int elementMask)
        {
            var players = OriginalSaveImporter.ReadOriginalBattlePlayerMemory(NativeMemory(page));
            var player = players.Single(player => player.ActorIdentity == 0);
            Assert.That(player.MagicPage, Is.EqualTo(page));
            Assert.That(Hud.BattleHudPresenter.MagicCategory(elementMask), Is.EqualTo(page));
            Assert.That(player.Repeat.Kind, Is.EqualTo(0x105));
            Assert.That(player.Repeat.AbilityId, Is.EqualTo(301));
            Assert.That(player.AbilityRows, Is.Empty, "The original repeat command is not a saved list selection.");
            Assert.That(BattlePlayerMemoryStorage.IsValid(players), Is.True);
        }

        [Test]
        public void NativePagesBelongToAllFiveStableIdentitiesIndependently()
        {
            byte[] bytes = NativeMemory(2);
            int[] pages = { 2, 3, 5, 0, 4 };
            for (int identity = 0; identity < 5; identity++)
            {
                int offset = MemoryOffset + identity * 0x34;
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset + 0x2C), pages[identity]);
            }
            var players = OriginalSaveImporter.ReadOriginalBattlePlayerMemory(bytes);
            Assert.That(players, Has.Count.EqualTo(5));
            foreach (var player in players)
                Assert.That(player.MagicPage, Is.EqualTo(pages[player.ActorIdentity]));
        }

        [TestCase(-1)]
        [TestCase(6)]
        [TestCase(int.MaxValue)]
        public void InvalidNativePageDoesNotBecomeAStandardCategory(int page)
        {
            var player = OriginalSaveImporter.ReadOriginalBattlePlayerMemory(NativeMemory(page)).Single(player => player.ActorIdentity == 0);
            Assert.That(player.MagicPage, Is.Null);
            Assert.That(player.Repeat.AbilityId, Is.EqualTo(301));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void InvalidNativeCommandRetainsItsIndependentPage(int problem)
        {
            var bytes = NativeMemory(3);
            if (problem == 0)
                bytes[MemoryOffset + 0x28] = 2;
            else if (problem == 1)
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(MemoryOffset + 8), 1);
            else
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(MemoryOffset), 0x999);
            var player = OriginalSaveImporter.ReadOriginalBattlePlayerMemory(bytes).Single(player => player.ActorIdentity == 0);
            Assert.That(player.Repeat, Is.Null);
            Assert.That(player.MagicPage, Is.EqualTo(3));
            Assert.That(player.AbilityRows, Is.Empty);
        }

#if PAL3
        [Test, Category("LocalGameData")]
        public void ActualOriginalArchivesKeepWindAndEarthPagesWithoutInventedRows()
        {
            string dataRoot = Environment.GetEnvironmentVariable("PAL3_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(dataRoot))
                Assert.Ignore("Requires local original PAL3 archives.");
            string folder = Path.GetFullPath(Path.Combine(dataRoot, "..", "..", "PAL3 Installation", "save"));
            foreach (string name in new[] { "pal02.arc", "pal03.arc", "pal04.arc" })
            {
                string path = Path.Combine(folder, name);
                if (!File.Exists(path))
                    Assert.Ignore("Requires original archive " + name);
                byte[] bytes = File.ReadAllBytes(path);
                int misc = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0xAC));
                int end = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0xBC));
                var players = OriginalSaveImporter.ReadOriginalBattlePlayerMemory(bytes.AsSpan(misc, end - misc));
                var first = players.Single(player => player.ActorIdentity == 0);
                Assert.That(first.MagicPage, Is.EqualTo(3));
                Assert.That(first.Repeat.Kind, Is.EqualTo(0x103));
                Assert.That(first.AbilityRows, Is.Empty);
                if (name == "pal04.arc")
                    Assert.That(players.Single(player => player.ActorIdentity == 1).MagicPage, Is.EqualTo(4));
            }
        }

#endif
        [Test]
        public void ShortOriginalMiscDoesNotReadMapMasksAsPlayerState()
        {
            Assert.That(OriginalSaveImporter.ReadOriginalBattlePlayerMemory(new byte[0x128]), Is.Empty);
            Assert.That(OriginalSaveImporter.ReadOriginalBattlePlayerMemory(new byte[MemoryOffset + 5 * 0x34]), Is.Empty);
        }

#if PAL3A
        [Test]
        public void Pal3AUsesItsOwnRecordEvenWithPlausiblePal3Bytes()
        {
            var data = new byte[0x27CB4];
            NativeMemory(4).CopyTo(data, 0);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x27978 + 0x2C), 1);
            var first = OriginalSaveImporter.ReadOriginalBattlePlayerMemory(data).Single(x => x.ActorIdentity == 0);
            Assert.That(first.MagicPage, Is.EqualTo(4));
            Assert.That(first.Repeat.AbilityId, Is.EqualTo(301));
        }
#endif
    }
}
