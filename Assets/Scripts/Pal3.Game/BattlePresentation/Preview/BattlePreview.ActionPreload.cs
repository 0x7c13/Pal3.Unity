// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Battle;
    using Core.DataReader.Data;
    using Core.DataReader.Mv3;
    using Game.Effect.Runtime;
    using ResourceBrowser;

    public sealed partial class BattlePreview
    {
        private List<(ResourceEntry Entry, long Size)> _queuedActions;
        private Task<Mv3File> _preparedAction;
        private Task _actionReadFinished = Task.CompletedTask;
        private string _preparedPath;
        private CancellationTokenSource _actionCancellation;

        // Keep one speculative model, local to this preview. A combo can reference the
        // same action many times through callbacks. Prefer the largest cold animation.
        private void PrepareComboAction(BattleSession session, IEnumerable<EffectTask> tasks)
        {
            if (_disposed)
                return;

            ResourceCatalog resources = _data.Resources;
            foreach (EffectTask task in tasks)
            {
                // Only ordinary numeric Z actions are candidates. The effect node retains
                // sole ownership of external names, playback, facing and task clocks.
#if PAL3A
                if (task.ReservedWords is not { Length: >= 2 } || task.ReservedWords[0] != 0 || task.ReservedWords[1] != 0)
                    continue;
#endif
                string clip = BattleControlNode.ActionName((int)MathF.Round(task.XStretchSpeed), 0);
                if (clip == null || session.EffectActorId((int)MathF.Round(task.CreateTimeSlot)) is not { } id ||
                    !_actors.TryGetValue(id, out ActorView view) || !_data.TryActionPath(view.Actor, clip, out string path) ||
                    _models.ContainsKey(path))
                    continue;
                ResourceEntry entry = resources.Find(path);
                if (entry == null || !entry.IsArchived)
                    continue;
                long size = resources.GetSizes(entry).length;
                if (size <= 1024 * 1024 || size > ResourceCatalog.PreviewByteLimit ||
                    string.Equals(_preparedPath, entry.Path, StringComparison.OrdinalIgnoreCase))
                    continue;
                _queuedActions ??= new();
                if (!_queuedActions.Exists(item => string.Equals(item.Entry.Path, entry.Path, StringComparison.OrdinalIgnoreCase)))
                    _queuedActions.Add((entry, size));
            }
            _queuedActions?.Sort((a, b) => a.Size.CompareTo(b.Size));
            StartNextAction();
        }

        private void StartNextAction()
        {
            if (_preparedAction != null)
                return;
            // PAL3A combo 509 plays two large actions several seconds apart. Keep just
            // the paths queued until the first model has passed to the normal cache.
            while (_queuedActions is { Count: > 0 })
            {
                ResourceEntry entry = _queuedActions[^1].Entry;
                _queuedActions.RemoveAt(_queuedActions.Count - 1);
                if (!_models.ContainsKey(entry.Path))
                {
                    StartActionRead(entry);
                    return;
                }
            }
            _queuedActions = null;
        }

        private void StartActionRead(ResourceEntry candidate)
        {
            ResourceCatalog resources = _data.Resources;
            _preparedPath = candidate.Path;
            _actionCancellation = new CancellationTokenSource();
            CancellationToken token = _actionCancellation.Token;
            bool native = _nativeLighting != null;
            // Capture no view, session, mutable battle caches or Unity objects on the worker.
            // A synchronous fallback can retire a read while it is still unwinding. Chain only
            // workers, never playback. Lazy cancellation keeps a skipped item behind its predecessor.
            _preparedAction = _actionReadFinished.ContinueWith(_ =>
            {
                byte[] bytes = resources.Read(candidate, ResourceCatalog.PreviewByteLimit, streamCompressedInput: true, token);
                return new Mv3FileReader(native).ReadForPlayback(bytes, resources.Codepage, token);
            }, token, TaskContinuationOptions.LazyCancellation, TaskScheduler.Default);
            // Observe failed speculative reads without keeping the last model as the queue tail.
            _actionReadFinished = _preparedAction.ContinueWith(static task =>
            {
                _ = task.Exception;
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        private Mv3File TakePreparedAction(string path)
        {
            if (_preparedAction == null || !string.Equals(_preparedPath, path, StringComparison.OrdinalIgnoreCase))
                return null;
            // Never wait, skip an animation or advance its start time. Only a completed
            // result can enter the existing model cache, at its original first use.
            Mv3File model = _preparedAction.IsCompletedSuccessfully ? _preparedAction.Result : null;
            ClearPreparedAction(clearQueue: false);
            return model;
        }

        private void ClearPreparedAction(bool clearQueue = true)
        {
            if (clearQueue)
                _queuedActions = null;
            _preparedAction = null;
            _preparedPath = null;
            _actionCancellation?.Cancel();
            _actionCancellation?.Dispose();
            _actionCancellation = null;
        }
    }
}
