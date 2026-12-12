// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Dev;
    using GameSystems.Special;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator WishPoolStoryGateUsesBinhuaQuestIndependentlyOfFlightAndKeepsPendingReward()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("q02", "n05");
            var pool = scene.GetAllSceneObjects().Values.OfType<WishPoolObject>().Single();
            var actor = scene.GetActorGameEntity(0);
            var crafting = Get<CraftingManager>();
            var variables = (UserVariableManager)Get<IUserVariableStore<ushort, int>>();
            var menu = Get<MainMenu>();
            var states = Get<GameStateManager>();
            var previousGlobals = variables.ToDictionary(pair => pair.Key, pair => pair.Value);
            SpecialGameplayState previous = crafting.Capture();
            var context = new InteractionContext
            {
                CurrentScene = scene,
                PlayerActorGameEntity = actor,
                InitObjectId = pool.ObjectInfo.Id,
                StartedByPlayer = true,
            };
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, pool.ObjectInfo.LayerIndex));
            actor.Transform.Position = pool.GetRendererBounds().center + Vector3.right * 3f;
            try
            {
                foreach (int quest in new[] { 0, 1 })
                {
                    foreach (bool flight in new[] { false, true })
                    {
                        variables.Set(0x8009, quest);
                        crafting.Restore(new SpecialGameplayState { SwordSkillEnabled = flight });
                        Assert.That(pool.IsDirectlyInteractable(0), Is.EqualTo(quest != 0),
                            $"Quest {quest}, flight {flight}");
                        states.TryGoToState(GameState.Cutscene);
                        yield return pool.InteractAsync(context);
                        Assert.That(menu.IsServiceMenuOpen, Is.EqualTo(quest != 0),
                            "Actual scene-object interaction must use the same quest gate.");
                        menu.HideMenu();
                        states.TryGoToState(GameState.Gameplay);
                    }
                }

                variables.Set(0x8009, 1);
                crafting.Restore(new SpecialGameplayState { WishPoolMoney = 5000 });
                Assert.That(pool.IsDirectlyInteractable(0), Is.True, "A pending reward must remain reachable without flight.");
                states.TryGoToState(GameState.Cutscene);
                yield return pool.InteractAsync(context);
                Assert.That(menu.IsServiceMenuOpen, Is.True);
                Assert.That(ButtonFor("速增加 2"), Is.Not.Null);
                menu.HideMenu();
                crafting.Restore(new SpecialGameplayState { WishPoolMoney = 5000, WishPoolRewardClaimed = true });
                Assert.That(pool.IsDirectlyInteractable(0), Is.False);
                yield return pool.InteractAsync(context);
                Assert.That(menu.IsServiceMenuOpen, Is.False, "Claimed rewards cannot reopen through the object path.");
            }
            finally
            {
                menu.HideMenu();
                variables.RestoreGlobals(previousGlobals);
                crafting.Restore(previous);
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WishPoolStoryGateSurvivesSnapshotSerializationAndMissingLegacyVariableStaysLocked()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("q02", "n05");
            var pool = scene.GetAllSceneObjects().Values.OfType<WishPoolObject>().Single();
            var variables = (UserVariableManager)Get<IUserVariableStore<ushort, int>>();
            var crafting = Get<CraftingManager>();
            var previousGlobals = variables.ToDictionary(pair => pair.Key, pair => pair.Value);
            SpecialGameplayState previous = crafting.Capture();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, pool.ObjectInfo.LayerIndex));
            try
            {
                variables.Set(0x8009, 1);
                crafting.Restore(new SpecialGameplayState { WishPoolMoney = 4999 });
                var snapshot = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
                var restored = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(snapshot));
                Assert.That(restored.Variables[0x8009], Is.EqualTo(1));
                Assert.That(restored.Special.SwordSkillEnabled, Is.False);
                variables.RestoreGlobals(new Dictionary<ushort, int>());
                crafting.Restore(new SpecialGameplayState { SwordSkillEnabled = true });
                Assert.That(pool.IsDirectlyInteractable(0), Is.False, "A missing old global must not be inferred from flight.");
                variables.RestoreGlobals(restored.Variables);
                crafting.Restore(restored.Special);
                Assert.That(pool.IsDirectlyInteractable(0), Is.True);
                Assert.That(crafting.Capture().WishPoolMoney, Is.EqualTo(4999));
            }
            finally
            {
                variables.RestoreGlobals(previousGlobals);
                crafting.Restore(previous);
            }
        }
    }
}
#endif
