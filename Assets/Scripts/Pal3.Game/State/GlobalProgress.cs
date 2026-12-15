// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Core.Utilities;
    using Engine.Logging;
    using UnityEngine;

#if PAL3
    internal enum TitleMiniGame
    {
        Wolf = 1, Appraisal = 2, Ski = 3
    }
#endif

    // Stored beside preferences, never in a game slot or a ResetGameState snapshot.
    internal sealed class GlobalProgress
    {
        private readonly ITransactionalKeyValueStore _store;
        private readonly string _prefix;
        private readonly HashSet<string> _pendingMovies = new(StringComparer.Ordinal);
#if PAL3
        private readonly HashSet<TitleMiniGame> _pendingMiniGames = new();
        private int? _storyMiniGames;
#elif PAL3A
        private int? _pendingGhostLevel;
#endif

        internal GlobalProgress(ITransactionalKeyValueStore store, string game = null)
        {
            _store = Requires.IsNotNull(store, nameof(store));
            _prefix = "Progress." + (game ?? GameSaveSnapshot.CurrentGame) + ".Movie.";
        }

        private bool HasPendingWrites =>
            _pendingMovies.Count > 0 ||
#if PAL3
            _pendingMiniGames.Count > 0;
#elif PAL3A
            _pendingGhostLevel.HasValue;
#endif

        internal bool IsMovieUnlocked(string name)
        {
            string key = MovieKey(name);
            return key != null && (_pendingMovies.Contains(key) || IsMoviePersisted(key));
        }

        internal void MarkMovie(string name)
        {
            string key = MovieKey(name);
            if (key == null)
                return;

            bool added = !IsMoviePersisted(key) && _pendingMovies.Add(key);
            if (!added && !HasPendingWrites)
                return;

            TryFlushPending(added ? () => _pendingMovies.Remove(key) : null);
        }

        internal (int Movies, int MiniGames) ImportOriginal(OriginalUnlockRecords records)
        {
            if (records == null || _prefix != "Progress." + records.Game + ".Movie.")
                throw new ArgumentException("Original unlock records belong to a different game.", nameof(records));
            var additions = records.Movies.Where(movie => !IsMovieUnlocked(movie))
                .Select(movie => _prefix + MovieKey(movie)).Distinct().ToList();
            int movies = additions.Count;
#if PAL3
            for (int id = 1; id <= 3; id++)
                if ((records.MiniGames & (1 << (id - 1))) != 0 && !IsMiniGameUnlocked((TitleMiniGame)id))
                    additions.Add(MiniGameKey((TitleMiniGame)id));
#elif PAL3A
            // LEVEL is a last-win record. Explicit import can replace it with a lower level.
#endif
            var prior = new List<Action>();

            void Publish<T>(string key, T value)
            {
                bool existed = _store.TryGet(key, out T previous);
                _store.Set(key, value);
                prior.Add(() =>
                {
                    if (existed)
                        _store.Set(key, previous);
                    else
                        _store.DeleteKey(key);
                });
            }

            try
            {
                foreach (string key in additions)
                    Publish(key, true);
#if PAL3A
                if (records.GhostLevel is int level &&
                    (_pendingGhostLevel.HasValue || !_store.TryGet(GhostLevelKey, out int previousLevel) || previousLevel != level))
                    Publish(GhostLevelKey, level);
#endif
                if (prior.Count > 0)
                    _store.Commit();
            }
            catch
            {
                // Publish a valid file as one merge. Failed commits must not
                // leave half an imported record set in the active preferences.
                for (int index = prior.Count - 1; index >= 0; index--)
                {
                    try
                    {
                        prior[index]();
                    }
                    catch (Exception rollbackException) when (IsStorageException(rollbackException))
                    {
                        EngineLogger.LogWarning($"Unable to roll back global progress import: {rollbackException.Message}");
                    }
                }
                throw;
            }
#if PAL3A
            if (records.GhostLevel.HasValue)
                _pendingGhostLevel = null;
#endif
            TryFlushPending();
            return (movies, additions.Count - movies);
        }

        private void TryFlushPending(Action undoOnUnexpectedError = null)
        {
            if (!HasPendingWrites)
                return;

            try
            {
                FlushPending();
            }
            catch (Exception exception) when (IsStorageException(exception))
            {
                // Remain unlocked in this session; subsequent progress writes can retry publication.
                EngineLogger.LogWarning($"Unable to persist global progress: {exception.Message}");
            }
            catch
            {
                undoOnUnexpectedError?.Invoke();
                throw;
            }
        }

        private void FlushPending()
        {
            foreach (string key in _pendingMovies)
                _store.Set(_prefix + key, true);
#if PAL3
            foreach (TitleMiniGame game in _pendingMiniGames)
                _store.Set(MiniGameKey(game), true);
#elif PAL3A
            if (_pendingGhostLevel is int level)
                _store.Set(GhostLevelKey, level);
#endif
            _store.Commit();
            _pendingMovies.Clear();
#if PAL3
            _pendingMiniGames.Clear();
#elif PAL3A
            _pendingGhostLevel = null;
#endif
        }

        private static bool IsStorageException(Exception exception) =>
            exception is IOException or UnauthorizedAccessException or PlayerPrefsException;

        private bool IsMoviePersisted(string key) =>
            _store.TryGet(_prefix + key, out bool unlocked) && unlocked;

#if PAL3A
        private string GhostLevelKey => _prefix.Substring(0, _prefix.Length - "Movie.".Length) + "GhostHunt.LEVEL";

        internal int GhostStartingLevel
        {
            get
            {
                int level = _pendingGhostLevel ??
                    (_store.TryGet(GhostLevelKey, out int stored) && stored is >= -1 and <= 4 ? stored : -1);
                // Native PAL3A wraps a fifth-tier win to internal level 1, not 0.
                return level == 4 ? 1 : level + 1;
            }
        }

        internal void RecordGhostWin(int level)
        {
            if (level is < 0 or > 4)
                throw new ArgumentOutOfRangeException(nameof(level));

            bool alreadyPersisted = !_pendingGhostLevel.HasValue &&
                _store.TryGet(GhostLevelKey, out int stored) && stored == level;
            if (alreadyPersisted && !HasPendingWrites)
                return;

            int? previousPending = _pendingGhostLevel;
            bool changedGhost = !alreadyPersisted;
            if (changedGhost)
                _pendingGhostLevel = level;

            TryFlushPending(changedGhost ? () => _pendingGhostLevel = previousPending : null);
        }

        private string FinishKey => _prefix.Substring(0, _prefix.Length - "Movie.".Length) + "FINISH";

        internal bool HasFinished => _store.TryGet(FinishKey, out bool finished) && finished;

        internal void SetGameFinished(bool finished)
        {
            string key = FinishKey;
            bool existed = _store.TryGet(key, out bool previous);
            if (existed && previous == finished)
                return;

            bool setSucceeded = false;
            try
            {
                _store.Set(key, finished);
                setSucceeded = true;
                _store.Commit();
            }
            catch
            {
                if (setSucceeded)
                {
                    try
                    {
                        if (existed)
                            _store.Set(key, previous);
                        else
                            _store.DeleteKey(key);
                    }
                    catch (Exception rollbackException) when (IsStorageException(rollbackException))
                    {
                        EngineLogger.LogWarning($"Unable to roll back completion flag: {rollbackException.Message}");
                    }
                }
                throw;
            }
        }
#endif

#if PAL3
        internal bool IsMiniGameUnlocked(TitleMiniGame game) =>
            game is >= TitleMiniGame.Wolf and <= TitleMiniGame.Ski &&
            (_pendingMiniGames.Contains(game) || IsMiniGamePersisted(game));

        internal int MiniGameUnlockMask => Enumerable.Range(1, 3).Aggregate(0,
            (mask, id) => IsMiniGameUnlocked((TitleMiniGame)id) ? mask | (1 << (id - 1)) : mask);

        // A new story starts with the title unlocks. An existing slot owns its
        // three flags even if other slots have unlocked more games on this device.
        internal int StoryMiniGameUnlockMask => _storyMiniGames ?? MiniGameUnlockMask;

        internal void RestoreStoryMiniGames(int? mask)
        {
            if (mask is < 0 or > 7)
                throw new ArgumentOutOfRangeException(nameof(mask));
            _storyMiniGames = mask;
        }

        internal void UnlockMiniGame(TitleMiniGame game)
        {
            if (game is < TitleMiniGame.Wolf or > TitleMiniGame.Ski)
                throw new ArgumentOutOfRangeException(nameof(game));

            // Playing a game in this story counts even if the title already offers it.
            _storyMiniGames = StoryMiniGameUnlockMask | (1 << ((int)game - 1));
            bool added = !IsMiniGamePersisted(game) && _pendingMiniGames.Add(game);
            if (!added && !HasPendingWrites)
                return;

            TryFlushPending(added ? () => _pendingMiniGames.Remove(game) : null);
        }

        internal void MergeMiniGames(int mask)
        {
            if (mask is < 0 or > 7)
                throw new ArgumentOutOfRangeException(nameof(mask));

            // A folder import can add title unlocks without loading a different slot.
            _storyMiniGames ??= MiniGameUnlockMask;
            List<TitleMiniGame> added = null;
            for (int id = 1; id <= 3; id++)
            {
                if ((mask & (1 << (id - 1))) == 0)
                    continue;
                var game = (TitleMiniGame)id;
                if (!IsMiniGamePersisted(game) && _pendingMiniGames.Add(game))
                {
                    added ??= new List<TitleMiniGame>(3);
                    added.Add(game);
                }
            }

            if (added == null && !HasPendingWrites)
                return;

            TryFlushPending(added == null
                ? null
                : () =>
                {
                    foreach (TitleMiniGame game in added)
                        _pendingMiniGames.Remove(game);
                });
        }

        private bool IsMiniGamePersisted(TitleMiniGame game) =>
            _store.TryGet(MiniGameKey(game), out bool unlocked) && unlocked;

        private string MiniGameKey(TitleMiniGame game) => _prefix.Replace(".Movie.", ".MiniGame.") + (int)game;
#endif

        private string MovieKey(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 160)
                return null;
            string key = Path.GetFileNameWithoutExtension(name.Replace('\\', '/')).ToUpperInvariant();
            if (key.Length is < 1 or > 32 || key.Any(character => !(character is >= 'A' and <= 'Z' or >= '0' and <= '9') && character != '_'))
                return null;
            // The PAL3 opening movie has two shipped filenames, but one native gallery slot.
            if (_prefix == "Progress.PAL3.Movie." && key == "PAL3OP")
                key = "001";
            return key;
        }
    }
}
