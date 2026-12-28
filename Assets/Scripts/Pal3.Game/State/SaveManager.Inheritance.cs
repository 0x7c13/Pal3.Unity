// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Engine.Services;
    using GameSystems.Special;
    using GameSystems.Battle;
    using Settings;

    public sealed partial class SaveManager
    {
        internal enum CompletionAvailability
        {
            Missing,
            Unreadable,
            Available,
        }

        private bool IsValidInheritance(NewGameInheritance data) => data?.IsValid() == true &&
            data.Items.Keys.All(id => _inventoryManager.TryGetItemInfo(id, out _));

        private bool ValidateCompletionSource(GameSaveSnapshot save) => save != null &&
            GameSaveSnapshot.SupportsVersion(save.Version) && save.Game == GameSaveSnapshot.CurrentGame &&
            save.CompletionSave && IsValidInheritance(NewGameInheritance.FromSnapshot(save));

        internal CompletionAvailability InspectCompletion(out NewGameInheritance data,
            out SaveSlotStore.SlotRevision revision, out bool backup)
        {
            var result = _slots.ReadCompletionPreview(ValidateCompletionSource);
            revision = result.Revision;
            backup = result.RecoveredBackup;
            data = result.Original?.Inheritance ?? (result.Snapshot == null ? null : NewGameInheritance.FromSnapshot(result.Snapshot));
            if (data != null)
                return CompletionAvailability.Available;
            return !revision.Occupied && revision.CanVerify ? CompletionAvailability.Missing : CompletionAvailability.Unreadable;
        }

        internal bool TryPrepareInheritance(SaveSlotStore.SlotRevision approved, out NewGameInheritance data)
        {
            CompletionAvailability availability = InspectCompletion(out data, out var actual, out _);
            if (availability != CompletionAvailability.Available || approved == null || !approved.Matches(actual))
            {
                data = null;
                return false;
            }

            data = new NewGameInheritance
            {
                Items = data.FilterItems(id =>
                {
                    _inventoryManager.TryGetItemInfo(id, out var info);
                    return info.Type;
                }),
                Money = data.Money,
                PlayTimeSeconds = data.PlayTimeSeconds,
                DefeatedMonsters = new List<int>(data.DefeatedMonsters),
                CollectedCorpses = data.CollectedCorpses?.ToList(),
                StolenFrom = new List<int>(data.StolenFrom),
                Titles = data.Titles?.Copy(),
            };
            return true;
        }

        internal void ApplyNewGameInheritance(NewGameInheritance prepared)
        {
            if (!IsValidInheritance(prepared))
                throw new ArgumentException("Invalid prepared inheritance.", nameof(prepared));
            _inventoryManager.ApplyInheritance(prepared.Money, prepared.Items);
            _playTime.Restore(prepared.PlayTimeSeconds);
            ServiceLocator.Instance.Get<BattleManager>().Progress.Restore(new SavedBattleProgress
            {
                DefeatedMonsters = new List<int>(prepared.DefeatedMonsters),
                CollectedCorpses = prepared.CollectedCorpses?.ToList(),
                StolenFrom = new List<int>(prepared.StolenFrom),
            }, recalculateAttributes: false);
            ServiceLocator.Instance.Get<TitleAchievementManager>().Restore(prepared.Titles);
        }

        internal OriginalCompletionRecord ParseImportedCompletion(byte[] bytes) =>
            _slots.ReadImportedCompletion(bytes) ?? ParseOriginalCompletion(bytes);

        internal OriginalCompletionRecord ParseOriginalCompletion(byte[] bytes)
        {
            var result = new OriginalCompletionRecord { Inheritance = OriginalSaveImporter.ReadCompletionInheritance(bytes) };
            if (!IsValidInheritance(result.Inheritance))
                throw new System.IO.InvalidDataException("Original completion contains unknown items.");
            return result;
        }

        internal bool ImportOriginalCompletion(OriginalCompletionRecord record, SaveSlotStore.SlotRevision approved)
        {
            if (_isRestoring || !_slots.WriteOriginalCompletion(record, ValidateSnapshot, approved))
                return false;
            ServiceLocator.Instance.Get<GameSettings>().Progress.SetGameFinished(true);
            return true;
        }
    }
}
#endif
