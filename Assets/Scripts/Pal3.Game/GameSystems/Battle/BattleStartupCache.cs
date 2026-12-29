// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Battle
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using BattleEditor;

    // Owns background-only data until the runtime manager takes ownership.
    public sealed class BattleStartupCache : IDisposable
    {
        private readonly object _gate = new();
        private readonly CancellationTokenSource _shutdown;
        private BattleData _data;
        private bool _disposed;

        internal Task Completion
        {
            get;
        }

        public bool IsCompleted => Completion.IsCompleted;

        public BattleStartupCache(string root, int codepage, CancellationToken cancellation)
            : this(token =>
            {
                var data = BattleData.OpenRuntime(root, codepage, token);
                try
                {
                    data.PrepareCommonData(token);
                    data.TryPrepareSessionWarmup(token);
                    return data;
                }
                catch
                {
                    data.Dispose();
                    throw;
                }
            }, cancellation)
        {
        }

        internal BattleStartupCache(Func<CancellationToken, BattleData> prepare, CancellationToken cancellation)
        {
            _shutdown = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            CancellationToken token = _shutdown.Token;
            Completion = Task.Run(() =>
            {
                BattleData data = null;
                try
                {
                    token.ThrowIfCancellationRequested();
                    data = prepare(token);
                    token.ThrowIfCancellationRequested();
                    lock (_gate)
                    {
                        if (_disposed)
                            throw new OperationCanceledException(token);
                        _data = data;
                        data = null;
                    }
                }
                finally
                {
                    data?.Dispose();
                }
            });
            _ = Completion.ContinueWith(task => _ = task.Exception,
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        public void EnsureCompleted()
        {
            if (!IsCompleted)
                throw new InvalidOperationException("Battle startup data is still loading.");
            Completion.GetAwaiter().GetResult();
        }

        public BattleData TakeData()
        {
            lock (_gate)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(BattleStartupCache));
            }
            EnsureCompleted();
            lock (_gate)
            {
                if (_disposed)
                    throw new ObjectDisposedException(nameof(BattleStartupCache));
                BattleData data = _data ?? throw new InvalidOperationException("Battle startup data was already taken.");
                _data = null;
                return data;
            }
        }

        public void Dispose()
        {
            BattleData data;
            lock (_gate)
            {
                if (_disposed)
                    return;
                _disposed = true;
                data = _data;
                _data = null;
            }
            _shutdown.Cancel();
            _shutdown.Dispose();
            data?.Dispose();
        }
    }
}
