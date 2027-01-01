// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using UnityEngine.Scripting;
    using BattleModel = global::Pal3.Battle;

    [Preserve]
    internal sealed partial class GameSaveSnapshot
    {
        // Keep ordinary saves at v2. Older readers reject unknown fields, so
        // layouts must opt into the slot store's newer-version protection.
        internal const int CurrentVersion = 2;
#if PAL3
        internal const string CurrentGame = "PAL3";
        internal const int RoomBoxVersion = 3;
#elif PAL3A
        internal const string CurrentGame = "PAL3A";
        internal const int TaskPictureVersion = 3;
#endif
        internal const int MonsterReturnVersion = 4;
        internal const int WanderCenterVersion = 5;
        internal const int CatalogueVersion = 6;
#if PAL3
        internal const int ComboVersion = 7;
        internal const int LatestSupportedVersion = ComboVersion;
#elif PAL3A
        internal const int LatestSupportedVersion = CatalogueVersion;
#endif

        internal static bool SupportsVersion(int version) =>
            version >= CurrentVersion && version <= LatestSupportedVersion;

        private int _version = CurrentVersion;

        // Derive the marker at the snapshot boundary so re-saving a draft or
        // importing an earlier v2 layout gets the same protection as live play.
        [JsonProperty(Required = Required.Always, Order = -2)]
        public int Version
        {
            get
            {
#if PAL3
                if (_version >= CurrentVersion && _version < ComboVersion && Battle is { CombinedAttackFlags: > 0 })
                    return ComboVersion;
#endif
                if (_version >= CurrentVersion && _version < CatalogueVersion &&
                    (Battle?.HasCatalogueHistory == true || Minimap?.ShouldSerializeMazeHistory() == true ||
                     Minimap?.RevealCurrent == true))
                    return CatalogueVersion;
#if PAL3
                // Earlier readers reject edited archives with more than six recipes per actor.
                if (_version >= CurrentVersion && _version < CatalogueVersion &&
                    Special?.Compose?.Values.Any(recipes => recipes?.Count > 6) == true)
                    return CatalogueVersion;
#endif
                if (_version >= CurrentVersion && _version < WanderCenterVersion && Actors != null)
                {
                    bool returning = false;
                    foreach (var actor in Actors.Values)
                    {
                        if (actor?.GameBoxWanderCenter != null)
                            return WanderCenterVersion;
                        returning |= actor?.HasMonsterReturn == true;
                    }
                    if (returning)
                        return MonsterReturnVersion;
                }
#if PAL3
                if (_version == CurrentVersion && RoomBoxPositions != null)
                    return RoomBoxVersion;
#elif PAL3A
                if (_version == CurrentVersion && TaskPictures != null)
                    return TaskPictureVersion;
#endif
                return _version;
            }
            set => _version = value;
        }

        [JsonProperty(Required = Required.Always)] public string Game = CurrentGame;
        [JsonProperty(Required = Required.Always)] public string City;
        [JsonProperty(Required = Required.Always)] public string Scene;
        [JsonProperty(Required = Required.Always)] public int Player;
        [JsonProperty(Required = Required.Always)] public Dictionary<int, int> Formation = new();
        [JsonProperty(Required = Required.Always)] public Dictionary<int, PlayerProgressManager.ActorProgress> Progress = new();
        [JsonProperty(Required = Required.Always)] public Dictionary<int, int> Items = new();
        [JsonProperty(Required = Required.Always)] public int Money;
        // Positions of absent members can overlap the live formation.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<int, int> InactiveFormation;
        public double PlayTimeSeconds;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string OriginalArchiveSha256;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public int OriginalImportRevision;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public byte[] Screenshot;

        // Local preview only. Never increase the v2 save payload or change its schema.
        [JsonIgnore] internal byte[] FullPreview;
        [JsonIgnore] internal string PreviewKey;
        public SavedBattleProgress Battle;
        public GameSystems.Special.SpecialGameplayState Special;
        public GameSystems.Minimap.MinimapExplorationState Minimap;
        public bool RainActive;
        public bool? PetFollowing;
        [JsonProperty(Required = Required.Always)] public Dictionary<ushort, int> Variables = new();
        [JsonProperty(Required = Required.Always)] public Dictionary<int, int> Favor = new();
        [JsonProperty(Required = Required.Always)] public Dictionary<int, int> MapRegions = new();
        [JsonProperty(Required = Required.Always)] public List<SavedSceneObject> World = new();
        // Native restores object records before executing map entry scripts.
        // Missing in older remake v2 slots, which retain checkpoint reapplication.
        public bool? KeepSceneEntryObjectChanges;
        // Null keeps older v2 slots on their existing object-animation rules.
        // The original archive has logical SubObj data, never model clock state.
        public bool? NativeType17Semantics;
        // Null is unknown history in older v2 saves, not an empty Archive.
        public NativeArchiveQuerySnapshot NativeArchiveQueries;
        // Optional in older v2 files; new captures preserve their selected
        // continuation capabilities without inventing original native history.
        public LegacySaveCompatibility? Compatibility;

        public List<SavedSceneMonster> Monsters = new();
        [JsonProperty(Required = Required.Always)] public Dictionary<int, SavedSceneActor> Actors = new();
        [JsonProperty(Required = Required.Always)] public SavedCamera Camera = new();
        [JsonProperty(Required = Required.AllowNull)] public string ScriptMusic;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public int ScriptMusicLoop;
        // Archive metadata, in 2D, 3D, music order. Loading a slot must not change local preferences.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float[] AudioLevels;
        [JsonProperty(Required = Required.Always)] public int ScreenEffect = -1;
#if PAL3
        // Free boxes reset on a new visit. A checkpoint within the room
        // must instead restore their layout together with the player.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<int, Core.Primitives.GameBoxVector3> RoomBoxPositions;
        // Only store WishPool.flower when it differs from the inferred
        // M16/4 switch. Null keeps older v2 slots on the master-switch rule.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? NativeDivineTreeFlowersOpen;
        public int TitleMiniGames;
        public GameSystems.Special.PawnshopState Pawnshop;
        public GameSystems.Special.SceneChallengeState Challenge;
        [JsonProperty(Required = Required.Always)] public int LongKuiMode;
        [JsonProperty(Required = Required.Always)] public int HuaYingMode = 1;
        [JsonProperty(Required = Required.Always)] public bool SnowActive;
        [JsonProperty(Required = Required.Always)] public bool WaterMagicActive;
#elif PAL3A
        // Preserve absent and explicit legacy values. The current scene selects snowfall.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? SnowActive;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? WaterMagicActive;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public SavedSceneFog Fog;
        public int? NativeThreePhaseCycle;
        // Missing in old v2 saves means unknown, not native process initialization.
        public int? NativeWater53Count;
        // Keep the original 128 or 142 bytes, including the opaque suffix.
        // Padding a short block in place would reinterpret suffix bytes as rooms.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public byte[] NativeSceneData;
        // PAL3A's lineup panel writes -1 when cleared. Preserve the distinct
        // zero found in original archives and leave older v2 saves unspecified.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? NativeProtectionTarget;
        // PAL3A carries a separate copy of the PAL3 party's six absolute favor
        // values. They are not offsets and never participate in PAL3A favor queries.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int[] NativePal3Favor;
        // Legacy weapon WU in the PAL3A player header. Omit the native default.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? NativeSwordAttackBonus;
        // Separate 20-byte block after the pet pose in the players section.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public byte[] NativeStarData;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? NativeTaskSeek;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string SelectedTaskId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string[] TaskOrder;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<string, byte[]> TaskPictures;
        // The native completion flag belongs to the task slot, independently of script history.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string[] CompletedTaskSlots;
        public GameSystems.Special.TitleAchievementProgress Titles;
        public bool CompletionSave;
        public bool LegacyFlowerToggled;
        public int LegacyActorMode;
        public int PetMode = 2;
        public GameSystems.MiniGames.GhostHuntProgress GhostHunt;
        [JsonProperty(Required = Required.Always)] public string[] OpenedTasks = System.Array.Empty<string>();
        [JsonProperty(Required = Required.Always)] public string[] CompletedTasks = System.Array.Empty<string>();
        [JsonProperty(Required = Required.Always)] public int CombatFlags;
        [JsonProperty(Required = Required.Always)] public int LostHp;
        [JsonProperty(Required = Required.Always)] public int LostMp;
#endif
    }

    internal enum EncounterOutcome
    {
        None,
        Victory,
        Escaped,
        Defeat,
    }

    // Entries stay in discovery order. The opening ceremony presents the new suffix
    // once, while the gold marks survive until the player inspects each entry.
    [Preserve]
    internal sealed class CatalogueUpdates
    {
        public List<int> Unread = new();
        public int Presented;

        internal bool IsValid() => SavedBattleProgress.IsValidCatalogue(Unread) &&
            Presented >= 0 && Presented <= Unread.Count;

        internal CatalogueUpdates Copy() => new() { Unread = Unread.ToList(), Presented = Presented };

        internal void View(int id)
        {
            int index = Unread.IndexOf(id);
            if (index < 0)
                return;
            if (index < Presented)
                Presented--;
            Unread.RemoveAt(index);
        }
    }

    [Preserve]
    internal sealed class SavedBattleProgress
    {
        public EncounterOutcome LastOutcome;
        // Older v2 saves have no baseline. Count only known entries after loading those slots.
        public uint BattleCount;

        // A previous v2 build could save a synthetic story checkpoint. Only accept played or imported progress.
        [Preserve]
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        private bool StoryPreview
        {
            get; set;
        }

        public Dictionary<int, int> TreasureUses = new();
        public Dictionary<int, int> AiProfiles = new();
        // Optional v2 extension; missing older slots start with no memory.
        public List<SavedBattlePlayerMemory> PlayerMemory = new();
        // The catalogue pages within each race follow first encounters, not numeric IDs.
        public List<int> DefeatedMonsters = new();
        public CatalogueUpdates MonsterUpdates = new();
        public CatalogueUpdates CorpseUpdates = new();
        public CatalogueUpdates TheftUpdates = new();

        [Preserve]
        [JsonProperty("UnseenMonsters")]
        private List<int> LegacyUnseenMonsters
        {
            set => MonsterUpdates = new CatalogueUpdates { Unread = value };
        }

        // Null identifies a save from before corpse history was tracked.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<int> CollectedCorpses;
        public List<int> StolenFrom = new();
#if PAL3
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public uint CombinedAttackFlags;
        public BattleModel.BattleMagicSword MagicSword = new();
#elif PAL3A
        public int[] SpiritCharges = new int[5];
        public int SpiritWheelUseCount;
#endif

        // An explicitly empty corpse history prevents rebuilding it from the bag.
        internal bool HasCatalogueHistory => CollectedCorpses != null || ShouldSerializeStolenFrom() ||
            ShouldSerializeMonsterUpdates() || ShouldSerializeCorpseUpdates() || ShouldSerializeTheftUpdates();

        [Preserve]
        public bool ShouldSerializeStolenFrom() => StolenFrom?.Count != 0;

        [Preserve]
        public bool ShouldSerializeMonsterUpdates() => MonsterUpdates?.Unread?.Count != 0;

        [Preserve]
        public bool ShouldSerializeCorpseUpdates() => CorpseUpdates?.Unread?.Count != 0;

        [Preserve]
        public bool ShouldSerializeTheftUpdates() => TheftUpdates?.Unread?.Count != 0;

        internal static bool IsValidCatalogue(List<int> ids) => ids != null &&
            ids.All(id => id > 0) && ids.Distinct().Count() == ids.Count;

        internal void RecordMonster(int id)
        {
            if (DefeatedMonsters.Contains(id))
                return;

            DefeatedMonsters.Add(id);
            MonsterUpdates.View(id);
            MonsterUpdates.Unread.Add(id);
        }

        internal void RecordMonsters(IEnumerable<int> ids)
        {
            foreach (int id in ids)
                RecordMonster(id);
        }

        internal bool IsValid()
        {
            if (StoryPreview || !Enum.IsDefined(typeof(EncounterOutcome), LastOutcome) ||
                !BattlePlayerMemoryStorage.IsValid(PlayerMemory) ||
                !IsValidCatalogue(DefeatedMonsters) || MonsterUpdates?.IsValid() != true ||
                CorpseUpdates?.IsValid() != true || TheftUpdates?.IsValid() != true ||
                CollectedCorpses != null && !IsValidCatalogue(CollectedCorpses) || !IsValidCatalogue(StolenFrom) ||
                AiProfiles == null || AiProfiles.Any(profile => profile.Value is < 0 or > 63 ||
                    !ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)profile.Key)) ||
                TreasureUses == null || TreasureUses.Any(item =>
                    !BattleModel.BattleSpecialRules.IsTreasure(GameSaveSnapshot.CurrentGame, item.Key) || item.Value is < 0 or > byte.MaxValue))
                return false;
#if PAL3
            try
            {
                return MagicSword?.Capture() != null;
            }
            catch (ArgumentException)
            {
                return false;
            }
#elif PAL3A
            return SpiritWheelUseCount >= 0 && SpiritCharges is { Length: 5 } &&
                SpiritCharges.All(charge => charge is >= 0 and <= 9);
#endif
        }

        internal void ToggleStrategy(int actor, int bit)
        {
            int flags = AiProfiles.GetValueOrDefault(actor);
            int next = BattleModel.Presentation.BattleHudPresenter.ToggleAiFlag(flags, bit);
            AiProfiles[actor] = (next & 32) != 0 ? next | 1 : next;
        }

        internal SavedBattleProgress Copy() => new()
        {
            LastOutcome = LastOutcome,
            BattleCount = BattleCount,
            TreasureUses = new Dictionary<int, int>(TreasureUses),
            AiProfiles = new Dictionary<int, int>(AiProfiles),
            PlayerMemory = PlayerMemory?.Select(player => player?.Copy()).ToList(),
            DefeatedMonsters = new List<int>(DefeatedMonsters),
            MonsterUpdates = MonsterUpdates.Copy(),
            CorpseUpdates = CorpseUpdates.Copy(),
            TheftUpdates = TheftUpdates.Copy(),
            CollectedCorpses = CollectedCorpses?.ToList(),
            StolenFrom = new List<int>(StolenFrom),
#if PAL3
            CombinedAttackFlags = CombinedAttackFlags,
            MagicSword = MagicSword.Copy(),
#elif PAL3A
            SpiritCharges = (int[])SpiritCharges.Clone(),
            SpiritWheelUseCount = SpiritWheelUseCount,
#endif
        };
    }

    [Preserve]
    internal sealed class SavedSceneObject
    {
        [JsonProperty(Required = Required.Always)] public string City;
        [JsonProperty(Required = Required.Always)] public string Scene;
        [JsonProperty(Required = Required.Always)] public int Id;
        [JsonProperty(Required = Required.Always)] public SceneObjectStateOverride State = new();
    }

    [Preserve]
    internal sealed class SavedSceneMonster
    {
        [JsonProperty(Required = Required.Always)] public string City;
        [JsonProperty(Required = Required.Always)] public string Scene;
        [JsonProperty(Required = Required.Always)] public int Id;
        [JsonProperty(Required = Required.Always)] public bool Active;
    }

    [Preserve]
    internal sealed class SavedSceneActor
    {
        internal SavedSceneActor Copy() => (SavedSceneActor)MemberwiseClone();

        public bool? Active;
        public int? Layer;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? MonsterReturnPortal;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool MonsterReturningHome;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Core.Primitives.GameBoxVector3? GameBoxWanderCenter;

        internal bool HasMonsterReturn => MonsterReturningHome || MonsterReturnPortal.HasValue;

        public float? X;
        public float? Y;
        public float? Z;
        public float? Facing;
        public int? Script;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float? Scale;
#if PAL3A
        public int? NoTurn;
        public bool WolfForm;
#endif
    }

    [Preserve]
    internal sealed class SavedCamera
    {
        [JsonProperty(Required = Required.Always)] public float X;
        [JsonProperty(Required = Required.Always)] public float Y;
        [JsonProperty(Required = Required.Always)] public float Z;
        [JsonProperty(Required = Required.Always)] public int TransformOption;
        public float? Distance;
        public float? FieldOfView;
        // The original spring stores its current focus, including the indoor height offset.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Core.Primitives.GameBoxVector3? GameBoxLookAt;
#if PAL3A
        public float? DirectionX;
        public float? DirectionZ;
        public SavedLegacyCamera Legacy;
#endif
    }

#if PAL3A
    [Preserve]
    internal sealed class SavedSceneFog
    {
        // Native mode 0 explicitly disables fog. Missing v2 data keeps scene script behavior.
        public int Mode;
        public float Red, Green, Blue, Alpha;
        public float Start, End, Intensity, Height;
        // gbFogParam.mode is separate from the fog type above. The original
        // distance shader consumes start/end/density and leaves this enum alone.
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public int NativeFalloff;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Core.Primitives.GameBoxVector3? PlaneNormal;

        // Native color channels can round slightly outside the byte range.
        internal static float Channel(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, 255f) : value;

        internal SavedSceneFog Copy() => (SavedSceneFog)MemberwiseClone();

        internal bool IsValid() => Mode is >= 0 and <= 2 &&
            Red is >= 0f and <= 255f && Green is >= 0f and <= 255f && Blue is >= 0f and <= 255f &&
            Alpha is >= 0f and <= 255f &&
            float.IsFinite(Start) && float.IsFinite(End) && float.IsFinite(Intensity) && float.IsFinite(Height) &&
            (PlaneNormal is not { } n || (float.IsFinite(n.X) && float.IsFinite(n.Y) && float.IsFinite(n.Z)));
    }

    [Preserve]
    internal sealed class SavedLegacyCamera
    {
        public bool PositionLocked;
        public float[] ConstraintPosition;
        public float[] PositionArgument;
        public float[] Offset;
        public float Yaw, Pitch;

        internal bool IsValid() => FiniteVector(ConstraintPosition) && FiniteVector(PositionArgument) && FiniteVector(Offset) &&
            float.IsFinite(Yaw) && float.IsFinite(Pitch);

        private static bool FiniteVector(float[] vector) => vector is { Length: 3 } && vector.All(float.IsFinite);
    }
#endif

}
