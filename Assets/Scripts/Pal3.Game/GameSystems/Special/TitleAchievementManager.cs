// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;

    internal sealed partial class TitleAchievementManager : IDisposable, ICommandExecutor<ResetGameStateCommand>
    {
        private TitleAchievementProgress _progress = new();
        private readonly TitleAchievementRules _rules;
        private readonly Action<int> _award;
        private long _generation;
        private long _revision;

        internal long Generation => _generation;

        internal long Revision => _revision;

        internal TitleAchievementManager(TitleAchievementRules rules = null, Action<int> award = null)
        {
            _rules = rules;
            _award = award;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        internal int LatestTitleIndex => _progress.LatestTitleIndex;

        internal bool IsGoldenStatueActive => _progress.GoldenStatue == 0x10;

        internal TitleAchievementProgress Capture() => _progress.Copy();

        internal void RecordEvent(int index, Action<int> award = null)
        {
            int item = Rules.Increment(_progress, index);
            _revision++;
            if (item != 0)
                (award ?? _award)?.Invoke(item);
        }

        internal void RecordCombinedAttack(int index, Action<int> award = null)
        {
            int item = TitleAchievementRules.RecordCombinedAttack(_progress, index);
            _revision++;
            if (item != 0)
                (award ?? _award)?.Invoke(item);
        }

        internal void ResetCounter(int index)
        {
            TitleAchievementRules.ResetCounter(_progress, index);
            _revision++;
        }

        internal void Evaluate(TitleAchievementFacts facts)
        {
            _revision++;
            foreach (int item in Rules.Evaluate(_progress, facts))
                _award?.Invoke(item);
        }

        private TitleAchievementRules Rules => _rules ?? throw new InvalidOperationException("Title rules are not initialized.");

        internal void Restore(TitleAchievementProgress progress)
        {
            if (progress != null && !progress.IsValid())
                throw new ArgumentException("Invalid title achievement progress.", nameof(progress));
            _progress = progress?.Copy() ?? new TitleAchievementProgress();
            _generation++;
            _revision++;
        }

        public void Execute(ResetGameStateCommand command)
        {
            // Native new-story initialization resets the title body, but leaves
            // the independent C1C33C byte intact in the current process.
            // Normal loading or chosen inheritance explicitly overwrites it.
            _progress = new TitleAchievementProgress { GoldenStatue = _progress.GoldenStatue };
            _generation++;
            _revision++;
        }

        public void Dispose()
        {
            _generation++;
            UnsubscribeFieldEvents();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }
    }
}
#endif
