// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Script.Waiter
{
    using System;

    // Native87 removes a false object-state query on one poll and resumes
    // decoding only on the following update. Other waiters keep their rules.
    internal sealed class WaitForNativeObjectPoll : IScriptRunnerWaiter
    {
        private readonly Func<bool> _nativeQuery;
        private bool _removed;

        internal WaitForNativeObjectPoll(Func<bool> nativeQuery) => _nativeQuery = nativeQuery;

        public bool ShouldWait(float deltaTime = 0f)
        {
            if (_removed)
                return false;
            if (!_nativeQuery())
                _removed = true;
            return true;
        }
    }
}
