// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using System.IO;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Gdb;
    using Engine.Services;
    using GameSystems.Favor;
    using GameSystems.Inventory;
    using GameSystems.Presentation;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Script;
#if PAL3A
    using Scene.SceneObjects.Common;
#endif
    using UI;
    using UnityEngine;

    public sealed class NativeCommandCompletionTests
    {
        [Test]
        public void WorldClockStopsImmediatelyOnPauseAndResumesWithoutCatchingUp()
        {
            var clock = (GameTimeProvider)Activator.CreateInstance(typeof(GameTimeProvider), nonPublic: true);
            bool paused = false;
            clock.PauseRequested = () => paused;
            clock.Tick(.25f);
            Assert.That(clock.DeltaTime, Is.EqualTo(.25f));
            paused = true;
            Assert.That(clock.DeltaTime, Is.Zero, "A menu may open after this frame's tick");
            clock.Tick(10);
            Assert.That(clock.TimeSinceStartup, Is.EqualTo(.25));
            paused = false;
            clock.Tick(.125f);
            Assert.That(clock.TimeSinceStartup, Is.EqualTo(.375));
            Assert.That(clock.DeltaTime, Is.EqualTo(.125f));
        }

        [Test]
        public void SceneDelayPausesAndCanBeReusedByRepeatingSceneAnimations()
        {
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            bool paused = false;
            clock.PauseRequested = () => paused;
            try
            {
                var delay = (CustomYieldInstruction)Engine.Coroutine.CoroutineYieldInstruction.WaitForGameSeconds(1);
                Assert.That(delay.keepWaiting, Is.True);
                clock.Tick(.5f);
                Assert.That(delay.keepWaiting, Is.True);
                paused = true;
                clock.Tick(20);
                Assert.That(delay.keepWaiting, Is.True);
                paused = false;
                clock.Tick(.5f);
                Assert.That(delay.keepWaiting, Is.False);
                Assert.That(delay.keepWaiting, Is.True, "Reusing the delay starts a fresh wait");
                clock.Tick(1);
                Assert.That(delay.keepWaiting, Is.False);
            }
            finally { clock.PauseRequested = previousPause; }
        }

        [TestCase(1)]
        [TestCase(8)]
        public void FieldEffectKeepsItsIdentityUntilItsTimerActuallyExpires(int flags)
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo>());
            using var actors = Actors(new Dictionary<int, GameItemInfo>(), inventory);
            actors.GetLevel(0);
            var saved = actors.CaptureProgress();
            var effect = (PlayerProgressManager.FieldEffects)flags;
            saved[0].ActiveFieldEffects = effect;
            saved[0].FieldExperienceBoostRemaining = PlayerProgressManager.FieldEffectsDuration;
            actors.RestoreProgress(saved);
            actors.UpdateFieldExperienceBoost(1);
            Assert.That(actors.HasFieldEffect(effect), Is.True);
            Assert.That(actors.HasFieldExperienceBoost, Is.False);
            actors.UpdateFieldExperienceBoost(PlayerProgressManager.FieldEffectsDuration - 1);
            Assert.That(actors.HasFieldEffect(effect), Is.False);
        }

        [Test]
        public void FieldEffectsQueryTracksActivationSharedTimerRefreshLegacySaveAndReset()
        {
            static GameItemInfo FieldTreasure(int id) => new()
            {
                Id = (uint)id,
                Type = ItemType.Treasure,
                PlaceOfUseType = PlaceOfUseType.OutOfCombat,
                TargetRangeType = TargetRangeType.FirstPartyAll,
            };

            var items = new Dictionary<int, GameItemInfo>
            {
                [6402] = FieldTreasure(6402),
#if PAL3
                [6403] = FieldTreasure(6403),
#endif
                [6404] = FieldTreasure(6404),
                [PlayerProgressManager.LuringPowderItemId] = FieldTreasure(PlayerProgressManager.LuringPowderItemId),
                [6406] = FieldTreasure(6406),
            };
            using var inventory = new InventoryManager(items);
            using var actors = Actors(items, inventory);

            Assert.That(actors.TryGetActiveFieldEffects(out var initialEffects, out float initialRemaining), Is.False);
            Assert.That(initialEffects, Is.EqualTo(PlayerProgressManager.FieldEffects.None));
            Assert.That(initialRemaining, Is.Zero);
            Assert.That(actors.CaptureProgress(), Is.Empty, "Read-only HUD query must not allocate actor progress.");

            Assert.That(inventory.TryAdd(6406, 1), Is.True);
            Assert.That(inventory.TryAdd(PlayerProgressManager.LuringPowderItemId, 1), Is.True);
#if PAL3
            Assert.That(inventory.TryAdd(6403, 1), Is.True);
#endif
            Assert.That(actors.TryUseFieldItem(6406, null), Is.True);
            Assert.That(actors.TryGetActiveFieldEffects(out var effects, out float remaining), Is.True);
            Assert.That(effects, Is.EqualTo(PlayerProgressManager.FieldEffects.ExperienceBoost));
            Assert.That(remaining, Is.EqualTo(PlayerProgressManager.FieldEffectsDuration));

            actors.UpdateFieldExperienceBoost(25f);
            Assert.That(actors.TryGetActiveFieldEffects(out effects, out remaining), Is.True);
            Assert.That(effects, Is.EqualTo(PlayerProgressManager.FieldEffects.ExperienceBoost));
            Assert.That(remaining, Is.EqualTo(35f).Within(0.001f));

            Assert.That(actors.GetContactEncounterCount(2), Is.EqualTo(2u));
            Assert.That(actors.GetContactEncounterCount(0), Is.EqualTo(1u));
            Assert.That(actors.GetContactEncounterCount(9), Is.EqualTo(6u));

            // Activating another field item ORs its flag and refreshes the single shared 60s timer.
            Assert.That(actors.TryUseFieldItem(PlayerProgressManager.LuringPowderItemId, null), Is.True);
#if PAL3
            Assert.That(actors.TryUseFieldItem(6403, null), Is.True);
            PlayerProgressManager.FieldEffects expectedCombined = PlayerProgressManager.FieldEffects.ExperienceBoost |
                PlayerProgressManager.FieldEffects.LureMoreMonsters |
                PlayerProgressManager.FieldEffects.RevealEnemyCount;
#elif PAL3A
            PlayerProgressManager.FieldEffects expectedCombined = PlayerProgressManager.FieldEffects.ExperienceBoost |
                PlayerProgressManager.FieldEffects.LureMoreMonsters;
#endif
            Assert.That(actors.TryGetActiveFieldEffects(out effects, out remaining), Is.True);
            Assert.That(effects, Is.EqualTo(expectedCombined));
            Assert.That(remaining, Is.EqualTo(PlayerProgressManager.FieldEffectsDuration));

            Assert.That(actors.GetContactEncounterCount(2), Is.EqualTo(6u));

            actors.UpdateFieldExperienceBoost(18f);
            var captured = actors.CaptureProgress();
            JObject savedJson = JObject.Parse(JsonConvert.SerializeObject(captured[0]));
            Assert.That((float)savedJson["FieldExperienceBoostRemaining"], Is.EqualTo(42f).Within(0.001f));
            Assert.That((int)savedJson["ActiveFieldEffects"], Is.EqualTo((int)expectedCombined));

            // Expire completely, then verify RestoreProgress brings back both flags and remaining seconds.
            actors.UpdateFieldExperienceBoost(42f);
            Assert.That(actors.GetContactEncounterCount(2), Is.EqualTo(2u));
            Assert.That(actors.TryGetActiveFieldEffects(out effects, out remaining), Is.False);
            Assert.That(effects, Is.EqualTo(PlayerProgressManager.FieldEffects.None));
            Assert.That(remaining, Is.Zero);

            actors.RestoreProgress(captured);
            Assert.That(actors.TryGetActiveFieldEffects(out effects, out remaining), Is.True);
            Assert.That(effects, Is.EqualTo(expectedCombined));
            Assert.That(remaining, Is.EqualTo(42f).Within(0.001f));

            // Legacy saves with only FieldExperienceBoostRemaining > 0 still report ExperienceBoost.
            var legacy = actors.CaptureProgress();
            legacy[0].ActiveFieldEffects = PlayerProgressManager.FieldEffects.None;
            legacy[0].FieldExperienceBoostRemaining = 19.5f;
            actors.RestoreProgress(legacy);
            Assert.That(actors.TryGetActiveFieldEffects(out effects, out remaining), Is.True);
            Assert.That(effects, Is.EqualTo(PlayerProgressManager.FieldEffects.ExperienceBoost));
            Assert.That(remaining, Is.EqualTo(19.5f).Within(0.001f));

            // Reset clears active field effects cleanly.
            actors.Execute(new ResetGameStateCommand());
            Assert.That(actors.TryGetActiveFieldEffects(out effects, out remaining), Is.False);
            Assert.That(effects, Is.EqualTo(PlayerProgressManager.FieldEffects.None));
            Assert.That(remaining, Is.Zero);
        }

        [Test]
        public void FieldEffectHudAlphaFadesMonotonicallyAndClearsAtExpiry()
        {
            const float duration = PlayerProgressManager.FieldEffectsDuration;
            float[] samples = { 60f, 45f, 30f, 15f, 5f, 1f, 0.05f, 0f };
            float previous = float.PositiveInfinity;
            foreach (float remaining in samples)
            {
                float alpha = FieldControlView.ComputeFieldEffectAlpha(remaining, duration);
                Assert.That(alpha, Is.LessThan(previous),
                    $"Alpha must strictly decrease as remaining time drops (remaining={remaining}).");
                previous = alpha;
            }

            Assert.That(FieldControlView.ComputeFieldEffectAlpha(duration, duration), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(FieldControlView.ComputeFieldEffectAlpha(duration * 0.5f, duration), Is.InRange(0.2f, 0.9f));
            Assert.That(FieldControlView.ComputeFieldEffectAlpha(0f, duration), Is.Zero);
            Assert.That(FieldControlView.ComputeFieldEffectAlpha(-1f, duration), Is.Zero);
            Assert.That(FieldControlView.ComputeFieldEffectAlpha(float.NaN, duration), Is.Zero);
            Assert.That(FieldControlView.ComputeFieldEffectAlpha(10f, 0f), Is.Zero);
        }

#if PAL3
        [TestCase(1)]
        [TestCase(-1)]
        public void ACompletedAppraisalFromAnOlderSaveCannotStartAgain(int result)
        {
            using var variables = new UserVariableManager();
            using var game = new GameSystems.MiniGames.AppraisalsMiniGame(null, variables);
            variables.Set(0xFFFD, result);
            Assert.DoesNotThrow(() => game.Execute(new MiniGameStartAppraisalsCommand()));
            Assert.That(variables.Get(0xFFFD), Is.EqualTo(result));
        }
#endif

        [Test]
        public void PetRegistersAndUnregistersBothInheritedFlightAndOwnModeCommands()
        {
            var entity = new GameObject("Pet command lifecycle");
            var controller = entity.AddComponent<Actor.Controllers.HuaYingController>();
            var registry = Command.CommandExecutorRegistry<ICommand>.Instance;
            void Lifecycle(string name) => typeof(Actor.Controllers.FlyingActorController)
                .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null);
            try
            {
                Lifecycle("OnEnableGameEntity");
                Assert.That(registry.GetRegisteredExecutors<FlyingActorFlyToCommand>(), Has.Member(controller));
                Assert.That(registry.GetRegisteredExecutors<HuaYingSwitchBehaviourModeCommand>(), Has.Member(controller));
            }
            finally
            {
                Lifecycle("OnDisableGameEntity");
                UnityEngine.Object.DestroyImmediate(entity);
            }
            Assert.That(registry.GetRegisteredExecutors<FlyingActorFlyToCommand>(), Has.No.Member(controller));
            Assert.That(registry.GetRegisteredExecutors<HuaYingSwitchBehaviourModeCommand>(), Has.No.Member(controller));
        }

        [Test]
        public void ProtagonistFavorSurvivesBattleChangesButDoesNotEnterStoryExtrema()
        {
            using var favor = new FavorManager();
#if PAL3
            const int initial = 20;
#elif PAL3A
            const int initial = 0;
#endif
            Assert.That(favor.GetFavorByActor(0), Is.EqualTo(initial));
            favor.RestoreFavor(new Dictionary<int, int> { [0] = -4 });
            Assert.That(favor.GetFavorByActor(0), Is.EqualTo(16));
            favor.ApplyBattleFavor(0, 16, 500);
            Assert.That(favor.GetFavorByActor(0), Is.EqualTo(500));
            Assert.That(favor.GetMostFavorableActorId(), Is.EqualTo(1));
            favor.RestoreFavor(new Dictionary<int, int>());
            Assert.That(favor.GetFavorByActor(0), Is.EqualTo(initial));
        }

        [TestCase(int.MinValue, 0, 25, int.MinValue + 25)]
        [TestCase(int.MinValue + 19, 0, 1, int.MinValue + 20)]
        [TestCase(int.MaxValue, 999, 998, int.MaxValue - 1)]
        [TestCase(int.MaxValue, 999, 1000, int.MaxValue)]
        [TestCase(int.MinValue, 0, -1, int.MinValue)]
        public void BattleFavorAppliesDeltaBeforeConvertingToStoredOffset(int raw, int start, int finish, int expected)
        {
            using var favor = new FavorManager();
            favor.RestoreFavor(new Dictionary<int, int> { [0] = unchecked(raw - 20) });
            Assert.That(favor.GetFavorByActor(0), Is.EqualTo(raw));
            favor.ApplyBattleFavor(0, start, finish);
            Assert.That(favor.GetFavorByActor(0), Is.EqualTo(expected));
        }

        [Test]
        public void FavorQueriesUseNativeCandidatesThresholdsAndFirstTie()
        {
            using var favor = new FavorManager();
            Assert.That(favor.GetMostFavorableActorId(), Is.EqualTo(1));
#if PAL3
            Assert.That(favor.GetLeastFavorableActorId(), Is.EqualTo(1));
            int[] candidates = { 1, 2, 3, 5 };
#elif PAL3A
            Assert.That(favor.GetLeastFavorableActorId(), Is.EqualTo(3));
            favor.Execute(new FavorAddCommand(2, 50000));
            Assert.That(favor.GetMostFavorableActorId(), Is.EqualTo(1), "Native PAL3A skips slot 2");
            int[] candidates = { 1, 3, 4, 5 };
#endif
            var values = new Dictionary<int, int>();
            foreach (int actor in candidates)
                values[actor] = 10000 - 20;
            favor.RestoreFavor(values);
            Assert.That(favor.GetLeastFavorableActorId(), Is.Zero, "The native strict threshold retains the default");
            foreach (int actor in candidates)
                values[actor] = -10000 - 20;
            favor.RestoreFavor(values);
            Assert.That(favor.GetMostFavorableActorId(), Is.EqualTo(1));
            values[candidates[1]] = -9999 - 20;
            favor.RestoreFavor(values);
            Assert.That(favor.GetMostFavorableActorId(), Is.EqualTo(candidates[1]));
        }

        [Test]
        public void StorySwordReturnsOldWeaponWithoutConsumingTargetAndHandlesFullInventory()
        {
            var items = new Dictionary<int, GameItemInfo>();
            foreach (int id in new[] { 101, 6602, 6603 })
                items[id] = new GameItemInfo { Type = ItemType.Weapon, ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 } };
            using var inventory = new InventoryManager(items);
            using var actors = Actors(items, inventory);
            actors.Execute(new Command.Extensions.PlayerSetProgressCommand(0, 1, 101));
#if PAL3A
            items.Remove(6603);
            actors.Execute(new ActorEquipStorySwordCommand(0));
            Assert.That(actors.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(101));
            actors.Execute(new ActorEquipStorySwordCommand(1));
            Assert.That(actors.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(6602));
            Assert.That(inventory.GetQuantity(101), Is.EqualTo(1));
#elif PAL3
            actors.Execute(new ActorSetAttributeValueCommand(0, 0, 7));
            inventory.TryAdd(6603, 2);
            actors.Execute(new ActorEquipStorySwordCommand(0));
            Assert.That(actors.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(6603));
            Assert.That(inventory.GetQuantity(101), Is.EqualTo(1));
            Assert.That(actors.GetCurrentAttributes(0)[0], Is.EqualTo(7));
            Assert.That(inventory.GetQuantity(6603), Is.EqualTo(2));
            actors.Execute(new ActorEquipStorySwordCommand(0));
            Assert.That(inventory.GetQuantity(6603), Is.EqualTo(3), "Even the currently equipped target is returned by native 84");
            actors.Execute(new ActorEquipStorySwordCommand(1));
            Assert.That(actors.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(6602));
            Assert.That(inventory.GetQuantity(6603), Is.EqualTo(4));
            inventory.TryAdd(6602, int.MaxValue);
            actors.Execute(new ActorEquipStorySwordCommand(0));
            Assert.That(actors.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(6602));
            Assert.That(inventory.GetQuantity(6603), Is.EqualTo(4));
#endif
        }

        [Test]
        public void StorySwordPreservesEveryCurrentAttributeEvenWithoutAnExplicitOverride()
        {
            var items = new Dictionary<int, GameItemInfo>
            {
                [6602] = new()
                {
                    Type = ItemType.Weapon,
                    ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 },
                    AttributeImpacts = new Dictionary<ActorAttributeType, AttributeImpact>
                    {
                        [ActorAttributeType.Hp] = new() { Type = AttributeImpactType.Absolute, Value = 10 },
                        [ActorAttributeType.Attack] = new() { Type = AttributeImpactType.Absolute, Value = 25 },
                    },
                },
            };
            using var inventory = new InventoryManager(items);
            using var actors = Actors(items, inventory);
            int[] current = actors.GetCurrentAttributes(0);
            actors.Execute(new ActorEquipStorySwordCommand(1));
            Assert.That(actors.GetMaximumAttributes(0)[0], Is.EqualTo(current[0]), "84 does not recalculate maxima");
            Assert.That(actors.GetCurrentAttributes(0), Is.EqualTo(current));
            actors.Execute(new ActorSetAttributeValueCommand(0, 3, 12345));
            var participant = new global::Pal3.Battle.BattleParticipant { Equipment = new[] { 6602, 0, 0, 0, 0, 0 } };
            Assert.That(actors.GetBattleAttributes(0, participant, null)[3], Is.EqualTo(current[3]), "Combat reads native maxima, not temporary current attack");
            var saved = actors.CaptureProgress();
            actors.RestoreProgress(saved);
            Assert.That(actors.GetMaximumAttributes(0)[0], Is.EqualTo(current[0]));
            Assert.That(actors.GetCurrentAttributes(0)[3], Is.EqualTo(12345));
            actors.RecalculateAttributes(0);
            Assert.That(actors.GetMaximumAttributes(0)[0], Is.EqualTo(current[0] + 10));
            Assert.That(actors.GetCurrentAttributes(0)[0], Is.EqualTo(current[0]), "Calc does not refill or clamp vitals");
            Assert.That(actors.GetCurrentAttributes(0)[3], Is.EqualTo(current[3] + 25));
        }

        [Test]
        public void AttributeAdditionAndQueryUseCurrentValuesAndNativeIntegerOverflow()
        {
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo>());
            using var actors = Actors(new Dictionary<int, GameItemInfo>(), inventory);
            using var variables = new UserVariableManager();
            ServiceLocator.Instance.Register(actors);
            try
            {
                actors.Execute(new ActorSetAttributeValueCommand(0, 11, int.MinValue));
                actors.Execute(new ActorAddAttributeValueCommand(0, 11, -1));
                variables.Execute(new ScriptVarSetActorAttributeCommand(0x8001, 0, 11));
                Assert.That(variables.Get(0x8001), Is.EqualTo(int.MaxValue));
                actors.Execute(new ActorSetAttributeValueCommand(0, 0, 7));
                actors.Execute(new ActorAddAttributeValueCommand(0, 0, -9));
                variables.Execute(new ScriptVarSetActorAttributeCommand(0x8001, 0, 0));
                Assert.That(variables.Get(0x8001), Is.EqualTo(-2), "Native current attributes are not clamped to their maxima");
            }
            finally { ServiceLocator.Instance.Unregister<PlayerProgressManager>(); }
        }

        [Test]
        public void QueryAndInterpolatedCameraPacketsPreserveVariableWidthAndFloatCoordinates()
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                writer.Write((ushort)40);
                writer.Write((ushort)1);
                writer.Write(11);
                writer.Write(2);
                writer.Write((ushort)0x8012);
                writer.Write((ushort)360);
                writer.Write((ushort)0);
                foreach (float value in new[] { .75f, 3.125f, -2.5f, 1.25f, 666.5f, -30.5f, 540.25f })
                    writer.Write(value);
            }
            var resolver = new SceCommandTypeResolver();
            resolver.Init();
            var parser = new SceCommandParser(resolver);
            using IBinaryReader reader = new SafeBinaryReader(stream.ToArray());
            var query = (ScriptVarSetActorAttributeCommand)parser.ParseNextCommand(reader, 936, out _);
            Assert.That(query.Variable, Is.EqualTo(0x8012));
            Assert.That(query.ActorId, Is.EqualTo(2));
            Assert.That(query.AttributeType, Is.EqualTo(11));
            var camera = (CameraInterpolateTransformCommand)parser.ParseNextCommand(reader, 936, out _);
            Assert.That(camera.Yaw, Is.EqualTo(540.25f));
            Assert.That(camera.Pitch, Is.EqualTo(-30.5f));
            Assert.That(camera.Distance, Is.EqualTo(666.5f));
            Assert.That(camera.GameBoxXPosition, Is.EqualTo(1.25f));
            Assert.That(camera.GameBoxYPosition, Is.EqualTo(-2.5f));
            Assert.That(camera.GameBoxZPosition, Is.EqualTo(3.125f));
            Assert.That(camera.Duration, Is.EqualTo(.75f));
            Assert.That(reader.Position, Is.EqualTo(stream.Length));
        }

        [Test]
        public void SceneTransitionUsesVariantLocalOffsetsWithoutReflectingLocalX()
        {
#if PAL3
            Vector3 expected = new(-3.2385f, 0, 5.5965f);
#elif PAL3A
            Vector3 expected = new(-6.8385f, 0, 10.0965f);
#endif
            Assert.That(Vector3.Distance(TeamManager.SceneTransitionOffset(Quaternion.identity, 0, -3), expected), Is.LessThan(.00001f));
            Quaternion rotation = Quaternion.Euler(0, 90, 0);
            Assert.That(Vector3.Distance(TeamManager.SceneTransitionOffset(rotation, 0, -3), rotation * expected), Is.LessThan(.00001f));
        }

        [Test]
        public void NativeFrameNumbersAreResolvedForTheCurrentVariant()
        {
            Assert.That(ScriptViewManager.ViewForFrame(0).ToString(), Is.EqualTo("Scene"));
            Assert.That(ScriptViewManager.ViewForFrame(1).ToString(), Is.EqualTo("Invalid"));
            Assert.That(ScriptViewManager.ViewForFrame(15).ToString(), Is.EqualTo("GameOver"));
            Assert.That(ScriptViewManager.ViewForFrame(16).ToString(), Is.EqualTo("Invalid"));
#if PAL3
            Assert.That(ScriptViewManager.ViewForFrame(3).ToString(), Is.EqualTo("Smelting"));
            Assert.That(ScriptViewManager.ViewForFrame(4).ToString(), Is.EqualTo("Title"));
            Assert.That(ScriptViewManager.ViewForFrame(6).ToString(), Is.EqualTo("Battle"));
            Assert.That(ScriptViewManager.ViewForFrame(12).ToString(), Is.EqualTo("Sailing"));
#elif PAL3A
            Assert.That(ScriptViewManager.ViewForFrame(3).ToString(), Is.EqualTo("Title"));
            Assert.That(ScriptViewManager.ViewForFrame(4).ToString(), Is.EqualTo("Party"));
            Assert.That(ScriptViewManager.ViewForFrame(6).ToString(), Is.EqualTo("Ghost"));
            Assert.That(ScriptViewManager.ViewForFrame(12).ToString(), Is.EqualTo("Invalid"));
            Assert.That(ScriptViewManager.ViewForFrame(17).ToString(), Is.EqualTo("Catalogue"));
#endif
        }

#if PAL3A
        [TestCase(1, ObjectElementType.Water, 100, 10, 2)]
        [TestCase(1, ObjectElementType.Fire, 70, 5, 5)]
        [TestCase(1, ObjectElementType.Earth, 40, 3, 10)]
        [TestCase(0, ObjectElementType.Fire, 80, 10, 5)]
        [TestCase(0, ObjectElementType.Wind, 50, 5, 10)]
        [TestCase(0, ObjectElementType.Water, 20, 0, 20)]
        public void ElementMechanismUsesOriginalActorRates(int actor, ObjectElementType element, int success, int experience, int failure)
        {
            Assert.That(ElementMechanismRules.Rates(actor, element), Is.EqualTo((success, experience, failure)));
        }

        [TestCase(80, 818, true)]
        [TestCase(80, 819, false)]
        [TestCase(50, 511, true)]
        [TestCase(50, 512, false)]
        [TestCase(20, 204, true)]
        [TestCase(20, 205, false)]
        [TestCase(70, 716, true)]
        [TestCase(70, 717, false)]
        [TestCase(40, 409, true)]
        [TestCase(40, 410, false)]
        [TestCase(100, 1023, true)]
        [TestCase(0, 0, false)]
        public void ElementMechanismUsesNative1024RollThreshold(int percent, int roll, bool success) =>
            Assert.That(ElementMechanismRules.Passes(percent, roll), Is.EqualTo(success));

        [Test]
        public void ElementMechanismUsesNativeRoundingAndNeverKillsTheLeader()
        {
            Assert.That(ElementMechanismRules.ExperienceGain(50, 5), Is.EqualTo(2));
            Assert.That(ElementMechanismRules.ExperienceGain(30, 5), Is.EqualTo(2));
            Assert.That(ElementMechanismRules.ExperienceGain(int.MaxValue, 100), Is.EqualTo(-1));
            Assert.That(ElementMechanismRules.RemainingHp(23, 31, 5), Is.EqualTo(21));
            Assert.That(ElementMechanismRules.RemainingHp(1, 100, 20), Is.EqualTo(1));
        }

        [Test]
        public void MechanismExperiencePreservesActualExperienceLearnsSkillsAndRestoresAllAttributes()
        {
            int[] thresholds = Enumerable.Range(0, 100).Select(level => level < 2 ? 0 : (level - 2) * 1000 + 100).ToArray();
            var skill = new SkillInfo
            {
                Type = SkillType.Technique,
                LearningActorLevel = 2,
                ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 }
            };
            using var inventory = new InventoryManager(new Dictionary<int, GameItemInfo>());
            using var actors = Actors(new Dictionary<int, GameItemInfo>(), inventory, thresholds,
                new Dictionary<int, SkillInfo> { [4999] = skill });
            var state = actors.CreateInitialProgress(0);
            state.Level = 1;
            state.Experience = 95;
            Array.Fill(state.AttributeOverrides, (int?)1);
            actors.RestoreProgress(new Dictionary<int, PlayerProgressManager.ActorProgress> { [0] = state });
            Assert.That(actors.AwardMechanismExperience(0, 10), Is.EqualTo(10));
            Assert.That(actors.GetLevel(0), Is.EqualTo(2));
            Assert.That(actors.GetExperience(0), Is.EqualTo(105));
            var saved = actors.CaptureProgress()[0];
            Assert.That(saved.AttributeOverrides.All(value => value == null), Is.True);
            Assert.That(saved.SkillUses.ContainsKey(4999), Is.True);

            saved.Level = 99;
            saved.Experience = thresholds[99];
            actors.RestoreProgress(new Dictionary<int, PlayerProgressManager.ActorProgress> { [0] = saved });
            Assert.That(actors.AwardMechanismExperience(0, 5), Is.Zero);
            Assert.That(actors.GetExperience(0), Is.EqualTo(thresholds[99]));
        }
#endif

        private static PlayerProgressManager Actors(IDictionary<int, GameItemInfo> items, InventoryManager inventory,
            int[] experienceThresholds = null, IDictionary<int, SkillInfo> skills = null) => new(
            new Dictionary<int, CombatActorInfo> { [ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)0]] = new() { Level = 1 } },
            items, null, inventory, skills, experienceThresholds);
    }
}
