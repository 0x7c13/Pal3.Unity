// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Minimap;
    using GameSystems.Special;
    using GameSystems.Team;
    using global::Pal3.Battle;
    using ActorProgress = GameSystems.Team.PlayerProgressManager.ActorProgress;

    internal sealed partial class GameSaveSnapshot
    {
        // Scene records, camera, screenshot and history are read-only in the editor.
        // Share them across undo steps, copying only the editable portions.
        internal GameSaveSnapshot CopyForEdit()
        {
            var copy = (GameSaveSnapshot)MemberwiseClone();
            copy.AudioLevels = (float[])AudioLevels?.Clone();
            copy.Actors = new(Actors);
            if (Actors.TryGetValue(5, out var pet))
                copy.Actors[5] = pet.Copy();
            copy.Progress = Progress.ToDictionary(p => p.Key, p => PlayerProgressManager.CopyProgress(p.Value));
            copy.Items = new(Items);
            copy.Favor = new(Favor);
            copy.Formation = new(Formation);
            copy.InactiveFormation = InactiveFormation == null ? null : new(InactiveFormation);
            copy.Variables = new(Variables);
            copy.MapRegions = new(MapRegions);
            copy.Battle = Battle?.Copy();
            copy.Special = Special?.Copy();
#if PAL3
            copy.Pawnshop = Pawnshop?.Copy();
            copy.Challenge = Challenge?.Copy();
#elif PAL3A
            copy.Fog = Fog?.Copy();
            copy.NativeSceneData = (byte[])NativeSceneData?.Clone();
            copy.NativeStarData = (byte[])NativeStarData?.Clone();
            copy.NativePal3Favor = (int[])NativePal3Favor?.Clone();
            copy.TaskPictures = TaskPictures == null ? null : new Dictionary<string, byte[]>(TaskPictures);
            copy.TaskOrder = (string[])TaskOrder?.Clone();
            copy.CompletedTaskSlots = (string[])CompletedTaskSlots?.Clone();
            copy.Titles = Titles?.Copy();
            copy.GhostHunt = GhostHunt?.Copy();
            copy.OpenedTasks = OpenedTasks.ToArray();
            copy.CompletedTasks = CompletedTasks.ToArray();
#endif
            return copy;
        }
    }

    internal sealed class SaveEditorDraft
    {
#if PAL3
        internal const int MaximumUses = byte.MaxValue;
#elif PAL3A
        internal const int MaximumUses = ushort.MaxValue;
#endif

        private readonly PlayerProgressManager _players;
        private readonly List<GameSaveSnapshot> _undo = new();
        private readonly List<string> _changes = new();

        internal GameSaveSnapshot Save
        {
            get; private set;
        }

        internal IReadOnlyList<string> Changes => _changes;

        internal bool CanUndo => _undo.Count > 0;

        internal SaveEditorDraft(GameSaveSnapshot source, PlayerProgressManager players)
        {
            Save = source;
            _players = players;
        }

        internal void Change(string description, Action edit)
        {
            var before = Save.CopyForEdit();
            try
            {
                edit();
            }
            catch
            {
                Save = before;
                throw;
            }

            if (_undo.Count == 20)
                _undo.RemoveAt(0);
            _undo.Add(before);
            _changes.Add(description);
        }

        internal void Undo()
        {
            if (!CanUndo)
                return;
            Save = _undo[^1];
            _undo.RemoveAt(_undo.Count - 1);
            _changes.RemoveAt(_changes.Count - 1);
        }

        internal ActorProgress Preview(int actor) => Save.Progress.TryGetValue(actor, out var value)
            ? value : _players.CreateInitialProgress(actor);

        internal ActorProgress Actor(int actor) => Save.Progress[actor] = Preview(actor);

        internal SavedBattleProgress Battle => Save.Battle ??= new SavedBattleProgress();

        internal SpecialGameplayState Special => Save.Special ??= SaveManager.ResolveSpecialState(Save) ?? new SpecialGameplayState();

        internal int[] Maximum(int actor)
        {
            ActorProgress progress = Preview(actor);
            BattleMagicSwordSnapshot sword = null;
#if PAL3
            sword = (Save.Battle?.MagicSword ?? new BattleMagicSword()).Capture();
#endif
            return progress.StorySwordAttributes ?? _players.CalculateMaximumAttributes(actor, progress, sword);
        }

        internal void RefreshStats(int actor, bool refill = false)
        {
            var progress = Actor(actor);
            progress.StorySwordAttributes = null;
            progress.MaximumAttributes = null;
            Array.Clear(progress.AttributeOverrides, 3, 9);
            int[] maximum = Maximum(actor);
            if (maximum[0] <= 0 || maximum.Any(value => value < 0))
                throw new InvalidOperationException("装备后的属性不能为负数，精上限须大于零。");
            for (int index = 0; index < 3; index++)
            {
                if (refill)
                    progress.AttributeOverrides[index] = null;
                else if (progress.AttributeOverrides[index] is { } current)
                    progress.AttributeOverrides[index] = Math.Clamp(current, 0, maximum[index]);
            }
        }

        internal void SetLevel(int actor, int level)
        {
            var progress = Actor(actor);
            if (level < progress.Level && progress.BaseAttributeAdjustments is { } adjustments)
            {
                // Combat clamps negative bases to zero, but PAL3A title checks read the raw unsigned values.
                int[] current = _players.GetBaseAttributes(actor, progress.Level);
                int[] bases = _players.GetBaseAttributes(actor, level);
                for (int i = 0; i < bases.Length; i++)
                {
                    if (bases[i] < current[i] && bases[i] + adjustments[i] < (i == 0 ? 1 : 0))
                        throw new InvalidOperationException("降级后基础精会低于 1 或其他基础属性会变成负数。请先调高永久属性，或选择较高的等级。");
                }
            }
            progress.Level = level;
            // Level 100 has a sentinel threshold (Int32.MaxValue). Native battle
            // settlement adds rewards in signed 32-bit arithmetic even at level 100.
            progress.Experience = _players.MinimumExperience(Math.Min(level, 99));
            _players.LearnTechniquesForLevel(actor, progress);
            RefreshStats(actor, refill: true);
        }

        internal void SetEquipment(int actor, EquipmentSlot slot, int item)
        {
            if (item != 0 && !_players.CanEquip(actor, slot, item))
                throw new ArgumentException("角色无法装备这件物品。");
            if (Preview(actor).Equipment[(int)slot] == item)
                return;
            var progress = Actor(actor);
            var before = Maximum(actor);
            for (int i = 0; i < 3; i++)
                progress.AttributeOverrides[i] ??= before[i];
            progress.Equipment[(int)slot] = item;
            RefreshStats(actor);
        }

        internal void ToggleStrategy(int actor, int bit) => Battle.ToggleStrategy(actor, bit);

#if PAL3
        internal void SetSwordFace(int face, bool purified)
        {
            Special.SwordFacesKnown = true;
            Special.SetSwordFace(face, purified);
            int faces = Enumerable.Range(0, 10).Count(b => (Special.PurifiedFaces & 1 << b) != 0);
            Battle.MagicSword.PurificationCount = Math.Min(9, faces);
        }
#elif PAL3A
        private TitleAchievementProgress Titles => Save.Titles ??= new TitleAchievementProgress();

        private static readonly Dictionary<int, int> ItemTitles = Enumerable.Range(1, 47)
            .Where(i => i != 28).GroupBy(TitleAchievementRules.ItemForTitle).ToDictionary(group => group.Key, group => group.First());

        internal static int TitleIndex(int item) => ItemTitles.GetValueOrDefault(item);

        private void EnsureTitleItem(int item) => Save.Items.TryAdd(item, 1);

        internal void SetTitle(int index, bool earned, bool raw = false)
        {
            ulong mask = raw ? 1UL << index : TitleAchievementRules.TitleMask(index);
            var progress = Titles;
            bool newlyEarned = earned && (progress.MainFlags & mask) != mask;
            progress.MainFlags = earned ? progress.MainFlags | mask : progress.MainFlags & ~mask;
            if (raw)
                return;
            if (newlyEarned)
                progress.LatestTitleIndex = index;
            else if (!earned && (mask & (1UL << progress.LatestTitleIndex)) != 0)
                progress.LatestTitleIndex = 0;

            if (index == 29)
            {
                // Leave the last attack available to trigger the reward again.
                if (earned)
                    progress.CombinedAttackFlags |= 1023U;
                else if ((progress.CombinedAttackFlags & 1023U) == 1023U)
                    progress.CombinedAttackFlags &= ~(1U << 9);
            }
            int item = TitleAchievementRules.ItemForTitle(index);
            if (earned)
            {
                EnsureTitleItem(item);
                if (newlyEarned && index == 44)
                    EnsureTitleItem(TitleAchievementRules.CollectionReward);
                if (newlyEarned)
                    TitleAchievementRules.EvaluateDerived(progress, EnsureTitleItem);
            }
            else
            {
                RemoveItem(item);
                if (index is >= 8 and <= 12)
                    Array.Clear(progress.Counters, 8, 5);
            }
        }

        internal void SetTitleCounter(int index, int value, TitleAchievementRules rules)
        {
            Titles.Counters[index] = value;
            if (value > 0 && (index == 27 || value >= rules.EventThreshold(index)))
                SetTitle(index, true);
        }

        internal void SetCombinedAttack(int index, bool registered)
        {
            uint mask = 1U << index;
            Titles.CombinedAttackFlags = registered ? Titles.CombinedAttackFlags | mask : Titles.CombinedAttackFlags & ~mask;
            bool complete = (Titles.CombinedAttackFlags & 1023U) == 1023U;
            if (complete)
                SetTitle(29, true);
            else if (!registered && TitleAchievementRules.HasTitle(Titles, 29))
                SetTitle(29, false);
        }
#endif

        private void RemoveItem(int id)
        {
            // Compact the remaining entries so a subsequent acquisition appends at the end.
            if (Save.Items.Remove(id))
                Save.Items = new Dictionary<int, int>(Save.Items);
        }

        internal void SetQuantity(int id, int count)
        {
            // Missing history is inferred from the bag on load. Preserve it before changing any corpses.
            if (Save.Battle?.CollectedCorpses == null && _players?.IsCorpse(id) == true)
                Battle.CollectedCorpses = _players.CorpseHistoryFromBag(Save.Items);

#if PAL3A
            int title = TitleIndex(id);
            if (title != 0)
                SetTitle(title, count > 0);
#endif
            // The native treasure counter survives losing and reacquiring the item.
            if (count == 0)
                RemoveItem(id);
            else
                Save.Items[id] = count;
        }

        internal int TreasureUses(int id) =>
            Save.Battle?.TreasureUses.TryGetValue(id, out int uses) == true ? uses : Save.Items.ContainsKey(id) ? 3 : 0;

        internal static bool NeedsMastery(ActorProgress actor, int id, SkillInfo skill) =>
            !actor.SkillUses.TryGetValue(id, out int uses) || uses != MaximumUses ||
            PlayerProgressManager.GetSkillProficiency(actor, id, skill) != 4;

        internal void MasterSkill(int actor, int id, SkillInfo skill) => SetSkill(actor, id, skill, MaximumUses, 4);

        internal void SetSkill(int actor, int id, SkillInfo skill, int uses, int? level = null)
        {
            // Manual battle commands accept levels 1–4 for both techniques and spells.
            if (level is < 1 or > 4 || uses < -1 || uses > MaximumUses)
                throw new ArgumentOutOfRangeException(nameof(uses));
            var progress = Actor(actor);
            if (!progress.BattleSkills.TryGetValue(id, out BattleSkill battle))
                battle = new BattleSkill { Id = id };
            // Keep imported explicit magic slots even for unlearned spells.
            battle.Mastered = uses >= 0;
            battle.Uses = Math.Max(0, uses);
            bool magic = skill.Type is SkillType.AssistMagic or SkillType.DamageMagic or SkillType.RecoverMagic;
            battle.Level = battle.Mastered && !magic ? level ?? Math.Clamp(battle.Level, 1, 4) : 1;
            if (battle.Mastered)
            {
                progress.SkillUses[id] = uses;
                battle.Level = Math.Max(level ?? 1, PlayerProgressManager.GetSkillProficiency(progress, id, skill));
            }
            else
            {
                progress.SkillUses.Remove(id);
            }
            if (battle.Mastered || battle.NativeMagicGroup >= 0)
                progress.BattleSkills[id] = battle;
            else
                progress.BattleSkills.Remove(id);
        }

        internal void SetCurrentMapRevealed(bool reveal)
        {
            // Replace the map instead of mutating the layers shared with undo snapshots.
            var map = Save.Minimap?.Copy() ?? new MinimapExplorationState();
            map.CurrentScene = MinimapExplorationState.SceneKey(Save.City, Save.Scene);
            map.MazeHistory.Remove(map.CurrentScene);
            map.Layers.Clear();
            map.RevealCurrent = reveal;
            if (reveal)
                map.VisitedScenes.Add(map.CurrentScene);
            else
                map.VisitedScenes.Remove(map.CurrentScene);
            if (!map.IsValid())
                throw new InvalidOperationException("无法为该场景保存小地图记录。");
            Save.Minimap = map;
        }

        internal int PetMode
        {
            get
            {
#if PAL3
                int mode = Save.HuaYingMode;
#elif PAL3A
                int mode = Save.PetMode;
#endif
                if (mode == 1 && Save.PetFollowing != false)
                    return 1;
                return Save.Actors.GetValueOrDefault(5)?.Active == true ? 2 : 0;
            }
        }

        internal void SetPetMode(int mode)
        {
#if PAL3
            Save.HuaYingMode = mode;
#elif PAL3A
            Save.PetMode = mode;
#endif
            Save.PetFollowing = mode == 1;
            if (!Save.Actors.TryGetValue(5, out var pet))
                Save.Actors[5] = pet = new SavedSceneActor();
            pet.Active = mode != 0;
            if (mode == 2 && !pet.X.HasValue)
            {
                var leader = Save.Actors[Save.Player];
                pet.Layer = leader.Layer;
                pet.X = leader.X;
                pet.Y = leader.Y;
                pet.Z = leader.Z;
                pet.Facing = leader.Facing;
            }
        }

        internal void SetPosition(int actor, int position)
        {
            var formation = Save.Formation;
            int previous = formation.GetValueOrDefault(actor, -1);
            if (position == previous)
                return;
            if (position < 0)
            {
                if (actor == Save.Player || formation.Count <= 1)
                    throw new InvalidOperationException("领队和最后一名队员不能离队。");
                if (formation.Remove(actor, out int oldPosition))
                {
                    Save.InactiveFormation ??= new();
                    Save.InactiveFormation[actor] = oldPosition;
                }
                return;
            }
            if (formation.ContainsValue(position))
            {
                int other = formation.First(pair => pair.Value == position).Key;
                if (previous < 0)
                    throw new InvalidOperationException("请为新队员选择空位。");
                formation[other] = previous;
            }
            Save.InactiveFormation?.Remove(actor);
            formation[actor] = position;
        }
    }
}
