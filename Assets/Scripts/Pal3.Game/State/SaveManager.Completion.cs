// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;
    using Engine.Logging;
    using Engine.Services;
    using Settings;

    public sealed partial class SaveManager
    {
        internal const int CompletionSaveSlotIndex = 98;

        internal bool CanSaveCompletion => !_isRestoring && !IsTitleReplayActive &&
            _sceneManager.NativeArchiveQuerySceneProvider == null &&
            !_sceneManager.IsLoadingScene && !_sceneManager.IsOverworldSuspendedForBattle &&
            _sceneManager.GetCurrentScene() != null && _gameStateManager.GetCurrentState() == GameState.UI;

        internal bool SaveCompletionGame(SaveSlotStore.SlotRevision revision, out bool slotChanged)
        {
            slotChanged = false;
            if (!CanSaveCompletion || revision == null)
                return false;

            try
            {
                GameSaveSnapshot snapshot = CaptureSnapshot();
                snapshot.CompletionSave = true;
                NativeArchiveQueryLedger.PreparedPublication publication = PrepareNativeArchiveSave(snapshot);
                snapshot.Screenshot = SaveScreenshot.CaptureScene(UnityEngine.Camera.main);
                return WriteCompletionSnapshot(_slots, snapshot, ValidateSnapshot, revision,
                    ServiceLocator.Instance.Get<GameSettings>().Progress, out slotChanged,
                    onPrimaryOpened: publication == null ? null : publication.Commit);
            }
            catch (Exception exception) when (IsSaveException(exception) ||
                exception is UnityEngine.PlayerPrefsException)
            {
                EngineLogger.LogWarning($"Unable to save completion progress: {exception.Message}");
                return false;
            }
        }

        internal static bool WriteCompletionSnapshot(SaveSlotStore slots, GameSaveSnapshot snapshot,
            Func<GameSaveSnapshot, bool> validate, SaveSlotStore.SlotRevision revision,
            GlobalProgress progress, out bool slotChanged, Action onPrimaryOpened = null)
        {
            if (snapshot == null || !snapshot.CompletionSave || revision == null || progress == null)
                throw new ArgumentException("Completion saving requires an approved completion snapshot.");

            if (!WriteSlotSnapshot(slots, CompletionSaveSlotIndex, snapshot, validate, revision, out slotChanged, onPrimaryOpened))
                return false;

            // Native FINISH is published only after Archive.Save(98) succeeded.
            // A preference failure is reported to the player and can be retried.
            progress.SetGameFinished(true);
            return true;
        }
    }
}
#endif
