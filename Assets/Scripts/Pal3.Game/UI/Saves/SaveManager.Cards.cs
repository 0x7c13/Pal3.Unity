// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using UI;

    public sealed partial class SaveManager
    {
        internal readonly struct SaveSlotCardData
        {
            internal readonly int Slot;
            internal readonly SaveSlotStore.SlotRevision Revision;
            internal readonly bool Readable;
            internal readonly bool RecoveredBackup;
            internal readonly string Location;
            internal readonly int Money;
            internal readonly DateTime Modified;
            internal readonly int LeaderActorId;
            internal readonly int? LeaderLevel;
            internal readonly byte[] Screenshot;
            internal readonly string PreviewKey;
            internal readonly bool CompletionSave;
            internal readonly double PlayTimeSeconds;

            internal bool CanSaveManual => IsManualSaveSlot(Slot) && Revision.CanVerify &&
                !CompletionSave && !RecoveredBackup && (!Revision.Occupied || Readable);

            internal SaveSlotCardData(
                int slot,
                SaveSlotStore.SlotRevision revision,
                bool readable,
                bool recoveredBackup,
                string location,
                int money,
                DateTime modified,
                int leaderActorId,
                int? leaderLevel,
                byte[] screenshot = null, bool completionSave = false, double playTimeSeconds = 0, string previewKey = null)
            {
                Slot = slot;
                Revision = revision;
                Readable = readable;
                RecoveredBackup = recoveredBackup;
                Location = location;
                Money = money;
                Modified = modified;
                LeaderActorId = leaderActorId;
                LeaderLevel = leaderLevel;
                Screenshot = screenshot;
                PreviewKey = previewKey;
                CompletionSave = completionSave;
                PlayTimeSeconds = playTimeSeconds;
            }
        }

#if PAL3A
        private static SaveSlotCardData BuildCompletionCard(int slot, SaveSlotStore.SlotRevision revision,
            DateTime modified, bool recoveredBackup, SaveSlotStore.CompletionRecordKind kind, int money)
        {
            string location = kind == SaveSlotStore.CompletionRecordKind.Original ? "原版通关档" : "通关继承记录";
            return new SaveSlotCardData(slot, revision, readable: true, recoveredBackup, location, money, modified,
                leaderActorId: -1, leaderLevel: null, completionSave: true);
        }
#endif

        private SaveSlotCardData CreateListCard(int slot, SaveSlotStore.ListPreview preview)
        {
#if PAL3A
            if (preview.Entry?.CompletionRecord is { } kind)
                return BuildCompletionCard(slot, preview.Revision, preview.Modified, preview.Backup, kind, preview.Entry.Money);
#endif
            return BuildListCard(slot, preview.Revision, preview.Entry, preview.Modified,
                preview.Backup, actorId => _playerProgress.CreateInitialProgress(actorId).Level);
        }

        internal static SaveSlotCardData BuildSlotCardData(
            int slot,
            SaveSlotStore.SlotRevision revision,
            GameSaveSnapshot snapshot,
            DateTime modified,
            bool recoveredBackup,
            Func<int, int> defaultLevelResolver)
        {
            var entry = SaveSlotStore.ListEntry.FromSnapshot(snapshot);
            return BuildListCard(slot, revision, entry, modified, recoveredBackup, defaultLevelResolver);
        }

        private static SaveSlotCardData BuildListCard(
            int slot,
            SaveSlotStore.SlotRevision revision,
            SaveSlotStore.ListEntry snapshot,
            DateTime modified,
            bool recoveredBackup,
            Func<int, int> defaultLevelResolver)
        {
            if (snapshot == null)
            {
                return new SaveSlotCardData(slot, revision, readable: false, recoveredBackup: false,
                    location: null, money: 0, modified: default, leaderActorId: -1, leaderLevel: null);
            }

            string location = SceneDisplayName.Get(snapshot.City, snapshot.Scene);
            int? leaderLevel = ResolveSavedActorLevel(snapshot, snapshot.Player, defaultLevelResolver);

            bool completionSave = false;
#if PAL3A
            completionSave = snapshot.CompletionSave;
#endif
            return new SaveSlotCardData(
                slot,
                revision,
                readable: true,
                recoveredBackup: recoveredBackup,
                location: location,
                money: snapshot.Money,
                modified: modified,
                leaderActorId: snapshot.Player,
                leaderLevel: leaderLevel,
                screenshot: snapshot.Screenshot, completionSave: completionSave,
                playTimeSeconds: snapshot.PlayTimeSeconds, previewKey: snapshot.PreviewKey);
        }

        private static int? ResolveSavedActorLevel(
            SaveSlotStore.ListEntry snapshot,
            int actorId,
            Func<int, int> defaultLevelResolver)
        {
            if (snapshot.Progress != null && snapshot.Progress.TryGetValue(actorId, out var progress) && progress != null)
                return progress.Level;

            if (defaultLevelResolver != null &&
                ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)actorId))
                return defaultLevelResolver(actorId);

            return null;
        }
    }
}
