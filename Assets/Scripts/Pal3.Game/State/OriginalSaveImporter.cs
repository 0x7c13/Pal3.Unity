// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading.Tasks;
    using Camera;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
#if PAL3
    using Core.DataReader.Pol;
#endif
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Engine.Extensions;
    using GameSystems.Favor;
    using GameSystems.Team;
    using Scene;
    using Scene.SceneObjects;
    using UnityEngine;
    using BattleSkill = global::Pal3.Battle.BattleSkill;
    using FieldEffects = GameSystems.Team.PlayerProgressManager.FieldEffects;

    internal static partial class OriginalSaveImporter
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("PAL\0");

        // SameOriginal compares the ARC hash and the highest correction the file
        // needs. Keep unaffected files at 4 to avoid duplicating whole folders.
        // Revision 5 restores the flower flag and carrier endpoints. Revision 6
        // also keeps a carrier's logical stop independent of its script position.
        // Revision 7 is needed only when an explicit spent pedal position was
        // previously omitted because it happened to equal its SCN position.
        private const int BaseImportRevision = 4;
        internal const int MechanismImportRevision = 5;
        internal const int CarrierImportRevision = 6;
        internal const int PedalImportRevision = 7;
        // Only archives containing collected rewards need a new copy. Earlier
        // imports cannot distinguish those records from scripted hiding.
        internal const int ImportRevision = 8;
#if PAL3A
        internal const int TaskIndexFixRevision = 2;
        internal const int ShakeImportRevision = 9;
        internal const int ProtectionImportRevision = 10;
        internal const int PlayerAndFogImportRevision = 12;
        internal const int DefaultSwordAttackBonus = 35;
#endif
        // Only reimport ARC files whose earlier snapshot merged independent
        // role/locale poisons or lost a rare chest's separate visibility.
        internal const int IndependentStateImportRevision = 11;
        private const int ActorCount = 5;
        private const int RoleFightStateOffset = 0x2AC;
        private const int ActorPoseSize = 0x1C;
        internal const int StarDataSize = 2 * 10; // active[10] followed by exp[10].
        private const int SceneInfoSize = 0x84;
        private const int GlobalSize = 0x18;
        private const int HeaderPlayTimeOffset = 0x48;
#if PAL3
        private const int HeaderSize = 0xDC;
        private const int HeaderOffsets = 0x98;
        private const int LocaleSize = 0x1D0;
        private const int FavorOffset = 8;
        private const int ActorsOffset = 0x20;
        private const int PlayerRecordSize = 0x580;
        private const int InventoryOffset = 0x1BA5;
        private const int SceneObjectSize = 0x290;
        private const int ScriptMovedOffset = 0x198;
        private const int GlobalCount = 53;
        private const int MapOffset = 0x58;
        private const int MinimumMiscSize = 0x128;
        private const int NativeMiscSize = 0x27CB4;
        private const int BattleCountOffset = 0x27974;
        private const int PlayerMemoryOffset = 0x27978;
        private const int SpecialSkillOffset = 0x408;
        private const int SpecialSkillCount = 6;
        private const int MagicOffset = 0x428;
        private const int MagicPerGroup = 8;
#elif PAL3A
        private const int HeaderSize = 0xE0;
        private const int HeaderOffsets = 0xA0;
        private const int LocaleSize = 0x1E4;
        private const int FavorOffset = 0x20;
        private const int ActorsOffset = 0x38;
        private const int PlayerRecordSize = 0x5F4;
        private const int InventoryOffset = 0x1F91;
        private const int SceneObjectSize = 0x28C;
        private const int ScriptMovedOffset = 0x1A4;
        private const int GlobalCount = 26;
        private const int MapOffset = 0;
        // Fixed misc, title extra, then other fixed state precede any map mask.
        private const int BattleCountOffset = 0x28;
        private const int PlayerMemoryOffset = 0x44;
        private const int TitleExtraOffset = 0x2E8;
        private const int SpecialSkillOffset = 0x40C;
        private const int SpecialSkillCount = 9;
        private const int MagicOffset = 0x43C;
        private const int MagicPerGroup = 9;
        private const int NativeWater53CountOffset = 0x368;
        private const int ActiveThreePhaseCycleOffset = 0x36C;
        private const int SceneDataOffset = ActiveThreePhaseCycleOffset + 4;
        // Both ARC variants report the same version. At +0x370 the scene
        // block holds 10 or 12 seven-byte Earth Orb rows, then 58 opaque bytes.
        // The fixed block therefore ends at +0x3F0 or +0x3FE, before any mask.
        private const int MinimumMiscSize = SceneDataOffset + NativeEarthOrbState.ShortSize;
        private const int NativeMiscSize = SceneDataOffset + NativeEarthOrbState.FullSize;
#endif

        internal static bool HasArchiveSignature(ReadOnlySpan<byte> data) => data.StartsWith(Magic);

        internal static GameSaveSnapshot Read(byte[] bytes, GameResourceProvider resources,
            PlayerProgressManager progress)
        {
            var save = ReadState(bytes, resources, progress, out var scenes);
            save.OriginalArchiveSha256 = OriginalSaveFolder.Hash(bytes);
            save.OriginalImportRevision = BaseImportRevision;
#if PAL3A
            // A cleared lineup (-1) needs no replacement slot. For any other
            // native value, including zero, let the same ARC recover it once.
            if (save.NativeProtectionTarget != -1)
                save.OriginalImportRevision = ProtectionImportRevision;
#endif
            if (save.Progress.TryGetValue(save.Player, out var leader) && leader.NativeRolePoison.HasValue)
                save.OriginalImportRevision = IndependentStateImportRevision;
#if PAL3A
            // Reimport only if the earlier conversion discarded native state.
            if (save.NativePal3Favor != null || save.NativeSwordAttackBonus.HasValue ||
                save.Fog.NativeFalloff != 0 || (save.Fog.Mode == 2 && (save.Fog.PlaneNormal.HasValue || save.Fog.End != 0f)))
                save.OriginalImportRevision = PlayerAndFogImportRevision;
#endif
            ReadScenes(scenes.Span, resources, save);
            return save;
        }

        // SCN decoding uses the live resource provider. Yield between maps instead
        // of moving that provider onto a worker or processing all maps in one frame.
        internal static async Task<GameSaveSnapshot> ReadForEditorAsync(byte[] bytes, GameResourceProvider resources,
            PlayerProgressManager progress, Func<bool> active)
        {
            var save = ReadState(bytes, resources, progress, out var scenes);
            var history = new SceneHistory();
            do
            {
                await Task.Yield();
                if (!active())
                    throw new OperationCanceledException();
                int consumed = ReadSceneBatch(scenes.Span, resources, save, history, System.Diagnostics.Stopwatch.StartNew());
                scenes = scenes.Slice(consumed);
            }
            while (history.Remaining > 0);
            return save;
        }

        private static GameSaveSnapshot ReadState(byte[] bytes, GameResourceProvider resources,
            PlayerProgressManager progress, out ReadOnlyMemory<byte> scenes)
        {
            ReadOnlySpan<byte> file = bytes;
            if (file.Length < HeaderSize || !HasArchiveSignature(file) || file[4] != 1)
                throw new InvalidDataException("Unsupported original save signature or version.");

            // The two releases share the signature. Their header and locale layouts identify the title.
            int localeOffset = Int32(file, HeaderOffsets);
            int playersOffset = Int32(file, HeaderOffsets + 4);
            if (localeOffset != HeaderSize || playersOffset != HeaderSize + LocaleSize)
                throw new InvalidDataException("Original save belongs to a different game or archive revision.");

            int globalsOffset = Int32(file, HeaderOffsets + 8);
            int scenesOffset = Int32(file, HeaderOffsets + 12);
            int soundOffset = Int32(file, HeaderOffsets + 16);
            int miscOffset = Int32(file, HeaderOffsets + 20);
            int pastOffset = Int32(file, HeaderOffsets + 32);
            int npcsOffset = Int32(file, HeaderOffsets + 36);
            // Both original loaders skip current NPC poses when the header offset is zero.
            int mapEnd = npcsOffset == 0 ? file.Length : npcsOffset;

            if (playersOffset >= globalsOffset || globalsOffset >= scenesOffset || scenesOffset >= soundOffset ||
                soundOffset >= pastOffset || pastOffset >= miscOffset || miscOffset >= mapEnd ||
                npcsOffset > file.Length - sizeof(int))
                throw new InvalidDataException("Invalid original save section offsets.");

            if (mapEnd - miscOffset < Math.Max(MinimumMiscSize, MapOffset + WorldMapConstants.WorldMapRegions.Length))
                throw new InvalidDataException("Truncated original save miscellaneous section.");

            ReadOnlySpan<byte> locale = file[localeOffset..playersOffset];
            string city = ResourceName(locale[..32]);
            string room = ResourceName(locale.Slice(32, 32));
            ScnFile scene = ReadScene(resources, city, room);
            NavFile navigation = resources.GetGameResourceFile<NavFile>(
                FileConstants.GetNavFileVirtualPath(scene.SceneInfo.CityName, scene.SceneInfo.Model));
            var tilemap = new Tilemap(navigation);
            string scriptMusic = null;
            if (locale[0x178] != 0)
            {
                ReadOnlySpan<byte> musicName = locale.Slice(0x17A, 16);
                scriptMusic = musicName[0] == 0 ? AudioConstants.StopMusicName : ResourceName(musicName);
            }

            var save = new GameSaveSnapshot
            {
                City = city,
                Scene = room,
                KeepSceneEntryObjectChanges = true,
                NativeType17Semantics = true,
                Compatibility = LegacySaveCompatibility.None,
                Player = locale[0x12C],
                PlayTimeSeconds = ReadHeaderPlayTimeSeconds(file),
                ScriptMusic = scriptMusic,
                ScriptMusicLoop = scriptMusic != null ? locale[0x179] : 0,
                AudioLevels = ReadAudioLevels(file[soundOffset..pastOffset]),
                ScreenEffect = locale[0x18B] != 0 ? 0 : locale[0x18A] != 0 ? 1 : -1,
                RainActive = locale[0x18C] != 0,
                SnowActive = locale[0x18D] != 0,
                WaterMagicActive = locale[0x18E] != 0,
#if PAL3A
                Fog = ReadFog(locale.Slice(0x190, 0x34)),
#endif
                Battle = new SavedBattleProgress(),
            };

            ReadCamera(locale, scene.SceneInfo.SceneType, save.Camera);
            for (int actor = 0; actor < ActorCount; actor++)
                save.Actors.Add(actor, ReadPose(locale.Slice(0xA0 + actor * ActorPoseSize, ActorPoseSize),
                    tilemap, navigation.Layers.Length));
            ReadPlayers(file[playersOffset..globalsOffset], resources, progress, tilemap,
                navigation.Layers.Length, save);
            ReadFieldPoisonProgress(locale, save);
            ReadFieldEffects(locale, file.Slice(playersOffset + ActorsOffset + RoleFightStateOffset, 31),
                save.Progress[0]);
            if (npcsOffset != 0)
                ReadCurrentNpcs(file[npcsOffset..], scene, tilemap, navigation.Layers.Length, save);
            ReadGlobals(file[globalsOffset..scenesOffset], save);
            save.Minimap = ReadMinimap(file, navigation, pastOffset, miscOffset, mapEnd, city, room, out var misc);
            scenes = bytes.AsMemory(scenesOffset, soundOffset - scenesOffset);
            ReadMisc(misc, save);
            ReadSavedAttributes(file[playersOffset..globalsOffset], progress, save);
#if PAL3
            // PAL3 can leave an unreferenced mask before a valid NPC table.
            // Follow the header pointers as Archive::Load does. Without that
            // table, require the referenced masks to account for the entire tail.
            if (npcsOffset == 0)
            {
                int end = miscOffset + NativeMiscSize;
                foreach (var layer in save.Minimap.Layers)
                {
                    if (Int32(file, HeaderOffsets + 24 + layer.Layer * 4) != end)
                        throw new InvalidDataException("Invalid original minimap layout.");
                    end += 8 + layer.Width * layer.Height;
                }
                if (end != mapEnd)
                    throw new InvalidDataException("Invalid original save section boundary.");
            }
            save.LongKuiMode = locale.Slice(0x12D, 4).SequenceEqual(new byte[] { 49, 48, 54, 0 }) ? 1 : 0;
#endif
            return save;
        }

        private static float[] ReadAudioLevels(ReadOnlySpan<byte> sound)
        {
            if (sound.Length < 12)
                return null;
            var levels = new[] { Float32(sound, 0), Float32(sound, 4), Float32(sound, 8) };
            return levels.All(level => level is >= 0f and <= 1f) ? levels : null;
        }

        internal static ReadOnlySpan<byte> ReadFixedMisc(ReadOnlySpan<byte> file, int miscOffset, int npcsOffset, int layers)
        {
            int end = npcsOffset;
            for (int layer = 0; layer < Math.Min(2, layers); layer++)
            {
                int offset = Int32(file, HeaderOffsets + 24 + layer * 4);
                if (offset == 0)
                    continue;
                if (offset < miscOffset + MinimumMiscSize || offset > npcsOffset - 8)
                    throw new InvalidDataException("Invalid original minimap offset.");
                end = Math.Min(end, offset);
            }
#if PAL3A
            // Accept exactly the two known sizes. A lower bound alone lets a
            // missing first mask pointer turn 14 mask bytes into two scene rows.
            if (end - miscOffset != NativeMiscSize && end - miscOffset != MinimumMiscSize)
                throw new InvalidDataException("Invalid original fixed miscellaneous size.");
#endif
            // Exploration masks follow ArcMsic. They cannot supply missing
            // player records or any other optional fixed miscellaneous fields.
            return file[miscOffset..end];
        }

        internal static GameSystems.Minimap.MinimapExplorationState ReadMinimap(ReadOnlySpan<byte> file,
            NavFile navigation, int pastOffset, int miscOffset, int npcsOffset, string city, string room,
            out ReadOnlySpan<byte> misc)
        {
            misc = ReadFixedMisc(file, miscOffset, npcsOffset, navigation.Layers.Length);
#if PAL3A
            // A missing lower layer is legal. Each present layer must start
            // immediately after the previous section, even when an NPC table follows.
            int nextMask = miscOffset + misc.Length;
#endif
            var result = new GameSystems.Minimap.MinimapExplorationState
            {
                CurrentScene = GameSystems.Minimap.MinimapExplorationState.SceneKey(city, room),
            };
            ReadOnlySpan<byte> past = file[pastOffset..miscOffset];
            int count = ReadCount(ref past, 64);
            for (int i = 0; i < count; i++)
            {
                string pastCity = ResourceName(past.Slice(i * 64, 32));
                string pastScene = ResourceName(past.Slice(i * 64 + 32, 32));
                result.VisitedScenes.Add(GameSystems.Minimap.MinimapExplorationState.SceneKey(pastCity, pastScene));
            }
            for (int i = 0; i < Math.Min(2, navigation.Layers.Length); i++)
            {
                int offset = Int32(file, HeaderOffsets + 24 + i * 4);
                if (offset == 0)
                    continue;
#if PAL3A
                if (offset != nextMask)
                    throw new InvalidDataException("Invalid original minimap layout.");
#endif
                int width = Int32(file, offset);
                int height = Int32(file, offset + 4);
                NavLayer layer = navigation.Layers[i];
                if (width != layer.Width || height != layer.Height ||
                    !GameSystems.Minimap.MinimapLayerExploration.ValidDimensions(width, height) ||
                    (long)offset + 8 + (long)width * height > npcsOffset)
                    throw new InvalidDataException("Invalid original minimap dimensions.");
                result.Layers.Add(GameSystems.Minimap.MinimapLayerExploration.FromOriginal(i, width, height,
                    file.Slice(offset + 8, width * height)));
#if PAL3A
                nextMask = offset + 8 + width * height;
#endif
            }
#if PAL3A
            if (nextMask != npcsOffset)
                throw new InvalidDataException("Invalid original minimap boundary.");
#endif
            if (!result.IsValid())
                throw new InvalidDataException("Invalid original minimap state.");
            return result;
        }

        internal static double ReadHeaderPlayTimeSeconds(ReadOnlySpan<byte> header)
        {
            if (header.Length < HeaderSize)
            {
                throw new InvalidDataException("Truncated original save header.");
            }

#if PAL3
            double seconds = Float32(header, HeaderPlayTimeOffset);
#elif PAL3A
            double seconds = Float64(header, HeaderPlayTimeOffset);
#endif
            return PlayTimeTracker.IsValid(seconds) ? seconds : 0d;
        }

        internal static List<int> ReadOriginalMonsterCatalogue(ref ReadOnlySpan<byte> data)
        {
            int count = ReadCount(ref data, 4);
            var monsters = new List<int>(count);
            var seen = new HashSet<int>();
            for (int index = 0; index < count; index++)
            {
                int id = Int32(data, index * 4);
                if (id <= 0)
                    throw new InvalidDataException("Invalid original monster catalogue entry.");
                if (seen.Add(id))
                    monsters.Add(id);
            }
            data = data[(count * 4)..];
            return monsters;
        }

        private static void ReadCamera(ReadOnlySpan<byte> locale, SceneType type, SavedCamera camera)
        {
            float fieldOfView = Float32(locale, 0x84);
            if (!(fieldOfView > 0f && fieldOfView < 180f))
                throw new InvalidDataException("Invalid original camera field of view.");

            camera.FieldOfView = CameraManager.HorizontalToVerticalFov(fieldOfView, 4f / 3f);
            camera.Distance = Float32(locale, 0x90).ToUnityDistance();
            camera.GameBoxLookAt = Position(locale, 0x94);
            float yaw = Float32(locale, 0x88) * Mathf.Rad2Deg;
            camera.X = -Float32(locale, 0x8C) * Mathf.Rad2Deg;
            camera.Y = yaw + 180f;
            if (type == SceneType.InDoor)
                camera.TransformOption = Mathf.Abs(Mathf.DeltaAngle(0f, yaw)) < 1f ? 3 :
                    Mathf.DeltaAngle(0f, yaw) > 0f ? 1 : 2;
        }

        private static void ReadFieldPoisonProgress(ReadOnlySpan<byte> locale, GameSaveSnapshot save)
        {
            // The originals resume the active actor's poison from the locale, independently of the role flags.
            var poison = (ActorCombatStateType)Int32(locale, 0x164);
            if (!save.Progress.TryGetValue(save.Player, out var actor))
                return;
            bool clear = (int)poison == PlayerProgressManager.NoNativePoison;
            if (!clear && poison is < ActorCombatStateType.PoisonWind or > ActorCombatStateType.PoisonEarth)
                return;

            // Archive restores m_pstate after SetCtrl. The next leader change
            // reads fightstate again, even when the locale had no active poison.
            var role = actor.FieldPoison;
            actor.SetFieldPoison(clear ? null : poison);
            if (role != actor.FieldPoison)
                actor.NativeRolePoison = (int?)role ?? PlayerProgressManager.NoNativePoison;
            if (clear)
                return;
            actor.FieldPoisonCounter = Math.Max(0, Int32(locale, 0x150));
            actor.FieldPoisonLastPosition = Position(locale, 0x158);
            float lastHurt = Float32(locale, 0x168);
            if (poison == ActorCombatStateType.PoisonEarth && lastHurt is >= 0f and <= float.MaxValue)
                actor.FieldPoisonLastHurt = lastHurt;
            float distance = Float32(locale, 0x154);
            float time = Float32(locale, 0x16C);
            if (distance is >= 0f and < PlayerProgressManager.FieldPoisonTravelLimit)
                actor.FieldPoisonDistance = distance;
            if (time is >= 0f and < PlayerProgressManager.FieldPoisonDamageInterval)
                actor.FieldPoisonTime = time;
        }

        private static void ReadFieldEffects(ReadOnlySpan<byte> locale, ReadOnlySpan<byte> states,
            PlayerProgressManager.ActorProgress protagonist)
        {
            float elapsed = Float32(locale, 0x174);
            if (!(elapsed is >= 0f and < PlayerProgressManager.FieldEffectsDuration))
                return;

            FieldEffects effects = FieldEffects.None;
            if (states[(int)ActorCombatStateType.EvilResist] != 0)
                effects |= FieldEffects.RepelDetection;
            if (states[(int)ActorCombatStateType.DemonResist] != 0)
                effects |= FieldEffects.Evade;
#if PAL3
            if (states[(int)ActorCombatStateType.GodsEye] != 0)
                effects |= FieldEffects.RevealEnemyCount;
#endif
            if (states[(int)ActorCombatStateType.ExpIncrease] != 0)
                effects |= FieldEffects.ExperienceBoost;
            if (locale[0x170] != 0)
                effects |= FieldEffects.LureMoreMonsters;

            if (effects != FieldEffects.None)
            {
                protagonist.ActiveFieldEffects = effects;
                protagonist.FieldExperienceBoostRemaining = PlayerProgressManager.FieldEffectsDuration - elapsed;
            }
        }

        private static void ReadGlobals(ReadOnlySpan<byte> data, GameSaveSnapshot save)
        {
            if (data.Length != 4 + GlobalCount * GlobalSize || Int32(data, 0) != GlobalCount)
                throw new InvalidDataException("Unexpected original global variable table.");

            for (int i = 0; i < GlobalCount; i++)
            {
                ReadOnlySpan<byte> variable = data.Slice(4 + i * GlobalSize, GlobalSize);
                if (variable[0] != 1 || BinaryPrimitives.ReadUInt16LittleEndian(variable[2..]) != 4)
                    throw new InvalidDataException("Unsupported original global variable type.");
                // +8..+23 is scGlobalUserVar.name[16]. Scripts address these
                // fixed definitions by index. Only the integer changes per save.
                save.Variables.Add((ushort)(ScriptConstants.GlobalVariableFlag | i), Int32(variable, 4));
            }
        }

#if PAL3A
        internal static void ReadPal3APlayerHeader(ReadOnlySpan<byte> data, GameSaveSnapshot save)
        {
            // PlayerMgr loads +4 with a floor of 35 (0x40DC97). PAL3A does not
            // have PAL3's later misc copy. Preserve non-default values on resave.
            int attack = Int32(data, 4);
            save.NativeSwordAttackBonus = attack > DefaultSwordAttackBonus ? attack : null;

            // 0x51E302 reads PAL3 favor from the earlier game's ARC. 0x45C716
            // copies it to 0xC0EE64, immediately before PAL3A's own 0xC0EE7C.
            // The two blocks are saved separately at 0x40DB0D and 0x40DB1B.
            int[] favor = null;
            for (int actor = 0; actor < FavorManager.SlotCount; actor++)
            {
                int value = Int32(data, 8 + actor * sizeof(int));
                if (value == 0)
                    continue;
                favor ??= new int[FavorManager.SlotCount];
                favor[actor] = value;
            }
            save.NativePal3Favor = favor;
        }
#endif

        private static void ReadPlayers(ReadOnlySpan<byte> data, GameResourceProvider resources,
            PlayerProgressManager progress, Tilemap map, int layers, GameSaveSnapshot save)
        {
            ReadOnlySpan<byte> inTeam = data.Slice(ActorsOffset + ActorCount * PlayerRecordSize, ActorCount);
#if PAL3A
            save.Special = new GameSystems.Special.SpecialGameplayState();
            int blueprintTable = ActorsOffset + ActorCount * PlayerRecordSize + ActorCount;
            for (int entry = 0; entry < 50; entry++)
            {
                int offset = blueprintTable + entry * 8;
                int blueprint = Int32(data, offset);
                if (blueprint is < 6301 or > 6340 || data[offset + 4] == 0)
                    continue;
                save.Special.KnownBlueprints.Add(blueprint);
                if (data[offset + 5] != 0)
                    save.Special.CraftedBlueprints.Add(blueprint);
            }
#endif
            ReadOnlySpan<byte> inventory = data[InventoryOffset..];
            int itemCount = ReadCount(ref inventory, 12);
            for (int i = 0; i < itemCount; i++)
            {
                int item = Int32(inventory, 0);
                int count = Int32(inventory, 4);
                inventory = inventory[12..];
                if (count <= 0 || !save.Items.TryAdd(item, count))
                    throw new InvalidDataException($"Invalid original inventory entry {item} ({count}).");
            }

            var desiredSlots = new int[ActorCount];
            for (int actor = 0; actor < ActorCount; actor++)
            {
                ReadOnlySpan<byte> record = data.Slice(ActorsOffset + actor * PlayerRecordSize, PlayerRecordSize);
                var state = new PlayerProgressManager.ActorProgress
                {
                    Level = Int32(record, 0x278),
                    Experience = Int32(record, 0x2E4),
                };
                for (int slot = 0; slot < state.Equipment.Length; slot++)
                {
                    int offset = 0x354 + ((slot + 5) % 6) * 12;
                    int item = Int32(record, offset);
                    if (item is 0 or 0xFFFF or -1)
                        continue;
#if PAL3
                    // The original battle frontend can assign its universal placeholder outside its owner.
                    if (actor != 0 && slot == 0 && item == global::Pal3.Battle.BattleMagicSwordRules.WeaponId)
                        continue;
#endif
                    if (!progress.CanEquip(actor, (EquipmentSlot)slot, item))
                    {
#if PAL3
                        // Some editors write a zero-count equipment reference without taking
                        // the item out of the bag. Keep valid gear, but ignore a wrong wearer
                        // only when the bag already holds the item and its slot type matches.
                        if (Int32(record, offset + 4) == 0 && save.Items.ContainsKey(item) &&
                            resources.GetGameItemInfos().TryGetValue(item, out var info) &&
                            info.Type == ((EquipmentSlot)slot).ItemTypeForSlot())
                            continue;
#endif
                        throw new InvalidDataException($"Invalid original equipment {item} for actor {actor}, slot {slot}.");
                    }
                    state.Equipment[slot] = item;
                }

                if (state.Level is < 1 or > 100)
                    throw new InvalidDataException($"Invalid original actor level {state.Level}.");
                int[] adjustments = progress.GetBaseAttributes(actor, state.Level);
                for (int attribute = 0; attribute < adjustments.Length; attribute++)
                    adjustments[attribute] = checked(Int32(record, 0x27C + attribute * 4) - adjustments[attribute]);
                if (adjustments.Any(value => value != 0))
                    state.BaseAttributeAdjustments = adjustments;

                // Both releases keep terrain poison in the player record independently of battle status.
                for (int poison = (int)ActorCombatStateType.PoisonWind; poison <= (int)ActorCombatStateType.PoisonEarth; poison++)
                {
                    if (record[RoleFightStateOffset + poison] == 0)
                        continue;

                    // PlayerMgr restores a role flag via SetPoison(..., true, 1), with zero last hurt.
                    // The active actor's locale, if present, replaces both values below.
                    state.FieldPoison = (ActorCombatStateType)poison;
                    state.FieldPoisonCounter = 1;
                    break;
                }

                ReadSkills(record, resources, state);
                save.Progress.Add(actor, state);
                desiredSlots[actor] = record[^2] - 1;
                int auto = record.Length - 8;
                save.Battle.AiProfiles.Add(actor, (record[auto] != 0 ? 32 : 0) |
                    (record[auto + 1] != 0 ? 1 : 0) | (record[auto + 2] != 0 ? 2 : 0) |
                    (record[auto + 3] != 0 ? 4 : 0) | (record[auto + 4] != 0 ? 8 : 0) |
                    (record[auto + 5] != 0 ? 16 : 0));
            }

            // Inactive party members can share a native formation position with active members.
            var occupied = new HashSet<int>();
            for (int actor = 0; actor < ActorCount; actor++)
            {
                int slot = desiredSlots[actor];
                if (slot is < 0 or > 5)
                    continue;
                if (inTeam[actor] == 0)
                {
                    save.InactiveFormation ??= new Dictionary<int, int>();
                    save.InactiveFormation.Add(actor, slot);
                }
                else if (occupied.Add(slot))
                    save.Formation.Add(actor, slot);
            }

            for (int actor = 0; actor < ActorCount; actor++)
            {
                if (inTeam[actor] == 0 || save.Formation.ContainsKey(actor))
                    continue;
                int slot = Enumerable.Range(0, 6).First(position => !occupied.Contains(position));
                occupied.Add(slot);
                save.Formation.Add(actor, slot);
            }

            for (int actor = 0; actor < FavorManager.SlotCount; actor++)
                save.Favor.Add(actor, FavorManager.ToOffset(Int32(data, FavorOffset + actor * sizeof(int))));

            save.Money = Int32(inventory, 0);
            inventory = inventory[4..];
            save.Battle.DefeatedMonsters = ReadOriginalMonsterCatalogue(ref inventory);
            // The retail builds store ECBGem counters after the pet and two 10-byte star arrays.
            const int gems = ActorPoseSize + StarDataSize;
#if PAL3
            if (inventory.Length < gems)
                throw new InvalidDataException("Truncated original pet/star forest record.");
            ReadPal3TreasureTail(inventory[gems..], save.Battle);
            save.HuaYingMode = Int32(data, 0);
            save.Actors[(int)PlayerActorId.HuaYing] = ReadPetPose(inventory, map, layers, save.HuaYingMode);
            // PlayerMgr::OnSave writes active[10], then exp[10] after the pet pose.
            save.Special = new GameSystems.Special.SpecialGameplayState
            {
                StarForest = GameSystems.Special.StarForestState.FromOriginal(inventory[ActorPoseSize..]),
            };

            ReadOnlySpan<byte> sword = data.Slice(ActorsOffset, PlayerRecordSize);
            int skill = Int32(sword, 0x3FC);
            save.Battle.MagicSword.SkillId = skill is 0xFFFF or -1 ? 0 : skill;
            save.Battle.MagicSword.ChargeCoefficient = BinaryPrimitives.ReadUInt32LittleEndian(sword[0x400..]);
            save.Battle.MagicSword.Energy = Math.Clamp(Float32(sword, 0x404), 0, 200);
#elif PAL3A
            save.PetMode = Int32(data, 0);
            ReadPal3APlayerHeader(data, save);
            // PAL3A Lineup reads/writes the first role's +0x3FC (0x480519,
            // 0x48057A). PAL3 uses this offset for the magic sword instead.
            save.NativeProtectionTarget = Int32(data, ActorsOffset + 0x3FC);
            const int petRecordSize = gems + 8;
            if (inventory.Length < petRecordSize)
                throw new InvalidDataException("Truncated original save pet record.");

            save.Actors[(int)PlayerActorId.TaoZi] = ReadPetPose(inventory, map, layers, save.PetMode);
            save.NativeStarData = inventory.Slice(ActorPoseSize, StarDataSize).ToArray();
            ReadTreasureUses(inventory.Slice(gems, 8), save.Battle);
            var definitions = resources.GetGameResourceFile<Core.DataReader.Txt.TaskDefinitionFile>(
                FileConstants.DataScriptFolderVirtualPath + "task.txt");
            ReadTasks(inventory[petRecordSize..], save, definitions);
#endif
        }

#if PAL3
        internal static void ReadPal3TreasureTail(ReadOnlySpan<byte> tail, SavedBattleProgress battle)
        {
            // The old writer zeroed 20 DWORDs. Retail initializes even the unused first counter
            // to three, so seven exhausted treasures still have a nonzero marker.
            if (tail.IsEmpty || tail.Length == 80 && tail.SequenceEqual(new byte[80]))
                return;
            if (tail.Length < 8)
                throw new InvalidDataException("Truncated original treasure counters.");
            ReadTreasureUses(tail[..8], battle);
        }
#endif

        internal static void ReadTreasureUses(ReadOnlySpan<byte> counters, SavedBattleProgress battle)
        {
            // The byte table starts with an unused entry. Item IDs use a different elemental order.
            if (counters.Length != 8)
                throw new InvalidDataException("Invalid original treasure counters.");
            battle.TreasureUses[6119] = counters[3];
            battle.TreasureUses[6120] = counters[4];
            battle.TreasureUses[6121] = counters[1];
            battle.TreasureUses[6122] = counters[2];
            battle.TreasureUses[6123] = counters[5];
            battle.TreasureUses[6124] = counters[7];
#if PAL3
            battle.TreasureUses[6125] = counters[6];
#endif
        }

        private static void ReadSavedAttributes(ReadOnlySpan<byte> players, PlayerProgressManager progress,
            GameSaveSnapshot save)
        {
            // Native loads rebind equipment without recalculating the saved attributes.
            // A story weapon swap, for example, can leave the previous maxima in effect.
#if PAL3
            var sword = save.Battle.MagicSword.Capture();
#elif PAL3A
            global::Pal3.Battle.BattleMagicSwordSnapshot sword = null;
#endif
            for (int actor = 0; actor < ActorCount; actor++)
            {
                ReadOnlySpan<byte> record = players.Slice(ActorsOffset + actor * PlayerRecordSize, PlayerRecordSize);
                PlayerProgressManager.ActorProgress state = save.Progress[actor];
                int[] calculated = progress.CalculateMaximumAttributes(actor, state, sword);
                var maximum = new int[calculated.Length];
                for (int index = 0; index < maximum.Length; index++)
                {
                    maximum[index] = Int32(record, 0x39C + index * 4);
                    if (maximum[index] < 0)
                        throw new InvalidDataException($"Invalid original maximum attribute {index} for actor {actor}.");
                    int current = Int32(record, 0x3CC + index * 4);
                    if (index < 3 || current != maximum[index])
                        state.AttributeOverrides[index] = current;
                }

                if (!maximum.SequenceEqual(calculated))
                    state.StorySwordAttributes = maximum;
            }
        }

        private static void ReadSkills(ReadOnlySpan<byte> record, GameResourceProvider resources,
            PlayerProgressManager.ActorProgress progress)
        {
            var skills = resources.GetSkillInfos();
            for (int i = 0; i < SpecialSkillCount; i++)
            {
                int id = Int32(record, SpecialSkillOffset + i * 4);
                if (record[SpecialSkillOffset + SpecialSkillCount * 4 + i] != 0 && skills.ContainsKey(id))
                {
                    progress.SkillUses[id] = 0;
                    progress.BattleSkills[id] = new BattleSkill { Id = id, Mastered = true };
                }
            }

            const int magicCount = 6 * MagicPerGroup;
            const int magicLearned = MagicOffset + magicCount * 4;
            const int magicUses = magicLearned + magicCount;
#if PAL3
            const int magicLevel = magicUses + magicCount;
#elif PAL3A
            const int magicLevel = magicUses + magicCount * 2;
#endif
            for (int i = 0; i < magicCount; i++)
            {
                int id = Int32(record, MagicOffset + i * 4);
                if (!skills.ContainsKey(id))
                    continue;

                bool learned = record[magicLearned + i] != 0;
                if (progress.BattleSkills.TryGetValue(id, out BattleSkill existing) &&
                    (existing.Mastered || !learned))
                    continue;

#if PAL3
                int uses = record[magicUses + i];
#elif PAL3A
                int uses = BinaryPrimitives.ReadUInt16LittleEndian(record[(magicUses + i * 2)..]);
#endif
                int level = record[magicLevel + i] + 1;
                if (level > 4)
                    throw new InvalidDataException($"Invalid original spell proficiency for {id}.");
                if (learned)
                    progress.SkillUses[id] = uses;
                progress.BattleSkills[id] = new BattleSkill
                {
                    Id = id,
                    Uses = uses,
                    Level = level,
                    Mastered = learned,
                    NativeMagicGroup = i / MagicPerGroup,
                    NativeMagicSlot = i % MagicPerGroup,
                };
            }
        }

#if PAL3A
        internal static SavedSceneFog ReadFog(ReadOnlySpan<byte> data)
        {
            // 162 stores BGR, 139 stores RGB. Convert the normalized floats back to command units.
            int mode = Int32(data, 0);
            // Commands 139 and 162 leave gbFogParam.mode untouched, even
            // when 162 disables fog. Keep the defined non-linear modes while
            // inactive without treating unknown inactive values as an import upgrade.
            int falloff = Int32(data, 0x14);
            if (mode != 1 && falloff is not (1 or 2))
                falloff = 0;
            if (mode == 0)
                return new SavedSceneFog { NativeFalloff = falloff };
            if (mode is not (1 or 2))
                throw new InvalidDataException("Unsupported original scene fog mode.");
            // PAL3A copies all 13 DWORDs of gbFogParam. The plane is stale
            // in distance mode. Command 139 writes (0, 1, 0, height) and end=100,
            // but gbengine.dll at 0x1001577F uses the saved coefficients and end.
            float end = Float32(data, 0x1C);
            GameBoxVector3? normal = null;
            if (mode == 2)
            {
                // Older slots already render a horizontal plane over 100 units.
                // Keep their representation so reimporting a default ARC is a
                // duplicate. Vector equality uses a tolerance, which would also
                // discard a small but nonzero component of a tilted plane.
                var plane = Position(data, 0x24);
                if (plane is not { X: 0f, Y: 0f or 1f, Z: 0f })
                    normal = plane;
                if (!float.IsFinite(end) || end <= 0f || end == ScenePlaneFog.DefaultEnd)
                    end = 0f;
            }

            return new SavedSceneFog
            {
                Mode = mode,
                NativeFalloff = falloff,
                PlaneNormal = normal,
                Red = SavedSceneFog.Channel(Float32(data, mode == 2 ? 4 : 12) * 255f),
                Green = SavedSceneFog.Channel(Float32(data, 8) * 255f),
                Blue = SavedSceneFog.Channel(Float32(data, mode == 2 ? 12 : 4) * 255f),
                Alpha = mode == 1 ? SavedSceneFog.Channel(Float32(data, 16) * 255f) : 255f,
                Start = mode == 1 ? Float32(data, 0x18) : 0f,
                End = end,
                Intensity = mode == 1 ? Float32(data, 0x20) : 0f,
                Height = mode == 2 ? Float32(data, 0x30) : 0f,
            };
        }

        internal static void ReadTasks(ReadOnlySpan<byte> data, GameSaveSnapshot save,
            Core.DataReader.Txt.TaskDefinitionFile definitions)
        {
            const int size = 0x8C;
            int count = ReadCount(ref data, size);
            var order = new string[count];
            var opened = new List<string>();
            var completed = new List<string>();
            for (int i = 0; i < count; i++, data = data[size..])
            {
                // +4 indexes the task.txt definition table. Its tname IDs are not contiguous.
                int index = Int32(data, 4);
                if ((uint)index >= (uint)definitions.Tasks.Length)
                    throw new InvalidDataException("Invalid original task definition index.");
                var task = definitions.Tasks[index];
                if (task.Type != Int32(data, 0).ToString(CultureInfo.InvariantCulture))
                    throw new InvalidDataException("Original task type does not match task.txt.");
                order[i] = task.Id;
                (data[8] == 0 ? opened : completed).Add(task.Id);
            }
            save.TaskOrder = order;
            save.OpenedTasks = opened.ToArray();
            save.CompletedTasks = completed.ToArray();

            // PAL3A stores TASK/SEEK, the five main actors' scale factors and 32 reserved bytes.
            // A short legacy fixture may omit the entire tail. Preserve the old story fallback then.
            if (data.IsEmpty)
                return;
            if (data.Length < 4 + ActorCount * sizeof(float))
                throw new InvalidDataException("Truncated original task and scale data.");
            // SEEK indexes the original table, including completed entries, before menu sorting.
            int seek = Int32(data, 0);
            save.NativeTaskSeek = seek;
            if (seek >= 0 && seek < count)
                save.SelectedTaskId = order[seek];
            for (int actor = 0; actor < ActorCount; actor++)
            {
                float scale = Float32(data, 4 + actor * sizeof(float));
                save.Actors[actor].Scale = scale is > 0f and <= float.MaxValue ? scale : 1f;
            }
        }
#endif

#if PAL3
        internal static GameSystems.Special.PawnshopState ReadOriginalPawnshop(ReadOnlySpan<byte> data)
        {
            var state = new GameSystems.Special.PawnshopState { Investment = Int32(data, 0) };
            // PAL3 MSVC layout: LevelInfo 0xDC, FightItem 0x320, _Prop_Info 0x328.
            const int stockStart = 0xE8, recordSize = 0x328, tail = stockStart + 4 * 50 * recordSize;
            if (data.Length < tail + 32)
                return state;
            state.LastDividend = Int32(data, 4);
            state.Period = Int32(data, tail + 16);
            state.Accrual = Int32(data, tail + 20);
            state.Unhock = Int32(data, tail + 24);
            state.Manage = Int32(data, tail + 28);
            for (int mode = 0; mode < 4; mode++)
            {
                int count = Int32(data, tail + mode * 4);
                if (count is < 0 or > 50)
                    throw new InvalidDataException("Invalid original pawnshop stock count.");
                if (count == 0)
                    continue;
                var stock = state.Stock[mode] = new List<int>();
                var purchased = state.Purchased[mode] = new HashSet<int>();
                var visible = state.Visible[mode] = new List<int>();
                for (int index = 0; index < count; index++)
                {
                    int offset = stockStart + (mode * 50 + index) * recordSize;
                    int id = Int32(data, offset);
                    // Native saves can retain a count beyond the copied stock
                    // rows after a level change. ID zero is an empty row.
                    if (id == 0 || !GameSystems.Special.PawnshopManager.IsAllowedStock(id))
                        continue;
                    stock.Add(id);
                    if (data[offset + 0x320] != 0)
                        purchased.Add(id);
                    else if (data[offset + 0x321] != 0)
                        visible.Add(id);
                }
            }
            if (!state.IsValid())
                throw new InvalidDataException("Invalid original pawnshop state.");
            return state;
        }
#endif

#if PAL3
        internal static int ReadOriginalTitleMiniGames(ReadOnlySpan<byte> data)
        {
            if (data.Length < 0x4C)
                throw new InvalidDataException("Truncated original minigame flags.");
            return (data[0x49] != 0 ? 1 : 0) | (data[0x4A] != 0 ? 2 : 0) | (data[0x4B] != 0 ? 4 : 0);
        }
#endif

        internal static List<SavedBattlePlayerMemory> ReadOriginalBattlePlayerMemory(ReadOnlySpan<byte> data)
        {
            const int playerSize = 0x34;
            var players = new List<SavedBattlePlayerMemory>();
            // The native player set reserves 11 records of 0x34 bytes. Only
            // the first five belong to party members. Check the full array
            // before reading any page or repeat command from a partial archive.
            if (data.Length < PlayerMemoryOffset + 11 * playerSize)
                return players;
            for (int identity = 0; identity < 5; identity++)
            {
                int offset = PlayerMemoryOffset + identity * playerSize;
                var player = new SavedBattlePlayerMemory { ActorIdentity = identity };
                player.NativeItemPage = Int32(data, offset + 0x30);
                int page = Int32(data, offset + 0x2C);
                // Native combat order: water/fire/thunder/wind/earth/double.
                // This matches BattleMagicSlots.Group, not the five-spirit enum.
                if (page is >= 0 and <= 5)
                    player.MagicPage = page;
                if (data[offset + 0x28] == 1 && Int32(data, offset + 8) == identity)
                {
                    int kind = Int32(data, offset);
                    var command = new global::Pal3.Battle.BattleRepeatCommand
                    {
                        ActorIdentity = identity,
                        Kind = kind,
                        AbilityId = kind is 0x104 or 0x105 or 0x106 or 0x10f ? Int32(data, offset + 4) : 0,
                    };
                    if (command.IsValid() && (kind != 0x10f || GameSaveSnapshot.CurrentGame == "PAL3A"))
                        player.SetRepeat(command);
                }
                // SetNewRole makes the next battle choose targets again. The
                // previous battle's target indices and mask are transient.
                // AbilityRows is only supplied by the remake's optional extension.
                if (player.MagicPage.HasValue || player.Repeat != null || player.NativeItemPage != 0)
                    players.Add(player);
            }
            return players;
        }

        private static void ReadMisc(ReadOnlySpan<byte> data, GameSaveSnapshot save)
        {
            for (int index = 0; index < WorldMapConstants.WorldMapRegions.Length; index++)
            {
                int status = data[MapOffset + index];
                if (status != 0)
                    save.MapRegions.Add(index, status);
            }
            if (data.Length >= BattleCountOffset + sizeof(uint))
                save.Battle.BattleCount = BinaryPrimitives.ReadUInt32LittleEndian(data[BattleCountOffset..]);
            save.Battle.PlayerMemory = ReadOriginalBattlePlayerMemory(data);
#if PAL3
            // WishPool.flower lives beside the donation total. It controls
            // other floors until the M16/4 master is created or operated.
            save.NativeDivineTreeFlowersOpen = data[8] != 0;
            save.TitleMiniGames = ReadOriginalTitleMiniGames(data);
            save.Challenge = new GameSystems.Special.SceneChallengeState { WolfWins = BinaryPrimitives.ReadUInt32LittleEndian(data[0x80..]) };
            if (data.Length > 0x27970 && data[0x27970] != 0)
                save.Variables[GameSystems.MiniGames.AppraisalsMiniGame.StartedVariable] = 1;
            save.Special = new GameSystems.Special.SpecialGameplayState
            {
                StarForest = save.Special?.StarForest ?? new GameSystems.Special.StarForestState(),
                WishPoolMoney = Math.Clamp(Int32(data, 4), 0, 5099),
                WishPoolRewardClaimed = Int32(data, 4) >= 5000,
                SwordPurifyingEnabled = Int32(data, 0x4C) != 0,
                SwordSkillEnabled = data[0x20] != 0,
                JusticeBookEnabled = Int32(data, 0x50) != 0,
            };
            for (int elementIndex = 0; elementIndex < 5; elementIndex++)
            {
                int sides = (data[0x0C + elementIndex] != 0 ? 1 : 0) | (data[0x11 + elementIndex] != 0 ? 2 : 0);
                save.Special.RestoreSwordElement(elementIndex, sides, data[0x16 + elementIndex] != 0);
            }
            for (int actor = 0; actor < 5; actor++)
            {
                for (int recipe = 0; recipe < 8; recipe++)
                {
                    int product = GameSystems.Special.CraftingRules.MedicineIds[recipe];
                    float rate = Float32(data, 0x84 + (recipe * 5 + actor) * 4);
                    if (!(rate is >= 0f and <= 1f))
                        throw new InvalidDataException("Invalid original medicine success rate.");

                    if (data[0x21 + actor * 8 + recipe] != 0)
                    {
                        if (!save.Special.Compose.TryGetValue(actor, out var learned))
                            save.Special.Compose[actor] = learned = new Dictionary<int, int>();
                        int basis = GameSystems.Special.CraftingRules.SuccessChance(actor, product, 0);
                        learned[product] = Math.Clamp((int)MathF.Round(rate * 100) - basis, 0, 100);
                    }
                    save.Special.SetMedicineRate(actor, product, rate);
                }
            }
            if (data.Length >= 0x134)
                save.Pawnshop = ReadOriginalPawnshop(data[0x128..]);
            save.Battle.MagicSword.PurificationCount = Int32(data, 0x1C);
            save.Battle.MagicSword.AttackBonus = Int32(data, 0x54);
            // SwordUI::m_PurgeNum uses UI order (Water, Fire, Thunder, Wind, Earth, None),
            // matching m_isPurged/m_isAllPurged and BattleSwordPurificationElement.
            int element = Int32(data, 0x124);
            if (element is < (int)global::Pal3.Battle.BattleSwordPurificationElement.Water or > (int)global::Pal3.Battle.BattleSwordPurificationElement.None)
                throw new InvalidDataException($"Invalid original magic sword element {element}.");
            save.Battle.MagicSword.SelectedElement = (global::Pal3.Battle.BattleSwordPurificationElement)element;
#elif PAL3A
            int nativeThreePhaseCycle = Int32(data, ActiveThreePhaseCycleOffset);
            if (nativeThreePhaseCycle is < -1 or > 3)
                throw new InvalidDataException("Unsupported original three-phase cycle.");
            save.NativeThreePhaseCycle = nativeThreePhaseCycle;
            save.NativeWater53Count = Int32(data, NativeWater53CountOffset);
            // Preserve the original bytes without padding or consuming map data.
            int sceneSize = data.Length == MinimumMiscSize ? NativeEarthOrbState.ShortSize : NativeEarthOrbState.FullSize;
            save.NativeSceneData = data.Slice(SceneDataOffset, sceneSize).ToArray();
            save.Titles = ReadOriginalTitleProgress(data);
            save.CombatFlags = (data[0x2D] != 0 ? 1 : 0) | (data[0x2C] != 0 ? 2 : 0);
            save.Battle.SpiritWheelUseCount = Int32(data, 0x280);
            // Native order puts Thunder before Wind, while the battle state uses GDB element order.
            int[] nativeChargeOffsets = { 0x30, 0x34, 0x3C, 0x38, 0x40 };
            for (int element = 0; element < nativeChargeOffsets.Length; element++)
                save.Battle.SpiritCharges[element] = Int32(data, nativeChargeOffsets[element]);
#endif
        }

#if PAL3A
        internal static GameSystems.Special.TitleAchievementProgress ReadOriginalTitleProgress(ReadOnlySpan<byte> data) =>
            ReadOriginalTitleProgress(data, data.Length == MinimumMiscSize ? MinimumMiscSize : NativeMiscSize);

        private static GameSystems.Special.TitleAchievementProgress ReadOriginalTitleProgress(ReadOnlySpan<byte> data, int minimumLength)
        {
            if (data.Length < minimumLength)
                throw new InvalidDataException("Truncated original title or fixed miscellaneous state.");

            ReadOnlySpan<byte> extra = data.Slice(TitleExtraOffset, 0x80);
            var result = new GameSystems.Special.TitleAchievementProgress
            {
                MainFlags = BinaryPrimitives.ReadUInt64LittleEndian(extra),
                CombinedAttackFlags = BinaryPrimitives.ReadUInt32LittleEndian(extra[8..]),
                LatestTitleIndex = Int32(extra, 0x7C),
                GoldenStatue = data[0x284],
            };
            for (int i = 0; i < result.Counters.Length; i++)
                result.Counters[i] = Int32(extra, 0xC + i * 4);
            if (!result.IsValid())
                throw new InvalidDataException("Invalid original latest title index.");
            return result;
        }
#endif

        private static SavedSceneActor ReadPetPose(ReadOnlySpan<byte> data, Tilemap map, int layers, int mode)
        {
            // Both games restore the flying pose even while hidden, then reapply the mode.
            // The native pet record leaves the script field uninitialized.
            var pet = ReadPose(data[..ActorPoseSize], map, layers, flying: true);
            pet.Active = mode != 0;
            pet.Script = null;
            return pet;
        }

        private static SavedSceneActor ReadPose(ReadOnlySpan<byte> data, Tilemap map, int layers, bool flying = false)
        {
            var actor = new SavedSceneActor { Active = data[0] != 0 };
            int layer = data[0x10];
            Vector3 position = Position(data, 4).ToUnityPosition();
            if (!flying && layer < layers && map.TryGetTile(position, layer, out NavTile tile))
                position.y = tile.GameBoxYPosition.ToUnityYPosition();

            actor.Layer = layer < layers || (flying && layer == 1) ? layer : null;
            actor.X = position.x;
            actor.Y = position.y;
            actor.Z = position.z;
            actor.Facing = -Float32(data, 0x14);
            actor.Script = Int32(data, 0x18);
            return actor;
        }

        private static void ReadCurrentNpcs(ReadOnlySpan<byte> data, ScnFile scene, Tilemap map,
            int layers, GameSaveSnapshot save)
        {
            int count = ReadCount(ref data, ActorPoseSize);
            if (count != scene.NpcInfos.Length || data.Length != count * ActorPoseSize)
                throw new InvalidDataException("Original save NPC table differs from the installed scene.");

            for (int i = 0; i < count; i++, data = data[ActorPoseSize..])
            {
                ScnNpcInfo npc = scene.NpcInfos[i];
                // Records follow SCN order. HOLD restores activation only, so stale
                // pose bytes must not override its authored coordinates or script.
                // TryAdd also preserves the player poses read from the locale block.
                save.Actors.TryAdd(npc.Id, npc.InitBehaviour == ActorBehaviourType.Hold
                    ? new SavedSceneActor { Active = data[0] != 0 }
                    : ReadPose(data[..ActorPoseSize], map, layers));
            }
        }

        internal static void ReadScenes(ReadOnlySpan<byte> data, GameResourceProvider resources, GameSaveSnapshot save)
        {
            ReadSceneBatch(data, resources, save, new SceneHistory(), null);
        }

        private sealed class SceneHistory
        {
            internal int Remaining = -1;
            internal readonly Dictionary<(string, string, int), SavedSceneObject> Objects = new();
            internal readonly NativeArchiveQuerySnapshot Queries = new() { MissingScenesKnownAbsent = true };
            internal readonly Dictionary<(string, string, int), SavedSceneMonster> Monsters = new();
        }

        private static int ReadSceneBatch(ReadOnlySpan<byte> data, GameResourceProvider resources, GameSaveSnapshot save,
            SceneHistory history, System.Diagnostics.Stopwatch budget)
        {
            int length = data.Length;
            if (history.Remaining < 0)
                history.Remaining = ReadCount(ref data, SceneInfoSize + 8);
            var objects = history.Objects;
            var queryArchive = history.Queries;
            var monsters = history.Monsters;
            while (history.Remaining > 0)
            {
                string city = ResourceName(data[..32]);
                string room = ResourceName(data.Slice(32, 32));
                data = data[SceneInfoSize..];
                int objectCount = ReadCount(ref data, SceneObjectSize);
                var queryScene = new NativeArchiveQueryScene { City = city, Room = room };
                queryArchive.Scenes.Add(queryScene);
                string path = FileConstants.GetScnFileVirtualPath(city, room);
                ScnFile scene = resources.FileExists(path) ? ReadScene(resources, city, room) : null;

                int activeThreePhaseCycle = -1;
#if PAL3
                var lifted = new Dictionary<int, (int Height, byte? Layer)>();
#endif
                for (int j = 0; j < objectCount; j++, data = data[SceneObjectSize..])
                {
                    ReadOnlySpan<byte> record = data[..SceneObjectSize];
                    // Archive queries use the original record stream even if
                    // modern typed restoration rejects it or has no SCN.
                    byte type = record[0x48];
#if PAL3A
                    NativeSceneObjectRecord waterRecord = type == 53 ? ReadNativeWaterRecord(record, resources) : null;
#endif
                    queryScene.Records.Add(new NativeArchiveQueryRecord
                    {
                        Id = record[0],
                        Type = type,
                        Switch = record[3],
#if PAL3
                        // P ArcSceneObject is Info+Sub, with no A extra12 or
                        // A163 consumer. Preserve switch/presence regardless.
                        SubState = null,
#elif PAL3A
                        SubState = type is 26 or 41 ||
                            NativeArchiveQueryNames.Matches(city, "y01") && NativeArchiveQueryNames.Matches(room, "1")
                            ? record[0x284] : (byte?)null,
                        // Keep every record before the initial CG retain57/58 reconstruction.
                        ObjectInfo = type != 53 && NativeArchiveQueryNames.Matches(city, "y01") &&
                            NativeArchiveQueryNames.Matches(room, "1")
                            ? resources.DecodeNativeObjectInfo(record) : null,
                        RuntimeRecord = waterRecord,
#endif
                    });
                    if (scene == null)
                        continue;
                    int id = record[0];
                    int index = Array.FindLastIndex(scene.ObjectInfos, info => info.Id == id);
                    if (index < 0)
                        continue;
                    ScnObjectInfo info = scene.ObjectInfos[index];
                    SceneObjectStateOverride state;
#if PAL3A
                    if (waterRecord != null && (int)info.Type == 53)
                        state = waterRecord.ToWaterOverride();
                    else
#endif
                        state = ReadObject(record, info, scene.SceneInfo, resources, activeThreePhaseCycle);
                    if (save.OriginalArchiveSha256 != null && info.Type == SceneObjectType.PedalSwitch &&
                        type == (byte)info.Type && record[2] == 0 && state?.GameBoxPosition == info.GameBoxPosition)
                        save.OriginalImportRevision = Math.Max(save.OriginalImportRevision, PedalImportRevision);
                    if (save.OriginalArchiveSha256 != null && state?.RewardCollected == true)
                        save.OriginalImportRevision = Math.Max(save.OriginalImportRevision, ImportRevision);
#if PAL3
                    // ResolveLegacyRareChest cannot infer completion from a
                    // hidden old row carrying an explicit 85, even if 85 set
                    // the box back to its authored visibility.
                    if (save.OriginalArchiveSha256 != null && state?.RareChestCompleted is bool opened &&
                        (!opened || state.IsActivated.HasValue || state.ScriptActivated.HasValue))
                        save.OriginalImportRevision = IndependentStateImportRevision;
#elif PAL3A
                    if (save.OriginalArchiveSha256 != null && info.Type == SceneObjectType.Shakeable &&
                        state?.ScriptMovementSpecialState != null)
                        save.OriginalImportRevision = Math.Max(save.OriginalImportRevision, ShakeImportRevision);
#endif
                    if (save.OriginalArchiveSha256 != null && info.Type == SceneObjectType.MovableCarrier &&
                        type == (byte)info.Type)
                    {
                        if (state?.ScriptMoved != null || state?.NativeCarrierAtEnd != null)
                            save.OriginalImportRevision = Math.Max(save.OriginalImportRevision, CarrierImportRevision);
                        else if (!(state?.GameBoxPosition ?? info.GameBoxPosition).Equals(Position(record, 0x28)))
                            save.OriginalImportRevision = Math.Max(save.OriginalImportRevision, MechanismImportRevision);
                    }
                    if (state != null)
                        objects[(city, room, info.Id)] = new SavedSceneObject { City = city, Scene = room, Id = info.Id, State = state };
#if PAL3
                    if (info.Type == SceneObjectType.LiftingPlatform && state?.SwitchState == 1 && info.Parameters[2] != 0)
                    {
                        // The original moves attached objects at load time without updating their archived position.
                        byte layer = record[0x4A];
                        if (info.Parameters[1] != 0)
                            layer = 1;
                        lifted[info.Parameters[2]] = (info.Parameters[0], layer == byte.MaxValue ? null : layer);
                    }
#endif
                }

#if PAL3
                foreach (var entry in lifted)
                {
                    int index = Array.FindLastIndex(scene.ObjectInfos, info => info.Id == entry.Key);
                    if (index < 0)
                        continue;
                    var key = (city, room, entry.Key);
                    if (!objects.TryGetValue(key, out SavedSceneObject attached))
                    {
                        attached = new SavedSceneObject { City = city, Scene = room, Id = entry.Key };
                        objects.Add(key, attached);
                    }
                    GameBoxVector3 position = attached.State.GameBoxPosition ?? scene.ObjectInfos[index].GameBoxPosition;
                    position.Y = entry.Value.Height;
                    attached.State.GameBoxPosition = position;
                    attached.State.LayerIndex = entry.Value.Layer;
                }
#endif

                int monsterCount = ReadCount(ref data, 2);
                for (int j = 0; j < monsterCount; j++, data = data[2..])
                {
                    int id = data[0];
                    bool active = data[1] != 0;
                    if (scene != null && Array.Exists(scene.NpcInfos, npc => npc.Id == id &&
                            npc.Type == ActorType.CombatNpc && npc.MonsterCanRespawn == 0 &&
                            active != (npc.InitActive != 0)))
                    {
                        monsters[(city, room, id)] = new SavedSceneMonster
                        {
                            City = city,
                            Scene = room,
                            Id = id,
                            Active = active,
                        };
                    }
                }
                history.Remaining--;
                if (history.Remaining > 0 && budget?.ElapsedMilliseconds >= 4)
                    return length - data.Length;
            }

            if (!data.IsEmpty)
                throw new InvalidDataException("Unexpected data in original scene history.");
            save.NativeArchiveQueries = queryArchive;
#if PAL3
            // The global flag can differ from the last archived master switch.
            // Preserve that difference without inventing a visit to M16/4.
            if (save.NativeDivineTreeFlowersOpen is { } open)
            {
                objects.TryGetValue(SceneStateManager.DivineTreeMaster, out var master);
                if (open == (master?.State.SwitchState != 1))
                    save.NativeDivineTreeFlowersOpen = null;
                else if (save.OriginalArchiveSha256 != null)
                    save.OriginalImportRevision = Math.Max(save.OriginalImportRevision, MechanismImportRevision);
            }
#endif
            save.World.AddRange(objects.Values);
            save.Monsters.AddRange(monsters.Values);
            return length;
        }

#if PAL3A
        private static NativeSceneObjectRecord ReadNativeWaterRecord(ReadOnlySpan<byte> data, GameResourceProvider resources)
        {
            var record = new NativeSceneObjectRecord
            {
                Info = resources.DecodeNativeObjectInfo(data),
                InteractionCount = Int32(data, 0x25C),
                InteractionState = Int32(data, 0x260),
                AnimationCompleted = data[0x264],
                SubObject = data.Slice(0x268, 36).ToArray(),
            };
            if (!record.IsValid() || (int)record.Info.Type != 53)
                throw new InvalidDataException("Invalid original native water record.");
            return record;
        }
#endif

        private static SceneObjectStateOverride ReadObject(ReadOnlySpan<byte> data, ScnObjectInfo info,
            ScnSceneInfo scene, GameResourceProvider resources, int activeThreePhaseCycle)
        {
            // A modded data set may have reused an object ID for a different object.
            if (data[0x48] != (byte)info.Type)
                return null;
            if (info.Type == SceneObjectType.StaticOrAnimated)
                return ReadNativeType17Object(data, info);
#if PAL3
            // SceneObj::OnLoad rejects these records before copying any saved fields.
            if ((info.Type == SceneObjectType.Pushable && !PushableObject.CanRestorePosition(info, scene)) ||
                (info.Type == SceneObjectType.Switch && info.Parameters[2] == 2))
                return null;
#elif PAL3A
            if ((int)info.Type == 25 && info.GetParameterValue(0) <= 0f)
                return null; // Native OnLoad rejects the entire record before copying Info.
#endif
            var state = new SceneObjectStateOverride();
#if PAL3A
            if ((int)info.Type == 53)
                return ReadNativeWaterRecord(data, resources).ToWaterOverride();
            if (info.Type is SceneObjectType.RareChest or SceneObjectType.Chest)
            {
                var child = new NativeChestObjectRecord
                {
                    Info = resources.DecodeNativeObjectInfo(data),
                    InteractionCount = Int32(data, 0x25c),
                    InteractionState = Int32(data, 0x260),
                    AnimationCompleted = data[0x264],
                    SubPosition = Position(data, 0x26c),
                    SubVelocity = Position(data, 0x278),
                    SubState = data[0x284],
                    SubBoxState = data[0x285],
                    SubTime = Float32(data, 0x288),
                };
                if (!child.IsValid())
                    throw new InvalidDataException("Invalid original native chest record.");
                state.NativeChestRecord = child;
                state.ChestState = child.SubState;
                state.ApplyNativeInfo(child.Info);
            }
#endif
            // A script may reapply the authored active state. PAL3 still
            // consults the independent DWORD when publishing the next archive.
#if PAL3
            uint scriptActivated = BinaryPrimitives.ReadUInt32LittleEndian(data[0x194..]);
#elif PAL3A
            uint scriptActivated = BinaryPrimitives.ReadUInt32LittleEndian(data[0x1A0..]);
#endif
            if (scriptActivated != info.ScriptActivated)
                state.ScriptActivated = scriptActivated;
            bool active = data[1] != 0;
            if (active != (info.InitActive != 0))
                state.IsActivated = active;
            if (data[2] != info.Times)
                state.TimesCount = data[2];
            if (data[3] != info.SwitchState)
                state.SwitchState = data[3];
            if (data[0x4A] != byte.MaxValue && data[0x4A] != info.LayerIndex)
                state.LayerIndex = data[0x4A];
            GameBoxVector3 position = Position(data, 0x28);
            if (info.Type == SceneObjectType.MovableCarrier)
                position = RestoreCarrierPosition(data, info, state, position);
            // A missing position on a spent pedal means a legacy count-only save.
            // Preserve even a coincident native position to avoid lowering it again.
            if (!position.Equals(info.GameBoxPosition) || (info.Type == SceneObjectType.PedalSwitch && data[2] == 0))
                state.GameBoxPosition = position;
            bool readsNativeMovement = NativeScriptObjectRestore.Supports(info);
#if PAL3A
            if (SceneObjectStateOverride.HasInteractionCounter(info.Type))
            {
                state.InteractionCount = Int32(data, 0x25C);
                state.InteractionState = Int32(data, 0x260);
                if (info.Type == SceneObjectType.Teapot)
                    state.GameBoxZRotation = Float32(data, 0x190);
                if (SceneObjectStateOverride.HasInteractionAnimation(info))
                    state.InteractionAnimationCompleted = data[0x264] != 0;
            }
            // A type 1 contact latches SubObj.state before the animation ends.
            // Store only deviations from the legacy pose fallback so ordinary
            // completed and untouched archives still deduplicate unchanged.
            if (info.Type == SceneObjectType.Shakeable)
            {
                bool completed = state.InteractionAnimationCompleted ?? data[3] == 1;
                if (data[SceneObjectSize - 8] != (completed ? 1 : 0))
                    state.ScriptMovementSpecialState = data[SceneObjectSize - 8];
            }
            bool statefulDoor = info.Type == SceneObjectType.Door && info.GetParameterValue(1) != 0f;
            if (statefulDoor)
            {
                // The independent model-state block precedes SubObj. These are
                // not Info.switch, the platform state, or the padding bytes.
                state.DoorInteractionCount = Int32(data, 0x25C);
                state.DoorInteractionState = Int32(data, 0x260);
                state.InteractionAnimationCompleted = data[0x264] != 0;
                state.DoorSubState = data[SceneObjectSize - 8];
                state.DoorNonBlocking = data[0x25] != 0;
                readsNativeMovement = true;
            }
            if (info.Type == SceneObjectType.RoadElevatorOrBlocker)
            {
                bool completed = data[0x264] != 0;
                if (completed && !info.Name.EndsWith(".cvd", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Unsupported completed original road model.");
                state.RoadMechanismInteractionCount = Int32(data, 0x25C);
                state.RoadInteractionState = Int32(data, 0x260);
                state.InteractionAnimationCompleted = completed;
                state.RoadNonBlocking = data[0x25] != 0;
                state.ScriptMovementSpecialState = data[SceneObjectSize - 8];
                readsNativeMovement = true;
            }
            if (info.Type is SceneObjectType.ThreePhaseBridge or SceneObjectType.ThreePhaseSwitch)
            {
                ReadNativeThreePhaseObject(data, info, state);
                readsNativeMovement = true;
            }
#endif
            if (readsNativeMovement)
            {
                state.ScriptMovementRecordEligible = true; // This is an actual native archive record.
                state.ScriptMoved = BinaryPrimitives.ReadUInt32LittleEndian(data[ScriptMovedOffset..]);
#if PAL3A
                if (info.Type == SceneObjectType.LiftingPlatform)
                {
                    state.ScriptMovementSpecialState = data[SceneObjectSize - 8];
                    state.LiftingPlatformNonBlocking = data[0x25] != 0;
                }
#endif
            }
            float rotation = Float32(data, 0x34);
            if (rotation != info.GameBoxYRotation)
                state.GameBoxYRotation = rotation;

            // Original archives serialize mechanism state separately from object properties.
            byte mechanismState = data[SceneObjectSize - 8];
            // Type 24 also uses state 1 while a pickup script is running.
            // Only the hidden, post-reward form is a completed pickup.
            if (info.Type == SceneObjectType.Collectable && !active && mechanismState == 1)
                state.RewardCollected = true;
#if PAL3
            // Restoring a mechanism's base position must not hide invalid archive coordinates.
            if (info.Type is SceneObjectType.GravitySwitch or SceneObjectType.Pushable &&
                (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z)))
                throw new InvalidDataException("Invalid original mechanism position.");
            if (info.Type == SceneObjectType.RareChest)
            {
                byte failures = data[SceneObjectSize - 7];
                if (failures > 3)
                    throw new InvalidDataException("Invalid rare chest failure count.");
                state.RareChestFailures = failures;
                // PAL3 type 26 stays visible at the last CVD frame. SubObj.state
                // locks the reward independently of Info.active and boxstate.
                // Explicit false distinguishes a hidden unopened chest from old imports.
                if (mechanismState == 1 || !active)
                    state.RareChestCompleted = mechanismState == 1;
            }

            switch (info.Type)
            {
                case SceneObjectType.Chest when mechanismState == 2:
                    // OnLoad holds the last frame and clears the footprint.
                    // Keep Info.active independent, even for a reactivated box.
                    state.RewardCollected = true;
                    break;
                case SceneObjectType.LiftingPlatform when mechanismState == 2:
                    state.SwitchState = 1;
                    break;
                case SceneObjectType.SuspensionBridge when mechanismState == 1:
                case SceneObjectType.FallableObstacle when mechanismState == 2:
                    state.TimesCount = 0;
                    break;
                case SceneObjectType.GravitySwitch when mechanismState == 3:
                    // Completed native plates retain Times and already sit below the floor.
                    // GravitySwitchObject.Activate lowers a spent plate from its resting height.
                    state.TimesCount = 0;
                    position.Y = info.GameBoxPosition.Y;
                    state.GameBoxPosition = position;
                    break;
                case SceneObjectType.ElevatorDoor when mechanismState == 3 &&
                    info.Name.EndsWith(".pol", StringComparison.OrdinalIgnoreCase):
                    PolFile door = resources.GetGameResourceFile<PolFile>(ObjectModelPath(scene, info.Name));
                    if (ElevatorDoorObject.GetOpenTravelInGameBoxUnits(door) is { } travel)
                    {
                        position.Y -= travel;
                        state.GameBoxPosition = position;
                    }
                    break;
                case SceneObjectType.Pushable when info.Parameters[0] == 2:
                    // Native side 1 opens the first door, reached by pushing backwards.
                    int direction = data[SceneObjectSize - 7] switch
                    {
                        1 => -1,
                        2 => 1,
                        _ => 0
                    };
                    state.BidirectionalPushableObjectState = direction;
                    if (direction != 0 && info.Name.EndsWith(".pol", StringComparison.OrdinalIgnoreCase))
                    {
                        string path = ObjectModelPath(scene, info.Name);
                        if (resources.FileExists(path))
                        {
                            var model = resources.GetGameResourceFile<PolFile>(path);
                            state.GameBoxPosition = PushableObject.GetBidirectionalEndpoint(info, rotation, direction, model)
                                ?? state.GameBoxPosition;
                        }
                    }
                    break;
            }
#endif
            return state == new SceneObjectStateOverride() ? null : state;
        }

#if PAL3
        private static string ObjectModelPath(ScnSceneInfo scene, string name) =>
            name.StartsWith('_')
                ? FileConstants.GetGameObjectModelFileVirtualPath(scene, name)
                : FileConstants.GetGameObjectModelFileVirtualPath(name);
#endif

        private static GameBoxVector3 RestoreCarrierPosition(ReadOnlySpan<byte> data, ScnObjectInfo info,
            SceneObjectStateOverride state, GameBoxVector3 position)
        {
            // SceneObj::OnLoad first handles type 5, then applies the full
            // bScriptMoved DWORD. Scripted Info.pos wins even at stop 3.
            uint moved = BinaryPrimitives.ReadUInt32LittleEndian(data[ScriptMovedOffset..]);
            if (moved != 0)
            {
                state.ScriptMoved = moved;
                state.ScriptMovementRecordEligible = true;
            }

            // Mode 1 has intermediate stops and always uses the recorded pose.
            if (info.GetParameterValue(0) == 1f)
                return position;

            byte stop = data[SceneObjectSize - 8];
            int count = info.Path.NumberOfWaypoints;
            var points = info.Path.GameBoxWaypoints;
            if (stop == 3)
            {
                // The SCN array has unused slots beyond NumberOfWaypoints.
                if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z) ||
                    count <= 0 || points == null || count > points.Length)
                    throw new InvalidDataException("Invalid original carrier position or path.");
                if (moved == 0)
                    return points[count - 1];
            }

            // The next trip uses SubObj.state, even if scripts placed the
            // carrier closer to the opposite stop. Ordinary slots can still
            // infer direction from their position as earlier v2 saves did.
            if (stop is 0 or 3 && moved != 0)
                state.NativeCarrierAtEnd = stop == 3;
            else if (stop == 0 && count > 0 && points != null && count <= points.Length &&
                GameBoxVector3.SqrtMagnitude(position - points[0]) >= GameBoxVector3.SqrtMagnitude(position - points[count - 1]))
                state.NativeCarrierAtEnd = false;
            return position;
        }

        private static SceneObjectStateOverride ReadNativeType17Object(ReadOnlySpan<byte> data, ScnObjectInfo info)
        {
            // Native OnLoad copies Info parameters. The supported resources do
            // not mutate these fields at runtime; do not silently substitute a
            // different SCN's parameter values when importing a modified archive.
            for (int parameter = 0; parameter < 6; parameter++)
            {
#if PAL3
                if (Int32(data, 0x4C + parameter * 4) != info.Parameters[parameter])
#elif PAL3A
                if (Float32(data, 0x4C + parameter * 4) != info.GetParameterValue(parameter))
#endif
                    throw new InvalidDataException("Original type17 parameters differ from the installed scene resources.");
            }
#if PAL3
            const int subObject = 0x26C;
            const int activeFlag = 0x194;
            const int movedFlag = 0x198;
            const int xRotation = 0x184;
#elif PAL3A
            const int subObject = 0x268;
            const int activeFlag = 0x1A0;
            const int movedFlag = 0x1A4;
            const int xRotation = 0x18C;
#endif
            var record = new NativeType17ObjectRecord
            {
                NonBlocking = data[0x25],
                SubPosition = Position(data, subObject + 4),
                SubVelocity = Position(data, subObject + 0x10),
                SubState = data[subObject + 0x1C],
                SubBoxState = data[subObject + 0x1D],
                SubTime = Float32(data, subObject + 0x20),
#if PAL3A
                // Archive restores this independent model block before Info/Sub.
                InteractionCount = Int32(data, 0x25C),
                InteractionState = Int32(data, 0x260),
                AnimationCompleted = data[0x264],
#endif
            };
            var state = new SceneObjectStateOverride
            {
                NativeType17Record = record,
                IsActivated = data[1] != 0,
                SwitchState = data[3],
                TimesCount = data[2],
                LayerIndex = data[0x4A],
                GameBoxPosition = Position(data, 0x28),
                GameBoxXRotation = Float32(data, xRotation),
                GameBoxYRotation = Float32(data, 0x34),
                ScriptActivated = BinaryPrimitives.ReadUInt32LittleEndian(data[activeFlag..]),
                ScriptMoved = BinaryPrimitives.ReadUInt32LittleEndian(data[movedFlag..]),
                ScriptMovementRecordEligible = true,
#if PAL3A
                GameBoxZRotation = Float32(data, 0x190),
#endif
            };
            GameBoxVector3 position = state.GameBoxPosition.Value;
            if (!record.IsValid() || !float.IsFinite(position.X) || !float.IsFinite(position.Y) ||
                !float.IsFinite(position.Z) || !float.IsFinite(state.GameBoxXRotation.Value) ||
                !float.IsFinite(state.GameBoxYRotation.Value))
                throw new InvalidDataException("Invalid original type17 Info/SubObj payload.");
#if PAL3A
            if (!float.IsFinite(state.GameBoxZRotation.Value))
                throw new InvalidDataException("Invalid original type17 Z rotation.");
#endif
            return state;
        }

#if PAL3A
        private static void ReadNativeThreePhaseObject(ReadOnlySpan<byte> data, ScnObjectInfo info,
            SceneObjectStateOverride state)
        {
            const int subObject = 0x268;
            var record = new NativeThreePhaseObjectRecord
            {
                InteractionCount = Int32(data, 0x25C),
                InteractionState = Int32(data, 0x260),
                AnimationCompleted = data[0x264],
                NonBlocking = data[0x25],
                SubPosition = Position(data, subObject + 4),
                SubVelocity = Position(data, subObject + 0x10),
                SubBoxState = data[subObject + 0x1D],
                SubTime = Float32(data, subObject + 0x20),
            };
            if (!record.IsValid())
                throw new InvalidDataException("Invalid original three-phase SubObj payload.");

            state.NativeThreePhaseRecord = record;
            state.ScriptMovementSpecialState = data[subObject + 0x1C];
            state.GameBoxPosition = Position(data, 0x28);
            state.GameBoxYRotation = Float32(data, 0x34);
            state.GameBoxXRotation = Float32(data, 0x18C);
            state.GameBoxZRotation = Float32(data, 0x190);
            GameBoxVector3 savedPosition = state.GameBoxPosition.Value;
            if (!float.IsFinite(savedPosition.X) || !float.IsFinite(savedPosition.Y) ||
                !float.IsFinite(savedPosition.Z) || !float.IsFinite(state.GameBoxXRotation.Value) ||
                !float.IsFinite(state.GameBoxYRotation.Value) || !float.IsFinite(state.GameBoxZRotation.Value))
                throw new InvalidDataException("Invalid original three-phase object pose.");
            state.SwitchState = data[3];
            state.TimesCount = data[2];
            state.LayerIndex = data[0x4A] == byte.MaxValue ? info.LayerIndex : data[0x4A];
            if (info.Type == SceneObjectType.ThreePhaseBridge)
            {
                state.ThreePhaseBridgeMotionOrigin = Position(data, 0x4C);
                GameBoxVector3 origin = state.ThreePhaseBridgeMotionOrigin.Value;
                if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y) || !float.IsFinite(origin.Z))
                    throw new InvalidDataException("Invalid original three-phase bridge origin.");
                state.NativeThreePhaseStoredRect = new GameBoxRect
                {
                    Left = Int32(data, 0x38),
                    Top = Int32(data, 0x3C),
                    Right = Int32(data, 0x40),
                    Bottom = Int32(data, 0x44),
                };
            }
            // No original field contains SceneObj+100. The global cycle is
            // restored separately from misc before loading the target scene.
        }
#endif

        private static ScnFile ReadScene(GameResourceProvider resources, string city, string room) =>
            resources.GetGameResourceFile<ScnFile>(FileConstants.GetScnFileVirtualPath(city, room));

        private static int ReadCount(ref ReadOnlySpan<byte> data, int minimumRecordSize)
        {
            int count = Int32(data, 0);
            data = data[4..];
            if (count < 0 || count > data.Length / minimumRecordSize)
                throw new InvalidDataException("Invalid record count in original save.");
            return count;
        }

        private static string ResourceName(ReadOnlySpan<byte> data)
        {
            int end = data.IndexOf((byte)0);
            if (end >= 0)
                data = data[..end];
            if (data.IsEmpty)
                throw new InvalidDataException("Missing original resource name.");
            foreach (byte character in data)
            {
                if (character is not (>= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z' or
                    >= (byte)'0' and <= (byte)'9' or (byte)'_' or (byte)'-'))
                    throw new InvalidDataException("Invalid original resource name.");
            }
            return Encoding.ASCII.GetString(data).ToLowerInvariant();
        }

        private static int Int32(ReadOnlySpan<byte> data, int offset) =>
            BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);

        private static float Float32(ReadOnlySpan<byte> data, int offset) =>
            BitConverter.Int32BitsToSingle(Int32(data, offset));

#if PAL3A
        private static double Float64(ReadOnlySpan<byte> data, int offset) =>
            BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(data[offset..]));
#endif

        private static GameBoxVector3 Position(ReadOnlySpan<byte> data, int offset) =>
            new(Float32(data, offset), Float32(data, offset + 4), Float32(data, offset + 8));
    }
}
