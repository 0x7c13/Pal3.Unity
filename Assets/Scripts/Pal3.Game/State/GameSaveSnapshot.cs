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
        internal const int CurrentVersion = 2;
#if PAL3
        internal const string CurrentGame = "PAL3";
#elif PAL3A
        internal const string CurrentGame = "PAL3A";
#endif

        [JsonProperty(Required = Required.Always)] public int Version = CurrentVersion;
        [JsonProperty(Required = Required.Always)] public string Game = CurrentGame;
        [JsonProperty(Required = Required.Always)] public string City;
        [JsonProperty(Required = Required.Always)] public string Scene;
        [JsonProperty(Required = Required.Always)] public int Player;
        [JsonProperty(Required = Required.Always)] public Dictionary<int, int> Formation = new();
        [JsonProperty(Required = Required.Always)] public Dictionary<int, PlayerProgressManager.ActorProgress> Progress = new();
        [JsonProperty(Required = Required.Always)] public Dictionary<int, int> Items = new();
        [JsonProperty(Required = Required.Always)] public int Money;
        public double PlayTimeSeconds;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string OriginalArchiveSha256;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public byte[] Screenshot;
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
        [JsonProperty(Required = Required.Always)] public int ScreenEffect = -1;
#if PAL3
        public int TitleMiniGames;
        public GameSystems.Special.PawnshopState Pawnshop;
        public GameSystems.Special.SceneChallengeState Challenge;
        [JsonProperty(Required = Required.Always)] public int LongKuiMode;
        [JsonProperty(Required = Required.Always)] public int HuaYingMode = 1;
        [JsonProperty(Required = Required.Always)] public bool SnowActive;
        [JsonProperty(Required = Required.Always)] public bool WaterMagicActive;
#elif PAL3A
        // Older A v2 slots omit snow: null preserves scene-entry fallback.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? SnowActive;
        public int? NativeThreePhaseCycle;
        // Missing in old v2 saves means unknown, not native process initialization.
        public int? NativeWater53Count;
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

    [Preserve]
    internal sealed class SavedBattleProgress
    {
        public EncounterOutcome LastOutcome;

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
        public HashSet<int> DefeatedMonsters = new();
#if PAL3
        public BattleModel.BattleMagicSword MagicSword = new();
#elif PAL3A
        public int[] SpiritCharges = new int[5];
        public int SpiritWheelUseCount;
#endif

        internal bool IsValid()
        {
            if (StoryPreview || !Enum.IsDefined(typeof(EncounterOutcome), LastOutcome) ||
                !BattlePlayerMemoryStorage.IsValid(PlayerMemory) ||
                DefeatedMonsters == null || DefeatedMonsters.Any(id => id <= 0) ||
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
            TreasureUses = new Dictionary<int, int>(TreasureUses),
            AiProfiles = new Dictionary<int, int>(AiProfiles),
            PlayerMemory = PlayerMemory?.Select(player => player?.Copy()).ToList(),
            DefeatedMonsters = new HashSet<int>(DefeatedMonsters),
#if PAL3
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
#if PAL3A
        public float? DirectionX;
        public float? DirectionZ;
        public SavedLegacyCamera Legacy;
#endif
    }

#if PAL3A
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
