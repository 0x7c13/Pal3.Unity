// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------
namespace Pal3.Game.Tests
{
    using System;
    using System.Buffers.Binary;
    using System.Collections;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Linq;
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.Contract.Constants;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using GameSystems.Team;
    using Data;
    using Dev;
    using GameSystems.Battle;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using NUnit.Framework;
    using Script;
    using Settings;
    using State;
    using UnityEngine.TestTools;
    using Model = global::Pal3.Battle;
    using Hud = global::Pal3.Battle.Presentation;

    public sealed partial class NativeMenuPlayTests
    {
        private static void WriteBattlePlayerMemoryEnvelope(string path, JObject payload)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(payload.ToString(Formatting.Indented));
            using var sha = SHA256.Create();
            string hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty);
            File.WriteAllText(path, "PAL3SAVE " + hash + "\n" + Encoding.UTF8.GetString(bytes), new UTF8Encoding(false));
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FullOriginalImportDoesNotReadLargeMinimapMasksAsShortPlayerMemory()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            string path = Path.GetFullPath(Path.Combine(resources.DataRoot, "..", "..", "PAL3 Installation", "save", "pal02.arc"));
            if (!File.Exists(path))
                Assert.Ignore("Requires original PAL3 pal02.arc as a structural fixture.");
            byte[] original = File.ReadAllBytes(path);
            int locale = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(0x98));
            string city = Encoding.ASCII.GetString(original, locale, 32).TrimEnd('\0');
            string room = Encoding.ASCII.GetString(original, locale + 32, 32).TrimEnd('\0');
            ScnFile scene = resources.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath(city, room));
            NavFile nav = resources.GetGameResourceFile<NavFile>(FileConstants.GetNavFileVirtualPath(scene.SceneInfo.CityName, scene.SceneInfo.Model));
            NavLayer[] before = (NavLayer[])nav.Layers.Clone();
            try
            {
                // Scoped in-memory NAV fixture: large legal masks exercise the full
                // importer boundary without writing original data or scene files.
                for (int layer = 0; layer < nav.Layers.Length; layer++)
                {
                    NavLayer expanded = before[layer];
                    expanded.Width = expanded.Height = 500;
                    expanded.Tiles = Enumerable.Repeat(new NavTile { DistanceToNearestObstacle = 7 }, 500 * 500).ToArray();
                    nav.Layers[layer] = expanded;
                }
                foreach (int fixedLength in new[] { 0x27978 + 5 * 0x34, 0x128 })
                {
                    byte[] fixture = BattleMemoryArchiveWithMasks(original, nav, fixedLength);
                    GameSaveSnapshot imported = OriginalSaveImporter.Read(fixture, resources, Get<PlayerProgressManager>());
                    Assert.That(imported.Battle.PlayerMemory, Is.Empty,
                        "An incomplete native m_Player block cannot be completed by following exploration-mask bytes.");
                    Assert.That(imported.Minimap.Layers.Count, Is.EqualTo(Math.Min(2, nav.Layers.Length)));
                    Assert.That(imported.Minimap.Layers.All(layer => layer.Width == 500 && layer.Height == 500), Is.True);
                }
            }
            finally
            {
                for (int layer = 0; layer < nav.Layers.Length; layer++)
                    nav.Layers[layer] = before[layer];
            }
            AssertQaAudioMuted();
        }

        private static byte[] BattleMemoryArchiveWithMasks(byte[] original, NavFile nav, int fixedLength)
        {
            int misc = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(0xAC));
            int oldNpcs = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(0xBC));
            int newNpcs = misc + fixedLength;
            for (int layer = 0; layer < Math.Min(2, nav.Layers.Length); layer++)
                newNpcs += 8 + nav.Layers[layer].Width * nav.Layers[layer].Height;
            var bytes = new byte[newNpcs + original.Length - oldNpcs];
            Array.Copy(original, bytes, misc + fixedLength);
            int cursor = misc + fixedLength;
            for (int layer = 0; layer < 2; layer++)
            {
                int offset = layer < nav.Layers.Length ? cursor : 0;
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0xB0 + layer * 4), offset);
                if (offset == 0)
                    continue;
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(cursor), nav.Layers[layer].Width);
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(cursor + 4), nav.Layers[layer].Height);
                cursor += 8 + nav.Layers[layer].Width * nav.Layers[layer].Height;
            }
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0xBC), newNpcs);
            Array.Copy(original, oldNpcs, bytes, newNpcs, original.Length - oldNpcs);
            return bytes;
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RealSaveLoadRestoresRepeatAndSpellMemoryWhileAnOlderSlotClearsThem()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            bool Validate(GameSaveSnapshot snapshot) => (bool)Call(saves, "ValidateSnapshot", snapshot);
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            settings.IsTurnBasedCombatEnabled = true;
            settings.IsAutomaticCombatEnabled = false;
            try
            {
                uint enemy = PrepareRuntimeBattleField(states);
#if PAL3
                const PlayerActorId primary = PlayerActorId.JingTian;
#elif PAL3A
                const PlayerActorId primary = PlayerActorId.NanGongHuang;
#endif
                var spell = Get<GameResourceProvider>().GetSkillInfos().Values
                    .Where(s => s.Type == SkillType.DamageMagic && s.ElementAttributes.Count == 1 &&
                        s.ApplicableActors.Contains(primary) && s.TargetRangeType == TargetRangeType.EnemyPartySingle &&
                        s.SpecialSkillId == 0 && s.SpecialConsumeType < 0 && s.SpConsumeValue == 0)
                    .OrderBy(s => s.MpConsumeValue).ThenBy(s => s.Id).First();
                Pal3.Instance.Execute(new ActorAddSkillCommand((int)primary, (int)spell.Id));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand((int)primary, (int)ActorAttributeType.Mp));
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                WaitForPrimaryRepeatController(manager.Session);
                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var hud = (BattleHudView)Field(overlay, "_hud");
                hud.Presenter.Synchronize(manager.Session);
                int category = Hud.BattleHudPresenter.MagicCategory(manager.Session.Definitions.Skills[(int)spell.Id].ElementMask);
                hud.Presenter.Open(Hud.BattleHudPage.Magic);
                hud.Presenter.SetCategory(category);
                Assert.That(hud.Presenter.Handle(new Hud.BattleHudIntent(Hud.BattleHudIntentKind.Confirm, "ability:" + spell.Id)), Is.True);
                Assert.That(hud.Presenter.Page, Is.EqualTo(Hud.BattleHudPage.Targets));
                Assert.That(hud.Presenter.Handle(new Hud.BattleHudIntent(Hud.BattleHudIntentKind.Confirm, "target:enemy:0")), Is.True);
                var key = new Hud.BattleHudAbilityMemoryKey("party:0", Hud.BattleHudPage.Magic, category);
                Call(coordinator, "CancelActiveBattle", true, false);
                states.TryGoToState(GameState.Gameplay);
                Assert.That(manager.MenuMemory.MagicCategories["party:0"], Is.EqualTo(category));
                Assert.That(manager.MenuMemory.AbilityRows[key], Is.EqualTo((int)spell.Id));

                // Write and restore a validated v2 checkpoint through the real slot store.
                // This does not claim that every maze admits a manual menu save.
                var checkpoint = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That(slots.Write(99, checkpoint, Validate), Is.True);
                manager.Progress.Restore(null);
                manager.ClearMenuMemory();
                Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                    Get<MainMenu>().HideMenu, out bool changed), Is.True);
                Assert.That(changed, Is.False);
                yield return Wait(() => !saves.IsRestoring, "battle memory slot99 restore");
                Assert.That(manager.MenuMemory.MagicCategories.TryGetValue("party:0", out int restored), Is.True);
                Assert.That(restored, Is.EqualTo(category));
                Assert.That(manager.MenuMemory.AbilityRows[key], Is.EqualTo((int)spell.Id));
                enemy = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                WaitForPrimaryRepeatController(manager.Session);
                overlay = (BattleGameOverlay)Field(manager, "_overlay");
                hud = (BattleHudView)Field(overlay, "_hud");
                hud.Presenter.Synchronize(manager.Session);
                hud.Presenter.Open(Hud.BattleHudPage.Magic);
                Assert.That(hud.Presenter.Category, Is.EqualTo(category));
                Assert.That(hud.Presenter.FocusedId, Is.EqualTo("ability:" + spell.Id));
                int beforeRepeat = manager.Session.Inputs.Count(input => input.Kind == Model.BattleInputKind.Command && input.Actor == "party:0");
                Assert.That(manager.Session.RequestAiRepeat("party:0"), Is.True);
                Assert.That(manager.Session.Inputs.Count(input => input.Kind == Model.BattleInputKind.Command && input.Actor == "party:0"), Is.EqualTo(beforeRepeat + 1));
                Assert.That(manager.Session.Inputs.Last(input => input.Kind == Model.BattleInputKind.Command).AbilityId,
                    Is.EqualTo((int)spell.Id));
                Call(coordinator, "CancelActiveBattle", true, false);
                states.TryGoToState(GameState.Gameplay);

                var oldJson = JObject.FromObject(checkpoint);
                ((JObject)oldJson["Battle"]).Remove("PlayerMemory");
                WriteBattlePlayerMemoryEnvelope(slots.GetSlotPath(99), oldJson);
                Assert.That(File.ReadAllText(slots.GetSlotPath(99)), Does.Not.Contain("\"PlayerMemory\""));
                Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                    Get<MainMenu>().HideMenu, out changed), Is.True);
                yield return Wait(() => !saves.IsRestoring, "older v2 slot clears prior player's memory");
                Assert.That(manager.MenuMemory.MagicCategories, Is.Empty);
                Assert.That(manager.MenuMemory.AbilityRows, Is.Empty);
                enemy = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                WaitForPrimaryRepeatController(manager.Session);
                Assert.That(manager.Session.RequestAiRepeat("party:0"), Is.True);
                Assert.That(manager.Session.Inputs.Last(input => input.Kind == Model.BattleInputKind.Command).Action,
                    Is.EqualTo(Model.BattleAction.Attack));
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                manager.ExitBattle();
                Call(Get<ScriptManager>(), "ClearScripts");
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.IsAutomaticCombatEnabled = previousAuto;
                states.TryGoToState(GameState.Gameplay);
            }
            AssertQaAudioMuted();
        }
    }
}
