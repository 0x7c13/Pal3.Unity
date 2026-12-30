// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.Special;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;
    using Script;
    using UnityEngine.TestTools;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleFieldTradeCountsOnlyCommittedShopTransactionsBelowFifty()
        {
            yield return BootAndEnter();
            var titles = Get<TitleAchievementManager>();
            var inventory = Get<InventoryManager>();
            var state = new TitleAchievementProgress();
            state.Counters[1] = 97;
            titles.Restore(state);
            inventory.RestoreInventory(0, new Dictionary<int, int> { [6201] = 1, [6205] = 1 });
            var sale = new Dictionary<int, int> { [6201] = 1, [6205] = 2 };
            Assert.That(inventory.TrySellOrder(sale, 20), Is.False);
            Assert.That(titles.Capture().Counters[1], Is.EqualTo(97));
            sale[6205] = 1;
            Assert.That(inventory.TrySellOrder(sale, 15), Is.True);
            Assert.That(titles.Capture().Counters[1], Is.EqualTo(98), "A sale counts once, regardless of the number of lines.");
            inventory.RestoreInventory(100, new Dictionary<int, int> { [6201] = 5 });
            Assert.That(inventory.TryTrade(6201, 1, 50, purchase: true), Is.True);
            Assert.That(titles.Capture().Counters[1], Is.EqualTo(98), "Exactly fifty is outside the native condition.");
            Assert.That(inventory.TryTrade(6201, 1, 1, purchase: true), Is.True);
            Assert.That(titles.Capture().Counters[1], Is.EqualTo(99));
            Assert.That(inventory.TryTrade(6201, 1, 100, purchase: true), Is.False);
            Assert.That(inventory.TrySpendMoney(1), Is.True);
            Assert.That(titles.Capture().Counters[1], Is.EqualTo(99), "Crafting and unrelated spending must not masquerade as a shop trade.");
            Assert.That(inventory.TryTrade(6201, 1, 1, purchase: false), Is.True);
            Assert.That(titles.Capture().Counters[1], Is.EqualTo(100));
            Assert.That(inventory.GetQuantity(6601), Is.EqualTo(1));
            Assert.That(inventory.TryTrade(6201, 1, 0, purchase: false), Is.True);
            Assert.That(titles.Capture().Counters[1], Is.EqualTo(100));
            Assert.That(inventory.GetQuantity(6601), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleFieldActualMedicineConsumptionAwardsAndFailedUseDoesNotCount()
        {
            yield return BootAndEnter();
            var titles = Get<TitleAchievementManager>();
            var inventory = Get<InventoryManager>();
            var actors = Get<PlayerProgressManager>();
            var state = new TitleAchievementProgress();
            state.Counters[2] = 299;
            state.Counters[3] = 299;
            titles.Restore(state);
            inventory.RestoreInventory(100, new Dictionary<int, int>());
            Pal3.Instance.Execute(new ActorSetAttributeValueCommand(0, 0, 1));
            Pal3.Instance.Execute(new ActorSetAttributeValueCommand(0, 2, 0));
            Assert.That(actors.TryUseFieldItem(6201, (PlayerActorId)0), Is.False);
            Assert.That(titles.Capture().Counters[2], Is.EqualTo(299));
            Assert.That(inventory.TryAdd(6201, 2), Is.True);
            Assert.That(inventory.TryAdd(6206, 1), Is.True);
            Assert.That(actors.TryUseFieldItem(6201, (PlayerActorId)0), Is.True);
            Assert.That(actors.TryUseFieldItem(6206, (PlayerActorId)0), Is.True);
            Assert.That(inventory.GetQuantity(6201), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(6206), Is.Zero);
            Assert.That(inventory.GetQuantity(6604), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(6605), Is.EqualTo(1));
            Assert.That(titles.Capture().Counters[2], Is.EqualTo(300));
            Assert.That(titles.Capture().Counters[3], Is.EqualTo(300));
            Assert.That(actors.TryUseFieldItem(6201, (PlayerActorId)0), Is.False);
            Assert.That(inventory.GetQuantity(6604), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleFieldNpcEntryCountsBeforeScriptCompletionAndRepeatedNpcIsNotDeduplicated()
        {
            yield return BootAndEnter();
            var titles = Get<TitleAchievementManager>();
            var scripts = Get<ScriptManager>();
            var scene = Get<SceneManager>().LoadScene("q01", "q01");
            Call(scripts, "ClearScripts");
            var eligible = scene.GetAllActorGameEntities().Where(pair => pair.Key != 0 &&
                scene.GetActor(pair.Key).Info.Type is not (ActorType.CombatNpc or ActorType.MainActor) &&
                pair.Value.GetComponent<ActorController>().IsActive &&
                pair.Value.GetComponent<ActorController>().GetCurrentBehaviour() != ActorBehaviourType.Seek).ToArray();
            Assert.That(eligible, Is.Not.Empty, "Use an actual activated scene NPC and model.");
            var target = eligible.First();
            var controller = target.Value.GetComponent<ActorController>();
            var state = new TitleAchievementProgress();
            state.Counters[26] = 4998;
            titles.Restore(state);
            void EnterInteraction()
            {
                var routine = (IEnumerator)Call(Get<PlayerGamePlayManager>(), "InteractWithActorAsync", target.Key, target.Value);
                try
                {
                    routine.MoveNext();
                }
                finally
                {
                    (routine as IDisposable)?.Dispose();
                    Call(scripts, "ClearScripts");
                }
            }

            ActorBehaviourType previous = controller.GetCurrentBehaviour();
            try
            {
                controller.GetType().GetField("_currentBehaviour", Members).SetValue(controller, ActorBehaviourType.Seek);
                EnterInteraction();
                Assert.That(titles.Capture().Counters[26], Is.EqualTo(4998));
            }
            finally
            {
                controller.GetType().GetField("_currentBehaviour", Members).SetValue(controller, previous);
            }
            EnterInteraction();
            Assert.That(titles.Capture().Counters[26], Is.EqualTo(4999));
            EnterInteraction();
            Assert.That(titles.Capture().Counters[26], Is.EqualTo(5000));
            Assert.That(Get<InventoryManager>().GetQuantity(6627), Is.EqualTo(1));
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero, "No completed dialogue is required for this native event.");
            yield return null;
        }
    }
}
#endif
