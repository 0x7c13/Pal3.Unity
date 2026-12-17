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
    using Actor.Controllers;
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
        [UnityTest, Category("LocalGameData")]
        public IEnumerator PawnshopRestoredDividendIsHistoricalAndOnlyNewPaymentsReplaceIt()
        {
            yield return BootAndEnter();
            const ushort dividendVariable = 0x8031;
            var story = Get<IUserVariableStore<ushort, int>>();
            var pawnshop = Get<GameSystems.Special.PawnshopManager>();
            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            var menu = Get<MainMenu>();
            pawnshop.Restore(new GameSystems.Special.PawnshopState { Investment = 125000, LastDividend = 125000 });
            story.Set(dividendVariable, 0);
            int before = inventory.GetTotalMoney();

            pawnshop.OpenCurrentView();
            menu.CloseServiceMenu();
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before));
            Assert.That(pawnshop.Capture().LastDividend, Is.EqualTo(125000));

            story.Set(dividendVariable, 1);
            pawnshop.OpenCurrentView();
            menu.CloseServiceMenu();
            Assert.That(story.Get(dividendVariable), Is.Zero);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before + 25000));
            Assert.That(pawnshop.Capture().LastDividend, Is.EqualTo(25000));

            pawnshop.OpenCurrentView();
            menu.CloseServiceMenu();
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before + 25000));
            AssertQaAudioMuted();
        }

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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DisabledEncountersPreserveArchivedCombatMusicWithoutPlayingIt()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var settings = Get<GameSettings>();
            var audio = Get<Audio.AudioManager>();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            bool Validate(GameSaveSnapshot state) => (bool)Call(saves, "ValidateSnapshot", state);
            GameSaveSnapshot Capture() => (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
#if PAL3
            const string cue = "PI24";
#elif PAL3A
            const string cue = "P54";
#endif
            bool enabled = settings.IsTurnBasedCombatEnabled;
            try
            {
                settings.IsTurnBasedCombatEnabled = false;
                var snapshot = Capture();
                snapshot.ScriptMusic = cue;
                snapshot.ScriptMusicLoop = 3;
                Assert.That(slots.Write(96, snapshot, Validate), Is.True);
                Assert.That(saves.TryLoadSlot(96, saves.GetSlotCardData(96).Revision,
                    Get<MainMenu>().HideMenu, out bool changed), Is.True);
                yield return Wait(() => !saves.IsRestoring, "disabled battle music");
                Assert.That(audio.GetCurrentScriptMusic(), Is.Empty);
                var captured = Capture();
                Assert.That(captured.ScriptMusic, Is.EqualTo(cue));
                Assert.That(captured.ScriptMusicLoop, Is.EqualTo(3));
                Assert.That(slots.Write(97, captured, Validate), Is.True);

                Pal3.Instance.Execute(new StopScriptMusicCommand());
                Assert.That(Capture().ScriptMusic, Is.Null.Or.Empty);
                Pal3.Instance.Execute(new PlayScriptMusicCommand(cue, 4));
                Assert.That(Capture().ScriptMusic, Is.Null.Or.Empty, "A skipped live cue should stay ignored.");

                settings.IsTurnBasedCombatEnabled = true;
                Assert.That(saves.TryLoadSlot(97, saves.GetSlotCardData(97).Revision,
                    Get<MainMenu>().HideMenu, out changed), Is.True);
                yield return Wait(() => !saves.IsRestoring, "enabled battle music");
                Assert.That(audio.GetCurrentScriptMusic(), Is.EqualTo(cue));
                Assert.That(audio.ScriptMusicLoop, Is.EqualTo(3));
            }
            finally
            {
                settings.IsTurnBasedCombatEnabled = enabled;
                Pal3.Instance.Execute(new StopScriptMusicCommand());
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalAttributesSurviveTwoLoadsUntilAStatRefresh()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var resources = Get<GameResourceProvider>();
            var actors = Get<PlayerProgressManager>();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            bool Validate(GameSaveSnapshot state) => (bool)Call(saves, "ValidateSnapshot", state);
#if PAL3
            const string file = "pal00.arc";
            const int playersOffset = 0x9C;
            const int firstActor = 0x20;
#elif PAL3A
            const string file = "pal3a00.arc";
            const int playersOffset = 0xA4;
            const int firstActor = 0x38;
#endif
            string path = Path.GetFullPath(Path.Combine(resources.DataRoot, "..", "..", "others", "游戏存档",
                GameSaveSnapshot.CurrentGame, "save", file));
            if (!File.Exists(path))
                Assert.Ignore("Requires local original archive " + file);

            byte[] original = File.ReadAllBytes(path);
            var baseline = OriginalSaveImporter.Read(original, resources, actors);
            Assert.That(baseline.Progress[0].StorySwordAttributes, Is.Null);
            int record = BitConverter.ToInt32(original, playersOffset) + firstActor;
            const int attack = 3;
            int normal = BitConverter.ToInt32(original, record + 0x39C + attack * 4);
            BitConverter.GetBytes(-1).CopyTo(original, record + 0x39C + attack * 4);
            Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(original, resources, actors));
            BitConverter.GetBytes(normal + 15).CopyTo(original, record + 0x39C + attack * 4);
            BitConverter.GetBytes(normal + 7).CopyTo(original, record + 0x3CC + attack * 4);
            var saved = OriginalSaveImporter.Read(original, resources, actors);
            for (int pass = 0; pass < 2; pass++)
            {
                Assert.That(slots.Write(96 + pass, saved, Validate), Is.True);
                Assert.That(saves.TryLoadSlot(96 + pass, saves.GetSlotCardData(96 + pass).Revision,
                    Get<MainMenu>().HideMenu, out bool changed), Is.True);
                yield return Wait(() => !saves.IsRestoring, "original role attributes");
                Assert.That(actors.GetMaximumAttributes(0)[attack], Is.EqualTo(normal + 15));
                Assert.That(actors.GetCurrentAttributes(0)[attack], Is.EqualTo(normal + 7));
                saved = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                actors.RecalculateAttributes(0);
                Assert.That(actors.GetMaximumAttributes(0)[attack], Is.EqualTo(normal));
                Assert.That(actors.GetCurrentAttributes(0)[attack], Is.EqualTo(normal));
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldPoisonSwitchUsesTheIncomingRoleFlagBeforeMatchingTimers()
        {
            yield return BootAndEnter();
            var players = Get<GamePlay.PlayerActorManager>();
            var actors = Get<PlayerProgressManager>();
            void Select(int id) => players.Execute(new ActorEnablePlayerControlCommand(id));
            Select(0);
            actors.GetFieldPoison(0);
            actors.GetFieldPoison(1);
            var saved = actors.CaptureProgress();
            saved[0].SetFieldPoison(ActorCombatStateType.PoisonEarth);
            saved[0].FieldPoisonCounter = 12;
            saved[0].FieldPoisonTime = 3.5f;
            saved[0].FieldPoisonLastHurt = 40f;

            // A manually edited slot can retain an independent flag on a
            // reserve actor. SetCtrl compares that flag to the outgoing locale.
            saved[1].SetFieldPoison(null);
            saved[1].NativeRolePoison = (int)ActorCombatStateType.PoisonEarth;
            actors.RestoreProgress(saved);
            Select(1);
            var carried = actors.CaptureProgress()[1];
            Assert.That(carried.FieldPoison, Is.EqualTo(ActorCombatStateType.PoisonEarth));
            Assert.That(carried.NativeRolePoison, Is.Null);
            Assert.That(carried.FieldPoisonCounter, Is.EqualTo(12));
            Assert.That(carried.FieldPoisonTime, Is.EqualTo(3.5f));
            Assert.That(carried.FieldPoisonLastHurt, Is.EqualTo(40f));

            Select(0);
            saved[1].SetFieldPoison(ActorCombatStateType.PoisonEarth);
            saved[1].NativeRolePoison = PlayerProgressManager.NoNativePoison;
            actors.RestoreProgress(saved);
            Select(1);
            var clear = actors.CaptureProgress()[1];
            Assert.That(clear.FieldPoison, Is.Null);
            Assert.That(clear.FieldPoisonCounter, Is.Null);
            Assert.That(clear.FieldPoisonLastHurt, Is.Zero);

            Select(0);
            saved[1].NativeRolePoison = (int)ActorCombatStateType.PoisonWater;
            actors.RestoreProgress(saved);
            Select(1);
            var restarted = actors.CaptureProgress()[1];
            Assert.That(restarted.FieldPoison, Is.EqualTo(ActorCombatStateType.PoisonWater));
            Assert.That(restarted.FieldPoisonCounter, Is.EqualTo(1));
            Assert.That(restarted.FieldPoisonTime, Is.Zero);
            Assert.That(restarted.FieldPoisonLastHurt, Is.Zero);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldPoisonTimerFollowsLeaderOnlyForMatchingPoisons()
        {
            yield return BootAndEnter();
            var players = Get<GamePlay.PlayerActorManager>();
            var actors = Get<PlayerProgressManager>();
            void Select(int id) => players.Execute(new ActorEnablePlayerControlCommand(id));
            Select(0);
            actors.GetFieldPoison(0);
            actors.GetFieldPoison(1);
            var saved = actors.CaptureProgress();
            saved[0].SetFieldPoison(ActorCombatStateType.PoisonEarth);
            saved[0].FieldPoisonTime = 3.9f;
            saved[0].FieldPoisonCounter = 12;
            saved[0].FieldPoisonDistance = 800f;
            saved[0].FieldPoisonLastHurt = 40f;
            saved[1].SetFieldPoison(ActorCombatStateType.PoisonEarth);

            // Command 204 can select the current leader twice (m22 1001,
            // PAL3A m14 1006). The second SetCtrl reads fightstate again.
            saved[0].NativeRolePoison = PlayerProgressManager.NoNativePoison;
            actors.RestoreProgress(saved);
            players.Execute(ActorEnablePlayerControlCommand.ForBindingOnly(0));
            Assert.That(actors.CaptureProgress()[0].FieldPoisonCounter, Is.EqualTo(12));
            Assert.That(actors.GetRolePoison(0), Is.Null);
            Select(0);
            Assert.That(actors.GetFieldPoison(0), Is.Null);

            saved[0].NativeRolePoison = (int)ActorCombatStateType.PoisonWater;
            actors.RestoreProgress(saved);
            Select(0);
            var restarted = actors.CaptureProgress()[0];
            Assert.That(restarted.FieldPoison, Is.EqualTo(ActorCombatStateType.PoisonWater));
            Assert.That(restarted.FieldPoisonCounter, Is.EqualTo(1));
            Assert.That(restarted.FieldPoisonTime, Is.Zero);
            Assert.That(restarted.NativeRolePoison, Is.Null);

            // Accept a redundant role flag in a manually edited slot.
            saved[0].NativeRolePoison = (int)ActorCombatStateType.PoisonEarth;
            actors.RestoreProgress(saved);
            Select(0);
            Assert.That(actors.CaptureProgress()[0].FieldPoisonCounter, Is.EqualTo(12));
            Assert.That(actors.CaptureProgress()[0].FieldPoisonTime, Is.EqualTo(3.9f));

            saved[0].NativeRolePoison = null;
            actors.RestoreProgress(saved);

            Select(0);
            Select(1);
            var moved = actors.CaptureProgress();
            Assert.That(moved[0].FieldPoison, Is.EqualTo(ActorCombatStateType.PoisonEarth));
            Assert.That(moved[0].FieldPoisonTime, Is.Zero);
            Assert.That(moved[1].FieldPoisonTime, Is.EqualTo(3.9f));
            Assert.That(moved[1].FieldPoisonCounter, Is.EqualTo(12));
            Assert.That(moved[1].FieldPoisonDistance, Is.EqualTo(800f));
            Assert.That(moved[1].FieldPoisonLastHurt, Is.EqualTo(40f));

            moved[0].SetFieldPoison(ActorCombatStateType.PoisonWater);
            actors.RestoreProgress(moved);
            Select(0);
            Assert.That(actors.CaptureProgress()[0].FieldPoisonCounter, Is.EqualTo(1));
            Select(1);
            var reset = actors.CaptureProgress()[1];
            Assert.That(reset.FieldPoison, Is.EqualTo(ActorCombatStateType.PoisonEarth));
            Assert.That(reset.FieldPoisonCounter, Is.EqualTo(1));
            Assert.That(reset.FieldPoisonTime, Is.Zero);
            Assert.That(reset.FieldPoisonDistance, Is.Zero);
            Assert.That(reset.FieldPoisonLastHurt, Is.Zero);

            saved[1].SetFieldPoison(null);
            actors.RestoreProgress(saved);
            Select(0);
            Assert.That(actors.CaptureProgress()[0].FieldPoisonTime, Is.Zero);
            Assert.That(actors.CaptureProgress()[0].FieldPoisonLastHurt, Is.Zero);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OriginalPetPoseSurvivesModeChangesAndTwoSlotLoads()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var resources = Get<GameResourceProvider>();
#if PAL3
            const string file = "pal19.arc";
            const int header = 0x98;
            const int bagOffset = 0x1BA5;
#elif PAL3A
            const string file = "pal3a23.arc";
            const int header = 0xA0;
            const int bagOffset = 0x1F91;
#endif
            string path = Path.GetFullPath(Path.Combine(resources.DataRoot, "..", "..", "others", "游戏存档",
                GameSaveSnapshot.CurrentGame, "save", file));
            if (!File.Exists(path))
                Assert.Ignore("Requires local original archive " + file);

            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            bool Validate(GameSaveSnapshot snapshot) => (bool)Call(saves, "ValidateSnapshot", snapshot);
            var progress = Get<PlayerProgressManager>();
            byte[] bytes = File.ReadAllBytes(path);
            int players = BitConverter.ToInt32(bytes, header + 4);
            int inventory = players + bagOffset;
            int catalogue = inventory + 8 + 12 * BitConverter.ToInt32(bytes, inventory);
            int pet = catalogue + 4 + 4 * BitConverter.ToInt32(bytes, catalogue);
            BitConverter.GetBytes(120f).CopyTo(bytes, pet + 4);
            BitConverter.GetBytes(275f).CopyTo(bytes, pet + 8);
            BitConverter.GetBytes(-180f).CopyTo(bytes, pet + 12);
            bytes[pet + 16] = 1;
            BitConverter.GetBytes(135f).CopyTo(bytes, pet + 20);
            BitConverter.GetBytes(12345).CopyTo(bytes, pet + 24);

            void AssertPose(GameSaveSnapshot snapshot, bool active)
            {
                var actor = snapshot.Actors[5];
                Assert.That(actor.Active, Is.EqualTo(active));
                Assert.That(actor.Layer, Is.EqualTo(1));
                Assert.That(actor.X, Is.EqualTo(-6f).Within(0.001f));
                Assert.That(actor.Y, Is.EqualTo(13.75f).Within(0.001f));
                Assert.That(actor.Z, Is.EqualTo(-9f).Within(0.001f));
                Assert.That(UnityEngine.Mathf.DeltaAngle(actor.Facing.Value, -135f), Is.EqualTo(0f).Within(0.001f));
                Assert.That(actor.Script, Is.Null);
            }

            foreach (int mode in new[] { 1, 0, 2 })
            {
                BitConverter.GetBytes(mode).CopyTo(bytes, players);
                // Native OnLoad applies the mode after the pose, even if the active byte disagrees.
                bytes[pet] = (byte)(mode == 0 ? 1 : 0);
                var snapshot = OriginalSaveImporter.Read(bytes, resources, progress);
                AssertPose(snapshot, mode != 0);
                var draft = new SaveEditorDraft(snapshot, progress);
                int nextMode = mode == 0 ? 2 : mode - 1;
                draft.Change("pet", () => draft.SetPetMode(nextMode));
                Assert.That(draft.PetMode, Is.EqualTo(nextMode));
                AssertPose(draft.Save, nextMode != 0);
                draft.Undo();
                snapshot = draft.Save;
                Assert.That(draft.PetMode, Is.EqualTo(mode));
                AssertPose(snapshot, mode != 0);

                for (int pass = 0; pass < 2; pass++)
                {
                    Assert.That(slots.Write(99, snapshot, Validate), Is.True);
                    Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                        Get<MainMenu>().HideMenu, out _), Is.True);
                    yield return Wait(() => !saves.IsRestoring, "pet pose");
                    snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                    Assert.That(snapshot.PetFollowing, Is.EqualTo(mode == 1));
                    // A following pet may already have moved or hidden with its target.
                    if (mode == 1)
                    {
                        var petPose = snapshot.Actors[5];
                        Assert.That(petPose.Active.HasValue, Is.True);
                        Assert.That(petPose.Script, Is.Null);
                        Assert.That(petPose.Layer.HasValue && petPose.X.HasValue && petPose.Y.HasValue &&
                            petPose.Z.HasValue && petPose.Facing.HasValue, Is.True);
                    }
                    else
                        AssertPose(snapshot, mode == 2);
                }

                var scene = Get<Scene.SceneManager>().GetCurrentScene();
                var movement = scene.GetActorGameEntity(5).GetComponent<ActorMovementController>();
                Assert.That(scene.GetTilemap().GetLayerCount(), Is.EqualTo(1));
                Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
                Assert.That(movement.ArchivedPetLayer, Is.EqualTo(1));

                var invalid = snapshot.CopyForEdit();
                invalid.Actors[5].Layer = 2;
                Assert.That(Validate(invalid), Is.False);
                int leader = snapshot.Player;
                invalid = snapshot.CopyForEdit();
                invalid.Actors[leader] = snapshot.Actors[leader].Copy();
                invalid.Actors[leader].Layer = 1;
                Assert.That(Validate(invalid), Is.False);
#if PAL3A
                invalid = snapshot.CopyForEdit();
                invalid.Player = 5;
                Assert.That(Validate(invalid), Is.False);
#endif
                movement.SetNavLayer(0);
                var updated = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That(updated.Actors[5].Layer, Is.Zero);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OriginalArchiveWithoutCurrentNpcTableKeepsSceneHistoryAndMinimap()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var resources = Get<GameResourceProvider>();
            var progress = Get<PlayerProgressManager>();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
#if PAL3
            const int npcField = 0xBC;
            string[] names = { "pal01.arc", "pal13.arc" };
#elif PAL3A
            const int npcField = 0xC4;
            string[] names = { "pal3a00.arc", "pal3a17.arc" };
#endif
            foreach (string name in names)
            {
                string path = Path.GetFullPath(Path.Combine(resources.DataRoot, "..", "..", "others", "游戏存档",
                    GameSaveSnapshot.CurrentGame, "save", name));
                if (!File.Exists(path))
                    Assert.Ignore("Requires local original archive " + name);
                byte[] bytes = File.ReadAllBytes(path);
                var original = OriginalSaveImporter.Read(bytes, resources, progress);
                int offset = BitConverter.ToInt32(bytes, npcField);
                Assert.That(BitConverter.ToInt32(bytes, offset), Is.Positive);
                Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(bytes[..offset], resources, progress));
                Array.Clear(bytes, npcField, 4);
                // A zeroed pointer alone must not silently discard a table still in the file.
                Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(bytes, resources, progress));
                Assert.Throws<InvalidDataException>(() => OriginalSaveImporter.Read(bytes[..(offset - 1)], resources, progress));

                var imported = OriginalSaveImporter.Read(bytes[..offset], resources, progress);
                Assert.That(imported.Actors.Keys, Is.EquivalentTo(original.Actors.Keys.Where(id => id <= 5)));
                Assert.That(JsonConvert.SerializeObject(imported.Minimap), Is.EqualTo(JsonConvert.SerializeObject(original.Minimap)));
                Assert.That(JsonConvert.SerializeObject(imported.Monsters), Is.EqualTo(JsonConvert.SerializeObject(original.Monsters)));
                Assert.That(JsonConvert.SerializeObject(imported.Battle), Is.EqualTo(JsonConvert.SerializeObject(original.Battle)));
                Assert.That(slots.Write(99, imported, save => (bool)Call(saves, "ValidateSnapshot", save)), Is.True);
                Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
                yield return Wait(() => !saves.IsRestoring, name);
                var restored = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That(restored.City, Is.EqualTo(original.City).IgnoreCase);
                Assert.That(restored.Scene, Is.EqualTo(original.Scene).IgnoreCase);
                Assert.That(restored.Actors.Keys, Is.SupersetOf(original.Actors.Keys));
                Assert.That(restored.Battle.BattleCount, Is.EqualTo(original.Battle.BattleCount));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OriginalPlaneFogUsesNativeColorsAndScenePasses()
        {
            yield return BootAndEnter();
            var scene = Get<Scene.SceneManager>().GetCurrentScene();
#if PAL3A
            scene.RestoreFog(new SavedSceneFog { NativeFalloff = 2 });
#endif
            scene.Execute(new SceneEnablePlaneFogCommand(50f, 10, 20, 30));
            var color = UnityEngine.Shader.GetGlobalColor("_Pal3PlaneFogColor");
            Assert.That(color.r, Is.EqualTo(30f / 255f).Within(0.0001f));
            Assert.That(color.g, Is.EqualTo(20f / 255f).Within(0.0001f));
            Assert.That(color.b, Is.EqualTo(10f / 255f).Within(0.0001f));

            var block = new UnityEngine.MaterialPropertyBlock();
            bool ReceivesFog(UnityEngine.Renderer renderer)
            {
                renderer.GetPropertyBlock(block);
                return block.GetFloat("_Pal3PlaneFogReceiver") == 1f;
            }

            var actors = scene.GetAllActorGameEntities().Values;
            Assert.That(actors.SelectMany(a => a.GetComponentsInChildren<UnityEngine.MeshRenderer>()).Any(ReceivesFog), Is.True);
            var room = (Engine.Core.Abstraction.IGameEntity)Field(scene, "_mesh");
            var meshes = room.GetComponentsInChildren<UnityEngine.MeshRenderer>();
            Assert.That(meshes, Is.Not.Empty);
#if PAL3
            Assert.That(meshes.Any(ReceivesFog), Is.False);
            Scene.ScenePlaneFog.Clear();
#elif PAL3A
            Assert.That(meshes.All(ReceivesFog), Is.True);

            // The starting room has no active object model. M01/2 has a
            // visible elemental switch with a CVD model that can be rebuilt.
            scene = ObjectMovementLoad("m01", "2");
            Assert.That(UnityEngine.Shader.GetGlobalVector("_Pal3PlaneFog"), Is.EqualTo(UnityEngine.Vector4.zero));
            var arrival = scene.CaptureFog();
            Assert.That(arrival.Mode, Is.Zero);
            Assert.That(arrival.Height, Is.Zero);
            Assert.That(arrival.NativeFalloff, Is.EqualTo(2));
            var item = scene.GetSceneObject(15);
            var original = item.GetGameEntity();
            var parts = original.GetComponentsInChildren<UnityEngine.MeshRenderer>();
            Assert.That(parts, Is.Not.Empty);
            Assert.That(parts.Any(ReceivesFog), Is.False);
            scene.Execute(new SceneEnablePlaneFogCommand(50f, 10, 20, 30));
            Assert.That(parts.All(ReceivesFog), Is.True);
            scene.DeactivateSceneObject(item.ObjectInfo.Id);
            Assert.That(item.IsActivated, Is.False);
            scene.ActivateSceneObject(item.ObjectInfo.Id);
            Assert.That(item.IsActivated, Is.True);
            Assert.That(item.GetGameEntity(), Is.Not.SameAs(original));
            var rebuilt = item.GetGameEntity().GetComponentsInChildren<UnityEngine.MeshRenderer>();
            Assert.That(rebuilt, Is.Not.Empty);
            Assert.That(rebuilt.All(ReceivesFog), Is.True);
            scene.Execute(new SceneEnableFogCommand(10f, 100f, 1f, 10f, 20f, 30f, 255f));
            Assert.That(UnityEngine.Shader.GetGlobalVector("_Pal3PlaneFog"), Is.EqualTo(UnityEngine.Vector4.zero));
            Assert.That(UnityEngine.RenderSettings.fog, Is.True);
            Assert.That(scene.CaptureFog().NativeFalloff, Is.EqualTo(2));

            // The ghost minigame reloads the room without archiving it.
            scene = Get<Scene.SceneManager>().LoadScene("m01", "2", saveCurrentScene: false);
            Assert.That(scene.CaptureFog().NativeFalloff, Is.EqualTo(2));
            Assert.That(UnityEngine.RenderSettings.fog, Is.False);

            // A new game must not inherit the previous playthrough's enum.
            yield return BootAndEnter();
            Assert.That(Get<Scene.SceneManager>().GetCurrentScene().CaptureFog().NativeFalloff, Is.Zero);
#endif
        }

#if PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OriginalDistanceFogClampsSnapshotsAndClearsPreviousFog()
        {
            yield return BootAndEnter();
            var scene = Get<Scene.SceneManager>().GetCurrentScene();
            // M16 script 6001 passes 1.1. The original ARC stores 1.0.
            var m16 = new SceneEnableFogCommand(0f, 2500f, 1.1f, 255f, 255f, 255f, 1f);
            scene.Execute(m16);
            var legacy = scene.CaptureFog();
            Assert.That(legacy.Intensity, Is.EqualTo(1f));
            legacy.Intensity = 1.1f;
            legacy.NativeFalloff = 2;
            scene.RestoreFog(legacy);
            Assert.That(legacy.Intensity, Is.EqualTo(1.1f), "Restore must not mutate the source slot.");
            Assert.That(scene.CaptureFog().Intensity, Is.EqualTo(1f));
            scene.Execute(m16);
            Assert.That(scene.CaptureFog().NativeFalloff, Is.EqualTo(2));

            scene.Execute(new SceneEnablePlaneFogCommand(20f, 10, 20, 30));
            Assert.That(scene.CaptureFog().NativeFalloff, Is.EqualTo(2));
            scene.Execute(new SceneEnableFogCommand(0f, 2500f, 0f, 10f, 20f, 30f, 1f));
            Assert.That(scene.CaptureFog().NativeFalloff, Is.EqualTo(2));
            Assert.That(scene.CaptureFog().Mode, Is.Zero);
            Assert.That(UnityEngine.Shader.GetGlobalVector("_Pal3PlaneFog"), Is.EqualTo(UnityEngine.Vector4.zero));
            Assert.That(UnityEngine.Shader.GetGlobalFloat("_Pal3FogReduction"), Is.Zero);
            Assert.That(UnityEngine.RenderSettings.fog, Is.False);

            // Loading a different slot replaces the enum, including when
            // the incoming slot has no active fog or predates this field.
            scene.RestoreFog(new SavedSceneFog { NativeFalloff = 1 });
            scene.Execute(m16);
            Assert.That(scene.CaptureFog().NativeFalloff, Is.EqualTo(1));
            legacy.Intensity = -1f;
            scene.RestoreFog(legacy);
            Assert.That(scene.CaptureFog().Mode, Is.Zero);
            Assert.That(scene.CaptureFog().NativeFalloff, Is.EqualTo(2));
            Assert.That(UnityEngine.RenderSettings.fog, Is.False);
            scene.RestoreFog(new SavedSceneFog());
            Assert.That(scene.CaptureFog().NativeFalloff, Is.Zero);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OriginalPlaneFogRestoresSavedPlaneAndScriptResetsIt()
        {
            yield return BootAndEnter();
            var scene = Get<Scene.SceneManager>().GetCurrentScene();
            var data = new byte[0x34];
            data[0] = 2;
            BitConverter.GetBytes(10f / 255f).CopyTo(data, 4);
            BitConverter.GetBytes(30f / 255f).CopyTo(data, 12);
            BitConverter.GetBytes(200f).CopyTo(data, 0x1C);
            BitConverter.GetBytes(0.6f).CopyTo(data, 0x24);
            BitConverter.GetBytes(0.8f).CopyTo(data, 0x2C);
            BitConverter.GetBytes(-40f).CopyTo(data, 0x30);
            scene.RestoreFog(OriginalSaveImporter.ReadFog(data));
            var saved = JsonConvert.DeserializeObject<SavedSceneFog>(JsonConvert.SerializeObject(scene.CaptureFog()));
            Assert.That(saved.PlaneNormal.Value, Is.EqualTo(new Core.Primitives.GameBoxVector3(0.6f, 0f, 0.8f)));
            Assert.That(saved.End, Is.EqualTo(200f));

            UnityEngine.Vector4 Plane() => UnityEngine.Shader.GetGlobalVector("_Pal3PlaneFog");
            scene.RestoreFog(saved);
            var color = UnityEngine.Shader.GetGlobalColor("_Pal3PlaneFogColor");
            Assert.That(color.r, Is.EqualTo(30f / 255f).Within(0.0001f));
            Assert.That(color.b, Is.EqualTo(10f / 255f).Within(0.0001f));
            Assert.That(Plane() == new UnityEngine.Vector4(-0.06f, 0, 0.08f, -0.2f), Is.True);

            // A positive end can still overflow the shader coefficients after scaling.
            saved.End = 2e-38f;
            scene.RestoreFog(saved);
            Assert.That(Plane() == new UnityEngine.Vector4(0, 0.2f, 0, -0.4f), Is.True);
            scene.Execute(new SceneEnablePlaneFogCommand(50f, 10, 20, 30));
            Assert.That(Plane() == new UnityEngine.Vector4(0, 0.2f, 0, 0.5f), Is.True);
            var scripted = scene.CaptureFog();
            Assert.That(scripted.PlaneNormal, Is.Null);
            Assert.That(scripted.End, Is.Zero);
            scene.RestoreFog(scripted);
            Assert.That(Plane() == new UnityEngine.Vector4(0, 0.2f, 0, 0.5f), Is.True);
            scene.RestoreFog(new SavedSceneFog { Mode = 2, Height = 25f });
            Assert.That(Plane() == new UnityEngine.Vector4(0, 0.2f, 0, 0.25f), Is.True);
            scene.RestoreFog(new SavedSceneFog());
            Assert.That(Plane(), Is.EqualTo(UnityEngine.Vector4.zero));
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OriginalBattleAndPatrolSurviveTwoSlotLoads()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var resources = Get<GameResourceProvider>();
#if PAL3
            const string file = "pal01.arc";
            const int header = 0x98;
            const int countOffset = 0x27974;
            const int playerOffset = 0x27978;
#elif PAL3A
            const string file = "pal3a00.arc";
            const int header = 0xA0;
            const int countOffset = 0x28;
            const int playerOffset = 0x44;
#endif
            string path = Path.GetFullPath(Path.Combine(resources.DataRoot, "..", "..", "others", "游戏存档",
                GameSaveSnapshot.CurrentGame, "save", file));
            if (!File.Exists(path))
                Assert.Ignore("Requires local original archive " + file);
            byte[] original = File.ReadAllBytes(path);
            int locale = BitConverter.ToInt32(original, header);
            int misc = BitConverter.ToInt32(original, header + 20);
            int globals = BitConverter.ToInt32(original, header + 8);
            int players = BitConverter.ToInt32(original, header + 4);
#if PAL3
            BitConverter.GetBytes(16).CopyTo(original, players + 8);
            BitConverter.GetBytes(int.MinValue).CopyTo(original, players + 8 + 5 * 4);
            BitConverter.GetBytes(uint.MaxValue).CopyTo(original, players + 0x20 + 0x400);
            BitConverter.GetBytes(125000).CopyTo(original, misc + 0x12C);
            BitConverter.GetBytes(uint.MaxValue).CopyTo(original, misc + 0x80);
            original[misc + 0x49] = 0;
            original[misc + 0x4A] = 1;
            original[misc + 0x4B] = 0;
            original[misc + 0x0C] = 0;
            original[misc + 0x11] = 1;
            original[misc + 0x16] = 1;
            original[misc + 0x21] = 1;
            BitConverter.GetBytes(0.89999974f).CopyTo(original, misc + 0x84);
            BitConverter.GetBytes(0.735f).CopyTo(original, misc + 0x88);
            int gems = globals - 80;
#elif PAL3A
            BitConverter.GetBytes(16).CopyTo(original, players + 0x20);
            BitConverter.GetBytes(int.MinValue).CopyTo(original, players + 0x20 + 5 * 4);
            // The lineup can also select the second companion, absent from our archives.
            BitConverter.GetBytes(2).CopyTo(original, players + 0x38 + 0x3FC);
            int inventory = players + 0x1F91;
            int catalogue = inventory + 8 + 12 * BitConverter.ToInt32(original, inventory);
            int gems = catalogue + 4 + 4 * BitConverter.ToInt32(original, catalogue) + 48;
            BitConverter.GetBytes(1).CopyTo(original, locale + 0x190);
            BitConverter.GetBytes(0.25f).CopyTo(original, locale + 0x194);
            BitConverter.GetBytes(0.5f).CopyTo(original, locale + 0x19C);
            BitConverter.GetBytes(1200f).CopyTo(original, locale + 0x1AC);
            BitConverter.GetBytes(0.75f).CopyTo(original, locale + 0x1B0);
            BitConverter.GetBytes(7).CopyTo(original, globals - 56);
            BitConverter.GetBytes(0.3f).CopyTo(original, globals - 52 + 4 * (int)PlayerActorId.WangPengXu);
#endif
            original[gems + 3] = 0;
            uint count = BitConverter.ToUInt32(original, misc + countOffset);
            BitConverter.GetBytes(2).CopyTo(original, misc + playerOffset + 0x30);
            BitConverter.GetBytes(17).CopyTo(original, locale + 0x150);
            BitConverter.GetBytes(10f).CopyTo(original, locale + 0x154);
            int rolePosition = locale + 0xA4 + original[locale + 0x12C] * 0x1C;
            float x = BitConverter.ToSingle(original, rolePosition);
            float z = BitConverter.ToSingle(original, rolePosition + 8);
            BitConverter.GetBytes(x - 3f).CopyTo(original, locale + 0x158);
            BitConverter.GetBytes(0f).CopyTo(original, locale + 0x15C);
            BitConverter.GetBytes(z - 4f).CopyTo(original, locale + 0x160);
            // A role flag can be dormant while the scene has no poison.
#if PAL3
            int flags = players + 0x20 + original[locale + 0x12C] * 0x580 + 0x2AC;
#elif PAL3A
            int flags = players + 0x38 + original[locale + 0x12C] * 0x5F4 + 0x2AC;
#endif
            var actors = Get<PlayerProgressManager>();
            int leader = original[locale + 0x12C];
            int other = leader == 0 ? 1 : 0;
            original[flags + (int)ActorCombatStateType.PoisonWater] = 1;
            var dormant = OriginalSaveImporter.Read(original, resources, actors);
            Assert.That(dormant.Progress[leader].FieldPoison, Is.Null);
            actors.RestoreProgress(dormant.Progress);
            Assert.That(actors.GetRolePoison(leader), Is.EqualTo(ActorCombatStateType.PoisonWater));
            actors.TransferFieldPoison(leader, other);
            actors.TransferFieldPoison(other, leader);
            Assert.That(actors.GetFieldPoison(leader), Is.EqualTo(ActorCombatStateType.PoisonWater));
            original[flags + (int)ActorCombatStateType.PoisonWater] = 0;
#if PAL3A
            var protectedParty = OriginalSaveImporter.Read(original, resources, actors);
            Assert.That(protectedParty.OriginalImportRevision, Is.EqualTo(OriginalSaveImporter.ProtectionImportRevision));
            Assert.That(protectedParty.NativePal3Favor, Is.Null);
            Assert.That(protectedParty.NativeSwordAttackBonus, Is.Null);
            // Each recovered field must independently allow reimport of the same ARC.
            foreach (var (offset, value) in new[] { (players + 4, 86), (players + 8, 42), (locale + 0x1A4, 2) })
            {
                var isolated = (byte[])original.Clone();
                BitConverter.GetBytes(value).CopyTo(isolated, offset);
                var singleField = OriginalSaveImporter.Read(isolated, resources, actors);
                Assert.That(singleField.OriginalImportRevision, Is.EqualTo(OriginalSaveImporter.PlayerAndFogImportRevision),
                    $"ARC offset 0x{offset:X}");
            }

            // A default horizontal plane already renders correctly in an older slot.
            var planeArc = (byte[])original.Clone();
            Array.Clear(planeArc, locale + 0x190, 0x34);
            planeArc[locale + 0x190] = 2;
            int PlaneRevision() => OriginalSaveImporter.Read(planeArc, resources, actors).OriginalImportRevision;
            Assert.That(PlaneRevision(), Is.EqualTo(protectedParty.OriginalImportRevision));
            BitConverter.GetBytes(1f).CopyTo(planeArc, locale + 0x1B8);
            BitConverter.GetBytes(100f).CopyTo(planeArc, locale + 0x1AC);
            Assert.That(PlaneRevision(), Is.EqualTo(protectedParty.OriginalImportRevision));
            BitConverter.GetBytes(200f).CopyTo(planeArc, locale + 0x1AC);
            Assert.That(PlaneRevision(), Is.EqualTo(OriginalSaveImporter.PlayerAndFogImportRevision));
            BitConverter.GetBytes(100f).CopyTo(planeArc, locale + 0x1AC);
            BitConverter.GetBytes(0.6f).CopyTo(planeArc, locale + 0x1B4);
            Assert.That(PlaneRevision(), Is.EqualTo(OriginalSaveImporter.PlayerAndFogImportRevision));

            // Simulate a carry-over from PAL3 in an in-memory copy of the ARC.
            BitConverter.GetBytes(2).CopyTo(original, locale + 0x1A4);
            BitConverter.GetBytes(86).CopyTo(original, players + 4);
            BitConverter.GetBytes(42).CopyTo(original, players + 8);
            BitConverter.GetBytes(-7).CopyTo(original, players + 0x1C);
#endif
            // Conversely the locale can be poisoned with no role flag.
            BitConverter.GetBytes((int)ActorCombatStateType.PoisonEarth).CopyTo(original, locale + 0x164);
            BitConverter.GetBytes(3.5f).CopyTo(original, locale + 0x168);
            BitConverter.GetBytes(0.25f).CopyTo(original, locale + 0x16C);
            Assert.That(count, Is.Positive);
            // Exercise finite loops even though the available original fixtures use zero.
            original[locale + 0x178] = 1;
            original[locale + 0x179] = 3;
            Array.Clear(original, locale + 0x17A, 16);
            // A flagged but empty music name is the native explicit stop override.

            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            bool Validate(GameSaveSnapshot snapshot) => (bool)Call(saves, "ValidateSnapshot", snapshot);
            var imported = OriginalSaveImporter.Read(original, resources, Get<PlayerProgressManager>());
            Assert.That(imported.Battle.BattleCount, Is.EqualTo(count));
            Assert.That(imported.Battle.TreasureUses[6119], Is.Zero);
#if PAL3A
            Assert.That(imported.Actors[(int)PlayerActorId.WangPengXu].Scale, Is.EqualTo(0.3f));
            Assert.That(imported.NativeTaskSeek, Is.EqualTo(7));
            Assert.That(imported.OriginalImportRevision, Is.EqualTo(OriginalSaveImporter.PlayerAndFogImportRevision));
            var invalidHeader = imported.CopyForEdit();
            invalidHeader.NativePal3Favor = new int[5];
            Assert.That(Validate(invalidHeader), Is.False);
            invalidHeader.NativePal3Favor = null;
            invalidHeader.NativeSwordAttackBonus = 34;
            Assert.That(Validate(invalidHeader), Is.False);
#elif PAL3
            Assert.That(imported.OriginalImportRevision, Is.EqualTo(OriginalSaveImporter.IndependentStateImportRevision));
#endif
            Assert.That(imported.ScriptMusic, Is.EqualTo(AudioConstants.StopMusicName));
            Assert.That(imported.ScriptMusicLoop, Is.EqualTo(3));
            Assert.That(imported.Battle.PlayerMemory[0].NativeItemPage, Is.EqualTo(2));
            Assert.That(imported.Progress[imported.Player].FieldPoisonCounter, Is.EqualTo(17));
            Assert.That(imported.Progress[imported.Player].FieldPoisonLastPosition.Value.X, Is.EqualTo(x - 3f));
            var lookAt = imported.Camera.GameBoxLookAt.Value;
            Assert.That(lookAt.X, Is.EqualTo(BitConverter.ToSingle(original, locale + 0x94)));
            Assert.That(lookAt.Y, Is.EqualTo(BitConverter.ToSingle(original, locale + 0x98)));
            Assert.That(lookAt.Z, Is.EqualTo(BitConverter.ToSingle(original, locale + 0x9C)));
            Assert.That(imported.Progress[imported.Player].FieldPoisonLastHurt, Is.EqualTo(3.5f));
            Assert.That(imported.Battle.PlayerMemory.Count, Is.EqualTo(5));
            foreach (var memory in imported.Battle.PlayerMemory)
            {
                int offset = misc + playerOffset + memory.ActorIdentity * 0x34;
                Assert.That(memory.MagicPage, Is.EqualTo(BitConverter.ToInt32(original, offset + 0x2C)));
                if (original[offset + 0x28] == 1)
                    Assert.That(memory.Repeat?.Kind, Is.EqualTo(BitConverter.ToInt32(original, offset)));
            }
            var scene = resources.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath(imported.City, imported.Scene));
            int patrol = scene.NpcInfos.First(npc => npc.InitBehaviour == ActorBehaviourType.PathFollow &&
                imported.Actors[npc.Id].Active == true).Id;
            Assert.That(imported.Actors[patrol].X.HasValue, Is.True);
            int hidden = scene.NpcInfos.First(npc => npc.Id != patrol &&
                npc.InitBehaviour == ActorBehaviourType.PathFollow).Id;
            var parked = imported.Actors[hidden];
            parked.Active = false;
            parked.X += 1.25f;
            parked.Z -= 0.75f;
            parked.Facing = 123.5f;
            parked.Script = 12345;
            var progress = Get<BattleManager>().Progress;
            var expected = imported;
            for (int pass = 0; pass < 2; pass++)
            {
                Assert.That(slots.Write(99, expected, Validate), Is.True);
                progress.Restore(null);
                Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                    Get<MainMenu>().HideMenu, out bool changed), Is.True);
                Assert.That(changed, Is.False);
                yield return Wait(() => !saves.IsRestoring, "native battle and patrol checkpoint");
                var current = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That(current.Battle.BattleCount, Is.EqualTo(count));
                Assert.That(current.Favor[0], Is.EqualTo(-4));
                Assert.That(current.Items.Keys, Is.EqualTo(imported.Items.Keys));
                Assert.That(Get<GameSystems.Favor.FavorManager>().GetFavorByActor(0), Is.EqualTo(16));
                Assert.That(Get<GameSystems.Favor.FavorManager>().GetFavorByActor(5), Is.EqualTo(int.MinValue));
#if PAL3
                Assert.That(current.Battle.MagicSword.ChargeCoefficient, Is.EqualTo(uint.MaxValue));
                Assert.That(current.Pawnshop.LastDividend, Is.EqualTo(125000));
                Assert.That(current.Challenge.WolfWins, Is.EqualTo(uint.MaxValue));
                Assert.That(current.TitleMiniGames, Is.EqualTo(2));
                Assert.That(current.Special.PurifiedFaces & 3, Is.EqualTo(3));
                Assert.That(current.Special.SwordCompletionHistory & 7, Is.EqualTo(6));
                Assert.That(current.Special.MedicineRate(0, 6202), Is.EqualTo(0.89999974f));
                Assert.That(current.Special.MedicineRate(1, 6202), Is.EqualTo(0.735f));
                Assert.That(current.Money, Is.EqualTo(imported.Money));
#endif
                Assert.That(current.Battle.TreasureUses, Is.EquivalentTo(imported.Battle.TreasureUses));
                Assert.That(JsonConvert.SerializeObject(current.Battle.PlayerMemory),
                    Is.EqualTo(JsonConvert.SerializeObject(imported.Battle.PlayerMemory)));
                Assert.That(current.InactiveFormation, Is.EquivalentTo(imported.InactiveFormation));
                Assert.That(current.AudioLevels, Is.EqualTo(imported.AudioLevels));
                Assert.That(current.ScriptMusicLoop, Is.EqualTo(3));
                Assert.That(current.Progress[current.Player].FieldPoisonCounter, Is.GreaterThanOrEqualTo(17));
                Assert.That(current.Progress[current.Player].FieldPoisonLastHurt, Is.EqualTo(3.5f));
#if PAL3A
                Assert.That(current.NativeSceneData, Is.EqualTo(imported.NativeSceneData));
                Assert.That(current.NativeStarData, Is.EqualTo(imported.NativeStarData));
                Assert.That(current.NativePal3Favor, Is.EqualTo(new[] { 42, 0, 0, 0, 0, -7 }));
                Assert.That(current.NativeSwordAttackBonus, Is.EqualTo(86));
                Assert.That(current.NativeProtectionTarget, Is.EqualTo(2));
                Assert.That(current.NativeTaskSeek, Is.EqualTo(7));
                Assert.That(current.WaterMagicActive, Is.EqualTo(imported.WaterMagicActive));
                Assert.That(current.Fog.Mode, Is.EqualTo(1));
                Assert.That(current.Fog.NativeFalloff, Is.EqualTo(2));
                Assert.That(current.Fog.Blue, Is.EqualTo(63.75f));
                Assert.That(current.Fog.Red, Is.EqualTo(127.5f));
                Assert.That(current.Fog.End, Is.EqualTo(1200f));
                Assert.That(UnityEngine.RenderSettings.fog, Is.True);
                Assert.That(current.Actors[(int)PlayerActorId.WangPengXu].Scale, Is.EqualTo(0.3f));
#endif
                var inactive = current.Actors[hidden];
                Assert.That(inactive.Active, Is.False);
                Assert.That(inactive.Script, Is.EqualTo(parked.Script));
                Assert.That(inactive.Layer, Is.EqualTo(parked.Layer));
                Assert.That(inactive.X, Is.EqualTo(parked.X).Within(0.001f));
                Assert.That(inactive.Z, Is.EqualTo(parked.Z).Within(0.001f));
                Assert.That(UnityEngine.Mathf.DeltaAngle(inactive.Facing.Value, parked.Facing.Value),
                    Is.EqualTo(0f).Within(0.001f));
                var actor = current.Actors[patrol];
                Assert.That(actor.Layer, Is.EqualTo(expected.Actors[patrol].Layer));
                Assert.That(actor.Facing.HasValue, Is.True);
                Assert.That(actor.X.Value, Is.EqualTo(expected.Actors[patrol].X.Value).Within(0.5f));
                Assert.That(actor.Z.Value, Is.EqualTo(expected.Actors[patrol].Z.Value).Within(0.5f));
                expected = current;
            }

            // Both medicines and recovery techniques select by role flag.
            bool CanDetox(ActorCombatStateType type)
            {
                var targets = (System.Collections.Generic.IEnumerable<PlayerActorId>)Call(actors, "FieldPoisonTargets",
                    TargetRangeType.FirstPartyAll, null, new Func<ActorCombatStateType, bool>(poison => poison == type));
                return targets.Contains((PlayerActorId)leader);
            }

            var resumed = actors.CaptureProgress();
            Assert.That(actors.GetFieldPoison(leader), Is.EqualTo(ActorCombatStateType.PoisonEarth));
            Assert.That(actors.GetRolePoison(leader), Is.Null);
            Assert.That(CanDetox(ActorCombatStateType.PoisonEarth), Is.False);
            actors.RestoreProgress(dormant.Progress);
            Assert.That(CanDetox(ActorCombatStateType.PoisonWater), Is.True);
            actors.RestoreProgress(resumed);
            actors.TransferFieldPoison(leader, other);
            actors.TransferFieldPoison(other, leader);
            Assert.That(actors.GetFieldPoison(leader), Is.Null);
            actors.RestoreProgress(resumed);
            actors.UpdateFieldPoisonPosition((PlayerActorId)leader, FloorType.Default, 0f,
                new Core.Primitives.GameBoxVector3(x, 900f, z));
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonDistance, Is.EqualTo(15f).Within(0.01f),
                "The pending 3-4-5 segment counts once across two loads. Elevation does not count.");
            var room = Get<Scene.SceneManager>().GetCurrentScene();
            var player = room.GetActorGameEntity(leader);
            var world = player.Transform.Position;
            var movement = player.GetComponent<ActorMovementController>();
            int originalLayer = movement.GetCurrentLayerIndex();
            try
            {
                movement.SetNavLayer(room.GetTilemap().GetLayerCount());
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(leader, 1, 1));
                Assert.That(actors.CaptureProgress()[leader].FieldPoisonLastPosition.HasValue, Is.True);
                Pal3.Instance.Execute(new ActorSetWorldPositionCommand(ActorConstants.PlayerActorVirtualID, world.x, world.z));
                Assert.That(actors.CaptureProgress()[leader].FieldPoisonLastPosition.HasValue, Is.True);
            }
            finally
            {
                movement.SetNavLayer(originalLayer);
            }

            Pal3.Instance.Execute(new ActorSetWorldPositionCommand(ActorConstants.PlayerActorVirtualID, 100000f, 100000f));
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonLastPosition.HasValue, Is.True);
            Pal3.Instance.Execute(new ActorSetWorldPositionCommand(ActorConstants.PlayerActorVirtualID, world.x, world.z));
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonLastPosition, Is.Null);
            actors.UpdateFieldPoisonPosition((PlayerActorId)leader, FloorType.Default, 0f,
                new Core.Primitives.GameBoxVector3(x + 2000f, 0f, z));
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonDistance, Is.EqualTo(15f).Within(0.01f));
            int hp = (int)ActorAttributeType.Hp;
            int before = actors.GetCurrentAttributes(leader)[hp];
            actors.UpdateFieldPoison((PlayerActorId)leader, FloorType.Default, 4f, 0f);
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonLastHurt, Is.EqualTo(5.25f));
            Assert.That(actors.GetCurrentAttributes(leader)[hp], Is.EqualTo(Math.Max(1, before - 5)));
            actors.UpdateFieldPoison((PlayerActorId)leader, FloorType.Default, 0f, 1200f);
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonCounter, Is.Null);
            Assert.That(actors.CaptureProgress()[leader].NativeRolePoison, Is.Null);
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonLastHurt, Is.Zero);

            // The editor applies a new poison, while an old v2 slot without a counter is already ticking.
            var fresh = actors.CaptureProgress();
            fresh[leader].SetFieldPoison(ActorCombatStateType.PoisonEarth);
            actors.RestoreProgress(fresh);
            actors.UpdateFieldPoison((PlayerActorId)leader, FloorType.Default, 0f, 0f);
            float initialDamage = actors.GetMaximumAttributes(leader)[hp] * 0.5f;
            Assert.That(initialDamage, Is.Positive);
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonLastHurt, Is.EqualTo(initialDamage));
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonCounter, Is.EqualTo(1));
            fresh[leader].FieldPoison = ActorCombatStateType.PoisonThunder;
            fresh[leader].FieldPoisonCounter = null;
            fresh[leader].FieldPoisonTime = 2f;
            actors.RestoreProgress(fresh);
            actors.UpdateFieldPoison((PlayerActorId)leader, FloorType.Default, 0.5f, 0f);
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonTime, Is.EqualTo(2.5f));

            // A restored native role may explicitly have counter 1 and zero accumulated earth damage.
            fresh[leader].FieldPoison = ActorCombatStateType.PoisonEarth;
            fresh[leader].FieldPoisonCounter = 1;
            actors.RestoreProgress(fresh);
            actors.UpdateFieldPoison((PlayerActorId)leader, FloorType.Default, 2f, 0f);
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonLastHurt, Is.Zero);
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonCounter, Is.EqualTo(2));

            fresh[leader].FieldPoisonCounter = null;
            actors.RestoreProgress(fresh);
            actors.UpdateFieldPoison((PlayerActorId)leader, FloorType.Default, 1f, 0f);
            var pending = actors.CaptureProgress();
            Assert.That(pending[leader].FieldPoisonLastHurt, Is.Zero);
            Assert.That(pending[leader].FieldPoisonCounter, Is.Null);
            actors.RestoreProgress(pending);
            actors.UpdateFieldPoison((PlayerActorId)leader, FloorType.Default, 1f, 0f);
            Assert.That(actors.CaptureProgress()[leader].FieldPoisonLastHurt, Is.EqualTo(initialDamage));

            // A pose alone cannot show whether activation actually resumed the authored route.
            var loaded = Get<Scene.SceneManager>().GetCurrentScene();
            var activePatrol = loaded.GetActorGameEntity(patrol).GetComponent<ActorMovementController>();
            var hiddenPatrol = loaded.GetActorGameEntity(hidden).GetComponent<ActorMovementController>();
            Assert.That(hiddenPatrol.IsMovementInProgress(), Is.False);
            var start = activePatrol.GetWorldPosition();
            yield return Wait(() => (activePatrol.GetWorldPosition() - start).sqrMagnitude > 0.0001f,
                "The restored active NPC resumes its patrol.");
            Assert.That(hiddenPatrol.IsMovementInProgress(), Is.False);
            Pal3.Instance.Execute(new ActorActivateCommand(hidden, 1));
            var parkedStart = hiddenPatrol.GetWorldPosition();
            yield return Wait(() => (hiddenPatrol.GetWorldPosition() - parkedStart).sqrMagnitude > 0.0001f,
                "The inactive NPC resumes its patrol when activated.");
        }

#if PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TaskSelectionUsesTheOriginalTableAndSurvivesReselection()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var resources = Get<GameResourceProvider>();
            string path = Path.GetFullPath(Path.Combine(resources.DataRoot,
                "..", "..", "others", "游戏存档", "PAL3A", "save", "pal3a12.arc"));
            if (!File.Exists(path))
                Assert.Ignore("Requires original PAL3A pal3a12.arc.");
            var save = OriginalSaveImporter.Read(File.ReadAllBytes(path), resources, Get<PlayerProgressManager>());
            Assert.That(save.NativeTaskSeek, Is.EqualTo(4));
            Assert.That(save.SelectedTaskId, Is.EqualTo("004"));
            Assert.That(save.TaskOrder, Is.EqualTo(new[] { "114", "026", "024", "055", "004", "028" }));
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var manager = Get<GameSystems.Task.TaskManager>();
            for (int pass = 0; pass < 2; pass++)
            {
                Assert.That(slots.Write(99, save, snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)), Is.True);
                Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                    Get<MainMenu>().HideMenu, out bool changed), Is.True);
                Assert.That(changed, Is.False);
                yield return Wait(() => !saves.IsRestoring, "task selection restore");
                var visible = manager.GetMenuTasks();
                Assert.That(visible[manager.GetSelectedIndex(visible)].Id, Is.EqualTo(pass == 0 ? "004" : "026"));
                manager.SelectTask("026");
                save = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That(save.SelectedTaskId, Is.EqualTo("026"));
                Assert.That(save.TaskOrder[save.NativeTaskSeek.Value], Is.EqualTo("026"));
            }

            string completed = Path.Combine(Path.GetDirectoryName(path), "pal3a09.arc");
            if (File.Exists(completed))
            {
                var done = OriginalSaveImporter.Read(File.ReadAllBytes(completed), resources, Get<PlayerProgressManager>());
                manager.RestoreTasks(done.OpenedTasks, done.CompletedTasks, done.SelectedTaskId, done.NativeTaskSeek, done.TaskOrder);
                var menu = manager.GetMenuTasks();
                Assert.That(menu[manager.GetSelectedIndex(menu)].Id, Is.EqualTo("024"));
                Assert.That(manager.IsCompleted("024"), Is.True);
            }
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
                uint initialCount = manager.Progress.Capture().BattleCount;
                uint enemy = PrepareRuntimeBattleField(states);
                Func<bool> originalHold = states.HoldsCombatState;
                bool denied = false;
                try
                {
                    states.HoldsCombatState = () =>
                    {
                        denied |= manager.Session != null;
                        return false;
                    };
                    var builder = (BattleContextBuilder)Field(coordinator, "_battleContextBuilder");
                    builder.WithIsScriptTriggeredBattle(false).WithEnemyIds(enemy, 0, 0, 0, 0, 0);
                    Call(coordinator, "StartBattle", false);
                    const string error = "Cannot enter the combat state.\n";
                    foreach (string prefix in new[] { "[BattleCoordinator] [StartBattle] Exception: ", "InvalidOperationException: " })
                    {
                        string expected = _menuExceptions.Single(message =>
                            message.StartsWith(prefix + error, StringComparison.Ordinal) && message.Contains("BattleCoordinator"));
                        _menuExceptions.Remove(expected);
                    }
                    Assert.That(denied, Is.True, "A live battle session reached the state transition.");
                    Assert.That(manager.Session, Is.Null);
                    Assert.That(manager.Progress.Capture().BattleCount, Is.EqualTo(initialCount));
                }
                finally
                {
                    states.HoldsCombatState = originalHold;
                }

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
                Assert.That(checkpoint.Battle.BattleCount, Is.EqualTo(initialCount + 1));
#if PAL3A
                checkpoint.NativeProtectionTarget = 0;
                checkpoint.NativePal3Favor = new[] { 14, 32, 20, 31, 8, 6 };
                checkpoint.NativeSwordAttackBonus = 75;
                checkpoint.Fog.NativeFalloff = 2;
#endif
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
                Assert.That(manager.Progress.Capture().BattleCount, Is.EqualTo(initialCount + 2));
                ((JObject)oldJson["Battle"]).Remove("PlayerMemory");
                ((JObject)oldJson["Battle"]).Remove("BattleCount");
                oldJson.Remove("InactiveFormation");
                oldJson.Remove("ScriptMusicLoop");
                oldJson.Remove("AudioLevels");
#if PAL3A
                oldJson.Remove("NativeSceneData");
                oldJson.Remove("NativeStarData");
                var restoredSlot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That(restoredSlot.NativeProtectionTarget, Is.Zero);
                Assert.That(restoredSlot.Fog.NativeFalloff, Is.EqualTo(2));
                oldJson.Remove("NativeProtectionTarget");
                oldJson.Remove("NativePal3Favor");
                oldJson.Remove("NativeSwordAttackBonus");
                oldJson.Remove("NativeTaskSeek");
                oldJson.Remove("SelectedTaskId");
                oldJson.Remove("TaskOrder");
                oldJson.Remove("CompletedTaskSlots");
                oldJson.Remove("WaterMagicActive");
                oldJson.Remove("Fog");
#endif
                WriteBattlePlayerMemoryEnvelope(slots.GetSlotPath(99), oldJson);
                Assert.That(File.ReadAllText(slots.GetSlotPath(99)), Does.Not.Contain("\"PlayerMemory\""));
                Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision,
                    Get<MainMenu>().HideMenu, out changed), Is.True);
                yield return Wait(() => !saves.IsRestoring, "older v2 slot clears prior player's memory");
#if PAL3A
                var legacy = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                Assert.That(legacy.NativeProtectionTarget, Is.Null);
                Assert.That(legacy.NativePal3Favor, Is.Null);
                Assert.That(legacy.NativeSwordAttackBonus, Is.Null);
                Assert.That(legacy.Fog.NativeFalloff, Is.Zero);
#endif
                Assert.That(manager.Progress.Capture().BattleCount, Is.Zero);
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
