// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Command.Extensions;
    using Constants;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Gdb;
    using Core.DataReader.Sce;
    using Core.FileSystem;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using Newtonsoft.Json;
    using NUnit.Framework;

    public sealed class SpecialGameplayTests
    {
        [Test]
        public void MonsterCatalogueSnapshotsAreIndependentAndOldSnapshotsStartEmpty()
        {
            var state = new State.SavedBattleProgress();
            Assert.That(state.DefeatedMonsters, Is.Empty);
            state.DefeatedMonsters.Add(501);
            var copy = state.Copy();
            copy.DefeatedMonsters.Add(502);
            Assert.That(state.DefeatedMonsters, Is.EquivalentTo(new[] { 501 }));
            Assert.That(copy.IsValid(), Is.True);
            copy.DefeatedMonsters.Add(-1);
            Assert.That(copy.IsValid(), Is.False);
            var old = Newtonsoft.Json.JsonConvert.DeserializeObject<State.SavedBattleProgress>("{}");
            Assert.That(old.DefeatedMonsters, Is.Empty);
            Assert.That(old.IsValid(), Is.True);
        }

        [Test]
        public void PreviousV2BattleProgressAcceptsRegularSavesAndRejectsStoryPreviews()
        {
            var settings = new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error };
            var regular = JsonConvert.DeserializeObject<State.SavedBattleProgress>("{\"StoryPreview\":false}", settings);
            var preview = JsonConvert.DeserializeObject<State.SavedBattleProgress>("{\"StoryPreview\":true}", settings);

            Assert.That(regular.IsValid(), Is.True);
            Assert.That(preview.IsValid(), Is.False);
            Assert.That(JsonConvert.SerializeObject(regular.Copy()), Does.Not.Contain("StoryPreview"));
        }

        [Test]
        public void OriginalMonsterCatalogueConsumesOnlyItsCountedDwordTable()
        {
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true))
            {
                writer.Write(3);
                writer.Write(501);
                writer.Write(502);
                writer.Write(501);
                writer.Write(0x12345678);
            }
            ReadOnlySpan<byte> data = bytes.ToArray();
            var monsters = State.OriginalSaveImporter.ReadOriginalMonsterCatalogue(ref data);
            Assert.That(monsters, Is.EquivalentTo(new[] { 501, 502 }));
            Assert.That(data.Length, Is.EqualTo(4));
            Assert.That(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data), Is.EqualTo(0x12345678));
        }

        [Test]
        public void RepeatedIngredientsRequireTheEntireStackBeforeAnyConsumption()
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo>
            {
                [6205] = new(),
                [6206] = new(),
                [6208] = new(),
            });
            inventory.TryAdd(6206, 2);
            Assert.That(CraftingRules.TryCraft(inventory, CraftingRules.Medicine(6208), true), Is.False);
            Assert.That(inventory.GetQuantity(6206), Is.EqualTo(2));
            Assert.That(inventory.GetQuantity(6208), Is.Zero);
            inventory.TryAdd(6206, 1);
            Assert.That(CraftingRules.TryCraft(inventory, CraftingRules.Medicine(6208), true), Is.True);
            Assert.That(inventory.GetQuantity(6206), Is.Zero);
            Assert.That(inventory.GetQuantity(6208), Is.EqualTo(1));
        }

        [Test]
        public void CraftingFailureConsumesMaterialsAndNeverCreatesTheProduct()
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo> { [6201] = new(), [6202] = new() });
            inventory.TryAdd(6201, 3);
            Assert.That(CraftingRules.TryCraft(inventory, CraftingRules.Medicine(6202), false), Is.True);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(6202), Is.Zero);
        }

        [Test]
        public void FullProductStackDoesNotConsumeIngredients()
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo> { [6201] = new(), [6202] = new() });
            inventory.TryAdd(6201, 2);
            inventory.TryAdd(6202, int.MaxValue);
            Assert.That(CraftingRules.TryCraft(inventory, CraftingRules.Medicine(6202), true), Is.False);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(2));
        }

        [Test]
        public void ProgressCopiesKeepLearnedRecipesAndDoNotShareMutablePractice()
        {
            var state = new SpecialGameplayState { Compose = new() { [0] = new() { [6202] = 7 } } };
            SpecialGameplayState copy = state.Copy();
            copy.Compose[0][6202] = 9;
            Assert.That(state.Compose[0][6202], Is.EqualTo(7));
            Assert.That(state.IsValid(), Is.True);
            Assert.That(CraftingRules.SuccessChance(0, 6202, 7), Is.EqualTo(67));
            state.Compose[0][6202] = -1;
            Assert.That(state.IsValid(), Is.False);
        }

        [Test]
        public void MinigameControlLockSurvivesInputEnablementAndResetReleasesIt()
        {
            using var player = new GamePlay.PlayerActorManager();
            var owner = Guid.NewGuid();
            player.AddControlLocker(owner);
            player.Execute(new Core.Command.SceCommands.PlayerEnableInputCommand(1));
            player.Execute(new Core.Command.SceCommands.ActorEnablePlayerControlCommand(0));
            Assert.That(player.IsPlayerInputEnabled(), Is.True);
            Assert.That(player.IsPlayerActorControlEnabled(), Is.False);
            player.RemoveControlLocker(owner);
            Assert.That(player.IsPlayerActorControlEnabled(), Is.True);
            player.AddControlLocker(owner);
            player.Execute(new ResetGameStateCommand());
            Assert.That(player.IsPlayerActorControlEnabled(), Is.True);
            Assert.That(player.IsPlayerInputEnabled(), Is.False);
        }

        [Test, Category("LocalGameData")]
        public void RealRecipesConsumeAuthoredMaterialsAndGrantEquippableOrUsableProducts()
        {
            CpkFileSystem files = OpenData();
            using var input = new SafeBinaryReader(files.ReadAllBytes(
                FileConstants.CombatDataFolderVirtualPath + GameConstants.AppName + "_Softstar.gdb"));
            GdbFile database = new GdbFileReader().Read(input, 936);
            CraftingRecipe[] recipes = CraftingRules.ReadRecipes(database.GameItemInfos).ToArray();
#if PAL3
            Assert.That(recipes.Length, Is.GreaterThan(10));
#elif PAL3A
            Assert.That(recipes.Length, Is.EqualTo(40));
#endif
            foreach (CraftingRecipe recipe in recipes)
            {
                using var inventory = new InventoryManager(database.GameItemInfos);
                foreach ((int id, int count) in recipe.Materials)
                    inventory.TryAdd(id, count);
                Assert.That(CraftingRules.TryCraft(inventory, recipe, true), Is.True, recipe.Id.ToString());
                Assert.That(inventory.GetQuantity(recipe.Product), Is.EqualTo(1), recipe.Id.ToString());
                foreach (int material in recipe.Materials.Keys)
                    Assert.That(inventory.GetQuantity(material), Is.Zero, recipe.Id.ToString());
            }
        }

#if PAL3
        [TestCase(2, 1, 1, 1)]
        [TestCase(-2, 1, -1, 1)]
        [TestCase(2, -1, 1, -1)]
        [TestCase(1, 2, 1, 1)]
        [TestCase(-1, -2, -1, -1)]
        public void GuardSightChecksNativeHalfIntegerCorners(int x, int y, int blockedX, int blockedY)
        {
            var blocked = new UnityEngine.Vector2Int(blockedX, blockedY);
            Assert.That(SceneChallengeManager.HasClearSight(UnityEngine.Vector2Int.zero,
                new UnityEngine.Vector2Int(x, y), point => point != blocked), Is.False);
        }

        [TestCase(6408)]
        [TestCase(6413)]
        [TestCase(6001)]
        [TestCase(6010)]
        [TestCase(6021)]
        [TestCase(6023)]
        [TestCase(6025)]
        [TestCase(6026)]
        [TestCase(6119)]
        [TestCase(6427)]
        public void PawnshopNeverSellsLimitedStoryRewards(int id) => Assert.That(PawnshopManager.IsAllowedStock(id), Is.False);

        [TestCase(6408)]
        [TestCase(6409)]
        [TestCase(6410)]
        [TestCase(6411)]
        [TestCase(6412)]
        [TestCase(6413)]
        [TestCase(6427)]
        [TestCase(6119)]
        [TestCase(6120)]
        [TestCase(6121)]
        [TestCase(6122)]
        [TestCase(6123)]
        [TestCase(6124)]
        [TestCase(6125)]
        [TestCase(6603)]
        public void PawnshopRejectsProtectedSaleItemsEvenWithAPositivePrice(int id) =>
            Assert.That(PawnshopManager.CanSellItem(id, new GameItemInfo { Type = ItemType.Treasure, Price = 5000 }), Is.False);

        [TestCase(ItemType.None, 5000, false)]
        [TestCase(ItemType.Plot, 5000, false)]
        [TestCase(ItemType.Corpse, 5000, false)]
        [TestCase(ItemType.Ore, 5000, false)]
        [TestCase(ItemType.Treasure, 0, false)]
        [TestCase(ItemType.Treasure, 5000, true)]
        [TestCase(ItemType.Healing, 5000, true)]
        [TestCase(ItemType.Weapon, 5000, true)]
        [TestCase(ItemType.Antique, 5000, true)]
        public void PawnshopSalePolicyKeepsOrdinaryPricedItems(ItemType type, int price, bool allowed) =>
            Assert.That(PawnshopManager.CanSellItem(6407, new GameItemInfo { Type = type, Price = price }), Is.EqualTo(allowed));

        [Test]
        public void UnknownLegacySwordHistorySurvivesSerializationWithoutInventingFaces()
        {
            var state = new SpecialGameplayState { SwordFacesKnown = false, SwordPurifyingEnabled = true };
            var copy = Newtonsoft.Json.JsonConvert.DeserializeObject<SpecialGameplayState>(Newtonsoft.Json.JsonConvert.SerializeObject(state.Copy()));
            Assert.That(copy.SwordFacesKnown, Is.False);
            Assert.That(copy.PurifiedFaces, Is.Zero);
            Assert.That(new SpecialGameplayState().SwordFacesKnown, Is.True);
        }

        [Test]
        public void NativePawnshopImportKeepsEachPolicyAndItsPurchasedEntries()
        {
            const int records = 0xE8, stride = 0x328, tail = records + 200 * stride;
            var bytes = new byte[tail + 32];
            void Int(int offset, int value) => BitConverter.GetBytes(value).CopyTo(bytes, offset);
            Int(0, 250000);
            Int(tail, 2);
            Int(tail + 4, 1);
            Int(records, 6201);
            bytes[records + 0x320] = 1;
            Int(records + stride, 6202);
            bytes[records + stride + 0x321] = 1;
            Int(records + 50 * stride, 6201);
            Int(tail + 16, 2);
            Int(tail + 20, 1);
            Int(tail + 24, 0);
            Int(tail + 28, 1);
            PawnshopState state = State.OriginalSaveImporter.ReadOriginalPawnshop(bytes);
            Assert.That(state.Level, Is.EqualTo(2));
            Assert.That(state.Manage, Is.EqualTo(1));
            Assert.That(state.Period, Is.EqualTo(2));
            Assert.That(state.Purchased[0], Does.Contain(6201));
            Assert.That(state.Purchased[1], Is.Empty);
            Assert.That(state.Visible[0], Is.EqualTo(new[] { 6202 }));
            Assert.That(state.IsValid(), Is.True);
        }

        [Test]
        public void NativePawnshopImportSkipsEmptyRowsWithoutAcceptingDuplicateItems()
        {
            const int records = 0xE8, stride = 0x328, tail = records + 200 * stride;
            var bytes = new byte[tail + 32];
            void Int(int offset, int value) => BitConverter.GetBytes(value).CopyTo(bytes, offset);
            Int(0, 134918);
            Int(tail, 4);
            Int(records, 6212);
            bytes[records + 0x321] = 1;
            Int(records + stride, 6209);
            bytes[records + stride + 0x320] = 1;
            PawnshopState state = State.OriginalSaveImporter.ReadOriginalPawnshop(bytes);
            Assert.That(state.Investment, Is.EqualTo(134918));
            Assert.That(state.Stock[0], Is.EqualTo(new[] { 6212, 6209 }));
            Assert.That(state.Visible[0], Is.EqualTo(new[] { 6212 }));
            Assert.That(state.Purchased[0], Is.EquivalentTo(new[] { 6209 }));
            Assert.That(state.IsValid(), Is.True);
            Int(records + stride, 6212);
            Assert.Throws<InvalidDataException>(() => State.OriginalSaveImporter.ReadOriginalPawnshop(bytes));
        }

        [Test]
        public void WolfKeepsNativeDistanceHysteresisAndChoosesAnUnblockedEscapeDirection()
        {
            Assert.That(SceneChallengeManager.ShouldWolfRun(7, false), Is.True);
            Assert.That(SceneChallengeManager.ShouldWolfRun(8, false), Is.False);
            Assert.That(SceneChallengeManager.ShouldWolfRun(8, true), Is.True);
            Assert.That(SceneChallengeManager.ShouldWolfRun(11, true), Is.False);
            var player = new UnityEngine.Vector3(-2, 0, 0);
            UnityEngine.Vector3? destination = SceneChallengeManager.FindWolfEscape(UnityEngine.Vector3.zero, player,
                UnityEngine.Vector3.forward, point => point.x <= .1f);
            Assert.That(destination.HasValue, Is.True);
            Assert.That(destination.Value.x, Is.LessThanOrEqualTo(.1f));
            Assert.That((destination.Value - player).sqrMagnitude, Is.GreaterThan(player.sqrMagnitude));
            Assert.That(SceneChallengeManager.FindWolfEscape(UnityEngine.Vector3.zero, player,
                UnityEngine.Vector3.forward, _ => false), Is.Null);
        }

        [Test]
        public void FastGoldFlyReachesItsTargetAtThirtyFramesPerSecond()
        {
            UnityEngine.Vector2 position = UnityEngine.Vector2.zero, target = new(100, 102);
            bool reached = false;
            for (int frame = 0; frame < 30 && !reached; frame++)
                position = global::Pal3.Game.MiniGames.FlySession.StepFly(position, target, 2.08f * 60 / 30, out reached);
            Assert.That(reached, Is.True);
            Assert.That(position.x, Is.InRange(0, 100));
            Assert.That(position.y, Is.InRange(0, 102));
        }

        [Test, Category("LocalGameData")]
        public void SkiRouteUsesTheAuthoredZUpVerticesAndCumulativeDistance()
        {
            CpkFileSystem files = OpenData();
            var route = new global::Pal3.Game.MiniGames.SkiRoute(System.Text.Encoding.GetEncoding(936).GetString(
                files.ReadAllBytes(@"basedata.cpk\Skee_path.ASE")));
            Assert.That(route.Points.Length, Is.EqualTo(4950));
            Assert.That(route.Points[0].x, Is.EqualTo(511.04f).Within(.01f));
            Assert.That(route.Points[0].y, Is.EqualTo(65.19f).Within(.01f));
            Assert.That(route.Points[0].z, Is.EqualTo(12.655f).Within(.01f));
            Assert.That(route.Length, Is.EqualTo(1345.11f).Within(.1f));
            Assert.That(route.Sample(0), Is.EqualTo(route.Points[0]));
            Assert.That(route.Sample(route.Length), Is.EqualTo(route.Points[^1]));
        }

        [TestCase(0, 0)]
        [TestCase(180, 0)]
        [TestCase(181, 30)]
        [TestCase(270, 30)]
        [TestCase(300, 50)]
        [TestCase(340, 75)]
        [TestCase(355, 100)]
        [TestCase(359.5f, 0)]
        public void EncampmentUsesNativeUnequalRecoverySectors(float angle, int percent) =>
            Assert.That(global::Pal3.Game.MiniGames.EncampSession.RecoveryPercent(angle), Is.EqualTo(percent));

        [TestCase(0, 0)]
        [TestCase(124999, 0)]
        [TestCase(125000, 1)]
        [TestCase(250000, 2)]
        [TestCase(375000, 3)]
        [TestCase(500000, 4)]
        public void PawnshopInvestmentUsesNativeLevelBoundaries(int investment, int level)
        {
            var state = new PawnshopState { Investment = investment };
            Assert.That(state.Level, Is.EqualTo(level));
            Assert.That(state.IsValid(), Is.True);
        }

        [Test, Category("LocalGameData")]
        public void RealPawnshopRulesUseTheAuthoredManagementWeights()
        {
            CpkFileSystem files = OpenData();
            var rules = new PawnshopRules(System.Text.Encoding.GetEncoding(936).GetString(
                files.ReadAllBytes(@"basedata.cpk\SubGame\HockShop\Data\HockShopLevel.hsl")));
            var state = new PawnshopState { Investment = 125000 };
            Assert.That(rules.Get(1, "BaseDividend"), Is.EqualTo(0.2));
            Assert.That(rules.Dividend(state), Is.EqualTo(25000));
            state.Period = 0;
            Assert.That(rules.Dividend(state), Is.EqualTo(23750));
            state.Investment = 125003;
            state.Period = 1;
            Assert.That(rules.Dividend(state), Is.EqualTo(25001), "Native ftoi rounds the base dividend before applying management weights.");
        }

        [Test, Category("LocalGameData")]
        public void OriginalInvestmentScriptUsesCompactIndexesAndKeepsBothBlocks()
        {
            CpkFileSystem files = OpenData();
            using var input = new SafeBinaryReader(files.ReadAllBytes(@"basedata.cpk\SubGame\HockShop\Data\InvestHS.sce"));
            SceFile file = new SceFileReader().Read(input, 936);
            Assert.That(file.ScriptBlocks.Keys, Is.EquivalentTo(new uint[] { 0, 1001 }));
            Assert.That(file.ScriptBlocks[1001].ScriptData.Length, Is.Positive);
        }

        [TestCase(80, 0, 82)]
        [TestCase(65, 80, 82)]
        public void SwordPurificationRoundsArmorContributionAndFinalAttack(short attack, short defense, int expected)
        {
            var weapon = new GameItemInfo
            {
                Type = ItemType.Weapon,
                AttributeImpacts = new Dictionary<ActorAttributeType, AttributeImpact>
                {
                    [ActorAttributeType.Attack] = new AttributeImpact { Value = attack },
                },
            };
            var offerings = new List<(GameItemInfo, int)> { (weapon, 1) };
            if (defense > 0)
            {
                offerings.Add((new GameItemInfo
                {
                    Type = ItemType.Hat,
                    AttributeImpacts = new Dictionary<ActorAttributeType, AttributeImpact>
                    {
                        [ActorAttributeType.Defense] = new AttributeImpact { Value = defense },
                    },
                }, 1));
            }
            var result = CraftingManager.CalculateSword(new global::Pal3.Battle.BattleMagicSword(),
                global::Pal3.Battle.BattleSwordPurificationElement.Water, 0, offerings);
            Assert.That(result.AttackBonus, Is.EqualTo(expected));
        }

        [Test]
        public void SwordOfferingRulesExcludeTheSwordAndZeroValueEquipment()
        {
            Assert.That(CraftingManager.IsSwordOffering(new GameItemInfo { Id = 6603, Type = ItemType.Weapon, AncientValue = 1 }), Is.False);
            Assert.That(CraftingManager.IsSwordOffering(new GameItemInfo { Id = 1, Type = ItemType.Weapon }), Is.False);
            Assert.That(CraftingManager.IsSwordOffering(new GameItemInfo { Id = 1, Type = ItemType.Weapon, AncientValue = 1 }), Is.True);
        }
#endif

#if PAL3A
        [Test]
        public void GhostComboTruncatesTheRemainingHealthLikeTheNativeX87Sequence()
        {
            Assert.That(global::Pal3.Game.MiniGames.GhostHuntRound.BossHealthAfterHit(360, 15, 1, false), Is.EqualTo(345));
            Assert.That(global::Pal3.Game.MiniGames.GhostHuntRound.BossHealthAfterHit(345, 15, 2, true), Is.EqualTo(326));
            Assert.That(global::Pal3.Game.MiniGames.GhostHuntRound.BossHealthAfterHit(326, 15, 3, true), Is.EqualTo(306));
            Assert.That(global::Pal3.Game.MiniGames.GhostHuntRound.BossHealthAfterHit(9, 50, 8, true), Is.Zero);
        }

        [Test]
        public void CompletedGhostTaskOnlyInfersTheReplayLevelForLegacySaves()
        {
            using var game = new GameSystems.MiniGames.GhostHuntingMiniGame(null);
            game.Restore(new GameSystems.MiniGames.GhostHuntProgress { LastWonLevel = 1 }, taskCompleted: true);
            Assert.That(game.Capture().LastWonLevel, Is.EqualTo(1));
            Assert.That(game.Capture().PrizeClaimed, Is.True);
            game.Restore(null, taskCompleted: true);
            Assert.That(game.Capture().LastWonLevel, Is.EqualTo(4));
            Assert.That(game.Capture().PrizeClaimed, Is.True);
        }

        [Test]
        public void AClaimedGhostPrizeDoesNotPreventSavingAReplayedLowerLevel()
        {
            var state = new GameSystems.MiniGames.GhostHuntProgress { LastWonLevel = 1, PrizeClaimed = true };
            Assert.That(state.IsValid(), Is.True);
            var copy = state.Copy();
            Assert.That(copy.LastWonLevel, Is.EqualTo(1));
            Assert.That(copy.PrizeClaimed, Is.True);
            state.LastWonLevel = 5;
            Assert.That(state.IsValid(), Is.False);
        }
#endif

        private static CpkFileSystem OpenData()
        {
            string root = Environment.GetEnvironmentVariable(GameConstants.AppName + "_TEST_DATA_ROOT");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                Assert.Ignore("Set the variant test data root to validate authored recipes.");
            var crc = new Crc32Hash();
            crc.Init();
            var files = new CpkFileSystem(root, crc, 936);
            files.Mount(FileConstants.BaseDataCpkFileRelativePath, 936);
            return files;
        }
    }
}
